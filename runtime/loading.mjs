// Only send model-specific controls to the WebView. Engine arguments, paths,
// secrets and environment variables always stay inside Control.
import {modelDefaults} from './context.mjs'

const common=['parallel','idle_unload_s','engine_silence_s','reasoning_budget_tokens','fit_max_tokens',
  'vram_reserve_mib','api_monitor','anthropic_thinking']
const sampling=['temperature','top_p','top_k','min_p','repetition_penalty','seed']
const efforts={glimmer:'glimmer_effort',deepseek41:'dsv41_effort',nemochonk:'nemo_effort','qwen4-35b-a3b':'effort','ling-3.2-air':'thinking'}
export const familyOf=(state,m)=>m.base_family||state.catalog?.families?.find(f=>f.sizes.some(v=>v.id===m.model))?.family||m.family

// A quantization label is not unique, even within a displayed family. Recheck
// the exact installation after the dialog, then let Control handle shared files.
export async function removeModel(native,args){
  const {model,family,version,expected,confirmed}=args
  if(confirmed!==true||!model||!family||!version||!Array.isArray(expected))throw Error('请先确认要移除的模型版本。')
  await native.refresh(true)
  const state=native.state()
  const source=state.catalog?.families?.find(f=>f.family===family)
  const variant=source?.sizes.find(v=>v.id===model&&v.model===version)
  const entry=state.installed?.models?.find(m=>m.model===model)
  if(state.error||!variant||!entry||entry.custom||!(entry.ready||variant.installed))
    throw Error('模型目录已变更，请刷新后再试。')
  if((entry.sharedBytes??0)!==(args.sharedBytes??0)||(entry.removableGb??null)!==(args.removableGb??null))
    throw Error('模型文件已变更，请重新确认。')
  const ids=state.instances.map(i=>i.id)
  if(ids.length!==expected.length||ids.some(id=>!expected.includes(id)))
    throw Error('运行中的模型已变更，请重新确认。')
  return native.operation('remove',{model})
}

function savedFields(native,m){
  const state=native.state(), family=familyOf(state,m)
  const saved=native.settings(m.model).values
  const q4=family==='qwen4-35b-a3b'
  const fast=['qwen','swift','coder','unsloth','gyro','nvfp4'].includes(family)
  const draft=q4?'q4_mtp':Object.hasOwn(efforts,family)?'ling_mtp':fast?'drafting':null
  const vision=m.images==='yes'||m.visionPrepared||m.picturesMissing||m.visionChosen
  const keys=[...common]
  if(draft)keys.push(draft)
  if(q4&&m.q4Loop!=null)keys.push('q4_loop')
  if(family==='ling-3.2-air')keys.push('ling_skip')
  if(fast)keys.push('prompt_cache_spread','vram_elastic')
  if(Object.hasOwn(efforts,family))keys.push(efforts[family])
  if(vision)keys.push('vision_tokens','vision_min_tokens')
  if(state.hardware?.gpus?.filter(g=>g.usable!==false).length>1)keys.push('gpu_order','split_skip_if_fits')
  const result={resourceProfile:m.resourceProfile==='work'?'work':'performance'}
  if(vision)result.vision=m.visionEnabled!==false
  for(const key of keys)result[key]=saved[key]??null
  if(draft)result[draft]??=(draft==='drafting'?m.drafting:m.lingMtp)??'auto'
  for(const key of sampling)result[key]=saved.sampling?.[key]??null
  return result
}

// Both the form and the launch read this exact build's live catalog row.
// Never let a new Control introduce arbitrary flags into a load request.
function recommended(native,m,fields){
  const values=modelDefaults(native.state().catalog,m)?.values||{}
  return Object.fromEntries(Object.entries(values).filter(([k,v])=>
    Object.hasOwn(fields,k)&&['string','number','boolean'].includes(typeof v)))
}

export function loadFields(native,m){
  const fields=savedFields(native,m)
  return {...fields,...recommended(native,m,fields)}
}

export function draftInfo(catalog,m){
  const info=modelDefaults(catalog,m)?.draft
  if(!info||!['DMTP-5','DFlash-2','DSpark-3'].includes(info.name))return
  const size=Number.isSafeInteger(info.bytes)&&info.bytes>0?{bytes:info.bytes}:{}
  return {name:info.name,enabled:info.enabled===true,ready:info.ready===true,...size}
}

export function loadArguments(native,m,changes,validate){
  const fields=savedFields(native,m), args={}, values={}
  const defaults=recommended(native,m,fields)
  const patch=Object.fromEntries(Object.entries(defaults).filter(([k,v])=>fields[k]!==v))
  Object.assign(patch,changes)
  const draft=draftInfo(native.state().catalog,m)
  if(draft){
    const choice=patch.ling_mtp??fields.ling_mtp
    const enabled=choice==='on'||choice==='auto'&&draft.enabled
    // 'on' tells the host to pick up the companion beside the model,
    // including one fetched just before this launch.
    patch.ling_mtp=enabled?'on':'off'
    if(enabled&&!draft.ready)args.missingDraft={name:draft.name,auto:choice==='auto'}
  }
  for(const [key,value] of Object.entries(patch)){
    if(!Object.hasOwn(fields,key))throw Error('此模型不支持该加载选项。')
    if(key==='vision'){
      if(typeof value!=='boolean')throw Error('无效的图片识别选项。')
      args.vision=value?'yes':'no'
    }else if(key==='resourceProfile'){
      if(!['performance','work'].includes(value))throw Error('请选择电脑资源分配方式。')
      args.resourceProfile=value
    }else if(sampling.includes(key)){
      values.sampling??={...native.settings(m.model).values.sampling}
      if(value==null)delete values.sampling[key]
      else values.sampling[key]=value
    }else values[key]=value
  }
  if(Object.hasOwn(values,'q4_mtp')&&values.q4_mtp==='dflash2'||values.drafting==='dflash2')args.downloadDrafter=true
  const effective={...fields,...patch}
  if(effective.vision_tokens!=null&&effective.vision_min_tokens>effective.vision_tokens)
    throw Error('图片最小词元数不应超过最大值。')
  if(Object.keys(values).length)args.values=validate(values)
  return args
}

// These editor keys are translated by the host's Save command, but Load
// creates a private profile without going through Save.
export function profileSettings(config){
  // Some older recipes only recorded the sidecar key, or explicitly disabled
  // DSpark in the engine arguments. Repair only the private launch copy.
  if(config.mtp===true&&Array.isArray(config.args)){
    const args=config.args
    if(config.arch==='muse-glimmer'&&config.glimmer_draft&&!args.includes('--draft'))
      args.push('--draft',config.glimmer_draft)
    if(config.arch==='deepseek41'&&config.dsv41_dspark){
      const index=args.indexOf('--dspark')
      if(index>=0&&args[index+1]==='off')args[index+1]='auto'
      if(!args.includes('--dspark-gguf'))args.push('--dspark-gguf',config.dsv41_dspark)
    }
  }
  for(const key of ['nemo_effort','glimmer_effort','dsv41_effort']){
    if(!Object.hasOwn(config,key))continue
    const effort=config[key]
    delete config[key]
    if(effort==null)delete config.reasoning_effort
    else config.reasoning_effort=effort==='off'?'none':effort
  }
  return config
}
