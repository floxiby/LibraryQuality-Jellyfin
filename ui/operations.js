const jobMessages={tagMedia:"Recherche des médias concernés…",quality:"Analyse de qualité en cours…",inventory:"Analyse de la médiathèque…",preview:"Simulation en cours…",apply:"Maintenance en cours…",restore:"Restauration en cours…",batchPreview:"Simulation groupée en cours…",batchApply:"Maintenance groupée en cours…"};
const sleep=ms=>new Promise(r=>setTimeout(r,ms));
async function waitJob(initial){
 job=initial;message(jobMessages[job.kind]||"Traitement en cours…");updateButtons();
 const id=initial.id;
 try{
  while(job.status==="running"){
   // Native administrative page can be closed; the server job keeps running.
   if(!page.isConnected)return null;
   await sleep(900);
   const cur=await request("jobs/current");
   if(!cur.job||cur.job.id!==id)throw Error("L'opération suivie n'est plus disponible. Consulte le tableau de bord et les sauvegardes.");
   job=cur.job;updateButtons();
  }
  if(job.status!=="completed")throw Error(job.error||"Opération interrompue.");
  return await request("jobs/"+id+"/result");
 }finally{job=null;cancelPending=false;updateButtons();}
}
async function startJob(kind,path=kind,body){
 message(jobMessages[kind]||"Traitement en cours…");
 return waitJob(await request("jobs/"+path,"POST",body));
}
async function inventoryJob(){
 const result=await startJob("inventory");
 if(!result)return;
 inventory=result;tagPage=0;renderTags();renderAliases();renderDashboard();message("Inventaire chargé.");
}
async function finishJob(kind,result){
 if(!result)return;
 if(kind==="tagMedia"){tagMedia=result;tagMediaPage=0;tab("tags");renderTagMedia();message("Médias concernés chargés.");}
 else if(kind==="inventory"){inventory=result;tagPage=0;renderTags();renderAliases();renderDashboard();message("Inventaire chargé.");}
 else if(kind==="preview"){selectedRules=[result.rule||"cleanup"];renderBatchChoices();preview=result;itemPage=0;renderPreview();message("Simulation terminée. Aucune métadonnée n’a été modifiée.");}
 else if(kind==="batchPreview"){
  selectedRules=batchOrder.filter(r=>result.rules.includes(r));renderBatchChoices();
  preview={...result,rule:"batch",changes:result.plans.flatMap(p=>p.changes.map(c=>({...c,planRule:p.rule}))),warnings:result.plans.flatMap(p=>p.warnings??[])};
  itemPage=0;tab("preview");renderPreview();message("Simulation groupée terminée. Aucune métadonnée n’a été modifiée.");
 }
 else if(kind==="quality"){if(!lqSchema)await lqLoad();lqSetReport(result);tab("quality");message("Analyse qualité terminée. Aucun média modifié.");}
 else if(kind==="batchApply"){
  preview=null;renderPreview();
  const box=$("tcLastResult");box.hidden=false;box.className="tc-panel";box.replaceChildren(el("h3","Bilan du lot"));
  for(const r of result.results){const line=el("div",undefined,"tc-entry");line.append(el("strong",rules[r.rule].name+" : "+r.status));if(r.result){line.append(el("div",fmt(r.result.changed)+" modifié(s) · "+fmt(r.result.skipped)+" ignoré(s) · "+fmt(r.result.failed)+" erreur(s)","tc-muted"));if(r.result.backupId)line.append(el("div","Sauvegarde : "+r.result.backupId,"tc-muted"));for(const issue of r.result.issues??[])line.append(el("div",issue,"tc-muted"));}if(r.error)line.append(el("p",r.error,"tc-warning"));box.append(line);}
  await loadDashboard();try{await inventoryJob();}finally{message("Lot terminé : "+fmt(result.changed)+" écriture(s), "+fmt(result.skipped)+" ignorée(s), "+fmt(result.failed)+" erreur(s).");}
 }
 else{
  preview=null;renderPreview();
  const text=fmt(result.changed)+" média(s) modifié(s), "+fmt(result.skipped)+" ignoré(s), "+fmt(result.failed)+" erreur(s)."+(result.backupId?" Sauvegarde : "+result.backupId:"");
  const box=$("tcLastResult");box.hidden=!result.issues?.length;box.className="tc-warning";box.replaceChildren();
  if(result.issues?.length)box.append(el("p",result.issues.join(" · "),"tc-muted"));
  await loadDashboard();if(activeTab==="history")await loadHistory();
  try{await inventoryJob();}finally{message(text);}
 }
}
async function initialize(){
 message("Chargement de la configuration…");
 saved=normalized(await request("settings"));draft=copy(saved);dirty=false;preview=null;loaded=true;
 libraries=await request("libraries");lockSchema=await request("lock-schema");renderLockSchema();renderScope();renderSettings();renderPreview();renderTags();renderAliases();await loadDashboard();
 const current=await request("jobs/current");
 if(current.job?.status==="running"){
  const kind=current.job.kind;
  try{const result=await waitJob(current.job);await finishJob(kind,result);}catch(e){await loadDashboard();throw e;}
  if((kind==="preview"||kind==="batchPreview")&&!inventory.tags.length){await inventoryJob();tab("preview");message(jobMessages[kind].replace("en cours…","terminé.")+" Aucune métadonnée n’a été modifiée.");}
 }else await inventoryJob();
 if(activeTab==="quality"||activeTab==="settings")await lqLoad();
}
async function save(){
 if(!dirty)return;
 if(!draft.scope.itemTypes.length||(!draft.scope.allLibraries&&!draft.scope.libraryIds.length))throw Error("Le périmètre doit contenir au moins un type et une bibliothèque.");
 if((draft.scheduledEnabled||draft.schedules.propagate)&&!draft.allowedTags.length)throw Error("Active la planification seulement avec une liste blanche non vide.");
 if(anySchedule(draft)&&!window.confirm("Les tâches activées pourront modifier les métadonnées automatiquement. Confirmer ?"))return;
 saved=normalized(await request("settings","POST",draft));draft=copy(saved);dirty=false;preview=null;renderAll();await loadDashboard();message("Configuration enregistrée.");
}
function renderAll(){renderTags();renderAliases();renderScope();renderSettings();renderPreview();renderDashboard();}
async function simulate(){
 if(dirty)throw Error("Enregistre d'abord la configuration.");
 if(!selectedRules.length)throw Error("Sélectionne au moins une règle.");
 if(selectedRules.some(needsAllowed)&&!saved.allowedTags.length)throw Error("Sélectionne et enregistre au moins un tag autorisé.");
 preview=null;$("tcLastResult").hidden=true;renderPreview();
 const rule=selectedRule();
 if(rule==="batch")await finishJob("batchPreview",await startJob("batchPreview","batch/preview",{rules:selectedRules}));
 else await finishJob("preview",await startJob("preview",rule==="cleanup"?"preview":"preview/"+rule));
}
async function loadHistory(){
 history=await request("history");renderHistory();
}
function renderHistory(){
 const box=$("tcHistoryList");box.replaceChildren();historyPage=Math.max(0,Math.min(historyPage,Math.ceil(history.length/pageSize)-1));
 for(const b of history.slice(historyPage*pageSize,(historyPage+1)*pageSize)){
  const row=el("div",undefined,"tc-row"),content=el("div",undefined,"tc-grow");
  content.append(el("strong",date(b.createdUtc)),el("div",b.source+" · "+fmt(b.plannedItems)+" média(s) prévus · "+b.status+" · "+size(b.sizeBytes||0),"tc-muted"));
  if(b.changed!=null)content.append(el("div",fmt(b.changed)+" modifié(s), "+fmt(b.skipped)+" ignoré(s), "+fmt(b.failed)+" erreur(s)","tc-muted"));
  row.append(content,button("Exporter",()=>run(async()=>{download(await request("backups/"+b.id),"LibraryQuality-"+b.id+".json");message("Sauvegarde exportée.");})),
   button("Restaurer",()=>run(async()=>{if(dirty||anySchedule(saved))throw Error("Désactive et enregistre toutes les tâches planifiées avant la restauration.");if(!window.confirm("Restaurer cette sauvegarde ? Les champs changés depuis la sauvegarde seront ignorés."))return;await finishJob("restore",await startJob("restore","restore/"+b.id));})),
   button("Supprimer",()=>run(async()=>{if(!window.confirm("Supprimer définitivement cette sauvegarde ? Les médias ne seront pas modifiés, mais cette restauration ne sera plus possible."))return;await request("backups/"+b.id+"/delete","POST");await loadHistory();await loadDashboard();message("Sauvegarde supprimée.");})));
  box.append(row);
 }
 if(!history.length)box.append(el("p","Aucune sauvegarde disponible."));
 paging($("tcHistoryPages"),history.length,historyPage,n=>{historyPage=n;renderHistory()});updateButtons();
}
function download(data,name){
 const uri=URL.createObjectURL(new Blob([JSON.stringify(data,null,2)],{type:"application/json"})),a=el("a");a.href=uri;a.download=name;a.click();setTimeout(()=>URL.revokeObjectURL(uri),1000);
}
async function readFile(file,max){
 if(!file)return null;if(file.size>max)throw Error("Le fichier dépasse la taille maximale autorisée.");
 try{return JSON.parse(await file.text());}catch{throw Error("Fichier JSON invalide.");}
}
$("tcSave").onclick=()=>run(save);
$("tcReload").onclick=()=>{if(!dirty||window.confirm("Abandonner les modifications non enregistrées ?"))run(initialize);};
$("tcRefresh").onclick=$("tcDashInventory").onclick=()=>run(inventoryJob);
$("tcDashRefresh").onclick=()=>run(loadDashboard);
$("tcDashPreview").onclick=()=>tab("preview");
$("tcBatchShortcut").onclick=()=>{$("tcRuleHeading").scrollIntoView?.({block:"start"});};
$("tcLockType").onchange=renderLockFields;
$("tcLockReset").onclick=()=>{const type=$("tcLockType").value;draft.lockPolicies=draft.lockPolicies.filter(x=>x.itemType!==type);if(type==="*")draft.lockPolicies.push(...defaultSettings().lockPolicies);markDirty();renderLockFields();};
$("tcLockSim").onclick=()=>{selectRule("lockTags");tab("preview");run(simulate);};
$("tcPreview").onclick=()=>run(simulate);
function sensitivePlan(p){
 if(typeof p.requiresConfirmation==="boolean")return p.requiresConfirmation;
 // Fail closed on old servers rather than guessing whether a change is safe.
 return true;
}
async function applyPreview(confirmRisk){
 if(dirty||!preview||preview.accessRuleConflicts.length||!preview.changedItems)return;
 if(confirmRisk&&sensitivePlan(preview)){
  const lines=preview.rule==="batch"?preview.plans.map(p=>rules[p.rule].name+" : "+fmt(p.changedItems)+" média(s)"):[rules[preview.rule||selectedRule()].name+" : "+fmt(preview.changedItems)+" média(s)"];
  if(!window.confirm("Confirmer cette maintenance ?\n"+lines.join("\n")+"\nUne sauvegarde sera créée avant toute écriture. Annuler permet de consulter le détail.")){message("Exécution annulée. La simulation reste disponible.");return;}
 }
 const token=preview.token,rule=preview.rule||selectedRule(),chosen=preview.rules;preview=null;renderPreview();
 try{if(rule==="batch"){await finishJob("batchApply",await startJob("batchApply","batch/apply",{token,rules:chosen}));}else await finishJob("apply",await startJob("apply","apply",{token,rule}));}
 catch(e){await loadDashboard();throw e;}
}
async function execute(){
 // A fresh read-only plan is always computed; server apply revalidates the token and checks access before writes.
 await simulate();
 if(!preview)return;
 if(preview.accessRuleConflicts.length){message("Exécution bloquée : règles d’accès concernées.");return;}
 if(!preview.changedItems){message("Aucune modification nécessaire.");return;}
 await applyPreview(true);
}
