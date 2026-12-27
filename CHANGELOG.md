# 更新日志（GithubUP）

本项目每次发布都记录在这里。安装包内的 docs 文件夹带一份副本。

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
