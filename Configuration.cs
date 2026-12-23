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
    internal SettingsDto Settings()
    {
        var cfg = Plugin.Configuration;
        return new(cfg.AllowedTags ?? [], cfg.ScheduledEnabled, cfg.Aliases ?? [], cfg.Scope ?? new(), cfg.RetentionDays, cfg.Schedules ?? new(), cfg.LockPolicies ?? LockRules.Default());
    }

    internal LibraryChoice[] Libraries() => library.GetVirtualFolders()
        .Where(f => Guid.TryParse(f.ItemId, out var id) && id != Guid.Empty)
        .Select(f => new LibraryChoice(Guid.Parse(f.ItemId), f.Name ?? "Bibliothèque"))
        .DistinctBy(x => x.Id).OrderBy(x => x.Name, StringComparer.OrdinalIgnoreCase).ToArray();

    private CleanupScope ValidateScope(CleanupScope? value)
    {
        var s = value ?? new CleanupScope();
        var types = (s.ItemTypes ?? []).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
        if (types.Length == 0 || types.Any(t => !KindNames.Contains(t, StringComparer.Ordinal)))
            throw new InvalidOperationException("Sélectionne au moins un type de média pris en charge.");
        var ids = (s.LibraryIds ?? []).Distinct().Order().ToArray();
        if (!s.AllLibraries)
        {
            if (ids.Length == 0 || ids.Contains(Guid.Empty))
                throw new InvalidOperationException("Sélectionne au moins une bibliothèque ou choisis toutes les bibliothèques.");
            var available = Libraries().Select(x => x.Id).ToHashSet();
            if (ids.Any(id => !available.Contains(id)))
                throw new InvalidOperationException("Une bibliothèque sélectionnée n'existe plus sur ce serveur. Corrige le périmètre avant de continuer.");
        }
        return new CleanupScope { AllLibraries = s.AllLibraries, LibraryIds = s.AllLibraries ? [] : ids, ItemTypes = types };
    }

    private PluginConfiguration ValidatedConfiguration(SettingsDto request)
    {
        if (request is null) throw new InvalidOperationException("Configuration introuvable.");
        var canonical = TagRules.MakeMap(request.AllowedTags);
        var allowed = canonical.Values.OrderBy(t => t, StringComparer.OrdinalIgnoreCase).ToArray();
        var aliases = TagRules.ValidateAliases(request.Aliases, canonical);
        var scope = ValidateScope(request.Scope);
        if (request.RetentionDays is < 0 or > 3650)
            throw new InvalidOperationException("La durée de conservation doit être comprise entre 0 et 3650 jours.");
        if ((request.ScheduledEnabled || request.Schedules?.Propagate == true) && allowed.Length == 0)
            throw new InvalidOperationException("La liste blanche doit être non vide pour activer le nettoyage automatique.");
        // Every execution, including a scheduled one, performs a fresh protected-tag preflight.
        // Saving settings is deliberately non-destructive and does not scan the whole server.
        return new PluginConfiguration
        {
            AllowedTags = allowed, ScheduledEnabled = request.ScheduledEnabled, Aliases = aliases,
            Scope = scope, RetentionDays = request.RetentionDays, Schedules = request.Schedules ?? new(),
            QualityStartupEnabled = Plugin.Configuration.QualityStartupEnabled,
            QualityRulesVersion = Plugin.Configuration.QualityRulesVersion, QualityProfiles = Plugin.Configuration.QualityProfiles ?? [], QualityIgnores = Plugin.Configuration.QualityIgnores ?? [],
            LockPolicies = LockRules.Validate(request.LockPolicies)
        };
    }

    internal SettingsDto Save(SettingsDto request)
    {
        Plugin.UpdateConfiguration(ValidatedConfiguration(request));
        return Settings();
    }

    internal ConfigTransfer ExportConfig() => new(4, Settings(), GetQualityProfiles(), Plugin.Configuration.QualityIgnores ?? []);

    internal SettingsDto ImportConfig(ConfigTransfer transfer)
    {
        if (transfer is null || transfer.FormatVersion is not (1 or 2 or 3 or 4) || transfer.Settings is null ||
            transfer.Settings.AllowedTags is null || transfer.Settings.Aliases is null || transfer.Settings.Scope is null ||
            (transfer.FormatVersion >= 3 && transfer.Settings.LockPolicies is null))
            throw new InvalidOperationException("Format de configuration Library Quality non reconnu.");
        // Validate every section before making a single configuration update.
        var next = ValidatedConfiguration(transfer.Settings with { ScheduledEnabled = false, Schedules = new() });
        if (transfer.FormatVersion == 4)
        {
            next.QualityProfiles = QualityRules.Validate(transfer.QualityProfiles, Libraries().Select(l => l.Id).ToHashSet());
            next.QualityIgnores = QualityRules.ValidateIgnores(transfer.QualityIgnores);
            next.QualityRulesVersion = 1;
        }
        // Older files have no quality section: preserve current quality configuration.
        Plugin.UpdateConfiguration(next);
        return Settings();
    }

}
