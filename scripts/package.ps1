#requires -Version 5.1
<#
  GithubUP · 生成 Inno Setup 安装包与 7-Zip 绿色包（框架依赖版：不含自包含 .NET 运行时）
  作者：ManYi（LuLu）　womanyi2023@outlook.com　许可证：GPL-3.0-or-later
  前置：先运行 scripts\build.ps1（需要 pack\publish-fdd\）
#>
param(
    [switch]$SkipPortable,
    [switch]$SkipInstaller
)

$ErrorActionPreference = 'Stop'
$repo = Split-Path -Parent $PSScriptRoot
Set-Location $repo
[Console]::OutputEncoding = [System.Text.Encoding]::UTF8
$sdkRoot = 'D:\我的资料\deepseekWork\运行库和sdk'
if ($env:SEVENZIP) { $sevenZip = $env:SEVENZIP } else { $sevenZip = Join-Path $sdkRoot '7zip-full\7z.exe' }
if ($env:ISCC) { $iscc = $env:ISCC } else { $iscc = Join-Path $sdkRoot 'innosetup-6.4.3\app\ISCC.exe' }
$pack = Join-Path $repo 'pack'
$publish = Join-Path $pack 'publish-fdd'
$version = '0.8.0'
if (-not (Test-Path (Join-Path $publish 'GithubUP.exe'))) { throw '找不到 pack\publish-fdd，请先运行 scripts\build.ps1。' }
if (-not (Test-Path (Join-Path $publish 'git\cmd\git.exe'))) { throw '发布目录里没有内置 PortableGit，请先运行 scripts\build.ps1。' }
if (Test-Path (Join-Path $publish 'coreclr.dll')) { throw '发布目录里出现了 coreclr.dll；本脚本只产出不含自包含 .NET 运行时的框架依赖版。' }

# 逐字写 UTF-8 带 BOM，Inno Setup 才能正确读取中文。
$utf8Bom = New-Object System.Text.UTF8Encoding($true)

# 安装向导里的协议页：用户协议 + 免责声明合并成一份带 BOM 的文本。
Write-Host '== 准备安装许可协议与框架依赖说明（带 BOM） ==' -ForegroundColor Cyan
$ua = [IO.File]::ReadAllText((Join-Path $repo 'docs\用户协议.txt'), [Text.Encoding]::UTF8)
$dis = [IO.File]::ReadAllText((Join-Path $repo 'docs\免责声明.txt'), [Text.Encoding]::UTF8)
$licenseText = "GithubUP $version · 安装许可协议`r`n开发者：ManYi（LuLu）　邮箱：womanyi2023@outlook.com　许可证：GPL-3.0-or-later`r`n`r`n继续安装前，请阅读下面的《用户协议》与《免责声明》。勾选「我接受协议」表示你同意这两份文本；安装完成后首次启动程序时还会再次确认。`r`n`r`n====================  用 户 协 议  ====================`r`n`r`n" + $ua + "`r`n`r`n====================  免 责 声 明  ====================`r`n`r`n" + $dis + "`r`n"
[IO.File]::WriteAllText((Join-Path $repo 'installer\安装许可协议.txt'), $licenseText, $utf8Bom)

$beforeText = @"
GithubUP $version · 请先阅读：运行环境说明（框架依赖版）

本安装包是「框架依赖版」：不包含 .NET 运行时，但已内置完整的 PortableGit、7-Zip 命令行与 Dsh-GitHub-UP 扩展文件。

1. 目标电脑需要先安装 Microsoft .NET 8 Desktop Runtime（x64，也称 .NET Desktop Runtime 8）或更高版本的 8.0.x 补丁。
   - 官方下载页：https://dotnet.microsoft.com/download/dotnet/8.0 （选择 .NET Desktop Runtime 8.0.x · Windows x64）
   - 如果未安装，启动 GithubUP 时会出现 .NET 的提示，安装上述运行库后再启动即可。
   - 本安装程序不联网下载运行库，也不会自动安装运行库。
2. Git 无需另装：安装包内已带 PortableGit（安装目录的 git\ 文件夹）。
   安装时会自动为当前用户配置环境：把 <安装目录>\git\cmd 加入用户 PATH，并设置用户环境变量 GITHUBUP_GIT_PATH；不会改系统级 PATH，也不会覆盖你原有的 Git。卸载时会自动移除安装器加入的部分。
3. 安装位置默认是 %LocalAppData%\Programs\GithubUP，当前用户安装，无需管理员权限；注册表只写当前用户的卸载信息。

开发者：ManYi（LuLu）　邮箱：womanyi2023@outlook.com　许可证：GPL-3.0-or-later
点击「下一步」继续。
"@
[IO.File]::WriteAllText((Join-Path $repo 'installer\框架依赖版说明.txt'), ($beforeText -replace "`r?`n", "`r`n"), $utf8Bom)

# 确保 .iss 是 UTF-8 带 BOM。
$issPath = Join-Path $repo 'installer\GithubUP.iss'
$issText = [IO.File]::ReadAllText($issPath, [Text.Encoding]::UTF8)
[IO.File]::WriteAllText($issPath, $issText, $utf8Bom)

$portableOut = Join-Path $pack ("GithubUP-$version-win-x64-fdd-portable.7z")
$setupOut = Join-Path $pack ("GithubUP-$version-win-x64-fdd-setup.exe")

if (-not $SkipPortable) {
    Write-Host '== 打包绿色版 .7z（框架依赖版；解压即用，不写注册表） ==' -ForegroundColor Cyan
    if (-not (Test-Path $sevenZip)) { throw "找不到 7-Zip：$sevenZip。可用 SEVENZIP 指定。" }
    $stageRoot = Join-Path $pack 'portable'
    $stageDir = Join-Path $stageRoot 'GithubUP'
    if (Test-Path $stageRoot) { Remove-Item $stageRoot -Recurse -Force }
    New-Item -ItemType Directory -Force -Path $stageDir | Out-Null
    robocopy $publish $stageDir /E /NFL /NDL /NJH /NJS /NP /MT:16 | Out-Null
    if ($LASTEXITCODE -ge 8) { throw '复制绿色包阶段目录失败。' }
    $global:LASTEXITCODE = 0
    if (Test-Path $portableOut) { Remove-Item $portableOut -Force }
    Push-Location $stageRoot
    try {
        & $sevenZip a -t7z -mx=5 -mmt=on -ms=on -bso0 -bsp0 $portableOut 'GithubUP'
        $code = $LASTEXITCODE
    } finally {
        Pop-Location
    }
    if ($code -gt 1) { throw "7-Zip 打包失败（退出码 $code）。" }
    if ($code -eq 1) { Write-Host '7-Zip 给出警告（退出码 1），通常是文件在打包期间被占用。' -ForegroundColor Yellow }
    $listing = (& $sevenZip l $portableOut | Out-String)
foreach ($name in 'GithubUP\GithubUP.exe', 'GithubUP\TinyPinyin.dll', 'GithubUP\GithubUP.AskPass.exe', 'GithubUP\git\cmd\git.exe', 'GithubUP\tools\7z\7z.exe', 'GithubUP\tools\7z\7z.dll', 'GithubUP\extensions\Dsh-GitHub-UP\index.js', 'GithubUP\docs\LICENSE.txt') {
        if ($listing -notmatch [regex]::Escape($name)) { throw "绿色包内容校验失败：缺少 $name" }
    }
    if ($listing -match 'GithubUP\\coreclr\.dll') { throw '绿色包意外包含了自包含运行时文件 coreclr.dll。' }
    Remove-Item $stageRoot -Recurse -Force
    $global:LASTEXITCODE = 0
    Write-Host ('绿色包：{0}（{1:N1} MB）' -f $portableOut, ((Get-Item $portableOut).Length / 1MB)) -ForegroundColor Green
}

if (-not $SkipInstaller) {
    Write-Host '== 生成 Inno Setup 安装包（框架依赖版；当前用户安装，含内置 Git 与环境配置） ==' -ForegroundColor Cyan
    if (-not (Test-Path $iscc)) { throw "找不到 Inno Setup 编译器：$iscc。可用 ISCC 指定。" }
    if (-not (Test-Path (Join-Path $repo 'installer\ChineseSimplified.isl'))) { throw '缺少 installer\ChineseSimplified.isl。' }
    if (Test-Path $setupOut) { Remove-Item $setupOut -Force }
    & $iscc '/DMyStageDir=..\pack\publish-fdd' ("/DMyOutputBase=GithubUP-$version-win-x64-fdd-setup") '/DFrameworkDependent' (Join-Path $repo 'installer\GithubUP.iss')
    if ($LASTEXITCODE -ne 0) { throw "Inno Setup 编译失败（退出码 $LASTEXITCODE）。" }
    if (-not (Test-Path $setupOut)) { throw "没有找到预期的安装包输出：$setupOut" }
    Write-Host ('安装包：{0}（{1:N1} MB）' -f $setupOut, ((Get-Item $setupOut).Length / 1MB)) -ForegroundColor Green
}

# 只交付非自包含版本：清掉以前留下的自包含产物。
foreach ($legacy in @("GithubUP-$version-win-x64-setup.exe", "GithubUP-$version-win-x64-portable.7z")) {
    $old = Join-Path $pack $legacy
    if (Test-Path $old) { Remove-Item $old -Force; Write-Host "已移除自包含旧产物：$legacy" -ForegroundColor DarkGray }
}

Write-Host ''
Write-Host '打包完成（只输出框架依赖版，不含自包含 .NET 运行时）。产物位于 pack\：' -ForegroundColor Green
Get-ChildItem $pack -File | ForEach-Object { '  {0}  {1:N1} MB' -f $_.Name, ($_.Length / 1MB) }
Write-Host '目标电脑需安装 .NET 8 Desktop Runtime（x64）；详见 docs\README.txt。'
