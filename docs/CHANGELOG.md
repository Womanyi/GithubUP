# 更新日志（GithubUP）

本项目每次发布都记录在这里。安装包内的 docs 文件夹带一份副本。

## 0.3.0 — 2026-12-27

### 新增
- **仓库页上传文件与文件夹**：在当前目录点击「上传文件」/「上传文件夹」，把本地文件、文件夹（保留自身名字与嵌套结构、空目录生成 .gitkeep）一次提交到当前分支的当前目录；一次上传只生成一个提交；沿用忽略规则与 100MB 限制；疑似密钥文件与覆盖同名远程文件都会先确认；分支被他人更新时拒绝覆盖并提示刷新；上传后自动刷新目录。
- **DSH 插件 0.3.0**：`github_up` 新增 `action=repo.upload`（`paths`、可选 `path` 目标目录、`branch`、`message`）；回环 `/v1/ops` 同步支持。
- 自动化测试 29 项全部通过；新增仓库上传、Git Data API HTTP 与 `/v1/ops` 上传测试；测试不触碰已安装的 GithubUP 应用与 DSH 插件。

### 说明
- 仍只输出框架依赖版（不含自包含 .NET 运行时）；目标电脑需 .NET 8 Desktop Runtime（x64），Git 已内置。
- 空仓库请先用「上传」页快速上传推送第一次提交，再到仓库页上传。

## 0.2.0 — 2026-12-27

### 新增
- **仓库页**：访问指定仓库并浏览分支、目录与文件；图形化新建、编辑、删除 UTF-8 文本文件，每次保存/删除生成一次提交，可填写提交说明；SHA 冲突保护、未保存提醒、二进制与超过 1MB 文件只读；可修改仓库描述/主页/可见性/归档，并可输入完整仓库名确认后永久删除仓库。
- **Releases 页**：列出 Releases 与附件；创建、修改（tag/标题/正文/草稿/预发布）、确认删除 Release（保留 git tag）与删除附件；「上传附件到此 Release →」带入发布附件模式上传文件与文件夹 zip。
- **DSH 插件 0.2.0**：`github_up` 新增 action `repo.get/repo.update/repo.delete/file.read/file.write/file.delete/branch.create/branch.delete/release.list/release.create/release.update/release.delete/release.delete_asset`；删除类需要 `confirm=true`；upload/quick/sync/release 保持兼容。
- 回环新增 `POST /v1/ops`（需要配对口令）。
- 自动化测试 28 项全部通过；测试仅使用临时目录、Fake API 与模拟 HTTP，不触碰已安装的 GithubUP 应用与 DSH 插件。

### 说明
- 只输出框架依赖版（不含自包含 .NET 运行时）；目标电脑需 .NET 8 Desktop Runtime（x64）。
- 修改/删除仓库与 Releases 需要相应令牌权限；权限不足时原样提示 GitHub 原因。

## 0.1.0 — 2026-12-27

首个版本。

### 新增
- C# WPF / .NET 8 界面：上传、进度与日志、账号、设置、连接、关于与协议六个页面，支持中文路径与拖拽多选。
- **快速上传**：文件、文件夹或二者混合；在数据目录准备临时副本，保留目录结构，空目录生成 `.gitkeep`，不污染原文件夹；仓库不存在时自动创建，新建仓库默认公开，可显式选择私人。
- **仓库同步**：在已有本地 Git 仓库中提交并推送；远程分支分歧时停止，绝不强推；未设置 origin 时按界面目标补上并提示。
- **发布附件（Release）**：文件直接上传，文件夹先打成单个 `.zip`；自动查找或创建 Release；同名附件默认询问覆盖或自动改名，不悄悄覆盖。
- 发布形态为**框架依赖版**：只输出非自包含的安装包与绿色包，不包含 .NET 运行时；目标电脑需要预先安装 .NET 8 Desktop Runtime（x64）。按伙伴后续要求不提供自包含安装包。
- 内置 PortableGit（完整可用副本，随安装包与绿色包一并分发），无需用户预装 Git。
- 安装时为当前用户配置 Git 环境：内置 `git\cmd` 追加到用户 PATH、设置 `GITHUBUP_GIT_PATH` 并广播环境变更；卸载时只移除安装器加入的部分，不改系统级 PATH。
- 多账号管理：同时支持经典 Personal Access Token（`ghp_…`）与 fine-grained personal access token（`github_pat_…`）；Token 以 Windows DPAPI 加密保存在 `%AppData%\GithubUP\accounts.bin`，界面只显示后四位，日志脱敏；测试连接只请求 `GET /user`。
- 脱敏日志：令牌、Authorization 头、URL 内嵌凭据、配对口令在写入日志与错误详情前替换为 `***`。
- 进度与取消：阶段、百分比、当前文件、已传字节、速度、剩余时间估计；取消令牌贯穿 HTTP 与 git 子进程，失败保留日志与信息。
- 可编辑的忽略规则与疑似密钥文件名警告；100MB 普通 Git 提交限制检测；保护本程序数据目录不被误上传。
- 首次启动的用户协议与免责声明确认；关于页可再次阅读协议、免责声明、GPL-3.0、第三方声明与更新日志，可复制脱敏诊断信息。
- 本机回环服务（默认 `127.0.0.1:47631`，占用时顺延）：`/health`、`/v1/accounts`、`/v1/plan`、`/v1/tasks`、任务进度/取消/日志接口，除 `/health` 外均需配对时生成的口令。
- 配套 DeepSeek Harness 扩展 **Dsh-GitHub-UP**（`@local/dsh-github-up`）：注册工具 `github_up`，调用即上传；不保存、不读取 GitHub Token；程序未开时按配置路径拉起；只在 GithubUP「连接」页手动启用，安装向导不登记扩展。
- Inno Setup 安装包 `GithubUP-0.1.0-win-x64-fdd-setup.exe`（当前用户安装、开始菜单与卸载项、安装时无需联网）与绿色包 `GithubUP-0.1.0-win-x64-fdd-portable.7z`。
- 无窗口命令行模式 `--enable-extension` / `--disable-extension` / `--uninstall-cleanup`，供自动化与卸载器调用同一套扩展登记逻辑。
- GitHub 仓库 `GithubUP`（默认私人）与 Release 附件发布。

### 已修复（开发过程中）
- 修正 GitHub API 客户端把允许的 404 当成异常的问题（仓库不存在时现在正确进入创建流程）。
- 修正本机回环响应缩进与测试裸仓库默认分支等细节。

### 尚未包含（后续版本）
- GitHub OAuth App / 设备码登录。
- 图形化的拉取合并与冲突解决（分歧时只提示，请用 git 命令行处理）。
- 多任务队列、开机常驻、自动监视文件夹上传。
- 设置里切换英文界面（当前版本界面为简体中文）。
