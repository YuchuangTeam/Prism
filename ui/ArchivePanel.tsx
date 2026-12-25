import {tr,deletionWarning} from "./i18n"
import {useState} from "react"
import {ArchiveRestore,Ellipsis,FolderOpen,Trash2} from "lucide-react"
import {rpc,type Config} from "./bridge"
import {ActionMenu,chatRow,type MenuPosition,type MenuProps} from "./HistoryMenu"
import {sortedProjects} from "./WorkspaceList"
import {WorkspaceIcon} from "./WorkspaceFields"
import {SearchField} from "./SearchField"
import {Choice} from "./Choice"
import {ask,reportError} from "./Dialog"
import {english} from "./units"
import "./archive.css"

type Conversation=ReturnType<typeof chatRow>
type Group={id:string,name:string,archived:boolean,rows:Conversation[]}
type Props=Pick<MenuProps,"cfg"|"entries"|"locked"|"change">&{forget:(ids:string[])=>void,reload:()=>Promise<void>,setPending:(value:boolean)=>void}

function countLabel(n:number){
  return english()?n+(n===1?" chat":" chats"):n+" "+tr("个对话")
}
export function ArchivePanel({cfg,entries,locked,change,forget,reload,setPending}:Props){
  const [query,search]=useState("")
  const [filter,select]=useState("*")
  const [menu,show]=useState<MenuPosition&{id:string}>()
  const groups=new Map<string,Group>()
  for(const {id,name,archived} of sortedProjects(cfg,entries))groups.set(id,{id,name,archived,rows:[]})
  for(const entry of entries){
    const id=entry.projectId||""
    const group=groups.get(id)??{id,name:tr("不指定工作区"),archived:false,rows:[]}
    if(!group.archived&&!cfg.labels[entry.id]?.archived)continue
    group.rows.push(chatRow(entry,cfg))
    groups.set(id,group)
  }
  const all=[...groups.values()].filter(g=>g.archived||g.rows.length)
  const options={"*":tr("所有项目"),...Object.fromEntries(all.map(g=>[g.id,g.name]))}
  const current=Object.hasOwn(options,filter)?filter:"*"
  const matches=(name:string)=>name.toLowerCase().includes(query.trim().toLowerCase())
  const visible=all.filter(g=>current==="*"||current===g.id).flatMap(group=>{
    const match=matches(group.name)
    const rows=match?group.rows:group.rows.filter(c=>matches(c.name))
    return match||rows.length?[{group,rows}]:[]
  })
  async function apply(group:Group,action:"delete"|"restore",row?:Conversation){
    show(undefined)
    if(locked)return
    const ids=row?[row.id]:group.rows.map(c=>c.id)
    if(action==="delete"){
      const removeWorkspace=group.archived&&!row
      const ok=await ask({
        title:removeWorkspace?tr("永久删除已归档的工作区？"):row?tr("永久删除对话？"):tr("永久删除这些对话？"),
        description:row?tr("将永久删除「")+row.name+tr("」及其中的聊天记录。此操作无法撤销。"):
          removeWorkspace?tr("将移除工作区及其中的全部对话。源文件夹和原始文件会保留。"):
          tr("只删除此分组内已归档的对话，保留其他对话和工作区。"),
        details:row?undefined:[[tr("工作区"),group.name],[tr("已归档"),countLabel(ids.length)]],
        warning:(row?"":tr("此操作无法撤销。")+" ")+deletionWarning(),confirm:tr("永久删除"),destructive:true
      })
      if(!ok)return
    }
    setPending(true)
    try{
      const config=await rpc<Config>("archive",{projectId:group.id,ids,whole:!row,action})
      change(config)
      if(action==="delete")forget(ids)
      if(group.id===current&&group.rows.length===ids.length&&(!row||!group.archived||action==="restore"))select("*")
    }catch(error){
      await reload().catch(()=>{})
      reportError(error as Error)
    }finally{setPending(false)}
  }
  const disabled=locked
  return <div className="archive-page">
    <div className="archive-head">
      <SearchField label={tr("搜索已归档的对话")} value={query} onChange={search}/>
      <Choice title={tr("筛选项目")} value={current} options={options} set={select}/>
    </div>
    {visible.map(({group,rows})=>{
      const {id,name}=group
      const open=menu?.id===id
      return <section key={id} className="archive-group">
        <header>
          {id?<WorkspaceIcon details={cfg.projects[id]?.details}/>:<FolderOpen/>}
          <span className="grow" title={name}>{name}</span><small>{countLabel(rows.length)}</small>
          {rows.length===group.rows.length&&<button className="glyph" aria-label={tr("批量操作")} title={tr("批量操作")}
            aria-haspopup="menu" aria-expanded={open} disabled={disabled} onClick={e=>{
              const anchor=e.currentTarget,box=anchor.getBoundingClientRect()
              show(open?undefined:{id,anchor,x:box.right-160,y:box.bottom+3})
            }}><Ellipsis/></button>}
          {open&&<ActionMenu menu={menu} close={()=>show(undefined)} label={tr("批量操作")}>
            <button role="menuitem" onClick={()=>apply(group,"restore")}><ArchiveRestore/>{rows.length?tr("全部取消归档"):tr("取消归档")}</button>
            <button role="menuitem" className="danger" onClick={()=>apply(group,"delete")}><Trash2/>{rows.length?tr("全部删除"):tr("删除工作区")}</button>
          </ActionMenu>}
        </header>
        {!!rows.length&&<div className="pref-card">
          {rows.map(row=><div className="archive-row" key={row.id}>
            <div className="grow"><span title={row.name}>{row.name}</span><small>{new Date(row.updated).toLocaleString(
              english()?"en-US":"zh-CN",{year:"numeric",month:"short",day:"numeric",hour:"2-digit",minute:"2-digit"})}</small></div>
            <button className="glyph archive-delete" aria-label={tr("删除对话")} title={tr("删除对话")} disabled={disabled} onClick={()=>apply(group,"delete",row)}><Trash2/></button>
            <button className="plain" disabled={disabled} onClick={()=>apply(group,"restore",row)}><ArchiveRestore/>{tr("取消归档")}</button>
          </div>)}
        </div>}
      </section>
    })}
    {!visible.length&&<p className="pref-empty" role="status">{query.trim()?tr("没有匹配的归档记录"):tr("暂无已归档的对话或工作区")}</p>}
  </div>
}
