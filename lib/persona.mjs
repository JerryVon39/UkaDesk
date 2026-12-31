/**
 * 新用户沿用栞的默认称呼。显式设置的称呼仍归用户的番库所有。
 * 保留旧 API 的 reserved 字段，角色自身的固定用语由角色包定义。
 */
export const DEFAULT_NICKNAME = '邻座';
export const RESERVED_TERMS = Object.freeze({selfRef: '栞', club: '小影院'});
const MAX_LEN = 12;

/**
 * 校验并规整用户输入的称呼。
 * 返回 `{ ok: true, value }` 或 `{ ok: false, error }`。
 *
 * 限制不严：中文、日文、英文、数字、空格都行，但不要换行/制表符（会撑坏气泡），
 * 也不要太长（气泡宽度有限，12 个字已经够长）。
 */
export function normalizeNickname(raw) {
  if (typeof raw !== 'string') return { ok: false, error: '称呼必须是字符串' };
  const s = raw.replace(/[\r\n\t]/g, ' ').replace(/\s+/g, ' ').trim();
  if (!s) return { ok: false, error: '称呼不能为空' };
  if ([...s].length > MAX_LEN) return { ok: false, error: `称呼最多 ${MAX_LEN} 个字` };
  if (/[{}]/.test(s)) return { ok: false, error: '称呼里不能有花括号（会和占位符打架）' };
  return { ok: true, value: s };
}

/** 从番组库里取当前称呼（读不到就用默认值） */
export function addressOf(lib) {
  const own = normalizeNickname(lib?.user?.nickname_for_tiara);
  if (own.ok) return own.value;
  const v = lib?.user?.nickname_for_pet;
  if (typeof v === 'string' && ['会長', '会长'].includes(v.trim())) return DEFAULT_NICKNAME;
  const r = normalizeNickname(v);
  return r.ok ? r.value : DEFAULT_NICKNAME;
}

/** 给面板 `/api/state` 用的一小包信息 */
export function personaInfo(lib) {
  return {
    address: addressOf(lib),
    default: DEFAULT_NICKNAME,
    reserved: RESERVED_TERMS,
    max_len: MAX_LEN,
  };
}
