using System.Security.Cryptography;
using System.Text.Json;
using Jellyfin.Data.Enums;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Model.Entities;

namespace TagCleaner;

internal static class MaintenanceRules
{
    internal const string Cleanup = "cleanup";
    internal const string LockTags = "lockTags";
    internal const string Studios = "studios";
    internal const string Propagate = "propagate";
    internal static readonly string[] All = [Cleanup, LockTags, Studios, Propagate];

    // Actual library media and media containers only, not named metadata entities, system folders or EPG records.
    internal static readonly BaseItemKind[] MediaKinds = [
        BaseItemKind.Movie, BaseItemKind.Series, BaseItemKind.Season, BaseItemKind.Episode, BaseItemKind.BoxSet,
        BaseItemKind.Audio, BaseItemKind.AudioBook, BaseItemKind.Book, BaseItemKind.MusicAlbum,
        BaseItemKind.MusicArtist, BaseItemKind.MusicVideo, BaseItemKind.Photo, BaseItemKind.PhotoAlbum,
        BaseItemKind.Playlist, BaseItemKind.Recording, BaseItemKind.Trailer, BaseItemKind.Video
    ];

    internal static string Title(string rule) => rule switch
    {
        Cleanup => "Nettoyage des tags",
        LockTags => "Gestion des verrouillages",
        Studios => "Studios des séries",
        Propagate => "Tags des collections",
        _ => throw new InvalidOperationException("Règle de maintenance inconnue.")
    };

    internal static bool Enabled(SettingsDto settings, string rule) => rule switch
    {
        Cleanup => settings.ScheduledEnabled,
        LockTags => settings.Schedules?.LockTags == true,
        Studios => settings.Schedules?.Studios == true,
        Propagate => settings.Schedules?.Propagate == true,
        _ => throw new InvalidOperationException("Règle de maintenance inconnue.")
    };
    internal static bool IsMedia(BaseItem item) => MediaKinds.Contains(item.GetBaseItemKind());
    internal static bool IsMedia(string type) => MediaKinds.Any(k => k.ToString() == type);

    internal static bool IsFieldValid(Change c)
    {
        if (c.Field is "Locks") return LockRules.ValidChange(c);
        if (c.Field is "Tags") return c.RequiresSeries is null && c.RequiredStudios is null;
        if (c.Field is "TagLock")
            return c.RequiresSeries is null && c.RequiredStudios is null
                && (c.Before.Length == 0 || c.Before.SequenceEqual(["Tags"]))
                && (c.After.Length == 0 || c.After.SequenceEqual(["Tags"]));
        if (c.Field is "Studios")
            return c.Type is "Season" or "Episode" or "Series"
                && (c.RequiresSeries is null ? c.RequiredStudios is null
                    : c.Type is "Season" or "Episode" && c.RequiresSeries != Guid.Empty
                    && c.RequiresSeries != c.Id && c.RequiredStudios is { Length: > 0 and <= 4096 }
                    && c.RequiredStudios.All(x => x is not null && x.Length <= 65536));
        return false;
    }

    internal static string[] Values(BaseItem item, string field) => field switch
    {
        "Tags" => item.Tags ?? [],
        "Studios" => item.Studios ?? [],
        "TagLock" => (item.LockedFields ?? []).Contains(MetadataField.Tags) ? ["Tags"] : [],
        _ => throw new InvalidOperationException("Champ de sauvegarde inconnu.")
    };

    internal static void Set(BaseItem item, string field, string[] values)
    {
        switch (field)
        {
            case "Tags": item.Tags = values.ToArray(); break;
            case "Studios": item.Studios = values.ToArray(); break;
            case "TagLock":
                // Preserve all unrelated field locks, including order and duplicates.
                var old = item.LockedFields ?? [];
                item.LockedFields = values.Length > 0
                    ? old.Contains(MetadataField.Tags) ? old : [..old, MetadataField.Tags]
                    : old.Where(f => f != MetadataField.Tags).ToArray();
                break;
            default: throw new InvalidOperationException("Champ de sauvegarde inconnu.");
        }
    }

    internal static Guid SeriesId(BaseItem item) => item switch
    {
        Episode episode => episode.SeriesId,
        Season season => season.SeriesId,
        _ => Guid.Empty
    };
    internal static IEnumerable<BaseItem> Members(BaseItem item) =>
        item is BoxSet collection ? collection.GetLinkedChildren() : [];

    internal static Change Change(BaseItem item, string field, string[] after, Guid? series = null, string[]? required = null) =>
        new(item.Id, item.Name ?? "", item.GetBaseItemKind().ToString(), Values(item, field).ToArray(), after,
            item.IsLocked || (item.LockedFields ?? []).Contains(field == "Studios" ? MetadataField.Studios : MetadataField.Tags),
            field, series, required);
}

internal sealed partial class Cleaner
{
    // Test seams only; production uses the actual Jellyfin navigation properties.
    internal Func<BaseItem, Guid> ResolveSeries { get; set; } = MaintenanceRules.SeriesId;
    internal Func<BaseItem, IEnumerable<BaseItem>> CollectionMembers { get; set; } = MaintenanceRules.Members;

    private List<BaseItem> AllMedia(BaseItemKind[] kinds, CancellationToken ct)
    {
        var items = library.GetItemList(new InternalItemsQuery
        {
            IncludeItemTypes = kinds, Recursive = true, EnableTotalRecordCount = false
        });
        var allowed = kinds.ToHashSet();
        var seen = new HashSet<Guid>();
        var result = new List<BaseItem>(items.Count);
        foreach (var item in items)
        {
            ct.ThrowIfCancellationRequested();
            if (item.Id != Guid.Empty && allowed.Contains(item.GetBaseItemKind()) && seen.Add(item.Id))
                result.Add(item);
        }
        return result;
    }

    internal PreviewResult PreviewRule(string rule, SettingsDto config, CancellationToken ct, IProgress<double>? progress = null)
    {
        if (rule == MaintenanceRules.Cleanup) return Preview(config, ct, progress);
        _ = MaintenanceRules.Title(rule);
        var changes = new List<Change>();
        var warnings = new List<string>();
        int total = 0;
        if (rule == MaintenanceRules.LockTags)
        {
            var items = AllMedia(MaintenanceRules.MediaKinds, ct);
            total = items.Count;
            var policies = LockRules.Resolve(config.LockPolicies);
            foreach (var item in items.OrderBy(x => x.Id))
            {
                ct.ThrowIfCancellationRequested();
                if (LockRules.Plan(item, policies[item.GetBaseItemKind().ToString()]) is { } change) changes.Add(change);
            }
        }
        else if (rule == MaintenanceRules.Studios)
        {
            var items = AllMedia([BaseItemKind.Series, BaseItemKind.Season, BaseItemKind.Episode], ct);
            total = items.Count;
            var parents = items.Where(i => i.GetBaseItemKind() == BaseItemKind.Series).ToDictionary(i => i.Id);
            var groups = items.Where(i => i.GetBaseItemKind() is BaseItemKind.Season or BaseItemKind.Episode && (i.Studios ?? []).Length > 0)
                .GroupBy(ResolveSeries).OrderBy(g => g.Key);
            var missing = 0;
            foreach (var group in groups)
            {
                ct.ThrowIfCancellationRequested();
                if (group.Key == Guid.Empty || !parents.TryGetValue(group.Key, out var series))
                {
                    missing += group.Count();
                    continue; // never discard orphaned studios
                }
                var existing = series.Studios ?? [];
                var children = group.OrderBy(x => x.Id).ToArray();
                var required = existing.Length > 0 ? existing.ToArray() : children.SelectMany(x => x.Studios ?? [])
                    .Where(x => !string.IsNullOrWhiteSpace(x)).Select(x => x.Trim()).Distinct(StringComparer.OrdinalIgnoreCase)
                    .OrderBy(x => x, StringComparer.OrdinalIgnoreCase).ToArray();
                if (required.Length == 0) continue;
                if (existing.Length == 0) changes.Add(MaintenanceRules.Change(series, "Studios", required));
                foreach (var child in children)
                    changes.Add(MaintenanceRules.Change(child, "Studios", [], series.Id, required));
            }
            if (missing > 0) warnings.Add(missing + " saison(s)/épisode(s) sans série retrouvée : studios conservés.");
        }
        else
        {
            var map = TagRules.MakeMap(config.AllowedTags, config.Aliases);
            if (map.Count == 0) throw new InvalidOperationException("Sélectionne et enregistre au moins un tag autorisé.");
            var collections = AllMedia([BaseItemKind.BoxSet], ct);
            var byId = collections.ToDictionary(x => x.Id);
            var edges = new Dictionary<Guid, BaseItem[]>();
            foreach (var c in collections)
            {
                ct.ThrowIfCancellationRequested();
                edges[c.Id] = CollectionMembers(c).Where(x => x.Id != Guid.Empty && MaintenanceRules.IsMedia(x)
                    && x.GetBaseItemKind() is not (BaseItemKind.Season or BaseItemKind.Episode)).DistinctBy(x => x.Id).ToArray();
            }
            // Traverse nested collections, with per-source cycle protection and union of allowed tags.
            var additions = new Dictionary<Guid, (BaseItem Item, HashSet<string> Tags)>();
            foreach (var c in collections.OrderBy(x => x.Id))
            {
                ct.ThrowIfCancellationRequested();
                var tags = TagRules.Clean(c.Tags ?? [], map);
                if (tags.Length == 0) continue;
                var visited = new HashSet<Guid> { c.Id };
                var queue = new Queue<BaseItem>(edges[c.Id]);
                while (queue.TryDequeue(out var target))
                {
                    ct.ThrowIfCancellationRequested();
                    if (!visited.Add(target.Id)) continue;
                    if (!additions.TryGetValue(target.Id, out var entry))
                        additions.Add(target.Id, entry = (target, new HashSet<string>(StringComparer.OrdinalIgnoreCase)));
                    entry.Tags.UnionWith(tags);
                    if (target.GetBaseItemKind() == BaseItemKind.BoxSet && byId.ContainsKey(target.Id))
                        foreach (var member in edges[target.Id]) queue.Enqueue(member);
                }
            }
            total = additions.Count;
            foreach (var entry in additions.Values.OrderBy(x => x.Item.Id))
            {
                ct.ThrowIfCancellationRequested();
                // Re-read the destination via the library, because linked child DTOs may be partial.
                var item = library.GetItemById(entry.Item.Id);
                if (item is null || item.GetBaseItemKind() != entry.Item.GetBaseItemKind()) continue;
                var before = item.Tags ?? [];
                var known = new HashSet<string>(before.Where(t => t is not null).Select(t => t.Trim()), StringComparer.OrdinalIgnoreCase);
                // Existing aliases count as the same authorized tag; the cleanup rule handles their renaming.
                foreach (var t in before)
                    if (t is not null && map.TryGetValue(t.Trim(), out var canonical)) known.Add(canonical);
                var after = before.Concat(entry.Tags.OrderBy(x => x, StringComparer.OrdinalIgnoreCase).Where(known.Add)).ToArray();
                if (!before.SequenceEqual(after)) changes.Add(MaintenanceRules.Change(item, "Tags", after));
            }
        }
        ct.ThrowIfCancellationRequested();
        var accessTags = AccessTags();
        var conflicts = changes.SelectMany(c => Conflicts(c, accessTags)).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(x => x, StringComparer.OrdinalIgnoreCase).ToArray();
        using var sha = SHA256.Create();
        using (var stream = new CryptoStream(Stream.Null, sha, CryptoStreamMode.Write, leaveOpen:true))
        {
            JsonSerializer.Serialize(stream, new { Rule = rule, Changes = changes }, Json);
            stream.FlushFinalBlock();
        }
        progress?.Report(100);
        return new(Convert.ToHexString(sha.Hash!), total, changes.Count, 0, 0, changes.ToArray(), conflicts, rule, warnings.ToArray());
    }
}
