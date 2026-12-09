// 极简 Chrome DevTools Protocol 客户端。
// Node 24 自带全局 WebSocket，因此不需要任何第三方依赖。
import { setTimeout as sleep } from 'node:timers/promises';

/** 一条到 Chrome 的 WebSocket 连接（浏览器级）。 */
export class CDPConnection {
  constructor(ws) {
    this.ws = ws;
    this.nextId = 1;
    /** @type {Map<number, {resolve:Function, reject:Function}>} */
    this.pending = new Map();
    /** @type {Map<string, Set<Function>>} */
    this.listeners = new Map();
    this.closed = false;

    ws.addEventListener('message', (ev) => this.#dispatch(ev.data));
    ws.addEventListener('close', () => {
      this.closed = true;
    for (const { reject } of this.pending.values()) {
        reject(new Error('CDP 连接已关闭'));
      }
      this.pending.clear();
    });
  }

  #dispatch(raw) {
    let msg;
    try {
      msg = JSON.parse(typeof raw === 'string' ? raw : Buffer.from(raw).toString('utf8'));
    } catch {
      return;
    }

    // 命令返回值
    if (msg.id && this.pending.has(msg.id)) {
      const { resolve, reject } = this.pending.get(msg.id);
      this.pending.delete(msg.id);
      if (msg.error) reject(new Error(`${msg.error.message} (${msg.error.code})`));
      else resolve(msg.result);
      return;
    }

    // 事件
    if (msg.method) {
      const sid = msg.sessionId || '';
      for (const key of [`${sid}:${msg.method}`, `*:${msg.method}`]) {
        for (const fn of this.listeners.get(key) || []) {
          try {
            fn(msg.params, sid);
          } catch {
            /* 单个监听器出错不影响其它 */
          }
        }
      }
    }
  }

  /** 订阅事件，返回取消订阅函数。sessionId 传 '*' 表示所有会话。 */
  on(method, fn, sessionId = '') {
    const key = `${sessionId}:${method}`;
    if (!this.listeners.has(key)) this.listeners.set(key, new Set());
    this.listeners.get(key).add(fn);
    return () => this.listeners.get(key)?.delete(fn);
  }

  /** 发送一条命令，返回 Promise。 */
  send(method, params = {}, sessionId = undefined) {
    if (this.closed) return Promise.reject(new Error('CDP 连接已关闭'));
    const id = this.nextId++;
    const payload = { id, method, params };
    if (sessionId) payload.sessionId = sessionId;
    return new Promise((resolve, reject) => {
      const timer = setTimeout(() => {
        this.pending.delete(id);
        reject(new Error(`Edge 响应超时：${method}`));
      }, method === 'Runtime.evaluate' ? (params.timeout || 30000) + 2000 : 12000);
      this.pending.set(id, {
        resolve: (value) => { clearTimeout(timer); resolve(value); },
        reject: (error) => { clearTimeout(timer); reject(error); },
      });
      try {
        this.ws.send(JSON.stringify(payload));
      } catch (err) {
        this.pending.delete(id);
        clearTimeout(timer);
        reject(err);
      }
    });
  }

  close() {
    try {
      this.ws.close();
    } catch {
      /* ignore */
    }
  }
}

/** 一个页面（target）的会话封装。 */
export class Page {
  constructor(conn, sessionId, targetId) {
    this.conn = conn;
    this.sessionId = sessionId;
    this.targetId = targetId;
  }

  send(method, params = {}) {
    return this.conn.send(method, params, this.sessionId);
  }

  on(method, fn) {
    return this.conn.on(method, fn, this.sessionId);
  }

  async enableDomains() {
    await this.send('Page.enable');
    await this.send('Page.setLifecycleEventsEnabled', { enabled: true });
    await this.send('Runtime.enable');
  }

  /** 等待本次导航的主文档。抓取 DOM 时可以在静态资源加载完成前继续。 */
  async goto(url, { timeout = 45000, waitUntil = 'load' } = {}) {
    let done;
    let navigation;
    const seen = new Set();
    const loaded = new Promise((resolve) => { done = resolve; });
    const off = this.on('Page.lifecycleEvent', ({ name, frameId, loaderId }) => {
      if (name !== waitUntil) return;
      seen.add(`${frameId}:${loaderId}`);
      if (frameId === navigation?.frameId && loaderId === navigation.loaderId) done(true);
    });
    const timer = setTimeout(() => done(false), timeout);
    try {
      navigation = await this.send('Page.navigate', { url });
      if (navigation.errorText) throw new Error(`Edge 打开网页失败：${navigation.errorText}`);
      if (!navigation.loaderId || seen.has(`${navigation.frameId}:${navigation.loaderId}`)) return;
      if (!(await loaded)) throw new Error('网页加载超时');
    } finally {
      clearTimeout(timer);
      off();
    }
  }

  /** 在页面里执行 JS，返回值按值序列化。 */
  async eval(expression, { timeout = 30000, awaitPromise = true, contextId } = {}) {
    const res = await this.send('Runtime.evaluate', {
      expression,
      awaitPromise,
      returnByValue: true,
      userGesture: true,
      timeout,
      ...(contextId === undefined ? {} : { contextId }),
    });
    if (res.exceptionDetails) {
      const d = res.exceptionDetails;
      const text = d.exception?.description || d.text || '页面脚本执行失败';
      throw new Error(text.split('\n')[0]);
    }
    return res.result?.value;
  }

  /** 在页面上下文里 fetch（自动带 cookie），返回解析后的 JSON 或文本。 */
  async fetchJson(url, initInPage = '{}') {
    const expr = `(async () => {
      const r = await fetch(${JSON.stringify(url)}, ${initInPage});
      const t = await r.text();
      let body = null;
      try { body = JSON.parse(t); } catch { body = t.slice(0, 2000); }
      return { status: r.status, finalUrl: r.url, body };
    })()`;
    return this.eval(expr);
  }

  /** 按可见文字点击元素，返回是否点到了。 */
  async clickByText(texts, { exact = false, index = 0 } = {}) {
    const list = JSON.stringify(texts);
    const expr = `(() => {
      const texts = ${list};
      const exact = ${exact};
      const nodes = [...document.querySelectorAll('a,button,div,span,li,dd,dt,p,h1,h2,h3,h4')];
      const hits = [];
      for (const el of nodes) {
        const t = (el.innerText || el.textContent || '').replace(/\\s+/g, ' ').trim();
        if (!t || t.length > 30) continue;
        if (t.match(/\\d{4}[-/]\\d{1,2}[-/]\\d{1,2}/)) continue;
        const hit = texts.some((w) => (exact ? t === w : t.includes(w)));
        if (hit && el.getBoundingClientRect().width > 0) hits.push(el);
      }
      // 优先选最深的（最贴近文字的）那个，避免点到外层容器
      const target = hits.sort((a, b) => b.querySelectorAll('*').length - a.querySelectorAll('*').length)[${index}];
      if (!target) return { clicked: false, candidates: hits.length };
      target.click();
      return { clicked: true, text: (target.innerText || '').trim().slice(0, 40) };
    })()`;
    return this.eval(expr);
  }

  /** 取一个 cookie 的值。 */
  async cookies(urls) {
    const { cookies } = await this.send('Network.getCookies', { urls });
    return cookies;
  }

  async screenshot({ format = 'png' } = {}) {
    const { data } = await this.send('Page.captureScreenshot', { format });
    return Buffer.from(data, 'base64');
  }

  async close() {
    try {
      await this.conn.send('Target.closeTarget', { targetId: this.targetId });
    } catch {
      /* ignore */
    }
  }
}

/** 连到已开启调试端口的 Chrome。 */
export async function connect(port, { timeoutMs = 20000, endpoint } = {}) {
  const deadline = Date.now() + timeoutMs;
  let lastErr;
  while (Date.now() < deadline) {
    try {
      const res = await fetch(`http://127.0.0.1:${port}/json/version`, {
        signal: AbortSignal.timeout(2000),
      });
      if (res.ok) {
        const info = await res.json();
        const address = new URL(info.webSocketDebuggerUrl);
        if (address.protocol !== 'ws:' || address.hostname !== '127.0.0.1' ||
            address.port !== String(port) || (endpoint && address.pathname !== endpoint)) {
          throw new Error('Edge 调试地址和专用资料目录不匹配');
        }
        const ws = new WebSocket(address);
        await new Promise((resolve, reject) => {
          const timer = setTimeout(() => {
            ws.close();
            reject(new Error('WebSocket 连接超时'));
          }, 1200);
          ws.addEventListener('open', () => { clearTimeout(timer); resolve(); }, { once: true });
          ws.addEventListener('error', () => {
            clearTimeout(timer);
            reject(new Error('WebSocket 连接失败'));
          }, { once: true });
        });
        return new CDPConnection(ws);
      }
      lastErr = new Error(`调试端口返回 ${res.status}`);
    } catch (err) {
      lastErr = err;
    }
    await sleep(300);
  }
  throw new Error(`连不上 Edge 调试端口 ${port}：${lastErr?.message || '超时'}`);
}

/** 新建一个空白页面并拿到会话。 */
export async function newPage(conn, { url = 'about:blank', background = false } = {}) {
  const { targetId } = await conn.send('Target.createTarget', { url, background });
  const { sessionId } = await conn.send('Target.attachToTarget', { targetId, flatten: true });
  const page = new Page(conn, sessionId, targetId);
  await page.enableDomains();
  return page;
}
