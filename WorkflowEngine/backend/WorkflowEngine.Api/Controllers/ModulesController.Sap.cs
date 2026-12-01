using System.Globalization;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using WorkflowEngine.Api.Models;
using WorkflowEngine.Api.Services;

namespace WorkflowEngine.Api.Controllers;

/// <summary>
/// Three modules SAP has and the platform did not (SAP EHS, SAP GRC, SuccessFactors Learning), on the same record table, branch scoping and privilege checks as the other ERP modules.
///   ehs : Health &amp; safety  incidents (Reported -> Investigating -> ActionPending -> Closed), risk assessments (score = likelihood x impact), permits to work (Requested -> Approved -> Active -> Closed)
///   grc : Risk &amp; compliance  risks (Open -> Mitigating / Accepted -> Closed), controls (a failed test raises a finding), findings (Open -> Remediating -> Closed)
///   lms : Learning  courses, sessions with a seat limit, enrollments (Enrolled -> Completed / Failed / Cancelled; completing sets an expiry from the course validity)
/// The kind rules live in BizK (ModulesController.Biz.cs); validation, actions and the overview are here.
/// </summary>
public partial class ModulesController
{
    private static bool IsSap(string module) => module is "ehs" or "grc" or "lms";

    private static readonly string[] SapLevels = { "Low", "Medium", "High", "Critical" };

    /// <summary>likelihood x impact (1..5 each) -> score 1..25 and a level</summary>
    private static (int score, string level) SapScore(decimal likelihood, decimal impact)
    {
        var s = (int)(likelihood * impact);
        return (s, s <= 4 ? "Low" : s <= 9 ? "Medium" : s <= 16 ? "High" : "Critical");
    }

    private async Task<string?> ValidateSap(string tenantId, string module, string kind, ErpRecord r, JsonElement d)
    {
        var isNew = !await _db.ErpRecords.AnyAsync(x => x.Id == r.Id);
        switch (module, kind)
        {
            case ("ehs", "incident"):
                if (!BizDate(FinJson.S(d, "date"), out var idt)) return "Enter a valid incident date.";
                if (idt.Date > ClientClock.Today.AddDays(1)) return "The incident date can't be in the future.";
                break;
            case ("ehs", "risk"):
            case ("grc", "risk"):
                {
                    var l = FinJson.D(d, "likelihood"); var i = FinJson.D(d, "impact");
                    if (l < 1 || l > 5 || i < 1 || i > 5) return "Likelihood and impact must be between 1 and 5.";
                    var (score, level) = SapScore(l, i);
                    r.Data = FinJson.WithValues(r.Data, new() { ["score"] = score, ["level"] = level });
                    if (FinJson.S(d, "reviewDate") != "" && !BizDate(FinJson.S(d, "reviewDate"), out _)) return "Enter a valid review date.";
                    break;
                }
            case ("ehs", "permit"):
                {
                    if (!BizDate(FinJson.S(d, "validFrom"), out var vf) || !BizDate(FinJson.S(d, "validTo"), out var vt)) return "Enter the valid-from and valid-to dates.";
                    if (vt < vf) return "The permit can't end before it starts.";
                    break;
                }
            case ("grc", "control"):
                if (FinJson.S(d, "lastTested") != "" && !BizDate(FinJson.S(d, "lastTested"), out _)) return "Enter a valid test date.";
                break;
            case ("grc", "finding"):
                if (FinJson.S(d, "dueDate") != "" && !BizDate(FinJson.S(d, "dueDate"), out _)) return "Enter a valid due date.";
                break;
            case ("lms", "session"):
                {
                    if (await BizByCode(tenantId, "lms", "course", FinJson.S(d, "course")) == null) return $"Course {FinJson.S(d, "course")} doesn't exist.";
                    if (!BizDate(FinJson.S(d, "date"), out var sd)) return "Enter a valid session date.";
                    if (FinJson.S(d, "endDate") != "" && (!BizDate(FinJson.S(d, "endDate"), out var ed) || ed < sd)) return "The end date can't be before the start date.";
                    if (FinJson.D(d, "capacity") < 1) return "A session needs at least one seat.";
                    break;
                }
            case ("lms", "enrollment"):
                {
                    var ses = await BizByCode(tenantId, "lms", "session", FinJson.S(d, "session"));
                    if (ses == null) return $"Session {FinJson.S(d, "session")} doesn't exist.";
                    if (!isNew) break;
                    if (ses.Status != "Planned") return "You can only enrol people in a planned session.";
                    var emp = FinJson.S(d, "employee").Trim();
                    var peers = await _db.ErpRecords.AsNoTracking().Where(x => x.TenantId == tenantId && x.Module == "lms" && x.Kind == "enrollment" && x.Id != r.Id && x.Status != "Cancelled").ToListAsync();
                    var same = peers.Where(x => FinJson.S(FinJson.Obj(x.Data), "session") == ses.Code).ToList();
                    if (same.Any(x => string.Equals(FinJson.S(FinJson.Obj(x.Data), "employee").Trim(), emp, StringComparison.OrdinalIgnoreCase))) return $"{emp} is already enrolled in this session.";
                    if (same.Count >= (int)FinJson.D(FinJson.Obj(ses.Data), "capacity")) return "The session is full.";
                    r.Data = FinJson.WithValues(r.Data, new() { ["course"] = FinJson.S(FinJson.Obj(ses.Data), "course") });
                    break;
                }
        }
        return null;
    }

    /// <summary>Runs one action on <paramref name="rec"/> (the caller saves). Returns an error message, or null when it worked.</summary>
    private async Task<string?> ActSap(string tenantId, string kind, string op, ErpRecord rec, JsonElement d, BizActDto b, string? note, DateTime now, string module)
    {
        string St(params string[] s) => string.Join(", ", s);
        switch (module, kind, op)
        {
            // ------------------------------------------------ EHS
            case ("ehs", "incident", "investigate"):
                {
                    if (rec.Status != "Reported") return "Only a reported incident can be investigated.";
                    var user = Clean(b.User); if (user == null) return "Choose who will investigate.";
                    if (!await BizActiveUser(tenantId, user)) return "That person isn't an active user of this workspace.";
                    rec.Status = "Investigating"; rec.Data = FinJson.WithValues(rec.Data, new() { ["owner"] = user, ["investigationStartedAt"] = now });
                    return null;
                }
            case ("ehs", "incident", "actions"):
                if (rec.Status != "Investigating") return "Start the investigation first.";
                if (note == null) return "Write the corrective action.";
                rec.Status = "ActionPending"; rec.Data = FinJson.WithValues(rec.Data, new() { ["correctiveAction"] = note }); return null;
            case ("ehs", "incident", "close"):
                if (rec.Status != "ActionPending") return "Record the corrective action before closing.";
                rec.Status = "Closed"; rec.Data = FinJson.WithValues(rec.Data, new() { ["closedAt"] = now, ["closedBy"] = Username }); return null;
            case ("ehs", "risk", "control"):
            case ("grc", "risk", "mitigate"):
                if (rec.Status != "Open") return "Only an open risk can be moved to mitigation.";
                if (note == null) return "Describe the mitigation.";
                rec.Status = module == "ehs" ? "Controlled" : "Mitigating"; rec.Data = FinJson.WithValues(rec.Data, new() { ["mitigation"] = note }); return null;
            case ("grc", "risk", "accept"):
                if (rec.Status is not ("Open" or "Mitigating")) return "Only an open risk can be accepted.";
                if (note == null) return "Write why the risk is accepted.";
                rec.Status = "Accepted"; rec.Data = FinJson.WithValues(rec.Data, new() { ["acceptedBy"] = Username, ["acceptReason"] = note, ["acceptedAt"] = now }); return null;
            case ("ehs", "risk", "close"):
                if (rec.Status != "Controlled") return "Only a controlled risk can be closed.";
                rec.Status = "Closed"; return null;
            case ("grc", "risk", "close"):
                if (rec.Status is not ("Mitigating" or "Accepted")) return "Only a mitigated or accepted risk can be closed.";
                rec.Status = "Closed"; return null;
            case ("ehs", "permit", "approve"):
                if (rec.Status != "Requested") return "Only a requested permit can be approved.";
                if (rec.CreatedBy == Username) return "You can't approve your own permit.";
                rec.Status = "Approved"; rec.Data = FinJson.WithValues(rec.Data, new() { ["approvedBy"] = Username, ["approvedAt"] = now }); return null;
            case ("ehs", "permit", "reject"):
                if (rec.Status != "Requested") return "Only a requested permit can be rejected.";
                if (note == null) return "Write the reason for rejecting.";
                rec.Status = "Rejected"; rec.Data = FinJson.WithValues(rec.Data, new() { ["rejectReason"] = note }); return null;
            case ("ehs", "permit", "start"):
                {
                    if (rec.Status != "Approved") return "Only an approved permit can be started.";
                    if (BizDate(FinJson.S(d, "validTo"), out var vt) && vt.Date < ClientClock.Today.Date) return "This permit has already expired.";
                    if (BizDate(FinJson.S(d, "validFrom"), out var vf) && vf.Date > ClientClock.Today.Date) return "This permit isn't valid yet.";
                    rec.Status = "Active"; rec.Data = FinJson.WithValues(rec.Data, new() { ["startedAt"] = now }); return null;
                }
            case ("ehs", "permit", "close"):
                if (rec.Status != "Active") return "Only an active permit can be closed.";
                rec.Status = "Closed"; rec.Data = FinJson.WithValues(rec.Data, new() { ["closedAt"] = now, ["closedBy"] = Username, ["closeNote"] = note }); return null;
            // ------------------------------------------------ GRC
            case ("grc", "control", "pass"):
                if (rec.Status != "Active") return "Only an active control can be tested.";
                rec.Data = FinJson.WithValues(rec.Data, new() { ["lastTested"] = now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), ["result"] = "Effective", ["testedBy"] = Username }); return null;
            case ("grc", "control", "fail"):
                {
                    if (rec.Status != "Active") return "Only an active control can be tested.";
                    if (note == null) return "Write what failed.";
                    var lock1 = await NumberingLock.Enter(tenantId + "|erp|grc|finding");
                    try
                    {
                        var fn = await NextCode(tenantId, "grc", "finding", "FND");
                        _db.ErpRecords.Add(new ErpRecord { TenantId = tenantId, Module = "grc", Kind = "finding", Code = fn, Company = rec.Company, Branch = rec.Branch, Status = "Open", Ref = rec.Code, CreatedBy = Username, CreatedAt = now, UpdatedAt = now,
                            Data = J(new() { ["title"] = "Control failed: " + FinJson.S(d, "title"), ["source"] = rec.Code, ["severity"] = "High", ["description"] = note, ["raisedFrom"] = rec.Code }) });
                        rec.Data = FinJson.WithValues(rec.Data, new() { ["lastTested"] = now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), ["result"] = "Ineffective", ["testedBy"] = Username, ["lastFinding"] = fn });
                    }
                    finally { lock1.Dispose(); }
                    return null;
                }
            case ("grc", "finding", "remediate"):
                {
                    if (rec.Status != "Open") return "Only an open finding can be sent for remediation.";
                    var user = Clean(b.User); if (user == null) return "Choose who will fix it.";
                    if (!await BizActiveUser(tenantId, user)) return "That person isn't an active user of this workspace.";
                    rec.Status = "Remediating"; rec.Data = FinJson.WithValues(rec.Data, new() { ["owner"] = user, ["actionPlan"] = note ?? FinJson.S(d, "actionPlan") }); return null;
                }
            case ("grc", "finding", "close"):
                if (rec.Status is not ("Open" or "Remediating")) return "This finding is already closed.";
                if (note == null) return "Write how it was resolved.";
                rec.Status = "Closed"; rec.Data = FinJson.WithValues(rec.Data, new() { ["closedAt"] = now, ["closedBy"] = Username, ["resolution"] = note }); return null;
            // ------------------------------------------------ Learning
            case ("lms", "session", "complete"):
                if (rec.Status != "Planned") return "Only a planned session can be completed.";
                rec.Status = "Done"; rec.Data = FinJson.WithValues(rec.Data, new() { ["completedAt"] = now }); return null;
            case ("lms", "session", "cancel"):
                {
                    if (rec.Status != "Planned") return "Only a planned session can be cancelled.";
                    if (note == null) return "Write the reason for cancelling.";
                    var enr = await _db.ErpRecords.Where(x => x.TenantId == tenantId && x.Module == "lms" && x.Kind == "enrollment" && x.Status == "Enrolled").ToListAsync();
                    foreach (var e in enr.Where(x => FinJson.S(FinJson.Obj(x.Data), "session") == rec.Code)) { e.Status = "Cancelled"; e.UpdatedAt = now; }
                    rec.Status = "Cancelled"; rec.Data = FinJson.WithValues(rec.Data, new() { ["cancelReason"] = note }); return null;
                }
            case ("lms", "enrollment", "complete"):
                {
                    if (rec.Status != "Enrolled") return "Only an enrolled person can complete the course.";
                    var upd = new Dictionary<string, object?> { ["completedAt"] = now, ["completedBy"] = Username };
                    if (b.Amount != null) { if (b.Amount < 0 || b.Amount > 100) return "The score must be between 0 and 100."; upd["score"] = b.Amount; }
                    var course = await BizByCode(tenantId, "lms", "course", FinJson.S(d, "course"));
                    var months = course == null ? 0 : (int)FinJson.D(FinJson.Obj(course.Data), "validityMonths");
                    if (months > 0) upd["expiresAt"] = now.AddMonths(months).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                    rec.Status = "Completed"; rec.Data = FinJson.WithValues(rec.Data, upd); return null;
                }
            case ("lms", "enrollment", "fail"):
                if (rec.Status != "Enrolled") return "Only an enrolled person can be marked as failed.";
                rec.Status = "Failed"; rec.Data = FinJson.WithValues(rec.Data, new() { ["completedAt"] = now, ["completedBy"] = Username, ["note"] = note }); return null;
            case ("lms", "enrollment", "cancel"):
                if (rec.Status != "Enrolled") return "Only an active enrollment can be cancelled.";
                rec.Status = "Cancelled"; rec.Data = FinJson.WithValues(rec.Data, new() { ["cancelReason"] = note }); return null;
        }
        return "404";
    }

    private void SapSummary(SummaryDto s, string module, List<(ErpRecord r, JsonElement d)> all, DateTime today)
    {
        IEnumerable<(ErpRecord r, JsonElement d)> Kd(string k) => all.Where(x => x.r.Kind == k);
        IEnumerable<(string, decimal)> Cnt(string k) => Kd(k).GroupBy(x => x.r.Status ?? "").Select(g => (g.Key, (decimal)g.Count()));
        var now = DateTime.UtcNow; var month = new DateTime(now.Year, now.Month, 1);
        switch (module)
        {
            case "ehs":
                {
                    var inc = Kd("incident").ToList(); var rk = Kd("risk").Where(x => x.r.Status != "Closed").ToList();
                    s.Kpis.AddRange(new[] { K("openIncidents", inc.Count(x => x.r.Status != "Closed")),
                        K("incidentsMonth", inc.Count(x => FinJson.TryDate(x.d, "date", out var dd) && dd >= month)),
                        K("seriousOpen", inc.Count(x => x.r.Status != "Closed" && FinJson.S(x.d, "severity") is "Major" or "Fatal")),
                        K("highRisks", rk.Count(x => FinJson.S(x.d, "level") is "High" or "Critical")),
                        K("permitsPending", Kd("permit").Count(x => x.r.Status == "Requested")), K("permitsActive", Kd("permit").Count(x => x.r.Status == "Active")),
                        K("daysSince", inc.Where(x => FinJson.S(x.d, "severity") is "Major" or "Fatal" && FinJson.TryDate(x.d, "date", out _)).Select(x => { FinJson.TryDate(x.d, "date", out var dd); return (int)(today.Date - dd.Date).TotalDays; }).DefaultIfEmpty(0).Min()) });
                    s.Lists.Add(S("incidentsByStatus", Cnt("incident")));
                    s.Lists.Add(S("incidentsByType", inc.GroupBy(x => FinJson.S(x.d, "type") == "" ? "-" : FinJson.S(x.d, "type")).Select(g => (g.Key, (decimal)g.Count()))));
                    s.Lists.Add(S("risksByLevel", rk.GroupBy(x => FinJson.S(x.d, "level") == "" ? "-" : FinJson.S(x.d, "level")).Select(g => (g.Key, (decimal)g.Count()))));
                    break;
                }
            case "grc":
                {
                    var rk = Kd("risk").Where(x => x.r.Status != "Closed").ToList(); var fn = Kd("finding").ToList(); var soon = today.AddDays(30);
                    s.Kpis.AddRange(new[] { K("openRisks", rk.Count), K("criticalRisks", rk.Count(x => FinJson.S(x.d, "level") is "High" or "Critical")),
                        K("openFindings", fn.Count(x => x.r.Status != "Closed")),
                        K("overdueFindings", fn.Count(x => x.r.Status != "Closed" && FinJson.TryDate(x.d, "dueDate", out var du) && du.Date < today.Date)),
                        K("controls", Kd("control").Count(x => x.r.Status == "Active")),
                        K("ineffective", Kd("control").Count(x => x.r.Status == "Active" && FinJson.S(x.d, "result") == "Ineffective")),
                        K("reviewDue", rk.Count(x => FinJson.TryDate(x.d, "reviewDate", out var rd) && rd.Date <= soon)) });
                    s.Lists.Add(S("risksByLevel", rk.GroupBy(x => FinJson.S(x.d, "level") == "" ? "-" : FinJson.S(x.d, "level")).Select(g => (g.Key, (decimal)g.Count()))));
                    s.Lists.Add(S("risksByCategory", rk.GroupBy(x => FinJson.S(x.d, "category") == "" ? "-" : FinJson.S(x.d, "category")).Select(g => (g.Key, (decimal)g.Count()))));
                    s.Lists.Add(S("findingsByStatus", Cnt("finding")));
                    break;
                }
            case "lms":
                {
                    var en = Kd("enrollment").ToList(); var done = en.Where(x => x.r.Status is "Completed" or "Failed").ToList();
                    var soon = today.AddDays(60);
                    s.Kpis.AddRange(new[] { K("courses", Kd("course").Count(x => x.r.Status == "Active")),
                        K("upcoming", Kd("session").Count(x => x.r.Status == "Planned" && FinJson.TryDate(x.d, "date", out var sd) && sd.Date >= today.Date)),
                        K("enrolled", en.Count(x => x.r.Status == "Enrolled")),
                        K("completedMonth", en.Count(x => x.r.Status == "Completed" && FinJson.TryDate(x.d, "completedAt", out var ca) && ca >= month)),
                        K("passRate", done.Count == 0 ? 100 : Math.Round(100m * done.Count(x => x.r.Status == "Completed") / done.Count, 1), "p"),
                        K("expiring", en.Count(x => x.r.Status == "Completed" && FinJson.TryDate(x.d, "expiresAt", out var ex) && ex.Date <= soon)) });
                    s.Lists.Add(S("enrollmentsByStatus", Cnt("enrollment")));
                    s.Lists.Add(S("completionsByCourse", en.Where(x => x.r.Status == "Completed").GroupBy(x => FinJson.S(x.d, "course")).Select(g => (g.Key, (decimal)g.Count())).OrderByDescending(x => x.Item2).Take(8)));
                    break;
                }
        }
    }
}
