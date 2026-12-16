'use strict';
/* رابط کاربری ماژول ضایعات فروشگاه — تمام عملیات از طریق REST API به موتور دامنه اعمال می شود. */
(() => {
const $ = s => document.querySelector(s);
const $$ = s => [...document.querySelectorAll(s)];
const esc = x => String(x ?? '').replace(/[&<>"']/g, c => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[c]));
const num = n => new Intl.NumberFormat('fa-IR', { maximumFractionDigits: 2 }).format(Number(n) || 0);
const money = n => `${num(n)} <span class="unit muted">تومان</span>`;
const today = () => new Date().toISOString().slice(0, 10);
const dateFa = d => { try { return new Intl.DateTimeFormat('fa-IR-u-ca-persian', { year: 'numeric', month: '2-digit', day: '2-digit', timeZone: 'UTC' }).format(new Date(`${d}T12:00:00Z`)); } catch { return d; } };
const methodName = m => ({ FIFO: 'FIFO (اولین وارده)', LIFO: 'LIFO (آخرین وارده)', AVERAGE: 'میانگین موزون' })[m] || m;
const systemName = s => s === 'PERIODIC' ? 'ادواری' : 'دائمی';
const product = id => S.products.find(p => p.id === String(id));
const productName = id => product(id)?.name || '—';
const unitOf = id => product(id)?.unit || '';
const whName = id => S.warehouses.find(w => w.id === String(id))?.name || '—';
const shopStock = (wh, pid) => S.stock.find(x => x.warehouseId === String(wh) && x.productId === String(pid))?.shopQty || 0;
const docById = id => S.docs.find(d => d.id === Number(id));
const retById = id => S.returns.find(r => r.id === Number(id));

let S = null;
let tab = 'documents';
let filters = { from: '', to: '', warehouseId: '', productId: '', reason: '', group: 'product' };
let search = '';
let editor = null;
let quoteTimer = null;
let toastTimer = null;
let lastQuote = null;
let lastPrintHtml = '';

/* -------------------------------------------------- ارتباط با سرور */
const qs = f => new URLSearchParams(Object.entries(f).filter(([, v]) => v !== '' && v != null)).toString();
async function api(path, method = 'GET', body) {
  const res = await fetch(path, {
    method,
    headers: body !== undefined ? { 'Content-Type': 'application/json' } : {},
    body: body !== undefined ? JSON.stringify(body) : undefined,
  });
  let data;
  try { data = await res.json(); } catch { throw new Error('پاسخ سرور قابل خواندن نیست.'); }
  if (!res.ok) throw new Error(data?.error?.message || 'خطا در اجرای عملیات.');
  return data;
}
function apply(data) { S = data; render(); }
async function load() {
  try { apply(await api('/api/state?' + qs(filters))); }
  catch (e) { toast(e.message, true); }
}
async function act(fn, message) {
  try {
    const res = await fn();
    if (res && res.state) apply(res.state); else await load();
    if (message) toast(message);
    return res;
  } catch (e) { toast(e.message, true); return null; }
}
function toast(text, error = false) {
  const el = $('#toast');
  el.textContent = text; el.className = 'toast' + (error ? ' error' : ''); el.hidden = false;
  clearTimeout(toastTimer); toastTimer = setTimeout(() => { el.hidden = true; }, 4000);
}
function popup(html, small = false) {
  $('#modal').hidden = false;
  $('#modal').innerHTML = `<div class="modal ${small ? 'small-modal' : ''}" role="dialog" aria-modal="true">${html}</div>`;
}
function close() { $('#modal').hidden = true; $('#modal').innerHTML = ''; }
function options(items, selected, placeholder = '') {
  return (placeholder ? `<option value="">${esc(placeholder)}</option>` : '') +
    items.map(x => `<option value="${esc(x.id)}" ${String(x.id) === String(selected) ? 'selected' : ''}>${esc(x.name)}</option>`).join('');
}
const badge = s => `<span class="badge ${esc(s.kind)}">${esc(s.label)}</span>`;
const docno = n => `<span class="docno">${esc(n)}</span>`;

/* -------------------------------------------------- اجزای مشترک صفحه */
function globalTotals() {
  return {
    grossQty: S.summary.grossQty, grossValue: S.summary.grossValue,
    returnedQty: S.summary.returnedQty, returnedValue: S.summary.returnedValue,
    netQty: round(S.summary.grossQty - S.summary.returnedQty),
    netValue: round(S.summary.grossValue - S.summary.returnedValue),
  };
}
function renderSummary() {
  const t = globalTotals();
  const cards = [
    ['▤', 'purple', 'کل اسناد ضایعات', `${num(S.summary.docs)} <span>سند</span>`, `${num(S.summary.drafts)} پیش نویس · ${num(S.summary.confirmed)} تأییدشده`],
    ['◈', 'blue', 'مقدار خالص ضایعات', `${num(t.netQty)} <span>عدد</span>`, `ناخالص ${num(t.grossQty)} − برگشت ${num(t.returnedQty)}`],
    ['◷', 'orange', 'ارزش خالص ضایعات', `${num(t.netValue)} <span>تومان</span>`, `ناخالص ${num(t.grossValue)} − برگشت ${num(t.returnedValue)}`],
    ['✓', 'green', 'گردش کاردکس نمونه', `${num(S.movements.length)} <span>ردیف</span>`, `گردش‌های تأییدشده و برگشتی`],
  ];
  $('#summary').innerHTML = cards.map(([icon, color, label, value, sub]) =>
    `<div class="metric"><div class="metric-icon ${color}">${icon}</div><div><small>${label}</small><strong>${value}</strong><small style="margin-top:5px">${sub}</small></div></div>`).join('');
  $('#settingsChip').textContent = `روش عمومی فروشگاه: ${methodName(S.settings.costingMethod)}`;
}
function renderScenario() {
  const t = globalTotals();
  const unit = t.grossQty ? Math.round(t.grossValue / t.grossQty) : 100000;
  $('#scenario').innerHTML = `
    <div><strong>سناریوی مثال شما</strong>
      <div class="scenario-flow">
        <span class="step">۴ عدد × ${num(unit)} = ${num(4 * unit)} تومان</span><span class="arrow">←</span>
        <span class="step">برگشت ۱ عدد = ${num(unit)} تومان</span><span class="arrow">←</span>
        <span class="result">خالص ۳ عدد = ${num(3 * unit)} تومان</span>
      </div>
      <p>«اجرای مثال» دقیقاً همان سند، گردش کاردکس و برگشت را بازسازی می کند. «حالت تمیز» فقط لایه های خرید را نگه می دارد تا خودتان گام به گام پیش نویس ← تأیید ← برگشت را انجام دهید.</p>
    </div>
    <div class="scenario-actions">
      <button class="button small primary" data-act="demo-example">▶ اجرای مثال</button>
      <button class="button small" data-act="demo-clean">حالت تمیز</button>
    </div>
    <div class="scenario-live">
      <span>نتیجهٔ فعلی سیستم:</span>
      <span>ناخالص <b>${num(t.grossQty)} عدد / ${num(t.grossValue)}</b></span>
      <span>− برگشت <b>${num(t.returnedQty)} عدد / ${num(t.returnedValue)}</b></span>
      <span>= خالص <b class="accent">${num(t.netQty)} عدد / ${num(t.netValue)} تومان</b></span>
    </div>`;
}
function render() {
  if (!S) return;
  renderSummary(); renderScenario();
  $$('.tab').forEach(b => b.classList.toggle('active', b.dataset.tab === tab));
  $('#documentsNav').classList.toggle('selected', tab !== 'report');
  $('#reportNav').classList.toggle('selected', tab === 'report');
  if (tab === 'report') {
    $('#reportsMenu').hidden = false;
    $('#reportsToggle').setAttribute('aria-expanded', 'true');
  }
  ({ documents: renderDocs, returns: renderReturns, report: renderReport })[tab]();
}

/* -------------------------------------------------- ۱) اسناد ضایعات */
function renderDocs() {
  const list = S.docs.filter(d =>
    [d.number, whName(d.warehouseId), d.description, ...d.lines.map(l => productName(l.productId))].join(' ').toLowerCase().includes(search.toLowerCase()));
  $('#mainContent').innerHTML = `<div class="panel-content">
    <div class="panel-heading">
      <div><h2>فهرست اسناد ضایعات</h2><p>پیش نویس بی اثر است؛ تأیید سند گردش تعدادی و ریالی کالا را ثبت می کند.</p></div>
      <div class="tools"><input class="search" id="docSearch" placeholder="⌕  جست وجوی شماره سند، کالا یا انبار" value="${esc(search)}"></div>
    </div>
    <div class="table-wrap"><table><thead><tr>
      <th>شماره سند</th><th>تاریخ</th><th>انبار</th><th>اقلام</th><th>مقدار</th><th>بها / مبلغ</th><th>وضعیت</th><th>عملیات</th>
    </tr></thead><tbody>${list.map(d => `<tr>
      <td>${docno(d.number)}</td><td>${dateFa(d.date)}</td><td>${esc(whName(d.warehouseId))}</td>
      <td>${esc(d.lines.map(l => productName(l.productId)).join('، '))}</td>
      <td>${num(d.totalQty)} <span class="muted">${esc(unitOf(d.lines[0]?.productId))}</span></td>
      <td>${d.status === 'draft' ? '<span class="muted">پس از تأیید</span>' : money(d.totalAmount)}</td>
      <td>${badge(d.statusInfo)}</td>
      <td><div class="actions">
        <button class="button small" data-act="view-doc" data-id="${d.id}">مشاهده</button>
        ${d.status === 'draft'
          ? `<button class="button small primary" data-act="confirm-view" data-id="${d.id}">تأیید سند</button>
             <button class="icon-button" title="ویرایش پیش نویس" data-act="edit-doc" data-id="${d.id}">✎</button>
             <button class="icon-button" title="حذف پیش نویس" data-act="delete-doc" data-id="${d.id}">×</button>`
          : `<button class="button small" data-act="open-return" data-id="${d.id}" ${d.returnedQty >= d.totalQty ? 'disabled' : ''}>↩ برگشت</button>`}
        <button class="icon-button" title="چاپ سند" data-act="print-doc" data-id="${d.id}">⎙</button>
        <button class="icon-button" title="دریافت نسخه چاپی" data-act="download-doc" data-id="${d.id}">⤓</button>
      </div></td></tr>`).join('') || '<tr><td class="empty" colspan="8">سندی یافت نشد.</td></tr>'}</tbody></table></div>
    <div class="table-foot"><span>نمایش ${num(list.length)} سند از ${num(S.docs.length)}</span></div>
  </div>`;
  const box = $('#docSearch');
  box.addEventListener('input', e => {
    search = e.target.value;
    const pos = e.target.selectionStart;
    renderDocs(); const next = $('#docSearch'); next.focus(); next.setSelectionRange(pos, pos);
  });
}

/* -------------------------------------------------- ۲) برگشت ها */
function renderReturns() {
  $('#mainContent').innerHTML = `<div class="panel-content">
    <div class="panel-heading"><div><h2>اسناد برگشت از ضایعات</h2><p>هر برگشت سندی مستقل است؛ سند اصلی تغییر نمی کند و گردش برگشت با بهای تاریخی همان سند ثبت می شود.</p></div>
      <div class="tools"><span class="info-flag">◈ ${num(S.returns.length)} سند برگشت · ${num(S.summary.returnedValue)} تومان معکوس شده</span></div></div>
    <div class="table-wrap"><table><thead><tr>
      <th>شماره برگشت</th><th>تاریخ</th><th>سند اصلی</th><th>کالا / مقدار</th><th>بهای واحد تاریخی</th><th>ارزش برگشت</th><th>علت برگشت</th><th>عملیات</th>
    </tr></thead><tbody>${S.returns.map(r => `<tr>
      <td>${docno(r.number)}</td><td>${dateFa(r.date)}</td><td>${docno(r.docNumber)}</td>
      <td>${r.lines.map(l => `${esc(productName(l.productId))}: ${num(l.quantity)} ${esc(unitOf(l.productId))}`).join('، ')}</td>
      <td>${r.lines.map(l => money(l.unitCost)).join('، ')}</td><td><strong>${money(r.totalAmount)}</strong></td>
      <td>${esc(r.reason)}</td>
      <td><div class="actions"><button class="button small" data-act="view-return" data-id="${r.id}">مشاهده</button><button class="icon-button" title="چاپ" data-act="print-return" data-id="${r.id}">⎙</button><button class="icon-button" title="دریافت نسخه چاپی" data-act="download-return" data-id="${r.id}">⤓</button></div></td>
    </tr>`).join('') || '<tr><td class="empty" colspan="8">هنوز برگشتی ثبت نشده است. از تب «اسناد ضایعات» روی دکمهٔ برگشت کلیک کنید.</td></tr>'}</tbody></table></div>
    <div class="notice">ⓘ سقف مجموع برگشت ها برای هر ردیف، مقدار همان ردیف در سند اصلی است و توسط سرور کنترل می شود.</div>
  </div>`;
}

/* -------------------------------------------------- ۳) گزارش خالص */
function renderReport() {
  const r = S.report, t = r.totals;
  $('#mainContent').innerHTML = `<div class="panel-content">
    <div class="panel-heading">
      <div><h2>گزارش خالص ضایعات</h2><p>اسناد تأییدشده منهای برگشت ها، بر اساس بهای تاریخی ثبت شده در زمان تأیید</p></div>
      <div class="tools"><button class="button small" data-act="print-report">⎙ چاپ گزارش</button><button class="button small" data-act="download-report">⤓ نسخهٔ چاپی HTML</button></div>
    </div>
    <div class="report-filter-card"><div class="report-card-head"><div><strong>فیلتر گزارش</strong><small>بازه و گروه‌بندی گزارش را انتخاب کنید</small></div><span class="report-tag">گزارش ضایعات</span></div><div class="filters">
      <div><label>گروه بندی</label><select data-filter="group">${options([
        { id: 'product', name: 'کالا' }, { id: 'reason', name: 'علت' }, { id: 'warehouse', name: 'انبار' },
        { id: 'document', name: 'سند' }, { id: 'month', name: 'ماه' }], filters.group)}</select></div>
      <div><label>انبار</label><select data-filter="warehouseId">${options(S.warehouses, filters.warehouseId, 'همه انبارها')}</select></div>
      <div><label>کالا</label><select data-filter="productId">${options(S.products.map(p => ({ id: p.id, name: p.name })), filters.productId, 'همه کالاها')}</select></div>
      <div><label>علت</label><select data-filter="reason">${options(S.reasons.map(x => ({ id: x, name: x })), filters.reason, 'همه علت ها')}</select></div>
      <div><label>از تاریخ</label><input type="date" data-filter="from" value="${esc(filters.from)}"></div>
      <div><label>تا تاریخ</label><input type="date" data-filter="to" value="${esc(filters.to)}"></div>
    </div></div>
    <div class="totals-grid">
      <div><small>ناخالص ضایعات</small><strong>${num(t.grossValue)} <span class="muted" style="font-size:10px">تومان</span></strong><div class="line">${num(t.grossQty)} عدد · ${num(t.rows)} ردیف</div></div>
      <div><small>برگشت از ضایعات</small><strong>${num(t.returnedValue)} <span class="muted" style="font-size:10px">تومان</span></strong><div class="line">${num(t.returnedQty)} عدد · ${num(S.returns.length)} سند برگشت</div></div>
      <div class="net"><small>خالص ضایعات</small><strong>${num(t.netValue)} <span class="muted" style="font-size:10px">تومان</span></strong><div class="line">${num(t.netQty)} عدد · بهای قطعی قابل گزارش</div></div>
    </div>
    <div class="report-table-card"><div class="report-card-head"><div><strong>خلاصه بر اساس ${esc(r.groupLabel)}</strong><small>فقط اسناد تأییدشده</small></div><span class="report-tag">${num(r.groups.length)} گروه</span></div>
    <div class="table-wrap"><table><thead><tr>
      <th>${esc(r.groupLabel)}</th><th>مقدار ضایعات</th><th>ارزش ناخالص</th><th>مقدار برگشتی</th><th>ارزش برگشتی</th><th>مقدار خالص</th><th>ارزش خالص</th>
    </tr></thead><tbody>${r.groups.map(g => `<tr>
      <td><strong>${esc(g.name)}</strong></td><td>${num(g.grossQty)}</td><td>${money(g.grossValue)}</td>
      <td>${num(g.returnedQty)}</td><td>${money(g.returnedValue)}</td><td>${num(g.netQty)}</td><td><strong>${money(g.netValue)}</strong></td>
    </tr>`).join('') || `<tr><td class="empty" colspan="7">اطلاعاتی با فیلترهای فعلی وجود ندارد.</td></tr>`}</tbody>
    <tfoot><tr><td>جمع کل</td><td>${num(t.grossQty)}</td><td>${money(t.grossValue)}</td><td>${num(t.returnedQty)}</td><td>${money(t.returnedValue)}</td><td>${num(t.netQty)}</td><td><strong>${money(t.netValue)}</strong></td></tr></tfoot></table></div></div>
    <div class="report-table-card"><div class="report-card-head"><div><strong>جزئیات ردیف‌ها</strong><small>گردش ضایعات و برگشت هر سند</small></div><span class="report-tag">${num(r.rows.length)} ردیف</span></div>
    <div class="table-wrap"><table class="subtle-table"><thead><tr>
      <th>سند</th><th>تاریخ</th><th>کالا</th><th>علت</th><th>مقدار</th><th>بهای واحد</th><th>مبلغ ناخالص</th><th>برگشتی</th><th>خالص</th>
    </tr></thead><tbody>${r.rows.map(x => `<tr>
      <td>${docno(x.docNumber)}</td><td>${dateFa(x.date)}</td><td><strong>${esc(x.productName)}</strong></td><td>${esc(x.reason)}</td>
      <td>${num(x.grossQty)} ${esc(x.unit)}</td><td>${money(x.unitCost)}</td><td>${money(x.grossValue)}</td>
      <td>${num(x.returnedQty)} / ${num(x.returnedValue)}</td><td><strong>${num(x.netQty)} / ${num(x.netValue)}</strong></td>
    </tr>`).join('') || `<tr><td class="empty" colspan="9">ردیفی وجود ندارد.</td></tr>`}</tbody></table></div></div>
    <div class="notice">ⓘ پیش نویس ها در گزارش لحاظ نمی شوند. ارزش برگشت دقیقاً با بهای تاریخی همان ردیف سند اصلی محاسبه می شود.</div>
  </div>`;
  $$('[data-filter]').forEach(el => {
    const handler = () => { filters[el.dataset.filter] = el.value; clearTimeout(quoteTimer); quoteTimer = setTimeout(load, 200); };
    el.addEventListener('change', handler);
    if (el.type === 'date') el.addEventListener('input', handler);
  });
}

/* -------------------------------------------------- ویرایشگر سند */
function blankLine() { return { key: `N${Math.random().toString(36).slice(2, 8)}`, productId: '', quantity: '', reason: '', description: '' }; }
function openEditor(id = null) {
  const d = id ? docById(id) : null;
  if (d && d.status !== 'draft') return;
  editor = d ? {
    id: d.id, date: d.date, warehouseId: d.warehouseId, description: d.description || '',
    lines: d.lines.map(l => ({ key: l.key, productId: l.productId, quantity: l.quantity, reason: l.reason, description: l.description || '' })),
  } : { id: null, date: today(), warehouseId: '1', description: '', lines: [blankLine()] };
  popup(`<div class="modal-header"><div><h2>${d ? 'ویرایش پیش نویس ضایعات' : 'سند ضایعات جدید'}</h2>
      <p>تاریخ و کالاها را انتخاب کنید و برای هر ردیف مقدار و علت ضایعات وارد کنید.</p></div><button class="close" data-act="close">×</button></div>
    <div class="modal-body">
      <div class="form-card"><div class="form-card-head"><strong>اطلاعات سند</strong><span>تاریخ، انبار و شرح</span></div><div class="form-grid">
        <div class="col-2"><label>تاریخ سند <span class="required">*</span></label><input type="date" data-ef="date" value="${esc(editor.date)}"></div>
        <div class="col-2"><label>انبار فروشگاه <span class="required">*</span></label><select data-ef="warehouseId">${options(S.warehouses, editor.warehouseId)}</select></div>
        <div class="col-2"><label>روش بهایابی عمومی فروشگاه</label><input value="${esc(methodName(S.settings.costingMethod))}" readonly><span class="help">روش محاسبه از تنظیمات عمومی فروشگاه تعیین می‌شود.</span></div>
        <div class="col-4"><label>شرح سند <span class="muted">(اختیاری)</span></label><input data-ef="description" maxlength="300" value="${esc(editor.description)}" placeholder="توضیحی برای سند بنویسید..."></div>
      </div></div>
      <div class="section-title"><div>اقلام ضایعات <small> · بهای واحد پیش بینی شده بر اساس لایه های موجودی فعلی</small></div><button class="button small" data-act="add-line">＋ افزودن ردیف</button></div>
      <div class="table-wrap"><table class="entry-table"><thead><tr>
        <th>ردیف</th><th>کالا</th><th>موجودی</th><th>مقدار</th><th>علت ضایعات</th><th>توضیح علت</th><th>بهای واحد</th><th>مبلغ</th><th></th>
      </tr></thead><tbody id="lineRows"></tbody></table></div>
      <div id="quoteNote"></div>
      <div class="value-box"><span>جمع پیش بینی سند (${esc(methodName(S.settings.costingMethod))})</span><strong id="formTotal">—</strong></div>
      <div class="notice">ⓘ سند ابتدا به صورت <b>پیش نویس</b> ذخیره می شود؛ تا پیش از تأیید، موجودی فروشگاه کم نشده و گردشی در کاردکس ثبت نمی شود.</div>
    </div>
    <div class="modal-footer"><button class="button" data-act="close">انصراف</button>
      <button class="button" data-act="save-draft">ذخیره پیش نویس</button>
      <button class="button primary" data-act="save-and-confirm">ذخیره و ادامهٔ تأیید</button></div>`);
  renderLineRows();
  refreshQuote();
}
function renderLineRows() {
  const body = $('#lineRows'); if (!body) return;
  body.innerHTML = editor.lines.map((l, i) => `<tr>
    <td>${num(i + 1)}</td>
    <td><select class="product" data-li="${i}" data-lf="productId">${options(S.products.map(p => ({ id: p.id, name: `${p.name} · ${p.code}` })), l.productId, 'انتخاب کالا')}</select>
      <span class="hint mono">${esc(product(l.productId)?.barcode || '')}</span></td>
    <td><strong>${num(shopStock(editor.warehouseId, l.productId))}</strong> <span class="muted">${esc(unitOf(l.productId))}</span></td>
    <td><input class="qty-input" dir="ltr" type="number" min="0" step="0.01" data-li="${i}" data-lf="quantity" value="${esc(l.quantity)}" placeholder="۰"></td>
    <td><div class="reason-cell"><select class="reason" data-li="${i}" data-lf="reason" aria-label="علت ضایعات ردیف ${num(i + 1)}">${options(S.reasons.map(r => ({ id: r, name: r })), l.reason, 'انتخاب علت')}</select><button type="button" class="icon-button add-reason" data-act="add-reason" data-i="${i}" aria-label="تعریف علت جدید برای ردیف ${num(i + 1)}" title="تعریف علت جدید">＋</button></div><div class="new-reason" data-reason-editor="${i}" hidden><input maxlength="100" aria-label="نام علت جدید" placeholder="نام علت جدید"><div class="new-reason-actions"><button type="button" class="button small primary" data-act="save-reason" data-i="${i}">ثبت علت</button><button type="button" class="button small" data-act="cancel-reason" data-i="${i}">انصراف</button></div></div></td>
    <td><input data-li="${i}" data-lf="description" maxlength="300" value="${esc(l.description)}" placeholder="اختیاری"></td>
    <td class="quote-cell" id="qcost-${i}">—</td><td class="quote-cell" id="qamount-${i}">—</td>
    <td><button class="icon-button" title="حذف ردیف" data-act="remove-line" data-i="${i}">×</button></td></tr>`).join('');
}
function syncEditor() {
  if (!editor) return;
  $$('[data-ef]').forEach(el => { editor[el.dataset.ef] = el.value; });
  $$('[data-lf]').forEach(el => {
    const i = Number(el.dataset.li), f = el.dataset.lf;
    if (editor.lines[i]) editor.lines[i][f] = f === 'quantity' ? el.value : el.value;
  });
}
function refreshQuote() {
  if (!editor) return;
  // ردیف های ناقص در پیش بینی بها شرکت نمی کنند تا هنگام تایپ، خطای اعتبارسنجی نمایش داده نشود
  const lines = editor.lines
    .filter(l => l.productId && Number(l.quantity) > 0 && l.reason)
    .map(l => ({ ...l, quantity: Number(l.quantity) }));
  clearTimeout(quoteTimer);
  quoteTimer = setTimeout(async () => {
    if (!editor || !$('#formTotal')) return;
    try {
      const q = await api('/api/quote', 'POST', { warehouseId: editor.warehouseId, lines });
      lastQuote = q;
      $$('[id^="qcost-"]').forEach(c => { c.innerHTML = '—'; });
      $$('[id^="qamount-"]').forEach(c => { c.innerHTML = '—'; });
      q.lines.forEach(l => {
        const i = editor.lines.findIndex(x => x.key === l.key);
        if (i < 0) return;
        const c = $(`#qcost-${i}`), a = $(`#qamount-${i}`);
        if (c) c.innerHTML = money(l.unitCost);
        if (a) a.innerHTML = money(l.amount);
      });
      $('#formTotal').innerHTML = q.total ? money(q.total) : '—';
      $('#quoteNote').innerHTML = q.shortfalls.length
        ? `<div class="notice warn">⚠ موجودی فروشگاه کافی نیست: ${q.shortfalls.map(s => `${esc(s.productName)} (موجودی ${num(s.available)}، نیاز ${num(s.requested)})`).join('، ')}. پیش نویس ذخیره می شود ولی تأیید آن متوقف خواهد شد.</div>` : '';
    } catch (e) {
      lastQuote = null;
      $('#quoteNote').innerHTML = `<div class="notice warn">${esc(e.message)}</div>`;
      $('#formTotal').innerHTML = '—';
    }
  }, 180);
}
function validateEditor() {
  syncEditor();
  if (!editor.warehouseId || !editor.date) { toast('انبار و تاریخ سند الزامی است.', true); return false; }
  if (!editor.lines.length) { toast('حداقل یک ردیف کالا وارد کنید.', true); return false; }
  for (let i = 0; i < editor.lines.length; i++) {
    const l = editor.lines[i];
    if (!l.productId || !(Number(l.quantity) > 0) || !l.reason) { toast(`کالا، مقدار و علت ردیف ${num(i + 1)} الزامی است.`, true); return false; }
  }
  return true;
}
async function saveEditor(thenConfirm) {
  if (!validateEditor()) return;
  const body = {
    date: editor.date, warehouseId: editor.warehouseId, description: editor.description,
    lines: editor.lines.map(l => ({ ...l, quantity: Number(l.quantity) })),
  };
  const res = await act(async () => editor.id
    ? api(`/api/docs/${editor.id}`, 'PUT', body)
    : api('/api/docs', 'POST', body), thenConfirm ? 'پیش نویس ذخیره شد؛ مرحلهٔ کنترل و تأیید باز شد.' : 'پیش نویس ذخیره شد. موجودی و حسابداری تغییری نکرد.');
  if (!res) return;
  const id = res.doc?.id ?? editor.id;
  close();
  if (thenConfirm) openConfirm(id);
}

/* -------------------------------------------------- تأیید سند */
async function openConfirm(id) {
  const d = docById(id); if (!d || d.status !== 'draft') return;
  let q = null;
  try { q = await api('/api/quote', 'POST', { warehouseId: d.warehouseId, lines: d.lines }); }
  catch (e) { toast(e.message, true); return; }
  // فقط خطای کمبود موجودی نمایش داده می شود؛ توضیحات آموزشی حذف شده اند
  const stockError = q.shortfalls.length
    ? `<ul class="check-list"><li class="bad">✗ موجودی فروشگاه کافی نیست: ${q.shortfalls.map(s => `${esc(s.productName)} (موجودی ${num(s.available)}، نیاز ${num(s.requested)})`).join('، ')}</li></ul>`
    : '';
  popup(`<div class="modal-header"><div><h2>تأیید سند ضایعات ${docno(d.number)}</h2>
    <p>کنترل موجودی و محاسبهٔ بهای خروج برای کاردکس</p></div><button class="close" data-act="close">×</button></div>
    <div class="modal-body">
      <div class="kv"><div><small>تاریخ سند</small><strong>${dateFa(d.date)}</strong></div>
        <div><small>انبار</small><strong>${esc(whName(d.warehouseId))}</strong></div>
        <div><small>روش بهایابی عمومی فروشگاه</small><strong>${esc(methodName(S.settings.costingMethod))}</strong></div>
</div>
      ${stockError}
      ${!q.shortfalls.length ? `<div class="table-wrap" style="margin-bottom:16px"><table><thead><tr><th>کالا</th><th>موجودی فعلی انبار</th><th>خروج ضایعات</th><th>موجودی پس از تأیید</th></tr></thead><tbody>${q.stockChanges.map(x => `<tr><td>${esc(productName(x.productId))}</td><td>${num(x.before)} ${esc(unitOf(x.productId))}</td><td>${num(x.quantity)} ${esc(unitOf(x.productId))}</td><td><strong>${num(x.after)} ${esc(unitOf(x.productId))}</strong></td></tr>`).join('')}</tbody></table></div>` : ''}
      <div class="table-wrap"><table><thead><tr><th>کالا</th><th>علت</th><th>مقدار</th><th>بهای واحد</th><th>مبلغ</th><th>لایه های مصرفی</th></tr></thead>
        <tbody>${q.lines.length ? q.lines.map((l, i) => `<tr><td><strong>${esc(productName(l.productId))}</strong></td>
          <td>${esc(l.reason)}</td><td>${num(l.quantity)} ${esc(unitOf(l.productId))}</td>
          <td>${money(l.unitCost)}</td><td>${money(l.amount)}</td>
          <td><div class="layer-list">${l.consumed.map(c => `<span class="layer-chip">${num(c.qty)} × ${num(c.unitCost)}</span>`).join('')}</div></td></tr>`).join('')
          : `<tr><td class="empty" colspan="6">به دلیل کمبود موجودی، بهایابی انجام نشد.</td></tr>`}</tbody></table></div>
      <div class="value-box"><span>ارزش خروج ضایعات</span><strong>${money(q.total)}</strong></div>
    </div>
    <div class="modal-footer"><button class="button" data-act="close">انصراف</button>
      <button class="button primary" data-act="do-confirm" data-id="${d.id}" ${q.shortfalls.length ? 'disabled' : ''}>تأیید نهایی و ثبت گردش</button></div>`);
}

/* -------------------------------------------------- برگشت از ضایعات */
function openReturn(id) {
  const d = docById(id); if (!d || d.status !== 'confirmed') return;
  popup(`<div class="modal-header"><div><h2>برگشت از ضایعات</h2>
    <p>سند اصلی: ${docno(d.number)} · ${dateFa(d.date)} · ${esc(whName(d.warehouseId))}</p></div><button class="close" data-act="close">×</button></div>
    <div class="modal-body">
      <div class="notice">ⓘ برگشت به صورت <b>سند مستقل</b> ثبت می شود، سند اصلی تغییر نمی کند، کالا با <b>بهای تاریخی همان سند</b> به موجودی فروشگاه برمی گردد و گردش برگشت در کاردکس ثبت می شود.</div>
      <div class="table-wrap" style="margin-top:16px"><table class="entry-table"><thead><tr>
        <th>کالا</th><th>علت اصلی</th><th>مقدار اصلی</th><th>برگشت شده</th><th>قابل برگشت</th><th>بهای واحد تاریخی</th><th>مقدار برگشت</th><th>ارزش برگشت</th>
      </tr></thead><tbody>${d.lines.map(l => `<tr>
        <td><strong>${esc(productName(l.productId))}</strong></td><td>${esc(l.reason)}</td>
        <td>${num(l.quantity)} ${esc(unitOf(l.productId))}</td><td>${num(l.quantity - l.remaining)}</td>
        <td><strong>${num(l.remaining)}</strong></td><td>${money(l.unitCost)}</td>
        <td><input class="qty-input return-qty" dir="ltr" type="number" min="0" max="${l.remaining}" step="0.01" data-rk="${esc(l.key)}" data-max="${l.remaining}" data-cost="${l.unitCost}" placeholder="۰"></td>
        <td class="quote-cell" id="ramount-${esc(l.key)}">—</td></tr>`).join('')}</tbody></table></div>
      <div class="form-grid" style="margin-top:18px">
        <div class="col-2"><label>تاریخ برگشت <span class="required">*</span></label><input type="date" id="returnDate" value="${today()}"></div>
        <div class="col-2"><label>علت برگشت <span class="required">*</span></label><input id="returnReason" maxlength="300" placeholder="مثلاً کالای سالم از اقلام ضایعاتی جدا شد"></div>
        <div class="col-4"><label>توضیحات <span class="muted">(اختیاری)</span></label><input id="returnDescription" maxlength="300"></div>
      </div>
      <div class="value-box"><span>جمع ارزش برگشت (بهای تاریخی)</span><strong id="returnTotal">—</strong></div>
      <div class="notice">سقف مجاز: مجموع برگشت های هر ردیف حداکثر ${num(d.lines.reduce((s, l) => s + l.remaining, 0))} عدد (مانده سند اصلی).</div>
    </div>
    <div class="modal-footer"><button class="button" data-act="close">انصراف</button>
      <button class="button primary" data-act="do-return" data-id="${d.id}">ثبت سند برگشت</button></div>`);
}
function updateReturnPreview() {
  let total = 0;
  $$('.return-qty').forEach(el => {
    const q = Number(el.value) || 0, cost = Number(el.dataset.cost);
    const cell = $(`#ramount-${el.dataset.rk}`);
    if (cell) cell.innerHTML = q > 0 ? money(round(q * cost)) : '—';
    total += q * cost;
  });
  const t = $('#returnTotal'); if (t) t.innerHTML = total > 0 ? money(round(total)) : '—';
}
const round = n => Math.round((n + Number.EPSILON) * 100) / 100;

/* -------------------------------------------------- نمایش جزئیات */
function viewDoc(id) {
  const d = docById(id); if (!d) return;
  const rs = S.returns.filter(r => r.docId === d.id);
  popup(`<div class="modal-header"><div><h2>جزئیات سند ضایعات</h2><p>${docno(d.number)} · ${esc(whName(d.warehouseId))}</p></div><button class="close" data-act="close">×</button></div>
    <div class="modal-body"><div class="detail-meta">
      <div><small>شماره سند</small><strong class="docno">${esc(d.number)}</strong></div>
      <div><small>تاریخ سند</small><strong>${dateFa(d.date)}</strong></div>
      <div><small>انبار</small><strong>${esc(whName(d.warehouseId))}</strong></div>
      <div><small>وضعیت</small>${badge(d.statusInfo)}</div></div>
      <div class="table-wrap"><table><thead><tr><th>کالا</th><th>علت</th><th>توضیح علت</th><th>مقدار</th><th>قابل برگشت</th><th>بهای واحد</th><th>مبلغ</th></tr></thead>
      <tbody>${d.lines.map(l => `<tr><td><strong>${esc(productName(l.productId))}</strong></td><td>${esc(l.reason)}</td><td>${esc(l.description || '—')}</td>
        <td>${num(l.quantity)} ${esc(unitOf(l.productId))}</td><td>${d.status === 'draft' ? '—' : num(l.remaining)}</td>
        <td>${d.status === 'draft' ? '—' : money(l.unitCost)}</td><td>${d.status === 'draft' ? '—' : money(l.amount)}</td></tr>`).join('')}</tbody></table></div>
      <div class="notice">شرح سند: ${esc(d.description || '—')}</div>
      ${rs.length ? `<div class="section-title">سوابق برگشت</div><div class="table-wrap"><table><thead><tr><th>شماره برگشت</th><th>تاریخ</th><th>علت</th><th>ردیف و مقدار</th><th>مبلغ</th></tr></thead>
        <tbody>${rs.map(r => `<tr><td>${docno(r.number)}</td><td>${dateFa(r.date)}</td><td>${esc(r.reason)}</td>
        <td>${r.lines.map(l => `${esc(productName(l.productId))}: ${num(l.quantity)}`).join('، ')}</td><td>${money(r.totalAmount)}</td></tr>`).join('')}</tbody></table></div>` : ''}
    </div>
    <div class="modal-footer"><button class="button" data-act="close">بستن</button>
      <button class="button" data-act="print-doc" data-id="${d.id}">⎙ چاپ سند</button>
      <button class="button" data-act="download-doc" data-id="${d.id}">⤓ نسخهٔ چاپی</button>
      ${d.status === 'draft' ? `<button class="button primary" data-act="confirm-view" data-id="${d.id}">تأیید سند</button>` : ''}</div>`);
}
function viewReturn(id) {
  const r = retById(id); if (!r) return;
  popup(`<div class="modal-header"><div><h2>جزئیات سند برگشت</h2><p>${docno(r.number)} · سند اصلی ${docno(r.docNumber)} (بدون تغییر)</p></div><button class="close" data-act="close">×</button></div>
    <div class="modal-body"><div class="detail-meta">
      <div><small>شماره برگشت</small><strong class="docno">${esc(r.number)}</strong></div>
      <div><small>تاریخ برگشت</small><strong>${dateFa(r.date)}</strong></div>
      <div><small>علت برگشت</small><strong>${esc(r.reason)}</strong></div>
      </div>
      <div class="table-wrap"><table><thead><tr><th>کالا</th><th>مقدار برگشت</th><th>بهای واحد تاریخی</th><th>ارزش برگشت</th></tr></thead>
        <tbody>${r.lines.map(l => `<tr><td><strong>${esc(productName(l.productId))}</strong></td><td>${num(l.quantity)} ${esc(unitOf(l.productId))}</td>
        <td>${money(l.unitCost)}</td><td>${money(l.amount)}</td></tr>`).join('')}</tbody>
        <tfoot><tr><td colspan="3">جمع</td><td><strong>${money(r.totalAmount)}</strong></td></tr></tfoot></table></div>
      <div class="notice">ⓘ برگشت به بهای تاریخی در گردش کالا ثبت شده است.</div>
    </div>
    <div class="modal-footer"><button class="button" data-act="close">بستن</button><button class="button" data-act="print-return" data-id="${r.id}">⎙ چاپ سند برگشت</button><button class="button" data-act="download-return" data-id="${r.id}">⤓ نسخهٔ چاپی</button></div>`, true);
}

/* تنظیمات عمومی نمونه: ورود و کنترل دسترسی واقعی در این پیش‌نمایش وجود ندارد. */
function openInventorySettings() {
  const locked = S.settings.costingLocked;
  popup(`<div class="modal-header"><div><h2>تنظیمات انبار و کالا</h2><p>روش عمومی قیمت‌گذاری خروج انبار فروشگاه</p></div><button class="close" data-act="close">×</button></div>
    <div class="modal-body"><label for="setMethod">روش قیمت‌گذاری</label><select id="setMethod" disabled>
      <option value="AVERAGE" ${S.settings.costingMethod === 'AVERAGE' ? 'selected' : ''}>میانگین موزون</option>
      <option value="FIFO" ${S.settings.costingMethod === 'FIFO' ? 'selected' : ''}>FIFO — اولین وارده، اولین خارجه</option>
      <option value="LIFO" ${S.settings.costingMethod === 'LIFO' ? 'selected' : ''}>LIFO — آخرین وارده، اولین خارجه</option></select>
      <div class="notice">${locked ? 'روش قیمت‌گذاری پس از اولین گردش عملیاتی قفل شده است.' : 'موجودی اولیه روش را قفل نمی‌کند؛ تغییر روش در این پیش‌نمایش فعال نیست.'}</div></div>
    <div class="modal-footer"><button class="button" data-act="close">بستن</button></div>`, true);
}

/* -------------------------------------------------- چاپ */
const PRINT_CSS = `@page{size:A4 portrait;margin:14mm}body{font:11px Vazir,Tahoma,sans-serif;color:#111;direction:rtl;margin:0}
.print-head{display:flex;justify-content:space-between;align-items:flex-start;border-bottom:2px solid #333;padding-bottom:9px;margin-bottom:16px}
.print-head h1{font-size:17px;margin:0 0 4px}.print-head p{font-size:10px;color:#555;margin:0}.print-head .print-brand{font-size:15px;font-weight:bold}
.print-meta{display:flex;flex-wrap:wrap;gap:8px 22px;font-size:10px;margin-bottom:14px}table{width:100%;border-collapse:collapse;margin:9px 0 16px;font-size:10px}
th,td{border:1px solid #bbb;padding:6px 8px;text-align:right}th{background:#f0f0f0;font-weight:bold}tfoot td{background:#f6f6f6;font-weight:bold}
h2{font-size:12px;margin:16px 0 6px;border-bottom:1px solid #ccc;padding-bottom:5px}
.print-totals{display:flex;gap:10px;margin:12px 0}.print-totals div{flex:1;border:1px solid #bbb;padding:9px;text-align:center}
.print-totals small{display:block;color:#555;font-size:9px}.print-totals strong{display:block;margin-top:5px;font-size:13px}
.print-note{font-size:9px;color:#666;line-height:1.9;margin-top:10px}.print-sign{display:flex;justify-content:space-between;margin-top:32px;font-size:10px}
.mono{direction:ltr;display:inline-block}`;
function downloadPrint(filename) {
  let url;
  try {
    const blob = new Blob([lastPrintHtml], { type: 'text/html;charset=utf-8' });
    url = URL.createObjectURL(blob);
  } catch { url = 'data:text/html;charset=utf-8,' + encodeURIComponent(lastPrintHtml); }
  const a = document.createElement('a');
  a.href = url; a.download = filename; document.body.appendChild(a); a.click(); a.remove();
  if (url.startsWith('blob:')) setTimeout(() => { try { URL.revokeObjectURL(url); } catch { /*noop*/ } }, 2000);
  toast('نسخهٔ چاپی به صورت فایل HTML دریافت شد.');
}
function printShell(title, subtitle, meta, body, opts = {}) {
  const inner = `<div class="print-head"><div><div class="print-brand">کایر · سامانه مدیریت فروشگاه</div>
    <h1>${esc(title)}</h1><p>${esc(subtitle)}</p></div>
    <div style="text-align:left;font-size:10px"><div>تاریخ چاپ: ${dateFa(today())}</div><div>دفتر مستقل فروشگاه</div></div></div>
    <div class="print-meta">${meta}</div>${body}
    <div class="print-note">گردش تعدادی و ریالی ضایعات در کاردکس نمونه ثبت می شود. بهای برگشت ها بر اساس بهای تاریخی سند اصلی محاسبه شده است.</div>
    <div class="print-sign"><span>تهیه کننده: کاربر انبار</span><span>تأیید کننده: مدیر فروشگاه</span><span>امضا و مهر</span></div>`;
  $('#printArea').innerHTML = inner;
  lastPrintHtml = `<!doctype html><html lang="fa" dir="rtl"><head><meta charset="utf-8"><title>${esc(title)}</title><style>${PRINT_CSS}</style></head><body>${inner}</body></html>`;
  if (opts.download) { downloadPrint(opts.filename || 'چاپ-ضایعات.html'); return; }
  try { window.print(); } catch { downloadPrint(opts.filename || 'چاپ-ضایعات.html'); }
}
async function printDoc(id, download = false) {
  const d = docById(id); if (!d) return;
  let css;
  try {
    const response = await fetch('invoice-print.css');
    if (!response.ok) throw new Error('stylesheet');
    css = await response.text();
  } catch {
    toast('قالب چاپ فاکتور بارگذاری نشد. دوباره تلاش کنید.', true);
    return;
  }
  const draft = d.status === 'draft';
  const rows = d.lines.map((l, i) => `<tr><td>${num(i + 1)}</td><td>${esc(productName(l.productId))}${l.description ? `<small class="item-note">${esc(l.description)}</small>` : ''}</td><td>${esc(l.reason)}</td><td>${num(l.quantity)} ${esc(unitOf(l.productId))}</td><td class="money">${draft ? '—' : num(l.unitCost)}</td><td class="money">${draft ? '—' : num(l.amount)}</td><td>${draft ? '—' : num(l.remaining)}</td></tr>`).join('');
  const inner = `<article class="invoice classic" aria-label="سند ضایعات">
    <header class="invoice-header"><div class="logo-cell"><span class="letter-logo" aria-label="بدون لوگو">ک</span></div>
      <div class="title-cell"><span class="document-kind">سند ضایعات کالا</span><h2>فروشگاه مرکزی</h2></div>
      <dl class="document-meta"><div><dt>شماره سند</dt><dd><bdi>${esc(d.number)}</bdi></dd></div><div><dt>تاریخ</dt><dd>${dateFa(d.date)}</dd></div></dl></header>
    <section class="buyer"><div class="section-tag">اطلاعات سند</div><div class="buyer-details">
      <div><span>انبار</span><strong>${esc(whName(d.warehouseId))}</strong></div><div><span>وضعیت</span><strong>${esc(d.statusInfo.label)}</strong></div>
      <div><span>روش بهایابی</span><strong>${draft ? 'پس از تأیید' : esc(methodName(d.costingMethod || 'FIFO'))}</strong></div></div></section>
    <section class="items-section"><div class="table-caption"><strong>شرح اقلام ضایعات</strong><span>${num(d.lines.length)} ردیف · مجموع مقدار: ${num(d.totalQty)} · مبالغ به تومان</span></div>
      <table class="items proposal-items detailed-items" aria-label="اقلام ضایعات"><colgroup><col style="width:5%"><col style="width:27%"><col style="width:14%"><col style="width:10%"><col style="width:14%"><col style="width:16%"><col style="width:14%"></colgroup><thead><tr><th class="row-heading">ردیف</th><th>کالا</th><th>علت ضایعات</th><th>مقدار</th><th>بهای واحد</th><th>مبلغ</th><th>قابل برگشت</th></tr></thead><tbody>${rows}</tbody></table></section>
    <section class="settlement"><dl class="totals"><div class="payable"><dt>جمع بهای ضایعات · تومان</dt><dd>${draft ? 'پس از تأیید' : num(d.totalAmount)}</dd></div></dl></section>
    <section class="signatures"><div><strong>امضای ثبت‌کننده</strong><span>نام و امضا</span></div><div><strong>امضای مسئول انبار</strong><span>نام و امضا</span></div></section>
    <section class="invoice-notes"><p>شرح سند: ${esc(d.description || '—')}${draft ? '<br>پیش‌نویس؛ بدون اثر بر موجودی' : ''}</p></section></article>`;
  // همان stylesheet فاکتور فروش، فقط هنگام چاپ روی صفحه اعمال می‌شود.
  $('#printArea').innerHTML = `<style media="print">${css}</style>${inner}`;
  lastPrintHtml = `<!doctype html><html lang="fa" dir="rtl"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1"><title>سند ضایعات ${esc(d.number)}</title><style>${css}</style></head><body>${inner}</body></html>`;
  if (download) { downloadPrint(`سند-ضایعات-${d.number}.html`); return; }
  try { window.print(); } catch { downloadPrint(`سند-ضایعات-${d.number}.html`); }
}
function printReturn(id, download = false) {
  const r = retById(id); if (!r) return;
  const meta = `<span>شماره برگشت: <b class="mono">${esc(r.number)}</b></span><span>تاریخ: <b>${dateFa(r.date)}</b></span>
    <span>سند اصلی: <b class="mono">${esc(r.docNumber)}</b></span><span>انبار: <b>${esc(whName(r.warehouseId))}</b></span>
    `;
  const body = `<h2>اقلام برگشتی (بهای تاریخی سند اصلی)</h2><table><thead><tr><th>ردیف</th><th>کالا</th><th>مقدار برگشت</th><th>بهای واحد تاریخی</th><th>ارزش برگشت</th></tr></thead>
    <tbody>${r.lines.map((l, i) => `<tr><td>${num(i + 1)}</td><td>${esc(productName(l.productId))}</td>
      <td>${num(l.quantity)} ${esc(unitOf(l.productId))}</td><td>${num(l.unitCost)}</td><td>${num(l.amount)}</td></tr>`).join('')}</tbody>
    <tfoot><tr><td colspan="2">جمع کل</td><td>${num(r.totalQty)}</td><td>—</td><td>${num(r.totalAmount)}</td></tr></tfoot></table>
    <div class="print-note">علت برگشت: ${esc(r.reason)}<br>سند اصلی تغییر نکرده است؛ این برگشت یک سند مستقل است و گردش برگشت به بهای تاریخی همان سند ثبت شده است.</div>`;
  printShell('سند برگشت از ضایعات', 'بازگشت بخشی از کالای ضایعاتی به موجودی فروشگاه', meta, body,
    { download, filename: `برگشت-ضایعات-${r.number}.html` });
}
function printReport(download = false) {
  const r = S.report, t = r.totals;
  const meta = `<span>بازه: <b>${filters.from ? dateFa(filters.from) : 'ابتدا'} تا ${filters.to ? dateFa(filters.to) : 'امروز'}</b></span>
    <span>انبار: <b>${esc(filters.warehouseId ? whName(filters.warehouseId) : 'همه')}</b></span>
    <span>کالا: <b>${esc(filters.productId ? productName(filters.productId) : 'همه')}</b></span>
    <span>علت: <b>${esc(filters.reason || 'همه')}</b></span><span>گروه بندی: <b>${esc(r.groupLabel)}</b></span>`;
  const totals = `<div class="print-totals"><div><small>ناخالص ضایعات</small><strong>${num(t.grossValue)} تومان</strong>${num(t.grossQty)} عدد</div>
    <div><small>برگشت از ضایعات</small><strong>${num(t.returnedValue)} تومان</strong>${num(t.returnedQty)} عدد</div>
    <div><small>خالص ضایعات</small><strong>${num(t.netValue)} تومان</strong>${num(t.netQty)} عدد</div></div>`;
  const body = `<h2>خلاصه بر اساس ${esc(r.groupLabel)}</h2><table><thead><tr><th>${esc(r.groupLabel)}</th><th>مقدار ضایعات</th><th>ارزش ناخالص</th><th>مقدار برگشتی</th><th>ارزش برگشتی</th><th>مقدار خالص</th><th>ارزش خالص</th></tr></thead>
    <tbody>${r.groups.map(g => `<tr><td>${esc(g.name)}</td><td>${num(g.grossQty)}</td><td>${num(g.grossValue)}</td><td>${num(g.returnedQty)}</td><td>${num(g.returnedValue)}</td><td>${num(g.netQty)}</td><td>${num(g.netValue)}</td></tr>`).join('') || `<tr><td colspan="7">اطلاعاتی وجود ندارد.</td></tr>`}</tbody>
    <tfoot><tr><td>جمع کل</td><td>${num(t.grossQty)}</td><td>${num(t.grossValue)}</td><td>${num(t.returnedQty)}</td><td>${num(t.returnedValue)}</td><td>${num(t.netQty)}</td><td>${num(t.netValue)}</td></tr></tfoot></table>
    ${totals}<h2>جزئیات ردیف ها</h2><table><thead><tr><th>سند</th><th>تاریخ</th><th>کالا</th><th>علت</th><th>مقدار</th><th>بهای واحد</th><th>ناخالص</th><th>برگشتی</th><th>خالص</th></tr></thead>
    <tbody>${r.rows.map(x => `<tr><td>${esc(x.docNumber)}</td><td>${dateFa(x.date)}</td><td>${esc(x.productName)}</td><td>${esc(x.reason)}</td>
      <td>${num(x.grossQty)}</td><td>${num(x.unitCost)}</td><td>${num(x.grossValue)}</td><td>${num(x.returnedQty)} / ${num(x.returnedValue)}</td>
      <td>${num(x.netQty)} / ${num(x.netValue)}</td></tr>`).join('') || `<tr><td colspan="9">ردیفی وجود ندارد.</td></tr>`}</tbody></table>`;
  printShell('گزارش خالص ضایعات', 'اسناد تأییدشده منهای برگشت ها (مبالغ به تومان)', meta, body,
    { download, filename: 'گزارش-خالص-ضایعات.html' });
}
/* -------------------------------------------------- رویدادها */
$('#newDoc').addEventListener('click', () => openEditor(null));
document.addEventListener('click', async e => {
  const tabBtn = e.target.closest('.tab, [data-nav-tab]');
  if (tabBtn) { tab = tabBtn.dataset.tab || tabBtn.dataset.navTab; render(); return; }
  if (e.target.closest('#reportsToggle')) {
    const menu = $('#reportsMenu');
    menu.hidden = !menu.hidden;
    $('#reportsToggle').setAttribute('aria-expanded', String(!menu.hidden));
    return;
  }
  const b = e.target.closest('[data-act]');
  if (!b) return;
  const id = Number(b.dataset.id);
  switch (b.dataset.act) {
    case 'close': close(); break;
    case 'inventory-settings': openInventorySettings(); break;
    case 'demo-clean':
    case 'demo-example': {
      const mode = b.dataset.act === 'demo-clean' ? 'clean' : 'example';
      await act(() => api('/api/demo', 'POST', { mode }), mode === 'clean' ? 'وضعیت تمیز شد؛ لایه های خرید باقی ماندند.' : 'سناریوی مثال (۴ → ۱ → خالص ۳) اجرا شد.');
      break;
    }
    case 'add-reason': {
      const box = b.closest('td').querySelector('.new-reason');
      box.hidden = false;
      box.querySelector('input').focus();
      break;
    }
    case 'cancel-reason': b.closest('.new-reason').hidden = true; break;
    case 'save-reason': {
      const box = b.closest('.new-reason');
      const input = box.querySelector('input');
      const index = Number(b.dataset.i);
      const lineKey = editor?.lines[index]?.key;
      if (!input.value.trim()) { toast('نام علت الزامی است.', true); input.focus(); break; }
      syncEditor();
      b.disabled = true;
      try {
        const result = await api('/api/reasons', 'POST', { reason: input.value });
        S.reasons = result.reasons;
        const line = editor?.lines.find(l => l.key === lineKey);
        if (line && $('#lineRows')) {
          syncEditor();
          line.reason = result.reason;
          renderLineRows();
          refreshQuote();
        }
        toast('علت جدید ثبت و انتخاب شد.');
      } catch (err) {
        toast(err.message, true);
        b.disabled = false;
        input.focus();
      }
      break;
    }
    case 'add-line': syncEditor(); editor.lines.push(blankLine()); renderLineRows(); refreshQuote(); break;
    case 'remove-line': {
      syncEditor();
      editor.lines.splice(Number(b.dataset.i), 1);
      if (!editor.lines.length) editor.lines.push(blankLine());
      renderLineRows(); refreshQuote(); break;
    }
    case 'save-draft': await saveEditor(false); break;
    case 'save-and-confirm': await saveEditor(true); break;
    case 'edit-doc': openEditor(id); break;
    case 'delete-doc':
      if (confirm('آیا از حذف این پیش نویس مطمئن هستید؟')) await act(() => api(`/api/docs/${id}`, 'DELETE'), 'پیش نویس حذف شد.');
      break;
    case 'confirm-view': openConfirm(id); break;
    case 'do-confirm': {
      const res = await act(() => api(`/api/docs/${id}/confirm`, 'POST', {}), 'سند تأیید و گردش تعدادی و ریالی ثبت شد.');
      if (res) close();
      break;
    }
    case 'open-return': openReturn(id); break;
    case 'do-return': {
      const lines = $$('.return-qty').map(el => ({ lineKey: el.dataset.rk, quantity: Number(el.value) || 0 })).filter(l => l.quantity > 0);
      if (!lines.length) { toast('مقدار برگشت حداقل یک ردیف را وارد کنید.', true); return; }
      const res = await act(() => api('/api/returns', 'POST', {
        docId: id, date: $('#returnDate').value, reason: $('#returnReason').value,
        description: $('#returnDescription').value, lines,
      }), 'سند برگشت مستقل و گردش به بهای تاریخی ثبت شد.');
      if (res) close();
      break;
    }
    case 'view-doc': viewDoc(id); break;
    case 'view-return': viewReturn(id); break;
    case 'print-doc': printDoc(id); break;
    case 'print-return': printReturn(id); break;
    case 'print-report': printReport(); break;
    case 'download-doc': printDoc(id, true); break;
    case 'download-return': printReturn(id, true); break;
    case 'download-report': printReport(true); break;
  }
});
document.addEventListener('input', e => {
  const el = e.target;
  if (el.hasAttribute('data-ef') || el.hasAttribute('data-lf')) { syncEditor(); refreshQuote(); }
  if (el.classList.contains('return-qty')) updateReturnPreview();
});
document.addEventListener('change', e => {
  const el = e.target;
  if (el.hasAttribute('data-ef') || el.hasAttribute('data-lf')) {
    syncEditor();
    if (el.dataset.ef === 'warehouseId' || el.dataset.lf === 'productId') renderLineRows();
    refreshQuote();
  }
  if (el.classList.contains('return-qty')) updateReturnPreview();
});
document.addEventListener('keydown', e => { if (e.key === 'Escape' && !$('#modal').hidden) close(); });
$('#modal').addEventListener('click', e => { if (e.target === $('#modal')) close(); });

load();
})();
