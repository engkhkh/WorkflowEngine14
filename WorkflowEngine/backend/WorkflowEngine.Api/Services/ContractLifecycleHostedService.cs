using System.Globalization;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using WorkflowEngine.Api.Controllers;
using WorkflowEngine.Api.Data;

namespace WorkflowEngine.Api.Services;

/// <summary>
/// Daily sweep over active contracts (module ctr) whose end date has passed: a contract flagged auto-renew with a
/// renewal term is extended by that term; any other is marked Expired and its open obligations are left for the
/// contract manager to close. Runs for every tenant as the system user.
/// </summary>
public class ContractLifecycleHostedService : BackgroundService
{
    private readonly IServiceScopeFactory _scopes;
    private readonly ILogger<ContractLifecycleHostedService> _log;
    public ContractLifecycleHostedService(IServiceScopeFactory scopes, ILogger<ContractLifecycleHostedService> log) { _scopes = scopes; _log = log; }

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        try { await Task.Delay(TimeSpan.FromMinutes(2), ct); } catch (TaskCanceledException) { return; }
        while (!ct.IsCancellationRequested)
        {
            try { var n = await Sweep(DateTime.UtcNow.Date, ct); if (n > 0) _log.LogInformation("Contract lifecycle sweep updated {Count} contract(s).", n); }
            catch (Exception ex) { _log.LogError(ex, "Contract lifecycle sweep failed."); }
            try { await Task.Delay(TimeSpan.FromHours(6), ct); } catch (TaskCanceledException) { return; }
        }
    }

    internal async Task<int> Sweep(DateTime today, CancellationToken ct)
    {
        using var scope = _scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<WorkflowDbContext>();
        var rows = await db.ErpRecords.Where(x => x.Module == "ctr" && x.Kind == "contract" && x.Status == "Active").ToListAsync(ct);
        var changed = 0;
        foreach (var r in rows)
        {
            var d = FinJson.Obj(r.Data);
            if (!DateTime.TryParse(FinJson.S(d, "endDate"), CultureInfo.InvariantCulture, DateTimeStyles.None, out var end) || end.Date >= today) continue;
            var months = (int)FinJson.D(d, "termMonths");
            if (FinJson.B(d, "autoRenew") && months > 0)
            {
                var next = end.Date;
                while (next < today) next = next.AddMonths(months);
                r.Data = FinJson.WithValues(r.Data, new() { ["endDate"] = next.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), ["renewals"] = (int)FinJson.D(d, "renewals") + 1, ["renewedAt"] = DateTime.UtcNow, ["renewedBy"] = "system" });
            }
            else
            {
                r.Status = "Expired";
                r.Data = FinJson.WithValues(r.Data, new() { ["expiredAt"] = DateTime.UtcNow });
            }
            r.UpdatedAt = DateTime.UtcNow; changed++;
        }
        if (changed > 0) await db.SaveChangesAsync(ct);
        return changed;
    }
}
