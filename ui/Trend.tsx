import {tr} from "./i18n"
import {useState} from "react"

export type DataPoint={value:number|null,at:number|null}
type Props={title:string,points:DataPoint[],unit:string,limit?:number|null,align?:"left"|"right"}

function describe({value,at}:DataPoint,unit:string){
  const reading=value==null?tr("暂无数据"):value.toLocaleString(document.documentElement.lang,{maximumFractionDigits:2})+" "+unit
  if(at==null)return reading
  const seconds=Math.max(0,Math.round((Date.now()-at)/1000))
  return reading+" · "+(seconds?seconds+tr("秒前"):tr("刚刚"))
}

export function Trend({title,points,unit,limit,align}:Props){
  const [position,setPosition]=useState<number|null>(null)
  const last=points.length-1
  const max=limit||Math.max(1,...points.map(p=>p.value??0))
  // Use one coordinate calculation for both the line and the hover marker.
  const x=(i:number)=>last?i/last:1
  const y=(value:number)=>29-27*Math.max(0,Math.min(1,value/max))
  const paths:string[]=[]
  let segment=""
  for(const [i,{value}] of points.entries()){
    if(value==null){if(segment)paths.push(segment);segment="";continue}
    segment+=(segment?" L":"M")+(x(i)*200).toFixed(2)+" "+y(value).toFixed(2)
  }
  if(segment)paths.push(segment)
  if(!points.length)return null
  const index=Math.round((position??1)*last)
  const {value}=points[index]
  const label=describe(points[index],unit)
  const left=x(index)*100+"%"
  return <div className="trend" role="slider" aria-label={title+tr("历史采样")} tabIndex={0}
    aria-valuemin={0} aria-valuemax={last} aria-valuenow={index} aria-valuetext={label}
    onPointerMove={e=>{
      const box=e.currentTarget.getBoundingClientRect()
      if(box.width)setPosition(Math.max(0,Math.min(1,(e.clientX-box.left)/box.width)))
    }}
    onPointerLeave={()=>setPosition(null)} onPointerCancel={()=>setPosition(null)}
    onFocus={e=>{if(e.currentTarget.matches(":focus-visible"))setPosition(1)}} onBlur={()=>setPosition(null)}
    onKeyDown={e=>{
      const next:Record<string,number>={ArrowLeft:index-1,ArrowDown:index-1,ArrowRight:index+1,ArrowUp:index+1,Home:0,End:last}
      if(e.key==="Escape"&&position!=null){e.stopPropagation();setPosition(null)}
      if(Object.hasOwn(next,e.key)){
        e.preventDefault()
        setPosition(x(Math.min(last,Math.max(0,next[e.key]))))
      }
    }}>
    <svg aria-hidden="true" viewBox="0 0 200 32" preserveAspectRatio="none">
      <path d="M0 29 H200" stroke="var(--border)" strokeDasharray="2 3" vectorEffect="non-scaling-stroke"/>
      {paths.map((d,i)=><path key={i} d={d.includes(" L")?d:d+" l0 0"} fill="none" stroke="currentColor" strokeWidth="1.45" strokeLinecap="round" vectorEffect="non-scaling-stroke"/>)}
    </svg>
    {position!=null&&<>
      <i className="trend-cursor" style={{left}}>{value!=null&&<b style={{top:y(value)/32*100+"%"}}/>}</i>
      <span role="tooltip" style={align?{[align]:0}:{left,transform:"translateX(-"+left+")"}}>{label}</span>
    </>}
  </div>
}
