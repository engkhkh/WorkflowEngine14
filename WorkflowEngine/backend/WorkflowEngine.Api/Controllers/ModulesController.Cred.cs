using System.Globalization;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using WorkflowEngine.Api.Models;
using WorkflowEngine.Api.Services;

namespace WorkflowEngine.Api.Controllers;

/// <summary>
/// Credit &amp; collections (SAP FI-AR credit management, dunning and the automatic payment program), on the ERP record table and over the finance records.
///   limit   : a credit limit per customer (Active / Blocked). A confirmed sales order is refused when the customer is blocked or open receivables + open orders + this order exceed the limit.
///   dunrun  : a dunning run (Draft -> Done) turns overdue customer invoices into notices of level 1 (1-30 days), 2 (31-60) or 3 (over 60), once per invoice and level; level 3 can block the customer
///   notice  : one dunning letter (Open -> Sent / Cancelled), created by a run
///   payrun  : a supplier payment run (Draft -> Proposed -> Approved -> Released / Cancelled): proposes the approved supplier invoices that fall due, a second person approves,
///             releasing stamps each invoice with the run so it can't be paid twice, and (option markPaid) sets them to Paid, which needs finance.ap.approve and a releaser who didn't approve the invoice; the ledger entry (debit payables, credit bank) is drafted for finance to post
/// </summary>
public partial class ModulesController
{
    private static bool IsCred(string module) => module == "crd";

    private static decimal CredOpen(JsonElement d) => ((FinJson.D(d, "total") > 0 ? FinJson.D(d, "total") : FinJson.D(d, "amount")) - FinJson.D(d, "paid")) * FinJson.Rate(d);

    private static DateTime CredDue(JsonElement d, DateTime fallback) => FinJson.TryDate(d, "dueDate", out var due) || FinJson.TryDate(d, "date", out due) ? due.Date : fallback.Date;

    /// <summary>open receivables (issued invoices), the overdue part, and confirmed-but-not-invoiced sales orders of one customer</summary>
    private async Task<(decimal ar, decimal overdue, decimal orders)> CredExposure(string tenantId, string customer, DateTime today, string? exceptOrderId = null)
    {
        decimal ar = 0, over = 0, orders = 0;
        var inv = await _db.FinRecords.AsNoTracking().Where(x => x.TenantId == tenantId && x.Kind == "arinvoice" && x.Status == "Issued").ToListAsync();
        foreach (var x in inv)
        {
            var d = FinJson.Obj(x.Data);
            if (!string.Equals(FinJson.S(d, "customer").Trim(), customer.Trim(), StringComparison.OrdinalIgnoreCase)) continue;
            var open = CredOpen(d); if (open <= 0) continue;
            ar += open; if (CredDue(d, today) < today.Date) over += open;
        }
        var so = await _db.ErpRecords.AsNoTracking().Where(x => x.TenantId == tenantId && x.Module == "so" && x.Kind == "order" && x.Id != exceptOrderId
            && (x.Status == "Confirmed" || x.Status == "PartiallyDelivered" || x.Status == "Delivered")).ToListAsync();
        foreach (var x in so)
        {
            var d = FinJson.Obj(x.Data);
            if (string.Equals(FinJson.S(d, "customer").Trim(), customer.Trim(), StringComparison.OrdinalIgnoreCase)) orders += FinJson.D(d, "total");
        }
        return (ar, over, orders);
    }

    private async Task<ErpRecord?> CredLimitOf(string tenantId, string customer, bool track = false)
    {
        var q = _db.ErpRecords.Where(x => x.TenantId == tenantId && x.Module == "crd" && x.Kind == "limit");
        var list = track ? await q.ToListAsync() : await q.AsNoTracking().ToListAsync();
        return list.FirstOrDefault(x => string.Equals(FinJson.S(FinJson.Obj(x.Data), "customer").Trim(), customer.Trim(), StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>null = fine; otherwise why the customer can't take another order (called when a sales order is confirmed)</summary>
    private async Task<string?> CreditCheck(string tenantId, string customer, decimal orderTotal, string? orderId)
    {
        if (string.IsNullOrWhiteSpace(customer)) return null;
        var lim = await CredLimitOf(tenantId, customer);
        if (lim == null) return null;
        var d = FinJson.Obj(lim.Data);
        if (lim.Status == "Blocked") return $"Customer {customer} is blocked for credit ({lim.Code})" + (FinJson.S(d, "blockedReason") != "" ? ": " + FinJson.S(d, "blockedReason") : ".");
        var max = FinJson.D(d, "creditLimit");
        if (max <= 0) return null;
        var (ar, _, orders) = await CredExposure(tenantId, customer, ClientClock.Today, orderId);
        var total = ar + orders + orderTotal;
        if (total > max) return $"Credit limit exceeded for {customer}: open receivables {ar:0.##} + open orders {orders:0.##} + this order {orderTotal:0.##} = {total:0.##}, limit {max:0.##}.";
        return null;
    }

    private async Task<string?> ValidateCred(string tenantId, string kind, ErpRecord r, JsonElement d)
    {
        var isNew = !await _db.ErpRecords.AnyAsync(x => x.Id == r.Id);
        switch (kind)
        {
            case "limit":
                {
                    var cust = FinJson.S(d, "customer").Trim();
                    if (!await _db.FinRecords.AnyAsync(x => x.TenantId == tenantId && x.Kind == "customer" && x.Code == cust)) return $"Customer {cust} doesn't exist in Finance.";
                    var others = await _db.ErpRecords.AsNoTracking().Where(x => x.TenantId == tenantId && x.Module == "crd" && x.Kind == "limit" && x.Id != r.Id).ToListAsync();
                    if (others.Any(x => string.Equals(FinJson.S(FinJson.Obj(x.Data), "customer").Trim(), cust, StringComparison.OrdinalIgnoreCase))) return $"{cust} already has a credit limit.";
                    break;
                }
            case "dunrun":
                if (FinJson.S(d, "asOf") != "" && !BizDate(FinJson.S(d, "asOf"), out _)) return "Enter a valid 'as of' date.";
                if (FinJson.D(d, "minDays") < 0) return "The minimum days overdue can't be negative.";
                break;
            case "payrun":
                if (!BizDate(FinJson.S(d, "payDate"), out _)) return "Enter the date the run pays invoices up to.";
                break;
        }
        await Task.CompletedTask; _ = isNew;
        return null;
    }

    private async Task<string?> ActCred(string tenantId, string kind, string op, ErpRecord rec, JsonElement d, BizActDto b, string? note, DateTime now)
    {
        var today = ClientClock.Today;
        switch (kind, op)
        {
            // ------------------------------------------------ credit limits
            case ("limit", "refresh"):
                {
                    var (ar, over, orders) = await CredExposure(tenantId, FinJson.S(d, "customer"), today);
                    var max = FinJson.D(d, "creditLimit"); var exp = ar + orders;
                    rec.Data = FinJson.WithValues(rec.Data, new() { ["receivables"] = Math.Round(ar, 2), ["overdue"] = Math.Round(over, 2), ["openOrders"] = Math.Round(orders, 2), ["exposure"] = Math.Round(exp, 2),
                        ["available"] = max > 0 ? Math.Round(max - exp, 2) : 0, ["utilization"] = max > 0 ? Math.Round(100m * exp / max, 1) : 0, ["refreshedAt"] = now });
                    return null;
                }
            case ("limit", "block"):
                if (rec.Status != "Active") return "Only an active limit can be blocked.";
                if (note == null) return "Write why the customer is blocked.";
                rec.Status = "Blocked"; rec.Data = FinJson.WithValues(rec.Data, new() { ["blockedReason"] = note, ["blockedBy"] = Username, ["blockedAt"] = now });
                return null;
            case ("limit", "release"):
                if (rec.Status != "Blocked") return "Only a blocked customer can be released.";
                rec.Status = "Active"; rec.Data = FinJson.WithValues(rec.Data, new() { ["blockedReason"] = "", ["releasedBy"] = Username, ["releasedAt"] = now });
                return null;

            // ------------------------------------------------ dunning
            case ("dunrun", "run"):
                {
                    if (rec.Status != "Draft") return "This dunning run has already been executed.";
                    var asOf = BizDate(FinJson.S(d, "asOf"), out var ao) ? ao.Date : today.Date;
                    var minDays = Math.Max(1, (int)FinJson.D(d, "minDays")); var autoBlock = FinJson.B(d, "autoBlock");
                    var inv = await _db.FinRecords.AsNoTracking().Where(x => x.TenantId == tenantId && x.Kind == "arinvoice" && x.Status == "Issued").ToListAsync();
                    var notices = await _db.ErpRecords.Where(x => x.TenantId == tenantId && x.Module == "crd" && x.Kind == "notice" && x.Status != "Cancelled").ToListAsync();
                    var limits = await _db.ErpRecords.Where(x => x.TenantId == tenantId && x.Module == "crd" && x.Kind == "limit").ToListAsync();
                    int created = 0, skipped = 0, blocked = 0; decimal amount = 0, feeTotal = 0;
                    var fees = new[] { 0m, Math.Max(0, FinJson.D(d, "fee1")), Math.Max(0, FinJson.D(d, "fee2")), Math.Max(0, FinJson.D(d, "fee3")) };
                    var lk = await NumberingLock.Enter(tenantId + "|erp|crd|notice");
                    try
                    {
                        foreach (var x in inv.OrderBy(i => i.Code))
                        {
                            var id = FinJson.Obj(x.Data); var open = CredOpen(id); if (open <= 0) continue;
                            var due = CredDue(id, asOf); var late = (asOf - due).Days;
                            if (late < minDays) continue;
                            var level = late <= 30 ? 1 : late <= 60 ? 2 : 3;
                            var cust = FinJson.S(id, "customer");
                            if (notices.Any(n => n.Ref == x.Code && (int)FinJson.D(FinJson.Obj(n.Data), "level") >= level)) { skipped++; continue; }
                            var code = await NextCode(tenantId, "crd", "notice", "DN");
                            var n2 = new ErpRecord { TenantId = tenantId, Module = "crd", Kind = "notice", Code = code, Company = rec.Company, Branch = rec.Branch, Status = "Open", Ref = x.Code, CreatedBy = Username, CreatedAt = now, UpdatedAt = now,
                                Data = J(new() { ["customer"] = cust, ["invoice"] = x.Code, ["amount"] = Math.Round(open, 2), ["dueDate"] = due.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), ["daysOverdue"] = late, ["level"] = level, ["fee"] = fees[level], ["run"] = rec.Code }) };
                            _db.ErpRecords.Add(n2); notices.Add(n2); created++; amount += open; feeTotal += fees[level];
                            if (autoBlock && level == 3)
                            {
                                var lim = limits.FirstOrDefault(l => l.Status == "Active" && string.Equals(FinJson.S(FinJson.Obj(l.Data), "customer").Trim(), cust.Trim(), StringComparison.OrdinalIgnoreCase));
                                if (lim != null) { lim.Status = "Blocked"; lim.UpdatedAt = now; lim.Data = FinJson.WithValues(lim.Data, new() { ["blockedReason"] = $"Invoice {x.Code} is {late} days overdue (dunning level 3)", ["blockedBy"] = Username, ["blockedAt"] = now }); blocked++; }
                            }
                        }
                    }
                    finally { lk.Dispose(); }
                    var feeJournal = feeTotal > 0 ? await DraftFeeJournal(tenantId, rec, R2(feeTotal)) : null;
                    rec.Status = "Done"; rec.Data = FinJson.WithValues(rec.Data, new() { ["ranAt"] = now, ["ranBy"] = Username, ["created"] = created, ["skipped"] = skipped, ["blocked"] = blocked, ["amount"] = Math.Round(amount, 2), ["feeTotal"] = R2(feeTotal), ["feeJournal"] = feeJournal ?? "", ["asOf"] = asOf.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) });
                    return null;
                }
            case ("notice", "send"):
                if (rec.Status != "Open") return "Only an open notice can be sent.";
                rec.Status = "Sent"; rec.Data = FinJson.WithValues(rec.Data, new() { ["sentAt"] = now, ["sentBy"] = Username, ["channel"] = note ?? "" });
                return null;
            case ("notice", "cancel"):
                if (rec.Status is not ("Open" or "Sent")) return "This notice is already cancelled.";
                if (note == null) return "Write why the notice is cancelled.";
                rec.Status = "Cancelled"; rec.Data = FinJson.WithValues(rec.Data, new() { ["cancelReason"] = note });
                return null;

            // ------------------------------------------------ payment runs
            case ("payrun", "propose"):
                {
                    if (rec.Status is not ("Draft" or "Proposed")) return "Only a draft run can be proposed again.";
                    if (!BizDate(FinJson.S(d, "payDate"), out var pd)) return "Enter the date the run pays invoices up to.";
                    var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    foreach (var o in await _db.ErpRecords.AsNoTracking().Where(x => x.TenantId == tenantId && x.Module == "crd" && x.Kind == "payrun" && x.Id != rec.Id && x.Status != "Cancelled").ToListAsync())
                        foreach (var it in FinJson.Lines2(FinJson.Obj(o.Data), "items")) taken.Add(FinJson.S(it, "invoice"));
                    var ap = await _db.FinRecords.AsNoTracking().Where(x => x.TenantId == tenantId && x.Kind == "apinvoice" && x.Status == "Approved").ToListAsync();
                    var items = new List<object>(); decimal total = 0;
                    foreach (var x in ap.OrderBy(i => CredDue(FinJson.Obj(i.Data), pd)).ThenBy(i => i.Code))
                    {
                        var id = FinJson.Obj(x.Data); var open = CredOpen(id);
                        if (open <= 0 || taken.Contains(x.Code ?? "") || FinJson.S(id, "paymentRun") != "") continue;
                        var due = CredDue(id, pd); if (due > pd.Date) continue;
                        items.Add(new { vendor = FinJson.S(id, "vendor"), invoice = x.Code, dueDate = due.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), amount = Math.Round(open, 2) }); total += open;
                    }
                    if (items.Count == 0) return "No approved supplier invoices fall due by that date.";
                    rec.Status = "Proposed"; rec.Data = FinJson.WithValues(rec.Data, new() { ["items"] = items, ["count"] = items.Count, ["total"] = Math.Round(total, 2), ["proposedAt"] = now, ["proposedBy"] = Username });
                    return null;
                }
            case ("payrun", "approve"):
                if (rec.Status != "Proposed") return "Only a proposed run can be approved.";
                if (rec.CreatedBy == Username || FinJson.S(d, "proposedBy") == Username) return "A payment run can't be approved by the person who prepared it.";
                rec.Status = "Approved"; rec.Data = FinJson.WithValues(rec.Data, new() { ["approvedAt"] = now, ["approvedBy"] = Username });
                return null;
            case ("payrun", "release"):
                {
                    if (rec.Status != "Approved") return "Only an approved run can be released.";
                    var codes = FinJson.Lines2(d, "items").Select(i => FinJson.S(i, "invoice")).ToList();
                    var invs = await _db.FinRecords.Where(x => x.TenantId == tenantId && x.Kind == "apinvoice" && codes.Contains(x.Code!)).ToListAsync();
                    foreach (var c in codes)
                    {
                        var x = invs.FirstOrDefault(i => i.Code == c);
                        if (x == null || x.Status != "Approved" || CredOpen(FinJson.Obj(x.Data)) <= 0) return $"Invoice {c} is no longer approved and unpaid - propose the run again.";
                    }
                    var markPaid = FinJson.B(d, "markPaid");
                    if (markPaid)
                    {
                        if (!await Has("finance.ap.approve")) return "Marking invoices as paid needs the finance.ap.approve privilege.";
                        var own = invs.FirstOrDefault(i => string.Equals(i.ApprovedBy, Username, StringComparison.OrdinalIgnoreCase));
                        if (own != null) return $"Segregation of duties: you approved invoice {own.Code}, so you can't also release its payment.";
                    }
                    foreach (var x in invs)
                    {
                        var vals = new Dictionary<string, object?> { ["paymentRun"] = rec.Code, ["paymentRunAt"] = now };
                        if (markPaid) { x.Status = "Paid"; vals["paidAt"] = now; vals["paidBy"] = Username; }
                        x.Data = FinJson.WithValues(x.Data, vals); x.UpdatedAt = now;
                    }
                    string? journal = null;
                    if (markPaid) journal = await DraftPaymentJournal(tenantId, rec, invs, R2(invs.Sum(x => CredOpen(FinJson.Obj(x.Data)))));
                    rec.Status = "Released"; rec.Data = FinJson.WithValues(rec.Data, new() { ["releasedAt"] = now, ["releasedBy"] = Username, ["paidInvoices"] = markPaid, ["journal"] = journal ?? "" });
                    return null;
                }
            case ("payrun", "cancel"):
                if (rec.Status is not ("Draft" or "Proposed" or "Approved")) return "This run can't be cancelled.";
                if (note == null) return "Write why the run is cancelled.";
                rec.Status = "Cancelled"; rec.Data = FinJson.WithValues(rec.Data, new() { ["cancelReason"] = note });
                return null;
        }
        return "404";
    }

    private void CredSummary(SummaryDto s, List<(ErpRecord r, JsonElement d)> all, DateTime today)
    {
        IEnumerable<(ErpRecord r, JsonElement d)> Kd(string k) => all.Where(x => x.r.Kind == k);
        IEnumerable<(string, decimal)> Cnt(string k) => Kd(k).GroupBy(x => x.r.Status ?? "").Select(g => (g.Key, (decimal)g.Count()));
        var lim = Kd("limit").ToList(); var open = Kd("notice").Where(x => x.r.Status == "Open").ToList(); var runs = Kd("payrun").ToList();
        s.Kpis.AddRange(new[] { K("limits", lim.Count), K("blocked", lim.Count(x => x.r.Status == "Blocked")),
            K("overLimit", lim.Count(x => FinJson.D(x.d, "creditLimit") > 0 && FinJson.D(x.d, "exposure") > FinJson.D(x.d, "creditLimit"))),
            K("exposure", R2(lim.Sum(x => FinJson.D(x.d, "exposure"))), "m"),
            K("noticesOpen", open.Count), K("noticesLevel3", open.Count(x => (int)FinJson.D(x.d, "level") >= 3)),
            K("runsPending", runs.Count(x => x.r.Status is "Proposed" or "Approved")), K("runsValue", R2(runs.Where(x => x.r.Status is "Proposed" or "Approved").Sum(x => FinJson.D(x.d, "total"))), "m") });
        s.Lists.Add(S("limitsByStatus", Cnt("limit")));
        s.Lists.Add(S("noticesByLevel", open.GroupBy(x => "L" + (int)FinJson.D(x.d, "level")).Select(g => (g.Key, (decimal)g.Count()))));
        s.Lists.Add(S("runsByStatus", Cnt("payrun")));
        s.Lists.Add(S("exposureByCustomer", lim.Where(x => FinJson.D(x.d, "exposure") > 0).OrderByDescending(x => FinJson.D(x.d, "exposure")).Take(8).Select(x => (FinJson.S(x.d, "customer"), FinJson.D(x.d, "exposure")))));
    }

    /// <summary>Drafts the ledger entry of a released payment run that paid its invoices (debit payables, credit bank). Finance reviews and posts it; nothing is drafted when the finance defaults have no payables/bank account.</summary>
    private async Task<string?> DraftPaymentJournal(string tenantId, ErpRecord run, List<FinRecord> invs, decimal total)
    {
        if (total <= 0) return null;
        var def = await _db.FinRecords.AsNoTracking().FirstOrDefaultAsync(r => r.TenantId == tenantId && r.Kind == "setting" && r.Code == "defaults" && (r.Company == run.Company || r.Company == null || r.Company == ""));
        if (def == null) return null;
        var dd = FinJson.Obj(def.Data);
        string ap = FinJson.S(dd, "apAccount"), bank = FinJson.S(dd, "bankAccount");
        if (ap == "" || bank == "") return null;
        var code = "PRN-" + run.Code;
        if (await _db.FinRecords.AnyAsync(r => r.TenantId == tenantId && r.Kind == "journal" && r.Code == code)) return code;
        var lines = new List<object>
        {
            new { account = ap, debit = total, credit = 0m, memo = "Supplier payments " + run.Code },
            new { account = bank, debit = 0m, credit = total, memo = "Payment run " + run.Code }
        };
        var j = new FinRecord { TenantId = tenantId, Kind = "journal", Code = code, Company = run.Company, Status = "Draft", CreatedBy = Username,
            Data = System.Text.Json.JsonSerializer.Serialize(new { date = DateTime.UtcNow.ToString("yyyy-MM-dd"), memo = "Payment run " + run.Code + " (" + invs.Count + " invoices)", reference = run.Code, currency = "", rate = 1, lines }) };
        _db.FinRecords.Add(j);
        _db.FinAudits.Add(new FinAudit { TenantId = tenantId, Kind = "journal", RecordId = j.Id, Code = code, Action = "Created", UserName = Username, Summary = "Drafted from payment run " + run.Code });
        return code;
    }

    /// <summary>Drafts the ledger entry for the fees charged by a dunning run (debit receivables, credit fee income). Finance reviews and posts it; nothing is drafted when the finance defaults have no receivables or fee/revenue account.</summary>
    private async Task<string?> DraftFeeJournal(string tenantId, ErpRecord run, decimal total)
    {
        var def = await _db.FinRecords.AsNoTracking().FirstOrDefaultAsync(r => r.TenantId == tenantId && r.Kind == "setting" && r.Code == "defaults" && (r.Company == run.Company || r.Company == null || r.Company == ""));
        if (def == null) return null;
        var dd = FinJson.Obj(def.Data);
        string ar = FinJson.S(dd, "arAccount"), inc = FinJson.S(dd, "feeAccount");
        if (inc == "") inc = FinJson.S(dd, "revenueAccount");
        if (ar == "" || inc == "") return null;
        var code = "DUN-" + run.Code;
        if (await _db.FinRecords.AnyAsync(r => r.TenantId == tenantId && r.Kind == "journal" && r.Code == code)) return code;
        var lines = new List<object>
        {
            new { account = ar, debit = total, credit = 0m, memo = "Dunning fees " + run.Code },
            new { account = inc, debit = 0m, credit = total, memo = "Dunning fee income " + run.Code }
        };
        var j = new FinRecord { TenantId = tenantId, Kind = "journal", Code = code, Company = run.Company, Status = "Draft", CreatedBy = Username,
            Data = System.Text.Json.JsonSerializer.Serialize(new { date = DateTime.UtcNow.ToString("yyyy-MM-dd"), memo = "Dunning run " + run.Code, reference = run.Code, currency = "", rate = 1, lines }) };
        _db.FinRecords.Add(j);
        _db.FinAudits.Add(new FinAudit { TenantId = tenantId, Kind = "journal", RecordId = j.Id, Code = code, Action = "Created", UserName = Username, Summary = "Drafted from dunning run " + run.Code });
        return code;
    }
}
