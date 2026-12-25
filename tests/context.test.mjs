import {test} from "node:test"
import assert from "node:assert/strict"
import {contextOptions,loadModel,withContext} from "../runtime/context.mjs"

const K=1024
const entry={model:"glimmer-x",ready:true,context:256*K}
const family={family:"glimmer",sizes:[{id:entry.model,model:"IQ2_XS"}]}
const catalog={families:[family],contexts:[8*K,64*K,256*K,512*K]}

test("context menu follows the installed variant, including custom recipes and current values",()=>{
  const sizes=options=>contextOptions(options,entry).map(n=>n/K)
  assert.deepEqual(sizes(catalog),[4,8,16,32,64,128,256,512,1024])
  assert.deepEqual(sizes({...catalog,families:[]}),[8,64,256])
  assert.deepEqual(sizes({families:[{...family,family:"deepseek41"}]}),[32,64,128,256])
  assert.deepEqual(sizes({families:[{family:"qwen4-35b-a3b",sizes:[{id:entry.model,model:"UD-Q6_K_XL"}]}]}),[8,32,64,128,256,512,1024])
  const build={families:[{...family,contexts:[8*K],sizes:[{...family.sizes[0],contexts:[64*K,32*K,0,32*K,-1,null,"8192"]}]}]}
  assert.deepEqual(sizes(build),[32,64,256])
  assert.deepEqual(contextOptions(build,{custom:true,model:"my-model",base_model:"IQ2_XS",base_family:"glimmer",context:96*K}),[32*K,64*K,96*K])
})

test("change only one supported launch argument",()=>{
  for(const flag of ["--ctx","--max-context","--max-ctx"]){
    const args=Object.freeze(["--model","file with spaces",flag,"262144","--kv-resident","16384"])
    assert.deepEqual(withContext(args,64*K),["--model","file with spaces",flag,"65536","--kv-resident","16384"])
  }
  for(const args of [null,[],["--ctx"],["--ctx","unlimited"],["--ctx","8192","--max-context","32768"]]){
    assert.throws(()=>withContext(args,32*K))
  }
  for(const n of [0,-1,1.5,"32K",Infinity])assert.throws(()=>withContext(["--ctx","8192"],n))
})

function backend(){
  const model={...entry}
  let args=["--ctx","262144","--device","0"]
  const saves=[],requests=[]
  return {
    saves,requests,model,
    state:()=>({installed:{models:[model]},catalog}),
    settings:id=>{assert.equal(id,model.model);return {values:{args}}},
    save(id,{values}){assert.equal(id,model.model);args=values.args;saves.push([...args])},
    async refresh(force){assert.equal(force,true);model.context=Number(args[1])},
    async operation(name,params){assert.equal(name,"load");requests.push(params);return {id:"job"}}
  }
}

test("load submits the chosen installation ID and confirmed context, leaving unchanged recipes alone",async()=>{
  const native=backend()
  for(const n of [0,12*K,256*K+1,"65536"])await assert.rejects(loadModel(native,entry.model,n),/不支持/)
  await assert.rejects(loadModel(native,"missing",64*K),/不可用/)
  assert.equal(native.requests.length,0)
  assert.equal(native.saves.length,0)
  assert.deepEqual(await loadModel(native,entry.model,64*K),{id:"job"})
  assert.equal(native.model.context,64*K)
  await loadModel(native,entry.model,64*K)
  await loadModel(native,entry.model,null)
  assert.deepEqual(native.saves,[["--ctx","65536","--device","0"]])
  assert.deepEqual(native.requests,[{model:entry.model,context:64*K,contextChosen:true},{model:entry.model},{model:entry.model}])
})

test("an unconfirmed context or rejected load restores the previous recipe unless it was edited again",async()=>{
  for(const scenario of ["stale","rejected","concurrent"]){
    const native=backend()
    if(scenario==="stale")native.refresh=async()=>{}
    native.operation=async()=>{
      if(scenario==="concurrent")native.save(entry.model,{values:{args:["--ctx","131072"]}})
      throw new Error("busy")
    }
    await assert.rejects(loadModel(native,entry.model,64*K),scenario==="stale"?/未确认/:/busy/)
    assert.equal(native.saves.length,2)
    assert.deepEqual(native.saves.at(-1),scenario==="concurrent"?["--ctx","131072"]:["--ctx","262144","--device","0"])
  }
})

import {loadFields,loadArguments} from "../runtime/loading.mjs"

test("family-specific settings never pass arbitrary host options and preserve other sampling values",async()=>{
  const native=backend()
  const read=native.settings
  native.settings=id=>({values:{...read(id).values,glimmer_effort:"xhigh",ling_mtp:"auto",sampling:{top_k:64,temperature:1},env:{},private:"hidden"}})
  const values=loadFields(native,entry)
  assert.equal(values.glimmer_effort,"xhigh")
  assert.equal(values.ling_mtp,"auto")
  for(const key of ["q4_loop","args","private","env","q4_mtp","dsv41_effort"]){
    assert.equal(key in values,false)
    assert.throws(()=>loadArguments(native,entry,{[key]:"on"},v=>v))
  }
  const change=loadArguments(native,entry,{resourceProfile:"work",temperature:0.7,parallel:2},v=>v)
  await loadModel(native,entry.model,64*K,change)
  assert.deepEqual(native.requests[0],{model:entry.model,context:64*K,contextChosen:true,resourceProfile:"work",values:{parallel:2,sampling:{temperature:.7,top_k:64}}})
  const q4={...entry,base_family:"qwen4-35b-a3b",q4Loop:"off",visionEnabled:true,visionChosen:true}
  assert.equal(loadFields(native,q4).q4_mtp,"auto")
  assert.deepEqual(loadArguments(native,q4,{vision:false,q4_loop:"on",q4_mtp:"off"},v=>v),{vision:"no",values:{q4_loop:"on",q4_mtp:"off"}})
  assert.throws(()=>loadArguments(native,q4,{vision_tokens:100,vision_min_tokens:200},v=>v))
})
