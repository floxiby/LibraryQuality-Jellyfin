using System.Security.Cryptography;
using System.Text.Json;
using Jellyfin.Data.Enums;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Model.Entities;
using Microsoft.Extensions.Logging;

namespace TagCleaner;

internal sealed partial class Cleaner
{
    internal BatchPreviewResult PreviewBatch(string[]? requested, SettingsDto config, CancellationToken ct, IProgress<double>? progress = null)
    {
        // Always execute cleanup, studios, propagation, then locks. Never use concurrent writes.
        var order = new[] { MaintenanceRules.Cleanup, MaintenanceRules.Studios, MaintenanceRules.Propagate, MaintenanceRules.LockTags };
        if (requested is null || requested.Length == 0 || requested.Length > order.Length
            || requested.Distinct(StringComparer.Ordinal).Count() != requested.Length || requested.Any(r => !order.Contains(r)))
            throw new InvalidOperationException("Sélectionne une ou plusieurs règles de maintenance valides.");
        var rules = order.Where(requested.Contains).ToArray();
        var plans = new List<PreviewResult>();
        Dictionary<Guid, Change>? cleanup = null;
        for (int i = 0; i < rules.Length; i++)
        {
            ct.ThrowIfCancellationRequested();
            var rule = rules[i];
            var plan = PreviewRule(rule, config, ct, new MappedProgress(progress, i*100.0/rules.Length, 100.0/rules.Length));
            if (rule == MaintenanceRules.Cleanup) cleanup = plan.Changes.ToDictionary(c => c.Id);
            if (rule == MaintenanceRules.Propagate && cleanup is not null)
            {
                var projected = new List<Change>();
                var accessTags = AccessTags();
                foreach (var c in plan.Changes)
                {
                    if (!cleanup.TryGetValue(c.Id, out var previous)) { projected.Add(c);continue; }
                    // Project cleanup's after-state without changing actual Jellyfin objects. Propagation only adds tags.
                    var added = c.After.Skip(c.Before.Length);
                    var known = previous.After.ToHashSet(StringComparer.OrdinalIgnoreCase);
                    var after = previous.After.Concat(added.Where(known.Add)).ToArray();
                    if (!previous.After.SequenceEqual(after)) projected.Add(c with { Before = previous.After, After = after });
                }
                var conflicts = projected.SelectMany(c => Conflicts(c, accessTags)).Distinct(StringComparer.OrdinalIgnoreCase)
                    .Order(StringComparer.OrdinalIgnoreCase).ToArray();
                plan = plan with { Changes = projected.ToArray(), ChangedItems = projected.Count, AccessRuleConflicts = conflicts };
            }
            plans.Add(plan);
        }
        var all = plans.SelectMany(p => p.Changes).ToArray();
        var protectedTags = AccessTags();
        var access = all.SelectMany(c => Conflicts(c, protectedTags)).Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase).ToArray();
        using var sha = SHA256.Create();
        using (var stream = new CryptoStream(Stream.Null, sha, CryptoStreamMode.Write, leaveOpen:true))
        {
            JsonSerializer.Serialize(stream, new { Rules = rules, Plans = plans }, Json);
            stream.FlushFinalBlock();
        }
        return new(Convert.ToHexString(sha.Hash!), rules, plans.ToArray(), all.Select(c => c.Id).Distinct().Count(), all.Length, access);
    }

    internal async Task<BatchResult> ApplyBatch(BatchRequest request, IProgress<double>? progress, CancellationToken ct)
    {
        var config = Settings();
        var plan = PreviewBatch(request.Rules, config, ct, new MappedProgress(progress, 0, 30));
        if (string.IsNullOrEmpty(request.Token) || request.Token != plan.Token)
            throw new InvalidOperationException("La bibliothèque, les règles ou le périmètre ont changé. Relance la simulation groupée.");
        if (plan.AccessRuleConflicts.Length != 0)
            throw new InvalidOperationException("Lot bloqué : tags de contrôle d'accès concernés : " + string.Join(", ", plan.AccessRuleConflicts));
        var batchId = Guid.NewGuid().ToString("N");
        var results = new List<BatchRuleResult>();
        int changed = 0, skipped = 0, failed = 0; Guid? lastBackup = null;
        bool stop = false;
        try
        {
            for (int i = 0; i < plan.Plans.Length; i++)
            {
                ct.ThrowIfCancellationRequested();
                var p = plan.Plans[i];
                if (stop) { results.Add(new(p.Rule,"non exécutée",null));continue; }
                if (progress is JobProgress j) j.Stage(MaintenanceRules.Title(p.Rule), 30 + 70.0*i/plan.Plans.Length);
                var scope = p.Rule == MaintenanceRules.Cleanup ? ValidateScope(config.Scope) : null;
                try
                {
                    // After cleanup has written its changes, ensure propagation's real plan matches its projected one.
                    // A scan/refreshed source or skipped cleanup cannot introduce unreviewed additions to a batch.
                    if (p.Rule == MaintenanceRules.Propagate && plan.Rules.Contains(MaintenanceRules.Cleanup))
                    {
                        var actual = PreviewRule(p.Rule,config,ct);
                        if (!JsonSerializer.SerializeToUtf8Bytes(actual.Changes,Json).AsSpan()
                            .SequenceEqual(JsonSerializer.SerializeToUtf8Bytes(p.Changes,Json))
                            || actual.AccessRuleConflicts.Length != 0)
                            throw new InvalidOperationException("La propagation ne correspond plus à la simulation groupée. Relance une simulation.");
                    }
                    var r = await WriteChanges(p.Changes, "manuel · lot " + batchId + " · " + MaintenanceRules.Title(p.Rule),
                        new MappedProgress(progress,30+70.0*i/plan.Plans.Length,70.0/plan.Plans.Length),ct,scope);
                    changed += r.Changed; skipped += r.Skipped; failed += r.Failed; lastBackup = r.BackupId ?? lastBackup;
                    stop = r.Failed > 0; // a failure stops subsequent rules; skipped items are explicitly reported.
                    results.Add(new(p.Rule,stop ? "terminée avec erreurs" : "terminée",r));
                }
                catch (OperationCanceledException) { throw; }
                catch (Exception ex)
                {
                    logger.LogError(ex,"Library Quality: batch {Batch} rule {Rule} stopped",batchId,p.Rule);
                    results.Add(new(p.Rule,"échec",null,ex is InvalidOperationException ? ex.Message : "Consulte les sauvegardes et les journaux Jellyfin."));
                    failed++;stop=true;
                }
            }
            progress?.Report(100);
            RecordLastRun(new(DateTimeOffset.UtcNow,"manuel · lot " + batchId,failed > 0 ? "terminé avec erreurs" : "terminé",changed,skipped,failed,lastBackup));
            // Do not prune within a batch: all rule journals are needed for reverse-order rollback.
            return new(batchId,results.ToArray(),changed,skipped,failed);
        }
        catch (OperationCanceledException)
        {
            RecordLastRun(new(DateTimeOffset.UtcNow,"manuel · lot "+batchId,"annulé",changed,skipped,failed,lastBackup));
            throw;
        }
    }

    private static bool Missing(IEnumerable<string>? values) => values is null || !values.Any(v => !string.IsNullOrWhiteSpace(v));
}
