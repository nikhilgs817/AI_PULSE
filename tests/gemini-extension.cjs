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
async function check(enabled, activate, data, {hang=false, leftover=[]} = {}) {
  const sent = [], removed = [];
  let stored = [...leftover];
  const chrome = {
    runtime:{onInstalled:event,onStartup:event,sendNativeMessage:async (_,m)=>{sent.push(m);return {enabled,ok:!!m.limits};}},
    action:{onClicked:event,setBadgeText(){},setTitle(){}},alarms:{onAlarm:event},
    windows:{getAll:async()=>[{}]},
    storage:{session:{get:async()=>({tabs:stored}),set:async v=>{stored=v.tabs;}}},
    tabs:{
      create:async options=>{assert.equal(options.active,false);return {id:6};},
      sendMessage:()=>hang?new Promise(()=>{}):Promise.resolve(data),
      get:async()=>({active:activate}),remove:async id=>removed.push(id)
    }
  };
  // The 2 s reply timeout only fires when the page never answers.
  const worker={chrome,setTimeout:(resolve,ms)=>ms===2000?setImmediate(resolve):resolve()};
  vm.runInNewContext(fs.readFileSync(root+'worker.js','utf8'),worker);
  await worker.check();
  assert.deepEqual(removed,[...leftover,...(enabled?[6]:[])]);
  assert.deepEqual([...stored],[]);
  assert.equal(sent.length,enabled?2:1);
  if(enabled)assert.equal(sent[1].limits,hang?'':data);
}
Promise.all([check(true,false,panel),check(true,true,panel),check(false,false,panel),check(true,false,''),
  check(true,false,panel,{hang:true}),check(true,false,panel,{leftover:[3]})])
  .then(()=>console.log('PASS Gemini extension identity, extraction, polling, missing data, disabled setting and tab cleanup'));

vm.runInNewContext(fs.readFileSync(root+'claude.js','utf8'),context);
const now=new Date(2026,11,20,20,12);
const sample='Current session\nStarts with your first message\n0%\nThis week\nResets Friday 2:00 PM\nNow: day 3 of 7\n26%\nUsage we’re covering for you\nClaude Duet credit\n$241.05 / $500 used\nLast updated: just now';
const result=context.claudeLimits(sample,now);
assert.equal(result.five.used,0);
assert.equal(result.five.reset,null);
assert.equal(result.week.used,26);
assert.equal(new Date(result.week.reset).getDay(),5);
assert.equal(new Date(result.week.reset).getHours(),14);
assert.equal(context.claudeLimits(sample.replace('just now','16 minutes ago'),now),null);
assert.equal(context.claudeLimits(sample.replace('This week','Claude Duet credit'),now),null);
const active=context.claudeLimits(sample.replace('Starts with your first message\n0%','Resets in 2 hr 31 min\n43%'),now);
assert.equal(active.five.used,43);
assert.equal(Date.parse(active.five.reset)-now,151*60000);
console.log('PASS Claude inactive session, timed reset, weekly, stale readings and promotional credits');
