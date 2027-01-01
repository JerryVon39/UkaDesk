#!/usr/bin/env node
/**
 * tools/build_pet.mjs — 用系统自带的 csc.exe 编译桌面版UkaDesk（WPF，无需 .NET SDK）
 *
 *   node tools/build_pet.mjs
 *
 * 产物：pet/Pet.exe
 */

import { execFileSync } from 'node:child_process';
import fs from 'node:fs';
import os from 'node:os';
import { ensureWebView } from './webview2.mjs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const ROOT = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..');

const CANDIDATE_CSC = [
  'C:\\Windows\\Microsoft.NET\\Framework64\\v4.0.30319\\csc.exe',
];

const csc = CANDIDATE_CSC.find((p) => fs.existsSync(p));
if (!csc) {
  console.error('找不到 csc.exe（需要 .NET Framework 4.x，Windows 自带）');
  process.exit(1);
}

const fwDir = path.dirname(csc);
const wpfDir = path.join(fwDir, 'WPF');
const refs = [
  path.join(wpfDir, 'PresentationFramework.dll'),
  path.join(wpfDir, 'PresentationCore.dll'),
  path.join(wpfDir, 'WindowsBase.dll'), // 注意：WindowsBase 在 WPF 子目录，不在 Framework 根目录
  path.join(wpfDir, 'System.Speech.dll'),
  path.join(fwDir, 'System.Xaml.dll'),
  path.join(fwDir, 'System.Web.Extensions.dll'), // JavaScriptSerializer：读 talks.json / state.json
  path.join(fwDir, 'System.Core.dll'),
  path.join(fwDir, 'System.Security.dll'),
  path.join(fwDir, 'System.Net.Http.dll'),
  path.join(fwDir, 'System.dll'),
  path.join(fwDir, 'System.Drawing.dll'),        // 托盘图标
  path.join(fwDir, 'System.Windows.Forms.dll'),  // NotifyIcon：托盘菜单
];
const missing = refs.filter((p) => !fs.existsSync(p));
if (missing.length) {
  console.error('缺少 WPF 程序集：\n  ' + missing.join('\n  '));
  process.exit(1);
}

const pet = path.join(ROOT, 'pet');
const out = path.join(pet, 'Pet.exe');
const version = JSON.parse(fs.readFileSync(path.join(ROOT, 'package.json'), 'utf8')).version;
if (!/^\d+\.\d+\.\d+$/.test(version)) throw new Error('桌宠版本须为三段数字');
const scratch = fs.mkdtempSync(path.join(os.tmpdir(), 'ukadesk-build-'));
try {
  const versionSource = path.join(scratch, 'Version.cs');
  const playerSource = path.join(scratch, 'ShioriManifest.g.cs');
  fs.writeFileSync(versionSource, '[assembly: System.Reflection.AssemblyVersion("' + version + '.0")]\n');
  execFileSync(process.execPath, [path.join(ROOT, 'tools/build_shiori.mjs'), '--out', playerSource],
    { cwd: ROOT, windowsHide: true, stdio: 'inherit' });
  ensureWebView(pet, scratch);
  for (const name of ['Microsoft.Web.WebView2.Core.dll', 'Microsoft.Web.WebView2.Wpf.dll']) refs.push(path.join(pet, name));
  const sources = fs.readdirSync(pet).filter(name => /^[A-Za-z][A-Za-z0-9_]*\.cs$/.test(name)).sort();
  if (sources.some(name => /^(?:PrivateCatalog|Version)\.cs$/i.test(name))) throw new Error('请在干净的公开源码目录构建。');
  const args = [
    '/nologo', '/target:winexe', '/platform:x64', '/optimize+', '/codepage:65001',
    '/out:' + out, '/win32manifest:' + path.join(pet, 'app.manifest'),
    '/resource:' + path.join(ROOT, 'lib', 'shiori-default.json') + ',UkaDesk.ShioriVoice',
    ...refs.map(r => '/r:' + r),
    ...sources.map(name => path.join(pet, name)),
    versionSource, playerSource,
  ];
  execFileSync(csc, args, { cwd: ROOT, stdio: 'inherit', windowsHide: true });
  console.log('[build_pet] ok → pet/Pet.exe (' + (fs.statSync(out).size / 1024).toFixed(0) + ' KB, x64)');
} finally {
  if (fs.realpathSync(path.dirname(scratch)) === fs.realpathSync(os.tmpdir()) &&
      !fs.lstatSync(scratch).isSymbolicLink() && path.basename(scratch).startsWith('ukadesk-build-'))
    fs.rmSync(scratch, { recursive: true, force: true });
}
