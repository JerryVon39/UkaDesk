import {characterId,installedPacks} from './character-packs.mjs';
import fs from 'node:fs/promises';
import path from 'node:path';
import { createHash, randomBytes } from 'node:crypto';
import { writeFileAtomic, writeJsonAtomic } from './atomic.mjs';
import { historyIdValid, historyRetractions } from './history-retract.mjs';
import { validEpisodeExtras } from './watch-episodes.mjs';
import { WATCH_STATES } from './watch-lifecycle.mjs';
import { updateReminderEpochs } from './reminder-snooze.mjs';
import { desktopAppearance, portraitChoices } from './desktop-appearance.mjs';

export const MIGRATION_LIMIT = 16 * 1024 * 1024;
const FORMAT = 'tiara-migration';
const HISTORY = /^history(?:-\d{4})?\.jsonl$/;
const UNDO = /^undo\/step-[\w.-]+\.json$/;
const JOURNAL = '.migration-pending.json';
const COMPANION_IMPORT = 'companion-import.json';
const LAST_NOTE_SECOND = 253402214399;
const STORIES = ['first-page', 'after-credits', 'next-season', 'two-cups', 'after-duty', 'president-note'];
const SETTINGS = ['clock', 'pet_scale', 'power_save', 'birthday', 'quiet_start', 'quiet_end', 'catchup_goal',
  'quiet_work_start', 'quiet_work_end', 'quiet_weekend_start', 'quiet_weekend_end', 'reminder_lead', 'season_backup'];
const privateKey = /^(?:bgm|bangumi|credentials?|(?:access|refresh|bgm|bangumi)?token|password|passwd|(?:client)?secret|proxy(?:url|password|user)?|authorization|apikey|cookie)$/i;
const record = value => value !== null && typeof value === 'object' && !Array.isArray(value);
const fileAt = (root, name) => path.join(root, 'data', name);
const revisionOf = value => createHash('sha256').update(JSON.stringify(value)).digest('hex');
const targetName = name => ['library.json', 'settings.json', COMPANION_IMPORT].includes(name) || HISTORY.test(name) || UNDO.test(name);
const textField = (value, max) => typeof value === 'string' ? value.slice(0, max) : null;
const scaleValue = value => typeof value === 'number' && Number.isFinite(value) && value >= 0.5 && value <= 2 ? value : null;

// Keep display, mouse and speech settings portable without exporting hardware IDs.
function playbackPreferences(a) {
  if (!record(a)) return {};
  const fields = {};
  if ([30,60,90,120].includes(a.playback_fps)) fields.playback_fps = a.playback_fps;
  if ([0,1,2].includes(a.pointer_follow)) fields.pointer_follow = a.pointer_follow;
  if (Number.isInteger(a.speech_rate) && Math.abs(a.speech_rate) <= 2) fields.speech_rate = a.speech_rate;
  for (const key of ['live_mouth','speech_muted','auto_local_voice']) {
    if (typeof a[key] === 'boolean') fields[key] = a[key];
  }
  return fields;
}

function desktopProfile(value) {
  if (!record(value)) return undefined;
  const profile = {};
  if (Array.isArray(value.notes)) {
    const ids = new Set();
    profile.notes = [];
    for (const note of value.notes) {
      if (!record(note) || typeof note.Id !== 'string' || !/^[\da-f]{32}$/i.test(note.Id) ||
          typeof note.Text !== 'string' || !note.Text.trim() || note.Text.length > 240) continue;
      const key = note.Id.toLowerCase();
      if (ids.has(key)) continue;
      ids.add(key);
      const clean = { Id: note.Id, Text: note.Text, ShowId: textField(note.ShowId, 200),
        ShowName: textField(note.ShowName, 160), Done: note.Done === true };
      if (Number.isSafeInteger(note.DueAt) && note.DueAt > 0 && note.DueAt <= LAST_NOTE_SECOND) {
        clean.DueAt = note.DueAt;
        if (Number.isSafeInteger(note.NotifiedAt) && note.NotifiedAt >= clean.DueAt && note.NotifiedAt <= LAST_NOTE_SECOND)
          clean.NotifiedAt = note.NotifiedAt;
      }
      profile.notes.push(clean);
      if (profile.notes.length === 30) break;
    }
  }
  if (Array.isArray(value.favorites)) {
    profile.favorites = [...new Set(value.favorites.filter(line =>
      typeof line === 'string' && line.trim() && line.length <= 320))].slice(0, 50);
  }
  const a = value.appearance;
  if (record(a)) {
    const shell = typeof a.shell === 'string' && a.shell.length <= 255 &&
      !/^[.]|[\\/:*?"<>|\x00-\x1f]|[. ]$/.test(a.shell) && a.shell.trim() ? a.shell : 'master';
    profile.appearance = { ...portraitChoices(a), ...playbackPreferences(a), shell,
      theme: Number.isInteger(a.theme) && a.theme >= 0 && a.theme <= 3 ? a.theme : 3,
      size: Number.isInteger(a.size) ? boundedInt(a.size, 2) : 1, scale: scaleValue(a.scale) ?? 1 };
    if (Number.isInteger(a.bubble_time)) profile.appearance.bubble_time = boundedInt(a.bubble_time, 3);
    for (const key of ['reduce_motion', 'idle_chatter', 'hourly_chatter', 'auto_poses', 'rest_poses']) {
      if (typeof a[key] === 'boolean') profile.appearance[key] = a[key];
    }
  }
  return profile;
}

function validDate(value) {
  return typeof value === 'string' && /^\d{4}-\d{2}-\d{2}$/.test(value) &&
    Number.isFinite(Date.parse(value)) && new Date(value).toISOString().slice(0, 10) === value;
}

const boundedInt = (value, max) => Number.isInteger(value) ? Math.min(max, Math.max(0, value)) : 0;

function lampProgress(value) {
  if (!record(value) || !Number.isInteger(value.page) || value.page < 0 || value.page > 4 ||
      (value.page <= 2 ? value.choice !== 0 : ![1, 2].includes(value.choice))) return;
  return { page: value.page, choice: value.choice };
}

function companionMemory(value) {
  if (!record(value)) return null;
  const memory = {};
  const first = value.first_seen;
  const counters={};
  if(record(value.counters)){
    for(const key of ['nade_today','nade_total','poke_today','poke_total','hug_total','chat_count','ritual_total','nosebleed_total']){
      const v=value.counters[key];
      if(/^\d{1,9}$/.test(String(v)))counters[key]=String(v);
    }
    if(validDate(value.counters.v_date))counters.v_date=value.counters.v_date;
  }
  if(Object.keys(counters).length)memory.counters=counters;
  const lamp = lampProgress(value.last_lamp);
  if (lamp) memory.last_lamp = lamp;
  if (validDate(first)) memory.first_seen = first;
  if (validDate(value.first_duty) || value.first_duty === '') memory.first_duty = value.first_duty;
  const letter = value.new_year_letter;
  if (record(letter) && validDate(letter.received) && /-01-0[1-7]$/.test(letter.received))
    memory.new_year_letter = { received: letter.received, read: letter.read === true, announced: letter.announced === true };
  const affinity = typeof value.affinity === 'string' && /^\d{1,3}$/.test(value.affinity) ? Number(value.affinity) : value.affinity;
  if (Number.isInteger(affinity) && affinity >= 0 && affinity <= 100) memory.affinity = affinity;
  const day = value.affinity_daily;
  if (record(day) && validDate(day.date)) {
    const activity = ['tea', 'duty'].includes(day.activity) ? day.activity : null;
    memory.affinity_daily = { date: day.date, touch: boundedInt(day.touch, 3), activity,
      activity_points: activity ? boundedInt(day.activity_points, 2) : 0, story: boundedInt(day.story, 100) };
  }
  if (record(value.stories) || Object.keys(memory).length) {
    memory.stories = Object.fromEntries([...STORIES,
      ...Object.keys(value.stories||{}).filter(k=>/^tiara-[a-z0-9_-]{1,60}$/.test(k))]
      .filter(key => [0, 1, 2].includes(value.stories?.[key]))
      .map(key => [key, value.stories[key]]));
  }
  return Object.keys(memory).length ? memory : null;
}

export function redactCredentials(value) {
  if (Array.isArray(value)) return value.map(redactCredentials);
  if (!record(value)) return value;
  return Object.fromEntries(Object.entries(value).filter(([key]) =>
    !privateKey.test(key.replace(/[-_]/g, '')) && !['__proto__', 'constructor', 'prototype'].includes(key))
    .map(([key, item]) => [key, redactCredentials(item)]));
}

export function validateRestorableLibrary(library) {
  const watchLists = WATCH_STATES;
  const validRows = rows => Array.isArray(rows) && rows.every(row =>
    record(row) && (typeof row.id === 'number' || typeof row.id === 'string') && String(row.id).length > 0);
  if (!record(library) || !validRows(library.watching) ||
      watchLists.some(key => library[key] != null && !validRows(library[key])) ||
      (library.weekday != null && (!record(library.weekday) ||
        Object.entries(library.weekday).some(([day, rows]) => !/^[1-7]$/.test(day) || !validRows(rows)))) ||
      watchLists.some(key => (library[key] || []).some(row => row.schedule_adjustments != null &&
        (!Array.isArray(row.schedule_adjustments) || row.schedule_adjustments.some(change => !record(change)))))) {
    throw new Error('番库结构无效，无法导入');
  }
  const entries = watchLists.flatMap(key => library[key] || []);
  const ids = new Set(entries.map(entry => String(entry.id)));
  if (ids.size!==entries.length) throw new Error('不同分组或同一分组有重复的番剧编号。');
  const aliases = new Set();
  const roundIds = new Set();
  const whole = value => Number.isSafeInteger(value) && value >= 0;
  for (const entry of entries) {
    const name = String(entry.name_cn || entry.name || entry.id).slice(0, 100);
    const count=value=>whole(value) || (typeof value==='string' && /^\d+$/.test(value) && whole(Number(value)));
    if ((entry.ep_status!=null && !count(entry.ep_status)) || (entry.eps!=null && !count(entry.eps)) ||
        (Number(entry.eps)>0 && Number(entry.ep_status)>Number(entry.eps)))
      throw new Error('「'+name+'」的已看进度或总话数无效');
    if (!validEpisodeExtras(entry)) throw new Error('「' + name + '」的跳集记录无效');
    if (entry.history_ids != null && (!Array.isArray(entry.history_ids) ||
      entry.history_ids.some(id => {
        if (typeof id !== 'string' || !/^local-[\w-]{1,80}$/.test(id) || ids.has(id) || aliases.has(id)) return true;
        aliases.add(id);
        return false;
      }))) throw new Error('「' + name + '」的观看历史关联不正确');
    if (entry.rewatches != null && (!Array.isArray(entry.rewatches) ||
      entry.rewatches.some(round => {
        if (!record(round) || typeof round.id !== 'string' || !/^[a-f0-9-]{36}$/i.test(round.id) ||
            roundIds.has(round.id) || typeof round.started_at !== 'string' || !Number.isFinite(Date.parse(round.started_at)) ||
            !whole(round.ep_status) || (round.eps != null && (!whole(round.eps) || round.eps < 1 || round.ep_status > round.eps)) ||
            (round.finished_at != null && !validDate(round.finished_at)) || !validEpisodeExtras(round)) return true;
        roundIds.add(round.id);
        return false;
      }) || entry.rewatches.filter(round => !round.finished_at).length > 1))
      throw new Error('「' + name + '」的重看轮次格式无效');
  }
  if ((library.removed || []).some(entry => !WATCH_STATES.slice(0, -1).includes(entry.removed_from)))
    throw new Error('已移除条目缺少原本的番库状态');
  if ((library.void_history != null && (!Array.isArray(library.void_history) || !library.void_history.every(historyIdValid))) ||
      (library.history_retractions != null && (!Array.isArray(library.history_retractions) ||
        historyRetractions(library).length !== library.history_retractions.length ||
        new Set(library.history_retractions.map(row => row.id)).size !== library.history_retractions.length)))
    throw new Error('观看历史撤销关联无效');
}

// The unscoped companion record remains the original TIARA account.
// Pages survive a missing pack or retired story. Story keys are owned by
// the immutable id, never a display name or an installed directory count.
function stationProfiles(source) {
  if (source == null) return;
  if (!record(source)) throw new Error('独立陪伴档案格式不正确');
  const result={};
  for (const [id,page] of Object.entries(source)) {
    if (!characterId(id) || id==='tiara' || !record(page) || !record(page.vars) || !record(page.stories))
      throw new Error('无法识别该伙伴的陪伴档案');
    const data=companionMemory({ ...page, first_seen:page.vars.first_seen, affinity:page.vars.affinity });
    const vars={};
    if (data.first_seen) vars.first_seen=data.first_seen;
    if (data.affinity != null) vars.affinity=String(data.affinity);
    if (page.vars.affinity!=null && data.affinity==null)throw new Error('独立好感值无效');
    for (const [k,v] of Object.entries(page.vars)) {
      if (['nade_today','nade_total','poke_today','poke_total','hug_total','chat_count','ritual_total'].includes(k)
        && /^\d{1,9}$/.test(String(v)))vars[k]=String(v);
      if (['v_date','ritual_date'].includes(k) && validDate(v))vars[k]=v;
      if (k==='ritual' && ['1','2'].includes(v))vars[k]=v;
      if (/^milestone_(7|30|100|200|365)$/.test(k) && ['0','1'].includes(v))vars[k]=v;
      if (/^say_[a-z_]{1,24}$/.test(k) && (validDate(v) || /^\d{1,19}$/.test(String(v)) || (typeof v==='string' && validDate(v.slice(0,10)) && /^.{10} (?:[01]\d|2[0-3]):[0-5]\d:[0-5]\d$/.test(v))))vars[k]=String(v);
    }
    const stories={};
    for(const [k,v] of Object.entries(page.stories)){
      if(!k.startsWith(id+'-') || !/^[a-z0-9_-]{1,60}$/.test(k.slice(id.length+1))||![0,1,2].includes(v))throw new Error('剧情记录与角色不符');
      stories[k]=v;
    }
    if (page.last_lamp && !data.last_lamp)throw new Error('伙伴故事书签无效');
    const clean={vars,stories,last_boot_date:validDate(page.last_boot_date)?page.last_boot_date:'',
      affinity_daily:data.affinity_daily || {},first_duty:data.first_duty || ''};
    if (data.last_lamp)clean.last_lamp=data.last_lamp;
    if (data.new_year_letter)clean.new_year_letter=data.new_year_letter;
    if (Array.isArray(page.favorite_lines))clean.favorite_lines=desktopProfile({favorites:page.favorite_lines}).favorites;
    result[id]=clean;
  }
  return Object.keys(result).length ? result : undefined;
}
function incomingProfiles(prior, update) {
  const merged={...prior};
  for(const [id,p] of Object.entries(update||{})){
    const favorites=p.favorite_lines??prior?.[id]?.favorite_lines;
    merged[id]={...p,...(favorites?{favorite_lines:favorites}:{})};
  }
  return Object.keys(merged).length?merged:undefined;
}


export function parseMigration(input) {
  if (!record(input) || input.format !== FORMAT || input.schema !== 1) throw new Error('无法识别 UkaDesk 或 TIARA 数据迁移文件');
  const { library, settings = {}, history = {} } = input;
  validateRestorableLibrary(library);
  if (!record(settings) || !record(history) || Object.entries(history).some(([name, rows]) =>
    !HISTORY.test(name) || !Array.isArray(rows) || rows.some(row => !record(row)))) {
    throw new Error('设置或观看历史格式无效，无法导入');
  }
  const companion = companionMemory(input.companion);
  const profiles=stationProfiles(input.companion_profiles);
  const exportedLibrary = redactCredentials(library);
  delete exportedLibrary.history_commit;
  delete exportedLibrary.automatic_undo;
  delete exportedLibrary.undo_step;
  const desktop = desktopProfile(input.desktop);
  const exportedSettings = Object.fromEntries(SETTINGS.filter(key => Object.hasOwn(settings, key) &&
    ['string', 'number', 'boolean'].includes(typeof settings[key])).map(key => [key, settings[key]]));
  if (desktop) delete exportedSettings.pet_scale;
  return {
    format: FORMAT, schema: 1, library: exportedLibrary,
    settings: exportedSettings,
    history: redactCredentials(history),
    ...(companion ? { companion } : {}),
    ...(profiles?{companion_profiles:profiles}:{}),
    ...(desktop ? { desktop } : {}),
    ...(typeof input.source_version === 'string' && /^\d+\.\d+\.\d+$/.test(input.source_version) ?
      { source_version: input.source_version } : {}),
    ...(typeof input.created_at === 'string' && Number.isFinite(Date.parse(input.created_at)) ?
      { created_at: new Date(input.created_at).toISOString() } : {}),
  };
}

export function migrationSummary({ library, history, companion, companion_profiles },root) {
  const known=root?installedPacks(root).byId:null;
  return { watching: library.watching.length, paused: library.paused?.length || 0, planned: library.planned?.length || 0,
    archived: library.archived?.length || 0, history: Object.values(history).reduce((n, rows) => n + rows.length, 0),
    ...(library.removed?.length ? { removed: library.removed.length } : {}),
    ...(companion_profiles?{profiles:Object.entries(companion_profiles).map(([id,p])=>({
      id,installed:known?known.has(id):undefined,name:known?.get(id)?.name ?? (known?id+'（未安装，保留手账）':id), affinity:Number(p.vars.affinity||0),
      stories:Object.keys(p.stories).length+Number(Boolean(p.last_lamp)), favorites:p.favorite_lines?.length
    }))}:{}),
    ...(companion ? { companion: { first_seen: companion.first_seen, affinity: companion.affinity,
      stories: Object.keys(companion.stories).length + Number(Boolean(companion.last_lamp)) } } : {}),
  };
}

export function migrationChanges(current, incoming) {
  function entries(data) {
    const list = new Map();
    for (const state of WATCH_STATES) {
      const items = data.library[state];
      if (!Array.isArray(items)) continue;
      for (const item of items) if (item?.id != null) list.set(String(item.id), { state, item });
    }
    return list;
  }
  const before = entries(current), after = entries(incoming);
  const totals = { added: 0, replaced: 0, removed: 0, kept: 0 };
  const examples = [];
  for (const id of new Set([...before.keys(), ...after.keys()])) {
    const old = before.get(id), next = after.get(id);
    const change = !old ? 'added' : !next ? 'removed' : revisionOf(old) === revisionOf(next) ? 'kept' : 'replaced';
    totals[change] += 1;
    const item = next?.item || old.item;
    if (change !== 'kept' && examples.length < 20) examples.push({ change, title: item.name_cn || item.name || id,
      before: old && { state: old.state, seen: old.item.ep_status },
      after: next && { state: next.state, seen: next.item.ep_status } });
  }
  return { totals, examples, companion: incoming.companion || incoming.companion_profiles ? 'replaced' : 'kept' };
}

async function readOptional(file) {
  try { return await fs.readFile(file, 'utf8'); }
  catch (error) { if (error.code !== 'ENOENT') throw error; return null; }
}

async function listOptional(dir) {
  try { return await fs.readdir(dir); }
  catch (error) { if (error.code !== 'ENOENT') throw error; return []; }
}

export async function migrationState(root) {
  const dir = path.join(root, 'data');
  const names = ['library.json', 'settings.json', COMPANION_IMPORT, ...(await listOptional(dir)).filter(name => HISTORY.test(name)),
    ...(await listOptional(path.join(dir, 'undo'))).map(name => 'undo/' + name).filter(name => UNDO.test(name))].sort();
  const files = Object.fromEntries(await Promise.all(names.map(async name => [name, await readOptional(fileAt(root, name))])));
  const history = Object.fromEntries(names.filter(name => HISTORY.test(name)).map(name => [
    name, (files[name] || '').split(/\r?\n/).filter(line => line.trim()).map(line => JSON.parse(line.replace(/^\uFEFF/, ''))),
  ]));
  const parse = name => JSON.parse((files[name] || '{}').replace(/^\uFEFF/, ''));
  // The desktop owns state.json. An unclaimed import represents the current memory until the desktop applies it.
  const state = JSON.parse(((await readOptional(fileAt(root, 'state.json'))) || '{}').replace(/^\uFEFF/, '')) || {};
  const pending = parse(COMPANION_IMPORT) || {};
  const unclaimed = pending.id && pending.id !== state.companion_import ? pending : {};
  const live = { counters:state.vars, first_seen: state.vars?.first_seen, affinity: state.vars?.affinity,
    stories: state.stories, last_lamp: state.last_lamp, affinity_daily: state.affinity_daily,
    first_duty: state.first_duty, new_year_letter: state.new_year_letter };
  const settings = parse('settings.json');
  const data = parseMigration({ format: FORMAT, schema: 1, library: parse('library.json'), settings, history,
    companion_profiles: incomingProfiles(stationProfiles(state.companion_profiles),stationProfiles(unclaimed.companion_profiles)),
    companion: unclaimed.companion ? {last_lamp:live.last_lamp,counters:live.counters, ...unclaimed.companion} : live });
  const committed = desktopAppearance(settings.desktop_appearance);
  const desktop = desktopProfile({ notes: state.desktop_notes || [], favorites: state.favorite_lines || [], appearance: {
    shell: state.desktop_shell, theme: state.bubble_theme, size: state.bubble_size,
    bubble_time: state.bubble_time, reduce_motion: state.reduce_motion,
    ...portraitChoices(state), ...playbackPreferences(state), ...committed, ...unclaimed.desktop?.appearance,
    scale: scaleValue(unclaimed.desktop?.appearance?.scale) ?? scaleValue(settings.pet_scale) ?? Number(state.pet_scale),
    idle_chatter: unclaimed.desktop?.appearance?.idle_chatter ?? state.idle_chatter,
    hourly_chatter: unclaimed.desktop?.appearance?.hourly_chatter ?? state.hourly_chatter,
    auto_poses: unclaimed.desktop?.appearance?.auto_poses ?? state.auto_poses,
    rest_poses: unclaimed.desktop?.appearance?.rest_poses ?? state.rest_poses,
  }, ...(unclaimed.desktop?.notes ? { notes: unclaimed.desktop.notes } : {}),
  ...(unclaimed.desktop?.favorites ? { favorites: unclaimed.desktop.favorites } : {}) });
  return { data, desktop, pending: unclaimed, files,
    revision: revisionOf({ files, companion: data.companion, profiles:data.companion_profiles, desktop }) };
}

export const migrationSourceRevision = revisionOf;

export function migrationExport(current, scope) {
  const fields = new Set((scope||'').split(','));
  const payload=structuredClone(current.data);
  if (!fields.has('favorites')) for(const p of Object.values(payload.companion_profiles||{}))delete p.favorite_lines;
  if (scope == null) return payload;
  return parseMigration({ ...payload, created_at: new Date().toISOString(),
    desktop: Object.fromEntries(Object.entries(current.desktop).filter(([key]) => fields.has(key))) });
}

export async function desktopRestorePlan(root, current, desktop) {
  if (!desktop) return null;
  const plan = {};
  if (desktop.notes) {
    const summarizeNotes = notes => {
      const scheduled = notes.filter(note => note.DueAt).length;
      return { total: notes.length, done: notes.filter(note => note.Done).length, ...(scheduled ? { scheduled } : {}) };
    };
    plan.notes = { current: summarizeNotes(current.desktop.notes), incoming: summarizeNotes(desktop.notes) };
  }
  if (desktop.favorites) {
    plan.favorites = { current: current.desktop.favorites.length, incoming: desktop.favorites.length };
  }
  if (desktop.appearance) {
    const requested = desktop.appearance.shell;
    const dir = path.join(root, 'shell');
    const index=installedPacks(root);
    const present = requested==='master' || index.byShell.has(requested) ||
      (!requested.includes('--') && !index.catalog.reserved.includes(requested) &&
       (await listOptional(dir)).includes(requested) && (await fs.stat(path.join(dir,requested,'surface0.png')).catch(()=>null))?.isFile());
    plan.appearance = { current: current.desktop.appearance, incoming: desktop.appearance,
      effective_shell: present ? requested : 'master', missing_shell: !present };
  }
  return plan;
}

async function writeFiles(root, files) {
  // Publish the library last, so desktop reminders keep rejecting stale snapshots during recovery.
  const entries = Object.entries(files).sort(([a], [b]) => Number(a === 'library.json') - Number(b === 'library.json'));
  for (const [name, text] of entries) {
    const dest = fileAt(root, name);
    if (text == null) await fs.rm(dest, { force: true });
    else await writeFileAtomic(dest, text, { encoding: 'utf8' });
  }
}

async function verifyMigrationFiles(root, files){
  for (const [name,expected] of Object.entries(files)){
    if(await readOptional(fileAt(root,name))!==expected)
      throw new Error('文件写入后核对失败：'+name);
  }
}
async function restoreJournal(root) {
  const file = fileAt(root, JOURNAL);
  const raw = await readOptional(file);
  if (raw == null) return;
  const { files, checksum:journalChecksum } = JSON.parse(raw);
  if (!record(files) || typeof files['library.json']!=='string' || !Object.hasOwn(files,'settings.json') ||
      Object.entries(files).some(([name, value]) =>
    !targetName(name) || (value !== null && typeof value !== 'string'))) throw new Error('迁移恢复日志无效');
  if(journalChecksum!=null && journalChecksum!==revisionOf(files))throw new Error('迁移日志内容不完整');
  const original=JSON.parse(files['library.json'].replace(/^\uFEFF/,''));
  if(!Array.isArray(original?.watching))throw new Error('迁移恢复文件缺少番库记录');
  await writeFiles(root, files);
  await verifyMigrationFiles(root, files);
  await fs.rm(file);
}
export async function recoverMigration(root) {
  try{await restoreJournal(root);}
  catch(error){throw Object.assign(new Error('迁移数据尚未安全恢复，请保留原文件。',{cause:error}),{code:'EMIGRATIONRECOVERY'});}
}

export async function importMigration(root, current, data, plan) {
  const backup = 'migration-' + new Date().toISOString().replace(/[:.]/g, '-') + '-' + randomBytes(4).toString('hex') + '.json';
  const original = { ...current.files };
  const next = Object.fromEntries(Object.keys(original).map(name => [name, null]));
  const desktop = { ...current.pending.desktop, ...data.desktop };
  if (plan?.appearance) desktop.appearance = {
    ...playbackPreferences(current.pending.desktop?.appearance),
    ...desktop.appearance, shell: plan.appearance.effective_shell
  };
  const companion = data.companion || current.pending.companion;
  const profiles=incomingProfiles(current.pending.companion_profiles,data.companion_profiles);
  next[COMPANION_IMPORT] = companion || profiles || Object.keys(desktop).length
    ? JSON.stringify({ id: randomBytes(16).toString('hex'), companion,
      ...(profiles?{companion_profiles:profiles}:{}),
      ...(Object.keys(desktop).length ? { desktop } : {}) }) + '\n'
    : original[COMPANION_IMPORT];
  const library = structuredClone(data.library);
  updateReminderEpochs(current.data.library, library, true);
  next['library.json'] = JSON.stringify(library, null, 2) + '\n';
  const settings = { ...data.settings };
  const previousSettings = JSON.parse((original['settings.json'] || '{}').replace(/^\uFEFF/, ''));
  const committed = desktopAppearance(previousSettings.desktop_appearance);
  if (committed) {
    const incoming = data.desktop?.appearance;
    settings.desktop_appearance = incoming ? {
      ...committed, ...portraitChoices(incoming), shell: desktop.appearance.shell, previous_shell: null, theme: incoming.theme, size: incoming.size,
      bubble_time: incoming.bubble_time ?? committed.bubble_time, reduce_motion: incoming.reduce_motion ?? committed.reduce_motion,
    } : committed;
  }
  if (data.desktop || desktop.appearance) settings.pet_scale = desktop.appearance?.scale ?? current.desktop.appearance.scale;
  next['settings.json'] = JSON.stringify(settings, null, 2) + '\n';
  for (const [name, rows] of Object.entries(data.history)) {
    if (!Object.hasOwn(original, name)) original[name] = null;
    next[name] = rows.map(row => JSON.stringify(row) + '\n').join('');
  }
  const journal = fileAt(root, JOURNAL);
  // Reusable export of the destination before replacement, separate from the crash journal.
  const saved=migrationExport(current,'notes,appearance,favorites');
  const backupFile=fileAt(root,'backups/'+backup);
  await writeJsonAtomic(backupFile,saved);
  if(JSON.stringify(JSON.parse(await fs.readFile(backupFile,'utf8')))!==JSON.stringify(saved))
    throw new Error('迁移前备份读回核对失败，未覆盖原番库。');
  const rollback={files:original,checksum:revisionOf(original)};
  await writeJsonAtomic(journal,rollback);
  try {
    if(JSON.stringify(JSON.parse(await fs.readFile(journal,'utf8')))!==JSON.stringify(rollback))
      throw new Error('迁移恢复记录写入不完整。');
    await writeFiles(root, next);
    await verifyMigrationFiles(root,next);
    await fs.rm(journal);
  } catch (error) {
    await recoverMigration(root);
    throw error;
  }
  return backup;
}
