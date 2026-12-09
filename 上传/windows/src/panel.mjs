import fs from 'node:fs';
import path from 'node:path';
import { collect } from './collect.mjs';
import { login } from './login.mjs';
import { ensureEdge, releaseEdge, showInEdge, PATHS } from './browser.mjs';
import { platformUrl } from './task-links.mjs';
import { applySession, readSession } from './session.mjs';

const status = (text) => process.stdout.write(`@status ${String(text).replace(/[\r\n]+/g, ' ')}\n`);
const progress = (state) => process.stdout.write(`@progress ${JSON.stringify(state)}\n`);
const config = JSON.parse(fs.readFileSync(path.join(PATHS.root, 'config.json'), 'utf8').replace(/^\uFEFF/, ''));
const allowed = new Set(['ketangpai', 'chaoxing']);
const platforms = Object.entries(config.platforms).filter(([key, item]) => allowed.has(key) && item.enabled !== false);
const [action, argument] = process.argv.slice(2);

async function openTask(raw) {
  const link = platforms.map(([, platform]) => platformUrl(raw, undefined, platform.domain)).find(Boolean);
  if (!link) throw new Error('无法打开该任务链接');
  const browser = await ensureEdge({ headless: false });
  try {
    await applySession(browser.conn, readSession({ allowInvalid: true }), { missingOnly: true });
    await showInEdge(browser, link);
  } finally {
    await releaseEdge(browser);
  }
  status('已在 Edge 打开任务页面');
}

try {
  if (!platforms.length) throw new Error('请在配置里启用至少一个平台');
  if (action === 'check') {
    status('课程任务面板运行环境就绪');
  } else if (action === 'collect') {
    process.exitCode = await collect(platforms, status, progress);
  } else if (action === 'login') {
    process.exitCode = await login(platforms.filter(([key]) => !argument || argument === key), status);
  } else if (action === 'open') {
    await openTask(argument);
  } else {
    throw new Error('未识别的操作');
  }
} catch (error) {
  status(error.message);
  process.exitCode = 1;
}
