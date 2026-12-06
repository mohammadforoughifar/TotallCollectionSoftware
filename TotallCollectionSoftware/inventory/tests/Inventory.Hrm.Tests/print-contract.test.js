// =========================================================================
//  تست چاپ قرارداد کار (hrm-print.js → hrmPrint.employmentContract / employmentContracts)
//  اجرا:  node print-contract.test.js      (بدون وابستگی؛ خروجی غیرصفر یعنی شکست)
//
//  بررسی می‌کند که چاپ تکی و گروهی قرارداد:
//   - ورودی کاربر را escape می‌کنند (XSS از راه نام شرکت/شخص/شمارهٔ قرارداد ممکن نباشد)
//   - RTL و فارسی و اندازهٔ A4 را رعایت می‌کنند
//   - قواعد شکست صفحه دارند (امضا و جدول وسط صفحه نصف نشوند؛ در چاپ گروهی هر قرارداد از صفحهٔ جدید شروع شود)
//   - مقادیر خالی یا فقط فاصله را چاپ نمی‌کنند و شمارهٔ مواد را درست نگه می‌دارند
// =========================================================================
'use strict';
const fs = require('fs');
const path = require('path');
const vm = require('vm');

const printJs = path.join(__dirname, '..', '..', 'src', 'Inventory.Client', 'wwwroot', 'js', 'hrm-print.js');
if (!fs.existsSync(printJs)) {
    console.error('فایل hrm-print.js پیدا نشد: ' + printJs);
    process.exit(2);
}

// پنجرهٔ ساختگی: HTML رندرشده را می‌گیرد تا بدون مرورگر بررسی شود
let captured = null;
let openCount = 0;
const fakeWin = {
    document: { open() { }, write(h) { captured = h; }, close() { }, title: '' },
    focus() { }, print() { }
};
const sandbox = {
    window: { open: () => { openCount++; return fakeWin; } },
    alert: () => { },
    setTimeout: () => { },
    document: fakeWin.document
};
vm.createContext(sandbox);
vm.runInContext(fs.readFileSync(printJs, 'utf8'), sandbox);

let failures = 0;
function check(name, ok) {
    if (!ok) failures++;
    console.log((ok ? 'PASS  ' : 'FAIL  ') + name);
}

// دادهٔ پایه با ورودی‌های مخرب در نام شرکت/شخص/شمارهٔ قرارداد
function makeData(contract) {
    return {
        company: { name: '<img src=x onerror=alert(1)>', nationalId: '"', address: null },
        person: {
            fullName: '</b><script>alert(2)</script>', fatherName: ' ', nationalId: '001',
            birthCertNo: null, code: 'P1', address: '', mobile: undefined,
            positionTitle: 'x', unitName: 'y'
        },
        contract: Object.assign({
            contractNo: '<svg onload=alert(3)>', contractType: 'رسمی', startDate: '1405/01/01',
            endDate: '', monthlyGross: 12000000, workHoursPerWeek: 44, workLocation: null,
            termsNote: '   ', guaranteeTerms: '   ', occupationalHealthTerms: '<b>طب کار</b>',
            signedByEmployee: false
        }, contract || {})
    };
}

function render(contract) {
    captured = null;
    const ok = sandbox.window.hrmPrint.employmentContract(makeData(contract));
    return { ok, html: captured || '' };
}

function renderMany(list) {
    captured = null;
    const ok = sandbox.window.hrmPrint.employmentContracts(list);
    return { ok, html: captured || '' };
}

function isInert(html) {
    return !/<script/i.test(html)
        && !/<[a-zA-Z][^>]*\son[a-z]+\s*=/i.test(html)   // هیچ event handler داخل تگ واقعی
        && !/<img/i.test(html);
}

// ── ۱. چاپ تکی: XSS و escaping ──────────────────────────────────────────
let r = render();
check('تکی: قالب رندر شد', r.ok === true && r.html.length > 0);
check('تکی: تگ script زنده وجود ندارد', !/<script/i.test(r.html));
check('تکی: هیچ event handler داخل تگ واقعی نیست', !/<[a-zA-Z][^>]*\son[a-z]+\s*=/i.test(r.html));
check('تکی: تگ img زنده وجود ندارد', !/<img/i.test(r.html));
check('تکی: payload فقط به‌صورت متن escape‌شده آمده',
    /&lt;img src=x onerror=alert\(1\)&gt;/.test(r.html) && /&lt;svg onload=alert\(3\)&gt;/.test(r.html));
check('تکی: مقدار null/undefined چاپ نمی‌شود', !/undefined|null/.test(r.html));

// ── ۲. چاپ تکی: RTL، صفحه و شکست صفحه ──────────────────────────────────
check('تکی: جهت راست‌به‌چپ و زبان فارسی', /<html lang="fa" dir="rtl">/.test(r.html));
check('تکی: اندازهٔ A4', /@page\{size:A4/.test(r.html));
check('تکی: قواعد شکست صفحه', /page-break-inside:avoid/.test(r.html));

// ── ۳. چاپ تکی: مقادیر خالی و شمارهٔ مواد ───────────────────────────────
check('تکی: تضمینِ فقط فاصله چاپ نمی‌شود', !/ماده ۶ — تضامین/.test(r.html));
check('تکی: طب کار با شمارهٔ ۶ می‌آید وقتی تضمین خالی است', /ماده ۶ — الزامات بهداشت و طب کار/.test(r.html));
check('تکی: متن طب کار escape شده', /&lt;b&gt;طب کار&lt;\/b&gt;/.test(r.html));
check('تکی: تاریخ پایان خالی ← «نامحدود»', /نامحدود/.test(r.html));

r = render({ guaranteeTerms: 'سفته به مبلغ ۵۰۰ میلیون ریال', occupationalHealthTerms: 'معاینهٔ بدو استخدام' });
check('تکی: هر دو ماده چاپ می‌شوند (۶ و ۷)', /ماده ۶ — تضامین/.test(r.html) && /ماده ۷ — الزامات بهداشت و طب کار/.test(r.html));

r = render({ guaranteeTerms: '', occupationalHealthTerms: null, signedByEmployee: true, signedDate: '1405/02/01' });
check('تکی: بدون تضمین و طب کار هیچ ماده‌ای چاپ نمی‌شود',
    !/ماده ۶ — تضامین/.test(r.html) && !/الزامات بهداشت و طب کار/.test(r.html));
check('تکی: امضای کارمند با تاریخ چاپ می‌شود', /امضاشده در تاریخ 1405\/02\/01|امضاشده در تاریخ ۱۴۰۵\/۰۲\/۰۱/.test(r.html));

r = render({ contractNo: null, monthlyGross: null });
check('تکی: شمارهٔ قرارداد و مبلغ خالی ← خطا نمی‌دهد', r.ok === true && r.html.length > 0);

// ── ۴. چاپ گروهی ────────────────────────────────────────────────────────
const bulk = renderMany([
    makeData({ contractNo: 'CT-1405-001', guaranteeTerms: 'سفته ۵۰۰ میلیون ریالی', occupationalHealthTerms: 'معاینهٔ ادواری' }),
    makeData({ contractNo: 'CT-1405-002', guaranteeTerms: '   ', occupationalHealthTerms: '   ' }),
    null,                                   // ردیف ناقص باید نادیده گرفته شود
    makeData({ contractNo: 'CT-1405-003', guaranteeTerms: null, occupationalHealthTerms: '<b>ارجاع</b>' })
]);
check('گروهی: رندر شد و ورودی ناقص را رد کرد', bulk.ok === true && bulk.html.length > 0);
check('گروهی: هر سه قرارداد معتبر در خروجی هستند',
    (bulk.html.match(/<section class="sheet/g) || []).length === 3
    && /CT-1405-001/.test(bulk.html) && /CT-1405-002/.test(bulk.html) && /CT-1405-003/.test(bulk.html));
check('گروهی: عنوان تعداد قراردادها را نشان می‌دهد', /چاپ گروهی 3 قرارداد کار/.test(bulk.html));
check('گروهی: قرارداد اول بدون شکست و بقیه با شکست صفحهٔ قبل',
    /<section class="sheet">/.test(bulk.html)
    && (bulk.html.match(/<section class="sheet break-before">/g) || []).length === 2
    && /\.sheet\.break-before\{page-break-before:always;break-before:page;\}/.test(bulk.html));
check('گروهی: RTL و A4', /<html lang="fa" dir="rtl">/.test(bulk.html) && /@page\{size:A4/.test(bulk.html));
check('گروهی: قواعد شکست صفحهٔ درونی حفظ شده', /page-break-inside:avoid/.test(bulk.html));
check('گروهی: XSS خنثی است', isInert(bulk.html));
check('گروهی: قرارداد دارای هر دو فیلد، مواد ۶ و ۷ را دارد',
    /ماده ۶ — تضامین و وثایق قراردادی:<\/b> سفته ۵۰۰ میلیون ریالی/.test(bulk.html)
    && /ماده ۷ — الزامات بهداشت و طب کار:<\/b> معاینهٔ ادواری/.test(bulk.html));
check('گروهی: مقادیر فقط فاصله چاپ نمی‌شوند',
    !/ماده ۶ — تضامین و وثایق قراردادی:<\/b>\s*<\/div>/.test(bulk.html));
check('گروهی: متن طب کار escape شده', /&lt;b&gt;ارجاع&lt;\/b&gt;/.test(bulk.html));

const before = openCount;
check('گروهی: ورودی نامعتبر پنجره باز نمی‌کند',
    renderMany(null).ok === false && renderMany([]).ok === false && renderMany('x').ok === false
    && renderMany([null, {}]).ok === false && openCount === before);

console.log(failures === 0 ? '\nهمهٔ بررسی‌ها موفق (ALL OK)' : '\n' + failures + ' بررسی ناموفق');
process.exit(failures === 0 ? 0 : 1);
