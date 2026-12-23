using MediaBrowser.Common.Configuration;
using MediaBrowser.Common.Plugins;
using MediaBrowser.Model.Plugins;
using MediaBrowser.Model.Serialization;

namespace TagCleaner;

public sealed class PluginConfiguration : BasePluginConfiguration
{
    public string[] AllowedTags { get; set; } = [];
    public bool ScheduledEnabled { get; set; }
    public TagAlias[] Aliases { get; set; } = [];
    public CleanupScope Scope { get; set; } = new();
    public int RetentionDays { get; set; }
    public MaintenanceSchedules Schedules { get; set; } = new();
    public bool QualityStartupEnabled { get; set; } = true;
    public int QualityRulesVersion { get; set; }
    public QualityProfile[] QualityProfiles { get; set; } = [];
    public QualityIgnore[] QualityIgnores { get; set; } = [];
    public LockPolicy[] LockPolicies { get; set; } = [new()];
}

public sealed class Plugin : BasePlugin<PluginConfiguration>, IHasWebPages
{
    public const string PluginId = "fdfdb2b7-ae3b-4c54-aa23-4163dc5ccb9b";
    public static Plugin? Instance { get; private set; }
    internal string BackupPath { get; }

    public Plugin(IApplicationPaths paths, IXmlSerializer serializer) : base(paths, serializer)
    {
        Instance = this;
        BackupPath = Path.Combine(paths.DataPath, "TagCleaner", "backups");
    }

    public override string Name => "Library Quality";
    public override Guid Id => Guid.Parse(PluginId);
    public override string Description => "Contrôle qualité des bibliothèques, maintenance des métadonnées, audit et exécutions groupées avec simulation et sauvegardes.";

    public IEnumerable<PluginPageInfo> GetPages() =>
        [new PluginPageInfo { Name = Name, EmbeddedResourcePath = "TagCleaner.config.html" }];
}
