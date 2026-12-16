'use strict';
/* پیش نمایش مستقل: پیش نویس بی اثر است؛ تأیید و برگشت، گردش تعدادی و
 * ریالی فروشگاه را به همراه بهای تاریخی ثبت می کنند. این سرویس به کاردکس
 * برنامه اصلی متصل نیست و سند حسابداری جدید صادر نمی کند. */

const ACCOUNTS = Object.freeze({
  WASTE_EXPENSE: { code: '6306', name: 'هزینه ضایعات' },
  INVENTORY: { code: '1301', name: 'موجودی کالا — انبار' },
  PURCHASES: { code: '6201', name: 'خرید کالا' },
});
const COSTING_METHODS = Object.freeze(['FIFO', 'LIFO', 'AVERAGE']);
const INVENTORY_SYSTEMS = Object.freeze(['PERPETUAL', 'PERIODIC']);
const DEFAULT_REASONS = Object.freeze(['شکستگی', 'انقضا', 'خرابی', 'مفقودی', 'آسیب هنگام حمل', 'سایر']);

class DomainError extends Error {
  constructor(message, code = 'INVALID') {
    super(message);
    this.name = 'DomainError';
    this.code = code;
  }
}

const round2 = n => Math.round((Number(n) + Number.EPSILON) * 100) / 100;
const clone = value => structuredClone(value);
const positive = n => Number.isFinite(Number(n)) && Number(n) > 0;
const keyOf = (warehouseId, productId) => `${String(warehouseId)}|${String(productId)}`;
const pad = (n, width = 6) => String(n).padStart(width, '0');

function creditAccount(settings) {
  return settings.inventorySystem === 'PERIODIC' ? ACCOUNTS.PURCHASES : ACCOUNTS.INVENTORY;
}

function productOf(state, id) {
  return state.products.find(p => p.id === String(id));
}
function warehouseOf(state, id) {
  return state.warehouses.find(w => w.id === String(id));
}
function docOf(state, id) {
  return state.docs.find(d => d.id === Number(id));
}
function returnOf(state, id) {
  return state.returns.find(r => r.id === Number(id));
}
function layersOf(state, warehouseId, productId) {
  const key = keyOf(warehouseId, productId);
  if (!state.layers[key]) state.layers[key] = [];
  return state.layers[key];
}
function stockQty(state, warehouseId, productId) {
  return round2((state.layers[keyOf(warehouseId, productId)] || []).reduce((s, l) => s + l.qty, 0));
}

function addLayer(state, warehouseId, productId, quantity, unitCost, date, source, note = '') {
  if (!(quantity > 0)) return null;
  const layer = {
    id: state.seq.layer++,
    date,
    qty: round2(quantity),
    unitCost: round2(unitCost),
    source,
    note,
  };
  layersOf(state, warehouseId, productId).push(layer);
  return layer;
}

/* ------------------------------------------------------------------ *
 * مصرف لایه‌ها و محاسبهٔ بهای خروج
 * ------------------------------------------------------------------ */
function consume(layers, quantity, method) {
  const wanted = round2(quantity);
  const available = round2(layers.reduce((s, l) => s + l.qty, 0));
  if (wanted > available + 1e-9) {
    throw new DomainError('موجودی فروشگاه برای تأیید سند کافی نیست.', 'INSUFFICIENT_STOCK');
  }
  let remaining = wanted;
  let total = 0;
  const consumed = [];
  const average = available > 0
    ? layers.reduce((s, l) => s + l.qty * l.unitCost, 0) / available
    : 0;

  // میانگین موزون به باقیمانده نیز اعمال می‌شود تا خروج بعدی دوباره
  // از لایه‌های قدیمی با بهای نامرتبط میانگین نگیرد.
  if (method === 'AVERAGE') {
    for (const layer of layers) layer.unitCost = round2(average);
  }
  // فقط ترتیب پیمایش معکوس می‌شود؛ ترتیب ذخیره‌شدهٔ لایه‌ها حفظ می‌ماند.
  const ordered = method === 'LIFO' ? [...layers].reverse() : layers;
  for (const layer of ordered) {
    if (remaining <= 0) break;
    const take = Math.min(layer.qty, remaining);
    if (take <= 0) continue;
    const unitCost = method === 'AVERAGE' ? round2(average) : layer.unitCost;
    layer.qty = round2(layer.qty - take);
    total += take * unitCost;
    consumed.push({ layerId: layer.id, qty: take, unitCost, layerDate: layer.date });
    remaining = round2(remaining - take);
  }
  if (remaining > 1e-9) throw new DomainError('موجودی فروشگاه برای تأیید سند کافی نیست.', 'INSUFFICIENT_STOCK');
  total = round2(total);
  return {
    unitCost: round2(total / wanted),
    amount: total,
    consumed,
    layers: layers.filter(l => l.qty > 1e-9),
  };
}

/* ------------------------------------------------------------------ *
 * ساخت state و داده‌های پایه
 * ------------------------------------------------------------------ */
function createState(mode = 'example') {
  const state = {
    version: 1,
    settings: { costingMethod: 'FIFO', inventorySystem: 'PERPETUAL' },
    costingLocked: false,
    warehouses: [
      { id: '1', name: 'انبار مرکزی' },
      { id: '2', name: 'انبار شعبه' },
    ],
    products: [
      { id: '1', name: 'لیوان چینی دسته\u200cدار', code: 'CH-1001', barcode: '6261001001', unit: 'عدد', purchasePrice: 100000 },
      { id: '2', name: 'بشقاب چینی سفید', code: 'CH-1002', barcode: '6261001002', unit: 'عدد', purchasePrice: 85000 },
      { id: '3', name: 'روغن موتور ۱ لیتری', code: 'OL-2040', barcode: '6261001003', unit: 'عدد', purchasePrice: 420000 },
      { id: '4', name: 'بلبرینگ صنعتی ۶۲۰۴', code: 'BR-6204', barcode: '6261001004', unit: 'عدد', purchasePrice: 790000 },
    ],
    reasons: [...DEFAULT_REASONS],
    layers: {},
    // دفتر و موجودی ERP: فقط خواندنی. هیچ Command ی این بخش را تغییر نمی دهد.
    erp: {
      stock: {
        '1|1': 20, '1|2': 14, '1|3': 32, '1|4': 11,
        '2|1': 8, '2|2': 6, '2|3': 10, '2|4': 5,
      },
      baseline: {},
      vouchers: [],
    },
    docs: [],
    returns: [],
    vouchers: [],
    movements: [],
    seq: { doc: 1001, return: 1, voucher: 5001, movement: 1, layer: 1 },
  };
  state.erp.baseline = clone(state.erp.stock);

  // لایه‌های خرید موجودی فروشگاه (دو لایه با بهای متفاوت تا رفتار FIFO دیده شود)
  addLayer(state, '1', '1', 6, 100000, '2026-11-20', 'رسید خرید', 'فاکتور خرید ۱۲۰۱');
  addLayer(state, '1', '1', 5, 120000, '2026-12-01', 'رسید خرید', 'فاکتور خرید ۱۲۴۴');
  addLayer(state, '1', '2', 10, 85000, '2026-11-22', 'رسید خرید', 'فاکتور خرید ۱۲۰۳');
  addLayer(state, '1', '3', 12, 420000, '2026-11-25', 'رسید خرید', 'فاکتور خرید ۱۲۱۰');
  addLayer(state, '1', '4', 8, 790000, '2026-11-28', 'رسید خرید', 'فاکتور خرید ۱۲۱۵');
  addLayer(state, '2', '1', 4, 105000, '2026-11-21', 'رسید خرید', 'فاکتور خرید ۱۲۰۲');
  addLayer(state, '2', '2', 6, 90000, '2026-11-23', 'رسید خرید', 'فاکتور خرید ۱۲۰۴');
  addLayer(state, '2', '3', 5, 430000, '2026-11-26', 'رسید خرید', 'فاکتور خرید ۱۲۱۲');
  addLayer(state, '2', '4', 3, 810000, '2026-11-29', 'رسید خرید', 'فاکتور خرید ۱۲۱۸');

  if (mode === 'example') runExample(state);
  return state;
}

/* سناریوی دقیق مثال کاربر: ۴ عدد × ۱۰۰٬۰۰۰ → ۴۰۰٬۰۰۰، برگشت ۱ عدد → ۱۰۰٬۰۰۰، خالص ۳ عدد / ۳۰۰٬۰۰۰ */
function runExample(state) {
  const doc = saveDraft(state, {
    date: '2026-12-10',
    warehouseId: '1',
    description: 'شکستگی هنگام چیدمان قفسه',
    user: 'کاربر انبار',
    lines: [{ productId: '1', quantity: 4, reason: 'شکستگی', description: '۴ عدد شکسته اعلام شد' }],
  });
  confirmDraft(state, doc.id);
  createReturn(state, {
    docId: doc.id,
    date: '2026-12-12',
    reason: 'یک عدد از کالاها سالم بود و به موجودی برگشت',
    user: 'کاربر انبار',
    lines: [{ lineKey: doc.lines[0].key, quantity: 1 }],
  });
  // یک پیش نویس هم وجود داشته باشد تا بی اثر بودن آن روی موجودی و حسابداری دیده شود
  saveDraft(state, {
    date: '2026-12-14',
    warehouseId: '1',
    description: 'پیش نویس در انتظار تأیید',
    user: 'کاربر انبار',
    lines: [{ productId: '2', quantity: 2, reason: 'انقضا', description: '' }],
  });
}

/* ------------------------------------------------------------------ *
 * اعتبارسنجی
 * ------------------------------------------------------------------ */
function validateDate(date) {
  if (typeof date !== 'string' || !/^\d{4}-\d{2}-\d{2}$/.test(date) || Number.isNaN(Date.parse(`${date}T12:00:00Z`))) {
    throw new DomainError('تاریخ سند معتبر نیست.');
  }
  return date;
}

function validateLines(state, input, { checkProduct = true } = {}) {
  if (!Array.isArray(input.lines) || input.lines.length === 0) {
    throw new DomainError('حداقل یک ردیف کالا وارد کنید.');
  }
  return input.lines.map((raw, index) => {
    const product = productOf(state, raw.productId);
    if (checkProduct && !product) throw new DomainError(`کالای ردیف ${index + 1} معتبر نیست.`);
    const quantity = round2(raw.quantity);
    if (!positive(quantity) || quantity > 1000000) throw new DomainError(`مقدار ردیف ${index + 1} معتبر نیست.`);
    const reason = String(raw.reason || '').trim();
    if (!reason) throw new DomainError(`علت ضایعات ردیف ${index + 1} الزامی است.`);
    const description = String(raw.description || '').trim().slice(0, 300);
    return {
      key: String(raw.key || `L${Date.now().toString(36)}${index}${Math.random().toString(36).slice(2, 6)}`),
      productId: String(raw.productId),
      quantity,
      reason,
      description,
    };
  });
}

/* ------------------------------------------------------------------ *
 * دستور ۱: ذخیرهٔ پیش نویس (بدون هیچ اثر مالی و انباری)
 * ------------------------------------------------------------------ */
function saveDraft(state, input, id = null) {
  const date = validateDate(input.date);
  const warehouseId = String(input.warehouseId);
  if (!warehouseOf(state, warehouseId)) throw new DomainError('انبار انتخاب\u200cشده معتبر نیست.');
  const lines = validateLines(state, input);

  let doc;
  if (id !== null && id !== undefined) {
    doc = docOf(state, id);
    if (!doc) throw new DomainError('سند یافت نشد.', 'NOT_FOUND');
    if (doc.status !== 'draft') throw new DomainError('سند تأییدشده قابل ویرایش نیست.');
  } else {
    doc = {
      id: state.seq.doc,
      number: `SCR-${pad(state.seq.doc++)}`,
      createdAt: date,
      status: 'draft',
    };
    state.docs.push(doc);
  }
  doc.date = date;
  doc.warehouseId = warehouseId;
  doc.description = String(input.description || '').trim().slice(0, 300);
  doc.user = String(input.user || 'کاربر انبار').slice(0, 80);
  // ردیف های پیش نویس فاقد بها هستند؛ بها فقط هنگام تأیید و به صورت تاریخی تثبیت می شود.
  doc.lines = lines.map(l => ({ ...l, unitCost: null, amount: null, consumed: null }));
  doc.confirmedAt = null;
  doc.voucherId = null;
  doc.creditAccount = null;
  return doc;
}

function deleteDraft(state, id) {
  const doc = docOf(state, id);
  if (!doc) throw new DomainError('سند یافت نشد.', 'NOT_FOUND');
  if (doc.status !== 'draft') throw new DomainError('فقط پیش نویس قابل حذف است.');
  state.docs = state.docs.filter(d => d.id !== doc.id);
  return { deleted: doc.id };
}

/* ------------------------------------------------------------------ *
 * دستور ۲: تأیید سند
 * ------------------------------------------------------------------ */
function quote(state, input) {
  const warehouseId = String(input.warehouseId || '1');
  const lines = validateLines(state, input);
  const layers = clone(state.layers);
  const method = state.settings.costingMethod;
  const shortfalls = [];
  const needed = new Map();
  for (const l of lines) needed.set(l.productId, round2((needed.get(l.productId) || 0) + l.quantity));
  for (const [productId, qty] of needed) {
    const available = round2((layers[keyOf(warehouseId, productId)] || []).reduce((s, l) => s + l.qty, 0));
    if (qty > available + 1e-9) {
      shortfalls.push({ productId, productName: productOf(state, productId)?.name || productId, available, requested: qty });
    }
  }
  const priced = [];
  if (!shortfalls.length) {
    for (const l of lines) {
      const key = keyOf(warehouseId, l.productId);
      const result = consume(layers[key] || [], l.quantity, method);
      layers[key] = result.layers;
      priced.push({ ...l, unitCost: result.unitCost, amount: result.amount, consumed: result.consumed });
    }
  }
  return {
    warehouseId,
    method,
    stockChanges: [...needed].map(([productId, quantity]) => {
      const before = stockQty(state, warehouseId, productId);
      return { productId, before, quantity, after: round2(before - quantity) };
    }),
    lines: priced,
    total: round2(priced.reduce((s, l) => s + l.amount, 0)),
    shortfalls,
  };
}

function addMovement(state, movement) {
  state.movements.push({ id: state.seq.movement++, ...movement });
}

function confirmDraft(state, id) {
  const doc = docOf(state, id);
  if (!doc) throw new DomainError('سند یافت نشد.', 'NOT_FOUND');
  if (doc.status !== 'draft') throw new DomainError('فقط پیش نویس قابل تأیید است.');

  // ۱) کنترل موجودی فروشگاه (همهٔ ردیف ها، قبل از هر تغییری)
  const preview = quote(state, { warehouseId: doc.warehouseId, lines: doc.lines });
  if (preview.shortfalls.length) {
    const s = preview.shortfalls[0];
    throw new DomainError(
      `موجودی فروشگاه کالای «${s.productName}» کافی نیست (موجودی ${s.available}، درخواستی ${s.requested}).`,
      'INSUFFICIENT_STOCK'
    );
  }

  // ۲) جایگزینی لایه های مصرف شده + تثبیت بهای تاریخی هر ردیف
  state.layers = clone(state.layers);
  const layers = state.layers;
  const priced = [];
  for (const line of doc.lines) {
    const key = keyOf(doc.warehouseId, line.productId);
    const result = consume(layers[key] || [], line.quantity, state.settings.costingMethod);
    layers[key] = result.layers;
    priced.push({
      ...line,
      unitCost: result.unitCost,
      amount: result.amount,
      consumed: result.consumed,
    });
  }

  for (const line of priced) {
    addMovement(state, {
      date: doc.date,
      type: 'waste',
      warehouseId: doc.warehouseId,
      productId: line.productId,
      quantity: -line.quantity,
      unitCost: line.unitCost,
      amount: line.amount,
      ref: doc.number,
      note: line.reason,
      consumed: line.consumed,
    });
  }

  doc.lines = priced;
  doc.status = 'confirmed';
  state.costingLocked = true;
  doc.confirmedAt = doc.date;
  doc.costingMethod = state.settings.costingMethod;
  doc.inventorySystem = state.settings.inventorySystem;
  return { doc };
}

/* ------------------------------------------------------------------ *
 * دستور ۳: برگشت از ضایعات
 * ------------------------------------------------------------------ */
function returnedQty(state, docId, lineKey) {
  return round2(state.returns
    .filter(r => r.docId === Number(docId))
    .flatMap(r => r.lines)
    .filter(l => l.lineKey === lineKey)
    .reduce((s, l) => s + l.quantity, 0));
}
function remainingQty(state, doc, lineKey) {
  const line = doc.lines.find(l => l.key === lineKey);
  return line ? round2(line.quantity - returnedQty(state, doc.id, lineKey)) : 0;
}
function derivedStatus(state, doc) {
  if (doc.status === 'draft') return { kind: 'draft', label: 'پیش نویس' };
  const total = round2(doc.lines.reduce((s, l) => s + l.quantity, 0));
  const remaining = round2(doc.lines.reduce((s, l) => s + remainingQty(state, doc, l.key), 0));
  if (remaining === 0) return { kind: 'returned', label: 'تماماً برگشت شده' };
  if (remaining < total) return { kind: 'partial', label: 'برگشت جزئی' };
  return { kind: 'confirmed', label: 'تأیید شده' };
}

function createReturn(state, input) {
  const doc = docOf(state, input.docId);
  if (!doc) throw new DomainError('سند اصلی یافت نشد.', 'NOT_FOUND');
  if (doc.status !== 'confirmed') throw new DomainError('فقط سند تأییدشده قابل برگشت است.');
  const date = validateDate(input.date);
  const reason = String(input.reason || '').trim();
  if (!reason) throw new DomainError('علت برگشت الزامی است.');
  if (!Array.isArray(input.lines) || !input.lines.length) throw new DomainError('مقدار برگشت را وارد کنید.');

  const requested = new Map();
  for (const raw of input.lines) {
    const lineKey = String(raw.lineKey);
    const line = doc.lines.find(l => l.key === lineKey);
    if (!line) throw new DomainError('ردیف انتخاب شده در سند اصلی وجود ندارد.');
    const quantity = round2(raw.quantity);
    if (!positive(quantity)) continue;
    requested.set(lineKey, round2((requested.get(lineKey) || 0) + quantity));
  }
  if (!requested.size) throw new DomainError('مقدار برگشت معتبری وارد نشده است.');

  // سقف برگشت: مجموع برگشت ها نمی تواند از مقدار اصلی همان ردیف بیشتر شود
  const lines = [];
  for (const [lineKey, quantity] of requested) {
    const source = doc.lines.find(l => l.key === lineKey);
    const remaining = remainingQty(state, doc, lineKey);
    if (quantity > remaining + 1e-9) {
      const product = productOf(state, source.productId);
      throw new DomainError(
        `مجموع برگشت کالای «${product?.name || ''}» نمی تواند از ${remaining} ${product?.unit || ''} (مانده قابل برگشت سند اصلی) بیشتر باشد.`,
        'RETURN_LIMIT'
      );
    }
    lines.push({
      lineKey,
      productId: source.productId,
      quantity,
      unitCost: source.unitCost, // بهای تاریخی همان سند
      amount: round2(quantity * source.unitCost),
      reason: source.reason,
    });
  }

  const reversal = {
    id: state.seq.return,
    number: `SRR-${pad(state.seq.return++, 5)}`,
    docId: doc.id,
    docNumber: doc.number,
    warehouseId: doc.warehouseId,
    date,
    reason,
    description: String(input.description || '').trim().slice(0, 300),
    user: String(input.user || 'کاربر انبار').slice(0, 80),
    lines,
    createdAt: date,
  };

  for (const line of lines) {
    // بازگشت به موجودی فروشگاه با همان بهای تاریخی، به صورت یک لایهٔ جدید
    addLayer(state, doc.warehouseId, line.productId, line.quantity, line.unitCost, date, 'برگشت ضایعات', reversal.number);
    addMovement(state, {
      date,
      type: 'waste-return',
      warehouseId: doc.warehouseId,
      productId: line.productId,
      quantity: line.quantity,
      unitCost: line.unitCost,
      amount: line.amount,
      ref: reversal.number,
      note: reason,
      sourceDoc: doc.number,
    });
  }

  state.returns.push(reversal);
  state.costingLocked = true;
  // سند اصلی دست نخورده باقی می ماند (فقط وضعیت نمایشی از روی برگشت ها محاسبه می شود)
  return { reversal };
}

/* ------------------------------------------------------------------ *
 * تنظیمات و گزارش ها
 * ------------------------------------------------------------------ */
function addReason(state, value) {
  const reason = typeof value === 'string' ? value.normalize('NFKC').trim().replace(/\s+/g, ' ') : '';
  if (!reason) throw new DomainError('نام علت الزامی است.');
  if (reason.length > 100) throw new DomainError('نام علت حداکثر ۱۰۰ نویسه است.');
  if (state.reasons.some(r => r.normalize('NFKC').trim().replace(/\s+/g, ' ').toLocaleLowerCase('fa') === reason.toLocaleLowerCase('fa'))) {
    throw new DomainError('این علت قبلاً تعریف شده است.', 'DUPLICATE_REASON');
  }
  state.reasons.push(reason);
  return reason;
}

function setSettings(state, patch) {
  if (patch.costingMethod && !COSTING_METHODS.includes(patch.costingMethod)) throw new DomainError('روش بهایابی معتبر نیست.');
  // لایه‌های موجودی اولیه قفل نمی‌کنند؛ نخستین گردش عملیاتی قفل دائمی می‌گذارد.
  // گردش‌های نسخه‌های قبلی پیش‌نمایش نیز نشانهٔ قفل هستند.
  if (patch.costingMethod && patch.costingMethod !== state.settings.costingMethod &&
      (state.costingLocked || state.movements.length > 0)) {
    throw new DomainError('پس از ثبت اولین گردش عملیاتی، تغییر روش بهایابی مجاز نیست.', 'COSTING_LOCKED');
  }
  if (patch.inventorySystem && !INVENTORY_SYSTEMS.includes(patch.inventorySystem)) throw new DomainError('روش نگهداری موجودی معتبر نیست.');
  state.settings = {
    costingMethod: patch.costingMethod || state.settings.costingMethod,
    inventorySystem: patch.inventorySystem || state.settings.inventorySystem,
  };
  return state.settings;
}

function netReport(state, filters = {}) {
  const f = {
    from: filters.from || '',
    to: filters.to || '',
    warehouseId: String(filters.warehouseId || ''),
    productId: String(filters.productId || ''),
    reason: String(filters.reason || ''),
    group: ['product', 'reason', 'warehouse', 'document', 'month'].includes(filters.group) ? filters.group : 'product',
  };
  const rows = [];
  for (const doc of state.docs) {
    if (doc.status !== 'confirmed') continue;
    if (f.warehouseId && doc.warehouseId !== f.warehouseId) continue;
    if (f.from && doc.date < f.from) continue;
    if (f.to && doc.date > f.to) continue;
    for (const line of doc.lines) {
      if (f.productId && line.productId !== f.productId) continue;
      if (f.reason && line.reason !== f.reason) continue;
      const returned = returnedQty(state, doc.id, line.key);
      const returnedValue = round2(returned * line.unitCost);
      rows.push({
        docId: doc.id,
        docNumber: doc.number,
        date: doc.date,
        warehouseId: doc.warehouseId,
        warehouseName: warehouseOf(state, doc.warehouseId)?.name || '—',
        lineKey: line.key,
        productId: line.productId,
        productName: productOf(state, line.productId)?.name || '—',
        unit: productOf(state, line.productId)?.unit || '',
        reason: line.reason,
        grossQty: line.quantity,
        unitCost: line.unitCost,
        grossValue: line.amount,
        returnedQty: returned,
        returnedValue,
        netQty: round2(line.quantity - returned),
        netValue: round2(line.amount - returnedValue),
      });
    }
  }
  const groupName = r => {
    switch (f.group) {
      case 'reason': return r.reason;
      case 'warehouse': return r.warehouseName;
      case 'document': return r.docNumber;
      case 'month': return r.date.slice(0, 7);
      default: return r.productName;
    }
  };
  const groups = new Map();
  for (const r of rows) {
    const name = groupName(r);
    if (!groups.has(name)) groups.set(name, { name, grossQty: 0, grossValue: 0, returnedQty: 0, returnedValue: 0, netQty: 0, netValue: 0, rows: 0 });
    const g = groups.get(name);
    g.grossQty = round2(g.grossQty + r.grossQty);
    g.grossValue = round2(g.grossValue + r.grossValue);
    g.returnedQty = round2(g.returnedQty + r.returnedQty);
    g.returnedValue = round2(g.returnedValue + r.returnedValue);
    g.netQty = round2(g.netQty + r.netQty);
    g.netValue = round2(g.netValue + r.netValue);
    g.rows++;
  }
  const total = (field) => round2(rows.reduce((s, r) => s + r[field], 0));
  return {
    filters: f,
    groupLabel: { product: 'کالا', reason: 'علت', warehouse: 'انبار', document: 'سند', month: 'ماه' }[f.group],
    rows,
    groups: [...groups.values()],
    totals: {
      grossQty: total('grossQty'),
      grossValue: total('grossValue'),
      returnedQty: total('returnedQty'),
      returnedValue: total('returnedValue'),
      netQty: total('netQty'),
      netValue: total('netValue'),
      rows: rows.length,
    },
  };
}

function erpAudit(state) {
  const changes = [];
  const keys = new Set([...Object.keys(state.erp.baseline), ...Object.keys(state.erp.stock)]);
  for (const key of keys) {
    if (round2(state.erp.baseline[key] || 0) !== round2(state.erp.stock[key] || 0)) {
      changes.push({ key, before: state.erp.baseline[key] || 0, after: state.erp.stock[key] || 0 });
    }
  }
  return { stockChanges: changes, voucherCount: state.erp.vouchers.length, unchanged: changes.length === 0 && state.erp.vouchers.length === 0 };
}

function assertErpUntouched(state) {
  const audit = erpAudit(state);
  if (!audit.unchanged) throw new Error('عدم تغییر موجودی/حسابداری ERP نقض شده است.');
  return audit;
}

/* نمای کامل برای کلاینت */
function clientState(state, reportFilters = {}) {
  const stock = [];
  for (const w of state.warehouses) {
    for (const p of state.products) {
      const layers = clone(state.layers[keyOf(w.id, p.id)] || []);
      const erpQty = state.erp.stock[keyOf(w.id, p.id)] || 0;
      stock.push({
        warehouseId: w.id,
        warehouseName: w.name,
        productId: p.id,
        productName: p.name,
        unit: p.unit,
        code: p.code,
        shopQty: round2(layers.reduce((s, l) => s + l.qty, 0)),
        shopValue: round2(layers.reduce((s, l) => s + l.qty * l.unitCost, 0)),
        layers,
        erpQty,
        erpBaselineQty: state.erp.baseline[keyOf(w.id, p.id)] || 0,
      });
    }
  }
  const docs = state.docs.map(d => ({
    ...clone(d),
    statusInfo: derivedStatus(state, d),
    totalQty: round2(d.lines.reduce((s, l) => s + l.quantity, 0)),
    totalAmount: d.status === 'confirmed' ? round2(d.lines.reduce((s, l) => s + l.amount, 0)) : null,
    returnedQty: round2(d.lines.reduce((s, l) => s + returnedQty(state, d.id, l.key), 0)),
    lines: d.lines.map(l => ({ ...clone(l), remaining: d.status === 'confirmed' ? remainingQty(state, d, l.key) : null })),
  })).sort((a, b) => b.id - a.id);
  const returns = state.returns.map(r => ({
    ...clone(r),
    totalQty: round2(r.lines.reduce((s, l) => s + l.quantity, 0)),
    totalAmount: round2(r.lines.reduce((s, l) => s + l.amount, 0)),
  })).sort((a, b) => b.id - a.id);
  const report = netReport(state, reportFilters);
  return {
    settings: { ...state.settings, costingLocked: Boolean(state.costingLocked || state.movements.length > 0) },
    accounts: ACCOUNTS,
    costingMethods: COSTING_METHODS,
    inventorySystems: INVENTORY_SYSTEMS,
    warehouses: state.warehouses,
    products: state.products,
    reasons: state.reasons,
    docs,
    returns,
    vouchers: [...state.vouchers].sort((a, b) => b.id - a.id),
    movements: [...state.movements].sort((a, b) => b.id - a.id),
    stock,
    erp: erpAudit(state),
    report,
    summary: {
      docs: state.docs.length,
      drafts: state.docs.filter(d => d.status === 'draft').length,
      confirmed: state.docs.filter(d => d.status === 'confirmed').length,
      returns: state.returns.length,
      vouchers: state.vouchers.length,
      grossValue: round2(state.docs.filter(d => d.status === 'confirmed').reduce((s, d) => s + d.lines.reduce((x, l) => x + l.amount, 0), 0)),
      returnedValue: round2(state.returns.reduce((s, r) => s + r.lines.reduce((x, l) => x + l.amount, 0), 0)),
      grossQty: round2(state.docs.filter(d => d.status === 'confirmed').reduce((s, d) => s + d.lines.reduce((x, l) => x + l.quantity, 0), 0)),
      returnedQty: round2(state.returns.reduce((s, r) => s + r.lines.reduce((x, l) => x + l.quantity, 0), 0)),
    },
  };
}

module.exports = {
  ACCOUNTS, COSTING_METHODS, INVENTORY_SYSTEMS, DomainError,
  createState, runExample, saveDraft, deleteDraft, quote, confirmDraft, createReturn,
  setSettings, addReason, netReport, clientState, stockQty, returnedQty, remainingQty, derivedStatus,
  erpAudit, assertErpUntouched, creditAccount, productOf, warehouseOf, round2, clone,
};
