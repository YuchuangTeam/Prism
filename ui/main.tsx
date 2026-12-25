import {tr,LanguageContext,deletionWarning} from "./i18n"
import {useState,useEffect,useLayoutEffect,useRef,useCallback, type KeyboardEvent} from "react"
import {createRoot} from "react-dom/client"
import {Activity,ArrowDown,ArrowUp,CornerDownRight,LoaderCircle,PanelRight,PanelLeft,Plus,Search,Settings,Square,SquarePen,X,PanelLeftClose} from "lucide-react"
import {SidebarModel} from "./SidebarModel"
import {defaultModel,describeInstalled} from "./catalog"
import {downloadModel} from "./download"
import {WorkspacePicker} from "./WorkspacePicker"
import {SearchField} from "./SearchField"
import {RemoteModels} from "./RemoteModels"
import {rpc,effortFor,type Model,type Tuning,modelName,contextSize,fresh,type AccessMode,type Queued,type Entry,type Message,type Chat,type Config,type Status,type Stats,type Step,type FileItem} from "./bridge"
import {ToolsPanel,ModelsPanel,Service,SearchServices,Sources,Catalog,Updates} from "./Panels"
import {PageFrame,General,Appearance,Shortcuts,usePreferences,type Panel} from "./Preferences"
import {Reply} from "./Reply"
import {FileTag} from "./FileTag"
import {AccessPicker,ModelPicker} from "./ComposerMenus"
import {Queue,ErrorCard} from "./Queue"
import {useSlash,type Command} from "./Slash"
import {ask,askWorkspace,DialogHost,reportError} from "./Dialog"
import {Monitor} from "./Monitor"
import {ChatTitle,History} from "./History"
import {ArchivePanel} from "./ArchivePanel"
import {Summary} from "./Summary"
import {TurnIndex} from "./TurnIndex"
import {ContextStatus,chatWindow,contextMessages} from "./ContextStatus"
import "./style.css"
import "./workspace.css"
import "./composer.css"

function App(){
  const [prefs,setPrefs]=usePreferences()
  const [cfg,setCfg]=useState<Config>()
  const [chat,setChat]=useState<Chat>(()=>fresh())
  const [entries,setEntries]=useState<Entry[]>([])
  const [draft,setDraft]=useState(""),[files,setFiles]=useState<FileItem[]>([])
  const drafts=useRef(new Map<string,{draft:string,files:FileItem[],unsent?:Chat}>())
  const [busy,setBusy]=useState(false),[reading,setReading]=useState(false)
  const [queue,setQueue]=useState<Queued[]>([]),pendingMessages=useRef<Queued[]>([])
  const [paused,pause]=useState(false),[editing,editQueued]=useState("")
  const [dismissed,dismiss]=useState(false),[changingMode,changeMode]=useState(false)
  const [compacting,setCompacting]=useState(false)
  const [cleaning,setCleaning]=useState(false)
  const changing=changingMode||compacting||cleaning
  const stopping=useRef<"pause"|"interrupt"|null>(null)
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
  const [autoCompact,setAutoCompact]=useState(false)
  const tracking=useRef("")
  const [pinned,setPinned]=useState(true), follow=useRef(true)
  const edit=useRef<HTMLTextAreaElement>(null),thread=useRef<HTMLDivElement>(null)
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
        }else notify(job.state==="done"?(job.kind==="update"?tr("更新完成，请重启 Prism"):job.kind==="load"?tr("模型已就绪"):tr("下载完成")):job.error||tr("操作已停止"))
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
    rpc<{settings:Config,chats:Entry[]}>("init").then(result=>{
      setCfg(result.settings);setEntries(result.chats)
    }).catch(e=>setProblem(e.message))
    poll()
    const id=setInterval(poll,2500);return()=>clearInterval(id)
  },[poll])
  const job=status?.jobs.find(j=>j.state==="running")
  const remotes:Model[]=(cfg?.remotes||[]).map(remote=>({id:remote.id,remote,custom:true,ready:true,
    name:remote.modelId,label:remote.displayName||remote.modelId,displayName:remote.displayName||remote.modelId,
    context:remote.context,contexts:remote.contexts,efforts:remote.efforts,gb:0}))
  const models=[...status?.models||[],...remotes]
  // Wait for both the saved connections and the engine before resolving a startup choice.
  const selected=chat.model||(cfg&&(status||problem)?defaultModel(status,models,prefs.lastModel):"")
  const model=models.find(m=>m.id===selected)
  const instance=model?.remote?{api:selected,context:model.context}:status?.instances.find(i=>i.model===selected&&i.status==="ready")
  const active=!!pending||!!job||changing
  const capacity=instance?.context||contexts[selected]||model?.context
  const contextWindow=chatWindow(capacity,model?.contexts,chat.contextLimit,model?.remote?.defaultContext)
  const currentLimit=contextWindow.limit
  const requestLimit=chat.contextLimit?currentLimit:undefined
  const show=(p:Panel)=>{if(p==="models")setModelTab(selected.startsWith("remote:")?"custom":"local");setPanel(p)}
  const toggle=(p:Panel)=>setPanel(x=>x===p?undefined:p)
  const close=()=>setPanel(undefined)
  const monitor=panel==="monitor"
  const page=panel==="sources"||panel==="search"||panel==="monitor"?undefined:panel
  const waiting=chat.messages.at(-1)?.parts?.some(p=>p.kind==="tool"&&p.step.state==="asking")&&busy
  const bottom=()=>{follow.current=true;setPinned(true);if(thread.current)thread.current.scrollTop=thread.current.scrollHeight}
  const empty=!chat.messages.length
  function modelEffort(target?:Model){
    if(!target)return "default"
    // Existing chats keep their own setting. An empty chat may resolve its model after startup.
    const level=!empty&&chat.model===target.id?chat.effort:prefs.effortByModel?.[target.id]??prefs.effort
    return effortFor(target,level)
  }
  const scroll=()=>{
    const el=thread.current
    if(!el)return
    follow.current=el.scrollHeight-el.scrollTop-el.clientHeight<=12
    setPinned(follow.current)
  }
  useLayoutEffect(()=>{
    if(follow.current)bottom()
  },[chat,queue,editing,paused,files,draft,page,summary,side,wide])
  useLayoutEffect(()=>{
    const el=thread.current
    if(!el)return
    const resize=new ResizeObserver(()=>{if(follow.current)bottom();else scroll()})
    resize.observe(el);resize.observe(el.firstElementChild!)
    if(follow.current)bottom()
    return()=>resize.disconnect()
  },[empty,chat.id,page])
  useEffect(()=>{if(edit.current){edit.current.style.height="auto";edit.current.style.height=Math.min(160,edit.current.scrollHeight)+"px"}},[draft])
  useEffect(()=>{
    if(!cfg)return
    for(const [id,{unsent}] of drafts.current){
      if(unsent?.projectId&&!cfg.projects[unsent.projectId])drafts.current.delete(id)
    }
  },[cfg?.projects])
  function visit(next:Chat,outgoing=draft){
    // Before the first send there is no history entry to reopen. Keep its identity only in memory.
    if(outgoing.trim()||files.length)drafts.current.set(chat.id,{
      draft:outgoing,files,unsent:empty?{...chat,model:selected}:undefined
    })
    const restored=drafts.current.get(next.id)
    drafts.current.delete(next.id)
    setDraft(restored?.draft||"");setFiles(restored?.files||[])
    pendingMessages.current=next.queue||[]
    setQueue(pendingMessages.current);pause(!!pendingMessages.current.length)
    editQueued("");dismiss(false)
    setChat(next);setQuery("");close();follow.current=true;edit.current?.focus()
  }
  function newChat(projectId?:string,outgoing=draft){
    if(live.current||reading||changing)return
    const matches=(c:Chat)=>projectId?c.projectId===projectId:!c.projectId||!cfg?.projects[c.projectId]?.archived
    // A draft leaves the map when restored, so the last matching entry is the most recent.
    let resume:Chat|undefined
    for(const {unsent} of drafts.current.values())if(unsent&&matches(unsent))resume=unsent
    if(empty&&(outgoing.trim()||files.length)&&matches(chat))resume=chat
    visit(resume??{...fresh(selected),projectId},outgoing)
  }
  function selectWorkspace(projectId?:string){
    setChat(current=>current.id===chat.id&&!current.messages.length?{...current,projectId}:current)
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
  function persist(c:Chat){
    rpc("save",{...c,queue:pendingMessages.current}).then(()=>remember(c)).catch(fail)
  }
  function changeQueue(items:Queued[],save=true){
    pendingMessages.current=items
    setQueue(items)
    if(save)persist(chat)
  }
  async function setAccess(mode:AccessMode){
    if(live.current||changing)return
    changeMode(true)
    try{setCfg(await rpc<Config>("access",{id:chat.id,mode}))}
    catch(e){fail(e as Error)}
    finally{changeMode(false)}
  }
  async function choose(model:string,setting?:string){
    const target=models.find(m=>m.id===model)
    if(target?.remote&&selected!==model&&!empty&&!await ask({title:tr("切换到自定义模型？"),
      description:tr("继续对话时，历史消息、附件和工具结果会发送到 {0}。",target.remote.baseUrl),confirm:tr("切换模型")}))return
    const effort=setting===undefined?modelEffort(target):effortFor(target,setting)
    if(target?.ready)setPrefs({
      lastModel:model,
      ...(setting===undefined?{}:{effortByModel:{...prefs.effortByModel,[model]:effort}})
    })
    const next={...chat,model,effort}
    setChat(next)
    if(!empty)persist(next)
  }
  function forgetChats(ids:string[]){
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
  async function act(method:string,params:any={}){
    if((active&&method!=="cancelJob")||busy)return
    if(method==="load"){
      const target=status?.models.find(m=>m.id===params.id)
      const context=contexts[params.id]||target?.context
      const running=status?.instances.find(i=>i.model===params.id&&i.status==="ready")
      const action=running?tr("重新加载"):tr("切换模型")
      if(status?.instances.length&&!await ask({
        title:tr("{0}？",action),description:tr("将先释放当前实例，期间本地 API 暂时无法生成回答。"),
        details:[[tr("模型"),target?.displayName||modelName(target,params.id)],[tr("版本"),target?.version||params.id],
          [tr("对话上下文"),(running?.context?contextSize(running.context)+" → ":"")+(context?contextSize(context):tr("默认"))]],
        confirm:action
      }))return
      params={...params,context,tuning:tuning[params.id]}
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
    if(active||busy)return
    const next={...chat,summary:undefined}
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
      const next={...chat,summary:{count,text:summary}}
      setChat(next);persist(next);notify(tr("已压缩前")+" "+count/2+" "+tr("轮对话"))
    }catch(e){fail(e as Error)}
    finally{live.current=false;setCompacting(false)}
  }
  async function run(history:Message[],queued=false){
    if(live.current||!cfg||!instance||reading||active)return
    live.current=true;setBusy(true);dismiss(false);stopping.current=null;pause(false)
    if(!queued)follow.current=true
    const started=performance.now()
    const effort=modelEffort(model)
    const answer:Message={role:"assistant",text:"",model:modelName(model,selected),modelId:selected,effort,parts:[],working:true}
    const title=chat.messages.length?chat.title:history[0].text.slice(0,36).replace(/\s+/g," ")
    const req={...chat,queue:undefined,model:selected,effort,title,updated:Date.now()}
    let paint=0,lastSave=Date.now()
    function render(save=false){
      const next={...req,messages:[...history,{...answer,parts:answer.parts!.slice()}]}
      setChat(next)
      if(save||Date.now()-lastSave>3500){persist(next);lastSave=Date.now()}
    }
    render(true)
    try{
      answer.stats=await rpc<Stats>("chat",{chatId:chat.id,model:instance.api,remoteId:model?.remote?.id,
        effort,contextLimit:requestLimit,summaryCount:chat.summary?.count,
        compression:{enabled:prefs.autoCompact,thresholdRatio:prefs.threshold/100,headroomFraction:prefs.headroom/100},
        messages:contextMessages(history,chat.summary)},event=>{
        const parts=answer.parts!
        if(event.kind==="compressing"){setAutoCompact(event.value);return}
        if(event.kind==="summarized"){req.summary=event.value;render(true);return}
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
      answer.stats.summaryCount=req.summary?.count
    }catch(e){
      if(stopping.current)answer.stopped=true
      else {answer.error=(e as Error).message||tr("发生了意外错误，请重试。");pause(true)}
    }finally{
      answer.elapsedMs=Math.round(performance.now()-started)
      answer.completedAt=Date.now()
      cancelAnimationFrame(paint)
      const lastPart=answer.parts!.at(-1)
      if(!answer.error&&!answer.stopped&&lastPart?.kind==="text"&&lastPart.text.trim())answer.text=lastPart.text
      answer.working=false;render(true)
      stopping.current=null;live.current=false;setBusy(false);setAutoCompact(false)
    }
  }
  function stop(reason:"pause"|"interrupt"="pause"){
    if(!live.current)return
    pause(reason==="pause")
    if(stopping.current){stopping.current=reason;return}
    stopping.current=reason
    rpc("stop").catch(e=>{stopping.current=null;pause(true);fail(e)})
  }
  function interrupt(id:string){
    const target=queue.find(x=>x.id===id)
    if(!target)return
    changeQueue([target,...queue.filter(x=>x.id!==id)])
    dismiss(true);pause(false)
    if(live.current)stop("interrupt")
  }
  // Drain a single item only after the previous request released the native agent.
  useEffect(()=>{
    if(!queue.length||queue!==pendingMessages.current||live.current||busy||paused||editing||!cfg||!instance||active||reading)return
    const [{text,files},...rest]=queue
    changeQueue(rest,false)
    void run([...chat.messages,{role:"user",text,files}],true)
  },[queue,busy,paused,editing,cfg,instance,active,reading,chat])
  const typed=!!draft.trim()||files.length>0
  const enqueuing=busy||!!queue.length
  function submit(){
    if(reading||!cfg||changing)return
    if(!instance&&!busy){
      if(!model||!model.ready)show("models");else act("load",{id:selected})
      return
    }
    if(!typed||(!busy&&active))return
    const text=draft.trim()||tr("请分析附件。")
    if(enqueuing)changeQueue([...pendingMessages.current,{id:crypto.randomUUID(),text,files}])
    else void run([...chat.messages,{role:"user",text,files}])
    setDraft("");setFiles([]);drafts.current.delete(chat.id)
    requestAnimationFrame(()=>edit.current?.focus())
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
  const slash=useSlash(edit,draft,busy,command)
  const onEnter=(e:KeyboardEvent<HTMLTextAreaElement>)=>{
    if(slash.key(e))return
    if(e.key==="Enter"&&!e.shiftKey&&!e.nativeEvent.isComposing&&(prefs.send==="enter"||e.ctrlKey)){e.preventDefault();if(!e.repeat)submit()}
  }
  const ready=!!instance
  const last=chat.messages.at(-1)
  const error=!dismissed&&!busy&&last?.role==="assistant"?last.error:undefined
  const action=!ready&&!busy?tr("加载模型"):enqueuing?tr("加入队列"):tr("发送")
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
    <Queue items={queue} update={changeQueue} interrupt={interrupt} editing={editing} edit={editQueued} paused={paused&&!busy}
      resume={()=>{if(!instance){show("models");return}pause(false);dismiss(true)}}/>
    <div className="composer">
      {slash.popup}
      {files.length>0&&<div className="files draft-files">{files.map((f,i)=>
        <div key={i} className="draft-file">
          <FileTag file={f}/>
          <button type="button" className="remove-file" title={tr("移除附件")} aria-label={tr("移除附件")+" "+f.name} disabled={reading}
            onClick={()=>setFiles(items=>items.filter((_,j)=>i!==j))}><X/></button>
        </div>
      )}</div>}
      <textarea rows={1} autoComplete="off" spellCheck={false} aria-label={tr("消息")} value={draft} {...slash.props} onBlur={slash.dismiss} onChange={e=>{setDraft(e.target.value);slash.change()}}
        ref={edit} placeholder={busy?tr("输入消息排队，或 / 查看命令"):empty?tr("提问、分析文件，或 / 查看命令"):tr("继续提问，或 / 查看命令")}
        onKeyDown={onEnter} onPaste={e=>{if([...e.clipboardData.items].some(i=>i.type.startsWith("image/"))){e.preventDefault();add(true)}}}/>
      <div className="controls">
        <button className="glyph" disabled={reading} title={tr("添加文件或图片")} aria-label={tr("添加附件")} onClick={()=>add()}>{reading?<LoaderCircle className="spin"/>:<Plus/>}</button>
        <AccessPicker value={cfg?.access[chat.id]||"full"} disabled={busy||!cfg||changing} onChange={setAccess}/>
        <div className="grow"/>
        <ModelPicker models={models} manage={()=>{setModelTab("custom");setPanel("models")}} status={status} contexts={contexts} value={selected} modelEffort={modelEffort} disabled={busy||active} choose={choose}/>
        {(!busy||typed)&&<button className="send" title={action} aria-label={action} disabled={!cfg||reading||changing||(!busy&&(active||(!status&&!model?.remote)||(ready&&!typed)))} onClick={submit}>
          {active&&!busy?<LoaderCircle className="spin"/>:!ready&&!busy&&model?<><span>{tr("加载")}</span><ArrowUp/></>:enqueuing?<CornerDownRight/>:<ArrowUp/>}
        </button>}
        {busy&&<button className="send stop" title={tr("停止回答并暂停队列")} aria-label={tr("停止回答")} onClick={()=>stop()}><Square fill="currentColor"/></button>}
      </div>
    </div>
    <ContextStatus key={chat.id+selected} chat={chat} model={selected}
      workspace={<WorkspacePicker cfg={cfg} entries={entries} value={chat.projectId} create={createWorkspace}
        editable={empty&&!busy&&!reading&&!changing&&!queue.length&&!page&&!monitor}
        select={selectWorkspace}/>}
      window={contextWindow} remote={!!model?.remote} setLimit={contextLimit=>{
        if(live.current)return
        const next={...chat,contextLimit}
        setChat(next)
        if(!empty)persist(next)
      }}
      disabled={busy||active||reading||!!queue.length} compacting={compacting} compact={instance?compactContext:()=>show("models")}
      restore={restoreContext}/>
  </div>
  const compact=!side||(extra&&!wide)
  const progress=<>
    {problem&&<button className="warning" onClick={poll}>{problem} {tr("· 重试")}</button>}
    {job&&<div className="job"><LoaderCircle className="spin"/><span>{job.kind==="remove"?tr("正在移除模型…"):job.summary}</span>{job.kind!=="update"&&job.kind!=="remove"&&<button onClick={()=>act("cancelJob",{id:job.id})}>{tr("取消")}</button>}</div>}
  </>
  return <LanguageContext.Provider value={prefs.language}>
    <div inert={!!page||cleaning} className={"app "+(page?"away ":"")+(prefs.statistics?"":"hide-stats ")+(extra?"with-panel ":"")+(side?"side-open":"")}>
    {side&&<nav className="sidebar" aria-label={tr("主导航")}>
      <div className="sidebar-title"><img className="mark" src="Mark.png" alt=""/><b>Prism</b><div className="grow"/>
        <button aria-label={tr("搜索对话")} aria-expanded={panel==="search"} title={tr("搜索对话 (Ctrl+F)")} className="glyph" onClick={()=>{setQuery("");toggle("search")}}><Search/></button>
        <button aria-label={tr("折叠侧栏")} title={tr("折叠侧栏")} className="glyph" onClick={()=>setSide(false)}><PanelLeftClose/></button></div>
      {panel==="search"&&<SearchField autoFocus ref={chatSearch} label={tr("搜索对话标题")} value={query} onChange={setQuery}/>}
      <button className="new nav-link" onClick={()=>newChat()} disabled={busy||reading}><SquarePen/>{tr("新对话")}<kbd>Ctrl N</kbd></button>
      {historyProps?<History {...historyProps} createWorkspace={createWorkspace} query={panel==="search"?query:""} busy={busy} waiting={!!waiting} select={select}/>:<div className="grow"/>}
      <footer className="sidebar-footer">
        <SidebarModel selected={selected} model={model} status={status} pending={pending} ready={ready} open={()=>show("models")}/>
        <button className="glyph" title={tr("监控")} aria-label={tr("监控")} aria-pressed={monitor} onClick={()=>toggle("monitor")}><Activity/></button>
        <button className="glyph" title={tr("设置")} aria-label={tr("设置")} onClick={()=>show("settings")}><Settings/></button>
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
        {compact&&<button className="glyph" aria-label={tr("设置")} title={tr("设置")} onClick={()=>show("settings")}><Settings/></button>}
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
            <div className="column">{chat.messages.map((m,i)=><Reply key={chat.id+"-"+i} msg={m} sources={showSources} tools={showTools}
              index={i} branch={busy||reading||changing?undefined:branch}
              latest={i===chat.messages.length-1} retry={!busy&&i===chat.messages.length-1&&m.role==="assistant"&&!error?retry:undefined}/>)}</div>
          </div>
          <TurnIndex key={chat.id} messages={chat.messages} thread={thread} onJump={()=>{follow.current=false}}/>
          {!pinned&&<button className={"jump"+(busy?" working":"")} aria-label={tr("回到最新消息")} title={tr("回到最新消息")} onClick={bottom}>
            <ArrowDown/>{busy&&<span aria-hidden="true"><i/><i/><i/></span>}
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
        {page==="appearance"&&<Appearance prefs={prefs} set={setPrefs}/>}
        {page==="shortcuts"&&<Shortcuts prefs={prefs} set={setPrefs}/>}
        <div hidden={page!=="tools"}><ToolsPanel {...props}/></div>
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
        <div hidden={page!=="update"}><Updates visible={page==="update"} checkRef={updateCheck} status={status} act={act} busy={busy||active}/></div>
      </>}
    </PageFrame>}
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
