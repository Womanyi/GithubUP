GithubUP · 使用说明（0.3.0）

开发者：ManYi（LuLu）　邮箱：womanyi2023@outlook.com　许可证：GPL-3.0-or-later

一、开始使用
0. 运行环境：Windows 10 版本 1809（内部版本 17763）至 Windows 11 26H2，64 位。
   本安装包/绿色包是「框架依赖版」：不包含 .NET 运行时，请先安装 Microsoft .NET 8 Desktop Runtime（x64，8.0.x 任一补丁版本）。
   官方下载页：https://dotnet.microsoft.com/download/dotnet/8.0 （选择 .NET Desktop Runtime 8.0.x · Windows x64）。安装程序不会联网下载或自动安装运行库。
   Git 无需另装：包内已带 PortableGit，并会在安装时配置当前用户环境（见下方说明）。
1. 双击 GithubUP.exe。首次启动请先阅读并同意《用户协议》和《免责声明》（随程序在 docs 文件夹中）。
2. 到「账号」页粘贴 GitHub 访问令牌，点击「测试连接」，成功后再点「保存账号」。支持两种 GitHub 令牌，粘贴哪一种都可以，不需要填写用户名或密码：
   · 经典 Personal Access Token（Token classic，通常以 ghp_ 开头）：勾选 repo 范围；创建组织仓库还需要相应组织权限。
   · Fine-grained personal access token（通常以 github_pat_ 开头）：Repository access 选目标仓库（或 All repositories），Permissions 给 Contents: Read and write；需要「没有仓库就创建」时再添加 Administration: Read and write（创建组织仓库需组织管理员授予权限）。
   测试连接统一只请求 GET /user，对两种令牌都适用。令牌只保存在本机当前用户下（DPAPI 加密），界面只显示后四位；日志、错误详情与诊断中会脱敏为 ***。
3. 回到「上传」页：选择或拖入文件、文件夹（可混合、可多选），填写所有者与仓库名，选择公开（默认）或私人，点击「开始上传」。

关于内置 Git 与安装时配置的环境：
· 安装包和绿色包都自带一份完整可用的 PortableGit（程序目录下的 git\ 文件夹），目标电脑不需要预先安装 Git 或 .NET。
· 安装程序会为当前用户配置环境：把 <安装目录>\git\cmd 追加到用户 PATH（已有则不会重复），并设置用户环境变量 GITHUBUP_GIT_PATH=<安装目录>\git\cmd\git.exe；同时设置 ChangesEnvironment 让新打开的程序能读到这些变化。不会修改系统级 PATH，不会覆盖你原有的 Git，也不会写 HKLM。
· GithubUP 启动 git 子进程时会为本次进程设置 GIT_EXEC_PATH 与 PATH 指向包内 Git，不修改你的全局 git config；提交作者通过 git -c 传入。
· 卸载时会从用户 PATH 中只移除安装时加入的那一段，并删除 GITHUBUP_GIT_PATH（仅当它仍指向本程序的 Git）；绿色包不解压安装，不会自动修改 PATH，程序仍会直接使用解压目录里的内置 Git。

二、三种模式
· 快速上传：提交到指定分支；仓库不存在时自动创建。只在 GithubUP 数据目录准备临时副本，不在你的原文件夹里 git init。
  文件夹保留自己的目录名与内部结构，散落文件放在分支根上；空文件夹会放一个 .gitkeep。重名会停下来提示，不覆盖。
  仓库不存在时新建，默认公开；只有显式选「私人」才创建私人仓库。已存在的仓库沿用其现有可见性。
  如果远程分支已存在且有提交，会停下来说明原因：快速上传不会强推。更新已有仓库请用「仓库同步」。
· 仓库同步：选择一个本地已有的 Git 仓库目录（里面有 .git）。工具用应用内可改的作者名/邮箱提交并推送；没有 origin 时按填写的所有者/仓库名补上；没有改动不会制造空提交；本地与远程分歧时停止，绝不强推。
  不是 Git 仓库的目录会询问是否改用快速上传，不会偷偷 git init。
· 发布附件：选择一个已有仓库与 tag。tag 没有对应 Release 时自动创建，标题默认等于 tag。文件按原名上传；文件夹先打成单个 .zip（例如「发布资料」→「发布资料.zip」，zip 内保留文件夹名作为顶层目录）。
  同名附件会询问「覆盖旧附件 / 自动改名 / 取消上传」，不会悄悄覆盖。

三、忽略与限制
· 内置忽略：bin/、obj/、node_modules/、.vs/、*.user、.githubup-cache/、*.githubup-tmp 与 .git。可在「设置」里追加规则（每行一条，支持 dir/、*、? 与含 / 的锚定路径，不支持 ! 取反）。
· 单文件超过 100MB：不能进入普通 Git 提交，会明确报错；需要 Git LFS 或改为 Release 附件（Release 单附件上限 2GB）。
· 疑似密钥文件名（id_rsa、id_dsa、id_ecdsa、id_ed25519、*.pem、*.key、*.p12、*.pfx、*.ppk、*.jks、*.keystore、.env）：界面开始上传前再次询问，默认不上传；通过 DSH 扩展调用时直接拒绝。
· GithubUP 自己的数据目录不能被选为上传内容；若选择的上层文件夹包含它，会自动排除。

三之二、仓库页（访问指定仓库与图形化编辑）
· 在左侧点击「仓库」，选择账号并填写所有者、仓库名与分支（留空用默认分支，也可从下拉列表切换分支），点击「访问仓库」。
  上方会显示仓库可见性、描述、默认分支与文件数量；左侧列出当前文件夹，点击目录进入、点「上一级」返回、点文件在右侧打开。
· 图形化编辑：点击「新建文件」会进入新文件编辑（路径可用 / 创建子目录）；已有 UTF-8 文本文件可直接修改；
  点击「保存并提交」或「删除文件」会通过 GitHub Contents API 生成一次提交，可填写提交说明（留空使用默认说明）。
  更新已有文件会携带它当前的 SHA；若远程在你编辑期间被他人修改，保存会因 SHA 不匹配而失败并提示刷新，不会悄悄覆盖。
  有未保存修改时切换文件/分支/新建/刷新会先询问；「放弃修改」可撤销未保存改动；「删除文件」需要确认。
  二进制文件、非 UTF-8 文本或超过约 1MB 的文件只读显示原因，不能在此编辑（可点击「在浏览器打开」查看或下载；删除仍可用）。
· 「仓库设置与删除…」可修改仓库描述、主页、公开/私人可见性与归档状态；永久删除仓库需要在弹窗中输入完整仓库名（owner/repo）并再次确认。
  修改可见性、删除仓库等需要令牌具备 Administration 写权限（经典令牌通常需要 repo 范围，删除仓库通常还需 delete_repo 范围）；权限不足时会明确提示，不会绕过 GitHub 限制。
· 在仓库中上传本地文件/文件夹：先浏览到目标文件夹（根目录也可），点击左侧「上传文件」或「上传文件夹」选择一个或多个本地条目。
  上传目标是当前仓库的当前分支的当前目录：散文件直接放在该目录下，文件夹保留自己的名字与内部结构，空文件夹生成 .gitkeep。
  一次上传的所有文件合并为一次提交（提交说明使用默认 Upload via GithubUP；提交作者沿用设置）；沿用忽略规则与单文件 100MB 限制。
  发现疑似密钥/证书文件会先询问（默认不上传）；目标位置已有同名远程文件会列出并确认是否覆盖；分支在打开仓库后被他人更新时会拒绝覆盖并提示刷新。
  上传过程中状态栏显示当前文件与进度百分比，成功后自动刷新目录并重新载入当前打开的文本文件。空仓库（尚无任何提交）请先在「上传」页用快速上传推送第一次提交。

三之三、Releases 页（查看、修改、删除与上传附件）
· 在左侧点击「Releases」，填写账号、所有者与仓库名后点击「加载 Releases」，左侧列出该仓库的 Release（含草稿/预发布标记与附件数量）。
· 点击某个 Release 可在右侧修改 tag、标题、正文（Markdown）、草稿与预发布标记并保存；「新建 Release」可创建新的 Release。
· 「删除 Release」会移除该 Release 及其附件记录（不删除 git tag）；在附件列表中可逐个「删除」附件；删除操作都需确认。
· 上传附件：先选中一个已有的 Release，点击「上传附件到此 Release →」，程序会跳到「上传」页的「发布附件」模式并填入仓库与 tag；
  选择文件/文件夹后点击「开始上传」即可。上传文件走与「发布附件」完全相同的流程（文件夹自动打成一个 zip、同名附件询问覆盖或自动改名等）。

四、数据存放在哪
程序文件：安装目录（默认 %LocalAppData%\Programs\GithubUP），绿色版为解压目录。
本机数据：%AppData%\GithubUP\
  accounts.bin    DPAPI 加密的账号与令牌
  settings.json   非秘密设置
  history.json    最近 20 个上传目标
  link.secret     本机配对口令（仅当前用户可读）
  extension.json  扩展自己的配置（exe 路径、回环端口、配对信息）
  server.json     本机回环当前监听状态
  logs\           按天的脱敏日志 uploader-日期.log
  work\           快速上传临时副本、Release 临时打包目录
卸载时会连同 %AppData%\GithubUP 一起删除。卸载不会删除你的项目文件夹、你系统上原有的 Git、已上传到 GitHub 的内容或共享运行库文件夹。
绿色版：在「关于与协议」页可以删除本机账号数据并打开绿色目录，再手工删除解压目录。

五、连接 DeepSeek Harness（可选扩展 Dsh-GitHub-UP 0.3.0）
安装 GithubUP 时不会启用扩展。要启用，请打开 GithubUP →「连接」页 →「启用扩展」。
启用后请新开一个 DeepSeek Harness 会话，即可使用工具 github_up。它调用即执行，不再二次确认，默认新建公开仓库，只有显式指定 private 才是私人。
除原有的 mode=quick/sync/release 上传外，0.3.0 还支持通过 action 访问/修改/删除仓库、读写删文件、上传本地文件/文件夹到仓库、管理分支与 Releases：
  repo.get、repo.update、repo.delete(confirm=true)、repo.upload、file.read、file.write、file.delete、branch.create、branch.delete、
  release.list、release.create、release.update、release.delete(confirm=true)、release.delete_asset(confirm=true)。
所有操作都由本机 GithubUP 执行，权限不足时会返回 GitHub 的原因；删除仓库/Release/附件必须显式传 confirm=true。
扩展不保存、不读取 GitHub Token，也不自己执行 git 或调用 GitHub API；所有上传由本机 GithubUP 执行。
详细说明见「连接」页与扩展文件夹里的 docs\DETAIL.md。

六、卸载
开始菜单「卸载 GithubUP」或系统「应用和功能」。卸载程序会删除程序文件、内置 Git 副本、扩展文件、开始菜单项、当前用户卸载注册表项、Dsh-GitHub-UP 的登记、安装时加入的用户 PATH 段与 GITHUBUP_GIT_PATH，以及 %AppData%\GithubUP 中的账号、令牌、日志、配对口令与临时副本；不保留账号，不能恢复。

七、许可证与作者
开发者：ManYi（LuLu）　邮箱：womanyi2023@outlook.com　许可证：GPL-3.0-or-later。
详见 docs\用户协议.txt、docs\免责声明.txt、docs\LICENSE.txt、docs\第三方声明.txt、docs\CHANGELOG.md。
