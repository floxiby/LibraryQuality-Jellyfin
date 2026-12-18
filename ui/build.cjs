// No dependencies. Generate the single embedded Jellyfin page.
const fs=require("node:fs"),path=require("node:path");
const read=name=>fs.readFileSync(path.join(__dirname,name),"utf8");
const script=["core.js","tags.js","maintenance.js","quality.js","operations.js","events.js"].map(read).join("");
const output=read("layout.html").replace("<!-- LQ_STYLES -->",()=>"<style>\n"+read("styles.css")+"</style>").replace("<!-- LQ_SCRIPT -->",()=>"<script>\n"+script+"</script>");
const target=path.join(__dirname,"..","config.html");
if(process.argv.includes("--check")){if(fs.readFileSync(target,"utf8")!==output)throw Error("Regenerate config.html with node ui/build.cjs");}
else fs.writeFileSync(target,output);
