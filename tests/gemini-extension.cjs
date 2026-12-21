const assert = require('node:assert/strict');
const fs = require('node:fs');
const vm = require('node:vm');
const crypto = require('node:crypto');
const root = 'src/AiPulse/GeminiExtension/';
const manifest = JSON.parse(fs.readFileSync(root + 'manifest.json'));
const id = crypto.createHash('sha256').update(Buffer.from(manifest.key,'base64')).digest('hex')
  .slice(0,32).split('').map(x=>String.fromCharCode(97+parseInt(x,16))).join('');
assert.ok(fs.readFileSync('src/AiPulse/GeminiBridge.cs','utf8').includes('chrome-extension://' + id + '/'));
const event = {addListener(){},removeListener(){}};
const context = {chrome:{runtime:{onMessage:event}}};
vm.runInNewContext(fs.readFileSync(root+'limits.js','utf8'),context);
const panel = 'Updated 11 min ago Current usage 5% used Resets at 16:39 Weekly limit 0% used Resets on 24 Dec at 8:39';
assert.equal(context.meters('Unrelated text\nUsage limits PLUS\n'+panel+'\nUpgrade'),panel);
assert.equal(context.meters('Current usage only'),'');
const us = 'Updated just now Current usage 0% used Resets at 9:39 PM Weekly limit Resets Dec 24 at 8:39 AM 1% used';
assert.equal(context.meters(us), us.replace('Resets Dec 24 at 8:39 AM 1% used','1% used Resets Dec 24 at 8:39 AM'));
assert.equal(context.meters(panel.replace('5% used','')),'');
async function check(enabled, activate, data) {
  const sent = [], removed = [];
  let activated;
  const chrome = {
    runtime:{onInstalled:event,onStartup:event,sendNativeMessage:async (_,m)=>{sent.push(m);return {enabled,ok:!!m.limits};}},
    action:{onClicked:event,setBadgeText(){},setTitle(){}},alarms:{onAlarm:event},
    windows:{getAll:async()=>[{}]},
    tabs:{
      create:async options=>{assert.equal(options.active,false);return {id:6};},
      onActivated:{addListener(f){activated=f;},removeListener(){}},
      sendMessage:async()=>{if(activate)activated({tabId:6});return data;},
      get:async()=>({active:false}),remove:async id=>removed.push(id)
    }
  };
  const worker={chrome,setTimeout:resolve=>resolve()};
  vm.runInNewContext(fs.readFileSync(root+'worker.js','utf8'),worker);
  await worker.check();
  assert.deepEqual(removed,enabled&&!activate?[6]:[]);
  assert.equal(sent.length,enabled?2:1);
  if(enabled)assert.equal(sent[1].limits,data);
}
Promise.all([check(true,false,panel),check(true,true,panel),check(false,false,panel),check(true,false,'')])
  .then(()=>console.log('PASS Gemini extension identity, extraction, polling, missing data, disabled setting and tab ownership'));
