import {Minimize2,Undo2} from "lucide-react"
import type {Chat,ContextChange} from "./bridge"
import {tr} from "./i18n"
import {tokenUnit} from "./units"

// Keep events on the reply that was current at the time. They follow a branch
// without becoming a new turn, tool call, or part of the model's prompt.
export function recordChange(chat:Chat,summary:Chat["summary"],event:ContextChange,index=chat.messages.length-1):Chat{
  const messages=chat.messages.slice()
  const item=messages[index]
  if(item)messages[index]={...item,contextChanges:[...item.contextChanges??[],event]}
  return {...chat,summary,messages}
}

export function withLegacyChange(chat:Chat){
  const {summary,messages}=chat
  if(!summary?.count||messages.some(m=>m.contextChanges?.length))return chat
  // Older versions only saved coverage. Never infer who initiated it.
  const first=messages.findIndex(m=>m.stats?.summaryCount===summary.count)
  const index=first>=0?first:summary.count-1
  return recordChange(chat,summary,{kind:"legacy",count:summary.count,part:first>=0?0:undefined},index)
}

export function ContextMarkers({changes}:{changes?:ContextChange[]}){
  if(!changes?.length)return null
  return <>{changes.map(({kind,count,at,input,threshold,estimated},i)=>{
    const restore=kind==="restored"
    const label=restore?tr("已恢复完整上下文"):kind==="automatic"?tr("已自动压缩上下文"):kind==="manual"?tr("已手动压缩上下文"):tr("已压缩上下文")
    const detail=input!=null&&threshold!=null?tr(estimated?"估算输入 {0} 词元，阈值 {1} 词元":"触发时输入 {0} 词元，阈值 {1} 词元",input.toLocaleString(),threshold.toLocaleString()):""
    const when=at?new Date(at).toLocaleString(document.documentElement.lang):""
    const title=[when,detail].filter(Boolean).join("\n")
    return <div className="context-marker" key={i} role="note" title={title}>
      {restore?<Undo2/>:<Minimize2/>}
      <span>{label}{!restore&&" · "+tr("前 {0} 轮",count/2)}</span>
      {detail&&<span className="context-trigger">{tr("输入")} {estimated?"≈":""}{input!.toLocaleString()} · {tr("阈值")} {threshold!.toLocaleString()} {tokenUnit()}</span>}
    </div>
  })}</>
}
