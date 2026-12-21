// Only reply to the companion worker on the English Usage limits page.
function meters(text) {
  const panel = text.replace(/\s+/g, ' ');
  const age = panel.match(/\bUpdated (?:just now|now|\d+ (?:min|minutes?|seconds?|sec) ago)\b/i);
  if (!age) return '';
  const parts = panel.slice(age.index, age.index + 900).split(/\b(?:Current usage|Weekly limit)\b/i);
  if (parts.length !== 3 || !/Current usage.*Weekly limit/i.test(panel.slice(age.index))) return '';
  const fields = [age[0]];
  for (const [i, label] of ['Current usage', 'Weekly limit'].entries()) {
    const section = parts[i + 1].split(/\b(?:Upgrade|Get \d+x)\b/i)[0];
    const used = section.match(/(?<![\d.,+-])\d{1,3}(?:\.\d+)?\s*% used\b/gi);
    const reset = section.match(/\bResets (?:(?:on )?(?:\d{1,2} [A-Za-z]{3,9}|[A-Za-z]{3,9} \d{1,2}),? )?at \d{1,2}:\d{2}(?: ?[AP]M)?\b/gi);
    if (used?.length !== 1 || reset?.length !== 1) return '';
    fields.push(label, used[0], reset[0]);
  }
  return fields.join(' ');
}

chrome.runtime.onMessage.addListener((msg, sender, reply) => {
  if (sender.id === chrome.runtime.id && msg === 'limits' && /^\/(?:u\/\d+\/)?usage\/?$/.test(location.pathname))
    reply(meters(document.body.innerText));
});
