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
  '把本机文件、文件夹或两者混合直接上传到 GitHub，实际执行由本机 GithubUP 完成。',
  '调用即上传，不会在工具内部再次确认。',
  'mode=quick：提交到指定分支；仓库不存在时创建，省略 visibility 时为公开仓库（public），只有显式写 private 才是私人。',
  'mode=sync：在本地已有的 Git 仓库里提交并 push；分支分歧时停止，绝不强推。',
  'mode=release：把文件作为 Release 附件上传；文件夹会先打包成单个 .zip 再上传。',
  '路径必须由这次调用给出；不支持、也不允许强推。',
  '路径不存在、没有可上传内容、没有可用账号、单文件超过 100MB、命中疑似密钥文件名（如 id_rsa、*.pem）或将要强推时，会直接失败并返回原因。',
  'GitHub Token 只在 GithubUP 里，不在工具参数里，也不要向本工具提供令牌。',
].join('')

const PARAMETERS = {
  type: 'object',
  properties: {
    mode: {
      type: 'string',
      enum: ['quick', 'sync', 'release'],
      description: 'quick=快速上传（提交到指定仓库分支）；sync=仓库同步（提交并 push 已有本地 Git 仓库）；release=发布 Release 附件。',
    },
    paths: {
      type: 'array',
      items: { type: 'string' },
      description: '一个或多个本机绝对路径，文件或文件夹均可，支持中文路径。quick/release 可混合多选；sync 只接受一个本地 Git 仓库目录。',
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
      description: '省略或 public：新建仓库公开（默认）。只有显式写 private 时才创建仅自己和被邀请者可见的私人仓库。已存在的仓库沿用其现有可见性。',
    },
  },
  required: ['mode', 'paths', 'owner', 'repo'],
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

function validateArgs(args) {
  if (!args || typeof args !== 'object') return '缺少参数。'
  if (!['quick', 'sync', 'release'].includes(args.mode)) return 'mode 必须是 quick、sync 或 release。'
  if (!Array.isArray(args.paths) || args.paths.length === 0 || args.paths.some((p) => typeof p !== 'string' || p.trim() === '')) return 'paths 必须是一个或多个本机绝对路径。'
  if (typeof args.owner !== 'string' || args.owner.trim() === '') return '缺少 owner（GitHub 登录名或组织名）。'
  if (typeof args.repo !== 'string' || args.repo.trim() === '') return '缺少 repo（仓库名）。'
  if (args.visibility !== undefined && args.visibility !== 'public' && args.visibility !== 'private') return 'visibility 只能是 public 或 private，省略时为公开。'
  return null
}

async function execute(args, exec) {
  const invalid = validateArgs(args)
  if (invalid) return fail('invalid_args', invalid)

  const config = await readConfig()
  if (!config) {
    return fail('not_configured', 'Dsh-GitHub-UP 尚未配对。请打开 GithubUP，在「连接」页点击「启用扩展」后再试。')
  }

  const base = `http://127.0.0.1:${config.port}`
  const running = await ensureRunning(config, base)
  if (!running.ok) return fail('app_not_running', running.error)

  const headers = { 'X-GithubUP-Secret': config.secret, 'Content-Type': 'application/json' }
  const body = { mode: args.mode, paths: args.paths, owner: args.owner.trim(), repo: args.repo.trim() }
  if (typeof args.branch === 'string' && args.branch.trim() !== '') body.branch = args.branch.trim()
  if (typeof args.tag === 'string' && args.tag.trim() !== '') body.tag = args.tag.trim()
  if (typeof args.message === 'string' && args.message.trim() !== '') body.message = args.message.trim()
  if (args.visibility === 'private') body.visibility = 'private'
  else if (args.visibility === 'public') body.visibility = 'public'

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
