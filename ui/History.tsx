import {tr} from "./i18n"
import {Ellipsis,FolderOpen,Pin,Plus} from "lucide-react"
import {chatRow,useHistoryMenu,type MenuProps} from "./HistoryMenu"
import {WorkspaceToolbar,useWorkspaces} from "./WorkspaceList"
import {WorkspaceIcon} from "./WorkspaceFields"
import {ActivityDots} from "./Icons"
import "./history.css"

type Props=MenuProps&{query:string,busy:boolean,waiting?:string,unread:ReadonlySet<string>,select:(id:string)=>void,createWorkspace:()=>Promise<string|undefined>}

export function ChatTitle(props:MenuProps){
  const {cfg,chat,entries}=props
  const {menu,open,popup}=useHistoryMenu(props)
  const project=cfg.projects[chat.projectId||""]
  const entry=entries.find(e=>e.id===chat.id)
  const row=entry&&chatRow(entry,cfg)
  const title=row?.name||(chat.messages.length||chat.goal?chat.title:tr("新对话"))
  const workspace=project?.name||tr("不指定工作区")
  return <>
    <div className="chat-title" onContextMenu={e=>row&&open(e,row,"start")}>
      <span className="project-parent" role="img" aria-label={workspace} title={workspace}>
        {project?<WorkspaceIcon details={project.details}/>:<FolderOpen aria-hidden/>}
      </span>
      <strong title={title}>{title}</strong>
      {row&&<button className="glyph row-menu" title={tr("当前对话菜单")} aria-label={tr("当前对话菜单")}
        aria-haspopup="menu" aria-expanded={!!menu} onClick={e=>open(e,row,"start")}><Ellipsis/></button>}
    </div>
    {popup}
  </>
}

export function History(props:Props){
  const {cfg,entries,chat,query,busy,locked,waiting,create,select}=props
  const filter=query.toLowerCase()
  const {workspaces,collapsed,collapse,toolbar,controls,destination}=useWorkspaces(cfg,entries,filter)
  function reveal(id:string){collapse(id,false)}
  const {menu,open,more,popup}=useHistoryMenu(props,reveal)
  const chats=entries.map(e=>chatRow(e,cfg)).filter(c=>!cfg.projects[c.projectId||""]?.archived)
  const matches=(row:{name:string})=>row.name.toLowerCase().includes(filter)
  const visible=chats.filter(c=>!c.archived)
  const pinned=visible.filter(c=>c.pinned&&matches(c))
  const recent=visible.filter(c=>!c.pinned&&!cfg.projects[c.projectId||""]&&matches(c))
  function conversation(row:typeof chats[number]){
    const active=chat.id===row.id
    const pending=active&&waiting
    const running=active&&busy&&!pending
    const status=pending||(running?tr("生成中"):props.unread.has(row.id)?tr("有未读回复"):undefined)
    return <div key={row.id} className={"row conversation"+(active?" current":"")+(row.id===menu?.id?" menu-open":"")} onContextMenu={e=>open(e,row)}>
      <button title={row.name} aria-description={status} aria-busy={running} onClick={()=>select(row.id)} disabled={locked}>
        <span>{row.name}</span>
        {running?<ActivityDots/>:status&&<span className={"dot "+(pending?"waiting":"unread")} aria-hidden="true" title={status}/>}
      </button>
      {more(row)}
    </div>
  }
  function workspace(row:typeof workspaces[number]){
    const children=visible.filter(c=>!c.pinned&&c.projectId===row.id&&(!filter||matches(row)||matches(c)))
    if(filter&&!matches(row)&&!children.length)return null
    const hide=collapsed.includes(row.id)
    return <section className="workspace-group" key={row.id} {...destination(row.id)}>
      <div className={"row project-row"+(menu?.id===row.id?" menu-open":"")} onContextMenu={e=>open(e,row)}>
        <button title={row.name} aria-expanded={!hide} onClick={()=>collapse(row.id,!hide)} {...controls(row.id)}>
          <WorkspaceIcon details={row.details} closed={hide}/><span>{row.name}</span>{row.pinned&&<Pin/>}
        </button>
        {more(row)}
        <button className="glyph project-add" aria-label={tr("在 {0} 新建对话",row.name)} title={tr("新建对话")} disabled={locked}
          onClick={()=>{collapse(row.id,false);create(row.id)}}><Plus/></button>
      </div>
      {!hide&&<div className="project-chats">
        {children.map(conversation)}
        {!children.length&&<button className="start-project-chat" disabled={locked} onClick={()=>create(row.id)}>{tr("暂无对话")}</button>}
      </div>}
    </section>
  }
  return <>
    <div className="history">
      {pinned.length>0&&<><div className="side-label">{tr("置顶")}</div>{pinned.map(conversation)}</>}
      <WorkspaceToolbar {...toolbar} locked={locked} create={async()=>{
        const id=await props.createWorkspace()
        if(id)reveal(id)
      }}/>
      {workspaces.map(workspace)}
      <div className="side-label">{tr("最近对话")}</div>
      {recent.map(conversation)}
      {!recent.length&&<small>{filter?tr("没有匹配的最近对话"):tr("暂无最近对话")}</small>}
    </div>
    {popup}
  </>
}
