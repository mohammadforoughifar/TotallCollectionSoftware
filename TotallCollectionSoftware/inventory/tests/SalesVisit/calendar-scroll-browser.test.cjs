'use strict';

// Optional real-Chromium fixture: production picker JS/CSS, simulated Blazor DOM.
// Run with playwright-core on NODE_PATH and CHROMIUM_PATH pointing to Chromium.
const { test } = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');

let chromium;
try { ({ chromium } = require('playwright-core')); } catch { /* optional */ }
const executablePath = process.env.CHROMIUM_PATH;
const skip = !chromium || !executablePath ? 'install playwright-core and set CHROMIUM_PATH' : false;
const client = path.resolve(__dirname, '../../src/Inventory.Client');
const read = file => fs.readFileSync(path.join(client, file), 'utf8');
const b64 = file => fs.readFileSync(path.join(client, 'wwwroot', file)).toString('base64');
const picker = read('Shared/DatePicker.razor');
const script = picker.match(/private const string DpJs = @"([\s\S]*?)";/)[1];
const approvalCss = [...read('Pages/SalesVisit/Approvals.razor').matchAll(/<style>([\s\S]*?)<\/style>/g)]
    .map(match => match[1].replaceAll('@@', '@')).join('\n');
const fa = n => String(n).replace(/[0-9]/g, d => '۰۱۲۳۴۵۶۷۸۹'[d]);
const days = Array.from({ length: 31 }, (_, i) => `<button type="button" class="dp-day" data-day="${i + 1}">${fa(i + 1)}</button>`).join('');
const popup = `<div class="dp-popover" role="group" aria-label="تقویم شمسی" tabindex="0" style="visibility:hidden;z-index:4600">
    <div class="dp-head"><button class="btn btn-sm btn-light" type="button">›</button><div class="d-flex gap-1"><select class="form-select form-select-sm"><option>مهر</option></select><select class="form-select form-select-sm"><option>۱۴۰۵</option></select></div><button class="btn btn-sm btn-light" type="button">‹</button></div>
    <div class="dp-grid">${['ش','ی','د','س','چ','پ','ج'].map(d => `<div class="dp-weekday">${d}</div>`).join('')}${'<div></div>'.repeat(4)}${days}</div>
    <div class="dp-footer d-flex justify-content-between align-items-center mt-3"><button class="btn btn-sm btn-outline-primary" type="button" data-today>امروز</button><span class="fs-7 text-muted">مهر ۱۴۰۵</span></div>
</div>`;
const field = i => `<div class="card fixture-card"><div class="card-body"><h2>سفارش ${fa(i + 1)}</h2><div class="date-picker"><div class="input-group input-group-sm"><input id="date-${i}" class="form-control" value="۱۴۰۵/۰۷/۱۴"><button class="btn btn-outline-secondary" type="button" title="انتخاب از تقویم">تقویم</button></div></div></div></div>`;
const markup = `<!doctype html><html lang="fa" dir="rtl"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1"></head><body>
<div class="app-shell"><aside class="app-sidebar"></aside><div class="app-main"><header class="app-topbar">نرم‌افزار</header><div class="tabbar"><div class="tabstrip"><div class="tab on">کارتابل تأیید سفارش‌ها</div></div></div><main class="app-content"><div class="tabpane on"><div class="tabpane-body"><div class="sales-approvals">${[0,1,2].map(field).join('')}</div></div></div></main></div><nav class="app-bottom-nav">خانه</nav></div>
</body></html>`;

async function setup(browser, width, height) {
    const page = await browser.newPage({ viewport: { width, height } });
    await page.setContent(markup);
    await page.addStyleTag({ content: read('wwwroot/css/bootstrap.min.css') });
    await page.addStyleTag({ content: read('wwwroot/css/app.css') });
    await page.addStyleTag({ content: approvalCss });
    await page.addStyleTag({ content: `
        @font-face { font-family: Vazirmatn; src: url(data:font/woff2;base64,${b64('fonts/Vazirmatn-Regular.woff2')}); font-weight:400; }
        @font-face { font-family: Vazirmatn; src: url(data:font/woff2;base64,${b64('fonts/Vazirmatn-Bold.woff2')}); font-weight:700; }
        .fixture-card { height: 520px; margin-bottom: 20px; }
        .fixture-card .date-picker { margin-top: 240px; margin-right: auto; width: 360px; max-width: 100%; }
    ` });
    await page.addScriptTag({ content: read('wwwroot/js/ui.js') });
    await page.addScriptTag({ content: script });
    await page.evaluate(popupHtml => {
        if (matchMedia('(max-width:1279.98px)').matches) document.querySelector('.app-shell').classList.add('app-mobile');
        window.openCalendar = button => {
            const date = button.closest('.date-picker');
            let pop = date.querySelector('.dp-popover');
            if (pop) { pop.remove(); return; }
            date.insertAdjacentHTML('beforeend', popupHtml);
            pop = date.querySelector('.dp-popover');
            pop.addEventListener('click', event => {
                const day = event.target.closest('[data-day]'), today = event.target.closest('[data-today]');
                if (day || today) { date.querySelector('input').value = today ? 'امروز' : day.textContent; pop.remove(); }
            });
            window.dpPlace(button.parentElement, pop);
        };
        for (const date of document.querySelectorAll('.date-picker')) {
            const input = date.querySelector('input'), button = date.querySelector('button');
            input.addEventListener('pointerdown', () => { input.pointerFocus = true; });
            input.addEventListener('focus', () => { if (!input.pointerFocus && !date.querySelector('.dp-popover')) window.openCalendar(button); });
            input.addEventListener('click', () => { input.pointerFocus = false; if (!date.querySelector('.dp-popover')) window.openCalendar(button); });
            input.addEventListener('blur', () => { input.pointerFocus = false; });
            button.addEventListener('mousedown', e => e.preventDefault());
            button.addEventListener('click', () => window.openCalendar(button));
        }
        document.addEventListener('dpclose', event => event.target.remove());
    }, popup);
    await page.evaluate(() => document.fonts.ready);
    await page.waitForTimeout(300);
    return page;
}

async function measure(page) {
    return page.evaluate(() => {
        const p = document.querySelector('.dp-popover'), head = p.querySelector('.dp-head'), footer = p.querySelector('.dp-footer');
        const rect = el => { const r = el.getBoundingClientRect(); return [r.top, r.bottom, r.left, r.right]; };
        const hit = (el, selector) => { const r = rect(el); return document.elementFromPoint((r[2] + r[3]) / 2, (r[0] + r[1]) / 2)?.closest(selector) === el; };
        return { page: scrollY, doc: document.documentElement.scrollHeight, outside: document.elementFromPoint(innerWidth - 80, innerHeight / 2)?.outerHTML.slice(0, 120), pop: rect(p), scroll: p.scrollTop, max: p.scrollHeight - p.clientHeight,
            height: p.clientHeight, natural: p.scrollHeight, head: hit(head, '.dp-head'), footer: hit(footer, '.dp-footer'),
            last: rect(p.querySelector('.dp-day:last-child')), footerRect: rect(footer),
            overflow: getComputedStyle(p).overflowY, overscroll: getComputedStyle(p).overscrollBehavior,
            touch: getComputedStyle(p).touchAction, tabindex: p.tabIndex };
    });
}

function safe(m, width, height) {
    assert(m.pop[0] >= 116 && m.pop[1] <= height - (width <= 1279 ? 70 : 8) + 1, JSON.stringify(m));
    assert(m.pop[2] >= 8 && m.pop[3] <= width - 8);
    assert(m.head && m.footer, 'sticky controls stay clickable');
    assert.equal(m.overflow, 'auto');
    assert.equal(m.overscroll, 'contain');
    assert.notEqual(m.touch, 'none');
    assert.equal(m.tabindex, 0);
}

async function openMiddle(page, height) {
    await page.evaluate(height => {
        const input = document.querySelectorAll('.date-picker .input-group')[1];
        const top = input.getBoundingClientRect().top + scrollY;
        scrollTo({ top: Math.max(0, top - height / 2), behavior: 'instant' });
        input.scrollIntoView = () => {};
        window.openCalendar(input.querySelector('button'));
    }, height);
    await page.waitForTimeout(150);
}

test('laptop calendar scrolls by wheel and keyboard without locking the page', { skip, timeout: 60000 }, async t => {
    const browser = await chromium.launch({ executablePath, headless: true, args: ['--no-sandbox', '--disable-setuid-sandbox', '--no-zygote', '--disable-dev-shm-usage'] });
    t.after(() => browser.close());
    for (const [width, height] of [[1279, 720], [1024, 600], [1024, 400]]) {
        const page = await setup(browser, width, height);
        await openMiddle(page, height);
        let m = await measure(page);
        safe(m, width, height);
        if (height >= 600) assert(m.height >= m.natural - 1, 'normal laptop height shows the whole calendar');
        if (height === 400) {
            const initialPage = m.page;
            await page.locator('.dp-popover').focus();
            await page.keyboard.press('PageDown');
            await page.waitForTimeout(250);
            m = await measure(page);
            assert(m.scroll > 0, 'keyboard must scroll the calendar');
            assert.equal(m.page, initialPage);
            await page.locator('.dp-popover').hover();
            await page.mouse.wheel(0, 1000);
            await page.waitForTimeout(250);
            m = await measure(page);
            assert(m.scroll >= m.max - 1, 'wheel must reach the calendar end');
            assert.equal(m.page, initialPage, 'wheel at the calendar end must not scroll the page');
            assert(m.last[1] <= m.footerRect[0] + 1, 'last day is not hidden behind the sticky footer');
            safe(m, width, height);
            const popScroll = m.scroll;
            await page.mouse.move(m.pop[2] > 80 ? 30 : width - 30, height / 2);
            await page.mouse.wheel(0, 120);
            await page.waitForTimeout(500);
            m = await measure(page);
            assert(m.page > initialPage, `wheel outside must still scroll the page: ${initialPage} -> ${m.page}, doc=${m.doc}, target=${m.outside}`);
            assert.equal(m.scroll, popScroll, 'outside scrolling must not reset the calendar');
            safe(m, width, height);
            await page.locator('.dp-day').last().click();
            assert.equal(await page.locator('.dp-popover').count(), 0);
            assert.equal(await page.locator('#date-1').inputValue(), '۳۱');
        }
        await page.close();
    }
    const page = await setup(browser, 1024, 600);
    await page.locator('#date-2').click();
    await page.waitForTimeout(150);
    assert.equal(await page.locator('.dp-popover').count(), 1, 'clicking the field opens without clicking through to a day');
    assert.equal(await page.locator('#date-2').inputValue(), '۱۴۰۵/۰۷/۱۴');
    await page.locator('.date-picker').last().locator('button[title]').click();
    assert.equal(await page.locator('.dp-popover').count(), 0, 'the icon still toggles the open calendar');
    await page.close();
});
