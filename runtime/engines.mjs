import {readFileSync} from 'node:fs';
import {join,relative} from 'node:path';

// Control and family packages may report a version string, while the
// general engine normally returns an object containing the version.
function versionOf(value){
  const version=typeof value==='string'?value:value?.version;
  return typeof version==='string'?version.trim():'';
}

export function engineVersion(state){
  return versionOf(state.engine)||versionOf(state.engineInfo)||versionOf(state.installed?.engine);
}

export function updateRows(report){
  // The feed's display title, progress component and installed family are distinct.
  const row=(id,item,family)=>({
    id,family,title:item?.title,folder:item?.installed?.folder,state:item?.status,
    installed:versionOf(item?.installed),offered:versionOf(item?.offered),size:item?.download_bytes||0
  });
  return [row('control',report.control),row('engine',report.engine,'qwen'),
    ...(report.shape_engines||[]).map(item=>row(item.component||item.shape,item,'shape:'+item.shape))];
}

export async function installUpdates(control,job,onControlHandoff){
  const rows=job.updates;
  let active;
  function onEvent({component,phase,message,percent,done,total}){
    if(typeof message==='string')job.summary=message;
    if(!phase||phase==='warn')return;
    // Control shares the general engine's unpack/verify step with specialized packages.
    const row=component==='engine'&&phase==='verify'&&active?.family?.startsWith('shape:')
      ?active:rows.find(r=>r.id===component);
    if(active&&active!==row&&active.phase!=='done'){
      // Only a successful Control handoff starts a second feed read in the same job.
      if(active.id==='control'&&phase==='feed'){
        onControlHandoff?.();
        active.phase='done';
      }else active.phase='processed';
      delete active.percent;
    }
    active=row;
    if(!row)return;
    row.phase=phase;
    const pct=percent??(total>0?done*100/total:undefined);
    row.percent=phase==='download'&&Number.isFinite(pct)?Math.min(100,Math.max(0,Math.floor(pct))):undefined;
  }
  let result,error;
  try{
    result=await control.update({engine:true,control:true,wantEngine:true,onEvent});
  }catch(e){
    // A failed batch can still contain successful component results.
    result=e.output;error=e;
  }
  for(const row of rows){
    const item=result?.results?.find(r=>r.component===row.id);
    const after=versionOf(item?.installed_after);
    const before=versionOf(item?.installed_before);
    // When Control hands off to its new version, the child reports it as current.
    const handedOff=item?.status==='current'&&before&&before!==row.installed;
    if(item?.status==='failed')row.state='failed';
    else if(after||item?.changed||item?.status==='updated'||item?.status==='installed'||handedOff){
      row.state='updated';
      row.offered=after||(handedOff?before:row.offered);
      row.folder=item.installed_after?.folder||item.folder;
    }else if(item?.status)row.state=item.status;
    else if(row.phase==='done')row.state='updated';
    else if(row===active&&error)row.state='failed';
    else if(row.phase||row.state==='available'||row.state==='install')row.state='skipped';
    delete row.phase;
    delete row.percent;
  }
  if(error)throw error;
  if(result.results?.some(i=>i.status==='failed'))throw Error('部分组件更新失败，请重新检查。');
}

// An updated Control may ship VERSION without BUNDLE.json. Only use the
// updater's pointer when it describes the selected directory.
export function controlVersion(selected,updated){
  const version=value=>typeof value==='string'&&/^\d+(?:\.\d+)+(?:[-+][\w.+-]+)?$/.test(value.trim())?value.trim():'';
  let file='';
  try{file=readFileSync(join(selected.dir,'VERSION'),'utf8')}catch{/* optional for bundled Control */}
  return version(file)||version(selected.bundle?.version)||
    (updated&&relative(selected.dir,updated.dir)===''?version(updated.version):'');
}

// Only expose package identities and presentation data. Paths stay inside Control.
export async function installedEngines(control){
  const listing=await control.engines();
  return {
    serving:listing.serving===true,
    total:listing.total_bytes||0,
    families:listing.families.map(({family,shape,title,engines})=>({
      id:family,title:family==='qwen'?'Qwen 及其他模型':title||shape||family,
      versions:engines.map(e=>({
        folder:e.folder,version:versionOf(e),backend:e.backend,variant:e.variant,bytes:e.bytes,
        active:e.active===true,running:e.running===true,newest:e.newest===true,pinned:e.pinned===true,
        issue:e.fits===false?e.why_code||'unsupported':'',
        canUse:e.can_use===true&&!e.active&&e.fits===true,
        canRemove:e.can_delete===true&&!e.running&&!e.active
      }))
    }))
  };
}

export async function changeEngine(control,action,selection,loaded){
  const {family,folder,version}=selection;
  const library=await installedEngines(control);
  const entry=library.families.find(f=>f.id===family)?.versions.find(v=>v.folder===folder&&v.version===version);
  if(!entry||!folder)throw Error('引擎列表已变化，请刷新后重试。');
  if(action==='use'){
    if(loaded||library.serving)throw Error('请先卸载正在运行的模型。');
    if(!entry.canUse)throw Error('此版本无法设为默认引擎。');
    await control.useEngine({family,folder});
  }else if(action==='remove'){
    if(!entry.canRemove)throw Error('不能移除默认或正在使用的引擎。');
    await control.removeEngine({family,folder});
  }else throw Error('未知的引擎操作。');
}
