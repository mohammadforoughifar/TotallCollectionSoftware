'use strict';

// Real Chromium fixture for the Sales/Visit surfaces. It uses production CSS and
// popup JavaScript; the markup mirrors Razor so it also runs without the API/SDK.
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
const picker = read('Shared/DatePicker.razor');
const pickerJs = picker.match(/private const string DpJs = @"([\s\S]*?)";/)[1];
const styles = page => [...read(`Pages/SalesVisit/${page}.razor`).matchAll(/<style>([\s\S]*?)<\/style>/g)]
    .map(match => match[1].replaceAll('@@', '@')).join('\n');
const catalog = read('Pages/SalesVisit/VisitCatalog.razor');
const reportDateClass = read('Pages/SalesVisit/RequestsReport.razor').match(/<div class="([^"]+)">\s*<label class="form-label">از تاریخ<\/label>/)[1];
const closeButton = catalog.match(/<button[^>]*class="catord-cart-close[^>]*>[^<]*<i[^>]*><\/i><\/button>/)[0]
    .replace(/@onclick="[^"]*"/, 'onclick="closeCart()"');
const fa = n => String(n).replace(/[0-9]/g, d => '۰۱۲۳۴۵۶۷۸۹'[d]);
const days = Array.from({ length: 31 }, (_, i) => `<button type="button" class="dp-day" data-day="${i + 1}">${fa(i + 1)}</button>`).join('');
const popup = `<div class="dp-popover" role="group" aria-label="تقویم شمسی" tabindex="0" style="visibility:hidden;z-index:4600"><div class="dp-head"><button class="btn btn-sm btn-light" type="button">›</button><div class="d-flex gap-1"><select class="form-select form-select-sm"><option>مهر</option></select><select class="form-select form-select-sm"><option>۱۴۰۵</option></select></div><button class="btn btn-sm btn-light" type="button">‹</button></div><div class="dp-grid">${['ش','ی','د','س','چ','پ','ج'].map(d => `<div class="dp-weekday">${d}</div>`).join('')}${'<div></div>'.repeat(4)}${days}</div><div class="dp-footer d-flex justify-content-between align-items-center mt-3"><button class="btn btn-sm btn-outline-primary" type="button" data-today>امروز</button><span>مهر ۱۴۰۵</span></div></div>`;
const date = (id, clear = false) => `<div class="date-picker" id="${id}"><div class="input-group input-group-sm"><input class="form-control" value="۱۴۰۵/۰۷/۱۴">${clear ? '<button type="button" class="btn btn-outline-secondary" title="پاک کردن"><i class="bi bi-x-lg"></i></button>' : ''}<button type="button" class="btn btn-outline-secondary" title="انتخاب از تقویم" onclick="openCalendar(this)"><i class="bi bi-calendar3"></i></button></div></div>`;
const select = (id, cls = 'form-select form-select-sm') => `<select id="${id}" class="${cls}"><option value="0">— انتخاب —</option><option value="1">گزینهٔ اول</option><option value="2">گزینهٔ دوم</option></select>`;
const combo = id => `<div class="ss" id="${id}"><input class="form-control" value="" placeholder="جستجو"></div>`;
const installment = (prefix, responsive = false) => `<div class="${responsive ? 'table-responsive' : 'vis-inst-table'} vis-installments"><table class="table table-sm align-middle mb-1" role="table"><thead><tr><th>قسط</th><th>سررسید</th><th>مبلغ (ریال)</th><th>باقی‌مانده پس از این قسط</th><th></th></tr></thead><tbody><tr data-${prefix}-inst-row="0" role="row"><td class="num" role="cell">قسط ۱</td><td class="vis-inst-date" data-label="سررسید" role="cell">${date(`${prefix}-inst`)}</td><td class="vis-inst-amount" data-label="مبلغ (ریال)" role="cell"><input class="form-control form-control-sm num" value="۱۰٬۰۰۰"></td><td class="vis-inst-remaining" data-label="باقی‌مانده" role="cell"><b class="num">۲۰٬۰۰۰</b></td><td class="vis-inst-actions" role="cell"><button class="btn btn-sm btn-light" title="حذف قسط">×</button></td></tr></tbody></table></div>`;
const catalogMarkup = `<div class="catord"><div class="catord-layout"><section class="catord-main"><div class="catord-toolbar"><div class="catord-search"><input placeholder="جستجو"></div><div class="catord-warehouse-field"><label class="catord-mini-label">انبار</label>${select('warehouse')}</div><div class="catord-toolbar-side">${select('sort', 'form-select form-select-sm catord-sort')}</div></div></section><aside class="catord-cart is-open"><div class="catord-cart-head"><div><b>سبد سفارش</b></div>${closeButton}</div><div class="catord-cart-meta"><div class="catord-field"><label class="catord-mini-label">مشتری</label>${select('customer')}</div><div class="catord-field"><label class="catord-mini-label">تاریخ دریافت محصول</label>${date('delivery')}</div></div><div class="catord-cart-body"><div class="catord-pay"><div class="catord-pay-acct">${select('account')}</div><div class="catord-chq-grid"><input class="form-control form-control-sm" placeholder="بانک">${date('cheque')}</div><div class="catord-chq-grid"><input class="form-control form-control-sm" placeholder="مبلغ">${date('installment')}</div><div class="catord-pay-row">${date('credit')}</div></div></div><div class="catord-cart-foot"><button class="btn btn-primary catord-submit">ثبت سفارش</button></div></aside></div><button class="catord-mobilebar is-on" onclick="openCart()">سبد سفارش</button></div>`;
const modal = content => `<div class="modal fade show d-block"><div class="modal-dialog modal-dialog-centered modal-xl"><div class="modal-content"><div class="modal-header"><h5>تأیید مالی</h5></div><div class="modal-body">${content}</div><div class="modal-footer"><button class="btn btn-primary">تأیید</button></div></div></div></div>`;
const myVisits = `<div class="vmo fade-in"><div class="vmo-toolbar"><div class="vmo-pills"><button type="button" class="vmo-pill">همه</button><button type="button" class="vmo-pill">تأییدشده</button></div>${select('my-status', 'form-select form-select-sm vmo-status-native d-md-none')}<div class="vmo-tool-side"><div class="vmo-search"><input placeholder="شماره سفارش، نام یا تلفن مشتری…"></div>${select('my-sort', 'form-select form-select-sm vmo-sort')}<span class="vmo-count">۲ سفارش</span></div></div></div>`;
const filler = '<div style="height:700px" aria-hidden="true"></div>';
const shell = content => `<!doctype html><html lang="fa" dir="rtl"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1"></head><body><div class="app-shell"><aside class="app-sidebar"></aside><div class="app-main"><header class="app-topbar">نرم‌افزار</header><div class="tabbar"><div class="tabstrip"><div class="tab on">فروش و ویزیتوری</div></div></div><main class="app-content"><div class="tabpane on"><div class="tabpane-body">${content}</div></div></main></div><nav class="app-bottom-nav"><span>خانه</span></nav></div></body></html>`;

async function setup(browser, width, height, content, pageStyles = []) {
    const page = await browser.newPage({ viewport: { width, height } });
    await page.setContent(shell(content));
    await page.addStyleTag({ content: read('wwwroot/css/bootstrap.min.css') });
    await page.addStyleTag({ content: read('wwwroot/icons/bootstrap-icons.css').replace('./fonts/bootstrap-icons.woff2?dd67030699838ea613ee6dbda90effa6', `data:font/woff2;base64,${fs.readFileSync(path.join(client, 'wwwroot/icons/fonts/bootstrap-icons.woff2')).toString('base64')}`) });
    await page.addStyleTag({ content: read('wwwroot/css/app.css') });
    for (const name of pageStyles) { const css = styles(name); if (css) await page.addStyleTag({ content: css }); }
    await page.addStyleTag({ content: `@font-face { font-family: Vazirmatn; src: url(data:font/woff2;base64,${fs.readFileSync(path.join(client, 'wwwroot/fonts/Vazirmatn-Regular.woff2')).toString('base64')}); font-weight:400; }` });
    await page.addScriptTag({ content: read('wwwroot/js/ui.js') });
    await page.addScriptTag({ content: read('wwwroot/js/order-entry.js') });
    await page.addScriptTag({ content: pickerJs });
    await page.evaluate(popupHtml => {
        if (matchMedia('(max-width:1279.98px)').matches) document.querySelector('.app-shell').classList.add('app-mobile');
        window.openCart = () => document.querySelector('.catord-cart').classList.add('is-open');
        window.closeCart = () => document.querySelector('.catord-cart').classList.remove('is-open');
        window.openCalendar = button => {
            const root = button.closest('.date-picker');
            let p = root.querySelector('.dp-popover');
            if (p) { p.remove(); return; }
            root.insertAdjacentHTML('beforeend', popupHtml);
            p = root.querySelector('.dp-popover');
            p.addEventListener('click', event => {
                const day = event.target.closest('[data-day]'), today = event.target.closest('[data-today]');
                if (day || today) { root.querySelector('input').value = today ? 'امروز' : day.textContent; p.remove(); }
            });
            window.dpPlace(button.parentElement, p);
        };
        document.addEventListener('dpclose', event => event.target.remove());
        window.openCombo = (id, top, count = 8) => {
            const el = document.querySelector(`#${id} input`), ss = el.parentElement;
            el.style.position = 'fixed'; el.style.top = `${top}px`; el.style.right = '24px'; el.style.width = '230px';
            const menu = document.createElement('div'); menu.className = 'ss-menu'; menu.dataset.orderConstrained = 'true';
            menu.innerHTML = Array.from({ length: count }, (_, i) => `<div class="ss-item" data-option="${i}">گزینهٔ ${i + 1}</div>`).join('');
            ss.append(menu); window.appMenu.place(el, menu); return menu;
        };
    }, popup);
    await page.evaluate(() => document.fonts.ready);
    await page.waitForTimeout(320);
    return page;
}

const box = locator => locator.evaluate(el => {
    const r = el.getBoundingClientRect(); return { top: r.top, bottom: r.bottom, left: r.left, right: r.right, width: r.width, height: r.height };
});
const hit = (locator, selector) => locator.evaluate((el, selector) => {
    const r = el.getBoundingClientRect(); return document.elementFromPoint((r.left + r.right) / 2, (r.top + r.bottom) / 2)?.closest(selector) === el;
}, selector);
const dateTextFits = locator => locator.locator('input').evaluate(el => {
    const css = getComputedStyle(el), canvas = document.createElement('canvas'), context = canvas.getContext('2d');
    context.font = css.font;
    const available = el.clientWidth - parseFloat(css.paddingLeft) - parseFloat(css.paddingRight);
    return { available, text: context.measureText(el.value).width };
});
async function launch() { return chromium.launch({ executablePath, args: ['--no-sandbox', '--disable-dev-shm-usage'] }); }

for (const [width, height] of [[768, 600], [991, 700], [992, 600], [1024, 600], [1199, 700], [1200, 700], [1366, 768], [390, 640]]) {
    test(`catalog drawer and native combos at ${width}×${height}`, { skip }, async () => {
        const browser = await launch();
        try {
            const page = await setup(browser, width, height, catalogMarkup);
            const close = page.locator('.catord-cart-close');
            const bar = page.locator('.catord-mobilebar');
            if (width < 1200) {
                assert(await close.isVisible(), 'a drawer must have a close button at every drawer breakpoint');
                assert(!(await bar.isVisible()), 'opening the drawer should hide the bottom opener');
                await close.click();
                assert(await bar.isVisible());
                await bar.click();
                assert(await close.isVisible());
            } else {
                assert(!(await close.isVisible()));
                assert(!(await bar.isVisible()));
            }
            for (const id of ['warehouse', 'sort', 'customer', 'account']) {
                const field = page.locator(`#${id}`);
                assert(await field.isVisible(), id);
                const rect = await box(field);
                assert(rect.left >= 0 && rect.right <= width, id + ': ' + JSON.stringify(rect));
                await field.selectOption('1');
                assert.equal(await field.inputValue(), '1');
            }
            const input = page.locator('#delivery button');
            await input.click();
            const pop = page.locator('#delivery .dp-popover');
            assert(await pop.isVisible());
            const rect = await box(pop);
            assert(rect.left >= 8 && rect.right <= width - 8 && rect.top >= 8 && rect.bottom <= height - 8, JSON.stringify(rect));
            assert(await hit(pop.locator('.dp-head'), '.dp-head'));
            assert(await hit(pop.locator('.dp-footer'), '.dp-footer'));
        } finally { await browser.close(); }
    });
}

for (const [width, height] of [[768, 600], [1024, 600], [1279, 720], [390, 640], [320, 400]]) {
    test(`searchable menus clear sticky tab and bottom bars at ${width}×${height}`, { skip }, async () => {
        const browser = await launch();
        try {
            const page = await setup(browser, width, height, `<div class="vis-form">${combo('bottom')}${combo('top')}</div>`, ['VisitForm']);
            for (const [id, top] of [['bottom', height - 122], ['top', 126]]) {
                const result = await page.evaluate(({ id, top }) => {
                    const menu = window.openCombo(id, top);
                    const rect = el => { const r = el.getBoundingClientRect(); return { top: r.top, bottom: r.bottom, left: r.left, right: r.right }; };
                    return { menu: rect(menu), tab: rect(document.querySelector('.tabbar')), nav: rect(document.querySelector('.app-bottom-nav')), visible: menu.style.visibility };
                }, { id, top });
                assert.equal(result.visible, 'visible');
                assert(result.menu.top >= result.tab.bottom + 7, id + ': ' + JSON.stringify(result));
                assert(result.menu.bottom <= result.nav.top - 7, id + ': ' + JSON.stringify(result));
            }
        } finally { await browser.close(); }
    });
}

for (const [width, height] of [[320, 400], [390, 640], [768, 600], [800, 600], [991, 700], [1024, 600], [1366, 768]]) {
    test(`installments and finance date controls fit at ${width}×${height}`, { skip }, async () => {
        const browser = await launch();
        try {
            const page = await setup(browser, width, height, `<div class="vis-form"><div class="card"><div class="card-body">${installment('vis')}</div></div></div>`, ['VisitForm']);
            const row = page.locator('[data-vis-inst-row]');
            const parent = await box(page.locator('.vis-form .card-body'));
            for (const field of ['#vis-inst', '[data-vis-inst-row] input.num', '[data-vis-inst-row] button[title="حذف قسط"]']) {
                const rect = await box(page.locator(field));
                assert(rect.left >= parent.left - 1 && rect.right <= parent.right + 1, field + ': ' + JSON.stringify({ rect, parent }));
            }
            await page.locator('#vis-inst button').click();
            assert(await page.locator('#vis-inst .dp-popover').isVisible());
            assert(await hit(page.locator('#vis-inst .dp-head'), '.dp-head'));
            assert(await hit(page.locator('#vis-inst .dp-footer'), '.dp-footer'));
            assert(await row.isVisible());
            await page.close();

            const finance = await setup(browser, width, height, modal(`<div class="row g-2"><div class="col-6 col-md-3">${select('cash-type')}</div><div class="col-6 col-md-4">${select('cash-account')}</div></div>${installment('fin', true)}`), ['VisFinanceModal']);
            const body = await box(finance.locator('.modal-body'));
            for (const field of ['#cash-type', '#cash-account', '#fin-inst', '[data-fin-inst-row] button[title="حذف قسط"]']) {
                const rect = await box(finance.locator(field));
                assert(rect.left >= body.left - 1 && rect.right <= body.right + 1, field + ': ' + JSON.stringify({ rect, body }));
            }
            await finance.locator('#fin-inst button').click();
            const pop = finance.locator('#fin-inst .dp-popover');
            assert(await pop.isVisible());
            assert(await hit(pop.locator('.dp-head'), '.dp-head'));
            assert(await hit(pop.locator('.dp-footer'), '.dp-footer'));
            await finance.close();
        } finally { await browser.close(); }
    });
}

for (const [width, height] of [[320, 400], [390, 640], [768, 600], [1024, 600], [1366, 768]]) {
    test(`nested cart and finance calendars stay clickable while their bodies scroll at ${width}×${height}`, { skip }, async () => {
        const browser = await launch();
        try {
            const cart = await setup(browser, width, height, catalogMarkup);
            await cart.locator('.catord-cart-body').evaluate((el, filler) => { el.insertAdjacentHTML('afterbegin', filler); el.insertAdjacentHTML('beforeend', filler); }, filler);
            for (const id of ['cheque', 'installment', 'credit']) {
                const field = cart.locator(`#${id}`);
                await field.locator('button').click();
                const pop = field.locator('.dp-popover');
                assert(await pop.isVisible());
                assert(await hit(pop.locator('.dp-head'), '.dp-head'), id);
                assert(await hit(pop.locator('.dp-footer'), '.dp-footer'), id);
                const rect = await box(pop);
                assert(rect.left >= 8 && rect.right <= width - 8 && rect.top >= 8 && rect.bottom <= height - 8, id + ': ' + JSON.stringify(rect));
                await pop.locator('[data-today]').click();
            }
            await cart.close();

            const finance = await setup(browser, width, height, modal(`${filler}${installment('fin', true)}${filler}`), ['VisFinanceModal']);
            const field = finance.locator('#fin-inst');
            await field.locator('button').click();
            const pop = field.locator('.dp-popover');
            assert(await pop.isVisible());
            assert(await hit(pop.locator('.dp-head'), '.dp-head'));
            assert(await hit(pop.locator('.dp-footer'), '.dp-footer'));
            const rect = await box(pop);
            assert(rect.left >= 8 && rect.right <= width - 8 && rect.top >= 8 && rect.bottom <= height - 8, JSON.stringify(rect));
            const header = await box(finance.locator('.modal-header'));
            const footer = await box(finance.locator('.modal-footer'));
            assert(header.top >= 0 && footer.bottom <= height + 1, JSON.stringify({ header, footer }));
            await pop.locator('[data-today]').click();
            await finance.close();
        } finally { await browser.close(); }
    });
}

for (const [width, height] of [[320, 400], [390, 640], [768, 600], [1024, 600], [1366, 768]]) {
    test(`my visits native filters stay inside the toolbar at ${width}×${height}`, { skip }, async () => {
        const browser = await launch();
        try {
            const page = await setup(browser, width, height, myVisits, ['MyVisits']);
            const status = page.locator('#my-status'), pills = page.locator('.vmo-pills'), sort = page.locator('#my-sort');
            assert.equal(await status.isVisible(), width < 768);
            assert.equal(await pills.isVisible(), width >= 768);
            const toolbar = await box(page.locator('.vmo-toolbar'));
            for (const field of [sort, ...(width < 768 ? [status] : [])]) {
                const rect = await box(field);
                assert(rect.left >= toolbar.left && rect.right <= toolbar.right, JSON.stringify({ rect, toolbar }));
                await field.selectOption('1');
                assert.equal(await field.inputValue(), '1');
            }
        } finally { await browser.close(); }
    });
}

test('sales page entry animations do not make fixed popups relative to a moving ancestor', { skip }, async () => {
    const browser = await launch();
    try {
        const page = await setup(browser, 1024, 600, '<div class="fin-page-container fade-in vis-form"></div><div class="stripe-dashboard fade-in"></div><div class="vmo fade-in"></div><div class="fin-page-container fade-in sales-finance-queue"></div>', ['VisitForm', 'FinanceQueue', 'AllRequests', 'MyVisits']);
        const results = await page.evaluate(() => [...document.querySelectorAll('.fade-in')].map(el => {
            el.getAnimations().forEach(animation => { animation.pause(); animation.currentTime = 80; });
            const css = getComputedStyle(el);
            return { name: css.animationName, transform: css.transform };
        }));
        assert.equal(results.length, 4);
        for (const result of results) {
            assert.equal(result.name, 'salesVisitFadeIn');
            assert.equal(result.transform, 'none');
        }
    } finally { await browser.close(); }
});

for (const [width, height] of [[320, 400], [390, 640], [768, 600], [800, 600], [991, 700], [1024, 600], [1366, 768]]) {
    test(`request/report date filters are visible and clickable at ${width}×${height}`, { skip }, async () => {
        const browser = await launch();
        try {
            const filters = `<section class="stripe-filter-bar"><div class="stripe-search-wrap"><input class="stripe-search-input" placeholder="جستجو"></div><div class="stripe-filter-controls"><div class="stripe-control-group"><span class="stripe-control-label">از تاریخ:</span>${date('from', true)}</div><div class="stripe-control-group"><span class="stripe-control-label">تا تاریخ:</span>${date('to', true)}</div></div></section>`;
            const requests = await setup(browser, width, height, `<div class="stripe-dashboard">${filters}</div>`, ['AllRequests']);
            for (const id of ['from', 'to']) {
                const field = requests.locator(`#${id}`);
                const rect = await box(field);
                assert(rect.left >= 8 && rect.right <= width - 8, id + ': ' + JSON.stringify(rect));
                const text = await dateTextFits(field);
                assert(text.available >= text.text - 1, id + ': ' + JSON.stringify(text));
                await field.locator('button[title="انتخاب از تقویم"]').click();
                const pop = field.locator('.dp-popover');
                assert(await pop.isVisible());
                assert(await hit(pop.locator('.dp-head'), '.dp-head'));
                await pop.locator('[data-today]').click();
            }
            await requests.close();
            const report = await setup(browser, width, height, `<div class="vis-rep"><div class="card"><div class="card-body"><div class="row g-2 align-items-end"><div class="${reportDateClass}"><label>از تاریخ</label>${date('report-from', true)}</div><div class="${reportDateClass}"><label>تا تاریخ</label>${date('report-to', true)}</div></div></div></div></div>`, ['RequestsReport']);
            for (const id of ['report-from', 'report-to']) {
                const field = report.locator(`#${id}`);
                const text = await dateTextFits(field);
                assert(text.available >= text.text - 1, id + ': ' + JSON.stringify(text));
                await field.locator('button[title="انتخاب از تقویم"]').click();
                const pop = field.locator('.dp-popover');
                assert(await pop.isVisible());
                assert(await hit(pop.locator('.dp-head'), '.dp-head'));
                await pop.locator('[data-today]').click();
            }
            await report.close();
        } finally { await browser.close(); }
    });
}
