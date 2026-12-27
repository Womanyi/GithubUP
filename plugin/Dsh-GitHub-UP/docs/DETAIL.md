# Dsh GitHub UP

把文件、文件夹，或二者的混合，通过本机的 [GithubUP](../README.md) 直接上传到 GitHub。

> 开发者：ManYi（LuLu）　邮箱：womanyi2023@outlook.com　许可证：GPL 3.0 or later

## 它做什么

装上并配对之后，当前会话的代理会多出一个工具 `github_up`：

| 参数 | 说明 |
|     |     |
| `mode` | `quick` 快速上传 / `sync` 仓库同步 / `release` 发布 Release 附件 |
| `paths` | 一个或多个本机绝对路径，文件或文件夹均可，支持中文路径 |
| `owner`、`repo` | GitHub 所有者与仓库名 |
| `branch` | `quick`、`sync` 的目标分支；`quick` 留空用 `main`，`sync` 留空用当前分支 |
| `tag` | `release` 模式的 tag；没有对应 Release 时会创建，标题等于 tag |
| `message` | 提交说明，留空使用 `Upload via GithubUP` |
| `visibility` | 省略或 `public` 为公开（默认）；只有显式写 `private` 才创建私人仓库 |

调用即上传，不再二次确认。返回内容只有结果摘要、链接、路径数量与忽略数量；失败时附带已脱敏的日志尾部与原因。

## 0.2.0 起：仓库、文件、分支与 Release 操作（0.3.0 新增 `repo.upload`）

工具 `github_up` 新增可选参数 `action`（省略或 `upload` 时行为与旧版一致，按 `mode` 上传）。其余操作也由本机 GithubUP 执行，不额外需要令牌：

| action | 关键参数 | 作用 |
|     |     |     |
| `repo.get` | `owner`、`repo`、可选 `branch` | 访问仓库，返回仓库信息、分支列表、当前分支与文件树 |
| `repo.update` | `description`、`homepage`、`visibility`（public/private）、`archived` 中任意若干项 | 修改仓库设置 |
| `repo.delete` | 必须 `confirm=true` | 永久删除整个仓库（不可恢复） |
| `repo.upload` | `paths`（本机文件/文件夹绝对路径列表）、可选 `path`（目标目录，留空为根目录）、`branch`、`message` | 把本地文件/文件夹一次提交上传到仓库当前分支的目标目录；文件夹保留自身名字与结构、逐个原文件上传，不压缩、不打包；空目录生成 `.gitkeep`；沿用忽略规则；普通文件最多 100 MiB（104,857,600 字节），超过 100 MiB 至 2GB 在应用设置开启 Git LFS 时自动上传 LFS 对象并提交指针与 `.gitattributes`（占用账号 LFS 额度）；**仅单个文件超过 2GB 时只把这个文件自动转为每卷 2000 MiB 的仅存储 7z 分卷（经 Git LFS 提交并写 `.gitattributes`），其他文件保持原格式原样上传**；疑似密钥文件直接拒绝；同名远程文件会被覆盖，操作前请先用 `repo.get` 查看现有文件 |
| `file.read` | `path`、可选 `branch` | 读取文件；文本返回 `file.text`、`file.sha`、`file.size`、可编辑状态；二进制/超大文件只返回原因 |
| `file.write` | `path`、`content`、可选 `branch`/`message`/`sha` | 新建（省略 `sha`）或更新（必须传当前 `sha`）UTF 8 文本文件；每次生成一次提交 |
| `file.delete` | `path`、`sha`、可选 `branch`/`message` | 删除文件并生成一次提交 |
| `branch.create` | `branch`、可选 `from`（默认仓库默认分支） | 从现有分支最新提交创建新分支 |
| `branch.delete` | `branch` | 删除非默认分支 |
| `release.list` | — | 列出 Releases 与附件编号/大小 |
| `release.create` | `tag`、可选 `name`/`body`/`draft`/`prerelease` | 新建 Release |
| `release.update` | `releaseId` + 要改的 `tag`/`name`/`body`/`draft`/`prerelease` | 修改 Release |
| `release.delete` | `releaseId` 且 `confirm=true` | 删除 Release（不会删除 git tag） |
| `release.delete_asset` | `assetId` 且 `confirm=true` | 删除单个 Release 附件 |

上传 Release 附件继续用 `mode=release`：**文件夹不压缩、不打包**，里面的每个文件各自作为独立附件保留原格式上传，名称用 `__` 表示目录层级（如 `发布包__bin__app.exe`），散文件按原名。**只有单个文件本身超过 2GB 时，才用内置 7 Zip 把这个文件打成每卷上限 2000MB（2000 MiB）的仅存储（` mx=0`）7z 分卷 `<原文件名>.7z.001`、`.002`… 再逐个上传**；文件夹总大小超过 2GB 但单文件都未超限时不会打包或分卷，其他文件保持原样。同名冲突时整组分卷一起改名或覆盖；普通同名附件自动改名或询问覆盖，不会悄悄覆盖旧附件。0.6.0 起已移除 `mergeFolders` 参数（旧调用携带也会被忽略，始终不压缩文件夹）。

0.6.0 起：上传（quick、repo.upload、release）时，远端文件名/文件夹名中的中文会逐段转为小写无声调全拼（发布说明.txt → fabushuoming.txt，发布包/文档/说明.md → fabubao/wendang/shuoming.md）；ASCII 大小写、空格、符号与扩展名原样，本地源文件不变；返回结果中的路径、附件名为转换后的远端名称。转换后若同音重名或与已有英文名冲突，计划阶段直接报错，请先重命名本地文件。

Release 附件遇到 GitHub 返回 `already_exists`（附件列表延迟或上传竞态）时，GithubUP 会自动重新读取附件列表：改名策略自动加 ` 2` 等后缀重试且不覆盖旧附件；覆盖策略重新删除实际存在的同名附件后原名重试；分卷组中途冲突会先回滚本轮已上传的前几卷再整组改名重试。插件调用方无需额外处理，最终附件名以返回的 `assets` 为准。

注意：修改仓库可见性/归档、删除仓库、管理 Releases 等需要令牌具备相应权限（如 Administration 写权限、`delete_repo`）；权限不足会返回 GitHub 的原因。图形编辑只支持 UTF 8 文本且约 1MB 以内；删除仓库、删除 Release、删除附件必须显式传 `confirm=true`。

## 边界

  **不保存 GitHub Token。** 令牌只在 GithubUP 里，用 Windows DPAPI 保护；插件的配置、工具参数与会话里都不会出现它。
  不自己执行 `git`，也不自己调用 GitHub API。忽略规则、仓库公开默认、禁止强推只在 GithubUP 一处维护。
  路径不存在、没有可上传内容、没有可用账号、普通 Git / LFS 上传的单文件超过 100 MiB（恰好 100 MiB 允许；开启 LFS 时 100 MiB–2GB 自动走 LFS，单文件超过 2GB 时快速上传/仓库页自动分卷）、`sync` 模式单文件超过 2GB、Git LFS 额度/权限不足、命中疑似密钥文件名（`id_rsa`、`*.pem` 等）、将要强推（分支分歧）都会直接失败并返回原因。
  文件夹在 `release` 模式下始终逐个原文件作为独立附件上传，不压缩、不打包；只有单个文件超过 2GB 才自动转为仅存储 7z 分卷上传（需要本机 GithubUP 安装目录带有 `tools\7z\7z.exe` 与 `7z.dll`；官方安装包与绿色包已内置）。Git 的快速上传与 `repo.upload` 同样只对单个超过 2GB 的文件生成分卷，其他文件保持原格式；`sync` 对超过 2GB 的单文件仍拒绝且不改写用户本地工作区。
  同名 Release 附件默认自动改名（如 `app 2.zip`），不会悄悄覆盖。
  禁止强推；`sync` 遇到本地与远程分歧时停下来说明原因。
  下载文件/文件夹请在 GithubUP 图形界面的「仓库」页操作；本扩展只负责上传与仓库/Release 管理。
  获取账号仓库列表、按公开/私人/内部/我创建的/组织/派生/已归档筛选并快速选择仓库，在 GithubUP 的「上传」「仓库」「Releases」页提供；本扩展不新增相关 action。

## 启用与停用

唯一入口是 GithubUP 窗口的 **连接** 页：点击「启用扩展」后，扩展被登记进当前用户的当前 DeepSeek Harness 配置，并写入配对信息。之后**新开一个 DSH 会话**即可看到工具 `github_up`。

停用：在同一页点击「停用扩展」。只去掉这一项登记，不删除 GithubUP、扩展文件夹或其他插件。

卸载 GithubUP 时会尝试一并去掉扩展登记并删除账号、日志与配对口令。

## 程序没开怎么办

插件会按配对信息里的 `GithubUP.exe` 路径把程序拉起来，等 `/health` 通了再上传。启动失败会如实返回原因，不会假装已经上传。

## 兼容性

  `engines.dsh`: `^0.4.0 rc.1`（对应制作时的 DeepSeek Harness `0.4.0 rc.1` 桌面版）
  仅 Windows x64（与主程序一致）
  本机回环只监听 `127.0.0.1`；除 `/health` 外每次请求都要带配对口令
