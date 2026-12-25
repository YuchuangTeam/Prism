import {tr} from "./i18n"
import {useEffect,useState} from "react"
import {CircleCheck,LoaderCircle,SlidersHorizontal,Trash2} from "lucide-react"
import {rpc} from "./bridge"
import {ask} from "./Dialog"
import {Group} from "./Preferences"

type Version={
  folder:string,version:string,backend:string,variant:string,bytes:number,
  active:boolean,newest:boolean,pinned:boolean,running:boolean,issue:string,canUse:boolean,canRemove:boolean
}
type Family={id:string,title:string,versions:Version[]}
type Library={families:Family[],total:number,serving:boolean}
const cards:Record<string,string>={cuda:"NVIDIA",hip:"AMD",sycl:"Intel",metal:"Apple",cpu:"CPU",vulkan:"Vulkan"}
const issues=():Record<string,string>=>({
  gpu_make:tr("显卡不匹配"),gpu_arch:tr("显卡架构不匹配"),driver:tr("需更新驱动"),files:tr("文件不完整"),
  manifest:tr("清单损坏"),strata:tr("需更新控制组件"),platform:tr("平台不匹配")
})
const size=(n:number)=>n>=1073741824?(n/1073741824).toFixed(2)+" GB":Math.max(1,Math.round(n/1048576))+" MB"
export function Engines({busy,loaded,refresh,act}:{
  busy:boolean,loaded:boolean,refresh:string,act:(method:string,params?:unknown)=>void
}){
  const [data,show]=useState<Library>()
  const [error,warn]=useState(""),[reading,read]=useState(true),[revision,bump]=useState(0)
  useEffect(()=>{
    let current=true
    read(true);warn("")
    rpc<Library>("engines").then(result=>{if(current)show(result)})
      .catch(e=>{if(current)warn(e.message)}).finally(()=>{if(current)read(false)})
    return()=>{current=false}
  },[refresh,revision,loaded])
  async function change(group:Family,v:Version,remove:boolean){
    const action=remove?tr("移除"):tr("设为默认")
    if(!await ask({
      title:remove?tr("移除引擎版本？"):tr("切换默认引擎？"),
      description:remove?tr("将从本机移除此版本，保留模型文件和其他引擎。"):tr("下次加载此系列的模型时将使用所选版本。"),
      details:[[tr("系列"),group.title],[tr("引擎版本"),v.version+" · "+(cards[v.backend]||v.backend)],[tr("安装目录名"),v.folder]],
      confirm:action,destructive:remove
    }))return
    await act(remove?"removeEngine":"useEngine",{family:group.id,folder:v.folder,version:v.version})
    bump(n=>n+1)
  }
  const count=data?.families.reduce((n,f)=>n+f.versions.length,0)
  const locked=busy||reading||!!error
  const serving=loaded||data?.serving
  return <Group title={tr("已安装的引擎")} action={<small className="engine-total">
    {reading&&<LoaderCircle className="spin"/>}{count?count+" "+tr("个版本 ·")+" "+size(data!.total):""}</small>}>
    {error&&<div role="alert" className="pref-actions"><span className="red grow">{error}</span><button className="plain" onClick={()=>bump(n=>n+1)}>{tr("重试")}</button></div>}
    {data?.families.map(group=>group.versions.length>0&&<section key={group.id} className="engine-group">
      <h3>{group.title}</h3>
      {group.versions.map(v=><div className="engine-version" key={v.folder}>
        <SlidersHorizontal/>
        <div className="grow"><strong title={v.folder}>{v.version||v.folder}</strong>
          <small>{[cards[v.backend]||v.backend,v.variant?.toUpperCase(),v.bytes&&size(v.bytes),v.newest&&tr("本机最新"),v.running&&tr("使用中"),
            v.pinned&&tr("已固定"),v.issue&&(issues()[v.issue]||tr("不兼容"))].filter(Boolean).join(" · ")}</small></div>
        {v.active?<span className="engine-default"><CircleCheck/>{tr("该系列默认")}</span>:<>
          {v.canUse&&<button className="plain" disabled={locked||serving} title={serving?tr("请先卸载正在运行的模型"):undefined} onClick={()=>change(group,v,false)}>{tr("设为默认")}</button>}
          {v.canRemove&&<button className="glyph" disabled={locked} title={tr("移除此版本")} aria-label={tr("移除")+" "+group.title+" "+v.version} onClick={()=>change(group,v,true)}><Trash2/></button>}
        </>}
      </div>)}
    </section>)}
    {!count&&!error&&<p className="pref-empty">{reading?tr("正在读取本机引擎…"):tr("还没有安装引擎。下载模型时会自动安装所需的引擎。")}</p>}
  </Group>
}
