(() => {
    const result = new Map();
    for (const anchor of document.querySelectorAll('a[href]')) {
      if (!/stucoursemiddle/i.test(anchor.href)) continue;
      const url = new URL(anchor.href);
      const course = url.searchParams.get('courseid');
      const group = url.searchParams.get('clazzid');
      if (course && group) result.set(course + ':' + group, { course, group, url: url.href });
    }
    return result.size ? [...result.values()] : null;
  })()