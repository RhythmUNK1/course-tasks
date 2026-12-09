(() => {
    if (!/work\/list/i.test(location.pathname)) return { redirected: true };
    const rows = [];
    for (const element of document.querySelectorAll('.bottomList li')) {
      const title = element.querySelector('p.overHidden2')?.innerText?.trim();
      if (!title) continue;
      rows.push({ title, state: element.querySelector('p.status')?.innerText?.trim() || '',
        timing: element.querySelector('.time')?.innerText?.trim() || '',
        link: element.getAttribute('data') || element.querySelector('p.overHidden2 a[href], a[href]:has(p.overHidden2)')?.href || '' });
    }
    const text = document.body?.innerText || '';
    if (!rows.length && !/暂无(?:任何)?作业|没有(?:任何)?作业|还没有作业|^暂无数据$/m.test(text)) return null;
    const viewport = document.documentElement.clientHeight;
    const bottom = Math.max(0, document.scrollingElement.scrollHeight - viewport);
    if (rows.length && window.scrollY < bottom - 2)
      window.scrollTo({top: Math.min(bottom, window.scrollY + Math.max(220, viewport - 100)), behavior: 'instant'});
    return { rows, settled: !rows.length || window.scrollY >= bottom - 2 };
  })()