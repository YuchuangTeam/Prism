import {tr} from "./i18n"
import {useLayoutEffect,useRef,useState} from "react"
import {Check,Eye,EyeOff,LoaderCircle,Plus,Trash2,X} from "lucide-react"
import {Choice} from "./Choice"
import {ask} from "./Dialog"
import {ModelIcon} from "./ModelIcon"
import {compareModelNames} from "./catalog"
import {ModelCapabilities,draftIssue,modelDraft,type Draft} from "./ModelCapabilities"
import {contextSize,protocols,rpc,type Config,type RemoteModel} from "./bridge"
import "./models.css"

type Props={cfg:Config,busy:boolean,selected:string,choose:(id:string)=>void,update:(data:Config)=>void,notify:(message:string)=>void}
function validAddress(value:string){
  try{const u=new URL(value);return ["http:","https:"].includes(u.protocol)&&!u.username&&!u.password&&!u.search&&!u.hash}catch{return false}
}
function ModelEditor({model,hasKey,close,done}:{model?:RemoteModel,hasKey:boolean,close:()=>void,done:(data:Config)=>void}){
  const dialog=useRef<HTMLDialogElement>(null)
  const outside=useRef(false)
  const edited=useRef(false)
  const [protocol,setProtocol]=useState<RemoteModel["protocol"]>(model?.protocol||"chat")
  const [baseUrl,setUrl]=useState(model?.baseUrl||""),[apiKey,setKey]=useState("")
  const [visible,reveal]=useState(false),[clearKey,clear]=useState(false)
  const [rows,setRows]=useState<Draft[]>(()=>[modelDraft(model)])
  const [advanced,next]=useState(false),[saving,save]=useState(false),[error,warn]=useState("")
  useLayoutEffect(()=>{
    const d=dialog.current!
    const update=()=>window.dispatchEvent(new Event("prism:dialog"))
    d.showModal();update()
    return()=>{d.close();update()}
  },[])
  async function dismiss(){
    if(saving)return
    if(edited.current&&!await ask({
      title:tr("放弃未保存的模型配置？"),
      description:tr("关闭后，本次填写的接口地址、模型 ID、模型能力和 API 密钥都不会保存。"),
      cancel:tr("继续编辑"),confirm:tr("放弃更改"),destructive:true
    }))return
    close()
  }
  const messages=protocol==="messages"
  const setApi=(key:string)=>{
    if(key===protocol)return
    edited.current=true
    setProtocol(key as RemoteModel["protocol"])
    setRows(rows.map(m=>({...m,mode:"default",efforts:[]})))
  }
  function updateRows(next:Draft[]){
    edited.current=true
    warn("");setRows(next)
  }
  const patch=(i:number,fields:Partial<Draft>)=>updateRows(rows.map((row,k)=>i===k?{...row,...fields}:row))
  const ids=rows.map(r=>r.modelId.trim())
  const issues=rows.map(m=>draftIssue(m,ids))
  const valid=validAddress(baseUrl)&&ids.every(Boolean)&&new Set(ids).size===ids.length&&(!advanced||!issues.some(Boolean))
  async function submit(){
    if(!valid||saving)return
    warn("")
    if(!advanced){next(true);return}
    save(true)
    try{done(await rpc<Config>("remoteSave",{id:model?.id,protocol,baseUrl,apiKey,clearKey,models:rows.map(r=>({...r,displayName:r.displayName?.trim(),context:r.contexts.at(-1)||0}))}))}
    catch(e){save(false);warn((e as Error).message)}
  }
  return <dialog ref={dialog} className="prism-dialog detailed remote-dialog" aria-label={advanced?tr("配置模型能力"):model?tr("编辑模型"):tr("添加模型")}
    onCancel={e=>{e.preventDefault();void dismiss()}}
    onPointerDown={e=>{outside.current=e.target===e.currentTarget}}
    onClick={e=>{if(outside.current&&e.target===e.currentTarget)void dismiss()}}>
    <form className="dialog-surface" onInput={()=>{edited.current=true}} onSubmit={e=>{e.preventDefault();void submit()}}>
      <header><h2>{advanced?tr("配置模型能力"):model?tr("编辑模型"):tr("添加模型")}</h2><button type="button" aria-label={tr("关闭弹框")} className="dialog-x" disabled={saving} onClick={dismiss}><X/></button></header>
      <section className="dialog-body" key={String(advanced)}>
        {!advanced?<div className="model-form">
          <div>{tr("供应商")}<Choice title={tr("供应商")} value={messages?"anthropic":"openai"} set={v=>setApi(v==="anthropic"?"messages":"chat")} options={{openai:tr("OpenAI 兼容"),anthropic:tr("Anthropic 兼容")}}/></div>
          <div>{tr("API 类型")}<Choice title={tr("API 类型")} value={protocol} set={setApi} disabled={messages} options={messages?{messages:"Messages API"}:{chat:"Chat Completions API",responses:"Responses API"}}/></div>
          <div><label>{tr("接口地址")}<input type="url" autoComplete="off" spellCheck={false} value={baseUrl} placeholder={messages?"https://api.anthropic.com/v1":"https://api.example.com/v1"} onChange={e=>setUrl(e.target.value)}/></label>
            {/^http:/i.test(baseUrl)&&<p className="dialog-warning">{tr("HTTP 会明文传输密钥和对话内容。请仅连接可信服务。")}</p>}</div>
          <div>{tr("API 密钥")}
            <div className="model-inline secret">
              <input aria-label={tr("API 密钥")} type={visible?"text":"password"} autoComplete="new-password" spellCheck={false} disabled={clearKey} placeholder={hasKey?tr("留空沿用当前密钥"):tr("可选，按服务要求填写")} value={apiKey} onChange={e=>setKey(e.target.value)}/>
              <button type="button" aria-label={visible?tr("隐藏密钥"):tr("显示密钥")} onClick={()=>reveal(!visible)}>{visible?<EyeOff/>:<Eye/>}</button>
            </div>
            {hasKey&&<label className="clear-key"><input type="checkbox" checked={clearKey} onChange={e=>{clear(e.target.checked);setKey("")}}/>{tr("清除已保存的密钥")}</label>}
          </div>
          <div><div className="model-inline">{tr("模型 ID")}{!model&&<button type="button" disabled={rows.length>=32} onClick={()=>updateRows([...rows,modelDraft()])}><Plus/>{tr("添加模型 ID")}</button>}</div>
            {rows.map((m,i)=><div className="model-inline" key={i}>
              <input aria-label={tr("模型 ID")+" "+(i+1)} spellCheck={false} maxLength={256} placeholder={model?tr("填写服务提供的完整模型 ID"):tr("填写模型 ID，支持粘贴多行")} value={m.modelId}
                onPaste={e=>{
                  if(model)return
                  const names=e.clipboardData.getData("text/plain").split(/\r?\n/).map(s=>s.trim()).filter(Boolean)
                  if(names.length<2)return
                  e.preventDefault()
                  if(rows.length+names.length-1>32||names.some(n=>n.length>256)){warn(tr("每次最多添加 32 个模型，每个 ID 最长 256 个字符。"));return}
                  updateRows([...rows.slice(0,i),...names.map((modelId,k)=>({...k?modelDraft():m,modelId})),...rows.slice(i+1)])
                }}
                onChange={e=>patch(i,{modelId:e.target.value})}/>
              {rows.length>1&&<button type="button" aria-label={tr("移除模型 ID")+" "+(i+1)} onClick={()=>updateRows(rows.filter((_,k)=>k!==i))}><Trash2/></button>}
            </div>)}
            {new Set(ids.filter(Boolean)).size!==ids.filter(Boolean).length&&<small className="red">{tr("模型 ID 重复")}</small>}
          </div>
        </div>:<div className="capability-list">
          {rows.map((m,i)=><ModelCapabilities key={i} index={i} row={m} protocol={protocol} patch={fields=>patch(i,fields)} issue={issues[i]}/>)}
          <p>{tr("对话、附件及工具结果将发往")} {baseUrl}{tr("。请按服务支持的能力配置。")}</p>
        </div>}
        {!advanced&&error&&<p className="red" role="alert">{error}</p>}
      </section>
      <footer>{advanced&&error&&<span role="alert" className="red">{error}</span>}<button type="button" className="dialog-cancel" disabled={saving} onClick={()=>{if(advanced){next(false);warn("")}else void dismiss()}}>{advanced?tr("返回"):tr("取消")}</button>
        <button type="submit" className="dialog-accept" disabled={saving||!valid}>{advanced?saving?tr("保存中…"):model?tr("保存"):tr("校验并添加模型"):tr("下一步")}</button>
      </footer>
    </form>
  </dialog>
}
export function RemoteModels({cfg,busy,selected,choose,update,notify}:Props){
  const [edit,show]=useState<RemoteModel|null>()
  const [testing,test]=useState("")
  const models=[...cfg.remotes||[]].sort((a,b)=>compareModelNames(a.displayName||a.modelId,b.displayName||b.modelId))
  async function remove(r:RemoteModel){
    if(!await ask({title:tr("删除自定义模型？"),description:tr("移除")+" "+r.modelId+" "+tr("和关联密钥。历史对话将保留。"),confirm:tr("删除"),destructive:true}))return
    try{update(await rpc<Config>("remoteDelete",{id:r.id}))}catch(e){notify((e as Error).message)}
  }
  async function probe(r:RemoteModel){
    if(!await ask({title:tr("测试连接？"),description:tr("向 {0} 发送一条简短测试消息，服务可能计费。",r.baseUrl),confirm:tr("测试连接")}))return
    test(r.id)
    try{await rpc("remoteTest",{id:r.id});notify(tr("已连接")+" "+r.modelId)}
    catch(e){notify((e as Error).message)}finally{test("")}
  }
  return <>
    <div className="group-head"><h2>{tr("自定义模型")}</h2><button className="plain" disabled={busy} onClick={()=>show(null)}><Plus/>{tr("添加模型")}</button></div>
    <div className="pref-card remote-list">
      {!models.length&&<p className="pref-empty">{tr("添加兼容 OpenAI 或 Anthropic 接口的模型后，即可在对话中使用。")}</p>}
      {models.map(m=><div className="remote-entry" key={m.id}>
        <button className="remote-name" title={m.baseUrl} disabled={busy} onClick={()=>choose(m.id)}>
          <ModelIcon name={m.modelId} id={m.id}/><span>{m.displayName||m.modelId}{m.id===selected&&<span className="model-badge"><Check/>{tr("已选")}</span>}
            <small>{m.displayName&&m.displayName!==m.modelId&&m.modelId+" · "}{new URL(m.baseUrl).host} · {protocols[m.protocol]}{m.context?" · "+contextSize(m.defaultContext||m.context):""}</small></span>
        </button>
        <div className="model-inline">
          <button className="plain" disabled={!!testing||busy} onClick={()=>probe(m)}>{testing===m.id?<LoaderCircle className="spin"/>:tr("测试连接")}</button>
          <button className="plain" disabled={busy||!!testing} onClick={()=>show(m)}>{tr("编辑")}</button>
          <button className="glyph" aria-label={tr("删除自定义模型")} title={tr("删除自定义模型")} disabled={busy||!!testing} onClick={()=>remove(m)}><Trash2/></button>
        </div>
      </div>)}
    </div>
    {edit!==undefined&&<ModelEditor model={edit||undefined} hasKey={!!edit&&cfg.keys.includes(edit.id)} close={()=>show(undefined)} done={data=>{update(data);show(undefined);notify(tr("已保存自定义模型"))}}/>}
  </>
}
