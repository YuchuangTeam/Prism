import {useEffect,useState} from "react"
import {FolderOpen,RefreshCw,Trash2,X} from "lucide-react"
import {featureIcons} from "./Icons"
import {Choice} from "./Choice"
import {Field,Group,Switch} from "./Preferences"
import {SearchField} from "./SearchField"
import {rpc,type Config} from "./bridge"
import {ask,reportError} from "./Dialog"
import {tr} from "./i18n"

type Entry={id:string,name:string,location:string,time:string}

function BrowserRecords({downloads}:{downloads:boolean}){
  const [rows,show]=useState<Entry[]>(),[query,search]=useState(""),[limit,more]=useState(30)
  const [pending,wait]=useState(false)
  const label=downloads?tr("搜索文件名或路径"):tr("搜索标题或网址")
  async function load(id?:string){
    if(id==="*"&&!await ask({title:downloads?tr("清空下载记录？"):tr("清空浏览历史？"),
      description:downloads?tr("已下载的文件会保留。"):tr("网站登录状态会保留。"),confirm:tr("清空"),destructive:true}))return
    wait(true)
    try{show(await rpc<Entry[]>(id?"forgetRecord":"browserRecords",{downloads,id}))}
    catch(e){reportError(e as Error)}finally{wait(false)}
  }
  useEffect(()=>{void load()},[])
  const list=rows?.filter(row=>(row.name+" "+row.location).toLowerCase().includes(query.trim().toLowerCase()))
  return <div className="record-list">
    <div className="pref-actions">
      <SearchField label={label} value={query} onChange={v=>{search(v);more(30)}}/>
      <button className="glyph" title={tr("刷新列表")} aria-label={tr("刷新列表")} disabled={pending} onClick={()=>load()}><RefreshCw/></button>
      <button className="plain" disabled={pending||!rows?.length} onClick={()=>load("*")}>{tr("清空")}</button>
    </div>
    {list?.slice(0,limit).map(row=><div className="record-item" key={row.id}>
      <div className="grow">
        <button className="record-link" title={row.location} onClick={()=>void (downloads?
          rpc("showDownload",{id:row.id}):rpc("browse",{url:row.location})).catch(reportError)}>
          {downloads&&<FolderOpen/>}{row.name}
        </button>
        <small title={row.location}>{row.location}</small>
      </div>
      <small>{new Date(row.time).toLocaleString()}</small>
      <button className="glyph" disabled={pending} aria-label={tr("移除记录")} title={tr("移除记录")} onClick={()=>load(row.id)}><Trash2/></button>
    </div>)}
    {!list?.length&&<p className="pref-empty">{pending?tr("正在读取设置…"):tr("暂无记录")}</p>}
    {list&&list.length>limit&&<div className="pref-actions"><button className="plain" onClick={()=>more(limit+30)}>{tr("显示更多")}</button></div>}
  </div>
}

export function BrowserPanel({cfg,update}:{cfg:Config,update:(value:Config)=>void}){
  const [url,type]=useState(""),[pending,wait]=useState(false),[address,open]=useState(false)
  const [records,manage]=useState<"visits"|"downloads">()
  const [cleared,done]=useState(false)
  const {recordHistory,askDownload,downloadFolder}=cfg.browser
  async function change(key:string,enabled:boolean){
    wait(true)
    try{update(await (key==="folder"?rpc<Config>("downloadFolder",{reset:!enabled}):rpc<Config>("browserSetting",{key,enabled})))}
    catch(e){reportError(e as Error)}finally{wait(false)}
  }
  async function clear(){
    if(!await ask({title:tr("清理浏览数据？"),description:tr("将关闭内置浏览器窗口并清除浏览历史、Cookie 和缓存。下载记录、文件和对话会保留。"),
      warning:tr("进行中的下载可能中断。"),confirm:tr("清理"),destructive:true}))return
    wait(true)
    try{await rpc("clearBrowser");manage(undefined);done(true)}
    catch(e){reportError(e as Error)}finally{wait(false)}
  }
  function manager(kind:"visits"|"downloads"){
    const label=kind==="visits"?tr("管理浏览历史"):tr("管理下载记录")
    return <button className="plain" aria-expanded={records===kind} aria-label={label} disabled={pending}
      onClick={()=>{done(false);manage(records===kind?undefined:kind)}}>{records===kind?tr("收起"):tr("管理")}</button>
  }
  const web=tr("网页链接打开方式"),history=tr("记录浏览历史"),askLocation=tr("下载前询问保存位置")
  return <div className="feature-page">
    <div className="pref-intro">
      <span className="grow">{tr("浏览和下载记录仅保存在本机。内置浏览器使用独立的临时会话，网页不能调用 Prism 工具。")}</span>
      <button className="glyph" aria-expanded={address} title={tr("打开网页")} aria-label={tr("打开网页")} onClick={()=>open(!address)}>
        {address?<X/>:<featureIcons.browser/>}
      </button>
    </div>
    <Group title="">
      <Field label={web} info={tr("选择在 Prism 中点击网页链接时使用的浏览器。")}>
        <Choice title={web} value={cfg.builtInBrowser?"in":"out"} options={{in:tr("Prism 内置浏览器"),out:tr("系统默认浏览器")}}
          disabled={pending} set={value=>change("builtInBrowser",value==="in")}/>
      </Field>
      {address&&<form className="pref-actions" onSubmit={e=>{e.preventDefault();void rpc("browse",{url:url.trim()}).catch(reportError)}}>
        <input autoFocus className="grow" aria-label={tr("网页地址")} autoComplete="off" type="url" placeholder="https://example.org" value={url} onChange={e=>type(e.target.value)} required/>
        <button type="submit" className="apply" disabled={!url.trim()}>{tr("打开")}</button>
      </form>}
    </Group>
    <Group title={tr("历史与网站数据")}>
      <Field label={history} info={tr("最多保留 90 天，关闭后停止新增记录。")}>
        <Switch label={history} on={recordHistory} disabled={pending} set={v=>change("recordHistory",v)}/>
      </Field>
      <Field label={tr("历史记录")} info={tr("搜索标题或网址")}>{manager("visits")}</Field>
      {records==="visits"&&<BrowserRecords downloads={false}/>}
      <Field label={tr("清理浏览数据")} info={cleared?<span role="status">{tr("浏览数据已清理")}</span>:tr("清理网站数据后，需要重新登录网站。")}>
        <button className="plain" onClick={clear} disabled={pending}>{tr("清理")}</button>
      </Field>
    </Group>
    <Group title={tr("下载")}>
      <Field label={tr("保存位置")} info={downloadFolder||tr("系统下载文件夹")}>
        {downloadFolder&&<button className="plain" disabled={pending} onClick={()=>change("folder",false)}>{tr("恢复默认")}</button>}
        <button className="plain" disabled={pending} onClick={()=>change("folder",true)}>{tr("更改")}</button>
      </Field>
      <Field label={askLocation} info={tr("每次下载时选择本机文件夹。")}>
        <Switch label={askLocation} on={askDownload} disabled={pending} set={v=>change("askDownload",v)}/>
      </Field>
      <Field label={tr("历史下载记录")} info={tr("点击文件名打开所在文件夹。移除记录会保留文件。")}>{manager("downloads")}</Field>
      {records==="downloads"&&<BrowserRecords downloads/>}
    </Group>
  </div>
}
