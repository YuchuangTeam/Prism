import {tr} from "./i18n"
import {useLayoutEffect,useRef,useState} from "react"
import {createPortal} from "react-dom"
import {Paperclip,X} from "lucide-react"
import type {FileItem} from "./bridge"

function ImagePreview({src,name,close}:{src:string,name:string,close:()=>void}){
  const dialog=useRef<HTMLDialogElement>(null)
  const [zoom,setZoom]=useState(0)
  useLayoutEffect(()=>{
    const el=dialog.current!
    const update=()=>window.dispatchEvent(new Event("prism:dialog"))
    el.showModal();update()
    return()=>{el.close();update()}
  },[])
  return createPortal(<dialog ref={dialog} className="prism-dialog image-preview" aria-label={tr("图片预览")+" "+name}
    onCancel={e=>{e.preventDefault();close()}}
    onClick={e=>{if(e.target===e.currentTarget)close()}}>
    <header>
      <h2 title={name}>{name}</h2>
      <button type="button" className="dialog-x" aria-label={tr("关闭图片预览")} onClick={close}><X/></button>
    </header>
    <div className="image-viewport">
      <button type="button" aria-label={zoom?tr("适应窗口"):tr("放大图片")} aria-pressed={!!zoom}
        onClick={e=>{
          const image=e.currentTarget.querySelector("img")!
          setZoom(zoom?0:Math.max(image.naturalWidth,image.clientWidth*2))
        }}>
        <img src={src} alt={name} style={zoom?{width:zoom}:undefined}/>
      </button>
    </div>
  </dialog>,document.body)
}

export function FileTag({file}:{file:FileItem}){
  const [open,setOpen]=useState(false)
  if(!file.jpeg)return <span className="file" title={file.name}><Paperclip/><span>{file.name}</span></span>
  const src="data:image/jpeg;base64,"+file.jpeg
  return <>
    <button type="button" className="file image-file" title={file.name} aria-label={tr("预览图片")+" "+file.name}
      aria-haspopup="dialog" onClick={()=>setOpen(true)}>
      <img src={src} alt=""/><span>{file.name}</span>
    </button>
    {open&&<ImagePreview src={src} name={file.name} close={()=>setOpen(false)}/>}
  </>
}
