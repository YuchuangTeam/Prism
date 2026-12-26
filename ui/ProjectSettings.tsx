import {useMemo,useState} from "react"
import {ChevronRight,X} from "lucide-react"
import {featureIcons} from "./Icons"
import {Choice} from "./Choice"
import {Field,Group,Switch,type Preferences} from "./Preferences"
import {rpc} from "./bridge"
import {ReviewDialog,type ReviewCopy} from "./ReviewDialog"
import {ask,reportError} from "./Dialog"
import {tr} from "./i18n"

export type ProjectPrefs={prefs:Preferences,set:(patch:Partial<Preferences>)=>void}

export function GitSettings({prefs,set}:ProjectPrefs){
  const prefix=tr("分支前缀"),force=tr("始终强制推送"),instructions=tr("提交说明指令")
  return <>
    <Group title="">
      <Field label={prefix} info={tr("Prism 新建分支时会预填此前缀。留空则不添加前缀。")}>
        <input className="branch-prefix" spellCheck={false} aria-label={prefix} maxLength={120} value={prefs.branchPrefix}
          onChange={e=>set({branchPrefix:e.currentTarget.value})}/>
      </Field>
      <Field label={force} info={tr("推送时使用 --force-with-lease。可改写远端分支历史，远端已变化时拒绝覆盖。")}>
        <Switch label={force} on={prefs.forceWithLease} set={forceWithLease=>set({forceWithLease})}/>
      </Field>
    </Group>
    <Group title={tr("提交信息")}>
      <div className="pref-editor git-guidance">
        <label htmlFor="commit-guidance">{instructions}</label>
        <small>{tr("添加到 AI 提交说明生成提示词中。")}</small>
        <textarea id="commit-guidance" value={prefs.commitGuidance} rows={6} maxLength={2000}
          placeholder={tr("例如，使用 Conventional Commits，并用中文概括用户影响")}
          onChange={e=>set({commitGuidance:e.currentTarget.value})}/>
      </div>
    </Group>
  </>
}

export function TreeSettings({prefs,set}:ProjectPrefs){
  const fetch=tr("创建前获取上游更新"),cleanup=tr("自动删除旧 Worktree"),count=tr("自动删除数量限制")
  return <Group title="">
    <Field label={fetch} info={tr("创建 Worktree 时先执行 git fetch，再从当前 HEAD 创建。")}>
      <Switch label={fetch} on={prefs.fetchFirst} set={fetchFirst=>set({fetchFirst})}/>
    </Field>
    <Field label={cleanup} info={tr("只清理 Prism 创建的干净工作树。保留有改动、已锁定或仍被工作区使用的目录。")}>
      <Switch label={cleanup} on={prefs.cleanupTrees} set={cleanupTrees=>set({cleanupTrees})}/>
    </Field>
    <Field label={count} info={tr("每个仓库单独计数。创建时超过上限，从最旧的开始清理，删除前先创建 Git 备份。")}>
      <Choice title={count} value={String(prefs.treeLimit)} disabled={!prefs.cleanupTrees}
        options={Object.fromEntries([5,10,15,20,30,50].map(n=>[n,tr("{0} 个",n)]))} set={v=>set({treeLimit:Number(v)})}/>
    </Field>
  </Group>
}

export function SecuritySettings({prefs,set}:ProjectPrefs){
  const basic=tr("静态检查"),light=tr("轻量扫描"),deep=tr("深度扫描")
  return <>
    <p className="pref-intro">{tr("开启后，模型回复中包含代码时会提示你检查。确认后在本机运行，不上传项目文件，也不会直接改写源码。")}</p>
    <Group title={tr("扫描层级")}>
      <Field icon={featureIcons.security} label={<>{basic}<span className="security-badge">{tr("免费")}</span></>}
        info={tr("检查本轮生成的代码，自动生成脱敏副本，可用本地模型修复。")}>
        <Switch label={basic} on={prefs.staticCheck} set={staticCheck=>set({staticCheck})}/>
      </Field>
      <Field icon={featureIcons.security} label={light} info={tr("检查 Git 变更和未跟踪文件，提示 SQL 拼接、命令调用和敏感信息泄露风险。")}>
        <Switch label={light} on={prefs.lightScan} set={lightScan=>set({lightScan})}/>
      </Field>
      <Field icon={featureIcons.security} label={deep} info={tr("检查整个工作区，跨文件关联重复凭据和简单函数调用中的敏感数据流。")}>
        <Switch label={deep} on={prefs.deepScan} set={deepScan=>set({deepScan})}/>
      </Field>
    </Group>
  </>
}

export function CodeReviewHint({text,prefs,workspace,open,model}:{text:string,model?:string,prefs:Preferences,workspace:boolean,open:(scope:"light"|"deep")=>void}){
  const [copy,preview]=useState<ReviewCopy>()
  const [hidden,hide]=useState(false),[pending,wait]=useState(false)
  const code=useMemo(()=>{
    if(hidden||!prefs.staticCheck&&!(workspace&&(prefs.lightScan||prefs.deepScan)))return ""
    const blocks:string[]=[]
    let fence="",part:string[]=[]
    for(const line of text.split(/\r?\n/)){
      if(!fence){
        const match=/^\s*(\x60{3,}|~{3,})/.exec(line)
        if(match){fence=match[1];part=[]}
      }else if(line.trim().startsWith(fence)&&line.trim().replaceAll(fence[0],"")===""){
        blocks.push(part.join("\n"));fence=""
      }else part.push(line)
    }
    return blocks.join("\n\n")
  },[hidden,prefs.staticCheck,prefs.lightScan,prefs.deepScan,text,workspace])
  if(!code)return null
  async function review(){
    wait(true)
    try{
      const reviewed=await rpc<ReviewCopy>("checkGenerated",{text:code})
      if(!reviewed.repaired&&!reviewed.notes.length)await ask({title:tr("静态检查"),description:tr("在本次检查范围内未发现匹配项。"),notice:true,confirm:tr("知道了")})
      else preview(reviewed)
    }catch(e){reportError(e as Error)}finally{wait(false)}
  }
  return <>
    {copy&&<ReviewDialog copy={copy} model={model} close={()=>preview(undefined)}/>}
    <div className="review-hint">
      <featureIcons.security/><span className="grow">{tr("代码安全")}</span>
      {prefs.staticCheck&&<button disabled={pending} onClick={review}>{tr("静态检查")}</button>}
      {workspace&&prefs.lightScan&&<button onClick={()=>open("light")}>{tr("轻量扫描")}<ChevronRight/></button>}
      {workspace&&prefs.deepScan&&<button onClick={()=>open("deep")}>{tr("深度扫描")}<ChevronRight/></button>}
      <button className="glyph" aria-label={tr("关闭检查提示")} onClick={()=>hide(true)}><X/></button>
    </div>
  </>
}
