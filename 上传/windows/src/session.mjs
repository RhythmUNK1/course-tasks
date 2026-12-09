import fs from 'node:fs';
import path from 'node:path';
import { spawnSync } from 'node:child_process';
import { PATHS } from './browser.mjs';

const FILE = path.join(PATHS.data, 'session.dpapi');

export function readJson(file, fallback) {
  try {
    return JSON.parse(fs.readFileSync(file, 'utf8').replace(/^\uFEFF/, ''));
  } catch {
    return fallback;
  }
}

export function writeAtomic(file, value) {
  fs.mkdirSync(path.dirname(file), { recursive: true });
  const temporary = `${file}.${process.pid}.tmp`;
  try {
    fs.writeFileSync(temporary, value, 'utf8');
    fs.renameSync(temporary, file);
  } finally {
    fs.rmSync(temporary, { force: true });
  }
}

function protect(mode, input) {
  const script = [
    "$ErrorActionPreference = 'Stop'",
    'Add-Type -AssemblyName System.Security',
    '$bytes = [Convert]::FromBase64String([Console]::In.ReadToEnd().Trim())',
    `$result = [Security.Cryptography.ProtectedData]::${mode}($bytes, $null, 'CurrentUser')`,
    '[Console]::Out.Write([Convert]::ToBase64String($result))',
  ].join('\n');
  const command = Buffer.from(script, 'utf16le').toString('base64');
  const result = spawnSync('powershell.exe', ['-NoProfile', '-NonInteractive', '-EncodedCommand', command], {
    input, encoding: 'utf8', windowsHide: true, timeout: 15000,
  });
  if (result.status !== 0 || !result.stdout) throw new Error('Windows 无法读取或保存本机登录会话。请重新登录。');
  return result.stdout.trim();
}

export function readSession({ allowInvalid = false } = {}) {
  if (!fs.existsSync(FILE)) return {};
  try {
    const saved = fs.readFileSync(FILE, 'utf8');
    return JSON.parse(Buffer.from(protect('Unprotect', saved), 'base64').toString('utf8'));
  } catch (error) {
    if (allowInvalid) return {};
    throw error;
  }
}

export function saveSession(session) {
  const encoded = Buffer.from(JSON.stringify(session), 'utf8').toString('base64');
  writeAtomic(FILE, protect('Protect', encoded));
}

export function hostMatches(host, domain) {
  return host === domain || host.endsWith('.' + domain);
}

export function cookiesFor(cookies, platform) {
  return cookies.filter((cookie) => hostMatches(cookie.domain.replace(/^\./, ''), platform.domain));
}

export async function applySession(conn, session, { missingOnly = false } = {}) {
  const present = missingOnly ? (await conn.send('Storage.getCookies')).cookies : [];
  const now = Date.now() / 1000;
  const cookies = Object.values(session).flat()
    .filter((cookie) => !cookie.partitionKey && (cookie.expires <= 0 || cookie.expires > now))
    .filter((cookie) => !present.some((item) =>
      item.name === cookie.name && item.domain === cookie.domain && item.path === cookie.path))
    .map(({ name, value, domain, path: cookiePath, secure, httpOnly, sameSite, expires }) => ({
      name, value, path: cookiePath, secure, httpOnly,
      ...(domain.startsWith('.') ? { domain } : { url: `${secure ? 'https' : 'http'}://${domain}/` }),
      ...(sameSite ? { sameSite } : {}),
      ...(expires > 0 ? { expires } : {}),
    }));
  if (cookies.length) await conn.send('Storage.setCookies', { cookies });
}
