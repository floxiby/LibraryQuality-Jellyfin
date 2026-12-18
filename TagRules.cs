namespace TagCleaner;

internal static class TagRules
{
    internal static Dictionary<string, string> MakeMap(IEnumerable<string>? allowed)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var tag in allowed ?? [])
        {
            if (string.IsNullOrWhiteSpace(tag)) continue;
            var t = tag.Trim();
            if (t.Length > 1024) throw new InvalidOperationException("Un tag dépasse 1024 caractères.");
            if (!map.TryAdd(t, t) && !StringComparer.Ordinal.Equals(map[t], t))
                throw new InvalidOperationException("Deux orthographes sont sélectionnées pour le même tag.");
        }
        return map;
    }

    internal static TagAlias[] ValidateAliases(IEnumerable<TagAlias>? rules, IReadOnlyDictionary<string, string> allowed)
    {
        var sources = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var result = new List<TagAlias>();
        foreach (var rule in rules ?? [])
        {
            if (rule is null || string.IsNullOrWhiteSpace(rule.Source) || string.IsNullOrWhiteSpace(rule.Target))
                throw new InvalidOperationException("Chaque fusion doit avoir un tag source et un tag cible.");
            var source = rule.Source.Trim();
            if (source.Length > 1024 || rule.Target.Trim().Length > 1024)
                throw new InvalidOperationException("Un tag dépasse 1024 caractères.");
            if (!allowed.TryGetValue(rule.Target.Trim(), out var canonical))
                throw new InvalidOperationException("La cible de fusion doit être autorisée : " + rule.Target);
            if (allowed.ContainsKey(source))
                throw new InvalidOperationException("Le tag source d'une fusion ne peut pas aussi être autorisé : " + source);
            if (!sources.Add(source))
                throw new InvalidOperationException("Une seule règle de fusion est permise par source : " + source);
            result.Add(new TagAlias { Source = source, Target = canonical });
        }
        return result.OrderBy(x => x.Source, StringComparer.OrdinalIgnoreCase).ToArray();
    }

    internal static Dictionary<string, string> MakeMap(IEnumerable<string>? allowed, IEnumerable<TagAlias>? aliases)
    {
        var map = MakeMap(allowed);
        foreach (var rule in ValidateAliases(aliases, map)) map.Add(rule.Source, rule.Target);
        return map;
    }

    internal static string[] Clean(IEnumerable<string> original, IReadOnlyDictionary<string, string> allowed)
    {
        var result = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var tag in original)
        {
            if (tag is not null && allowed.TryGetValue(tag.Trim(), out var canonical) && seen.Add(canonical))
                result.Add(canonical);
        }
        return result.ToArray();
    }
}
