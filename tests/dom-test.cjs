const {JSDOM}=require("jsdom");
const assert=require("node:assert/strict");
const fs=require("node:fs");
const path=require("node:path");
(async()=>{
 const A="44444444-4444-4444-4444-444444444444",B="55555555-5555-5555-5555-555555555555";
 let config={allowedTags:["Marvel"],scheduledEnabled:false,aliases:[],scope:{allLibraries:true,libraryIds:[],itemTypes:["Movie","Series","Episode","BoxSet"]},retentionDays:0};
 let lqProfiles=[],lqReport=null;
 let confirmCalls=[],confirmResponse=true,previewMode="sensitive";
 let history=[],calls=[],job=null,jobResult=null,seq=0,polls=0,holdJob=false,nextFailure=null,downloads=[];
 const sample=[
  {key:"Marvel",count:3,variants:[{tag:"Marvel",count:2},{tag:"marvel",count:1}],typeCounts:{Movie:2,Series:1}},
  {key:"Sci-Fi",count:2,variants:[{tag:"Sci-Fi",count:2}],typeCounts:{Movie:1,Episode:1}},
  {key:"Unused",count:1,variants:[{tag:"Unused",count:1}],typeCounts:{Movie:1}}
 ];
 const mkInventory=()=>({totalItems:5,typeCounts:{Movie:2,Series:1,Episode:1,BoxSet:1},accessRuleTags:[],tags:[...sample.map(g=>({...g,allowedTag:config.allowedTags.find(t=>t.toUpperCase()===g.key.toUpperCase())??null,aliasTarget:config.aliases.find(r=>r.source===g.key)?.target??null})),...config.allowedTags.filter(t=>!sample.some(g=>g.key.toUpperCase()===t.toUpperCase())).map(t=>({key:t,count:0,variants:[{tag:t,count:0}],allowedTag:t,typeCounts:{}}))]});
 const mkDashboard=()=>({lastRun:history.length?{dateUtc:history[0].createdUtc,mode:"manuel",status:"terminé",changed:1,skipped:0,failed:0}:null,latestBackup:history[0]??null,backups:history.length,backupBytes:history.length*500,changed:history.length,failed:0,skipped:0,schedule:{enabled:config.scheduledEnabled,triggers:["Chaque jour à 03:00"],nextCalendarLocal:config.scheduledEnabled?"20/12/2026 03:00":null,approximate:false},serverTime:new Date().toISOString()});
 const mkHistory=(id,source)=>({id,createdUtc:new Date().toISOString(),source,plannedItems:1,status:"terminé",changed:1,skipped:0,failed:0,sizeBytes:500});
 function start(kind,result){job={id:"job"+(++seq),kind,status:"running",stage:"Analyse",progress:0,startedUtc:new Date().toISOString()};jobResult=result;polls=0;return job;}
 const html=fs.readFileSync(path.resolve(__dirname,"../config.html"),"utf8");
 const dom=new JSDOM(html,{runScripts:"dangerously",url:"https://mock.invalid/web/",beforeParse(w){
  const timer=w.setTimeout.bind(w);w.setTimeout=(fn,ms,...a)=>timer(fn,ms===900?15:ms,...a);
  w.ApiClient={accessToken:()=>"fake",getUrl:p=>"https://mock.invalid/"+p};
  w.confirm=t=>{confirmCalls.push(t);return confirmResponse;};
  w.fetch=()=>{throw Error("Raw fetch must not bypass Jellyfin authentication");};
  w.URL.createObjectURL=()=>"blob:mock";w.URL.revokeObjectURL=()=>{};
  w.HTMLAnchorElement.prototype.click=function(){downloads.push(this.download)};
  w.ApiClient.ajax=async options=>{
   assert.equal(options.dataType,"json");assert.equal(options.headers,undefined);
   const route=options.url.split("MetadataManager/admin/v040/")[1],method=options.type,body=options.data?JSON.parse(options.data):null;
   if(body!==null)assert.equal(options.contentType,"application/json");
   calls.push({route,method,body});
   if(nextFailure){const err=nextFailure;nextFailure=null;throw err;}
   let data;
   if(route==="settings"){if(method==="POST"){assert.ok(body.aliases&&body.scope&&body.lockPolicies);config=body;}data=config;}
   else if(route==="lock-schema")data={types:["Movie","Series","Season","Episode","BoxSet","Audio"],fields:["Name","Overview","Genres","Studios","Tags","Cast","Runtime","OfficialRating","ProductionLocations"]};
    else if(route==="libraries")data=[{id:A,name:"Mes films"},{id:B,name:"Autres films"}];
   else if(route==="dashboard")data=mkDashboard();
   else if(route==="jobs/current"){
    if(job?.status==="running"&&!holdJob){polls++;job.progress=60;if(polls>=2){job.status="completed";job.stage="Terminé";job.progress=100;}}
    data={job};
   }
   else if(route==="jobs/inventory")data=start("inventory",mkInventory());
   else if(route==="jobs/tag-media")data=start("tagMedia",{tag:body.tag,items:[{id:"m",name:"Film tag",type:"Movie"}]});
   else if(route==="jobs/preview")data=start("preview",{requiresConfirmation:previewMode!=="safe",token:"test-token",totalItems:1,changedItems:1,removedTags:1,normalizedItems:1,accessRuleConflicts:previewMode==="blocked"?["Protected"]:[],changes:[{id:"m",name:"Film de test",type:"Movie",before:["Sci-Fi","Unused"],after:["Science-fiction"],locked:true}]});
   else if(route.startsWith("jobs/preview/")){
    const rule=route.split("/").pop();
    const c=rule==="lockTags"?{id:"s",name:"Saison",type:"Season",field:"Locks",before:[],after:["Tags"]}:rule==="studios"?{id:"e",name:"Episode",type:"Episode",field:"Studios",before:["Studio A"],after:[]}:{id:"m",name:"Film",type:"Movie",field:"Tags",before:["Own"],after:["Own","Marvel"]};
    data=start("preview",{rule,token:"token-"+rule,totalItems:1,changedItems:1,removedTags:0,normalizedItems:0,accessRuleConflicts:[],changes:[c]});
   }
   else if(route==="jobs/batch/preview"){
    const plans=body.rules.map((rule,i)=>({rule,totalItems:10,changedItems:1,accessRuleConflicts:[],changes:[{id:"m",name:"Film du lot",type:"Movie",field:rule==="lockTags"?"Locks":"Tags",before:[],after:rule==="lockTags"?["Tags"]:["Marvel"]}]}));
    data=start("batchPreview",{token:"batch-token",rules:body.rules,plans,changedItems:1,changeCount:plans.length,accessRuleConflicts:[]});
   }
   else if(route==="jobs/batch/apply"){
    if(body.token!=="batch-token")throw Error("Invalid batch token");
    data=start("batchApply",{batchId:"lot1",changed:body.rules.length,skipped:0,failed:0,results:body.rules.map(rule=>({rule,status:"terminée",result:{backupId:"lot-"+rule,changed:1,skipped:0,failed:0,issues:[]}}))});
   }
   else if(route==="quality/schema")data={types:["Movie","Series"],checks:["title","overview","primary"],defaults:[{itemType:"Movie",libraryId:"*",checks:["title","overview","primary"]},{itemType:"Series",libraryId:"*",checks:["title"]}]};
   else if(route==="quality/profiles"){if(method==="POST")lqProfiles=body;data=lqProfiles;}
   else if(route==="quality/latest")data={report:lqReport};
   else if(route==="jobs/quality"){const row={id:"m",name:"Film qualité",type:"Movie",dateCreated:"2026-12-01T10:00:00Z",libraries:[{id:A,name:"Mes films"}],issues:[{code:"missingPrimary",ignored:false}]};lqReport={totalItems:5,affectedItems:1,ignoredIssues:0,globalQuality:80,anomalyMedia:1,warningOnlyMedia:0,counts:{missingPrimary:1},findings:[row],worst:[row],createdUtc:new Date().toISOString()};data=start("quality",lqReport);}
   else if(route==="quality/ignore"){const issue=lqReport.findings[0].issues[0];issue.ignored=body.ignored;lqReport={...lqReport,affectedItems:body.ignored?0:1,ignoredIssues:body.ignored?1:0,globalQuality:body.ignored?100:80,anomalyMedia:body.ignored?0:1,worst:body.ignored?[]:lqReport.findings,counts:body.ignored?{}:{missingPrimary:1}};data=lqReport;}
   else if(route==="quality/ignore-batch"){const ignored=body[0].ignored;lqReport.findings[0].issues[0].ignored=ignored;lqReport={...lqReport,affectedItems:ignored?0:1,ignoredIssues:ignored?1:0,globalQuality:ignored?100:80,anomalyMedia:ignored?0:1,counts:ignored?{}:{missingPrimary:1}};data=lqReport;}
   else if(route==="quality/prune-ignores")data={deleted:0};
   else if(route==="jobs/apply"){assert.ok(body.token==="test-token"||body.token==="token-"+body.rule);history.unshift(mkHistory("b1","manuel"));data=start("apply",{backupId:"b1",changed:1,skipped:0,failed:0,issues:[]});}
   else if(route.startsWith("jobs/restore/")){history.unshift(mkHistory("b2","restauration"));data=start("restore",{backupId:"b2",changed:1,skipped:0,failed:0,issues:[]});}
   else if(route.endsWith("/cancel")){job.status="cancelled";job.error="Opération annulée.";data=job;}
   else if(route.endsWith("/result"))data=jobResult;
   else if(route==="history")data=history;
   else if(route==="backups/import"){assert.ok(body.backup);history.unshift(mkHistory("b3","import"));data=history[0];}
   else if(route==="backups/prune")data={deleted:0};
   else if(route.startsWith("backups/")&&route.endsWith("/delete")){const id=route.split("/")[1];history=history.filter(b=>b.id!==id);data={deleted:true};}
   else if(route.startsWith("backups/"))data={formatVersion:1,backup:{id:"b1",changes:[]},outcome:null};
   else if(route==="configuration/export")data={formatVersion:4,settings:config,qualityProfiles:lqProfiles,qualityIgnores:[]};
   else if(route==="configuration/import"){assert.ok([1,2,3,4].includes(body.formatVersion));config={...body.settings,scheduledEnabled:false,schedules:{lockTags:false,studios:false,propagate:false}};if(body.formatVersion===4)lqProfiles=body.qualityProfiles;data=config;}
   else throw Error("Unexpected route "+route);
   return structuredClone(data);
  };
 }});
 const doc=dom.window.document,$=id=>doc.getElementById(id);
 const wait=async(f)=>{for(let i=0;i<1200;i++){if(f())return;await new Promise(r=>setTimeout(r,5));}throw Error("Timeout: "+$("tcStatus").textContent);};
 const ready=()=>wait(()=>$("tcReload").disabled===false);
 const ruleCheck=key=>$("tcBatchRules").querySelector('[data-batch-rule="'+key+'"]');
 const checkedRules=()=>[...$("tcBatchRules").querySelectorAll('input:checked')].map(e=>e.dataset.batchRule);

 const clickTab=async t=>{const groups={aliases:"tags",locks:"maintenance",scope:"settings",preview:"maintenance",dashboard:"maintenance"};doc.querySelector('[data-tab="'+(groups[t]||t)+'"]').click();await ready();};
 const change=(x,v)=>{x.value=v;x.dispatchEvent(new dom.window.Event("change",{bubbles:true}));};
 const input=(x,v)=>{x.value=v;x.dispatchEvent(new dom.window.Event("input",{bubbles:true}));};
 const upload=(id,obj)=>{const f=$(id);Object.defineProperty(f,"files",{configurable:true,value:[{size:JSON.stringify(obj).length,text:async()=>JSON.stringify(obj)}]});f.dispatchEvent(new dom.window.Event("change",{bubbles:true}));};
 await wait(()=>$("tcStatus").textContent==="Inventaire chargé.");await ready();
 assert.match($("tcStats").textContent,/Tags autorisés/);assert.match($("tcDistribution").textContent,/Films/);
 assert.equal(doc.querySelectorAll("[data-tab]").length,5);
 await clickTab("tags");assert.match($("tcAllowedList").textContent,/Marvel/);assert.match($("tcTagList").textContent,/Films 2/);
 const marvelRow=[...$("tcTagList").children].find(r=>r.textContent.includes("Marvel"));[...marvelRow.querySelectorAll("button")].find(b=>b.textContent==="Renommer").click();
 input(marvelRow.querySelector(".tc-rename input"),"MARVEL");[...marvelRow.querySelectorAll(".tc-rename button")].find(b=>b.textContent==="Valider").click();
 assert.match($("tcAllowedList").textContent,/MARVEL/);$("tcSave").click();await ready();assert.ok(config.allowedTags.includes("MARVEL"));
 const renamedRow=[...$("tcTagList").children].find(r=>r.textContent.includes("MARVEL"));[...renamedRow.querySelectorAll("button")].find(b=>b.textContent==="Médias").click();await ready();assert.match($("tcTagMedia").textContent,/Film tag/);assert.equal($("tcTagMedia").querySelector("a").target,"_blank");
 // restore canonical style to keep other regression assertions unchanged.
 const reRow=[...$("tcTagList").children].find(r=>r.textContent.includes("MARVEL"));[...reRow.querySelectorAll("button")].find(b=>b.textContent==="Renommer").click();input(reRow.querySelector(".tc-rename input"),"Marvel");[...reRow.querySelectorAll(".tc-rename button")].find(b=>b.textContent==="Valider").click();$("tcSave").click();await ready();
 change($("tcSort"),"count");assert.match($("tcTagList").firstChild.textContent,/Marvel/);
 change($("tcTagType"),"Episode");assert.match($("tcTagList").textContent,/Sci-Fi/);assert.doesNotMatch($("tcTagList").textContent,/Unused/);
 change($("tcTagType"),"all");
 await clickTab("aliases");input($("tcAliasSource"),"Sci-Fi");input($("tcAliasTarget"),"Science-fiction");$("tcAliasAdd").click();assert.match($("tcAliasList").textContent,/Science-fiction/);
 await clickTab("tags");assert.match($("tcAllowedList").textContent,/Science-fiction/);
 await clickTab("scope");$("tcAllLibraries").click();
 const libLabel=[...$("tcLibraries").querySelectorAll("label")].find(l=>l.textContent==="Mes films");libLabel.querySelector("input").click();
 for(const l of $("tcTypes").querySelectorAll("label"))if(l.textContent!=="Films")l.querySelector("input").click();
 assert.match($("tcScopeSummary").textContent,/Mes films/);
 $("tcSave").click();await wait(()=>$("tcStatus").textContent==="Configuration enregistrée.");await ready();
 assert.deepEqual(config.aliases,[{source:"Sci-Fi",target:"Science-fiction"}]);assert.deepEqual(config.scope,{allLibraries:false,libraryIds:[A],itemTypes:["Movie"]});
 await clickTab("preview");
 assert.equal($("tcRule"),null,"no rule dropdown");
 assert.equal($("tcBatchRules").querySelectorAll('input[type="checkbox"]').length,4);
 assert.deepEqual(checkedRules(),["cleanup"]);
 ruleCheck("cleanup").click();assert.equal($("tcPreview").disabled,true);assert.equal($("tcApply").disabled,true);
 ruleCheck("cleanup").click();assert.equal($("tcPreview").disabled,false);
 holdJob=true;$("tcPreview").click();
 await wait(()=>$("tcStatus").textContent==="Simulation en cours…"&&!$("tcCancel").hidden&&!$("tcCancel").disabled);
 assert.equal(doc.querySelectorAll("progress, #tcJob, #tcJobPercent").length,0,"obsolete progress UI removed");
 assert.equal($("tcActivity").textContent.trim().replace(/\s+/g," "),"Simulation en cours… Annuler le traitement");
 assert.equal($("tcPreview").disabled,true);
 holdJob=false;await wait(()=>$("tcStatus").textContent.startsWith("Simulation terminée"));await ready();
 assert.equal($("tcCancel").hidden,true);
 assert.match($("tcPreviewList").textContent,/Film de test/);assert.match($("tcPreviewList").textContent,/Verrouillé/);assert.equal(calls.filter(c=>c.route==="jobs/apply").length,0);
 assert.equal($("tcApply").disabled,false);
 $("tcApply").click();await wait(()=>$("tcStatus").textContent.includes("Sauvegarde : b1"));await ready();
 assert.equal(calls.find(c=>c.route==="jobs/apply").body.token,"test-token");
 const executedBefore=calls.filter(c=>c.route==="jobs/apply").length,confBefore=confirmCalls.length;
 previewMode="safe";$("tcExecute").click();await wait(()=>$("tcStatus").textContent.includes("Sauvegarde : b1"));await ready();
 assert.equal(calls.filter(c=>c.route==="jobs/apply").length,executedBefore+1);assert.equal(confirmCalls.length,confBefore,"Safe execution bypasses confirmation");
 previewMode="sensitive";confirmResponse=false;$("tcExecute").click();await ready();assert.match($("tcStatus").textContent,/Exécution annulée/);assert.equal(calls.filter(c=>c.route==="jobs/apply").length,executedBefore+1);confirmResponse=true;
 previewMode="blocked";$("tcExecute").click();await ready();assert.match($("tcStatus").textContent,/Exécution bloquée/);assert.equal(calls.filter(c=>c.route==="jobs/apply").length,executedBefore+1);previewMode="sensitive";
 await clickTab("history");assert.match($("tcHistoryList").textContent,/manuel/);
 let row=$("tcHistoryList").querySelector(".tc-row");[...row.querySelectorAll("button")].find(b=>b.textContent==="Exporter").click();await wait(()=>downloads.includes("LibraryQuality-b1.json"));await ready();
 row=$("tcHistoryList").querySelector(".tc-row");[...row.querySelectorAll("button")].find(b=>b.textContent==="Restaurer").click();await wait(()=>$("tcStatus").textContent.includes("Sauvegarde : b2"));await ready();
 upload("tcBackupFile",{id:"old",changes:[]});await wait(()=>$("tcStatus").textContent==="Sauvegarde importée.");await ready();
 assert.match($("tcHistoryList").textContent,/import/);
 row=$("tcHistoryList").querySelector(".tc-row");[...row.querySelectorAll("button")].find(b=>b.textContent==="Supprimer").click();await wait(()=>$("tcStatus").textContent==="Sauvegarde supprimée.");await ready();
 await clickTab("settings");change($("tcRetention"),"30");await clickTab("maintenance");$("tcScheduled").click();$("tcSave").click();await wait(()=>$("tcStatus").textContent==="Configuration enregistrée.");await ready();
 assert.equal(config.retentionDays,30);assert.equal(config.scheduledEnabled,true);
 await clickTab("settings");$("tcExportConfig").click();await wait(()=>downloads.includes("LibraryQuality-configuration.json"));await ready();
 upload("tcConfigFile",{formatVersion:1,settings:{...config,scheduledEnabled:true}});await wait(()=>$("tcStatus").textContent.includes("Configuration importée"));await ready();assert.equal(config.scheduledEnabled,false);
 await clickTab("maintenance");
 assert.equal($("tcRules").children.length,4);
 for(const [rule,expect] of [["lockTags","Tags verrouillé"],["studios","Aucun studio"],["propagate","Marvel"]]){
  await clickTab("maintenance");$("tcRules").querySelector('[data-rule="'+rule+'"]').click();
  await wait(()=> $("tcStatus").textContent.startsWith("Simulation terminée"));await ready();
  assert.deepEqual(checkedRules(),[rule]);assert.match($("tcPreviewList").textContent,new RegExp(expect));
  assert.equal(doc.querySelectorAll("progress,#tcJob").length,0);
  $("tcApply").click();await wait(()=> $("tcStatus").textContent.includes("Sauvegarde : b1"));await ready();
  assert.ok(calls.some(c=>c.route==="jobs/apply"&&c.body.rule===rule&&c.body.token==="token-"+rule));
 }
 await clickTab("maintenance");$("tcSchedulelockTags").click();$("tcSave").click();await wait(()=>$("tcStatus").textContent==="Configuration enregistrée.");await ready();
 assert.equal(config.schedules.lockTags,true);assert.equal(config.schedules.studios,false);assert.equal(config.scheduledEnabled,false);
 await clickTab("settings");upload("tcConfigFile",{formatVersion:2,settings:config});await wait(()=>$("tcStatus").textContent.includes("Configuration importée"));await ready();assert.equal(config.schedules.lockTags,false);
 await clickTab("locks");assert.equal($("tcLockFieldTags").value,"lock");
 change($("tcLockFieldOverview"),"lock");change($("tcLockType"),"Season");assert.equal($("tcLockFieldOverview").value,"inherit");change($("tcLockFieldTags"),"preserve");
 $("tcSave").click();await wait(()=>$("tcStatus").textContent==="Configuration enregistrée.");await ready();
 assert.ok(config.lockPolicies.some(x=>x.itemType==="*"&&x.field==="Overview"&&x.action==="lock"));assert.ok(config.lockPolicies.some(x=>x.itemType==="Season"&&x.field==="Tags"&&x.action==="preserve"));
 await clickTab("quality");assert.match($("lqSummary").textContent,/Aucune analyse/);
 assert.equal($("lqType").value,"*");assert.equal($("lqLibrary").value,"*");assert.equal($("lqChecks").querySelector('input[value="overview"]').indeterminate,true);
 assert.equal(doc.querySelector('[data-tab="audit"]'),null);assert.equal($("lqWorst"),null);
 $("lqChecks").querySelector('input[value="title"]').click();$("lqSave").click();await ready();
 assert.equal(lqProfiles.length,2);assert.ok(lqProfiles.every(p=>!p.checks.includes("title")));assert.ok(lqProfiles.find(p=>p.itemType==="Movie").checks.includes("primary"));
 change($("lqType"),"Movie");change($("lqLibrary"),A);$("lqChecks").querySelector('input[value="overview"]').click();$("lqSave").click();await ready();assert.ok(lqProfiles.some(p=>p.libraryId===A&&p.itemType==="Movie"&&!p.checks.includes("overview")));
 $("lqScan").click();await wait(()=>$("tcStatus").textContent.startsWith("Analyse qualité terminée"));await ready();
 assert.match($("lqSummary").textContent,/80 %/);assert.match($("lqSummary").textContent,/1 média\(s\) avec anomalie/);assert.match($("lqSummary").textContent,/Avertissements/);assert.match($("lqList").textContent,/Film qualité/);assert.equal($("lqList").querySelector("a").target,"_blank");assert.match($("lqList").querySelector("a").rel,/noopener/);
 $("lqList").querySelector("button").click();await ready();assert.match($("lqSummary").textContent,/100 %/);assert.match($("lqSummary").textContent,/0 média\(s\) avec anomalie/);
 input($("lqFilterIgnored"),"ignored");assert.match($("lqList").textContent,/Film qualité/);$("lqList").querySelector("button").click();await ready();input($("lqFilterIgnored"),"active");
 input($("lqFilterLibrary"),B);assert.doesNotMatch($("lqList").textContent,/Film qualité/);input($("lqFilterLibrary"),A);
 input($("lqFrom"),"2026-12-02");assert.doesNotMatch($("lqList").textContent,/Film qualité/);input($("lqFrom"),"");
 $("lqExport").click();assert.ok(downloads.includes("LibraryQuality-rapport.csv"));
 $("lqSelectPage").click();$("lqIgnoreSelected").click();await ready();assert.ok(calls.some(c=>c.route==="quality/ignore-batch"));assert.match($("lqSummary").textContent,/100 %/);assert.match($("lqSummary").textContent,/0 média\(s\) avec anomalie/);
 input($("lqFilterIgnored"),"ignored");$("lqSelectPage").click();$("lqRestoreSelected").click();await ready();input($("lqFilterIgnored"),"active");assert.match($("lqSummary").textContent,/80 %/);
 input($("lqFilterType"),"Series");assert.doesNotMatch($("lqList").textContent,/Film qualité/);input($("lqFilterType"),"all");
 await clickTab("settings");upload("tcConfigFile",{formatVersion:4,settings:config,qualityProfiles:[{itemType:"Movie",libraryId:"*",checks:["title"]}],qualityIgnores:[]});await wait(()=>$("tcStatus").textContent.includes("Configuration importée"));await ready();
 assert.equal(lqProfiles.length,1);change($("lqType"),"Movie");change($("lqLibrary"),"*");assert.equal($("lqChecks").querySelector('input[value="title"]').checked,true);assert.equal($("lqChecks").querySelector('input[value="overview"]').checked,false);
 await clickTab("maintenance");$("tcBatchShortcut").click();
 assert.deepEqual(checkedRules(),["propagate"],"shortcut keeps current selection");
 ruleCheck("propagate").click();assert.equal($("tcPreview").disabled,true);
 ruleCheck("lockTags").click();ruleCheck("cleanup").click();
 assert.deepEqual(checkedRules(),["cleanup","lockTags"]);
 assert.equal($("tcPreview").disabled,false);
 holdJob=true;$("tcPreview").click();await wait(()=>$("tcStatus").textContent==="Simulation groupée en cours…"&&!$("tcCancel").hidden);assert.equal(doc.querySelectorAll("progress,#tcJob").length,0);
 holdJob=false;await wait(()=>$("tcStatus").textContent.startsWith("Simulation groupée terminée"));await ready();
 assert.match($("tcPreviewResult").textContent,/Gestion des verrouillages/);assert.match($("tcPreviewList").textContent,/Nettoyage des tags/);
 assert.equal($("tcApply").disabled,false);
 ruleCheck("studios").click();assert.equal($("tcApply").disabled,true);assert.equal($("tcPreviewList").children.length,0);
 ruleCheck("studios").click();assert.equal($("tcApply").disabled,true);
 $("tcPreview").click();await wait(()=>$("tcStatus").textContent.startsWith("Simulation groupée terminée"));await ready();
 assert.equal($("tcApply").disabled,false);$("tcApply").click();
 await wait(()=>$("tcStatus").textContent.startsWith("Lot terminé"));await ready();
 assert.ok(calls.some(c=>c.route==="jobs/batch/apply"&&c.body.token==="batch-token"&&c.body.rules.join(",")==="cleanup,lockTags"));assert.match($("tcLastResult").textContent,/Sauvegarde : lot-lockTags/);
 await clickTab("dashboard");
 holdJob=true;$("tcDashInventory").click();await wait(()=>!$("tcCancel").hidden&&!$("tcCancel").disabled);$("tcCancel").click();
 await wait(()=>$("tcStatus").textContent.includes("Opération annulée"));await ready();assert.equal($("tcCancel").hidden,true);holdJob=false;
 nextFailure={status:401};$("tcDashRefresh").click();await wait(()=>$("tcStatus").textContent.includes("HTTP 401"));await ready();
 nextFailure={status:403};$("tcDashRefresh").click();await wait(()=>$("tcStatus").textContent.includes("HTTP 403"));await ready();
 nextFailure={status:409,json:async()=>({message:"Une opération est déjà en cours."})};$("tcDashRefresh").click();await wait(()=>$("tcStatus").textContent.includes("Une opération est déjà en cours."));await ready();
 $("tcDashInventory").click();await wait(()=>$("tcStatus").textContent==="Inventaire chargé.");await ready();
 assert.ok(calls.every(c=>c.route));dom.window.close();
 console.log("PASS: native ApiClient, dashboard, type filters/sort, readable whitelist, alias creation, scope, single status without progress, background preview/apply/restore, cancellation, backup exchange/deletion, config exchange, advanced locks, audit filters/CSV, batch preview/apply, and 401/403/409.");
})().catch(e=>{console.error(e);process.exit(1);});
