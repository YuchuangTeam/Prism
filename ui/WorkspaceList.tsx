import {tr} from "./i18n"
import {useEffect,useRef,useState,type DragEvent,type KeyboardEvent} from "react"
import {ListFilter,Maximize2,Minimize2,Plus,type LucideIcon} from "lucide-react"
import type {Config,Entry} from "./bridge"
import {useTooltip} from "./useTooltip"
import {Choice} from "./Choice"

const sorts=()=>({manual:tr("手动"),updated:tr("最近更新"),name:tr("名称"),created:tr("创建时间")})
type View={sort:string,order:string[],collapsed:string[]}
const storageKey="prism.workspace-list.v1"
function restore():View{
  try{
    const saved=JSON.parse(localStorage.getItem(storageKey)||"null")
    if(saved&&Object.hasOwn(sorts(),saved.sort)&&Array.isArray(saved.order)&&Array.isArray(saved.collapsed))return saved
  }catch{}
  return {sort:"manual",order:[],collapsed:[]}
}

export function sortedProjects(cfg:Config,entries:Entry[],view=restore()){
  const collator=new Intl.Collator(document.documentElement.lang,{numeric:true,sensitivity:"base"})
  const recent=new Map<string,number>()
  for(const chat of entries)if(chat.projectId&&!cfg.labels[chat.id]?.archived){
    recent.set(chat.projectId,Math.max(recent.get(chat.projectId)||0,chat.updated))
  }
  const ranks=new Map(view.order.map((id,index)=>[id,index]))
  return Object.entries(cfg.projects).map(([id,p],index)=>({
    kind:"project" as const,id,name:p.name||tr("工作区"),archived:!!p.archived,pinned:!!p.pinned,
    details:p.details,rank:ranks.get(id)??view.order.length+index,
    created:p.created??index,updated:Math.max(p.updated??p.created??0,recent.get(id)??0)
  })).sort((a,b)=>{
    if(a.pinned!==b.pinned)return a.pinned?-1:1
    switch(view.sort){
      case "updated":return b.updated-a.updated||b.created-a.created
      case "created":return b.created-a.created
      case "name":return collator.compare(a.name,b.name)
      default:return a.rank-b.rank
    }
  })
}

export function useWorkspaces(cfg:Config,entries:Entry[],filter:string){
  const [view,save]=useState(restore)
  const [searchClosed,foldSearch]=useState<string[]>([])
  const drag=useRef("")
  const [target,indicate]=useState({id:"",after:false})
  useEffect(()=>{
    save(prev=>{
      const exists=(id:string)=>!!cfg.projects[id]
      if(prev.order.every(exists)&&prev.collapsed.every(exists))return prev
      return {...prev,order:prev.order.filter(exists),collapsed:prev.collapsed.filter(exists)}
    })
  },[cfg.projects])
  useEffect(()=>{try{localStorage.setItem(storageKey,JSON.stringify(view))}catch{}},[view])
  useEffect(()=>{foldSearch([])},[filter])
  const collapsed=filter?searchClosed:view.collapsed
  function fold(ids:string[]){
    if(filter)foldSearch(ids)
    else save(prev=>({...prev,collapsed:ids}))
  }
  function collapse(id:string,hide:boolean){
    fold(hide?[...collapsed,id]:collapsed.filter(key=>key!==id))
  }

  const projects=sortedProjects(cfg,entries,view)
  const workspaces=projects.filter(p=>!p.archived)
  const allClosed=!!workspaces.length&&workspaces.every(p=>collapsed.includes(p.id))
  function move(from:number,to:number){
    if(from===to||!workspaces[from]||!workspaces[to]||workspaces[from].pinned!==workspaces[to].pinned)return
    const order=workspaces.map(w=>w.id)
    order.splice(to,0,...order.splice(from,1))
    save(prev=>({...prev,order}))
  }
  function controls(id:string){
    const index=workspaces.findIndex(p=>p.id===id)
    const draggable=view.sort==="manual"&&!filter&&workspaces.length>1
    function end(){drag.current="";indicate({id:"",after:false})}
    return {
      draggable,
      onDragStart:(e:DragEvent)=>{
        if(!draggable)return
        drag.current=id;e.dataTransfer.setData("application/x-prism-workspace",id);e.dataTransfer.effectAllowed="move"
      },
      onDragEnd:end,
      onKeyDown:(e:KeyboardEvent)=>{
        if(draggable&&e.altKey&&(e.key==="ArrowUp"||e.key==="ArrowDown")){
          e.preventDefault();move(index,index+(e.key==="ArrowUp"?-1:1))
        }
      }
    }
  }
  function destination(id:string){
    const index=workspaces.findIndex(p=>p.id===id)
    const origin=()=>workspaces.findIndex(p=>p.id===drag.current)
    return {
      "data-drop":target.id===id?(target.after?"after":"before"):undefined,
      onDragOver:(e:DragEvent)=>{
        const from=origin()
        if(from<0||from===index||workspaces[from].pinned!==workspaces[index].pinned)return
        e.preventDefault();e.dataTransfer.dropEffect="move"
        if(target.id!==id)indicate({id,after:from<index})
      },
      onDragLeave:(e:DragEvent)=>{if(!e.currentTarget.contains(e.relatedTarget as Node|null))indicate({id:"",after:false})},
      onDrop:(e:DragEvent)=>{if(drag.current){e.preventDefault();move(origin(),index);drag.current="";indicate({id:"",after:false})}}
    }
  }
  const toolbar={sort:view.sort,setSort:(sort:string)=>save(prev=>({...prev,sort})),
    empty:!workspaces.length,allClosed,toggle:()=>fold(allClosed?[]:workspaces.map(p=>p.id))}
  return {projects,workspaces,collapsed,collapse,controls,destination,toolbar}
}

function Action({icon:Icon,label,disabled,run}:{icon:LucideIcon,label:string,disabled?:boolean,run:()=>void}){
  const {events,tooltip}=useTooltip(label)
  return <button className="glyph" type="button" {...events} aria-label={label} disabled={disabled}
    onClick={()=>{events.onPointerLeave();run()}}><Icon/>{tooltip}</button>
}
export function WorkspaceToolbar({sort,setSort,empty,allClosed,toggle,create,locked}:ReturnType<typeof useWorkspaces>["toolbar"]&{create:()=>void,locked:boolean}){
  return <div className="side-label group-title">
    {tr("工作区")}<div className="grow"/>
    <Choice title={tr("工作区排序")} icon={ListFilter} options={sorts()} value={sort} set={setSort}/>
    <Action icon={allClosed?Maximize2:Minimize2} label={allClosed?tr("展开所有项目的会话"):tr("收起所有项目的会话")} disabled={empty} run={toggle}/>
    <Action icon={Plus} label={tr("新建工作区")} disabled={locked} run={create}/>
  </div>
}
