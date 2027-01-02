// Retakes the pictures and GIFs of the guides from demo data.
// Start the demo first: AiPulse --demo --no-window --port 11462
// Then: node scripts/new-look-pictures.cjs [port] [folder] [only these names, with commas]
// Needs Playwright with Chromium, and ffmpeg for the GIFs.
const { chromium } = require('playwright');
const fs = require('fs'), path = require('path'), { execFileSync } = require('child_process');
const port = process.argv[2] || 11462, out = process.argv[3] || path.join(__dirname, '..', 'docs', 'new-look'), only = process.argv[4]?.split(',');
const tall = h => ({ width: 1440, height: h });
// Every page in dark, and as <name>-light in light.
const pages = { overview: 900, dashboards: 900, hardware: 900, sensors: 900, cluster: 900, models: 900, agents: 900, usage: 900, history: 900, investigate: 1300, alerts: 900, disk: 900, drive: 900, automation: 1500, settings: 900 };
// What to press first, so that the page shows something.
const first = { disk: async page => { const look = page.locator('button:has-text("Look at this drive")'); if (await look.count()) { await look.click(); await page.waitForTimeout(9000); } } };
const shots = Object.entries(pages).flatMap(([p, h]) => [[p, p, 'dark', tall(h), first[p]], [p + '-light', p, 'light', tall(h), first[p]]]);
shots.push(['phone', 'overview', 'dark', { width: 390, height: 844 }], ['filter', 'usage', 'dark', null, page => page.click('#b-filter')], ['small-window', 'overview', 'light', { width: 640, height: 300 }, null, '?small'],
  ['hub-and-services', 'settings', 'light', null, page => page.click('#sheet-hub')], ['restore', 'automation', 'dark', null, page => page.locator('.jb', { hasText: 'Put a copy back' }).locator('button').last().click()]);
// One GIF per main task. Each step is what a person does next.
const films = {
  'see-why': ['overview', [p => p.locator('button', { hasText: 'Investigate' }).locator('visible=true').nth(1).click(), p => p.mouse.wheel(0, 420)]],
  'run-a-job': ['automation', [p => p.locator('.jb', { hasText: 'Count Claude Code tokens' }).locator('button', { hasText: 'Run now' }).click()]],
  'make-a-rule': ['alerts', [p => p.click('#rule-new'), p => p.keyboard.press('Tab')]],
  'find-anything': ['overview', [p => p.keyboard.press('Control+k'), p => p.locator('#fq').pressSequentially('qwen', { delay: 90 }), p => p.keyboard.press('Enter')]],
  'change-a-dashboard': ['dashboards', [p => p.click('#boards'), p => p.keyboard.press('Escape'), p => p.click('#edit-')]],
  'add-a-computer': ['settings', [p => p.click('#sheet-pair'), p => p.fill('[data-bind="f.pc"]', 'mini-server'), p => p.click('#pair-')]],
  'save-usage': ['usage', [p => p.click('#period-7d'), p => p.click('#by-model'), p => p.locator('[id^="export-"]').click()]],
};
const wanted = name => !only || only.includes(name);
(async () => {
  fs.mkdirSync(out, { recursive: true });
  const browser = await chromium.launch();
  const open = async (theme, viewport, scale, where, query = '') => {
    const page = await browser.newPage({ viewport, deviceScaleFactor: scale, colorScheme: theme });
    await page.addInitScript(t => localStorage.setItem('aipulse-theme', t), theme);
    await page.goto(`http://127.0.0.1:${port}/${query}#${where}`);
    await page.waitForTimeout(3200);
    return page;
  };
  const queue = shots.filter(s => wanted(s[0]));
  await Promise.all([1, 2, 3, 4].map(async () => {
    for (let s; (s = queue.shift());) {
      const page = await open(s[2], s[3] || tall(900), 1.5, s[1], s[5]);
      if (s[4]) { await s[4](page); await page.waitForTimeout(1200); }
      await page.screenshot({ path: path.join(out, s[0] + '.jpg'), type: 'jpeg', quality: 78 });
      await page.close();
    }
  }));
  for (const [name, [where, steps]] of Object.entries(films)) {
    if (!wanted(name)) continue;
    const page = await open('dark', { width: 1200, height: 750 }, 1, where), frames = fs.mkdtempSync(path.join(require('os').tmpdir(), 'film-'));
    let n = 0;
    const film = async count => { for (let i = 0; i < count; i++) { await page.screenshot({ path: path.join(frames, String(n++).padStart(3, '0') + '.jpg'), type: 'jpeg', quality: 90 }); await page.waitForTimeout(40); } };
    await film(7);
    for (const step of steps) { await Promise.all([step(page), film(3)]); await film(9); }
    await film(6);
    await page.close();
    execFileSync('ffmpeg', ['-y', '-loglevel', 'error', '-framerate', '6', '-i', path.join(frames, '%03d.jpg'), '-vf', 'scale=900:-1,split[a][b];[a]palettegen=96[p];[b][p]paletteuse=dither=none', path.join(out, name + '.gif')]);
    fs.rmSync(frames, { recursive: true });
  }
  await browser.close();
})();
