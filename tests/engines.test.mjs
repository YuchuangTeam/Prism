import {test} from "node:test"
import assert from "node:assert/strict"
import {mkdtempSync,mkdirSync,writeFileSync,rmSync} from "node:fs"
import {tmpdir} from "node:os"
import {join} from "node:path"
import {findControl,updatedControlDirectory} from "../third_party/strata-host/server/control-runtime.mjs"
import {controlVersion,engineVersion,updateRows,installUpdates,installedEngines,changeEngine} from "../runtime/engines.mjs"

test("restarting selects the updated Control even when its directory has no BUNDLE.json",t=>{
  const root=mkdtempSync(join(tmpdir(),"prism-control-"))
  t.after(()=>rmSync(root,{recursive:true,force:true}))
  const bundled=join(root,"control"),components=join(root,"components"),updated=join(components,"control","0.1.95")
  for(const dir of [bundled,updated]){
    mkdirSync(join(dir,"python"),{recursive:true})
    mkdirSync(join(dir,"strata_control"))
    writeFileSync(join(dir,"python","python.exe"),"")
    writeFileSync(join(dir,"strata.py"),"")
  }
  writeFileSync(join(bundled,"BUNDLE.json"),JSON.stringify({version:"0.1.94"}))
  const options={env:{STRATA_CONTROL_DIR:bundled},hostDir:join(root,"host"),components,platform:"win32"}
  const before=findControl(options)
  writeFileSync(join(components,"control","active.json"),JSON.stringify({folder:"0.1.95",version:"0.1.95"}))
  writeFileSync(join(updated,"VERSION"),"\uFEFF0.1.95\r\n")
  const active=updatedControlDirectory(options)
  assert.equal(controlVersion(before,active),"0.1.94")
  const after=findControl(options)
  assert.equal(after.dir,updated)
  assert.equal(controlVersion(after,null),"0.1.95")
  rmSync(join(updated,"VERSION"))
  assert.equal(controlVersion(after,active),"0.1.95")
  assert.equal(controlVersion({dir:bundled},active),"")
})

test("general and specialized engines keep their own installed and offered versions",()=>{
  const previous={version:"0.1.94"},next={version:"0.1.96"}
  const families=["dsv41","glimmer","nemochonk","q4_lite"]
  const rows=updateRows({
    control:{installed:"0.1.95",offered:"0.1.95",status:"current"},
    engine:{installed:previous,offered:next,status:"available"},
    shape_engines:families.map((shape,i)=>({shape,installed:i?previous.version:previous,
      offered:i?previous.version:next,status:i?"current":"available"}))
  })
  assert.deepEqual(rows.map(r=>r.id),["control","engine",...families])
  assert.deepEqual(rows.map(r=>r.installed),["0.1.95",...Array(5).fill("0.1.94")])
  assert.deepEqual(rows.filter(r=>r.state==="available").map(r=>r.offered),["0.1.96","0.1.96"])
  assert.equal(engineVersion({engine:next,installed:{engine:previous}}),"0.1.96")
  assert.equal(engineVersion({engineInfo:next}),"0.1.96")
  assert.equal(engineVersion({engine:{},installed:{engine:previous}}),"0.1.94")
  assert.equal(engineVersion({control:"0.1.95"}),"")
  assert.equal(updateRows({control:null,engine:{installed:{},offered:null}})[1].installed,"")
})

test("update events stay with the correct package through Control handoff and shared verification",async()=>{
  const updates=updateRows({
    control:{installed:"0.1.95",offered:"0.1.96",status:"available"},
    engine:{installed:{version:"0.1.94",folder:"main"},offered:{version:"0.1.96"},status:"available"},
    shape_engines:[{shape:"q4_lite",component:"strata-q4-lite",title:"Qwen4-35B-A3B",installed:"0.1.94",offered:"0.1.96",status:"available"}]
  })
  const [control,engine,lite]=updates
  assert.equal(engine.family,"qwen")
  assert.equal(engine.folder,"main")
  assert.equal(lite.family,"shape:q4_lite")
  assert.equal(lite.title,"Qwen4-35B-A3B")
  let handoffs=0
  await installUpdates({update:async({onEvent})=>{
    onEvent({event:"progress",phase:"download",component:"control",percent:0})
    assert.equal(control.percent,0)
    onEvent({event:"progress",phase:"download",component:"control",percent:54})
    assert.equal(control.percent,54)
    assert.equal(engine.phase,undefined)
    onEvent({event:"phase",phase:"test",component:"control"})
    assert.equal(control.percent,undefined)
    onEvent({event:"phase",phase:"feed"})
    assert.equal(handoffs,1)
    assert.equal(control.phase,"done")
    onEvent({event:"progress",phase:"download",component:"engine",done:25,total:50})
    assert.equal(engine.percent,50)
    onEvent({event:"phase",phase:"done",component:"engine"})
    onEvent({event:"progress",phase:"download",component:"strata-q4-lite",percent:89})
    assert.equal(lite.percent,89)
    onEvent({event:"phase",phase:"verify",component:"engine"})
    assert.equal(lite.phase,"verify")
    assert.equal(lite.percent,undefined)
    assert.equal(engine.phase,"done")
    return {results:[
      {component:"engine",status:"updated",installed_after:{version:"0.1.96",folder:"new"}},
      {component:"strata-q4-lite",status:"updated",installed_after:"0.1.96",folder:"lite"},
      {component:"control",status:"current",installed_before:"0.1.96"}
    ]}
  }},{updates},()=>handoffs++)
  assert.deepEqual(updates.map(r=>r.state),["updated","updated","updated"])
  assert.deepEqual(updates.map(r=>r.folder),[undefined,"new","lite"])
  assert.ok(updates.every(r=>!r.phase&&r.percent===undefined))
})

test("partial update failure preserves the components that actually installed",async()=>{
  const updates=updateRows({
    control:{installed:"0.1.95",offered:"0.1.96",status:"available"},
    engine:{installed:{version:"0.1.94"},offered:{version:"0.1.96"},status:"available"}
  })
  await assert.rejects(installUpdates({update:async({onEvent})=>{
    onEvent({phase:"download",component:"engine",percent:30})
    throw Object.assign(new Error("offline"),{output:{results:[
      {component:"control",status:"updated",installed_after:"0.1.96"},
      {component:"engine",status:"failed",installed_before:{version:"0.1.94"}}
    ]}})
  }},{updates}),/offline/)
  assert.deepEqual(updates.map(r=>r.state),["updated","failed"])
  assert.ok(updates.every(r=>!r.phase&&r.percent===undefined))
})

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
