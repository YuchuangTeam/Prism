import {test} from "node:test"
import assert from "node:assert/strict"
import {installedEngines,changeEngine} from "../runtime/engines.mjs"

test("engine inventory and changes are scoped to an installed family and version",async()=>{
  const calls=[]
  const engine={folder:"old",version:"1",backend:"cuda",fits:true,can_use:true,can_delete:true,path:"private"}
  const listing={families:[
    {family:"qwen",engines:[engine,{...engine,folder:"new",version:"2",active:true}]},
    {family:"glimmer",engines:[{...engine,running:true,fits:false}]}
  ]}
  const ctl={engines:async()=>listing,useEngine:p=>calls.push(["use",p]),removeEngine:p=>calls.push(["remove",p])}
  const inventory=await installedEngines(ctl)
  assert.equal(inventory.families.length,2)
  assert.equal(inventory.families[0].versions.length,2)
  assert.ok(!JSON.stringify(inventory).includes("private"))
  const v={family:"qwen",folder:"old",version:"1"}
  await assert.rejects(changeEngine(ctl,"remove",{...v,folder:"new",version:"2"}),/默认/)
  await assert.rejects(changeEngine(ctl,"remove",{...v,family:"glimmer"}),/正在使用/)
  await assert.rejects(changeEngine(ctl,"remove",{...v,version:"2"}),/已变化/)
  await assert.rejects(changeEngine(ctl,"use",{...v,family:"glimmer"}),/无法设为默认/)
  await assert.rejects(changeEngine(ctl,"use",v,true),/请先卸载/)
  listing.serving=true
  await assert.rejects(changeEngine(ctl,"use",v,false),/请先卸载/)
  listing.serving=false
  for(const action of ["use","remove"])await changeEngine(ctl,action,v,false)
  assert.deepEqual(calls,["use","remove"].map(a=>[a,{family:"qwen",folder:"old"}]))
})
