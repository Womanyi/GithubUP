#requires -Version 5.1
<#
  GithubUP · 把源码推送到 GitHub 并把框架依赖版安装包/绿色包上传到 Releases
  作者：ManYi（LuLu）　womanyi2023@outlook.com　许可证：GPL-3.0-or-later

  需要你自己提供有 repo 权限的 GitHub 令牌（令牌只用于本次进程，不落盘、不打印、不写进命令行/URL）：
    $env:GITHUBUP_PUBLISH_TOKEN = 'github_pat_...'   或   github_pat_... 经典 ghp_... 均可
    powershell -NoProfile -ExecutionPolicy Bypass -File scripts\publish-github.ps1

  默认：仓库 GithubUP 私人可见；发布 v0.6.0；上传 pack\ 下的 fdd 安装包与绿色包。
  如仓库已存在：只更新源码（--ff 推送）并覆盖同名 Release 附件。
#>
param(
    [string]$Token = $env:GITHUBUP_PUBLISH_TOKEN,
    [string]$Owner = '',
    [string]$Repo = 'GithubUP',
    [switch]$Public,
    [switch]$SkipSource,
    [switch]$SkipRelease,
    [string]$Tag = 'v0.6.0',
    [string]$SetupFile = '',
    [string]$PortableFile = ''
)

$ErrorActionPreference = 'Stop'
$repoRoot = Split-Path -Parent $PSScriptRoot
Set-Location $repoRoot
[Console]::OutputEncoding = [System.Text.Encoding]::UTF8
$version = '0.6.0'
if (-not $Token) { throw '没有 GitHub 令牌：请设置环境变量 GITHUBUP_PUBLISH_TOKEN（或传 -Token），然后重新运行。' }

$apiHeaders = @{
    Authorization = "Bearer $Token"
    'User-Agent' = 'GithubUP-Publisher/0.6.0'
    Accept = 'application/vnd.github+json'
    'X-GitHub-Api-Version' = '2022-11-28'
}

function Invoke-Api {
    param([string]$Method, [string]$Path, $Body = $null)
    $params = @{ Method = $Method; Uri = ('https://api.github.com' + $Path); Headers = $apiHeaders; UseBasicParsing = $true }
    if ($null -ne $Body) {
        $params.Body = ([Text.Encoding]::UTF8.GetBytes(($Body | ConvertTo-Json -Depth 10 -Compress)))
        $params.ContentType = 'application/json; charset=utf-8'
    }
    return Invoke-RestMethod @params
}

function Test-ApiNotFound {
    param($ErrorRecord)
    try { return ([int]$ErrorRecord.Exception.Response.StatusCode -eq 404) } catch { return $false }
}

$me = Invoke-Api -Method Get -Path '/user'
if (-not $Owner) { $Owner = $me.login }
Write-Host "GitHub 账号：$($me.login)；目标：$Owner/$Repo"

# 1. 仓库：不存在则创建（默认私人，GPL 模板初始化）
$repoInfo = $null
try { $repoInfo = Invoke-Api -Method Get -Path "/repos/$Owner/$Repo" } catch { if (-not (Test-ApiNotFound $_)) { throw } }
if ($null -eq $repoInfo) {
    $createBody = @{ name = $Repo; description = 'GithubUP · GitHub 上传工具（作者 ManYi（LuLu），GPL-3.0-or-later）'; private = (-not $Public); has_issues = $true; has_projects = $false; has_wiki = $false; auto_init = $true; license_template = 'gpl-3.0' }
    $path = if ($Owner -eq $me.login) { '/user/repos' } else { "/orgs/$Owner/repos" }
    $repoInfo = Invoke-Api -Method Post -Path $path -Body $createBody
    Write-Host "已创建仓库：$($repoInfo.html_url)"
} else {
    Write-Host "仓库已存在：$($repoInfo.html_url)（$(if ($repoInfo.private) { '私人' } else { '公开' })）"
}
$branch = $repoInfo.default_branch
if (-not $branch) { $branch = 'main' }

# 2. 推送源码（用我们自己的 AskPass 把令牌交给本次 git 子进程，不写进 git 配置）
if (-not $SkipSource) {
    # PowerShell 5.1 会把原生命令写到 stderr 的正常进度（git clone/push 等）当成错误记录；
    # 这一段临时放宽，改为逐个检查 $LASTEXITCODE。REST 部分仍然保持 Stop。
    $prevEap = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'
    $gitExe = $env:GITHUBUP_GIT_PATH
    if (-not $gitExe -or -not (Test-Path $gitExe)) {
        $candidates = @(
            'D:\我的资料\deepseekWork\运行库和sdk\Git\cmd\git.exe',
            'C:\Program Files\Git\cmd\git.exe'
        )
        $gitExe = $candidates | Where-Object { Test-Path $_ } | Select-Object -First 1
    }
    if (-not $gitExe) { throw '找不到 git.exe，可用 GITHUBUP_GIT_PATH 指定。' }
    $askpass = Join-Path $repoRoot 'pack\publish-fdd\GithubUP.AskPass.exe'
    if (-not (Test-Path $askpass)) { $askpass = Join-Path $repoRoot 'src\GithubUP.AskPass\bin\Release\net8.0\win-x64\GithubUP.AskPass.exe' }
    if (-not (Test-Path $askpass)) {
        # 发布目录已被清理时，现场编译一次性的 AskPass（框架依赖，几秒完成）。
        $dotnet = $null
        if ($env:DOTNET_SDK_DIR -and (Test-Path (Join-Path $env:DOTNET_SDK_DIR 'dotnet.exe'))) { $dotnet = Join-Path $env:DOTNET_SDK_DIR 'dotnet.exe' }
        elseif (Test-Path 'D:\我的资料\deepseekWork\运行库和sdk\dotnet-sdk\dotnet.exe') { $dotnet = 'D:\我的资料\deepseekWork\运行库和sdk\dotnet-sdk\dotnet.exe' }
        else { $cmd = Get-Command dotnet -ErrorAction SilentlyContinue; if ($cmd) { $dotnet = $cmd.Source } }
        if (-not $dotnet) { throw '找不到 AskPass 程序，也找不到 .NET SDK 来编译它；请先运行 scripts\build.ps1。' }
        $sdkDir = Split-Path -Parent $dotnet
        $oldRoot = $env:DOTNET_ROOT
        $env:DOTNET_ROOT = $sdkDir
        $env:PATH = "$sdkDir;$env:PATH"
        try {
            & $dotnet build (Join-Path $repoRoot 'src\GithubUP.AskPass\GithubUP.AskPass.csproj') -c Release -r win-x64 --self-contained false --nologo -v quiet
            if ($LASTEXITCODE -ne 0) { throw '编译一次性 AskPass 失败。' }
        } finally {
            if ($oldRoot) { $env:DOTNET_ROOT = $oldRoot } else { Remove-Item Env:DOTNET_ROOT -ErrorAction SilentlyContinue }
        }
        if (-not (Test-Path $askpass)) { throw '编译后仍找不到 GithubUP.AskPass.exe。' }
    }

    $dotnetRootInjected = $false
    $sdkDefault = 'D:\我的资料\deepseekWork\运行库和sdk\dotnet-sdk'
    if (-not (Test-Path 'C:\Program Files\dotnet\shared\Microsoft.NETCore.App') -and (Test-Path (Join-Path $sdkDefault 'dotnet.exe'))) {
        # 本机没有全局 .NET 运行时但有 SDK：只让本次 git 子进程里的 AskPass 借用其共享运行时。
        $env:DOTNET_ROOT = $sdkDefault
        $dotnetRootInjected = $true
    }

    $work = Join-Path $repoRoot 'pack\github-publish'
    if (Test-Path $work) {
        # 仅清理本脚本自己的工作副本目录
        Get-ChildItem $work -Recurse -File -Force -ErrorAction SilentlyContinue | ForEach-Object { try { $_.Attributes = 'Normal' } catch {} }
        Remove-Item $work -Recurse -Force
    }
    New-Item -ItemType Directory -Force -Path (Split-Path -Parent $work) | Out-Null

    $env:GIT_ASKPASS = $askpass
    $env:GITHUBUP_GIT_USERNAME = $me.login
    $env:GITHUBUP_GIT_TOKEN = $Token
    $env:GIT_TERMINAL_PROMPT = '0'
    $env:GCM_INTERACTIVE = 'never'
    try {
        & $gitExe -c credential.helper= clone --depth 1 "https://github.com/$Owner/$Repo.git" $work
        if ($LASTEXITCODE -ne 0) { throw 'git clone 失败。' }

        # 清掉工作区中已跟踪的文件（保留 .git），用当前工程源码覆盖
        Get-ChildItem $work -Force | Where-Object { $_.Name -ne '.git' } | ForEach-Object { Remove-Item $_.FullName -Recurse -Force }

        & robocopy.exe $repoRoot $work /E /XD '.git' 'pack' '.tmp' 'bin' 'obj' '.vs' /XF '安装许可协议.txt' '框架依赖版说明.txt' '*.user' '*.suo' /NFL /NDL /NJH /NJS /NP /MT:8 | Out-Null
        if ($LASTEXITCODE -ge 8) { throw "复制源码到发布工作副本失败（robocopy 退出码 $LASTEXITCODE）。" }
        $global:LASTEXITCODE = 0

        & $gitExe -C $work add -A
        if ($LASTEXITCODE -ne 0) { throw 'git add 失败。' }
        $status = & $gitExe -C $work status --porcelain
        if ($status) {
            & $gitExe -C $work -c user.name='ManYi（LuLu）' -c user.email='womanyi2023@outlook.com' -c commit.gpgsign=false commit -m "release: GithubUP $version（框架依赖版；仅输出非自包含安装包与绿色包）"
            if ($LASTEXITCODE -ne 0) { throw 'git commit 失败。' }
        } else {
            Write-Host '源码没有变化，不需要新提交。'
        }
        & $gitExe -C $work -c credential.helper= push origin "HEAD:refs/heads/$branch"
        if ($LASTEXITCODE -ne 0) { throw 'git push 失败。' }

        & $gitExe -C $work tag $Tag 2>$null
        & $gitExe -C $work -c credential.helper= push origin "refs/tags/${Tag}:refs/tags/$Tag" 2>$null
        if ($LASTEXITCODE -ne 0) { Write-Host "提示：tag $Tag 可能已存在或推送失败；若 Release 已存在可忽略。" }
        $head = (& $gitExe -C $work rev-parse HEAD).Trim()
        Write-Host "源码已推送：https://github.com/$Owner/$Repo/commit/$head"
    } finally {
        Remove-Item Env:GIT_ASKPASS -ErrorAction SilentlyContinue
        Remove-Item Env:GITHUBUP_GIT_USERNAME -ErrorAction SilentlyContinue
        Remove-Item Env:GITHUBUP_GIT_TOKEN -ErrorAction SilentlyContinue
        Remove-Item Env:GIT_TERMINAL_PROMPT -ErrorAction SilentlyContinue
        Remove-Item Env:GCM_INTERACTIVE -ErrorAction SilentlyContinue
        if ($dotnetRootInjected) { Remove-Item Env:DOTNET_ROOT -ErrorAction SilentlyContinue }
        Remove-Item $work -Recurse -Force -ErrorAction SilentlyContinue
        $ErrorActionPreference = $prevEap
    }
}

# 3. Release 与附件
if (-not $SkipRelease) {
    if (-not $SetupFile) { $SetupFile = Join-Path $repoRoot "pack\GithubUP-$version-win-x64-fdd-setup.exe" }
    if (-not $PortableFile) { $PortableFile = Join-Path $repoRoot "pack\GithubUP-$version-win-x64-fdd-portable.7z" }
    foreach ($f in @($SetupFile, $PortableFile)) { if (-not (Test-Path -LiteralPath $f)) { throw "找不到发布附件：$f。请先运行 scripts\package.ps1。" } }

    $release = $null
    try { $release = Invoke-Api -Method Get -Path "/repos/$Owner/$Repo/releases/tags/$Tag" } catch { if (-not (Test-ApiNotFound $_)) { throw } }
    if ($null -eq $release) {
        $notes = @"
GithubUP $version · 发布说明

发布形态：框架依赖版（不含自包含 .NET 运行时）。目标电脑需要先安装 .NET 8 Desktop Runtime（x64）：https://dotnet.microsoft.com/download/dotnet/8.0
Git 已随包内置 PortableGit，安装时会为当前用户配置 PATH（只追加 git\cmd）与 GITHUBUP_GIT_PATH，卸载时移除。

本次更新（0.6.0）：
1. 中文上传文件名自动转英文全拼：快速上传、仓库页上传、Release 发布附件生成远端名称时，逐段把中文汉字替换为小写无声调全拼（发布说明.txt → fabushuoming.txt、发布包/文档/说明.md → fabubao/wendang/shuoming.md、数据.bin → shuju.bin）；ASCII 大小写、空格、符号与扩展名保持原样。只改远端名称，本地源文件/文件夹与仓库同步路径完全不变；预览提示原名→全拼名；转换后同音重名、与英文名同名、文件与目录撞名会在计划阶段列为冲突并拒绝。Release 文件夹仍不压缩逐个原文件作附件，超过 2GB 的单个文件按全拼附件名分卷，解压还原本地原始中文文件名。底层为 MIT 许可的 TinyPinyin.Net 1.0.2（随包附带 TinyPinyin.dll 与许可证）。
2. 修复 Release 附件「Validation Failed: ReleaseAsset already_exists」：识别为 release_asset_exists 后自动重新读取 Release 附件列表并恢复——改名策略自动加 -2 等后缀重试且不覆盖旧附件；覆盖策略重新删除实际存在的同名附件后以原名重试；分卷组中途（如 .002）冲突先回滚本轮已上传的前几卷再整组改名重新上传，保持卷号连续、不残留半组。若多次仍失败会明确报错。
3. 新增账号仓库列表与类型快速选择：上传、仓库、Releases 页面新增「快速选择仓库」，选择账号后点击「获取仓库列表」即读取当前账号可访问的仓库（含私人、内部、组织、协作者、派生、归档等），类型下拉支持全部/公开/私人/内部/我创建的/组织仓库/派生/已归档筛选，选中即填入所有者、仓库名（快速上传同时填入默认分支）；获取失败显示原因，仍可手动填写。
4. 继续保留：文件夹一律不压缩/不打包保留原格式；只有单个文件超过限制才自动分卷（仅存储 7z，每卷 2000MiB）；Git LFS（100MiB 精确边界、100MiB–2GB 自动 LFS）；仓库页下载文件与真实文件夹（不压缩、LFS 自动还原）。
5. 测试扩充为 50 项并全部通过；仍为框架依赖版（需 .NET 8 Desktop Runtime x64），内置 PortableGit（含 git-lfs）、7-Zip 命令行与 TinyPinyin.dll。

附件：
- GithubUP-$version-win-x64-fdd-setup.exe：Inno Setup 安装包（当前用户安装，自带 PortableGit，含协议、免责声明、扩展文件与文档）
- GithubUP-$version-win-x64-fdd-portable.7z：绿色包（解压即用，不写注册表，不自动启用扩展）

三种模式：快速上传 / 仓库同步 / 发布 Release 附件；支持经典与 fine-grained 两种 GitHub 令牌；可选扩展 Dsh-GitHub-UP（工具 github_up，只在「连接」页手动启用，插件不保存令牌）。
开发者：ManYi（LuLu）　邮箱：womanyi2023@outlook.com　许可证：GPL-3.0-or-later
"@
        $release = Invoke-Api -Method Post -Path "/repos/$Owner/$Repo/releases" -Body @{ tag_name = $Tag; target_commitish = $branch; name = "GithubUP $version"; body = $notes; draft = $false; prerelease = $false }
        Write-Host "已创建 Release：$($release.html_url)"
    } else {
        Write-Host "Release 已存在：$($release.html_url)"
    }

    $existing = Invoke-Api -Method Get -Path "/repos/$Owner/$Repo/releases/$($release.id)/assets?per_page=100"
    $uploadHeaders = @{
        Authorization = "Bearer $Token"
        'User-Agent' = 'GithubUP-Publisher/0.6.0'
        Accept = 'application/vnd.github+json'
        'X-GitHub-Api-Version' = '2022-11-28'
    }
    foreach ($file in @($SetupFile, $PortableFile)) {
        $name = Split-Path -Leaf $file
        $old = @($existing) | Where-Object { $_.name -eq $name } | Select-Object -First 1
        if ($old) {
            Invoke-RestMethod -Method Delete -Uri "https://api.github.com/repos/$Owner/$Repo/releases/assets/$($old.id)" -Headers $apiHeaders -UseBasicParsing | Out-Null
            Write-Host "已移除旧的同名附件：$name"
        }
        $uri = "https://uploads.github.com/repos/$Owner/$Repo/releases/$($release.id)/assets?name=$([Uri]::EscapeDataString($name))"
        $info = Invoke-WebRequest -Method Post -Uri $uri -Headers $uploadHeaders -ContentType 'application/octet-stream' -InFile $file -UseBasicParsing -TimeoutSec 1800
        $asset = $info.Content | ConvertFrom-Json
        Write-Host "已上传附件：$($asset.name)（$([math]::Round($asset.size / 1MB, 1)) MB）"
    }
    Write-Host "Release 页面：$($release.html_url)"
    Write-Host "源码仓库（默认私人）：https://github.com/$Owner/$Repo"
}
