param(
    [string]$DependencyCache = ''
)

$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
if (!$DependencyCache) { $DependencyCache = Join-Path $root '.cache\dependencies' }
$DependencyCache = [IO.Path]::GetFullPath($DependencyCache)
$manifest = Get-Content -LiteralPath (Join-Path $PSScriptRoot 'dependencies.json') -Raw | ConvertFrom-Json
New-Item -ItemType Directory -Force -Path $DependencyCache | Out-Null

function Get-VerifiedDependency($dependency) {
    $ProgressPreference = 'SilentlyContinue'
    $path = Join-Path $DependencyCache $dependency.file
    if (Test-Path -LiteralPath $path) {
        if ((Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash -eq $dependency.sha256) { return $path }
        throw "Cached dependency has an unexpected SHA-256: $path. Remove it and retry."
    }
    $temporary = "$path.$([guid]::NewGuid().ToString('N')).partial"
    try {
        [Net.ServicePointManager]::SecurityProtocol = [Net.ServicePointManager]::SecurityProtocol -bor [Net.SecurityProtocolType]::Tls12
        Write-Host "Downloading $($dependency.file)"
        Invoke-WebRequest -UseBasicParsing -Uri $dependency.url -OutFile $temporary
        if ((Get-FileHash -LiteralPath $temporary -Algorithm SHA256).Hash -ne $dependency.sha256) {
            throw "SHA-256 mismatch for $($dependency.file)"
        }
        Move-Item -LiteralPath $temporary -Destination $path
    } finally {
        if (Test-Path -LiteralPath $temporary) { Remove-Item -LiteralPath $temporary -Force }
    }
    return $path
}

function Copy-ZipEntry($entry, $destination) {
    $parent = Split-Path $destination -Parent
    New-Item -ItemType Directory -Force -Path $parent | Out-Null
    $source = $entry.Open()
    try {
        $output = [IO.File]::Open($destination, [IO.FileMode]::Create, [IO.FileAccess]::Write)
        try { $source.CopyTo($output) } finally { $output.Dispose() }
    } finally { $source.Dispose() }
}

$controlZip = Get-VerifiedDependency $manifest.control
$nodeZip = Get-VerifiedDependency $manifest.node
Add-Type -AssemblyName System.IO.Compression.FileSystem
$stage = Join-Path $root 'stage'
New-Item -ItemType Directory -Force -Path $stage | Out-Null
$work = Join-Path $stage ('.runtime-' + [guid]::NewGuid().ToString('N'))
$target = Join-Path $stage 'runtime'
New-Item -ItemType Directory -Path $work | Out-Null
try {
    Copy-Item -Path (Join-Path $root 'runtime\*') -Destination $work -Recurse -Force
    $libraries = Get-Content -LiteralPath (Join-Path $PSScriptRoot 'libraries.json') -Raw | ConvertFrom-Json
    foreach ($wheel in $libraries) {
        $archive = Get-VerifiedDependency $wheel
        [IO.Compression.ZipFile]::ExtractToDirectory($archive, (Join-Path $work 'libraries'))
    }
    $control = Join-Path $work 'control'
    $controlPrefix = [IO.Path]::GetFullPath($control) + [IO.Path]::DirectorySeparatorChar
    New-Item -ItemType Directory -Path $control | Out-Null
    $zip = [IO.Compression.ZipFile]::OpenRead($controlZip)
    try {
        foreach ($entry in $zip.Entries) {
            $name = $entry.FullName
            if ($name.EndsWith('/') -or $name.EndsWith('.pdb', [StringComparison]::OrdinalIgnoreCase)) { continue }
            # This optional upstream model vector has a separate license and is not used by Prism.
            if ($name.StartsWith('data/experimental-speed-projection/', [StringComparison]::OrdinalIgnoreCase)) { continue }
            if ($name.Contains('\') -or $name.Contains(':') -or $name.StartsWith('/')) { throw "Unsafe ZIP entry: $name" }
            $destination = [IO.Path]::GetFullPath((Join-Path $control $name))
            if (!$destination.StartsWith($controlPrefix, [StringComparison]::OrdinalIgnoreCase)) { throw "Unsafe ZIP entry: $name" }
            Copy-ZipEntry $entry $destination
        }
    } finally { $zip.Dispose() }
    if ((Get-Content -LiteralPath (Join-Path $control 'VERSION') -Raw).Trim() -ne $manifest.control.version) {
        throw 'Unexpected Strata Control version'
    }
    foreach ($file in @('strata.py', 'tools\strata_mcp.py', 'python\python.exe')) {
        if (!(Test-Path -LiteralPath (Join-Path $control $file))) { throw "Missing Control file: $file" }
    }
    Copy-Item -LiteralPath (Join-Path $root 'third_party\strata-host') -Destination (Join-Path $work 'host') -Recurse
    $node = [IO.Compression.ZipFile]::OpenRead($nodeZip)
    try {
        $prefix = "node-v$($manifest.node.version)-win-x64/"
        foreach ($pair in @(@('node.exe', 'node\node.exe'), @('LICENSE', 'Node-LICENSE.txt'))) {
            $entry = $node.GetEntry($prefix + $pair[0])
            if (!$entry) { throw "Missing Node file: $($pair[0])" }
            Copy-ZipEntry $entry (Join-Path $work $pair[1])
        }
    } finally { $node.Dispose() }
    $packages = $env:NUGET_PACKAGES
    if (!$packages) { $packages = Join-Path $env:USERPROFILE '.nuget\packages' }
    $webviewLicense = Join-Path $packages 'microsoft.web.webview2\1.0.4022.49\LICENSE.txt'
    if (!(Test-Path -LiteralPath $webviewLicense)) { throw 'WebView2 license not found. Run dotnet restore first.' }
    Copy-Item -LiteralPath $webviewLicense -Destination (Join-Path $work 'WebView2-LICENSE.txt')
    if (Test-Path -LiteralPath $target) { Remove-Item -LiteralPath $target -Recurse -Force }
    Move-Item -LiteralPath $work -Destination $target
    Copy-Item -LiteralPath (Join-Path $root 'LICENSE') -Destination (Join-Path $stage 'Prism-LICENSE.txt') -Force
    Copy-Item -LiteralPath (Join-Path $root 'THIRD_PARTY.md') -Destination (Join-Path $stage 'THIRD-PARTY.md') -Force
} finally {
    if (Test-Path -LiteralPath $work) { Remove-Item -LiteralPath $work -Recurse -Force }
}
