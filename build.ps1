<#
.SYNOPSIS
编译 Release 版本并将 DLL、模组清单和资源打包到 dist 目录。
.PARAMETER GameDir
包含 VintagestoryAPI.dll 的游戏安装目录。
.PARAMETER DataDir
包含 Mods 子目录的游戏数据目录，仅在指定 -Install 时使用。
.PARAMETER Install
将新包校验并安装到 Mods，然后清理可确认为本模组的其他发行版本。
.EXAMPLE
.\build.ps1 -GameDir 'C:\Games\VintageStory'
#>

param(
    [string]$GameDir = "E:\复古物语\1.22.7",
    [string]$DataDir = "E:\复古物语\1.23",
    [switch]$Install
)

$ErrorActionPreference = "Stop"
$proj = Split-Path -Parent $MyInvocation.MyCommand.Path
$dist = Join-Path $proj "dist"

function Publish-Package([string]$Source, [string]$Destination) {
    # 临时文件和正式文件处于同一目录，已有版本在替换成功前始终可用。
    if ([IO.File]::Exists($Destination)) {
        [IO.File]::Replace($Source, $Destination, [NullString]::Value)
    } else {
        [IO.File]::Move($Source, $Destination)
    }
}

function Test-FreePlaceRelease([IO.FileInfo]$File) {
    if ($File.Attributes -band [IO.FileAttributes]::ReparsePoint) { return $false }
    if ($File.Name -cnotmatch '^freeplace-\d+\.\d+\.\d+(?:-[0-9A-Za-z.-]+)?(?:\+[0-9A-Za-z.-]+)?\.zip$') { return $false }

    try {
        $archive = [IO.Compression.ZipFile]::OpenRead($File.FullName)
        try {
            $manifest = $archive.GetEntry('modinfo.json')
            if ($null -eq $manifest) { return $false }
            $reader = [IO.StreamReader]::new($manifest.Open())
            try { $info = $reader.ReadToEnd() | ConvertFrom-Json -ErrorAction Stop }
            finally { $reader.Dispose() }
            return $info.modid -ceq 'freeplace' -and $File.Name -ceq "freeplace-$($info.version).zip"
        } finally { $archive.Dispose() }
    } catch {
        # 损坏、被占用或缺少有效清单的文件保留给用户处理。
        return $false
    }
}

Write-Host "== 编译 =="
& dotnet build (Join-Path $proj "FreePlace.csproj") -c Release -p:GameDir=$GameDir --nologo -v:minimal
if ($LASTEXITCODE -ne 0) { throw "编译失败" }

$dll = Join-Path $proj "bin\Release\FreePlace.dll"
if (-not (Test-Path -LiteralPath $dll)) { throw "找不到编译产物：$dll" }

$version = (Get-Content -LiteralPath (Join-Path $proj "modinfo.json") -Raw | ConvertFrom-Json).version
if (-not (Test-Path -LiteralPath $dist)) { New-Item -ItemType Directory -Force -Path $dist | Out-Null }
$zipPath = Join-Path $dist "freeplace-$version.zip"

Write-Host "== 打包 =="
Add-Type -AssemblyName System.IO.Compression.FileSystem
$files = [ordered]@{
    'FreePlace.dll' = $dll
    'modinfo.json' = Join-Path $proj 'modinfo.json'
    'modicon.png' = Join-Path $proj 'modicon.png'
}
$license = Join-Path $proj 'LICENSE'
if (Test-Path -LiteralPath $license -PathType Leaf) { $files['LICENSE'] = $license }
foreach ($asset in Get-ChildItem -LiteralPath (Join-Path $proj 'assets') -File -Recurse -Force) {
    $files[$asset.FullName.Substring($proj.Length + 1).Replace('\', '/')] = $asset.FullName
}

$tempName = '.freeplace-' + [guid]::NewGuid().ToString('N') + '.tmp'
$tempZip = Join-Path $dist $tempName
try {
    $archive = [IO.Compression.ZipFile]::Open($tempZip, [IO.Compression.ZipArchiveMode]::Create)
    try {
        foreach ($entry in $files.GetEnumerator()) {
            [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive, $entry.Value, $entry.Key) | Out-Null
        }
    } finally { $archive.Dispose() }
    Publish-Package $tempZip $zipPath
} finally { [IO.File]::Delete($tempZip) }
Write-Host "包已生成：$zipPath"

if ($Install) {
    $modsDir = Get-Item -LiteralPath (Join-Path $DataDir 'Mods') -ErrorAction Stop
    if (-not $modsDir.PSIsContainer) { throw "找不到数据目录的 Mods：$modsDir" }
    $modsDir = $modsDir.FullName
    $target = Join-Path $modsDir (Split-Path -Leaf $zipPath)
    $pending = Join-Path $modsDir $tempName
    # 同一 Mods 目录中，一次只允许一个安装进程替换文件和清理旧版。
    $lock = [IO.FileStream]::new((Join-Path $modsDir '.freeplace-install.lock'), [IO.FileMode]::CreateNew,
        [IO.FileAccess]::Write, [IO.FileShare]::None, 4096, [IO.FileOptions]::DeleteOnClose)
    try {
        if ((Test-Path -LiteralPath $target) -and -not (Test-FreePlaceRelease (Get-Item -LiteralPath $target -Force))) {
            throw "目标已有同名文件，无法确认为 Free Place 发行包：$target"
        }
        [IO.File]::Copy($zipPath, $pending)
        if ((Get-FileHash -LiteralPath $pending).Hash -ne (Get-FileHash -LiteralPath $zipPath).Hash) {
            throw "安装包校验失败：$pending"
        }
        Publish-Package $pending $target

        foreach ($file in Get-ChildItem -LiteralPath $modsDir -File -Filter 'freeplace-*.zip') {
            if ($file.FullName -ne $target -and (Test-FreePlaceRelease $file)) {
                Remove-Item -LiteralPath $file.FullName -Force
            }
        }
    } finally {
        try { [IO.File]::Delete($pending) } finally { $lock.Dispose() }
    }
    Write-Host "已安装到：$target"
}
