import {statfsSync,statSync} from 'node:fs'

// Control reports decimal GB. The model volume may be a mount point, a
// mapped drive, or a UNC share, so query the directory itself on every check.
const GB=1_000_000_000
const valid=n=>Number.isFinite(n)&&n>=0
function available(folder){
  if(!statSync(folder).isDirectory())return null
  const {bavail,bsize}=statfsSync(folder,{bigint:true})
  return bsize>0n?Number(bavail*bsize):null
}

export function checkSpace(folder,plan,drafting,size,freeBytes){
  const left=plan.download_left_gb??size.remaining_download_gb??plan.download_gb??size.download_gb
  const extra=drafting?.needed?drafting.gb:0
  if(!valid(freeBytes)||!valid(left)||!valid(extra)||!valid(plan.disk_needed_gb??0))
    return {folder,state:'unavailable'}
  const downloadBytes=Math.round((left+extra)*GB)
  // For partially present models Control reports only the setup allowance.
  // Full installs already include the weights in disk_needed_gb.
  const setup=plan.disk_needed_gb??0
  const base=plan.partly_downloaded?setup+left:Math.max(setup,left)
  const requiredBytes=Math.round((base+extra)*GB)
  const remaining=freeBytes-requiredBytes
  const state=plan.disk_short||remaining<0?'blocked':remaining<10*GB?'low':'ok'
  return {folder,state,downloadBytes,requiredBytes,freeBytes}
}

export async function installModel(native,args,preview,measure=available){
  const state=native.state()
  const source=state.catalog?.families?.find(f=>f.family===args.family)
  const size=source?.sizes.find(s=>s.id===args.id&&s.model===args.model&&s.offered!==false)
  if(!size||!args.id)throw Error('模型目录已变更，请刷新后再试。')
  const folder=state.downloadDirectory
  const unavailable={space:{folder,state:'unavailable'}}
  if(!folder||!exists(folder))return unavailable
  const target={family:source.family,model:size.model,loadAfter:false}
  const {plan,drafting}=await native.plan(target)
  if(!plan||plan.family!==target.family||plan.model!==target.model)throw Error('无法获取模型下载计划。')
  const path=plan.data_folder||folder
  let free
  try{free=measure(path)}catch{return {space:{folder:path,state:'unavailable'}}}
  const space=checkSpace(path,plan,drafting,size,free)
  const accepted=args.storage
  if(preview||!accepted||space.state==='blocked'||space.state==='unavailable'||
    accepted.folder!==space.folder||accepted.requiredBytes!==space.requiredBytes||
    (space.state==='low'&&accepted.state!=='low'))return {space}
  const job=await native.operation('install',target)
  return {id:job.id}
}

function exists(folder){
  try{return statSync(folder).isDirectory()}catch{return false}
}
