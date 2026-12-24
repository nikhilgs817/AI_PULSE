// Retakes the pictures of the new interface from demo data.
// Start the demo first: AiPulse --demo --no-window --port 11462
// Then: node scripts/new-look-pictures.cjs [port] [folder]   (needs Playwright with Chromium)
const { chromium } = require('playwright');
const fs = require('fs'), path = require('path');
const port = process.argv[2] || 11462, out = process.argv[3] || path.join(__dirname, '..', 'docs', 'new-look');
const shots = [
  ['overview', 'overview', 'dark'], ['overview-light', 'overview', 'light'], ['hardware', 'hardware', 'dark'], ['models', 'models', 'dark'],
  ['agents', 'agents', 'dark'], ['usage', 'usage', 'light'], ['history', 'history', 'dark'], ['alerts', 'alerts', 'dark'],
  ['storage', 'storage', 'light'], ['automation', 'automation', 'dark', { width: 1440, height: 1500 }], ['settings', 'settings', 'light'], ['old-and-new', 'compare', 'dark'],
  ['phone', 'overview', 'dark', { width: 390, height: 844 }],
  ['custom-time', 'overview', 'light', null, page => page.click('#range-custom')],
  ['small-window', 'overview', 'light', { width: 660, height: 460 }, page => page.evaluate(() => { S.compact = true; draw(true); })]
];
(async () => {
  fs.mkdirSync(out, { recursive: true });
  const browser = await chromium.launch();
  const open = async (theme, viewport, scale) => {
    const page = await browser.newPage({ viewport, deviceScaleFactor: scale, colorScheme: theme });
    await page.goto(`http://127.0.0.1:${port}/`);
    await page.waitForTimeout(1500);
    await page.evaluate(t => { S.theme = t; draw(true); }, theme);
    return page;
  };
  const queue = [...shots];
  await Promise.all([1, 2, 3, 4].map(async () => {
    for (let s; (s = queue.shift());) {
      const page = await open(s[2], s[3] || { width: 1440, height: 900 }, 2);
      await page.evaluate(p => visit(p), s[1]);
      await page.waitForTimeout(1800);
      if (s[4]) { await s[4](page); await page.waitForTimeout(700); }
      await page.screenshot({ path: path.join(out, s[0] + '.jpg'), type: 'jpeg', quality: 82 });
      await page.close();
    }
  }));
  // The main task: something is too hot, see why.
  const page = await open('dark', { width: 1200, height: 750 }, 1), frames = path.join(out, 'frames');
  fs.mkdirSync(frames, { recursive: true });
  let n = 0;
  const film = async count => { for (let i = 0; i < count; i++) { await page.screenshot({ path: path.join(frames, String(n++).padStart(3, '0') + '.jpg'), type: 'jpeg', quality: 90 }); await page.waitForTimeout(60); } };
  await film(10);
  await page.getByText('See why').first().click();
  await film(16);
  await page.evaluate(() => visit('automation'));
  await film(12);
  await browser.close();
  console.log(`Now: ffmpeg -framerate 6 -i ${frames}/%03d.jpg -vf "scale=960:-1,split[a][b];[a]palettegen=128[p];[b][p]paletteuse" ${out}/see-why.gif`);
})();
