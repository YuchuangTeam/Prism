import {featureIcons} from "./Icons"
import {useState,useEffect} from "react"
import {Pencil,Trash2} from "lucide-react"
import {rpc,type Entry} from "./bridge"
import {Field,Group,Switch} from "./Preferences"
import {ask,reportError} from "./Dialog"
import {tr} from "./i18n"

type Notes={instructions:string,useInstructions:boolean,memories?:string[],useMemory:boolean}
type Notify={notify:(s:string)=>void}

export function PersonalPanel({section,notify}:Notify&{section:"instructions"|"memory"}){
  const [saved,show]=useState<Notes>()
  const [text,edit]=useState(""),[editing,select]=useState(-1),[pending,wait]=useState(false)
  const memory=section==="memory"
  useEffect(()=>{
    let closed=false
    rpc<Notes>("personal").then(data=>{if(!closed){show(data);edit(memory?"":data.instructions)}}).catch(reportError)
    return()=>{closed=true}
  },[memory])
  if(!saved)return <p className="help">{tr("正在读取设置…")}</p>
  const enabled=memory?saved.useMemory:saved.useInstructions
  const items=saved.memories||[]
  const title=memory?tr("记忆"):tr("自定义指令")
  async function save(enabled:boolean,values=items,instructions=text){
    if(pending)return
    wait(true)
    try{
      const updated=await rpc<Notes>("personalSave",{section,enabled,text:instructions,items:values})
      show(updated)
      if(memory&&values!==items){edit("");select(-1)}
      if(!memory&&instructions===text)edit(updated.instructions)
      notify(tr("设置已保存"))
    }catch(e){reportError(e as Error)}finally{wait(false)}
  }
  async function remove(index:number){
    if(await ask({title:tr("删除这条记忆？"),description:items[index],destructive:true,confirm:tr("删除")})){
      await save(enabled,items.filter((_,i)=>i!==index))
    }
  }
  const max=memory?500:4000
  return <>
    <Group title={title}>
      <Field icon={featureIcons[section]} label={memory?tr("使用记忆"):tr("使用自定义指令")}
        info={memory?tr("启用后，模型可按对话权限检索、添加和更新记忆。"):tr("为所有对话设置回复语言、风格和偏好。")}>
        <Switch label={title} on={enabled} disabled={pending} set={value=>save(value,items,saved.instructions)}/>
      </Field>
      <div className="pref-editor">
        <textarea aria-label={title} rows={memory?3:7} placeholder={memory?tr("例如，我使用 Windows 11。"):tr("例如，用简体中文回答，先给出结论。")}
          maxLength={max} value={text} onChange={e=>edit(e.target.value)} disabled={pending}/>
        <div className="editor-controls">
          <small className="grow">{text.length} / {max}</small>
          {editing>=0&&<button className="plain" onClick={()=>{edit("");select(-1)}}>{tr("取消")}</button>}
          <button className="apply" disabled={pending||(memory?!text.trim():text===saved.instructions)}
            onClick={()=>memory?save(items.length?enabled:true,editing<0?[...items,text]:items.map((v,i)=>editing===i?text:v)):save(saved.instructions?enabled:!!text.trim())}>
            {memory&&editing<0?tr("添加记忆"):tr("保存")}
          </button>
        </div>
      </div>
      {memory&&items.map((item,i)=><div className="pref-actions" key={i}>
        <span className="grow note-content">{item}</span>
        <button className="glyph" aria-label={tr("编辑")} disabled={pending} onClick={()=>{select(i);edit(item)}}><Pencil/></button>
        <button className="glyph" aria-label={tr("删除")} disabled={pending} onClick={()=>remove(i)}><Trash2/></button>
      </div>)}
    </Group>
    <p className="pref-hint">{tr("首次保存时自动启用。内容由当前 Windows 账户加密保存，启用后会从下一条消息起发送给所用模型，包括自定义模型服务。")}</p>
  </>
}

type ImportInfo={file:string,chats:number,messages:number}
export function ImportPanel({disabled,imported,notify}:Notify&{disabled:boolean,imported:(entries:Entry[])=>void}){
  const [pending,wait]=useState(false)
  async function choose(){
    if(disabled||pending)return
    wait(true)
    try{
      const info=await rpc<ImportInfo|null>("importPreview")
      if(!info)return
      if(!await ask({title:tr("导入对话？"),description:info.file,details:[[tr("对话"),String(info.chats)],[tr("消息"),String(info.messages)]],confirm:tr("导入")})){
        await rpc("importCancel")
        return
      }
      imported(await rpc<Entry[]>("importSave"))
      notify(tr("已导入 {0} 个对话",info.chats))
    }catch(e){reportError(e as Error)}finally{wait(false)}
  }
  return <Group title={tr("导入对话")}>
    <Field icon={featureIcons.importData} label={tr("从本机文件导入")} info={tr("支持 ChatGPT 的 conversations.json、带 messages 的 JSON、Markdown 和 TXT。每个文件最多 16 MB、200 个对话。")}>
      <button className="apply" disabled={disabled||pending} onClick={choose}>{tr("选择文件")}</button>
    </Field>
    <p className="pref-empty">{tr("仅复制用户和助手的文字，新对话保存在本机，不继承原文件的授权和工作区。已有对话保持不变。")}</p>
  </Group>
}
