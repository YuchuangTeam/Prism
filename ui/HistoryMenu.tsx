import {featureIcons} from "./Icons"
import {tr} from "./i18n"
import {useLayoutEffect,useRef,useState,type MouseEvent,type ReactNode} from "react"
import {createPortal} from "react-dom"
import {ArchiveRestore,Ellipsis,Pin,PinOff,SquarePen,Trash2,type LucideIcon} from "lucide-react"
import {rpc,type Entry,type Config,type Chat} from "./bridge"
import {askName,askWorkspace,reportError} from "./Dialog"

type Row={kind:"chat"|"project",id:string,name:string,pinned:boolean,archived:boolean}
export type MenuPosition={x:number,y:number,anchor:HTMLElement}
type Menu=Row&MenuPosition
type Action="rename"|"pin"|"archive"|"restore"|"delete"
export type MenuProps={
  cfg:Config,entries:Entry[],chat:Chat,locked:boolean,
  change:(cfg:Config)=>void,create:(projectId?:string)=>void,remove:(item:Entry)=>void
}
export function chatRow(entry:Entry,cfg:Config){
  const label=cfg.labels[entry.id]
  return {...entry,kind:"chat" as const,name:label?.name||entry.title,pinned:!!label?.pinned,archived:!!label?.archived}
}
export function ActionMenu({menu,close,label,children}:{menu:MenuPosition,close:()=>void,label:string,children:ReactNode}){
  const ref=useRef<HTMLDivElement>(null)
  useLayoutEffect(()=>{
    const el=ref.current!
    const hide=()=>close()
    function outside(e:Event){
      if(e.target instanceof Node&&!el.contains(e.target)&&!menu.anchor.contains(e.target))hide()
    }
    function moved(e:Event){
      if(e.target instanceof Node&&e.target.contains(menu.anchor))hide()
    }
    el.style.left=Math.max(7,Math.min(innerWidth-el.offsetWidth-7,menu.x))+"px"
    el.style.top=Math.max(7,Math.min(innerHeight-el.offsetHeight-7,menu.y))+"px"
    el.querySelector("button")?.focus({preventScroll:true})
    document.addEventListener("pointerdown",outside,true)
    document.addEventListener("focusin",outside,true)
    document.addEventListener("scroll",moved,true)
    window.addEventListener("blur",hide)
    window.addEventListener("resize",hide)
    return()=>{
      document.removeEventListener("pointerdown",outside,true)
      document.removeEventListener("focusin",outside,true)
      document.removeEventListener("scroll",moved,true)
      window.removeEventListener("blur",hide)
      window.removeEventListener("resize",hide)
    }
  },[menu])
  return createPortal(<div className="history-menu" ref={ref} role="menu" aria-label={label}
    onContextMenu={e=>e.preventDefault()}
    onKeyDown={e=>{
      if(e.key==="Escape"||e.key==="Tab"){
        e.stopPropagation();e.preventDefault();close();menu.anchor.focus({preventScroll:true});return
      }
      if(!["ArrowDown","ArrowUp","Home","End"].includes(e.key))return
      e.preventDefault()
      const buttons=[...e.currentTarget.querySelectorAll("button:enabled")] as HTMLButtonElement[]
      const at=buttons.indexOf(document.activeElement as HTMLButtonElement)
      const next=e.key==="Home"?0:e.key==="End"?buttons.length-1:(at+(e.key==="ArrowDown"?1:-1)+buttons.length)%buttons.length
      buttons[next].focus()
    }}>
    {children}
  </div>,document.body)
}

function ContextMenu({menu,close,choose,locked}:{menu:Menu,close:()=>void,choose:(key:Action)=>void,locked:boolean}){
  const project=menu.kind==="project"
  function option(key:Action,caption:string,Icon:LucideIcon,danger=false){
    return <button role="menuitem" className={danger?"danger":""} disabled={locked&&danger} onClick={()=>choose(key)}><Icon/>{caption}</button>
  }
  const pin=option("pin",menu.pinned?tr("取消置顶"):tr("置顶"),menu.pinned?PinOff:Pin)
  const rename=option("rename",project?tr("编辑"):tr("重命名"),SquarePen)
  return <ActionMenu menu={menu} close={close} label={project?tr("项目菜单"):tr("对话菜单")}>
    {project?<>{pin}{rename}</>:<>{rename}{pin}</>}
    <hr/>
    {menu.archived?option("restore",project?tr("恢复工作区"):tr("恢复对话"),ArchiveRestore)
      :option("archive",project?tr("归档工作区"):tr("归档"),featureIcons.archive,true)}
    {!project&&option("delete",tr("永久删除"),Trash2,true)}
  </ActionMenu>
}

export function useHistoryMenu({cfg,entries,chat,locked,change,create,remove}:MenuProps,reveal?:(id:string)=>void){
  const [menu,show]=useState<Menu>()
  const close=()=>show(undefined)
  function open(e:MouseEvent<HTMLElement>,row:Row,align:"start"|"end"="end"){
    e.preventDefault()
    if(e.type==="click"&&menu?.id===row.id){close();return}
    const pointer=e.type==="contextmenu"&&e.clientX>0
    const anchor=e.type==="click"?e.currentTarget:e.currentTarget.querySelector<HTMLElement>(".row-menu")!
    const rect=anchor.getBoundingClientRect()
    show({...row,anchor,x:pointer?e.clientX:align==="start"?rect.left:rect.right-148,y:rect.bottom+3})
  }
  async function act(action:Action,item:Row){
    close()
    const {kind,id}=item
    const project=kind==="project"
    if(action==="delete"){
      const entry=entries.find(e=>e.id===id)
      if(entry)remove({...entry,title:item.name})
      return
    }
    let name,details
    if(action==="rename"){
      if(project){
        const result=await askWorkspace(cfg.projects[id])
        if(!result)return
        name=result.name;details=result.details
      }else{
        name=await askName(tr("重命名对话"),tr("对话名称"),item.name)
        if(!name||name===item.name)return
      }
    }
    try{
      const next=await rpc<Config>("organize",{id,kind,action,name,details})
      change(next)
      if(action==="restore")reveal?.(id)
      if(action==="archive"&&(project?chat.projectId===id:chat.id===id))create()
    }catch(e){reportError(e as Error)}
  }
  function more(row:Row){
    return <button className="glyph row-menu" title={tr("更多")} aria-label={row.kind==="project"?tr("项目菜单"):tr("对话菜单")}
      aria-haspopup="menu" aria-expanded={menu?.id===row.id} onClick={e=>open(e,row)}><Ellipsis/></button>
  }
  const popup=menu&&<ContextMenu menu={menu} locked={locked} close={close} choose={key=>act(key,menu)}/>
  return {menu,open,act,more,popup}
}
