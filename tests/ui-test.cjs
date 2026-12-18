const {chromium}=require("playwright");
const assert=require("node:assert/strict");
const path=require("node:path");
(async()=>{
 const browser=await chromium.launch({...(process.env.CHROMIUM_PATH?{executablePath:process.env.CHROMIUM_PATH}:{}),headless:true,args:["--no-sandbox","--disable-dev-shm-usage","--disable-gpu"]});
 try{
  const page=await browser.newPage({viewport:{width:1150,height:900}});
  page.on("dialog",d=>d.accept());const errors=[];page.on("pageerror",e=>errors.push(String(e)));
  await page.addInitScript(()=>{
   let config={allowedTags:["Animation","Marvel","Science-fiction","Fantastique","Noël","Disney","Aventure","Comédie","Documentaire","Voyage dans le temps","LGBTQIA+","Studio Ghibli"],scheduledEnabled:false,aliases:[],scope:{allLibraries:true,libraryIds:[],itemTypes:["Movie","Series","Episode","BoxSet"]},retentionDays:0};
   const sample=[["marvel",140],["Science-fiction",96],["Animation",154],["Sci-Fi",19],["Aventure",55],["Comédie",79],["Unused",1],["Fantastique",93],["Documentaire",18],["Noël",22],["Disney",43],["Voyage dans le temps",12],["LGBTQIA+",17],["Studio Ghibli",24]];
   let job=null,result=null,p=0,seq=0;
   const start=(kind,data)=>{p=0;result=data;job={id:"j"+(++seq),kind,status:"running",stage:"Analyse",progress:0};return job;};
   window.ApiClient={accessToken:()=>"fake",getUrl:p=>"https://mock.invalid/"+p};
   window.fetch=()=>{throw Error("Raw fetch not permitted");};
   window.ApiClient.ajax=async opts=>{
    if(opts.dataType!=="json"||opts.headers)throw Error("Native AJAX contract");
    const route=opts.url.split("MetadataManager/admin/v040/")[1],body=opts.data?JSON.parse(opts.data):null;
    let data;
    if(route==="settings"){if(opts.type==="POST")config=body;data=config;}
    else if(route==="lock-schema")data={types:["Movie","Series","Season","Episode","BoxSet","Audio"],fields:["Name","Overview","Genres","Studios","Tags","Cast","Runtime","OfficialRating","ProductionLocations"]};
    else if(route==="libraries")data=[{id:"l1",name:"Films"},{id:"l2",name:"Séries"}];
    else if(route==="dashboard")data={lastRun:{dateUtc:new Date().toISOString(),mode:"manuel",status:"terminé",changed:135,skipped:2,failed:0},backups:4,backupBytes:340000,changed:135,skipped:2,failed:0,schedule:{enabled:config.scheduledEnabled,triggers:["Chaque jour à 03:00"],approximate:false},latestBackup:{createdUtc:new Date().toISOString()}};
    else if(route==="jobs/current"){if(job?.status==="running"&&++p>=1){job.status="completed";job.progress=100;job.stage="Terminé";}data={job};}
    else if(route==="jobs/inventory")data=start("inventory",{totalItems:2207,typeCounts:{Movie:540,Series:100,Episode:1450,BoxSet:117},accessRuleTags:[],tags:sample.map(([key,count])=>({key,count,variants:[{tag:key,count}],allowedTag:config.allowedTags.find(t=>t.toUpperCase()===key.toUpperCase())??null,typeCounts:{Movie:Math.ceil(count/2),Episode:Math.floor(count/2)}}))});
    else if(route==="jobs/preview")data=start("preview",{token:"abc",totalItems:540,changedItems:1,removedTags:1,normalizedItems:1,accessRuleConflicts:[],changes:[{id:"m",name:"Film de test",type:"Movie",locked:true,before:["Sci-Fi","Unused"],after:["Science-fiction"]}]});
    else if(route.startsWith("jobs/preview/")){
     const rule=route.split("/").pop();
     const c=rule==="lockTags"?{id:"s",name:"Saison",type:"Season",field:"Locks",before:[],after:["Tags"]}:rule==="studios"?{id:"e",name:"Episode",type:"Episode",field:"Studios",before:["Studio A"],after:[]}:{id:"m",name:"Film",type:"Movie",field:"Tags",before:["Own"],after:["Own","Marvel"]};
     data=start("preview",{rule,token:"abc-"+rule,totalItems:2207,changedItems:1,removedTags:0,normalizedItems:0,accessRuleConflicts:[],changes:[c]});
    }
    else if(route==="jobs/batch/preview"){
    const plans=body.rules.map((rule,i)=>({rule,totalItems:10,changedItems:1,accessRuleConflicts:[],changes:[{id:"m",name:"Film du lot",type:"Movie",field:rule==="lockTags"?"Locks":"Tags",before:[],after:rule==="lockTags"?["Tags"]:["Marvel"]}]}));
    data=start("batchPreview",{token:"batch-token",rules:body.rules,plans,changedItems:1,changeCount:plans.length,accessRuleConflicts:[]});
   }
   else if(route==="jobs/batch/apply"){
    if(body.token!=="batch-token")throw Error("Invalid batch token");
    data=start("batchApply",{batchId:"lot1",changed:body.rules.length,skipped:0,failed:0,results:body.rules.map(rule=>({rule,status:"terminée",result:{backupId:"lot-"+rule,changed:1,skipped:0,failed:0,issues:[]}}))});
   }
   else if(route==="quality/schema")data={types:["Movie","Series"],checks:["title","overview"],defaults:[{itemType:"Movie",libraryId:"*",checks:["title","overview"]},{itemType:"Series",libraryId:"*",checks:["title"]}]};
   else if(route==="quality/profiles")data=[];
   else if(route==="quality/latest")data={report:null};
   else if(route==="jobs/quality")data=start("quality",{totalItems:5,affectedItems:2,globalQuality:60,ignoredIssues:0,counts:{missingOverview:2,lockPolicy:1},findings:[{id:"m",name:"Film du lot",type:"Movie",libraries:[],issues:[{code:"missingOverview",ignored:false},{code:"lockPolicy",ignored:false}]},{id:"s",name:"Série test",type:"Series",libraries:[],issues:[{code:"missingOverview",ignored:false}]}],createdUtc:new Date().toISOString()});
   else if(route==="jobs/apply")data=start("apply",{backupId:"b1",changed:1,skipped:0,failed:0,issues:[]});
    else if(route.endsWith("/result"))data=result;
    else if(route==="history")data=[{id:"b1",createdUtc:new Date().toISOString(),source:"manuel",plannedItems:1,status:"terminé",changed:1,skipped:0,failed:0,sizeBytes:500}];
    else throw Error("Unexpected "+route);
    return structuredClone(data);
   };
  });
  await page.goto("file://"+path.resolve(__dirname,"../config.html"));
  // Simulate the dark host theme; the plugin is embedded in Jellyfin rather than supplying a shell.
  await page.addStyleTag({content:'body{background:#161616;color:#eee;font:15px Arial,sans-serif;margin:0;padding:24px;--theme-background-color:#161616;--theme-text-color:#eee}.content-primary{max-width:1100px;margin:auto}.emby-button{background:#333;color:#fff;border:0;border-radius:6px;padding:10px 13px;font:inherit;cursor:pointer}.button-submit{background:#007eb1;color:white}button:focus-visible,input:focus-visible,select:focus-visible{outline:2px solid #00a4dc;outline-offset:2px}'});
  await page.getByText("Inventaire chargé.",{exact:true}).waitFor();
  await page.getByRole("tab",{name:"Maintenance"}).click();
  assert.equal(await page.locator("[data-tab]").count(),5);assert.equal(await page.locator("#tcRules article").count(),4);await page.locator("#tcSchedules summary").click();
  if(process.env.TC_SCREENSHOTS)await page.screenshot({path:process.env.TC_SCREENSHOTS+"/rules-desktop.png",fullPage:true});
  await page.setViewportSize({width:390,height:844});
  assert.equal(await page.evaluate(()=>document.documentElement.scrollWidth<=innerWidth+2),true,"maintenance mobile horizontal overflow");
  if(process.env.TC_SCREENSHOTS)await page.screenshot({path:process.env.TC_SCREENSHOTS+"/rules-mobile.png",fullPage:true});
  for(const [rule,expect] of [["lockTags","Tags verrouillé"],["studios","Aucun studio"],["propagate","Marvel"]]){
    await page.getByRole("tab",{name:"Maintenance"}).click();
    await page.locator('#tcRules [data-rule="'+rule+'"]').click();
    await page.getByText("Simulation en cours…",{exact:true}).waitFor();
    assert.equal(await page.locator("progress,#tcJob,#tcJobPercent").count(),0);
    await page.getByRole("button",{name:"Annuler le traitement"}).waitFor();
    await page.getByText("Simulation terminée. Aucune métadonnée n’a été modifiée.").waitFor();
    assert.ok((await page.locator("#tcPreviewList").innerText()).includes(expect));
  }
  await page.getByRole("tab",{name:"Maintenance"}).click();await page.locator("#tcLockDetails summary").click();
  assert.equal(await page.locator("#tcLockFieldTags").inputValue(),"lock");
  await page.locator("#tcLockFieldOverview").selectOption("lock");
  await page.locator("#tcLockType").selectOption("Season");await page.locator("#tcLockFieldTags").selectOption("preserve");
  await page.getByRole("button",{name:"Enregistrer",exact:true}).click();await page.getByText("Configuration enregistrée.",{exact:true}).waitFor();
  assert.equal(await page.evaluate(()=>document.documentElement.scrollWidth<=innerWidth+2),true,"locks mobile width");
  if(process.env.TC_SCREENSHOTS)await page.screenshot({path:process.env.TC_SCREENSHOTS+"/locks-mobile.png",fullPage:true});
  await page.getByRole("tab",{name:"Qualité",exact:true}).click();await page.locator("#lqScan").click();await page.getByText("Analyse qualité terminée. Aucun média modifié.").waitFor();
  assert.ok((await page.locator("#lqList").innerText()).includes("Film du lot"));assert.equal(await page.evaluate(()=>document.documentElement.scrollWidth<=innerWidth+2),true,"quality mobile width");
  if(process.env.TC_SCREENSHOTS)await page.screenshot({path:process.env.TC_SCREENSHOTS+"/quality-mobile.png",fullPage:true});
  await page.getByRole("tab",{name:"Maintenance"}).click();await page.locator("#tcBatchShortcut").click();
  assert.equal(await page.locator("#tcRule").count(),0);
  assert.equal(await page.locator("#tcBatchRules input[type=checkbox]").count(),4);
  await page.locator('[data-batch-rule="propagate"]').uncheck();
  assert.equal(await page.locator("#tcPreview").isDisabled(),true);
  await page.locator("#tcBatchRules").getByText("Gestion des verrouillages",{exact:true}).click();
  assert.equal(await page.locator('[data-batch-rule="lockTags"]').isChecked(),true);
  await page.locator('[data-batch-rule="cleanup"]').check();await page.locator("#tcPreview").click();
  await page.getByText("Simulation groupée terminée. Aucune métadonnée n’a été modifiée.").waitFor();
  assert.ok((await page.locator("#tcPreviewList").innerText()).includes("Gestion des verrouillages"));
  if(process.env.TC_SCREENSHOTS)await page.screenshot({path:process.env.TC_SCREENSHOTS+"/batch-mobile.png",fullPage:true});
  await page.locator("#tcApply").click();await page.getByText(/Lot terminé :/).waitFor();
  assert.ok((await page.locator("#tcLastResult").innerText()).includes("lot-lockTags"));assert.equal(await page.evaluate(()=>document.documentElement.scrollWidth<=innerWidth+2),true,"batch mobile width");
  await page.setViewportSize({width:1150,height:900});
  await page.getByRole("tab",{name:"Tags"}).click();await page.locator("#tcAllowedDetails summary").click();
  assert.ok(await page.locator("#tcAllowedList").innerText().then(x=>x.includes("Science-fiction")));
  if(process.env.TC_SCREENSHOTS)await page.screenshot({path:process.env.TC_SCREENSHOTS+"/tags-desktop.png",fullPage:true});
  await page.setViewportSize({width:390,height:844});
  assert.equal(await page.evaluate(()=>document.documentElement.scrollWidth<=innerWidth+2),true,"mobile horizontal overflow");
  if(process.env.TC_SCREENSHOTS)await page.screenshot({path:process.env.TC_SCREENSHOTS+"/tags-mobile.png",fullPage:true});
  await page.getByRole("tab",{name:"Tags"}).click();await page.locator("#tcAliasDetails summary").click();
  await page.locator("#tcAliasSource").fill("Sci-Fi");await page.locator("#tcAliasTarget").fill("Science-fiction");await page.getByRole("button",{name:"Ajouter la fusion"}).click();
  assert.ok((await page.locator("#tcAliasList").innerText()).includes("Science-fiction"));
  await page.getByRole("button",{name:"Enregistrer",exact:true}).click();
  await page.getByText("Configuration enregistrée.",{exact:true}).waitFor();
  await page.getByRole("tab",{name:"Maintenance"}).click();
  await page.locator('[data-batch-rule="lockTags"]').uncheck();
  assert.equal(await page.locator('[data-batch-rule="cleanup"]').isChecked(),true);
  await page.locator("#tcPreview").click();
  await page.getByText("Simulation en cours…",{exact:true}).waitFor();
  await page.getByRole("button",{name:"Annuler le traitement"}).waitFor();
  assert.equal(await page.locator("progress, #tcJob, #tcJobPercent").count(),0);
  assert.equal(await page.locator("#tcActivity").innerText().then(s=>s.trim().replace(/\s+/g," ")),"Simulation en cours… Annuler le traitement");
  assert.equal(await page.evaluate(()=>document.documentElement.scrollWidth<=innerWidth+2),true,"mobile horizontal overflow during job");
  await page.getByText("Simulation terminée. Aucune métadonnée n’a été modifiée.").waitFor();
  assert.equal(await page.getByRole("button",{name:"Annuler le traitement"}).count(),0);
  assert.ok((await page.locator("#tcPreviewList").innerText()).includes("Film de test"));
  await page.getByRole("button",{name:"Appliquer la règle"}).click();
  await page.getByText(/Sauvegarde : b1/, {exact:false}).first().waitFor();
  assert.deepEqual(errors,[]);
  console.log("PASS: Chromium rendered desktop and mobile, four rule cards and simulations, advanced locks, batch and audit, allowed list, alias editor, single status without progress, preview/apply and no horizontal overflow.");
 }finally{await browser.close();}
})().catch(e=>{console.error(e);process.exit(1);});
