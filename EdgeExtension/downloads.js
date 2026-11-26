// Keep the original transfer available until the manager verifies its file.
chrome.downloads.onCreated.addListener(async item => {
  const url = item.finalUrl || item.url;
  if (!/^https?:\/\//i.test(url) || item.state !== 'in_progress' || item.paused) return;
  try {
    await chrome.downloads.pause(item.id);
  } catch {
    return; // Edge may already have finished a small download.
  }
  async function resume() {
    try { await chrome.downloads.resume(item.id); } catch { /* Item closed in Edge. */ }
  }
  try {
    const port = chrome.runtime.connectNative('local.aria2.manager');
    let answered = false;
    port.onDisconnect.addListener(() => {
      if (chrome.runtime.lastError) console.warn(chrome.runtime.lastError.message);
      if (!answered) resume();
    });
    port.onMessage.addListener(async reply => {
      answered = true;
      try {
        if (reply.result === 'manager') await chrome.downloads.cancel(item.id);
        else await resume();
      } finally { port.disconnect(); }
    });
    port.postMessage({url, userAgent: navigator.userAgent, size: String(item.totalBytes), referrer: item.referrer || ""});
  } catch { await resume(); }
});


