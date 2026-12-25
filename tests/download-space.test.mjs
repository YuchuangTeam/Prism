import {test} from 'node:test'
import assert from 'node:assert/strict'
import {checkSpace,installModel} from '../runtime/download-space.mjs'

const GB=1e9,folder=process.cwd()
const target={family:'qwen',model:'IQ3_S',id:'iq3_s'}
const full={...target,download_gb:83.6,disk_needed_gb:92,data_folder:folder}

test('download plan includes setup, remaining transfer and selected drafting files',()=>{
  const check=(n,plan=full)=>checkSpace(folder,plan,null,{},n)
  assert.equal(check(92*GB-1).state,'blocked')
  assert.equal(check(92*GB).state,'low')
  assert.equal(check(102*GB-1).state,'low')
  assert.equal(check(102*GB).state,'ok')
  assert.equal(check(200*GB,{...full,disk_short:'insufficient'}).state,'blocked')
  assert.equal(check(null).state,'unavailable')
  assert.equal(check(0).state,'blocked')
  assert.equal(check(120*GB,{}).state,'unavailable')
  const partial={...full,partly_downloaded:true,download_left_gb:2.5,disk_needed_gb:8}
  const result=checkSpace(folder,partial,{needed:true,gb:1.2},{},12*GB)
  assert.equal(result.state,'low')
  assert.equal(result.downloadBytes,3.7*GB)
  assert.equal(result.requiredBytes,11.7*GB)
  assert.equal(check(10*GB,{...partial,download_left_gb:0}).requiredBytes,8*GB)
})

test('recheck before starting an install, reject stale confirmations without unloading anything',async()=>{
  let free=120*GB,starts=0
  const native={
    state:()=>({downloadDirectory:folder,catalog:{families:[{family:'qwen',sizes:[target]}]}}),
    plan:async()=>({plan:full}),
    operation:(type,args)=>{assert.equal(type,'install');assert.equal(args.family,target.family);starts++;return {id:'job'}}
  }
  const submit=(storage,preview=false)=>installModel(native,{...target,storage},preview,dir=>{
    assert.equal(dir,folder);return free
  })
  const {space}=await submit(undefined,true)
  assert.equal(space.state,'ok')
  assert.equal((await submit({...space,folder:'other'})).space.state,'ok')
  free=100*GB
  const low=(await submit(space)).space
  assert.equal(low.state,'low')
  free=0
  assert.equal((await submit(low)).space.state,'blocked')
  await assert.rejects(installModel(native,{...target,id:'other'},true))
  free=null
  assert.equal((await submit(low)).space.state,'unavailable')
  assert.equal(starts,0)
  free=99*GB
  assert.deepEqual(await submit(low),{id:'job'})
  assert.equal(starts,1)
})
