function renderScope(){
 const ty=$("tcTypes");ty.replaceChildren();
 for(const [k,label] of Object.entries(types)){
  const l=el("label"),c=el("input");c.type="checkbox";c.checked=draft.scope.itemTypes.includes(k);c.dataset.lock="1";
  c.onchange=()=>{draft.scope.itemTypes=c.checked?[...draft.scope.itemTypes,k]:draft.scope.itemTypes.filter(t=>t!==k);markDirty();};l.append(c,el("span",label));ty.append(l);
 }
 $("tcAllLibraries").checked=draft.scope.allLibraries;
 const box=$("tcLibraries");box.hidden=draft.scope.allLibraries;box.replaceChildren();
 const entries=libraries.concat(draft.scope.libraryIds.filter(id=>!libraries.some(l=>l.id===id)).map(id=>({id,name:"Bibliothèque introuvable ("+id+")"})));
 for(const library of entries){
  const l=el("label"),c=el("input");c.type="checkbox";c.checked=draft.scope.libraryIds.includes(library.id);c.dataset.lock="1";
  c.onchange=()=>{draft.scope.libraryIds=c.checked?[...draft.scope.libraryIds,library.id]:draft.scope.libraryIds.filter(id=>id!==library.id);markDirty();};l.append(c,el("span",library.name));box.append(l);
 }
 if(!entries.length)box.append(el("p","Aucune bibliothèque disponible."));
 renderScopeSummary();updateButtons();
}
function renderRules(){
 const box=$("tcRules");box.replaceChildren();
 for(const [key,rule] of Object.entries(rules)){
  const c=el("article",undefined,"tc-panel"),label=el("label"),check=el("input");
  check.type="checkbox";check.dataset.lock="1";check.id=key==="cleanup"?"tcScheduled":"tcSchedule"+key;check.checked=scheduled(draft,key);
  check.onchange=()=>{if(key==="cleanup")draft.scheduledEnabled=check.checked;else draft.schedules[key]=check.checked;markDirty();};
  label.append(check,document.createTextNode(" Activer la tâche planifiée"));
  c.append(el("h3",rule.name),el("p",rule.description),label);
  const actions=el("div",undefined,"tc-toolbar"),sim=button("Simuler",()=>{selectRule(key);tab("preview");run(simulate);});
  sim.dataset.rule=key;
  const exec=button("Exécuter",()=>{selectRule(key);tab("maintenance");run(execute);});
  actions.append(sim,exec);c.append(actions);box.append(c);
 }
 updateButtons();
}
function renderBatchChoices(){
 const box=$("tcBatchRules");box.replaceChildren();
 for(const key of batchOrder){
  const label=el("label"),check=el("input");check.type="checkbox";check.dataset.lock="1";check.dataset.batchRule=key;check.checked=selectedRules.includes(key);
  check.onchange=()=>setSelection(check.checked?[...selectedRules,key]:selectedRules.filter(r=>r!==key),false);
  label.append(check,document.createTextNode(rules[key].name));box.append(label);
 }
 updateButtons();
}
function setSelection(keys,redraw=true){
 selectedRules=batchOrder.filter(r=>keys.includes(r));preview=null;itemPage=0;$("tcItemType").value="all";
 if(redraw)renderBatchChoices();
 renderPreview();
}
function selectRule(key){setSelection([key]);}
function renderLockFields(){
 const type=$("tcLockType").value,box=$("tcLockFields");box.replaceChildren();
 for(const field of lockSchema.fields){
  const own=draft.lockPolicies.find(x=>x.itemType===type&&x.field===field),global=draft.lockPolicies.find(x=>x.itemType==="*"&&x.field===field);
  const row=el("div",undefined,"tc-row"),label=el("label",fieldLabels[field]||field,"tc-grow"),select=el("select");
  select.id="tcLockField"+field;label.htmlFor=select.id;select.dataset.lock="1";
  const actions=type==="*"?[["inherit","Ne pas modifier"],["lock","Verrouiller"],["unlock","Déverrouiller"]]:[["inherit","Hériter : "+(!global||global.action==="preserve"?"ne pas modifier":global.action==="lock"?"verrouiller":"déverrouiller")],["preserve","Ne pas modifier"],["lock","Verrouiller"],["unlock","Déverrouiller"]];
  for(const [key,text] of actions){const opt=el("option",text);opt.value=key;select.append(opt);}
  select.value=own?.action==="preserve"&&type==="*"?"inherit":own?.action||"inherit";
  select.onchange=()=>{draft.lockPolicies=draft.lockPolicies.filter(x=>x.itemType!==type||x.field!==field);if(select.value!=="inherit")draft.lockPolicies.push({itemType:type,field,action:select.value});markDirty();};
  row.append(label,select);box.append(row);
 }
 updateButtons();
}
function renderLockSchema(){
 const select=$("tcLockType"),previous=select.value;select.replaceChildren();
 const global=el("option","Tous les types (règle générale)");global.value="*";select.append(global);
 for(const type of lockSchema.types){const opt=el("option",mediaTypes[type]||type);opt.value=type;select.append(opt);}
 select.value=lockSchema.types.includes(previous)?previous:"*";renderLockFields();
}
function renderSettings(){
 renderRules();renderLockFields();renderBatchChoices();$("tcRetention").value=draft.retentionDays;
 $("tcRetentionInfo").textContent=saved.retentionDays?"Conservation : "+saved.retentionDays+" jours. La dernière sauvegarde, les opérations interrompues et les lots ne sont pas purgés automatiquement.":"Conservation illimitée (aucune purge automatique).";
 updateButtons();
}
function pillList(tags,other,mode,field="Tags"){
 const b=el("div",undefined,"tc-tags");if(!tags.length)b.append(el("span",field==="TagLock"||field==="Locks"?"Aucun champ concerné verrouillé":field==="Studios"?"Aucun studio":"Aucun tag","tc-muted"));
 for(const t of tags)b.append(el("span",field==="TagLock"?"Tags verrouillés":field==="Locks"?(t==="Tags"?"Tags verrouillés":(fieldLabels[t]||t)):t,"tc-pill "+(!other.includes(t)?mode:"")));return b;
}
function renderPreview(){
 renderScopeSummary();
 const summary=$("tcPreviewResult"),box=$("tcPreviewList");summary.replaceChildren();box.replaceChildren();$("tcPreviewPages").replaceChildren();$("tcPreviewFilters").hidden=!preview;
 if(!preview){updateButtons();return;}
 const rule=preview.rule??selectedRule();
 const s=el("div",undefined,"tc-stats");const cards=rule==="batch"?[[preview.changedItems,"Médias distincts à modifier"],[preview.changeCount,"Modifications par règle"],[preview.rules.length,"Règles sélectionnées"]]:[[preview.totalItems,rule==="propagate"?"Contenus concernés":"Médias analysés"],[preview.changedItems,"À modifier"]];
 if(rule==="cleanup")cards.push([preview.removedTags,"Tags retirés / doublons"],[preview.normalizedItems,"Médias à normaliser / fusionner"]);
 else if(rule==="studios")cards.push([preview.changes.filter(x=>x.type==="Series").length,"Séries à compléter"],[preview.changes.filter(x=>x.type!=="Series").length,"Saisons / épisodes à nettoyer"]);
 else if(rule==="propagate")cards.push([preview.changes.reduce((n,x)=>n+x.after.length-x.before.length,0),"Tags à ajouter"]);
 stats(s,cards);summary.append(s);
 if(rule==="batch"){const c=el("div",undefined,"tc-panel");for(const p of preview.plans)c.append(el("p",rules[p.rule].name+" : "+fmt(p.changedItems)+" média(s) à modifier"));summary.append(c);}
 for(const warning of preview.warnings??[])summary.append(el("p",warning,"tc-warning"));
 if(preview.accessRuleConflicts.length)summary.append(el("p","Opération bloquée : "+preview.accessRuleConflicts.join(", ")+" sont liés à des règles d'accès.","tc-warning"));
 if(!preview.changedItems)summary.append(el("p","Aucune modification nécessaire.","tc-ok"));
 const q=fold($("tcItemSearch").value),t=$("tcItemType").value;
 const rows=preview.changes.filter(c=>(t==="all"||t===c.type)&&(!q||[c.name,...c.before,...c.after].some(x=>fold(x).includes(q))));
 itemPage=Math.max(0,Math.min(itemPage,Math.ceil(rows.length/pageSize)-1));
 for(const c of rows.slice(itemPage*pageSize,(itemPage+1)*pageSize)){
  const row=el("div",undefined,"tc-entry"),cols=el("div",undefined,"tc-columns"),before=el("div"),after=el("div");
  row.append(el("strong",c.name),el("div",(singular[c.type]||mediaTypes[c.type]||c.type)+(c.planRule?" · "+rules[c.planRule].name:"")+(c.locked?" · Verrouillé":""),"tc-muted"));
  before.append(el("div",c.field==="Locks"?"Avant · champs verrouillés":"Avant","tc-muted"),pillList(c.before,c.after,"removed",c.field));after.append(el("div",c.field==="Locks"?"Après · champs verrouillés":"Après","tc-muted"),pillList(c.after,c.before,"kept",c.field));cols.append(before,after);row.append(cols);box.append(row);
 }
 paging($("tcPreviewPages"),rows.length,itemPage,n=>{itemPage=n;renderPreview()});updateButtons();
}
