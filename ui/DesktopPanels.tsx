import {useEffect,useState} from "react"
import {SquareStack,Minus,Pencil,Plus,RefreshCw,Square,Trash2} from "lucide-react"
import {featureIcons} from "./Icons"
import {Field,Group,Switch} from "./Preferences"
import {rpc,type Config} from "./bridge"
import {ask,reportError} from "./Dialog"
import {tr} from "./i18n"

type Connection={kind:"ssh",id:string,name:string,host:string,port:number,user:string}
function endpoint(c:Connection){
  return (c.user?c.user+"@":"")+(c.host.includes(":")?"["+c.host+"]":c.host)+":"+c.port
}
export function ConnectionsPanel(){
  const kind="ssh"
  const blank:Connection={kind,id:"",name:"",host:"",port:22,user:""}
  const [saved,setSaved]=useState<Connection[]>()
  const [draft,edit]=useState<Connection>(),[pending,wait]=useState(false)
  useEffect(()=>{
    let closed=false
    rpc<Connection[]>("connections").then(list=>{if(!closed)setSaved(list)}).catch(reportError)
    return()=>{closed=true}
  },[])
  const items=saved?.filter(c=>c.kind===kind)
  if(!items)return <p className="help">{tr("正在读取设置…")}</p>
  const item=draft||(!items.length?blank:undefined)
  async function change(value:Connection,remove=false){
    if(pending)return
    if(remove&&!await ask({title:tr("移除连接？"),description:value.name+" · "+endpoint(value),destructive:true,confirm:tr("移除")}))return
    wait(true)
    try{
      setSaved(await rpc<Connection[]>(remove?"removeConnection":"saveConnection",value))
      edit(undefined)
    }catch(e){reportError(e as Error)}finally{wait(false)}
  }
  return <>
    {item&&<Group title={item.id?tr("编辑连接"):tr("添加连接")}>
      <form autoComplete="off" className="pref-editor" onSubmit={e=>{e.preventDefault();void change(item)}}>
        <div className="connection-fields">
          <label>{tr("名称")}<input required maxLength={80} value={item.name} onChange={e=>edit({...item,name:e.target.value})}/></label>
          <label>{tr("用户名")}<input maxLength={128} value={item.user} placeholder={tr("可选")} onChange={e=>edit({...item,user:e.target.value})}/></label>
          <label>{tr("主机名或 IP 地址")}<input required spellCheck={false} maxLength={253} placeholder="example.org" value={item.host} onChange={e=>edit({...item,host:e.target.value})}/></label>
          <label>{tr("端口")}<input required type="number" min={1} max={65535} value={item.port||""} onChange={e=>edit({...item,port:Number(e.target.value)})}/></label>
        </div>
        <div className="editor-controls">
          <span className="grow"/>
          {!!items.length&&<button type="button" className="plain" disabled={pending} onClick={()=>edit(undefined)}>{tr("取消")}</button>}
          <button type="submit" className="apply" disabled={pending||!item.host.trim()||!item.name.trim()||!item.port}>{tr("保存")}</button>
        </div>
      </form>
    </Group>}
    {!!items.length&&<Group title={tr("已保存的连接")} action={!item&&<button className="plain" onClick={()=>edit(blank)}><Plus/>{tr("添加连接")}</button>}>
      {items.map(c=><Field key={c.id} icon={featureIcons[kind]} label={c.name} info={endpoint(c)}>
        <button className="glyph" title={tr("编辑")} aria-label={tr("编辑")} disabled={pending||!!item} onClick={()=>edit(c)}><Pencil/></button>
        <button className="glyph" title={tr("移除")} aria-label={tr("移除")} disabled={pending||!!item} onClick={()=>change(c,true)}><Trash2/></button>
        <button className="apply" disabled={pending||!!item} onClick={()=>rpc("connect",{id:c.id,kind}).catch(reportError)}>{tr("发起连接")}</button>
      </Field>)}
    </Group>}
    <p className="pref-hint">{tr("使用 Windows OpenSSH 客户端登录。")} {tr("连接信息由当前 Windows 账户加密保存。Prism 不保存密码，模型不能发起连接。")}</p>
  </>
}

type DesktopWindow={id:string,title:string,minimized:boolean,maximized:boolean}
export function DesktopPanel({cfg,update}:{cfg:Config,update:(value:Config)=>void}){
  const [windows,show]=useState<DesktopWindow[]>(),[pending,wait]=useState(false),[saving,toggle]=useState(false)
  async function refresh(id?:string,action?:string){
    wait(true)
    try{
      if(id){
        await rpc("windowAction",{id,action})
        await new Promise(resolve=>setTimeout(resolve,180))
      }
      show(await rpc<DesktopWindow[]>("windows"))
    }catch(e){reportError(e as Error)}finally{wait(false)}
  }
  async function change(enabled:boolean){
    toggle(true)
    try{update(await rpc<Config>("computerUse",{enabled}))}
    catch(e){reportError(e as Error)}finally{toggle(false)}
  }
  useEffect(()=>{void refresh()},[])
  const allow=tr("允许模型操控电脑")
  return <div className="feature-page">
    <div className="pref-intro">
      <span className="grow">{tr("开启后，模型可以读取窗口控件、操作内置浏览器，或截取主屏幕。界面文字和截图内容会交给当前模型，包括你选择的自定义模型服务。")}</span>
    </div>
    <Group title={tr("电脑操控")}>
      <Field label={allow} info={tr("默认关闭。开启后，模型可以操作工作区以外的应用。完全访问会直接执行点击、输入和打开应用等操作。")}>
        <Switch label={allow} on={!!cfg.computerUse} disabled={saving} set={v=>change(v)}/>
      </Field>
    </Group>
    <Group title={tr("当前桌面的窗口")} action={<button className="plain" disabled={pending} onClick={()=>refresh()}><RefreshCw/>{tr("刷新列表")}</button>}>
      {!windows?.length&&<p className="pref-empty">{pending?tr("正在读取设置…"):tr("没有可切换的窗口")}</p>}
      {windows?.map(w=><Field key={w.id} icon={featureIcons.desktop} label={w.title}
        info={w.minimized?tr("已最小化"):w.maximized?tr("已最大化"):undefined}>
        {!w.minimized&&<button className="glyph" disabled={pending} title={tr("最小化")} aria-label={tr("最小化")} onClick={()=>refresh(w.id,"minimize")}><Minus/></button>}
        {w.minimized||w.maximized?
          <button className="glyph" disabled={pending} title={tr("还原窗口")} aria-label={tr("还原窗口")} onClick={()=>refresh(w.id,"restore")}><SquareStack/></button>:
          <button className="glyph" disabled={pending} title={tr("最大化")} aria-label={tr("最大化")} onClick={()=>refresh(w.id,"maximize")}><Square/></button>}
        <button className="apply" disabled={pending} onClick={()=>refresh(w.id,"focus")}>{tr("切换到窗口")}</button>
      </Field>)}
    </Group>
    <p className="pref-hint">{tr("在对话中选择「每次询问」可逐次确认。选择「自动审批」会直接读取界面，操作前需要授权。关闭电脑操控会清除已授予的电脑操作权限。")}</p>
  </div>
}
