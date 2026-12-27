# Dsh-GitHub-UP

把文件、文件夹，或二者的混合，通过本机的 [GithubUP](../README.md) 直接上传到 GitHub。

> 开发者：ManYi（LuLu）　邮箱：womanyi2023@outlook.com　许可证：GPL-3.0-or-later

## 它做什么

装上并配对之后，当前会话的代理会多出一个工具 `github_up`：

| 参数 | 说明 |
| --- | --- |
| `mode` | `quick` 快速上传 / `sync` 仓库同步 / `release` 发布 Release 附件 |
| `paths` | 一个或多个本机绝对路径，文件或文件夹均可，支持中文路径 |
| `owner`、`repo` | GitHub 所有者与仓库名 |
| `branch` | `quick`、`sync` 的目标分支；`quick` 留空用 `main`，`sync` 留空用当前分支 |
| `tag` | `release` 模式的 tag；没有对应 Release 时会创建，标题等于 tag |
| `message` | 提交说明，留空使用 `Upload via GithubUP` |
| `visibility` | 省略或 `public` 为公开（默认）；只有显式写 `private` 才创建私人仓库 |

调用即上传，不再二次确认。返回内容只有结果摘要、链接、路径数量与忽略数量；失败时附带已脱敏的日志尾部与原因。

## 边界

- **不保存 GitHub Token。** 令牌只在 GithubUP 里，用 Windows DPAPI 保护；插件的配置、工具参数与会话里都不会出现它。
- 不自己执行 `git`，也不自己调用 GitHub API。忽略规则、仓库公开默认、禁止强推只在 GithubUP 一处维护。
- 路径不存在、没有可上传内容、没有可用账号、单文件超过 100MB、命中疑似密钥文件名（`id_rsa`、`*.pem` 等）、将要强推（分支分歧）都会直接失败并返回原因。
- 文件夹在 `release` 模式下先打成一个 `.zip` 再作为一个附件上传。
- 同名 Release 附件默认自动改名（如 `app-2.zip`），不会悄悄覆盖。
- 禁止强推；`sync` 遇到本地与远程分歧时停下来说明原因。

## 启用与停用

唯一入口是 GithubUP 窗口的 **连接** 页：点击「启用扩展」后，扩展被登记进当前用户的当前 DeepSeek Harness 配置，并写入配对信息。之后**新开一个 DSH 会话**即可看到工具 `github_up`。

停用：在同一页点击「停用扩展」。只去掉这一项登记，不删除 GithubUP、扩展文件夹或其他插件。

卸载 GithubUP 时会尝试一并去掉扩展登记并删除账号、日志与配对口令。

## 程序没开怎么办

插件会按配对信息里的 `GithubUP.exe` 路径把程序拉起来，等 `/health` 通了再上传。启动失败会如实返回原因，不会假装已经上传。

## 兼容性

- `engines.dsh`: `^0.4.0-rc.1`（对应制作时的 DeepSeek Harness `0.4.0-rc.1` 桌面版）
- 仅 Windows x64（与主程序一致）
- 本机回环只监听 `127.0.0.1`；除 `/health` 外每次请求都要带配对口令
