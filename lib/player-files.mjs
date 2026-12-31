import fs from 'node:fs';
import path from 'node:path';

// Building and packaging use the same closed set. Neither character data nor
// new files left in the player directory can introduce executable resources.
const required = [
  'index.html', 'player.mjs', 'motion.mjs', 'body.mjs', 'clips.mjs',
  'gaze.mjs', 'motor.mjs', 'skull.mjs', 'stage.mjs',
  ...'atlas back brow crown curl ear lower0 nose pin skin temple'.split(' ').map(name => 'shiori-' + name + '.png'),
].sort();
export function playerFiles(root) {
  const dir = path.join(root, 'player');
  if (fs.lstatSync(dir).isSymbolicLink()) throw Error('播放器目录不能是链接');
  let bytes = 0;
  return required.map(name => {
    const file = path.join(dir, name);
    const stat = fs.lstatSync(file);
    bytes += stat.size;
    if (!stat.isFile() || stat.size < 1 || stat.size > 4096000 || bytes > 16 * 1024 * 1024)
      throw Error('播放器资源缺失或大小异常 ' + name);
    return 'player/' + name;
  });
}
