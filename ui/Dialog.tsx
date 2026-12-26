import {tr} from "./i18n"
import {useState,useLayoutEffect,useRef,useSyncExternalStore} from "react"
import {TriangleAlert,X} from "lucide-react"
import {defaultWorkspace,folderName,WorkspaceFields} from "./WorkspaceFields"
import type {SidebarItem,WorkspaceDetails} from "./bridge"
import "./dialog.css"

type Question={
  title:string,description:string,confirm:string,cancel?:string,destructive?:boolean,
  details?:[string,string][],warning?:string,notice?:boolean,review?:boolean,field?:{label:string,value:string,append?:boolean,save:(v:string)=>void}
  workspace?:{creating:boolean,name:string,details:WorkspaceDetails,save:(name:string,details:WorkspaceDetails)=>void}
}
type Pending=Question&{resolve:(accepted:boolean)=>void}
let pending:Pending|null=null
const listeners=new Set<()=>void>()
function subscribe(listener:()=>void){
  listeners.add(listener)
  return ()=>{listeners.delete(listener)}
}
function publish(value:Pending|null){
  pending=value
  for(const listener of listeners)listener()
}
export function ask(question:Question):Promise<boolean>{
  if(pending)return Promise.resolve(false)
  return new Promise(resolve=>publish({...question,resolve}))
}
export async function askName(title:string,label:string,value:string,confirm=tr("保存"),append=false){
  let name=""
  const accepted=await ask({title,description:label,confirm,field:{label,value,append,save:v=>{name=v}}})
  return accepted?name:null
}
export async function askWorkspace(item?:SidebarItem){
  let result:{name:string,details:WorkspaceDetails}|undefined
  await ask({
    title:item?tr("编辑工作区"):tr("新建工作区"),description:"",confirm:item?tr("保存"):tr("创建"),
    workspace:{creating:!item,name:item?.name||"",details:item?.details??defaultWorkspace,save:(name,details)=>{result={name,details}}}
  })
  return result
}
export function reportError(error:Error){
  void ask({title:tr("操作未完成"),description:error.message,confirm:tr("知道了"),notice:true})
}

export function useDialogVisible(){
  return useSyncExternalStore(subscribe,()=>pending!==null)
}

export function DialogHost(){
  const request=useSyncExternalStore(subscribe,()=>pending)
  return request?<Confirmation request={request}/>:null
}

function Confirmation({request:q}:{request:Pending}){
  const ref=useRef<HTMLDialogElement>(null)
  const outside=useRef(false)
  const [value,setValue]=useState(q.field?.value||q.workspace?.name||"")
  const [workspace,setWorkspace]=useState(q.workspace?.details)
  const name=value.trim()||folderName(workspace?.folders[0])
  const invalid=!!(q.field||workspace)&&!name||!!q.workspace?.creating&&!workspace?.folders.length
  useLayoutEffect(()=>{
    const dialog=ref.current!
    dialog.showModal()
    const input=dialog.querySelector("input")
    if(input){input.focus();if(q.field?.append)input.setSelectionRange(input.value.length,input.value.length);else input.select()}
    else dialog.querySelector<HTMLButtonElement>(".dialog-cancel, .dialog-accept")?.focus({preventScroll:true})
    return ()=>dialog.close()
  },[])
  function finish(accepted:boolean){
    if(q!==pending||accepted&&invalid)return
    if(accepted)q.field?.save(value.trim())
    if(accepted&&workspace)q.workspace?.save(name,workspace)
    ref.current?.close()
    publish(null)
    q.resolve(accepted)
  }
  return <dialog className={"prism-dialog"+(q.details||workspace?" detailed":"")+(q.details&&(q.destructive||q.review)?" review":"")} ref={ref}
    aria-labelledby="dialog-title" aria-describedby={q.description?"dialog-description":undefined}
    onCancel={e=>{e.preventDefault();finish(false)}}
    onKeyDown={e=>{
      e.stopPropagation()
      if(e.nativeEvent.isComposing)return
      if(e.key==="Escape"){e.preventDefault();finish(false)}
      if(e.key==="Tab"){
        const buttons=e.currentTarget.querySelectorAll<HTMLElement>("button:enabled,input")
        const first=buttons[0],last=buttons[buttons.length-1]
        if(e.shiftKey&&document.activeElement===first){e.preventDefault();last.focus()}
        else if(!e.shiftKey&&document.activeElement===last){e.preventDefault();first.focus()}
      }
      if(e.ctrlKey&&["f","n","r"].includes(e.key))e.preventDefault()
    }}
    onPointerDown={e=>{outside.current=e.target===e.currentTarget}}
    onClick={e=>{if(outside.current&&e.target===e.currentTarget)finish(false)}}>
    <div className="dialog-surface">
      <header>
        <h2 id="dialog-title">{q.title}</h2>
        <button className="dialog-x" aria-label={tr("关闭弹框")} onClick={()=>finish(false)}><X/></button>
      </header>
      <div className="dialog-body">
        {q.description&&<p id="dialog-description">{q.description}</p>}
        {workspace&&<WorkspaceFields name={value} rename={setValue} details={workspace} update={setWorkspace} submit={()=>finish(true)}/>}
        {q.field&&<input className="dialog-name" aria-label={q.field.label} value={value} maxLength={q.field.append?240:100}
          onChange={e=>setValue(e.target.value)} onKeyDown={e=>{if(e.key==="Enter"&&!e.nativeEvent.isComposing){e.preventDefault();finish(true)}}}/>}
        {q.details&&<dl>{q.details.map(([label,value])=><div key={label}><dt>{label}</dt><dd>{value}</dd></div>)}</dl>}
        {q.warning&&<div className="dialog-warning"><TriangleAlert/><span>{q.warning}</span></div>}
      </div>
      <footer>
        {!q.notice&&<button className="dialog-cancel" onClick={()=>finish(false)}>{q.cancel||tr("取消")}</button>}
        <button disabled={invalid} className={"dialog-accept"+(q.destructive?" danger":"")} onClick={()=>finish(true)}>{q.confirm}</button>
      </footer>
    </div>
  </dialog>
}
