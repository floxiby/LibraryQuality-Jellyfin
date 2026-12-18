using System.Security.Cryptography;
using System.Text.Json;
using Jellyfin.Data.Enums;
using Jellyfin.Data;
using Jellyfin.Database.Implementations.Enums;
using Jellyfin.Extensions;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Library;
using MediaBrowser.Model.Entities;
using Microsoft.Extensions.Logging;

namespace TagCleaner;

internal sealed partial class Cleaner
{
    private string BackupFile(Guid id) => Path.Combine(Plugin.BackupPath, id.ToString("N") + ".json");
    private string OutcomeFile(Guid id) => Path.Combine(Plugin.BackupPath, id.ToString("N") + ".outcome.json");
    private string SummaryFile(Guid id) => Path.Combine(Plugin.BackupPath, id.ToString("N") + ".summary.json");
    private string LastRunFile => Path.Combine(Plugin.BackupPath, "last-run.json");

    private static void WriteAtomic<T>(string target, T value, bool overwrite = false)
    {
        var temp = target + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                JsonSerializer.Serialize(stream, value, Json);
                stream.Flush(flushToDisk: true);
            }
            File.Move(temp, target, overwrite);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }

    private void RecordLastRun(LastRun record)
    {
        try
        {
            Directory.CreateDirectory(Plugin.BackupPath);
            WriteAtomic(LastRunFile, record, true);
        }
        catch (Exception ex) { logger.LogError(ex, "Library Quality: unable to save dashboard run status"); }
    }

    internal LastRun? GetLastRun()
    {
        try { return File.Exists(LastRunFile) ? JsonSerializer.Deserialize<LastRun>(File.ReadAllText(LastRunFile), Json) : null; }
        catch (Exception ex) { logger.LogError(ex, "Library Quality: unable to read dashboard run status"); return null; }
    }

    private BackupRecord CreateBackup(Change[] changes, string source)
    {
        Directory.CreateDirectory(Plugin.BackupPath);
        var backup = new BackupRecord(Guid.NewGuid(), DateTimeOffset.UtcNow, source, changes);
        WriteAtomic(BackupFile(backup.Id), backup);
        return backup;
    }

    private RunRecord? ReadOutcome(Guid id)
    {
        var path = OutcomeFile(id);
        return File.Exists(path) ? JsonSerializer.Deserialize<RunRecord>(File.ReadAllText(path), Json) : null;
    }

    internal BackupRecord ReadBackup(Guid id)
    {
        if (!File.Exists(BackupFile(id))) throw new FileNotFoundException("Sauvegarde introuvable.");
        using var stream = File.OpenRead(BackupFile(id));
        var backup = JsonSerializer.Deserialize<BackupRecord>(stream, Json) ?? throw new InvalidDataException("Sauvegarde invalide.");
        if (backup.Id != id || backup.Changes is null || backup.Changes.Any(c => c is null || c.Before is null || c.After is null || !MaintenanceRules.IsFieldValid(c))) throw new InvalidDataException("Sauvegarde invalide.");
        return backup;
    }

    internal BackupTransfer ExportBackup(Guid id) => new(3, ReadBackup(id), ReadOutcome(id));

    internal HistoryEntry ImportBackup(BackupTransfer transfer)
    {
        if (transfer is null || transfer.FormatVersion is not (1 or 2 or 3) || transfer.Backup is null || transfer.Backup.Changes is null)
            throw new InvalidOperationException("Format de sauvegarde Library Quality non reconnu.");
        var source = transfer.Backup;
        if (source.Changes.Length == 0 || source.Changes.Length > 250000)
            throw new InvalidOperationException("La sauvegarde doit contenir entre 1 et 250 000 médias.");
        var ids = new HashSet<Guid>();
        foreach (var c in source.Changes)
        {
            if (c is null || c.Id == Guid.Empty || !ids.Add(c.Id) || !MaintenanceRules.IsMedia(c.Type)
                || c.Name is null || c.Name.Length > 8192 || c.Before is null || c.After is null
                || c.Before.Length > 4096 || c.After.Length > 4096
                || c.Before.Concat(c.After).Any(t => t is null || t.Length > 65536) || !MaintenanceRules.IsFieldValid(c))
                throw new InvalidOperationException("La sauvegarde contient des médias ou des tags invalides.");
        }
        var outcome = transfer.Outcome;
        if (outcome is not null && (outcome.AttemptedIds is null || outcome.AttemptedIds.Distinct().Count() != outcome.AttemptedIds.Length
            || outcome.AttemptedIds.Any(id => !ids.Contains(id)) || outcome.Changed < 0 || outcome.Skipped < 0 || outcome.Failed < 0
            || (long)outcome.Changed + outcome.Skipped + outcome.Failed > source.Changes.Length
            || outcome.Status is not ("terminé" or "terminé avec erreurs" or "interrompu")))
            throw new InvalidOperationException("Le journal de la sauvegarde est invalide.");
        // A new identifier prevents overwriting local rollback records.
        var imported = CreateBackup(source.Changes, "import · " + source.CreatedUtc.ToString("yyyy-MM-dd HH:mm 'UTC'"));
        if (outcome is not null) WriteAtomic(OutcomeFile(imported.Id), outcome);
        return ReadSummary(imported.Id);
    }

    private HistoryEntry ReadSummary(Guid id)
    {
        var backupFile = BackupFile(id);
        var outcomeFile = OutcomeFile(id);
        var summaryFile = SummaryFile(id);
        var backupTime = File.GetLastWriteTimeUtc(backupFile);
        var outcomeTime = File.Exists(outcomeFile) ? File.GetLastWriteTimeUtc(outcomeFile) : DateTime.MinValue;
        if (File.Exists(summaryFile) && File.GetLastWriteTimeUtc(summaryFile) >= backupTime && File.GetLastWriteTimeUtc(summaryFile) >= outcomeTime)
        {
            try
            {
                var cached = JsonSerializer.Deserialize<HistoryEntry>(File.ReadAllText(summaryFile), Json);
                if (cached?.Id == id) return cached;
            }
            catch (Exception ex) { logger.LogWarning(ex, "Library Quality: invalid cached summary {Id}", id); }
        }
        var b = ReadBackup(id);
        var o = ReadOutcome(id);
        var size = new FileInfo(backupFile).Length + (File.Exists(outcomeFile) ? new FileInfo(outcomeFile).Length : 0);
        var summary = new HistoryEntry(b.Id, b.CreatedUtc, b.Source, b.Changes.Length, o?.Status ?? "inconnu / interrompu", o?.Changed, o?.Skipped, o?.Failed, size);
        try { if (o is not null) WriteAtomic(summaryFile, summary, true); }
        catch (Exception ex) { logger.LogWarning(ex, "Library Quality: unable to cache summary {Id}", id); }
        return summary;
    }

    internal HistoryEntry[] History()
    {
        if (!Directory.Exists(Plugin.BackupPath)) return [];
        var result = new List<HistoryEntry>();
        foreach (var file in Directory.EnumerateFiles(Plugin.BackupPath, "*.json"))
        {
            if (!Guid.TryParseExact(Path.GetFileNameWithoutExtension(file), "N", out var id)) continue;
            try { result.Add(ReadSummary(id)); }
            catch (Exception ex) { logger.LogError(ex, "Library Quality: unable to read backup {Id}", id); }
        }
        return result.OrderByDescending(x => x.CreatedUtc).ToArray();
    }

    internal void DeleteBackup(Guid id)
    {
        if (!File.Exists(BackupFile(id))) throw new FileNotFoundException("Sauvegarde introuvable.");
        File.Delete(BackupFile(id));
        File.Delete(OutcomeFile(id));
        File.Delete(SummaryFile(id));
    }

    internal int Prune(int days)
    {
        if (days <= 0) return 0;
        var entries = History();
        var cutoff = DateTimeOffset.UtcNow.AddDays(-days);
        int count = 0;
        // Never automatically delete the newest backup, an interrupted/failed backup,
        // or an imported backup. Such records can be removed only explicitly.
        foreach (var b in entries.Skip(1).Where(b => b.CreatedUtc < cutoff && b.Status == "terminé" && !b.Source.StartsWith("import", StringComparison.Ordinal)
            && !b.Source.StartsWith("manuel · lot ", StringComparison.Ordinal)))
        {
            DeleteBackup(b.Id);
            count++;
        }
        return count;
    }

    internal async Task<OperationResult> Restore(Guid id, CancellationToken ct, IProgress<double>? progress = null)
    {
        var cfg = Settings();
        if (cfg.ScheduledEnabled || cfg.Schedules?.Any == true) throw new InvalidOperationException("Désactive et enregistre d'abord toutes les tâches planifiées.");
        var backup = ReadBackup(id);
        var outcome = ReadOutcome(id);
        var attempted = outcome?.AttemptedIds.ToHashSet();
        var reverse = backup.Changes.Where(c => attempted is null || attempted.Contains(c.Id))
            .Reverse().Select(c => c with { Before = c.After, After = c.Before, RequiresSeries = null, RequiredStudios = null }).ToArray();
        // Do not remove a transferred series studio if a child could not recover its original studios.
        var studioGuards = backup.Changes.Where(c => c.RequiresSeries != null).GroupBy(c => c.RequiresSeries!.Value)
            .ToDictionary(g => g.Key, g => g.ToArray());
        if (progress is JobProgress j) j.Stage("Restauration et sauvegarde");
        return await WriteChanges(reverse, "restauration " + id.ToString("N"), progress, ct, restorationGuards: studioGuards);
    }

}
