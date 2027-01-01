// Official local command hooks and app-server notifications. No network,
// credentials, transcript or app configuration access. No approval responses.
import { createHash } from 'node:crypto';
import { createConnection } from 'node:net';
import { pathToFileURL } from 'node:url';

const destination = '\\\\.\\pipe\\UkaDesk.AgentEvents.v1';
const hash = value => createHash('sha256').update(value, 'utf8').digest('hex').slice(0, 32);
const validId = value => typeof value === 'string' && /^[\w.-]{1,160}$/.test(value);
function record(session, turn, state) {
  if (!validId(session) || !validId(turn)) return null;
  return { v: 1, source: 'codex', session: hash(session), turn: hash(turn), state, at: Date.now() };
}

export function fromHook(input) {
  if (!input || input.agent_id || input.agent_type === 'subagent') return null;
  switch (input.hook_event_name) {
    case 'UserPromptSubmit': return record(input.session_id, input.turn_id, 'started');
    case 'Stop':
      if (input.stop_hook_active === true || input.continue === true) return null;
      return record(input.session_id, input.turn_id, 'completed');
    case 'Interrupt': return record(input.session_id, input.turn_id, 'cancelled');
    case 'PreToolUse':
    case 'PostToolUse': {
      if (input.tool_name !== 'request_user_input' || input.isBlocking === false ||
          input.is_blocking === false || input.tool_input?.isBlocking === false ||
          input.tool_input?.is_blocking === false || input.tool_input?.async === true) return null;
      return record(input.session_id,input.turn_id,input.hook_event_name === 'PreToolUse' ? 'waiting_input' : 'resumed');
    }
    // PermissionRequest fires before a decision by other hooks or policy.
    // It does not establish that a human has a pending approval to review.
    case 'PermissionRequest': return record(input.session_id, input.turn_id, 'request_reported');
    default: return null;
  }
}

// For a client that already owns an authorized connection, not an attempt
// to connect to an unrelated desktop session or obtain its conversation.
export function observeTurns() {
  const current = new Map();
  return ({ method, params } = {}) => {
    if (!params || !validId(params.threadId)) return null;
    const key = hash(params.threadId);
    if (method === 'turn/started') {
      if (!validId(params.turn?.id)) return null;
      const event = record(params.threadId, params.turn.id, 'started');
      if (current.get(key)?.turn === event.turn) return null;
      if (current.size >= 512) current.delete(current.keys().next().value);
      current.set(key, { turn: event.turn, waiting: '' });
      return event;
    }
    const tracked = current.get(key);
    if (!tracked) return null;
    if (method === 'turn/completed') {
      if (!validId(params.turn?.id) || hash(params.turn.id) !== tracked.turn) return null;
      const state = { completed:'completed', failed:'failed', interrupted:'cancelled' }[params.turn.status];
      if (!['completed','failed','cancelled'].includes(state)) return null;
      current.delete(key);
      return record(params.threadId, params.turn.id, state);
    }
    if (method === 'thread/closed' || method === 'thread/deleted') {
      current.delete(key);
      return null;
    }
    if (method !== 'thread/status/changed' || params.status?.type !== 'active') return null;
    const flags = params.status.activeFlags;
    if (!Array.isArray(flags)) return null;
    const waiting = flags.includes('waitingOnApproval') ? 'waiting_approval' :
      flags.includes('waitingOnUserInput') ? 'waiting_input' : '';
    if (waiting === tracked.waiting) return null;
    tracked.waiting = waiting;
    return { v:1, source:'codex', session:key, turn:tracked.turn, state:waiting || 'resumed', at:Date.now() };
  };
}

export function sendEvent(event, pipe = destination) {
  if (!event || event.v !== 1 || event.source !== 'codex' || !Number.isSafeInteger(event.at) ||
      !/^[a-f0-9]{32}$/.test(event.session) || !/^[a-f0-9]{32}$/.test(event.turn) ||
      !['started','waiting_input','waiting_approval','request_reported','resumed','completed','failed','cancelled'].includes(event.state) ||
      !/^\\\\\.\\pipe\\UkaDesk\.[A-Za-z0-9.-]+$/.test(pipe)) return Promise.resolve(false);
  const safe = {v:1,source:'codex',session:event.session,turn:event.turn,state:event.state,at:event.at};
  return new Promise(resolve => {
    const socket = createConnection(pipe);
    const timer = setTimeout(() => finish(false), 180);
    function finish(delivered) {
      clearTimeout(timer);
      socket.destroy();
      resolve(delivered);
    }
    socket.on('error', () => finish(false));
    socket.once('connect', () => socket.end(JSON.stringify(safe) + '\n', () => finish(true)));
  });
}

async function main() {
  try {
    let input = '';
    process.stdin.setEncoding('utf8');
    let oversized = false;
    for await (const chunk of process.stdin) {
      if (oversized || input.length + chunk.length > 1024 * 1024) {
        input = ''; oversized = true;
      } else input += chunk;
    }
    if (oversized) return;
    const payload = JSON.parse(input);
    input = '';
    const event = fromHook(payload);
    if (event) await sendEvent(event);
    // Stop accepts an empty object. It contains no decision or output text.
    if (payload.hook_event_name === 'Stop') process.stdout.write('{}');
  } catch { /* An absent desktop or invalid input must never block a Codex turn. */ }
}
if (process.argv[1] && import.meta.url === pathToFileURL(process.argv[1]).href) await main();
