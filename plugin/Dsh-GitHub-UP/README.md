# Dsh-GitHub-UP

DeepSeek Harness 扩展：让会话里的工具 `github_up` 把文件与文件夹直接交给本机 **GithubUP** 上传。

- 显示名：Dsh-GitHub-UP　版本：0.6.0
- 包名：`@local/dsh-github-up`　行 id：`dsh-github-up`
- 开发者：ManYi（LuLu）　邮箱：womanyi2023@outlook.com
- 许可证：GPL-3.0-or-later

## 不要手动安装

安装 GithubUP 时只会把这份扩展放在 `extensions\Dsh-GitHub-UP\`，不会登记到 DSH。

启用入口只有一个：打开 GithubUP →「连接」页 →「启用扩展」。程序会：

1. 用 DeepSeek Harness 桌面版自带的插件管理入口把本目录装进当前用户当前配置；
2. 把 `@local/dsh-github-up` 加入该配置的启用列表；
3. 把 `GithubUP.exe` 的完整路径、回环端口与配对口令写入 `%AppData%\GithubUP\extension.json`。

然后新开一个 DSH 会话，就能看到工具 `github_up`。0.6.0 起除上传外，还支持 `action`：`repo.get/repo.update/repo.delete/repo.upload`、`file.read/file.write/file.delete`、`branch.create/branch.delete`、`release.list/release.create/release.update/release.delete/release.delete_asset`；`repo.upload` 可把本机文件与文件夹一次提交上传到仓库指定分支的目录；`repo.upload`、`quick`、`sync` 超过 100 MiB（至 2GB）的文件在设置开启时自动使用 Git LFS。**文件夹一律不压缩、不打包，保留原格式**：`mode=release` 时文件夹内每个文件各自作为独立附件；只有单个文件超过 2GB 时才自动转为每卷 2000MB 的仅存储 7z 分卷上传（Release 与 Git 快速上传/仓库页上传均如此，`sync` 超过 2GB 仍拒绝），其他文件保持原样；`mergeFolders` 参数已移除。详见 [docs/DETAIL.md](docs/DETAIL.md)。下载仓库文件/文件夹请使用 GithubUP 的「仓库」页。

0.6.0 起上传（`quick`、`repo.upload`、`release`）时，远端文件名/文件夹名中的中文会逐段转为小写无声调全拼（`发布说明.txt` → `fabushuoming.txt`），ASCII/扩展名原样，本地源文件不变；返回结果中的路径、附件名为转换后的远端名称，转换后同音重名会报错。Release 附件遇到 GitHub `already_exists` 时自动重新读取列表：改名策略自动加后缀重试不覆盖旧附件，覆盖策略重新删除后原名重试，分卷组中途冲突先回滚本轮已上传分卷再整组改名重试；最终附件名以返回的 `assets` 为准。获取账号仓库列表与类型筛选快速选择在 GithubUP 的「上传」「仓库」「Releases」图形界面使用。

## 它不做什么

- 不保存 GitHub Token（令牌只在 GithubUP 里，DPAPI 保护）。
- 不执行 `git`，不调用 GitHub API。
- 不扫描聊天记录来猜路径；路径必须由调用给出。
- 不冒充官方插件。

详见 [docs/DETAIL.md](docs/DETAIL.md)。
