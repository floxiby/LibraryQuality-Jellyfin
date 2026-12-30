using System.Text.RegularExpressions;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Model.Entities;

namespace TagCleaner;

public sealed class QualityProfile
{
    public string ItemType { get; set; } = "";
    public string LibraryId { get; set; } = "*";
    public string[] Checks { get; set; } = [];
}
public sealed class QualityIgnore
{
    public Guid ItemId { get; set; }
    public string Issue { get; set; } = "";
}
public sealed record QualitySchema(string[] Types, string[] Checks, QualityProfile[] Defaults);
public sealed record QualityFinding(Guid Id, string Name, string Type, DateTime DateCreated, LibraryChoice[] Libraries, string[] Issues, Dictionary<Guid,string[]>? LibraryIssues = null);
public sealed record QualityLibraryTotal(LibraryChoice Library, int TotalItems);
public sealed record QualityLibraryScore(LibraryChoice Library, int TotalItems, double? Score, int AnomalyMedia, int WarningOnlyMedia);
public sealed record QualityRaw(int TotalItems, QualityFinding[] Findings, DateTimeOffset CreatedUtc, QualityLibraryTotal[]? LibraryTotals = null);
public sealed record QualityIssue(string Code, bool Ignored, string Severity);
public sealed record QualityRow(Guid Id, string Name, string Type, DateTime DateCreated, LibraryChoice[] Libraries, QualityIssue[] Issues);
public sealed record QualityReport(int TotalItems, int AffectedItems, int IgnoredIssues, double? GlobalQuality, Dictionary<string,int> Counts, QualityRow[] Findings, DateTimeOffset CreatedUtc, Dictionary<string,int> SeverityCounts, int ScoredAffectedItems, int AnomalyMedia, int WarningOnlyMedia, QualityLibraryScore[]? LibraryScores = null);
public sealed record QualityIgnoreRequest(Guid ItemId, string Issue, bool Ignored);

internal static class QualityRules
{
    internal const double WarningPenalty = 0.1;
    internal static string CheckForIssue(string issue) => issue switch
    {
        "missingTitle" => "title", "missingOverview" => "overview", "missingDate" => "date",
        "missingGenres" => "genres", "missingStudios" => "studios", "missingPrimary" => "primary",
        "missingLogo" => "logo", "missingBackdrop" => "backdrop", "missingThumb" => "thumb",
        "missingProvider" => "provider", "nonFrench" or "languageSuspect" => "language",
        "dateConflict" => "contradictions", "childStudios" or "orphanSeries" => "seriesHierarchy",
        "disallowedTags" or "noncanonicalTags" => "maintenanceTags", "lockPolicy" => "maintenanceLocks",
        "missingEpisodeNumber" or "invalidEpisodeNumber" or "duplicateEpisodeNumber" or "seasonNumberMismatch" => "episodeNumbers",
        "emptySeason" => "emptySeason", "missingAgeRating" or "invalidAgeRating" => "ageRating",
        "invalidProviderId" => "providerFormat", "residualHtml" => "html", "suspectTitle" => "titleConsistency",
        _ => "duplicates"
    };
    internal static double? Score(int total, int anomalies, int warnings) => total == 0 ? null : Math.Round(100.0 * (total - anomalies - WarningPenalty * warnings) / total, 1);
    internal static string Severity(string code, string type) => code switch
    {
        "missingOverview" when type is "Episode" or "Season" => "warning",
        "missingTitle" or "missingOverview" or "missingDate" or "missingPrimary" or "missingProvider" or "missingEpisodeNumber" or "invalidEpisodeNumber" => "anomaly",
        "nonFrench" or "languageSuspect" or "dateConflict" or "duplicateProvider" or "duplicateTitle" or "duplicateEpisodeNumber" or "seasonNumberMismatch" or "invalidAgeRating" or "suspectTitle" => "review",
        _ => "warning"
    };
    internal static readonly string[] Checks = ["title","overview","date","genres","studios","primary","logo","backdrop","thumb","provider","language","contradictions","duplicates","maintenanceTags","maintenanceLocks","seriesHierarchy","episodeNumbers","emptySeason","ageRating","providerFormat","html","titleConsistency"];
    internal static readonly string[] Types = MaintenanceRules.MediaKinds.Select(k=>k.ToString()).ToArray();
    internal static readonly string[] Providers = ["Tmdb","Imdb","Tvdb","AniList","AniDb"];
    internal static readonly string[] Issues = ["missingTitle","missingOverview","missingDate","missingGenres","missingStudios","missingPrimary","missingLogo","missingBackdrop","missingThumb","missingProvider","nonFrench","languageSuspect","dateConflict","duplicateGenres","duplicateStudios","duplicateProvider","duplicateTitle","duplicateTags","childStudios","orphanSeries","disallowedTags","noncanonicalTags","lockPolicy","missingEpisodeNumber","invalidEpisodeNumber","duplicateEpisodeNumber","seasonNumberMismatch","emptySeason","missingAgeRating","invalidAgeRating","invalidProviderId","residualHtml","suspectTitle"];
    internal static string[] MaintenanceChecks(string type) => type is "Season" or "Episode" ? ["maintenanceTags","maintenanceLocks","seriesHierarchy"] : ["maintenanceTags","maintenanceLocks"];
    internal static QualityProfile[] Defaults() => Types.Select(t => new QualityProfile { ItemType=t, Checks=(t switch
    {
        "Movie" or "Series" => Checks.Where(c=>!c.StartsWith("maintenance")&&c is not ("seriesHierarchy" or "episodeNumbers" or "emptySeason")).ToArray(),
        "Episode" => ["title","overview","date","thumb","language","contradictions","duplicates","episodeNumbers","providerFormat","html"],
        "Season" => ["title","overview","primary","contradictions","duplicates","emptySeason","providerFormat","html"],
        "Video" or "MusicVideo" or "Recording" or "Trailer" => ["title","primary","contradictions","duplicates"],
        "Book" or "AudioBook" => ["title","overview","primary","language","contradictions","duplicates","html"],
        "BoxSet" => ["title","primary","backdrop","overview","language","duplicates","html"],
        "MusicAlbum" or "MusicArtist" or "PhotoAlbum" => ["title","primary","duplicates"],
        _ => ["title","duplicates"]
    }).Concat(MaintenanceChecks(t)).Distinct().ToArray()}).ToArray();
    internal static QualityProfile[] Validate(QualityProfile[]? profiles, HashSet<Guid> libs)
    {
        if (profiles is null || profiles.Length>10000) throw new InvalidOperationException("Profils de qualité invalides.");
        var keys=new HashSet<string>();
        foreach(var p in profiles)
        {
            if(p is null || !Types.Contains(p.ItemType) || p.Checks is null || p.Checks.Any(c=>!Checks.Contains(c)) ||
                (p.LibraryId!="*" && (!Guid.TryParse(p.LibraryId,out var id)||!libs.Contains(id))))
                throw new InvalidOperationException("Type, bibliothèque ou contrôle invalide.");
            if(p.LibraryId!="*") p.LibraryId=Guid.Parse(p.LibraryId).ToString();
            if(!keys.Add(p.ItemType+"|"+p.LibraryId)) throw new InvalidOperationException("Profil en double.");
            p.Checks=p.Checks.Distinct().ToArray();
        }
        return profiles;
    }
    internal static QualityIgnore[] ValidateIgnores(QualityIgnore[]? ignores)
    {
        if (ignores is null || ignores.Length > 250000)
            throw new InvalidOperationException("Exceptions de qualité invalides.");
        var keys = new HashSet<(Guid, string)>();
        foreach (var entry in ignores)
            if (entry is null || entry.ItemId == Guid.Empty || !Issues.Contains(entry.Issue) || !keys.Add((entry.ItemId, entry.Issue)))
                throw new InvalidOperationException("Exception de qualité invalide ou dupliquée.");
        return ignores;
    }
    internal static string[] Resolve(string type, LibraryChoice[] libs, QualityProfile[] profiles)
    {
        var overrides=profiles.Where(p=>p.ItemType==type && libs.Any(l=>l.Id.ToString()==p.LibraryId)).ToArray();
        // An item belonging to multiple libraries is checked against the union of their rules.
        if(overrides.Length!=0)
        {
            var checks=overrides.SelectMany(p=>p.Checks);
            if(libs.Any(l=>!overrides.Any(p=>p.LibraryId==l.Id.ToString())))
                checks=checks.Concat(profiles.FirstOrDefault(p=>p.ItemType==type&&p.LibraryId=="*")?.Checks??Defaults().First(p=>p.ItemType==type).Checks);
            return checks.Distinct().ToArray();
        }
        return profiles.FirstOrDefault(p=>p.ItemType==type&&p.LibraryId=="*")?.Checks??Defaults().First(p=>p.ItemType==type).Checks;
    }
    // Local conservative lexical heuristic. No text is sent to external services.
    private static readonly HashSet<string> French = new("le la les un une des du de dans sur avec pour par qui que dont aux au est sont était étaient et mais ses son sa leur leurs cette ces ce cet lorsque alors même après avant entre sous sans plus comme tout tous elle elles il ils nous vous ne pas se en lui où".Split(' '));
    private static readonly HashSet<string> Foreign = new("the a an and of to from with for in is are was were his her their this that which who when they he she but not into on at as by then after before en el los las una unos unas del con por para que sus este esta como pero sin y und der die das den dem ein eine einer mit von für ist sind sich auf nicht als auch bei".Split(' ').Where(w=>!French.Contains(w)));
    internal static string? Language(string? value)
    {
        if(string.IsNullOrWhiteSpace(value)) return null;
        var words=Regex.Matches(value.ToLowerInvariant(),@"\p{L}+").Select(m=>m.Value).ToArray();
        int fr=words.Count(French.Contains), other=words.Count(Foreign.Contains);
        if(Regex.Matches(value,@"[\p{IsCJKUnifiedIdeographs}\p{IsHiragana}\p{IsKatakana}\p{IsCyrillic}\p{IsArabic}]").Count>=15 && fr<3) return "nonFrench";
        if(words.Length<12) return "languageSuspect";
        if(other>=5 && other>=fr*3+2) return "nonFrench";
        if(fr>=4 && fr>=other*2+1) return null;
        // Non-Latin writing is a strong indicator of non-French text.

        return "languageSuspect";
    }
    internal static IEnumerable<KeyValuePair<string,string>> Ids(BaseItem item) =>
        (item.ProviderIds??new Dictionary<string,string>()).Where(k=>Providers.Contains(k.Key,StringComparer.OrdinalIgnoreCase)&&!string.IsNullOrWhiteSpace(k.Value));
    // Do not validate unknown providers or try to contact any external service.
    internal static bool InvalidProviderId(string key,string? value)
    {
        if(string.IsNullOrWhiteSpace(value)) return false;
        if(!Providers.Contains(key,StringComparer.OrdinalIgnoreCase)) return false;
        var id=value.Trim();
        if(key.Equals("Imdb",StringComparison.OrdinalIgnoreCase)) return !Regex.IsMatch(id,@"^tt[0-9]{7,}$",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant) || id.Skip(2).All(c=>c=='0');
        return !Regex.IsMatch(id,@"^[0-9]+$",RegexOptions.CultureInvariant) || id.All(c=>c=='0');
    }
    internal static bool InvalidRating(string? value)
    {
        if(string.IsNullOrWhiteSpace(value)) return false;
        var rating=value.Trim();
        // Ratings vary widely by country. Only obviously malformed values or ages are flagged.
        if(Regex.IsMatch(rating,@"^(?:null|undefined|nan|n/?a|\?|[-_]+)$",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant)) return true;
        var age=Regex.Match(rating,@"^(?:(?:FR|FSK|PEGI)\s*[-:]?\s*)?[-+]?\s*(?<age>[0-9]{1,5})\s*\+?$",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
        if(age.Success) return int.Parse(age.Groups["age"].Value,System.Globalization.CultureInfo.InvariantCulture)>21;
        return !rating.Any(char.IsLetterOrDigit);
    }
    private static readonly Regex HtmlMarkup = new(@"</?(?:a|b|br|div|em|i|img|li|ol|p|span|strong|u|ul|h[1-6]|script|style|table|blockquote)\b[^>]*>|&(?:amp|lt|gt|quot|apos|nbsp|#[0-9]+|#x[0-9a-f]+);",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant|RegexOptions.Compiled);
    internal static bool HasHtml(string? value) => !string.IsNullOrWhiteSpace(value)&&HtmlMarkup.IsMatch(value);
    private static bool TechnicalTitle(string value) => Regex.IsMatch(value.Trim(),@"^(?:tt[0-9]{7,}|(?:tmdb|imdb|tvdb|anidb|anilist)\s*[:#]\s*[0-9]+|null|undefined|untitled|sans titre|unknown|inconnu|n/?a)$",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
    internal static bool SuspectTitles(string? title,string? original) =>
        !string.IsNullOrWhiteSpace(title)&&!string.IsNullOrWhiteSpace(original)&&
        !string.Equals(title.Trim(),original.Trim(),StringComparison.OrdinalIgnoreCase)&&
        TechnicalTitle(title)!=TechnicalTitle(original);
    internal static bool InvalidEpisodeNumber(int? season,int? start,int? end) =>
        start.HasValue && (start.Value<0 || (start.Value==0 && season is >0) || (end.HasValue && end.Value<start.Value)) || season is <0;
    internal static HashSet<Guid> OverlappingEpisodes(IEnumerable<(Guid Id,Guid Series,int Season,int Start,int End)> episodes)
    {
        var overlaps=new HashSet<Guid>();
        foreach(var group in episodes.GroupBy(e=>(e.Series,e.Season)))
        {
            int? maxEnd=null;Guid owner=Guid.Empty;
            foreach(var e in group.OrderBy(e=>e.Start).ThenByDescending(e=>e.End))
            {
                if(maxEnd.HasValue && e.Start<=maxEnd.Value){overlaps.Add(owner);overlaps.Add(e.Id);}
                if(!maxEnd.HasValue || e.End>maxEnd.Value){maxEnd=e.End;owner=e.Id;}
            }
        }
        return overlaps;
    }
    internal static bool Dup(IEnumerable<string>? values) => (values??[]).Where(x=>!string.IsNullOrWhiteSpace(x)).GroupBy(x=>x.Trim(),StringComparer.OrdinalIgnoreCase).Any(g=>g.Count()>1);
}

internal sealed partial class Cleaner
{
    private static string QualityPath => Path.Combine(Path.GetDirectoryName(Plugin.BackupPath)!,"quality-latest.json");
    internal QualitySchema GetQualitySchema()=>new(QualityRules.Types,QualityRules.Checks,QualityRules.Defaults());
    internal QualityProfile[] GetQualityProfiles()
    {
        var cfg=Plugin.Configuration;
        var profiles=cfg.QualityProfiles??[];
        // Preserve the explicit 0.5.0 selections, adding the controls migrated from Audit.
        if(cfg.QualityRulesVersion>=1)return profiles;
        return profiles.Select(p=>new QualityProfile{ItemType=p.ItemType,LibraryId=p.LibraryId,
            Checks=p.Checks.Length==0?[]:p.Checks.Concat(QualityRules.MaintenanceChecks(p.ItemType)).Distinct().ToArray()}).ToArray();
    }
    internal QualityProfile[] SaveQualityProfiles(QualityProfile[] profiles)
    {
        var valid=QualityRules.Validate(profiles,Libraries().Select(l=>l.Id).ToHashSet());
        var cfg=Plugin.Configuration; cfg.QualityProfiles=valid; cfg.QualityRulesVersion=1; Plugin.UpdateConfiguration(cfg);
        return valid;
    }
    internal QualityReport? LatestQuality()
    {
        if(!File.Exists(QualityPath)) return null;
        using var stream=File.OpenRead(QualityPath);
        var raw=System.Text.Json.JsonSerializer.Deserialize<QualityRaw>(stream,Json);
        return raw is null?null:QualitySummary(raw);
    }
    internal QualityReport IgnoreQuality(QualityIgnoreRequest request) => IgnoreQualityBatch([request]);
    internal QualityReport IgnoreQualityBatch(QualityIgnoreRequest[] requests)
    {
        if(requests is null||requests.Length==0||requests.Length>5000||requests.Any(r=>r is null||r.ItemId==Guid.Empty||!QualityRules.Issues.Contains(r.Issue))||
            requests.Select(r=>(r.ItemId,r.Issue)).Distinct().Count()!=requests.Length)
            throw new InvalidOperationException("Sélection d’anomalies invalide.");
        var raw=File.Exists(QualityPath)?System.Text.Json.JsonSerializer.Deserialize<QualityRaw>(File.ReadAllText(QualityPath),Json):null;
        var available=raw?.Findings.SelectMany(r=>r.Issues.Select(i=>(r.Id,i))).ToHashSet();
        if(raw is null||available is null||requests.Any(r=>!available.Contains((r.ItemId,r.Issue))))throw new InvalidOperationException("Une anomalie est absente du dernier rapport.");
        var cfg=Plugin.Configuration;
        var keys=requests.Select(r=>(r.ItemId,r.Issue)).ToHashSet();
        var ignores=(cfg.QualityIgnores??[]).Where(x=>!keys.Contains((x.ItemId,x.Issue))).ToList();
        ignores.AddRange(requests.Where(r=>r.Ignored).Select(r=>new QualityIgnore{ItemId=r.ItemId,Issue=r.Issue}));
        cfg.QualityIgnores=ignores.ToArray(); Plugin.UpdateConfiguration(cfg);
        return QualitySummary(raw);
    }
    internal int PruneQualityIgnores()
    {
        var cfg=Plugin.Configuration;var old=cfg.QualityIgnores??[];
        var deleted=old.Select(r=>r.ItemId).Distinct().Where(id=>library.GetItemById(id) is null).ToHashSet();
        if(deleted.Count==0)return 0;
        cfg.QualityIgnores=old.Where(r=>!deleted.Contains(r.ItemId)).ToArray();Plugin.UpdateConfiguration(cfg);
        return old.Length-cfg.QualityIgnores.Length;
    }
    internal QualityReport QualitySummary(QualityRaw raw)
    {
        var ignored=(Plugin.Configuration.QualityIgnores??[]).Select(x=>(x.ItemId,x.Issue)).ToHashSet();
        var rows=raw.Findings.Select(r=>new QualityRow(r.Id,r.Name,r.Type,r.DateCreated,r.Libraries,r.Issues.Select(i=>new QualityIssue(i,ignored.Contains((r.Id,i)),QualityRules.Severity(i,r.Type))).ToArray())).ToArray();
        var active=rows.Where(r=>r.Issues.Any(i=>!i.Ignored)).ToArray();
        var counts=active.SelectMany(r=>r.Issues.Where(i=>!i.Ignored)).GroupBy(i=>i.Code).ToDictionary(g=>g.Key,g=>g.Count());
        // Each medium has one contribution, determined by its most severe active finding.
        var anomalyMedia=0;
        var warningOnlyMedia=0;
        foreach(var row in active)
        {
            if(row.Issues.Any(i=>!i.Ignored&&i.Severity=="anomaly")) anomalyMedia++;
            else if(row.Issues.Any(i=>!i.Ignored&&i.Severity=="warning")) warningOnlyMedia++;
        }
        var severity=active.SelectMany(r=>r.Issues.Where(i=>!i.Ignored)).GroupBy(i=>i.Severity).ToDictionary(g=>g.Key,g=>g.Count());
        var libraryPenalties = new Dictionary<Guid,(int Anomalies,int Warnings)>();
        foreach (var finding in raw.Findings)
        {
            if (finding.LibraryIssues is null) continue;
            foreach (var (libraryId, issues) in finding.LibraryIssues)
            {
                var current = libraryPenalties.GetValueOrDefault(libraryId);
                var severities = issues.Where(i => !ignored.Contains((finding.Id,i))).Select(i => QualityRules.Severity(i,finding.Type)).ToArray();
                if (severities.Contains("anomaly")) current.Anomalies++;
                else if (severities.Contains("warning")) current.Warnings++;
                libraryPenalties[libraryId] = current;
            }
        }
        var libraryScores = raw.LibraryTotals?.Select(t =>
        {
            var p = libraryPenalties.GetValueOrDefault(t.Library.Id);
            return new QualityLibraryScore(t.Library,t.TotalItems,QualityRules.Score(t.TotalItems,p.Anomalies,p.Warnings),p.Anomalies,p.Warnings);
        }).ToArray();
        return new(raw.TotalItems,active.Length,rows.Sum(r=>r.Issues.Count(i=>i.Ignored)),QualityRules.Score(raw.TotalItems,anomalyMedia,warningOnlyMedia),
            counts,rows,raw.CreatedUtc,severity,anomalyMedia+warningOnlyMedia,anomalyMedia,warningOnlyMedia,libraryScores);
    }
    internal QualityReport ScanQuality(CancellationToken ct,IProgress<double>? progress=null)
    {
        var custom=GetQualityProfiles();
        var profiles=custom.Concat(QualityRules.Defaults().Where(d=>!custom.Any(p=>p.ItemType==d.ItemType&&p.LibraryId=="*"))).ToArray();
        var items=AllMedia(MaintenanceRules.MediaKinds,ct);
        var known=Libraries().ToDictionary(l=>l.Id);
        var config=Settings();
        var allSeries=items.Where(i=>i.GetBaseItemKind().ToString()=="Series").Select(i=>i.Id).ToHashSet();
        // Use the entire library, not just the enabled audit candidates, to determine season occupancy.
        var seasons=items.Where(i=>i.GetBaseItemKind().ToString()=="Season").ToDictionary(i=>i.Id);
        var episodes=items.Where(i=>i.GetBaseItemKind().ToString()=="Episode").ToArray();
        var occupiedSeasons=new HashSet<Guid>();
        var occupiedNumbers=new HashSet<(Guid Series,int Number)>();
        var numbering=new List<(Guid Id,Guid Series,int Season,int Start,int End)>();
        var seasonMismatches=new HashSet<Guid>();
        foreach(var episode in episodes)
        {
            ct.ThrowIfCancellationRequested();
            var series=ResolveSeries(episode);
            var seasonId=episode is Episode e && e.SeasonId!=Guid.Empty?e.SeasonId:episode.ParentId;
            var seasonNumber=episode.ParentIndexNumber;
            var end=episode is Episode realEpisode?realEpisode.IndexNumberEnd:null;
            if(seasons.TryGetValue(seasonId,out var actualSeason))
            {
                occupiedSeasons.Add(seasonId);
                if(actualSeason.IndexNumber.HasValue && seasonNumber.HasValue && actualSeason.IndexNumber!=seasonNumber)
                    seasonMismatches.Add(episode.Id);
                seasonNumber=actualSeason.IndexNumber??seasonNumber;
                if(series==Guid.Empty)series=ResolveSeries(actualSeason);
            }
            else if(series!=Guid.Empty && seasonNumber is int n)occupiedNumbers.Add((series,n));
            if(series!=Guid.Empty && seasonNumber is int number && episode.IndexNumber is int start && !QualityRules.InvalidEpisodeNumber(number,start,end))
                numbering.Add((episode.Id,series,number,start,end??start));
        }
        var overlapping=QualityRules.OverlappingEpisodes(numbering);
        var locks=LockRules.Resolve(config.LockPolicies);
        var map=TagRules.MakeMap(config.AllowedTags,config.Aliases);
        var scope=config.Scope??new CleanupScope();
        var selected=scope.LibraryIds.ToHashSet();
        var candidates=new List<(BaseItem Item,string Type,LibraryChoice[] Libs,string[] Checks,Dictionary<Guid,string[]> LibraryChecks)>();
        var libraryTotals=known.Keys.ToDictionary(id=>id,id=>0);
        foreach(var item in items)
        {
            ct.ThrowIfCancellationRequested();
            var libs=library.GetCollectionFolders(item).Where(f=>known.ContainsKey(f.Id)).Select(f=>known[f.Id]).DistinctBy(l=>l.Id).ToArray();
            var type=item.GetBaseItemKind().ToString();
            var checks=QualityRules.Resolve(type,libs,profiles);
            if(checks.Length>0)
            {
                var libraryChecks=libs.Select(l=>(l.Id,Checks:QualityRules.Resolve(type,[l],profiles))).Where(x=>x.Checks.Length>0).ToDictionary(x=>x.Id,x=>x.Checks);
                foreach(var id in libraryChecks.Keys)libraryTotals[id]++;
                candidates.Add((item,type,libs,checks,libraryChecks));
            }
        }
        // Identical provider IDs on different same-type items and matching movie/series title + year are possible duplicates, never auto-corrected.
        var idGroups=candidates.SelectMany(c=>QualityRules.Ids(c.Item).Select(p=>(Key:c.Type+"|"+p.Key.ToUpperInvariant()+"|"+p.Value.Trim().ToUpperInvariant(),c.Item.Id)))
            .GroupBy(x=>x.Key).Where(g=>g.Select(x=>x.Id).Distinct().Count()>1).SelectMany(g=>g.Select(x=>x.Id)).ToHashSet();
        var nameGroups=candidates.Where(c=>c.Type is "Movie" or "Series" && !string.IsNullOrWhiteSpace(c.Item.Name) && c.Item.ProductionYear.HasValue)
            .SelectMany(c=>c.Libs.Select(l=>(Key:(l.Id,c.Type,c.Item.Name.Trim().ToUpperInvariant(),c.Item.ProductionYear),c.Item.Id)))
            .GroupBy(x=>x.Key).Where(g=>g.Select(x=>x.Id).Distinct().Count()>1).SelectMany(g=>g.Select(x=>(LibraryId:x.Key.Id,ItemId:x.Id))).ToHashSet();
        var nameGroupItems=nameGroups.Select(x=>x.Item2).ToHashSet();
        var findings=new List<QualityFinding>();
        int done=0;
        foreach(var c in candidates)
        {
            ct.ThrowIfCancellationRequested();
            var item=c.Item; var issues=new List<string>();
            bool On(string s)=>c.Checks.Contains(s);
            void Flag(string check,bool fail,string code){if(On(check)&&fail)issues.Add(code);}
            Flag("title",string.IsNullOrWhiteSpace(item.Name),"missingTitle");
            Flag("overview",string.IsNullOrWhiteSpace(item.Overview),"missingOverview");
            Flag("date",item.PremiereDate is null,"missingDate");
            Flag("genres",Missing(item.Genres),"missingGenres"); Flag("studios",Missing(item.Studios),"missingStudios");
            foreach(var (check,image,code) in new[]{("primary",ImageType.Primary,"missingPrimary"),("logo",ImageType.Logo,"missingLogo"),("backdrop",ImageType.Backdrop,"missingBackdrop"),("thumb",ImageType.Thumb,"missingThumb")})
                if(On(check)&&!item.HasImage(image)) issues.Add(code);
            Flag("provider",!QualityRules.Ids(item).Any(),"missingProvider");
            if(On("providerFormat")&&c.Type is "Movie" or "Series" or "Season" or "Episode")
                Flag("providerFormat",QualityRules.Ids(item).Any(p=>QualityRules.InvalidProviderId(p.Key,p.Value)),"invalidProviderId");
            if(c.Type is "Movie" or "Series")
            {
                Flag("ageRating",string.IsNullOrWhiteSpace(item.OfficialRating),"missingAgeRating");
                Flag("ageRating",QualityRules.InvalidRating(item.OfficialRating),"invalidAgeRating");
                Flag("titleConsistency",QualityRules.SuspectTitles(item.Name,item.OriginalTitle),"suspectTitle");
            }
            if(On("html"))Flag("html",QualityRules.HasHtml(item.Name)||QualityRules.HasHtml(item.OriginalTitle)||QualityRules.HasHtml(item.Overview),"residualHtml");
            if(c.Type=="Episode" && On("episodeNumbers"))
            {
                Flag("episodeNumbers",!item.IndexNumber.HasValue,"missingEpisodeNumber");
                Flag("episodeNumbers",QualityRules.InvalidEpisodeNumber(item.ParentIndexNumber,item.IndexNumber,item is Episode actual?actual.IndexNumberEnd:null),"invalidEpisodeNumber");
                Flag("episodeNumbers",overlapping.Contains(item.Id),"duplicateEpisodeNumber");
                Flag("episodeNumbers",seasonMismatches.Contains(item.Id),"seasonNumberMismatch");
            }
            if(c.Type=="Season" && On("emptySeason"))
            {
                var parent=ResolveSeries(item);
                Flag("emptySeason",!occupiedSeasons.Contains(item.Id)&&!(parent!=Guid.Empty&&item.IndexNumber is int no&&occupiedNumbers.Contains((parent,no))),"emptySeason");
            }
            if(On("language")&&QualityRules.Language(item.Overview) is string language)issues.Add(language);
            Flag("contradictions",item.PremiereDate is DateTime d && item.ProductionYear is int y && d.Year!=y,"dateConflict");
            Flag("duplicates",QualityRules.Dup(item.Genres),"duplicateGenres");Flag("duplicates",QualityRules.Dup(item.Studios),"duplicateStudios");
            Flag("duplicates",idGroups.Contains(item.Id),"duplicateProvider");Flag("duplicates",nameGroupItems.Contains(item.Id),"duplicateTitle");
            Flag("duplicates",QualityRules.Dup(item.Tags),"duplicateTags");
            if(On("seriesHierarchy")&&c.Type is "Season" or "Episode")
            {
                if(!Missing(item.Studios))issues.Add("childStudios");
                if(!allSeries.Contains(ResolveSeries(item)))issues.Add("orphanSeries");
            }
            if(On("maintenanceTags")&&map.Count>0&&scope.ItemTypes.Contains(c.Type)&&InScope(item,scope,selected))
            {
                var tags=item.Tags??[];
                if(tags.Any(t=>string.IsNullOrWhiteSpace(t)||!map.ContainsKey(t.Trim())))issues.Add("disallowedTags");
                if(tags.Any(t=>t is not null&&map.TryGetValue(t.Trim(),out var canonical)&&t!=canonical))issues.Add("noncanonicalTags");
            }
            if(On("maintenanceLocks")&&LockRules.Plan(item,locks[c.Type]) is not null)issues.Add("lockPolicy");
            if(issues.Count>0)
            {
                var libraryIssues=c.LibraryChecks.ToDictionary(k=>k.Key,k=>issues.Where(i=>k.Value.Contains(QualityRules.CheckForIssue(i)) && (i!="duplicateTitle" || nameGroups.Contains((k.Key,item.Id)))).ToArray());
                findings.Add(new(item.Id,item.Name??"",c.Type,item.DateCreated,c.Libs,issues.ToArray(),libraryIssues));
            }
            if(++done%100==0)progress?.Report(done*100.0/Math.Max(1,candidates.Count));
        }
        ct.ThrowIfCancellationRequested();
        var raw=new QualityRaw(candidates.Count,findings.OrderBy(r=>r.Name,StringComparer.OrdinalIgnoreCase).ThenBy(r=>r.Id).ToArray(),DateTimeOffset.UtcNow,known.Values.Select(l=>new QualityLibraryTotal(l,libraryTotals[l.Id])).ToArray());
        Directory.CreateDirectory(Path.GetDirectoryName(QualityPath)!);
        var tmp=QualityPath+"."+Guid.NewGuid().ToString("N")+".tmp";
        try{using(var stream=File.Create(tmp)) System.Text.Json.JsonSerializer.Serialize(stream,raw,ApiJson);ct.ThrowIfCancellationRequested();File.Move(tmp,QualityPath,true);}
        finally{if(File.Exists(tmp))File.Delete(tmp);}
        progress?.Report(100);
        return QualitySummary(raw);
    }
}
