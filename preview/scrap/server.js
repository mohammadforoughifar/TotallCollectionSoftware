'use strict';
/*
 * سرویس اجرایی ماژول «ضایعات فروشگاه» (بدون وابستگی خارجی).
 *   - REST API روی همان موتور دامنهٔ engine.js
 *   - ذخیره سازی در فایل JSON محلی (.data/state.json)
 *   - سرویس دهی فایل های ایستا از ریشهٔ مخزن (فونت ها و استایل های اصلی پروژه)
 * اجرا: node preview/scrap/server.js   →   http://0.0.0.0:3000
 */
const http = require('node:http');
const fs = require('node:fs');
const path = require('node:path');
const E = require('./engine.js');

const ROOT = path.resolve(__dirname, '../..');
const DATA_DIR = path.join(__dirname, '.data');
const DATA_FILE = path.join(DATA_DIR, 'state.json');
const PORT = Number(process.env.PORT || 3000);
const HOST = '0.0.0.0';

function loadState() {
  try {
    const parsed = JSON.parse(fs.readFileSync(DATA_FILE, 'utf8'));
    if (parsed && parsed.version === 1 && Array.isArray(parsed.docs) && parsed.erp && parsed.seq) return parsed;
  } catch { /* اولین اجرا یا فایل خراب */ }
  return E.createState('example');
}
let state = loadState();

function persist(next) {
  fs.mkdirSync(DATA_DIR, { recursive: true });
  const tmp = `${DATA_FILE}.tmp`;
  fs.writeFileSync(tmp, JSON.stringify(next, null, 2), 'utf8');
  fs.renameSync(tmp, DATA_FILE);
}

/** تراکنش اتمیک: دستور روی یک کپی اجرا می شود؛ خطا = هیچ تغییری ذخیره نمی شود. */
function transaction(fn) {
  const next = structuredClone(state);
  const result = fn(next);
  persist(next);
  state = next;
  return result;
}

const MIME = {
  '.html': 'text/html; charset=utf-8', '.js': 'text/javascript; charset=utf-8',
  '.css': 'text/css; charset=utf-8', '.json': 'application/json; charset=utf-8',
  '.woff2': 'font/woff2', '.woff': 'font/woff', '.ttf': 'font/ttf',
  '.png': 'image/png', '.jpg': 'image/jpeg', '.jpeg': 'image/jpeg',
  '.gif': 'image/gif', '.svg': 'image/svg+xml', '.ico': 'image/x-icon',
  '.pdf': 'application/pdf', '.map': 'application/json; charset=utf-8',
};

function sendJson(res, status, body) {
  const payload = JSON.stringify(body);
  res.writeHead(status, {
    'Content-Type': 'application/json; charset=utf-8',
    'Content-Length': Buffer.byteLength(payload),
    'Cache-Control': 'no-store',
    'Access-Control-Allow-Origin': '*',
  });
  res.end(payload);
}
const ok = (res, data) => sendJson(res, 200, data);
const fail = (res, err) => {
  const status = err instanceof E.DomainError ? (err.code === 'NOT_FOUND' ? 404 : 422) : 500;
  if (!(err instanceof E.DomainError)) console.error(err);
  sendJson(res, status, { error: { message: err.message || 'خطای سرور', code: err.code || 'SERVER_ERROR' } });
};

function readBody(req) {
  return new Promise((resolve, reject) => {
    let raw = '';
    req.on('data', chunk => {
      raw += chunk;
      if (raw.length > 1_000_000) { reject(new E.DomainError('حجم درخواست بیش از حد است.')); req.destroy(); }
    });
    req.on('end', () => {
      try { resolve(raw ? JSON.parse(raw) : {}); }
      catch { reject(new E.DomainError('بدنهٔ درخواست JSON معتبر نیست.')); }
    });
    req.on('error', reject);
  });
}

const filtersFrom = url => ({
  from: url.searchParams.get('from') || '',
  to: url.searchParams.get('to') || '',
  warehouseId: url.searchParams.get('warehouseId') || '',
  productId: url.searchParams.get('productId') || '',
  reason: url.searchParams.get('reason') || '',
  group: url.searchParams.get('group') || 'product',
});

async function handleApi(req, res, url) {
  const p = url.pathname;
  const method = req.method.toUpperCase();
  if (method === 'OPTIONS') return sendJson(res, 204, {});

  if (p === '/api/health' && method === 'GET') {
    return ok(res, { status: 'ok', module: 'shop-waste', version: 1, persisted: fs.existsSync(DATA_FILE) });
  }
  if (p === '/api/state' && method === 'GET') {
    return ok(res, E.clientState(state, filtersFrom(url)));
  }
  if (p === '/api/report' && method === 'GET') {
    return ok(res, E.netReport(state, filtersFrom(url)));
  }
  if (p === '/api/quote' && method === 'POST') {
    const body = await readBody(req);
    return ok(res, E.quote(state, body));
  }
  if (p === '/api/reasons' && method === 'POST') {
    const body = await readBody(req);
    const reason = transaction(s => E.addReason(s, body.reason));
    return ok(res, { reason, reasons: state.reasons });
  }
  if (p === '/api/settings' && method === 'POST') {
    // این سرویس پیش‌نمایش احراز هویت ندارد؛ تغییر تنظیم حساس را مجاز نکنید.
    return sendJson(res, 403, { error: { message: 'تغییر روش در این پیش‌نمایش فعال نیست.', code: 'FORBIDDEN' } });
  }
  if (p === '/api/docs' && method === 'POST') {
    const body = await readBody(req);
    const result = transaction(s => {
      const doc = E.saveDraft(s, body);
      if (body.confirm) return E.confirmDraft(s, doc.id);
      return { doc };
    });
    return ok(res, { ...result, state: E.clientState(state, filtersFrom(url)) });
  }
  let m = p.match(/^\/api\/docs\/(\d+)$/);
  if (m && method === 'PUT') {
    const body = await readBody(req);
    return ok(res, { doc: transaction(s => E.saveDraft(s, body, Number(m[1]))), state: E.clientState(state) });
  }
  if (m && method === 'DELETE') {
    return ok(res, { ...transaction(s => E.deleteDraft(s, Number(m[1]))), state: E.clientState(state) });
  }
  m = p.match(/^\/api\/docs\/(\d+)\/confirm$/);
  if (m && method === 'POST') {
    const result = transaction(s => E.confirmDraft(s, Number(m[1])));
    return ok(res, { ...result, state: E.clientState(state, filtersFrom(url)) });
  }
  if (p === '/api/returns' && method === 'POST') {
    const body = await readBody(req);
    const result = transaction(s => E.createReturn(s, body));
    return ok(res, { ...result, state: E.clientState(state, filtersFrom(url)) });
  }
  if (p === '/api/demo' && method === 'POST') {
    const body = await readBody(req);
    const mode = body.mode === 'clean' ? 'clean' : 'example';
    const fresh = E.createState(mode);
    transaction(s => Object.assign(s, structuredClone(fresh)));
    return ok(res, { mode, state: E.clientState(state, filtersFrom(url)) });
  }
  if (p === '/api/erp-audit' && method === 'GET') {
    return ok(res, E.erpAudit(state));
  }
  return sendJson(res, 404, { error: { message: 'مسیر API یافت نشد.', code: 'NOT_FOUND' } });
}

function serveStatic(req, res, pathname) {
  if (pathname === '/') {
    res.writeHead(302, { Location: '/preview/scrap/', 'Cache-Control': 'no-store' });
    return res.end();
  }
  let rel;
  try { rel = decodeURIComponent(pathname); }
  catch { return sendJson(res, 400, { error: { message: 'مسیر نامعتبر' } }); }
  const segments = rel.split('/').filter(Boolean);
  if (segments.some(s => s.startsWith('.') || s === '.git')) {
    return sendJson(res, 403, { error: { message: 'دسترسی مجاز نیست' } });
  }
  let full = path.resolve(ROOT, '.' + rel);
  if (full !== ROOT && !full.startsWith(ROOT + path.sep)) {
    return sendJson(res, 403, { error: { message: 'دسترسی مجاز نیست' } });
  }
  if (rel.endsWith('/')) full = path.join(full, 'index.html');
  // Only public preview assets and the bundled fonts are served; source code,
  // configuration and locally persisted data are not static web assets.
  const publicFiles = new Set(['index.html', 'app.js', 'style.css', 'invoice-print.css'].map(name => path.join(__dirname, name)));
  const fontsDir = path.join(ROOT, 'TotallCollectionSoftware/inventory/src/Inventory.Client/wwwroot/fonts') + path.sep;
  if (!publicFiles.has(full) && !(full.startsWith(fontsDir) && /\.(woff2?|ttf)$/i.test(full))) {
    return sendJson(res, 404, { error: { message: 'فایل یافت نشد' } });
  }
  fs.stat(full, (err, stat) => {
    if (err || !stat.isFile()) {
      res.writeHead(404, { 'Content-Type': 'text/plain; charset=utf-8' });
      return res.end('فایل یافت نشد');
    }
    const ext = path.extname(full).toLowerCase();
    res.writeHead(200, {
      'Content-Type': MIME[ext] || 'application/octet-stream',
      'Content-Length': stat.size,
      'Cache-Control': 'no-store',
    });
    if (req.method === 'HEAD') return res.end();
    fs.createReadStream(full).pipe(res);
  });
}

const server = http.createServer((req, res) => {
  res.setHeader('Access-Control-Allow-Origin', '*');
  res.setHeader('Access-Control-Allow-Methods', 'GET, POST, PUT, DELETE, OPTIONS');
  res.setHeader('Access-Control-Allow-Headers', 'Content-Type');
  const url = new URL(req.url, `http://${req.headers.host || 'localhost'}`);
  if (url.pathname.startsWith('/api/')) {
    handleApi(req, res, url).catch(err => fail(res, err));
    return;
  }
  if (!['GET', 'HEAD'].includes(req.method)) {
    return sendJson(res, 405, { error: { message: 'روش درخواست مجاز نیست' } });
  }
  serveStatic(req, res, url.pathname);
});

server.listen(PORT, HOST, () => {
  console.log(`ماژول ضایعات فروشگاه: http://${HOST}:${PORT}/  (state: ${DATA_FILE})`);
  console.log(`تست ها: node --test preview/scrap/engine.test.js`);
});
