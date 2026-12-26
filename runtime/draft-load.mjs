import {randomUUID} from 'node:crypto'
import {join} from 'node:path'
import {contextOptions,loadModel} from './context.mjs'
import {draftInfo} from './loading.mjs'

// The host's draftingFetch handles Qwen packs. These standalone engines
// instead use a single file from the active Control's setup.py.
export function draftDownloader(runCli,control,root){
  return async(model,name,signal,onProgress)=>{
    const result=await runCli({...control,cli:join(root,'model_install.py')},
      [join(control.dir,'setup.py'),'--prism-draft',model,name],{
        env:{...process.env,STRATA_CONTROL_INSTALL:'1'},acquire:true,signal,timeoutMs:3*3600_000,
        onLine:event=>{
          if(event.event==='progress'&&event.total_bytes>0&&Number.isFinite(event.done_bytes))
            onProgress(Math.min(100,Math.max(0,Math.floor(event.done_bytes*100/event.total_bytes))))
        }
      })
    signal.throwIfAborted()
    if(result.code!==0||result.json?.event!=='done'||result.json.exit_code!==0)
      throw Error(name+' 草稿下载或校验失败，请检查网络和磁盘空间后重试，或关闭预测草稿。')
  }
}

// The UI tracks a single cancellable load ID across the download and the
// subsequent native operation. Only one operation can run at a time.
export function draftLoads(native,download){
  let current
  async function prepare(task,context,options,{name,auto}){
    const {job,abort:{signal}}=task
    try{
      try{
        await download(job.model,name,signal,percent=>{
          job.summary=percent===100?'正在校验 '+name+' 草稿文件…':'正在下载 '+name+' 草稿文件 '+percent+'%'
        })
      }catch(error){
        if(!auto||signal.aborted)throw error
        // As with Control's optional downloads, an offline Auto load can
        // still use the main model. A manual On must never silently fall back.
        job.skippedDraft=name
        options.values.ling_mtp='off'
      }
      signal.throwIfAborted()
      job.summary=job.skippedDraft?name+' 下载失败，正在加载主模型…':'正在加载模型…'
      await native.refresh(true)
      signal.throwIfAborted()
      const state=native.state()
      const entry=state.installed?.models?.find(m=>m.model===job.model&&m.ready)
      const draft=entry&&draftInfo(state.catalog,entry)
      if(state.error||draft?.name!==name||(!job.skippedDraft&&!draft.ready))
        throw Error('无法确认 '+name+' 草稿文件，请刷新模型列表后重试。')
      const next=await loadModel(native,job.model,context,options)
      task.nativeId=next.id
      if(signal.aborted)await native.cancel(next.id)
    }catch(error){
      if(signal.aborted)Object.assign(job,{state:'cancelled',summary:'已取消'})
      else Object.assign(job,{state:'error',error:error.message,summary:error.message})
    }
  }
  return {
    load(entry,context,{missingDraft,...options}){
      if(!missingDraft)return loadModel(native,entry.model,context,options)
      if(context!=null&&!contextOptions(native.state().catalog,entry).includes(context))
        throw Error('该版本不支持此上下文长度，请刷新模型后重试。')
      const job={id:randomUUID(),kind:'load',model:entry.model,state:'running',summary:'正在下载 '+missingDraft.name+' 草稿文件…'}
      current={job,abort:new AbortController()}
      current.done=prepare(current,context,options,missingDraft)
      return job
    },
    jobs(rows){
      if(!current)return rows
      const {job,nativeId}=current
      if(!nativeId)return [job,...rows]
      return rows.map(row=>row.id===nativeId?{...row,id:job.id,skippedDraft:job.skippedDraft}:row)
    },
    async cancel(id){
      if(!current||id!==current.job.id)return native.cancel(id)
      if(current.nativeId)return native.cancel(current.nativeId)
      current.abort.abort()
      await current.done
    },
    async close(){
      if(current&&!current.nativeId){
        current.abort.abort()
        await current.done
      }
    }
  }
}
