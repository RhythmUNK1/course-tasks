// 学习通（超星）采集器。
// 它是服务端渲染页面，没有好用的 JSON 接口，所以走「进课程 → 点作业 → 读列表」。
import { platformUrl } from '../task-links.mjs';
import { waitFor } from '../util.mjs';

export const meta = { key: 'chaoxing', label: '学习通' };

const COURSE_LIST = 'https://mooc1.chaoxing.com/visit/interaction';
const COURSE_WORKERS = 3;

/** 「剩余27小时32分钟」→ 毫秒数 */
function parseRemaining(text) {
  if (!text) return null;
  const m = String(text).match(/剩余\s*(?:(\d+)\s*天)?\s*(?:(\d+)\s*小时)?\s*(?:(\d+)\s*分钟)?/);
  if (!m) return null;
  const d = Number(m[1] || 0);
  const h = Number(m[2] || 0);
  const mi = Number(m[3] || 0);
  const ms = d * 86400000 + h * 3600000 + mi * 60000;
  return ms > 0 ? ms : null;
}

/** 只有「未交」才算没完成；待批阅 / 已通过 都已经交了。 */
function isUnfinished(status) {
  return /未交|未提交|待完成/.test(status || '');
}

/** 从课程列表页取出所有课程（courseId / classId / cpi / 入口地址）。 */
async function listCourses(page) {
  await page.goto(COURSE_LIST, { waitUntil: 'DOMContentLoaded' });
  const readCourses = `(() => {
    const out = [];
    const seen = new Set();
    for (const a of document.querySelectorAll('a')) {
      const href = a.href || '';
      if (!/stucoursemiddle/i.test(href)) continue;
      let u;
      try { u = new URL(href); } catch { continue; }
      const courseId = u.searchParams.get('courseid');
      const classId = u.searchParams.get('clazzid');
      if (!courseId || !classId) continue;
      const key = courseId + '/' + classId;
      if (seen.has(key)) continue;
      seen.add(key);
      out.push({ courseId, classId, cpi: u.searchParams.get('cpi') || '', middle: href });
    }
    return out;
  })()`;
  let latest = [];
  let previous = '';
  let changedAt = 0;
  await waitFor(async () => {
    const courses = await page.eval(readCourses);
    if (!courses.length) return false;
    latest = courses;
    const fingerprint = courses.map(({ courseId, classId }) => `${courseId}/${classId}`).join(',');
    if (fingerprint !== previous) {
      previous = fingerprint;
      changedAt = performance.now();
    }
    return performance.now() - changedAt >= 260;
  }, 6000);
  return latest;
}

/** 进课程后等作业框架出现。课程直接展示作业时可以跳过点击。 */
async function findWorkFrame(page, course) {
  await page.goto(course.middle, { waitUntil: 'DOMContentLoaded' });
  const title = await page.eval('document.title').catch(() => '');
  course.name = (title || '').trim();
  let clicked = false;
  return waitFor(async () => {
    const { frameTree } = await page.send('Page.getFrameTree');
    const frames = [frameTree];
    while (frames.length) {
      const node = frames.pop();
      if (/work\/list/i.test(node.frame.url)) return node.frame;
      frames.push(...(node.childFrames || []));
    }
    if (!clicked) clicked = (await page.clickByText(['作业'], { exact: true })).clicked;
    return null;
  }, 8000);
}

/** 识别已填充的列表或平台给出的空状态，再逐屏触发懒加载。 */
async function extractWorkList(evaluate) {
  if (!/work\/list/i.test(await evaluate('location.pathname'))) {
    throw new Error('作业列表已跳转，请检查登录状态');
  }
  const state = await waitFor(() => evaluate(`(() => {
    if (document.querySelector('.bottomList li p.overHidden2')) return 'rows';
    const text = document.body?.innerText || '';
    if (/暂无(?:任何)?作业|没有(?:任何)?作业|还没有作业/.test(text) ||
        /^\\s*暂无数据\\s*$/.test(document.querySelector('.bottomList')?.innerText || '')) return 'empty';
    return null;
  })()`), 5000);
  if (!state) throw new Error('作业列表未加载完成');

  if (state === 'rows') {
    let previous = '';
    let stableSince = 0;
    const settled = await waitFor(async () => {
      const { atEnd, scrollable, height, count } = await evaluate(`(() => {
        const viewport = document.documentElement.clientHeight;
        const height = document.scrollingElement.scrollHeight;
        const bottom = Math.max(0, height - viewport);
        const target = Math.min(bottom, window.scrollY + Math.max(200, viewport - 100));
        if (Math.abs(window.scrollY - target) > 1) window.scrollTo({ top: target, behavior: 'instant' });
        return { atEnd: window.scrollY >= bottom - 2, scrollable: bottom > 2,
          height, count: document.querySelectorAll('.bottomList li').length };
      })()`);
      const stamp = `${height}:${count}`;
      if (!atEnd || stamp !== previous) {
        previous = stamp;
        stableSince = performance.now();
      }
      return atEnd && performance.now() - stableSince >= (scrollable ? 850 : 300);
    }, 6500, 100);
    if (!settled) throw new Error('作业列表尚未读完');
  }

  return evaluate(`(() => {
    const header = (document.querySelector('.top-back h2')?.innerText || '').trim();
    const out = [];
    for (const li of document.querySelectorAll('.bottomList li')) {
      const title = (li.querySelector('p.overHidden2')?.innerText || '').trim();
      const status = (li.querySelector('p.status')?.innerText || '').trim();
      const timeEl = li.querySelector('.time');
      const timeText = (timeEl?.innerText || '').trim();
      const ended = !!timeEl && /已结束/.test(timeText);
      const url = li.getAttribute('data') || '';
      const anchor = li.querySelector('p.overHidden2 a[href], a[href]:has(p.overHidden2)');
      if (title) out.push({ title, status, timeText, ended, url, anchor: anchor?.href });
    }
    return { header, items: out };
  })()`);
}

/** 优先使用课程已经加载的作业框架。跨进程的框架可以直接在当前标签页打开。 */
async function readWorkList(page, frame, inForeground) {
  try {
    const { executionContextId } = await page.send('Page.createIsolatedWorld', { frameId: frame.id });
    return await inForeground(page,
      () => extractWorkList((expression) => page.eval(expression, { contextId: executionContextId })));
  } catch {
    await page.goto(frame.url, { waitUntil: 'DOMContentLoaded' });
    return inForeground(page, () => extractWorkList((expression) => page.eval(expression)));
  }
}

/**
 * 抓取学习通所有未交作业。
 * @param {import('../cdp.mjs').Page} page
 */
export async function collect(page, options = {}) {
  const courses = await listCourses(page);
  if (courses.length === 0) throw new Error('没取到课程列表（登录可能已过期）');

  const tasks = [];
  const stats = [];
  const errors = [];
  const results = new Array(courses.length);
  let next = 0;
  let completed = 0;
  let foreground = Promise.resolve();
  options.onProgress?.(`已处理 0/${courses.length} 门课`, 0, courses.length);

  // Chromium 不一定会为后台标签页触发滚动和可见性事件。课程导航并行，列表滚动依次激活。
  function inForeground(workerPage, read) {
    const operation = foreground.then(async () => {
      await workerPage.send('Page.bringToFront');
      return read();
    });
    foreground = operation.catch(() => {});
    return operation;
  }

  async function runCourses(workerPage) {
    while (next < courses.length) {
      const index = next++;
      const course = courses[index];
      try {
        const frame = await findWorkFrame(workerPage, course);
        if (!frame) throw new Error('没有找到作业入口');
        const parsed = await readWorkList(workerPage, frame, inForeground);
        results[index] = { parsed, workUrl: frame.url, readAt: Date.now() };
      } catch (error) {
        results[index] = { error: error.message };
      }
      completed++;
      options.onProgress?.(`已处理 ${completed}/${courses.length} 门课`, completed, courses.length);
    }
  }

  const workers = [runCourses(page)];
  const parallelism = options.openPage ? Math.min(COURSE_WORKERS, courses.length) : 1;
  for (let index = 1; index < parallelism; index++) {
    workers.push((async () => {
      const workerPage = await options.openPage().catch(() => null);
      if (!workerPage) return;
      try {
        await runCourses(workerPage);
      } finally {
        await workerPage.close();
      }
    })());
  }
  await Promise.all(workers);

  for (const [index, course] of courses.entries()) {
    const { parsed, workUrl, readAt, error } = results[index];
    if (error) {
      errors.push(`${course.name || course.courseId}：${error}`);
      continue;
    }

    let unfinished = 0;
    for (const it of parsed.items) {
      if (!isUnfinished(it.status)) continue;
      unfinished++;
      const remaining = parseRemaining(it.timeText);
      tasks.push({
        platform: meta.key,
        platformLabel: meta.label,
        id: `chaoxing:${course.courseId}:${course.classId}:${it.title}`,
        course: course.name || parsed.header || '',
        title: it.title,
        category: '作业',
        deadline: remaining ? readAt + remaining : null,
        startAt: null,
        desc: '',
        status: it.status,
        className: parsed.header || '',
        timeState: it.ended ? 'ended' : 'open',
        overdueFlag: it.ended,
        url: platformUrl(it.url, workUrl, 'chaoxing.com') ||
          platformUrl(it.anchor, workUrl, 'chaoxing.com'),
        listUrl: workUrl,
      });
    }
    stats.push({
      course: course.name || parsed.header || course.courseId,
      total: parsed.items.length,
      unfinished,
    });
  }

  return { tasks, stats, errors };
}
