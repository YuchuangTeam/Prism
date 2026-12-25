import {tr} from "./i18n"
import {useState} from "react"
import {Bell,Bot,Bug,CodeXml,Coffee,Cpu,FlaskConical,FolderClosed,FolderOpen,FolderPlus,Gamepad2,Ghost,Martini,Orbit,Panda,Plus,Popcorn,Rocket,X} from "lucide-react"
import {rpc,type WorkspaceDetails} from "./bridge"
import "./workspace-fields.css"

export const folderName=(path="")=>(path.split(/[\\/]/).filter(Boolean).at(-1)||"").slice(0,100)
const icons=[
  ["folder","文件夹",FolderClosed],["coffee","咖啡",Coffee],["martini","酒杯",Martini],["popcorn","爆米花",Popcorn],
  ["game","游戏",Gamepad2],["rocket","火箭",Rocket],["bot","机器人",Bot],["cpu","芯片",Cpu],["bug","调试",Bug],
  ["code","代码",CodeXml],["panda","熊猫",Panda],["ghost","幽灵",Ghost],["orbit","星球",Orbit],["bell","铃铛",Bell],["lab","实验",FlaskConical]
] as const
const colors=[
  ["pine","松绿","var(--pine)"],["green","草绿","#50a16f"],["blue","蓝色","var(--blue)"],["amber","琥珀","#edae42"],
  ["red","珊瑚红","#ed5d57"],["pink","玫红","#dc5597"],["indigo","靛蓝","#6561e8"],["yellow","金黄","#f1c34b"],
  ["orange","橙色","#ed8739"],["teal","青绿","#50b6ab"],["sky","天蓝","#49b4ee"],["gray","灰色","#8e8f9d"],
  ["slate","墨色","var(--slate)"],["lilac","浅紫","#ae94ec"],["sage","薄荷","#81b6a0"]
] as const
export const defaultWorkspace:WorkspaceDetails={icon:"folder",color:"pine",folders:[]}
export function WorkspaceIcon({details,closed=false}:{details?:WorkspaceDetails,closed?:boolean}){
  const symbol=icons.find(([key])=>key===details?.icon)
  const Icon=!symbol||symbol[0]==="folder"?(closed?FolderClosed:FolderOpen):symbol[2]
  const color=colors.find(([key])=>key===details?.color)?.[2]??colors[0][2]
  return <Icon className="workspace-icon" style={{color}} aria-hidden/>
}

type Props={
  details:WorkspaceDetails,name:string,update:(d:WorkspaceDetails)=>void,rename:(name:string)=>void,submit:()=>void
}
export function WorkspaceFields({details,name,update,rename,submit}:Props){
  const [error,fail]=useState(""),[picking,setPicking]=useState(false)
  const {folders}=details
  async function add(){
    if(picking)return
    fail("");setPicking(true)
    try{
      const chosen=await rpc<string[]>("workspaceFolders")
      if(!chosen.length)return
      const paths=new Map<string,string>()
      for(const path of [...folders,...chosen])paths.set(path.toLowerCase(),path)
      update({...details,folders:[...paths.values()]})
      if(!name.trim()&&!folders.length)rename(folderName(chosen[0]))
    }catch(e){fail((e as Error).message)}
    finally{setPicking(false)}
  }
  return <div className="workspace-fields">
    <div>
      <div className="field-label">{tr("源文件夹")}</div>
      <div className={"folder-picker"+(folders.length?" populated":"")}>
        {folders.map(path=><div className="source-folder" key={path}>
          <FolderClosed/><span className="grow" title={path}>{path}</span>
          <button type="button" className="glyph" aria-label={tr("移除")+" "+path} title={tr("移除文件夹")}
            onClick={()=>{
              const next=folders.filter(f=>f!==path)
              if(path===folders[0]&&name===folderName(path))rename(folderName(next[0]))
              update({...details,folders:next})
            }}><X className="remove-icon"/></button>
        </div>)}
        <button type="button" className="add-folder" aria-label={tr("添加源文件夹")} disabled={picking} onClick={add}>
          {folders.length?<><Plus/>{tr("继续添加文件夹")}</>:<><FolderPlus/>{tr("点击添加文件夹")}</>}
        </button>
      </div>
      {error&&<small className="error" role="alert">{error}</small>}
    </div>
    <label className="field-label">{tr("工作区名称")}
      <input className="dialog-name" aria-label={tr("工作区名称")} placeholder={folderName(folders[0])||tr("选填，默认使用文件夹名")} value={name} maxLength={100}
        onChange={e=>rename(e.target.value)} onKeyDown={e=>{if(e.key==="Enter"&&!e.nativeEvent.isComposing){e.preventDefault();submit()}}}/>
    </label>
    <div>
      <div className="field-label">{tr("工作区图标")}</div>
      <div className="workspace-palette" role="group" aria-label={tr("工作区图标")}>
        {icons.map(([key,label,Icon])=><button key={key} type="button" aria-label={tr(label)} title={tr(label)} aria-pressed={details.icon===key}
          onClick={()=>update({...details,icon:key})}><Icon/></button>)}
      </div>
    </div>
    <div>
      <div className="field-label">{tr("工作区颜色")}</div>
      <div className="workspace-palette" role="group" aria-label={tr("工作区颜色")}>
        {colors.map(([key,label,color])=><button key={key} type="button" aria-label={tr(label)} title={tr(label)} aria-pressed={details.color===key}
          onClick={()=>update({...details,color:key})}><i style={{backgroundColor:color}}/></button>)}
      </div>
    </div>
  </div>
}
