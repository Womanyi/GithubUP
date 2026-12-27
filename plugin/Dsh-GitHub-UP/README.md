# Dsh-GitHub-UP

DeepSeek Harness 扩展：让会话里的工具 `github_up` 把文件与文件夹直接交给本机 **GithubUP** 上传。

- 显示名：Dsh-GitHub-UP　版本：0.3.0
- 包名：`@local/dsh-github-up`　行 id：`dsh-github-up`
- 开发者：ManYi（LuLu）　邮箱：womanyi2023@outlook.com
- 许可证：GPL-3.0-or-later

## 不要手动安装

安装 GithubUP 时只会把这份扩展放在 `extensions\Dsh-GitHub-UP\`，不会登记到 DSH。

启用入口只有一个：打开 GithubUP →「连接」页 →「启用扩展」。程序会：

1. 用 DeepSeek Harness 桌面版自带的插件管理入口把本目录装进当前用户当前配置；
2. 把 `@local/dsh-github-up` 加入该配置的启用列表；
3. 把 `GithubUP.exe` 的完整路径、回环端口与配对口令写入 `%AppData%\GithubUP\extension.json`。

然后新开一个 DSH 会话，就能看到工具 `github_up`。0.3.0 起除上传外，还支持 `action`：`repo.get/repo.update/repo.delete/repo.upload`、`file.read/file.write/file.delete`、`branch.create/branch.delete`、`release.list/release.create/release.update/release.delete/release.delete_asset`；`repo.upload` 可把本机文件与文件夹一次提交上传到仓库指定分支的目录；详见 [docs/DETAIL.md](docs/DETAIL.md)。

## 它不做什么

- 不保存 GitHub Token（令牌只在 GithubUP 里，DPAPI 保护）。
- 不执行 `git`，不调用 GitHub API。
- 不扫描聊天记录来猜路径；路径必须由调用给出。
- 不冒充官方插件。

详见 [docs/DETAIL.md](docs/DETAIL.md)。
