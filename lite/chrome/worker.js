// SPDX-License-Identifier: GPL-3.0-or-later
chrome.downloads.onCreated.addListener(async item => {
  const url = item.finalUrl || item.url;
  if (item.incognito || item.paused || item.state !== "in_progress" ||
      item.byExtensionId || !/^https?:\/\//i.test(url)) return;
  try {
    await chrome.downloads.pause(item.id);
  } catch {
    return; // A short download may already have finished.
  }
  try {
    const name = (item.filename || "").split(/[\\/]/).pop();
    const reply = await chrome.runtime.sendNativeMessage("org.mdm.lite", {url, name});
    if (!reply?.ok) throw new Error("Unavailable");
    await chrome.downloads.cancel(item.id);
  } catch {
    await chrome.downloads.resume(item.id).catch(() => {});
  }
});
