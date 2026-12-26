import {Integrations} from "./ToolSettings"
import {featureIcons} from "./Icons"
import {tr} from "./i18n"
import {ModelIcon} from "./ModelIcon"
import {ServiceKeys} from "./ServiceKeys"
import {Engines,UpdateVersion,canUpdate} from "./Engines"
import {useState,useMemo,type Ref} from "react"
import {ArrowUpRight,Check,BookOpen,ShieldCheck,RotateCcw,RefreshCw,X,LoaderCircle,Box,Copy,Network,FolderOpen,Download,ChevronRight,Cpu,KeyRound,CircleCheck,Unplug,Trash2} from "lucide-react"
import {SearchField} from "./SearchField"
import {rpc,type AccessMode,providers,contextSize,type Model,type Status,type Config,type ComponentUpdate} from "./bridge"
import {catalogGroups,compareModelNames,hint} from "./catalog"
import {diskSize} from "./download"
import {accessModes} from "./ComposerMenus"
import {ask} from "./Dialog"
import {WebLink} from "./WebLink"
import {Group,Field,Switch,type Panel} from "./Preferences"

type Props = {cfg:Config,chatId:string,update:(s:Config)=>void,open:(p:Panel)=>void,notify:(s:string)=>void,busy:boolean}
type RuntimeProps={status?:Status,act:(method:string,params?:unknown)=>void,busy:boolean}
export function ToolsPanel({cfg,update,notify,setAccess,disabled}:Props&{
  setAccess:(mode:AccessMode)=>void,disabled:boolean
}){
  return <>
    <Group title={tr("默认权限")}>
      <div role="radiogroup" aria-label={tr("工具权限")}>
        {accessModes().map(({key,label,icon:Icon,description})=>
          <label key={key} className="pref-field access-mode">
            <span className="pref-icon"><Icon/></span>
            <span className="grow"><span className="field-name">{label}</span><small>{description}</small></span>
            <input type="radio" name="tool-access" aria-label={label} checked={cfg.defaultAccess===key} disabled={disabled} onChange={()=>setAccess(key)}/>
          </label>)}
      </div>
    </Group>
    <p className="pref-hint">{tr("此设置仅用于新对话。已有对话可在输入框左下角切换权限，立即生效。使用自定义模型时，工具结果会发送给该模型服务。")}</p>
    <Integrations/>
    <Group title={tr("已信任的网站")}>
      {Object.values(cfg.siteRules).includes("allow")?Object.keys(cfg.siteRules).filter(host=>cfg.siteRules[host]==="allow").map(host=><Field key={host} icon={ShieldCheck} label={host} info={tr("允许读取此网站的网页。")}>
        <button className="plain" onClick={()=>rpc<Config>("forget",{host}).then(update).catch(e=>notify(e.message))}>{tr("撤销")}</button></Field>):
        <p className="pref-empty">{tr("暂无已信任的网站。读取网页时，可在授权卡片中选择始终允许。")}</p>}
    </Group>
  </>
}

export {ModelsPanel} from "./LocalModels"

export function Sources({steps}:{steps:import("./bridge").Step[]}){
  return <>{steps.flatMap(s=>s.hits||[]).map((h,index)=>
    <article className="source" key={index}>
      <WebLink className="source-title" url={h.url}>{index+1}. {h.title||h.url}<ArrowUpRight/></WebLink>
      <small>{h.url}</small><p>{h.snippet}</p>
    </article>)}</>
}

export function Service({cfg,update,notify,busy,refresh,status}:Props&{refresh:()=>void,status?:Status}){
  const [port,setPort]=useState(String(cfg.port))
  const [lan,setLan]=useState(cfg.lan)
  const [protocol,setProtocol]=useState("OpenAI")
  const anthropic=protocol==="Anthropic"
  const urls=status?.service.urls??[]
  const endpoints=anthropic?[["Messages","messages"]]:[["Responses","responses"],["Chat Completions","chat/completions"]]
  const save=async()=>{
    try{
      if(lan&&!cfg.lan&&!await ask({
        title:tr("允许局域网访问？"),description:tr("同一局域网内的设备将能够通过 API 密钥使用本机已加载的模型。"),
        details:[[tr("监听端口"),port],[tr("访问范围"),tr("本机和局域网设备")]],
        warning:tr("HTTP 流量未经加密，密钥和对话内容可能被读取。请仅在可信网络中开启。"),
        confirm:tr("允许访问")
      }))return
      update(await rpc<Config>("service",{port:Number(port),lan}))
      refresh();notify(tr("API 设置已保存"))
    }catch(e){notify((e as Error).message)}
  }
  function copy(text:string){rpc("copy",{text}).then(()=>notify(tr("已复制"))).catch(e=>notify(e.message))}
  const modelIds=[...new Set(status?.instances.filter(i=>i.status==="ready"&&i.api).map(i=>i.api))]
  const dirty=port!==String(cfg.port)||lan!==cfg.lan
  return <>
    <Group title={tr("接口配置")} action={<div className="segments api-protocol" role="group" aria-label={tr("接口类型")}>
      {["OpenAI","Anthropic"].map(name=><button key={name} aria-pressed={protocol===name}
        className={protocol===name?"on":""} onClick={()=>setProtocol(name)}>{name}</button>)}
    </div>}>
      {status?.service.error&&<p className="error">{status.service.error}</p>}
      {urls.map(url=>anthropic?url.replace(/\/v1$/,""):url).map((url,i)=><Field key={url} icon={featureIcons.service} label={i?tr("局域网地址"):tr("本机地址")} info={url}>
        <button className="plain" onClick={()=>copy(url)}><Copy/>{tr("复制地址")}</button></Field>)}
      {(modelIds.length?modelIds:[""]).map(id=><Field key={id} icon={featureIcons.models} label={tr("模型 ID")}
        info={id?<span className="api-model-id">{id}</span>:tr("加载模型后即可复制模型 ID。")}>
        <button className="plain" disabled={!id} onClick={()=>copy(id)}><Copy/>{tr("复制模型 ID")}</button>
      </Field>)}
    </Group>
    <ServiceKeys items={cfg.serviceKeys} update={update} notify={notify} anthropic={anthropic}/>
    {!!urls.length&&<Group title={tr("请求接口")} action={<small>{tr("两种协议可同时使用")}</small>}>
      {urls.flatMap((base,index)=>endpoints.map(([name,path])=>{
        const url=base+"/"+path
        return <Field key={url} label={name+(index?" "+tr("· 局域网"):"")} info={url} icon={Network}>
          <button className="plain" aria-label={tr("复制")+" "+name+" "+tr("接口地址")} onClick={()=>copy(url)}><Copy/>{tr("复制接口")}</button>
        </Field>
      }))}
    </Group>}
    <Group title={tr("连接")}>
      <Field icon={Unplug} label={tr("监听端口")} info={tr("端口范围为 1024 至 65535。")}>
        <input className="port" type="number" value={port} min={1024} max={65535} aria-label={tr("API 端口")} onChange={e=>setPort(e.target.value)}/></Field>
      <Field icon={Network} label={tr("允许局域网访问")} info={tr("HTTP 流量未经加密，仅建议在可信网络使用。")}>
        <Switch label={tr("允许局域网访问")} on={lan} set={setLan}/></Field>
      <div className="pref-actions"><button className="apply" onClick={save} disabled={!dirty||busy||!Number.isInteger(+port)||+port<1024||+port>65535}>{tr("应用服务设置")}</button>
        <button className="plain" disabled={!dirty} onClick={()=>{setPort(String(cfg.port));setLan(cfg.lan)}}>{tr("还原")}</button></div>
    </Group>
    <p className="pref-hint">{tr("关闭窗口后服务留在托盘。从托盘选择「退出」停止服务并释放模型。")}</p>
  </>
}
export function SearchServices({cfg,update,notify,busy}:Props){
  const [keys,setKeys]=useState<Record<string,string>>({})
  const saveKeys=async()=>{
    try{update(await rpc<Config>("configure",{keys}));setKeys({});notify(tr("搜索密钥已保存"))}
    catch(e){notify((e as Error).message)}
  }
  const {keyless,keyed,pages,limit}=cfg.search
  const configured=keyed.filter(id=>cfg.keys.includes(id))
  return <>
    <Group title={tr("搜索服务")}>
      <Field icon={featureIcons.network} label={tr("自动搜索")} info={<>{tr("模型按需联网，每次最多返回")} {limit} {tr("条结果。选择「每次询问」后，搜索前会先确认。")}</>}><span className="automatic"><CircleCheck/>{tr("自动")}</span></Field>
      <Field icon={RefreshCw} label={tr("优先使用免密钥服务")} info={<>{tr("首次随机选择，同一对话优先沿用。遇到限流时，所有对话都会跳过该服务，等待期结束后恢复可用。出错或无结果时自动切换。")}
        <span className="search-sources">{keyless.map(id=><span key={id}>{providers[id]}</span>)}</span></>}/>
      <Field icon={KeyRound} label={tr("备用接口")} info={configured.length?configured.map(id=>providers[id]).join(" → ")+tr("。免密钥服务均未返回结果时才会使用，可能产生费用。"):tr("未配置密钥，自动跳过。")}><small>{configured.length?tr("已配置 {0} 项",configured.length):tr("可选")}</small></Field>
      <Field icon={BookOpen} label={tr("最后尝试网页搜索")} info={pages.map(id=>providers[id]).join(" → ")}><small>{tr("无需密钥")}</small></Field>
    </Group>
    <p className="pref-hint">{tr("切换服务时，同一搜索词可能发送给多家服务。展开回复上方的「用时」可查看实际来源和结果数量。")}</p>
    <Group title={tr("备用搜索密钥")}>
      {keyed.map(id=>{
        const saved=cfg.keys.includes(id),title=providers[id]+" "+tr("API 密钥")
        return <div className="credential" key={id}><label htmlFor={id}>{title}</label>
          <div className="key"><input id={id} autoComplete="off" type="password" spellCheck={false} value={keys[id]||""}
            onChange={e=>setKeys({...keys,[id]:e.target.value})} placeholder={keys[id]===""?tr("保存后清除"):saved?tr("已保存，输入可替换"):tr("未设置")}/>
          {saved&&<button title={keys[id]===""?tr("保留原密钥"):tr("清除已保存的密钥")} onClick={()=>{const next={...keys};if(keys[id]==="")delete next[id];else next[id]="";setKeys(next)}}>
            {keys[id]===""?<RotateCcw/>:<X className="remove-icon"/>}</button>}</div></div>
      })}
      <div className="pref-actions"><button className="apply" disabled={busy||Object.keys(keys).length===0} onClick={saveKeys}>{tr("保存搜索密钥")}</button></div>
    </Group>
    <p className="pref-hint">{tr("密钥由 Windows 当前账户加密保存。使用备用接口时，服务商可能按请求计费。")}</p>
  </>
}

export function Catalog({status,act,busy,pending}:RuntimeProps&{pending:string}){
  const [query,setQuery]=useState("")
  const [family,setFamily]=useState("")
  const [folded,setFolded]=useState<string[]>([])
  const [searchFolds,setSearchFolds]=useState<string[]>([])
  const searching=!!query.trim()
  const collapsed=searching?searchFolds:folded
  function toggle(key:string){
    const set=searching?setSearchFolds:setFolded
    set(prev=>prev.includes(key)?prev.filter(x=>x!==key):[...prev,key])
  }
  const catalog=status?.catalog||[]
  const visible=useMemo(()=>catalogGroups(catalog,query).sort((a,b)=>compareModelNames(a.name,b.name)),[catalog,query,document.documentElement.lang])
  const size=(gb?:number)=>gb!=null&&gb>0?gb.toFixed(1)+" GB":tr("待确认")
  return <>
    <Group title={tr("存储")}>
      <Field icon={FolderOpen} label={tr("下载位置")} info={status?.folder}><button className="plain" disabled={busy} onClick={()=>act("directory")}>{tr("选择文件夹")}</button></Field>
    </Group>
    <Group title={tr("浏览模型")} action={<SearchField label={tr("搜索模型")} value={query} placeholder={tr("搜索模型、来源或量化版本")} onChange={v=>{setQuery(v);setSearchFolds([])}}/>}>
      {visible.map(f=><section key={f.id} className="family">
        <button className="family-button" aria-expanded={searching?!collapsed.includes(f.id):family===f.id}
          onClick={()=>searching?toggle(f.id):setFamily(family===f.id?"":f.id)}>
          <span className="pref-icon"><ModelIcon name={f.name} id={f.id}/></span><span className="grow">{f.name}</span>
          <small>{f.sources.length>1?f.sources.length+" "+tr("个来源 ·")+" ":""}{f.count} {tr("个版本")}</small><ChevronRight/></button>
        {(searching?!collapsed.includes(f.id):family===f.id)&&f.sources.map(source=>{
          const key=JSON.stringify([f.id,source.name])
          const expanded=!collapsed.includes(key)
          const count=source.variants.filter(m=>m.installed||status?.models.some(n=>n.id===m.id&&n.ready)).length
          return <section className="quant-group" key={source.name}>
          <h3><button className="quant-toggle" onClick={()=>toggle(key)} aria-expanded={expanded}>
            <ChevronRight/><span>{source.name}</span><small>{source.variants.length} {tr("个版本")}</small>
            {!!count&&<small className="source-installed">{tr("已下载")} {count}</small>}
          </button></h3>
          {expanded&&source.variants.map(m=>{
            const local=status?.models.find(n=>n.id===m.id)
            const installed=m.installed||!!local?.ready
            const removing=status?.jobs.some(job=>job.kind==="remove"&&job.model===m.id&&job.state==="running")
            const slow=m.fit==="may run slower"
            const amount=m.remaining??m.gb
            const bytes=amount===0?tr("文件已在本地"):size(amount)
            const note=hint(m)
            return <div className={"variant"+(installed?" installed":"")} key={m.family+"-"+(m.id||m.name)}>
              <div className="grow">
                <strong>{m.name}</strong>{installed&&<span className="model-badge green"><Check/>{tr("已下载")}</span>}
                <small>{note}{slow&&<span className="slow-fit"> {tr("· 此设备运行可能较慢")}</span>}</small>
              </div>
              <div className="quant-size">
                <span>{installed&&!m.gb&&local?tr("本地")+" "+size(local.gb):amount===0?bytes:(m.remaining!=null?tr("还需下载")+" ":tr("下载")+" ")+bytes}</span>
                <small>{tr("内存 + 显存预计")} {size(m.memory)}</small>
              </div>
              {installed?<span className="quant-installed">
                <button className="glyph" disabled={busy||!local||!!local.alias||!m.id}
                  title={tr("移除此版本")} aria-label={tr("移除 {0}",source.name+" · "+m.name)} onClick={async()=>{
                    const running=status?.instances.some(i=>i.model===m.id)
                    const details:[string,string][]=[[tr("模型"),f.name],[tr("量化来源"),source.name],[tr("版本"),m.name],[tr("当前下载目录"),status?.folder||tr("默认模型目录")]]
                    if(local?.sharedBytes)details.push([tr("保留共享文件"),diskSize(local.sharedBytes/1e9)])
                    if(local?.removableGb!=null)details.push([tr("预计释放空间"),diskSize(local.removableGb)])
                    if(await ask({
                      title:tr("移除已下载的版本？"),
                      description:tr("将删除此版本的配置和专用文件。共享文件会保留，直到移除最后一个使用它们的版本。"),
                      details,
                      warning:(running?tr("将先卸载此版本。"):"")+tr("使用同一份文件的其他应用也会受到影响。此操作无法撤销。"),
                      confirm:tr("确认移除"),destructive:true
                    }))act("removeModel",{id:m.id,family:m.family,version:m.name,confirmed:true,sharedBytes:local?.sharedBytes,removableGb:local?.removableGb})
                  }}>{removing?<LoaderCircle className="spin"/>:<Trash2/>}</button>
              </span>:<button className="small" disabled={busy||m.offered===false} onClick={e=>act("install",{
                anchor:e.currentTarget,id:m.id,family:m.family,model:m.name,title:f.name,source:source.name,
                note,memory:size(m.memory),slow,loaded:!!status?.instances.length
              })}>{pending==="install:"+m.id?<LoaderCircle className="spin" aria-label={tr("正在检查存储空间…")}/>:amount===0?tr("安装"):tr("下载")}</button>}
            </div>
          })}
        </section>})}
      </section>)}
      {!visible.length&&<p className="pref-empty">{catalog.length?tr("没有匹配的模型"):status?.error||tr("正在读取模型目录…")}</p>}
    </Group>
  </>
}
export function Updates({status,act,busy,checkRef,visible,pending,restart}:RuntimeProps&{
  checkRef:Ref<HTMLButtonElement>,visible:boolean,pending:boolean,restart:()=>void
}){
  const job=status?.jobs.find(j=>j.kind==="update")
  const [report,setReport]=useState<{rows:ComponentUpdate[],previous?:string}>({rows:[],previous:job?.state==="running"?undefined:job?.id})
  const [error,setError]=useState(""),[checking,setChecking]=useState(false)
  const [refresh,reload]=useState(0)
  const jobs=status?.jobs.filter(j=>j.kind==="install"||j.kind==="update").map(j=>j.id+j.state).join()
  const clear=()=>setReport({rows:[],previous:job?.id})
  const check=async()=>{
    setError("");setChecking(true);clear();reload(n=>n+1)
    try{setReport({rows:await rpc<ComponentUpdate[]>("updates"),previous:job?.id})}catch(e){setError((e as Error).message)}
    finally{setChecking(false)}
  }
  // Completed jobs stay in status. Only let a newer job supersede a fresh check.
  const updating=pending||job?.state==="running"
  const updates=job?.updates&&job.id!==report.previous?job.updates:report.rows
  const rows=updating?updates.map(row=>canUpdate(row)&&!row.phase?{...row,phase:"queued"}:row):updates
  const available=rows.filter(canUpdate)
  const control=rows.find(row=>row.id==="control"),engine=rows.find(row=>row.id==="engine")
  const loaded=!!status?.instances.length
  const install=async()=>{
    if(await ask({
      title:tr("安装更新"),description:tr("将从官方签名源下载并安装以下组件。"),
      details:available.map(t=>[
        t.id==="control"?tr("控制组件"):t.id==="engine"?tr("通用引擎"):t.title||t.id,
        (t.installed||tr("未安装"))+" → "+(t.offered||tr("最新版本"))+(t.size?" · "+(t.size/1048576).toFixed(1)+" MB":"")
      ]),confirm:tr("安装更新")
    }))act("update")
  }
  return <>
    <Group title={tr("推理组件")} action={<div className="update-actions">
      <button ref={checkRef} title={tr("检查更新 (Ctrl+R)")} className="plain" disabled={busy||checking} onClick={check}>{checking?<LoaderCircle className="spin"/>:<RefreshCw/>}{checking?tr("检查中…"):tr("检查更新")}</button>
      {updating?<button className="apply" disabled><LoaderCircle className="spin"/>{tr("更新中…")}</button>:
        available.length>0&&<button className="apply" disabled={busy||loaded} onClick={install}><Download/>{tr("安装更新")}</button>}
    </div>}>
      <Field icon={Cpu} label={tr("控制组件")} info="Strata Control">
        <UpdateVersion version={status?status.control||control?.installed||tr("版本未知"):tr("正在读取…")} row={control} restart={status?.controlRestart}/>
        {status?.controlRestart&&<button className="plain" disabled={busy||checking} onClick={restart}><RotateCcw/>{tr("重启 Prism")}</button>}
      </Field>
      <Field icon={Box} label={tr("通用引擎")} info={tr("管理本机模型的加载与推理。")}>
        <UpdateVersion version={status?status.engine||engine?.installed||(status.error?tr("版本未知"):tr("未安装")):tr("正在读取…")} row={engine}/>
      </Field>
    </Group>
    <p className="pref-hint">{loaded&&available.length>0&&<span className="red">{tr("请先卸载运行中的模型。")} </span>}
      {tr("通过官方签名源检查控制组件、通用引擎及已安装的专用引擎。控制组件更新后需重启 Prism。")}
      {tr("更新生效后，模型默认值会自动同步，手动设置会保留。")}</p>
    {error&&<p className="error">{error}</p>}
    {visible&&<Engines refresh={refresh+"-"+jobs} loaded={loaded} busy={busy||checking} updates={rows}
      act={async(method,p)=>{clear();await act(method,p)}}/>}
  </>
}
