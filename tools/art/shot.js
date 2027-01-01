// Renders one HTML page to a PNG with headless Chromium (used by gen_art.py): node shot.js <page.html> <out.png> <w> <h> <transparent 0|1>
const { chromium } = require('playwright');
(async () => {
  const [,, file, out, w, h, transparent] = process.argv;
  const b = await chromium.launch();
  const p = await b.newPage({ viewport: { width: +w, height: +h }, deviceScaleFactor: 1 });
  await p.goto('file://' + file);
  await p.evaluate(() => document.fonts.ready);
  await p.waitForTimeout(200);
  await p.screenshot({ path: out, omitBackground: transparent === '1', clip: { x: 0, y: 0, width: +w, height: +h } });
  await b.close();
})();
