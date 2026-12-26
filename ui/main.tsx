import {ActivityDots,featureIcons} from "./Icons"
import {recordChange,withLegacyChange} from "./ContextChanges"
import {tr,LanguageContext,deletionWarning} from "./i18n"
import {useState,useEffect,useLayoutEffect,useRef,useCallback, type KeyboardEvent} from "react"
import {createRoot} from "react-dom/client"
import {Activity,ArrowDown,ArrowUp,Bookmark,CornerDownLeft,CornerDownRight,LoaderCircle,PanelRight,PanelLeft,Plus,Search,Square,SquarePen,X,PanelLeftClose} from "lucide-react"
import {SidebarModel} from "./SidebarModel"
import {defaultModel,describeInstalled} from "./catalog"
import {downloadModel} from "./download"
import {WorkspacePicker} from "./WorkspacePicker"
import {SearchField} from "./SearchField"
import {RemoteModels} from "./RemoteModels"
import {rpc,effortFor,type Model,type Tuning,modelName,contextSize,fresh,supportedTuning,type AccessMode,type Queued,type Goal,type Entry,type Message,type Chat,type Config,type Status,type Stats,type Step,type FileItem} from "./bridge"
import {ToolsPanel,ModelsPanel,Service,SearchServices,Sources,Catalog,Updates} from "./Panels"
import {PageFrame,General,thresholdTokens,TaskSettings,Appearance,Shortcuts,usePreferences,type Panel} from "./Preferences"
import {ConnectionsPanel,DesktopPanel} from "./DesktopPanels"
import {BrowserPanel} from "./BrowserPanel"
import {CodeReviewHint} from "./ProjectSettings"
import {ProjectPanel} from "./ProjectPanel"
import {VoicePanel,Experiments,speak} from "./Speech"
import {afterRound,goalCommand,goalLimit,GoalBar,GoalChip,changeGoal,enforceRoundLimit,exhausted,type GoalAction} from "./Goal"
import {GoalEditor} from "./GoalEditor"
import {QuestionCard,VoiceInput} from "./QuestionCard"
import {PermissionCard} from "./PermissionCard"
import {Reply} from "./Reply"
import {FileTag} from "./FileTag"
import {AccessPicker,ModelPicker} from "./ComposerMenus"
import {PersonalPanel,ImportPanel} from "./Personalization"
import {Queue,ErrorCard} from "./Queue"
import {useSlash,type Command} from "./Slash"
import {ask,askWorkspace,DialogHost,reportError,useDialogVisible} from "./Dialog"
import {Monitor} from "./Monitor"
import {ChatTitle,History} from "./History"
import {ArchivePanel} from "./ArchivePanel"
import {Summary} from "./Summary"
import {TurnIndex} from "./TurnIndex"
import {useThreadScroll} from "./useThreadScroll"
import {useUnreadReplies} from "./useUnreadReplies"
import {ContextStatus,chatWindow,contextMessages} from "./ContextStatus"
import "./style.css"
import "./workspace.css"
import "./composer.css"

function App(){
  const [prefs,setPrefs]=usePreferences()
  const [reviewScope,chooseReview]=useState<"light"|"deep">()
  const voicePrefs=useRef(prefs)
  useLayoutEffect(()=>{voicePrefs.current=prefs},[prefs])
  const [cfg,setCfg]=useState<Config>()
  const [chat,setChat]=useState<Chat>(()=>fresh())
  const currentChat=useRef(chat)
  useLayoutEffect(()=>{currentChat.current=chat},[chat])
  const chooseDuringTurn=useRef<((model:string,effort:string)=>void)|undefined>(undefined)
  const [switchAfter,setSwitchAfter]=useState("")
  const [entries,setEntries]=useState<Entry[]>([])
  const [draft,setDraft]=useState(""),[files,setFiles]=useState<FileItem[]>([])
  // The chip applies to one draft only. The running goal belongs to the chat.
  const [goalMode,setGoalMode]=useState(false)
  const drafts=useRef(new Map<string,{draft:string,goalMode:boolean,files:FileItem[],unsent?:Chat}>())
  const [busy,setBusy]=useState(false),[reading,setReading]=useState(false)
  const [resume,setResume]=useState<{id:string,context:number}>()
  const [liveContext,setLiveContext]=useState<Stats["context"]>()
  const [queue,setQueue]=useState<Queued[]>([]),pendingMessages=useRef<Queued[]>([])
  const [steering,setSteering]=useState<Queued[]>([])
  const priorityMessage=useRef("")
  const [paused,pause]=useState(false),[editing,editQueued]=useState("")
  const [dismissed,dismiss]=useState(false),[changingMode,changeMode]=useState(false)
  const [compacting,setCompacting]=useState(false)
  const [cleaning,setCleaning]=useState(false)
  const changing=changingMode||compacting||cleaning
  const stopping=useRef(false)
  const steerTurn=useRef<((item:Queued)=>void)|undefined>(undefined)
  const [side,setSide]=useState(prefs.sidebar),[panel,setPanel]=useState<Panel>()
  const [query,setQuery]=useState("")
  const chatSearch=useRef<HTMLInputElement>(null)
  const [summary,setSummary]=useState(false)
  const [wide,setWide]=useState(()=>innerWidth>=1140)
  useEffect(()=>{
    const resize=()=>setWide(innerWidth>=1140)
    window.addEventListener("resize",resize)
    return()=>window.removeEventListener("resize",resize)
  },[])
  const [sources,setSources]=useState<Step[]>([])
  const [status,setStatus]=useState<Status>(),[problem,setProblem]=useState("")
  const [toast,setToast]=useState(""),timer=useRef<number>(0)
  const [pending,setPending]=useState("")
  const [contexts,setContexts]=useState<Record<string,number>>({})
  const [modelTab,setModelTab]=useState("local")
  const [applied,setApplied]=useState<Record<string,Tuning>>(()=>{
    try{return JSON.parse(localStorage.getItem("prism.loaded-options")||"{}")||{}}catch{return {}}
  })
  const [tuning,setTuning]=useState(applied)
  const submitted=useRef<{id:string,fields:Tuning}|undefined>(undefined)
  const [goalEditor,editGoal]=useState<string>()
  const [reviewing,review]=useState(false)
  const goalAction=useRef<GoalAction|undefined>(undefined)
  const dialogVisible=useDialogVisible()
  const [autoCompact,setAutoCompact]=useState(false)
  const tracking=useRef("")
  const edit=useRef<HTMLTextAreaElement>(null)
  const checking=useRef<Promise<void>|null>(null),live=useRef(false)
  const updateCheck=useRef<HTMLButtonElement>(null)
  const [probe,readProbe]=useState(0)
  const [refreshing,setRefreshing]=useState(false)
  const notify=useCallback((message:string)=>{
    setToast(message);clearTimeout(timer.current);timer.current=window.setTimeout(()=>setToast(""),message===tr("已刷新")?1400:5000)
  },[])
  const fail=(error:Error)=>notify(error.message)
  const readStatus=useCallback(async(force=false)=>{
    try{
      const info=await rpc<Status>("status",{force})
      setStatus({...info,models:describeInstalled(info)});setProblem(info.error||"")
      setContexts(prev=>{
        const keep=Object.entries(prev).filter(([id,n])=>info.models.some(m=>m.id===id&&m.context!==n&&m.contexts?.includes(n)))
        return keep.length===Object.keys(prev).length?prev:Object.fromEntries(keep)
      })
      const job=info.jobs.find(j=>j.id===tracking.current)
      if(job&&job.state!=="running"){
        tracking.current="";setPending("")
        const change=submitted.current
        submitted.current=undefined
        if(job.state==="done"&&job.kind==="load"&&change)setApplied(prev=>({...prev,[change.id]:change.fields}))
        if(job.state==="done"&&job.kind==="remove"){
          const withoutRemoved=(prev:Record<string,Tuning>)=>{
            const next={...prev};delete next[job.model];return next
          }
          setTuning(withoutRemoved);setApplied(withoutRemoved)
          setChat(current=>current.model===job.model?{...current,model:"",effort:"default"}:current)
          notify(tr("已移除模型版本"))
        }else if(job.state==="done"&&job.kind==="update"){
          if(!info.controlRestart)notify(tr("更新完成"))
        }else if(job.state==="done"&&job.skippedDraft){
          notify(tr("{0} 下载失败，模型已加载，本次未启用预测草稿。",job.skippedDraft))
        }else notify(job.state==="done"?(job.kind==="load"?tr("模型已就绪"):tr("下载完成")):job.error||tr("操作已停止"))
      }
      if(force&&!info.error)notify(tr("已刷新"))
    }catch(e){setProblem((e as Error).message);if(force)notify((e as Error).message)}
  },[notify])
  useEffect(()=>{try{localStorage.setItem("prism.loaded-options",JSON.stringify(applied))}catch{}},[applied])
  const poll=useCallback(()=>{
    checking.current??=readStatus().finally(()=>{checking.current=null})
    return checking.current
  },[readStatus])
  async function refresh(){
    if(refreshing)return
    setRefreshing(true)
    if(monitor)readProbe(n=>n+1)
    if(page==="update")updateCheck.current?.click()
    try{
      await checking.current
      checking.current=readStatus(true).finally(()=>{checking.current=null})
      await checking.current
    }finally{setRefreshing(false)}
  }
  useEffect(()=>{
    rpc<{settings:Config,chats:Entry[],resume?:{id:string,context:number}}>("init").then(result=>{
      setCfg(result.settings);setEntries(result.chats);setResume(result.resume)
    }).catch(e=>setProblem(e.message))
    poll()
  },[poll])
  const job=status?.jobs.find(j=>j.state==="running")
  const showUpdateProgress=panel==="update"&&job?.kind==="update"
  useEffect(()=>{
    const id=setInterval(poll,showUpdateProgress?750:2500)
    return()=>clearInterval(id)
  },[poll,showUpdateProgress])
  const remotes:Model[]=(cfg?.remotes||[]).map(remote=>({id:remote.id,remote,custom:true,ready:true,
    name:remote.modelId,label:remote.displayName||remote.modelId,displayName:remote.displayName||remote.modelId,
    context:remote.context,contexts:remote.contexts,efforts:remote.efforts,gb:0}))
  const models=[...status?.models||[],...remotes]
  // Wait for both the saved connections and the engine before resolving a startup choice.
  // The answer holds the executing model. The chat holds the user's next choice.
  const executing=busy?chat.messages.at(-1):undefined
  const selected=executing?.modelId||chat.model||(cfg&&(status||problem)?defaultModel(status,models,prefs.lastModel):"")
  const pickerValue=chat.model||selected
  const deferred=!!executing&&(pickerValue!==selected||chat.effort!==executing.effort)
  const model=models.find(m=>m.id===selected)
  const instance=model?.remote?{api:selected,context:model.context}:status?.instances.find(i=>i.model===selected&&i.status==="ready")
  const active=!!pending||!!job||changing
  const restartPrompted=useRef("")
  const restartVersion=status?.controlRestart?status.control:""
  const restart=useCallback(async()=>{
    if(await ask({
      title:tr("重启 Prism？"),description:tr("控制组件 {0} 已安装。重启 Prism 后生效。",restartVersion),
      warning:draft.trim()||files.length||drafts.current.size?tr("重启会清除未发送的草稿和附件。"):undefined,
      cancel:tr("稍后重启"),confirm:tr("立即重启")
    }))await rpc("restart").catch(reportError)
  },[restartVersion,draft,files.length])
  useEffect(()=>{
    if(!restartVersion||restartPrompted.current===restartVersion||active||busy||reading||dialogVisible||goalEditor!==undefined)return
    restartPrompted.current=restartVersion
    void restart()
  },[restartVersion,active,busy,reading,dialogVisible,goalEditor,restart])
  const capacity=instance?.context||contexts[selected]||model?.context
  const contextWindow=chatWindow(capacity,model?.contexts,chat.contextLimit,model?.remote?.defaultContext)
  const currentLimit=contextWindow.limit
  const requestLimit=chat.contextLimit?currentLimit:undefined
  const show=(p:Panel)=>{if(p==="models")setModelTab(selected.startsWith("remote:")?"custom":"local");setPanel(p)}
  const toggle=(p:Panel)=>setPanel(x=>x===p?undefined:p)
  const close=()=>setPanel(undefined)
  const monitor=panel==="monitor"
  const page=panel==="sources"||panel==="search"||panel==="monitor"?undefined:panel
  const request=chat.messages.at(-1)?.parts?.find(p=>p.kind==="tool"&&p.step.state==="asking")
  const approval=busy&&request?.kind==="tool"?request.step:undefined
  useEffect(()=>{if(page!=="security")chooseReview(undefined)},[page])
  const last=chat.messages.at(-1)
  const question=!busy&&last?.role==="assistant"&&!last.questionClosed?last.stats?.question:undefined
  const waiting=!!approval||!!question
  const empty=!chat.messages.length
  const {thread,follow,pinned,bottom,scroll,layout}=useThreadScroll(chat.id,empty,page)
  const {unread,replyFinished,forgetUnread}=useUnreadReplies(chat.id,
    pinned&&!empty&&!page&&!monitor&&!dialogVisible&&goalEditor===undefined)
  function modelEffort(target?:Model){
    if(!target)return "default"
    // Existing chats keep their own setting. An empty chat may resolve its model after startup.
    const level=!empty&&chat.model===target.id?chat.effort:
      executing?.modelId===target.id?executing.effort??"default":prefs.effortByModel?.[target.id]??prefs.effort
    return effortFor(target,level)
  }
  useLayoutEffect(layout,[layout,chat,queue,editing,paused,files,draft,page,summary,side,wide,reviewing])
  useEffect(()=>{if(edit.current){edit.current.style.height="auto";edit.current.style.height=Math.min(160,edit.current.scrollHeight)+"px"}},[draft,!!question])
  useEffect(()=>{
    if(!cfg)return
    for(const [id,{unsent}] of drafts.current){
      if(unsent?.projectId&&!cfg.projects[unsent.projectId])drafts.current.delete(id)
    }
  },[cfg?.projects])
  function visit(next:Chat,outgoing=draft){
    // Before the first send there is no history entry to reopen. Keep its identity only in memory.
    if(outgoing.trim()||files.length||goalMode)drafts.current.set(chat.id,{
      draft:outgoing,goalMode,files,unsent:empty&&!chat.goal?{...chat,model:selected}:undefined
    })
    const restored=drafts.current.get(next.id)
    drafts.current.delete(next.id)
    setDraft(restored?.draft||"");setGoalMode(!!restored?.goalMode);setFiles(restored?.files||[])
    pendingMessages.current=next.queue||[]
    priorityMessage.current=""
    setQueue(pendingMessages.current);pause(!!pendingMessages.current.length)
    editQueued("");dismiss(false)
    if(next.goal?.state==="running")next={...next,goal:{...next.goal,state:"paused",reason:tr("对话已重新打开，点击继续目标可恢复执行。")}}
    editGoal(undefined)
    setChat(withLegacyChange(next));setQuery("");close();follow.current=true;edit.current?.focus()
  }
  function newChat(projectId?:string,outgoing=draft){
    if(live.current||reading||changing)return
    const matches=(c:Chat)=>projectId?c.projectId===projectId:!c.projectId||!cfg?.projects[c.projectId]?.archived
    // A draft leaves the map when restored, so the last matching entry is the most recent.
    let resume:Chat|undefined
    for(const {unsent} of drafts.current.values())if(unsent&&matches(unsent))resume=unsent
    if(empty&&!chat.goal&&(outgoing.trim()||files.length||goalMode)&&matches(chat))resume=chat
    visit(resume??{...fresh(selected),projectId},outgoing)
  }
  function selectWorkspace(projectId?:string){
    if(!empty||live.current)return
    const next={...chat,projectId}
    setChat(next)
    if(next.goal)persist(next)
  }
  async function createWorkspace(){
    if(live.current||reading||changing)return
    const workspace=await askWorkspace()
    if(!workspace)return
    setReading(true)
    try{
      const id=crypto.randomUUID()
      setCfg(await rpc<Config>("organize",{id,kind:"project",action:"create",...workspace}))
      if(empty&&!queue.length){
        selectWorkspace(id)
        setQuery("");close();edit.current?.focus()
      }else newChat(id)
      return id
    }catch(error){reportError(error as Error)}
    finally{setReading(false)}
  }
  async function select(id:string){
    if(live.current||reading||cleaning)return
    setReading(true)
    try{const record=await rpc<Chat>("read",{id})
      for(const m of record.messages)if(m.working){m.working=false;m.error=tr("上次回答已中断。")}
      if(!live.current)visitCurrent.current(record)
    }catch(e){fail(e as Error)}finally{setReading(false)}
  }
  function remember(c:Chat){
    setEntries(old=>[{id:c.id,title:c.title,updated:c.updated,projectId:c.projectId},...old.filter(x=>x.id!==c.id)])
  }
  const visitCurrent=useRef(visit)
  useLayoutEffect(()=>{visitCurrent.current=visit})
  const branch=useCallback(async(index:number)=>{
    if(live.current)return
    setReading(true)
    try{
      const result=await rpc<{chat:Chat,settings:Config}>("branch",{id:chat.id,index})
      setCfg(result.settings);remember(result.chat);visitCurrent.current(result.chat)
    }catch(e){fail(e as Error)}
    finally{setReading(false)}
  },[chat.id])
  function saveChat(c:Chat){
    return rpc("save",{...c,queue:pendingMessages.current}).then(()=>remember(c))
  }
  function persist(c:Chat){void saveChat(c).catch(fail)}
  function changeQueue(items:Queued[],save=true){
    pendingMessages.current=items
    setQueue(items)
    if(save)persist(chat)
  }
  async function setAccess(mode:AccessMode,defaults=false){
    if(changing||reading)return
    changeMode(true)
    try{setCfg(await rpc<Config>(defaults?"defaultAccess":"access",defaults?{mode}:{id:chat.id,mode}))}
    catch(e){fail(e as Error)}
    finally{changeMode(false)}
  }
  async function choose(model:string,setting?:string){
    const target=models.find(m=>m.id===model)
    if(target?.remote&&pickerValue!==model&&selected!==model&&!empty&&!await ask({title:tr("切换到自定义模型？"),
      description:tr("继续对话时，历史消息、附件和工具结果会发送到 {0}。",target.remote.baseUrl),confirm:tr("切换模型")}))return
    // Confirming a remote provider may outlast this stream. Apply the choice
    // to the latest snapshot without restoring stale messages or tool state.
    const latest=currentChat.current
    if(latest.id!==chat.id)return
    const effort=setting===undefined?modelEffort(target):effortFor(target,setting)
    if(target?.ready)setPrefs({
      lastModel:model,
      ...(setting===undefined?{}:{effortByModel:{...prefs.effortByModel,[model]:effort}})
    })
    if(chooseDuringTurn.current){
      chooseDuringTurn.current(model,effort)
      setSwitchAfter(target?.ready&&!target.remote&&model!==selected?model:"")
      return
    }
    const next={...latest,model,effort}
    setChat(next)
    if(latest.messages.length||latest.goal)persist(next)
  }
  function forgetChats(ids:string[]){
    forgetUnread(ids)
    const removed=new Set(ids)
    if(removed.has(chat.id))visit(fresh(selected))
    setSources([])
    setQuery("")
    for(const id of removed)drafts.current.delete(id)
    setEntries(old=>old.filter(x=>!removed.has(x.id)))
    void poll()
  }
  async function remove(item:Entry){
    if(busy||!await ask({
      title:tr("永久删除对话？"),description:tr("将永久删除「")+item.title+tr("」及其中的聊天记录。此操作无法撤销。"),
      warning:deletionWarning(),confirm:tr("永久删除"),destructive:true
    }))return
    setCleaning(true)
    try{
      setCfg(await rpc<Config>("delete",{id:item.id}))
      forgetChats([item.id])
    }catch(e){fail(e as Error)}finally{setCleaning(false)}
  }
  // A one-shot request supplied by the updater. Never replace another instance.
  useEffect(()=>{
    if(!resume||!cfg||!status||problem||!status.models.length)return
    setResume(undefined)
    if(active||busy||status.instances.length||!status.models.some(m=>m.id===resume.id&&m.ready))return
    void act("load",resume)
  },[resume,cfg,status,problem,active,busy])
  // An unloaded local model uses the normal switch confirmation, only once
  // the current answer, tool calls and any goal review have finished.
  useEffect(()=>{
    if(!switchAfter||busy||live.current||active||reading||dialogVisible)return
    setSwitchAfter("")
    if(switchAfter===selected&&!instance&&model?.ready)void act("load",{id:selected})
  },[switchAfter,busy,active,reading,dialogVisible,selected,instance,model])
  async function act(method:string,params:any={}){
    if((active&&method!=="cancelJob")||busy)return
    if(method==="load"){
      const target=status?.models.find(m=>m.id===params.id)
      const context=params.context||contexts[params.id]||target?.context
      const running=status?.instances.find(i=>i.model===params.id&&i.status==="ready")
      const action=running?tr("重新加载"):tr("切换模型")
      if(status?.instances.length&&!await ask({
        title:tr("{0}？",action),description:tr("将先释放当前实例，期间本地 API 暂时无法生成回答。"),
        details:[[tr("模型"),target?.displayName||modelName(target,params.id)],[tr("版本"),target?.version||params.id],
          [tr("对话上下文"),(running?.context?contextSize(running.context)+" → ":"")+(context?contextSize(context):tr("默认"))]],
        confirm:action
      }))return
      params={...params,context,tuning:supportedTuning(target,tuning[params.id])}
    }
    if(method==="unload"){
      const running=status?.instances.find(i=>i.id===params.id)?.model
      const name=modelName(status?.models.find(m=>m.id===running),running||tr("当前模型"))
      if(!await ask({title:tr("卸载模型？"),description:tr("将停止「")+name+tr("」并释放显存，模型文件保留在磁盘上。"),confirm:tr("卸载模型")}))return
    }
    if(method==="load")choose(params.id)
    setPending(method==="install"?"install:"+params.id:method==="removeModel"?method:params.id||method)
    try{
      const result=method==="install"?await downloadModel(params):await rpc<{id?:string}>(method,{...params,expected:status?.instances.map(i=>i.id)||[]})
      submitted.current=method==="load"?{id:params.id,fields:params.tuning||{}}:undefined
      tracking.current=result?.id||""
      if(!tracking.current)setPending("")
      await poll()
    }catch(e){setPending("");fail(e as Error);poll()}
  }
  function add(paste=false){
    if(reading)return
    setReading(true)
    rpc<FileItem[]|FileItem>(paste?"paste":"attach",paste?{}:{projectId:chat.projectId}).then(r=>{
      const next=[...files,...(Array.isArray(r)?r:[r])]
      if(next.length>8)notify(tr("一次最多添加 8 个附件。"))
      else setFiles(next)
    }).catch(fail).finally(()=>setReading(false))
  }
  function restoreContext(){
    if(active||busy||!chat.summary)return
    const next=recordChange(chat,undefined,{kind:"restored",count:chat.summary.count,at:Date.now()})
    setChat(next);persist(next);notify(tr("后续对话将使用完整记录"))
  }
  async function compactContext(){
    const count=chat.messages.length-2
    if(live.current||!instance||reading||active||queue.length||count<=(chat.summary?.count??0))return
    if(!await ask({title:tr("压缩上下文？"),description:tr("当前模型会把前")+" "+count/2+" "+tr("轮对话整理成摘要，保留最近一轮原文。聊天记录仍可查看，也可以恢复完整上下文。"),confirm:tr("压缩")}))return
    if(live.current)return
    live.current=true;setCompacting(true)
    try{
      const messages=contextMessages(chat.messages.slice(0,count),chat.summary)
      const {summary}=await rpc<{summary:string}>("compact",{chatId:chat.id,model:instance.api,remoteId:model?.remote?.id,contextLimit:requestLimit,messages})
      if(!summary?.trim())throw new Error(tr("摘要为空，已保留原上下文。"))
      const next=recordChange(chat,{count,text:summary,messageIndex:chat.messages.length-1},{kind:"manual",count,at:Date.now()})
      setChat(next);persist(next);notify(tr("已压缩前")+" "+count/2+" "+tr("轮对话"))
    }catch(e){fail(e as Error)}
    finally{live.current=false;setCompacting(false)}
  }
  async function run(history:Message[],queued=false,goal=chat.goal){
    if(live.current||!cfg||!instance||reading||active)return
    live.current=true;setBusy(true);dismiss(false);stopping.current=false;goalAction.current=undefined;pause(false)
    if(!queued)follow.current=true
    const started=performance.now()
    const effort=modelEffort(model)
    const answer:Message={role:"assistant",text:"",model:modelName(model,selected),modelId:selected,effort,parts:[],working:true}
    // A retry replaces the reply, but its previous context changes still apply.
    const replaced=chat.messages[history.length]
    const previous=replaced?.contextChanges
    answer.parts=replaced?.parts?.filter(p=>p.kind==="steer")??[]
    if(previous)answer.contextChanges=previous.map(change=>({...change,part:0}))
    const title=chat.messages.length?chat.title:history[0].text.slice(0,36).replace(/\s+/g," ")
    if(goal?.state==="running")goal={...goal,startedAt:Date.now(),messageIndex:goal.messageIndex??history.length-1,revised:undefined}
    const req={...chat,goal,queue:undefined,model:selected,effort,title,updated:Date.now()}
    const turnId=crypto.randomUUID()
    const sending=new Map<string,Queued>()
    let ready=false
    function steer(item:Queued){
      // Keep it queued until the active request acknowledges it. Messages
      // arriving after the final answer have priority on the next turn.
      rpc<boolean>("steer",{...item,turnId,chatId:req.id}).catch(fail)
    }
    steerTurn.current=item=>{
      if(sending.has(item.id))return
      sending.set(item.id,item)
      follow.current=true
      setSteering([...sending.values()])
      changeQueue([...sending.values(),...pendingMessages.current.filter(x=>!sending.has(x.id))],false)
      render(true)
      if(ready)steer(item)
    }
    let paint=0,lastSave=Date.now()
    function render(save=false){
      const next={...req,messages:[...history,{...answer,parts:answer.parts!.slice()}]}
      setChat(next)
      if(save||Date.now()-lastSave>3500){persist(next);lastSave=Date.now()}
      return next
    }
    chooseDuringTurn.current=(id,level)=>{
      req.model=id
      req.effort=level
      render(true)
    }
    // The stream and the final RPC result carry the same absolute round number.
    // Commit it once, before verification, and keep it on pause or interruption.
    function completeRound(round:number|undefined){
      if(goal?.state!=="running"||round!==goal.rounds+1||req.goal?.rounds!==goal.rounds)return
      req.goal={...goal,rounds:round}
      const final=answer.parts!.at(-1)
      if(final?.kind==="text")answer.text=final.text
      answer.working=false
      render(true)
    }
    try{
      // The native tools use the saved workspace binding, including on the first turn.
      await saveChat(render())
      if(stopping.current){answer.stopped=true;return}
      const response=rpc<Stats>("chat",{chatId:chat.id,turnId,model:instance.api,remoteId:model?.remote?.id,
        effort,contextLimit:requestLimit,summaryCount:chat.summary?.count,
        goal:goal?.state==="running"||goal?.state==="saved"?goal:undefined,
        compression:{enabled:prefs.autoCompact,thresholdRatio:prefs.threshold/100},
        messages:contextMessages(history,chat.summary,answer)},event=>{
        const parts=answer.parts!
        if(event.kind==="steered"){
          const item=sending.get(event.value)
          if(!item)return
          sending.delete(item.id)
          setSteering([...sending.values()])
          if(priorityMessage.current===item.id)priorityMessage.current=""
          changeQueue(pendingMessages.current.filter(x=>x.id!==item.id),false)
          parts.push({kind:"steer",message:item})
          render(true)
          return
        }
        if(event.kind==="goalRoundCompleted"){completeRound(event.value);return}
        if(event.kind==="reviewing"){review(event.value);return}
        if(event.kind==="compressing"){setAutoCompact(event.value);return}
        if(event.kind==="summarized"){
          const {count,text,input,threshold,estimated}=event.value
          if(count<=(req.summary?.count??0)||!text.trim())return
          req.summary={count,text,messageIndex:history.length}
          answer.contextChanges=[...answer.contextChanges??[],{kind:"automatic",count,input,threshold,estimated,at:Date.now(),part:parts.length}]
          setLiveContext(undefined);render(true);return
        }
        if(event.kind==="context"){setLiveContext(event.value);return}
        if(event.kind==="settings"){setCfg(event.value);return}
        if(event.kind==="tool"){
          const index=parts.findIndex(p=>p.kind==="tool"&&p.step.id===event.value.id)
          const p={kind:"tool" as const,step:event.value}
          if(index>=0)parts[index]=p;else parts.push(p)
          render();return
        }
        const {turn,text,reason}=event.value
        const last=parts.at(-1)
        if(last?.kind==="text"&&last.turn===turn)parts[parts.length-1]={...last,text:last.text+text,reason:last.reason+reason}
        else parts.push({kind:"text",turn,text,reason})
        answer.text+=text
        if(!paint)paint=requestAnimationFrame(()=>{paint=0;render()})
      })
      ready=true
      for(const item of sending.values())steer(item)
      answer.stats=await response
      answer.stats.summaryCount=req.summary?.count
      completeRound(answer.stats.completedRound)
    }catch(e){
      if(stopping.current)answer.stopped=answer.working
      else {answer.error=(e as Error).message||tr("发生了意外错误，请重试。");pause(true)}
    }finally{
      steerTurn.current=undefined
      setSteering([])
      answer.elapsedMs=Math.round(performance.now()-started)
      answer.completedAt=Date.now()
      cancelAnimationFrame(paint)
      const lastPart=answer.parts!.at(-1)
      if(!answer.error&&!answer.stopped&&lastPart?.kind==="text"&&lastPart.text.trim())answer.text=lastPart.text
      answer.working=false
      if(goal?.state==="running"){
        const finished={...goal,startedAt:undefined,elapsedMs:(goal.elapsedMs||0)+answer.elapsedMs,rounds:req.goal!.rounds}
        const next=afterRound(finished,answer,history)
        // A control click can race with the model's last delta or the final save.
        // Apply it to this round before the scheduler is allowed to run again.
        let applied:GoalAction|undefined
        try{
          do{
            applied=goalAction.current
            req.goal=enforceRoundLimit(applied?changeGoal(finished,applied):next)
            if(answer.stats?.question)answer.questionClosed=req.goal?.state!=="waiting"
            pause(req.goal?.state!=="running"&&req.goal?.state!=="complete")
            await saveChat(render())
          }while(goalAction.current!==applied)
        }catch(e){
          const reason=(e as Error).message
          if(req.goal)req.goal={...req.goal,state:"paused",reason}
          render();pause(true);fail(e as Error)
        }
      }else render(true)
      review(false)
      if(!stopping.current&&!answer.stopped&&!answer.error&&!answer.stats?.question&&
        req.goal?.state!=="running"&&answer.text.trim())replyFinished(req.id)
      if(voicePrefs.current.autoSpeak&&answer.text&&!answer.error&&!answer.stopped)void speak(chat.id+"-"+history.length,answer.text,voicePrefs.current)
      chooseDuringTurn.current=undefined
      stopping.current=false;live.current=false;setBusy(false);setAutoCompact(false);setLiveContext(undefined)
    }
  }
  function stop(){
    if(!live.current||stopping.current)return
    if(chat.goal?.state==="running")goalAction.current??="paused"
    pause(true)
    stopping.current=true
    rpc("stop").catch(e=>{stopping.current=false;pause(true);fail(e)})
  }
  function interrupt(item:string|Queued){
    const pending=pendingMessages.current
    const target=typeof item==="string"?pending.find(x=>x.id===item):item
    if(!target)return
    priorityMessage.current=target.id
    dismiss(false);pause(false)
    if(steerTurn.current&&!stopping.current)steerTurn.current(target)
    else changeQueue([target,...pending.filter(x=>x.id!==target.id)])
  }
  // Drain a single item only after the previous request released the native agent.
  useEffect(()=>{
    if(goalEditor!==undefined||dialogVisible||question||!queue.length||queue!==pendingMessages.current||live.current||busy||paused||!cfg||!instance||active||reading)return
    if(editing&&queue[0].id!==priorityMessage.current)return
    const [{text,files},...rest]=queue
    priorityMessage.current=""
    changeQueue(rest,false)
    void run([...chat.messages,{role:"user",text,files}],true)
  },[queue,busy,paused,editing,cfg,instance,active,reading,chat,question,goalEditor,dialogVisible])

  function updateGoal(goal?:Goal,closeQuestion?:boolean){
    const messages=closeQuestion===undefined||!last?.stats?.question?chat.messages:
      [...chat.messages.slice(0,-1),{...last,questionClosed:closeQuestion}]
    const title=empty?(goal?.text.slice(0,36).replace(/\s+/g," ")||tr("新对话")):chat.title
    const next={...chat,title,model:selected,goal,messages,updated:Date.now()}
    setChat(next);persist(next)
  }
  function startGoal(goal:Goal){
    if(live.current||active||reading||!cfg)return
    if(exhausted(goal))return
    if(goal.messageIndex!==undefined&&!goal.revised&&last?.stats?.question&&last.questionClosed){
      updateGoal({...goal,state:"waiting",reason:undefined},false)
      return
    }
    if(!instance){
      if(!model?.ready)show("models");else void act("load",{id:selected})
      return
    }
    const next={...goal,state:"running" as const,reason:undefined}
    const round=goal.rounds+1
    const first=round===1&&goal.messageIndex===undefined
    const message:Message=first?{role:"user",text:goal.text,files}:
      {role:"user",text:goal.revised?tr("目标已更新，请按新目标继续推进。")+"\n"+goal.text:tr("接着上轮未完成的部分继续推进目标。"),goalRound:round}
    if(first)setFiles([])
    void run([...chat.messages,message],false,next)
  }
  async function resumeGoal(goal:Goal){
    if(!exhausted(goal)){startGoal(goal);return}
    if(!instance){if(!model?.ready)show("models");else void act("load",{id:selected});return}
    const batch=goal.roundBatch||goal.maxRounds!
    if(await ask({title:tr("追加执行轮次？"),description:tr("已执行 {0} 轮。仅为本目标再增加 {1} 轮，完成后提前停止。",goal.rounds,batch),confirm:tr("继续目标")}))
      startGoal({...goal,maxRounds:goal.rounds+batch,roundBatch:batch})
  }
  function controlGoal(action:GoalAction){
    if(!chat.goal)return
    if(live.current){
      if(chat.goal.state==="running"){goalAction.current=action;stop()}
      return
    }
    updateGoal(changeGoal(chat.goal,action),question&&chat.goal.state==="waiting"?true:undefined)
  }
  const latestGoalControl=useRef(controlGoal)
  useLayoutEffect(()=>{latestGoalControl.current=controlGoal})
  async function requestGoalAction(action:GoalAction){
    if(action==="delete"&&!await ask({title:tr("删除目标？"),description:tr("停止推进并移除此目标。聊天记录和已加载的模型会保留。"),
      confirm:tr("删除"),destructive:true}))return
    latestGoalControl.current(action)
  }
  function submitAnswer(text:string){
    if(!question||!text.trim()||live.current||active||reading)return
    if(!instance){show("models");return}
    const goal=chat.goal?.state==="waiting"?{...chat.goal,state:"running" as const}:chat.goal
    void run([...chat.messages,{role:"user",text}],false,goal)
  }
  // Schedule one more round only after the previous result was saved. Queued user input goes first.
  useEffect(()=>{
    if(chat.goal?.state!=="running"||switchAfter||busy||live.current||question||queue.length||editing||reading||active||!cfg||goalEditor!==undefined||dialogVisible)return
    if(!instance){
      updateGoal({...chat.goal,state:"paused",reason:tr("模型未就绪，加载后可继续。")})
      return
    }
    const timer=window.setTimeout(()=>{
      if(!pendingMessages.current.length&&!live.current)startGoal(chat.goal!)
    },650)
    return()=>window.clearTimeout(timer)
  },[chat,busy,switchAfter,question,queue,editing,reading,active,cfg,instance?.api,goalEditor,dialogVisible])
  const canComposeGoal=!busy&&!question&&!queue.length&&chat.goal?.state!=="running"&&!reading&&!changing
  function activateGoal(value=""){
    if(!canComposeGoal){notify(tr("请先完成当前操作。"));return}
    setGoalMode(true);setDraft(value)
    edit.current?.focus()
  }
  function removeGoalMode(){
    setGoalMode(false)
    edit.current?.focus()
  }
  function changeDraft(value:string){
    const goal=!goalMode&&canComposeGoal?goalCommand(value):undefined
    if(goal!==undefined){
      slash.dismiss()
      activateGoal(goal)
      return
    }
    // A space typed just after the command should leave the hint visible.
    setDraft(goalMode&&!draft?value.trimStart():value)
    if(!goalMode)slash.change()
  }
  function clearDraft(){
    setDraft("");setGoalMode(false);drafts.current.delete(chat.id)
    requestAnimationFrame(()=>edit.current?.focus())
  }
  function closeGoal(){editGoal(undefined);requestAnimationFrame(()=>edit.current?.focus())}
  const goalTooLong=goalMode&&draft.trim().length>goalLimit
  const typed=!!draft.trim()||(!goalMode&&files.length>0)
  const enqueuing=!question&&(busy||!!queue.length)
  const interject=busy&&prefs.duringRun==="interrupt"
  function saveGoalDraft(){
    if(!goalMode||!canComposeGoal||!cfg||!typed||goalTooLong)return
    updateGoal({state:"saved",text:draft.trim(),rounds:0,maxRounds:prefs.goalRounds})
    clearDraft()
  }
  function submit(){
    if(reading||!cfg||changing)return
    const command=goalMode?undefined:goalCommand(draft)
    if(command!==undefined){activateGoal(command);return}
    if(goalMode&&(!canComposeGoal||!typed||goalTooLong))return
    if(!instance&&!busy){
      if(!model||!model.ready)show("models");else act("load",{id:selected})
      return
    }
    if(!typed||(!busy&&active))return
    const text=draft.trim()||tr("请分析附件。")
    if(enqueuing){
      const item={id:crypto.randomUUID(),text,files}
      if(interject)interrupt(item)
      else changeQueue([...pendingMessages.current,item])
    }else {
      const goal:Goal|undefined=goalMode?{text,state:"running",rounds:0,maxRounds:prefs.goalRounds}:
        question&&chat.goal?.state==="waiting"?{...chat.goal,state:"running"}:chat.goal
      void run([...chat.messages,{role:"user",text,files}],false,goal)
    }
    setFiles([]);clearDraft()
  }
  function retry(){
    if(busy||reading||active)return
    if(!instance){show("models");return}
    pause(false)
    void run(chat.messages.slice(0,-1))
  }
  useEffect(()=>{
    function key(e:globalThis.KeyboardEvent){
      if(e.isComposing||document.querySelector("dialog[open]"))return
      if(e.ctrlKey&&e.key.toLowerCase()==="r"){
        e.preventDefault()
        if(!e.repeat&&!e.isComposing)void refresh()
        return
      }
      if(page){
        if(e.key==="Escape"&&!e.isComposing)close()
        if(e.ctrlKey&&e.key==="n")e.preventDefault()
        return
      }
      if(e.key==="Escape"){if(panel)close();else if(compacting)rpc("stop").catch(fail);else if(busy)stop()}
      if(e.ctrlKey&&e.key==="n"){e.preventDefault();newChat()}
      if(e.ctrlKey&&e.key==="f"){
        e.preventDefault()
        setSide(true);show("search")
        chatSearch.current?.focus()
        chatSearch.current?.select()
      }
    }
    function tray(e:Event){
      if(document.querySelector("dialog[open]"))return
      if((e as CustomEvent).detail==="settings")show("settings")
      else if(live.current||reading||changing)notify(tr("请先完成当前操作，再新建对话。"))
      else newChat()
    }
    window.addEventListener("keydown",key)
    window.addEventListener("prism:tray",tray)
    return()=>{window.removeEventListener("keydown",key);window.removeEventListener("prism:tray",tray)}
  })
  function command(id:Command){
    if(id==="goal"){activateGoal();return}
    setDraft("")
    switch(id){
      case "new":newChat(undefined,"");break
      case "search":setSide(true);show("search");break
      case "attach":add();break
      case "model":case "permission":
        edit.current?.closest(".composer")?.querySelector<HTMLButtonElement>(id==="permission"?".access":".pick")?.click()
        break
    }
  }
  const slash=useSlash(edit,goalMode?"":draft,busy,command,canComposeGoal)
  const onEnter=(e:KeyboardEvent<HTMLTextAreaElement>)=>{
    if(slash.key(e))return
    if(goalMode&&!e.nativeEvent.isComposing){
      if(e.key==="Escape"||(!draft&&e.key==="Backspace")){
        e.preventDefault();e.stopPropagation();removeGoalMode();return
      }
      if(e.ctrlKey&&e.key.toLowerCase()==="s"){e.preventDefault();if(!e.repeat)saveGoalDraft();return}
    }
    if(e.key==="Enter"&&!e.shiftKey&&!e.nativeEvent.isComposing&&(prefs.send==="enter"||e.ctrlKey)){e.preventDefault();if(!e.repeat)submit()}
  }
  const ready=!!instance
  const error=!dismissed&&!busy&&last?.role==="assistant"?last.error:undefined
  const action=!ready&&!busy?tr("加载模型"):goalMode?tr("发送目标"):interject?tr("立即插话"):enqueuing?tr("加入队列"):tr("发送")
  const placeholder=goalMode?tr("为更好地达成目标，建议使用高档位的模型。"):
    interject?tr("输入消息立即插话，或 / 查看命令"):busy?tr("输入消息排队，或 / 查看命令"):
    empty?tr("提问、分析文件，或 / 查看命令"):tr("继续提问，或 / 查看命令")
  const props={cfg:cfg!,chatId:chat.id,update:setCfg,open:show,notify,busy}
  const historyProps=cfg&&{cfg,entries,chat,locked:busy||reading||changing,change:setCfg,
    create:(projectId?:string)=>projectId?newChat(projectId):visit(fresh(selected)),remove}
  const extra=panel==="sources"||(!panel&&summary)
  const closeRight=()=>{close();setSummary(false)}
  const showSources=useCallback((steps:Step[])=>{setSources(steps);setPanel("sources")},[])
  const showTools=useCallback(()=>setPanel("tools"),[])
  const compose=<div className="composer-wrap">
    {autoCompact&&<div className="job"><LoaderCircle className="spin"/>{tr("正在自动压缩早期对话…")}</div>}
    {compacting&&<div className="job"><LoaderCircle className="spin"/><span>{tr("正在压缩早期对话…")}</span><button onClick={()=>rpc("stop").catch(fail)}>{tr("取消")}</button></div>}
    {error&&<ErrorCard message={error} dismiss={()=>dismiss(true)} retry={retry} disabled={active||reading}/>}
    <Queue items={queue.filter(x=>!steering.includes(x))} update={items=>changeQueue([...steering,...items])}
      interrupt={interrupt} editing={editing} edit={editQueued} paused={paused&&!busy}
      resume={()=>{if(!instance){show("models");return}pause(false);dismiss(true)}}/>
    {cfg&&!busy&&!question&&!goalMode&&last?.role==="assistant"&&!last.error&&!last.stopped&&chat.goal?.state!=="running"&&
      <CodeReviewHint key={chat.id+chat.messages.length} text={last.text} prefs={prefs} model={!model?.remote?instance?.api:undefined}
        workspace={!!cfg.projects[chat.projectId||""]?.details?.folders.length} open={scope=>{chooseReview(scope);show("security")}}/>}
    {chat.goal&&!goalMode&&<GoalBar goal={chat.goal} reviewing={reviewing} ready={ready} disabled={reading||changing||busy&&chat.goal.state!=="running"||!!job}
      edit={()=>editGoal(chat.goal!.text)} start={()=>resumeGoal(chat.goal!)} control={requestGoalAction}/>}
    {question&&<QuestionCard key={chat.id+chat.messages.length} question={question} answer={submitAnswer} disabled={active||reading}
      close={()=>updateGoal(chat.goal?.state==="waiting"?{...chat.goal,state:"paused"}:chat.goal,true)}/>}
    {approval&&<PermissionCard key={approval.token} step={approval} settings={showTools}/>}
    <div className={"composer"+(question&&!files.length?" answering":"")}>
      {slash.popup}
      {files.length>0&&<div className="files draft-files">{files.map((f,i)=>
        <div key={i} className="draft-file">
          <FileTag file={f}/>
          <button type="button" className="remove-file" title={tr("移除附件")} aria-label={tr("移除附件")+" "+f.name} disabled={reading}
            onClick={()=>setFiles(items=>items.filter((_,j)=>i!==j))}><X/></button>
        </div>
      )}</div>}
      <textarea rows={1} autoComplete="off" spellCheck={false} aria-label={tr("消息")} value={draft} {...slash.props} onBlur={slash.dismiss}
        onChange={e=>(e.nativeEvent as InputEvent).isComposing?setDraft(e.target.value):changeDraft(e.target.value)}
        onCompositionEnd={e=>changeDraft(e.currentTarget.value)}
        ref={edit} placeholder={placeholder}
        onKeyDown={onEnter} onPaste={e=>{if([...e.clipboardData.items].some(i=>i.type.startsWith("image/"))){e.preventDefault();add(true)}}}/>
      {goalTooLong&&<div className="goal-limit" role="alert">{tr("目标最多 {0} 个字符，当前 {1} 个。",goalLimit,draft.trim().length)}</div>}
      <div className="controls">
        <button className="glyph" disabled={reading} title={tr("添加文件或图片")} aria-label={tr("添加附件")} onClick={()=>add()}>{reading?<LoaderCircle className="spin"/>:<Plus/>}</button>
        <AccessPicker value={cfg?.access[chat.id]??cfg?.defaultAccess??"full"} disabled={!cfg||reading||changing} onChange={setAccess}/>
        {goalMode&&<GoalChip remove={removeGoalMode}/>}
        <div className="grow"/>
        <ModelPicker models={models} manage={()=>{setModelTab("custom");setPanel("models")}} status={status} contexts={contexts} value={pickerValue} deferred={deferred} modelEffort={modelEffort} disabled={active||reading} choose={choose}/>
        {question&&!files.length&&<VoiceInput input={edit}/>}
        {goalMode&&typed&&<button className="goal-bookmark" title={tr("仅保存")+" (Ctrl+S)"} aria-label={tr("仅保存")}
          disabled={!cfg||!canComposeGoal||goalTooLong} onClick={saveGoalDraft}><Bookmark/><span>{tr("仅保存")}</span></button>}
        {(!busy||typed)&&<button className="send" title={goalMode&&ready?tr("发送目标并持续推进，远程模型可能产生费用。"):action} aria-label={action}
          disabled={!cfg||reading||changing||goalTooLong||(goalMode&&(!canComposeGoal||!typed))||(!busy&&(active||(!status&&!model?.remote)||(ready&&!typed)))} onClick={submit}>
          {active&&!busy?<LoaderCircle className="spin"/>:!ready&&!busy&&model?<><span>{tr("加载")}</span><ArrowUp/></>:interject?<CornerDownLeft/>:enqueuing?<CornerDownRight/>:<ArrowUp/>}
        </button>}
        {busy&&<button className="send stop" title={tr("停止回答并暂停队列")} aria-label={tr("停止回答")} onClick={()=>stop()}><Square fill="currentColor"/></button>}
      </div>
    </div>
    <ContextStatus key={chat.id+selected} chat={chat} model={selected} liveContext={liveContext}
      workspace={<WorkspacePicker cfg={cfg} entries={entries} value={chat.projectId} create={createWorkspace}
        editable={empty&&!busy&&!reading&&!changing&&!queue.length&&!page&&!monitor}
        select={selectWorkspace}/>}
      threshold={prefs.autoCompact&&currentLimit?thresholdTokens(prefs,currentLimit):0}
      window={contextWindow} remote={!!model?.remote} setLimit={contextLimit=>{
        if(live.current)return
        const next={...chat,contextLimit}
        setChat(next)
        if(!empty||chat.goal)persist(next)
      }}
      disabled={busy||active||reading||!!queue.length} compacting={compacting} compact={instance?compactContext:()=>show("models")}
      restore={restoreContext}/>
  </div>
  const compact=!side||(extra&&!wide)
  const progress=<>
    {problem&&<button className="warning" onClick={poll}>{problem} {tr("· 重试")}</button>}
    {job&&!showUpdateProgress&&<div className="job"><LoaderCircle className="spin"/><span>{job.kind==="remove"?tr("正在移除模型…"):job.summary}</span>{job.kind!=="update"&&job.kind!=="remove"&&<button onClick={()=>act("cancelJob",{id:job.id})}>{tr("取消")}</button>}</div>}
  </>
  return <LanguageContext.Provider value={prefs.language}>
    <div inert={!!page||cleaning} className={"app "+(page?"away ":"")+(prefs.statistics?"":"hide-stats ")+(extra?"with-panel ":"")+(side?"side-open":"")}>
    {side&&<nav className="sidebar" aria-label={tr("主导航")}>
      <div className="sidebar-title"><img className="mark" src="Mark.png" alt=""/><b>Prism</b><div className="grow"/>
        <button aria-label={tr("搜索对话")} aria-expanded={panel==="search"} title={tr("搜索对话 (Ctrl+F)")} className="glyph" onClick={()=>{setQuery("");toggle("search")}}><Search/></button>
        <button aria-label={tr("折叠侧栏")} title={tr("折叠侧栏")} className="glyph" onClick={()=>setSide(false)}><PanelLeftClose/></button></div>
      {panel==="search"&&<SearchField autoFocus ref={chatSearch} label={tr("搜索对话标题")} value={query} onChange={setQuery}/>}
      <button className="new nav-link" onClick={()=>newChat()} disabled={busy||reading}><SquarePen/>{tr("新对话")}<kbd>Ctrl N</kbd></button>
      {historyProps?<History {...historyProps} createWorkspace={createWorkspace} query={panel==="search"?query:""}
        busy={busy||compacting||chat.goal?.state==="running"} waiting={approval?tr("等待授权"):question?tr("等待回答"):undefined}
        unread={unread} select={select}/>:<div className="grow"/>}
      <footer className="sidebar-footer">
        <SidebarModel selected={selected} model={model} status={status} pending={pending} ready={ready} open={()=>show("models")}/>
        <button className="glyph" title={tr("监控")} aria-label={tr("监控")} aria-pressed={monitor} onClick={()=>toggle("monitor")}><Activity/></button>
        <button className="glyph" title={tr("设置")} aria-label={tr("设置")} onClick={()=>show("settings")}><featureIcons.settings/></button>
      </footer>
    </nav>}
    <div className={"workspace"+(monitor?" monitored":"")}>
    {monitor&&<Monitor models={status?.models} back={close} queued={queue.length} refresh={probe}/>}
    <main inert={monitor}>
      <header className="top">
        {compact&&<button aria-label={tr("展开侧栏")} className="glyph" onClick={()=>{setSide(true);closeRight()}}><PanelLeft/></button>}
        {historyProps?<ChatTitle key={chat.id} {...historyProps}/>:<strong>{tr("新对话")}</strong>}
        <div className="grow"/>
        {compact&&<button className="glyph" aria-label={tr("新对话")} title={tr("新对话")} disabled={busy||reading} onClick={()=>newChat()}><SquarePen/></button>}
        {compact&&<button className="glyph" aria-label={tr("设置")} title={tr("设置")} onClick={()=>show("settings")}><featureIcons.settings/></button>}
        {!extra&&<button className="glyph" aria-label={tr("展开摘要")} title={tr("展开摘要")} onClick={()=>{close();setSummary(true)}}><PanelRight/></button>}
      </header>
      {progress}
      {empty?<div className="welcome">
        <div className="intro">{prefs.art&&<img src="Welcome.png" alt=""/>}<h1>{tr("今天想聊点什么？")}</h1></div>
      </div>:
        <div className="thread-region">
          <div ref={thread} className="thread" onScroll={scroll} onClickCapture={e=>{
            if(e.target instanceof Element&&e.target.closest(".turn-trigger,summary"))follow.current=false
          }}>
            <div className="column">{chat.messages.map((m,i)=><Reply key={chat.id+"-"+i} msg={m} prefs={prefs} speechId={chat.id+"-"+i} sources={showSources}
              pending={i===chat.messages.length-1?steering:undefined}
              index={i} branch={busy||reading||changing?undefined:branch}
              latest={i===chat.messages.length-1} retry={!busy&&i===chat.messages.length-1&&m.role==="assistant"&&!error?retry:undefined}/>)}</div>
          </div>
          <TurnIndex key={chat.id} messages={chat.messages} thread={thread} onJump={()=>{follow.current=false}}/>
          {!pinned&&<button className={"jump"+(busy?" working":"")} aria-label={tr("回到最新消息")} title={tr("回到最新消息")} onClick={bottom}>
            <ArrowDown/>{busy&&<ActivityDots/>}
          </button>}
        </div>}
      {compose}
    </main>
    {extra&&<aside className="panel" aria-label={panel==="sources"?tr("引用来源"):tr("摘要")}>
      <header className="top">
        {panel==="sources"?<button className="source-back" onClick={()=>{close();setSummary(true)}}>{tr("‹　引用来源")}</button>:<strong>{tr("摘要")}</strong>}
        <div className="grow"/><button className="glyph" aria-label={tr("收起摘要")} title={tr("收起摘要")} onClick={closeRight}><PanelRight/></button>
      </header>
      <div className="panel-body">{panel==="sources"?<Sources steps={sources}/>:<Summary chat={chat} model={modelName(model,selected)} ready={ready} remote={!!model?.remote} context={currentLimit} choose={()=>show("models")} sources={showSources}/>}</div>
    </aside>}
    </div>
    </div>
    {page&&<PageFrame page={page} open={show} back={close} waiting={waiting} progress={progress}>
      {!cfg?<p className="help">{tr("正在读取设置…")}</p>:<>
        {page==="settings"&&<General model={model} limit={currentLimit} prefs={prefs} set={setPrefs}/>}
        {page==="tasks"&&<TaskSettings prefs={prefs} set={setPrefs}/>}
        {(page==="git"||page==="trees"||page==="security")&&
          <ProjectPanel key={page+chat.id} cfg={cfg} page={page} projectId={chat.projectId} chatId={chat.id}
            prefs={prefs} set={setPrefs} reviewScope={reviewScope} model={instance?.api} remoteId={model?.remote?.id} busy={busy||!!active}/>}
        {page==="ssh"&&<ConnectionsPanel/>}
        {page==="desktop"&&<DesktopPanel cfg={cfg} update={setCfg}/>}
        {page==="browser"&&<BrowserPanel cfg={cfg} update={setCfg}/>}
        {page==="voice"&&<VoicePanel prefs={prefs} set={setPrefs}/>}
        {page==="experiments"&&<Experiments prefs={prefs} set={setPrefs}/>}
        {page==="appearance"&&<Appearance prefs={prefs} set={setPrefs}/>}
        {(page==="instructions"||page==="memory")&&<PersonalPanel key={page} section={page} notify={notify}/>}
        {page==="importData"&&<ImportPanel disabled={busy||changing||reading} imported={setEntries} notify={notify}/>}
        {page==="shortcuts"&&<Shortcuts prefs={prefs} set={setPrefs}/>}
        <div hidden={page!=="tools"}><ToolsPanel {...props} setAccess={mode=>setAccess(mode,true)} disabled={changing||reading}/></div>
        <div hidden={page!=="network"}><SearchServices {...props}/></div>
        {page==="archive"&&historyProps&&<ArchivePanel {...historyProps} setPending={setCleaning} forget={forgetChats} reload={async()=>{
          const result=await rpc<{settings:Config,chats:Entry[]}>("init")
          setCfg(result.settings);setEntries(result.chats)
        }}/>}
        <div hidden={page!=="service"}><Service {...props} refresh={poll} status={status}/></div>
        <div hidden={page!=="models"}>
          <div className="model-tabs segments">
            <button className={modelTab==="local"?"on":""} onClick={()=>setModelTab("local")}>{tr("本地")}</button>
            <button className={modelTab==="custom"?"on":""} onClick={()=>setModelTab("custom")}>{tr("自定义")}</button>
          </div>
          {modelTab==="custom"?<RemoteModels {...props} busy={busy||active} selected={selected} choose={choose}/>:
          <ModelsPanel {...props} visible={page==="models"} applied={applied} tuning={tuning} adjust={(id,fields)=>setTuning(prev=>({...prev,[id]:fields}))} busy={busy||active} status={status} model={selected}
          contexts={contexts} setContext={(id,n)=>setContexts(prev=>({...prev,[id]:n}))}
          choose={choose} manage={(mode,id)=>act(mode,{id})} pending={pending} refresh={refresh} refreshing={refreshing} problem={problem}/>}
        </div>
        <div hidden={page!=="catalog"}><Catalog status={status} act={act} busy={busy||active} pending={pending}/></div>
        <div hidden={page!=="update"}><Updates visible={page==="update"} checkRef={updateCheck} status={status} act={act} busy={busy||active} pending={pending==="update"} restart={restart}/></div>
      </>}
    </PageFrame>}
    {goalEditor!==undefined&&<GoalEditor value={goalEditor} close={closeGoal}
      files={chat.goal?.messageIndex!==undefined?chat.messages[chat.goal.messageIndex]?.files:undefined}
      save={text=>{closeGoal();if(chat.goal?.text!==text)controlGoal({text})}}/>}
    <DialogHost/>
    {toast&&<button className="toast" role="status" onClick={()=>setToast("")}>{toast}<X/></button>}
  </LanguageContext.Provider>
}
// Keep native editing commands in fields and let Prism handle its own row menus.
document.addEventListener("contextmenu",event=>{
  if(event.target instanceof Element&&event.target.closest(":read-write"))return
  event.preventDefault()
})
createRoot(document.getElementById("root")!).render(<App/>)
