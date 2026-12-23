using MediaBrowser.Controller.Library;
using MediaBrowser.Model.Tasks;
using Microsoft.Extensions.Logging;

namespace TagCleaner;

public sealed class CleanupTask(ILibraryManager library, IUserManager users, ILogger<CleanupTask> logger) : IScheduledTask
{
    public string Name => "Library Quality : Nettoyage des tags";
    public string Key => "TagCleanerCleanup";
    public string Description => "Nettoie les tags des films, séries, épisodes et collections selon la liste blanche enregistrée. Sauvegarde avant toute écriture.";
    public string Category => "Maintenance";
    public IEnumerable<TaskTriggerInfo> GetDefaultTriggers() =>
        [new TaskTriggerInfo { Type = TaskTriggerInfoType.DailyTrigger, TimeOfDayTicks = TimeSpan.FromHours(3).Ticks }];

    public async Task ExecuteAsync(IProgress<double> progress, CancellationToken cancellationToken)
    {
        var cleaner = new Cleaner(library, users, logger);
        if (!cleaner.Settings().ScheduledEnabled)
        {
            logger.LogInformation("Library Quality: scheduled cleanup disabled in plugin settings.");
            progress.Report(100);
            return;
        }

        await Cleaner.Gate.WaitAsync(cancellationToken);
        try
        {
            var result = await cleaner.Apply(null, true, progress, cancellationToken);
            progress.Report(100);
            if (result.Failed > 0) throw new InvalidOperationException($"Library Quality: {result.Failed} erreurs, sauvegarde {result.BackupId}.");
        }
        finally { Cleaner.Gate.Release(); }
    }
}


public abstract class MetadataMaintenanceTask(ILibraryManager library, IUserManager users, ILogger logger) : IScheduledTask
{
    protected abstract string Rule { get; }
    protected abstract double DefaultHour { get; }
    public string Name => "Library Quality : " + MaintenanceRules.Title(Rule);
    public abstract string Key { get; }
    public abstract string Description { get; }
    public string Category => "Maintenance";
    public IEnumerable<TaskTriggerInfo> GetDefaultTriggers() =>
        [new TaskTriggerInfo { Type = TaskTriggerInfoType.DailyTrigger, TimeOfDayTicks = TimeSpan.FromHours(DefaultHour).Ticks }];

    public async Task ExecuteAsync(IProgress<double> progress, CancellationToken cancellationToken)
    {
        var cleaner = new Cleaner(library, users, logger);
        if (!MaintenanceRules.Enabled(cleaner.Settings(), Rule)) { progress.Report(100); return; }
        await Cleaner.Gate.WaitAsync(cancellationToken);
        try
        {
            var result = await cleaner.Apply(null, true, progress, cancellationToken, Rule);
            progress.Report(100);
            if (result.Failed > 0) throw new InvalidOperationException($"Library Quality : {result.Failed} erreurs, sauvegarde {result.BackupId}.");
        }
        finally { Cleaner.Gate.Release(); }
    }
}

public sealed class LockTagsTask(ILibraryManager library, IUserManager users, ILogger<LockTagsTask> logger)
    : MetadataMaintenanceTask(library, users, logger)
{
    protected override string Rule => MaintenanceRules.LockTags;
    protected override double DefaultHour => 3.25;
    public override string Key => "MetadataManagerLockTags";
    public override string Description => "Applique les directives de verrouillage par champ et type de média, sans modifier le verrouillage complet.";
}

public sealed class StudiosTask(ILibraryManager library, IUserManager users, ILogger<StudiosTask> logger)
    : MetadataMaintenanceTask(library, users, logger)
{
    protected override string Rule => MaintenanceRules.Studios;
    protected override double DefaultHour => 3.5;
    public override string Key => "MetadataManagerStudios";
    public override string Description => "Conserve les studios sur les séries et les retire des saisons/épisodes après transfert si nécessaire.";
}

public sealed class PropagateTagsTask(ILibraryManager library, IUserManager users, ILogger<PropagateTagsTask> logger)
    : MetadataMaintenanceTask(library, users, logger)
{
    protected override string Rule => MaintenanceRules.Propagate;
    protected override double DefaultHour => 3.75;
    public override string Key => "MetadataManagerPropagate";
    public override string Description => "Ajoute les tags autorisés des collections à leurs contenus, sans saisons ni épisodes.";
}

public sealed class QualityStartupTask(ILibraryManager library, IUserManager users, ILogger<QualityStartupTask> logger) : IScheduledTask
{
    public string Name => "Library Quality : Analyse qualité";
    public string Key => "LibraryQualityStartupScan";
    public string Description => "Analyse en lecture seule deux minutes après le démarrage du serveur.";
    public string Category => "Maintenance";
    public IEnumerable<TaskTriggerInfo> GetDefaultTriggers() =>
        [new TaskTriggerInfo { Type = TaskTriggerInfoType.StartupTrigger }];

    public async Task ExecuteAsync(IProgress<double> progress, CancellationToken cancellationToken)
    {
        if (Plugin.Instance?.Configuration.QualityStartupEnabled != true) { progress.Report(100); return; }
        await Task.Delay(TimeSpan.FromMinutes(2), cancellationToken);
        await Cleaner.Gate.WaitAsync(cancellationToken);
        try
        {
            if (Plugin.Instance?.Configuration.QualityStartupEnabled != true) { progress.Report(100); return; }
            var cleaner = new Cleaner(library, users, logger);
            cleaner.ScanQuality(cancellationToken, progress);
        }
        finally { Cleaner.Gate.Release(); }
    }
}
