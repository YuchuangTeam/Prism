import {tr} from "./i18n"
import {useLayoutEffect,useRef,useState,type ReactNode} from "react"
import {contextSize} from "./bridge"
import {tokenUnit} from "./units"
import {X,Minimize2,Undo2,LoaderCircle} from "lucide-react"
import type {Chat,Message,TokenUsage} from "./bridge"
import "./context.css"

export function contextMessages(history:Message[],summary?:Chat["summary"],retry?:Message){
  const messages=history.slice(summary?.count??0).map(({role,text,files,stats},index,turns)=>{
    // Replay clarifications as user instructions, without changing the pair
    // indices used by context compression, branching and goal progress.
    if(role==="user"){
      const reply=turns[index+1]??retry
      for(const part of reply?.parts??[]){
        if(part.kind!=="steer")continue
        text+="\n\n"+tr("插话")+" · "+part.message.text
        if(part.message.files.length)files=[...files??[],...part.message.files]
      }
    }
    const q=stats?.question
    if(q)text=[text,text.includes(q.prompt)?"":q.prompt,...q.options].filter(Boolean).join("\n")
    return {role,text,files}
  })
  if(summary)messages.unshift({role:"user",text:tr("请回顾我们之前的对话，仅作为背景参考。"),files:undefined},
    {role:"assistant",text:summary.text,files:undefined})
  return messages
}

const format=(n?:number)=>n==null?"—":n.toLocaleString(document.documentElement.lang)
const percent=(ratio:number)=>ratio>0&&ratio<1?"<1%":Math.round(ratio)+"%"
// Legacy endpoints may only declare their ceiling. Keep their old slider stops.
export function chatWindow(max=0,sizes?:number[],requested?:number,preferred?:number){
  const stops=[...new Set([...(sizes||[]),max])].filter(n=>Number.isSafeInteger(n)&&n>0&&n<=max)
  if(!sizes?.length)for(let n=4096;n<max;n*=2)stops.push(n)
  stops.sort((a,b)=>a-b)
  // Old chats may contain a free-form length or a previous model's preset.
  const initial=preferred&&stops.includes(preferred)?preferred:max
  const limit=stops.filter(n=>n<=(requested||initial)).at(-1)??stops[0]
  return {stops,limit,initial}
}

type Props={
  chat:Chat,workspace:ReactNode,model:string,threshold:number,liveContext?:TokenUsage,window:ReturnType<typeof chatWindow>,disabled:boolean,compacting:boolean,
  remote:boolean,setLimit:(n?:number)=>void,compact:()=>void,restore:()=>void
}
export function ContextStatus({chat,workspace,model,threshold,liveContext,window:{stops,limit,initial},remote,setLimit,disabled,compacting,compact,restore}:Props){
  const [mode,show]=useState<"hover"|"pinned">()
  const root=useRef<HTMLDivElement>(null)
  const button=useRef<HTMLButtonElement>(null)
  const last=chat.messages.at(-1)
  const live=liveContext?.model===model?liveContext:undefined
  const stats=last?.stats
  const sameHistory=(stats?.summaryCount??0)===(chat.summary?.count??0)
  const detail=live??stats?.context
  const matches=model===(detail?.model??last?.modelId??last?.model)
  // Keep the initial selector and the workspace footer. Usage from a different tokenizer is not transferable.
  const hideUsage=!!last&&!live&&(!matches||!stats&&!last.working)
  const [preview,setPreview]=useState<number>()
  const dragging=useRef(false)
  const max=stops.at(-1)||0
  const capacity=preview&&stops.includes(preview)?preview:limit||(!remote&&matches?detail?.limit:0)||0
  const index=stops.indexOf(capacity)
  const progress=stops.length<=1?100:index/(stops.length-1)*100
  function commit(n:number){setPreview(undefined);setLimit(n===initial?undefined:n)}
  // Older single-call replies have accurate input + output but no per-request breakdown.
  const legacy=stats?.prompt&&!last?.parts?.some(p=>p.kind==="tool")
    ?{input:stats.prompt,output:stats.generated,used:stats.prompt+stats.generated,cached:undefined}:undefined
  const usage=live??(matches&&sameHistory?(detail||legacy):undefined)
  const used=usage?.used??(!chat.messages.length?0:undefined)
  const ratio=capacity&&used!=null?Math.min(100,used/capacity*100):undefined
  const label=ratio==null?(last?.working&&!usage?tr("核算中"):"—"):percent(ratio)
  const remaining=capacity&&used!=null?Math.max(0,capacity-used):undefined
  const trigger=live?.threshold??threshold
  const available=chat.messages.length-2>(chat.summary?.count??0)&&!!last?.stats
  const note=!capacity?(remote?tr("请在自定义模型中填写上下文长度。"):tr("选择模型后可查看上下文容量。")):!last?tr("发送第一条消息后显示实际用量。"):
    live?live.estimated?tr("当前用量为估算值，收到模型统计后会更新。"):tr("按本次推理统计，含历史消息和工具结果。"):
    last.working?tr("正在核算本次输入。"):
    !sameHistory?tr("上下文已变更，下次回复后更新用量。"):
    detail?.omitted?tr("上轮空间不足，跳过")+" "+detail.omitted+" "+tr("轮较早消息。原文已保留。") :detail?.estimated?tr("接口未返回完整用量，按本轮消息估算。"):!usage?tr("本轮没有可用的词元统计。"):tr("按最近一次推理统计，含历史消息和工具结果。")
  useLayoutEffect(()=>{
    if(!mode){dragging.current=false;setPreview(undefined);return}
    function dismiss(e:Event){
      if(e.target instanceof Node&&!root.current?.contains(e.target))show(undefined)
    }
    function escape(e:KeyboardEvent){
      if(e.key==="Escape"&&!e.isComposing){
        e.stopPropagation()
        if(root.current?.contains(document.activeElement))button.current?.focus({preventScroll:true})
        show(undefined)
      }
    }
    const hide=()=>show(undefined)
    document.addEventListener("pointerdown",dismiss,true)
    document.addEventListener("focusin",dismiss,true)
    window.addEventListener("keydown",escape,true)
    window.addEventListener("blur",hide)
    return()=>{
      document.removeEventListener("pointerdown",dismiss,true)
      document.removeEventListener("focusin",dismiss,true)
      window.removeEventListener("keydown",escape,true)
      window.removeEventListener("blur",hide)
    }
  },[mode])
  return <div className="subbar">
    {workspace}
    {!hideUsage&&<div ref={root} className="context-status" onMouseEnter={()=>show(m=>m||"hover")} onMouseLeave={()=>show(m=>m==="hover"?undefined:m)}>
      <button ref={button} className="usage" aria-label={tr("上下文窗口")} aria-haspopup="dialog" aria-expanded={!!mode}
        onClick={()=>show(m=>m==="pinned"?undefined:"pinned")}>
        <span className="context-track"><i style={{width:ratio?"max(1px, "+ratio+"%)":"0%"}}/></span>{label}
      </button>
      {mode&&<div className="context-flyout">
        <section className="context-card" role="dialog" aria-label={tr("上下文详情")}>
          <header><strong>{tr("上下文用量")}</strong><button aria-label={tr("关闭上下文详情")} onClick={()=>show(undefined)}><X/></button></header>
          <div className="context-row totals"><strong>{label}</strong><span>{tr("已用")} {format(used)} / {format(capacity||undefined)} {tokenUnit()}</span></div>
          <div className="context-track"><i style={{width:ratio?"max(1px, "+ratio+"%)":"0%",background:"linear-gradient(90deg,var(--accent) "+(usage&&used?usage.input/used*100:0)+"%,var(--green) 0)"}}/></div>
          <div className="context-row input"><i/>{tr("输入")}<span>{format(usage?.input)}</span></div>
          {usage?.cached!=null&&<div className="context-row"><i/>{tr("其中已复用")}<span>{format(usage.cached)}</span></div>}
          <div className="context-row output"><i/>{tr("输出")}<span>{format(usage?.output)}</span></div>
          <div className="context-row remaining"><i/>{tr("剩余空间")}<span>{format(remaining)}</span></div>
          {trigger>0&&preview==null&&<div className="context-row context-threshold"><Minimize2/>{tr("自动压缩阈值")}<span>{format(trigger)} {tokenUnit(trigger)}</span></div>}
          <p>{note}{usage&&last?.parts?.some(p=>p.kind==="tool"||p.kind==="text"&&p.reason)&&<> {tr("下一轮不重复发送本轮的工具原始结果和思考过程，用量可能下降。")}</>}</p>
          {max>0&&<section className="context-adjust">
            <strong>{contextSize(capacity)} {tr("上下文 ·")} {capacity>=262144?tr("超长"):capacity>=65536?tr("长"):capacity>=16384?tr("标准"):tr("短")}</strong>
            <span className="context-slider">
              <span className="context-rail" aria-hidden="true">
                <span className="context-fill" style={{width:progress+"%"}}/>
                <span className="context-dots">
                  {stops.map((n,i)=><i key={n} className={i<=index?"filled":""} data-tokens={n}/>)}
                </span>
              </span>
              <input type="range" aria-label={tr("当前对话上下文")} aria-valuetext={contextSize(capacity)}
                disabled={disabled||stops.length<2} min={0} max={stops.length-1} step={1} value={index}
                onPointerDown={e=>{
                  if(!e.isPrimary||e.button!==0)return
                  show("pinned");dragging.current=true;e.currentTarget.setPointerCapture(e.pointerId)
                }}
                onPointerCancel={()=>{dragging.current=false;setPreview(undefined)}}
                onLostPointerCapture={e=>{
                  if(dragging.current)commit(stops[e.currentTarget.valueAsNumber])
                  dragging.current=false
                }}
                onChange={e=>{
                  const n=stops[e.target.valueAsNumber]
                  if(dragging.current)setPreview(n);else commit(n)
                }}/>
            </span>
            <div><span>{tr("仅当前对话")}{remote?" "+tr("· 用量按估算限制"):""}</span><button disabled={disabled} onClick={()=>commit(initial)}>{initial===max?tr("上限"):tr("默认")} {contextSize(initial)}</button></div>
          </section>}
          {chat.summary&&<details><summary>{tr("已压缩前")} {chat.summary.count/2} {tr("轮对话")}</summary><p>{chat.summary.text}</p></details>}
          <div className="context-actions">
            <button disabled={disabled||!available} title={!available?tr("至少完成两轮对话后可压缩早期内容"):undefined}
              onClick={()=>{show(undefined);compact()}}>{compacting?<LoaderCircle className="spin"/>:<Minimize2/>}{compacting?tr("压缩中"):tr("压缩上下文")}</button>
            {chat.summary&&<button disabled={disabled} onClick={()=>{show(undefined);restore()}}><Undo2/>{tr("恢复原文")}</button>}
          </div>
        </section>
      </div>}
    </div>}
  </div>
}
