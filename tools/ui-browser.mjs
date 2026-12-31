// UI tests must not launch installed Edge, open a personal profile or ask Windows to sign in.
import { spawn } from 'node:child_process';
import { createHash } from 'node:crypto';
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import { createInterface } from 'node:readline';
import { fileURLToPath } from 'node:url';

export const version = '159.0.8154.112';
export const archiveHash = '15213afbf51b58d415731ad42d53fac7e2151b534c4325c2b14c5899e9ca9f31';
const program = {
  'chrome.exe': '4b1329067f1aff5e187ddee67383f26281951f6435569cd5129659b7b429d521',
  'chrome_elf.dll': '9a4716912ae66017fdf4a0fbedab4756bf9909800f9f3cde0b4e34f9cbd92668',
  'chrome.dll': 'da802f416f2f3c071c20bd88bd6ee583fde9026fecb674e7f09a2a19f7e43290',
};
export const browserCache = path.resolve(process.env.UKADESK_UI_BROWSER_CACHE ||
  (process.env.CODEX_PROJECT_TEMP ? path.join(process.env.CODEX_PROJECT_TEMP, 'build', 'ukadesk-browser') :
    path.join(process.env.RUNNER_TEMP || os.tmpdir(), 'ukadesk-browser')));
export const installRoot = path.join(browserCache, 'cft-' + version);
export async function sha256(file) {
  const digest = createHash('sha256');
  for await (const chunk of fs.createReadStream(file)) digest.update(chunk);
  return digest.digest('hex');
}
export async function verifiedBrowser(root = installRoot) {
  if (process.platform !== 'win32' || process.arch !== 'x64') throw Error('网页自检需要 Windows x64。');
  const folder = path.join(root, 'chrome-win64');
  for (const dir of [root, folder]) {
    if (!fs.lstatSync(dir, {throwIfNoEntry: false})?.isDirectory())
      throw Error('找不到专用测试浏览器，请先运行 node tools/setup_ui_browser.mjs。不会启动系统浏览器。');
  }
  for (const [name, expected] of Object.entries(program)) {
    const file = path.join(folder, name);
    if (!fs.lstatSync(file, {throwIfNoEntry: false})?.isFile() || await sha256(file) !== expected)
      throw Error('测试浏览器校验失败，已停止：' + name);
  }
  return path.join(folder, 'chrome.exe');
}
export function isolatedArgs() {
  return [
    '--guest', '--no-first-run', '--no-default-browser-check', '--disable-sync',
    '--enable-automation', '--disable-extensions', '--disable-default-apps',
    '--disable-component-update', '--disable-background-networking', '--disable-domain-reliability',
    '--disable-breakpad', '--disable-client-side-phishing-detection', '--no-pings',
    '--password-store=basic', '--proxy-server=http://127.0.0.1:1',
    '--proxy-bypass-list=localhost;127.0.0.1;[::1]',
    '--host-resolver-rules=MAP * ~NOTFOUND, EXCLUDE localhost, EXCLUDE 127.0.0.1',
  ];
}
export function panelArgs(profile) {
  if (!path.isAbsolute(profile) || fs.existsSync(profile))
    throw Error('面板自检需要独立的新配置目录。');
  return [...isolatedArgs(), '--headless=new', '--hide-scrollbars', '--disable-gpu',
    '--remote-debugging-address=127.0.0.1', '--remote-debugging-port=0',
    '--user-data-dir=' + profile, '--window-size=1400,1000', 'about:blank'];
}

// The helper is a child of this test only. Refuse to launch if it cannot be
// armed, or if it exits unexpectedly. Never signal or close any Windows prompt.
export function guardHandshake(guard, onStop, timeout = 12000) {
  return new Promise((resolve, reject) => {
    let armed = false, closed = false;
    const timer = setTimeout(() => stop('guard timeout'), timeout);
    const lines = createInterface({ input: guard.stdout });
    function close() {
      if (closed) return;
      closed = true;
      clearTimeout(timer);
      lines.close();
      if (guard.exitCode == null) guard.kill();
      process.off('exit', close);
    }
    function stop(reason) {
      if (closed) return;
      close();
      const message = '网页自检已停止（' + reason + '）。请勿向意外弹窗输入 PIN。';
      if (armed) onStop(message);
      else reject(Error(message));
    }
    process.once('exit', close);
    guard.once('error', () => stop('guard unavailable'));
    guard.once('exit', () => stop('guard offline'));
    lines.on('line', line => {
      if (line.startsWith('ALERT ')) return stop('系统认证请求');
      if (line !== 'READY' || armed) return;
      armed = true;
      clearTimeout(timer);
      resolve(close);
    });
  });
}
export function watchAuthentication(onStop) {
  const exe = path.join(process.env.SystemRoot || 'C:\\Windows', 'System32',
    'WindowsPowerShell', 'v1.0', 'powershell.exe');
  const file = fileURLToPath(new URL('./watch_ui_auth.ps1', import.meta.url));
  const helper = spawn(exe, ['-NoProfile', '-NonInteractive', '-File', file, '-TestPid', String(process.pid)],
    { windowsHide: true, stdio: ['ignore', 'pipe', 'inherit'] });
  return guardHandshake(helper, onStop);
}
export async function startPanelBrowser(profile, onStop) {
  const exe = await verifiedBrowser();
  const flags = panelArgs(profile);
  const unwatch = await watchAuthentication(onStop);
  try {
    const browser = spawn(exe, flags, {windowsHide: true, stdio: 'ignore'});
    browser.once('error', () => { unwatch(); onStop('无法创建独立浏览器进程。'); });
    browser.once('exit', unwatch);
    return browser;
  } catch (e) { unwatch(); throw e; }
}

// The private art checks use Playwright. Keep a single policy regardless of
// whether the caller drives Chromium through Playwright or directly over CDP.
export async function launchIsolatedChromium(pw, options = {}) {
  const safe = isolatedArgs();
  if (options.executablePath || options.channel || options.ignoreDefaultArgs ||
      (options.args || []).some(a => !safe.includes(a)))
    throw Error('不允许覆盖专用测试浏览器或登录隔离参数。');
  const executablePath = await verifiedBrowser();
  let browser, alarm;
  const unwatch = await watchAuthentication(message => {
    alarm = message;
    console.error(message);
    process.exitCode = 42;
    if (browser) void browser.close().catch(() => {});
  });
  try {
    browser = await pw.chromium.launch({executablePath, headless:true, chromiumSandbox:true, args:safe});
    browser.once('disconnected', unwatch);
    if (alarm) { await browser.close(); throw Error(alarm); }
    return browser;
  } catch (e) { unwatch(); throw e; }
}
