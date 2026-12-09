import { spawn } from 'node:child_process';
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import { setTimeout as sleep } from 'node:timers/promises';
import { connect } from './cdp.mjs';

const root = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..');
const data = process.env.COURSETASKS_HOME || path.join(process.env.LOCALAPPDATA || root, 'CourseTaskPanel');
export const PATHS = { root, data };

export function findEdge() {
  const folders = [process.env['ProgramFiles(x86)'], process.env.ProgramFiles, process.env.LOCALAPPDATA];
  const edge = folders.filter(Boolean)
    .map((folder) => path.join(folder, 'Microsoft', 'Edge', 'Application', 'msedge.exe'))
    .find((file) => fs.existsSync(file));
  if (!edge) throw new Error('找不到 Microsoft Edge。请先安装 Edge。');
  return edge;
}

async function connectToProfile(portFile, timeoutMs = 800) {
  const [port, endpoint] = fs.readFileSync(portFile, 'utf8').trim().split(/\r?\n/);
  if (/^\d{1,5}$/.test(port) && /^\/devtools\/browser\/[a-f\d-]+$/i.test(endpoint)) {
    return connect(Number(port), { timeoutMs, endpoint });
  }
  throw new Error('Edge 调试端口尚未就绪');
}

export async function ensureEdge({ headless = true } = {}) {
  const edge = findEdge();
  const profile = path.join(data, headless ? 'edge-collect' : 'edge-profile');
  fs.mkdirSync(profile, { recursive: true });
  const portFile = path.join(profile, 'DevToolsActivePort');
  try {
    return { conn: await connectToProfile(portFile), launched: false, headless };
  } catch {
    // Edge replaces this file when a new browser starts.
  }

  const args = [
    '--remote-debugging-port=0',
    '--remote-debugging-address=127.0.0.1',
    `--user-data-dir=${profile}`,
    '--no-first-run',
    '--no-default-browser-check',
    '--lang=zh-CN',
    ...(headless ? [
      '--headless=new',
      '--window-size=1440,1000',
      // 后台标签页也需要及时执行课程的异步加载脚本。
      '--disable-background-timer-throttling',
      '--disable-renderer-backgrounding',
    ] : []),
    'about:blank',
  ];
  const child = spawn(edge, args, { detached: true, stdio: 'ignore', windowsHide: headless });
  let launchError;
  child.on('error', (error) => { launchError = error; });
  child.unref();

  const deadline = Date.now() + 18000;
  while (Date.now() < deadline) {
    if (launchError) throw launchError;
    try {
      return { conn: await connectToProfile(portFile), launched: true, headless };
    } catch {
      await sleep(250);
    }
  }
  throw new Error('课程面板的 Edge 未能启动。请关闭面板打开的 Edge 窗口后重试。');
}

export async function releaseEdge({ conn, headless }) {
  try {
    if (headless) await conn.send('Browser.close');
  } catch {
    // The browser may close its connection before replying to Browser.close.
  } finally {
    conn.close();
  }
}

export async function showInEdge({ conn }, url) {
  const { targetId } = await conn.send('Target.createTarget', { url, background: false });
  await conn.send('Target.activateTarget', { targetId });
}
