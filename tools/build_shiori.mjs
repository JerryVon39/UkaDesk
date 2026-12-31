// Bind the shipped offline renderer to this particular executable.
import path from 'node:path';
import fs from 'node:fs';
import { fileURLToPath } from 'node:url';
import { createHash } from 'node:crypto';
import { playerFiles } from '../lib/player-files.mjs';

const root = fileURLToPath(new URL('../', import.meta.url));
const [flag,out] = process.argv.slice(2);
if (flag !== '--out' || !out || !path.isAbsolute(out)) throw Error('Usage: node tools/build_shiori.mjs --out <absolute-path>');
const entries = playerFiles(root).map(rel => {
  const digest = createHash('sha256').update(fs.readFileSync(path.join(root, rel))).digest('hex');
  return '      { "' + path.basename(rel) + '", "' + digest + '" }';
});
const source = [
  '// Generated for this build. Files in user-created packs never enter this list.',
  'using System.Collections.Generic;',
  'namespace UkagakaBangumi {',
  '  internal static class ShioriManifest {',
  '    internal static readonly Dictionary<string,string> Files=new Dictionary<string,string>() {',
  entries.join(',\n'),
  '    };',
  '  }',
  '}',
  ''
].join('\n');
fs.writeFileSync(out,source,{encoding:'utf8',flag:'wx'});
