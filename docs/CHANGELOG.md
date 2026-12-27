# 更新日志（GithubUP）

本项目每次发布都记录在这里。安装包内的 docs 文件夹带一份副本。

## 0.8.0 — 2026-12-27

### 单插件版本（同日补充）
- 新增 scripts\package-standalone-plugin.ps1，生成 pack\Dsh-GitHub-UP-0.8.0-standalone-plugin.zip（约 181.7 MB）：插件根目录自带 pp\，内含完整 GithubUP 框架依赖版程序、**PortableGit（git 2.56.1 + git-lfs 3.8.1）**、7-Zip 命令行、TinyPinyin 与文档；无需另外安装 GithubUP 或 Git，只需目标电脑有 .NET 8 Desktop Runtime（x64）。
- 插件 index.js 支持单插件 fallback：没有 %AppData%\GithubUP\extension.json 时自动使用同目录 pp\GithubUP.exe 启动，并通过环境变量把随包 pp\git\cmd\git.exe 设为 GithubUP 使用的 Git；从本机数据目录 link.secret 读取配对口令，从 server.json 读取端口（首次默认 47631）。已用本地 mock 回环验证无需 extension.json 即可执行任务。普通安装版仍优先使用已有配对配置。

### 新增：标签与 GitHub 扩展管理
- **标签（Labels）功能**：
  - 仓库标签管理：列出、新建（名称/颜色/说明）、更新（重命名/颜色/说明）、删除仓库标签。
  - Issue / PR 标签：查看当前标签、给选中 Issue 或 PR 添加一个或多个已有标签（逗号分隔）、移除指定标签；标签变更后自动刷新列表并显示当前标签。
  - 工作台「Issues」页新增添加标签/移除标签控件；新增「标签管理」页（加载/新建/更新/重命名/删除仓库标签）。GitHub 上 PR 与 Issue 共用标签接口，因此对 Issue 的标签操作同样适用于 Pull Request。
  - 插件与回环新增 label.list/create/update/delete、issue.labels/add_labels/remove_label（labels 字符串数组、label 单个标签名；删除仓库标签需 confirm=true）。
- **更多 GitHub 能力（核心 API + 回环 /v1/ops + 插件 0.8.0）**：Milestones 列出/创建/更新/删除（milestone.*）、仓库 Webhooks 列出/创建/更新/删除（hook.*，仅 https、默认 json/push）、协作者列出/添加/移除（collaborator.*，权限 pull/triage/push/maintain/admin）、仓库 Topics 获取/设置（topic.get/set）、GitHub Pages 查询/请求重建/启用/停用（page.get/build/enable/disable）、组织与 Teams 列表/成员/仓库/创建/删除（org.list、team.list/members/repos/create/delete）。删除类操作需显式 confirm=true，插件说明已同步。
- 保留 0.7.0 工作台（分支/Tag/提交/Issue/PR/Actions/Star/Fork）与 0.6.0 能力（中文上传文件名全拼、Release already_exists 自动恢复、仓库列表快速选择、文件夹不压缩仅单文件超限分卷、LFS、下载）。
- 自动化测试 **52 项**全部通过（工作台与回环测试包含标签 CRUD 及 Issue 标签添加/移除）；发布包更新为 0.8.0，仍为框架依赖版。
## 0.7.0 — 2026-12-27

### 新增
- **GitHub 工作台页面**：账号/仓库快速选择；分支与 Tag 的列出、创建、删除；提交历史（可按分支/路径）、提交详情与文件 Patch、base…head 比较；Issues 列表/新建/修改/关闭/重新打开/评论；Pull Requests 列表/新建/关闭/重新打开/合并（merge/squash/rebase）/文件变更；Actions 运行列表/重新运行/取消。覆盖 GitHub 上从仓库、分支、Tag、提交、Issue、PR 到 Actions 的主要日常工作流。
- **GitHub 核心 API 扩展**：Star/Unstar/状态、Fork、Tag、提交历史/详情/比较、Issue、PR、Actions 运行管理与仓库列表分页接口。
- **DSH 插件 `github_up` 0.7.0 全功能同步**：新增 `repo.list`（支持类型筛选 public/private/internal/mine/org/fork/archived 与关键字过滤，无需 owner/repo）、`repo.star/unstar/starred/fork`、`repo.download`（直接下载为真实文件夹，不压缩）、`file.download`、`branch.list`、`tag.list/create/delete`、`commit.list/get/compare`、`issue.list/create/update/comment/comments`、`pull.list/create/update/merge/files`、`action.list/rerun/cancel`；回环 `/v1/ops` 同步支持全部操作；删除 Tag 等删除类需 `confirm=true`；下载操作超时放宽到 2 小时。
- 自动化测试 **52 项**全部通过：新增工作台 HTTP 请求/解析与回环全功能测试；测试只用临时目录、Fake API、模拟 HTTP 与本地回环，不触碰已安装应用、插件或真实账号。发布包 0.7.0 仍为框架依赖版。

## 0.6.0 — 2026-12-27

### 新增与修复
- **中文上传文件名转英文全拼**：快速上传、仓库页上传、Release 附件生成远端文件名时，把汉字替换为小写无声调的全拼（`发布说明.txt`→`fabushuoming.txt`、`发布包/文档/说明.md`→`fabubao/wendang/shuoming.md`、`数据.bin`→`shuju.bin`），ASCII 大小写、空格、符号与扩展名保持原样。只改远端名称，本地源文件/文件夹与仓库同步路径不变；预览会提示原文件名→全拼名；转换后若同音重名、与英文名同名或文件/目录路径撞名会列为冲突并拒绝，不悄悄覆盖。Release 文件夹仍不压缩逐个文件作附件，超过 2GB 的单个文件以全拼附件名分卷，解压还原本地原始中文文件名。使用 MIT 许可的 TinyPinyin.Net 1.0.2（随包附带 TinyPinyin.dll 与许可证）。
- **修复 Release 附件 `Validation Failed: ReleaseAsset already_exists`**：识别为 `release_asset_exists` 后自动重新读取 Release 附件列表并按策略恢复：改名策略自动加 `-2` 等后缀重试且不覆盖旧附件；覆盖策略重新删除实际存在的同名附件后原名重试；分卷组中途冲突先回滚本轮已上传的前几卷再整组改名重新上传，保证卷号连续、不残留半组。
- **账号仓库列表与类型快速选择**：新增 `/user/repos` 分页获取当前账号可访问仓库（含私人、内部、组织、派生、归档等）；上传、仓库、Releases 页面新增「快速选择仓库」：点击「获取仓库列表」，可按全部/公开/私人/内部/我创建的/组织仓库/派生/已归档筛选，选中即填入所有者、仓库名与默认分支。获取失败会提示原因，仍可手动填写。

### 测试
- 自动化测试 **50 项**全部通过：新增全拼转换与冲突、`already_exists` 三种自动恢复（含覆盖与分卷组回滚整组改名）、账号仓库列表与查询参数解析；原有中文路径测试全部改为校验远端全拼路径、本地中文源不变、解压还原原始中文名。测试只用临时目录/内存 Fake/模拟 HTTP/本地裸仓库/独立 Git 与 7-Zip，**不触碰已安装的 GithubUP 应用、DSH 插件或真实账户数据**。
- 发布包更新为 0.6.0，仍为框架依赖版（需 .NET 8 Desktop Runtime x64，内置 PortableGit、7-Zip 命令行 `tools\7z` 与 `TinyPinyin.dll`）。

## 0.5.0 — 2026-12-27

### 行为规则调整（以本版为准）
- **文件夹不压缩、保留原格式**：Release 发布附件移除「合并为单个 zip」选项与设置，文件夹始终展开为逐个原文件作为独立附件（`文件夹__子目录__文件名`，保留原格式与原字节；散文件按原名；空目录跳过）。Git 快速上传与仓库页上传始终保留原目录结构与原文件，不打包、不压缩；仓库同步提交原文件，超过 2GB 的单文件仍拒绝且不改写用户工作区。
- **只有单个文件超过限制才分卷**：Release 附件只有单个文件本身超过 2GB 时，才把这个文件用内置 7-Zip 以 `-t7z -mx=0 -v2000m` 打成每卷上限 2000 MiB 的仅存储 7z 分卷 `<原文件名>.7z.001…` 上传；文件夹总大小超过 2GB 但单文件未超限不会打包或分卷，其他文件全部原样上传。Git 快速上传、仓库页上传只有单个文件超过 2GB 时，才把这个单文件改为仅存储 7z 分卷（每卷 2000 MiB，经 Git LFS 提交并写入 `.gitattributes`），其他文件保持原样；分卷临时目录自动清理。Release 中同一组分卷同名时整组一起改名或覆盖。仅存储不减小总体积，解压 `.001` 卷还原原文件。
- **移除 `mergeFolders`**：DSH 插件 `github_up` 与回环 `/v1/tasks` 不再声明/读取该参数；旧调用携带也会被忽略，Release 始终不压缩文件夹。

### 测试
- 自动化测试 **46 项**全部通过：新增 Git 分卷规划分类、Git 快速上传分卷（真实 git + 7-Zip + 远程 LFS 对象还原）、仓库页上传分卷（仅超大单文件分卷、其余原样、`.gitattributes`、临时清理）；更新 Release 整合（文件夹无 zip、无文件夹级分卷、整组改名/覆盖、单文件超限才分卷）与回环测试。测试只使用临时目录/内存 Fake/模拟 HTTP/本地裸仓库/独立 Git 与 7-Zip，**不触碰已安装的 GithubUP 应用、DSH 插件或真实用户目录**。
- 发布包更新为 0.5.0，仍为框架依赖版（需 .NET 8 Desktop Runtime x64，内置 PortableGit 与 7-Zip 命令行 `tools\7z`）。仓库页文件/文件夹下载功能保持不变。

## 0.4.0 — 2026-12-27

### 新增
- **100 MiB 边界与流式上传**：普通 Git 单文件硬上限 100 MiB（104,857,600 字节），恰好 100 MiB 及以下允许、超出 1 字节拒绝；仓库页普通文件改为分块流式 base64 上传 Git blob（不整文件读入内存、精确 Content-Length、30 分钟超时、按字节显示进度）。
- **超过 100 MiB 自动使用 Git LFS（最高 2GB）**：快速上传与仓库同步用 `git lfs` 跟踪大文件、写 `.gitattributes`（仅当前仓库 local 配置）并提交指针；仓库页上传超过阈值的文件走 Git LFS Batch API 上传对象，提交指针并把规则追加到远端 `.gitattributes`（保留已有内容、不重复）。「设置」可开关「超过 100 MiB 的文件用 Git LFS 上传」（默认开启）；关闭时拒绝超限文件；超过 2GB 在快速上传/同步/仓库页仍被拒绝并建议改用 Release（Release 超过 2GB 自动分卷，见下）。Git LFS 需要账号有可用的存储/带宽额度，额度或权限不足会明确提示。
- **Release 附件非合并传输**：「上传」页发布附件模式新增「把文件夹合并为单个 .zip 后上传」复选框，取消勾选后文件夹内每个文件作为独立附件上传，附件名用 `__` 表示目录层级（如 `发布包__bin__app.exe`），散文件保持原名，不生成 zip；沿用忽略规则与同名附件保护。「设置」可改默认值（默认合并）。
- **Release 附件超过 2GB 自动仅存储 7z 分卷**：超过 2GB 的附件（单文件或文件夹打包后的 zip）自动用内置 7-Zip（`tools\7z\7z.exe`）执行 `-t7z -mx=0 -v2000m`，生成每卷上限 2000 MiB 的仅存储分卷 `原附件名.7z.001`、`.7z.002`… 并逐个上传；不直接上传原始超大附件。同名冲突时整组分卷一起自动改名或覆盖，保持卷号连续；上传后清理临时分卷。解压 `.001` 卷即可还原原始附件（文件夹得到 zip）。仅存储不会减小总体积，解压需要 7-Zip 或兼容工具。
- **仓库页下载文件与文件夹**：当前目录工具栏新增「下载文件夹」——自选本地位置，在该位置下按仓库原目录结构递归保存为真实文件夹，**不压缩、不打包**；同名文件覆盖前询问，保留目标文件夹中额外已有文件。编辑区新增「下载文件」——自选保存路径，原样保存二进制/文本文件；Git LFS 指针自动通过 LFS 下载接口还原原始对象（单文件最高 2GB）。下载前校验 Windows 非法路径/保留名/仅大小写冲突，目录树被截断时拒绝整文件夹下载；失败或取消会清理半截临时文件。
- **DSH 插件 0.4.0 / 回环**：`mode=release` 新增 `mergeFolders`（省略或 true 合并为 zip，false 非合并逐个文件）；回环 `/v1/tasks` 同步支持；插件说明补充 Git LFS 与 100 MiB 规则。

### 测试
- 自动化测试 **43 项**全部通过：覆盖 100 MiB 精确边界、LFS 规划与 2GB 拒绝、Git LFS 客户端与对象上传、仓库页 LFS 指针/.gitattributes、真实 git 的同步与快速上传 LFS、Release 非合并整合、回环 `mergeFolders` 三态；仅存储 7z 分卷（`Method = Copy`、卷大小上限、连续命名、解压还原）；Release 自动分卷整合（大文件与文件夹 zip 分卷、普通附件原样、整组改名/覆盖、解压还原）；raw blob/Git LFS 下载；仓库下载（单文件、LFS 还原、整文件夹递归真实目录不打包、覆盖保留额外文件、路径安全、空目录）；插件经本地 mock 回环验证。测试只使用临时目录/内存 Fake/模拟 HTTP/本地裸仓库/独立 Git 与 7-Zip，**不触碰已安装的 GithubUP 应用与已登记的 DSH 插件**。
- 发布包更新为 0.4.0，仍为框架依赖版（需 .NET 8 Desktop Runtime x64，内置带 git-lfs 的 PortableGit 与 7-Zip 命令行 `tools\7z`）。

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
