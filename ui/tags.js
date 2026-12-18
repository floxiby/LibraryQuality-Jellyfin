let indexedInventory=null,exactGroups=new Map(),foldedGroups=new Map(),selectedGroups=new Map(),aliasGroups=new Map();
function indexInventory(){
 if(indexedInventory===inventory)return;
 indexedInventory=inventory;exactGroups=new Map();foldedGroups=new Map();
 for(const g of inventory.tags){
  for(const t of [g.key,g.allowedTag,...g.variants.map(v=>v.tag.trim())])if(t!=null&&!exactGroups.has(t))exactGroups.set(t,g);
  const k=fold(g.key);
  if(!foldedGroups.has(k))foldedGroups.set(k,g);
  else if(foldedGroups.get(k)!==g)foldedGroups.set(k,null);
 }
}
function knownGroup(value){
 indexInventory();
 const t=String(value??"").trim();
 return exactGroups.get(t)??foldedGroups.get(fold(t))??null;
}
function indexDraft(){
 indexInventory();selectedGroups=new Map();aliasGroups=new Map();
 for(const t of draft.allowedTags){const g=knownGroup(t);if(g&&!selectedGroups.has(g.key))selectedGroups.set(g.key,t);}
 for(const r of draft.aliases){const g=knownGroup(r.source);if(g&&!aliasGroups.has(g.key))aliasGroups.set(g.key,r);}
}
function allowedFor(g){return selectedGroups.get(g.key);}
function aliasFor(g){return aliasGroups.get(g.key);}
function allowedMatch(t){return draft.allowedTags.find(x=>x===t)??(knownGroup(t)?allowedFor(knownGroup(t)):undefined);}
function updateAllowed(g,canonical){
 const old=allowedFor(g);
 if(old===canonical)return;
 if(old){
  draft.allowedTags=draft.allowedTags.map(x=>x===old?canonical:x);
  draft.aliases.forEach(r=>{if(r.target===old)r.target=canonical;});
 }else draft.allowedTags.push(canonical);
 selectedGroups.set(g.key,canonical);
}
function removeAllowed(value,ask=true){
 const related=draft.aliases.filter(r=>r.target===value);
 if(related.length&&ask&&!window.confirm("Supprimer aussi "+related.length+" règle(s) de fusion qui utilisent "+value+" ?"))return false;
 draft.aliases=draft.aliases.filter(r=>r.target!==value);
 draft.allowedTags=draft.allowedTags.filter(t=>t!==value);
 return true;
}
function renderAllowed(){
 const target=$("tcAllowedList"),q=fold($("tcAllowedSearch").value);
 $("tcAllowedTitle").textContent="Tags autorisés ("+fmt(draft.allowedTags.length)+")";
 target.replaceChildren();
 const rows=draft.allowedTags.slice().sort((a,b)=>a.localeCompare(b,"fr")).filter(t=>fold(t).includes(q));
 for(const t of rows){
  const g=knownGroup(t),chip=el("span",undefined,"tc-pill kept"),rm=el("button","×","tc-remove");
  rm.type="button";rm.dataset.lock="1";rm.setAttribute("aria-label","Retirer "+t);
  rm.onclick=()=>{if(removeAllowed(t)){markDirty();renderTags();renderAliases();}};
  chip.append(el("span",t),el("span",fmt(g?.count||0),"tc-muted"),rm);target.append(chip);
 }
 if(!rows.length)target.append(el("span",draft.allowedTags.length?"Aucun résultat.":"La liste blanche est vide. Le nettoyage est bloqué.","tc-muted"));
 updateButtons();
}
function usage(g){const t=$("tcTagType").value;return t==="all"?g.count:(g.typeCounts?.[t]||0);}
function filteredTags(){
 const q=fold($("tcSearch").value),f=$("tcFilter").value,t=$("tcTagType").value,sort=$("tcSort").value;
 return inventory.tags.filter(g=>(!q||fold(g.key).includes(q)||g.variants.some(v=>fold(v.tag).includes(q)))&&(t==="all"||usage(g)>0)&&
  (f==="all"||(f==="selected"&&!!allowedFor(g))||(f==="rejected"&&!allowedFor(g)&&!aliasFor(g))||(f==="alias"&&!!aliasFor(g))))
 .sort((a,b)=>sort==="count"?usage(b)-usage(a)||a.key.localeCompare(b.key,"fr"):sort==="countAsc"?usage(a)-usage(b)||a.key.localeCompare(b.key,"fr"):a.key.localeCompare(b.key,"fr"));
}
function paging(target,total,idx,set){
 const end=Math.max(0,Math.ceil(total/pageSize)-1);target.replaceChildren();if(total<=pageSize)return;
 const prev=button("Précédent",()=>set(idx-1)),next=button("Suivant",()=>set(idx+1));
 if(idx<=0)prev.dataset.disabled="1";if(idx>=end)next.dataset.disabled="1";
 target.append(prev,el("span",(idx*pageSize+1)+"–"+Math.min(total,(idx+1)*pageSize)+" sur "+fmt(total),"tc-muted"),next);
}
function renameTag(g,row){
 if(row.querySelector(".tc-rename"))return;
 const form=el("div",undefined,"tc-toolbar tc-rename"),inp=el("input");
 inp.type="text";inp.maxLength=1024;inp.value=allowedFor(g)??g.key;inp.setAttribute("aria-label","Nouvelle orthographe de "+g.key);inp.dataset.lock="1";
 const apply=button("Valider",()=>{
  const v=inp.value.trim();
  if(!v||fold(v)!==fold(g.key)||knownGroup(v)?.key!==g.key){message("La normalisation change uniquement la casse ou les espaces. Utilise Fusionner pour un autre nom.");return;}
  if(aliasFor(g)){message("Supprime d’abord la fusion de ce tag.");return;}
  if(!allowedFor(g)&&!window.confirm("Autoriser ce tag avec l’orthographe « "+v+" » ?"))return;
  updateAllowed(g,v);markDirty();renderTags();renderAliases();
 });
 form.append(inp,apply,button("Annuler",()=>form.remove()));row.append(form);inp.focus();updateButtons();
}
let tagMedia=null,tagMediaPage=0;
function renderTagMedia(){
 const box=$("tcTagMedia");box.replaceChildren();box.hidden=!tagMedia;if(!tagMedia)return;
 const title=el("div",undefined,"tc-toolbar");title.append(el("strong",tagMedia.tag+" · "+fmt(tagMedia.items.length)+" média(s)","tc-grow"),button("Fermer",()=>{tagMedia=null;renderTagMedia();}));box.append(title);
 for(const m of tagMedia.items.slice(tagMediaPage*pageSize,(tagMediaPage+1)*pageSize)){const r=el("div",undefined,"tc-entry"),link=el("a",m.name||"(sans titre)","tc-compact");link.href="#/details?id="+encodeURIComponent(m.id);link.target="_blank";link.rel="noopener noreferrer";r.append(link,el("span",mediaTypes[m.type]||m.type,"tc-muted"));box.append(r);}
 const pages=el("div",undefined,"tc-toolbar");paging(pages,tagMedia.items.length,tagMediaPage,n=>{tagMediaPage=n;renderTagMedia();});box.append(pages);updateButtons();
}
function renderTags(){
 indexDraft();renderAllowed();
 $("tcAccess").hidden=!inventory.accessRuleTags.length;
 $("tcAccess").textContent="Tags liés aux règles d'accès : "+inventory.accessRuleTags.join(", ")+". Une modification de leur présence effective bloque le nettoyage.";
 const rows=filteredTags();tagPage=Math.max(0,Math.min(tagPage,Math.ceil(rows.length/pageSize)-1));
 const box=$("tcTagList");box.replaceChildren();
 for(const g of rows.slice(tagPage*pageSize,(tagPage+1)*pageSize)){
  const allowed=allowedFor(g),alias=aliasFor(g),row=el("div",undefined,"tc-row"),check=el("input"),content=el("div",undefined,"tc-grow"),choose=el("select");
  check.type="checkbox";check.checked=!!allowed;check.dataset.lock="1";check.setAttribute("aria-label","Conserver "+g.key);if(alias)check.dataset.disabled="1";
  const variants=[...new Set(g.variants.map(v=>v.tag.trim()))];if(allowed&&!variants.includes(allowed))variants.push(allowed);
  for(const v of variants){const o=el("option",v);o.value=v;choose.append(o);}choose.value=allowed??variants[0]??g.key;
  choose.dataset.lock="1";choose.setAttribute("aria-label","Orthographe de "+g.key);choose.hidden=!!alias||variants.length===1;
  content.append(el("strong",allowed??g.key));if(allowed&&allowed!==g.key)content.append(el("span"," Référence choisie","tc-muted"));
  const usageText=Object.keys(types).filter(k=>(g.typeCounts?.[k]||0)>0).map(k=>types[k]+" "+fmt(g.typeCounts[k])).join(" · ");
  content.append(el("div",fmt(g.count)+" média(s)"+(usageText?" · "+usageText:""),"tc-muted"));
  if(alias)content.append(el("div","Fusion → "+alias.target,"tc-muted"));
  if(g.variants.length>1)content.append(el("div",g.variants.map(v=>v.tag+" ("+fmt(v.count)+")").join(" · "),"tc-muted"));
  check.onchange=()=>{if(check.checked)updateAllowed(g,choose.value||g.key);else if(!removeAllowed(allowed)){check.checked=true;return;}markDirty();renderTags();renderAliases();};
  choose.onchange=()=>{if(check.checked){updateAllowed(g,choose.value);markDirty();renderTags();renderAliases();}};
  row.append(check,content,choose);if(!alias)row.append(button("Renommer",()=>renameTag(g,row)));if(g.count>0)row.append(button("Médias",()=>run(async()=>{await finishJob("tagMedia",await startJob("tagMedia","tag-media",{tag:g.key}));})));row.append(button(alias?"Modifier":"Fusionner",()=>{tab("aliases");$("tcAliasSource").value=alias?.source??g.key;$("tcAliasTarget").value=alias?.target??"";$("tcAliasTarget").focus();}));
  box.append(row);
 }
 if(!rows.length)box.append(el("p","Aucun tag correspondant."));
 paging($("tcTagPages"),rows.length,tagPage,n=>{tagPage=n;renderTags()});updateButtons();
}
function renderAliases(){
 indexDraft();const q=fold($("tcAliasSearch").value),box=$("tcAliasList");box.replaceChildren();
 $("tcAliasTitle").textContent="Règles de fusion ("+fmt(draft.aliases.length)+")";
 const rows=draft.aliases.filter(r=>fold(r.source).includes(q)||fold(r.target).includes(q)).sort((a,b)=>a.source.localeCompare(b.source,"fr"));
 for(const r of rows){
  const row=el("div",undefined,"tc-row"),info=el("div",undefined,"tc-grow"),tags=el("div",undefined,"tc-tags");
  tags.append(el("span",r.source,"tc-pill"),el("span","→"),el("span",r.target,"tc-pill kept"));info.append(tags,el("span",fmt(knownGroup(r.source)?.count||0)+" média(s) avec le tag source","tc-muted"));
  row.append(info,button("Modifier",()=>{$("tcAliasSource").value=r.source;$("tcAliasTarget").value=r.target;$("tcAliasTarget").focus()}),button("Supprimer",()=>{draft.aliases=draft.aliases.filter(x=>x!==r);markDirty();renderAliases();renderTags();}));box.append(row);
 }
 if(!rows.length)box.append(el("p","Aucune règle de fusion correspondante."));
 const target=$("tcTargetOptions");target.replaceChildren();for(const t of draft.allowedTags.slice(0,1000)){const o=el("option");o.value=t;target.append(o);}
 renderSourceSuggestions();updateButtons();
}
function renderSourceSuggestions(){
 const d=$("tcSourceOptions"),q=fold($("tcAliasSource").value);d.replaceChildren();
 const choices=inventory.tags.filter(g=>!q||fold(g.key).includes(q)).slice(0,100);
 for(const g of choices){const o=el("option");o.value=g.key;d.append(o);}
}
function addAlias(){
 const sourceRaw=$("tcAliasSource").value.trim(),targetRaw=$("tcAliasTarget").value.trim();
 if(!sourceRaw||!targetRaw)throw Error("Renseigne un tag source et un tag cible.");
 const sg=knownGroup(sourceRaw),tg=knownGroup(targetRaw);
 if(sourceRaw===targetRaw)throw Error("Le tag source et le tag cible sont identiques.");
 if((sg&&tg&&sg.key===tg.key)||(fold(sourceRaw)===fold(targetRaw)&&!(sg&&tg&&sg.key!==tg.key))){
  if(!sg)throw Error("Sélectionne un tag source existant dans l'inventaire.");
  if(aliasFor(sg))throw Error("Ce tag est déjà un alias. Supprime sa règle de fusion avant de le renommer.");
  if(!window.confirm("Normaliser l’orthographe de « "+sg.key+" » en « "+targetRaw+" » ? Le tag sera autorisé."))return;
  updateAllowed(sg,targetRaw);$("tcAliasSource").value="";$("tcAliasTarget").value="";
  markDirty();renderTags();renderAliases();return;
 }
 const source=sg?.key??sourceRaw;
 const existing=draft.aliases.find(r=>r.source===source||(sg&&knownGroup(r.source)?.key===sg.key));
 const from=allowedMatch(source),to=allowedMatch(targetRaw);
 const target=to??targetRaw;
 if(from&&draft.aliases.some(r=>r.target===from&&r!==existing))throw Error("Ce tag source est la cible d'autres fusions. Modifie-les d'abord.");
 if(draft.aliases.some(r=>r!==existing&&(r.source===target||(tg&&knownGroup(r.source)?.key===tg.key))))throw Error("La cible est déjà un alias. Choisis directement son tag final.");
 const warnings=[];if(from)warnings.push("Retirer « "+from+" » de la liste blanche");if(!to)warnings.push("Ajouter « "+target+" » à la liste blanche");if(existing)warnings.push("Remplacer sa règle existante");
 if(warnings.length&&!window.confirm(warnings.join("\n")+"\nConfirmer la fusion ?"))return;
 if(from)draft.allowedTags=draft.allowedTags.filter(t=>t!==from);
 if(!to)draft.allowedTags.push(target);
 if(existing)draft.aliases=draft.aliases.filter(r=>r!==existing);
 draft.aliases.push({source,target});$("tcAliasSource").value="";$("tcAliasTarget").value="";
 markDirty();renderAliases();renderTags();
}
