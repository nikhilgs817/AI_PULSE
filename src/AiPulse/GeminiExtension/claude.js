// Claude can route /settings/usage to the usage modal at /new.
// Only the worker-created tab receives a request. Read plan meters, never chats.
function claudeLimits(text, now = new Date()) {
  const panel = text.replace(/\s+/g, ' ');
  const match = panel.match(/\bCurrent session\b(.{0,160}?)\b(?:This week|Weekly limits? (?:All models)?)\b(.{0,180}?%)(?!\d)/i);
  if (!match) return null;
  const age = panel.match(/Last updated:?\s*(just now|now|(\d+) (seconds?|secs?|minutes?|mins?) ago)\b/i);
  if (!age) return null;
  const seconds = Number(age[2] || 0) * (/^m/i.test(age[3]) ? 60 : 1);
  if (seconds > 900) return null;

  function meter(section, weekly) {
    const pct = section.match(/(?<![\d.,+-])(\d{1,3}(?:\.\d+)?)\s*%/);
    if (!pct || Number(pct[1]) > 100 || /credit|sonnet|opus|\$/i.test(section)) return null;
    const used = Number(pct[1]);
    let end = new Date(now);
    const relative = section.match(/resets in\s*(?:(\d+)\s*h(?:ours?|rs?)?\s*)?(?:(\d+)\s*m(?:inutes?|ins?)?)?/i);
    const clock = section.match(/resets\s+(?:(sun|mon|tue|wed|thu|fri|sat)[a-z]*,?\s+)?(?:at\s+)?(\d{1,2})(?::([0-5]\d))?\s*(am|pm)\b/i);
    if (!weekly && used === 0 && /starts with your first message/i.test(section)) return {used, reset:null};
    if (!weekly && relative && (relative[1] || relative[2])) {
      end.setTime(now.getTime() + (Number(relative[1] || 0)*60 + Number(relative[2] || 0))*60000);
    } else if (clock && (!weekly || clock[1]) && +clock[2] >= 1 && +clock[2] <= 12) {
      end.setHours(+clock[2]%12 + (clock[4].toLowerCase()==='pm'?12:0), Number(clock[3] || 0),0,0);
      if (clock[1]) {
        const day = ['sun','mon','tue','wed','thu','fri','sat'].indexOf(clock[1].toLowerCase());
        end.setDate(end.getDate() + (day - now.getDay() + 7)%7);
      }
      if (end <= now) end.setDate(end.getDate() + (weekly?7:1));
    } else return null;
    if (end <= now || end-now > (weekly?169:5.02)*3600000) return null;
    return {used,reset:end.toISOString()};
  }
  const five = meter(match[1],false), week = meter(match[2],true);
  return five || week ? {five,week,age:seconds} : null;
}

chrome.runtime.onMessage.addListener((msg,sender,reply)=>{
  if (sender.id !== chrome.runtime.id || msg !== 'claude' || !/^\/(?:settings\/usage|new)\/?$/.test(location.pathname)) return;
  const meters = Array.from(document.querySelectorAll('[role=meter],meter'));
  const labels = meters.map(m => m.getAttribute('aria-label') || document.getElementById(m.getAttribute('aria-labelledby'))?.textContent?.trim());
  const index = labels.indexOf('Current session');
  if (index < 0) return;
  let block = meters[index].parentElement;
  while (block && block !== document.body) {
    const text = block.innerText || '';
    if (/Last updated/i.test(text)) {
      const result = claudeLimits(text);
      if (result) reply(result);
      return;
    }
    block = block.parentElement;
  }
});
