// Strata Control's context menus vary by family. Use a build-specific list when available.
// Changing an existing launch recipe must not trigger Setup or a new download.
const menus={
  glimmer:[4,8,16,32,64,128,256,512,1024],
  nemochonk:[4,8,16,32,64,128,256,512,1024],
  deepseek41:[32,64,128,256], // also supported on low-memory builds
  'qwen4-35b-a3b':[8,32,64,128,256,512],
  'ling-3.2-air':[8,32,64,128,256],
  'inkling-2-mini':[8,32,64,128,256],
  'hy4-flash':[8,16,32,64,128]
};
const valid=n=>Number.isSafeInteger(n)&&n>0;
export function modelDefaults(catalog,entry){
  if(entry.custom||!entry.ready)return;
  for(const family of catalog?.families||[]){
    const size=family.sizes.find(v=>v.id===entry.model);
    if(size)return size.prismDefaults;
  }
}

export function contextOptions(catalog,entry){
  const id=entry.custom?entry.base_model:entry.model;
  const family=catalog?.families?.find(f=>entry.custom?f.family===entry.base_family:f.sizes.some(v=>v.id===id));
  const version=family?.sizes.find(v=>v.id===id||v.model===id);
  const sizes=version?.contexts||family?.contexts||modelDefaults(catalog,entry)?.contexts;
  const menu=menus[family?.family];
  // Flash-Next's experimental >256K presets require new RoPE settings from Setup.
  const fallback=(catalog?.contexts||[]).filter(n=>n<=262144);
  const values=sizes?.length?sizes:menu?menu.map(k=>k*1024):fallback.length?fallback:[8192,32768,65536,131072,262144];
  const choices=new Set(values.filter(valid));
  if(family?.family==='qwen4-35b-a3b'&&!sizes?.length&&/^UD-/i.test(version?.model||''))choices.add(1048576);
  if(valid(entry.context))choices.add(entry.context);
  return [...choices].sort((a,b)=>a-b);
}

export function loadContext(catalog,entry){
  const suggested=modelDefaults(catalog,entry)?.context;
  return !entry.contextChosen&&valid(suggested)&&contextOptions(catalog,entry).includes(suggested)?suggested:entry.context;
}

const flags=new Set(['--ctx','--max-context','--max-ctx']);
export function withContext(args,tokens){
  if(!valid(tokens)||!Array.isArray(args))throw Error('无效的上下文长度。');
  const index=args.findIndex(v=>flags.has(v));
  if(index<0||!/^\d+$/.test(args[index+1])||args.some((v,i)=>i!==index&&flags.has(v)))
    throw Error('模型配置中没有唯一的上下文参数，已保留原设置。');
  return args.with(index+1,String(tokens));
}

export async function loadModel(native,id,context,options={}){
  const state=native.state();
  const entry=state.installed?.models?.find(m=>m.model===id&&m.ready);
  if(!entry)throw Error('模型不可用。');
  const suggested=loadContext(state.catalog,entry);
  context??=suggested;
  if(context==null||context===entry.context)return native.operation('load',{model:id,...options});
  if(!contextOptions(state.catalog,entry).includes(context))throw Error('该版本不支持此上下文长度，请刷新模型后重试。');
  // Control loads from its saved arguments. A "context" property alone only informs Setup.
  const {args}=native.settings(id).values;
  const next=withContext(args,context);
  // Keep a recommendation on the launch copy so a later Control can change
  // it again. Only a person's explicit selection should set ui_context_chosen.
  if(context===suggested)return native.operation('load',{model:id,context,...options,values:{...options.values,args:next}});
  native.save(id,{values:{args:next}});
  try{
    await native.refresh(true);
    const current=native.state().installed?.models?.find(m=>m.model===id&&m.ready);
    if(current?.context!==context)throw Error('引擎未确认新的上下文长度，请重新检查模型设置。');
    return await native.operation('load',{model:id,context,contextChosen:true,...options});
  }catch(error){
    // Do not undo a concurrent edit to the recipe.
    if(JSON.stringify(native.settings(id).values.args)===JSON.stringify(next)){
      native.save(id,{values:{args}});
      await native.refresh(true);
    }
    throw error;
  }
}
