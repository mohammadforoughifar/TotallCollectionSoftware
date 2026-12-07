const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const vm = require('node:vm');

const componentPath = path.resolve(__dirname, '../../src/Inventory.Client/Shared/DatePicker.razor');
const source = fs.readFileSync(componentPath, 'utf8');
const marker = 'private const string DpJs = @"';
const start = source.indexOf(marker);
assert.notEqual(start, -1, 'DatePicker must expose its placement script');
const scriptStart = start + marker.length;
const scriptEnd = source.indexOf('";', scriptStart);
assert.notEqual(scriptEnd, -1, 'DatePicker placement script must be terminated');
const placementScript = source.slice(scriptStart, scriptEnd);

function placeCalendar({ viewport, anchorRect, popWidth = 292, popHeight = 400 }) {
  const windowListeners = {};
  const visualViewport = {
    offsetLeft: viewport.offsetLeft ?? 0,
    offsetTop: viewport.offsetTop ?? 0,
    width: viewport.width,
    height: viewport.height,
    addEventListener() {}
  };
  const window = {
    innerWidth: viewport.width,
    innerHeight: viewport.height,
    visualViewport,
    addEventListener(name, handler) { windowListeners[name] = handler; }
  };
  const document = { addEventListener() {}, querySelectorAll() { return []; } };
  const context = { window, document, CustomEvent: function CustomEvent() {} };
  vm.runInNewContext(placementScript, context, { filename: 'DatePicker.DpJs' });

  const anchor = {
    rect: { ...anchorRect },
    scrollCalls: 0,
    scrollIntoView(options) {
      this.scrollCalls++;
      this.scrollOptions = options;
      // Model a normal mobile page scroll: keep the date field at the top of
      // the currently visible visual viewport with its full height preserved.
      this.rect = {
        ...this.rect,
        top: visualViewport.offsetTop + 8,
        bottom: visualViewport.offsetTop + 48
      };
    },
    getBoundingClientRect() { return { ...this.rect }; }
  };
  const pop = { style: {}, offsetWidth: popWidth, offsetHeight: popHeight, scrollHeight: popHeight };
  assert.equal(window.dpPlace(anchor, pop), true, 'calendar placement should succeed');
  return { anchor, pop, windowListeners };
}

// Desktop: preserve the field anchor and the component's 292px calendar size.
{
  const { anchor, pop } = placeCalendar({
    viewport: { width: 1280, height: 800 },
    anchorRect: { top: 120, bottom: 160, left: 700, right: 900 }
  });
  assert.equal(pop.style.top, '166px', 'desktop calendar opens 6px below its date field');
  assert.equal(pop.style.left, '608px', 'calendar right edge aligns with the field');
  assert.equal(pop.style.width, '', 'normal viewport keeps the standard 292px width');
  assert.equal(anchor.scrollCalls, 0, 'desktop page should not scroll when there is room');
}

// Phone: when the field is near the bottom, scroll it into view instead of
// flipping the calendar above it; the popup remains inside the visible screen.
{
  const { anchor, pop } = placeCalendar({
    viewport: { width: 390, height: 640 },
    anchorRect: { top: 540, bottom: 580, left: 10, right: 300 }
  });
  assert.equal(anchor.scrollCalls, 1, 'phone viewport should bring a low field into view');
  assert.equal(anchor.scrollOptions.block, 'start');
  assert.equal(pop.style.top, '54px', 'phone calendar stays directly below the scrolled field');
  assert.equal(pop.style.left, '8px', 'phone calendar remains within the left viewport edge');
  assert.ok(Number.parseFloat(pop.style.top) + Number.parseFloat(pop.style.maxHeight) <= 632,
    'phone calendar stays within the visible viewport');
  assert.equal(pop.style.overflowY, 'auto', 'short phone viewports can scroll inside the calendar');
}

// Mobile keyboard / visualViewport: placement uses the visible viewport rather
// than innerHeight, and still keeps the calendar below its anchor.
{
  const { anchor, pop } = placeCalendar({
    viewport: { width: 390, height: 300, offsetTop: 180 },
    anchorRect: { top: 450, bottom: 490, left: 20, right: 310 }
  });
  assert.equal(anchor.scrollCalls, 1, 'reduced visual viewport should reposition the field');
  assert.equal(pop.style.top, '234px', 'keyboard-sized viewport keeps the popup below the field');
  assert.ok(Number.parseFloat(pop.style.top) + Number.parseFloat(pop.style.maxHeight) <= 472,
    'calendar bottom stays above the visible viewport edge');
}

// Very narrow phone: cap width and clamp horizontal placement without changing
// the vertical anchor behavior.
{
  const { pop } = placeCalendar({
    viewport: { width: 280, height: 600 },
    anchorRect: { top: 100, bottom: 140, left: 10, right: 200 }
  });
  assert.equal(pop.style.width, '264px');
  assert.equal(pop.style.left, '8px');
  assert.equal(pop.style.top, '146px');
}

console.log('PASS: desktop, phone, visualViewport, and narrow-screen calendar placement');
