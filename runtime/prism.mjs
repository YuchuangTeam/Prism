// Prism uses Strata Control directly. This process does not start the Strata desktop, web UI or agent.
import http from 'node:http';
import { randomUUID, timingSafeEqual } from 'node:crypto';
import { fileURLToPath } from 'node:url';
import { join, dirname, resolve } from 'node:path';
import { existsSync, mkdirSync, readFileSync, writeFileSync } from 'node:fs';
import { createInterface } from 'node:readline';
import { spawn } from 'node:child_process';
import { networkInterfaces } from 'node:os';
import {contextOptions,loadContext} from './context.mjs';
import {draftDownloader,draftLoads} from './draft-load.mjs';
import {controlVersion,engineVersion,updateRows,installUpdates,installedEngines,changeEngine} from './engines.mjs';
import {serviceKeys} from './service-keys.mjs';
import {installModel} from './download-space.mjs';

const root=dirname(fileURLToPath(import.meta.url));
const data=resolve(process.argv[2]);
const base=join(data,'Strata'), state=join(data,'State');
const file=join(base,'app-settings.json');
for(const dir of [state,join(base,'install'),join(base,'components'),join(data,'Roaming')])mkdirSync(dir,{recursive:true});
for(const key of Object.keys(process.env))if(key.startsWith('STRATA_'))delete process.env[key];
Object.assign(process.env,{
  LOCALAPPDATA:data, APPDATA:join(data,'Roaming'), STRATA_PACKAGED:'1',
  STRATA_HOME:state,STRATA_CONTROL_DIR:join(root,'control'),STRATA_INSTALL_DIR:join(base,'install'),
  STRATA_COMPONENTS_DIR:join(base,'components'),STRATA_SETTINGS_FILE:file,PYTHONDONTWRITEBYTECODE:'1'
});
const io=createInterface({input:process.stdin});
const options=JSON.parse(await new Promise(done=>io.once('line',done)));
if(!options.secret || options.secret.length<32)throw Error('Missing local credentials');
const publicKeys=serviceKeys(options.apiKeys);
delete options.apiKeys;
const {findControl,createControl,updatedControlDirectory,runCli}=await import('./host/server/control-runtime.mjs');
const {createNativeControl}=await import('./host/server/native-control.mjs');
const {rememberDataFolder}=await import('./host/server/model-folder.mjs');
const {nativeModelEntries}=await import('./host/server/native-models.mjs');
const {nativeGateway}=await import('./host/server/native-gateway.mjs');
const {apiPath}=await import('./host/server/api-paths.mjs');
const {loadFields,loadArguments,familyOf,removeModel,draftInfo,profileSettings}=await import('./loading.mjs');
const {validateNativeSettings}=await import('./host/server/native-settings.mjs');
const selected=findControl();
if(!selected)throw Error('Incomplete Prism runtime');
const runningControlVersion=controlVersion(selected,updatedControlDirectory());
let installedControlVersion=runningControlVersion;
function refreshControlVersion(){
  // Reuse startup selection so an incomplete or older package never replaces the displayed version.
  installedControlVersion=controlVersion(findControl()||selected,updatedControlDirectory())||runningControlVersion;
}
const control=createControl({control:selected});
const saveProfile=control.saveProfile;
control.saveProfile=async(name,path)=>{
  const config=JSON.parse(readFileSync(path,'utf8'));
  const before=JSON.stringify(config);
  if(JSON.stringify(profileSettings(config))!==before)writeFileSync(path,JSON.stringify(config,null,2),{mode:0o600});
  return saveProfile(name,path);
};
const active=new Map(),recent=[];
const serving={
  open(info){const entry={...info,id:randomUUID(),at:new Date().toISOString(),state:'queued'};active.set(entry.id,entry);return entry},
  mark(id,patch){const req=active.get(id);if(req)Object.assign(req,patch)},
  finish(id,result={}){
    const req=active.get(id);
    if(req){
      const {instanceId,at,tokensIn,tokensOut,tps,promptTps}=req;
      recent.unshift({instanceId,at,tokensIn,tokensOut,tps,promptTps,durationMs:result.durationMs,state:result.error?'error':'done'});
      if(recent.length>30)recent.pop();
    }
    active.delete(id);
  }
};
// Retain older installations' storage. A disconnected custom drive must never
// silently redirect the next multi-GB download to the system disk.
const previousFolder=join(data,'Models');
const defaultFolder=existsSync(previousFolder)?previousFolder:join(dirname(data),'Models');
function savedFolder(path,key){
  try{
    const value=JSON.parse(readFileSync(path,'utf8').replace(/^\uFEFF/,''))[key];
    if(typeof value==='string'&&value.trim())return value;
  }catch{}
}
const hostFolder=savedFolder(join(state,'native-host.json'),'downloadDirectory');
function modelFolder(){
  return savedFolder(file,'data_dir')||hostFolder||defaultFolder;
}
if(modelFolder()===defaultFolder){
  mkdirSync(defaultFolder,{recursive:true});
  if(!hostFolder&&!existsSync(file))rememberDataFolder(file,defaultFolder);
}
process.env.STRATA_MODELS_DIR=modelFolder();
const monitor=await import('./monitor.mjs').catch(()=>null);
delete process.env.STRATA_MODELS_DIR;
function spawnNative(command,args,options){
  // Only model installs use Prism's source policy. Component updates stay on Control's signed feed.
  if(command===selected.python&&args[0]===join(selected.dir,'tools/strata_mcp.py')){
    args=[join(root,'model_install.py'),...args];
  }
  return spawn(command,args,options);
}
const native=createNativeControl({directory:state,control,spawnProcess:spawnNative,requests:()=>[...active.values()],modelsDirectory:modelFolder});
const drafts=draftLoads(native,draftDownloader(runCli,selected,root));
const answer=(res,value,status=200)=>{
  res.writeHead(status,{'Content-Type':'application/json; charset=utf-8','Cache-Control':'no-store'});
  res.end(JSON.stringify(value));
};
let checkedUpdates=[], updating=null, changing=false, closing=false;
const error=(res,message,status=400)=>answer(res,{error:{message}},status);
async function read(req){
  const parts=[];let total=0;
  for await(const part of req){
    total+=part.length;if(total>64*1024*1024)throw Error('请求体超过 64 MB。');
    parts.push(part);
  }
  return total?JSON.parse(Buffer.concat(parts).toString('utf8')):{};
}
function same(a,b){const first=Buffer.from(a||''),second=Buffer.from(b);return first.length===second.length&&timingSafeEqual(first,second)}
function jobs(){
  const rows=native.state().jobs.map(j=>({id:j.id,kind:j.kind,model:j.model,state:j.state,error:j.error,summary:j.summary,progress:j.progress?.percent}));
  if(updating)rows.push(updating);
  return drafts.jobs(rows);
}
function snapshot(){
  const s=native.state(),hw=s.hardware;
  function fields(entry){try{return entry.ready?loadFields(native,entry):null}catch{return null}}
  return {
    hardware:hw?{ram:hw.ram_gb,free:hw.ram_available_gb,gpus:(hw.gpus||[]).filter(g=>g.usable!==false).map(g=>({name:g.name,index:g.index,total:g.vram_gb,free:g.free_gb}))}:null,
    installed:{models:(s.installed?.models||[]).map(entry=>({
      model:entry.model,model_name:entry.custom&&entry.display_name?entry.display_name:entry.model_name,custom:entry.custom===true,
      family:familyOf(s,entry),tuning:fields(entry),
      context:loadContext(s.catalog,entry),contexts:contextOptions(s.catalog,entry),draft:draftInfo(s.catalog,entry),ready:entry.ready,diskGb:entry.diskGb,
      sharedBytes:entry.sharedBytes,removableGb:entry.removableGb
    }))},
    instances:s.instances.map(({id,model,apiModelId,status,context,vision,error})=>({id,model,apiModelId,status,context,vision,error})),
    jobs:jobs(),checking:s.checking,error:s.error||s.installerError||'',folder:s.downloadDirectory||modelFolder(),
    engine:engineVersion(s),control:installedControlVersion,controlRestart:installedControlVersion!==runningControlVersion,service:serviceInfo(),
    catalog:(s.catalog?.families||[]).map(f=>({id:f.family,name:f.title,variants:f.sizes.map(m=>({
      id:m.id,name:m.model,gb:m.download_gb,installed:m.installed===true,
      memory:m.fit_gb??m.memory_gb,fit:m.on_this_pc,credit:m.credit,about:m.about,offered:m.offered!==false,
      remaining:m.remaining_download_gb,local:m.files_on_disk===true
    }))}))
  };
}
const inferencePaths=['/v1/chat/completions','/v1/messages','/v1/responses'];
async function handle(req,res,internal){
  // SDKs may append query parameters or supply a base URL already ending in /v1.
  const path=req.url.startsWith('/v1/')?apiPath(req.url.split('?')[0].replace(/\/+$/,'')):req.url;
  const post=req.method==='POST',get=req.method==='GET';
  if(get&&path==='/health')return answer(res,{status:'ok',model_status:native.hasLive()?'ready':native.state().instances[0]?.status||'unloaded'});
  const messages=path==='/v1/messages';
  const reject=(status,message,type)=>messages?answer(res,{type:'error',error:{type,message}},status):error(res,message,status);
  const authorized=internal?same(req.headers.authorization,'Bearer '+options.secret):publicKeys.allows(req.headers,path);
  if(!authorized)
    return reject(401,'无效的 API 密钥。','authentication_error');
  if(req.headers.origin)return reject(403,'该服务不接收跨站浏览器请求。','permission_error');
  if(get&&path==='/v1/models')return answer(res,{object:'list',data:nativeModelEntries(native.state().instances)});
  if(post&&inferencePaths.includes(path)){
    if(closing||changing||!native.hasLive())return reject(503,'模型尚未就绪。','api_error');
    let body;
    try{body=await read(req)}catch(e){
      if(e instanceof SyntaxError)return reject(400,'请提供有效的 JSON 请求。','invalid_request_error');
      throw e;
    }
    if(typeof body!=='object'||!body||Array.isArray(body))return reject(400,'请提供 JSON 请求。','invalid_request_error');
    if(changing||!native.hasLive())return reject(503,'模型正在切换。','api_error');
    return nativeGateway({req,res,path,body,control:native,serving});
  }
  if(!internal)return error(res,'未知接口。',404);
  if(get&&path==='/api/monitor'){
    if(!monitor)return error(res,'无法启动监控组件。',503);
    return answer(res,await monitor.dashboard(native,active,recent));
  }
  if(get&&(path==='/api/native'||path==='/api/native?refresh=1')){
    if(!changing)await native.refresh(path==='/api/native?refresh=1');
    return answer(res,snapshot());
  }
  if(get&&path==='/api/engines')return answer(res,await installedEngines(control));
  if(get&&path==='/api/updates'){
    const report=await control.updateCheck({wantEngine:true});
    refreshControlVersion();
    checkedUpdates=updateRows(report);
    return answer(res,checkedUpdates);
  }
  if(!post)return error(res,'未知接口。',404);
  const body=await read(req);
  if(path==='/api/service/keys'){
    publicKeys.replace(body.digests);
    return answer(res,{ok:true});
  }
  if(path==='/api/prompt-count'){
    const instance=native.resolveInstance(body.model);
    const stop=new AbortController();
    res.once('close',()=>stop.abort());
    const result=await fetch(`http://127.0.0.1:${instance.port}/tokenize`,{
      method:'POST',redirect:'error',headers:{'content-type':'application/json',authorization:'Bearer '+instance.key},
      body:JSON.stringify({...body,model:instance.apiModelId,stream:false}),signal:AbortSignal.any([stop.signal,AbortSignal.timeout(90000)])
    });
    if(!result.ok)throw Error('当前模型无法核算上下文用量，请检查附件和模型配置。');
    const {count,max_model_len}=await result.json();
    if(!Number.isSafeInteger(count)||count<=0)throw Error('引擎未返回有效的词元数。');
    return answer(res,{count,limit:max_model_len});
  }
  if(path==='/api/service'){
    await configure(body);return answer(res,serviceInfo());
  }
  if(path==='/api/cancel'){
    if(body.id===updating?.id)throw Error('请等待组件校验完成。');
    await drafts.cancel(body.id);return answer(res,{});
  }
  if(changing||jobs().some(j=>j.state==='running'))throw Error('请等待当前操作完成。');
  if(active.size)throw Error('有推理请求进行中，请稍后再试。');
  changing=true;
  try{
    if(path==='/api/engines/use'||path==='/api/engines/remove'){
      await changeEngine(control,path.split('/').at(-1),body,native.state().instances.length>0);
      await native.refresh(true);
      return answer(res,{ok:true});
    }
    if(path==='/api/directory'){
      native.setDownloadDirectory(body.path);return answer(res,{});
    }
    if(path==='/api/update'){
      if(native.state().instances.length)throw Error('请先卸载模型。');
      const job=updating={id:randomUUID(),kind:'update',state:'running',summary:'正在校验更新…',updates:checkedUpdates};
      checkedUpdates=[];
      void installUpdates(control,job,refreshControlVersion).finally(()=>{
        refreshControlVersion();
        return native.refresh(true);
      }).then(()=>{
        Object.assign(job,{state:'done',summary:'组件已检查并更新，重启 Prism 后使用新版控制组件。'});
      }).catch(e=>Object.assign(job,{state:'error',error:e.message}));
      return answer(res,{id:job.id});
    }
    if(path==='/api/native/operations'){
      const {kind,args}=body;
      if(kind==='remove'){
        const job=await removeModel(native,args);
        return answer(res,{id:job.id});
      }
      if(kind==='load'){
        const entry=native.state().installed?.models?.find(m=>m.model===args.model&&m.ready);
        if(!entry)throw Error('模型不可用。');
        const job=await drafts.load(entry,args.context,loadArguments(native,entry,args.tuning,validateNativeSettings));
        return answer(res,{id:job.id});
      }
      if(kind==='install'||kind==='installPlan')return answer(res,await installModel(native,args,kind==='installPlan'));
    }
    const m=/^\/api\/native\/instances\/([a-z0-9-]+)\/unload$/.exec(path);
    if(m){await native.unload(m[1]);return answer(res,{ok:true})}
    return error(res,'未知操作。',404);
  }finally{changing=false}
}
function server(internal){
  return http.createServer((req,res)=>handle(req,res,internal).catch(e=>{
    if(!res.headersSent)error(res,e.message||'请求失败');else res.destroy();
  }));
}
function listen(s,port,host){
  return new Promise((ok,fail)=>{
    const failed=e=>fail(e.code==='EADDRINUSE'?Error('端口 '+port+' 已被占用。'):e);
    s.once('error',failed);
    s.listen({port,host,exclusive:true},()=>{s.off('error',failed);ok()});
  });
}
const local=server(true);
const listeners=new Map();
let serviceError='';
function serviceInfo(){return {urls:[...listeners.keys()].map(v=>'http://'+v+'/v1'),error:serviceError,active:active.size}}
async function configure({port,lan}){
  if(!Number.isInteger(port)||port<1024||port>65535)throw Error('API 端口应在 1024 到 65535 之间。');
  const want=new Set(['127.0.0.1']);
  if(lan){
    for(const row of Object.values(networkInterfaces()).flat())if(row.family==='IPv4'&&!row.internal&&/^(10\.|192\.168\.|172\.(1[6-9]|2\d|3[01])\.)/.test(row.address))want.add(row.address);
    if(want.size===1)throw Error('找不到可用的局域网地址。');
  }
  const extra=new Map();
  try{for(const host of want){
    const key=host+':'+port;
    if(!listeners.has(key)){const s=server(false);await listen(s,port,host);extra.set(key,s)}
  }}catch(e){for(const s of extra.values())s.close();throw e}
  for(const [key,s] of listeners)if(![...want].some(h=>h+':'+port===key)){s.close();listeners.delete(key)}
  for(const [key,s] of extra)listeners.set(key,s);
  serviceError='';
}
async function shutdown(){
  if(closing)return;closing=true;
  setTimeout(()=>process.exit(1),45000).unref();
  for(const s of [local,...listeners.values()]){s.close();s.closeAllConnections()}
  monitor?.close();
  await drafts.close();
  await native.close();
  process.exit(0);
}
io.on('close',shutdown);
process.on('SIGTERM',shutdown);
await listen(local,0,'127.0.0.1');
try{await configure(options)}catch(e){serviceError=e.message}
console.log('PRISM_READY '+local.address().port);
void control.cleanup().catch(()=>{}).finally(()=>native.refresh(false));
