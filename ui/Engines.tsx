import {tr} from "./i18n"
import {useEffect,useState} from "react"
import {CircleCheck,LoaderCircle,SlidersHorizontal,Trash2} from "lucide-react"
import {rpc,type ComponentUpdate} from "./bridge"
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

export const canUpdate=(row:ComponentUpdate)=>row.state==="install"||row.state==="available"

export function UpdateVersion({version,row,folder,restart}:{
  version:string,row?:ComponentUpdate,folder?:string,restart?:boolean
}){
  const current=folder?<strong title={folder}>{version}</strong>:version
  if(!restart&&(!row||folder&&row.state==="current"&&!row.phase))return <>{current}</>
  const phase=row?.phase
  const percent=phase==="download"?row?.percent:undefined
  const target=row&&(canUpdate(row)||row.state==="failed"||row.state==="updated")&&row.offered!==version?row.offered:""
  const phases:Record<string,string>={
    queued:tr("等待更新"),download:tr("下载中"),verify:tr("校验中"),test:tr("测试中"),switch:tr("切换中"),
    repair:tr("修复中"),processed:tr("等待结果"),done:tr("已更新")
  }
  const states:Record<string,string>={
    current:tr("最新"),available:target?"":tr("有更新"),install:target?"":tr("可安装"),
    skipped:tr("已跳过"),"not-used":tr("未使用"),"not-in-feed":tr("无可用更新"),
    "none-for-this-pc":tr("无可用更新"),"wrong-make":tr("显卡不匹配"),"failed-before":tr("上次更新失败"),
    updated:tr("已更新"),failed:tr("更新失败")
  }
  const label=phase?phases[phase]||tr("更新中…"):restart?tr("重启后生效"):row?states[row.state]:""
  const working=phase&&phase!=="queued"&&phase!=="processed"&&phase!=="done"
  const color=working?"working":row?.state==="failed"||row?.state==="failed-before"?"failed":
    restart||phase==="done"||row?.state==="updated"?"done":""
  return <span className="update-version">
    <span>{current}{target&&<span className="update-target"> → {target}</span>}</span>
    {label&&<span className={"update-status "+color} role="status">
      {working&&percent==null&&<LoaderCircle className="spin"/>}{label}
      {percent!=null&&<><progress aria-label={tr("下载进度")} max={100} value={percent}/>{percent}%</>}
    </span>}
  </span>
}

// A family can contain old versions and several builds of the same version.
function matchingVersion(group:Family,row:ComponentUpdate){
  const version=row.state==="updated"?row.offered:row.installed
  const matches=group.versions.filter(v=>v.version===version)
  const candidates=matches.length?matches:group.versions
  return candidates.find(v=>v.folder===row.folder)||candidates.find(v=>v.active)||candidates.find(v=>v.newest)||candidates[0]
}

export function Engines({busy,loaded,refresh,act,updates}:{
  busy:boolean,loaded:boolean,refresh:string,act:(method:string,params?:unknown)=>void,updates:ComponentUpdate[]
}){
  const [data,show]=useState<Library>()
  const [removing,setRemoving]=useState<Version>()
  const [error,warn]=useState(""),[reading,read]=useState(true),[revision,bump]=useState(0)
  useEffect(()=>{
    let current=true
    read(true);warn("")
    rpc<Library>("engines").then(result=>{if(current)show(result)})
      .catch(e=>{if(current)warn(e.message)}).finally(()=>{if(current){read(false);setRemoving(undefined)}})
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
    if(remove)setRemoving(v)
    try{await act(remove?"removeEngine":"useEngine",{family:group.id,folder:v.folder,version:v.version})}
    finally{bump(n=>n+1)}
  }
  const count=data?.families.reduce((n,f)=>n+f.versions.length,0)
  const locked=busy||reading||!!removing||!!error
  const serving=loaded||data?.serving
  return <Group title={tr("已安装的引擎")} action={<small className="engine-total">
    {reading&&<LoaderCircle className="spin"/>}{count?count+" "+tr("个版本 ·")+" "+size(data!.total):""}</small>}>
    {error&&<div role="alert" className="pref-actions"><span className="red grow">{error}</span><button className="plain" onClick={()=>bump(n=>n+1)}>{tr("重试")}</button></div>}
    {data?.families.map(group=>{
      const row=updates.find(u=>u.family===group.id)
      const selected=row&&matchingVersion(group,row)
      return group.versions.length>0&&<section key={group.id} className="engine-group">
      <h3>{group.title}</h3>
      {group.versions.map(v=><div className="engine-version" key={v.folder}>
        <SlidersHorizontal/>
        <div className="grow"><UpdateVersion version={v.version||v.folder} folder={v.folder} row={v===selected?row:undefined}/>
          <small>{[cards[v.backend]||v.backend,v.variant?.toUpperCase(),v.bytes&&size(v.bytes),v.newest&&tr("本机最新"),v.running&&tr("使用中"),
            v.pinned&&tr("已固定"),v.issue&&(issues()[v.issue]||tr("不兼容"))].filter(Boolean).join(" · ")}</small></div>
        {removing===v?<span className="update-status working" role="status"><LoaderCircle className="spin"/>{tr("正在删除…")}</span>:
        v.active?<span className="engine-default"><CircleCheck/>{tr("该系列默认")}</span>:<>
          {v.canUse&&<button className="plain" disabled={locked||serving} title={serving?tr("请先卸载正在运行的模型"):undefined} onClick={()=>change(group,v,false)}>{tr("设为默认")}</button>}
          {v.canRemove&&<button className="glyph" disabled={locked} title={tr("移除此版本")} aria-label={tr("移除")+" "+group.title+" "+v.version} onClick={()=>change(group,v,true)}><Trash2/></button>}
        </>}
      </div>)}
    </section>})}
    {!count&&!error&&<p className="pref-empty">{reading?tr("正在读取本机引擎…"):tr("还没有安装引擎。下载模型时会自动安装所需的引擎。")}</p>}
  </Group>
}
