import type {Ref} from "react"
import {Search} from "lucide-react"

type Props={
  label:string,placeholder?:string,value:string,onChange:(text:string)=>void,
  ref?:Ref<HTMLInputElement>,autoFocus?:boolean,onEnter?:()=>void
}

export function SearchField({label,placeholder=label+"…",value,onChange,ref,autoFocus,onEnter}:Props){
  return <label className="search-field">
    <Search aria-hidden="true"/>
    <input type="search" ref={ref} autoFocus={autoFocus} aria-label={label} placeholder={placeholder}
      value={value} onChange={e=>onChange(e.target.value)} onKeyDown={e=>{
        if(e.nativeEvent.isComposing)return
        if(e.key==="Enter"&&onEnter){
          e.preventDefault()
          onEnter()
        }
        if(e.key==="Escape"&&value){
          e.preventDefault()
          e.stopPropagation()
          onChange("")
        }
      }}/>
  </label>
}
