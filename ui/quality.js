function csvCell(value){let text=String(value??"");if(/^[\s]*[=+@-]/.test(text)||/^[\t\r\n]/.test(text))text="'"+text;return '"'+text.replace(/"/g,'""')+'"';}
const lqCheckNames={title:"Titre",overview:"Synopsis",date:"Date de sortie",genres:"Genres",studios:"Studios",primary:"Affiche principale",logo:"Logo",backdrop:"Arrière-plan",thumb:"Miniature",provider:"Au moins un identifiant externe",language:"Synopsis en français",contradictions:"Métadonnées contradictoires",duplicates:"Doublons possibles (médias, tags, genres et studios)",maintenanceTags:"Tags conformes aux règles de maintenance",maintenanceLocks:"Verrouillages conformes",seriesHierarchy:"Cohérence des saisons et épisodes",episodeNumbers:"Numérotation des épisodes",emptySeason:"Saisons sans épisode",ageRating:"Classification par âge",providerFormat:"Format des identifiants externes",html:"Balises HTML résiduelles",titleConsistency:"Cohérence titre / titre original"};
const lqIssueNames={...baseIssueLabels,missingDate:"Date de sortie manquante",missingPrimary:"Affiche principale manquante",missingLogo:"Logo manquant",missingBackdrop:"Arrière-plan manquant",missingThumb:"Miniature manquante",missingProvider:"Aucun identifiant TMDB, IMDb, TVDB, AniList ou AniDB",nonFrench:"Synopsis probablement non français",languageSuspect:"Langue du synopsis incertaine",dateConflict:"Année et date de sortie contradictoires",duplicateProvider:"Identifiant externe partagé (doublon possible)",duplicateTitle:"Titre et année identiques dans la bibliothèque (doublon possible)",missingEpisodeNumber:"Numéro d’épisode manquant",invalidEpisodeNumber:"Numérotation d’épisode invalide",duplicateEpisodeNumber:"Numéros d’épisodes en double ou superposés",seasonNumberMismatch:"Numéro de saison incohérent",emptySeason:"Saison sans épisode",missingAgeRating:"Classification par âge manquante",invalidAgeRating:"Classification par âge suspecte",invalidProviderId:"Identifiant externe mal formé",residualHtml:"Balises HTML ou entités résiduelles",suspectTitle:"Titre ou titre original suspect (valeur technique)"};
let lqSchema=null,lqProfiles=[],lqReport=null,lqPage=0,lqChanges=new Map(),lqSelection=new Map(),lqDisplayedType="*",lqDisplayedLibrary="*";
function lqOptions(target,entries,selected){target.replaceChildren();for(const [v,t] of entries){const opt=el("option",t);opt.value=v;target.append(opt);}if(entries.some(e=>e[0]===selected))target.value=selected;}
function lqCurrentChecks(t,l){
 const explicit=lqProfiles.find(p=>p.itemType===t&&p.libraryId===l);
 const base=lqProfiles.find(p=>p.itemType===t&&p.libraryId==="*")||lqSchema.defaults.find(p=>p.itemType===t);
 return (explicit||base)?.checks||[];
}
function lqSelectedTypes(){const t=$("lqType").value;return t==="*"?lqSchema.types:[t];}
function lqRenderProfile(){
 if(!lqSchema)return;
 lqChanges.clear();
 const t=$("lqType").value,l=$("lqLibrary").value,ts=lqSelectedTypes();
 lqDisplayedType=t;lqDisplayedLibrary=l;
 $("lqInherited").textContent=t==="*"?"Une case partiellement cochée signifie que le contrôle est actif pour certains types seulement. Modifier une case applique ce changement aux types du périmètre sélectionné ; les autres règles restent intactes. Les profils de bibliothèque explicites restent prioritaires.":
 lqProfiles.some(p=>p.itemType===t&&p.libraryId===l)?"Profil personnalisé enregistré.":l==="*"?"Profil par défaut du type.":"Règles héritées de ce type de média.";
 const box=$("lqChecks");box.replaceChildren();
 for(const k of lqSchema.checks){
  const n=ts.filter(type=>lqCurrentChecks(type,l).includes(k)).length,lab=el("label",undefined,"tc-pill"),cb=el("input");
  cb.type="checkbox";cb.value=k;cb.checked=n===ts.length;cb.indeterminate=n>0&&n<ts.length;cb.dataset.lock="1";
  cb.onchange=()=>{lqChanges.set(k,cb.checked);message("Règles modifiées : enregistre-les avant de lancer une analyse.");updateButtons();};
  lab.append(cb,document.createTextNode(" "+(lqCheckNames[k]||k)));
  if(t==="*"&&n>0&&n<ts.length)lab.append(el("small",n+"/"+ts.length+" types","tc-muted"));
  box.append(lab);
 }
 updateButtons();
}
async function lqLoad(){
 if(!lqSchema){
  lqSchema=await request("quality/schema");lqProfiles=await request("quality/profiles");
  lqOptions($("lqType"),[["*","Tous les types"],...lqSchema.types.map(t=>[t,mediaTypes[t]||t])],"*");
  lqOptions($("lqLibrary"),[["*","Toutes les bibliothèques"],...libraries.map(l=>[l.id,l.name])]);lqRenderProfile();
 }
 const r=await request("quality/latest");$("lqStartup").checked=!!r.startupEnabled;$("lqStartup").disabled=false;lqSetReport(r.report);
}
async function lqSaveProfile(reset){
 const l=$("lqLibrary").value,ts=lqSelectedTypes();
 if(reset&&!window.confirm("Rétablir les règles pour la sélection actuelle ?"))return;
 let profiles=lqProfiles.slice();
 for(const t of ts){
  if(reset){profiles=profiles.filter(p=>!(p.itemType===t&&p.libraryId===l));continue;}
  const old=lqCurrentChecks(t,l),next=new Set(old);
  for(const [k,on] of lqChanges){if(on)next.add(k);else next.delete(k);}
  if(old.length===next.size&&old.every(k=>next.has(k)))continue;
  profiles=profiles.filter(p=>!(p.itemType===t&&p.libraryId===l));
  profiles.push({itemType:t,libraryId:l,checks:[...next]});
 }
 lqProfiles=await request("quality/profiles","POST",profiles);lqRenderProfile();message("Règles enregistrées. Relance l’analyse pour actualiser le rapport.");
}
function lqSetReport(r){
 lqReport=r;lqPage=0;lqSelection.clear();
 const knownLibraries=new Map(libraries.map(l=>[l.id,l.name]));
 if(r)for(const f of r.findings)for(const l of f.libraries)if(!knownLibraries.has(l.id))knownLibraries.set(l.id,l.name);
 const libEntries=[["all","Toutes les bibliothèques"],...knownLibraries];
 lqOptions($("lqFilterLibrary"),libEntries,$("lqFilterLibrary").value);
 lqOptions($("lqFilterType"),[["all","Tous les types"],...Object.entries(mediaTypes)],$("lqFilterType").value);
 const issues=r?Array.from(new Set(r.findings.flatMap(x=>x.issues.map(i=>i.code)))).sort():[];
 lqOptions($("lqFilterIssue"),[["all","Toutes les anomalies"],...issues.map(i=>[i,lqIssueNames[i]||i])],$("lqFilterIssue").value);
 lqRestoreFilters();lqRenderReport();
}
const lqFilterIds=["lqFilterLibrary","lqFilterType","lqSeverity","lqFilterIssue","lqFilterIgnored","lqFrom","lqTo","lqSearch"];
function lqFilterKey(){return "library-quality-052-filters:"+window.ApiClient.getUrl("");}
function lqRestoreFilters(){try{const f=JSON.parse(localStorage.getItem(lqFilterKey())||"{}");for(const id of lqFilterIds){const node=$(id);if(f[id]!==undefined&&(node.tagName!=="SELECT"||Array.from(node.options).some(o=>o.value===f[id])))node.value=f[id];}}catch{}}
function lqSaveFilters(){try{localStorage.setItem(lqFilterKey(),JSON.stringify(Object.fromEntries(lqFilterIds.map(id=>[id,$(id).value]))));}catch{}}
function lqRows(){
 if(!lqReport)return [];
 const lib=$("lqFilterLibrary").value,type=$("lqFilterType").value, issue=$("lqFilterIssue").value,severity=$("lqSeverity").value,status=$("lqFilterIgnored").value,from=$("lqFrom").value,to=$("lqTo").value,q=fold($("lqSearch").value);
 return lqReport.findings.filter(r=>{const added=r.dateCreated?.slice(0,10)||"";return(type==="all"||r.type===type)&&(lib==="all"||r.libraries.some(l=>l.id===lib))&&(!from||added>=from)&&(!to||added<=to)&&(!q||fold(r.name).includes(q));}).map(r=>({...r,issues:r.issues.filter(i=>(issue==="all"||i.code===issue)&&(severity==="all"||lqSeverityOf(i,r.type)===severity)&&(status==="all"||(status==="ignored")===i.ignored))})).filter(r=>r.issues.length);
}
function lqSeverityOf(i,type){return i.severity??(i.code==="missingOverview"&&["Episode","Season"].includes(type)?"warning":["missingTitle","missingOverview","missingDate","missingPrimary","missingProvider","missingEpisodeNumber","invalidEpisodeNumber"].includes(i.code)?"anomaly":["nonFrench","languageSuspect","dateConflict","duplicateProvider","duplicateTitle","duplicateEpisodeNumber","seasonNumberMismatch","invalidAgeRating","suspectTitle"].includes(i.code)?"review":"warning");}
const severityLabels={anomaly:"Anomalie",warning:"Avertissement",review:"À vérifier"};
function lqKey(r,i){return r.id+"|"+i.code;}
function lqToggle(r,i,on){const k=lqKey(r,i);if(on)lqSelection.set(k,{itemId:r.id,issue:i.code,ignored:i.ignored});else lqSelection.delete(k);}
function lqRow(r){
 const row=el("div",undefined,"tc-entry"),tags=el("div",undefined,"tc-tags");
 const link=el("a",r.name||"(sans titre)","tc-compact");link.href="#/details?id="+encodeURIComponent(r.id);link.target="_blank";link.rel="noopener noreferrer";link.title="Ouvrir la fiche dans un nouvel onglet";
 row.append(link,el("div",(mediaTypes[r.type]||r.type)+" · "+(r.libraries.map(l=>l.name).join(", ")||"Sans bibliothèque identifiée")+" · "+date(r.dateCreated),"tc-muted"));
 for(const i of r.issues){const box=el("div",undefined,"tc-pill");const cb=el("input");cb.type="checkbox";cb.dataset.lock="1";cb.checked=lqSelection.has(lqKey(r,i));cb.setAttribute("aria-label","Sélectionner "+(lqIssueNames[i.code]||i.code));cb.onchange=()=>{lqToggle(r,i,cb.checked);updateButtons();};box.append(cb,el("span",severityLabels[lqSeverityOf(i,r.type)],"tc-severity "+lqSeverityOf(i,r.type)),el("span",(lqIssueNames[i.code]||i.code)+(i.ignored?" (ignorée)":"")));const b=button(i.ignored?"Réactiver":"Ignorer",()=>run(async()=>{const result=await request("quality/ignore","POST",{itemId:r.id,issue:i.code,ignored:!i.ignored});lqSetReport(result);message(i.ignored?"Anomalie réactivée.":"Anomalie ignorée.");}));box.append(b);tags.append(box);}row.append(tags);return row;
}
function lqRenderReport(){
 const box=$("lqSummary"),list=$("lqList"),pages=$("lqPages");box.replaceChildren();list.replaceChildren();pages.replaceChildren();
 $("lqResults").hidden=!lqReport;
 if(!lqReport){box.append(el("p","Aucune analyse réalisée.","tc-muted"));updateButtons();return;}
 const r=lqReport,st=el("div",undefined,"tc-stats");
 const counts=r.severityCounts??Object.fromEntries(["anomaly","warning","review"].map(k=>[k,r.findings.reduce((n,x)=>n+x.issues.filter(i=>!i.ignored&&lqSeverityOf(i,x.type)===k).length,0)]));
 stats(st,[[r.totalItems,"Médias analysés"],[counts.anomaly??0,"Anomalies"],[counts.warning??0,"Avertissements"],[counts.review??0,"À vérifier"],[r.ignoredIssues,"Anomalies ignorées"]]);
 const score=el("div",undefined,"tc-stat");score.append(el("span","Qualité globale","tc-muted"),el("strong",r.globalQuality==null?"—":r.globalQuality.toLocaleString("fr-FR")+" %"));st.prepend(score);box.append(st);
 if(r.anomalyMedia!=null&&r.warningOnlyMedia!=null)box.append(el("p",fmt(r.anomalyMedia)+" média(s) avec anomalie · "+fmt(r.warningOnlyMedia)+" média(s) avec avertissements uniquement.","tc-muted"));
 box.append(el("p","Dernière analyse : "+date(r.createdUtc)+". Résultats à actualiser après modification des médias ou règles.","tc-muted"));
 if(r.libraryScores==null)box.append(el("p","Relance l’analyse pour obtenir les scores par bibliothèque.","tc-muted"));
 else if(r.libraryScores.length){
  const grid=el("div",undefined,"tc-stats");
  for(const s of r.libraryScores){const card=el("div",undefined,"tc-stat");card.append(el("span",s.library.name,"tc-muted"),el("strong",s.score==null?"—":s.score.toLocaleString("fr-FR")+" %"),el("span",fmt(s.totalItems)+" média(s) analysé(s)","tc-muted"));grid.append(card);}
  box.append(el("h3","Scores par bibliothèque"),grid);
 }
 const counters=el("div",undefined,"tc-tags");for(const [code,n] of Object.entries(r.counts).sort((a,b)=>b[1]-a[1]))counters.append(button((lqIssueNames[code]||code)+" · "+fmt(n),()=>{$("lqFilterIssue").value=code;$("lqFilterIgnored").value="active";lqPage=0;lqSaveFilters();lqRenderReport();}));box.append(counters);
 const rows=lqRows();lqPage=Math.max(0,Math.min(lqPage,Math.ceil(rows.length/pageSize)-1));list.append(el("p",fmt(rows.length)+" média(s) correspondant aux filtres.","tc-muted"));for(const row of rows.slice(lqPage*pageSize,(lqPage+1)*pageSize))list.append(lqRow(row));paging(pages,rows.length,lqPage,n=>{lqPage=n;lqRenderReport();});updateButtons();
}
function lqExport(){
 const rows=[["Identifiant","Titre","Type","Bibliothèques","Date d’ajout","Gravité","Anomalie","Ignorée"],...lqRows().flatMap(r=>r.issues.map(i=>[r.id,r.name,mediaTypes[r.type]||r.type,r.libraries.map(l=>l.name).join(" | "),r.dateCreated,severityLabels[lqSeverityOf(i,r.type)],lqIssueNames[i.code]||i.code,i.ignored?"Oui":"Non"]))];
 const blob=new Blob(["\uFEFF"+rows.map(r=>r.map(csvCell).join(";")).join("\r\n")],{type:"text/csv;charset=utf-8"}),url=URL.createObjectURL(blob),a=el("a");a.href=url;a.download="LibraryQuality-rapport.csv";a.click();setTimeout(()=>URL.revokeObjectURL(url),1000);
}
$("lqType").onchange=$("lqLibrary").onchange=()=>{
 if(lqChanges.size&&!window.confirm("Abandonner les modifications non enregistrées de ces règles ?")){
  $("lqType").value=lqDisplayedType;$("lqLibrary").value=lqDisplayedLibrary;return;
 }
 lqRenderProfile();
};
$("lqSave").onclick=()=>run(()=>lqSaveProfile(false));$("lqReset").onclick=()=>run(()=>lqSaveProfile(true));
$("lqStartup").onchange=()=>{const enabled=$("lqStartup").checked;run(async()=>{try{const result=await request("quality/startup","POST",enabled);$("lqStartup").checked=result.startupEnabled;message("Analyse au démarrage : "+(result.startupEnabled?"activée":"désactivée")+".");}catch(e){$("lqStartup").checked=!enabled;throw e;}});};
$("lqScan").onclick=()=>run(async()=>{if(dirty||lqChanges.size)throw Error("Enregistre d’abord la configuration et les règles.");await finishJob("quality",await startJob("quality"));});
$("lqExport").onclick=lqExport;
for(const id of ["lqFilterLibrary","lqFilterType","lqSeverity","lqFilterIssue","lqFilterIgnored","lqFrom","lqTo","lqSearch"])$(id).oninput=()=>{lqPage=0;lqSaveFilters();lqRenderReport();};

$("lqSelectPage").onclick=()=>{for(const r of lqRows().slice(lqPage*pageSize,(lqPage+1)*pageSize))for(const i of r.issues)lqToggle(r,i,true);lqRenderReport();};
$("lqClearSelection").onclick=()=>{lqSelection.clear();lqRenderReport();};
async function lqBatchIgnore(ignored){
 const rows=[...lqSelection.values()].filter(i=>i.ignored!==ignored).map(i=>({...i,ignored}));
 if(!rows.length)return;
 if(!window.confirm((ignored?"Ignorer ":"Réactiver ")+rows.length+" anomalie(s) sélectionnée(s) ?"))return;
 lqSetReport(await request("quality/ignore-batch","POST",rows));message("Exceptions mises à jour.");
}
$("lqIgnoreSelected").onclick=()=>run(()=>lqBatchIgnore(true));
$("lqRestoreSelected").onclick=()=>run(()=>lqBatchIgnore(false));
$("lqPrune").onclick=()=>run(async()=>{if(!window.confirm("Supprimer les exceptions des médias qui n’existent plus ?"))return;const r=await request("quality/prune-ignores","POST");message(fmt(r.deleted)+" référence(s) nettoyée(s).");await lqLoad();});
