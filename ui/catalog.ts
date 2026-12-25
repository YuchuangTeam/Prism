import {tr} from "./i18n"
import {english} from "./units"
import {modelName,type Family,type Variant,type Model,type Status} from "./bridge"

const nameOrder=(lang:string)=>new Intl.Collator(lang,{numeric:true,sensitivity:"base"})
const zhNames=nameOrder("zh-CN"),enNames=nameOrder("en")
export function compareModelNames(a:string,b:string){
  return (english()?enNames:zhNames).compare(a,b)
}

export function defaultModel(status:Status|undefined,models:Model[],lastModel:string){
  const loaded=status?.instances.find(i=>i.status==="ready")
  if(loaded)return loaded.model
  if(lastModel&&models.some(m=>m.id===lastModel&&m.ready))return lastModel
  // A remote endpoint has no disk size. Never select one just because it reports zero.
  let smallest:Model|undefined
  for(const m of status?.models||[]){
    if(m.ready&&(!smallest||(m.gb||Infinity)<(smallest.gb||Infinity)))smallest=m
  }
  return smallest?.id||""
}

// Control names some variant lines as separate install families. Keep the original
// family/variant pair for every download, even when two rows share a quant name.
const flashSources:Record<string,string>={qwen:"GSQ-RCO",swift:"Swift 1.5",coder:"Coder",unsloth:"Unsloth",gyro:"Gyro",nvfp4:"NVFP4"}
function sourceFor(f:Family,v:Variant){
  if(flashSources[f.id])return flashSources[f.id]
  if(f.id==="ornith")return "Ornith"
  if(/CHiPS/i.test(v.name))return "Kujirachan · CHiPS"
  if(/^UkisAI-/i.test(v.name))return "UkisAI"
  if(/^AD-Uncensored/i.test(v.name))return "AD-Uncensored"
  if(/abliterated/i.test(v.name))return "Abiray · GSQ-RCO"
  if(/GSQ[- ]?RCO/i.test(v.name))return "GSQ-RCO"
  if(/^UD-|Unsloth/i.test(v.name+" "+(v.credit||""))||f.id==="qwen36")return "Unsloth"
  if(v.name.includes("NVFP4"))return "NVFP4"
  if(v.credit)return v.credit.split(/,| by /)[0]
  if(/^SQ-|^(Compact|Balanced|Ultra)$/.test(v.name))return "Strata"
  if(/gguf/i.test(v.about||""))return "GGUF"
  return tr("标准版本")
}
export function hint(v:Variant){
  if(v.offered===false)return tr("当前平台暂不支持")
  const q=v.name.toUpperCase()
  const match=q.match(/(?:^|[-_])I?Q(\d)(?:_|$)/)
  const bits=Number(match?.[1])
  if(/BF16/.test(q))return tr("原始精度")
  if(bits>=5||q.includes("ULTRA"))return tr("高精度")
  if(bits===4||q.startsWith("NVFP4"))return tr("质量优先")
  if(bits===3||q==="BALANCED"||q==="GYRO-M")return tr("速度与质量均衡")
  if(bits<=2||/COMPACT|GYRO-S|PRUNE/.test(q))return tr("轻量 · 节省内存")
  if(q.startsWith("SQ-"))return tr("原生量化")
  return tr("标准量化")
}
type Source={name:string,variants:(Variant&{family:string})[]}
type Group={id:string,name:string,sources:Source[],count:number}
export function catalogGroups(catalog:Family[],query:string){
  const groups=new Map<string,Group>()
  // Use Control's title verbatim, including when a source is grouped under its base model.
  const titles=new Map(catalog.map(f=>[f.id,f.name]))
  const terms=query.toLowerCase().trim().split(/\s+/)
  for(const f of catalog){
    const parent=flashSources[f.id]?"qwen":f.id==="ornith"?"qwen36":f.id
    const name=titles.get(parent)||f.name
    for(const v of f.variants){
      const source=sourceFor(f,v)
      const search=[name,f.name,source,v.id,v.name,v.credit,hint(v)].join(" ").toLowerCase()
      if(!terms.every(term=>search.includes(term)))continue
      const group:Group=groups.get(name)||{id:name,name,sources:[],count:0}
      let set=group.sources.find(s=>s.name===source)
      if(!set){set={name:source,variants:[]};group.sources.push(set)}
      set.variants.push({...v,family:f.id})
      group.count++
      groups.set(name,group)
    }
  }
  return Array.from(groups.values())
}

// Join by Control's exact installation ID. Quant names can repeat across sources.
export function describeInstalled(status:Status):Model[]{
  const variants=new Map<string,{key:string,version:string}>()
  for(const group of catalogGroups(status.catalog,"")){
    for(const source of group.sources)for(const v of source.variants){
      if(!v.id)continue
      const parts=source.name.split(" · ").filter(s=>!v.name.toLowerCase().includes(s.toLowerCase()))
      const version=[...parts,v.name].join(" · ")
      variants.set(v.id,{key:group.name,version})
    }
  }
  const models=status.models.map(m=>{
    const variant=!m.custom&&!m.alias&&variants.get(m.id)
    const family=variant?variant.key:m.custom?"custom:"+m.id:modelName(m)
    return {...m,family,displayName:variant?variant.key:modelName(m),version:variant?variant.version:m.id}
  })
  return models.map(m=>{
    const siblings=models.filter(other=>other.family===m.family)
    const name=m.displayName
    const version=siblings.some(s=>s.id!==m.id&&s.version===m.version)?m.version+" · "+m.id:m.version
    return {...m,version,displayName:name,label:siblings.length>1||version.startsWith("Ornith")?name+" · "+version:name}
  })
}
