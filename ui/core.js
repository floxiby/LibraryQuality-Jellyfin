(function(){
"use strict";
const page=document.querySelector("#libraryQuality100Page");
if(!page||page.dataset.initialized)return;
page.dataset.initialized="1";
const $=id=>page.querySelector("#"+id);
const el=(tag,txt,cls)=>{const n=document.createElement(tag);if(txt!==undefined)n.textContent=txt;if(cls)n.className=cls;return n};
const types={Movie:"Films",Series:"Séries",Episode:"Épisodes",BoxSet:"Collections"};
const mediaTypes={...types,Season:"Saisons",Audio:"Pistes audio",AudioBook:"Livres audio",Book:"Livres",MusicAlbum:"Albums musicaux",MusicArtist:"Artistes musicaux",MusicVideo:"Clips",Photo:"Photos",PhotoAlbum:"Albums photo",Playlist:"Listes de lecture",Recording:"Enregistrements",Trailer:"Bandes-annonces",Video:"Vidéos"};
const rules={
 cleanup:{name:"Nettoyage des tags",description:"Retire les tags hors liste blanche et applique les fusions selon le périmètre enregistré.",schedule:"scheduledEnabled"},
 lockTags:{name:"Gestion des verrouillages",description:"Applique la politique par champ et type de média. Ne change pas le verrouillage complet.",schedule:"lockTags"},
 studios:{name:"Studios des séries",description:"Retire les studios des saisons et épisodes. Si la série n'en a aucun, les studios des enfants sont d'abord transférés à la série. Films inchangés.",schedule:"studios"},
 propagate:{name:"Tags des collections",description:"Ajoute les tags autorisés aux médias des collections, y compris les collections imbriquées. Les saisons et épisodes sont exclus. Aucun tag n'est retiré.",schedule:"propagate"}
};
const batchOrder=["cleanup","studios","propagate","lockTags"];
const fieldLabels={Name:"Titre",OriginalTitle:"Titre original",SortName:"Titre de tri",Overview:"Synopsis",Genres:"Genres",Studios:"Studios",Tags:"Tags",Cast:"Distribution",People:"Personnes",ProductionLocations:"Lieux de production",OfficialRating:"Classification",CommunityRating:"Note communautaire",CriticRating:"Note critique",ProductionYear:"Année",PremiereDate:"Date de sortie",EndDate:"Date de fin",Runtime:"Durée",RunTimeTicks:"Durée",ProviderIds:"Identifiants externes",Images:"Images",Status:"Statut",Trailers:"Bandes-annonces",Revenue:"Recettes",Budget:"Budget",Album:"Album",AlbumArtists:"Artistes de l’album",Artists:"Artistes"};
const baseIssueLabels={missingTitle:"Titre manquant",missingOverview:"Synopsis manquant",missingDate:"Date de sortie manquante",missingGenres:"Genres manquants",missingStudios:"Studios manquants",missingProvider:"Identifiant TMDB, IMDb ou TVDB absent",childStudios:"Studios sur une saison ou un épisode",orphanSeries:"Série introuvable",duplicateTags:"Tags en double",duplicateGenres:"Genres en double",duplicateStudios:"Studios en double",disallowedTags:"Tags hors liste blanche",noncanonicalTags:"Tags à normaliser / fusionner",lockPolicy:"Verrouillage non conforme"};
const singular={Movie:"Film",Series:"Série",Episode:"Épisode",BoxSet:"Collection"};
const fmt=n=>Number(n||0).toLocaleString("fr-FR");
const fold=s=>String(s??"").trim().toUpperCase();
const copy=x=>JSON.parse(JSON.stringify(x));
const size=n=>n>=1048576?(n/1048576).toFixed(1)+" Mo":Math.ceil(n/1024)+" Ko";
const date=s=>s?new Date(s).toLocaleString("fr-FR"):"—";
const defaultSettings=()=>({allowedTags:[],scheduledEnabled:false,aliases:[],scope:{allLibraries:true,libraryIds:[],itemTypes:Object.keys(types)},retentionDays:0,schedules:{lockTags:false,studios:false,propagate:false},lockPolicies:[{itemType:"*",field:"Tags",action:"lock"}]});
function normalized(s){return {...defaultSettings(),...s,allowedTags:s?.allowedTags??[],aliases:s?.aliases??[],scope:{...defaultSettings().scope,...s?.scope},schedules:{lockTags:!!s?.schedules?.lockTags,studios:!!s?.schedules?.studios,propagate:!!s?.schedules?.propagate},lockPolicies:s?.lockPolicies??defaultSettings().lockPolicies}}
let saved=defaultSettings(),draft=defaultSettings(),inventory={totalItems:0,tags:[],accessRuleTags:[],typeCounts:{}},libraries=[],dashboard=null,history=[],preview=null,job=null;
let selectedRules=["cleanup"],lockSchema={types:[],fields:[]};
let loaded=false,dirty=false,busy=false,cancelPending=false,activeTab="quality",tagPage=0,itemPage=0,historyPage=0;
const pageSize=60;
const selectedRule=()=>selectedRules.length>1?"batch":selectedRules[0]??null;
function anySchedule(s){return s.scheduledEnabled||!!(s.schedules?.lockTags||s.schedules?.studios||s.schedules?.propagate);}
function scheduled(s,rule){return rule==="cleanup"?s.scheduledEnabled:!!s.schedules[rule];}
function needsAllowed(rule){return rule==="cleanup"||rule==="propagate";}
function message(t){$("tcStatus").textContent=t;}
function button(text,fn){const b=el("button",text,"tc-compact");b.type="button";b.dataset.lock="1";b.onclick=fn;return b;}
function updateButtons(){
 const locked=busy||job?.status==="running";
 page.querySelectorAll("[data-lock]").forEach(b=>b.disabled=locked||!loaded||b.dataset.disabled==="1");
 $("tcReload").disabled=locked;
 $("tcSave").disabled=locked||!loaded||!dirty;
 $("tcApply").disabled=locked||dirty||!preview||!preview.changedItems||preview.accessRuleConflicts.length>0;
 $("tcPreview").disabled=locked||!loaded||dirty||!selectedRules.length;
 $("tcExecute").disabled=locked||!loaded||dirty||!selectedRules.length;
 $("tcApply").hidden=!preview;
 $("lqExport").disabled=locked||!lqReport;
 $("lqScan").disabled=locked||!loaded||dirty||lqChanges.size>0;
 $("lqSave").disabled=locked||!loaded||!lqSchema||lqChanges.size===0;
 $("lqReset").disabled=locked||!loaded||!lqSchema;
 $("lqSelectedCount").textContent=lqSelection.size+" sélectionnée(s)";
 $("lqIgnoreSelected").disabled=locked||![...lqSelection.values()].some(i=>!i.ignored);
 $("lqRestoreSelected").disabled=locked||![...lqSelection.values()].some(i=>i.ignored);
 $("lqClearSelection").disabled=locked||!lqSelection.size;
 $("tcDashPreview").disabled=locked||!loaded||dirty;
 $("tcCancel").hidden=job?.status!=="running";
 $("tcCancel").disabled=cancelPending||job?.status!=="running";
 $("tcPrune").disabled=locked||dirty||!saved.retentionDays;
 $("tcDirty").textContent=loaded?(dirty?"Modifications non enregistrées":"Configuration enregistrée"):"Chargement de la configuration…";
}
async function request(path,method="GET",body){
 const a=window.ApiClient;
 if(!a?.accessToken?.()||typeof a.ajax!=="function")throw Error("Session Jellyfin indisponible. Reconnecte-toi au serveur.");
 const opts={url:a.getUrl("MetadataManager/admin/v040/"+path),type:method,dataType:"json"};
 if(body!==undefined){opts.data=JSON.stringify(body);opts.contentType="application/json";}
 try{return await a.ajax(opts);}
 catch(error){
  const response=error?.response??error,status=Number(response?.status??error?.status??0);
  if(status===401)throw Error("HTTP 401 : session Jellyfin expirée ou non reconnue. Déconnecte-toi puis reconnecte-toi.");
  if(status===403)throw Error("HTTP 403 : compte administrateur Jellyfin requis.");
  let detail=response?.responseJSON?.message;
  if(!detail)try{const d=typeof response?.json==="function"?await response.json():JSON.parse(response?.responseText??"null");detail=d?.message??d?.detail??d?.title;}catch{}
  throw Error(detail||(status?"Erreur HTTP "+status:(error?.message||"Impossible de contacter Jellyfin.")));
 }
}
async function run(fn){
 if(busy)return;
 busy=true;updateButtons();
 try{await fn();}catch(e){message(e.message||"Erreur inconnue.");}
 finally{busy=false;updateButtons();}
}
function tab(name){
 const target=name,groups={dashboard:"maintenance",preview:"maintenance",locks:"maintenance",aliases:"tags",scope:"settings"};
 name=groups[name]||name;
 const detail={aliases:"tcAliasDetails",locks:"tcLockDetails",scope:"tcScopeDetails"}[target];
 if(detail)$(detail).open=true;
 activeTab=name;
 page.querySelectorAll("[data-tab]").forEach(x=>x.setAttribute("aria-selected",String(x.dataset.tab===name)));
 page.querySelectorAll("[data-panel]").forEach(x=>x.hidden=x.dataset.panel!==name);
 if((name==="quality"||name==="settings")&&!busy&&!job)run(lqLoad);
 if(name==="history"&&!busy&&!job)run(loadHistory);
}
page.querySelectorAll("[data-tab]").forEach(b=>b.onclick=()=>tab(b.dataset.tab));
function markDirty(){
 dirty=true;preview=null;message("Modifications non enregistrées.");
 renderPreview();renderScopeSummary();renderDashboard();updateButtons();
}
function stats(target,items){
 target.replaceChildren();
 for(const [value,label] of items){const c=el("div",undefined,"tc-stat");c.append(el("span",label,"tc-muted"),el("strong",fmt(value)));target.append(c);}
}
function scopeText(s){
 const ts=s.itemTypes.map(t=>types[t]||t).join(", ")||"aucun type";
 const ls=s.allLibraries?"Toutes les bibliothèques":s.libraryIds.map(id=>libraries.find(l=>l.id===id)?.name??"Bibliothèque introuvable").join(", ")||"aucune bibliothèque";
 return {ts,ls};
}
function renderScopeSummary(){
 const {ts,ls}=scopeText(draft.scope);
 $("tcScopeSummary").replaceChildren(el("strong",ls),el("div",ts,"tc-muted"));
 const rule=selectedRule(),batch=rule==="batch";
 $("tcPreviewScope").replaceChildren();
 if(rule)$("tcPreviewScope").append(el("strong",batch?"Exécution groupée":rule==="cleanup"?ls:"Toutes les bibliothèques"),
  ...(selectedRules.includes("cleanup")?[el("div","Nettoyage : "+ls+" · "+ts,"tc-muted")]:[]));
 $("tcRuleDescription").textContent=!rule?"Coche au moins une règle.":batch?"Les règles s’enchaînent dans l’ordre indiqué. Les autres règles couvrent toutes les bibliothèques. Une sauvegarde est créée par règle avec modifications.":rules[rule].description+" La simulation n'écrit aucune donnée.";
 $("tcApply").textContent=batch?"Appliquer le lot":"Appliquer la règle";
}
function renderDashboard(){
 stats($("tcStats"),[[inventory.totalItems,"Médias (inventaire des tags)"],[inventory.tags.filter(g=>g.count>0).length,"Tags distincts"],[draft.allowedTags.length,"Tags autorisés"],[draft.aliases.length,"Règles de fusion"]]);
 const last=$("tcLastRun");last.replaceChildren();
 if(dashboard?.lastRun){const r=dashboard.lastRun;last.append(el("strong",date(r.dateUtc)),el("p",r.mode+" · "+r.status),el("div",fmt(r.changed)+" modifié(s) · "+fmt(r.skipped)+" ignoré(s) · "+fmt(r.failed)+" erreur(s)","tc-muted"));}
 else last.append(el("p","Aucune opération enregistrée."));
 const sch=$("tcScheduleSummary");sch.replaceChildren();
 for(const [key,rule] of Object.entries(rules)){
  const sched=dashboard?.ruleSchedules?.[key]??(key==="cleanup"?dashboard?.schedule:null);
  const row=el("div",undefined,"tc-entry");
  row.append(el("strong",rule.name),el("div",scheduled(saved,key)?"Activée":"Désactivée","tc-muted"));
  if(sched?.state==="Running"||sched?.state==="Cancelling")row.append(el("div",sched.state==="Running"?"En cours":"Annulation en cours","tc-muted"));
  if(sched?.nextCalendarLocal)row.append(el("div","Prochaine échéance : "+sched.nextCalendarLocal,"tc-muted"));
  for(const t of sched?.triggers??[])row.append(el("div",t,"tc-muted"));
  sch.append(row);
 }
 const dist=$("tcDistribution");dist.replaceChildren();
 const counts=inventory.typeCounts??{},max=Math.max(1,...Object.values(counts));
 for(const [kind,label] of Object.entries(types)){
  const line=el("div",undefined,"tc-barline"),track=el("div",undefined,"tc-track"),fill=el("div",undefined,"tc-fill");fill.style.width=(100*(counts[kind]||0)/max)+"%";track.append(fill);line.append(el("span",label),track,el("span",fmt(counts[kind]),"tc-count"));dist.append(line);
 }
 const bs=$("tcBackupSummary");bs.replaceChildren(el("strong",fmt(dashboard?.backups)+" sauvegarde(s)"),el("p",size(dashboard?.backupBytes||0)+" sur disque"),el("p",fmt(dashboard?.changed)+" médias modifiés · "+fmt(dashboard?.skipped)+" ignorés · "+fmt(dashboard?.failed)+" erreurs","tc-muted"),el("p","Totaux des opérations dont les sauvegardes sont conservées.","tc-muted"));
 if(dashboard?.latestBackup)bs.append(el("p","Dernière sauvegarde : "+date(dashboard.latestBackup.createdUtc),"tc-muted"));
}
async function loadDashboard(){dashboard=await request("dashboard");renderDashboard();}
