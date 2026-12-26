param(
    [string]$DependencyCache = ''
)

$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
Set-Location $root
$version = ([xml](Get-Content app\Prism.csproj -Raw)).Project.PropertyGroup.Version
if ($version -notmatch '^\d+\.\d+\.\d+$') { throw 'Invalid Prism version' }
if (Test-Path 'stage') { Remove-Item -LiteralPath 'stage' -Recurse -Force }
npm.cmd ci --no-audit --no-fund
if ($LASTEXITCODE) { throw 'npm ci failed' }
npm.cmd run build
if ($LASTEXITCODE) { throw 'UI build failed' }
dotnet publish app\Prism.csproj -c Release -o stage -p:DebugType=None -p:DebugSymbols=false
if ($LASTEXITCODE) { throw 'Windows build failed' }
& "$PSScriptRoot\Prepare.ps1" -DependencyCache $DependencyCache
Remove-Item 'stage\Microsoft.Web.WebView2.*.xml' -ErrorAction SilentlyContinue
New-Item -ItemType Directory -Force dist | Out-Null
$nsis = Get-Command makensis.exe -ErrorAction SilentlyContinue
if ($nsis) { $builder = $nsis.Source } else { $builder = Join-Path ([Environment]::GetFolderPath('ProgramFilesX86')) 'NSIS\makensis.exe' }
if (!(Test-Path $builder)) { throw 'NSIS 3 is required to create the installer.' }
if (!(Test-Path -LiteralPath 'stage\Prism.exe')) { throw 'Published Windows application not found.' }
& $builder /V2 "/DPRISM_VERSION=$version" "/DPRISM_ROOT=$root" tools\installer.nsi
if ($LASTEXITCODE -ne 0) { throw 'Installer build failed' }
$exe = "Prism-$version-win-x64-setup.exe"
$hash = (Get-FileHash "dist\$exe" -Algorithm SHA256).Hash.ToLowerInvariant()
# Use LF so the same file also works with shasum on macOS.
"$hash  $exe`n" | Set-Content dist\checksums.txt -Encoding ascii -NoNewline
