import {tr} from "./i18n"
import {useLayoutEffect,useState} from "react"
import {createPortal} from "react-dom"
import {Check,ChevronDown,FolderOpen,Plus} from "lucide-react"
import type {Config,Entry} from "./bridge"
import {WorkspaceIcon} from "./WorkspaceFields"
import {sortedProjects} from "./WorkspaceList"
import {SearchField} from "./SearchField"
import {usePopup} from "./ComposerMenus"

type Props={
  cfg?:Config,entries:Entry[],value?:string,editable:boolean,
  create:()=>void,select:(id?:string)=>void
}
export function WorkspacePicker({cfg,entries,value,editable,create,select}:Props){
  const none=tr("不指定工作区")
  const [query,search]=useState("")
  const {open,close,trigger,panel}=usePopup(!editable||!cfg)
  const current=cfg?.projects[value||""]
  const label=current?.name||none
  const content=<>{current?<WorkspaceIcon details={current.details}/>:<FolderOpen aria-hidden/>}<span>{label}</span></>
  useLayoutEffect(()=>{if(!open)search("")},[open])
  if(!editable||!cfg)return <span className="context-project" title={label}>{content}</span>
  const term=query.trim().toLowerCase()
  const rows=open?sortedProjects(cfg,entries).filter(p=>!p.archived&&(!term||
    [p.name,...p.details?.folders||[]].some(text=>text.toLowerCase().includes(term)))):[]
  const showNone=!term||none.toLowerCase().includes(term)
  function choose(id?:string){
    close()
    select(id)
  }
  return <>
    <button type="button" className="context-project" aria-label={tr("切换工作区")} aria-description={label} title={label}
      aria-haspopup="dialog" {...trigger}>{content}<ChevronDown className="choice-arrow"/></button>
    {open&&createPortal(<div className="composer-menu workspace-picker" role="dialog" aria-label={tr("选择工作区")} {...panel}>
      <SearchField label={tr("搜索工作区")} placeholder={tr("搜索工作区名称或路径…")} value={query} onChange={search}
        onEnter={()=>{if(term&&(rows.length||showNone))choose(rows[0]?.id)}}/>
      <div className="workspace-options" role="menu" aria-label={tr("工作区列表")}>
        {showNone&&<button role="menuitemradio" aria-checked={!value} onClick={()=>choose()}>
          <FolderOpen/><span className="grow">{none}</span>{!value&&<Check/>}
        </button>}
        {rows.map(p=><button key={p.id} role="menuitemradio" aria-checked={value===p.id}
          title={[p.name,...p.details?.folders||[]].join("\n")} onClick={()=>choose(p.id)}>
          <WorkspaceIcon details={p.details}/><span className="grow">{p.name}</span>{value===p.id&&<Check/>}
        </button>)}
        {!rows.length&&!showNone&&<p>{tr("没有匹配的工作区")}</p>}
      </div>
      <div className="workspace-create"><button onClick={()=>{close();create()}}><Plus/>{tr("新建工作区")}</button></div>
    </div>,document.body)}
  </>
}
