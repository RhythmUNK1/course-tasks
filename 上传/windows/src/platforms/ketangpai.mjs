// 课堂派采集器。
// 认证方式：请求头 token（来自 cookie token），接口域名 openapiv5.ketangpai.com。
import { stripHtml, toMs, waitFor } from '../util.mjs';
import { platformUrl } from '../task-links.mjs';

const BASE = 'https://openapiv5.ketangpai.com';
const HOME = 'https://www.ketangpai.com/';

export const meta = { key: 'ketangpai', label: '课堂派' };

/** 默认只收「要交/要做」的类别；互动课件、资料、公告属于阅读类，不算任务。 */
const DEFAULT_TYPES = [4, 6, 3, 5, 26];
const TYPE_LABEL = { 4: '作业', 6: '测试', 3: '互动答题', 5: '话题', 26: '问卷', 1: '互动课件', 2: '资料', 7: '公告' };

async function post(page, token, pathname, body) {
  const init = {
    method: 'POST',
    headers: { 'content-type': 'application/json;charset=UTF-8', token },
    body: JSON.stringify(body),
  };
  const expr = `(async () => {
    try {
      const r = await fetch(${JSON.stringify(BASE + pathname)}, ${JSON.stringify(init)});
      const t = await r.text();
      let j = null; try { j = JSON.parse(t); } catch {}
      return { http: r.status, json: j, raw: j ? null : t.slice(0, 300) };
    } catch (e) { return { error: String(e) }; }
  })()`;
  return page.eval(expr, { timeout: 30000 });
}

function normalize(item, typeId) {
  const deadline = toMs(item.endtime);
  const links = Array.isArray(item.link) ? item.link : [item.link];
  const url = links.map((link) => {
    const candidate = typeof link === 'string' ? link : link?.url || link?.href;
    return platformUrl(candidate, HOME, 'ketangpai.com');
  }).find(Boolean) || '';
  return {
    platform: meta.key,
    platformLabel: meta.label,
    id: `ketangpai:${item.id || ''}:${item.contentid || ''}`,
    course: item.coursename || '',
    title: (item.contenttitle || '').trim(),
    category: item.contenttypename || TYPE_LABEL[typeId] || '待办',
    deadline,
    startAt: toMs(item.starttime),
    desc: stripHtml(item.contentdescription || '').slice(0, 400),
    className: item.classname || '',
    timeState: item.timestate,
    url,
  };
}

/**
 * 抓取课堂派所有待办。
 * @param {import('../cdp.mjs').Page} page
 * @param {object} [options]
 */
export async function collect(page, options = {}) {
  const types = options.types || DEFAULT_TYPES;

  await page.goto(options.home || HOME, { waitUntil: 'DOMContentLoaded' });
  const token = await waitFor(async () =>
    (await page.cookies([HOME])).find((cookie) => cookie.name === 'token')?.value, 2400);
  if (!token) {
    throw new Error('登录已过期，请点「Edge 登录」');
  }

  const menuRes = await post(page, token, '/Futurev2/Todo/getTodoMenuList', {});
  if (menuRes?.json?.code !== 10000) {
    throw new Error(`取待办分类失败：${menuRes?.json?.message || menuRes?.error || '未知错误'}`);
  }
  const menu = menuRes.json.data?.list || [];
  const wanted = menu.filter((m) => types.includes(Number(m.type)));

  const tasks = [];
  const stats = [];
  const errors = [];

  for (const m of wanted) {
    const typeId = Number(m.type);
    const hintCount = Number(m.count) || 0;
    let limit = 50;
    let pageNo = 1;
    let pageTotal = 1;
    let got = 0;

    while (pageNo <= pageTotal && pageNo <= 30) {
      let res = await post(page, token, '/Futurev2/Todo/getTodoList', { type: typeId, limit, page: pageNo });
      // 有些接口对 limit 上限有要求，失败就退回 10 再试
      if (res?.json?.code !== 10000 && limit !== 10) {
        limit = 10;
        res = await post(page, token, '/Futurev2/Todo/getTodoList', { type: typeId, limit, page: pageNo });
      }
      if (res?.json?.code !== 10000) {
        errors.push(`${m.title}：${res?.json?.message || res?.error || '取列表失败'}`);
        break;
      }
      const d = res.json.data || {};
      pageTotal = Number(d.pageTotal) || 1;
      for (const it of d.list || []) {
        if (!it || !it.contenttitle) continue;
        tasks.push(normalize(it, typeId));
        got++;
      }
      pageNo++;
    }
    stats.push({ type: m.title, count: hintCount, fetched: got });
  }

  return { tasks, stats, errors, token };
}
