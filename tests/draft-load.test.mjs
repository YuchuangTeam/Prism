import {test} from 'node:test'
import assert from 'node:assert/strict'
import {setImmediate as tick} from 'node:timers/promises'
import {join} from 'node:path'
import {draftDownloader,draftLoads} from '../runtime/draft-load.mjs'
import {loadArguments} from '../runtime/loading.mjs'
import {validateNativeSettings} from '../third_party/strata-host/server/native-settings.mjs'

function fixture(download){
  const draft={name:'DFlash-2',enabled:true,ready:false}
  const entry={model:'glimmer-x',ready:true,context:262144}
  const variant={id:entry.model,prismDefaults:{draft,values:{ling_mtp:'auto'}}}
  const catalog={families:[{family:'glimmer',sizes:[variant]}]}
  const jobs=[],loads=[],stops=[]
  const native={
    state:()=>({installed:{models:[entry]},catalog}),
    settings:()=>({values:{}}),
    async refresh(force){assert.equal(force,true)},
    async operation(kind,params){
      loads.push(params)
      const job={id:'native-id',state:'running',kind}
      jobs.push(job)
      return job
    },
    async cancel(id){stops.push(id)}
  }
  const loader=draftLoads(native,(...args)=>download(draft,...args))
  const start=(changes={},context)=>loader.load(entry,context,loadArguments(native,entry,changes,validateNativeSettings))
  return {draft,start,jobs,loads,stops,loader,status:()=>loader.jobs(jobs)[0]}
}

test('one load ID across progress, verification, native launch and cancellation with unchanged tuning',async()=>{
  const gate=Promise.withResolvers()
  const f=fixture(async(draft,id,name,signal,progress)=>{
    assert.equal(id,'glimmer-x')
    assert.equal(name,draft.name)
    progress(42)
    await gate.promise
    draft.ready=true
  })
  const job=f.start({temperature:0})
  assert.match(f.status().summary,/DFlash-2.*42%/)
  assert.equal(f.loads.length,0)
  gate.resolve()
  await tick()
  assert.deepEqual(f.loads,[{model:'glimmer-x',values:{ling_mtp:'on',sampling:{temperature:0}}}])
  assert.equal(f.status().id,job.id)
  await f.loader.cancel(job.id)
  assert.deepEqual(f.stops,['native-id'])
  f.jobs[0].state='done'
  assert.equal(f.status().state,'done')
})

test('automatic off, manual off, invalid context and ready drafts never download',async()=>{
  let called=0
  const f=fixture(()=>called++)
  assert.throws(()=>f.start({},-1),/不支持/)
  await f.start({ling_mtp:'off'})
  f.draft.enabled=false
  await f.start()
  f.draft.ready=true
  await f.start({ling_mtp:'on'})
  f.draft.enabled=true
  await f.start()
  assert.equal(called,0)
  assert.deepEqual(f.loads.map(o=>o.values.ling_mtp),['off','off','on','on'])
})

test('cancelling or closing during download never falls through to a load',async()=>{
  for(const action of ['cancel','close']){
    const f=fixture((draft,id,name,signal)=>new Promise((_,reject)=>signal.addEventListener('abort',()=>reject(signal.reason))))
    const job=f.start()
    await f.loader[action](job.id)
    assert.equal(f.status().state,'cancelled')
    assert.equal(f.loads.length,0)
  }
})

test('offline Auto explicitly falls back, forced On fails, and a missing file after refresh stops launch',async()=>{
  const f=fixture(async()=>{throw Error('offline')})
  f.start()
  await tick()
  assert.equal(f.status().skippedDraft,'DFlash-2')
  assert.equal(f.loads[0].values.ling_mtp,'off')
  const manual=fixture(async()=>{throw Error('offline')})
  manual.draft.enabled=false
  manual.start({ling_mtp:'on'})
  await tick()
  assert.equal(manual.status().error,'offline')
  assert.equal(manual.loads.length,0)
  const missing=fixture(async()=>{})
  missing.start()
  await tick()
  assert.match(missing.status().error,/无法确认/)
  assert.equal(missing.loads.length,0)
})

test('Control installer receives only the known draft label and installation ID, and must confirm completion',async()=>{
  const signal=new AbortController().signal
  const seen=[]
  const run=async(control,args,options)=>{
    assert.equal(control.cli,join('runtime','model_install.py'))
    assert.deepEqual(args,[join('control','setup.py'),'--prism-draft','glimmer-x','DFlash-2'])
    assert.equal(options.acquire,true)
    assert.equal(options.signal,signal)
    options.onLine({event:'progress',done_bytes:13,total_bytes:50})
    return {code:0,json:null}
  }
  const fetch=draftDownloader(run,{dir:'control'},'runtime')
  await assert.rejects(fetch('glimmer-x','DFlash-2',signal,v=>seen.push(v)),/校验失败/)
  assert.deepEqual(seen,[26])
})
