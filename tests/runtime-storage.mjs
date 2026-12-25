// Windows integration test. Only synthetic configs in a fresh backend are used.
// Run with the bundled node.exe and pass the published runtime folder.
import assert from 'node:assert/strict'
import {spawn} from 'node:child_process'
import {once} from 'node:events'
import {randomUUID} from 'node:crypto'
import {existsSync, mkdirSync, mkdtempSync, readFileSync, rmSync, writeFileSync} from 'node:fs'
import {join,resolve} from 'node:path'
import {tmpdir} from 'node:os'
import {createInterface} from 'node:readline'
import {setTimeout as wait} from 'node:timers/promises'

const runtime=resolve(process.argv[2])
const root=mkdtempSync(join(tmpdir(),'Prism-Files-'))
const data=join(root,'Backend'),install=join(data,'Strata','install')
const settings=join(data,'Strata','app-settings.json')
const folder=join(root,'选择的目录 test')
const initial=join(root,'Models')
const saved=()=>JSON.parse(readFileSync(settings,'utf8')).data_dir
async function run(test){
  const secret=randomUUID()
  const server=spawn(process.execPath,[join(runtime,'prism.mjs'),data],{cwd:runtime,stdio:['pipe','pipe','inherit']})
  const stopped=once(server,'exit')
  const lines=createInterface({input:server.stdout})
  try{
    server.stdin.write(JSON.stringify({secret,apiKeys:[],port:0,lan:false})+'\n')
    const [message]=await once(lines,'line',{signal:AbortSignal.timeout(30000)})
    assert.match(message,/^PRISM_READY \d+$/)
    const url='http://127.0.0.1:'+message.split(' ')[1]+'/api/'
    async function call(path,body){
      const res=await fetch(url+path,{method:body?'POST':'GET',body:body?JSON.stringify(body):undefined,
        headers:{Authorization:'Bearer '+secret},signal:AbortSignal.timeout(60000)})
      const value=await res.json()
      if(!res.ok)throw Error(value.error.message)
      return value
    }
    await test(call)
  }finally{
    server.stdin.end()
    await stopped
  }
}
try{
  mkdirSync(folder)
  const ids=[]
  await run(async call=>{
    const state=await call('native?refresh=1')
    assert.equal(state.folder,initial)
    assert.equal(saved(),initial)
    assert.ok(existsSync(initial))
    assert.equal(state.installed.models.length,0)
    for(const family of ['qwen','swift']){
      const variant=state.catalog.find(f=>f.id===family)?.variants.find(m=>m.name==='IQ3_S')
      assert.match(variant?.id||'',/^[a-z0-9_.-]+$/i)
      ids.push(variant.id)
    }
    assert.notEqual(ids[0],ids[1])
    console.log('Using real install IDs from the bundled catalog',ids)
    await call('directory',{path:folder})
    assert.equal(saved(),folder)
    const {space}=await call('native/operations',{kind:'installPlan',args:{family:'qwen',model:'IQ3_S',id:ids[0]}})
    assert.equal(space.folder,folder)
    assert.ok(space.freeBytes>0&&space.requiredBytes>=space.downloadBytes&&space.downloadBytes>0)
    assert.equal((await call('native')).jobs.some(j=>j.kind==='install'),false)
    console.log('OK disk check on configured volume, no install started:',space.state)
    console.log('OK fresh profile creates and saves a private default folder, supports a different path')
  })
  const own=id=>join(folder,id+'.gguf')
  const config=id=>join(install,'strata-'+id+'.json')
  for(const name of [...ids,'shared']){
    writeFileSync(own(name),'test data')
    writeFileSync(own(name)+'.done','')
  }
  const dummy=join(folder,'placeholder')
  writeFileSync(dummy,'test')
  for(const id of ids)writeFileSync(config(id),JSON.stringify({exe:dummy,tokenizer:dummy,model_name:id,
    args:['--native',own(id),'--ple-gguf',own('shared'),'--max-context','4096']}))
  await run(async call=>{
    let state=await call('native?refresh=1')
    assert.equal(state.folder,folder)
    assert.equal(state.installed.models.length,2)
    console.log('OK changed directory survives restart')
    for(const [index,model] of ids.entries()){
      const entry=state.installed.models.find(m=>m.model===model)
      const source=state.catalog.find(f=>f.variants.some(m=>m.id===model))
      assert.ok(source,'source for '+model)
      const variant=source.variants.find(m=>m.id===model)
      assert.equal(variant.name,'IQ3_S')
      assert.ok(entry.ready||variant.installed,'expected an installed model')
      const args={model,family:source.id,version:variant.name,expected:[],sharedBytes:entry.sharedBytes,removableGb:entry.removableGb}
      await assert.rejects(call('native/operations',{kind:'remove',args}),/确认/)
      assert.ok(existsSync(own(model)))
      const job=await call('native/operations',{kind:'remove',args:{...args,confirmed:true}})
      for(let j=0;j<100;j++){
        await wait(200)
        state=await call('native')
        const result=state.jobs.find(x=>x.id===job.id)
        if(result?.state==='running')continue
        assert.equal(result?.state,'done',result?.error)
        assert.equal(result.model,model)
        break
      }
      assert.equal(state.installed.models.length,1-index)
      assert.ok(!existsSync(own(model))&&!existsSync(config(model)))
      assert.equal(existsSync(own('shared')),index===0)
      assert.ok(existsSync(dummy))
      console.log('OK exact removal, shared file exists =',index===0)
    }
  })
}finally{
  rmSync(root,{recursive:true,force:true,maxRetries:4,retryDelay:200})
}
