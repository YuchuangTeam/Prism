import {tr} from "./i18n"
import type {Sample} from "./Monitor"
import {useEffect,useState} from "react"
import {Cpu,Download,FolderOpen,LoaderCircle,RefreshCw,Server,SlidersHorizontal} from "lucide-react"
import {Choice} from "./Choice"
import {ModelIcon} from "./ModelIcon"
import {compareModelNames} from "./catalog"
import {diskSize} from "./download"
import {Switch,type Panel} from "./Preferences"
import {rpc,contextSize,efforts,supportedTuning,type Model,type Tuning,type Status} from "./bridge"

type Props={
  contexts:Record<string,number>,setContext:(id:string,size:number)=>void,
  visible:boolean,applied:Record<string,Tuning>,tuning:Record<string,Tuning>,adjust:(id:string,options:Tuning)=>void,
  status?:Status,model:string,choose:(id:string)=>void,manage:(mode:string,id:string)=>void,pending:string,
  refresh:()=>void,refreshing:boolean,open:(p:Panel)=>void,busy:boolean,problem:string
}
function Hardware({hw,memory,visible}:{hw:Status["hardware"],memory?:number,visible:boolean}){
  const [sample,read]=useState<Sample>()
  useEffect(()=>{
    if(!visible)return
    let active=true,timer=0
    async function poll(){
      try{const data=await rpc<Sample>("monitor");if(active)read(data)}catch{}
      if(active)timer=window.setTimeout(poll,3000)
    }
    poll()
    return()=>{active=false;clearTimeout(timer)}
  },[visible])
  if(hw&&sample){
    const {ramUsedGb:used,ramTotalGb:total}=sample.system
    hw={...hw,free:total!=null&&used!=null?Math.max(0,total-used):hw.free,gpus:hw.gpus.map((g,i)=>{
      const card=sample.gpus.find(v=>v.index===(g.index??i))
      return card?.memoryUsedGb!=null?{...g,free:Math.max(0,g.total-card.memoryUsedGb)}:g
    })}
  }
  const bar=(label:string,free?:number,total?:number)=><div key={label} className="resource-bar">
    <div className="model-inline"><span>{label}</span><strong>{free!=null?free.toFixed(1):"—"} / {total!=null?+total.toFixed(1):"—"} GB</strong></div>
    <div><i style={{width:(total&&free!=null?Math.min(100,Math.max(0,free/total*100)):0)+"%"}}/></div>
  </div>
  const available=(hw?.free||0)+(hw?.gpus.reduce((n,g)=>n+(g.free||0),0)||0)
  return <section className="pref-card hardware">
    <h2><Cpu/>{tr("这台电脑")}</h2>
    {hw?<><small>{tr("当前可用 / 总容量")}</small>
      {hw.gpus.map((g,i)=><div key={i}><div className="gpu-title">{g.name}</div>{bar(tr("显存"),g.free,g.total)}</div>)}
      {bar(tr("系统内存"),hw.free,hw.ram)}
    </>:<small>{tr("暂时无法读取硬件信息")}</small>}
    {memory!=null&&<p>{tr("预计需要")} {memory.toFixed(1)} {tr("GB 内存与显存，实际占用随上下文和加载设置变化。")}
      {available>0&&memory>available&&<span className="red">{tr("当前可用容量可能不足。")}</span>}</p>}
  </section>
}
export function ModelsPanel({visible,applied,status,model,choose,manage,pending,refresh,refreshing,open,busy,problem,contexts,setContext,tuning,adjust}:Props){
  const numbers:Record<string,[string,number,number,number?]>={
    parallel:[tr("并发请求数"),1,8],idle_unload_s:[tr("空闲卸载（秒）"),0,86400],engine_silence_s:[tr("引擎无响应超时（秒）"),10,3600],
    reasoning_budget_tokens:[tr("思考词元预算"),0,1048576],vram_reserve_mib:[tr("预留显存（MiB）"),0,131072],
    vision_tokens:[tr("图片最大词元数"),1,16384],vision_min_tokens:[tr("图片最小词元数"),0,16384],
    temperature:[tr("温度"),0,10,.01],top_p:["Top P",.001,1,.001],top_k:["Top K",1,64],min_p:["Min P",0,1,.001],
    repetition_penalty:[tr("重复惩罚"),.001,10,.001],seed:[tr("随机种子"),1,2147483647]
  }
  const flags:Record<string,string>={fit_max_tokens:tr("按剩余空间限制输出"),api_monitor:tr("记录 API 请求统计"),prompt_cache_spread:tr("分散提示缓存检查点"),vram_elastic:tr("弹性显存缓存"),split_skip_if_fits:tr("显存足够时仅用单卡")}
  const groups=[
    [tr("推理与服务"),"effort","nemo_effort","glimmer_effort","dsv41_effort","thinking","reasoning_budget_tokens","parallel","idle_unload_s","engine_silence_s","fit_max_tokens","anthropic_thinking","api_monitor"],
    [tr("显存与缓存"),"vram_reserve_mib","gpu_order","vram_elastic","prompt_cache_spread","split_skip_if_fits"],
    [tr("采样"),"temperature","top_p","top_k","min_p","repetition_penalty","seed"],
    [tr("图片识别"),"vision_min_tokens","vision_tokens"]
  ]
  const enums:Record<string,[string,Record<string,string>]>={
    anthropic_thinking:[tr("Anthropic 思考模式"),{model:tr("跟随模型"),on_request:tr("按请求启用")}],
    gpu_order:[tr("显卡顺序"),{auto:tr("自动"),as_given:tr("按指定顺序")}]
  }
  const [expert,show]=useState(()=>localStorage.getItem("prism.expert")==="1")
  const models=status?.models||[]
  const list=new Map<string,Model[]>()
  for(const m of models){
    const key=m.family||m.id
    if(!list.has(key))list.set(key,[])
    list.get(key)!.push(m)
  }
  const current=models.find(m=>m.id===model)||models.find(m=>status?.instances.some(i=>i.model===m.id&&i.status==="ready"))||models.find(m=>m.ready)||models[0]
  function form(m:Model){
    const variants=list.get(m.family||m.id)!
    const instance=status?.instances.find(i=>i.model===m.id)
    const live=variants.find(v=>status?.instances.some(i=>i.model===v.id&&i.status==="ready"))
    const running=live===m
    const loading=pending===m.id||instance?.status==="loading"
    const context=contexts[m.id]||m.context
    const saved=m.tuning||{}
    const changes=supportedTuning(m,tuning[m.id])
    const fields={...saved,...changes}
    const loaded={...saved,...applied[m.id]}
    const dirty=running&&(context!==(instance?.context||m.context)||Object.keys(fields).some(k=>loaded[k]!==fields[k]))
    const set=(k:string,value:Tuning[string])=>{
      const next={...changes,[k]:value}
      if(value===saved[k])delete next[k]
      adjust(m.id,next)
    }
    const version=Object.fromEntries(variants.map(v=>[v.id,(v.version||v.id)+(v===live&&!running?" "+tr("· 已加载"):"")+(!v.ready?" "+tr("· 文件不完整"):"")]))
    const sizes=[...new Set([...(m.contexts||[]),m.context])].filter(n=>n>0).sort((a,b)=>a-b)
    const variant=status?.catalog.flatMap(f=>f.variants).find(v=>v.id===m.id)
    const primary=Array.from(list.values(),items=>items.find(v=>v===m)||items.find(v=>v.ready)||items[0])
    const options=Object.fromEntries(primary.map(v=>[v.id,v.displayName||v.name]))
    const draft=["q4_mtp","ling_mtp","drafting"].find(k=>k in fields)
    const plan=m.draft
    const auto=!plan?tr("自动（推荐）"):plan.enabled?tr("自动（{0}）",plan.name):tr("自动（关闭）")
    const missing=plan&&!plan.ready&&draft&&(fields[draft]==="on"||fields[draft]==="auto"&&plan.enabled)
    function select(k:string,label:string,opts:Record<string,string>){
      return <div key={k}>{label}<Choice title={label} options={opts} disabled={busy} value={String(fields[k]??"")} set={v=>set(k,v===""?null:v)}/></div>
    }
    function setting(k:string){
      if(k in numbers){
        const [label,min,max,step]=numbers[k]
        return <label key={k}>{label}<input type="number" placeholder={tr("引擎默认")} disabled={busy} min={min} max={max} step={step?"any":1}
          value={String(fields[k]??"")} onChange={e=>set(k,e.target.value===""?null:e.target.valueAsNumber)}/></label>
      }
      if(k in enums)return select(k,enums[k][0],{"":tr("引擎默认"),...enums[k][1]})
      if(k in flags)return <div key={k}>{flags[k]}<Choice title={flags[k]} options={{"":tr("引擎默认"),true:tr("开启"),false:tr("关闭")}} disabled={busy}
        value={String(fields[k]??"")} set={v=>set(k,v===""?null:v==="true")}/></div>
      return select(k,tr("默认思考强度"),{"":tr("模型默认"),...Object.fromEntries((m.efforts||[]).map(v=>[k==="dsv41_effort"&&v==="off"?"none":v,efforts[v]]))})
    }
    const invalid=Object.entries(changes).some(([k,v])=>k in numbers&&typeof v==="number"&&(v<numbers[k][1]||v>numbers[k][2]||(!numbers[k][3]&&!Number.isInteger(v))))
    return <div className="loader-grid">
      <form className="model-row model-form pref-card" key={m.id} onSubmit={e=>{e.preventDefault();if(!invalid&&!busy&&m.ready&&(!running||dirty))manage("load",m.id)}}>
        <div className="model-name">
          <div className="model-inline"><span>{tr("模型")}</span>{running?<span className="model-badge green"><span className="dot"/>{tr("已加载")}</span>:live?<small>{tr("运行中")} {live.version}</small>:null}</div>
          <Choice title={tr("本地模型")} value={m.id} options={options} compareLabels={compareModelNames} set={choose} disabled={busy}
            render={id=><span className="model-label"><ModelIcon id={id} name={options[id]}/>{options[id]}</span>}/>
        </div>
        <div className="model-version">
          <div className="model-inline"><span>{tr("量化版本")}{variants.length>1?" · "+variants.length:""}</span><small>{m.ready?tr("已下载"):tr("文件不完整")}{m.gb?" · "+m.gb.toFixed(1)+" GB":""}</small></div>
          <Choice title={tr("量化版本")} options={version} value={m.id} set={choose} disabled={busy||variants.length===1}/>
        </div>
        <div className="form-pair">
          <div className="load-context">{tr("对话上下文")}
            <Choice title={tr("对话上下文")} options={sizes.length?Object.fromEntries(sizes.map(n=>[n,contextSize(n)])):{"":tr("默认")}}
              value={String(context||"")} set={v=>setContext(m.id,Number(v))} disabled={busy||!m.ready||sizes.length<2}/>
          </div>
          {draft&&select(draft,tr("预测草稿"),{auto,...draft==="drafting"?{mtp:"MTP"}:{on:tr("开启")},...draft!=="ling_mtp"?{dflash2:"DFlash2"}:{},off:tr("关闭")})}
        </div>
        {missing&&<small>{plan.bytes&&plan.bytes>0?
          tr("加载模型时将自动下载 {0} 草稿文件（约 {1}）。",plan.name,diskSize(plan.bytes/1e9)):
          tr("加载模型时将自动下载 {0} 草稿文件。",plan.name)}</small>}
        {fields.resourceProfile&&<div>{tr("电脑资源")}<div className="segments resources">{[["work",tr("为我的工作留出空间")],["performance",tr("全部性能")]].map(([id,title])=>
          <button key={id} type="button" aria-pressed={fields.resourceProfile===id} disabled={busy} className={fields.resourceProfile===id?"on":""} onClick={()=>set("resourceProfile",id)}>{title}</button>)}</div></div>}
        {("q4_loop" in fields||"ling_skip" in fields)&&<div className="form-pair">
          {"q4_loop" in fields&&select("q4_loop",tr("LOOP（2 步）"),{off:tr("关闭"),on:tr("开启")})}
          {"ling_skip" in fields&&select("ling_skip",tr("跳过部分专家"),{off:tr("关闭"),medium:tr("适中")})}
        </div>}
        {fields.q4_loop==="on"&&<small>{tr("每个词元计算两次，速度会下降。需要已安装的 LOOP 适配器。")}</small>}
        {(changes.q4_mtp==="dflash2"||changes.drafting==="dflash2")&&<small>{tr("首次加载可能需要下载额外的草稿模型。")}</small>}
        {"vision" in fields&&<div className="model-inline loader-vision">{tr("图片识别")}<Switch label={tr("图片识别")} on={!!fields.vision} set={on=>{if(!busy)set("vision",on)}}/></div>}
        {expert&&groups.map(([title,...keys])=>{
          const supported=keys.filter(k=>k in fields)
          if(!supported.length||title===tr("图片识别")&&!fields.vision)return null
          return <section className="expert-settings" key={title}><h3>{title}</h3><div className="form-pair">{supported.map(setting)}</div></section>
        })}
        {instance?.error&&<small className="red">{instance.error}</small>}
        {invalid&&<small className="red">{tr("专家参数超出范围，请检查数值或重置设置。")}</small>}
        {dirty&&<small>{tr("当前为")} {contextSize(instance?.context||m.context)}{tr("，下次加载时应用更改。")}</small>}
        <footer className="loader-actions">
          <button type="button" disabled={busy} onClick={()=>{adjust(m.id,{});setContext(m.id,m.context)}}>{tr("重置设置")}</button>
          <div className="grow"/>
          {running&&instance&&<button type="button" className="plain" disabled={busy} onClick={()=>manage("unload",instance.id)}>{tr("卸载")}</button>}
          {running&&!dirty&&model!==m.id&&<button type="button" className="plain" disabled={busy} onClick={()=>choose(m.id)}>{tr("用于对话")}</button>}
          {(!running||dirty)&&<button className="small" type="submit" disabled={busy||!m.ready||invalid}>{loading?<><LoaderCircle className="spin"/>{tr("加载中")}</>:dirty?tr("重新加载"):tr("加载模型")}</button>}
        </footer>
      </form>
      <aside>
        <Hardware visible={visible} hw={status?.hardware} memory={variant?.memory}/>
        <div className="model-services">
          <button onClick={()=>open("catalog")}><FolderOpen/><span>{tr("模型文件")}<small>{status?.folder||tr("正在读取…")}</small></span></button>
          <button onClick={()=>open("service")}><Server/><span>{tr("本地 API")}<small>{status?.service.urls[0]||tr("尚未启动")}</small></span></button>
        </div>
      </aside>
    </div>
  }
  return <div className="model-page">
    <div className="group-head">
      <h2>{tr("加载配置")}</h2>
      <div className="modelhead">
        <button className="glyph" title={tr("刷新模型 (Ctrl+R)")} aria-label={tr("刷新模型")} disabled={refreshing} onClick={refresh}><RefreshCw className={refreshing?"spin":""}/></button>
        <button className="plain" onClick={()=>open("catalog")}><Download/>{tr("模型库")}</button>
        <button className="plain" aria-pressed={expert} onClick={()=>{show(!expert);localStorage.setItem("prism.expert",expert?"0":"1")}}><SlidersHorizontal/>{tr("专家模式")}</button>
      </div>
    </div>
    {current?form(current):<p className="pref-empty">{status?tr("从模型库下载第一个模型。"):problem||tr("正在读取模型…")}</p>}
  </div>
}
