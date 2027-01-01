/**
 * tools/pack_portable.mjs —— 解压后可直接运行桌宠和网页服务的 Windows 便携包。
 *
 *   node tools/pack_portable.mjs              # → dist/UkaDesk-portable-<version>.zip
 *   node tools/pack_portable.mjs --out x.zip
 *   node tools/pack_portable.mjs --no-pet     # 不塞 pet/Pet.exe（只想要网页版）
 *
 * 里面有什么：
 *   pet/Pet.exe             桌宠本体、WebView2 SDK 文件和许可
 *   player/ + characters/   栞的离线渲染和默认角色包
 *   runtime/node.exe        用 tools/fetch_runtime.mjs 准备的必带运行时
 *   server.mjs + lib/ + panel/ + tools/ + ghost/ + shell/ + data/ + test/
 *   启动UkaDesk.bat / 打开番组表.bat / 停止UkaDesk.bat
 *   README.md / 安装说明.txt
 *
 * 不塞：cache/（都是临时文件）、.git/、dist/、runtime 之外的 exe、node_modules。
 * data/ 只带新生成的空库、默认设置和台词，所有人格生成物也用空库重新生成。
 */

import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import { buildZip, readZip } from '../lib/zip.mjs';
import { execFileSync } from 'node:child_process';
import { withReleaseStage } from './release-stage.mjs';
import { checkedWebViewFile, webviewFiles } from './webview2.mjs';
import { playerFiles } from '../lib/player-files.mjs';

const ROOT = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..');
const argv = process.argv.slice(2);
const has = (f) => argv.includes(f);
const outIdx = argv.indexOf('--out');
const NO_PET = has('--no-pet');

const pkg = JSON.parse(fs.readFileSync(path.join(ROOT, 'package.json'), 'utf8'));
const OUT = path.resolve(ROOT, outIdx >= 0 ? argv[outIdx + 1] : `dist/UkaDesk-portable-${pkg.version}.zip`);
const nodeExe = path.join(ROOT, 'runtime', 'node.exe');
const petExe = path.join(ROOT, 'pet', 'Pet.exe');
if (!fs.existsSync(nodeExe)) {
  console.error('[pack_portable] 缺少 runtime/node.exe，请先运行 node tools/fetch_runtime.mjs。');
  process.exit(1);
}
if (!NO_PET && !fs.existsSync(petExe)) {
  console.error('[pack_portable] 缺少 pet/Pet.exe，请先运行 node tools/build_pet.mjs。');
  process.exit(1);
}
const runtimeVersion = execFileSync(nodeExe, ['--version'], { windowsHide: true, encoding: 'utf8' }).trim();
if (!/^v\d+\.\d+\.\d+/.test(runtimeVersion) || Number(runtimeVersion.slice(1).split('.')[0]) < 18) {
  throw new Error(`便携运行时不符合项目要求：${runtimeVersion}`);
}
execFileSync(process.execPath, [path.join(ROOT, 'tools/check_season_catalog.mjs'), '--current'], { stdio: 'inherit' });

/** 目录白名单：只有这些目录会被整目录带走 */
const DIRS = [
  'lib', 'panel', 'tools', 'test', 'assets/season-catalog',
];
/** 根目录下的散文件 */
const FILES = [
  'server.mjs', 'package.json', 'README.md', '启动UkaDesk.bat', '打开番组表.bat', '停止UkaDesk.bat', '启动TIARA.bat', '停止TIARA.bat',
  'ghost/master/descript.txt', 'docs/images/shiori-half.png', 'docs/images/shiori-full.png', 'docs/AI-CHAT.md', 'docs/DEVELOPMENT.md', 'docs/CHANGELOG.md', 'docs/PERSONA-TRIAL.md',
];
/** 永不打包 */
const SKIP_EXT = new Set(['.log', '.bak', '.tmp', '.zip', '.exe']);
const SKIP_NAME = new Set(['node_modules', '.git', '.vscode', 'dist', 'cache', 'obj', 'bin']);
const GENERATED = new Set(['ghost/master/today.txt', 'ghost/master/today.json',
  'ghost/master/basis.dic', 'ghost/master/yaya.txt']);

function walk(abs, rel, out) {
  let st;
  try {
    st = fs.lstatSync(abs);
  } catch (error) {
    if (error.code === 'ENOENT') return;
    throw error;
  }
  if (st.isSymbolicLink()) throw new Error('发行目录中存在符号链接：' + rel);
  if (st.isDirectory()) {
    if (SKIP_NAME.has(path.basename(abs))) return;
    for (const name of fs.readdirSync(abs)) walk(path.join(abs, name), path.join(rel, name), out);
    return;
  }
  const ext = path.extname(abs).toLowerCase();
  const name = rel.replace(/\\/g, '/');
  // 覆盖安装留下的旧里々字典可能包含个人台词和番组数据。
  if (name.startsWith('tools/comfy_')) return;
  if (GENERATED.has(name) || name === 'ghost/master/words.txt') return;
  if (SKIP_EXT.has(ext)) return;
  if (/_portable|library\.json\.bak/.test(path.basename(abs))) return;
  if (!st.isFile()) return;
  // Reject personal art, packages and auxiliary outputs, including files
  // accidentally left in an otherwise legitimate source directory.
  if (name.startsWith('assets/') && !/^assets\/season-catalog\/(?:index\.json|SOURCES\.md|\d{4}Q[1-4]\.json|covers\/\d+\.jpg)$/.test(name)) return;
  if (name.startsWith('panel/') && !/^panel\/(?:UkaDesk\.ico|icon-(?:64|180)\.png|(?:index|board)\.html|(?:app|board)\.js|style\.css)$/.test(name)) return;
  if (name.startsWith('lib/') && !/^lib\/(?:[a-z0-9_-]+\.mjs|shiori-default\.json)$/.test(name)) return;
  if (name.startsWith('tools/') && !/^tools\/(?:[A-Za-z0-9_-]+\.(?:mjs|js|ps1|py|cs)|release\/talks\.json|fixtures\/(?:calendar|collections)\.json)$/.test(name)) return;
  if (name.startsWith('test/') && !/^test\/[A-Za-z0-9_-]+\.test\.mjs$/.test(name)) return;
  out.push({ name, data: fs.readFileSync(abs) });
}

const files = [];
function includeRequired(name) {
  const parts = name.split('/');
  let file = ROOT;
  for (const part of parts) {
    file = path.join(file, part);
    if (fs.lstatSync(file).isSymbolicLink()) throw new Error('禁止将符号链接打包：' + name);
  }
  if (!fs.lstatSync(file).isFile()) throw new Error('缺少公开版文件：' + name);
  files.push({ name, data: fs.readFileSync(file) });
}
const factory = [
  'characters/bindings.json', 'characters/README.md',
  ...['art', 'bubble', 'character', 'dialogue', 'motions', 'persona', 'stories'].map(n => 'characters/tiara/' + n + '.json'),
];
for (const frame of ['half', 'full']) {
  const prefix = 'characters/tiara/art/' + frame + '/';
  factory.push(prefix + 'faces.json', prefix + 'surfaces.json');
  for (let i = 0; i < 7; i++) factory.push(prefix + 'surface' + i + '.png');
}
if (!NO_PET) {
  for (const name of factory) includeRequired(name);
  // The adapter directory is opt-in. Only the six reviewed sources belong in the portable ZIP.
  for (const file of ['README.md','Manage.mjs','codex/profile.cjs','codex/relay.mjs','dsh/profile.cjs','dsh/ukadesk-events.mjs'])
    includeRequired('adapters/' + file);
  for (const name of playerFiles(ROOT)) includeRequired(name);
  for (const name of webviewFiles) {
    files.push({ name: 'pet/' + name, data: checkedWebViewFile(path.join(ROOT, 'pet'), name) });
  }
}
// 发行数据只由此白名单生成；不读取本机的库、账号、历史、备份、撤销栈。
withReleaseStage(ROOT, stage => {
  for (const name of ['data/library.json', 'data/settings.json', 'data/talks.json', 'data/today.json', ...GENERATED]) {
    files.push({ name, data: fs.readFileSync(path.join(stage, name)) });
  }
});
for (const d of DIRS) walk(path.join(ROOT, d), d, files);
for (const d of ['shell/master', 'shell/tiara2']) {
  const dir = path.join(ROOT, d);
  if (!fs.existsSync(dir)) continue;
  if (fs.lstatSync(dir).isSymbolicLink()) throw new Error('立绘目录不能是符号链接');
  for (const name of fs.readdirSync(dir).filter(name => /^(?:surface[0-6]\.png|talk\.png|descript\.txt|surfaces\.json|faces\.json|CREDITS\.txt)$/.test(name)))
    walk(path.join(dir, name), path.join(d, name), files);
}
for (const f of FILES) {
  const abs = path.join(ROOT, f);
  if (fs.existsSync(abs)) includeRequired(f);
}

// 桌宠：exe 是产物，dist 里必须带上（不然「便携版」还得自己编译）
if (!NO_PET) {
  files.push({ name: 'pet/Pet.exe', data: fs.readFileSync(petExe) });
}

files.push({ name: 'runtime/node.exe', data: fs.readFileSync(nodeExe) });

const guide = `UkaDesk 便携版 v${pkg.version}
=====================================

AI 聊天开发预览（默认关闭）。请单独解压，避免覆盖稳定版。首次使用详见 docs/AI-CHAT.md。

一、怎么用
  1) 解压整个压缩包到可写目录，支持中文和空格。
  2) 双击 pet/Pet.exe 或「启动UkaDesk.bat」。桌宠会在后台启动网页服务。
     从右键菜单或托盘点「打开网页番组表」即可使用。
     需要任务提醒时，右键立绘或托盘 → Agent → 接入管理，检查路径后再确认配置。
     Codex 用户须本人审阅六条命令。异步提问按本地新增记录匹配，可单独关闭。
     DeepSeek Harness 桌面版需先启动一次，完全退出后配置，再重新启动。详见 adapters/README.md。
  3) 「打开番组表.bat」也能单独开面板。桌宠会复用这个安装目录已经在跑的服务。
  4) 退出桌宠会结束由桌宠启动的服务。「停止UkaDesk.bat」可退出本目录的桌宠和服务。

二、需要装什么
  Windows x64 版。动态立绘需要 Microsoft Edge WebView2 Runtime。若未安装，请从微软获取该运行时。
  不需要安装 Node.js。包内带 runtime/node.exe（${runtimeVersion}），请和桌宠一起保留。

三、数据在哪
  data/library.json       你的番组库（初始为空，在网页「本季番剧」添加）
  data/backups/           每次写库前的自动备份
  data/history.jsonl      进度历史
  cache/server.log        服务日志（也可在网页「设置 → 启动诊断」查看）

四、桌宠
  首次启动默认为栞。在「换装与显示」中可选动态全身、动态半身或静态形象。
  右键桌宠可查看排片、打开网页面板、记一话或撤销。尺寸、省电和开机自启都在「桌宠设置」。
  摸头 = 点头顶，拖动 = 按住身体任意处。
  详细上手步骤见 README.md；开发与构建说明见 docs/DEVELOPMENT.md。

五、升级或换电脑
  把新版解压到另一个目录，退出旧版。在新版网页打开「设置 → 升级与换机」。
  选择旧版的 data 文件夹或已导出的迁移文件，检查预览后确认。导入前会自动备份新版的现有数据。
  迁移文件带有番库、观看历史、偏好和陪伴记忆，Bangumi 令牌请在新安装中重新填写。
`;

files.push({ name: '安装说明-便携版.txt', data: Buffer.from(guide, 'utf8') });
if (new Set(files.map(f => f.name.toLowerCase())).size !== files.length) throw new Error('文件名重复');
files.sort((a, b) => a.name.localeCompare(b.name));

const zip = buildZip(files);
fs.mkdirSync(path.dirname(OUT), { recursive: true });
fs.writeFileSync(OUT, zip);

const back = readZip(zip);
const mb = (n) => (n / 1024 / 1024).toFixed(1);
console.log(`[pack_portable] ${path.relative(ROOT, OUT)}  ${back.length} 个文件  ${mb(zip.length)} MB`);
if (NO_PET) console.log('[pack_portable] 按 --no-pet 跳过 pet/Pet.exe');