# 一键打包：同时产出自包含版（免装运行时）和框架依赖版（1 MB，需装 .NET 8 桌面运行时）
param(
    # 压缩包命名用的版本号（如 1.2.1 或 1.2.1-BETA），留空则读取 csproj 里的 Version
    [string]$Version = ''
)
$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot

# 先把版本号定下来并校验，再动磁盘：参数写错不该破坏上一次打好的包
if (-not $Version.Trim()) {
    $Version = ([xml](Get-Content (Join-Path $PSScriptRoot 'NTEServerSwitch.csproj') -Raw)).Project.PropertyGroup.Version.Trim()
}
$Version = $Version.TrimStart('v', 'V')
if ($Version -notmatch '^[0-9]+(\.[0-9]+)+(-[0-9A-Za-z.]+)?$') {
    throw "版本号格式不对：$Version（应形如 1.2.1 或 1.2.1-BETA）"
}

$dist = Join-Path $PSScriptRoot 'dist'
New-Item -ItemType Directory -Path $dist -Force | Out-Null

# 只清理本脚本自己产出的东西（两个发布目录 + 旧压缩包）。
# 绝不整目录删 dist —— 里面可能放着 release-note 这类不在 git 里的素材，删掉就找不回来了。
$variants = @('self-contained', 'need-runtime')
$stale = @($variants)
$stale += @(Get-ChildItem $dist -Filter 'NTEServerSwitch_v*.zip' -File -ErrorAction SilentlyContinue | Select-Object -ExpandProperty Name)

foreach ($name in $stale) {
    $path = Join-Path $dist $name
    if (-not (Test-Path $path)) { continue }
    try {
        Remove-Item $path -Recurse -Force -ErrorAction Stop
    }
    catch {
        # 正被运行中的切服器占用：改名让路，产物照常写进 dist
        $stamp = Get-Date -Format 'yyyyMMdd-HHmmss'
        $old = $name + '.old-' + $stamp
        try {
            Move-Item $path (Join-Path $dist $old) -ErrorAction Stop
            Write-Host "==> $name 正被占用，已改名为 $old（确认没在用后可手动删除）" -ForegroundColor Yellow
        }
        catch {
            $dist = Join-Path $PSScriptRoot ('dist-' + $stamp)
            New-Item -ItemType Directory -Path $dist -Force | Out-Null
            Write-Host "==> $name 被占用且无法改名，本次产物改放到 $(Split-Path $dist -Leaf)" -ForegroundColor Yellow
            break
        }
    }
}

function Publish-Variant {
    param([string]$Name, [bool]$SelfContained)

    $out = Join-Path $dist $Name
    $cmd = @(
        'publish', 'NTEServerSwitch.csproj',
        '-c', 'Release',
        '-r', 'win-x64',
        '--self-contained', $SelfContained.ToString().ToLowerInvariant(),
        # 让打出来的 exe 里也带上同一个版本号，否则「关于」页显示的跟包名对不上
        ('-p:Version=' + $Version),
        '-p:PublishSingleFile=true',
        '-p:DebugType=none',
        '-o', $out,
        '-v', 'quiet',
        '--nologo'
    )
    if ($SelfContained) {
        # 注意：不要加 -p:InvariantGlobalization=true，WPF 会因为缺 ICU 在排版时抛 TypeInitializationException
        $cmd += @('-p:EnableCompressionInSingleFile=true', '-p:InvariantGlobalization=false')
    }

    Write-Host "==> 发布 $Name" -ForegroundColor Cyan
    & dotnet @cmd
    if ($LASTEXITCODE -ne 0) { throw "发布失败：$Name" }
}

Publish-Variant -Name 'self-contained' -SelfContained $true
Publish-Variant -Name 'need-runtime' -SelfContained $false

foreach ($name in $variants) {
    $dir = Join-Path $dist $name
    if (-not (Test-Path $dir)) { throw "缺少产物目录：$name" }
    $zip = Join-Path $dist ("NTEServerSwitch_v" + $Version + "_" + $name + ".zip")
    Write-Host "==> 压缩 $name" -ForegroundColor Cyan
    Compress-Archive -Path (Join-Path $dir '*') -DestinationPath $zip -Force
}

Write-Host ''
Write-Host ('完成，产物在 ' + (Split-Path $dist -Leaf) + '\：') -ForegroundColor Green
Get-ChildItem $dist -Filter ("NTEServerSwitch_v{0}_*.zip" -f $Version) | ForEach-Object {
    Write-Host ('  {0}  ({1:N1} MB)' -f $_.Name, ($_.Length / 1MB))
}
