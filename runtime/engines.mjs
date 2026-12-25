// Only expose package identities and presentation data. Paths stay inside Control.
export async function installedEngines(control){
  const listing=await control.engines();
  return {
    serving:listing.serving===true,
    total:listing.total_bytes||0,
    families:listing.families.map(({family,shape,title,engines})=>({
      id:family,title:family==='qwen'?'Qwen 及其他模型':title||shape||family,
      versions:engines.map(e=>({
        folder:e.folder,version:e.version,backend:e.backend,variant:e.variant,bytes:e.bytes,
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
