import {tr} from "./i18n"
import {useEffect,useState} from "react"
import {ArrowLeft,Cpu,Gauge,Gpu,HardDrive,Layers,Link2,LoaderCircle,Thermometer,Zap,type LucideIcon} from "lucide-react"
import {modelName,rpc,type Model} from "./bridge"
import {speedUnit,tokenUnit} from "./units"
import {Choice} from "./Choice"
import {Trend,type DataPoint} from "./Trend"
import "./monitor.css"

type N=number|null
type Metrics<K extends string>=Record<K,N>
type Card={name:string,index:number,assigned:boolean}&Metrics<"total"|"memoryUsedGb"|"powerW"|"powerLimitW"|"temperatureC"|"utilizationPct"|"pcieRxMbs"|"pcieGen"|"pcieGenMax"|"pcieWidth"|"fanPct"|"clockMhz">
type Request={at:string,state:string,finishReason?:string}&Metrics<"tps"|"promptTps"|"tokensIn"|"tokensOut"|"durationMs"|"cachedTokens"|"hitRate">
type Series=Metrics<"outputTps"|"promptTps"|"gpuLoad"|"vramUsedGb"|"gpuTempC"|"powerW"|"pcieRxMbs"|"cpuLoad"|"diskReadGbs">
export type Sample={
  at:number,phase:string,model:string,instance?:string,running:number,waiting:number,progress:N,
  prompt:Metrics<"done"|"total"|"pct">,generation:Metrics<"done"|"total">,outputTps:N,promptTps:N,
  cpu:{name:string,cores:number,threads:number},system:Metrics<"cpuLoad"|"ramUsedGb"|"ramTotalGb"|"diskReadGbs"|"diskWriteMbs">,
  gpus:Card[],energyWh:N,history:(Series&{t:N})[],context:Metrics<"usedTokens"|"maxTokens">,expert:Metrics<"used"|"total"|"memoryGb">|null,
  totals:Metrics<"requests"|"tokensIn"|"tokensOut"|"cachedTokens">,requests:Request[],
  cache:Metrics<"parked"|"slots"|"memoryGb"|"budgetGb"|"parks"|"restores"|"evictions"|"requests"|"requestsReused"|"lastPrompt"|"lastReused">|null
}
const fmt=(v?:N,digits=0)=>v!=null&&Number.isFinite(v)?v.toLocaleString(document.documentElement.lang,{minimumFractionDigits:digits,maximumFractionDigits:digits}):"—"
const pct=(a?:N,b?:N)=>a!=null&&b?Math.max(0,Math.min(100,a/b*100)):0
const amount=(n?:N)=>n!=null&&n>=1024&&n%1024===0?fmt(n/1024)+"K":fmt(n)
const time=(at:string|number)=>new Date(at).toLocaleTimeString(document.documentElement.lang,{hour12:false})
function series(s:Sample,filter:string){
  const gpus=s.gpus.filter(g=>filter==="all"||filter==="assigned"&&g.assigned||String(g.index)===filter)
  function combine(k:keyof Card,method:"sum"|"max"|"avg"="max"){
    const values=gpus.map(g=>g[k]).filter((v):v is number=>typeof v==="number"&&Number.isFinite(v))
    if(!values.length)return null
    return method==="max"?Math.max(...values):values.reduce((a,b)=>a+b,0)/(method==="avg"?values.length:1)
  }
  return {
    name:gpus.length===1?gpus[0].name:gpus.length?gpus.length+" "+tr("张显卡"):tr("无显卡读数"),
    total:combine("total","sum"),powerLimit:combine("powerLimitW","sum"),fan:combine("fanPct"),clock:combine("clockMhz"),
    gen:combine("pcieGen"),maxGen:combine("pcieGenMax"),width:combine("pcieWidth"),
    outputTps:s.outputTps,promptTps:s.promptTps,gpuLoad:combine("utilizationPct","avg"),vramUsedGb:combine("memoryUsedGb","sum"),
    gpuTempC:combine("temperatureC"),powerW:combine("powerW","sum"),pcieRxMbs:combine("pcieRxMbs","sum"),
    cpuLoad:s.system.cpuLoad,diskReadGbs:s.system.diskReadGbs
  }
}
type Reading={value:string,suffix?:string,hint:string}
function MeterReading({value,suffix,hint}:Reading){
  return <div className="meter-reading">
    <div className="meter-value">{value}{value!=="—"&&suffix&&<small>{suffix}</small>}</div>
    <span title={hint}>{hint}</span>
  </div>
}
function Tile({icon:Icon,title,points,unit,limit,tone="",...reading}:Reading&{
  icon:LucideIcon,title:string,points:DataPoint[],unit:string,limit?:N,tone?:string
}){
  return <section className={"meter-card telemetry "+tone}>
    <div className="metric-label"><Icon/>{title}</div>
    <div className="meter-readings"><MeterReading {...reading}/></div>
    <Trend title={title} points={points} unit={unit} limit={limit}/>
  </section>
}
function Meter({label,detail,used,total}:{label:string,detail:string,used?:N,total?:N}){
  return <div className="meter-line"><div>{label}<span>{detail}</span></div><progress value={pct(used,total)} max={100}/></div>
}
function Requests({data:s}:{data:Sample}){
  const {usedTokens:used,maxTokens:max}=s.context,hasUsage=!!(s.requests.length||s.running)&&used!=null&&!!max
  const ratio=pct(used,max)
  return <div className="meter-lower">
    <section className="meter-card reading">
      <h3>{tr("上下文占用")}</h3>
      <div className="gauge">
        <svg viewBox="0 0 140 122" aria-hidden="true">
          <circle cx="70" cy="70" r="60" pathLength="100" stroke="var(--soft)" strokeDasharray="75 100"/>
          {hasUsage&&ratio>0&&<circle cx="70" cy="70" r="60" pathLength="100" stroke="var(--accent)" strokeDasharray={ratio*.75+" 100"}/>}
        </svg>
        <strong>{hasUsage?fmt(ratio)+"%":"—"}</strong><small>{hasUsage?fmt(used)+" / "+amount(max):tr("暂无请求记录")}</small>
      </div>
      {s.expert&&<Meter label={tr("显存中的专家")} used={s.expert.used} total={s.expert.total} detail={fmt(s.expert.used)+" · "+fmt(s.expert.memoryGb,1)+" GB"}/>}
      <Meter label={tr("系统内存")} used={s.system.ramUsedGb} total={s.system.ramTotalGb} detail={fmt(s.system.ramUsedGb,1)+" / "+fmt(s.system.ramTotalGb,1)+" GB"}/>
    </section>
    <section className="meter-card request-card">
      <h3>{tr("最近请求")}</h3>
      <div className="request-scroll"><table><thead><tr>{[tr("时间"),tr("状态"),tr("提示词"),tr("已复用"),tr("输出"),speedUnit(),tr("显存命中率"),tr("时长")].map(k=><th key={k}>{k}</th>)}</tr></thead>
        <tbody>{s.requests.map((r,i)=><tr key={i}>
          <td>{time(r.at)}</td><td>{r.state==="error"?tr("失败"):r.finishReason==="length"?tr("长度上限"):r.finishReason==="cancelled"?tr("已取消"):tr("完成")}</td>
          <td>{fmt(r.tokensIn)}</td><td>{fmt(r.cachedTokens)}</td><td>{fmt(r.tokensOut)}</td><td>{fmt(r.tps,1)}</td>
          <td>{r.hitRate!=null?fmt(r.hitRate<=1?r.hitRate*100:r.hitRate,1)+"%":"—"}</td>
          <td>{r.durationMs==null?"—":r.durationMs<1000?fmt(r.durationMs)+" ms":fmt(r.durationMs/1000,1)+" s"}</td>
        </tr>)}</tbody></table></div>
      {!s.requests.length&&<small>{tr("暂无请求")}</small>}
    </section>
  </div>
}
function Dashboard({data:s,samples,queued}:{data:Sample,samples:Sample[],queued:number}){
  const phaseLabels:Record<string,string>={loading:tr("正在加载"),unloaded:tr("未加载模型"),idle:tr("空闲"),generating:tr("生成中"),reading:tr("正在读取提示词"),thinking:tr("思考中"),error:tr("加载失败"),unavailable:tr("不可用"),ready:tr("已加载"),queued:tr("排队中")}
  const [device,setDevice]=useState("")
  const [price,setPrice]=useState(()=>localStorage.getItem("prism.kwh")||"")
  const options:Record<string,string>={all:tr("全部 GPU（{0}）",s.gpus.length)}
  if(s.gpus.some(g=>g.assigned))options.assigned=tr("已分配的 GPU")
  for(const g of s.gpus)options[g.index]="GPU "+g.index+" · "+g.name
  const filter=options[device]?device:options.assigned?"assigned":s.gpus.length?String(s.gpus[0].index):"all"
  const samplesByDevice=samples.map(row=>({...series(row,filter),t:row.at}))
  const gpu=samplesByDevice.at(-1)!
  function trend(key:keyof Series){
    const useEngine=filter==="assigned"||["outputTps","promptTps","cpuLoad","diskReadGbs"].includes(key)
    const rows=useEngine&&s.history.length>1&&s.history.some(row=>row[key]!=null)?s.history:samplesByDevice
    return rows.map(row=>{
      const value=row[key]
      return {at:row.t,value:key==="diskReadGbs"&&value!=null?value*1024:value}
    })
  }
  const last=s.requests[0],running=s.running>0||["reading","thinking","generating"].includes(s.phase)
  const decoding=running?s.outputTps:last?.tps,prefill=running?s.promptTps:last?.promptTps
  const period=!running&&last?tr("上次"):""
  const state=phaseLabels[s.phase]||tr("正在连接")
  const progress=s.phase==="loading"?s.progress:s.phase==="reading"?s.prompt.pct:running?pct(s.generation.done,s.generation.total):0
  const desc=s.phase==="loading"?tr("正在加载模型"):s.phase==="reading"?tr("提示词")+" "+fmt(s.prompt.done)+" / "+fmt(s.prompt.total):
    running?tr("正在处理")+" "+fmt(s.running||1)+" "+tr("个请求")+(s.generation.done!=null?" "+tr("· 已生成")+" "+fmt(s.generation.done)+" "+tokenUnit(s.generation.done):""):
    s.phase==="unloaded"?tr("请从左侧「模型」加载模型"):s.phase==="idle"?tr("等待请求"):state
  const cost=price!==""&&Number(price)>=0&&s.energyWh!=null?Number(price)*s.energyWh/1000:null
  const cache=s.cache
  return <>
    <section className="meter-card condition" data-phase={s.phase}>
      <div className="meter-head"><h3>{tr("模型状态")}</h3><span className={"phase"+(running?" active":"")}><i/>{state}</span><div className="grow"/>
        <Choice title={tr("选择显卡")} value={filter} options={options} set={setDevice}/></div>
      <div className="condition-desc"><span>{desc}{queued+s.waiting>0?" "+tr("· 排队")+" "+(queued+s.waiting)+" "+tr("条"):""}</span>
        {last&&<span>{tr("最近一次输出")} {fmt(last.tokensOut)} {tokenUnit(last.tokensOut)}</span>}</div>
      <progress aria-label={state} max={100} value={progress??undefined}/>
    </section>
    <div className="meter-grid">
      <section className="meter-card telemetry speed">
        <div className="metric-label"><Gauge/>{tr("速度")}<span>{speedUnit()}</span></div>
        <div className="meter-readings">
          <MeterReading value={fmt(decoding,1)} hint={period+tr("解码")}/>
          <MeterReading value={fmt(prefill)} hint={period+tr("预填充")}/>
        </div>
        <div className="speed-trends">
          <Trend title={tr("解码")} points={trend("outputTps")} unit={speedUnit()} align="left"/>
          <Trend title={tr("预填充")} points={trend("promptTps")} unit={speedUnit()} align="right"/>
        </div>
      </section>
      <Tile icon={Gpu} title={tr("GPU 负载")} value={fmt(gpu.gpuLoad)} suffix="%" hint={gpu.name} points={trend("gpuLoad")} unit="%" limit={100}/>
      <Tile icon={Layers} title={tr("显存")} value={fmt(gpu.vramUsedGb,1)} suffix={"/ "+fmt(gpu.total,1)+" GB"} hint={tr("已用 / 总容量")} points={trend("vramUsedGb")} unit="GB" limit={gpu.total}/>
      <Tile icon={Thermometer} title={tr("GPU 温度")} value={fmt(gpu.gpuTempC)} suffix="°C" hint={gpu.name} points={trend("gpuTempC")} unit="°C" tone="heat" limit={100}/>
      <Tile icon={Zap} title={tr("功率")} value={fmt(gpu.powerW)} suffix="W" hint={tr("功率上限")+" "+fmt(gpu.powerLimit)+" W"} points={trend("powerW")} unit="W" limit={gpu.powerLimit}/>
      <Tile icon={Link2} title="PCIe" value={gpu.maxGen||gpu.gen?"Gen"+(gpu.maxGen||gpu.gen):"—"} suffix={gpu.width?"×"+gpu.width:""} hint={tr("传输至 GPU")+" "+fmt(gpu.pcieRxMbs,1)+" MB/s"+(gpu.gen?" · Gen"+gpu.gen:"")} points={trend("pcieRxMbs")} unit="MB/s" tone="io"/>
      <Tile icon={Cpu} title="CPU" value={fmt(s.system.cpuLoad)} suffix="%" hint={s.cpu.name+" · "+s.cpu.cores+" "+tr("核")+" "+s.cpu.threads+" "+tr("线程")} points={trend("cpuLoad")} unit="%" limit={100}/>
      <Tile icon={HardDrive} title={tr("磁盘读取")} value={fmt(s.system.diskReadGbs!=null?s.system.diskReadGbs*1024:null,1)} suffix="MB/s" hint={tr("写入")+" "+fmt(s.system.diskWriteMbs,1)+" MB/s"} points={trend("diskReadGbs")} unit="MB/s" tone="io"/>
    </div>
    <section className="meter-card energy">
      <div>{tr("GPU 采样能耗")}<strong>{fmt(s.energyWh,2)} Wh</strong></div>
      <div>{tr("预估电费")}<strong>{cost==null?"—":cost>0&&cost<.01?tr("不足 ¥0.01"):"¥"+fmt(cost,2)}</strong></div>
      <label>{tr("电价（元/度）")}<input type="number" min="0" step="0.01" placeholder={tr("未设置")} value={price} onChange={e=>{
        const value=e.target.value
        if(Number(value)>=0){setPrice(value);localStorage.setItem("prism.kwh",value)}
      }}/></label>
      <div>{tr("GPU 风扇")}<strong>{fmt(gpu.fan)} %</strong></div><div>{tr("GPU 频率")}<strong>{fmt(gpu.clock)} MHz</strong></div>
    </section>
    <Requests data={s}/>
    <section className="meter-card model-cache">
      <div className="meter-head"><h3>{tr("对话缓存")}</h3><div className="grow"/>{cache&&<small>{tr("{0} 次请求中有 {1} 次复用提示词",fmt(cache.requests),fmt(cache.requestsReused))}</small>}</div>
      {cache?<div className="cache-tiles">
        <Meter label={tr("缓存的对话")} used={cache.parked} total={cache.slots} detail={fmt(cache.parked)+" / "+fmt(cache.slots)}/>
        <Meter label={tr("内存占用")} used={cache.memoryGb} total={cache.budgetGb} detail={fmt(cache.memoryGb,1)+" / "+fmt(cache.budgetGb,1)+" GB"}/>
        <div>{tr("上次复用")}<span>{fmt(cache.lastReused)} / {fmt(cache.lastPrompt)} {tokenUnit()}</span></div>
        <div>{tr("累计复用")}<span>{fmt(s.totals.cachedTokens)} {tokenUnit(s.totals.cachedTokens)}</span></div>
        <div>{tr("暂存 / 恢复")}<span>{fmt(cache.parks)} / {fmt(cache.restores)}</span></div>
        <div>{tr("已移出缓存")}<span>{fmt(cache.evictions)} {tr("次")}</span></div>
      </div>:<small>{tr("引擎暂未报告对话缓存数据。")}</small>}
    </section>
    <p className="meter-note">{tr("更新于")} {time(s.at)}　{tr("缺少的读数显示为 —。能耗仅累计启动后采集到的 GPU 功率。")}</p>
  </>
}
export function Monitor({back,queued,refresh,models}:{models?:Model[],back:()=>void,queued:number,refresh:number}){
  const [samples,record]=useState<Sample[]>([]),[error,failed]=useState("")
  const s=samples.at(-1)
  useEffect(()=>{
    let closed=false,timer=0
    async function poll(){
      try{
        const sample=await rpc<Sample>("monitor")
        if(!closed){record(rows=>rows.at(-1)?.instance===sample.instance?[...rows.slice(-59),sample]:[sample]);failed("")}
      }catch(e){if(!closed)failed((e as Error).message)}
      finally{if(!closed)timer=window.setTimeout(poll,2000)}
    }
    void poll()
    return()=>{closed=true;clearTimeout(timer)}
  },[refresh])
  return <section className="monitor" aria-label={tr("监控面板")}>
    <header><button className="glyph" aria-label={tr("返回对话")} title={tr("返回对话")} onClick={back}><ArrowLeft/></button><strong>{tr("监控")}</strong>
      <span className="grow">{s?.model?modelName(models?.find(m=>m.id===s.model),s.model):s?tr("未加载模型"):""}</span>
    </header>
    <div className="meter-scroll"><div className="meter-body">
      {error&&<p className="error">{error}</p>}
      {s?<Dashboard data={s} samples={samples} queued={queued}/>:!error&&<div className="meter-loading"><LoaderCircle className="spin"/>{tr("正在读取设备和模型状态…")}</div>}
    </div></div>
  </section>
}
