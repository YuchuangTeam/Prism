import { build } from "esbuild";
import { mkdir, copyFile, writeFile, readFile } from "node:fs/promises";
const out = "app/www";
await mkdir(out, {recursive:true});
await copyFile("ui/index.html", out + "/index.html");
for (const file of ["Mark.png", "Welcome.png"]) await copyFile("app/Assets/" + file, out + "/" + file);
const result = await build({
  entryPoints:["ui/main.tsx"], outfile:out + "/prism.js", bundle:true,
  target:"es2022", loader:{".svg":"dataurl"}, minify:true, legalComments:"eof", metafile:true,
  define:{"process.env.NODE_ENV":'"production"'}
});
const deps=new Set(Object.keys(result.metafile.inputs).map(f=>f.match(/^node_modules\/((?:@[^/]+\/)?[^/]+)/)?.[1]).filter(Boolean));
let licenses="";
for(const name of [...deps].sort()){
  const dir="node_modules/"+name;
  const info=JSON.parse(await readFile(dir+"/package.json","utf8"));
  licenses+=name+" "+info.version+" ("+info.license+")\n";
  if(name==="@lobehub/icons-static-svg"){
    licenses+=await readFile("tools/LobeIcons-LICENSE.txt","utf8")+"\n\n";
    continue;
  }
  for(const license of ["LICENSE","LICENSE.md","LICENSE.txt","license","license.md","LICENSE-MIT","LICENSE.rst"]){
    try { licenses+=await readFile(dir+"/"+license,"utf8")+"\n\n"; break; } catch {}
  }
}
await writeFile(out+"/THIRD-PARTY.txt",licenses);
