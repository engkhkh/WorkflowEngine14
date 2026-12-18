using System.Globalization;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using WorkflowEngine.Api.Models;
using WorkflowEngine.Api.Services;

namespace WorkflowEngine.Api.Controllers;

/// <summary>
/// Contract management (SAP contract lifecycle / Oracle contracts), on the ERP record table.
///   contract   : Draft -> InReview -> Active -> Expired (end date passed; daily sweep) / Terminated (approval by a second person, renewal extends the end date)
///   obligation : a deliverable, payment or renewal notice due under a contract (Open -> Done / Cancelled)
/// </summary>
public partial class ModulesController
{
    private static bool IsCtr(string module) => module == "ctr";

    private async Task<string?> ValidateCtr(string tenantId, string kind, ErpRecord r, JsonElement d)
    {
        switch (kind)
        {
            case "contract":
                {
                    if (!BizDate(FinJson.S(d, "startDate"), out var s) || !BizDate(FinJson.S(d, "endDate"), out var e)) return "Enter a valid start and end date.";
                    if (e.Date < s.Date) return "The end date is before the start date.";
                    if (FinJson.D(d, "termMonths") < 0 || FinJson.D(d, "termMonths") > 120) return "The renewal term must be between 0 and 120 months.";
                    if (FinJson.B(d, "autoRenew") && FinJson.D(d, "termMonths") <= 0) return "An auto-renewing contract needs a renewal term in months.";
                    break;
                }
            case "obligation":
                {
                    if (!BizDate(FinJson.S(d, "dueDate"), out _)) return "Enter a valid due date.";
                    var c = await BizByCode(tenantId, "ctr", "contract", FinJson.S(d, "contract"));
                    if (c == null) return $"Contract {FinJson.S(d, "contract")} doesn't exist.";
                    if (c.Status == "Terminated") return "That contract is terminated.";
                    break;
                }
        }
        return null;
    }

    private async Task<string?> ActCtr(string tenantId, string kind, string op, ErpRecord rec, JsonElement d, string? note, DateTime now)
    {
        switch (kind, op)
        {
            case ("contract", "submit"):
                if (rec.Status != "Draft") return "Only a draft contract can be submitted.";
                rec.Status = "InReview"; rec.Data = FinJson.WithValues(rec.Data, new() { ["submittedBy"] = Username, ["submittedAt"] = now, ["rejectReason"] = "" });
                return null;
            case ("contract", "approve"):
                if (rec.Status != "InReview") return "Only a contract under review can be approved.";
                if (string.Equals(rec.CreatedBy, Username, StringComparison.OrdinalIgnoreCase) || FinJson.S(d, "submittedBy") == Username) return "The person who prepared a contract can't approve it.";
                rec.Status = "Active"; rec.Data = FinJson.WithValues(rec.Data, new() { ["approvedBy"] = Username, ["approvedAt"] = now });
                return null;
            case ("contract", "reject"):
                if (rec.Status != "InReview") return "Only a contract under review can be sent back.";
                if (note == null) return "Write why the contract is sent back.";
                rec.Status = "Draft"; rec.Data = FinJson.WithValues(rec.Data, new() { ["rejectReason"] = note });
                return null;
            case ("contract", "renew"):
                {
                    if (rec.Status != "Active" && rec.Status != "Expired") return "Only an active or expired contract can be renewed.";
                    rec.Status = "Active";
                    var months = (int)FinJson.D(d, "termMonths"); if (months <= 0) return "Set a renewal term (months) on the contract first.";
                    BizDate(FinJson.S(d, "endDate"), out var e);
                    var from = e.Date < ClientClock.Today.Date ? ClientClock.Today.Date : e.Date;
                    rec.Data = FinJson.WithValues(rec.Data, new() { ["endDate"] = from.AddMonths(months).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), ["renewals"] = (int)FinJson.D(d, "renewals") + 1, ["renewedAt"] = now, ["renewedBy"] = Username });
                    return null;
                }
            case ("contract", "terminate"):
                {
                    if (rec.Status != "Active") return "Only an active contract can be terminated.";
                    if (note == null) return "Write why the contract is terminated.";
                    var open = (await _db.ErpRecords.Where(x => x.TenantId == tenantId && x.Module == "ctr" && x.Kind == "obligation" && x.Status == "Open").ToListAsync()).Where(x => FinJson.S(FinJson.Obj(x.Data), "contract") == rec.Code).ToList();
                    foreach (var o in open) { o.Status = "Cancelled"; o.UpdatedAt = now; }
                    rec.Status = "Terminated"; rec.Data = FinJson.WithValues(rec.Data, new() { ["terminatedReason"] = note, ["terminatedAt"] = now, ["terminatedBy"] = Username });
                    return null;
                }
            case ("obligation", "complete"):
                if (rec.Status != "Open") return "Only an open obligation can be completed.";
                rec.Status = "Done"; rec.Data = FinJson.WithValues(rec.Data, new() { ["completedAt"] = now, ["completedBy"] = Username, ["result"] = note ?? "" });
                return null;
            case ("obligation", "cancel"):
                if (rec.Status != "Open") return "Only an open obligation can be cancelled.";
                if (note == null) return "Write why the obligation is cancelled.";
                rec.Status = "Cancelled"; rec.Data = FinJson.WithValues(rec.Data, new() { ["cancelReason"] = note });
                return null;
        }
        return "404";
    }

    private void CtrSummary(SummaryDto s, List<(ErpRecord r, JsonElement d)> all, DateTime today)
    {
        IEnumerable<(ErpRecord r, JsonElement d)> Kd(string k) => all.Where(x => x.r.Kind == k);
        var con = Kd("contract").ToList(); var act = con.Where(x => x.r.Status == "Active").ToList(); var ob = Kd("obligation").Where(x => x.r.Status == "Open").ToList();
        DateTime End(JsonElement d) => BizDate(FinJson.S(d, "endDate"), out var e) ? e.Date : DateTime.MaxValue;
        DateTime Due(JsonElement d) => BizDate(FinJson.S(d, "dueDate"), out var e) ? e.Date : DateTime.MaxValue;
        s.Kpis.AddRange(new[] { K("active", act.Count), K("value", R2(act.Sum(x => FinJson.D(x.d, "value"))), "m"),
            K("expiring", act.Count(x => End(x.d) >= today.Date && End(x.d) <= today.Date.AddDays(60))), K("expired", act.Count(x => End(x.d) < today.Date) + con.Count(x => x.r.Status == "Expired")),
            K("review", con.Count(x => x.r.Status == "InReview")), K("obligations", ob.Count), K("obligationsOverdue", ob.Count(x => Due(x.d) < today.Date)) });
        s.Lists.Add(S("byStatus", con.GroupBy(x => x.r.Status ?? "").Select(g => (g.Key, (decimal)g.Count()))));
        s.Lists.Add(S("byType", act.GroupBy(x => FinJson.S(x.d, "type")).Select(g => (g.Key == "" ? "Other" : g.Key, g.Sum(x => FinJson.D(x.d, "value"))))));
        s.Lists.Add(S("expiringSoon", act.Where(x => End(x.d) <= today.Date.AddDays(90)).OrderBy(x => End(x.d)).Take(8).Select(x => ((x.r.Code ?? "") + " · " + FinJson.S(x.d, "party"), (decimal)(End(x.d) - today.Date).Days))));
    }
}
