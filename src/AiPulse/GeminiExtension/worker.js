const host = 'com.aipulse.gemini';
let busy = false;
async function readPage(url, request) {
  let id;
  let retain = false;
  const preserve = info => { if (info.tabId === id) retain = true; };
  try {
    const tab = await chrome.tabs.create({url,active:false});
    id = tab.id;
    chrome.tabs.onActivated.addListener(preserve);
    for (let i=0; i<20 && !retain; i++) {
      await new Promise(resolve => setTimeout(resolve,1000));
      const data = await chrome.tabs.sendMessage(id,request).catch(()=>null);
      if (data) return data;
    }
    return null;
  } finally {
    chrome.tabs.onActivated.removeListener(preserve);
    if (id !== undefined && !retain) {
      const tab = await chrome.tabs.get(id).catch(() => null);
      if (tab && !tab.active && !tab.pinned) await chrome.tabs.remove(id).catch(() => {});
    }
  }
}

async function check() {
  if (busy) return;
  busy = true;
  try {
    const ready = await chrome.runtime.sendNativeMessage(host,{check:true});
    if (!ready.enabled) throw new Error('Disabled');
    if (!(await chrome.windows.getAll({windowTypes:['normal']})).length) return;
    const limits = await readPage('https://gemini.google.com/usage?hl=en','limits');
    const google = await chrome.runtime.sendNativeMessage(host,{limits:limits || ''});
    const missing = google.ok ? [] : ['Gemini'];
    if (ready.claude) {
      const claude = await readPage('https://claude.ai/settings/usage','claude');
      const result = await chrome.runtime.sendNativeMessage(host,{claude});
      if (!result.ok) missing.push('Claude');
    }
    await chrome.action.setBadgeText({text:missing.length?'?':''});
    await chrome.action.setTitle({title:missing.length?'Check sign-in or limits for '+missing.join(', '):'Subscription limits updated'});
  } catch {
    await chrome.action.setBadgeText({text:'!'});
    await chrome.action.setTitle({title:'Check the local subscription receiver'});
  } finally { busy=false; }
}
async function start() {
  await chrome.alarms.create('usage', {periodInMinutes: 5});
  await check();
}
chrome.runtime.onInstalled.addListener(start);
chrome.runtime.onStartup.addListener(start);
chrome.alarms.onAlarm.addListener(alarm => { if (alarm.name === 'usage') check(); });
chrome.action.onClicked.addListener(check);
