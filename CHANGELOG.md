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

### 新增：GitHub 全功能工作台 + 插件全功能同步
- **新增「GitHub 工作台」页面**（左侧导航）：
  - 账号 + 仓库选择（复用 `RepositoryPicker`）/手动输入；「读取概览」一次加载分支、Tag 与最近提交；可直接在浏览器打开仓库。
  - **分支与 Tag**：列出分支与 Tag；创建分支（可选来源分支/SHA）、删除分支；创建轻量 Tag（可选来源分支/Tag/SHA，留空用默认分支）、删除 Tag（均需确认）。
  - **提交与比较**：按分支/Tag/SHA 与可选路径过滤查看最近提交；查看单个提交的作者、时间、完整说明、文件变更与 Patch；比较任意 base…head，显示 ahead/behind、提交列表、文件变更与 Patch。
  - **Issues**：按 open/closed/all 筛选（自动排除混入的 PR）；新建 Issue、修改标题/正文/状态（关闭/重新打开）、查看详情与评论、发表评论。
  - **Pull Requests**：按状态筛选；新建 PR（标题/来源分支/目标分支/正文）；关闭/重新打开；查看文件变更与 Patch；选择 merge/squash/rebase 合并 PR（合并前确认），结果原样显示。
  - **Actions**：列出最近工作流运行记录（状态/结论/分支/事件/时间）；重新运行或取消选中的运行（取消前确认）。
  - **仓库快捷操作**：后续通过插件/工作台 API 支持 Star / Unstar / 查询 Star 状态 / Fork。
- **GitHub 核心 API 扩展**（`GitHubClient.Workbench.cs` / `GitHubWorkbenchService`）：账号仓库列表 `/user/repos`、Star/Fork、Tag 列表/创建/删除、提交列表/详情/比较、Issue 列表/新建/更新/评论、PR 列表/新建/更新/合并/文件、Actions 运行列表/重跑/取消，全部处理分页与 GitHub 错误映射。
- **插件 `github_up` 全功能同步**（0.7.0）新增 action：
  - `repo.list`（无需 owner/repo，支持 `repoType=all/public/private/internal/mine/org/fork/archived` 与 `filter`）、`repo.star/unstar/starred/fork`；
  - `repo.download`（按仓库原目录直接下载为本机真实文件夹，不压缩；Git LFS 自动还原）、`file.download`（原样另存本机文件，LFS 还原）；
  - `branch.list`、`tag.list/create/delete`、`commit.list/get/compare`；
  - `issue.list/create/update/comment/comments`、`pull.list/create/update/merge/files`、`action.list/rerun/cancel`。
  - 新参数 `destination、repoType、filter、title、state、issueNumber、pullNumber、head、base、mergeMethod、commitTitle、commitMessage、runId` 等；`repo.list` 不要求 owner/repo；删除 Tag 需 `confirm=true`；下载类操作超时放宽到 2 小时。回环 `/v1/ops` 同步实现以上全部操作（`repo.list` 无 owner/repo 也可调用）。
- **测试**：自动化测试扩充为 **52 项**并全部通过：新增工作台 HTTP 客户端测试（Star/Fork、Tag 创建删除、提交历史/详情/比较、Issue、PR、Actions 的请求路径、请求体与响应解析）与回环 `/v1/ops` 全功能测试（仓库列表类型筛选、Star/Fork、分支/Tag、提交、Issue、PR、Actions、文件/文件夹下载到真实目录）。测试仍只用临时目录、Fake API、模拟 HTTP 与本地回环，**不触碰已安装的应用、DSH 插件或真实账号**。
- 发布包更新为 0.7.0，仍为框架依赖版（需 .NET 8 Desktop Runtime x64；内置 PortableGit、7-Zip 命令行与 TinyPinyin.dll）。中文文件名转全拼、单个超大文件自动分卷、Release already_exists 自动恢复、仓库快速选择等 0.6.0 能力全部保留。

## 0.6.0 — 2026-12-27

### 新增
- **中文上传文件名自动转英文全拼**：
  - 快速上传、仓库页上传、Release 发布附件在生成远端名称时，逐段把中文汉字替换为**小写、无声调的全拼**（例如 `发布说明.txt` → `fabushuoming.txt`、`发布包/文档/说明.md` → `fabubao/wendang/shuoming.md`、`数据.bin` → `shuju.bin`）；纯英文/数字/空格/标点与扩展名保持原样（只转换汉字，不改 ASCII 大小写）。
  - **只改远端名称**：本地源文件、源文件夹、本地副本与仓库同步的既有路径完全不变；Git 提交说明、提交作者等文本原样保留。
  - Release 文件夹仍不压缩、逐个原文件作为独立附件，附件名改为全拼（如 `fabubao__wendang__readme.txt`）；单文件 >2GB 时按全拼附件名生成仅存储 7z 分卷（如 `shuju.bin.7z.001…`），解压后还原的仍是本地原始中文文件名。
  - 仓库页上传、快速上传预览会提示「原文件名 → 全拼远端名」并列出示例；Release 预览显示「全拼附件名 ← 原文件」。转换后若发生同音字重名、中文名与已有英文名同名、文件与文件夹路径撞名，计划阶段直接列为冲突并拒绝，不会悄悄覆盖或合并。
  - 底层使用 MIT 许可的 **TinyPinyin.Net 1.0.2**（`TinyPinyin.dll` 随程序发布，源码内置 `src\third-party\TinyPinyin`，许可证见 `docs\third-party\TinyPinyin-LICENSE.txt` 与第三方声明）；多音字按词库常用读音转换。仓库下载、同步、在线编辑等不涉及上传命名的功能保持原路径。
- **Release 附件 `already_exists` 保存问题修复**：
  - GitHub 对同名 Release 附件返回 `422 Validation Failed: ReleaseAsset already_exists` 时，现在会被识别为独立错误 `release_asset_exists`，不再只显示笼统的 422。
  - 上传时若遇到该错误（例如 GitHub 附件列表存在延迟/缓存、上传期间被他人创建同名附件、删除后名称尚未释放），会自动**重新读取 Release 附件列表**并按策略处理：自动改名（含询问后选择改名）的附件/分卷组自动加 `-2` 等后缀重试，不覆盖旧附件；选择覆盖的附件会重新删除实际存在的同名附件后以原名重试（失败退避后重试，多次仍失败则自动改名避免死循环）。
  - 超大分卷组中途（如 `.002`）才遇到 `already_exists` 时，先删除本轮已上传的 `.001` 等前几卷，再**整组改名**（如 `shuju.bin-2.7z.001…`）重新上传全部卷，保证组名连续、Release 不残留半组或重复卷；旧附件不受影响。
- **获取账号仓库列表与类型快速选择**：
  - 新增 GitHub REST `/user/repos` 列表调用（分页、去重，包含本人/协作者/组织成员仓库与公开、私人、内部仓库），解析 `fork`、`archived`、`visibility`、`private`、`updated_at`、`permissions`、`default_branch` 等类型/元数据字段。
  - 新增可复用「快速选择仓库」控件，接入**上传、仓库、Releases** 三个页面：选择账号后点击「获取仓库列表」，显示仓库总数与公开/私人/内部/派生/归档数量；类型下拉可按 **全部类型 / 公开仓库 / 私人仓库 / 内部仓库 / 我创建的 / 组织仓库 / 派生（Fork）/ 已归档** 快速筛选；仓库列表显示 `所有者/仓库名 · 公开/私人/内部 · 派生/归档`，选中即填入所有者、仓库名（上传页快速模式同时填入默认分支），随后按原流程开始上传/访问/加载 Releases。获取失败会显示 GitHub 返回的原因，也可继续手动填写。

### 测试
- 自动化测试扩充为 **50 项**并全部通过：新增中文全拼转换（仅汉字转小写全拼、ASCII 大小写/空格/符号/扩展名原样、路径逐段转换、幂等）、转换后冲突（同音字、与英文名同名、文件与目录撞名均拒绝）；`ReleaseAsset already_exists` 三种恢复场景（列表延迟自动改名不覆盖、覆盖策略重新删除后原名重试且保留无关附件、分卷组中途冲突先回滚 `.001` 再整组改名）；账号仓库列表（Fake 服务 + 假 HTTP：`/user/repos` 查询参数、公开/私人/内部/派生/归档/组织字段解析）。原有中文路径测试已全部改为断言远端路径为全拼、本地文件保持原中文名、解压还原原始中文文件名。
- 测试只使用临时目录、内存 Fake API、模拟 HTTP、本地裸仓库与工具链独立的 Git / 7-Zip，**不触碰已安装的 GithubUP 应用、DSH 插件或真实账户数据**。

### 说明
- 发布包更新为 0.6.0，仍只输出框架依赖版（需 .NET 8 Desktop Runtime x64），内置 PortableGit（含 git-lfs）、7-Zip 命令行 `tools\7z` 与 `TinyPinyin.dll`（MIT）。
- 中文全拼转换针对上传时的**远端文件名**；同一文件夹内转换后重名时请先重命名本地文件再上传。仓库同步（`sync`）不重命名本地仓库已有文件。

## 0.5.0 — 2026-12-27

### 行为规则调整（以本版为准）
- **文件夹一律不压缩、不打包，保留原格式**：
  - Release 发布附件：移除「把文件夹合并为单个 .zip」选项与相关设置；文件夹始终展开为逐个原文件作为独立附件（命名 `文件夹__子目录__文件名`，保留原扩展名、原内容与字节；散文件按原名；空目录跳过；同名附件仍按询问/自动改名处理）。同名附件覆盖或改名只影响对应附件，**不再生成任何文件夹 zip**。
  - Git 快速上传、仓库页上传：上传文件夹始终保留原目录结构与原文件，不压缩、不打包；普通文件按原始字节提交（超过 100 MiB 至 2GB 的文件按既有 Git LFS 规则提交，仍保留原文件内容）。
  - 仓库同步：直接提交本地 Git 仓库的原文件，不压缩、不打包；单个文件超过 2GB 仍明确拒绝（不会改写或污染用户的本地仓库工作区），请改用快速上传、仓库页上传或 Release。
- **只有单个文件超过限制才自动分卷**：
  - Release 附件：仅当**单个文件本身超过 2GB** 时，才把这个文件用内置 7-Zip 打成每卷上限 2000 MiB 的仅存储（`-mx=0`）7z 分卷 `<文件名>.7z.001`、`.002`… 后上传；同一文件夹或同批选择里的其他文件全部保持原格式原样上传。文件夹整体超过 2GB 但其中每个单文件都未超限时**不会**打包或分卷。
  - Git 快速上传、仓库页上传：仅当**单个文件本身超过 2GB** 时，才只把这个单个文件改为仅存储 7z 分卷（每卷上限 2000 MiB，作为 LFS 对象提交并写入 `.gitattributes`），原来的超大单文件不再直接提交；文件夹内其他文件和散文件全部按原格式原样提交。分卷临时目录在上传结束（无论成功失败）都会清理；Git 分卷阈值/每卷大小同样做成了可注入参数，测试用小阈值覆盖真实流程。
  - 分卷仍是仅存储、不会减小体积；还原需要把全部卷放在一起解压 `.001`（得到原文件名、原字节）。Release 中同一组分卷遇到同名冲突时整组一起改名（`原附件名-2.7z.001…`）或覆盖。
- **移除 `mergeFolders`**：DSH 插件 `github_up` 不再声明该参数；本机回环 `/v1/tasks` 也不再读取。旧调用即使仍带 `mergeFolders`，也会被忽略且不会传给任务——Release 始终不压缩文件夹。

### 测试
- 自动化测试扩充为 **46 项**并全部通过：新增「规划器 Git 分卷分类（只有超过分卷阈值的单文件进入分卷，其余走 LFS/原样，关闭 LFS 拒绝）」、「Git 快速上传分卷（真实 git + 7-Zip：仅超大单文件生成 `.7z.001…` 经 LFS 提交，其他文本/二进制文件保持原字节原大小；从远程 LFS 对象库取回分卷解压后逐字节一致）」、「仓库页上传分卷（真实 7-Zip + Fake API：只分超大单文件走 LFS，其他文件原样，`.gitattributes` 仅记录分卷，解压还原，临时目录清理）」；同时更新 Release 整合测试：文件夹只产生原文件独立附件、无任何 zip/7z 打包、整组改名与覆盖、单文件超阈值才分卷（文件夹合计超阈值但单文件未超限时全部原样）、回环 `/v1/tasks` 旧 `mergeFolders=true` 也被忽略。测试只使用临时目录、内存 Fake API、模拟 HTTP、本地裸仓库与工具链独立的 Git / 7-Zip，**不触碰已安装的 GithubUP 应用、DSH 插件或真实用户目录**。

### 说明
- 发布包与绿色包更新为 0.5.0，仍只输出框架依赖版（需 .NET 8 Desktop Runtime x64；内置带 git-lfs 的 PortableGit 与 7-Zip 命令行 `tools\7z`）。
- 仓库页下载文件/文件夹能力保持不变：文件夹直接递归保存为真实本地文件夹（不压缩），文件可另存，Git LFS 指针自动还原。

## 0.4.0 — 2026-12-27

### 新增
- **100 MiB 边界与流式上传**：普通 Git 仓库对单个文件的硬上限是 100 MiB（104,857,600 字节），**恰好 100 MiB 及以下允许上传**，超出 1 字节即明确拒绝并提示 Git LFS / Release 备选。仓库页上传普通文件改为**分块流式 base64 上传 Git blob**：不把整个文件读进内存、使用精确 `Content-Length`、大文件请求超时放宽到 30 分钟（可随时取消）、按原始字节报告进度（约每 512 KiB 刷新一次）。
- **超过 100 MiB 自动使用 Git LFS（最高 2GB）**：
  - 快速上传、仓库同步：待提交的大文件自动用内置 `git lfs` 跟踪并写入 `.gitattributes`，只改本次仓库的 local 配置（不修改全局 git 配置）；提交里保存的是标准 LFS 指针，原始对象由 `git push` 推入 LFS。
  - 仓库页上传：超过阈值的文件走 **Git LFS Batch API**（`operation=upload`、`transfers=[basic]`、`hash_algo=sha256`），流式 PUT 到 GitHub 返回的上传地址，再提交指针文件，并把 LFS 规则**追加**到远端 `.gitattributes`（保留已有内容、同一规则不重复）。
  - 「设置」新增「超过 100 MiB 的文件用 Git LFS 上传」开关（默认开启）。关闭后超过 100 MiB 的文件仍会被明确拒绝；开启时超过 **2GB** 的文件在快速上传/同步/仓库页仍会被拒绝并建议改用 Release。GitHub 普通 Git 与 LFS 的上限是 2GB；Release 附件超过 2GB 时由本版本自动分卷（见下）。
  - 需要 GitHub 账号有可用的 **LFS 存储与带宽额度**；额度不足或权限不够时给出明确提示，不会假装成功。
- **Release 附件非合并传输**：
  - 「上传」页的发布附件模式新增勾选框「把文件夹合并为单个 .zip 后上传」；取消勾选即**非合并传输**：文件夹里的每个文件各自成为独立 Release 附件，名称用 `__` 表示目录层级（如 `发布包__bin__app.exe`、`发布包__文档__readme.md`），散文件仍按原名上传，不再生成 zip。
  - 「设置」新增默认值「发布附件时把文件夹合并为单个 .zip」（默认开启，保持原行为）；非合并时沿用忽略规则，跳过空目录，附件名重复会在计划阶段列出冲突，与已有同名附件仍按询问/自动改名策略处理。
- **Release 附件超过 2GB 自动压缩分卷（仅存储）**：
  - 安装包与绿色包内置 7-Zip 命令行（`tools\7z\7z.exe`、`7z.dll`，附许可证）。发布附件时，**单个附件超过 2GB**（无论是不打包的单文件，还是文件夹打成的 zip）会自动用 `-t7z -mx=0 -v2000m` 打成**仅存储（不压缩算法改写数据）的 7z 分卷**，每卷上限 2000 MiB（2,097,152,000 字节），命名为 `<原附件名>.7z.001`、`.7z.002`…，再逐个作为独立 Release 附件上传；原始超大附件不会直接上传。下载全部卷后对 `.001` 执行 7-Zip 解压即可还原原始文件（文件夹则先还原 zip 再解压）。
  - 分卷作为一个整体处理同名冲突：自动改名时整组改成 `<原附件名>-2.7z.001…` 等连续卷名；选择覆盖时删除同一组的旧分卷（含多余旧卷）后上传新组；不会把 `.7z.001` 与 `.7z.002` 拆散改名。临时分卷目录在上传结束（无论成功失败）都会清理。
  - 已知边界：分卷是标准 7z 多卷，需要 7-Zip 或支持 7z 分卷的解压软件；仅存储分卷节省 CPU、不改变数据，但**不会减小文件总大小**，上传总量为原文件大小加少量分卷头开销。
- **仓库页从 GitHub 下载文件与文件夹**：
  - 工具栏新增「下载文件夹」：进入任意远程目录（根目录亦可）后点击，选择本地保存位置，会在所选位置下创建同名真实文件夹，**按仓库原有目录层级递归下载所有文件，不压缩、不打包成 zip**。可选覆盖已存在文件夹中的同名文件（覆盖前询问），不会删除该文件夹里与本次下载无关的已有文件。
  - 编辑区新增「下载文件」：把当前打开的文件通过 Git Blobs raw API 流式下载，弹出「另存为」自选保存路径与文件名，保留二进制内容与原始字节，支持大文件进度显示与覆盖已有文件。
  - 下载时自动识别 Git LFS 指针文件（`version https://git-lfs.github.com/spec/v1`），通过 LFS Batch `operation=download` 流式拉取原始对象并还原成真实文件，单个 LFS 文件最高支持 2GB。
  - 路径安全：文件夹下载会先校验仓库中全部相对路径，拒绝 `..`、Windows 非法字符、保留设备名（CON/NUL/COM1 等）以及仅大小写不同或文件/文件夹同名的冲突后再写盘；单个文件可另存为本地可用名称。仓库目录树被 GitHub 截断（truncated）时不允许整文件夹下载并给出明确原因，避免下载不完整却被当成成功。
- **DSH 插件 0.4.0 / 回环**：`github_up` 的 `mode=release` 新增可选布尔参数 `mergeFolders`（省略或 `true` 合并为 zip；`false` 非合并逐个文件上传）；本机回环 `/v1/tasks` 同步接受 `mergeFolders`。插件描述与参数说明补充 Git LFS、100 MiB 边界、`repo.upload` 的 LFS 支持、非合并传输及 Release 超过 2GB 自动仅存储 7z 分卷。

### 改进
- 统一所有大小限制文案为 100 MiB（104,857,600 字节），错误信息给出 Git LFS 或 Release 备选方案。
- 仓库页上传大文件前新增 LFS 额度确认，成功状态会显示「其中 N 个大文件经 Git LFS 上传」；快速上传/同步的进度会显示「配置 Git LFS」「上传 Git LFS 对象」阶段。
- Git 推送失败时能识别 Git LFS 相关错误并映射为 `lfs_failed`，LFS API 401/403 映射为 `lfs_permission`。
- Release 进度新增「压缩分卷」阶段，结果显示自动分卷的原附件数与总卷数；超大附件重名时整组改名/覆盖，不会留下缺卷或半组附件。
- 下载失败、取消或路径校验失败时清理未完成的 `.githubup-part-*` 临时文件，不把半截文件当作下载完成。

### 测试
- 自动化测试扩充为 **43 项**并全部通过：新增 100 MiB 精确边界、规划器 Git LFS 分类与 2GB 拒绝、Release 非合并资产名/忽略/冲突、流式 base64 blob、Git LFS Batch/PUT 客户端（认证头、上传头、进度、缺少认证与不安全地址拒绝、401/403/422 映射）、仓库页 LFS 对象与指针/.gitattributes 追加去重/关闭 LFS 拒绝、真实 git 的同步与快速上传 LFS（本地裸仓库 LFS 对象逐字节核对）、Release 非合并整合（独立附件、自动改名、旧附件保留）、回环 `mergeFolders` 三态；插件 `mergeFolders` 经本地 mock 回环验证；**仅存储 7z 分卷服务（真实 7-Zip：`Method = Copy`、`Packed Size` 等于原始大小、每卷上限、连续命名、解压还原逐字节一致）；Release 自动分卷整合（超过阈值的大文件与文件夹 zip 转为分卷、普通附件原样、整组改名/覆盖不拆散、两次独立解压还原、临时目录清理）；raw blob 与 Git LFS 下载客户端（Accept raw、Bearer、operation=download、下载动作 Authorization、缺少认证/非 HTTPS 拒绝、404 映射）；仓库下载（单文件原样保存与覆盖、LFS 原始对象还原、二进制一致、文件夹递归落盘为真实目录且不生成压缩包、目录层级/根目录/空目录、覆盖时保留额外本地文件、非法路径/保留名/路径穿越/大小写冲突在写盘前拒绝、临时文件清理）**。测试使用工具链里独立的 Git（含 git-lfs 3.8.1）与独立 7-Zip，不调用已安装 GithubUP 目录下的可执行文件。

### 说明
- 发布包与绿色包更新为 0.4.0，仍只输出框架依赖版（不含自包含 .NET 运行时；目标电脑需 .NET 8 Desktop Runtime x64；内置 PortableGit 与 git-lfs、7-Zip 命令行 `tools\7z`）。
- 测试全程只使用临时数据目录、内存 Fake API、模拟 HTTP、本地裸仓库与本地 mock 回环，**没有启动、启用、停用或修改已安装的 GithubUP 应用与已登记的 DSH 插件**。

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
