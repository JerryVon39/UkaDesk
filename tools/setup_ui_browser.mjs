// Explicit, project-local browser provisioning. Never executes a downloaded installer.
import fs from 'node:fs';
import path from 'node:path';
import {execFileSync} from 'node:child_process';
import {Readable} from 'node:stream';
import {pipeline} from 'node:stream/promises';
import {version, archiveHash, browserCache, installRoot, sha256, verifiedBrowser} from './ui-browser.mjs';

if (process.platform !== 'win32' || process.arch !== 'x64') throw Error('需要 Windows x64。');
const url = 'https://storage.googleapis.com/chrome-for-testing-public/' + version + '/win64/chrome-win64.zip';

async function install() {
  if (fs.existsSync(installRoot)) return verifiedBrowser();
  fs.mkdirSync(browserCache, {recursive:true});
  const scratch = fs.mkdtempSync(path.join(browserCache, '.cft-setup-'));
  try {
    let archive = process.env.UKADESK_CFT_ZIP;
    if (archive) {
      if (!path.isAbsolute(archive) || !fs.lstatSync(archive).isFile()) throw Error('请指定已下载的官方压缩包绝对路径。');
    } else {
      archive = path.join(scratch, 'win64.zip');
      const response = await fetch(url, {redirect:'error',signal:AbortSignal.timeout(300000)});
      if (response.status !== 200) throw Error('浏览器下载失败 HTTP ' + response.status);
      await pipeline(Readable.fromWeb(response.body),fs.createWriteStream(archive,{flags:'wx'}));
    }
    if (await sha256(archive) !== archiveHash) throw Error('测试浏览器压缩包校验失败。');
    const stage = path.join(scratch,'unzipped');
    fs.mkdirSync(stage);
    execFileSync(path.join(process.env.SystemRoot || 'C:\\Windows','System32','tar.exe'),
      ['-xf',archive,'-C',stage],{windowsHide:true,stdio:'inherit'});
    await verifiedBrowser(stage);
    fs.renameSync(stage,installRoot);
  } finally {
    if (!fs.lstatSync(scratch).isSymbolicLink() &&
        path.dirname(fs.realpathSync(scratch)) === fs.realpathSync(browserCache) &&
        path.basename(scratch).startsWith('.cft-setup-'))
      fs.rmSync(scratch, {recursive:true,force:true});
  }
  return verifiedBrowser();
}
console.log('已核验 Chrome for Testing ' + version + ' · ' + await install());
