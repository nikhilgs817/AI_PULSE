const host = 'com.aipulse.gemini';
let busy = false;
const wait = ms => new Promise(resolve => setTimeout(resolve, ms));

// Tabs this extension opened and has not closed yet. Session storage survives a
// stopped worker but not a browser restart, so a stale ID never hits your own tab.
async function opened() { return (await chrome.storage.session.get({tabs:[]})).tabs; }

async function closeTab(id) {
  for (let i=0; i<3; i++) {
    try { await chrome.tabs.remove(id); break; }
    catch (error) {
      if (/No tab with id/i.test(error.message)) break;
      if (i === 2) return; // still listed, so the next run tries again
      await wait(500);
    }
  }
  await chrome.storage.session.set({tabs:(await opened()).filter(tab => tab !== id)});
}

async function readPage(url, request) {
  let id;
  try {
    id = (await chrome.tabs.create({url,active:false})).id;
    await chrome.storage.session.set({tabs:[...await opened(), id]});
    for (let i=0; i<20; i++) {
      await wait(1000);
      // A page that never answers must not stall the run before the tab is closed.
      const data = await Promise.race([chrome.tabs.sendMessage(id,request).catch(()=>null), wait(2000).then(()=>null)]);
      if (data) return data;
    }
    return null;
  } finally {
    if (id !== undefined) await closeTab(id);
  }
}

async function check() {
  if (busy) return;
  busy = true;
  try {
    for (const id of await opened()) await closeTab(id);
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
