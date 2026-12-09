(() => {
    const iframe = Array.from(document.querySelectorAll('iframe[src]')).find(frame => /work\/list/i.test(frame.src));
    if (iframe) return iframe.src;
    const control = Array.from(document.querySelectorAll('a,button,span,li,div'))
      .reverse().find(element => element.innerText?.trim() === '作业' && element.getBoundingClientRect().width > 0);
    if (control && !window.__coursePanelClicked) {
      window.__coursePanelClicked = true;
      control.click();
    }
    return null;
  })()