param(
    [Parameter(Mandatory=$true)][string]$Version,
    [string]$Notes = "双端合一 · 全量官车/Mod自动扫描 + 自定义比赛组别 + 单页滚动逐车设置 + 在线热更新",
    [string[]]$BaseUrls = @("https://github.com/MaxQ-42/AC-Multiplayer-AI/releases/download/v$Version"),
    [string]$OutDir = "",
    [string]$PrivateKeyXmlPath = ""
)
$ErrorActionPreference = 'Stop'
$src = Join-Path (Split-Path -Parent $PSScriptRoot) 'src'
if ([string]::IsNullOrWhiteSpace($OutDir)) {
    $OutDir = Join-Path $PSScriptRoot "release-v$Version"
}
[IO.Directory]::CreateDirectory($OutDir) | Out-Null
$csc = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
$sources = @(Get-ChildItem -LiteralPath $src -Filter *.cs -File | ForEach-Object FullName)

$uniName = "ACMultiplayerAI-$Version.exe"
$uniExe = Join-Path $OutDir $uniName
$opts = @(
    '/nologo','/optimize+','/target:winexe','/platform:x64','/codepage:65001','/main:Program',
    "/out:$uniExe","/win32icon:$src\app.ico",
    "/resource:$src\colors.txt,colors","/resource:$src\app.png,mark",
    '/r:System.Windows.Forms.dll','/r:System.Drawing.dll','/r:System.Web.Extensions.dll',
    '/r:System.IO.Compression.dll','/r:System.IO.Compression.FileSystem.dll','/r:Microsoft.CSharp.dll'
)
$opts += "/resource:$src\plugin\NJFormation.dll,formation"
$opts += $sources
& $csc @opts
if ($LASTEXITCODE) { throw "Compile failed: $uniExe" }

$hash = (Get-FileHash -LiteralPath $uniExe -Algorithm SHA256).Hash
$size = (Get-Item -LiteralPath $uniExe).Length

$sig = ""
if (![string]::IsNullOrWhiteSpace($PrivateKeyXmlPath) -and (Test-Path -LiteralPath $PrivateKeyXmlPath)) {
    $rsa = New-Object System.Security.Cryptography.RSACryptoServiceProvider
    $rsa.FromXmlString([IO.File]::ReadAllText($PrivateKeyXmlPath))
    $canonical = "$Version|$($hash.ToUpperInvariant())|"
    $bytes = [Text.Encoding]::UTF8.GetBytes($canonical)
    $sig = [Convert]::ToBase64String($rsa.SignData($bytes, [System.Security.Cryptography.CryptoConfig]::MapNameToOID("SHA256")))
    $rsa.Dispose()
}

$urls = @($BaseUrls | ForEach-Object { "$($_.TrimEnd('/'))/$uniName" })
$pkgObj = [ordered]@{ sha256 = $hash; size = $size; urls = $urls }
$manifest = [ordered]@{
    version = $Version
    publishedAt = (Get-Date).ToString("yyyy-MM-dd")
    notes = $Notes
    signature = $sig
    universal = $pkgObj
    host = $pkgObj
    guest = $pkgObj
}

$manifestPath = Join-Path $OutDir "manifest.json"
[IO.File]::WriteAllText($manifestPath, ($manifest | ConvertTo-Json -Depth 5), [Text.UTF8Encoding]::new($false))
Write-Host "=== 6.3+ 通用轻量在线更新包已生成 ==="
Write-Host "文件: $uniName ($([math]::Round($size/1KB,1)) KB) SHA256=$hash"
Write-Host "清单: $manifestPath"
