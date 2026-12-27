#requires -Version 5.1
<#
  GithubUP · 构建、测试与发布（框架依赖版：不含自包含 .NET 运行时）
  作者：ManYi（LuLu）　womanyi2023@outlook.com　许可证：GPL-3.0-or-later
  产出：pack\publish-fdd\（程序、docs、扩展文件夹、完整 PortableGit、7-Zip 命令行；不含 .NET 运行时）
  目标电脑需要预先安装 .NET 8 Desktop Runtime（x64）。
#>
param([switch]$SkipTests)

$ErrorActionPreference = 'Stop'
$repo = Split-Path -Parent $PSScriptRoot
Set-Location $repo
[Console]::OutputEncoding = [System.Text.Encoding]::UTF8

$sdkRoot = 'D:\我的资料\deepseekWork\运行库和sdk'
if ($env:DOTNET_SDK_DIR) { $sdk = $env:DOTNET_SDK_DIR } else { $sdk = Join-Path $sdkRoot 'dotnet-sdk' }
if ($env:GITHUBUP_GIT_SRC) { $gitSrc = $env:GITHUBUP_GIT_SRC } else { $gitSrc = Join-Path $sdkRoot 'Git' }
$sevenZipSrc = Join-Path $sdkRoot '7zip-full'
$dotnet = Join-Path $sdk 'dotnet.exe'
if (-not (Test-Path $dotnet)) { throw "找不到 .NET SDK：$dotnet。可用 DOTNET_SDK_DIR 指定。" }
if (-not (Test-Path (Join-Path $gitSrc 'cmd\git.exe'))) { throw "找不到 PortableGit：$gitSrc\cmd\git.exe。可用 GITHUBUP_GIT_SRC 指定。" }
if (-not (Test-Path (Join-Path $sevenZipSrc '7z.exe')) -or -not (Test-Path (Join-Path $sevenZipSrc '7z.dll'))) { throw "找不到 7-Zip：$sevenZipSrc\7z.exe 或 7z.dll。" }

$env:DOTNET_ROOT = $sdk
$env:PATH = "$sdk;$env:PATH"
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:DOTNET_NOLOGO = '1'
$env:DOTNET_SKIP_FIRST_TIME_EXPERIENCE = '1'

Write-Host '== 1/5 自动化测试 ==' -ForegroundColor Cyan
if (-not $SkipTests) {
    & $dotnet run --project 'src\GithubUP.Tests\GithubUP.Tests.csproj' -c Release --nologo
    if ($LASTEXITCODE -ne 0) { throw '自动化测试未全部通过，停止构建与打包。' }
} else {
    Write-Host '（已按 -SkipTests 跳过测试）'
}

Write-Host '== 2/5 发布 WPF 主程序（win-x64，框架依赖，不含 .NET 运行时） ==' -ForegroundColor Cyan
$pack = Join-Path $repo 'pack'
$publish = Join-Path $pack 'publish-fdd'
# 只交付非自包含版本：同时清掉以前可能留下的自包含发布目录。
foreach ($legacy in @('publish', 'publish-fdd')) {
    $dir = Join-Path $pack $legacy
    if (Test-Path $dir) { Remove-Item $dir -Recurse -Force }
}
New-Item -ItemType Directory -Force -Path $publish | Out-Null
& $dotnet publish 'src\GithubUP.App\GithubUP.App.csproj' -c Release -r win-x64 --self-contained false -o $publish --nologo -v minimal
if ($LASTEXITCODE -ne 0) { throw '主程序发布失败。' }

Write-Host '== 3/5 发布一次性 GIT_ASKPASS 辅助程序（框架依赖） ==' -ForegroundColor Cyan
& $dotnet publish 'src\GithubUP.AskPass\GithubUP.AskPass.csproj' -c Release -r win-x64 --self-contained false -o $publish --nologo -v minimal
if ($LASTEXITCODE -ne 0) { throw 'AskPass 发布失败。' }
# 发布目录不需要调试符号，去掉以精简安装包。
Get-ChildItem $publish -Filter '*.pdb' -File -ErrorAction SilentlyContinue | Remove-Item -Force

Write-Host '== 4/5 放入文档、扩展文件夹、完整 PortableGit 与 7-Zip ==' -ForegroundColor Cyan
$docsOut = Join-Path $publish 'docs'
New-Item -ItemType Directory -Force -Path $docsOut | Out-Null
foreach ($name in @('用户协议.txt', '免责声明.txt', '第三方声明.txt', 'LICENSE.txt', 'README.txt')) {
    Copy-Item (Join-Path $repo "docs\$name") (Join-Path $docsOut $name) -Force
}
Copy-Item (Join-Path $repo 'docs\CHANGELOG.md') (Join-Path $docsOut 'CHANGELOG.md') -Force
Copy-Item (Join-Path $repo 'docs\README.txt') (Join-Path $publish 'README.txt') -Force
if (Test-Path (Join-Path $docsOut 'third-party')) { Remove-Item (Join-Path $docsOut 'third-party') -Recurse -Force }
Copy-Item (Join-Path $repo 'docs\third-party') (Join-Path $docsOut 'third-party') -Recurse -Force

$extOut = Join-Path $publish 'extensions\Dsh-GitHub-UP'
New-Item -ItemType Directory -Force -Path (Split-Path -Parent $extOut) | Out-Null
robocopy (Join-Path $repo 'plugin\Dsh-GitHub-UP') $extOut /MIR /NFL /NDL /NJH /NJS /NP /MT:8 | Out-Null
if ($LASTEXITCODE -ge 8) { throw '复制扩展文件夹失败。' }
$global:LASTEXITCODE = 0

$gitOut = Join-Path $publish 'git'
robocopy $gitSrc $gitOut /MIR /XD tmp /XF unins000.dat unins000.exe unins000.msg /NFL /NDL /NJH /NJS /NP /MT:16 | Out-Null
if ($LASTEXITCODE -ge 8) { throw '复制 PortableGit 失败（robocopy 退出码 ' + $LASTEXITCODE + '）。' }
$global:LASTEXITCODE = 0

$sevenZipOut = Join-Path $publish 'tools\7z'
New-Item -ItemType Directory -Force -Path $sevenZipOut | Out-Null
foreach ($name in @('7z.exe', '7z.dll', 'License.txt')) {
    Copy-Item (Join-Path $sevenZipSrc $name) (Join-Path $sevenZipOut $name) -Force
}

Write-Host '== 5/5 校验发布目录（确认不含自包含运行时） ==' -ForegroundColor Cyan
$required = @(
    'GithubUP.exe', 'GithubUP.dll', 'GithubUP.Core.dll', 'TinyPinyin.dll', 'GithubUP.AskPass.exe',
    'GithubUP.runtimeconfig.json', 'GithubUP.AskPass.runtimeconfig.json',
    'git\cmd\git.exe', 'git\ucrt64\libexec\git-core\git.exe',
    'tools\7z\7z.exe', 'tools\7z\7z.dll', 'tools\7z\License.txt',
    'extensions\Dsh-GitHub-UP\package.json', 'extensions\Dsh-GitHub-UP\index.js', 'extensions\Dsh-GitHub-UP\icon.svg',
    'docs\用户协议.txt', 'docs\免责声明.txt', 'docs\LICENSE.txt', 'docs\第三方声明.txt', 'docs\CHANGELOG.md', 'docs\README.txt', 'README.txt'
)
$missing = @()
foreach ($rel in $required) {
    if (-not (Test-Path (Join-Path $publish $rel))) { $missing += $rel }
}
if ($missing.Count -gt 0) { throw ('发布目录缺少必要文件：' + ($missing -join '、')) }

foreach ($rt in @('GithubUP.runtimeconfig.json', 'GithubUP.AskPass.runtimeconfig.json')) {
    $cfg = Get-Content (Join-Path $publish $rt) -Raw -Encoding UTF8
    if ($cfg -match 'includedFrameworks') { throw "$rt 仍然包含 includedFrameworks，不是框架依赖发布。" }
    if ($cfg -notmatch 'Microsoft\.WindowsDesktop\.App|Microsoft\.NETCore\.App') { throw "$rt 没有声明所需的共享框架。" }
}
foreach ($runtimeFile in @('coreclr.dll', 'hostfxr.dll', 'PresentationFramework.dll', 'System.Private.CoreLib.dll')) {
    if (Test-Path (Join-Path $publish $runtimeFile)) { throw "发布目录出现了运行时文件 $runtimeFile；框架依赖版不应包含自包含运行时。" }
}
$total = (Get-ChildItem $publish -Recurse -File | Measure-Object Length -Sum).Sum
Write-Host ('发布目录就绪（框架依赖版）：{0}（{1:N1} MB，{2} 个文件）' -f $publish, ($total / 1MB), (Get-ChildItem $publish -Recurse -File).Count) -ForegroundColor Green
Write-Host '提醒：目标电脑需要 .NET 8 Desktop Runtime（x64）；安装包与绿色包不包含 .NET 运行时。'
