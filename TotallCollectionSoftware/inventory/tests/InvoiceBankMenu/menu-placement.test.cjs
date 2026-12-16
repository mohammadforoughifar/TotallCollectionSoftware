'use strict';

// Simulated-DOM test of the invoice combo placement (no browser needed).
// It loads the production js/order-entry.js and checks that the bank list always
// lands under its own field — with 1 item row and with 12 item rows — instead of
// wherever the stale inline coordinates point.
const { test } = require('node:test');
const assert = require('node:assert/strict');
const vm = require('node:vm');
const fs = require('node:fs');
const path = require('node:path');

const source = fs.readFileSync(path.join(__dirname, '../../src/Inventory.Client/wwwroot/js/order-entry.js'), 'utf8');

function setup({ width = 1280, height = 720, visualViewport = null } = {}) {
    menuModal = null;
    const listeners = {};
    const viewportListeners = {};
    const observed = [];
    const state = { menus: [] };
    const documentElement = { getAttribute: name => (name === 'dir' ? 'rtl' : null) };
    const document = {
        activeElement: null,
        documentElement,
        addEventListener(type, cb) { listeners[type] = cb; },
        querySelectorAll(selector) { return selector === '.ss-menu[data-order-constrained="true"]' ? state.menus : []; },
        querySelector() { return null; }
    };
    const window = {
        innerWidth: width, innerHeight: height,
        visualViewport: visualViewport && Object.assign(visualViewport, {
            addEventListener(type, cb) { viewportListeners[type] = cb; }
        }),
        addEventListener(type, cb) { listeners[type] = cb; },
        requestAnimationFrame(cb) { cb(); return 1; },
        getComputedStyle() { return { direction: 'rtl' }; },
        ResizeObserver: function (cb) { this.observe = el => observed.push({ el, cb }); this.unobserve = () => {}; }
    };
    const context = { window, document, setTimeout, console };
    vm.runInNewContext(source, context);
    return { window, document, state, observed, listeners, viewportListeners, api: context.window.appMenu };
}

// Anchor and menu in *viewport* coordinates, like getBoundingClientRect gives.
function makeAnchor(rect, { visible = true, modal = null, visit = false } = {}) {
    return {
        rect,
        getClientRects: () => (visible ? [rect] : []),
        getBoundingClientRect: () => rect,
        ownerDocument: { documentElement: { getAttribute: () => 'rtl' } },
        closest: sel => sel === '.modal-content' ? modal : (sel === '.vis-form' && visit ? {} : null)
    };
}

function makeMenu(rect, { height = 240 } = {}) {
    const attrs = {};
    return {
        style: { visibility: 'hidden' },
        scrollHeight: height,
        getBoundingClientRect: () => rect,
        setAttribute: (k, v) => { attrs[k] = v; },
        removeAttribute: k => { delete attrs[k]; },
        getAttribute: k => attrs[k],
        attrs,
        closest: sel => (sel === '.modal-content' ? menuModal : null)
    };
}

let menuModal = null;

test('menu sits under its own field, not in the middle of the page', () => {
    const f = setup();
    const modal = { getBoundingClientRect: () => ({ left: 60, top: 40, right: 1220, bottom: 680 }) };
    menuModal = modal;
    const field = { left: 900, top: 300, right: 1140, bottom: 338, width: 240, height: 38 };
    const anchor = makeAnchor(field, { modal });
    const menu = makeMenu({ left: 0, top: 0, right: 0, bottom: 0 });

    assert.equal(f.api.place(anchor, menu), true);
    assert.equal(menu.style.visibility, 'visible');
    // top: right below the field (bottom + 4)
    assert.equal(menu.style.top, '342px');
    // RTL: right edge of the menu aligns with the right edge of the field
    const width = Math.min(Math.max(field.width, 230), 1220 - 8 - 68);
    assert.equal(menu.style.left, String(Math.round(field.right - width)) + 'px');
    assert.equal(menu.style.width, String(Math.round(width)) + 'px');
    assert.equal(menu.attrs['data-menu-placed'], 'true');
});

test('placement does not depend on how many item rows the invoice has', () => {
    const f = setup();
    const modal = { getBoundingClientRect: () => ({ left: 60, top: 40, right: 1220, bottom: 680 }) };
    menuModal = modal;
    for (const rows of [1, 3, 5, 8]) {
        // هرچه ردیف بیشتر، فیلد پایین‌تر (بدنهٔ مودال اسکرول شده) — صفحه ثابت است.
        const top = 120 + rows * 46;
        const field = { left: 900, top, right: 1140, bottom: top + 38, width: 240, height: 38 };
        const anchor = makeAnchor(field, { modal });
        const menu = makeMenu({ left: 0, top: 0, right: 0, bottom: 0 }, { height: 250 });
        const ok = f.api.place(anchor, menu);
        assert.equal(ok, true, `rows=${rows}`);
        const placedTop = Number(menu.style.top.replace('px', ''));
        const distance = placedTop - field.bottom;
        // either right below (4px) or right above when there is no room below
        assert.ok(distance === 4 || placedTop + 250 <= field.top,
            `rows=${rows}: menu must stay attached to its field (top=${menu.style.top}, field=${field.top}..${field.bottom})`);
        assert.ok(placedTop >= 48 && placedTop + 250 <= 672, `rows=${rows}: menu must stay inside the modal box`);
    }
});

test('menu above the field when there is no room below (tall invoice)', () => {
    const f = setup();
    const modal = { getBoundingClientRect: () => ({ left: 60, top: 40, right: 1220, bottom: 680 }) };
    menuModal = modal;
    const field = { left: 900, top: 600, right: 1140, bottom: 638, width: 240, height: 38 };
    const menu = makeMenu({ left: 0, top: 0, right: 0, bottom: 0 }, { height: 250 });
    assert.equal(f.api.place(makeAnchor(field, { modal }), menu), true);
    const top = Number(menu.style.top.replace('px', ''));
    assert.ok(top + Number(menu.style.maxHeight.replace('px', '')) <= field.top + 1,
        'منو نباید روی فیلد بیفتد');
    assert.ok(top >= 48, 'منو نباید از بالای مودال بیرون بزند');
});

test('hidden field (inactive tab / scrolled away) keeps the menu hidden', () => {
    const f = setup();
    const modal = { getBoundingClientRect: () => ({ left: 60, top: 40, right: 1220, bottom: 680 }) };
    menuModal = modal;
    const menu = makeMenu({ left: 0, top: 0, right: 0, bottom: 0 });
    menu.closest = sel => (sel === '.modal-content' ? modal : null);

    const invisible = makeAnchor({ left: 900, top: 300, right: 1140, bottom: 338, width: 240, height: 38 }, { modal, visible: false });
    assert.equal(f.api.place(invisible, menu), false);
    assert.equal(menu.style.visibility, 'hidden');

    // فیلدی که بالای کادر مودال اسکرول شده (پشت سربرگ مودال)
    const offscreen = makeAnchor({ left: 900, top: -60, right: 1140, bottom: 8, width: 240, height: 38 }, { modal });
    menu.style.visibility = 'visible';
    assert.equal(f.api.place(offscreen, menu), false);
    assert.equal(menu.style.visibility, 'hidden');
    assert.equal(menu.attrs['data-menu-placed'], undefined);
});

test('fixed-origin offsets are removed so a transformed ancestor cannot shift the menu', () => {
    const f = setup();
    f.window.fixedOrigin = () => ({ left: 60, top: 40 });
    const modal = { getBoundingClientRect: () => ({ left: 60, top: 40, right: 1220, bottom: 680 }) };
    menuModal = modal;
    const field = { left: 900, top: 300, right: 1140, bottom: 338, width: 240, height: 38 };
    const menu = makeMenu({ left: 0, top: 0, right: 0, bottom: 0 });
    assert.equal(f.api.place(makeAnchor(field, { modal }), menu), true);
    assert.equal(menu.style.top, '302px');  // 342 - 40
    assert.equal(Number(menu.style.left.replace('px', '')) + 60 >= 60, true);
});

test('layout changes re-place the open menu and the modal is observed', () => {
    const f = setup();
    const body = { getBoundingClientRect: () => ({}) };
    const modal = { getBoundingClientRect: () => ({ left: 60, top: 40, right: 1220, bottom: 680 }), querySelector: () => body };
    menuModal = modal;
    const field = { left: 900, top: 300, right: 1140, bottom: 338, width: 240, height: 38 };
    const menu = makeMenu({ left: 0, top: 0, right: 0, bottom: 0 });
    menu.closest = sel => (sel === '.modal-content' ? modal : null);
    const anchor = makeAnchor(field, { modal });
    anchor.closest = sel => (sel === '.modal-content' ? modal : null);
    f.api.placeSoon(anchor, menu);
    assert.equal(f.observed.length, 2, 'مودال و بدنهٔ آن باید مشاهده شوند');
    const before = menu.style.top;
    // با بلندشدن فرم (ردیف تازه)، همان ناظر منو را از نو جای‌گذاری می‌کند
    field.top = 420; field.bottom = 458;
    f.state.menus = [Object.assign(menu, { _orderAnchor: anchor })];
    f.observed[0].cb();
    const after = Number(menu.style.top.replace('px', ''));
    assert.notEqual(menu.style.top, before, 'منو نباید روی مختصات کهنه بماند');
    // منو یا زیر فیلد تازه است یا (اگر جا نبود) درست بالای آن — نه جای قبلی
    assert.ok(after >= 462 || after + Number(menu.style.maxHeight.replace('px', '')) <= 421,
        `منو باید به فیلد تازه بچسبد (top=${menu.style.top})`);
});

test('mobile visit bank list follows its input when the page scrolls', () => {
    const f = setup({ width: 390, height: 844 });
    const field = { left: 208, top: 600, right: 358, bottom: 638, width: 150, height: 38 };
    const anchor = makeAnchor(field, { visit: true });
    const menu = makeMenu({ left: 0, top: 0, right: 0, bottom: 0 }, { height: 250 });
    f.api.placeSoon(anchor, menu);
    f.state.menus = [menu];
    assert.equal(menu.style.top, '642px');
    assert.equal(menu.style.maxHeight, '194px', 'the menu should shrink rather than jump above the field');
    assert.equal(menu.style.left, '128px'); // RTL: aligned to field right edge
    field.top = 400; field.bottom = 438;
    f.listeners.scroll();
    assert.equal(menu.style.top, '442px', 'menu must follow the field, not stay mid-page');
    assert.equal(menu.style.maxHeight, '250px');
});

test('mobile keyboard clamps the visit bank list to the visual viewport', () => {
    const visualViewport = { offsetLeft: 0, offsetTop: 0, width: 390, height: 844 };
    const f = setup({ width: 390, height: 844, visualViewport });
    const field = { left: 208, top: 510, right: 358, bottom: 548, width: 150, height: 38 };
    const menu = makeMenu({ left: 0, top: 0, right: 0, bottom: 0 }, { height: 180 });
    f.api.placeSoon(makeAnchor(field, { visit: true }), menu);
    f.state.menus = [menu];
    assert.equal(menu.style.top, '552px');

    // Keyboard opens: the layout viewport remains 844px tall, but only 590px is visible.
    visualViewport.height = 590;
    f.viewportListeners.resize();
    assert.equal(menu.style.top, '326px', 'menu should move above its field rather than hide behind keyboard');
    assert.equal(menu.style.maxHeight, '180px');

    // A visual-viewport scroll without a window scroll should also re-place the menu.
    field.top = 300; field.bottom = 338;
    f.viewportListeners.scroll();
    assert.equal(menu.style.top, '342px');
});

test('visit bank list opens fully above the field when less than three rows fit below', () => {
    // گوشی: فیلد نزدیک پایین صفحه است و زیر آن فقط ~۹۴px (دو ردیف) جا می‌ماند.
    // قبلاً منو به همان دو ردیف فشرده می‌شد و اسکرول داخلش عملاً بی‌فایده بود.
    const f = setup({ width: 390, height: 844 });
    const field = { left: 208, top: 700, right: 358, bottom: 738, width: 150, height: 38 };
    const anchor = makeAnchor(field, { visit: true });
    const menu = makeMenu({ left: 0, top: 0, right: 0, bottom: 0 }, { height: 250 });
    assert.equal(f.api.place(anchor, menu), true);
    assert.equal(menu.style.maxHeight, '250px', 'لیست نباید به دو ردیف فشرده شود');
    assert.equal(menu.style.top, '446px', '646 - 4 = پایینِ منو دقیقاً بالای فیلد');
    assert.ok(Number(menu.style.top.replace('px', '')) + 250 <= field.top - 4 + 1,
        'منو کامل و چسبیده بالای فیلد می‌نشیند');
    assert.equal(menu.style.left, '128px');
});

test('scrolling inside the open list does not re-place the menu or reset its scroll', () => {
    const f = setup({ width: 1280, height: 720 });
    const box = { getBoundingClientRect: () => ({ left: 100, right: 500, top: 400, bottom: 600 }) };
    let rect = { left: 150, right: 250, top: 530, bottom: 570, width: 100 };
    const anchor = { closest: () => box, getBoundingClientRect: () => rect };
    // منوی بلند که بالای فیلد به 118px بریده می‌شود (مثل فهرست بلند بانک‌ها).
    const menu = makeMenu({ left: 0, top: 0, right: 0, bottom: 0 }, { height: 250 });
    // رفتار واقعی المان: با افزایش maxHeight، scrollTop به محدودهٔ معتبر بریده می‌شود.
    const contentHeight = 250;
    let scrollTop = 0, clientHeight = 250;
    Object.defineProperty(menu, 'scrollTop', {
        get: () => scrollTop,
        set: v => { scrollTop = Math.max(0, Math.min(v, contentHeight - clientHeight)); }
    });
    let maxHeightValue = '';
    Object.defineProperty(menu.style, 'maxHeight', {
        get: () => maxHeightValue,
        set: v => {
            maxHeightValue = v;
            clientHeight = Math.min(contentHeight, parseInt(v, 10) || 250);
            scrollTop = Math.max(0, Math.min(scrollTop, contentHeight - clientHeight));
        }
    });
    assert.equal(f.api.place(anchor, menu), true);
    f.state.menus = [menu];
    assert.equal(menu.style.maxHeight, '118px');
    scrollTop = 60; // کاربر فهرست بانک‌ها را پایین کشیده است
    // اسکرول داخل خود منو (target داخل .ss-menu) نباید جای‌گذاری را دوباره اجرا کند.
    f.listeners.scroll({ target: { closest: sel => (sel === '.ss-menu' ? {} : null) } });
    assert.equal(scrollTop, 60, 'جای اسکرول لیست نباید با اسکرول داخل منو به بالا برگردد');
    assert.equal(menu.style.top, '408px');
    assert.equal(menu.style.maxHeight, '118px');
    // اما اسکرول صفحه (هدفِ بیرون منو) هنوز منو را با فیلد همراه می‌کند.
    rect = { ...rect, top: 430, bottom: 470 };
    f.listeners.scroll({ target: { closest: () => null } });
    assert.equal(menu.style.top, '474px');
});

test('menu never floats mid-page: always glued to its field and inside the box', () => {
    // جاروب کامل موقعیت فیلد روی صفحهٔ گوشی: منو یا دقیقاً زیر فیلد است یا دقیقاً
    // بالای آن — هیچ‌گاه جدا و «وسط صفحه» نمی‌افتد.
    const f = setup({ width: 390, height: 844 });
    let placed = 0;
    for (const visit of [true, false]) {
        for (let top = 8; top <= 844 - 38; top += 37) {
            for (const height of [30, 38]) {
                const field = { left: 60, top, right: 210, bottom: top + height, width: 150, height };
                const anchor = makeAnchor(field, { visit });
                for (const natural of [45, 135, 180, 250]) {
                    const menu = makeMenu({ left: 0, top: 0, right: 0, bottom: 0 }, { height: natural });
                    if (!f.api.place(anchor, menu)) continue; // پنهان‌شده = هرگز شناور
                    placed++;
                    const placedTop = Number(menu.style.top.replace('px', ''));
                    const placedHeight = Number(menu.style.maxHeight.replace('px', ''));
                    const below = placedTop === field.bottom + 4;
                    const above = placedTop + placedHeight === field.top - 4;
                    assert.ok(below || above,
                        `visit=${visit} top=${top} h=${height} nat=${natural}: menu must touch its field (top=${placedTop}, h=${placedHeight})`);
                    assert.ok(placedTop >= 8 && placedTop + placedHeight <= 836,
                        `visit=${visit} top=${top} nat=${natural}: menu must stay inside the viewport box`);
                    assert.ok(placedHeight <= natural, 'menu must not exceed its natural height');
                }
            }
        }
    }
    assert.ok(placed > 300, `expected many placements, got ${placed}`);
});

test('mobile visit warehouse menu stays inside the screen and under its field', () => {
    const f = setup({ width: 390, height: 844 });
    const field = { left: 22, top: 312, right: 368, bottom: 342, width: 346, height: 30 };
    const menu = makeMenu({ left: 0, top: 0, right: 0, bottom: 0 }, { height: 180 });
    assert.equal(f.api.place(makeAnchor(field, { visit: true }), menu), true);
    assert.equal(menu.style.top, '346px');
    assert.equal(menu.style.left, '22px');
    assert.equal(menu.style.width, '346px');
    assert.ok(Number.parseInt(menu.style.left, 10) + Number.parseInt(menu.style.width, 10) <= 382);
});
