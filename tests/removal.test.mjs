import {test} from "node:test"
import assert from "node:assert/strict"
import {removeModel} from "../runtime/loading.mjs"

test("removal requires a confirmed, current installation and exact source, version and instances",async()=>{
  const args={family:"swift",model:"swift-iq3_s",version:"IQ3_S",expected:["running"],confirmed:true}
  const state={
    instances:[{id:"running",model:"iq3_s"}],
    installed:{models:[{model:"iq3_s",ready:true},{model:"swift-iq3_s",ready:true}]},
    catalog:{families:[{family:"swift",sizes:[{id:"swift-iq3_s",model:"IQ3_S"}]},
      {family:"qwen",sizes:[{id:"iq3_s",model:"IQ3_S"}]}]}
  }
  const calls=[]
  const native={state:()=>state,refresh:async force=>assert.equal(force,true),
    operation:(kind,params)=>{calls.push([kind,params]);return {id:"remove-1"}}}
  for(const change of [{confirmed:false},{sharedBytes:200},{removableGb:1.3},{family:"qwen"},{version:"Q2_0"},{model:""},{model:"iq3_s"},{expected:[]},{expected:["stale"]}])
    await assert.rejects(removeModel(native,{...args,...change}))
  state.installed.models[1].custom=true
  await assert.rejects(removeModel(native,args))
  state.installed.models[1].custom=false
  assert.deepEqual(calls,[])
  assert.deepEqual(await removeModel(native,args),{id:"remove-1"})
  assert.deepEqual(calls,[["remove",{model:"swift-iq3_s"}]])
  state.installed.models.pop()
  await assert.rejects(removeModel(native,args))
  assert.equal(calls.length,1)
})
