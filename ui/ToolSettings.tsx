import {useEffect,useState} from "react"
import {KeyRound,CalendarClock,Database,Plug,Images,AudioLines,Terminal,Plus,Trash2,Copy} from "lucide-react"
import {rpc} from "./bridge"
import {tr} from "./i18n"
import {ask,reportError} from "./Dialog"
import {Field,Group} from "./Preferences"
import {Choice} from "./Choice"

const icons={http:KeyRound,mcp:Plug,stdio:Terminal,image:Images,speech:AudioLines,mysql:Database,postgres:Database}
type Kind=keyof typeof icons
type Service={id:string,name:string,kind:Kind,address:string,model:string,local:boolean}
const empty={name:"",kind:"mcp" as Kind,address:"",model:"",account:"",secret:""}

export function Integrations(){
  const [services,list]=useState<Service[]>([]),[draft,set]=useState<typeof empty>()
  const [busy,lock]=useState(false)
  useEffect(()=>{rpc<Service[]>("services").then(rows=>list(rows||[])).catch(reportError)},[])
  const kinds={http:tr("HTTP 认证"),mcp:"MCP · HTTP",stdio:"MCP · stdio",image:tr("图片模型"),speech:tr("语音识别"),mysql:"MySQL",postgres:"PostgreSQL"}
  const kind=draft?.kind||"mcp",db=kind==="mysql"||kind==="postgres",stdio=kind==="stdio",http=kind==="http"
  const placeholders={http:"https://api.example.com",mcp:"http://127.0.0.1:8000/mcp",stdio:"C:\\Tools\\server.exe",image:"http://127.0.0.1:8000/v1",speech:"http://127.0.0.1:8000/v1",mysql:"127.0.0.1:3306",postgres:"127.0.0.1:5432"}
  async function save(id?:string){
    if(busy)return
    if(id&&!await ask({title:tr("移除此工具连接？"),description:tr("移除后，对话将无法使用这个服务。"),confirm:tr("移除"),destructive:true}))return
    lock(true)
    try{
      list(await rpc<Service[]>(id?"serviceDelete":"serviceAdd",id?{id}:draft))
      set(undefined)
    }catch(e){reportError(e as Error)}
    finally{lock(false)}
  }
  function input(key:keyof typeof empty,label:string,placeholder="",required=false){
    return draft&&<label>{label}<input value={draft[key]} type={key==="secret"?"password":"text"} placeholder={placeholder} required={required}
      onChange={e=>set({...draft,[key]:e.target.value})} autoComplete="off" spellCheck={false}/></label>
  }
  return <>
    <Group title={tr("工具连接")} action={!draft&&<button className="plain" onClick={()=>set(empty)}><Plus/>{tr("添加连接")}</button>}>
      {!services.length&&!draft&&<p className="pref-empty">{tr("可连接 MCP 服务器、HTTP 认证、图片模型、语音识别和数据库。")}</p>}
      {services.map(s=><Field key={s.id} icon={icons[s.kind]} label={s.name} info={[kinds[s.kind],s.local?tr("本机"):tr("外部服务"),s.address].join(" · ")}>
        <button className="glyph" disabled={busy} aria-label={tr("移除")+" "+s.name} onClick={()=>save(s.id)}><Trash2/></button>
      </Field>)}
      {draft&&<form className="tool-link" onSubmit={e=>{e.preventDefault();void save()}}>
        <Field label={tr("服务类型")} icon={icons[kind]}>
          <Choice title={tr("服务类型")} value={kind} options={kinds} set={v=>set({...empty,kind:v as Kind,model:v==="http"?"Authorization":""})}/>
        </Field>
        {input("name",tr("连接名称"),"",true)}
        {input("address",stdio?tr("程序路径"):db?tr("主机与端口"):tr("服务地址"),placeholders[kind],true)}
        {http&&<Field label={tr("认证请求头")} icon={KeyRound}>
          <Choice title={tr("认证请求头")} value={draft.model} options={{Authorization:"Authorization","X-API-Key":"X-API-Key",Cookie:"Cookie"}} set={v=>set({...draft,model:v,secret:""})}/>
        </Field>}
        {kind!=="mcp"&&!http&&input("model",stdio?tr("启动参数"):db?tr("数据库名称"):tr("模型 ID"),stdio?'["server.js"]':"",!stdio)}
        {db&&input("account",tr("只读账号"),"",true)}
        {input("secret",http?tr("请求头的值"):db?tr("密码"):stdio?"MCP_TOKEN":tr("API 密钥"),http&&draft.model==="Authorization"?"Bearer …":"",http)}
        <small>{http?tr("只填写 HTTPS 站点地址，不带路径。模型通过连接名称调用，凭据仅发送给该站点。请使用权限受限的凭据。"):db?tr("使用只读账号。非本机数据库需要可信的 TLS 证书。"):stdio?tr("仅添加可信程序。调用时会以当前用户身份启动，参数使用 JSON 数组。"):
          kind==="mcp"?tr("使用 Streamable HTTP 协议。密钥通过 Bearer 请求头发送。"):tr("填写兼容接口的基础地址和模型 ID。外部服务会收到提示词或所选文件。")}</small>
        <div><button type="button" className="plain" disabled={busy} onClick={()=>set(undefined)}>{tr("取消")}</button>
          <button type="submit" className="primary" disabled={busy}>{tr("保存")}</button></div>
      </form>}
    </Group>
    <p className="pref-hint">{tr("同类模型优先使用本机连接，调用失败时不会自动转到外部服务。连接信息由当前 Windows 账户加密保存。")}</p>
  </>
}

type Job={summary:{id:string,title:string,state:string,scheduled:boolean,paused:boolean,at?:string,cron:string,webhook:boolean,last?:string},command:string,log:string,hook?:string}
export function Jobs(){
  const [jobs,list]=useState<Job[]>([]),[notice,notify]=useState("")
  const labels:Record<string,string>={done:tr("已完成"),failed:tr("失败"),stopped:tr("已停止"),waiting:tr("等待执行"),running:tr("运行中"),blocked:tr("需要授权或检查工作区")}
  useEffect(()=>{
    let active=true,handle:number
    const refresh=()=>rpc<Job[]>("jobs").then(rows=>{
      if(!active)return
      list(rows||[])
      if(rows?.length)handle=window.setTimeout(refresh,2500)
    }).catch(reportError)
    void refresh()
    return ()=>{active=false;clearTimeout(handle)}
  },[])
  async function act(id:string,action:string){
    if(action==="delete"&&!await ask({title:tr("删除任务？"),description:tr("运行中的任务将停止，任务记录会被移除。"),confirm:tr("删除"),destructive:true}))return
    try{
      if(action==="hook"){await rpc("copyWebhook",{id});notify(tr("已复制本机调用命令，包含私密令牌。"));return}
      list(await rpc<Job[]>("jobAction",{id,action}))
    }catch(e){reportError(e as Error)}
  }
  return <>
    <Group title={tr("定时与后台任务")}>
      {!jobs.length&&<p className="pref-empty">{tr("暂无任务。可在对话中创建定时、Cron、Webhook 或后台任务。")}</p>}
      {jobs.map(({summary:j,command,log,hook})=>{
        const when=j.at?new Date(j.at).toLocaleString():j.webhook?"Webhook":j.cron
        const state=j.paused&&j.state==="waiting"?tr("已暂停"):labels[j.state]
        return <section key={j.id} className="tool-job">
          <Field icon={j.scheduled?CalendarClock:Terminal} label={j.title} info={[when,state,j.last&&new Date(j.last).toLocaleString()].filter(Boolean).join(" · ")}>
            {hook&&<button className="glyph" aria-label={tr("复制 Webhook 命令")} onClick={()=>act(j.id,"hook")}><Copy/></button>}
            {j.state==="running"?<button className="plain" onClick={()=>act(j.id,"stop")}>{tr("停止")}</button>:
              j.scheduled&&<>
                {!j.at&&<button className="plain" onClick={()=>act(j.id,j.paused?"resume":"pause")}>{j.paused?tr("继续"):tr("暂停")}</button>}
                <button className="plain" onClick={()=>act(j.id,"run")}>{tr("运行一次")}</button>
              </>}
            <button className="glyph" aria-label={tr("删除")+" "+j.title} onClick={()=>act(j.id,"delete")}><Trash2/></button>
          </Field>
          <details><summary>{tr("命令与输出")}</summary><pre>{command}{"\n\n"}{log}</pre></details>
        </section>
      })}
    </Group>
    <p className="pref-hint" role="status">{notice||tr("仅在 Prism 运行时触发，使用本机时间。权限收紧后任务会暂停。Webhook 仅接受带令牌的本机 POST 请求。")}</p>
  </>
}
