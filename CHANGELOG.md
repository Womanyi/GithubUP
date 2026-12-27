# 更新日志（GithubUP）

本项目每次发布都记录在这里。安装包内的 docs 文件夹带一份副本。

## 0.3.0 — 2026-12-27

### 新增
- **仓库页直接上传文件与文件夹**：浏览到任意目录后点击「上传文件」或「上传文件夹」（均可多选、可混合多次添加），把本地文件/文件夹提交到**当前仓库的当前分支的当前目录**。
  - 通过 Git Data API（blob → tree(base_tree) → commit → 非强推更新引用）上传，**一次上传只生成一个提交**，可填写/使用默认提交说明，提交作者沿用应用内设置。
  - 文件夹保留自己的目录名与内部结构；散落的文件放在当前目录下；空文件夹生成 `.gitkeep`；沿用内置与自定义忽略规则，以及单文件 100MB 的普通 Git 限制。
  - 上传前展示/确认：疑似密钥或证书文件需再次确认（默认不上传）；目标位置已有同名远程文件时会列出并确认覆盖，不会悄悄覆盖；分支在打开仓库后被他人更新时拒绝覆盖任何内容并提示刷新。
  - 上传过程中显示当前文件与百分比；成功后自动刷新目录列表，并重新载入当前打开的文本文件。
- **DSH 插件 0.3.0 / 回环**：`github_up` 新增 `action=repo.upload`（`paths` 为本地文件/文件夹，`path` 可选目标目录、`branch` 可选分支、`message` 可选提交说明）；本机回环 `/v1/ops` 同步支持。插件仍不保存令牌，所有操作由本机 GithubUP 执行。
- 自动化测试扩充为 **29 项**并全部通过：新增仓库上传计划与执行（中文文件、嵌套文件夹、空目录 .gitkeep、忽略 node_modules、同名覆盖、疑似密钥拒绝、分支移动冲突）、Git Data API 的 HTTP 请求体与引用更新、回环 `/v1/ops` 的 `repo.upload` 测试；插件新 action 经本地 mock 回环验证。
- 发布包与绿色包更新为 0.3.0（仍只输出框架依赖版，不含自包含 .NET 运行时；内置 PortableGit）。

### 说明
- 测试全程只使用临时数据目录、内存 Fake API、模拟 HTTP 与本地 mock 回环，**没有启动、启用、停用或修改已安装的 GithubUP 应用与已登记的 DSH 插件**。
- 空仓库（还没有任何提交）暂不能在仓库页上传，请先在「上传」页用快速上传推送第一次提交。

## 0.2.0 — 2026-12-27

### 新增
- **仓库页（访问指定仓库 + 图形化编辑）**：选择账号并填写所有者、仓库名与分支（分支可下拉选择并即时切换），浏览仓库可见性/描述/默认分支与目录树；点击文件夹进入、点击文件查看；可新建 UTF-8 文本文件、编辑已有文本、删除文件，每次保存/删除都通过 GitHub Contents API 生成一次提交并可填写提交说明；未保存修改有确认提醒，更新使用 SHA 防止覆盖他人改动；二进制文件与超过 1MB 的文件只读提示；防止误写 `.git` 内部路径。
- **仓库设置与删除**：在仓库页点击「仓库设置与删除…」可修改描述、主页、公开/私人可见性、归档状态；永久删除仓库需输入完整仓库名并再次确认。权限不足（需要 Administration 写权限或对应经典令牌范围）时原样提示原因。
- **Releases 页**：列出仓库 Releases 与附件；新建、修改 tag/标题/正文/草稿/预发布；删除 Release（保留 git tag）与删除单个附件均需确认；「上传附件到此 Release →」把仓库与 tag 带入发布附件模式复用现有上传流程（文件夹自动打 zip、同名附件保护等）。
- **DSH 插件 Dsh-GitHub-UP 0.2.0**：工具 `github_up` 保留原 upload/quick/sync/release 用法并新增 `action`：`repo.get`、`repo.update`、`repo.delete`、`file.read`、`file.write`、`file.delete`、`branch.create`、`branch.delete`、`release.list`、`release.create`、`release.update`、`release.delete`、`release.delete_asset`。删除仓库、Release、附件必须显式 `confirm=true`；所有操作仍由本机 GithubUP 执行，插件不保存令牌。
- 本机回环新增 `POST /v1/ops`（与任务接口一样需要配对口令），支撑插件的仓库、文件、分支与 Release 管理操作。
- 发布包与绿色包更新为 0.2.0（框架依赖版；内置 PortableGit；安装时配置当前用户 PATH 与 `GITHUBUP_GIT_PATH`）。

### 说明
- 本轮只输出框架依赖版，不输出自包含 .NET 运行时安装包。
- 自动化测试扩充为 28 项，新增仓库访问/编辑、仓库设置删除、分支、Release 管理、管理 API HTTP 与回环 `/v1/ops` 测试；所有测试只使用临时数据目录、内存 Fake 与模拟 HTTP，**不触碰已安装的 GithubUP 应用与已登记的 DSH 插件**。
- 图形化编辑仅限 UTF-8 文本文件（约 1MB 以内）；仓库设置、删除仓库、管理 Releases 等需要令牌具备相应权限（例如 Administration 写权限 / `delete_repo`），权限不足时会如实拒绝。

## 0.1.0 — 2026-12-27

首个版本。

### 新增
- 发布形态为**框架依赖版**：只输出非自包含的安装包与绿色包，不包含 .NET 运行时；目标电脑需要预先安装 .NET 8 Desktop Runtime（x64）。按伙伴后续要求不提供自包含安装包。
- C# WPF / .NET 8 界面：上传、进度与日志、账号、设置、连接、关于与协议六个页面，支持中文路径与拖拽多选。
- **快速上传**：文件、文件夹或二者混合；数据目录临时副本、保留目录结构、空目录 `.gitkeep`、不污染原文件夹；仓库不存在自动创建，默认公开、可显式私人。
- **仓库同步**：已有本地 Git 仓库提交并推送；分歧停止、绝不强推；缺少 origin 时按目标补上。
- **发布附件（Release）**：文件直接上传，文件夹先打成一个 `.zip`；自动查找/创建 Release；同名附件询问覆盖或自动改名。
- 内置 PortableGit（随安装包与绿色包一并分发），无需预装 Git。
- 安装时为当前用户配置 Git 环境：内置 `git\cmd` 追加到用户 PATH、设置 `GITHUBUP_GIT_PATH` 并广播环境变更；卸载时只移除安装器加入的部分，不改系统级 PATH。
- 多账号：同时支持经典 Personal Access Token（`ghp_…`）与 fine-grained personal access token（`github_pat_…`）；Token 以 DPAPI 加密保存在 `%AppData%\GithubUP\accounts.bin`，界面只显示后四位、日志脱敏；测试连接只请求 `GET /user`。
- 脱敏日志、进度与取消、可编辑忽略规则、疑似密钥警告、100MB 普通 Git 提交限制检测、保护本程序数据目录。
- 首次启动用户协议与免责声明确认；关于页可重读协议、GPL-3.0、第三方声明、更新日志，复制脱敏诊断。
- 本机回环服务（默认 `127.0.0.1:47631`，占用顺延）与配套 DSH 扩展 **Dsh-GitHub-UP**（`@local/dsh-github-up`，工具 `github_up`，插件行 `dsh-github-up`）。
- Inno Setup 安装包 `GithubUP-0.1.0-win-x64-fdd-setup.exe` 与 7-Zip 绿色包 `GithubUP-0.1.0-win-x64-fdd-portable.7z`。
- 无窗口命令行模式 `--enable-extension` / `--disable-extension` / `--uninstall-cleanup`，供自动化与卸载器调用同一套扩展登记逻辑。

### 尚未包含（后续版本）
- OAuth 设备码登录；图形化拉取合并与冲突解决；多任务队列；开机常驻。
- 设置里切换英文界面（当前版本界面为简体中文）。
