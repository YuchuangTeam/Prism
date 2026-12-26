import {useLayoutEffect,useRef,useState} from "react"
import {Check,ClipboardCopy,LoaderCircle,X} from "lucide-react"
import {rpc} from "./bridge"
import {tr} from "./i18n"

export type ReviewCopy={text:string,notes:string[],repaired:boolean}

export function ReviewDialog({copy,model,close}:{copy:ReviewCopy,model?:string,close:()=>void}){
  const ref=useRef<HTMLDialogElement>(null)
  const [code,change]=useState(copy.text),[pending,wait]=useState(false)
  const [notice,notify]=useState(""),[copied,mark]=useState(false),[generated,setGenerated]=useState("")
  const active=useRef(false)
  useLayoutEffect(()=>{
    const el=ref.current!
    el.showModal()
    return()=>{
      el.close()
      if(active.current)void rpc("cancelProjectJob").catch(()=>{})
    }
  },[])
  async function act(action:"repair"|"save"|"copy"){
    wait(true);notify("");mark(false)
    try{
      if(action==="repair"){
        active.current=true
        const text=await rpc<string>("repairCode",{model,text:copy.text,notes:copy.notes.join("\n").slice(0,6000)})
        setGenerated(text);change(text)
        notify(tr("已生成修复副本，请核对结果后再使用。"))
      }else if(action==="save"){
        if(await rpc<boolean>("saveCodeCopy",{text:code}))notify(tr("已另存修复副本。"))
      }else{
        await rpc("copy",{text:code})
        mark(true)
      }
    }catch(e){notify((e as Error).message)}finally{active.current=false;wait(false)}
  }
  return <dialog className="prism-dialog review-copy" aria-labelledby="review-title" ref={ref}
    onKeyDown={e=>e.stopPropagation()} onCancel={e=>{e.preventDefault();close()}}>
    <div className="dialog-surface">
      <header><h2 id="review-title">{tr("检查与修复")}</h2>
        <button className="dialog-x" aria-label={tr("关闭弹框")} onClick={close}><X/></button>
      </header>
      <div className="dialog-body">
        {copy.notes.map((note,i)=><p key={i}>{note}</p>)}
        {copy.repaired&&<p>{tr("副本已遮盖疑似凭据。原始内容保持不变。")}</p>}
        <textarea readOnly value={code} spellCheck={false} aria-label={tr("代码副本")}/>
        {model?<small>{tr("选择本地模型修复后，上述副本和检查提示只发送给本机模型。")}</small>:
          <small>{tr("加载本地模型后可针对检查提示进一步修复。")}</small>}
        {notice&&<p role="status">{notice}</p>}
      </div>
      <footer>
        {pending&&<LoaderCircle className="spin"/>}
        {model&&!generated&&<button disabled={pending||copy.text.length>16000} className="dialog-cancel"
          title={copy.text.length>16000?tr("模型修复支持最多 16000 个字符。"):model} onClick={()=>act("repair")}>{tr("本地模型修复")}</button>}
        {!!generated&&<button className="dialog-cancel" onClick={()=>{change(code===generated?copy.text:generated);mark(false)}}>
          {code===generated?tr("查看修复前"):tr("查看修复后")}</button>}
        <div className="grow"/>
        <button className="dialog-cancel" disabled={pending} onClick={()=>act("save")}>{tr("另存为")}</button>
        <button className="dialog-accept" disabled={pending} onClick={()=>act("copy")}>
          {copied?<Check/>:<ClipboardCopy/>}{tr("复制副本")}</button>
      </footer>
    </div>
  </dialog>
}
