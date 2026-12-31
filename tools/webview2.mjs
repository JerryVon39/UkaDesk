// Only the verified x64 WebView2 SDK files needed by the WPF host are staged.
// A clean build fetches the official NuGet archive. UKADESK_WEBVIEW2_NUPKG
// may point to an offline copy of that exact archive.
import { createHash } from 'node:crypto';
import { execFileSync } from 'node:child_process';
import fs from 'node:fs';
import path from 'node:path';

const version = '1.0.4402.50';
const archive = 'ce932a5fc2e49a050839434eec3d31f8ff0b7cb8e2ffcc79cb541b256f4b1f2b';
const id = 'microsoft.web.webview2';
const source = 'https://api.nuget.org/v3-flatcontainer/' + id + '/' + version + '/' + id + '.' + version + '.nupkg';
const hashes = {
  'Microsoft.Web.WebView2.Core.dll': 'e0d7ce1a7cd11f5ba3ca15986eef8fee405b40b72aa69d0fa98030baa910b9e7',
  'Microsoft.Web.WebView2.Wpf.dll': 'da9582c0b67b8b787ac66717c7d795bd36553f42bc0b76ce3e8d339a519a69f5',
  'WebView2Loader.dll': 'aab9cedc175f7c4173a864e4d8b5708ccde7a2bd5fd07ea7365e85944e6aaff3',
  'WebView2-LICENSE.txt': '0af8f1b807512aae39c2ac1aa4d0cae65cabecb6fd554b8439a5162a0d6eca55',
  'WebView2-NOTICE.txt': '106423785c5b7eba0a8e61d1837f2132e9c828e20ad530f565d981c1df60dd90',
};
export const webviewFiles = Object.keys(hashes);

export function checkedWebViewFile(dir, name) {
  const file = path.join(dir, name);
  if (!Object.hasOwn(hashes, name) || !fs.lstatSync(file).isFile()) throw new Error('Invalid WebView2 component: ' + name);
  const bytes = fs.readFileSync(file);
  if (createHash('sha256').update(bytes).digest('hex') !== hashes[name]) throw new Error('WebView2 SHA-256 mismatch: ' + name);
  return bytes;
}

export function ensureWebView(dir, scratch) {
  if (webviewFiles.every(name => {
    try { checkedWebViewFile(dir, name); return true; } catch { return false; }
  })) return;
  const powershell = path.join(process.env.SystemRoot || 'C:\\Windows', 'System32', 'WindowsPowerShell', 'v1.0', 'powershell.exe');
  const unpack = [
    "$ErrorActionPreference='Stop'",

    "$pkg=$env:UKADESK_WEBVIEW2_NUPKG",
    "if(!$pkg){",
    "  [Net.ServicePointManager]::SecurityProtocol=[Net.SecurityProtocolType]::Tls12",
    "  $pkg=Join-Path $env:UKA_BUILD_TMP 'WebView2.nupkg'",
    '  $client=[System.Net.WebClient]::new()',
    '  try { $client.DownloadFile($env:UKA_WEBVIEW2_URL, $pkg) } finally { $client.Dispose() }',
    "}",
    '$digest=[System.Security.Cryptography.SHA256]::Create()',
    '$stream=[System.IO.File]::OpenRead($pkg)',
    'try { $hash=[System.BitConverter]::ToString($digest.ComputeHash($stream)).Replace("-", "") } finally { $stream.Dispose(); $digest.Dispose() }',
    "if($hash -ine $env:UKA_WEBVIEW2_HASH){throw 'WebView2 archive SHA-256 mismatch'}",
    "[void][Reflection.Assembly]::Load('System.IO.Compression.FileSystem, Version=4.0.0.0, Culture=neutral, PublicKeyToken=b77a5c561934e089')",
    '$zip=[IO.Compression.ZipFile]::OpenRead($pkg)',
    'try {',
    "  foreach($part in 'lib/net462/Microsoft.Web.WebView2.Core.dll','lib/net462/Microsoft.Web.WebView2.Wpf.dll','runtimes/win-x64/native/WebView2Loader.dll','LICENSE.txt','NOTICE.txt'){",
    '    $entry=$zip.GetEntry($part)',
    "    if(!$entry -or $entry.Length -gt 2097152){throw 'Missing or invalid WebView2 component'}",
    "    $name=$entry.Name; if($name -like '*.txt'){$name='WebView2-'+$name}",
    '    [IO.Compression.ZipFileExtensions]::ExtractToFile($entry,(Join-Path $env:UKA_BUILD_TMP $name))',
    '  }',
    '} finally {$zip.Dispose()}'
  ].join('\n');
  execFileSync(powershell, ['-NoProfile', '-NonInteractive', '-Command', unpack], {
    windowsHide: true, stdio: 'inherit',
    env: { ...process.env, UKA_BUILD_TMP: scratch, UKA_WEBVIEW2_URL: source, UKA_WEBVIEW2_HASH: archive },
  });
  for (const name of webviewFiles) {
    const target = path.join(dir, name);
    if (fs.lstatSync(target, { throwIfNoEntry: false })?.isSymbolicLink()) throw new Error('Unexpected link: ' + target);
    fs.writeFileSync(target, checkedWebViewFile(scratch, name));
  }
}
