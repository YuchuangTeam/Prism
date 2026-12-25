import {tr} from "./i18n"
import {useRef,useState,type KeyboardEvent} from "react"
import {Check,CircleX,CornerDownLeft,CornerDownRight,GripVertical,Paperclip,PencilLine,Play,Trash2,X} from "lucide-react"
import type {Queued} from "./bridge"

type Props={
  items:Queued[],update:(items:Queued[])=>void,interrupt:(id:string)=>void,
  editing:string,edit:(id:string)=>void,paused:boolean,resume:()=>void
}
export function Queue({items,update,interrupt,editing,edit,paused,resume}:Props){
  const [replacement,setReplacement]=useState("")
  const drag=useRef(""),[destination,setDestination]=useState("")
  function move(id:string,to:number){
    const from=items.findIndex(x=>x.id===id)
    if(from===-1||from===to||to<0||to>=items.length)return
    const next=items.slice()
    next.splice(to,0,...next.splice(from,1))
    update(next)
  }
  function save(){
    if(!replacement.trim())return
    update(items.map(x=>x.id===editing?{...x,text:replacement.trim()}:x))
    edit("")
  }
  function key(e:KeyboardEvent){
    if(e.nativeEvent.isComposing)return
    if(e.key==="Escape"){e.preventDefault();e.stopPropagation();edit("")}
    if(e.key==="Enter"&&!e.shiftKey){e.preventDefault();save()}
  }
  if(!items.length)return null
  return <section className="queue" aria-label={tr("排队消息")}>
    {paused&&<div className="queue-paused">{tr("队列已暂停")}<button onClick={resume} disabled={!!editing}><Play/>{tr("继续发送")}</button></div>}
    {items.map(({id,text,files},i)=><div key={id} className={"queued"+(destination===id?" target":"")}
      onDragOver={e=>{if(drag.current){e.preventDefault();e.dataTransfer.dropEffect="move";setDestination(id)}}}
      onDrop={e=>{if(drag.current){e.preventDefault();move(drag.current,i);setDestination("");drag.current=""}}}>
      {items.length>1?<button aria-label={tr("移动第 {0} 条消息",i+1)} className="grip" title={tr("拖动排序，或使用上下方向键")}
        draggable disabled={!!editing} onDragStart={e=>{drag.current=id;e.dataTransfer.setData("application/x-prism-queue",id);e.dataTransfer.effectAllowed="move"}}
        onDragEnd={()=>{drag.current="";setDestination("")}}
        onKeyDown={e=>{if(e.key==="ArrowDown"||e.key==="ArrowUp"){e.preventDefault();move(id,i+(e.key==="ArrowDown"?1:-1))}}}><GripVertical/></button>:<CornerDownRight/>}
      {editing===id?<>
        <textarea rows={2} autoFocus aria-label={tr("编辑排队消息")} value={replacement} onChange={e=>setReplacement(e.target.value)} onKeyDown={key}/>
        <button onClick={()=>edit("")} aria-label={tr("取消编辑")}><X/></button>
        <button onClick={save} disabled={!replacement.trim()} aria-label={tr("保存编辑")}><Check/></button>
      </>:<>
        <span className="grow" title={text}>{text}</span>
        {!!files.length&&<small title={files.map(f=>f.name).join("、")}><Paperclip/>{files.length}</small>}
        <button title={tr("如果正在回答，将停止当前回答并优先发送这条消息")} disabled={!!editing} onClick={()=>interrupt(id)}><CornerDownLeft/>{tr("插话")}</button>
        <button aria-label={tr("编辑排队消息")} disabled={!!editing} onClick={()=>{setReplacement(text);edit(id)}}><PencilLine/></button>
        <button aria-label={tr("删除排队消息")} onClick={()=>update(items.filter(q=>q.id!==id))}><Trash2/></button>
      </>}
    </div>)}
  </section>
}

export function ErrorCard({message,dismiss,retry,disabled}:{message:string,dismiss:()=>void,retry:()=>void,disabled:boolean}){
  return <section className="reply-failed" role="alert">
    <div><CircleX/><strong>{tr("这轮回复失败")}</strong><button aria-label={tr("关闭错误提示")} onClick={dismiss}><X/></button></div>
    <p>{message||tr("发生了意外错误，请重试。如果问题持续存在，可尝试新建对话。")}</p>
    <button className="primary" disabled={disabled} onClick={retry}>{tr("重试")}</button>
  </section>
}
