import {tr} from "./i18n"
import {useLayoutEffect,useRef,useState,type ReactNode} from "react"
import {Copy,Eye,EyeOff,KeyRound,LoaderCircle,Pencil,Plus,Trash2,X} from "lucide-react"
import {rpc,type Config,type ServiceKey} from "./bridge"
import {ask} from "./Dialog"
import {Group,Switch} from "./Preferences"
import {useTooltip} from "./useTooltip"
import "./service-keys.css"

type Props={items:ServiceKey[],update:(cfg:Config)=>void,notify:(message:string)=>void,anthropic:boolean}
type Mode="keep"|"generate"|"manual"
type Change={action:"add"|"edit",id?:string,name:string,mode:Mode,value?:string}|{action:"enable"|"disable"|"remove",id:string}

function KeyEditor({item,items,close,save}:{item?:ServiceKey,items:ServiceKey[],close:()=>void,save:(data:Change)=>Promise<void>}){
  const modes={keep:tr("保留原值"),generate:tr("自动生成"),manual:tr("手动填写")}
  const dialog=useRef<HTMLDialogElement>(null),outside=useRef(false)
  const [name,rename]=useState(item?.name||"")
  const [mode,choose]=useState<Mode>(item?"keep":"generate")
  const [value,enter]=useState(""),[visible,reveal]=useState(false)
  const [pending,setPending]=useState(false),[error,warn]=useState("")
  const manual=mode==="manual"
  const changed=!!value||name!==(item?.name||"")||mode!==(item?"keep":"generate")
  const duplicate=items.some(k=>k.id!==item?.id&&k.name.toLowerCase()===name.trim().toLowerCase())
  const valid=name.trim()&&!duplicate&&(!manual||/^[!-~]{24,4096}$/.test(value.trim()))
  useLayoutEffect(()=>{
    const el=dialog.current!
    const update=()=>window.dispatchEvent(new Event("prism:dialog"))
    el.showModal();update()
    el.querySelector("input")?.select()
    return ()=>{el.close();update()}
  },[])
  async function dismiss(){
    if(pending)return
    if(changed&&!await ask({title:tr("放弃未保存的密钥设置？"),description:tr("本次填写的名称和密钥值将被清除。"),
      cancel:tr("继续编辑"),confirm:tr("放弃更改"),destructive:true}))return
    close()
  }
  async function submit(){
    if(pending||!valid||!changed)return
    if(item&&mode!=="keep"&&!await ask({title:tr("替换 API 密钥？"),description:tr("「{0}」的旧密钥将失效。请在使用它的客户端更新密钥。",item.name),
      confirm:tr("替换密钥"),destructive:true}))return
    warn("");setPending(true)
    try{
      await save({action:item?"edit":"add",id:item?.id,name:name.trim(),mode,value:manual?value.trim():undefined})
      close()
    }catch(e){warn((e as Error).message);setPending(false)}
  }
  return <dialog className="prism-dialog service-key-editor" aria-labelledby="key-editor-title" ref={dialog}
    onCancel={e=>{e.preventDefault();void dismiss()}} onKeyDown={e=>e.stopPropagation()}
    onPointerDown={e=>{outside.current=e.target===e.currentTarget}}
    onClick={e=>{if(outside.current&&e.target===e.currentTarget)void dismiss()}}>
    <form className="dialog-surface" autoComplete="off" onSubmit={e=>{e.preventDefault();void submit()}}>
      <header>
        <h2 id="key-editor-title">{item?tr("编辑"):tr("添加")} {tr("API 密钥")}</h2>
        <button type="button" aria-label={tr("关闭弹框")} className="dialog-x" disabled={pending} onClick={dismiss}><X/></button>
      </header>
      <div className="dialog-body">
        <label>{tr("密钥名称")}
          <input autoFocus maxLength={64} value={name} disabled={pending} placeholder={tr("例如，笔记本电脑")} onChange={e=>{rename(e.target.value);warn("")}}/>
        </label>
        <div className="key-method">
          <span>{tr("密钥值")}</span>
          <div className="segments" role="group" aria-label={tr("密钥生成方式")}>
            {(Object.keys(modes) as Mode[]).filter(m=>item||m!=="keep").map(m=>
              <button type="button" key={m} aria-pressed={mode===m} className={mode===m?"on":""} disabled={pending}
                onClick={()=>{choose(m);warn("");reveal(false)}}>{modes[m]}</button>)}
          </div>
          {manual&&<div className="key">
            <input aria-label={tr("密钥值")} spellCheck={false} autoComplete="new-password" type={visible?"text":"password"} value={value}
              placeholder={tr("输入自定义密钥")} disabled={pending} onChange={e=>{enter(e.target.value);warn("")}}/>
            <button type="button" aria-label={visible?tr("隐藏密钥"):tr("显示密钥")} onClick={()=>reveal(!visible)}>{visible?<EyeOff/>:<Eye/>}</button>
          </div>}
          <small>{manual?tr("请输入 24 至 4096 个可见的 ASCII 字符，不含空格。"):mode==="keep"?tr("仅修改名称，尾号为")+" "+item?.suffix+" "+tr("的密钥保持不变。"):tr("由 Prism 随机生成，保存后可在列表中复制完整密钥。")}</small>
        </div>
        {(error||duplicate)&&<p className="error" role="alert">{duplicate?tr("已存在同名密钥，请换一个名称。"):error}</p>}
      </div>
      <footer>
        <button type="button" className="dialog-cancel" disabled={pending} onClick={dismiss}>{tr("取消")}</button>
        <button type="submit" className="dialog-accept" disabled={!valid||!changed||pending}>{pending&&<LoaderCircle className="spin"/>}{item?tr("保存"):tr("添加")}</button>
      </footer>
    </form>
  </dialog>
}

function KeyAction({label,name,disabled,run,children}:{label:string,name:string,disabled:boolean,run:()=>void,children:ReactNode}){
  const {events,tooltip}=useTooltip(label)
  return <button className="glyph" aria-label={label+" "+name} {...events} disabled={disabled} onClick={run}>{children}{tooltip}</button>
}

export function ServiceKeys({items:stored=[],update,notify,anthropic}:Props){
  const items=stored.map(k=>k.id==="service"&&(k.name==="默认密钥"||k.name==="Default key")?{...k,name:tr("默认密钥")}:k)
  const [editor,edit]=useState<ServiceKey|"new">()
  const [saving,save]=useState(false)
  async function change(data:Change){
    save(true)
    try{
      update(await rpc<Config>("serviceKey",data))
      notify({add:tr("密钥已添加"),edit:tr("密钥已更新"),enable:tr("密钥已启用"),disable:tr("密钥已禁用"),remove:tr("密钥已移除")}[data.action])
    }finally{save(false)}
  }
  function fail(e:Error){notify(e.message)}
  async function remove(item:ServiceKey){
    if(!await ask({title:tr("移除 API 密钥？"),description:tr("移除「")+item.name+tr("」后，使用这把密钥的客户端将无法再连接。此操作无法撤销。"),
      confirm:tr("移除"),destructive:true}))return
    await change({action:"remove",id:item.id}).catch(fail)
  }
  const enabled=items.filter(k=>k.enabled).length
  return <>
    <Group title={tr("API 密钥")} action={<button className="apply" disabled={saving} onClick={()=>edit("new")}><Plus/>{tr("添加密钥")}</button>}>
      {items.map(k=><div className="pref-field service-key-row" key={k.id} data-enabled={k.enabled}>
        <span className="pref-icon"><KeyRound/></span>
        <div className="grow">
          <div className="field-name" title={k.name}>{k.name}</div>
          <small>•••• •••• {k.suffix}</small>
        </div>
        <div className="key-status"><small>{k.enabled?tr("已启用"):tr("已禁用")}</small>
          <Switch label={(k.enabled?tr("禁用"):tr("启用"))+tr("密钥")+" "+k.name} disabled={saving} on={k.enabled}
            set={on=>change({action:on?"enable":"disable",id:k.id}).catch(fail)}/>
        </div>
        <div className="key-actions">
          <KeyAction label={tr("复制密钥")} name={k.name} disabled={saving} run={()=>rpc("copyKey",{id:k.id}).then(()=>notify(tr("密钥已复制"))).catch(fail)}><Copy/></KeyAction>
          <KeyAction label={tr("编辑密钥")} name={k.name} disabled={saving} run={()=>edit(k)}><Pencil/></KeyAction>
          <KeyAction label={tr("移除密钥")} name={k.name} disabled={saving} run={()=>remove(k)}><Trash2/></KeyAction>
        </div>
      </div>)}
      {!items.length&&<div className="pref-field service-key-empty"><span className="pref-icon"><KeyRound/></span>{tr("暂无 API 密钥")}</div>}
    </Group>
    <p className="pref-hint">{enabled?(anthropic?tr("Anthropic 使用 x-api-key 请求头。"):tr("OpenAI 使用 Bearer 身份验证。"))+" "+tr("两种协议共用已启用的密钥。"):tr("当前没有启用的密钥。外部客户端无法调用模型，Prism 聊天不受影响。")}</p>
    {editor&&<KeyEditor item={editor==="new"?undefined:editor} items={items} close={()=>edit(undefined)} save={change}/>}
  </>
}
