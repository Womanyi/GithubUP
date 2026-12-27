#requires -Version 5.1
<#
  GithubUP · 生成「单插件版本」（自带 GithubUP 程序与 PortableGit、7-Zip、TinyPinyin）
  作者：ManYi（LuLu）　womanyi2023@outlook.com　许可证：GPL-3.0-or-later
  前置：先运行 scripts\build.ps1 生成 pack\publish-fdd\；输出 pack\Dsh-GitHub-UP-<版本>-standalone-plugin.zip
  解压后得到 Dsh-GitHub-UP\（插件根目录），其 app\ 子目录即完整的 GithubUP 框架依赖版 + PortableGit。
  目标电脑仍需 .NET 8 Desktop Runtime（x64）；不需要另外安装 GithubUP 或 Git。
#>
$ErrorActionPreference = 'Stop'
$repo = Split-Path -Parent $PSScriptRoot
Set-Location $repo
[Console]::OutputEncoding = [System.Text.Encoding]::UTF8

$sdkRoot = 'D:\我的资料\deepseekWork\运行库和sdk'
$sevenZip = if ($env:SEVENZIP) { $env:SEVENZIP } else { Join-Path $sdkRoot '7zip-full\7z.exe' }
if (-not (Test-Path $sevenZip)) { throw "找不到 7-Zip：$sevenZip。可用 SEVENZIP 指定。" }
$publish = Join-Path $repo 'pack\publish-fdd'
if (-not (Test-Path (Join-Path $publish 'GithubUP.exe'))) { throw '找不到 pack\publish-fdd\GithubUP.exe，请先运行 scripts\build.ps1。' }
if (-not (Test-Path (Join-Path $publish 'git\cmd\git.exe'))) { throw '发布目录缺少 PortableGit：pack\publish-fdd\git\cmd\git.exe。' }
$pluginSrc = Join-Path $repo 'plugin\Dsh-GitHub-UP'
$version = (Get-Content (Join-Path $pluginSrc 'package.json') -Raw -Encoding UTF8 | ConvertFrom-Json).version
$packDir = Join-Path $repo 'pack'
$stageRoot = Join-Path $packDir 'standalone-plugin'
$stage = Join-Path $stageRoot 'Dsh-GitHub-UP'
if (Test-Path $stageRoot) { Remove-Item $stageRoot -Recurse -Force }
New-Item -ItemType Directory -Force -Path $stage | Out-Null

# 1) 插件本体放在根目录（与普通 Dsh-GitHub-UP 扩展一致）
robocopy $pluginSrc $stage /E /XD '.git' 'node_modules' /NFL /NDL /NJH /NJS /NP /MT:8 | Out-Null
if ($LASTEXITCODE -ge 8) { throw '复制插件文件失败。' }
$global:LASTEXITCODE = 0

# 2) 自带 app：完整 GithubUP 框架依赖发布目录（含 git、tools\7z、TinyPinyin、docs）；排除 extensions 避免嵌套扩展目录
$appOut = Join-Path $stage 'app'
robocopy $publish $appOut /E /XD 'extensions' /NFL /NDL /NJH /NJS /NP /MT:16 | Out-Null
if ($LASTEXITCODE -ge 8) { throw '复制 GithubUP 应用到插件 app 目录失败。' }
$global:LASTEXITCODE = 0

foreach ($rel in @('index.js', 'package.json', 'app\GithubUP.exe', 'app\GithubUP.Core.dll', 'app\GithubUP.runtimeconfig.json', 'app\TinyPinyin.dll', 'app\tools\7z\7z.exe', 'app\tools\7z\7z.dll', 'app\git\cmd\git.exe', 'app\git\ucrt64\bin\git-lfs.exe', 'app\docs\第三方声明.txt')) {
    if (-not (Test-Path (Join-Path $stage $rel))) { throw ('单插件包缺少必要文件：' + $rel) }
}

# 3) 写一份单插件说明
$note = @"
Dsh-GitHub-UP $version · 单插件版本（自带 GithubUP 程序、PortableGit、7-Zip、TinyPinyin）
开发者：ManYi（LuLu）　womanyi2023@outlook.com　许可证：GPL-3.0-or-later

这个目录本身就是一个完整的 DeepSeek Harness 扩展：
  index.js 等          插件代码（工具 github_up）
  app\                 GithubUP 程序（框架依赖版）+ app\git（PortableGit）+ app\tools\7z + app\docs
使用前提：目标电脑已安装 .NET 8 Desktop Runtime（x64）；不需要另外安装 GithubUP、Git 或 7-Zip。
把 Dsh-GitHub-UP 目录登记/安装到 DeepSeek Harness 后，工具首次调用会自动启动 app\GithubUP.exe，
并优先用随包 Git 执行上传；本机数据目录仍是 %AppData%\GithubUP（可用 GITHUBUP_DATA_DIR 覆盖）。
首次使用请在自动打开的 GithubUP 窗口里到「账号」页添加 GitHub 令牌；之后即可在会话中使用 github_up。
也兼容普通安装版：若 %AppData%\GithubUP\extension.json 存在（在 GithubUP「连接」页启用扩展后写入），
插件优先按该配对信息连接。
"@
[IO.File]::WriteAllText((Join-Path $stage '单插件版本说明.txt'), $note, (New-Object System.Text.UTF8Encoding($false)))

$out = Join-Path $packDir ("Dsh-GitHub-UP-$version-standalone-plugin.zip")
if (Test-Path $out) { Remove-Item $out -Force }
Push-Location $stageRoot
try {
    & $sevenZip a -tzip -mx=3 -mmt=on -bsp0 -bso0 $out 'Dsh-GitHub-UP' | Out-Null
    $code = $LASTEXITCODE
} finally { Pop-Location }
if ($code -gt 1) { throw "7-Zip 创建单插件 zip 失败（退出码 $code）。" }
$listing = (& $sevenZip l $out | Out-String)
foreach ($needle in @('Dsh-GitHub-UP\index.js', 'Dsh-GitHub-UP\app\GithubUP.exe', 'Dsh-GitHub-UP\app\git\cmd\git.exe', 'Dsh-GitHub-UP\app\tools\7z\7z.exe', 'Dsh-GitHub-UP\app\TinyPinyin.dll')) {
    if ($listing -notmatch [regex]::Escape($needle)) { throw ('单插件 zip 缺少文件：' + $needle) }
}
if ($listing -match 'app\\extensions\\') { throw '单插件 zip 不应包含 app\extensions（避免嵌套重复扩展）。' }
if ($listing -match 'coreclr\.dll') { throw '单插件 zip 意外包含自包含 .NET 运行时 coreclr.dll。' }
if (Test-Path $stageRoot) { Remove-Item $stageRoot -Recurse -Force }
Write-Host ('单插件版本已生成：{0}（{1:N1} MB）' -f $out, ((Get-Item $out).Length / 1MB)) -ForegroundColor Green
Write-Host '包含：插件根目录 + app\（GithubUP 程序、PortableGit、7-Zip、TinyPinyin 与文档）。目标电脑需 .NET 8 Desktop Runtime x64。'
