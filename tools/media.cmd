@echo off
setlocal
for /f "usebackq tokens=*" %%i in (`"%ProgramFiles(x86)%\Microsoft Visual Studio\Installer\vswhere.exe" -latest -products * -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath`) do set "VSROOT=%%i"
if not defined VSROOT exit /b 2
call "%VSROOT%\VC\Auxiliary\Build\vcvars64.bat" >nul || exit /b 3
if not exist "%~1" mkdir "%~1"
pushd "%~1"
cl /nologo /std:c++20 /permissive- /EHsc /O1 /MT /LD /utf-8 "%~dp0..\app\Media.cpp" /link /out:Prism.Media.dll windowsapp.lib query.lib ole32.lib /OPT:REF /OPT:ICF
set "RESULT=%errorlevel%"
popd
exit /b %RESULT%
