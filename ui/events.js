$("tcExecute").onclick=()=>run(execute);
$("tcApply").onclick=()=>run(()=>applyPreview(true));
$("tcCancel").onclick=async()=>{
 if(!job||job.status!=="running"||cancelPending)return;const id=job.id;cancelPending=true;updateButtons();
 message("Annulation demandée…");
 try{await request("jobs/"+id+"/cancel","POST");}catch(e){if(job?.id===id){cancelPending=false;message(e.message);updateButtons();}}
};
$("tcAllowedSearch").oninput=renderAllowed;
$("tcSearch").oninput=$("tcFilter").onchange=$("tcTagType").onchange=$("tcSort").onchange=()=>{tagPage=0;renderTags()};
$("tcSelectAll").onclick=()=>{for(const g of filteredTags())if(!allowedFor(g)&&!aliasFor(g))updateAllowed(g,g.variants[0]?.tag.trim()??g.key);markDirty();renderTags();renderAliases();};
$("tcClearAll").onclick=()=>{
 const selected=filteredTags().map(allowedFor).filter(Boolean);
 const related=draft.aliases.filter(r=>selected.includes(r.target));
 if(related.length&&!window.confirm("Supprimer aussi "+related.length+" règle(s) de fusion dont les cibles seront décochées ?"))return;
 for(const t of selected)removeAllowed(t,false);markDirty();renderTags();renderAliases();
};
$("tcAliasSearch").oninput=renderAliases;$("tcAliasSource").oninput=renderSourceSuggestions;
$("tcAliasAdd").onclick=()=>{try{addAlias();}catch(e){message(e.message);}};
$("tcAllLibraries").onchange=()=>{draft.scope.allLibraries=$("tcAllLibraries").checked;markDirty();renderScope();};
$("tcRetention").onchange=()=>{const n=Number($("tcRetention").value);if(!Number.isInteger(n)||n<0||n>3650){message("La rétention doit être comprise entre 0 et 3650 jours.");$("tcRetention").value=draft.retentionDays;return;}draft.retentionDays=n;markDirty();};
$("tcItemSearch").oninput=$("tcItemType").onchange=()=>{itemPage=0;renderPreview();};
$("tcHistoryRefresh").onclick=()=>run(loadHistory);
$("tcPrune").onclick=()=>run(async()=>{if(dirty||!saved.retentionDays)return;if(!window.confirm("Purger les anciennes sauvegardes terminées selon la durée de conservation ?"))return;const r=await request("backups/prune","POST");await loadHistory();await loadDashboard();message(fmt(r.deleted)+" sauvegarde(s) supprimée(s).");});
$("tcImportBackup").onclick=()=>$("tcBackupFile").click();
$("tcBackupFile").onchange=()=>run(async()=>{
 const file=$("tcBackupFile").files[0];$("tcBackupFile").value="";
 let obj=await readFile(file,64*1024*1024);if(!obj)return;
 if(obj.changes&&obj.id&&!obj.backup)obj={formatVersion:1,backup:obj,outcome:null};
 if(!window.confirm("Importer cette sauvegarde ? Aucun média ne sera modifié."))return;
 await request("backups/import","POST",obj);await loadHistory();await loadDashboard();message("Sauvegarde importée.");
});
$("tcExportConfig").onclick=()=>run(async()=>{if(dirty||lqChanges.size)throw Error("Enregistre d'abord la configuration et les règles qualité.");download(await request("configuration/export"),"LibraryQuality-configuration.json");message("Configuration exportée.");});
$("tcImportConfig").onclick=()=>$("tcConfigFile").click();
$("tcConfigFile").onchange=()=>run(async()=>{
 const file=$("tcConfigFile").files[0];$("tcConfigFile").value="";
 const obj=await readFile(file,64*1024*1024);if(!obj)return;
 if(!window.confirm("Remplacer la configuration enregistrée, y compris les règles de fusion, le périmètre et, pour les exports complets, les règles qualité et exceptions ? La planification sera désactivée. Aucun média ne sera modifié."))return;
 saved=normalized(await request("configuration/import","POST",obj));draft=copy(saved);dirty=false;preview=null;renderAll();lqSchema=null;lqChanges.clear();await lqLoad();await loadDashboard();await inventoryJob();message("Configuration importée. Tâches planifiées désactivées.");
});
for(const [kind,label] of Object.entries(mediaTypes))if(!types[kind]){const opt=el("option",label);opt.value=kind;$("tcItemType").append(opt);}
run(initialize);
})();
