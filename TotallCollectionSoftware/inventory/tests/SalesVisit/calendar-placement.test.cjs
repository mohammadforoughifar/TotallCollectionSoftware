'use strict';

const { test } = require('node:test');
const assert = require('node:assert/strict');
const vm = require('node:vm');
const fs = require('node:fs');
const path = require('node:path');

// Evaluate the actual JavaScript embedded in the shared Razor date picker.
const razor = fs.readFileSync(path.join(__dirname, '../../src/Inventory.Client/Shared/DatePicker.razor'), 'utf8');
const script = razor.match(/private const string DpJs = @"([\s\S]*?)";/)[1];

function setup({ width = 390, height = 640, visualViewport = null, elements = {}, getComputedStyle } = {}) {
    const callbacks = {};
    const viewportCallbacks = {};
    const popovers = [];
    const document = {
        documentElement: {},
        addEventListener() {},
        querySelector(selector) { return elements[selector] || null; },
        querySelectorAll() { return popovers; }
    };
    const window = {
        innerWidth: width, innerHeight: height, visualViewport,
        addEventListener(type, callback) { callbacks[type] = callback; }
    };
    if (getComputedStyle) window.getComputedStyle = getComputedStyle;
    if (visualViewport) visualViewport.addEventListener = (type, callback) => { viewportCallbacks[type] = callback; };
    vm.runInNewContext(script, { document, window });
    return { window, callbacks, viewportCallbacks, popovers };
}

function calendar(naturalWidth = 292, naturalHeight = 390) {
    const style = { visibility: 'hidden' };
    let maxHeight = '', width = '';
    const pop = {
        style, scrollTop: 0, resetCount: 0, writes: 0,
        get offsetWidth() { return parseFloat(style.width) || naturalWidth; },
        get offsetHeight() { return Math.min(naturalHeight, parseFloat(style.maxHeight) || naturalHeight); },
        get clientHeight() { return this.offsetHeight - 2; },
        scrollHeight: naturalHeight - 2,
        closest(selector) { return selector === '.dp-popover' ? this : null; },
        contains(target) { return target === this; }
    };
    Object.defineProperty(style, 'maxHeight', {
        get() { return maxHeight; },
        set(value) {
            if (maxHeight && !value) { pop.resetCount++; pop.scrollTop = 0; }
            pop.writes++;
            maxHeight = value;
        }
    });
    Object.defineProperty(style, 'width', {
        get() { return width; },
        set(value) { width = value; }
    });
    return pop;
}

function anchor(top, right, width = 200) {
    return {
        style: {},
        getBoundingClientRect() { return { top, bottom: top + 35, right, left: right - width }; },
        contains() { return false; }
    };
}

function bar(top, bottom) {
    return { getClientRects() { return [1]; }, getBoundingClientRect() { return { top, bottom }; } };
}

const px = value => Number.parseInt(value, 10);

test('photo-style drawer: calendar stays visible in a narrow and short viewport', () => {
    const { window } = setup({ width: 320, height: 290 });
    const pop = calendar();
    assert.equal(window.dpPlace(anchor(200, 300), pop), true);
    assert.ok(px(pop.style.top) >= 8);
    assert.ok(px(pop.style.top) + pop.offsetHeight <= 282);
    assert.ok(px(pop.style.left) >= 8);
    assert.ok(px(pop.style.left) + pop.offsetWidth <= 312);
    assert.equal(pop.style.overflowY, 'auto');
});

test('keyboard resize uses the visible viewport and repositions the open calendar', () => {
    const vp = { offsetLeft: 0, offsetTop: 180, width: 390, height: 240 };
    const { window, viewportCallbacks, popovers } = setup({ height: 800, visualViewport: vp });
    const pop = calendar();
    const input = anchor(340, 350);
    popovers.push(pop);
    window.dpPlace(input, pop);
    assert.ok(px(pop.style.top) >= 188);
    assert.ok(px(pop.style.top) + pop.offsetHeight <= 412);
    assert.equal(typeof viewportCallbacks.resize, 'function');
    vp.offsetTop = 30;
    vp.height = 550;
    viewportCallbacks.resize();
    assert.ok(px(pop.style.top) + pop.offsetHeight <= 572);
});

test('a previously narrowed calendar regains its normal width after rotation', () => {
    const vp = { offsetLeft: 0, offsetTop: 0, width: 240, height: 500 };
    const { window } = setup({ visualViewport: vp });
    const pop = calendar();
    window.dpPlace(anchor(100, 220), pop);
    assert.equal(pop.offsetWidth, 224);
    vp.width = 720;
    window.dpPlace(anchor(100, 680), pop);
    assert.equal(pop.offsetWidth, 292);
    assert.equal(px(pop.style.left), 388);
});

test('last approval order: when the document cannot scroll further the whole calendar opens above', () => {
    const { window } = setup({ width: 1280, height: 720, elements: { '.tabbar': bar(66, 108) } });
    const pop = calendar(292, 390);
    const input = anchor(570, 900);
    let scrolls = 0;
    input.scrollIntoView = options => { scrolls++; assert.equal(options.behavior, 'instant'); };
    assert.equal(window.dpPlace(input, pop), true);
    assert.equal(scrolls, 1, 'try to reveal the field below the sticky tab bar first');
    assert.equal(input.style.scrollMarginTop, '116px');
    assert.equal(px(pop.style.top), 174);
    assert.equal(pop.offsetHeight, 390, 'the calendar is not cut in half at the bottom of the page');
    assert.equal(px(pop.style.top) + pop.offsetHeight + 6, 570);
    assert.equal(pop.style.overscrollBehavior, 'contain');
});

test('last order in the middle of a phone viewport moves just enough to fit the calendar above', () => {
    const { window } = setup({ width: 390, height: 640, elements: { '.tabbar': bar(56, 94) } });
    const pop = calendar(292, 390);
    const input = anchor(345, 350);
    const rect = input.getBoundingClientRect;
    const calls = [];
    input.getBoundingClientRect = () => calls.includes('end') ? { top: 540, bottom: 575, left: 150, right: 350 } : rect();
    input.scrollIntoView = options => { calls.push(options.block); assert.equal(options.behavior, 'instant'); };
    window.dpPlace(input, pop);
    assert.deepEqual(calls, ['start', 'end']);
    assert.equal(input.style.scrollMarginBottom, '8px');
    assert.equal(px(pop.style.top), 144);
    assert.equal(pop.offsetHeight, 390);
    assert.equal(px(pop.style.top) + pop.offsetHeight + 6, 540);
});

test('internal scrolling and repeated placement never clear max-height or reset the calendar scroll', () => {
    const { window, callbacks, popovers } = setup({ width: 390, height: 360 });
    const pop = calendar(292, 390);
    const input = anchor(105, 350);
    let scrolls = 0;
    input.scrollIntoView = () => { scrolls++; };
    popovers.push(pop);
    assert.equal(window.dpPlace(input, pop), true);
    assert.equal(scrolls, 1);
    assert.equal(px(pop.style.maxHeight), 206);
    pop.scrollTop = 100;
    callbacks.scroll({ target: pop });
    assert.equal(pop.scrollTop, 100, 'scroll events originating inside the popover must be ignored');
    // CSSOM can serialize fractional pixels differently; that is not a geometry change.
    pop.style.maxHeight = '205.9999px';
    pop.writes = 0;
    // The previous JS listener may still exist in a PWA tab upgraded without a reload.
    window.dpPlace(input, pop, false);
    assert.equal(scrolls, 1, 'repositioning must never scroll the field again');
    assert.equal(pop.writes, 0, 'an unchanged fractional max-height must not be written again');
    assert.equal(pop.style.maxHeight, '205.9999px');
    assert.equal(pop.scrollTop, 100, 'even the old listener must not reset scroll when calling the new placement');
    assert.equal(pop.resetCount, 0, 'max-height must not be temporarily cleared');
});

test('scrolling a day is ignored, but scrolling outside still repositions without locking the page', () => {
    const { window, callbacks, popovers } = setup({ width: 1024, height: 400, elements: { '.tabbar': bar(66, 108), '.app-bottom-nav': bar(338, 400) } });
    const pop = calendar(292, 307);
    const input = anchor(200, 410);
    let scrollCalls = 0, reads = 0;
    input.scrollIntoView = () => { scrollCalls++; };
    const rect = input.getBoundingClientRect;
    input.getBoundingClientRect = () => { reads++; return rect(); };
    popovers.push(pop);
    window.dpPlace(input, pop);
    const initialScrollCalls = scrollCalls, initialReads = reads;
    pop.scrollTop = 75;
    callbacks.scroll({ target: { closest: selector => selector === '.dp-popover' ? pop : null } });
    assert.equal(reads, initialReads, 'scrolling a nested day must not trigger placement');
    assert.equal(pop.scrollTop, 75);
    callbacks.scroll({ target: { closest: () => null } });
    assert.ok(reads > initialReads, 'outside scrolling must still refresh the popup position');
    assert.equal(scrollCalls, initialScrollCalls, 'outside scrolling must not programmatically scroll the page');
    assert.equal(pop.scrollTop, 75, 'outside scrolling must not reset the calendar');
});

test('the popup stays clear of the sticky tab bar and mobile bottom navigation', () => {
    const { window } = setup({ width: 390, height: 640, elements: { '.tabbar': bar(56, 94), '.app-bottom-nav': bar(578, 640) } });
    const pop = calendar(292, 390);
    const input = anchor(500, 350);
    input.scrollIntoView = () => {};
    window.dpPlace(input, pop);
    assert.equal(input.style.scrollMarginTop, '102px');
    assert.equal(px(pop.style.top), 104);
    assert.equal(pop.offsetHeight, 390);
    assert.ok(px(pop.style.top) >= 102, 'above position clears the sticky tab bar');
    assert.ok(px(pop.style.top) + pop.offsetHeight < 578, 'calendar clears the mobile bottom navigation');
});

test('laptop midpoint: a short document that cannot scroll still shows the whole calendar', () => {
    const { window } = setup({ width: 1024, height: 600, elements: { '.tabbar': bar(66, 108), '.app-bottom-nav': bar(538, 600) } });
    const pop = calendar(292, 307);
    const input = anchor(280, 410);
    const calls = [];
    input.scrollIntoView = options => { calls.push(options.block); assert.equal(options.behavior, 'instant'); };
    window.dpPlace(input, pop);
    assert.deepEqual(calls, ['start', 'end']);
    assert.equal(input.style.scrollMarginBottom, '70px');
    assert.equal(px(pop.style.top), 223, 'the popup uses the side with more room and clamps to the safe bottom');
    assert.equal(pop.offsetHeight, 307, 'the full calendar fits in the safe viewport even when neither side alone fits');
    assert.ok(px(pop.style.top) + pop.offsetHeight <= 530);
});

test('laptop with a short viewport maximizes internal scrolling when neither side has 180px', () => {
    const { window } = setup({ width: 1024, height: 400, elements: { '.tabbar': bar(66, 108), '.app-bottom-nav': bar(338, 400) } });
    const pop = calendar(292, 307);
    const input = anchor(215, 410);
    input.scrollIntoView = () => {};
    window.dpPlace(input, pop);
    assert.equal(px(pop.style.top), 116);
    assert.equal(pop.offsetHeight, 214);
    assert.equal(px(pop.style.top) + pop.offsetHeight, 330);
    assert.equal(pop.style.overflowY, 'auto');
});

test('a field scrolled under the sticky bar cannot extend the popup below the bottom navigation', () => {
    const { window } = setup({ width: 1024, height: 400, elements: { '.tabbar': bar(66, 108), '.app-bottom-nav': bar(338, 400) } });
    const pop = calendar(292, 307);
    const input = anchor(70, 410);
    input.scrollIntoView = () => {};
    window.dpPlace(input, pop, false);
    assert.equal(px(pop.style.top), 116);
    assert.equal(pop.offsetHeight, 214);
    assert.equal(px(pop.style.top) + pop.offsetHeight, 330);
});

test('a laptop field just below the sticky bar uses all remaining space when the screen is very short', () => {
    const { window } = setup({ width: 1024, height: 400, elements: { '.tabbar': bar(66, 108), '.app-bottom-nav': bar(338, 400) } });
    const pop = calendar(292, 307);
    const input = anchor(116, 410);
    input.scrollIntoView = () => {};
    window.dpPlace(input, pop);
    assert.equal(px(pop.style.top), 116);
    assert.equal(pop.offsetHeight, 214);
    assert.equal(px(pop.style.top) + pop.offsetHeight, 330);
});

test('laptop with a six-week calendar prefers the side that can fit it completely', () => {
    const { window } = setup({ width: 1280, height: 720, elements: { '.tabbar': bar(66, 108) } });
    const pop = calendar(292, 390);
    const input = anchor(535, 900);
    input.scrollIntoView = () => {};
    window.dpPlace(input, pop);
    assert.equal(px(pop.style.top), 139);
    assert.equal(pop.offsetHeight, 390);
    assert.ok(px(pop.style.top) + pop.offsetHeight + 6 === 535);
});

test('fixed coordinates account for a transformed ancestor without relying on ui.js', () => {
    const parent = { parentElement: null, clientLeft: 1, clientTop: 1,
        getBoundingClientRect() { return { left: 80, top: 120 }; } };
    const { window } = setup({ width: 900, height: 800, getComputedStyle: node => node === parent ? { transform: 'matrix(1,0,0,1,0,4)' } : {} });
    const pop = calendar();
    pop.parentElement = parent;
    const input = anchor(100, 500);
    window.dpPlace(input, pop);
    assert.equal(px(pop.style.left), 127, 'the right edge still aligns with the field in viewport coordinates');
    assert.equal(px(pop.style.top), 20, 'the popup still opens six pixels below the field in viewport coordinates');
});
