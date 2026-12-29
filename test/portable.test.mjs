import test from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs/promises';
import os from 'node:os';
import path from 'node:path';
import { execFile } from 'node:child_process';
import { promisify } from 'node:util';
import { fileURLToPath } from 'node:url';
import { readZip } from '../lib/zip.mjs';
import { publicRelease, RELEASE_PAGE, sspSnapshotWindow } from '../lib/release-info.mjs';

test('发行包使用全新库，配置/备份/撤销/生成台词都不泄露个人数据', async () => {
  const root = await fs.mkdtemp(path.join(os.tmpdir(), 'tiara-pack-test-'));
  const source = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..');
  for (const rel of ['tools', 'lib', 'package.json']) await fs.cp(path.join(source, rel), path.join(root, rel), { recursive: true });
  const pack = () => promisify(execFile)(process.execPath, [path.join(root, 'tools/pack_portable.mjs'), '--no-pet'], { windowsHide: true });
  await assert.rejects(pack(), error => /runtime\/node.exe/.test(error.stderr));
  await fs.mkdir(path.join(root, 'runtime'));
  await fs.copyFile(process.execPath, path.join(root, 'runtime', 'node.exe'));
  await fs.cp(path.join(source, 'assets/season-catalog'), path.join(root, 'assets/season-catalog'), { recursive: true });
  const secret = 'PRIVATE_FIXTURE_92726';
  for (const rel of ['data/library.json', 'data/bgm.json', 'data/history.jsonl', 'data/history-2025.jsonl', 'data/talks.json', 'data/state.json', 'data/backups/2026-11-09/bgm.json', 'data/undo/step-1.json', 'ghost/master/basis.dic', 'ghost/master/today.json', 'ghost/master/words.txt', 'ghost-yaya/master/basis.dic', 'shell/custom/surfaces.json', 'assets/private/surface0.png', 'private-snapshots/preview.png', 'tools/ImageTool.exe']) {
    await fs.mkdir(path.dirname(path.join(root, rel)), { recursive: true });
    await fs.writeFile(path.join(root, rel), JSON.stringify({ secret }));
  }
  await fs.copyFile(path.join(source, 'ghost/master/descript.txt'), path.join(root, 'ghost/master/descript.txt'));
  await pack();
  const pkg = JSON.parse(await fs.readFile(path.join(root, 'package.json')));
  const zip = readZip(await fs.readFile(path.join(root, `dist/UkaDesk-portable-${pkg.version}.zip`)));
  const allowed = ['data/library.json', 'data/settings.json', 'data/talks.json', 'data/today.json'];
  assert.deepEqual(zip.filter(x => x.name.startsWith('data/')).map(x => x.name).sort(), allowed.sort());
  assert.equal(zip.some(x => x.data.includes(Buffer.from(secret))), false);
  assert.deepEqual(JSON.parse(zip.find(x => x.name === 'data/library.json').data).watching, []);
  assert.ok(zip.some(x => x.name === 'assets/season-catalog/2019Q1.json'));
  assert.deepEqual(zip.filter(x => x.name.startsWith('ghost')).map(x => x.name).sort(),
    ['basis.dic', 'descript.txt', 'today.json', 'today.txt', 'yaya.txt'].map(name => `ghost/master/${name}`));
  assert.deepEqual(zip.filter(x => x.name.toLowerCase().endsWith('.exe')).map(x => x.name), ['runtime/node.exe']);
  assert.ok(zip.some(x => x.name === 'runtime/node.exe' && x.data.length > 0));
});

test('SSP 公开包是空库，只有私人快照含本机排片，且不能写进发行目录', async () => {
  const root = await fs.mkdtemp(path.join(os.tmpdir(), 'tiara-ssp-test-'));
  const source = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..');
  for (const rel of ['tools', 'lib', 'package.json', 'ghost/master/descript.txt', 'shell/master'])
    await fs.cp(path.join(source, rel), path.join(root, rel), { recursive: true });
  const descriptors = ['ghost/master/descript.txt', 'shell/master/descript.txt'];
  for (const name of descriptors) {
    const file = path.join(root, name);
    await fs.writeFile(file, (await fs.readFile(file, 'utf8')).replace(/\r\n/g, '\n'));
  }
  const title = 'PRIVATE_SSP_SHOW_6038';
  const credentials = 'PRIVATE_BGM_TOKEN_6038';
  await fs.mkdir(path.join(root, 'data'));
  await fs.writeFile(path.join(root, 'data/bgm.json'), JSON.stringify({ token: credentials }));
  await fs.writeFile(path.join(root, 'data/library.json'), JSON.stringify({
    user: { nickname_for_pet: '私人称呼' },
    watching: [{ id: 'local-fixture', name_cn: title, ep_status: 2, eps: 9, air_weekday: 1, air_time_cst: '25:30', accessToken: credentials }],
    weekday: { 1: [{ id: 'local-fixture', name_cn: title, time_cst: '25:30' }] },
  }));
  await fs.writeFile(path.join(root, 'ghost/master/today.json'), title);
  const pack = (...args) => promisify(execFile)(process.execPath, [path.join(root, 'tools/pack_ssp.mjs'), ...args], { windowsHide: true });
  await assert.rejects(pack('--private-snapshot', '--out', 'dist/private.zip'));
  await pack('--out', 'dist/public.zip');
  await pack('--private-snapshot', '--out', 'private-snapshots/private.zip');
  for (const [file, isPrivate] of [['dist/public.zip', false], ['private-snapshots/private.zip', true]]) {
    const entries = readZip(await fs.readFile(path.join(root, file)));
    assert.ok(entries.some(x => x.name === 'install.txt'));
    assert.ok(entries.some(x => x.name === 'ghost/master/basis.dic'));
    for (const name of descriptors) {
      const text = entries.find(entry => entry.name === name).data.toString('utf8');
      assert.match(text, /\r\n/);
      assert.doesNotMatch(text, /(?<!\r)\n|\r(?!\n)/);
    }
    assert.equal(entries.some(x => x.data.includes(Buffer.from(credentials))), false);
    assert.equal(entries.some(x => x.data.includes(Buffer.from(title))), isPrivate);
    assert.equal(entries.some(x => x.data.includes(Buffer.from('私人称呼'))), isPrivate);
    const snapshot = JSON.parse(entries.find(x => x.name === 'ghost/master/today.json').data);
    assert.equal(snapshot.all_shows.some(row => row.name_cn === title), isPrivate);
    if (isPrivate) {
      const coverage = sspSnapshotWindow(snapshot.date);
      const readme = entries.find(x => x.name === 'readme.txt').data.toString('utf8');
      assert.ok(readme.includes(coverage.from + ' 至 ' + coverage.to));
    }
  }
});

test('发行检查按版本排序，仅提供正式包和可验证的发布摘要', async () => {
  const api = 'https://api.github.com/repos/JerryVon39/';
  const release = (version, { repo = 'UkaDesk', prefix = 'UkaDesk', metadata, extra, asset } = {}) => {
    const page = RELEASE_PAGE.replace('/UkaDesk/', '/' + repo + '/');
    const make = kind => {
      const name = prefix + '-' + kind + '-' + version + '.zip';
      return { name, browser_download_url: page + '/download/v' + version + '/' + name,
        state: 'uploaded', digest: 'sha256:' + 'A'.repeat(64), size: 42, ...asset };
    };
    const expected = [api + 'UkaDesk', ...(repo === 'TIARA' ? [api + repo] : []), api + repo + '/releases/latest'];
    return async (url, options) => {
      assert.equal(url, expected.shift());
      assert.equal(options.headers.Authorization, undefined);
      assert.equal(options.redirect, 'error');
      if (url === api + 'UkaDesk' && repo === 'TIARA') return new Response('', { status: 404 });
      if (url === api + repo) return Response.json({ id: 1451638341, full_name: 'JerryVon39/' + repo,
        owner: { login: 'JerryVon39' }, ...metadata });
      return Response.json({ tag_name: 'v' + version, html_url: page + '/tag/v' + version,
        assets: [make('portable'), make('ssp')], ...extra });
    };
  };
  for (const repo of ['TIARA', 'UkaDesk']) for (const prefix of ['TIARA', 'UkaDesk']) {
    const info = await publicRelease('0.9.0', release('0.10.0', { repo, prefix }));
    assert.equal(info.update, true);
    assert.equal(info.url, 'https://github.com/JerryVon39/' + repo + '/releases/tag/v0.10.0');
    assert.deepEqual(info.assets.map(x => x.name), [prefix + '-portable-0.10.0.zip', prefix + '-ssp-0.10.0.zip']);
    assert.equal(info.assets[0].sha256, 'a'.repeat(64));
  }
  assert.equal((await publicRelease('0.11.0', release('0.10.0'))).update, false);
  for (const extra of [{ prerelease: true }, { draft: true }, { tag_name: 'v3.4.5/invalid' }])
    await assert.rejects(publicRelease('0.9.0', release('0.10.0', { extra })), /正式发行/);
  for (const metadata of [{ id: 1 }, { full_name: 'other/UkaDesk' }, { owner: { login: 'other' } }])
    await assert.rejects(publicRelease('0.9.0', release('0.10.0', { metadata })), /仓库身份/);
  await assert.rejects(publicRelease('0.9.0', release('0.10.0', { extra: { html_url: RELEASE_PAGE + '/tag/v0.11.0' } })), /发行来源/);
  for (const asset of [{ digest: null }, { digest: 'sha256:bad' }, { browser_download_url: 'https://example.invalid/ssp.zip' },
    { state: 'deleted' }, { name: 'UkaDesk-portable-0.11.0.zip' }])
    assert.deepEqual((await publicRelease('0.9.0', release('0.10.0', { asset }))).assets, []);
  await assert.rejects(publicRelease('0.9.0', async () => new Response('', { status: 429 })), /限制查询/);
  await assert.rejects(publicRelease('0.9.0', async () => new Response('', { status: 301 })), /无法返回/);
});
