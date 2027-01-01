// Windows portable edition. No profile writes unless a specific action is confirmed.
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import { spawnSync } from 'node:child_process';
import { createInterface } from 'node:readline/promises';
import { fileURLToPath } from 'node:url';

const base = path.dirname(fileURLToPath(import.meta.url));
const root = path.dirname(base);
const node = path.join(root, 'runtime', 'node.exe');
const help = [
  'UkaDesk · Agent 适配器',
  '在便携版根目录执行，选择一个来源和一个操作。',
  '  .\\runtime\\node.exe .\\adapters\\Manage.mjs codex status',
  '  .\\runtime\\node.exe .\\adapters\\Manage.mjs dsh preview',
  '操作有 status、preview、install、remove、rollback <备份编号>。',
  '自定义目录请选用 --codex-home、--dsh-home 或 --harness-root，后接本机绝对路径。',
  '不带参数只显示帮助。安装、移除与回退均需键入确认。'
].join('\n');

function fail(message) { throw Object.assign(new Error(message), {safe: true}); }
function local(value) {
  if (typeof value !== 'string' || !/^[a-z]:[\\/]/i.test(value) || /[\r\n\0]/.test(value))
    fail('目录需要使用 Windows 本机绝对路径。');
  const file = path.resolve(value);
  for (let item = file; item !== path.dirname(item); item = path.dirname(item)) {
    if (fs.lstatSync(item, {throwIfNoEntry:false})?.isSymbolicLink())
      fail('请选择没有符号链接或目录联接的本机目录。');
  }
  return file;
}
function isFile(file) { return fs.lstatSync(file, {throwIfNoEntry:false})?.isFile(); }
function info(file) {
  const ps = path.join(process.env.SystemRoot, 'System32', 'WindowsPowerShell', 'v1.0', 'powershell.exe');
  const reader = '$v=[Diagnostics.FileVersionInfo]::GetVersionInfo($env:UKADESK_FILE); ' +
    'Write-Output $v.FileVersion; Write-Output $v.ProductName';
  const result = spawnSync(ps, ['-NoProfile','-NoLogo','-NonInteractive','-Command',reader],
    {windowsHide:true, encoding:'utf8', timeout:8000, env:{...process.env,UKADESK_FILE:file}});
  if (result.status !== 0) fail('无法读取程序版本。请确认系统 Windows PowerShell 5.1 可用。');
  return result.stdout.trim().split(/\r?\n/);
}
function verifyHost() {
  const pet = local(path.join(root,'pet','Pet.exe'));
  const meta = local(path.join(root,'package.json'));
  if (!isFile(pet) || !isFile(meta)) fail('请把 adapters 放在完整的 UkaDesk 便携版根目录。');
  const pkg = JSON.parse(fs.readFileSync(meta,'utf8').replace(/^\uFEFF/,''));
  const v = /^(\d+)\.(\d+)\.(\d+)$/.exec(pkg.version);
  if (pkg.name !== 'ukadesk' || !v || !(+v[1] > 0 || +v[2] > 92 || (+v[2] === 92 && +v[3] >= 1)) ||
      info(pet)[0] !== pkg.version + '.0')
    fail('请使用包含 Agent 接收器的 UkaDesk 便携版 v0.92.1 或以上，确认 Pet.exe 与包版本匹配。');
  console.log('目标版本  UkaDesk v' + pkg.version);
}
function run(exe, args, env) {
  const result=spawnSync(exe,args,{windowsHide:true,encoding:'utf8',timeout:15000,env});
  if (result.status !== 0) {
    // Only forward controlled messages. Never print malformed configuration.
    const error = result.stderr?.trim() || '';
    if (error.startsWith('UkaDesk: ') && !error.includes('\n')) fail(error.slice(9));
    fail('适配器操作未完成。请核对目录、程序版本和写入权限，查看状态后再尝试。');
  }
  return JSON.parse(result.stdout.trim());
}
async function main() {
  let [source, action='status', ...args] = process.argv.slice(2);
  if (!source || source === '--help') return console.log(help);
  if (!['codex','dsh'].includes(source) || !['status','preview','install','remove','rollback'].includes(action)) fail(help);
  const restoreId = action === 'rollback' ? args.shift() : '';
  if (action === 'rollback' && !/^\d{13}-[a-f0-9-]{36}$/.test(restoreId || '')) fail('回退需要安装或移除时提供的备份编号。');
  const options = new Map(), codex = source === 'codex';
  const allowed = codex ? ['--codex-home'] : ['--dsh-home','--harness-root'];
  while (args.length) {
    const key=args.shift();
    if (!allowed.includes(key) || options.has(key)) fail(help);
    options.set(key,local(args.shift()));
  }
  if (process.platform !== 'win32' || process.arch !== 'x64' || Number(process.versions.node.split('.')[0]) < 18 ||
      local(process.execPath).toLowerCase() !== local(node).toLowerCase())
    fail('请使用便携版 runtime\\node.exe 在 64 位 Windows 上运行。');
  const hostRequired = ['preview','install','rollback'].includes(action);
  if (hostRequired) verifyHost();
  const manager = local(path.join(base,source,'profile.cjs'));
  const profile = codex ?
    local(options.get('--codex-home') || process.env.CODEX_HOME || path.join(os.homedir(),'.codex')) :
    local(path.join(options.get('--dsh-home') || process.env.DSH_HOME || path.join(os.homedir(),'.dsh'), 'profiles','desktop'));
  const env = {...process.env};
  delete env.NODE_OPTIONS;
  delete env.NODE_PATH;
  let exe = node;
  const prefix = [];
  console.log('来源  '+(codex?'Codex':'DeepSeek Harness Desktop'));
  console.log('目标文件  '+path.join(profile,codex?'hooks.json':'cordis.patch.yml'));
  if (!fs.lstatSync(profile,{throwIfNoEntry:false})?.isDirectory()) {
    if (action === 'status') return console.log('配置目录尚未创建。未写入任何文件。');
    fail('请先正常启动对应客户端一次，或显式指定已存在的配置目录。');
  }
  if (!codex) {
    const where = options.get('--harness-root');
    const locations = where ? [where] : [
      path.join(process.env.LOCALAPPDATA || path.join(os.homedir(),'AppData','Local'),'Programs','DeepSeek Harness'),
      path.join(os.homedir(),'AppData','Local','Programs','DeepSeek Harness'),
      path.join(process.env.ProgramFiles,'DeepSeek Harness')
    ];
    exe = locations.map(dir=>local(path.join(dir,'DeepSeek Harness.exe'))).find(isFile);
    if (!exe) fail('未找到 DeepSeek Harness Desktop，请用 --harness-root 指定安装目录。');
    const [version, product] = info(exe);
    if (version !== '0.3.0-rc.3' || product !== 'DeepSeek Harness' ||
        !isFile(local(path.join(path.dirname(exe),'resources','app.asar'))))
      fail('仅支持 DeepSeek Harness Desktop 0.3.0-rc.3。请检查安装目录与版本。');
    console.log('插件宿主  '+exe+'  '+version);
    env.DSH_HOME = path.dirname(path.dirname(profile));
    env.ELECTRON_RUN_AS_NODE = '1';
    prefix.push('--expose-internals');
  }
  const invoke = op => run(exe,[...prefix, manager, op, profile, ...(restoreId?[restoreId]:[])],env);
  const state = invoke('Status');
  if (codex) {
    console.log('登记  '+state.registered+'/6 项，当前版本匹配 '+state.matching+'/6。信任状态由 Codex 管理。');
    if (state.otherStop) console.log('已有其他 Stop 处理器。若它要求继续执行，回复提醒可能早于最终完成。');
    if (hostRequired && action!=='rollback') console.log('待登记命令  '+state.command);
  } else {
    console.log('插件登记  '+(state.selected?'是':'否')+'    脚本与此包一致  '+(state.matchesSource?'是':'否'));
  }
  if (state.latest) console.log('最近备份  '+state.latest);
  if (action==='status') return;
  if (action==='preview') {
    invoke('Preview');
    return console.log('预览完成。未写入任何文件。');
  }
  const op = {install:'Install', remove:'Uninstall', rollback:'Rollback'}[action];
  const reply = action+' '+source;
  console.log('将'+({install:'登记或更新',remove:'移除',rollback:'从备份恢复'}[action])+
    (codex?' Codex 命令钩子。保留 notify，不自动信任。':'桌面插件。请先完全退出 DeepSeek Harness。'));
  if (restoreId) console.log('备份编号  '+restoreId);
  const rl = createInterface({input:process.stdin,output:process.stdout});
  let answer;
  try { answer=await rl.question('键入 '+reply+' 确认，其他输入取消  '); }
  finally { rl.close(); }
  if (answer !== reply) return console.log('已取消。未写入任何文件。');
  const result=invoke(op);
  console.log(result.changed?'已更新。备份编号  '+result.backupId:'无需修改。');
  if(codex && result.registered)console.log('请在 Codex 的 Hooks 设置或 /hooks 中逐项审阅，再打开新会话。');
  else if(!codex)console.log('请重新打开 DeepSeek Harness Desktop 加载配置。');
}

try { await main(); }
catch(error) {
  console.error(error.safe?error.message:'无法完成操作。请检查路径、权限、文件格式及适配器包是否完整。');
  process.exitCode=1;
}
