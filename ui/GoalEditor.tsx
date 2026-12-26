import {useLayoutEffect,useRef,useState} from "react"
import {X} from "lucide-react"
import {goalLimit} from "./Goal"
import {tr} from "./i18n"
import type {FileItem} from "./bridge"

type EditorProps={value:string,files?:FileItem[],close:()=>void,save:(text:string)=>void}

export function GoalEditor({value,files,close,save}:EditorProps){
  const dialog=useRef<HTMLDialogElement>(null)
  const [text,change]=useState(value)
  useLayoutEffect(()=>{
    const el=dialog.current!
    el.showModal()
    const field=el.querySelector("textarea")!
    field.focus()
    field.setSelectionRange(field.value.length,field.value.length)
    return()=>el.close()
  },[])
  const valid=!!text.trim()&&text.trim().length<=goalLimit
  const submit=()=>{if(valid)save(text.trim())}
  return <dialog className="prism-dialog goal-editor" ref={dialog} aria-labelledby="goal-title" aria-describedby="goal-desc"
    onCancel={e=>{e.preventDefault();close()}} onKeyDown={e=>{
      e.stopPropagation()
      if(!e.nativeEvent.isComposing&&e.ctrlKey&&(e.key==="Enter"||e.key.toLowerCase()==="s")){
        e.preventDefault();if(!e.repeat)submit()
      }
    }}>
    <div className="dialog-surface">
      <header>
        <div><h2 id="goal-title">{tr("编辑目标")}</h2><p id="goal-desc">{tr("清楚描述目标、约束和验收条件。")}</p></div>
        <button className="dialog-x" aria-label={tr("关闭弹框")} onClick={close}><X/></button>
      </header>
      <textarea aria-label={tr("目标")} placeholder={tr("描述希望完成的任务和验收条件…")}
        value={text} onChange={e=>change(e.currentTarget.value)} rows={8} spellCheck={false}/>
      {!!files?.length&&<div className="goal-refs">{tr("附件引用")} · {files.map(file=>file.name).join("、")}</div>}
      <footer>
        {text.trim().length>goalLimit&&<span className="goal-limit grow" role="alert">{tr("目标最多 {0} 个字符，当前 {1} 个。",goalLimit,text.trim().length)}</span>}
        <button className="dialog-cancel" onClick={close}>{tr("取消")}</button>
        <button className="dialog-accept" disabled={!valid} onClick={submit}>{tr("保存")}</button>
      </footer>
    </div>
  </dialog>
}
