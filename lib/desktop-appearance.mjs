/** Validate the desktop appearance stored alongside the web panel's display scale. */
export function desktopScale(value) {
  return Number.isFinite(value) && value >= 0.5 && value <= 2 ? value : null;
}

const portraits = {
  portrait_a: ["default","behind","cross","point","hug","think","read","tea","hello","rub","stretch","turn"],
  portrait_c: ["default","hips","sign","hug","cover","tea","cheer","sit","knees","sleep","cross","behind","hello"],
};

// Stable pose key followed by expression, mouth and eye selections. Zero selects the original preset.
export function portraitChoices(source) {
  const choices = {};
  for (const [key, names] of Object.entries(portraits)) {
    const value = source?.[key];
    if (value === undefined) continue;
    const match = typeof value === 'string' && /^([a-z]+):([0-9]|1[0-6]):([0-4]):([0-2])$/.exec(value);
    if (!match || !names.includes(match[1])) return null;
    choices[key] = value;
  }
  return choices;
}

export function desktopAppearance(value) {
  const shellName = name => typeof name === 'string' && name.trim() && name.length <= 255 &&
    !/^[.]|[\\/:*?"<>|\x00-\x1f]|[. ]$/.test(name);
  const inRange = (n, max) => Number.isInteger(n) && n >= 0 && n <= max;
  if (!value || !shellName(value.shell) || (value.previous_shell !== null && !shellName(value.previous_shell)) ||
      !['top', 'normal', 'bottom'].includes(value.layer) || !inRange(value.theme, 3) || !inRange(value.size, 2) ||
      !inRange(value.bubble_time, 3) || typeof value.reduce_motion !== 'boolean' ||
      typeof value.hide_fullscreen !== 'boolean' || typeof value.recall_hotkey !== 'boolean') return null;
  const { shell, previous_shell, layer, theme, size, bubble_time, reduce_motion, hide_fullscreen, recall_hotkey } = value;
  const poses = portraitChoices(value);
  return poses && { shell, previous_shell, layer, theme, size, bubble_time, reduce_motion, hide_fullscreen, recall_hotkey, ...poses };
}
