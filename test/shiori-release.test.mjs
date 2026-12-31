import test from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import {fileURLToPath} from 'node:url';
import {readPackCatalog, createPack, editPack, checkNewIdentity} from '../lib/character-packs.mjs';
import {playerFiles} from '../lib/player-files.mjs';
import {ghostDialogue} from '../lib/ghost.mjs';
import {addressOf} from '../lib/persona.mjs';
import {validateTalks} from '../lib/talks-validation.mjs';

const root = fileURLToPath(new URL('../', import.meta.url));
const load = rel => JSON.parse(fs.readFileSync(path.join(root,rel),'utf8'));
test('栞保留旧手账 ID，两种动态构图共用一个内置播放器', () => {
  const catalog=readPackCatalog(root), shiori=catalog.items.find(p=>p.id==='tiara');
  assert.ok(shiori);
  assert.equal(shiori.primary,'master');
  assert.equal(shiori.name,'栞');
  assert.equal(shiori.book.address,'邻座');
  const skins=Object.fromEntries(shiori.skins.map(v=>[v.shell,v]));
  assert.deepEqual(skins.master.automatic,{full:'tiara-a',half:'tiara-c',threshold:0.7});
  assert.equal(skins['tiara-a'].model,'shiori');
  assert.equal(skins['tiara-c'].model,'shiori');
  assert.equal(skins.tiara2.model,'');
  assert.equal(shiori.models.shiori.clips.length,14);
  assert.equal(Object.keys(shiori.motions.emotions).length,18);
  const files=playerFiles(root);
  assert.ok(files.includes('player/index.html'));
  assert.equal(new Set(files).size,files.length);
  assert.ok(files.every(f=>/^player\/[a-z0-9-]+\.(?:png|html|mjs)$/.test(f)));
});

test('SSP 使用当前称呼，每次只选一句初次问候，星期规则可触发', () => {
  const text=load('tools/release/talks.json');
  assert.deepEqual(validateTalks(text).issues,[]);
  const lib={user:{nickname_for_tiara:'灯光师',nickname_for_pet:'前辈'},watching:[],weekday:{},dropped:[],trivia:{}};
  assert.equal(addressOf(lib),'灯光师');
  const {events}=ghostDialogue(text,lib,new Date('2027-01-01T00:00:00Z'),{clock:'30h'});
  assert.equal(events.OnFirstBoot.length,text.firstBoot.length);
  assert.ok(events.OnFirstBoot.every(x=>x.text.includes('栞')&&!x.text.includes('\n')));
  assert.ok(events.OnBoot.some(x=>x.text.includes('灯光师')));
  assert.ok(text.rules.some(x=>x.when?.weekday?.includes(7)));
});

test('旧手账不会被新包复用，包内数据不能指定可执行脚本', t=>{
  const local=fs.mkdtempSync(path.join(os.tmpdir(),'uka-profile-'));
  t.after(()=>fs.rmSync(local,{recursive:true,force:true}));
  fs.mkdirSync(path.join(local,'data'));
  fs.writeFileSync(path.join(local,'data/state.json'),JSON.stringify({companion_profiles:{saved:{vars:{affinity:44}}}}));
  assert.throws(()=>checkNewIdentity(local,'saved'),/已有手账/);
  createPack(local,'reader','读者',path.join(root,'panel/icon-180.png'));
  const first=readPackCatalog(local).items[0];
  assert.equal(first.primary,'reader--default');
  assert.deepEqual(first.models,{});
  assert.throws(()=>editPack(local,'reader',first.revision,{skin:{key:'default',model:'untrusted.js'}}),/静态/);
  assert.equal(readPackCatalog(local).items[0].revision,first.revision);
  const file=path.join(local,'characters','reader','art.json');
  const art=JSON.parse(fs.readFileSync(file,'utf8'));
  art.skins[0].renderer='shiori';
  fs.writeFileSync(file,JSON.stringify(art));
  const checked=readPackCatalog(local);
  assert.equal(checked.items.length,0);
  assert.match(checked.issues.join(' '),/内置/);
});
