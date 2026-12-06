using System.Globalization;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using WorkflowEngine.Api.Models;
using WorkflowEngine.Api.Services;

namespace WorkflowEngine.Api.Controllers;

/// <summary>
/// Treasury (SAP Treasury / cash management): the cash position, an 8-week cash forecast and the bank facilities.
///   facility : a loan, overdraft, guarantee or letter of credit with a limit, the amount drawn and a maturity date (Active -> Closed)
///   cashline : a manual forecast line (a tax payment, a grant, a dividend ...) that is added to the forecast until it is realised or cancelled
/// The forecast adds the bank balance, receivables due, approved supplier invoices due, planned cash lines and facilities maturing.
/// </summary>
public partial class ModulesController
{
    private static bool IsTrs(string module) => module == "trs";

    private Task<string?> ValidateTrs(string kind, JsonElement d)
    {
        string? err = null;
        switch (kind)
        {
            case "facility":
                if (FinJson.D(d, "limit") <= 0) err = "The facility limit must be above zero.";
                else if (!BizDate(FinJson.S(d, "startDate"), out var s) || !BizDate(FinJson.S(d, "maturityDate"), out var m)) err = "Enter a valid start and maturity date.";
                else if (m.Date < s.Date) err = "The maturity date is before the start date.";
                else if (FinJson.D(d, "rate") < 0 || FinJson.D(d, "rate") > 100) err = "The interest rate must be between 0 and 100.";
                break;
            case "cashline":
                if (!BizDate(FinJson.S(d, "date"), out _)) err = "Enter a valid date.";
                else if (FinJson.S(d, "direction") is not ("In" or "Out")) err = "Choose In or Out.";
                else if (FinJson.D(d, "amount") <= 0) err = "The amount must be above zero.";
                break;
        }
        return Task.FromResult(err);
    }

    private string? ActTrs(string kind, string op, ErpRecord rec, JsonElement d, BizActDto b, string? note, DateTime now)
    {
        switch (kind, op)
        {
            case ("facility", "draw"):
                {
                    if (rec.Status != "Active") return "The facility is closed.";
                    var amt = b.Amount ?? 0; if (amt <= 0) return "Enter the amount drawn.";
                    var drawn = FinJson.D(d, "drawn"); var lim = FinJson.D(d, "limit");
                    if (BizDate(FinJson.S(d, "maturityDate"), out var m) && m.Date < ClientClock.Today.Date) return "The facility has matured.";
                    if (drawn + amt > lim) return $"Drawing {amt:0.##} would exceed the limit: drawn {drawn:0.##} of {lim:0.##}.";
                    rec.Data = FinJson.WithValues(rec.Data, new() { ["drawn"] = Math.Round(drawn + amt, 2), ["lastDrawAt"] = now });
                    return null;
                }
            case ("facility", "repay"):
                {
                    if (rec.Status != "Active") return "The facility is closed.";
                    var amt = b.Amount ?? 0; if (amt <= 0) return "Enter the amount repaid.";
                    var drawn = FinJson.D(d, "drawn");
                    if (amt > drawn) return $"Only {drawn:0.##} is drawn.";
                    rec.Data = FinJson.WithValues(rec.Data, new() { ["drawn"] = Math.Round(drawn - amt, 2), ["lastRepayAt"] = now });
                    return null;
                }
            case ("facility", "close"):
                if (rec.Status != "Active") return "The facility is already closed.";
                if (FinJson.D(d, "drawn") > 0) return "Repay the drawn amount before closing the facility.";
                rec.Status = "Closed"; rec.Data = FinJson.WithValues(rec.Data, new() { ["closedAt"] = now, ["closedBy"] = Username });
                return null;
            case ("cashline", "realize"):
                if (rec.Status != "Planned") return "Only a planned line can be realised.";
                rec.Status = "Realized"; rec.Data = FinJson.WithValues(rec.Data, new() { ["realizedAt"] = now, ["realizedBy"] = Username });
                return null;
            case ("cashline", "cancel"):
                if (rec.Status != "Planned") return "Only a planned line can be cancelled.";
                if (note == null) return "Write why the line is cancelled.";
                rec.Status = "Cancelled"; rec.Data = FinJson.WithValues(rec.Data, new() { ["cancelReason"] = note });
                return null;
        }
        return "404";
    }

    private async Task TrsSummary(string tenantId, SummaryDto s, List<(ErpRecord r, JsonElement d)> all, DateTime today, string? company)
    {
        var fin = await _db.FinRecords.AsNoTracking().Where(x => x.TenantId == tenantId).ToListAsync();
        if (!string.IsNullOrWhiteSpace(company) && company != "ALL") fin = fin.Where(x => x.Company == company || string.IsNullOrEmpty(x.Company)).ToList();
        var t0 = today.Date;
        // cash position: opening balance + bank transactions, in the base currency
        var txns = fin.Where(x => x.Kind == "banktxn").Select(x => FinJson.Obj(x.Data)).ToList();
        decimal cash = 0;
        foreach (var bk in fin.Where(x => x.Kind == "bankaccount" && x.Status != "Inactive"))
        {
            var d = FinJson.Obj(bk.Data);
            cash += (FinJson.D(d, "openingBalance") + txns.Where(t => FinJson.S(t, "account") == bk.Code).Sum(t => FinJson.D(t, "amount"))) * FinJson.Rate(d);
        }
        const int Weeks = 8;
        var inflow = new decimal[Weeks]; var outflow = new decimal[Weeks];
        void Put(DateTime due, decimal amt, bool isIn)
        {
            var w = due.Date <= t0 ? 0 : (int)((due.Date - t0).Days / 7);
            if (w >= Weeks) return;
            if (isIn) inflow[w] += amt; else outflow[w] += amt;
        }
        foreach (var x in fin.Where(x => x.Kind == "arinvoice" && x.Status == "Issued")) { var d = FinJson.Obj(x.Data); var o = CredOpen(d); if (o > 0) Put(CredDue(d, t0), o, true); }
        foreach (var x in fin.Where(x => x.Kind == "apinvoice" && x.Status is "Approved" or "Submitted")) { var d = FinJson.Obj(x.Data); var o = CredOpen(d); if (o > 0 && FinJson.S(d, "paymentRun") == "") Put(CredDue(d, t0), o, false); }
        foreach (var x in all.Where(x => x.r.Kind == "cashline" && x.r.Status == "Planned"))
            if (BizDate(FinJson.S(x.d, "date"), out var dt)) Put(dt, FinJson.D(x.d, "amount"), FinJson.S(x.d, "direction") == "In");
        var fac = all.Where(x => x.r.Kind == "facility" && x.r.Status == "Active").ToList();
        foreach (var x in fac) if (FinJson.D(x.d, "drawn") > 0 && BizDate(FinJson.S(x.d, "maturityDate"), out var mt)) Put(mt, FinJson.D(x.d, "drawn"), false);

        var weekly = new List<(string, decimal)>(); var running = new List<(string, decimal)>(); var bal = cash; var low = cash;
        for (var w = 0; w < Weeks; w++)
        {
            var label = "W" + (w + 1) + " " + t0.AddDays(7 * w).ToString("dd/MM", CultureInfo.InvariantCulture);
            weekly.Add((label, inflow[w] - outflow[w])); bal += inflow[w] - outflow[w]; running.Add((label, bal)); if (bal < low) low = bal;
        }
        var in30 = inflow.Take(4).Sum(); var out30 = outflow.Take(4).Sum();
        s.Kpis.AddRange(new[] { K("cash", R2(cash), "m"), K("in30", R2(in30), "m"), K("out30", R2(out30), "m"), K("net30", R2(in30 - out30), "m"), K("lowest", R2(low), "m"),
            K("drawn", R2(fac.Sum(x => FinJson.D(x.d, "drawn"))), "m"), K("headroom", R2(fac.Sum(x => FinJson.D(x.d, "limit") - FinJson.D(x.d, "drawn"))), "m"),
            K("maturing90", fac.Count(x => FinJson.D(x.d, "drawn") > 0 && BizDate(FinJson.S(x.d, "maturityDate"), out var m) && m.Date <= t0.AddDays(90))) });
        s.Lists.Add(S("weeklyNet", weekly)); s.Lists.Add(S("runningBalance", running));
        s.Lists.Add(S("facilitiesByType", fac.GroupBy(x => FinJson.S(x.d, "type")).Select(g => (g.Key == "" ? "Other" : g.Key, g.Sum(x => FinJson.D(x.d, "drawn"))))));
    }
}
