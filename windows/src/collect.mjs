import path from 'node:path';
import { ensureEdge, releaseEdge, PATHS } from './browser.mjs';
import { newPage } from './cdp.mjs';
import { applySession, cookiesFor, readJson, readSession, saveSession, writeAtomic } from './session.mjs';
import { taskLink } from './task-links.mjs';

export async function collect(platforms, status, progress = () => {}) {
  const file = path.join(PATHS.data, 'tasks.json');
  const previous = readJson(file, { tasks: [] });
  const cached = Array.isArray(previous?.tasks) ? previous.tasks : [];
  const session = readSession();
  const tasks = [];
  const outcomes = [];
  let sessionChanged = false;
  let browser;
  try {
    for (const [key, platform] of platforms) {
      const old = cached.filter((task) => task?.platform === key);
      let page;
      try {
        if (!session[key]?.length) throw new Error('等待 Edge 登录');
        if (!browser) {
          browser = await ensureEdge();
          await applySession(browser.conn, session);
        }
        status(`正在刷新${platform.label}…`);
        progress({ platform: platform.label, completed: 0, total: 0 });
        page = await newPage(browser.conn);
        const adapter = await import(`./platforms/${key}.mjs`);
        const result = await adapter.collect(page, {
          ...platform,
          openPage: () => newPage(browser.conn, { background: true }),
          onProgress: (text, completed, total) => {
            status(`正在刷新${platform.label} · ${text}`);
            progress({ platform: platform.label, completed, total });
          },
        });
        const fresh = result.tasks.map((task) => ({ ...task, ...taskLink(task, platform) }));
        tasks.push(...fresh);
        if (result.errors.length) {
          const seen = new Set(fresh.map((task) => task.id));
          tasks.push(...old.filter((task) => !seen.has(task.id)));
        }
        outcomes.push({
          label: platform.label, ok: true,
          message: result.errors.length ? `${result.errors.length} 项读取有误，已保留旧记录` : '',
        });
        const { cookies } = await browser.conn.send('Storage.getCookies').catch(() => ({ cookies: [] }));
        const relevant = cookiesFor(cookies, platform);
        if (relevant.length) {
          session[key] = relevant;
          sessionChanged = true;
        }
      } catch (error) {
        tasks.push(...old);
        outcomes.push({ label: platform.label, ok: false, message: error.message });
      } finally {
        await page?.close();
      }
    }
  } finally {
    if (browser) await releaseEdge(browser);
  }
  if (sessionChanged) saveSession(session);
  tasks.sort((a, b) =>
    ((a.deadline || Infinity) - (b.deadline || Infinity)) || (a.title || '').localeCompare(b.title || '', 'zh-CN'));
  writeAtomic(file, JSON.stringify({ collectedAt: new Date().toISOString(), tasks, platforms: outcomes }, null, 2));
  return outcomes.every(({ ok, message }) => ok && !message) ? 0 : 3;
}
