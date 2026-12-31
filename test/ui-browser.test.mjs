import test from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import path from 'node:path';
import os from 'node:os';
import { EventEmitter } from 'node:events';
import { PassThrough } from 'node:stream';
import {
  panelArgs, guardHandshake, verifiedBrowser, launchIsolatedChromium
} from '../tools/ui-browser.mjs';

test('访客模式只使用新配置，屏蔽同步和外部连接', t => {
  const root = fs.mkdtempSync(path.join(os.tmpdir(), 'uka-browser-policy-'));
  t.after(() => fs.rmdirSync(root));
  const profile = path.join(root, 'test-profile');
  const args = panelArgs(profile);
  for (const arg of ['--guest','--disable-sync','--no-first-run','--no-default-browser-check',
    '--disable-background-networking','--disable-component-update','--remote-debugging-address=127.0.0.1',
    '--proxy-server=http://127.0.0.1:1','--user-data-dir=' + profile]) assert.ok(args.includes(arg), arg);
  assert.ok(!args.some(arg => arg.startsWith('--no-sandbox')));
  assert.throws(() => panelArgs(root), /新配置/);
  assert.throws(() => panelArgs('relative'), /新配置/);
});

test('不使用系统浏览器兜底，拒绝 Playwright 的可执行文件或启动参数替换', async () => {
  let launched = false;
  const pw = { chromium: { launch() { launched = true; } } };
  for (const opts of [{executablePath:'msedge.exe'}, {channel:'msedge'}, {ignoreDefaultArgs:true},
      {args:['--user-data-dir=existing']}, {args:['--no-sandbox']}]) {
    await assert.rejects(launchIsolatedChromium(pw,opts), /不允许覆盖/);
  }
  assert.equal(launched, false);
});

test('缺失或损坏的测试浏览器必须拒绝执行', {skip:process.platform!=='win32' || process.arch!=='x64'}, async t=>{
  const root = fs.mkdtempSync(path.join(os.tmpdir(), 'uka-invalid-browser-'));
  t.after(()=>fs.rmSync(root,{recursive:true,force:true}));
  await assert.rejects(verifiedBrowser(root),/找不到专用/);
  fs.mkdirSync(path.join(root,'chrome-win64'));
  fs.writeFileSync(path.join(root,'chrome-win64/chrome.exe'),'not a browser');
  await assert.rejects(verifiedBrowser(root),/校验失败/);
});

function fakeObserver(){
  const guard = new EventEmitter();
  guard.stdout = new PassThrough();
  guard.kill = () => {guard.exitCode = 0;};
  return guard;
}
test('监测器未就绪或提前退出时禁止启动', async () => {
  const guard = fakeObserver();
  const armed = guardHandshake(guard,assert.fail);
  guard.emit('exit',1);
  await assert.rejects(armed,/guard offline/);
  await assert.rejects(guardHandshake(fakeObserver(),assert.fail,5),/guard timeout/);
});
test('新认证事件和监测器断开都会停止测试，正常释放不误报', async () => {
  for (const trigger of ['ALERT broker','ALERT account','lost','clean']) {
    const guard=fakeObserver(), events=[];
    const armed=guardHandshake(guard,message=>events.push(message));
    guard.stdout.write('READY\r\n');
    const close=await armed;
    if(trigger==='clean')close();
    else if(trigger!=='lost')guard.stdout.write(trigger+'\r\n');
    guard.emit('exit',42);
    assert.equal(events.length,trigger==='clean'?0:1);
    if(events.length)assert.match(events[0],/已停止/);
    close();
  }
});
