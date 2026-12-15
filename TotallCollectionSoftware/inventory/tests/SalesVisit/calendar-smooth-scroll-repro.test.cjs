'use strict';
// Regression test for the OpeningBalanceWizard calendar bug:
// Bootstrap sets `:root { scroll-behavior: smooth }`, so a scroll requested as
// behavior:'auto' is an ANIMATED scroll and the immediately following
// getBoundingClientRect() returns the OLD position. dpPlace then computed
// top/maxHeight from stale geometry — the calendar opened squeezed at the old
// spot with days cut off and the footer clipped (as shown in the screenshot).
// The fix: pass behavior:'instant' so the scroll applies synchronously.
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const vm = require('node:vm');

const razor = fs.readFileSync(
  path.join(__dirname, '../../src/Inventory.Client/Shared/DatePicker.razor'), 'utf8');
const script = razor.match(/private const string DpJs = @"([\s\S]*?)";/)[1];

function run() {
  const viewport = { width: 1645, height: 837, offsetLeft: 0, offsetTop: 0 };
  const visualViewport = {
    offsetLeft: 0, offsetTop: 0, width: viewport.width, height: viewport.height,
    addEventListener() {}
  };
  const window = {
    innerWidth: viewport.width, innerHeight: viewport.height, visualViewport,
    addEventListener() {}
  };
  const document = { addEventListener() {}, querySelectorAll() { return []; } };
  const rafQueue = [];
  const context = {
    window, document,
    CustomEvent: function CustomEvent() {},
    requestAnimationFrame(cb) { rafQueue.push(cb); }
  };
  vm.runInNewContext(script, context, { filename: 'DatePicker.DpJs' });

  // Field near the bottom of the viewport, like the screenshot (~72% down).
  const anchor = {
    rect: { top: 600, bottom: 640, left: 1240, right: 1430 },
    scrollOptions: null,
    scrollIntoView(options) {
      this.scrollOptions = options;
      const apply = () => { this.rect = { ...this.rect, top: 8, bottom: 48 }; };
      if (options && options.behavior === 'instant') apply();       // sync jump
      else setTimeout(apply, 0);                                     // smooth: async
    },
    getBoundingClientRect() { return { ...this.rect }; }
  };
  const pop = { style: {}, offsetWidth: 292, offsetHeight: 400, scrollHeight: 400 };

  assert.equal(window.dpPlace(anchor, pop), true, 'placement should succeed');
  return new Promise(resolve => setTimeout(() => {
    while (rafQueue.length) rafQueue.shift()();
    resolve({ anchor, pop });
  }, 10));
}

(async () => {
  const { anchor, pop } = await run();
  const top = parseFloat(pop.style.top);
  const maxH = parseFloat(pop.style.maxHeight);
  console.log('scroll behavior used:', anchor.scrollOptions && anchor.scrollOptions.behavior);
  console.log('calendar top:', pop.style.top, 'maxHeight:', pop.style.maxHeight);
  console.log('calendar bottom:', top + maxH, '(viewport height 837)');
  assert.equal(anchor.scrollOptions.block, 'start');
  assert.equal(anchor.scrollOptions.behavior, 'instant', 'scroll must be instant, not CSS-smooth');
  assert.ok(top >= 40 && top <= 70, `calendar sits just below the scrolled field, got top=${top}`);
  assert.ok(top + maxH <= 829, `calendar fits in viewport, bottom=${top + maxH}`);
  assert.ok(maxH >= 380, `calendar not squeezed (maxHeight=${maxH}, natural 400)`);
  console.log('PASS: calendar opens fully below the scrolled field (screenshot scenario)');
})().catch(e => { console.error('FAIL:', e.message); process.exit(1); });
