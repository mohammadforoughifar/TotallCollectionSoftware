'use strict';

const { test } = require('node:test');
const assert = require('node:assert/strict');
const vm = require('node:vm');
const fs = require('node:fs');
const path = require('node:path');

// Evaluate the actual JavaScript embedded in the shared Razor date picker.
const razor = fs.readFileSync(path.join(__dirname, '../../src/Inventory.Client/Shared/DatePicker.razor'), 'utf8');
const script = razor.match(/private const string DpJs = @"([\s\S]*?)";/)[1];

function setup({ width = 390, height = 640, visualViewport = null } = {}) {
    const callbacks = {};
    const viewportCallbacks = {};
    const popovers = [];
    const document = {
        addEventListener() {},
        querySelectorAll() { return popovers; }
    };
    const window = {
        innerWidth: width, innerHeight: height, visualViewport,
        addEventListener(type, callback) { callbacks[type] = callback; }
    };
    if (visualViewport) visualViewport.addEventListener = (type, callback) => { viewportCallbacks[type] = callback; };
    vm.runInNewContext(script, { document, window });
    return { window, callbacks, viewportCallbacks, popovers };
}

function calendar(naturalWidth = 292, naturalHeight = 390) {
    const style = { visibility: 'hidden' };
    return {
        style,
        get offsetWidth() { return parseFloat(style.width) || naturalWidth; },
        get offsetHeight() { return Math.min(naturalHeight, parseFloat(style.maxHeight) || naturalHeight); }
    };
}

function anchor(top, right, width = 200) {
    return {
        getBoundingClientRect() { return { top, bottom: top + 35, right, left: right - width }; },
        contains() { return false; }
    };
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
