export function platformUrl(value, base, domain) {
  if (typeof value !== 'string' || !value.trim() || /\s/.test(value.trim())) return '';
  try {
    const url = new URL(value.trim(), base);
    if (!['https:', 'http:'].includes(url.protocol) || url.username || url.password) return '';
    if (url.hostname !== domain && !url.hostname.endsWith('.' + domain)) return '';
    return url.href;
  } catch {
    return '';
  }
}

export function taskLink(task, platform) {
  const base = platform.fallback || platform.home;
  const resolve = (value) => platformUrl(value, platform.home, platform.domain);
  const courseList = resolve(task.listUrl);
  const detail = resolve(task.url);
  if (detail && detail !== courseList && detail !== resolve(platform.home) && detail !== resolve(base) &&
      detail !== resolve(platform.loginUrl)) return { url: detail, linkType: 'detail' };
  return { url: courseList || resolve(base), linkType: courseList ? 'course' : 'platform' };
}
