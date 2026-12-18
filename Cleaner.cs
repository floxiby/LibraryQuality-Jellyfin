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

internal sealed partial class Cleaner(ILibraryManager library, IUserManager users, ILogger logger)
{
    internal static readonly SemaphoreSlim Gate = new(1, 1);
    internal static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };
    internal static readonly JsonSerializerOptions ApiJson = new(JsonSerializerDefaults.Web);
    private static Plugin Plugin => TagCleaner.Plugin.Instance ?? throw new InvalidOperationException("Plugin not initialized.");
    private static readonly BaseItemKind[] Kinds = [BaseItemKind.BoxSet, BaseItemKind.Movie, BaseItemKind.Series, BaseItemKind.Episode];
    private static readonly string[] KindNames = Kinds.Select(k => k.ToString()).ToArray();

    private IReadOnlyList<BaseItem> Items(CleanupScope scope, CancellationToken ct, IProgress<double>? progress = null)
    {
        var kinds = scope.ItemTypes.Select(t => Enum.Parse<BaseItemKind>(t)).ToArray();
        var items = library.GetItemList(new InternalItemsQuery
        {
            IncludeItemTypes = kinds, Recursive = true, EnableTotalRecordCount = false
        });
        var result = new List<BaseItem>(items.Count);
        var seen = new HashSet<Guid>();
        var ids = scope.LibraryIds.ToHashSet();
        int n = 0;
        foreach (var item in items)
        {
            ct.ThrowIfCancellationRequested();
            if (kinds.Contains(item.GetBaseItemKind()) && seen.Add(item.Id) &&
                (scope.AllLibraries || library.GetCollectionFolders(item).Any(f => ids.Contains(f.Id))))
                result.Add(item);
            if (++n % 100 == 0) progress?.Report(n * 100.0 / Math.Max(1, items.Count));
        }
        progress?.Report(100);
        return result;
    }

    private static bool Target(BaseItem item) => MaintenanceRules.IsMedia(item);
    private bool InScope(BaseItem item, CleanupScope scope, HashSet<Guid> selectedLibraries) =>
        scope.ItemTypes.Contains(item.GetBaseItemKind().ToString(), StringComparer.Ordinal) &&
        (scope.AllLibraries || library.GetCollectionFolders(item).Any(f => selectedLibraries.Contains(f.Id)));

    // Match Jellyfin access control normalization, not merely the whitelist comparison.
    private string[] AccessTags() => users.GetUsers()
        .SelectMany(u => u.GetPreference(PreferenceKind.BlockedTags).Concat(u.GetPreference(PreferenceKind.AllowedTags)))
        .Where(t => !string.IsNullOrWhiteSpace(t)).Distinct(StringComparer.OrdinalIgnoreCase)
        .OrderBy(t => t, StringComparer.OrdinalIgnoreCase).ToArray();

    private static string[] Conflicts(Change c, string[] accessTags)
    {
        if (c.Field != "Tags" || accessTags.Length == 0) return [];
        var before = c.Before.Where(t => t is not null).Select(t => t.GetCleanValue()).ToHashSet(StringComparer.Ordinal);
        var after = c.After.Where(t => t is not null).Select(t => t.GetCleanValue()).ToHashSet(StringComparer.Ordinal);
        return accessTags.Where(t => before.Contains(t.GetCleanValue()) != after.Contains(t.GetCleanValue())).ToArray();
    }

    internal Inventory GetInventory(CancellationToken ct, IProgress<double>? progress = null)
    {
        if (progress is JobProgress j) j.Stage("Lecture de la médiathèque");
        var items = Items(new CleanupScope(), ct, new MappedProgress(progress, 0, 15));
        if (progress is JobProgress jp) jp.Stage("Comptage des tags", 15);
        var buckets = new Dictionary<string, TagBucket>(StringComparer.OrdinalIgnoreCase);
        var typeCounts = KindNames.ToDictionary(x => x, _ => 0, StringComparer.Ordinal);
        int n = 0;
        foreach (var item in items)
        {
            ct.ThrowIfCancellationRequested();
            var type = item.GetBaseItemKind().ToString();
            typeCounts[type]++;
            foreach (var group in (item.Tags ?? []).Where(t => !string.IsNullOrWhiteSpace(t)).GroupBy(t => t.Trim(), StringComparer.OrdinalIgnoreCase))
            {
                if (!buckets.TryGetValue(group.Key, out var bucket)) buckets[group.Key] = bucket = new();
                foreach (var v in group.Distinct(StringComparer.Ordinal))
                    bucket.Variants[v] = bucket.Variants.GetValueOrDefault(v) + 1;
                bucket.Count++;
                bucket.Types[type] = bucket.Types.GetValueOrDefault(type) + 1;
            }
            if (++n % 100 == 0) progress?.Report(15 + n * 80.0 / Math.Max(1, items.Count));
        }
        var config = Settings();
        var allowed = TagRules.MakeMap(config.AllowedTags);
        var aliases = TagRules.ValidateAliases(config.Aliases, allowed).ToDictionary(x => x.Source, x => x.Target, StringComparer.OrdinalIgnoreCase);
        foreach (var tag in allowed.Values.Concat(aliases.Keys))
            if (!buckets.ContainsKey(tag))
                buckets[tag] = new() { Variants = new(StringComparer.Ordinal) { [tag] = 0 } };
        var tags = buckets.Values.Select(g =>
        {
            var variants = g.Variants.OrderByDescending(x => x.Value).ThenBy(x => x.Key, StringComparer.Ordinal)
                .Select(x => new TagVariant(x.Key, x.Value)).ToArray();
            var key = variants[0].Tag.Trim();
            return new TagGroup(key, g.Count, variants, allowed.GetValueOrDefault(key), g.Types, aliases.GetValueOrDefault(key));
        }).OrderBy(x => x.Key, StringComparer.OrdinalIgnoreCase).ToArray();
        progress?.Report(100);
        return new(items.Count, tags, AccessTags(), typeCounts);
    }

    internal TagMediaResult TagMedia(string tag, CancellationToken ct, IProgress<double>? progress=null)
    {
        if(string.IsNullOrWhiteSpace(tag)||tag.Length>1024)throw new InvalidOperationException("Tag invalide.");
        var items=Items(new CleanupScope(),ct,progress);
        var matches=new List<TagMediaItem>();
        foreach(var item in items)
        {
            ct.ThrowIfCancellationRequested();
            if((item.Tags??[]).Any(t=>t is not null&&string.Equals(t.Trim(),tag.Trim(),StringComparison.OrdinalIgnoreCase)))
                matches.Add(new(item.Id,item.Name??"",item.GetBaseItemKind().ToString()));
        }
        progress?.Report(100);
        return new(tag,matches.OrderBy(x=>x.Name,StringComparer.OrdinalIgnoreCase).ThenBy(x=>x.Id).ToArray());
    }

    private sealed class TagBucket
    {
        internal int Count;
        internal Dictionary<string, int> Variants = new(StringComparer.Ordinal);
        internal Dictionary<string, int> Types = new(StringComparer.Ordinal);
    }

    internal PreviewResult Preview(SettingsDto config, CancellationToken ct, IProgress<double>? progress = null)
    {
        var canonical = TagRules.MakeMap(config.AllowedTags);
        if (canonical.Count == 0) throw new InvalidOperationException("Sélectionne et enregistre au moins un tag autorisé.");
        var map = TagRules.MakeMap(config.AllowedTags, config.Aliases);
        var scope = ValidateScope(config.Scope);
        if (progress is JobProgress j) j.Stage("Résolution du périmètre");
        var items = Items(scope, ct, new MappedProgress(progress, 0, 25));
        if (progress is JobProgress jp) jp.Stage("Analyse des modifications", 25);
        var changes = new List<Change>();
        var conflicts = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var protectedTags = AccessTags();
        int removed = 0, normalized = 0, n = 0;
        foreach (var item in items.OrderBy(i => i.Id))
        {
            ct.ThrowIfCancellationRequested();
            var before = (item.Tags ?? []).ToArray();
            var after = TagRules.Clean(before, map);
            if (!before.SequenceEqual(after, StringComparer.Ordinal))
            {
                var change = new Change(item.Id, item.Name ?? "", item.GetBaseItemKind().ToString(), before, after,
                    item.IsLocked || (item.LockedFields ?? []).Contains(MetadataField.Tags));
                changes.Add(change);
                removed += Math.Max(0, before.Length - after.Length);
                if (before.Any(t => t is not null && map.TryGetValue(t.Trim(), out var target) && t != target))
                    normalized++;
                conflicts.UnionWith(Conflicts(change, protectedTags));
            }
            if (++n % 100 == 0) progress?.Report(25 + n * 70.0 / Math.Max(1, items.Count));
        }
        // Stream the plan into SHA256, avoiding a second potentially large JSON buffer.
        ct.ThrowIfCancellationRequested();
        using var sha = SHA256.Create();
        using (var stream = new CryptoStream(Stream.Null, sha, CryptoStreamMode.Write, leaveOpen: true))
        {
            JsonSerializer.Serialize(stream, new
            {
                Allowed = canonical.Values.OrderBy(x => x, StringComparer.Ordinal).ToArray(),
                Aliases = TagRules.ValidateAliases(config.Aliases, canonical),
                Scope = scope, Changes = changes
            }, Json);
            stream.FlushFinalBlock();
        }
        var token = Convert.ToHexString(sha.Hash!);
        progress?.Report(100);
        return new(token, items.Count, changes.Count, removed, normalized, changes.ToArray(),
            conflicts.OrderBy(x => x, StringComparer.OrdinalIgnoreCase).ToArray());
    }

    internal async Task<OperationResult> Apply(string? token, bool scheduled, IProgress<double>? progress, CancellationToken ct, string rule = MaintenanceRules.Cleanup)
    {
        var config = Settings();
        if (scheduled && !MaintenanceRules.Enabled(config, rule)) return new(null, 0, 0, 0, []);
        var mode = scheduled ? "planifié" : "manuel";
        if (rule != MaintenanceRules.Cleanup) mode += " · " + MaintenanceRules.Title(rule);
        try
        {
            if (progress is JobProgress j) j.Stage("Vérification du plan");
            var preview = PreviewRule(rule, config, ct, new MappedProgress(progress, 0, 35));
            if (!scheduled && (string.IsNullOrEmpty(token) || !string.Equals(token, preview.Token, StringComparison.Ordinal)))
                throw new InvalidOperationException("La bibliothèque, les règles ou le périmètre ont changé. Relance la simulation.");
            if (preview.AccessRuleConflicts.Length != 0)
                throw new InvalidOperationException("Nettoyage bloqué : tags de contrôle d'accès concernés : " + string.Join(", ", preview.AccessRuleConflicts));
            var scope = rule == MaintenanceRules.Cleanup ? ValidateScope(config.Scope) : null;
            if (progress is JobProgress jp) jp.Stage("Sauvegarde puis nettoyage", 35);
            var result = await WriteChanges(preview.Changes, mode, new MappedProgress(progress, 35, 65), ct, scope);
            RecordLastRun(new(DateTimeOffset.UtcNow, mode, result.Failed > 0 ? "terminé avec erreurs" : "terminé", result.Changed, result.Skipped, result.Failed, result.BackupId));
            if (result.Failed == 0 && config.RetentionDays > 0)
            {
                try { Prune(config.RetentionDays); }
                catch (Exception ex) { logger.LogError(ex, "Library Quality: unable to prune old backups"); }
            }
            progress?.Report(100);
            return result;
        }
        catch (Exception ex)
        {
            RecordLastRun(new(DateTimeOffset.UtcNow, mode, ex is OperationCanceledException ? "annulé" : "échec", 0, 0, 0, null));
            throw;
        }
    }

    private async Task<OperationResult> WriteChanges(Change[] changes, string source, IProgress<double>? progress, CancellationToken ct, CleanupScope? scope = null, Dictionary<Guid, Change[]>? restorationGuards = null)
    {
        if (changes.Length == 0) return new(null, 0, 0, 0, []);
        var protectedTags = AccessTags();
        if (changes.Any(c => Conflicts(c, protectedTags).Length > 0))
            throw new InvalidOperationException("Opération bloquée : un tag est utilisé par le contrôle d'accès.");
        ct.ThrowIfCancellationRequested();
        var backup = CreateBackup(changes, source);
        var selectedLibraries = scope?.LibraryIds.ToHashSet() ?? [];
        int changed = 0, skipped = 0, failed = 0, done = 0;
        var issues = new List<string>();
        var attempted = new List<Guid>();
        var finished = false;
        try
        {
            foreach (var c in changes)
            {
                ct.ThrowIfCancellationRequested();
                var item = library.GetItemById(c.Id);
                if (item is null || !Target(item) || !string.Equals(item.GetBaseItemKind().ToString(), c.Type, StringComparison.Ordinal)
                    || (scope is not null && !InScope(item, scope, selectedLibraries))
                    || (LockRules.IsLock(c.Field) && item.IsLocked))
                {
                    skipped++;
                    if (issues.Count < 100) issues.Add(c.Name + " : média absent, déplacé ou hors périmètre.");
                }
                else if (LockRules.Values(item, c).SequenceEqual(c.After, StringComparer.Ordinal))
                {
                    skipped++;
                }
                else if (!LockRules.Values(item, c).SequenceEqual(c.Before, StringComparer.Ordinal))
                {
                    skipped++;
                    if (issues.Count < 100) issues.Add(c.Name + " : métadonnées modifiées depuis la simulation/sauvegarde.");
                }
                else if (c.RequiresSeries is Guid parentId && (ResolveSeries(item) != parentId
                    || library.GetItemById(parentId) is not { } parent
                    || parent.GetBaseItemKind() != BaseItemKind.Series
                    || !(parent.Studios ?? []).SequenceEqual(c.RequiredStudios ?? [], StringComparer.Ordinal)))
                {
                    skipped++;
                    if (issues.Count < 100) issues.Add(c.Name + " : studios de la série non confirmés, studios conservés.");
                }
                else if (c.Field == "Studios" && c.Type is "Season" or "Episode" && c.After.Length == 0
                    && c.RequiresSeries is null && (library.GetItemById(ResolveSeries(item)) is not { } currentSeries
                        || currentSeries.GetBaseItemKind() != BaseItemKind.Series || (currentSeries.Studios ?? []).Length == 0))
                {
                    skipped++;
                    if (issues.Count < 100) issues.Add(c.Name + " : studios conservés car la série ne possède pas de studios.");
                }
                else if (c.Field == "Studios" && restorationGuards?.TryGetValue(c.Id, out var dependents) == true
                    && dependents.Any(d => library.GetItemById(d.Id) is not { } child
                        || !(child.Studios ?? []).SequenceEqual(d.Before, StringComparer.Ordinal)))
                {
                    skipped++;
                    if (issues.Count < 100) issues.Add(c.Name + " : studios conservés car la restauration des enfants est incomplète.");
                }
                else
                {
                    // Recheck the live access rules immediately before each write.
                    if (Conflicts(c, AccessTags()).Length > 0)
                        throw new InvalidOperationException("Interruption : une règle d'accès vient de changer. La sauvegarde reste disponible.");
                    var old = LockRules.Values(item, c).ToArray();
                    var oldLocks = item.LockedFields;
                    try
                    {
                        attempted.Add(c.Id);
                        LockRules.Set(item, c, c.After);
                        await item.UpdateToRepositoryAsync(ItemUpdateType.MetadataEdit, ct).ConfigureAwait(false);
                        changed++;
                    }
                    catch (Exception ex)
                    {
                        if (LockRules.IsLock(c.Field)) item.LockedFields = oldLocks;
                        else LockRules.Set(item, c, old);
                        if (ex is OperationCanceledException) throw;
                        failed++;
                        logger.LogError(ex, "Library Quality: unable to write {Id} in backup {Backup}", c.Id, backup.Id);
                        if (issues.Count < 100) issues.Add(c.Name + " : échec de mise à jour, traitement interrompu. Consulte le journal Jellyfin.");
                        skipped += changes.Length-done-1;
                        break;
                    }
                }
                progress?.Report(++done * 100.0 / changes.Length);
            }
            finished = true;
        }
        finally
        {
            try
            {
                WriteAtomic(OutcomeFile(backup.Id), new RunRecord(finished ? (failed == 0 ? "terminé" : "terminé avec erreurs") : "interrompu", changed, skipped, failed, attempted.ToArray()));
                // Cache only small summary metadata for future dashboard requests.
                WriteAtomic(SummaryFile(backup.Id), new HistoryEntry(backup.Id, backup.CreatedUtc, backup.Source, changes.Length,
                    finished ? (failed == 0 ? "terminé" : "terminé avec erreurs") : "interrompu", changed, skipped, failed,
                    new FileInfo(BackupFile(backup.Id)).Length + new FileInfo(OutcomeFile(backup.Id)).Length), true);
            }
            catch (Exception ex) { logger.LogError(ex, "Library Quality: unable to finalize backup {Backup}", backup.Id); }
        }
        logger.LogInformation("Library Quality {Source}, backup {Backup}: {Changed} changed, {Skipped} skipped, {Failed} failed",
            source, backup.Id, changed, skipped, failed);
        return new(backup.Id, changed, skipped, failed, issues.ToArray());
    }
}
