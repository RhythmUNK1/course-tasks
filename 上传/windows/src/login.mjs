import { setTimeout as sleep } from 'node:timers/promises';
import { ensureEdge, releaseEdge } from './browser.mjs';
import { newPage } from './cdp.mjs';
import { applySession, cookiesFor, readSession, saveSession } from './session.mjs';

function authenticated(key, cookies) {
  const names = new Set(cookies.filter((cookie) => cookie.value).map((cookie) => cookie.name));
  if (key === 'ketangpai') return names.has('token');
  return (names.has('_uid') || names.has('UID')) &&
    ['_d', 'p_auth_token', 'cx_p_token'].some((name) => names.has(name));
}

export async function login(platforms, status) {
  if (!platforms.length) throw new Error('这个平台未启用');
  const browser = await ensureEdge({ headless: false });
  const { conn } = browser;
  const session = readSession({ allowInvalid: true });
  try {
    await applySession(conn, session, { missingOnly: true });
    const pages = await Promise.all(platforms.map(async ([key, platform]) => {
      const page = await newPage(conn);
      return { key, platform, page, confirmed: false };
    }));
    const navigations = pages.map(({ page, platform }) =>
      page.goto(platform.loginUrl || platform.home).catch(() => {}));
    if (pages.length) await pages[0].page.send('Page.bringToFront');

    const deadline = Date.now() + 12 * 60000;
    while (Date.now() < deadline && !conn.closed) {
      const { cookies } = await conn.send('Storage.getCookies');
      const { targetInfos } = await conn.send('Target.getTargets');
      const active = new Set(targetInfos.map((target) => target.targetId));
      let changed = false;
      for (const item of pages) {
        const relevant = cookiesFor(cookies, item.platform);
        if (!item.confirmed && authenticated(item.key, relevant)) {
          session[item.key] = relevant;
          item.confirmed = true;
          changed = true;
        }
      }
      if (changed) saveSession(session);
      const waiting = pages.filter(({ confirmed }) => !confirmed);
      if (!waiting.length) {
        status('Edge 登录会话已保存');
        await Promise.all(navigations);
        return 0;
      }
      if (waiting.every(({ page }) => !active.has(page.targetId))) break;
      status('在 Edge 登录：' + waiting.map(({ platform }) => platform.label).join('、'));
      await sleep(1500);
    }
  } catch (error) {
    if (!conn.closed) throw error;
  } finally {
    await releaseEdge(browser);
  }
  const anyConfirmed = platforms.some(([key]) => session[key]?.length);
  status(anyConfirmed ? '已保存完成登录的平台' : '尚未检测到登录，请再试一次');
  return anyConfirmed ? 0 : 4;
}
