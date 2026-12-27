/**
 * Dsh-GitHub-UP — DeepSeek Harness 扩展（Host 侧，零依赖 ESM）。
 *
 * 只做一件事：向当前代理注册工具 github_up，把「传什么、传到哪」交给正在本机运行的 GithubUP。
 *  - 不保存 GitHub Token，也不读取它；
 *  - 不执行 git，不调用 GitHub API；
 *  - 调用即上传，不再二次询问；省略 visibility 时由 GithubUP 创建公开仓库；
 *  - 扩展自己的配置（GithubUP.exe 路径、回环端口、配对口令）由 GithubUP 的「连接」页写入
 *    %AppData%\GithubUP\extension.json，本插件每次调用时读取。
 *
 * 作者：ManYi（LuLu） <womanyi2023@outlook.com>
 * 许可证：GPL-3.0-or-later
 */

import { spawn } from 'node:child_process'
import { readFile } from 'node:fs/promises'
import { homedir } from 'node:os'
import { join } from 'node:path'

export const name = 'dsh-github-up'
export const inject = ['tools']

const DESCRIPTION = [
  'GithubUP 统一工具：既能上传本机文件/文件夹，也能访问、浏览、编辑指定 GitHub 仓库，管理分支与 Release；全部由本机 GithubUP 执行。调用即执行，不会在工具内部再次确认。',
  '一、上传（省略 action 或 action=upload）：mode=quick 提交到指定分支，仓库不存在时创建（省略 visibility 或 public 为公开，显式 private 才是私人）；mode=sync 在本地已有 Git 仓库里提交并 push（分歧时停止，绝不强推）；mode=release 把文件作为 Release 附件上传，文件夹默认先打成一个 .zip，设置 mergeFolders=false 改为非合并传输——文件夹内每个文件作为独立附件上传，附件名用 __ 表示目录层级（如 发布包__bin__app.exe）；Release 附件超过 2GB 时自动用内置 7-Zip 打成每卷上限 2000MB（2000 MiB）的仅存储（-mx=0）7z 分卷 原附件名.7z.001、.002… 再逐个上传，同名冲突时整组一起改名或覆盖，tag 没有 Release 时自动创建。paths 必须是本机绝对路径，文件/文件夹/混合均可，sync 只接受一个 Git 仓库目录。quick/sync 遇到超过 100 MiB（至 2GB）的文件会在 GithubUP 设置允许时自动使用 Git LFS（占用账号 LFS 额度）；repo.upload 同样支持 Git LFS。',
  '二、访问与编辑仓库（action 指定，调用即生效）：repo.get 访问仓库并返回仓库信息、分支列表与文件树；repo.update 修改 description/homepage/visibility(public|private)/archived；repo.delete 删除整个仓库（必须 confirm=true，不可恢复）；repo.upload 把本机文件/文件夹（paths）一次提交上传到指定分支的目标目录 path（空为根目录；文件夹保留自己的名字，空目录生成 .gitkeep，整次上传只有一个提交；超过 100 MiB 的文件 ≤2GB 时自动走 Git LFS 上传对象并提交指针文件与 .gitattributes，需账号 LFS 额度；覆盖同名远程文件前请先用 repo.get 核对）；file.read 读取文件；file.write 新建或更新 UTF-8 文本文件（新建省略 sha，更新必须传当前 sha；content 为完整新内容；可用 branch 指定分支，默认仓库默认分支）；file.delete 删除文件（需要 path、sha、branch 可选）；branch.create 从 from 分支（默认默认分支）创建 branch；branch.delete 删除非默认分支。',
  '三、Release 管理：release.list 列出 Releases 与附件；release.create 新建（tag、name、body、draft、prerelease）；release.update 修改（releaseId 必填，可改 tag/name/body/draft/prerelease）；release.delete 删除 Release（releaseId 且 confirm=true；不会删除 git tag）；release.delete_asset 删除单个附件（assetId 且 confirm=true）；上传附件用 mode=release。',
  '限制：不允许强推；普通 Git 与 Git LFS 上传拒绝单文件超过 100 MiB（104,857,600 字节，恰好 100 MiB 允许），超过 100 MiB 至 2GB 在开启 Git LFS 时自动走 LFS（需账号 LFS 额度，额度不足会明确失败），超过 2GB 请改用 Release；Release 附件超过 2GB 自动转为每卷 2000MB 的仅存储 7z 分卷上传（仅存储不减小总大小，还原需要 7-Zip 或兼容工具）；疑似密钥文件名会被拒绝或需确认；图形编辑只支持 UTF-8 文本且单文件约 1MB 以内。仓库页下载文件/文件夹请在 GithubUP 图形界面操作。GitHub 管理/删除类操作需要令牌具备相应权限（如 Administration 写权限或 delete_repo 范围），权限不足会原样返回原因。',
  'GitHub Token 只在 GithubUP 里，不在工具参数里，也不要向本工具提供令牌。',
].join('')

const PARAMETERS = {
  type: 'object',
  properties: {
    action: {
      type: 'string',
      enum: ['upload', 'repo.get', 'repo.update', 'repo.delete', 'repo.upload', 'file.read', 'file.write', 'file.delete', 'branch.create', 'branch.delete', 'release.list', 'release.create', 'release.update', 'release.delete', 'release.delete_asset'],
      description: '省略或 upload：按 mode 上传/同步/发布附件。repo.get 访问仓库；repo.update 修改仓库设置；repo.delete 删除仓库（confirm=true）；repo.upload 把本机文件/文件夹上传到指定分支的目录；file.read/file.write/file.delete 读写删文件；branch.create/branch.delete 管理分支；release.list/create/update/delete/delete_asset 管理 Releases。',
    },
    mode: {
      type: 'string',
      enum: ['quick', 'sync', 'release'],
      description: 'quick=快速上传（提交到指定仓库分支）；sync=仓库同步（提交并 push 已有本地 Git 仓库）；release=发布 Release 附件。',
    },
    paths: {
      type: 'array',
      items: { type: 'string' },
      description: '一个或多个本机绝对路径，文件或文件夹均可，支持中文路径。mode=quick/release 可混合多选；mode=sync 只接受一个本地 Git 仓库目录；action=repo.upload 时为一个或多个要上传到仓库的文件/文件夹（文件夹保留自己的名字，忽略规则同样生效；超过 100 MiB 的文件在启用 Git LFS 时最高 2GB，否则拒绝）。',
    },
    owner: {
      type: 'string',
      description: 'GitHub 所有者：你的登录名或组织名。',
    },
    repo: {
      type: 'string',
      description: '仓库名（字母、数字、点、下划线、连字符）。quick 时不存在会创建。',
    },
    branch: {
      type: 'string',
      description: 'quick/sync 的目标分支。quick 留空用 main；sync 留空用当前分支。release 不需要。',
    },
    tag: {
      type: 'string',
      description: 'release 模式的 tag；没有对应 Release 时会创建（标题等于 tag）。其他模式不需要。',
    },
    message: {
      type: 'string',
      description: '提交说明；留空使用 Upload via GithubUP。release 模式不需要。',
    },
    visibility: {
      type: 'string',
      enum: ['public', 'private'],
      description: '上传时：省略或 public 为公开（默认），显式 private 才创建私人仓库。repo.update 时：public/private 修改已存在仓库的可见性（需要管理员令牌权限）。',
    },
    path: { type: 'string', description: 'file.read/file.write/file.delete 的仓库内相对路径，如 docs/说明.md（正斜杠）；repo.upload 时表示上传到哪个目标目录（留空为根目录，如 docs）。' },
    content: { type: 'string', description: 'file.write 的完整 UTF-8 文本内容；空字符串表示清空文件。' },
    sha: { type: 'string', description: 'file.write 更新已有文件、file.delete 删除文件所需的当前文件 blob SHA（先 file.read 或 repo.get 获取）。新建文件不要传 sha。' },
    from: { type: 'string', description: 'branch.create 的来源分支；留空用仓库默认分支的最新提交。' },
    name: { type: 'string', description: 'release.create / release.update 的 Release 标题；create 留空等于 tag。' },
    body: { type: 'string', description: 'release.create / release.update 的 Release 说明正文（Markdown）。' },
    description: { type: 'string', description: 'repo.update 的仓库描述；传空字符串可清空。' },
    homepage: { type: 'string', description: 'repo.update 的仓库主页地址；传空字符串可清空。' },
    archived: { type: 'boolean', description: 'repo.update 是否归档/取消归档仓库。' },
    draft: { type: 'boolean', description: 'release.create / release.update 是否草稿。' },
    prerelease: { type: 'boolean', description: 'release.create / release.update 是否预发布。' },
    mergeFolders: { type: 'boolean', description: 'mode=release 专用：省略或 true 时把文件夹合并为单个 .zip 附件；false 为非合并传输，文件夹内每个文件作为独立附件上传（附件名用 __ 表示目录层级）。' },
    releaseId: { type: 'number', description: 'release.update / release.delete 的 Release 数字编号（release.list 返回）。' },
    assetId: { type: 'number', description: 'release.delete_asset 的附件数字编号（release.list 返回）。' },
    confirm: { type: 'boolean', description: 'repo.delete、release.delete、release.delete_asset 必须显式传 true，表示已确认这是不可恢复的删除操作。' },
    accountId: { type: 'string', description: '可选：使用哪个已保存的 GithubUP 账号；省略用默认账号。' },
  },
  required: ['owner', 'repo'],
}

const OUTPUT_SCHEMA = {
  type: 'object',
  additionalProperties: false,
  properties: {
    ok: { type: 'boolean' },
    message: { type: 'string' },
    mode: { type: 'string' },
    owner: { type: 'string' },
    repo: { type: 'string' },
    visibility: { type: 'string' },
    repoUrl: { type: 'string' },
    commitUrl: { type: 'string' },
    releaseUrl: { type: 'string' },
    branch: { type: 'string' },
    tag: { type: 'string' },
    uploadedPaths: { type: 'number' },
    ignoredCount: { type: 'number' },
    assets: { type: 'array', items: { type: 'string' } },
    nothingToCommit: { type: 'boolean' },
    errorCode: { type: 'string' },
    logTail: { type: 'array', items: { type: 'string' } },
    action: { type: 'string' },
    accountId: { type: 'string' },
    repository: { type: 'object' },
    branches: { type: 'array', items: { type: 'object' } },
    files: { type: 'array', items: { type: 'object' } },
    truncated: { type: 'boolean' },
    empty: { type: 'boolean' },
    file: { type: 'object' },
    commit: { type: 'object' },
    newBranch: { type: 'object' },
    releases: { type: 'array', items: { type: 'object' } },
    release: { type: 'object' },
    deleted: { type: 'string' },
    releaseId: { type: 'number' },
    assetId: { type: 'number' },
  },
}

function configPath() {
  const dataDir = process.env.GITHUBUP_DATA_DIR && process.env.GITHUBUP_DATA_DIR.trim() !== ''
    ? process.env.GITHUBUP_DATA_DIR.trim()
    : join(process.env.APPDATA && process.env.APPDATA.trim() !== '' ? process.env.APPDATA : join(homedir(), 'AppData', 'Roaming'), 'GithubUP')
  return join(dataDir, 'extension.json')
}

async function readConfig() {
  try {
    const raw = await readFile(configPath(), 'utf8')
    const parsed = JSON.parse(raw)
    if (typeof parsed.exePath !== 'string' || typeof parsed.port !== 'number' || typeof parsed.secret !== 'string') return null
    if (parsed.secret.length < 16 || !Number.isInteger(parsed.port) || parsed.port <= 0 || parsed.port > 65535) return null
    return parsed
  } catch {
    return null
  }
}

function render(_args, value) {
  if (value.action && value.ok === true) {
    return [{ type: 'text', text: JSON.stringify(value, null, 2) }]
  }
  const lines = [value.message || (value.ok ? '上传成功。' : '上传失败。')]
  if (value.repoUrl) lines.push(`仓库：${value.repoUrl}`)
  if (value.commitUrl) lines.push(`提交：${value.commitUrl}`)
  if (value.releaseUrl) lines.push(`Release：${value.releaseUrl}`)
  if (value.owner) lines.push(`目标：${value.owner}/${value.repo}${value.branch ? ` @ ${value.branch}` : value.tag ? ` @ ${value.tag}` : ''}（${value.visibility === 'private' ? '私人' : '公开'}）`)
  if (typeof value.uploadedPaths === 'number') lines.push(`上传路径：${value.uploadedPaths} 个；忽略：${value.ignoredCount ?? 0} 个`)
  if (Array.isArray(value.assets) && value.assets.length > 0) lines.push(`附件：${value.assets.join('、')}`)
  if (Array.isArray(value.logTail) && value.logTail.length > 0) {
    lines.push('日志尾部（已脱敏）：')
    lines.push(...value.logTail.slice(-12))
  }
  return [{ type: 'text', text: lines.join('\n') }]
}

function fail(errorCode, message, extra = {}) {
  return { ok: false, errorCode, message, ...extra }
}

function sleep(ms, signal) {
  return new Promise((resolve) => {
    if (signal?.aborted) { resolve(); return }
    const timer = setTimeout(done, ms)
    function done() { clearTimeout(timer); signal?.removeEventListener('abort', done); resolve() }
    signal?.addEventListener('abort', done, { once: true })
  })
}

function withTimeout(ms, outer) {
  const timeout = AbortSignal.timeout(ms)
  if (!outer) return timeout
  try { return AbortSignal.any([outer, timeout]) } catch { return timeout }
}

async function health(base, timeoutMs = 1500) {
  try {
    const res = await fetch(`${base}/health`, { signal: AbortSignal.timeout(timeoutMs) })
    if (!res.ok) return null
    const data = await res.json()
    return data && data.ok === true ? data : null
  } catch {
    return null
  }
}

function launchApp(exePath) {
  return new Promise((resolve) => {
    try {
      const child = spawn(exePath, [], { detached: true, stdio: 'ignore', windowsHide: false })
      child.once('error', (error) => resolve({ ok: false, error: String(error.message || error) }))
      child.once('spawn', () => { child.unref(); resolve({ ok: true }) })
    } catch (error) {
      resolve({ ok: false, error: String(error.message || error) })
    }
  })
}

async function ensureRunning(config, base) {
  if (await health(base)) return { ok: true }
  const launched = await launchApp(config.exePath)
  if (!launched.ok) return { ok: false, error: `无法启动本机 GithubUP（${config.exePath}）：${launched.error}` }
  const deadline = Date.now() + 30000
  while (Date.now() < deadline) {
    await sleep(400)
    if (await health(base)) return { ok: true }
  }
  return { ok: false, error: '已尝试启动本机 GithubUP，但 30 秒内没有等到它开始监听。请手动打开 GithubUP 检查端口，或在「连接」页重新启用扩展。' }
}

const OPS_ACTIONS = ['repo.get', 'repo.update', 'repo.delete', 'repo.upload', 'file.read', 'file.write', 'file.delete', 'branch.create', 'branch.delete', 'release.list', 'release.create', 'release.update', 'release.delete', 'release.delete_asset']

function validateArgs(args) {
  if (!args || typeof args !== 'object') return '缺少参数。'
  if (typeof args.owner !== 'string' || args.owner.trim() === '') return '缺少 owner（GitHub 登录名或组织名）。'
  if (typeof args.repo !== 'string' || args.repo.trim() === '') return '缺少 repo（仓库名）。'
  if (args.action !== undefined && typeof args.action !== 'string') return 'action 必须是字符串。'
  const action = typeof args.action === 'string' && args.action.trim() !== '' ? args.action.trim().toLowerCase() : 'upload'
  if (action !== 'upload' && !OPS_ACTIONS.includes(action)) return `未知的 action：${args.action}。`
  if (args.visibility !== undefined && args.visibility !== 'public' && args.visibility !== 'private') return 'visibility 只能是 public 或 private。'
  if (action === 'upload') {
    if (!['quick', 'sync', 'release'].includes(args.mode)) return '上传时 mode 必须是 quick、sync 或 release。'
    if (!Array.isArray(args.paths) || args.paths.length === 0 || args.paths.some((p) => typeof p !== 'string' || p.trim() === '')) return '上传时 paths 必须是一个或多个本机绝对路径。'
    if (args.mergeFolders !== undefined && typeof args.mergeFolders !== 'boolean') return 'mergeFolders 必须是布尔值（true=文件夹合并为 zip，false=非合并逐个文件上传）。'
    return null
  }
  if (action === 'file.read' || action === 'file.write' || action === 'file.delete') {
    if (typeof args.path !== 'string' || args.path.trim() === '') return `${action} 需要 path（仓库内相对路径）。`
  }
  if (action === 'file.write' && typeof args.content !== 'string') return 'file.write 需要 content 字符串（完整的新内容）。'
  if (action === 'repo.upload' && (!Array.isArray(args.paths) || args.paths.length === 0 || args.paths.some((p) => typeof p !== 'string' || p.trim() === ''))) return 'repo.upload 需要 paths（一个或多个本机文件/文件夹绝对路径）。'
  if (action === 'file.delete' && (typeof args.sha !== 'string' || args.sha.trim() === '')) return 'file.delete 需要 sha（当前文件 SHA，可先用 file.read 获取）。'
  if (action === 'branch.create' || action === 'branch.delete') {
    if (typeof args.branch !== 'string' || args.branch.trim() === '') return `${action} 需要 branch。`
  }
  if (action === 'release.create' && (typeof args.tag !== 'string' || args.tag.trim() === '')) return 'release.create 需要 tag。'
  if ((action === 'release.update' || action === 'release.delete') && !Number.isFinite(args.releaseId)) return `${action} 需要 releaseId（数字）。`
  if (action === 'release.delete_asset' && !Number.isFinite(args.assetId)) return 'release.delete_asset 需要 assetId（数字）。'
  if ((action === 'repo.delete' || action === 'release.delete' || action === 'release.delete_asset') && args.confirm !== true) return `${action} 是不可恢复的删除操作，需要显式传入 confirm=true。`
  return null
}

function buildOperationBody(args, action) {
  const body = { action, owner: args.owner.trim(), repo: args.repo.trim() }
  for (const key of ['accountId', 'branch', 'from', 'path', 'sha', 'message', 'tag', 'name', 'body', 'description', 'homepage', 'visibility']) {
    if (typeof args[key] === 'string') body[key] = args[key]
  }
  if (typeof args.content === 'string') body.content = args.content
  if (Array.isArray(args.paths)) body.paths = args.paths
  for (const key of ['draft', 'prerelease', 'archived', 'confirm']) {
    if (typeof args[key] === 'boolean') body[key] = args[key]
  }
  if (Number.isFinite(args.releaseId)) body.releaseId = args.releaseId
  if (Number.isFinite(args.assetId)) body.assetId = args.assetId
  return body
}

async function executeOperation(args, action, base, headers, exec) {
  let res
  try {
    res = await fetch(`${base}/v1/ops`, {
      method: 'POST', headers, body: JSON.stringify(buildOperationBody(args, action)),
      signal: withTimeout(90000, exec?.signal),
    })
  } catch (error) {
    if (exec?.signal?.aborted) return fail('cancelled', '操作已取消（如果请求已经到达 GithubUP，实际结果以本机日志为准）。')
    return fail('connection_failed', `无法连接本机 GithubUP：${error?.message || error}。操作未确认执行。`)
  }
  const data = await res.json().catch(() => null)
  if (!res.ok || !data || data.ok !== true) {
    const error = data?.error
    return fail(error?.code || `http_${res.status}`, error?.message || `GithubUP 拒绝了操作（HTTP ${res.status}）。`)
  }
  return data
}

async function execute(args, exec) {
  const invalid = validateArgs(args)
  if (invalid) return fail('invalid_args', invalid)
  const action = typeof args.action === 'string' && args.action.trim() !== '' ? args.action.trim().toLowerCase() : 'upload'

  const config = await readConfig()
  if (!config) {
    return fail('not_configured', 'Dsh-GitHub-UP 尚未配对。请打开 GithubUP，在「连接」页点击「启用扩展」后再试。')
  }

  const base = `http://127.0.0.1:${config.port}`
  const running = await ensureRunning(config, base)
  if (!running.ok) return fail('app_not_running', running.error)

  const headers = { 'X-GithubUP-Secret': config.secret, 'Content-Type': 'application/json' }
  if (action !== 'upload') return executeOperation(args, action, base, headers, exec)
  const body = { mode: args.mode, paths: args.paths, owner: args.owner.trim(), repo: args.repo.trim() }
  if (typeof args.branch === 'string' && args.branch.trim() !== '') body.branch = args.branch.trim()
  if (typeof args.tag === 'string' && args.tag.trim() !== '') body.tag = args.tag.trim()
  if (typeof args.message === 'string' && args.message.trim() !== '') body.message = args.message.trim()
  if (args.visibility === 'private') body.visibility = 'private'
  else if (args.visibility === 'public') body.visibility = 'public'
  if (typeof args.mergeFolders === 'boolean') body.mergeFolders = args.mergeFolders

  let taskId
  try {
    const res = await fetch(`${base}/v1/tasks`, {
      method: 'POST', headers, body: JSON.stringify(body),
      signal: withTimeout(40000, exec?.signal),
    })
    const data = await res.json().catch(() => null)
    if (!res.ok || !data || data.ok !== true || typeof data.taskId !== 'string') {
      const error = data?.error
      return fail(error?.code || `http_${res.status}`, error?.message || `GithubUP 拒绝了任务（HTTP ${res.status}）。`)
    }
    taskId = data.taskId
  } catch (error) {
    if (exec?.signal?.aborted) return fail('cancelled', '已取消：还没有创建上传任务。')
    return fail('connection_failed', `无法把任务交给本机 GithubUP：${error?.message || error}。没有任何内容被上传。`)
  }

  let consecutiveErrors = 0
  let cancelledSent = false
  for (;;) {
    if (exec?.signal?.aborted) {
      if (!cancelledSent) {
        cancelledSent = true
        try { await fetch(`${base}/v1/tasks/${encodeURIComponent(taskId)}/cancel`, { method: 'POST', headers: { 'X-GithubUP-Secret': config.secret }, signal: AbortSignal.timeout(3000) }) } catch {}
      }
      return fail('cancelled', '上传已取消，已通知本机 GithubUP 停止任务。可到 GithubUP 的「进度与日志」确认最终状态。')
    }

    let data
    try {
      const res = await fetch(`${base}/v1/tasks/${encodeURIComponent(taskId)}`, { headers: { 'X-GithubUP-Secret': config.secret }, signal: AbortSignal.timeout(6000) })
      if (res.status === 401) return fail('unauthorized', '本机配对口令已失效。请到 GithubUP 的「连接」页重新启用扩展。')
      if (!res.ok) {
        consecutiveErrors++
      } else {
        data = await res.json()
        consecutiveErrors = 0
      }
    } catch {
      consecutiveErrors++
    }

    if (consecutiveErrors >= 5) {
      return fail('connection_lost', `与 GithubUP 的连接中断，任务 ${taskId} 的最终状态未知（不代表成功）。请打开 GithubUP 的「进度与日志」查看。`)
    }

    if (data) {
      if (data.status === 'succeeded') {
        const r = data.result || {}
        const out = {
          ok: true,
          mode: r.mode || data.mode,
          owner: data.owner,
          repo: data.repo,
          visibility: r.visibility === 'private' ? 'private' : 'public',
          uploadedPaths: typeof r.uploadedPaths === 'number' ? r.uploadedPaths : 0,
          ignoredCount: typeof r.ignoredCount === 'number' ? r.ignoredCount : 0,
          message: r.message || '上传成功。',
        }
        if (r.repoUrl) out.repoUrl = r.repoUrl
        if (r.commitUrl) out.commitUrl = r.commitUrl
        if (r.releaseUrl) out.releaseUrl = r.releaseUrl
        if (r.branch) out.branch = r.branch
        if (r.tag) out.tag = r.tag
        if (Array.isArray(r.assets) && r.assets.length > 0) out.assets = r.assets.filter((x) => typeof x === 'string')
        if (r.nothingToCommit === true) out.nothingToCommit = true
        return out
      }
      if (data.status === 'failed') {
        const error = data.error || {}
        const logTail = await fetchLogTail(base, config.secret, taskId)
        return fail(error.code || 'failed', error.message || '上传失败。', logTail.length > 0 ? { logTail } : {})
      }
      if (data.status === 'cancelled') {
        return fail('cancelled', '上传已取消，没有把半截状态当作成功。')
      }
    }

    await sleep(400, exec?.signal)
  }
}

async function fetchLogTail(base, secret, taskId, tail = 25) {
  try {
    const res = await fetch(`${base}/v1/tasks/${encodeURIComponent(taskId)}/log?tail=${tail}`, { headers: { 'X-GithubUP-Secret': secret }, signal: AbortSignal.timeout(5000) })
    if (!res.ok) return []
    const data = await res.json()
    return Array.isArray(data.lines) ? data.lines.filter((l) => typeof l === 'string').slice(-tail) : []
  } catch {
    return []
  }
}

export function apply(ctx) {
  const tool = {
    name: 'github_up',
    description: DESCRIPTION,
    parameters: PARAMETERS,
    output: { schema: OUTPUT_SCHEMA, render },
    host: 'independent',
    execute,
  }
  ctx.effect(() => ctx.tools.register(tool), 'dsh-github-up')
}
