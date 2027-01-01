// DeepSeek Harness Desktop host plugin. No client component or approval handler.
import { createHmac, randomBytes } from 'node:crypto'
import net from 'node:net'

export const name = 'ukadesk-agent-events'
export const inject = ['sessions', 'agents', 'subagents', 'typertGateway']

const channel = String.raw`\\.\pipe\UkaDesk.AgentEvents.v1`
const allowed = new Set(['ready','started','waiting_approval','waiting_input','resumed','completed','failed','cancelled','unknown'])
const nonce = () => randomBytes(16).toString('hex')

// Only one short-lived write at a time. Back pressure and an absent pet must
// never delay a harness event or create an unbounded retry queue.
function transport() {
  const queue = []
  const retries = new Set()
  const latest = new Map()
  let current, stopped = false
  function pump() {
    if (stopped || current || !queue.length) return
    const item = queue.shift()
    let socket, timeout, done = false, connected = false
    function finish() {
      if (done) return
      done = true
      clearTimeout(timeout)
      socket?.destroy()
      current = undefined
      if (!stopped && !connected && item.tries < 2 && latest.get(item.turn) === item) {
        const retry = setTimeout(() => {
          retries.delete(retry)
          if (stopped || latest.get(item.turn) !== item) return
          item.tries++
          queue.push(item)
          pump()
        }, item.tries ? 2400 : 750)
        retry.unref()
        retries.add(retry)
      } else if (latest.get(item.turn) === item) latest.delete(item.turn)
      if (!stopped) setImmediate(pump).unref()
    }
    current = finish
    try {
      socket = net.createConnection({ path: channel })
      socket.unref()
      timeout = setTimeout(finish, 350)
      timeout.unref()
      socket.once('error', finish)
      socket.once('close', finish)
      socket.once('connect', () => {
        if (done) return
        connected = true
        try { socket.end(item.line, 'utf8', finish) } catch { finish() }
      })
    } catch { finish() }
  }
  return {
    send(session, turn, state) {
      if (stopped || !allowed.has(state)) return
      if (latest.size >= 128 && !latest.has(turn)) return
      const line = JSON.stringify({ v:1, source:'dsh', session, turn, state, at:Date.now() }) + '\n'
      const item = { line, turn, tries:0 }
      latest.set(turn, item)
      if (queue.length >= 128) {
        const first = queue.shift()
        if (latest.get(first.turn) === first) latest.delete(first.turn)
      }
      queue.push(item)
      pump()
    },
    close() {
      stopped = true
      for (const retry of retries) clearTimeout(retry)
      retries.clear()
      latest.clear()
      queue.length = 0
      current?.()
    }
  }
}

function terminal(reason) {
  switch (reason) {
    case 'completed': return 'completed'
    case 'aborted': return 'cancelled'
    case 'blocked': case 'max-tokens': case 'error': return 'failed'
    default: return 'unknown'
  }
}

export function apply(ctx) {
  const wire = transport()
  const key = randomBytes(32)
  const roots = new Map()
  const instance = nonce(), pulse = nonce()
  const send = (task, state) => wire.send(task.session, task.turn, state)
  const ready = () => wire.send(instance, pulse, 'ready')
  function begin(id, turn) {
    let task = roots.get(id)
    if (!task) {
      const session = createHmac('sha256',key).update(id).digest('hex').slice(0,32)
      task = { session, turn:nonce(), number:turn, waiting:null, heartbeat:0, outcome:null, idleSince:0 }
      roots.set(id, task)
      send(task,'started')
    }
    if (turn !== undefined) task.number = turn
    return task
  }
  function rootOf(agent) {
    if (!agent) return
    try {
      const root = ctx.subagents.rootOf(agent)
      if (root && typeof root.id === 'string') return root.id
    } catch { /* A disposed or unmanaged child cannot be resolved safely. */ }
  }
  function boundary(session,event) {
    if (event.type !== 'turn/start' && event.type !== 'turn/end') return
    const id = session.id
    if (typeof id !== 'string' || rootOf(ctx.agents.get(id)) !== id) return
    const turn = event.data.turn
    if (event.type === 'turn/start') {
      const task = begin(id, turn)
      // A child's result or queued input can wake the root immediately. Keep
      // the same activity until this tree actually settles.
      task.outcome = null
      task.idleSince = 0
      return
    }
    const task = roots.get(id)
    if (task && (task.number === undefined || task.number === turn)) {
      task.outcome = terminal(event.data.reason?.kind)
    }
  }
  function sample() {
    const active = new Set(), waiting = new Map()
    for (const agent of ctx.agents.list()) {
      if (agent.status !== 'running') continue
      const root = rootOf(agent)
      if (root === undefined) continue
      active.add(root)
      // Also catches installation/reload in the middle of an existing turn.
      if (root === agent.id) begin(root)
    }
    // Metadata only. Never install a waterfall handler or ask for a decision.
    for (const { agentId,event } of ctx.typertGateway.getPendingRemoteEvents()) {
      if (event !== 'approval/request' && event !== 'user-questions/request') continue
      const root = rootOf(ctx.agents.get(agentId))
      if (root === undefined) continue
      if (event === 'approval/request') waiting.set(root,'waiting_approval')
      else if (!waiting.has(root)) waiting.set(root,'waiting_input')
      begin(root)
    }
    const now = Date.now()
    for (const [id,task] of roots) {
      const need = waiting.get(id)
      if (need) {
        if (need !== task.waiting || now-task.heartbeat >= 5000 || now < task.heartbeat) {
          send(task,need)
          task.heartbeat = now
          task.waiting = need
        }
        task.idleSince = 0
        continue
      }
      if (task.waiting) {
        task.waiting = null
        if (!task.outcome || active.has(id)) send(task,'resumed')
      }
      if (active.has(id)) { task.idleSince = 0; continue }
      // Idle alone is not evidence of success. A disappearing root without an
      // observed end is ambiguous and must never be called completed.
      if (!task.idleSince || now < task.idleSince) task.idleSince = now
      if (now-task.idleSince < (task.outcome ? 500 : 2500)) continue
      send(task,task.outcome ?? 'unknown')
      roots.delete(id)
    }
  }
  const poll = () => { try { sample() } catch { /* Host is changing generation. */ } }
  ctx.effect(() => {
    const tick = setInterval(poll,500)
    const presence = setInterval(ready,45000)
    tick.unref(); presence.unref()
    return () => {
      clearInterval(tick); clearInterval(presence)
      roots.clear()
      key.fill(0)
      wire.close()
    }
  })
  ctx.on('session/event',(session,event) => {
    try { boundary(session,event) } catch { /* Do not interrupt the agent. */ }
  },{global:true})
  ready()
  poll()
}
