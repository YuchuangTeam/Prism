import {useState,useEffect,useRef} from "react"
import {ChevronRight,FileWarning,LoaderCircle,RefreshCw} from "lucide-react"
import {featureIcons} from "./Icons"
import {Choice} from "./Choice"
import {rpc,type Config} from "./bridge"
import {ask,askName,reportError} from "./Dialog"
import {tr} from "./i18n"
import {Field,Group} from "./Preferences"
import {ReviewDialog,type ReviewCopy} from "./ReviewDialog"
import {GitSettings,TreeSettings,SecuritySettings,type ProjectPrefs} from "./ProjectSettings"

type Finding={path:string,issue:string,canReview:boolean}
type Report={count:number,skipped:number,limited:boolean,findings:Finding[]}
type Result={code:number,output:string,truncated:boolean}
type Staged={branch:string,head:string,tree:string,stats:string}
type Plan={branch:string,head:string,remote:string,destination:string,address:string,lease?:string}
type Tree={id:string,repository:string,folder:string,created:string,backup?:string,available:boolean}
type Props=ProjectPrefs&{cfg:Config,reviewScope?:"light"|"deep",projectId?:string,chatId:string,page:"git"|"trees"|"security",model?:string,remoteId?:string,busy:boolean}

function Findings({report,fix,disabled}:{report:Report,fix:(item:Finding)=>void,disabled:boolean}){
  const [limit,more]=useState(60)
  return <div className="scan-results" role="status">
    <small>{tr("共 {0} 个文件",report.count)}</small>
    {(report.skipped>0||report.limited)&&<p className="pref-empty warning">{tr("有 {0} 项未完整检查。",report.skipped)} {report.limited&&tr("已达到扫描上限。")}</p>}
    {!report.findings.length&&<p className="pref-empty">{tr("在本次检查范围内未发现匹配项。")}</p>}
    {report.findings.slice(0,limit).map(item=><Field key={item.path} icon={FileWarning} label={item.path} info={item.issue}>
      {item.canReview&&<button disabled={disabled} className="plain" onClick={()=>fix(item)}>{tr("查看修复")}</button>}
    </Field>)}
    {limit<report.findings.length&&<div className="pref-actions"><button className="plain" onClick={()=>more(limit+60)}>{tr("显示更多")}</button></div>}
  </div>
}

function ManagedTrees({list,refresh,restore,remove,root,disabled}:{
  list?:Tree[],refresh:()=>void,restore:(t:Tree)=>void,remove:(t:Tree)=>void,root?:string,disabled:boolean
}){
  const grouped=new Map<string,Tree[]>()
  for(const tree of list||[]){
    if(!grouped.has(tree.repository))grouped.set(tree.repository,[])
    grouped.get(tree.repository)!.push(tree)
  }
  return <Group title={tr("托管 Worktree")} action={<button className="glyph" title={tr("刷新列表")} aria-label={tr("刷新列表")} disabled={disabled} onClick={refresh}><RefreshCw/></button>}>
    {!list?<p className="pref-empty">{tr("正在读取设置…")}</p>:!list.length?
      <Field label={tr("暂无托管 Worktree")} info={tr("新建的 Worktree 会按原始仓库路径分组显示在这里。")}/>:
      Array.from(grouped,([repository,trees])=><section className="tree-group" key={repository}>
        <h3>{repository}</h3>
        {trees.map(tree=><Field key={tree.id} label={tree.folder} info={tree.backup?
          tr("已备份 · {0}",tree.backup):tree.available?new Date(tree.created).toLocaleString():tr("原目录不可用")}>
          {!tree.backup&&tree.available&&<>
            <button className="plain" disabled={disabled} onClick={()=>rpc("openTree",{treeId:tree.id}).catch(reportError)}>{tr("打开文件夹")}</button>
            <button className="plain" disabled={disabled||repository!==root} title={repository!==root?tr("请先选择原始仓库。"):tr("备份并移除")}
              onClick={()=>remove(tree)}>{tr("备份并移除")}</button>
          </>}
          {tree.backup&&<button className="plain" title={repository!==root?tr("请先选择原始仓库。"):tr("恢复工作树")}
            disabled={disabled||repository!==root} onClick={()=>restore(tree)}>{tr("恢复工作树")}</button>}
        </Field>)}
      </section>)}
  </Group>
}

export function ProjectPanel({cfg,reviewScope,projectId,chatId,page,prefs,set,model,remoteId,busy}:Props){
  const project=cfg.projects[projectId||""]
  const folders=project&&!project.archived?project.details?.folders||[]:[]
  const [folder,select]=useState(0)
  const root=folders[folder]
  const [running,run]=useState(false),[cancelled,cancel]=useState(false)
  const [messageChanged,markChanged]=useState(false)
  const [copy,preview]=useState<ReviewCopy>()
  const [report,show]=useState<Report>(),[result,display]=useState<Result>()
  const [message,compose]=useState("")
  const [list,save]=useState<Tree[]>()
  const [scope,choose]=useState<string>(reviewScope||"static")
  const details=useRef<HTMLDetailsElement>(null)
  const active=useRef(false)
  const security=page==="security",trees=page==="trees"
  const Icon=featureIcons[page]
  const remote=cfg.remotes?.find(r=>r.id===remoteId)
  function refresh(){void rpc<Tree[]>("managedTrees").then(save).catch(reportError)}
  useEffect(()=>{if(trees)refresh()},[trees])
  useEffect(()=>()=>{if(active.current){active.current=false;void rpc("cancelProjectJob").catch(()=>{})}},[])
  useEffect(()=>{show(undefined);display(undefined);cancel(false);compose("");markChanged(false)},[root])
  useEffect(()=>{
    if(reviewScope&&details.current){
      details.current.open=true
      details.current.scrollIntoView({block:"nearest"})
      return
    }
    choose(prefs.deepScan?"deep":prefs.lightScan?"light":"static")
    show(undefined)
  },[prefs.deepScan,prefs.lightScan,reviewScope])
  function call<T>(action:string,extra:object={}){
    return rpc<T>("projectAction",{projectId,chatId,folder,root,action,...extra})
  }
  async function fix({path,issue}:Finding){
    if(running||!root)return
    run(true)
    try{
      const checked=await call<ReviewCopy>("reviewFile",{path})
      preview({...checked,notes:[...new Set([...checked.notes,...issue.split("\n")])]})
    }catch(e){reportError(e as Error)}finally{run(false)}
  }
  async function start(action:string,tree?:Tree){
    if(active.current||!root)return
    active.current=true;run(true);cancel(false);display(undefined);show(undefined)
    try{
      let extra:object={}
      if(action==="add"){
        const details:[string,string][]=[["Git",root],[tr("创建前获取上游更新"),prefs.fetchFirst?"git fetch":tr("关闭")]]
        if(!await ask({title:tr("创建工作树？"),description:tr("将从当前 HEAD 创建独立工作树。下一步选择父目录，Prism 会创建新文件夹并更新 Git 元数据。"),
          warning:prefs.cleanupTrees?tr("超过 {0} 个时，先备份再清理最旧的干净工作树。",prefs.treeLimit):undefined,
          details,confirm:tr("选择文件夹")}))return
        extra={fetchFirst:prefs.fetchFirst,cleanupTrees:prefs.cleanupTrees,treeLimit:prefs.treeLimit}
      }else if(action==="removeTree"&&tree){
        if(!await ask({title:tr("备份并移除工作树？"),description:tree.folder,details:[["Git",tree.repository]],destructive:true,confirm:tr("备份并移除")}))return
        extra={treeId:tree.id}
      }else if(action==="restoreTree"&&tree){
        if(!await ask({title:tr("恢复工作树"),description:tree.folder,details:[["Git",tree.repository]],confirm:tr("恢复")}))return
        extra={treeId:tree.id}
      }else if(action==="createBranch"){
        const branch=await askName(tr("新建并切换分支"),tr("分支名称"),prefs.branchPrefix,tr("创建"),true)
        if(!branch)return
        extra={branch}
      }else if(action==="push"){
        const plan=await call<Plan>("pushPlan",{forceWithLease:prefs.forceWithLease})
        if(!active.current||!await ask({title:tr("推送当前分支？"),description:plan.branch+" → "+plan.remote+"/"+plan.destination.replace(/^refs\/heads\//,""),
          details:[[tr("远端地址"),plan.address],[tr("提交"),plan.head]],
          warning:plan.lease!==undefined?tr("将使用 --force-with-lease，可能改写远端历史。"):tr("这会将当前分支的提交发送至远端。"),
          destructive:plan.lease!==undefined,confirm:tr("推送"),review:true}))return
        extra={plan}
      }else if(action==="commit"){
        const plan=await call<Staged>("staged")
        if(!active.current||!await ask({title:tr("提交暂存的改动？"),description:tr("只在本地创建提交。提交时会运行仓库的 Git 钩子。"),
          details:[["Git",root],[tr("分支名称"),plan.branch],[tr("变更统计"),plan.stats],[tr("提交信息"),message]],
          confirm:tr("提交"),review:true}))return
        extra={plan,message}
      }else if(action==="draft"){
        if(message.trim()&&messageChanged&&!await ask({title:tr("替换提交说明？"),description:message,confirm:tr("重新生成")}))return
        const stats=await call<string>("commitStats")
        if(!active.current||!await ask({title:tr("生成提交说明？"),description:tr("仅将暂存文件名、变更统计和提交说明指令发送给所选模型，不会自动提交。"),
          details:[[tr("模型"),remote?.displayName||model||""],[tr("变更统计"),stats],[tr("提交说明指令"),prefs.commitGuidance||"—"]],
          warning:remoteId?tr("将发送给自定义模型服务，可能产生费用。"):undefined,confirm:tr("生成"),review:true}))return
        extra={stats,model,remoteId,guidance:prefs.commitGuidance}
      }else if(action==="security")extra={scope}
      if(!active.current)return
      const data=await call<Report|Result|null>(action,extra)
      if(!data||!active.current)return
      if("findings" in data)show(data)
      else if(action==="draft"&&data.code===0){compose(data.output);markChanged(false)}
      else{
        if(action==="commit"&&data.code===0)compose("")
        display(data)
      }
    }catch(e){if(active.current)reportError(e as Error)}
    finally{
      if(trees&&(action==="add"||action==="restoreTree"||action==="removeTree"))refresh()
      active.current=false;run(false)
    }
  }
  const button=(id:string,label:string,disabled=false)=><button className="plain" disabled={running||disabled} onClick={()=>start(id)}>{label}</button>
  return <div className="feature-page">
    {security?<SecuritySettings prefs={prefs} set={set}/>:trees?<>
      <TreeSettings prefs={prefs} set={set}/>
      <ManagedTrees list={list} refresh={refresh} remove={tree=>start("removeTree",tree)} restore={tree=>start("restoreTree",tree)} root={root} disabled={running}/>
    </>:<GitSettings prefs={prefs} set={set}/>}
    {root&&<details className="repo-actions" ref={details}>
      <summary><Icon/>{security?tr("检查工作区"):tr("仓库操作")}<span className="grow" title={root}>{root}</span><ChevronRight/></summary>
      <div className="pref-card">
        {folders.length>1&&<Field label={tr("源文件夹")} info={root}>
          <Choice title={tr("源文件夹")} value={String(folder)} set={v=>select(+v)} disabled={running}
            options={Object.fromEntries(folders.map((path,i)=>[i,(i+1)+" · "+path.split(/[\\/]/).filter(Boolean).pop()]))}/>
        </Field>}
        {security?<Field label={tr("本机检查")} info={tr("仅显示文件路径和原因，跳过链接、依赖和构建目录。")}>
          <Choice title={tr("扫描层级")} value={scope} disabled={running} set={v=>{choose(v);show(undefined)}}
            options={{static:tr("静态检查"),light:tr("轻量扫描"),deep:tr("深度扫描")}}/>
          {button("security",tr("开始检查"))}
        </Field>:<div className="pref-editor">
          <div className="editor-controls wrap-actions">
            {trees?<>{button("trees",tr("列出工作树"))}{button("add",tr("创建工作树"))}</>:<>
              {button("status",tr("仓库状态"))}{button("history",tr("最近提交"))}
              {button("diff",tr("变更统计"))}{button("check",tr("检查差异"))}
              {button("createBranch",tr("新建分支"))}{button("push",tr("推送"))}
            </>}
          </div>
          {!trees&&<div className="commit-editor">
            <textarea rows={3} value={message} aria-label={tr("提交信息")} placeholder={tr("填写提交信息，或根据已暂存的改动生成。")}
              maxLength={4000} disabled={running} onChange={e=>{compose(e.target.value);markChanged(true)}}/>
            <div className="editor-controls wrap-actions">
              {button("draft",tr("生成提交说明"),busy||!model)}{button("commit",tr("提交"),!message.trim()||message.length>4000)}
            </div>
          </div>}
          <small>{tr("请仅在信任的 Git 仓库中操作。")} {page==="git"&&!model&&tr("加载模型后可生成提交说明。")}</small>
        </div>}
        {running&&<div className="pref-actions"><LoaderCircle className="spin"/><span className="grow">{tr("运行中")}</span>
          <button className="plain" disabled={cancelled} onClick={()=>{
            active.current=false;cancel(true)
            rpc("cancelProjectJob").catch(e=>{active.current=true;cancel(false);reportError(e)})
          }}>{tr("停止")}</button></div>}
        {cancelled&&!running&&<p className="pref-empty">{tr("操作已停止")}</p>}
        {result&&<div className="project-results">
          <small>{tr("退出码 {0}",result.code)} {result.truncated&&tr("输出已截断")}</small>
          <pre>{result.output||tr("无输出")}</pre>
        </div>}
        {report&&<Findings report={report} fix={fix} disabled={running}/>}
        {copy&&<ReviewDialog copy={copy} model={!busy&&!remoteId?model:undefined} close={()=>preview(undefined)}/>}
      </div>
    </details>}
  </div>
}
