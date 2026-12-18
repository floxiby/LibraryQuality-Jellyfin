using System.Security.Cryptography;
using System.Text.Json;
using Jellyfin.Data.Enums;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Model.Entities;
using Microsoft.Extensions.Logging;

namespace TagCleaner;

internal static class LockRules
{
    // Expose only actual, individually editable metadata fields supported by this server SDK.
    private static readonly string[] Candidates = [
        "Name", "OriginalTitle", "SortName", "Overview", "Genres", "Studios", "Tags", "Cast", "People",
        "ProductionLocations", "OfficialRating", "CommunityRating", "CriticRating", "ProductionYear",
        "PremiereDate", "EndDate", "Runtime", "RunTimeTicks", "ProviderIds", "Revenue", "Budget",
        "Status", "Trailers", "Images", "Album", "AlbumArtists", "Artists"
    ];
    internal static readonly string[] Fields = Candidates.Where(f => Enum.TryParse<MetadataField>(f, false, out var value)
        && Enum.IsDefined(value) && value.ToString() == f).Distinct(StringComparer.Ordinal).ToArray();
    internal static LockPolicy[] Default() => [new()];
    internal static LockSchema Schema() => new(MaintenanceRules.MediaKinds.Select(k => k.ToString()).ToArray(), Fields);
    internal static LockPolicy[] Validate(LockPolicy[]? rules)
    {
        var entries = rules ?? Default();
        if (entries.Length > (MaintenanceRules.MediaKinds.Length + 1) * Fields.Length)
            throw new InvalidOperationException("Trop de directives de verrouillage.");
        var keys = new HashSet<(string, string)>();
        foreach (var r in entries)
        {
            if (r is null || (r.ItemType != "*" && !MaintenanceRules.IsMedia(r.ItemType))
                || !Fields.Contains(r.Field, StringComparer.Ordinal) || r.Action is not ("lock" or "unlock" or "preserve")
                || !keys.Add((r.ItemType, r.Field)))
                throw new InvalidOperationException("Directive de verrouillage invalide ou dupliquée.");
        }
        return entries.OrderBy(r => r.ItemType, StringComparer.Ordinal).ThenBy(r => r.Field, StringComparer.Ordinal)
            .Select(r => new LockPolicy { ItemType = r.ItemType, Field = r.Field, Action = r.Action }).ToArray();
    }
    internal static Dictionary<string, (string Field, string Action)[]> Resolve(LockPolicy[]? policies)
    {
        var rules = Validate(policies);
        var global = rules.Where(r => r.ItemType == "*").ToDictionary(r => r.Field, r => r.Action, StringComparer.Ordinal);
        return MaintenanceRules.MediaKinds.ToDictionary(k => k.ToString(), k =>
        {
            var effective = new Dictionary<string, string>(global, StringComparer.Ordinal);
            foreach (var rule in rules.Where(r => r.ItemType == k.ToString())) effective[rule.Field] = rule.Action;
            return effective.Where(x => x.Value != "preserve").OrderBy(x => x.Key, StringComparer.Ordinal)
                .Select(x => (x.Key, x.Value)).ToArray();
        });
    }
    internal static bool IsLock(string field) => field is "TagLock" or "Locks";
    internal static bool ValidChange(Change c) =>
        c.RequiresSeries is null && c.RequiredStudios is null && c.Before.Length+c.After.Length > 0
        && c.Before.Concat(c.After).All(x => Fields.Contains(x, StringComparer.Ordinal))
        && c.Before.Concat(c.After).Distinct(StringComparer.Ordinal).Count() == c.Before.Length + c.After.Length
        && c.Before.SequenceEqual(c.Before.Order(StringComparer.Ordinal)) && c.After.SequenceEqual(c.After.Order(StringComparer.Ordinal));

    internal static string[] Values(BaseItem item, Change change)
    {
        if (change.Field != "Locks") return MaintenanceRules.Values(item, change.Field);
        var locked = (item.LockedFields ?? []).Select(f => f.ToString()).ToHashSet(StringComparer.Ordinal);
        return change.Before.Concat(change.After).Where(locked.Contains).Order(StringComparer.Ordinal).ToArray();
    }
    internal static void Set(BaseItem item, Change change, string[] values)
    {
        if (change.Field != "Locks") { MaintenanceRules.Set(item, change.Field, values); return; }
        var affected = change.Before.Concat(change.After).Select(Enum.Parse<MetadataField>).ToHashSet();
        var desired = values.Select(Enum.Parse<MetadataField>).ToHashSet();
        // Preserve all unrelated fields, including any external changes since the preview.
        item.LockedFields = [.. (item.LockedFields ?? []).Where(f => !affected.Contains(f) || desired.Contains(f)),
            .. values.Select(Enum.Parse<MetadataField>).Where(f => !(item.LockedFields ?? []).Contains(f))];
    }
    internal static Change? Plan(BaseItem item, (string Field, string Action)[] directives)
    {
        if (item.IsLocked) return null;
        var locked = (item.LockedFields ?? []).Select(f => f.ToString()).ToHashSet(StringComparer.Ordinal);
        var before = directives.Where(x => x.Action == "unlock" && locked.Contains(x.Field)).Select(x => x.Field).Order(StringComparer.Ordinal).ToArray();
        var after = directives.Where(x => x.Action == "lock" && !locked.Contains(x.Field)).Select(x => x.Field).Order(StringComparer.Ordinal).ToArray();
        return before.Length + after.Length == 0 ? null
            : new Change(item.Id, item.Name ?? "", item.GetBaseItemKind().ToString(), before, after, false, "Locks");
    }
}

