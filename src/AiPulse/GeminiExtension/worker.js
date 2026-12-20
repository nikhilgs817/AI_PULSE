const host = 'com.aipulse.gemini';
let busy = false;
async function check() {
  if (busy) return;
  busy = true;
  let id;
  let retain = false;
  const preserve = info => { if (info.tabId === id) retain = true; };
  try {
    const ready = await chrome.runtime.sendNativeMessage(host, {check: true});
    if (!ready.enabled) throw new Error('Enable local usage metadata');
    if (!(await chrome.windows.getAll({windowTypes: ['normal']})).length) return;
    const tab = await chrome.tabs.create({url: 'https://gemini.google.com/usage?hl=en', active: false});
    id = tab.id;
    chrome.tabs.onActivated.addListener(preserve);
    let limits = '';
    for (let i = 0; i < 20 && !limits; i++) {
      await new Promise(resolve => setTimeout(resolve, 1000));
      limits = await chrome.tabs.sendMessage(id, 'limits').catch(() => '');
    }
    const result = await chrome.runtime.sendNativeMessage(host, {limits});
    await chrome.action.setBadgeText({text: result.ok ? '' : '?'});
    await chrome.action.setTitle({title: result.ok ? 'Gemini limits updated' : 'Check Google sign-in and Gemini Usage limits'});
  } catch {
    await chrome.action.setBadgeText({text: '!'});
    await chrome.action.setTitle({title: 'Check AIPULSE connection and local usage settings'});
  } finally {
    chrome.tabs.onActivated.removeListener(preserve);
    if (id !== undefined && !retain) {
      const tab = await chrome.tabs.get(id).catch(() => null);
      if (tab && !tab.active && !tab.pinned) await chrome.tabs.remove(id).catch(() => {});
    }
    busy = false;
  }
}
async function start() {
  await chrome.alarms.create('usage', {periodInMinutes: 5});
  await check();
}
chrome.runtime.onInstalled.addListener(start);
chrome.runtime.onStartup.addListener(start);
chrome.alarms.onAlarm.addListener(alarm => { if (alarm.name === 'usage') check(); });
chrome.action.onClicked.addListener(check);
