import { setTimeout as sleep } from 'node:timers/promises';

/** 页面就绪时马上继续，尚未就绪时在有限时间内重试。 */
export async function waitFor(check, timeout, interval = 150) {
  const deadline = performance.now() + timeout;
  do {
    const result = await check();
    if (result) return result;
    if (performance.now() >= deadline) return null;
    await sleep(interval);
  } while (performance.now() < deadline);
  return null;
}

/** 去 HTML 标签，压缩空白。 */
export function stripHtml(input) {
  if (!input) return '';
  return String(input)
    .replace(/<br\s*\/?>/gi, '\n')
    .replace(/<\/(p|div|li|tr)>/gi, '\n')
    .replace(/<[^>]+>/g, '')
    .replace(/&nbsp;/g, ' ')
    .replace(/&amp;/g, '&')
    .replace(/&lt;/g, '<')
    .replace(/&gt;/g, '>')
    .replace(/&quot;/g, '"')
    .replace(/&#39;/g, "'")
    .replace(/&bull;/g, '·')
    .replace(/[ \t]+/g, ' ')
    .replace(/\n{3,}/g, '\n\n')
    .trim();
}

/** 秒 / 毫秒时间戳统一成毫秒；0、空、无效都返回 null。 */
export function toMs(value) {
  const n = Number(value);
  if (!Number.isFinite(n) || n <= 0) return null;
  return n < 1e11 ? Math.round(n * 1000) : Math.round(n);
}

/** 文件名安全化。 */
export function safeName(s) {
  return String(s).replace(/[\\/:*?"<>|]+/g, '_').slice(0, 80);
}
