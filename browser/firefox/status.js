// The toolbar indicator is window-specific. Never grant a global normal-window marker.
async function markWindow(win) {
  if (win.type !== "normal" || win.incognito !== false || !Number.isInteger(win.id)) return;
  try {
    await browser.browserAction.setTitle({
      windowId: win.id,
      title: "ScreenTime regular window"
    });
  } catch {
    // The window may have closed before the toolbar was available.
  }
}

browser.windows.onCreated.addListener(markWindow);
browser.windows.getAll().then(windows => windows.forEach(markWindow));
