import {rpc} from "./bridge"
import {ask} from "./Dialog"
import {tr} from "./i18n"

type Request={
  id:string,family:string,model:string,title:string,source:string,note:string,memory:string,
  slow:boolean,loaded:boolean,anchor:HTMLButtonElement
}
type Space={folder:string,state:"unavailable"}|{
  folder:string,state:"ok"|"low"|"blocked",freeBytes:number,requiredBytes:number,downloadBytes:number
}
type Result={id?:string,space?:Space}

export function diskSize(gb:number){
  return gb>0&&gb<0.01?"<0.01 GB":gb.toFixed(2)+" GB"
}
const size=(bytes:number)=>diskSize(bytes/1e9)

export async function downloadModel(request:Request){
  const {id,family,model,title,source,anchor}=request
  const target={id,family,model}
  let result=await rpc<Result>("installPlan",target)
  // A second check can require a new decision if the path or free space changed.
  while(result.space){
    if(!anchor.isConnected||!anchor.getClientRects().length)return
    const space=result.space
    if(space.state==="unavailable"){
      await ask({title:tr("无法检查存储空间"),description:tr("请确认下载目录可以访问，或选择其他文件夹后重试。"),
        details:[[tr("下载位置"),space.folder]],notice:true,confirm:tr("知道了"),review:true})
      return
    }
    const {freeBytes,requiredBytes,downloadBytes}=space
    const remaining=freeBytes-requiredBytes
    const details:[string,string][]=[
      [tr("模型"),title],[tr("量化来源"),source],[tr("版本"),model+" · "+request.note],
      [tr("下载位置"),space.folder],[tr("下载大小"),size(downloadBytes)],
      [tr("预计所需空间"),size(requiredBytes)],[tr("当前可用空间"),size(freeBytes)]
    ]
    if(space.state==="blocked"){
      if(remaining<0)details.push([tr("还差"),size(-remaining)])
      await ask({title:tr("存储空间不足，无法下载"),description:tr("请释放磁盘空间，或选择其他下载目录后重试。"),
        details,notice:true,confirm:tr("知道了"),review:true})
      return
    }
    const low=space.state==="low"
    details.splice(3,0,[tr("预计内存 + 显存"),request.memory])
    details.push([tr("预计剩余空间"),size(remaining)])
    const warnings=[
      low&&tr("安装后预计剩余空间不足 10 GB。建议先清理磁盘或更换下载目录。"),
      request.slow&&tr("该版本在本机上可能运行较慢。"),
      request.loaded&&tr("将先卸载当前运行的模型。"),
      !low&&tr("可能需要额外下载视觉组件或推理引擎。引擎从 Strata 官方签名源获取。")
    ]
    if(!await ask({title:low?tr("磁盘剩余空间较少，继续下载？"):tr("下载模型"),details,review:true,
      description:downloadBytes===0?tr("将使用已有的本地文件。"):tr("优先从魔搭下载，文件不可用时依次尝试 HF 镜像和 Hugging Face 原站。"),
      warning:warnings.filter(Boolean).join(" "),confirm:low?tr("继续下载"):downloadBytes?tr("开始下载"):tr("安装")
    }))return
    result=await rpc<Result>("install",{...target,storage:{folder:space.folder,state:space.state,requiredBytes}})
  }
  return result
}
