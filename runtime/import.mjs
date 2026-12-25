// Optional one-time adoption. Copy engine caches and recipes only, never the old app, API keys, sessions, or weights.
import { cpSync,existsSync,readdirSync,mkdirSync,writeFileSync,readFileSync,renameSync,rmSync } from 'node:fs';
import { join, resolve, dirname } from 'node:path';
import { fileURLToPath } from 'node:url';
const here=dirname(fileURLToPath(import.meta.url));
const local=process.env.LOCALAPPDATA;
const source=join(local,'Strata'),program=join(local,'Programs','Strata');
const data=resolve(process.argv[2]||join(local,'Prism','Backend')),dest=join(data,'Strata');
const read=file=>JSON.parse(readFileSync(file,'utf8').replace(/^\uFEFF/,''));
const write=(path,obj)=>writeFileSync(path,JSON.stringify(obj,null,2),{flag:'wx'});
if(!existsSync(join(source,'install')))throw Error('没有找到本机 Strata 的模型配置。');
if(!existsSync(join(here,'control','strata.py')))throw Error('请从完整的 Prism 安装目录运行此工具。');
const folder=read(join(source,'app-settings.json')).data_dir;
if(!folder||!existsSync(folder))throw Error('原模型目录不可用。');
mkdirSync(join(dest,'install'),{recursive:true});
mkdirSync(join(dest,'components'),{recursive:true});
if(!existsSync(join(dest,'app-settings.json')))write(join(dest,'app-settings.json'),{data_dir:folder,data_dir_at:Date.now()/1000,installs:[join(dest,'install')]});
function movePath(value){
  if(typeof value==='string'){
    for(const [from,to] of [[program,here],[source,dest]]){
      if(value.toLowerCase().startsWith(from.toLowerCase()+'\\'))return to+value.slice(from.length);
    }
  }
  return value;
}
const exclude=new Set(['api_key','mcp','mcp_servers','tools','key','token','passphrase','password']);
function clean(key,value){
  if(exclude.has(key.toLowerCase())||/(key|token|password|secret)$/i.test(key))return undefined;
  if(key==='env')return Object.fromEntries(Object.entries(value||{}).filter(([k])=>k.startsWith('STRATA_')&&!/key|token|pass|secret/i.test(k)));
  return movePath(value);
}
for(const part of ['components/engine','components/shapes','install/third_party']){
  const dir=join(dest,part);
  if(existsSync(dir)||!existsSync(join(source,part)))continue;
  const tmp=dir+'.import-'+process.pid;
  try{
    cpSync(join(source,part),tmp,{recursive:true,filter:p=>!/[\\/](\.updates|\.s|__pycache__)([\\/]|$)/.test(p)});
    renameSync(tmp,dir);
  }finally{rmSync(tmp,{recursive:true,force:true})}
}
let count=0;
for(const name of readdirSync(join(source,'install'))){
  if(!/^strata-[a-z0-9_.-]+\.json$/i.test(name)||existsSync(join(dest,'install',name)))continue;
  const cfg=read(join(source,'install',name));
  if(!/^component:strata-[a-z0-9_-]+$/.test(cfg.exe)||!Array.isArray(cfg.args))continue;
  const copy=JSON.parse(JSON.stringify(cfg,clean));
  copy.cwd=join(here,'control');
  copy.log=join(dest,'install',name.slice(0,-5)+'.log');
  write(join(dest,'install',name),copy);count++;
}
console.log('Imported models: '+count);
