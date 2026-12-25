Unicode True
!include "MUI2.nsh"
!include "LogicLib.nsh"
!include "x64.nsh"
!ifndef PRISM_VERSION
  !error "Pass /DPRISM_VERSION through tools/Publish.ps1"
!endif
!ifndef PRISM_ROOT
  !error "Pass /DPRISM_ROOT through tools/Publish.ps1"
!endif
!define VERSION "${PRISM_VERSION}"
!define UNKEY "Software\Microsoft\Windows\CurrentVersion\Uninstall\Prism.Prism"
!define MUI_ICON "${PRISM_ROOT}\app\app.ico"
!define MUI_UNICON "${PRISM_ROOT}\app\app.ico"
Name "Prism"
Caption "Prism ${VERSION} 安装"
OutFile "${PRISM_ROOT}\dist\Prism-${VERSION}-win-x64-setup.exe"
InstallDir "$LOCALAPPDATA\Programs\Prism"
RequestExecutionLevel user
SetCompressor /SOLID lzma
SetCompressorDictSize 32
ShowInstDetails nevershow
ShowUninstDetails nevershow
VIProductVersion "${VERSION}.0"
VIAddVersionKey "ProductName" "Prism"
VIAddVersionKey "FileDescription" "Prism"
VIAddVersionKey "LegalCopyright" "Prism"
VIAddVersionKey "FileVersion" "${VERSION}"
VIAddVersionKey "ProductVersion" "${VERSION}"
!define MUI_ABORTWARNING
!define MUI_WELCOMEPAGE_TITLE "安装 Prism"
!define MUI_WELCOMEPAGE_TEXT "安装聊天、工具授权、模型管理和本地 API 服务。$\r$\n$\r$\n请先从托盘退出已运行的 Prism。该版本使用独立的设置、密钥和对话目录。$\r$\n$\r$\n需要 Windows x64、.NET 8 桌面运行时和 WebView2。模型和推理引擎按需下载。"
!insertmacro MUI_PAGE_WELCOME
!insertmacro MUI_PAGE_INSTFILES
!define MUI_FINISHPAGE_RUN "$INSTDIR\Prism.exe"
!insertmacro MUI_PAGE_FINISH
!insertmacro MUI_UNPAGE_CONFIRM
!insertmacro MUI_UNPAGE_INSTFILES
!insertmacro MUI_LANGUAGE "SimpChinese"

!macro CheckLock Key
  System::Call 'kernel32::CreateMutexW(p 0, i 0, w "${Key}") p.r0 ?e'
  Pop $1
  ${If} $0 == 0
  ${OrIf} $1 == 183
    MessageBox MB_ICONEXCLAMATION|MB_OK "请先右键单击托盘中的 Prism 图标，选择“退出”。" /SD IDOK
    SetErrorLevel 10
    Abort
  ${EndIf}
!macroend
!macro CheckRunning
  SetShellVarContext current
  SetRegView 64
  !insertmacro CheckLock "Local\Prism.Workspace"
  !insertmacro CheckLock "Local\Prism.Main.01"
!macroend
Function .onInit
  ${IfNot} ${RunningX64}
    MessageBox MB_ICONSTOP|MB_OK "需要 64 位 Windows。" /SD IDOK
    SetErrorLevel 11
    Abort
  ${EndIf}
  !insertmacro CheckRunning
FunctionEnd
Function un.onInit
  !insertmacro CheckRunning
FunctionEnd

Section "Prism"
  SetOverwrite on
  ${IfNot} ${FileExists} "$LOCALAPPDATA\Prism\Backend\Strata\app-settings.json"
  ${AndIfNot} ${FileExists} "$LOCALAPPDATA\Prism\Backend\State\native-host.json"
  ${AndIfNot} ${FileExists} "$LOCALAPPDATA\Prism\Backend\Models\*.*"
    CreateDirectory "$LOCALAPPDATA\Prism\Models"
  ${EndIf}
  SetOutPath "$INSTDIR"
  File /r /x .DS_Store /x "*.pdb" "${PRISM_ROOT}\stage\*"
  Delete "$INSTDIR\Markdig.dll"
  Delete "$INSTDIR\Licenses\Markdig.txt"
  Delete "$INSTDIR\Licenses\lucide.txt"
  RMDir "$INSTDIR\Licenses"
  SetOutPath "$INSTDIR"
  WriteUninstaller "$INSTDIR\Uninstall.exe"
  Delete "$SMPROGRAMS\Prism 棱镜.lnk"
  CreateShortCut "$DESKTOP\Prism.lnk" "$INSTDIR\Prism.exe" "" "$INSTDIR\Prism.exe" 0
  CreateShortCut "$SMPROGRAMS\Prism.lnk" "$INSTDIR\Prism.exe" "" "$INSTDIR\Prism.exe" 0
  WriteRegStr HKCU "${UNKEY}" "DisplayName" "Prism"
  WriteRegStr HKCU "${UNKEY}" "Publisher" "Prism"
  WriteRegStr HKCU "${UNKEY}" "DisplayVersion" "${VERSION}"
  WriteRegStr HKCU "${UNKEY}" "DisplayIcon" "$INSTDIR\Prism.exe"
  WriteRegStr HKCU "${UNKEY}" "InstallLocation" "$INSTDIR"
  WriteRegStr HKCU "${UNKEY}" "UninstallString" '"$INSTDIR\Uninstall.exe"'
  WriteRegStr HKCU "${UNKEY}" "QuietUninstallString" '"$INSTDIR\Uninstall.exe" /S'
  WriteRegDWORD HKCU "${UNKEY}" "NoRepair" 1
  WriteRegDWORD HKCU "${UNKEY}" "NoModify" 1
  SectionGetSize 0 $0
  WriteRegDWORD HKCU "${UNKEY}" "EstimatedSize" $0
SectionEnd

Section "Uninstall"
  Delete "$DESKTOP\Prism.lnk"
  Delete "$SMPROGRAMS\Prism.lnk"
  DeleteRegKey HKCU "${UNKEY}"
  Delete "$INSTDIR\Prism.exe"
  Delete "$INSTDIR\Prism.Media.dll"
  Delete "$INSTDIR\Prism.dll"
  Delete "$INSTDIR\Prism.deps.json"
  Delete "$INSTDIR\Prism.runtimeconfig.json"
  Delete "$INSTDIR\Prism-LICENSE.txt"
  Delete "$INSTDIR\THIRD-PARTY.md"
  Delete "$INSTDIR\Microsoft.Web.WebView2.*.dll"
  Delete "$INSTDIR\WebView2Loader.dll"
  RMDir /r "$INSTDIR\www"
  RMDir /r "$INSTDIR\runtimes"
  RMDir /r "$INSTDIR\runtime"
  Delete "$INSTDIR\Uninstall.exe"
  RMDir "$INSTDIR"
SectionEnd
