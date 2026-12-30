using System.Reflection;
using System.Xml.Serialization;
using System.Text.Json;
using MediaBrowser.Model.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging.Abstractions;
using Jellyfin.Data;
using Jellyfin.Data.Enums;
using Jellyfin.Database.Implementations.Entities;
using Jellyfin.Database.Implementations.Enums;
using MediaBrowser.Common.Configuration;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Controller.Library;
using MediaBrowser.Model.Entities;
using MediaBrowser.Model.Serialization;
using TagCleaner;

var dir = Path.Combine(Path.GetTempPath(), "tag-cleaner-tests-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(dir);
try
{
    var paths = MockProxy.Make<IApplicationPaths>((m,a) => m.ReturnType == typeof(string) ? dir : null);
    var serializer = MockProxy.Make<IXmlSerializer>((m,a) =>
    {
        if (m.Name=="SerializeToFile")
        {
            using var f=File.Create((string)a![1]!);
            new XmlSerializer(a[0]!.GetType()).Serialize(f,a[0]); return null;
        }
        if (m.Name=="DeserializeFromFile")
        {
            using var f=File.OpenRead((string)a![1]!);
            return new XmlSerializer((Type)a[0]!).Deserialize(f);
        }
        throw new NotSupportedException(m.Name);
    });
    var plugin = new Plugin(paths,serializer);
    var movies = new List<MockMedia>
    {
        new("Movie") { Id=Guid.NewGuid(), Name="Film", Tags=["marvel", "Marvel", "junk"], IsLocked=true, LockedFields=[MetadataField.Tags] },
        new("Series") { Id=Guid.NewGuid(), Name="Série", Tags=["junk"] },
        new("Episode") { Id=Guid.NewGuid(), Name="Épisode", Tags=[" MARVEL "] },
        new("BoxSet") { Id=Guid.NewGuid(), Name="Collection", Tags=["Marvel","junk"] }
    };
    var libA = new Folder {Id=Guid.NewGuid(),Name="Films et séries"};
    var libB = new Folder {Id=Guid.NewGuid(),Name="Autres"};
    foreach(var item in movies)item.BeforeWrite=()=>Assert(Directory.EnumerateFiles(plugin.BackupPath,"*.json").Any(p=>Guid.TryParseExact(Path.GetFileNameWithoutExtension(p),"N",out _)),"Backup exists before write");
    var userList = new List<User>();
    var lib = MockProxy.Make<ILibraryManager>((m,a) => m.Name switch
    {
        "GetItemList" => movies.Cast<BaseItem>().ToArray(),
        "GetItemById" => movies.FirstOrDefault(x=>x.Id==(Guid)a![0]!),
        "GetVirtualFolders" => new List<VirtualFolderInfo> {new(){ItemId=libA.Id.ToString("N"),Name=libA.Name},new(){ItemId=libB.Id.ToString("N"),Name=libB.Name}},
        "GetCollectionFolders" => new List<Folder> { ReferenceEquals(a![0],movies[0])||ReferenceEquals(a[0],movies[1])?libA:libB },
        _=>throw new NotSupportedException(m.Name)
    });
    var users = MockProxy.Make<IUserManager>((m,a) => m.Name=="GetUsers" ? userList : throw new NotSupportedException(m.Name));
    var cleaner = new Cleaner(lib,users,NullLogger.Instance);
    var ct=CancellationToken.None;
    Assert(TagRules.Clean(["mArVeL"," Marvel ","bogus"], TagRules.MakeMap(["Marvel"])).SequenceEqual(["Marvel"]),"Case, trim, duplicates");
    Assert((await cleaner.Apply(null,true,null,ct)).Changed == 0,"Scheduled initially disabled");
    Assert(await Throws(()=>cleaner.Apply("wrong",false,null,ct)),"Empty whitelist prevents cleanup");
    cleaner.Save(new(["Marvel"],false));
    var inv=cleaner.GetInventory(ct);
    Assert(inv.TotalItems==4 && inv.Tags.Single(t=>t.Key.Equals("Marvel",StringComparison.OrdinalIgnoreCase)).Count==3,"Inventory groups variants");
    var preview=cleaner.Preview(cleaner.Settings(),ct);
    Assert(preview.ChangedItems==4 && movies.All(x=>x.Writes==0),"Preview does not write");
    Assert(preview.Changes.Single(c=>c.Type=="Movie").Locked,"Locked media included");
    Assert(await Throws(()=>cleaner.Apply("wrong",false,null,ct)),"Bad token rejected");
    movies[0].Tags=["marvel","new"];
    Assert(await Throws(()=>cleaner.Apply(preview.Token,false,null,ct)),"Stale token rejected");
    movies[0].Tags=["marvel","Marvel","junk"];
    var child=new User("child","auth","reset");
    child.SetPreference(PreferenceKind.BlockedTags,["junk"]);
    userList.Add(child);
    var blocked=cleaner.Preview(cleaner.Settings(),ct);
    Assert(blocked.AccessRuleConflicts.Length==1,"Access conflict detected");
    Assert(await Throws(()=>cleaner.Apply(blocked.Token,false,null,ct)),"Protected tag cleanup blocked");
    userList.Clear();
    var result=await cleaner.Apply(preview.Token,false,null,ct);
    Assert(result.Changed==4 && result.BackupId!=null,"Apply all four media types");
    Assert(movies[0].Tags.SequenceEqual(["Marvel"])&&movies[0].IsLocked&&movies[0].LockedFields.SequenceEqual([MetadataField.Tags]),"Normalize without changing lock");
    Assert(movies[1].Tags.Length==0,"Remove all disallowed tags on an item");
    Assert(cleaner.History().Single().Changed==4,"History outcome");
    Assert(cleaner.Preview(cleaner.Settings(),ct).ChangedItems==0,"Idempotent");
    movies[2].Tags=["Marvel","later"];
    var restored=await cleaner.Restore(result.BackupId!.Value,ct);
    Assert(restored.Changed==3&&restored.Skipped==1,"Restore skips changed media");
    Assert(movies[0].Tags.SequenceEqual(["marvel","Marvel","junk"]),"Restore original spelling and duplicates");
    Assert(movies[2].Tags.SequenceEqual(["Marvel","later"]),"Restore does not overwrite new tags");
    cleaner.Save(new(["Marvel"],true));
    Assert(await Throws(()=>cleaner.Restore(result.BackupId!.Value,ct)),"Restore blocked while scheduled enabled");
    var automatic=await cleaner.Apply(null,true,null,ct);
    Assert(automatic.Changed==4 && cleaner.History().Length==3,"Scheduled cleanup and journal");
    // Explicit, deterministic mappings, scope and backwards-compatible configuration.
    Assert(cleaner.Settings().Scope!.AllLibraries && cleaner.Settings().Scope!.ItemTypes.Length==4,"Default scope compatible with old configuration");
    Assert(cleaner.Libraries().Length==2,"Library choices use real Jellyfin identifiers");
    var aliasRules = new[] {new TagAlias{Source="Sci-Fi",Target="Science-fiction"},new TagAlias{Source="SF",Target="Science-fiction"}};
    Assert(TagRules.Clean(["SCI-FI","sf","Science-fiction","other"],TagRules.MakeMap(["Science-fiction"],aliasRules)).SequenceEqual(["Science-fiction"]),"Merge aliases and deduplicate destination");
    Assert(await Throws(()=>Task.FromResult(TagRules.MakeMap(["Marvel"],aliasRules))),"Non-allowlisted destination rejected");
    Assert(await Throws(()=>Task.FromResult(TagRules.MakeMap(["Marvel","Sci-Fi","Science-fiction"],aliasRules))),"Allowed alias source rejected");
    Assert(await Throws(()=>Task.FromResult(TagRules.MakeMap(["Science-fiction"],[aliasRules[0],new(){Source="SCI-FI",Target="Science-fiction"}]))),"Conflicting source rejected");
    Assert(await Throws(()=>Task.FromResult(cleaner.Save(new(["Marvel"],false,[],new(){AllLibraries=false,LibraryIds=[],ItemTypes=["Movie"]})))),"Empty selected libraries blocked");
    Assert(await Throws(()=>Task.FromResult(cleaner.Save(new(["Marvel"],false,[],new(){AllLibraries=false,LibraryIds=[Guid.NewGuid()],ItemTypes=["Movie"]})))),"Missing library ID blocked");
    Assert(await Throws(()=>Task.FromResult(cleaner.Save(new(["Marvel"],false,[],new(){ItemTypes=[]})))),"Empty type filter blocked");
    movies[0].Tags=["marvel","Sci-Fi","SF","junk"];
    movies[1].Tags=["Sci-Fi","junk"];
    movies[2].Tags=["SF","junk"];
    movies[3].Tags=["Sci-Fi","junk"];
    var scope=new CleanupScope {AllLibraries=false,LibraryIds=[libA.Id],ItemTypes=["Movie"]};
    var cfg=new SettingsDto(["Marvel","Science-fiction"],false,aliasRules,scope,0);
    cleaner.Save(cfg);
    inv=cleaner.GetInventory(ct);
    Assert(inv.TypeCounts!["Movie"]==1 && inv.TypeCounts["Series"]==1 && inv.Tags.Single(t=>t.Key=="Sci-Fi").TypeCounts!["BoxSet"]==1,"Per-type inventory counts across global library");
    Assert(inv.Tags.Single(t=>t.Key=="Sci-Fi").AliasTarget=="Science-fiction","Inventory displays fusion target");
    var scoped=cleaner.Preview(cleaner.Settings(),ct);
    Assert(scoped.TotalItems==1&&scoped.ChangedItems==1&&scoped.Changes[0].Id==movies[0].Id,"Scope uses both selected library and type");
    var exportedConfig=cleaner.ExportConfig();
    var configJson=JsonSerializer.Serialize(exportedConfig,Cleaner.Json);
    var importedConfig=JsonSerializer.Deserialize<ConfigTransfer>(configJson,Cleaner.Json)!;
    var currentConfig=cleaner.ImportConfig(importedConfig with { Settings=importedConfig.Settings with { ScheduledEnabled=true } });
    Assert(!currentConfig.ScheduledEnabled&&currentConfig.Aliases!.Length==2&&currentConfig.Scope!.LibraryIds.SequenceEqual([libA.Id]),"Configuration import keeps scope and aliases, disables schedule");
    // Actual XML serializer round trip tests the new plugin configuration shape.
    var roundTripPlugin=new Plugin(paths,serializer);
    var roundTrip=cleaner.Settings();Assert(roundTrip.Aliases!.Length==2&&roundTrip.Scope!.LibraryIds.SequenceEqual([libA.Id]),"XML configuration persists aliases and scope");
    cleaner.Save(cfg with { Scope=new CleanupScope{AllLibraries=false,LibraryIds=[libA.Id],ItemTypes=["Series"]} });
    Assert(await Throws(()=>cleaner.Apply(scoped.Token,false,null,ct)),"Scope change invalidates simulation token");
    cleaner.Save(cfg);
    child.SetPreference(PreferenceKind.BlockedTags,["Sci-Fi"]);userList.Add(child);
    Assert(cleaner.Preview(cleaner.Settings(),ct).AccessRuleConflicts.Length==1,"Fusion cannot bypass blocked tag rules");
    userList.Clear();
    var scopedResult=await cleaner.Apply(scoped.Token,false,null,ct);
    Assert(scopedResult.Changed==1&&movies[0].Tags.SequenceEqual(["Marvel","Science-fiction"])&&movies[1].Tags.SequenceEqual(["Sci-Fi","junk"])&&movies[2].Tags.SequenceEqual(["SF","junk"]),"Targeted fusion only modifies selected media");
    Assert(cleaner.GetLastRun()?.Changed==1,"Last cleanup persisted");
    var package=cleaner.ExportBackup(scopedResult.BackupId!.Value);
    var imported=cleaner.ImportBackup(package);
    Assert(imported.Id!=scopedResult.BackupId&&cleaner.ReadBackup(imported.Id).Changes.Length==1,"Backup import allocates new ID");
    Assert(cleaner.ExportBackup(imported.Id).Outcome!.AttemptedIds.Length==1,"Backup outcome round trip");
    var bad=package with { Backup=package.Backup with { Changes=[package.Backup.Changes[0],package.Backup.Changes[0]] } };
    Assert(await Throws(()=>Task.FromResult(cleaner.ImportBackup(bad))),"Duplicate item IDs in backup rejected");
    var restoreImported=await cleaner.Restore(imported.Id,ct);
    Assert(restoreImported.Changed==1&&movies[0].Tags.Contains("Sci-Fi"),"Imported backup can be restored safely");
    cleaner.DeleteBackup(imported.Id);
    Assert(!cleaner.History().Any(x=>x.Id==imported.Id),"Delete backup removes history");
    // Retention must preserve interrupted and imported records and the newest record.
    Guid Old(string mode,string status)
    {
        var id=Guid.NewGuid();var b=new BackupRecord(id,DateTimeOffset.UtcNow.AddDays(-90),mode,package.Backup.Changes);
        File.WriteAllText(Path.Combine(plugin.BackupPath,id.ToString("N")+".json"),JsonSerializer.Serialize(b,Cleaner.Json));
        File.WriteAllText(Path.Combine(plugin.BackupPath,id.ToString("N")+".outcome.json"),JsonSerializer.Serialize(new RunRecord(status,1,0,0,[movies[0].Id]),Cleaner.Json));
        return id;
    }
    var old=Old("manuel","terminé");var interrupted=Old("manuel","interrompu");var importedOld=Old("import","terminé");var lotA=Old("manuel · lot test · Nettoyage","terminé");var lotB=Old("manuel · lot test · Studios","terminé");
    Assert(cleaner.Prune(30)==1&&!cleaner.History().Any(x=>x.Id==old)&&cleaner.History().Any(x=>x.Id==interrupted)&&cleaner.History().Any(x=>x.Id==importedOld)&&cleaner.History().Any(x=>x.Id==lotA)&&cleaner.History().Any(x=>x.Id==lotB),"Retention deletes only eligible old backups and protects complete batch rollback");
    // Cancellation after a first successful write leaves a journal that can be restored.
    cleaner.Save(new(["Marvel"],false,[],new CleanupScope(),0));
    foreach(var m in movies)m.Tags=["junk"];
    var cancelPreview=cleaner.Preview(cleaner.Settings(),ct);
    using(var cts=new CancellationTokenSource())
    {
        foreach(var m in movies)m.BeforeWrite=()=>cts.Cancel();
        try { await cleaner.Apply(cancelPreview.Token,false,null,cts.Token);throw new Exception("FAIL: expected cancellation"); }
        catch(OperationCanceledException){}
    }
    var partial=cleaner.History().First();
    Assert(partial.Status=="interrompu"&&partial.Changed==1,"Cancellation keeps a partial backup with exact attempted IDs");
    foreach(var m in movies)m.BeforeWrite=null;
    var recovery=await cleaner.Restore(partial.Id,ct);
    Assert(recovery.Changed==1&&movies.All(m=>m.Tags.SequenceEqual(["junk"])),"Restoration after cancelled run");
    // Asynchronous jobs use a single gate and return real cancellation/completion states.
    var job=Jobs.Start("test",async (progress,token)=>{progress.Report(42);await Task.Delay(Timeout.Infinite,token);return new object();});
    Assert(await Throws(()=>Task.FromResult(Jobs.Start("another",(_,_)=>Task.FromResult<object>(new object())))),"Concurrent jobs rejected");
    Jobs.Cancel(job.Id);
    await WaitJob(job.Id);
    Assert(Jobs.Current()!.Status=="cancelled"&&Cleaner.Gate.CurrentCount==1,"Cancel background job releases gate");
    var done=Jobs.Start("test",(_,_)=>Task.FromResult<object>("ok"));await WaitJob(done.Id);
    Assert(Jobs.Current()!.Progress==100&&(string)Jobs.Result(done.Id)=="ok","Completed job result available");
    // Controller uses the same elevation policy as 0.1.1 and refuses stale configuration requests.
    var task=new CleanupTask(lib,users,NullLogger<CleanupTask>.Instance);
    var worker=MockProxy.Make<IScheduledTaskWorker>((m,a)=>m.Name switch
    {
        "get_ScheduledTask"=>task,
        "get_Triggers"=>task.GetDefaultTriggers().ToArray(),
        "get_State"=>TaskState.Idle,
        "get_CurrentProgress"=>null,
        _=>throw new NotSupportedException(m.Name)
    });
    var manager=MockProxy.Make<ITaskManager>((m,a)=>m.Name=="get_ScheduledTasks"?new IScheduledTaskWorker[]{worker}:throw new NotSupportedException(m.Name));
    var controller=new TagCleaner.Controller(lib,users,manager,NullLogger<TagCleaner.Controller>.Instance);
    Assert(typeof(TagCleaner.Controller).GetCustomAttribute<AuthorizeAttribute>()?.Policy=="RequiresElevation","Administrator authorization unchanged");
    Assert(await controller.SaveSettings(new(["Marvel"],false)) is ConflictObjectResult,"Stale 0.1 client cannot erase settings");
    cleaner.Save(new(["Marvel"],true,[],new CleanupScope(),0));
    var dash=(DashboardResult)((JsonResult)await controller.Dashboard()).Value!;
    Assert(dash.Schedule.Enabled&&dash.Schedule.Triggers.Any(t=>t.Contains("03:00"))&&dash.Schedule.NextCalendarLocal is not null,"Dashboard reports actual task trigger");
    // Migration: the old JSON backup schema defaults to Tags; new configuration retains all prior settings.
    var oldJson = JsonSerializer.Serialize(new { id = Guid.NewGuid(), name = "ancien", type = "Movie", before = new[]{"x"}, after = new[]{"y"}, locked = false }, Cleaner.Json);
    Assert(JsonSerializer.Deserialize<Change>(oldJson,Cleaner.Json)!.Field=="Tags","Legacy 0.2 backup without field stays tag-only");
    Assert(plugin.Id==Guid.Parse("fdfdb2b7-ae3b-4c54-aa23-4163dc5ccb9b")&&plugin.Name=="Library Quality","Plugin GUID retained and display name changed");
    Assert(plugin.ConfigurationFileName=="Integration.xml","Configuration file tied to assembly name, not plugin display name");
    var oldSettings = cleaner.Settings();
    var xmlPath=Path.Combine(dir,plugin.ConfigurationFileName);
    var oldXml=System.Xml.Linq.XDocument.Load(xmlPath);
    oldXml.Root!.Element("Schedules")?.Remove();
    oldXml.Save(xmlPath);
    _=new Plugin(paths,serializer);
    Assert(cleaner.Settings().AllowedTags.SequenceEqual(oldSettings.AllowedTags)&&cleaner.Settings().ScheduledEnabled==oldSettings.ScheduledEnabled&&cleaner.Settings().Schedules is {Any:false},"0.2 XML without Schedules migrates previous settings and disables new rules");
    Assert(oldSettings.Schedules is { Any:false },"New schedules disabled by default");
    cleaner.Save(new(["Marvel","Science-fiction"],false,aliasRules,new CleanupScope(),0,new MaintenanceSchedules()));
    var season=new MockMedia("Season"){Id=Guid.NewGuid(),Name="Saison",Studios=["Studio A"],LockedFields=[MetadataField.Name]};
    var ep=new MockMedia("Episode"){Id=Guid.NewGuid(),Name="Episode de test",Studios=["studio a","Studio B"],Tags=["own"],IsLocked=true};
    var orphan=new MockMedia("Episode"){Id=Guid.NewGuid(),Name="Sans série",Studios=["Orphan"]};
    var series=new MockMedia("Series"){Id=Guid.Parse("eeeeeeee-0000-0000-0000-000000000001"),Name="Série sans studio",Studios=[]};
    var existingSeries=new MockMedia("Series"){Id=Guid.Parse("dddddddd-0000-0000-0000-000000000001"),Name="Série avec studio",Studios=["Studio C"]};
    var existingChild=new MockMedia("Season"){Id=Guid.NewGuid(),Name="Autre saison",Studios=["Wrong Studio"]};
    var audio=new MockMedia("Audio"){Id=Guid.NewGuid(),Name="Piste audio",Tags=[],LockedFields=[MetadataField.Genres]};
    var person=new MockMedia("Person"){Id=Guid.NewGuid(),Name="Personne"};
    var nested=new MockMedia("BoxSet"){Id=Guid.NewGuid(),Name="Sous-collection",Tags=["SF","ignored"]};
    movies.AddRange([season,ep,orphan,series,existingSeries,existingChild,audio,person,nested]);
    cleaner.ResolveSeries=i=>i.Id==season.Id||i.Id==ep.Id?series.Id:i.Id==existingChild.Id?existingSeries.Id:Guid.Empty;
    // Use real Jellyfin TV navigation properties (test adapters are used only for the in-memory update doubles).
    var actualEpisode=new MediaBrowser.Controller.Entities.TV.Episode{SeriesId=series.Id};
    var actualSeason=new MediaBrowser.Controller.Entities.TV.Season{SeriesId=series.Id};
    Assert(MaintenanceRules.SeriesId(actualEpisode)==series.Id&&MaintenanceRules.SeriesId(actualSeason)==series.Id,"Real Jellyfin series references used");
    var lp=cleaner.PreviewRule(MaintenanceRules.LockTags,cleaner.Settings(),ct);
    Assert(lp.Changes.Any(x=>x.Id==audio.Id)&&lp.Changes.Any(x=>x.Id==season.Id)&&lp.Changes.All(x=>x.Id!=person.Id&&x.Id!=ep.Id&&x.Id!=movies[0].Id),"Lock rule includes empty tags, all media types; excludes system metadata and fully locked media");
    var lr=await cleaner.Apply(lp.Token,false,null,ct,MaintenanceRules.LockTags);
    Assert(lr.Changed==lp.ChangedItems&&audio.LockedFields.SequenceEqual([MetadataField.Genres,MetadataField.Tags])&&season.LockedFields.SequenceEqual([MetadataField.Name,MetadataField.Tags])&&ep.IsLocked&&ep.LockedFields.Length==0,"Only tag lock is added; complete lock unchanged");
    Assert(cleaner.PreviewRule(MaintenanceRules.LockTags,cleaner.Settings(),ct).ChangedItems==0,"Lock rule idempotent");
    audio.LockedFields=[MetadataField.Genres,MetadataField.Tags,MetadataField.Name];
    var lockRestore=await cleaner.Restore(lr.BackupId!.Value,ct);
    Assert(lockRestore.Changed==lr.Changed&&audio.LockedFields.SequenceEqual([MetadataField.Genres,MetadataField.Name]),"Lock restoration preserves unrelated newer locks");
    var sp=cleaner.PreviewRule(MaintenanceRules.Studios,cleaner.Settings(),ct);
    Assert(sp.Changes[0].Field=="Studios"&&sp.Changes.Any(c=>c.Id==series.Id)&&!sp.Changes.Any(c=>c.Id==existingSeries.Id||c.Id==orphan.Id),"Studios transfer only if series empty; orphans untouched");
    // Fixed series IDs visit the existing parent first; a failed write stops later changes.
    // Simulate persistence failure on the empty parent: no child studio may be lost.
    series.BeforeWrite=()=>throw new IOException("test");
    var sf=await cleaner.Apply(sp.Token,false,null,ct,MaintenanceRules.Studios);
    Assert(sf.Failed==1&&season.Studios.SequenceEqual(["Studio A"])&&ep.Studios.Length==2&&existingChild.Studios.Length==0,"Failed parent write prevents removal from its children");
    series.BeforeWrite=null;existingChild.Studios=["Wrong Studio"];
    sp=cleaner.PreviewRule(MaintenanceRules.Studios,cleaner.Settings(),ct);
    var sr=await cleaner.Apply(sp.Token,false,null,ct,MaintenanceRules.Studios);
    Assert(sr.Changed==4&&series.Studios.SequenceEqual(["Studio A","Studio B"],StringComparer.OrdinalIgnoreCase)&&season.Studios.Length==0&&ep.Studios.Length==0&&ep.IsLocked&&existingSeries.Studios.SequenceEqual(["Studio C"]),"Transfer deduplicated studios; both seasons and episodes cleaned; full lock remains");
    Assert(orphan.Studios.SequenceEqual(["Orphan"])&&cleaner.PreviewRule(MaintenanceRules.Studios,cleaner.Settings(),ct).ChangedItems==0,"Studio rule idempotent, orphan preserved");
    var srback=await cleaner.Restore(sr.BackupId!.Value,ct);
    Assert(srback.Changed==4&&series.Studios.Length==0&&season.Studios.SequenceEqual(["Studio A"])&&ep.Studios.Length==2,"Studio restoration recovers originals");
    sp=cleaner.PreviewRule(MaintenanceRules.Studios,cleaner.Settings(),ct);
    sr=await cleaner.Apply(sp.Token,false,null,ct,MaintenanceRules.Studios);
    ep.Studios=["New studio"];
    var cautious=await cleaner.Restore(sr.BackupId!.Value,ct);
    Assert(cautious.Skipped>=2&&series.Studios.Length>0&&ep.Studios.SequenceEqual(["New studio"]),"Studio restoration preserves transfer if child has since changed");

    movies[3].Tags=["Marvel","junk"];nested.Tags=["SF","ignored"];
    movies[0].Tags=["own"];series.Tags=["original"];audio.Tags=[];season.Tags=["season"];ep.Tags=["episode"];
    cleaner.CollectionMembers=i=>i.Id==movies[3].Id ? new BaseItem[]{movies[0],series,season,nested}:i.Id==nested.Id?new BaseItem[]{audio,ep,movies[3],movies[0]}:[];
    var pp=cleaner.PreviewRule(MaintenanceRules.Propagate,cleaner.Settings(),ct);
    Assert(pp.Changes.Any(c=>c.Id==audio.Id)&&pp.Changes.All(c=>c.Id!=season.Id&&c.Id!=ep.Id&&c.After.Except(c.Before).All(t=>t=="Marvel"||t=="Science-fiction")),"Nested and cyclic collection traversal, aliases and whitelist, no season/episode");
    child.SetPreference(PreferenceKind.BlockedTags,["Marvel"]);userList.Add(child);
    Assert(cleaner.PreviewRule(MaintenanceRules.Propagate,cleaner.Settings(),ct).AccessRuleConflicts.Contains("Marvel"),"Propagation protects access tags");
    Assert(await Throws(()=>cleaner.Apply(pp.Token,false,null,ct,MaintenanceRules.Propagate)),"Propagation with access conflict blocked");
    userList.Clear();
    var pr=await cleaner.Apply(pp.Token,false,null,ct,MaintenanceRules.Propagate);
    Assert(pr.Changed==pp.ChangedItems&&movies[0].Tags.SequenceEqual(["own","Marvel","Science-fiction"])&&season.Tags.SequenceEqual(["season"])&&ep.Tags.SequenceEqual(["episode"])&&audio.Tags.Contains("Marvel"),"Propagation adds only, retains unrelated tags; no descendants");
    Assert(cleaner.PreviewRule(MaintenanceRules.Propagate,cleaner.Settings(),ct).ChangedItems==0,"Propagation idempotent across cycles");
    var prImported=cleaner.ImportBackup(cleaner.ExportBackup(pr.BackupId!.Value));
    Assert((await cleaner.Restore(prImported.Id,ct)).Changed==pr.Changed&&movies[0].Tags.SequenceEqual(["own"]),"New backup format can export, import and restore");
    var rulesConfig=cleaner.Save(cleaner.Settings() with { Schedules=new(){LockTags=true} });
    Assert(MaintenanceRules.Enabled(rulesConfig,MaintenanceRules.LockTags)&&!MaintenanceRules.Enabled(rulesConfig,MaintenanceRules.Studios),"Independent schedules");
    Assert(await Throws(()=>cleaner.Restore(pr.BackupId!.Value,ct)),"Any active task blocks restoration");
    var disabledImport=cleaner.ImportConfig(cleaner.ExportConfig());
    Assert(!disabledImport.ScheduledEnabled&&disabledImport.Schedules is {Any:false},"Configuration import disables every task");
    var scheduledTasks=new IScheduledTask[]{new CleanupTask(lib,users,NullLogger<CleanupTask>.Instance),new LockTagsTask(lib,users,NullLogger<LockTagsTask>.Instance),new StudiosTask(lib,users,NullLogger<StudiosTask>.Instance),new PropagateTagsTask(lib,users,NullLogger<PropagateTagsTask>.Instance)};
    Assert(scheduledTasks.Select(t=>t.Key).Distinct().Count()==4&&scheduledTasks.Select(t=>t.GetDefaultTriggers().Single().TimeOfDayTicks).Distinct().Count()==4,"Four real independent scheduled tasks and staggered default times");
    Assert((await cleaner.Apply(null,true,null,ct,MaintenanceRules.Studios)).Changed==0,"Disabled independent task does not run");
    Assert(plugin.GetPages().Single().Name=="Library Quality","New plugin page identity");
    // 0.4 migration: 0.3 XML without lock policies must preserve the historic universal tag lock.
    var xml040=System.Xml.Linq.XDocument.Load(xmlPath);
    xml040.Root!.Element("LockPolicies")?.Remove();xml040.Save(xmlPath);_=new Plugin(paths,serializer);
    Assert(cleaner.Settings().LockPolicies is {Length:1} oldPolicy&&oldPolicy[0].ItemType=="*"&&oldPolicy[0].Field=="Tags"&&oldPolicy[0].Action=="lock","0.3 configuration migrates to global tag locking");
    var schema=LockRules.Schema();
    Assert(schema.Fields.Contains("Tags")&&schema.Fields.Contains("Genres")&&schema.Fields.Contains("Overview")&&schema.Fields.Contains("Studios"),"Lock schema uses real Jellyfin metadata field enum");
    var policies=new LockPolicy[]{
        new(){ItemType="*",Field="Tags",Action="lock"},
        new(){ItemType="*",Field="Genres",Action="unlock"},
        new(){ItemType="Season",Field="Tags",Action="preserve"},
        new(){ItemType="Audio",Field="Overview",Action="lock"},
        new(){ItemType="Movie",Field="Tags",Action="unlock"}
    };
    Assert(await Throws(()=>Task.FromResult(LockRules.Validate([new(){Field="IsLocked",Action="unlock"}]))),"Global lock state cannot be edited by a directive");
    Assert(await Throws(()=>Task.FromResult(LockRules.Validate([new(),new()]))),"Duplicate directives rejected");
    cleaner.Save(cleaner.Settings() with {LockPolicies=policies});
    audio.LockedFields=[MetadataField.Genres,MetadataField.Name];season.LockedFields=[MetadataField.Name];ep.IsLocked=true;
    var lprev=cleaner.PreviewRule(MaintenanceRules.LockTags,cleaner.Settings(),ct);
    var audioPlan=lprev.Changes.Single(c=>c.Id==audio.Id);
    Assert(audioPlan.Field=="Locks"&&audioPlan.Before.SequenceEqual(["Genres"])&&audioPlan.After.SequenceEqual(["Overview","Tags"])&&lprev.Changes.All(c=>c.Id!=season.Id&&c.Id!=ep.Id),"Policy override, preserve and multi-field change in one item");
    var lout=await cleaner.Apply(lprev.Token,false,null,ct,MaintenanceRules.LockTags);
    Assert(lout.Changed==lprev.ChangedItems&&audio.LockedFields.ToHashSet().SetEquals([MetadataField.Name,MetadataField.Overview,MetadataField.Tags])&&ep.IsLocked,"Independent lock and unlock preserve unrelated fields and full lock");
    audio.LockedFields=[..audio.LockedFields,MetadataField.Studios];
    var limport=cleaner.ImportBackup(cleaner.ExportBackup(lout.BackupId!.Value));
    Assert((await cleaner.Restore(limport.Id,ct)).Changed==lout.Changed&&audio.LockedFields.ToHashSet().SetEquals([MetadataField.Name,MetadataField.Genres,MetadataField.Studios]),"Multi-field backup export/import/restore preserves newer unrelated locks");
    Assert(cleaner.ImportConfig(cleaner.ExportConfig()).LockPolicies!.Length==policies.Length,"Lock policies round trip config JSON");
    _=new Plugin(paths,serializer);Assert(cleaner.Settings().LockPolicies!.Length==policies.Length,"Lock policy survives XML reload");
    var legacyLock=new Change(audio.Id,audio.Name,"Audio",[],["Tags"],false,"TagLock");
    Assert(MaintenanceRules.IsFieldValid(legacyLock),"Legacy tag-only lock backups still valid");
    Assert(await controller.SaveSettings(new(["Marvel"],false,[],new CleanupScope(),0,new MaintenanceSchedules())) is ConflictObjectResult,"Stale 0.3 client cannot erase lock policies");

    // Audit is read-only and flags only relevant metadata: studios missing from seasons are not an anomaly.
    movies[0].Name="Film audit";movies[0].Overview="";movies[0].PremiereDate=null;movies[0].ProductionYear=null;movies[0].Genres=["Comédie"," comédie "];movies[0].Studios=[];movies[0].ProviderIds.Clear();movies[0].Tags=["junk","JUNK"];
    season.Studios=[];ep.Studios=["Wrong"];orphan.Studios=["Unresolved"];
    int writes=movies.Sum(m=>m.Writes),backups=cleaner.History().Length;
    // Library Quality read-only audit, profile overrides, persistent ignore and global score.
    Assert(QualityRules.Language("Le jeune homme est dans une ville où il rencontre une femme qui lui raconte son histoire et ses aventures.") is null,"French synopsis");
    Assert(QualityRules.Language("The young man is in a city where he meets a woman who tells him about her life and the story of their family.")=="nonFrench","English synopsis");
    Assert(QualityRules.Language("短い日本語")=="languageSuspect","Short synopsis is uncertain");
    Assert(QualityRules.Language("日本語の文章です。これは長い映画の説明であり、複数の登場人物について説明します。")=="nonFrench","Non-Latin synopsis");
    // New checks: deliberately conservative; missing content is not the same as invalid numbering.
    Assert(QualityRules.InvalidProviderId("Imdb","1234567")&&!QualityRules.InvalidProviderId("IMDb","tt12345678")&&QualityRules.InvalidProviderId("Tmdb","0")&&!QualityRules.InvalidProviderId("Tvdb","12345")&&!QualityRules.InvalidProviderId("Other","x/y"),"Known provider formats only");
    Assert(QualityRules.InvalidRating("undefined")&&QualityRules.InvalidRating("99")&&!QualityRules.InvalidRating("FR-12")&&!QualityRules.InvalidRating("TV-MA")&&!QualityRules.InvalidRating("NR"),"Regional ratings remain valid");
    Assert(QualityRules.HasHtml("<p>Synopsis</p>")&&QualityRules.HasHtml("A &amp; B")&&!QualityRules.HasHtml("2 < 3"),"HTML and encoded entities are detected");
    Assert(QualityRules.SuspectTitles("tt12345678","Titre original")&&!QualityRules.SuspectTitles("Le film","The movie")&&!QualityRules.SuspectTitles("Film","Film"),"Normal translation and identical titles are not flagged");
    Assert(QualityRules.InvalidEpisodeNumber(1,0,null)&&QualityRules.InvalidEpisodeNumber(1,3,2)&&!QualityRules.InvalidEpisodeNumber(0,0,null)&&!QualityRules.InvalidEpisodeNumber(1,2,4),"Specials and multi-episode files are supported");
    var numberingSeries=Guid.NewGuid();var numberingA=Guid.NewGuid();var numberingB=Guid.NewGuid();var numberingC=Guid.NewGuid();var numberingD=Guid.NewGuid();
    var numberingOverlap=QualityRules.OverlappingEpisodes([(numberingA,numberingSeries,1,1,3),(numberingB,numberingSeries,1,3,3),(numberingC,numberingSeries,1,5,5),(numberingD,numberingSeries,2,3,3)]);
    Assert(numberingOverlap.SetEquals([numberingA,numberingB]),"Overlap is detected without treating missing episode or different season as duplicate");
    Assert(QualityRules.Defaults().Single(p=>p.ItemType=="Episode").Checks.Contains("episodeNumbers")&&!QualityRules.Defaults().Single(p=>p.ItemType=="Movie").Checks.Contains("episodeNumbers"),"Episode checks only in appropriate defaults");
    var merged=cleaner.ScanQuality(ct);
    var mergedMovie=merged.Findings.Single(f=>f.Id==movies[0].Id);
    Assert(mergedMovie.Issues.Any(i=>i.Code=="missingAgeRating")&&merged.Findings.Single(f=>f.Id==ep.Id).Issues.Any(i=>i.Code=="missingEpisodeNumber"),"New checks appear in actual reports");
    Assert(mergedMovie.Issues.Any(i=>i.Code=="missingProvider")&&mergedMovie.Issues.Any(i=>i.Code=="duplicateGenres")&&!merged.Findings.Single(f=>f.Id==season.Id).Issues.Any(i=>i.Code=="missingStudios"),"Quality preserves former audit metadata checks");
    Assert(movies.Sum(m=>m.Writes)==writes&&cleaner.History().Length==backups,"Quality scan creates no media writes or backups");
    Assert(merged.Findings.Single(f=>f.Id==season.Id).Issues.Any(i=>i.Code=="missingOverview"&&i.Severity=="warning")&&merged.Findings.Single(f=>f.Id==ep.Id).Issues.Any(i=>i.Code=="missingOverview"&&i.Severity=="warning"),"Scan warns for missing season and episode synopsis");
    Assert(mergedMovie.Issues.Any(i=>i.Code=="duplicateTags")&&mergedMovie.Issues.Any(i=>i.Code=="disallowedTags")&&mergedMovie.Issues.Count(i=>i.Code=="missingOverview")==1,"Merged quality report includes legacy tag checks without duplicate findings");
    Assert(merged.Findings.Single(f=>f.Id==orphan.Id).Issues.Any(i=>i.Code=="orphanSeries")&&merged.Findings.Single(f=>f.Id==ep.Id).Issues.Any(i=>i.Code=="childStudios"),"Merged report preserves hierarchy checks");
    Assert(merged.Findings.SelectMany(f=>f.Issues).Any(i=>i.Code=="lockPolicy"),"Merged report preserves lock checks");
    plugin=Plugin.Instance!;
    plugin.Configuration.QualityProfiles=[new(){ItemType="Movie",Checks=["title"]},new(){ItemType="Episode",Checks=[]}];
    plugin.Configuration.QualityRulesVersion=0;
    var upgraded=cleaner.GetQualityProfiles();
    Assert(upgraded[0].Checks.ToHashSet().SetEquals(["title","maintenanceTags","maintenanceLocks"])&&upgraded[1].Checks.Length==0,"Legacy profile gains migrated controls without losing explicit selections or exclusions");
    var qualityProfiles=new[]{new QualityProfile{ItemType="Movie",LibraryId="*",Checks=["title","overview","date","genres","studios","primary","logo","backdrop","thumb","provider","language","contradictions","duplicates"]},new QualityProfile{ItemType="Series",LibraryId=libB.Id.ToString(),Checks=["title"]}};
    cleaner.SaveQualityProfiles(qualityProfiles);
    movies[0].ProductionYear=2020;movies[0].PremiereDate=new DateTime(2021,1,1);movies[0].Overview="The young man is in a city where he meets a woman who tells him about her life and the story of their family.";
    var quality=cleaner.ScanQuality(ct);
    var qualityMovie=quality.Findings.Single(f=>f.Id==movies[0].Id);
    Assert(qualityMovie.Issues.Any(i=>i.Code=="missingPrimary")&&qualityMovie.Issues.Any(i=>i.Code=="dateConflict")&&qualityMovie.Issues.Any(i=>i.Code=="nonFrench")&&qualityMovie.Issues.Any(i=>i.Code=="missingProvider"),"Quality flags images, date conflict, language and missing providers");
    Assert(quality.GlobalQuality>=0&&quality.GlobalQuality<=100&&movies.Sum(m=>m.Writes)==writes,"Global score and read-only scan");
    var reviewOnly=cleaner.QualitySummary(new QualityRaw(2,[new QualityFinding(movies[0].Id,"Review","Movie",DateTime.UtcNow,[],["dateConflict","duplicateTitle"])],DateTimeOffset.UtcNow));
    Assert(reviewOnly.GlobalQuality==100&&reviewOnly.AffectedItems==1&&reviewOnly.ScoredAffectedItems==0&&reviewOnly.SeverityCounts["review"]==2,"Suspicions remain visible and do not lower score");
    Assert(QualityRules.Defaults().Single(p=>p.ItemType=="Season").Checks.Contains("overview"),"Seasons check synopsis by default");
    var scoreFindings=new[]{
        new QualityFinding(Guid.NewGuid(),"Movie","Movie",DateTime.UtcNow,[],["missingOverview","missingLogo"]),
        new QualityFinding(Guid.NewGuid(),"Series","Series",DateTime.UtcNow,[],["missingOverview"]),
        new QualityFinding(Guid.NewGuid(),"Season","Season",DateTime.UtcNow,[],["missingOverview","missingLogo"]),
        new QualityFinding(Guid.NewGuid(),"Episode","Episode",DateTime.UtcNow,[],["missingOverview","missingThumb","missingLogo"]),
        new QualityFinding(Guid.NewGuid(),"Review","Movie",DateTime.UtcNow,[],["dateConflict"])
    };
    var weighted=cleaner.QualitySummary(new QualityRaw(10,scoreFindings,DateTimeOffset.UtcNow));
    Assert(weighted.GlobalQuality==78&&weighted.AnomalyMedia==2&&weighted.WarningOnlyMedia==2&&weighted.ScoredAffectedItems==4,"Weighted score uses maximum severity per medium");
    Assert(weighted.Findings.Take(2).All(r=>r.Issues.Single(i=>i.Code=="missingOverview").Severity=="anomaly")&&weighted.Findings.Skip(2).Take(2).All(r=>r.Issues.Single(i=>i.Code=="missingOverview").Severity=="warning"),"Synopsis severity depends on media type");
    var savedIgnores=plugin.Configuration.QualityIgnores;
    plugin.Configuration.QualityIgnores=[new(){ItemId=scoreFindings[0].Id,Issue="missingOverview"},new(){ItemId=scoreFindings[1].Id,Issue="missingOverview"}];
    var weightedIgnored=cleaner.QualitySummary(new QualityRaw(10,scoreFindings,DateTimeOffset.UtcNow));
    Assert(weightedIgnored.GlobalQuality==97&&weightedIgnored.AnomalyMedia==0&&weightedIgnored.WarningOnlyMedia==3,"Ignoring an anomaly restores the next active severity");
    plugin.Configuration.QualityIgnores=savedIgnores;
    Assert(cleaner.QualitySummary(new QualityRaw(0,[],DateTimeOffset.UtcNow)).GlobalQuality is null,"No score for empty library");
    var scoreLibraryA = new LibraryChoice(Guid.NewGuid(),"A");
    var scoreLibraryB = new LibraryChoice(Guid.NewGuid(),"B");
    var perLibraryFinding = new QualityFinding(Guid.NewGuid(),"Shared","Movie",DateTime.UtcNow,[scoreLibraryA,scoreLibraryB],["missingTitle","missingGenres"],
        new Dictionary<Guid,string[]> { [scoreLibraryA.Id]=["missingTitle"],[scoreLibraryB.Id]=["missingGenres"] });
    var perLibraryRaw = new QualityRaw(1,[perLibraryFinding],DateTimeOffset.UtcNow,[new QualityLibraryTotal(scoreLibraryA,1),new QualityLibraryTotal(scoreLibraryB,1)]);
    var byLibrary=cleaner.QualitySummary(perLibraryRaw).LibraryScores!;
    Assert(byLibrary[0].Score==0&&byLibrary[1].Score==90,"Library scores use the checks enabled for each membership");
    Assert(cleaner.QualitySummary(new QualityRaw(1,[],DateTimeOffset.UtcNow)).LibraryScores is null,"Old reports require a new scan for per-library scores");

    var renamed=new PreviewResult("test",1,1,0,1,[new Change(movies[0].Id,"Film","Movie",["marvel","MARVEL"],["Marvel"],false)],[]);
    Assert(!renamed.RequiresConfirmation&&(renamed with { Changes=[new Change(movies[0].Id,"Film","Movie",["marvel","junk"],["Marvel"],false)] }).RequiresConfirmation,"Risk distinguishes case/dedup from actual tag removal");
    Assert((renamed with { Changes=[new Change(movies[0].Id,"Film","Movie",[],["Tags"],false,"Locks")] }).RequiresConfirmation,"Lock edits always sensitive");
    Assert(!((renamed with { Changes=[new Change(movies[0].Id,"Film","Movie",["Marvel"],["Marvel","Other"],false)] }).RequiresConfirmation),"Pure additions require no extra prompt");
    var batchIgnores=cleaner.IgnoreQualityBatch([new(movies[0].Id,"missingPrimary",true),new(movies[0].Id,"dateConflict",true)]);
    Assert(batchIgnores.IgnoredIssues==2,"Bulk ignore in one transaction");
    Assert(await Throws(()=>{cleaner.IgnoreQualityBatch([new(movies[0].Id,"missingPrimary",false),new(Guid.NewGuid(),"missingPrimary",true)]);return Task.CompletedTask;}),"Invalid bulk ignore rejected atomically");
    Assert(cleaner.LatestQuality()!.IgnoredIssues==2,"Failed bulk ignore changes nothing");
    cleaner.IgnoreQualityBatch([new(movies[0].Id,"missingPrimary",false),new(movies[0].Id,"dateConflict",false)]);
    plugin.Configuration.QualityIgnores=[new(){ItemId=Guid.NewGuid(),Issue="missingPrimary"},new(){ItemId=movies[0].Id,Issue="missingPrimary"}];
    Assert(cleaner.PruneQualityIgnores()==1&&plugin.Configuration.QualityIgnores.Length==1,"Prune only deleted item references");
    cleaner.IgnoreQuality(new(movies[0].Id,"missingPrimary",false));
    Assert(cleaner.TagMedia("junk",ct).Items.Any(x=>x.Id==movies[0].Id),"Tag inventory media lookup");
    var ignoredQuality=cleaner.IgnoreQuality(new(movies[0].Id,"missingPrimary",true));
    Assert(ignoredQuality.Findings.Single(f=>f.Id==movies[0].Id).Issues.Single(i=>i.Code=="missingPrimary").Ignored&&ignoredQuality.IgnoredIssues==1,"Quality ignore is reflected immediately");
    cleaner.Save(cleaner.Settings());
    _=new Plugin(paths,serializer);
    Assert(cleaner.GetQualityProfiles().Length==2&&cleaner.LatestQuality()!.IgnoredIssues==1,"Quality rules and ignores survive maintenance settings save and reload");
    var completeExport=cleaner.ExportConfig();
    Assert(completeExport.FormatVersion==4&&completeExport.QualityProfiles!.Length==2&&completeExport.QualityIgnores!.Length==1,"Complete export includes quality profiles and ignores");
    var originalExport=JsonSerializer.Serialize(completeExport,Cleaner.Json);
    Assert(await Throws(()=>{cleaner.ImportConfig(completeExport with {QualityIgnores=[new(){ItemId=Guid.Empty,Issue="missingPrimary"}]});return Task.CompletedTask;}),"Invalid quality import rejected");
    Assert(JsonSerializer.Serialize(cleaner.ExportConfig(),Cleaner.Json)==originalExport,"Invalid import leaves all settings unchanged");
    cleaner.SaveQualityProfiles([]);
    cleaner.IgnoreQuality(new(movies[0].Id,"missingPrimary",false));
    cleaner.ImportConfig(JsonSerializer.Deserialize<ConfigTransfer>(originalExport,Cleaner.Json)!);
    Assert(cleaner.GetQualityProfiles().Length==2&&cleaner.LatestQuality()!.IgnoredIssues==1,"Complete import restores quality settings and ignored findings");
    cleaner.ImportConfig(completeExport with {FormatVersion=3,QualityProfiles=null,QualityIgnores=null});
    Assert(cleaner.GetQualityProfiles().Length==2&&cleaner.LatestQuality()!.IgnoredIssues==1,"Legacy import preserves quality settings");
    Assert(cleaner.IgnoreQuality(new(movies[0].Id,"missingPrimary",false)).IgnoredIssues==0,"Ignored anomaly can be restored");
    movies[0].ProviderIds["AniList"]="123";
    Assert(!cleaner.ScanQuality(ct).Findings.Single(f=>f.Id==movies[0].Id).Issues.Any(i=>i.Code=="missingProvider"),"Any supported provider passes");
    // Batch with overlapping cleanup and propagation must predict the post-cleanup tag array, not stale source values.
    movies[3].Tags=["Marvel","junk"];nested.Tags=["SF","ignored"];movies[0].Tags=["own"];series.Tags=["original"];audio.Tags=[];season.Tags=["season"];ep.Tags=["episode"];
    cleaner.Save(cleaner.Settings() with { LockPolicies=LockRules.Default(), ScheduledEnabled=false, Schedules=new(), Scope=new CleanupScope() });
    var requested=new[]{"lockTags","propagate","cleanup","studios"};
    var bp=cleaner.PreviewBatch(requested,cleaner.Settings(),ct);
    Assert(bp.Rules.SequenceEqual(["cleanup","studios","propagate","lockTags"])&&bp.Plans.Length==4,"Batch uses defined sequence independently of selection order");
    var projected=bp.Plans.Single(p=>p.Rule=="propagate").Changes.Single(c=>c.Id==movies[0].Id);
    Assert(projected.Before.Length==0&&projected.After.SequenceEqual(["Marvel","Science-fiction"])&&movies[0].Tags.SequenceEqual(["own"]),"Group preview projects cleaned tags without writing");
    Assert(await Throws(()=>cleaner.ApplyBatch(new(requested,"stale"),null,ct)),"Batch rejects stale token");
    child.SetPreference(PreferenceKind.BlockedTags,["Marvel"]);userList.Add(child);
    Assert(cleaner.PreviewBatch(requested,cleaner.Settings(),ct).AccessRuleConflicts.Contains("Marvel"),"Batch catches protected tag changes");
    Assert(await Throws(()=>cleaner.ApplyBatch(new(requested,bp.Token),null,ct)),"Batch preflight blocks protected tags");
    userList.Clear();
    var bout=await cleaner.ApplyBatch(new(requested,bp.Token),null,ct);
    Assert(bout.Results.Length==4&&bout.Failed==0&&bout.Results.All(r=>r.Status=="terminée")&&movies[0].Tags.SequenceEqual(["Marvel","Science-fiction"])&&audio.LockedFields.Contains(MetadataField.Tags),"Batch applies ordered rules with projected tag changes");
    var batchBackups=bout.Results.Where(r=>r.Result?.BackupId is not null).Select(r=>r.Result!.BackupId!.Value).ToArray();
    Assert(batchBackups.Length>=3&&batchBackups.Distinct().Count()==batchBackups.Length&&batchBackups.All(id=>cleaner.ReadBackup(id).Source.Contains(bout.BatchId)),"Batch creates separate journal per changed rule with shared identifier");
    foreach(var id in batchBackups.Reverse())await cleaner.Restore(id,ct);
    Assert(movies[0].Tags.SequenceEqual(["own"]),"Reverse-order batch restoration recovers initial tags");
    // Failure in cleanup prevents subsequent rules, and the partial journal can be examined.
    bp=cleaner.PreviewBatch(["cleanup","propagate"],cleaner.Settings(),ct);
    movies[0].BeforeWrite=()=>throw new IOException("test batch failure");
    var batchFail=await cleaner.ApplyBatch(new(["cleanup","propagate"],bp.Token),null,ct);
    movies[0].BeforeWrite=null;
    Assert(batchFail.Failed>0&&batchFail.Results[1].Status=="non exécutée","Batch stops following rules after persistence failure");
    Console.WriteLine("PASS: Integration tests with mocked library and real Jellyfin 12.4 types.");
}
finally { Directory.Delete(dir,true); }

static void Assert(bool condition,string message)
{
    if(!condition)throw new Exception("FAIL: "+message);
    Console.WriteLine("PASS: "+message);
}
static async Task WaitJob(Guid id)
{
    for(int i=0;i<200;i++){if(Jobs.Current()?.Id==id&&Jobs.Current()?.Status!="running")return;await Task.Delay(10);}
    throw new Exception("Job timeout");
}
static async Task<bool> Throws(Func<Task> action)
{
    try{await action();return false;}catch(InvalidOperationException){return true;}
}

public class MockMedia(string type):Movie
{
    public int Writes {get;private set;}
    public Action? BeforeWrite {get;set;}
    public override string GetClientTypeName()=>type;
    public override Task UpdateToRepositoryAsync(ItemUpdateType updateReason,CancellationToken cancellationToken)
    {
        BeforeWrite?.Invoke();Writes++;return Task.CompletedTask;
    }
}
public class MockProxy:DispatchProxy
{
    private Func<MethodInfo,object?[]?,object?>? _handler;
    public static T Make<T>(Func<MethodInfo,object?[]?,object?> handler) where T:class
    {
        var p=DispatchProxy.Create<T,MockProxy>();((MockProxy)(object)p)._handler=handler;return p;
    }
    protected override object? Invoke(MethodInfo? m,object?[]? args)=>_handler!(m!,args);
}
