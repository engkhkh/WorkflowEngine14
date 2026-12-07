using System.Globalization;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using WorkflowEngine.Api.Models;
using WorkflowEngine.Api.Services;

namespace WorkflowEngine.Api.Controllers;

/// <summary>
/// Sustainability / carbon accounting (SAP Sustainability Footprint Management, Oracle ESG), on the ERP record table.
///   factor   : an emission factor (kg CO2e per unit of electricity, fuel, travel, waste ...)
///   activity : consumption recorded against a factor; the emissions are worked out on save (Draft -> Verified)
///   target   : a reduction target against a baseline year (Active -> Achieved / Missed)
/// </summary>
public partial class ModulesController
{
    private static bool IsEsg(string module) => module == "esg";

    private async Task<string?> ValidateEsg(string tenantId, string kind, ErpRecord r, JsonElement d)
    {
        switch (kind)
        {
            case "factor":
                if (FinJson.D(d, "kgPerUnit") <= 0) return "The emission factor must be above zero (kg CO2e per unit).";
                break;
            case "activity":
                {
                    if (!BizDate(FinJson.S(d, "date"), out var dt)) return "Enter a valid date.";
                    if (dt.Date > ClientClock.Today.Date) return "The date can't be in the future.";
                    if (FinJson.D(d, "quantity") <= 0) return "The quantity must be above zero.";
                    var f = await BizByCode(tenantId, "esg", "factor", FinJson.S(d, "factor"));
                    if (f == null) return $"Emission factor {FinJson.S(d, "factor")} doesn't exist.";
                    if (f.Status != "Active") return "That emission factor is inactive.";
                    var fd = FinJson.Obj(f.Data);
                    r.Data = FinJson.WithValues(r.Data, new() { ["emissionsKg"] = Math.Round(FinJson.D(d, "quantity") * FinJson.D(fd, "kgPerUnit"), 2), ["category"] = FinJson.S(fd, "category"), ["unit"] = FinJson.S(fd, "unit") });
                    break;
                }
            case "target":
                {
                    var by = (int)FinJson.D(d, "baselineYear"); var ty = (int)FinJson.D(d, "targetYear"); var pct = FinJson.D(d, "reductionPct");
                    if (by < 2000 || by > ClientClock.Today.Year) return "Enter a valid baseline year.";
                    if (ty <= by) return "The target year must be after the baseline year.";
                    if (FinJson.D(d, "baselineTonnes") <= 0) return "Enter the baseline emissions in tonnes CO2e.";
                    if (pct <= 0 || pct > 100) return "The reduction must be between 0 and 100 percent.";
                    break;
                }
        }
        return null;
    }

    private string? ActEsg(string kind, string op, ErpRecord rec, JsonElement d, string? note, DateTime now)
    {
        switch (kind, op)
        {
            case ("activity", "verify"):
                if (rec.Status != "Draft") return "Only a draft activity can be verified.";
                if (string.Equals(rec.CreatedBy, Username, StringComparison.OrdinalIgnoreCase)) return "The person who entered an activity can't verify it.";
                rec.Status = "Verified"; rec.Data = FinJson.WithValues(rec.Data, new() { ["verifiedBy"] = Username, ["verifiedAt"] = now });
                return null;
            case ("target", "achieve"):
                if (rec.Status != "Active") return "This target is already closed.";
                rec.Status = "Achieved"; rec.Data = FinJson.WithValues(rec.Data, new() { ["closedAt"] = now, ["closedBy"] = Username, ["closeNote"] = note ?? "" });
                return null;
            case ("target", "miss"):
                if (rec.Status != "Active") return "This target is already closed.";
                if (note == null) return "Write why the target was missed.";
                rec.Status = "Missed"; rec.Data = FinJson.WithValues(rec.Data, new() { ["closedAt"] = now, ["closedBy"] = Username, ["closeNote"] = note });
                return null;
        }
        return "404";
    }

    private void EsgSummary(SummaryDto s, List<(ErpRecord r, JsonElement d)> all, DateTime today)
    {
        var acts = all.Where(x => x.r.Kind == "activity").Select(x => (x.r, x.d, dt: BizDate(FinJson.S(x.d, "date"), out var t) ? t.Date : DateTime.MinValue)).Where(x => x.dt != DateTime.MinValue).ToList();
        decimal T(IEnumerable<(ErpRecord r, JsonElement d, DateTime dt)> q) => q.Sum(x => FinJson.D(x.d, "emissionsKg")) / 1000m;
        var year = acts.Where(x => x.dt.Year == today.Year).ToList(); var month = year.Where(x => x.dt.Month == today.Month).ToList();
        var targets = all.Where(x => x.r.Kind == "target" && x.r.Status == "Active").ToList();
        s.Kpis.AddRange(new[] { K("ytd", R2(T(year)), "n"), K("month", R2(T(month)), "n"), K("verifiedPct", year.Count == 0 ? 0 : R2(100m * year.Count(x => x.r.Status == "Verified") / year.Count), "p"),
            K("toVerify", acts.Count(x => x.r.Status == "Draft")), K("targets", targets.Count), K("factors", all.Count(x => x.r.Kind == "factor" && x.r.Status == "Active")) });
        s.Lists.Add(S("byCategory", year.GroupBy(x => FinJson.S(x.d, "category")).Select(g => (g.Key == "" ? "Other" : g.Key, T(g)))));
        s.Lists.Add(S("byMonth", Enumerable.Range(0, 12).Select(i => today.AddMonths(-11 + i)).Select(m => (m.ToString("yyyy-MM", CultureInfo.InvariantCulture), T(acts.Where(x => x.dt.Year == m.Year && x.dt.Month == m.Month))))));
        // progress against each active target: this year's tonnes as a percentage of the allowed level in the target year
        s.Lists.Add(S("targetProgress", targets.Select(x =>
        {
            var allowed = FinJson.D(x.d, "baselineTonnes") * (1 - FinJson.D(x.d, "reductionPct") / 100m);
            return ((x.r.Code ?? "") + " · " + FinJson.S(x.d, "title"), allowed <= 0 ? 0 : 100m * T(year) / allowed);
        })));
    }
}
