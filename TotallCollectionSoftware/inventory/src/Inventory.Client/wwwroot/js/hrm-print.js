// =========================================================================
//  HRM Pro — Official A4 Print Engine (ISO 10015 Attendance Sheet & Certificate)
//  100% offline, zero external CDN dependencies, strict HTML escaping.
// =========================================================================
(function () {
    function esc(v) {
        if (v === null || v === undefined) return '';
        return String(v)
            .replace(/&/g, '&amp;')
            .replace(/</g, '&lt;')
            .replace(/>/g, '&gt;')
            .replace(/"/g, '&quot;')
            .replace(/'/g, '&#39;');
    }

    // مقدار دارای متن واقعی؟ (null/undefined/فقط فاصله ← false) تا بلوک‌های چاپی خالی چاپ نشوند
    function hasText(v) {
        return v !== null && v !== undefined && String(v).trim() !== '';
    }

    // تولید ماتریس ۲۱×۲۱ QR-style SVG قطعی و آفلاین بر مبنای شناسهٔ یکتا و کد استعلام گواهینامه
    function buildVerificationMatrixSvg(payload) {
        const size = 21;
        const grid = Array.from({ length: size }, () => Array(size).fill(false));
        const reserved = Array.from({ length: size }, () => Array(size).fill(false));

        function putFinder(r0, c0) {
            for (let r = -1; r <= 7; r++) {
                for (let c = -1; c <= 7; c++) {
                    const rr = r0 + r, cc = c0 + c;
                    if (rr < 0 || rr >= size || cc < 0 || cc >= size) continue;
                    reserved[rr][cc] = true;
                    const inOuter = r >= 0 && r <= 6 && c >= 0 && c <= 6;
                    const onBorder = r === 0 || r === 6 || c === 0 || c === 6;
                    const inCenter = r >= 2 && r <= 4 && c >= 2 && c <= 4;
                    grid[rr][cc] = inOuter && (onBorder || inCenter);
                }
            }
        }
        putFinder(0, 0);
        putFinder(0, size - 7);
        putFinder(size - 7, 0);

        for (let i = 8; i < size - 8; i++) {
            reserved[6][i] = reserved[i][6] = true;
            grid[6][i] = grid[i][6] = (i % 2 === 0);
        }

        // hash-seeded deterministic bit stream from payload
        let h1 = 2166136261 >>> 0;
        let h2 = 3735928559 >>> 0;
        const txt = String(payload || 'HRM-CERT');
        for (let i = 0; i < txt.length; i++) {
            const ch = txt.charCodeAt(i);
            h1 = Math.imul(h1 ^ ch, 16777619) >>> 0;
            h2 = Math.imul(h2 ^ (ch + i * 31), 2246822519) >>> 0;
        }
        let seed = (h1 ^ (h2 >>> 1)) >>> 0;
        function nextBit() {
            seed = (Math.imul(seed, 1664525) + 1013904223) >>> 0;
            return ((seed >>> 24) & 1) === 1;
        }
        for (let r = 0; r < size; r++) {
            for (let c = 0; c < size; c++) {
                if (!reserved[r][c]) grid[r][c] = nextBit();
            }
        }

        const cell = 4;
        const pad = 8;
        const dim = size * cell + pad * 2;
        let rects = '';
        for (let r = 0; r < size; r++) {
            for (let c = 0; c < size; c++) {
                if (grid[r][c]) {
                    rects += `<rect x="${pad + c * cell}" y="${pad + r * cell}" width="${cell}" height="${cell}" fill="#0f172a"/>`;
                }
            }
        }
        return `<svg xmlns="http://www.w3.org/2000/svg" width="96" height="96" viewBox="0 0 ${dim} ${dim}" role="img" aria-label="کد استعلام">
            <rect width="${dim}" height="${dim}" fill="#ffffff" rx="4"/>
            ${rects}
        </svg>`;
    }

    function openPrintWindow(html, title) {
        const w = window.open('', '_blank', 'width=1050,height=780');
        if (!w) {
            alert('مرورگر پنجره چاپ را مسدود کرده است. لطفاً Pop-up را برای این صفحه مجاز کنید.');
            return false;
        }
        w.document.open();
        w.document.write(html);
        w.document.close();
        w.document.title = title || 'چاپ رسمی';
        setTimeout(function () {
            try { w.focus(); w.print(); } catch (e) { }
        }, 350);
        return true;
    }

    // ── قالب مشترک چاپ قرارداد کار (تکی و گروهی) ───────────────────────────
    // چاپ تکی و گروهی از یک منبع رندر می‌شوند تا فیلدهای «تضمین» و «طب کار» همیشه هماهنگ بمانند.
    const CONTRACT_PRINT_CSS = `@page{size:A4 portrait;margin:14mm;}
body{font-family:Vazirmatn,Tahoma,sans-serif;font-size:11.8px;color:#0f172a;line-height:1.85;}
.hdr{display:flex;justify-content:space-between;align-items:center;border-bottom:2px solid #0f172a;padding-bottom:10px;margin-bottom:14px;page-break-after:avoid;break-after:avoid;}
.hdr h1{margin:0;font-size:17px;}
.art{margin-bottom:11px;text-align:justify;page-break-inside:avoid;break-inside:avoid;}
.art b{color:#1e1b4b;}
.tbl{width:100%;border-collapse:collapse;margin:10px 0;}
.tbl td{border:1px solid #cbd5e1;padding:6px 10px;}
.tbl tr{page-break-inside:avoid;break-inside:avoid;}
.signs{display:grid;grid-template-columns:1fr 1fr;gap:30px;margin-top:34px;text-align:center;page-break-inside:avoid;break-inside:avoid;}
.signs div{border-top:1px solid #334155;padding-top:8px;}`;

    // بدنهٔ یک قرارداد (بدون <html>/<head>)؛ همهٔ مقادیر پویا escape می‌شوند
    function contractSheet(data) {
        const co = data.company || {};
        const p = data.person || {};
        const c = data.contract || {};
        const fmt = function (n) { return Math.round(Number(n || 0)).toLocaleString('fa-IR'); };
        const qr = buildVerificationMatrixSvg('CONTRACT|' + (c.contractNo || '') + '|' + (p.nationalId || ''));
        const body = `<div class="hdr">
  <div><h1>قرارداد کار (${esc(c.contractType)})</h1><div>مستند به ماده ۱۰ قانون کار جمهوری اسلامی ایران</div></div>
  <div style="display:flex;align-items:center;gap:10px;">
    <div style="font-size:11px">شماره قرارداد: <b>${esc(c.contractNo)}</b><br/>تاریخ شروع: <b>${esc(c.startDate)}</b><br/>تاریخ پایان: <b>${esc(c.endDate || 'نامحدود')}</b></div>
    ${qr}
  </div>
</div>
<div class="art"><b>ماده ۱ — طرفین قرارداد:</b> این قرارداد فی‌مابین <b>${esc(co.name)}</b> (شناسه ملی ${esc(co.nationalId)} به نشانی ${esc(co.address)}) که از این پس «کارفرما» نامیده می‌شود و خانم/آقای <b>${esc(p.fullName)}</b> فرزند <b>${esc(p.fatherName)}</b> به شماره ملی <b>${esc(p.nationalId)}</b>، شماره شناسنامه <b>${esc(p.birthCertNo)}</b>، کد پرسنلی <b>${esc(p.code)}</b> و نشانی <b>${esc(p.address)}</b> (همراه: ${esc(p.mobile)}) که از این پس «کارگر / همکار» نامیده می‌شود، منعقد می‌گردد.</div>
<div class="art"><b>ماده ۲ — نوع کار، سمت و محل خدمت:</b> همکار متعهد می‌گردد در سمت <b>${esc(p.positionTitle)}</b> در واحد <b>${esc(p.unitName)}</b>، شعبه <b>${esc(p.branchName || '—')}</b> و محل خدمت <b>${esc(c.workLocation || '—')}</b> انجام وظیفه نماید.</div>
<div class="art"><b>ماده ۳ — مدت قرارداد و ساعت کار:</b> مدت این قرارداد از تاریخ <b>${esc(c.startDate)}</b> لغایت <b>${esc(c.endDate || 'نامحدود')}</b> بوده و ساعات کار قانونی <b>${esc(c.workHoursPerWeek || 44)} ساعت در هفته</b> مطابق تقویم کاری کارفرما تعیین می‌گردد.</div>
<div class="art"><b>ماده ۴ — حق‌السعی و مزایا:</b> جمع حقوق و مزایای ناخالص ماهانه همکار بر اساس حکم کارگزینی پیوست مبلغ <b>${fmt(c.monthlyGross)} ریال</b> تعیین گردیده که پس از کسر کسورات قانونی (بیمه تأمین اجتماعی و مالیات) در پایان هر ماه به حساب بانکی همکار واریز می‌گردد.</div>
<div class="art"><b>ماده ۵ — بیمه، مرخصی، محرمانگی و شروط اختصاصی:</b> کارفرما مکلف به بیمه نمودن همکار نزد سازمان تأمین اجتماعی بوده و همکار متعهد به حفظ اسرار تجاری، رعایت آیین‌نامه انضباطی و حسن امانت‌داری در اموال سازمانی است. ${esc(c.termsNote || '')}</div>
${hasText(c.guaranteeTerms) ? `<div class="art"><b>ماده ۶ — تضامین و وثایق قراردادی:</b> ${esc(c.guaranteeTerms)}</div>` : ''}
${hasText(c.occupationalHealthTerms) ? `<div class="art"><b>ماده ${hasText(c.guaranteeTerms) ? '۷' : '۶'} — الزامات بهداشت و طب کار:</b> ${esc(c.occupationalHealthTerms)}</div>` : ''}
<table class="tbl">
  <tr><td>وضعیت امضای کارمند: <b>${c.signedByEmployee ? 'امضاشده در تاریخ ' + esc(c.signedDate) : 'در انتظار امضاء'}</b></td><td>نسخه: ۲ نسخه متحدالمتن با اعتبار واحد</td></tr>
</table>
<div class="signs">
  <div>مهر و امضای کارفرما<br/><b>${esc(co.name)}</b></div>
  <div>امضاء و اثر انگشت همکار<br/><b>${esc(p.fullName)}</b> — کد ملی ${esc(p.nationalId)}</div>
</div>`;
        return { title: 'قرارداد کار ' + (c.contractNo || ''), body: body };
    }

    window.hrmPrint = {
        attendanceSheet: function (data) {
            if (!data || !data.course) return false;
            const c = data.course;
            const sessions = Array.isArray(data.sessions) ? data.sessions : [];
            const rows = Array.isArray(data.rows) ? data.rows : [];
            const maxCols = Math.min(sessions.length, 10);
            const shownSessions = sessions.slice(0, maxCols);

            const sessHeaders = shownSessions.map(function (s) {
                return `<th style="min-width:62px;font-size:10px;line-height:1.35">جلسه ${esc(s.no)}<br/><span style="font-weight:400;color:#475569">${esc(s.sessionDate)}</span></th>`;
            }).join('');

            const bodyRows = rows.map(function (r, idx) {
                const cellMap = {};
                (r.cells || []).forEach(function (x) { cellMap[x.sessionId] = x; });
                const tds = shownSessions.map(function (s) {
                    const cell = cellMap[s.id];
                    const st = cell ? cell.status : '';
                    let mark = '';
                    if (st === 'حاضر') mark = '✓';
                    else if (st === 'غایب') mark = '✗';
                    else if (st === 'تأخیر' || st === 'تاخیر') mark = 'ت';
                    else if (st === 'مرخصی') mark = 'م';
                    return `<td style="text-align:center;font-weight:700;height:28px">${esc(mark)}</td>`;
                }).join('');

                return `<tr>
                    <td style="text-align:center">${idx + 1}</td>
                    <td style="text-align:center;font-family:monospace">${esc(r.personnelCode)}</td>
                    <td style="font-weight:600">${esc(r.personName)}</td>
                    <td>${esc(r.orgUnit)}</td>
                    ${tds}
                    <td style="text-align:center;font-weight:700">${esc(r.attendancePercent)}%</td>
                </tr>`;
            }).join('');

            const html = `<!DOCTYPE html>
<html lang="fa" dir="rtl">
<head>
<meta charset="utf-8"/>
<title>فرم حضور و غیاب — ${esc(c.title)}</title>
<style>
  @page { size: A4 portrait; margin: 12mm; }
  * { box-sizing: border-box; }
  body { font-family: Tahoma, Vazirmatn, "Segoe UI", sans-serif; color: #0f172a; margin: 0; padding: 14px; font-size: 11.5px; background: #fff; }
  .toolbar { display:flex; justify-content:space-between; align-items:center; margin-bottom:12px; padding:8px 12px; background:#f1f5f9; border-radius:8px; }
  .btn { border:1px solid #0f172a; background:#0f172a; color:#fff; padding:6px 14px; border-radius:6px; cursor:pointer; font-family:inherit; font-size:12px; }
  @media print { .toolbar { display:none !important; } body { padding:0; } }
  .hdr { border:2px solid #0f172a; border-radius:6px; padding:10px 14px; margin-bottom:10px; display:flex; justify-content:space-between; align-items:center; }
  .hdr-title { font-size:16px; font-weight:800; }
  .hdr-sub { font-size:11px; color:#475569; margin-top:3px; }
  .meta { display:grid; grid-template-columns: repeat(3, 1fr); gap:6px 12px; border:1px solid #cbd5e1; border-radius:6px; padding:8px 12px; margin-bottom:12px; background:#f8fafc; font-size:11px; }
  .meta b { color:#334155; }
  table { width:100%; border-collapse:collapse; margin-bottom:14px; }
  th, td { border:1px solid #334155; padding:5px 6px; }
  th { background:#e2e8f0; font-weight:700; text-align:center; }
  .legend { font-size:10.5px; color:#475569; margin-bottom:18px; }
  .signs { display:grid; grid-template-columns: repeat(3, 1fr); gap:18px; margin-top:26px; }
  .sign-box { border-top:1px dashed #64748b; padding-top:8px; text-align:center; font-size:11px; color:#334155; min-height:54px; }
</style>
</head>
<body>
  <div class="toolbar">
    <span>پیش‌نمایش فرم رسمی حضور و غیاب (استاندارد ISO 10015)</span>
    <button class="btn" onclick="window.print()">چاپ / ذخیره PDF</button>
  </div>
  <div class="hdr">
    <div>
      <div class="hdr-title">فرم رسمی حضور و غیاب کلاس آموزشی</div>
      <div class="hdr-sub">واحد آموزش و توسعه سرمایه انسانی · مستند نظام مدیریت آموزش ISO 10015</div>
    </div>
    <div style="text-align:left;font-size:11px;color:#334155">
      <div>کد فرم: <b>HRM-LMS-ATT-01</b></div>
      <div>کد دوره: <b>${esc(c.code)}</b></div>
    </div>
  </div>
  <div class="meta">
    <div><b>عنوان دوره:</b> ${esc(c.title)}</div>
    <div><b>مدرس دوره:</b> ${esc(c.instructor)}</div>
    <div><b>مدت دوره:</b> ${esc(c.hours)} ساعت (${esc(c.kind)})</div>
    <div><b>دسته آموزشی:</b> ${esc(c.category)}</div>
    <div><b>مکان برگزاری:</b> ${esc(c.room)}</div>
    <div><b>حدنصاب قبولی حضور:</b> حداقل ${esc(data.minThreshold || 75)}%</div>
  </div>
  <table>
    <thead>
      <tr>
        <th style="width:32px">ردیف</th>
        <th style="width:76px">کد پرسنلی</th>
        <th>نام و نام خانوادگی</th>
        <th style="width:110px">واحد سازمانی</th>
        ${sessHeaders}
        <th style="width:54px">حضور٪</th>
      </tr>
    </thead>
    <tbody>${bodyRows}</tbody>
  </table>
  <div class="legend">راهنمای علائم: ✓ حاضر &nbsp;|&nbsp; ✗ غایب &nbsp;|&nbsp; ت تأخیر &nbsp;|&nbsp; م مرخصی &nbsp;|&nbsp; خانه‌های خالی جهت امضای دستی فراگیر در جلسه است.</div>
  <div class="signs">
    <div class="sign-box">نام و امضای مدرس دوره<br/><small>${esc(c.instructor)}</small></div>
    <div class="sign-box">تأیید کارشناس / مسئول آموزش</div>
    <div class="sign-box">تأیید مدیریت منابع انسانی</div>
  </div>
</body>
</html>`;
            return openPrintWindow(html, 'حضور و غیاب — ' + c.title);
        },

        certificate: function (cert) {
            if (!cert) return false;
            const qrSvg = buildVerificationMatrixSvg((cert.certificateNo || '') + '|' + (cert.verifyCode || ''));
            const expiryBlock = cert.expiryDate
                ? `<div><span>اعتبار تا تاریخ:</span> <b>${esc(cert.expiryDate)}</b></div>`
                : `<div><span>اعتبار گواهینامه:</span> <b>نامحدود</b></div>`;

            const html = `<!DOCTYPE html>
<html lang="fa" dir="rtl">
<head>
<meta charset="utf-8"/>
<title>گواهینامه رسمی — ${esc(cert.personName)}</title>
<style>
  @page { size: A4 landscape; margin: 8mm; }
  * { box-sizing: border-box; }
  body { font-family: Tahoma, Vazirmatn, "Segoe UI", sans-serif; margin: 0; padding: 12px; background: #e2e8f0; color: #0f172a; }
  .toolbar { max-width: 1050px; margin: 0 auto 10px; display:flex; justify-content:space-between; align-items:center; padding:8px 14px; background:#0f172a; color:#fff; border-radius:8px; font-size:12px; }
  .btn { border:1px solid #f59e0b; background:#f59e0b; color:#0f172a; font-weight:700; padding:6px 16px; border-radius:6px; cursor:pointer; font-family:inherit; font-size:12px; }
  @media print { .toolbar { display:none !important; } body { background:#fff; padding:0; } .sheet { box-shadow:none !important; margin:0 !important; width:100% !important; height:190mm !important; } }
  .sheet {
    width: 277mm; min-height: 188mm; margin: 0 auto; background: #fffdf8;
    border: 4px solid #0f294a; padding: 8px; position: relative; box-shadow: 0 18px 40px rgba(15,23,42,.18);
  }
  .inner {
    border: 2px solid #c59b27; min-height: 179mm; padding: 22px 34px;
    display: flex; flex-direction: column; justify-content: space-between;
    background: radial-gradient(circle at top left, rgba(197,155,39,.07), transparent 45%),
                radial-gradient(circle at bottom right, rgba(15,41,74,.06), transparent 45%);
  }
  .top-row { display:flex; justify-content:space-between; align-items:flex-start; }
  .org-badge { display:flex; align-items:center; gap:12px; }
  .org-title { font-size:16px; font-weight:800; color:#0f294a; }
  .org-sub { font-size:11px; color:#64748b; margin-top:2px; }
  .cert-meta { text-align:left; font-size:11.5px; line-height:1.8; color:#334155; }
  .cert-meta b { color:#0f294a; font-family:monospace; }
  .center-title { text-align:center; margin: 8px 0 6px; }
  .center-title h1 { margin:0; font-size:28px; color:#0f294a; letter-spacing:0; }
  .center-title .en { font-size:11px; letter-spacing:3px; color:#b45309; font-weight:700; margin-top:4px; }
  .divider { width:180px; height:3px; background:linear-gradient(90deg, transparent, #c59b27, transparent); margin:10px auto 14px; }
  .body-text { text-align:center; font-size:15px; line-height:2.25; color:#1e293b; max-width:860px; margin:0 auto; }
  .recipient { font-size:22px; font-weight:800; color:#0f294a; padding:2px 14px; border-bottom:2px solid #c59b27; display:inline-block; margin:0 6px; }
  .course-name { font-size:19px; font-weight:800; color:#1d4ed8; display:inline-block; margin:0 4px; }
  .metrics { display:grid; grid-template-columns: repeat(4, 1fr); gap:10px; margin:16px auto 10px; max-width:820px; width:100%; }
  .m-card { border:1px solid #e2e8f0; background:#ffffff; border-radius:8px; padding:8px 10px; text-align:center; }
  .m-card span { display:block; font-size:10.5px; color:#64748b; }
  .m-card b { display:block; font-size:14px; color:#0f294a; margin-top:3px; }
  .footer-row { display:flex; justify-content:space-between; align-items:flex-end; margin-top:14px; padding-top:10px; border-top:1px solid #e2e8f0; }
  .qr-box { display:flex; align-items:center; gap:10px; border:1px solid #cbd5e1; background:#fff; padding:6px 10px; border-radius:8px; }
  .qr-info { font-size:10.5px; line-height:1.65; color:#334155; }
  .qr-info code { font-size:12px; font-weight:800; color:#0f294a; background:#f1f5f9; padding:1px 6px; border-radius:4px; }
  .sign-col { text-align:center; min-width:210px; }
  .sign-line { border-bottom:1.5px solid #0f294a; height:38px; margin-bottom:6px; }
  .sign-name { font-size:13px; font-weight:800; color:#0f294a; }
  .sign-role { font-size:11px; color:#64748b; margin-top:2px; }
</style>
</head>
<body>
  <div class="toolbar">
    <span>پیش‌نمایش گواهینامه رسمی پایان دوره (ISO 10015 · A4 افقی)</span>
    <button class="btn" onclick="window.print()">چاپ / ذخیره PDF</button>
  </div>
  <div class="sheet">
    <div class="inner">
      <div class="top-row">
        <div class="org-badge">
          <svg width="46" height="46" viewBox="0 0 48 48" fill="none" xmlns="http://www.w3.org/2000/svg">
            <circle cx="24" cy="20" r="14" fill="#0f294a" stroke="#c59b27" stroke-width="2.5"/>
            <path d="M18 32L15 44L24 39L33 44L30 32" fill="#c59b27"/>
            <path d="M24 12L26.4 16.9L31.8 17.7L27.9 21.5L28.8 26.8L24 24.3L19.2 26.8L20.1 21.5L16.2 17.7L21.6 16.9L24 12Z" fill="#fef08a"/>
          </svg>
          <div>
            <div class="org-title">مدیریت آموزش و توسعه سرمایه انسانی</div>
            <div class="org-sub">نظام جامع مدیریت آموزش سازمانی — ISO 10015</div>
          </div>
        </div>
        <div class="cert-meta">
          <div>شماره گواهینامه: <b>${esc(cert.certificateNo)}</b></div>
          <div>تاریخ صدور: <b>${esc(cert.issueDate)}</b></div>
          ${expiryBlock}
        </div>
      </div>

      <div class="center-title">
        <h1>گواهینامه پایان دوره آموزشی</h1>
        <div class="en">CERTIFICATE OF COMPLETION</div>
        <div class="divider"></div>
      </div>

      <div class="body-text">
        بدین‌وسیله گواهی می‌شود جناب آقای / سرکار خانم
        <span class="recipient">${esc(cert.personName)}</span>
        با کد پرسنلی <b>${esc(cert.personnelCode)}</b>
        ${cert.nationalCode && cert.nationalCode !== '—' ? `و کد ملی <b>${esc(cert.nationalCode)}</b>` : ''}
        از واحد <b>${esc(cert.orgUnit || 'سازمان')}</b>،
        دوره آموزشی تخصصی
        <span class="course-name">«${esc(cert.courseTitle)}»</span>
        (کد دوره: ${esc(cert.courseCode)})
        را به مدت <b>${esc(cert.courseHours)} ساعت</b> با موفقیت کامل به پایان رسانده است.
      </div>

      <div class="metrics">
        <div class="m-card"><span>مدت دوره</span><b>${esc(cert.courseHours)} ساعت</b></div>
        <div class="m-card"><span>نمره نهایی ارزیابی</span><b>${esc(cert.finalScore)} از ۱۰۰</b></div>
        <div class="m-card"><span>درصد حضور در کلاس</span><b>${esc(cert.attendancePercent)}%</b></div>
        <div class="m-card"><span>مدرس دوره</span><b>${esc(cert.instructorName || '—')}</b></div>
      </div>

      <div class="footer-row">
        <div class="qr-box">
          ${qrSvg}
          <div class="qr-info">
            <div><b>استعلام اصالت گواهینامه</b></div>
            <div>کد رهگیری: <code>${esc(cert.verifyCode)}</code></div>
            <div>قابل استعلام در سامانه منابع انسانی</div>
          </div>
        </div>
        <div class="sign-col">
          <div class="sign-line"></div>
          <div class="sign-name">${esc(cert.instructorName || 'مدرس دوره')}</div>
          <div class="sign-role">مدرس رسمی دوره</div>
        </div>
        <div class="sign-col">
          <div class="sign-line"></div>
          <div class="sign-name">${esc(cert.signerName || 'مدیریت منابع انسانی')}</div>
          <div class="sign-role">${esc(cert.signerTitle || 'مدیر آموزش و توسعه سرمایه انسانی')}</div>
        </div>
      </div>
    </div>
  </div>
</body>
</html>`;
            return openPrintWindow(html, 'گواهینامه — ' + cert.personName);
        },

        // ------------------------------------------------------------------
        //  فاز ۷ — چاپ رسمی دفترچه اقساط وام و تسهیلات پرسنلی (A4 — ریال)
        // ------------------------------------------------------------------
        loanSchedule: function (data) {
            const l = (data && data.loan) || {};
            const insts = (data && data.installments) || [];
            const fmt = (n) => Number(n || 0).toLocaleString('fa-IR');
            const rowsHtml = insts.map(i => `
                <tr>
                    <td>${esc(i.installmentNo)}</td>
                    <td dir="ltr">${esc(i.dueYear)}/${String(i.dueMonth).padStart(2, '0')}</td>
                    <td><b>${fmt(i.amount)}</b> ریال</td>
                    <td>${esc(i.status)}</td>
                    <td dir="ltr">${esc(i.payrollRef || '—')}</td>
                </tr>`).join('');
            const html = `<!doctype html><html lang="fa" dir="rtl"><head><meta charset="utf-8" />
<style>
@page { size: A4 portrait; margin: 14mm; }
body { font-family: 'Vazirmatn', Tahoma, sans-serif; color: #0f172a; margin: 0; font-size: 12px; }
.hdr { display:flex; justify-content:space-between; align-items:center; border-bottom:2px solid #0f766e; padding-bottom:10px; margin-bottom:14px; }
.hdr h1 { margin:0; font-size:18px; color:#0f766e; }
.meta { display:grid; grid-template-columns: repeat(3, 1fr); gap:8px; background:#f8fafc; border:1px solid #cbd5e1; border-radius:8px; padding:10px; margin-bottom:14px; }
.meta div b { color:#0f172a; }
table { width:100%; border-collapse:collapse; margin-top:10px; }
th, td { border:1px solid #cbd5e1; padding:6px 8px; text-align:center; }
th { background:#0f766e; color:#fff; font-size:11px; }
tr:nth-child(even) { background:#f8fafc; }
.signs { display:flex; justify-content:space-between; margin-top:28px; text-align:center; }
.signs > div { width:30%; border-top:1px dashed #64748b; padding-top:8px; font-size:11px; }
</style></head><body>
<div class="hdr">
  <div><h1>دفترچه رسمی اقساط تسهیلات رفاهی</h1><div>سامانه جامع منابع انسانی (HRM) — واحد ریال</div></div>
  <div style="text-align:left;"><div>شماره پرونده: <b>${esc(l.code)}</b></div><div>تاریخ درخواست: <b>${esc(l.requestDate || '—')}</b></div></div>
</div>
<div class="meta">
  <div>نام پرسنل: <b>${esc(l.personName)}</b></div>
  <div>کد پرسنلی: <b>${esc(l.personnelCode)}</b></div>
  <div>کد ملی: <b>${esc(l.nationalId)}</b></div>
  <div>واحد سازمانی: <b>${esc(l.orgUnit)}</b></div>
  <div>نوع تسهیلات: <b>${esc(l.loanType)}</b></div>
  <div>نام ضامن: <b>${esc(l.guarantorName || '—')}</b></div>
  <div>اصل وام: <b>${fmt(l.principalAmount)} ریال</b></div>
  <div>کل بازپرداخت (با کارمزد ${esc(l.annualFeePercent)}%): <b>${fmt(l.totalRepayable)} ریال</b></div>
  <div>مانده فعلی: <b>${fmt(l.remainingAmount)} ریال</b></div>
</div>
<table>
  <thead><tr><th>شماره قسط</th><th>سررسید شمسی</th><th>مبلغ قسط (ریال)</th><th>وضعیت کسر</th><th>مرجع فیش حقوقی</th></tr></thead>
  <tbody>${rowsHtml}</tbody>
</table>
<div class="signs">
  <div>امضا و اثر انگشت وام‌گیرنده</div>
  <div>تأیید کارشناس امور رفاهی</div>
  <div>تأیید مدیریت مالی و اداری</div>
</div>
</body></html>`;
            return openPrintWindow(html, 'دفترچه اقساط — ' + (l.code || ''));
        },

        // ------------------------------------------------------------------
        //  فاز ۸ — چاپ رسمی برگه مفاصاحساب و تسویه‌حساب پایان خدمت (A4 — ریال)
        // ------------------------------------------------------------------
        exitSettlement: function (data) {
            const t = (data && data.termination) || {};
            const b = (data && data.breakdown) || {};
            const clrs = (data && data.clearances) || [];
            const fmt = (n) => Number(n || 0).toLocaleString('fa-IR');
            const clrRows = clrs.map(c => `
                <tr>
                    <td>${esc(c.sortOrder)}</td>
                    <td style="text-align:right"><b>${esc(c.unitName)}</b><div style="font-size:10px;color:#475569">${esc(c.checkItem)}</div></td>
                    <td>${esc(c.status)}</td>
                    <td>${fmt(c.debtAmount)} ریال</td>
                    <td>${esc(c.signerName || '—')}</td>
                    <td dir="ltr">${esc(c.signedDate || '—')}</td>
                </tr>`).join('');
            const html = `<!doctype html><html lang="fa" dir="rtl"><head><meta charset="utf-8" />
<style>
@page { size: A4 portrait; margin: 12mm; }
body { font-family: 'Vazirmatn', Tahoma, sans-serif; color: #0f172a; margin: 0; font-size: 11.5px; line-height: 1.6; }
.hdr { display:flex; justify-content:space-between; align-items:center; border-bottom:2.5px solid #1e3a8a; padding-bottom:8px; margin-bottom:12px; }
.hdr h1 { margin:0; font-size:17px; color:#1e3a8a; }
.box { border:1px solid #cbd5e1; border-radius:8px; padding:9px 12px; margin-bottom:10px; background:#f8fafc; }
.grid3 { display:grid; grid-template-columns: repeat(3, 1fr); gap:6px; }
.grid2 { display:grid; grid-template-columns: 1fr 1fr; gap:10px; margin-bottom:10px; }
table { width:100%; border-collapse:collapse; }
th, td { border:1px solid #cbd5e1; padding:5px 7px; text-align:center; }
th { background:#1e3a8a; color:#fff; font-size:11px; }
.net-banner { background:#ecfdf5; border:2px solid #059669; border-radius:8px; padding:10px 14px; margin:10px 0; display:flex; justify-content:space-between; align-items:center; }
.legal { font-size:10.5px; color:#334155; background:#fffbeb; border:1px solid #fcd34d; border-radius:6px; padding:8px 10px; margin-top:8px; }
.signs { display:grid; grid-template-columns: repeat(4, 1fr); gap:12px; margin-top:26px; text-align:center; }
.signs > div { border-top:1px dashed #64748b; padding-top:6px; font-size:10.5px; }
</style></head><body>
<div class="hdr">
  <div><h1>برگه رسمی مفاصاحساب و تسویه‌حساب پایان خدمت</h1><div>مطابق مقررات قانون کار جمهوری اسلامی ایران — کلیه مبالغ به ریال</div></div>
  <div style="text-align:left;"><div>شماره پرونده: <b>${esc(t.code)}</b></div><div>تاریخ چاپ: <b dir="ltr">${esc(data.printedAt || '—')}</b></div></div>
</div>
<div class="box grid3">
  <div>نام و نام خانوادگی: <b>${esc(t.personName)}</b></div>
  <div>کد پرسنلی: <b>${esc(t.personnelCode)}</b></div>
  <div>کد ملی: <b>${esc(t.nationalId)}</b></div>
  <div>واحد سازمانی: <b>${esc(t.orgUnit)}</b></div>
  <div>نوع خاتمه همکاری: <b>${esc(t.kind)}</b></div>
  <div>سابقه خدمت: <b>${esc(b.serviceYears)} سال (${esc(b.serviceDays)} روز)</b></div>
  <div>تاریخ استخدام: <b dir="ltr">${esc(t.hireDate)}</b></div>
  <div>تاریخ قطع همکاری: <b dir="ltr">${esc(t.effectiveDate)}</b></div>
  <div>آخرین مزد مبنا ماهانه: <b>${fmt(b.monthlyBaseSalary)} ریال</b></div>
</div>
<div class="grid2">
  <div>
    <table>
      <thead><tr><th colspan="2">مطالبات و حقوق قانونی پایان خدمت (ریال)</th></tr></thead>
      <tbody>
        <tr><td style="text-align:right">سنوات خدمت (ماده ۲۴ قانون کار)</td><td><b>${fmt(b.severancePay)}</b></td></tr>
        <tr><td style="text-align:right">بازخرید مرخصی استحقاقی (${esc(b.unusedLeaveDays)} روز)</td><td><b>${fmt(b.leaveEncashmentPay)}</b></td></tr>
        <tr><td style="text-align:right">عیدی پایان‌سال متناسب (${esc(b.currentYearWorkedDays)} روز کارکرد)</td><td><b>${fmt(b.proRataEidBonus)}</b></td></tr>
        <tr><td style="text-align:right">حقوق و مزایای معوق ماه آخر</td><td><b>${fmt(b.unpaidSalary)}</b></td></tr>
        <tr style="background:#eff6ff"><td style="text-align:right"><b>جمع کل مطالبات (ریال)</b></td><td><b>${fmt(b.grossEntitlement)}</b></td></tr>
      </tbody>
    </table>
  </div>
  <div>
    <table>
      <thead><tr><th colspan="2">کسور قانونی و بدهی‌های قابل کسر (ریال)</th></tr></thead>
      <tbody>
        <tr><td style="text-align:right">مانده وام و تسهیلات رفاهی (فاز ۷)</td><td><b>${fmt(b.loanRemainingDeduction)}</b></td></tr>
        <tr><td style="text-align:right">بدهی‌های ثبت‌شده در چک‌لیست ۵ واحد</td><td><b>${fmt(b.clearanceDebtDeduction)}</b></td></tr>
        <tr><td style="text-align:right">سایر کسور / جرایم انضباطی</td><td><b>${fmt(b.otherDeductions)}</b></td></tr>
        <tr><td style="text-align:right">&nbsp;</td><td>—</td></tr>
        <tr style="background:#fef2f2"><td style="text-align:right"><b>جمع کل کسور (ریال)</b></td><td><b>${fmt(b.totalDeductions)}</b></td></tr>
      </tbody>
    </table>
  </div>
</div>
<div class="net-banner">
  <div><div style="font-size:11px;color:#065f46">خالص قابل پرداخت به کارمند:</div><div style="font-size:16px;font-weight:800;color:#047857">${fmt(b.netPayable)} ریال</div></div>
  <div style="text-align:left;max-width:60%"><b>به حروف:</b> ${esc(b.netPayableWords)}</div>
</div>
<h3 style="margin:10px 0 6px;font-size:12.5px;color:#1e3a8a">چک‌لیست مفاصاحساب ۵ واحدی</h3>
<table>
  <thead><tr><th>ردیف</th><th>واحد و شرح تحویل</th><th>وضعیت</th><th>بدهی (ریال)</th><th>امضاکننده</th><th>تاریخ شمسی</th></tr></thead>
  <tbody>${clrRows}</tbody>
</table>
<div class="legal">
  <b>اقرارنامه تسویه‌حساب:</b> اینجانب <b>${esc(t.personName)}</b> بدینوسیله گواهی می‌نمایم کلیه مطالبات قانونی ناشی از دوران اشتغال اعم از حقوق، مزایا، سنوات خدمت، عیدی و بازخرید مرخصی به شرح جدول فوق محاسبه و پس از کسر بدهی‌ها دریافت نموده و هیچ‌گونه ادعایی نسبت به شرکت نخواهم داشت.
</div>
<div class="signs">
  <div>امضا و اثر انگشت کارمند</div>
  <div>مدیر منابع انسانی</div>
  <div>مدیر امور مالی</div>
  <div>مدیرعامل / مقام مجاز</div>
</div>
</body></html>`;
            return openPrintWindow(html, 'مفاصاحساب پایان خدمت — ' + (t.personName || ''));
        },

        // ------------------------------------------------------------------
        //  فاز ۸ — چاپ رسمی ابلاغیه اخطار کتبی / تذکر انضباطی (A4)
        // ------------------------------------------------------------------
        disciplinaryNotice: function (d) {
            const w = d || {};
            const html = `<!doctype html><html lang="fa" dir="rtl"><head><meta charset="utf-8" />
<style>
@page { size: A4 portrait; margin: 18mm; }
body { font-family: 'Vazirmatn', Tahoma, sans-serif; color: #0f172a; margin: 0; font-size: 13px; line-height: 1.9; }
.frame { border: 2px solid #991b1b; border-radius: 10px; padding: 24px; min-height: 240mm; box-sizing: border-box; position: relative; }
.hdr { display:flex; justify-content:space-between; border-bottom:2px solid #991b1b; padding-bottom:10px; margin-bottom:20px; }
.hdr h1 { margin:0; font-size:19px; color:#991b1b; }
.info { display:grid; grid-template-columns:1fr 1fr; gap:8px; background:#fef2f2; border:1px solid #fecaca; border-radius:8px; padding:12px; margin-bottom:20px; }
.body-box { border:1px solid #e2e8f0; border-radius:8px; padding:16px; min-height:110px; background:#fff; margin-bottom:20px; }
.signs { display:flex; justify-content:space-between; margin-top:48px; text-align:center; }
.signs > div { width:42%; border-top:1px dashed #64748b; padding-top:10px; font-size:12px; }
</style></head><body>
<div class="frame">
  <div class="hdr">
    <div><h1>ابلاغیه رسمی ${esc(w.kind || 'کتبی')} انضباطی</h1><div>درج در پرونده پرسنلی — مطابق آیین‌نامه انضباطی کارگاه</div></div>
    <div style="text-align:left;"><div>شماره ابلاغیه: <b>${esc(w.code)}</b></div><div>تاریخ صدور (شمسی): <b dir="ltr">${esc(w.issueDate)}</b></div></div>
  </div>
  <div class="info">
    <div>جناب آقای / سرکار خانم: <b>${esc(w.personName)}</b></div>
    <div>کد پرسنلی: <b>${esc(w.personnelCode)}</b></div>
    <div>کد ملی: <b>${esc(w.nationalId)}</b></div>
    <div>واحد سازمانی: <b>${esc(w.orgUnit)}</b></div>
    <div>مدت اعتبار در پرونده: <b>${esc(w.effectiveMonths)} ماه شمسی</b></div>
    <div>مقام صادرکننده: <b>${esc(w.issuer || 'کمیته انضباطی')}</b></div>
  </div>
  <div><b>موضوع ابلاغیه:</b> ${esc(w.title)}</div>
  <div class="body-box">
    <b>شرح تخلف و مستندات:</b><br/>
    ${esc(w.reason || 'مطابق گزارش واصله و بررسی انجام‌شده، موارد عدم انطباق با مقررات انضباطی کارگاه محرز گردید.')}
  </div>
  <p style="font-size:12px;color:#334155;">بدینوسیله تذکر داده می‌شود در صورت تکرار موارد مشابه ظرف مدت اعتبار این ابلاغیه، پرونده جهت تصمیم‌گیری قانونی مطابق ماده ۲۷ قانون کار به کمیتهٔ انضباطی ارجاع خواهد شد.</p>
  <div class="signs">
    <div>امضا و تاریخ رؤیت ابلاغ‌شونده (${esc(w.personName)})</div>
    <div>امضا و مهر مدیریت منابع انسانی / کمیته انضباطی</div>
  </div>
</div>
</body></html>`;
            return openPrintWindow(html, 'ابلاغیه انضباطی — ' + (w.code || ''));
        },

        // ------------------------------------------------------------------
        //  فاز ۹ — دانلود ایمن فایل‌های باینری (.xlsx / .csv) از طریق Blazor HttpClient
        // ------------------------------------------------------------------
        downloadBase64: function (fileName, contentType, base64Data) {
            const bin = atob(base64Data);
            const len = bin.length;
            const bytes = new Uint8Array(len);
            for (let i = 0; i < len; i++) bytes[i] = bin.charCodeAt(i);
            const blob = new Blob([bytes], { type: contentType || 'application/octet-stream' });
            const url = URL.createObjectURL(blob);
            const a = document.createElement('a');
            a.href = url;
            a.download = fileName || 'hrm-report.xlsx';
            document.body.appendChild(a);
            a.click();
            a.remove();
            setTimeout(() => URL.revokeObjectURL(url), 5000);
            return true;
        },

        // ------------------------------------------------------------------
        //  فاز ۹ — چاپ رسمی A4 افقی گزارش پویا (با جمع کل ریالی)
        // ------------------------------------------------------------------
        dynamicReport: function (rep) {
            const cols = (rep && rep.columns) || [];
            const rows = (rep && rep.rows) || [];
            const totals = (rep && rep.totals) || {};
            const fmt = (n) => Number(n || 0).toLocaleString('fa-IR');
            const ths = cols.map(c => `<th>${esc(c.header)}</th>`).join('');
            const trs = rows.map(r => '<tr>' + cols.map(c => {
                const v = r[c.key];
                if (c.isNumber && v !== null && v !== undefined && v !== '') {
                    return `<td dir="ltr">${fmt(v)}</td>`;
                }
                return `<td>${esc(v == null ? '—' : v)}</td>`;
            }).join('') + '</tr>').join('');
            let footHtml = '';
            if (Object.keys(totals).length > 0) {
                footHtml = '<tr class="tot">' + cols.map((c, idx) => {
                    if (idx === 0) return '<td><b>جمع کل</b></td>';
                    return totals[c.key] !== undefined ? `<td dir="ltr"><b>${fmt(totals[c.key])}</b></td>` : '<td></td>';
                }).join('') + '</tr>';
            }
            const html = `<!doctype html><html lang="fa" dir="rtl"><head><meta charset="utf-8" />
<style>
@page { size: A4 landscape; margin: 11mm; }
body { font-family: 'Vazirmatn', Tahoma, sans-serif; color: #0f172a; margin: 0; font-size: 10.5px; }
.hdr { display:flex; justify-content:space-between; align-items:center; border-bottom:2px solid #0f766e; padding-bottom:8px; margin-bottom:10px; }
.hdr h1 { margin:0; font-size:16px; color:#0f766e; }
.meta { background:#f8fafc; border:1px solid #cbd5e1; border-radius:6px; padding:6px 10px; margin-bottom:10px; display:flex; justify-content:space-between; }
table { width:100%; border-collapse:collapse; }
th, td { border:1px solid #cbd5e1; padding:5px 6px; text-align:center; }
th { background:#1e3a8a; color:#fff; font-size:10px; }
tr:nth-child(even) { background:#f8fafc; }
tr.tot td { background:#ecfdf5; border-top:2px solid #059669; }
</style></head><body>
<div class="hdr">
  <div><h1>${esc(rep.title || 'گزارش منابع انسانی')}</h1><div>سامانه جامع منابع انسانی (HRM) — کلیه مبالغ به ریال</div></div>
  <div style="text-align:left;"><div>دسته: <b>${esc(rep.category || '—')}</b></div><div>تاریخ استخراج (شمسی): <b dir="ltr">${esc(rep.generatedAt || '—')}</b></div></div>
</div>
<div class="meta">
  <div>فیلترهای اعمال‌شده: <b>${esc(rep.filterSummary || '—')}</b></div>
  <div>تعداد رکورد: <b>${esc(rows.length)}</b></div>
</div>
<table><thead><tr>${ths}</tr></thead><tbody>${trs}${footHtml}</tbody></table>
</body></html>`;
            return openPrintWindow(html, rep.title || 'گزارش HRM');
        },

        // ------------------------------------------------------------------
        //  فاز ۹ — چاپ رسمی A4 بسته مدیریتی هیئت‌مدیره (Executive Board Pack)
        // ------------------------------------------------------------------
        executiveBoardPack: function (pack) {
            const h = (pack && pack.headline) || {};
            const mix = (pack && pack.costMix) || [];
            const units = (pack && pack.unitScorecards) || [];
            const fmt = (n) => Number(n || 0).toLocaleString('fa-IR');
            const mixRows = mix.map(x => `<tr><td style="text-align:right">${esc(x.label)}</td><td><b>${fmt(x.amount)} ریال</b></td></tr>`).join('');
            const unitRows = units.map(u => `
                <tr>
                    <td style="text-align:right"><b>${esc(u.unitName)}</b></td>
                    <td>${esc(u.headcount)}</td>
                    <td>${fmt(u.monthlyCost)}</td>
                    <td>${fmt(u.costPerHead)}</td>
                    <td>${esc(u.attendanceRate)}%</td>
                    <td>${esc(u.performanceScore)}</td>
                    <td>${esc(u.trainingRate)}%</td>
                    <td><b>${esc(u.score)} (${esc(u.grade)})</b></td>
                </tr>`).join('');
            const html = `<!doctype html><html lang="fa" dir="rtl"><head><meta charset="utf-8" />
<style>
@page { size: A4 portrait; margin: 12mm; }
body { font-family: 'Vazirmatn', Tahoma, sans-serif; color: #0f172a; margin: 0; font-size: 11px; line-height: 1.6; }
.hdr { display:flex; justify-content:space-between; align-items:center; border-bottom:3px solid #0f766e; padding-bottom:10px; margin-bottom:12px; }
.hdr h1 { margin:0; font-size:18px; color:#0f766e; }
.kpis { display:grid; grid-template-columns: repeat(3, 1fr); gap:8px; margin-bottom:12px; }
.kpi { background:#f8fafc; border:1px solid #cbd5e1; border-right:4px solid #0f766e; border-radius:6px; padding:8px 10px; }
.kpi small { color:#475569; display:block; font-size:10px; }
.kpi b { font-size:14px; color:#0f172a; }
h3 { margin:12px 0 6px; font-size:13px; color:#1e3a8a; border-bottom:1px solid #e2e8f0; padding-bottom:4px; }
table { width:100%; border-collapse:collapse; margin-bottom:10px; }
th, td { border:1px solid #cbd5e1; padding:5px 6px; text-align:center; }
th { background:#1e3a8a; color:#fff; font-size:10.5px; }
.signs { display:flex; justify-content:space-between; margin-top:26px; text-align:center; }
.signs > div { width:30%; border-top:1px dashed #64748b; padding-top:6px; font-size:10.5px; }
</style></head><body>
<div class="hdr">
  <div><h1>بسته گزارش جامع مدیریتی سرمایه انسانی (هیئت‌مدیره)</h1><div>سامانه منابع انسانی پیشرفته (HRM) — واحد مبالغ: ریال</div></div>
  <div style="text-align:left;"><div>دوره گزارش: <b>${esc(pack.periodLabel || '—')}</b></div><div>تاریخ تهیه (شمسی): <b dir="ltr">${esc(pack.generatedAt || '—')}</b></div></div>
</div>
<div class="kpis">
  <div class="kpi"><small>پرسنل فعال / کل</small><b>${esc(h.activeHeadcount)} از ${esc(h.totalHeadcount)} نفر</b></div>
  <div class="kpi"><small>کل هزینه ماهانه سرمایه انسانی</small><b>${fmt(h.totalMonthlyHrCost)} ریال</b></div>
  <div class="kpi"><small>سرانه هزینه هر پرسنل فعال</small><b>${fmt(h.costPerActiveHead)} ریال</b></div>
  <div class="kpi"><small>مانده سبد وام‌های فعال (فاز ۷)</small><b>${fmt(h.activeLoanPortfolio)} ریال</b></div>
  <div class="kpi"><small>ذخیره/پرونده سنوات خروج (فاز ۸)</small><b>${fmt(h.severanceProvision)} ریال</b></div>
  <div class="kpi"><small>اخطارهای فعال انضباطی</small><b>${esc(h.activeWarnings)} مورد</b></div>
</div>
<h3>۱. ترکیب ماهانه هزینه‌های سرمایه انسانی (ریال)</h3>
<table><thead><tr><th>سرفصل هزینه</th><th>مبلغ ماهانه (ریال)</th></tr></thead><tbody>${mixRows}</tbody></table>
<h3>۲. کارت امتیاز زنده و مقایسه هزینه واحدهای سازمانی</h3>
<table>
  <thead><tr><th>واحد سازمانی</th><th>نفرات</th><th>هزینه ماهانه (ریال)</th><th>سرانه (ریال)</th><th>نرخ حضور</th><th>عملکرد</th><th>آموزش</th><th>امتیاز و درجه</th></tr></thead>
  <tbody>${unitRows}</tbody>
</table>
<div class="signs">
  <div>تهیه‌کننده: واحد برنامه‌ریزی و تحلیل منابع انسانی</div>
  <div>تأیید: مدیریت سرمایه انسانی</div>
  <div>ملاحظه و دستور: مدیرعامل / هیئت‌مدیره</div>
</div>
</body></html>`;
            return openPrintWindow(html, 'بسته هیئت‌مدیره HRM — ' + (pack.periodLabel || ''));
        },

        // ── ۱. چاپ رسمی حکم کارگزینی A4 ──────────────────────────────────────
        personnelDecree: function (data) {
            if (!data || !data.decree) return false;
            const co = data.company || {};
            const p = data.person || {};
            const d = data.decree || {};
            const fmt = function (n) { return Math.round(Number(n || 0)).toLocaleString('fa-IR'); };
            const qr = buildVerificationMatrixSvg('DECREE|' + (d.decreeNo || '') + '|' + (p.code || '') + '|' + (d.totalGross || 0));
            // Only embedded raster images are allowed in the print document.
            const portrait = typeof p.photoDataUrl === 'string' && /^data:image\/(?:png|jpeg|webp);base64,[A-Za-z0-9+/=]+$/i.test(p.photoDataUrl)
                ? `<img src="${esc(p.photoDataUrl)}" alt="عکس پرسنلی" style="width:64px;height:78px;object-fit:cover;border:1px solid #cbd5e1;border-radius:6px;"/>`
                : '';
            const rows = [
                ['حقوق پایه ماهانه', d.baseSalary],
                ['حق مسکن', d.housingAllowance],
                ['بن کارگری / کمک‌هزینه اقلام مصرفی', d.foodAllowance],
                ['حق اولاد / عائله‌مندی', d.childAllowance],
                ['حق تأهل', d.maritalAllowance],
                ['پایه سنوات', d.seniorityPay],
                ['حق جذب / فوق‌العاده شغل', d.jobAllowance],
                ['فوق‌العاده مدیریت / سرپرستی', d.managementAllowance],
                ['سایر مزایای حکمی', d.otherAllowance]
            ].filter(function (x) { return Number(x[1] || 0) > 0; }).map(function (x, i) {
                return `<tr><td style="text-align:center">${i + 1}</td><td>${esc(x[0])}</td><td style="text-align:left;font-weight:700">${fmt(x[1])} ریال</td></tr>`;
            }).join('');

            const html = `<!doctype html><html lang="fa" dir="rtl"><head><meta charset="utf-8"/>
<title>حکم کارگزینی ${esc(d.decreeNo)}</title>
<style>
@page{size:A4 portrait;margin:14mm;}
body{font-family:Vazirmatn,Tahoma,sans-serif;font-size:12px;color:#0f172a;line-height:1.7;}
.box{border:2px solid #1e1b4b;border-radius:10px;padding:18px 20px;}
.hdr{display:flex;justify-content:space-between;align-items:center;border-bottom:2px solid #1e1b4b;padding-bottom:12px;margin-bottom:14px;}
.hdr h1{margin:0;font-size:18px;color:#1e1b4b;}
.meta{font-size:11px;line-height:1.8;}
.grid{display:grid;grid-template-columns:repeat(3,1fr);gap:8px;background:#f8fafc;border:1px solid #cbd5e1;border-radius:8px;padding:10px 12px;margin-bottom:14px;}
.grid div{font-size:11.5px;}
.grid small{color:#64748b;display:block;font-size:10px;}
table{width:100%;border-collapse:collapse;margin-bottom:14px;}
th,td{border:1px solid #cbd5e1;padding:7px 10px;}
th{background:#1e1b4b;color:#fff;font-size:11.5px;}
.tot td{background:#eef2ff;font-weight:800;font-size:13px;color:#1e1b4b;}
.desc{border:1px dashed #94a3b8;background:#fcfdff;border-radius:8px;padding:10px 12px;margin-bottom:18px;}
.signs{display:grid;grid-template-columns:repeat(3,1fr);gap:14px;margin-top:34px;text-align:center;}
.signs div{border-top:1px solid #475569;padding-top:8px;font-size:11px;}
</style></head><body>
<div class="box">
  <div class="hdr">
    <div>
      <h1>حکم کارگزینی رسمی — ${esc(d.decreeType)}</h1>
      <div>${esc(co.name)} · شناسه ملی: ${esc(co.nationalId)}</div>
    </div>
    <div style="display:flex;align-items:center;gap:10px;">
      <div class="meta">
        <div>شماره حکم: <b>${esc(d.decreeNo)}</b></div>
        <div>تاریخ صدور: <b>${esc(d.issueDate)}</b></div>
        <div>تاریخ اجرا: <b>${esc(d.effectiveDate)}</b></div>
        <div>وضعیت: <b>${esc(d.status)}</b></div>
      </div>
      ${portrait}
      ${qr}
    </div>
  </div>
  <div class="grid">
    <div><small>نام و نام خانوادگی</small><b>${esc(p.fullName)}</b></div>
    <div><small>کد پرسنلی</small><b>${esc(p.code)}</b></div>
    <div><small>کد ملی / نام پدر</small><b>${esc(p.nationalId)} (${esc(p.fatherName)})</b></div>
    <div><small>واحد سازمانی</small><b>${esc(d.unitName)}</b></div>
    <div><small>پست سازمانی</small><b>${esc(d.positionTitle)}</b></div>
    <div><small>رتبه / گروه شغلی</small><b>${esc(d.gradeTitle)}</b></div>
    <div><small>تاریخ استخدام</small><b>${esc(p.hireDate)}</b></div>
    <div><small>کد شغل بیمه‌ای</small><b>${esc(p.insuranceJobCode)} — ${esc(p.insuranceJobTitle)}</b></div>
    <div><small>واحد پولی</small><b>ریال ایران (ماهانه)</b></div>
  </div>
  <table>
    <thead><tr><th style="width:48px">ردیف</th><th>شرح عوامل حکمی</th><th style="width:190px;text-align:left">مبلغ ماهانه (ریال)</th></tr></thead>
    <tbody>${rows}
      <tr class="tot"><td colspan="2">جمع کل حقوق و مزایای حکمی ناخالص ماهانه</td><td style="text-align:left">${fmt(d.totalGross)} ریال</td></tr>
    </tbody>
  </table>
  <div class="desc"><b>شرح حکم و مستندات قانونی:</b><br/>${esc(d.description || 'این حکم منطبق با قانون کار جمهوری اسلامی ایران و نظام جبران خدمات سازمان صادر گردیده است.')}</div>
  <div class="signs">
    <div>کارشناس صادرکننده<br/><small>${esc(d.issuedBy || 'واحد کارگزینی')}</small></div>
    <div>تأیید مدیریت منابع انسانی<br/><small>${esc(d.approvedBy || 'مدیریت سرمایه انسانی')}</small></div>
    <div>رؤیت و امضای پرسنل<br/><small>${esc(p.fullName)}</small></div>
  </div>
</div>
</body></html>`;
            return openPrintWindow(html, 'حکم کارگزینی ' + (d.decreeNo || ''));
        },

        // ── ۲. چاپ رسمی قرارداد کار (قانون کار ایران) ────────────────────────
        employmentContract: function (data) {
            if (!data || !data.contract) return false;
            const sheet = contractSheet(data);
            const html = `<!doctype html><html lang="fa" dir="rtl"><head><meta charset="utf-8"/>
<title>${esc(sheet.title)}</title>
<style>
${CONTRACT_PRINT_CSS}
</style></head><body>
${sheet.body}
</body></html>`;
            return openPrintWindow(html, sheet.title);
        },

        // ── ۲.۱ چاپ گروهی قراردادها: هر قرارداد از ابتدای صفحهٔ جدید ──────────
        employmentContracts: function (list) {
            if (!Array.isArray(list)) return false;
            const sheets = list.filter(function (d) { return d && d.contract; }).map(contractSheet);
            if (sheets.length === 0) return false;
            const title = 'چاپ گروهی ' + sheets.length + ' قرارداد کار';
            const body = sheets.map(function (s, i) {
                return '<section class="sheet' + (i > 0 ? ' break-before' : '') + '">' + s.body + '</section>';
            }).join('\n');
            const html = `<!doctype html><html lang="fa" dir="rtl"><head><meta charset="utf-8"/>
<title>${esc(title)}</title>
<style>
${CONTRACT_PRINT_CSS}
.sheet.break-before{page-break-before:always;break-before:page;}
</style></head><body>
${body}
</body></html>`;
            return openPrintWindow(html, title);
        },

        // ── ۳. چاپ رسمی گواهی اشتغال به کار / کسر از حقوق / معرفی‌نامه ────────
        hrCertificate: function (data) {
            if (!data || !data.cert) return false;
            const co = data.company || {};
            const p = data.person || {};
            const ct = data.cert || {};
            const fmt = function (n) { return Math.round(Number(n || 0)).toLocaleString('fa-IR'); };
            const qr = buildVerificationMatrixSvg('CERT|' + (ct.letterNo || '') + '|' + (p.nationalId || ''));

            let extra = '';
            if (ct.includeSalary && Number(ct.monthlyGrossSnapshot || 0) > 0) {
                extra += `<p>جمع حقوق و مزایای ناخالص ماهانه نامبرده بر اساس آخرین حکم کارگزینی مبلغ <b>${fmt(ct.monthlyGrossSnapshot)} ریال</b> می‌باشد.</p>`;
            }
            if (ct.certType === 'گواهی کسر از حقوق' && Number(ct.loanAmountRial || 0) > 0) {
                extra += `<p>همچنین این شرکت متعهد می‌گردد در صورت عدم پرداخت اقساط تسهیلات به مبلغ کل <b>${fmt(ct.loanAmountRial)} ریال</b> (${esc(ct.installmentsCount || 0)} قسط ماهانه هر قسط <b>${fmt(ct.monthlyDeductionRial)} ریال</b>)، با اعلام کتبی آن مرجع محترم و تا زمان اشتغال نامبرده، نسبت به کسر از حقوق وی اقدام نماید.</p>`;
            }

            const html = `<!doctype html><html lang="fa" dir="rtl"><head><meta charset="utf-8"/>
<title>${esc(ct.certType)} ${esc(ct.letterNo)}</title>
<style>
@page{size:A4 portrait;margin:18mm;}
body{font-family:Vazirmatn,Tahoma,sans-serif;font-size:13px;color:#0f172a;line-height:2.1;}
.hdr{display:flex;justify-content:space-between;align-items:flex-start;border-bottom:2px solid #1e1b4b;padding-bottom:12px;margin-bottom:24px;}
.hdr h2{margin:0;color:#1e1b4b;font-size:17px;}
.subj{background:#f1f5f9;border-right:4px solid #4f46e5;padding:10px 14px;border-radius:6px;margin-bottom:20px;font-weight:700;}
.body{text-align:justify;min-height:260px;}
.foot{display:flex;justify-content:space-between;align-items:flex-end;margin-top:42px;}
.sign{text-align:center;min-width:220px;}
.addr{margin-top:32px;border-top:1px solid #cbd5e1;padding-top:8px;font-size:10.5px;color:#64748b;text-align:center;}
</style></head><body>
<div class="hdr">
  <div><h2>${esc(co.name)}</h2><div style="font-size:11px;color:#475569">واحد سرمایه انسانی و کارگزینی</div></div>
  <div style="font-size:11.5px;line-height:1.8">شماره نامه: <b>${esc(ct.letterNo)}</b><br/>تاریخ صدور: <b>${esc(ct.issueDate)}</b><br/>اعتبار تا: <b>${esc(ct.validUntil || 'یک ماه از صدور')}</b></div>
</div>
<div style="margin-bottom:14px;"><b>مخاطب محترم:</b> ${esc(ct.recipientName)}</div>
<div class="subj">موضوع: ${esc(ct.certType)} خانم/آقای ${esc(p.fullName)}</div>
<div class="body">
  <p>با سلام و احترام،</p>
  <p>بدینوسیله گواهی می‌شود خانم/آقای <b>${esc(p.fullName)}</b> فرزند <b>${esc(p.fatherName)}</b> به شماره ملی <b>${esc(p.nationalId)}</b> و کد پرسنلی <b>${esc(p.code)}</b> (شماره بیمه تأمین اجتماعی: <b>${esc(p.insuranceNo)}</b>) از تاریخ <b>${esc(p.hireDate)}</b> تاکنون به‌صورت <b>${esc(p.contractType)}</b> با سمت <b>${esc(p.positionTitle)}</b> در واحد <b>${esc(p.unitName)}</b> در این شرکت مشغول به کار می‌باشد.</p>
  ${extra}
  <p>${esc(ct.bodyNote || 'این گواهی صرفاً بنا به درخواست نامبرده و جهت ارائه به مرجع فوق صادر گردیده و فاقد ارزش قانونی برای سایر موارد می‌باشد.')}</p>
</div>
<div class="foot">
  <div>${qr}<div style="font-size:9.5px;color:#64748b;text-align:center">کد استعلام: ${esc(ct.letterNo)}</div></div>
  <div class="sign">با تقدیم احترام<br/><b>مدیریت سرمایه انسانی و کارگزینی</b><br/><small>${esc(co.name)}</small><br/><br/>مهر و امضاء</div>
</div>
<div class="addr">${esc(co.address)} · تلفن: ${esc(co.phone)}</div>
</body></html>`;
            return openPrintWindow(html, (ct.certType || 'گواهی') + ' — ' + (ct.letterNo || ''));
        },

        // ── ۴. چاپ رسید رسمی تحویل / عودت سفته و تضمین ────────────────────────
        guaranteeReceipt: function (data) {
            if (!data || !data.guarantee) return false;
            const co = data.company || {};
            const p = data.person || {};
            const g = data.guarantee || {};
            const fmt = function (n) { return Math.round(Number(n || 0)).toLocaleString('fa-IR'); };
            const isReturned = g.status === 'عودت‌شده';
            const html = `<!doctype html><html lang="fa" dir="rtl"><head><meta charset="utf-8"/>
<title>رسید ${esc(g.kind)} ${esc(g.serialNo)}</title>
<style>
@page{size:A5 landscape;margin:12mm;}
body{font-family:Vazirmatn,Tahoma,sans-serif;font-size:12px;color:#0f172a;line-height:1.9;}
.box{border:2px solid #0f172a;border-radius:10px;padding:16px 20px;}
h2{margin:0 0 10px;color:#1e1b4b;border-bottom:1px solid #cbd5e1;padding-bottom:8px;}
.signs{display:flex;justify-content:space-between;margin-top:28px;text-align:center;}
.signs div{width:42%;border-top:1px dashed #475569;padding-top:6px;}
</style></head><body>
<div class="box">
  <h2>${isReturned ? 'رسید رسمی عودت تضمین / سفته' : 'رسید رسمی دریافت تضمین / سفته حسن انجام کار'} — ${esc(co.name)}</h2>
  <p>بدینوسیله تایید می‌گردد یک فقره <b>${esc(g.kind)}</b> به شماره سریال <b>${esc(g.serialNo)}</b> به مبلغ <b>${fmt(g.amountRial)} ریال</b> متعلق به خانم/آقای <b>${esc(p.fullName)}</b> (کد پرسنلی ${esc(p.code)}، کد ملی ${esc(p.nationalId)}) ${isReturned ? 'در تاریخ <b>' + esc(g.returnDate) + '</b> صحیح و سالم به نامبرده عودت داده شد.' : 'در تاریخ <b>' + esc(g.receiveDate) + '</b> بابت تضمین حسن انجام کار تحویل واحد کارگزینی و در <b>' + esc(g.vaultLocation || 'خزانه مرکزی') + '</b> نگهداری می‌گردد.'}</p>
  <p>توضیحات: ${esc(g.note || '—')} · ضامن: ${esc(g.guarantorName || '—')}</p>
  <div class="signs">
    <div>امضای تحویل‌دهنده</div>
    <div>امضای تحویل‌گیرنده و مهر کارگزینی</div>
  </div>
</div>
</body></html>`;
            return openPrintWindow(html, 'رسید تضمین ' + (g.serialNo || ''));
        },

        // باز کردن و پیش‌نمایش امن اسکن مدرک (تصویر / PDF DataURL) در تب جدید
        openDataUrl: function (dataUrl, title) {
            if (!dataUrl) return false;
            const w = window.open('', '_blank', 'width=960,height=740');
            if (!w) return false;
            const isPdf = dataUrl.indexOf('application/pdf') !== -1;
            const body = isPdf
                ? `<iframe src="${dataUrl}" style="width:100%;height:100vh;border:none;"></iframe>`
                : `<div style="display:flex;justify-content:center;align-items:center;min-height:100vh;background:#0f172a;padding:20px;"><img src="${dataUrl}" style="max-width:100%;max-height:94vh;border-radius:10px;box-shadow:0 20px 50px rgba(0,0,0,.5);" /></div>`;
            w.document.open();
            w.document.write(`<!doctype html><html lang="fa" dir="rtl"><head><meta charset="utf-8"/><title>${esc(title || 'پیش‌نمایش مدرک')}</title></head><body style="margin:0;">${body}</body></html>`);
            w.document.close();
            return true;
        }
    };
})();
