using MediaBrowser.Common.Api;
using MediaBrowser.Controller.Library;
using MediaBrowser.Model.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;

namespace TagCleaner;

[ApiController]
[Authorize(Policy = Policies.RequiresElevation)]
[Route("MetadataManager/admin/v040")]
public sealed class Controller(ILibraryManager library, IUserManager users, ITaskManager tasks, ILogger<Controller> logger) : ControllerBase
{
    private readonly Cleaner _cleaner = new(library, users, logger);

    private async Task<IActionResult> Run(Func<object?> action, bool gated = true)
    {
        if (gated && !await Cleaner.Gate.WaitAsync(0))
            return Conflict(new { message = "Une opération de nettoyage est déjà en cours." });
        try { return new JsonResult(action(), Cleaner.ApiJson); }
        catch (InvalidOperationException ex) { return Conflict(new { message = ex.Message }); }
        catch (FileNotFoundException) { return NotFound(new { message = "Sauvegarde ou opération introuvable." }); }
        catch (Exception ex)
        {
            logger.LogError(ex, "Library Quality admin operation failed");
            return StatusCode(500, new { message = "Échec de l’opération. Consulte le journal Jellyfin et l’historique des sauvegardes." });
        }
        finally { if (gated) Cleaner.Gate.Release(); }
    }

    private Task<IActionResult> Start(string kind, Func<JobProgress, CancellationToken, Task<object>> work) =>
        Run(() => Jobs.Start(kind, work, ex => logger.LogError(ex, "Library Quality background operation {Kind} failed", kind)), false);

    [HttpGet("settings")] public Task<IActionResult> GetSettings() => Run(() => _cleaner.Settings(), false);
    [HttpPost("settings")] public Task<IActionResult> SaveSettings([FromBody] SettingsDto settings) =>
        Run(() =>
        {
            // A cached 0.1.x page must never silently erase the new scope or alias rules.
            if (settings.Aliases is null || settings.Scope is null || settings.Schedules is null || settings.LockPolicies is null)
                throw new InvalidOperationException("Actualise la page Library Quality (Ctrl+F5) avant d'enregistrer.");
            return _cleaner.Save(settings);
        });
    [HttpGet("lock-schema")] public Task<IActionResult> LockSchema() => Run(() => LockRules.Schema(), false);
    [HttpGet("libraries")] public Task<IActionResult> Libraries() => Run(() => _cleaner.Libraries(), false);
    [HttpGet("configuration/export")] public Task<IActionResult> ExportConfig() => Run(() => _cleaner.ExportConfig());
    [HttpPost("configuration/import")]
    [RequestSizeLimit(64 * 1024 * 1024)]
    public Task<IActionResult> ImportConfig([FromBody] ConfigTransfer transfer) => Run(() => _cleaner.ImportConfig(transfer));

    [HttpGet("jobs/current")] public Task<IActionResult> CurrentJob() => Run(() => new { job = Jobs.Current() }, false);
    [HttpPost("jobs/inventory")] public Task<IActionResult> Inventory() =>
        Start("inventory", (progress, ct) => Task.FromResult<object>(_cleaner.GetInventory(ct, progress)));
    [HttpPost("jobs/tag-media")] public Task<IActionResult> TagMedia([FromBody] TagMediaRequest request) =>
        Start("tagMedia", (progress,ct) => Task.FromResult<object>(_cleaner.TagMedia(request.Tag,ct,progress)));
    [HttpPost("jobs/preview")] public Task<IActionResult> Preview() =>
        Start("preview", (progress, ct) => Task.FromResult<object>(_cleaner.Preview(_cleaner.Settings(), ct, progress)));
    [HttpPost("jobs/preview/{rule}")] public Task<IActionResult> PreviewMaintenance(string rule) =>
        Start("preview", (progress, ct) => Task.FromResult<object>(_cleaner.PreviewRule(rule, _cleaner.Settings(), ct, progress)));
    [HttpPost("jobs/batch/preview")] public Task<IActionResult> BatchPreview([FromBody] BatchRequest request) =>
        Start("batchPreview", (progress, ct) => Task.FromResult<object>(_cleaner.PreviewBatch(request.Rules, _cleaner.Settings(), ct, progress)));
    [HttpPost("jobs/batch/apply")] public Task<IActionResult> BatchApply([FromBody] BatchRequest request) =>
        Start("batchApply", async (progress, ct) => await _cleaner.ApplyBatch(request, progress, ct));
    [HttpPost("jobs/apply")] public Task<IActionResult> Apply([FromBody] ApplyRequest request) =>
        Start("apply", async (progress, ct) => await _cleaner.Apply(request.Token, false, progress, ct, request.Rule));
    [HttpPost("jobs/restore/{id:guid}")] public Task<IActionResult> Restore(Guid id) =>
        Start("restore", async (progress, ct) => await _cleaner.Restore(id, ct, progress));
    [HttpPost("jobs/{id:guid}/cancel")] public Task<IActionResult> Cancel(Guid id) => Run(() => Jobs.Cancel(id), false);
    [HttpGet("jobs/{id:guid}/result")] public Task<IActionResult> Result(Guid id) => Run(() => Jobs.Result(id), false);

    [HttpGet("quality/schema")] public Task<IActionResult> QualitySchema() => Run(() => _cleaner.GetQualitySchema(), false);
    [HttpGet("quality/profiles")] public Task<IActionResult> QualityProfiles() => Run(() => _cleaner.GetQualityProfiles());
    [HttpPost("quality/profiles")] public Task<IActionResult> SaveQualityProfiles([FromBody] QualityProfile[] profiles) => Run(() => _cleaner.SaveQualityProfiles(profiles));
    [HttpGet("quality/latest")] public Task<IActionResult> QualityLatest() => Run(() => new { report = _cleaner.LatestQuality(), startupEnabled = Plugin.Instance!.Configuration.QualityStartupEnabled });
    [HttpPost("quality/startup")] public Task<IActionResult> QualityStartup([FromBody] bool enabled) => Run(() =>
    {
        var plugin = Plugin.Instance!;
        var config = plugin.Configuration;
        config.QualityStartupEnabled = enabled;
        plugin.UpdateConfiguration(config);
        return new { startupEnabled = enabled };
    });
    [HttpPost("quality/ignore")] public Task<IActionResult> QualityIgnore([FromBody] QualityIgnoreRequest request) => Run(() => _cleaner.IgnoreQuality(request));
    [HttpPost("quality/ignore-batch")] public Task<IActionResult> QualityIgnoreBatch([FromBody] QualityIgnoreRequest[] requests) => Run(() => _cleaner.IgnoreQualityBatch(requests));
    [HttpPost("quality/prune-ignores")] public Task<IActionResult> PruneQualityIgnores() => Run(() => new { deleted = _cleaner.PruneQualityIgnores() });
    [HttpPost("jobs/quality")] public Task<IActionResult> Quality() => Start("quality", (progress,ct) => Task.FromResult<object>(_cleaner.ScanQuality(ct,progress)));

    [HttpGet("history")] public Task<IActionResult> History() => Run(() => _cleaner.History());
    [HttpGet("backups/{id:guid}")] public Task<IActionResult> Backup(Guid id) => Run(() => _cleaner.ExportBackup(id));
    [HttpPost("backups/import")]
    [RequestSizeLimit(64 * 1024 * 1024)]
    public Task<IActionResult> ImportBackup([FromBody] BackupTransfer transfer) => Run(() => _cleaner.ImportBackup(transfer));
    [HttpPost("backups/{id:guid}/delete")] public Task<IActionResult> Delete(Guid id) =>
        Run(() => { _cleaner.DeleteBackup(id); return new { deleted = true }; });
    [HttpPost("backups/prune")] public Task<IActionResult> Prune() => Run(() => new { deleted = _cleaner.Prune(_cleaner.Settings().RetentionDays) });

    [HttpGet("dashboard")] public Task<IActionResult> Dashboard() => Run(() =>
    {
        var entries = _cleaner.History();
        var cleanup = entries.Where(b => b.Source is "manuel" or "planifié" || b.Source.StartsWith("manuel · ") || b.Source.StartsWith("planifié · ")).ToArray();
        var last = _cleaner.GetLastRun();
        if (last is null && cleanup.FirstOrDefault() is { } b)
            last = new(b.CreatedUtc, b.Source, b.Status, b.Changed ?? 0, b.Skipped ?? 0, b.Failed ?? 0, b.Id);
        return new DashboardResult(last, entries.FirstOrDefault(), entries.Length, entries.Sum(x => x.SizeBytes),
            cleanup.Sum(x => (long)(x.Changed ?? 0)), cleanup.Sum(x => (long)(x.Skipped ?? 0)), cleanup.Sum(x => (long)(x.Failed ?? 0)),
            Schedule(MaintenanceRules.Cleanup), DateTimeOffset.Now, MaintenanceRules.All.ToDictionary(r => r, Schedule));
    }, false);

    private ScheduleInfo Schedule(string rule)
    {
        var enabled = MaintenanceRules.Enabled(_cleaner.Settings(), rule);
        var key = rule switch
        {
            MaintenanceRules.Cleanup => "TagCleanerCleanup",
            MaintenanceRules.LockTags => "MetadataManagerLockTags",
            MaintenanceRules.Studios => "MetadataManagerStudios",
            MaintenanceRules.Propagate => "MetadataManagerPropagate",
            _ => throw new InvalidOperationException("Règle inconnue.")
        };
        var worker = tasks.ScheduledTasks.FirstOrDefault(x => x.ScheduledTask.Key == key);
        var now = DateTime.Now;
        var labels = new List<string>();
        var next = new List<DateTime>();
        bool approx = false;
        foreach (var t in worker?.Triggers ?? [])
        {
            switch (t.Type)
            {
                case TaskTriggerInfoType.DailyTrigger when t.TimeOfDayTicks is long daily && daily >= 0 && daily < TimeSpan.TicksPerDay:
                    var time = TimeSpan.FromTicks(daily);
                    labels.Add("Chaque jour à " + time.ToString(@"hh\:mm"));
                    var d = now.Date.Add(time);
                    next.Add(d > now ? d : d.AddDays(1));
                    break;
                case TaskTriggerInfoType.WeeklyTrigger when t.TimeOfDayTicks is long weekly && weekly >= 0 && weekly < TimeSpan.TicksPerDay && t.DayOfWeek is DayOfWeek day:
                    var wtime = TimeSpan.FromTicks(weekly);
                    var dayName = new System.Globalization.CultureInfo("fr-FR").DateTimeFormat.GetDayName(day);
                    labels.Add("Chaque " + dayName + " à " + wtime.ToString(@"hh\:mm"));
                    var w = now.Date.AddDays(((int)day - (int)now.DayOfWeek + 7) % 7).Add(wtime);
                    next.Add(w > now ? w : w.AddDays(7));
                    break;
                case TaskTriggerInfoType.IntervalTrigger when t.IntervalTicks is long interval && interval > 0:
                    labels.Add("Intervalle : " + TimeSpan.FromTicks(interval).ToString("c"));
                    approx = true;
                    break;
                case TaskTriggerInfoType.StartupTrigger:
                    labels.Add("Au démarrage du serveur");
                    approx = true;
                    break;
                default:
                    labels.Add(t.Type.ToString());
                    approx = true;
                    break;
            }
        }
        return new(enabled, labels.ToArray(), enabled && next.Count > 0 ? next.Min().ToString("dd/MM/yyyy HH:mm") : null,
            approx, worker?.State.ToString(), worker?.CurrentProgress);
    }
}
