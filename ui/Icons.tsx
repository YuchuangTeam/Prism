import {ScrollText,Trash2,FileSymlink,GitCommitHorizontal,Plug,MapPin,Film,FilePlus2,FolderSearch,FileSearch,Files,Images,Table2,Database,Terminal,Code2,CalendarDays,Ruler,Monitor,
  AppWindow,Archive,AudioLines,BookOpen,Box,Boxes,Brain,Calculator,Clock3,FileInput,
  Shield,FilePenLine,FileText,FlaskConical,FolderOpen,GitBranch,GitFork,
  Globe,Keyboard,Lightbulb,MonitorCog,PaintBucket,RefreshCw,Server,
  ListTree,MousePointerClick,TextCursorInput,Mouse,MousePointer2,Hourglass,
  ServerCog,ShieldCheck,Settings,ListChecks,Target,MessageCircleQuestion,Wrench,type LucideIcon} from "lucide-react"

export function ActivityDots(){
  return <span className="activity-dots" aria-hidden="true"><i/><i/><i/></span>
}

// Navigation and controls for the same feature share one glyph.
export const featureIcons={
  settings:Settings,shortcuts:Keyboard,appearance:PaintBucket,voice:AudioLines,importData:FileInput,
  tools:ShieldCheck,network:Globe,tasks:ListChecks,instructions:FilePenLine,memory:Brain,
  desktop:MonitorCog,browser:AppWindow,models:Box,catalog:Boxes,update:RefreshCw,service:Server,
  ssh:ServerCog,git:GitBranch,trees:GitFork,
  security:Shield,archive:Archive,experiments:FlaskConical,reasoning:Lightbulb,goal:Target,question:MessageCircleQuestion
} as const

const tools=new Map<string,LucideIcon>([
  ["web_search",featureIcons.network],["web_fetch",BookOpen],["get_current_time",Clock3],
  ["calculate",Calculator],["workspace_list",FolderOpen],["workspace_read",FileText],
  ["workspace_write",FilePlus2],
  ["workspace_edit",FilePenLine],
  ["workspace_glob",FolderSearch],
  ["workspace_grep",FileSearch],
  ["document_read",Files],
  ["image_resize",Images],
  ["skill_read",BookOpen],
  ["table_read",Table2],
  ["sqlite_query",Database],
  ["shell",Terminal],
  ["python",Code2],
  ["http_request",Globe],["read_output",ScrollText],
  ["date_math",CalendarDays],
  ["convert_units",Ruler],
  ["todo_write",ListChecks],
  ["todo_read",ListChecks],
  ["task",GitFork],
  ["workspace_delete",Trash2],
  ["workspace_move",FileSymlink],
  ["git_read",GitBranch],
  ["git_stage",FilePlus2],
  ["git_branch",GitBranch],
  ["git_commit",GitCommitHorizontal],
  ["memory_save",Brain],
  ["skill_discover",FolderSearch],
  ["skill_run",BookOpen],
  ["sandbox",Box],
  ["mcp_list",Plug],
  ["mcp_call",Plug],
  ["image_generate",Images],
  ["image_edit",PaintBucket],
  ["video_analyze",Film],
  ["audio_transcribe",AudioLines],
  ["mysql_query",Database],
  ["postgres_query",Database],
  ["schedule_create",CalendarDays],
  ["schedule_manage",CalendarDays],
  ["background_start",Terminal],
  ["background_manage",ListChecks],
  ["memory_search",Brain],
  ["computer_screenshot",Monitor],
  ["computer_browser",AppWindow],
  ["geocode",MapPin],
  ["media_read",Film],
  ["computer_tree",ListTree],["computer_click",MousePointerClick],["computer_type",TextCursorInput],
  ["computer_key",Keyboard],["computer_scroll",Mouse],["computer_pointer",MousePointer2],
  ["computer_window",AppWindow],["computer_wait",Hourglass]
])
export function ToolIcon({name}:{name:string}){
  const Icon=tools.get(name)??Wrench
  return <Icon aria-hidden="true"/>
}
