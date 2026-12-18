namespace TagCleaner;

public sealed class TagAlias
{
    public string Source { get; set; } = "";
    public string Target { get; set; } = "";
}

public sealed class CleanupScope
{
    public bool AllLibraries { get; set; } = true;
    public Guid[] LibraryIds { get; set; } = [];
    public string[] ItemTypes { get; set; } = ["Movie", "Series", "Episode", "BoxSet"];
}

public sealed class MaintenanceSchedules
{
    public bool LockTags { get; set; }
    public bool Studios { get; set; }
    public bool Propagate { get; set; }
    public bool Any => LockTags || Studios || Propagate;
}
public sealed class LockPolicy
{
    public string ItemType { get; set; } = "*";
    public string Field { get; set; } = "Tags";
    public string Action { get; set; } = "lock";
}
public sealed record SettingsDto(string[] AllowedTags, bool ScheduledEnabled, TagAlias[]? Aliases = null, CleanupScope? Scope = null, int RetentionDays = 0, MaintenanceSchedules? Schedules = null, LockPolicy[]? LockPolicies = null);
public sealed record ConfigTransfer(int FormatVersion, SettingsDto Settings, QualityProfile[]? QualityProfiles = null, QualityIgnore[]? QualityIgnores = null);
public sealed record ApplyRequest(string Token, string Rule = "cleanup");
public sealed record BatchRequest(string[] Rules, string? Token = null);
public sealed record BatchPreviewResult(string Token, string[] Rules, PreviewResult[] Plans, int ChangedItems, int ChangeCount, string[] AccessRuleConflicts)
{
    public bool RequiresConfirmation => Plans.Any(p=>p.RequiresConfirmation);
}
public sealed record BatchRuleResult(string Rule, string Status, OperationResult? Result, string? Error = null);
public sealed record BatchResult(string BatchId, BatchRuleResult[] Results, int Changed, int Skipped, int Failed);
public sealed record LockSchema(string[] Types, string[] Fields);

public sealed record LibraryChoice(Guid Id, string Name);
public sealed record TagVariant(string Tag, int Count);
public sealed record TagGroup(string Key, int Count, TagVariant[] Variants, string? AllowedTag, Dictionary<string, int>? TypeCounts = null, string? AliasTarget = null);
public sealed record Inventory(int TotalItems, TagGroup[] Tags, string[] AccessRuleTags, Dictionary<string, int>? TypeCounts = null);
public sealed record Change(Guid Id, string Name, string Type, string[] Before, string[] After, bool Locked, string Field = "Tags", Guid? RequiresSeries = null, string[]? RequiredStudios = null);
public sealed record PreviewResult(string Token, int TotalItems, int ChangedItems, int RemovedTags, int NormalizedItems, Change[] Changes, string[] AccessRuleConflicts, string Rule = "cleanup", string[]? Warnings = null)
{
    // Losing a distinct tag (including a merge) is sensitive; casing and deduplication are not.
    public bool RequiresConfirmation => Changes.Any(c=>c.Field!="Tags" ||
        c.Before.Where(t=>!string.IsNullOrWhiteSpace(t)).Any(t=>!c.After.Any(a=>string.Equals(a.Trim(),t.Trim(),StringComparison.OrdinalIgnoreCase))));
}
public sealed record BackupRecord(Guid Id, DateTimeOffset CreatedUtc, string Source, Change[] Changes);
public sealed record HistoryEntry(Guid Id, DateTimeOffset CreatedUtc, string Source, int PlannedItems, string Status, int? Changed, int? Skipped, int? Failed, long SizeBytes = 0);
public sealed record RunRecord(string Status, int Changed, int Skipped, int Failed, Guid[] AttemptedIds);
public sealed record OperationResult(Guid? BackupId, int Changed, int Skipped, int Failed, string[] Issues);
public sealed record BackupTransfer(int FormatVersion, BackupRecord Backup, RunRecord? Outcome);
public sealed record LastRun(DateTimeOffset DateUtc, string Mode, string Status, int Changed, int Skipped, int Failed, Guid? BackupId);
public sealed record ScheduleInfo(bool Enabled, string[] Triggers, string? NextCalendarLocal, bool Approximate, string? State = null, double? Progress = null);
public sealed record DashboardResult(LastRun? LastRun, HistoryEntry? LatestBackup, int Backups, long BackupBytes, long Changed, long Skipped, long Failed, ScheduleInfo Schedule, DateTimeOffset ServerTime, Dictionary<string, ScheduleInfo>? RuleSchedules = null);
public sealed record JobState(Guid Id, string Kind, string Status, string Stage, double Progress, DateTimeOffset StartedUtc, string? Error = null);

public sealed record TagMediaRequest(string Tag);
public sealed record TagMediaItem(Guid Id, string Name, string Type);
public sealed record TagMediaResult(string Tag, TagMediaItem[] Items);
