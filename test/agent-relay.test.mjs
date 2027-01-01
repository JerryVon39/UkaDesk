import assert from 'node:assert/strict';
import test from 'node:test';
import { fromHook, observeTurns, sendEvent } from '../adapters/codex/relay.mjs';

const hook = (hook_event_name, extra = {}) => fromHook({
  session_id: 'fixture', turn_id: 'test-turn', hook_event_name, ...extra
});

test('hook relays only anonymous state and timing', () => {
  const event = hook('UserPromptSubmit', {prompt:'not for the receiver'});
  assert.deepEqual(Object.keys(event).sort(), ['at','session','source','state','turn','v']);
  assert.equal(event.state, 'started');
  for (const id of [event.session,event.turn]) assert.match(id, /^[a-f0-9]{32}$/);
  assert.equal(hook('PermissionRequest').state,'request_reported');
  assert.equal(hook('Stop',{stop_hook_active:true}),null);
  assert.equal(hook('Stop',{agent_type:'subagent'}),null);
  assert.equal(hook('Interrupt').state,'cancelled');
});

test('ignore asynchronous or unrelated pre-tool events', async () => {
  const tool = {tool_name:'request_user_input'};
  assert.equal(hook('PreToolUse',tool).state,'waiting_input');
  assert.equal(hook('PostToolUse',tool).state,'resumed');
  assert.equal(hook('PreToolUse',{...tool,isBlocking:false}),null);
  assert.equal(hook('PreToolUse',{...tool,tool_input:{async:true}}),null);
  assert.equal(hook('PreToolUse',{tool_name:'other'}),null);
  assert.equal(await sendEvent(hook('Stop'),'not-a-local-receiver'),false);
});

test('a closed turn cannot emit stale approvals or completion twice', () => {
  const read = observeTurns();
  const push = (method, data) => read({method,params:{threadId:'fixture',...data}});
  const start = () => push('turn/started',{turn:{id:'turn'}});
  const wait = () => push('thread/status/changed',{status:{type:'active',activeFlags:['waitingOnUserInput']}});
  const end = () => push('turn/completed',{turn:{id:'turn',status:'completed'}});
  assert.equal(wait(),null);
  assert.equal(start().state,'started');
  assert.equal(start(),null);
  assert.equal(wait().state,'waiting_input');
  assert.equal(wait(),null);
  assert.equal(end().state,'completed');
  assert.equal(end(),null);
  assert.equal(wait(),null);
});
