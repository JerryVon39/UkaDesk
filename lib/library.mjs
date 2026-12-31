/**
 * lib/library.mjs — data/library.json 的读写与保险（零依赖）
 *
 * 这个文件原来整块长在 server.mjs 里，导致两个后果：
 *   1. 没有任何单测能覆盖「写库」这件事（server.mjs 是启动即监听，import 不进来）
 *   2. /api/restore 顺手用了 fs.writeFile 直写，绕过这里的所有护栏
 *
 * 现在写库只有一条路：writeLibrary()。它保证——
 *   · updated 字段是「这次写入」的 CST 日期（旧实现先序列化再改字段，落盘的永远是上一次的值）
 *   · 落盘前检查编码损坏（U+FFFD）与 JSON 可解析
 *   · 写前留 .bak + 滚动 5 份 data/backups/library-<CST>.json
 *   · 撤销栈：把「写之前的内容」压进 data/undo（最多 10 步）
 *   · 原子写（lib/atomic.mjs）
 */

import fs from 'node:fs/promises';
import path from 'node:path';
import { createHash,randomBytes } from 'node:crypto';
import { writeFileAtomic, writeJsonAtomic, readJsonFile } from './atomic.mjs';
import { cstParts } from './today.mjs';
import { updateReminderEpochs } from './reminder-snooze.mjs';

export const LIB_REL = path.join('data', 'library.json');
export const UNDO_DIR_REL = path.join('data', 'undo');
export const BACKUP_DIR_REL = path.join('data', 'backups');
export const BACKUP_FIXED = 'library.json.bak';
export const UNDO_KEEP = 10;
export const BACKUP_KEEP = 5;

const libraryAbs = (root) => path.join(root, LIB_REL);
const undoAbs = (root) => path.join(root, UNDO_DIR_REL);
const backupAbs = (root) => path.join(root, BACKUP_DIR_REL);

const noop = () => {};
const sha256 = text => createHash('sha256').update(text).digest('hex');

export function automaticUndoBase(lib) {
  if (!lib?.automatic_undo) return null;
  const { automatic_undo: stamp, ...content } = lib;
  return /^[a-f0-9]{64}$/.test(stamp.base) && stamp.fingerprint === sha256(JSON.stringify(content))
    ? stamp.base : null;
}

/** 读库：失败时抛带文件名与处理建议的错误（别让面板只看到 "Unexpected token"） */
export async function readLibrary(root) {
  try {
    return await readJsonFile(libraryAbs(root));
  } catch (e) {
    const err = new Error(e.message);
    err.code = e.code || 'ELIBRARY';
    throw err;
  }
}

/** data/backups/library-20261109-021500.json —— 文件名用 CST，和面板/日志口径一致 */
export function backupName(now = new Date(), seq = 0) {
  const p = cstParts(now);
  const pad = (n) => String(n).padStart(2, '0');
  const tail = seq ? `-${seq}` : '';
  return `library-${p.date.replace(/-/g, '')}-${pad(p.hour)}${pad(p.minute)}${pad(p.second ?? 0)}${tail}.json`;
}

/** 写库前留一份：固定 .bak + 滚动 5 份带时间戳的 */
// The optional suffix is an integer. Sorting the file name as text puts "-10"
// before "-2" and the unsuffixed, oldest file after both.
const rolling = /^library-(\d{8}-\d{6})(?:-(\d+))?\.json$/;
function rollingOrder(a,b) {
  const x=rolling.exec(a),y=rolling.exec(b);
  if (!x || !y) return x?1:y?-1:a.localeCompare(b);
  return x[1].localeCompare(y[1]) || Number(x[2]||0)-Number(y[2]||0);
}

async function verifiedCopy(file,bytes) {
  await writeFileAtomic(file,bytes);
  if (!(await fs.readFile(file)).equals(bytes)) throw new Error('恢复前的副本读回不一致');
}

export async function preserveBeforeRestore(root, bytes) {
  const name='data/backups/pre-restore-'+randomBytes(12).toString('hex')+'.raw';
  await verifiedCopy(path.join(root,name),bytes);
  return name;
}

export async function backupLibrary(root, { log = noop, required = false } = {}) {
  const src=libraryAbs(root);
  try {
    const raw=await fs.readFile(src);
    await verifiedCopy(src+'.bak',raw);
    const dir=backupAbs(root);
    await fs.mkdir(dir,{recursive:true});
    const now=new Date(), stamp=rolling.exec(backupName(now))[1];
    const items=(await fs.readdir(dir)).filter(f=>rolling.test(f)).sort(rollingOrder);
    let seq=0;
    for(const name of items){
      const [,time,tail]=rolling.exec(name);
      if(time===stamp)seq=Math.max(seq,Number(tail||0)+1);
    }
    if(!Number.isSafeInteger(seq))throw new Error('备份序号异常');
    const name=backupName(now,seq);
    await verifiedCopy(path.join(dir,name),raw);
    // The file just copied is always retained, including after a clock correction.
    while(items.length>=BACKUP_KEEP)await fs.rm(path.join(dir,items.shift()),{force:true});
    return true;
  } catch(error) {
    if(error.code!=='ENOENT' || required)log('error','backupLibrary: '+error.message);
    if(required)throw Object.assign(new Error('当前番库未能安全备份，本次恢复已取消。',{cause:error}),{code:'EBACKUPFAILED'});
    return false;
  }
}



export async function pushUndo(root, text, { log = noop, historyId, operation } = {}) {
  try {
    const dir=undoAbs(root);
    await fs.mkdir(dir,{recursive:true});
    const files=(await fs.readdir(dir)).filter(f=>/^step-[\w.-]+\.json$/.test(f)).sort();
    let seq=Date.now();
    for(const f of files){
      const m=/^step-(\d{13})-/.exec(f);
      if(m)seq=Math.max(seq,Number(m[1])+1);
    }
    const name='step-'+seq+'-'+randomBytes(6).toString('hex')+'.json';
    const snapshot=JSON.stringify({undo_library:text,history_id:historyId,operation,checksum:sha256(text)});
    await verifiedCopy(path.join(dir,name),Buffer.from(snapshot,'utf8'));
    while(files.length>=UNDO_KEEP)await fs.rm(path.join(dir,files.shift()),{force:true})
      .catch(e=>log('warn','撤销记录清理失败 '+e.code));
    return true;
  } catch(error) {
    log('error','pushUndo: '+error.message);
    return false;
  }
}

// An older stack entry cannot stand in for a failed write. Keep support for
// older progress snapshots only when both sides carry the same history id.
export function matchesUndoStep(library, step) {
  if(!step)return false;
  if(library.undo_step!=null || step.operation!=null)
    return typeof step.operation==='string' && /^[a-f0-9]{32}$/.test(step.operation) &&
      step.operation===library.undo_step && (!step.historyId||step.historyId===library.history_commit);
  return typeof step.historyId==='string' && /^[a-f0-9]{32}$/.test(step.historyId) && library.history_commit===step.historyId;
}


export async function popUndo(root) {
  const step = await peekUndo(root);
  if (!step) return null;
  await step.remove();
  return step.text;
}

export async function peekUndo(root) {
  let files;
  try {
    files = (await fs.readdir(undoAbs(root))).filter((f) => /^step-.*\.json$/.test(f)).sort();
  } catch {
    return null;
  }
  if (!files.length) return null;
  const abs = path.join(undoAbs(root), files[files.length - 1]);
  const raw = await fs.readFile(abs, 'utf8');
  const entry = JSON.parse(raw);
  if (entry.checksum != null && (typeof entry.undo_library!=='string' || entry.checksum!==sha256(entry.undo_library)))
    throw new Error('撤销内容与保存时不一致');
  return { text: entry.undo_library || raw, historyId: entry.history_id, operation: entry.operation, remove: () => fs.rm(abs, { force: true }) };
}

export async function undoDepth(root) {
  try {
    return (await fs.readdir(undoAbs(root))).filter((f) => /^step-.*\.json$/.test(f)).length;
  } catch {
    return 0;
  }
}

/**
 * 写库（唯一入口）。
 * @param {string} root
 * @param {object} lib        会被就地更新 updated 字段
 * @param {{pushUndo?:boolean, backup?:boolean, log?:Function, source?:string}} [opts]
 * @returns {Promise<string>} 落盘的文本（指纹、断言都用得上）
 */
export async function writeLibrary(root, lib, opts = {}) {
  const { pushUndo: wantUndo = true, backup = true, log = noop, source = '', historyId } = opts;
  if (!lib || typeof lib !== 'object' || Array.isArray(lib)) throw new Error('writeLibrary: 库必须是对象');
  const target = libraryAbs(root);
  const previous = await fs.readFile(target, 'utf8').catch(error=>{if(error.code==='ENOENT')return null; throw error;});
  let previousLibrary;
  try { previousLibrary = JSON.parse(previous?.replace(/^\uFEFF/, '') || 'null'); } catch {}
  updateReminderEpochs(previousLibrary, lib);

  // 关键顺序：先盖时间戳，再序列化。旧代码反着来，所以落盘的 updated 永远慢一拍。
  const updated = cstParts().date;
  lib.updated = updated;
  delete lib.automatic_undo;
  const remember=wantUndo && Array.isArray(previousLibrary?.watching);
  if(remember)lib.undo_step=randomBytes(16).toString('hex');
  else if(opts.automaticCatchup && previousLibrary?.undo_step)lib.undo_step=previousLibrary.undo_step;
  else if(source!=='undo')delete lib.undo_step;
  for (const entry of lib.watching || []) {
    if (entry.watch_mode !== 'catchup' || entry.watch_mode_manual) delete entry.auto_catchup;
  }
  if (opts.automaticCatchup && previous) {
    lib.automatic_undo = { base: automaticUndoBase(previousLibrary) ?? sha256(previous),
      fingerprint: sha256(JSON.stringify(lib)) };
  }
  const text = JSON.stringify(lib, null, 2) + '\n';

  // 护栏一：编码坏掉的库一旦落盘就是「追番全没、名字变乱码」，宁可不写。
  if (text.includes('\uFFFD')) throw new Error('refuse to write: library contains U+FFFD (encoding damage)');
  // 护栏二：序列化结果必须能再解析（NaN / 循环引用之类的问题在这里拦下）
  try {
    JSON.parse(text);
  } catch (e) {
    throw new Error('refuse to write: serialized library is not valid JSON (' + e.message + ')');
  }

  const backedUp=!backup || previous==null || await backupLibrary(root,{log,required:!!opts.requireBackup});
  await writeFileAtomic(target, text, { encoding: 'utf8' });
  const snapshot=remember && await pushUndo(root,previous,{log,historyId,operation:lib.undo_step});
  if(opts.receipt){opts.receipt.undo_available=!!snapshot;opts.receipt.backup_saved=backedUp;}

  const watching = Array.isArray(lib.watching) ? lib.watching.length : 0;
  const hash = createHash('sha1').update(text, 'utf8').digest('hex').slice(0, 10);
  log('info', `写库${source ? '（' + source + '）' : ''}：updated=${updated} watching=${watching} bytes=${Buffer.byteLength(text, 'utf8')} sha1=${hash}`);
  return text;
}

/** 列出可用备份（固定 .bak 在前，其余按名字倒序 = 新的在前） */
export async function listBackups(root) {
  const out = [];
  const fixed = libraryAbs(root) + '.bak';
  try {
    const st = await fs.stat(fixed);
    out.push({ name: BACKUP_FIXED, size: st.size, mtime: st.mtimeMs, fixed: true });
  } catch { /* 还没备份过 */ }
  const dir = backupAbs(root);
  try {
    for (const f of (await fs.readdir(dir)).sort(rollingOrder).reverse()) {
      if (!/^library-.*\.json$/.test(f)) continue;
      const st = await fs.stat(path.join(dir, f));
      out.push({ name: f, size: st.size, mtime: st.mtimeMs, fixed: false });
    }
  } catch { /* 没有 backups 目录 */ }
  return out;
}

/** 备份文件的绝对路径；名字不合法或不在清单里返回 null（白名单，挡 ../） */
export async function backupPath(root, name) {
  const safe = /^[A-Za-z0-9._-]+$/.test(name);
  if (!safe) return null;
  const known = await listBackups(root);
  if (!known.some((b) => b.name === name)) return null;
  return name === BACKUP_FIXED
    ? libraryAbs(root) + '.bak'
    : path.join(backupAbs(root), name);
}

/**
 * 从备份恢复：核对预览的版本 → 校验 → 单独留存当前文件原始字节 → 原子落盘。
 * 旧实现直接 fs.writeFile，既不留撤销点也不更新 updated，还把「恢复前」的坏数据
 * 写进了 .bak —— 等于把唯一的退路也污染了。
 */
export async function restoreLibrary(root, name, opts = {}) {
  const { lib, revision } = await readBackup(root, name);
  if(opts.expectedRevision && opts.expectedRevision!==revision)
    throw Object.assign(new Error('选中的备份已经改变，请重新核对后再恢复。'),{code:'ESTALEBACKUP'});
  const { validateRestorableLibrary } = await import('./migration.mjs');
  validateRestorableLibrary(lib);
  const original=await fs.readFile(libraryAbs(root)).catch(e=>{if(e.code!=='ENOENT')throw e;return null;});
  let current=null;
  if(original){
    try{current=JSON.parse(original.toString('utf8').replace(/^\uFEFF/,''));}catch{}
    const recovery=await preserveBeforeRestore(root,original);
    opts.log?.('info','恢复前原始文件副本 '+recovery);
  }
  if (current?.void_history) lib.void_history = current.void_history;
  if (current) {
    if (current.history_retractions) lib.history_retractions = current.history_retractions;
    else delete lib.history_retractions;
  }
  await writeLibrary(root, lib, { ...opts, backup: false, source: 'restore:' + name });
  return lib;
}

export async function readBackup(root, name) {
  const src = await backupPath(root, name);
  if (!src) {
    const err = new Error('没有这份备份：' + name);
    err.code = 'ENOBACKUP';
    throw err;
  }
  const raw = await fs.readFile(src, 'utf8');
  let lib;
  try {
    lib = JSON.parse(raw.replace(/^\uFEFF/, ''));
  } catch (e) {
    const err = new Error('备份文件不是合法 JSON：' + e.message);
    err.code = 'EBADBACKUP';
    throw err;
  }
  if (!Array.isArray(lib?.watching)) {
    const err = new Error('备份里没有 watching 数组，拒绝覆盖');
    err.code = 'EBADBACKUP';
    throw err;
  }
  return { lib, revision: createHash('sha256').update(raw).digest('hex') };
}

/** 供工具脚本用：把任意对象写成规范的库文件（不做备份/撤销） */
export async function writeLibraryRaw(root, lib) {
  await writeJsonAtomic(libraryAbs(root), lib);
}
