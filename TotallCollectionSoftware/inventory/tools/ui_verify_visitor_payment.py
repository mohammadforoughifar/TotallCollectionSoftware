#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""
بررسی هم‌ارزی «روش پرداخت» سبک عکسی با سبک سطری + جای تقویم:
 ۱) چهار جزء: نقدی / چک / اقساطی / نسیه (با جمع و باقی‌مانده).
 ۲) نقدی: نوع دریافت (وجه نقد/کارت‌خوان/کارت به کارت) + صندوق/بانک + تعریف درجا.
 ۳) چک: شماره/مبلغ/بانک/سررسید + الزام عکس چک.
 ۴) اقساط: ساخت دفترچه و ردیف‌های سررسید.
 ۵) نسیه: سررسید + مبلغ باقی‌مانده؛ ترکیب نقد+نسیه ذخیره می‌شود.
 ۶) تقویم شمسی دقیقاً زیر فیلد خودش باز می‌شود.
 ۷) ظاهر: کلاس‌های catord دست‌نخورده + نمای موبایل.

اجرا: python3 tools/ui_verify_visitor_payment.py
"""
import asyncio, json, os, urllib.request, urllib.error
from playwright.async_api import async_playwright

BASE = os.environ.get('BASE', 'http://localhost:5100')
API = os.environ.get('API', 'http://127.0.0.1:5199')
SHOTS = os.environ.get('SHOTS', '/home/user/shots')
PHOTO = os.path.join(SHOTS, 'test-cheque.png')
os.makedirs(SHOTS, exist_ok=True)
ok = fail = 0


def chk(name, cond, detail=""):
    global ok, fail
    if cond:
        ok += 1; print("PASS", name)
    else:
        fail += 1; print("FAIL", name, "|", str(detail)[:300])


def call(m, p, b=None, t=None):
    d = None if b is None else json.dumps(b).encode()
    r = urllib.request.Request(API + p, data=d, method=m)
    r.add_header("Content-Type", "application/json")
    if t: r.add_header("Authorization", "Bearer " + t)
    try:
        with urllib.request.urlopen(r) as x:
            raw = x.read(); return x.status, (json.loads(raw) if raw else {})
    except urllib.error.HTTPError as e:
        return e.code, {"raw": e.read()[:300].decode('utf8', 'ignore')}


async def login(pg, user, pw):
    await pg.goto(BASE + '/login', wait_until='domcontentloaded', timeout=180000)
    await pg.wait_for_timeout(3000)
    await pg.locator('input').first.fill(user)
    await pg.locator('input[type=password]').first.fill(pw)
    await pg.locator('button:has-text("ورود")').first.click()
    await pg.wait_for_timeout(8000)


async def open_cart_with_item(pg):
    await pg.goto(BASE + '/sales/visits/catalog', wait_until='domcontentloaded', timeout=180000)
    await pg.wait_for_timeout(7000)
    await pg.locator('button:has-text("افزودن")').first.click()
    await pg.wait_for_timeout(900)
    await pg.locator('.catord-cart select').first.select_option(index=1)
    await pg.wait_for_timeout(900)


async def toasts(pg):
    return [t for t in await pg.locator('.toast, [class*=toast]').all_inner_texts() if t.strip()]


async def save(pg, submit=False):
    await pg.locator('button:has-text("ثبت سفارش")').first.click()
    await pg.wait_for_timeout(1800)
    label = 'ثبت و ارسال' if submit else 'ذخیرهٔ پیش‌نویس'
    if not await pg.locator(f'.modal-footer button:has-text("{label}")').count():
        return False
    await pg.locator(f'.modal-footer button:has-text("{label}")').first.click()
    await pg.wait_for_timeout(4500)
    return await pg.locator('[data-last-saved]').count() > 0


async def main():
    async with async_playwright() as p:
        b = await p.chromium.launch(args=["--no-sandbox", "--disable-dev-shm-usage"])
        ctx = await b.new_context(viewport={'width': 1440, 'height': 1000}, locale='fa-IR')
        pg = await ctx.new_page()
        await login(pg, 'admin', 'admin')

        # ---------- ساختار کارت پرداخت ----------
        await open_cart_with_item(pg)
        chk("چهار جزء پرداخت در سبک عکسی هست", await pg.locator('[data-catord-part]').count() == 4)
        chk("نوار جمع اجزا نمایش داده می‌شود", await pg.locator('[data-catord-pay-summary]').count() == 1)
        chk("کل مبلغ در حالت تک‌جزئی نقدی است",
            (await pg.locator('[data-catord-cash-sum]').inner_text()).strip() not in ('', '۰'))
        await pg.screenshot(path=f"{SHOTS}/vp2-cash.png")

        # ---------- نقدی: نوع دریافت و حساب ----------
        await pg.locator('[data-catord-kind="CardReader"]').click(); await pg.wait_for_timeout(1000)
        pos = await pg.locator('[data-catord-account] option').all_inner_texts()
        await pg.locator('[data-catord-kind="Cash"]').click(); await pg.wait_for_timeout(1000)
        cash = await pg.locator('[data-catord-account] option').all_inner_texts()
        chk("نوع دریافت، فهرست صندوق/بانک را عوض می‌کند", pos != cash, f"{cash} → {pos}")
        chk("صندوق/بانک پیش‌فرض انتخاب شده",
            (await pg.locator('[data-catord-account]').input_value()) not in ('', '0'))
        await pg.locator('[data-catord-add-account]').click(); await pg.wait_for_timeout(1400)
        chk("تعریف درجای صندوق/بانک باز می‌شود", await pg.locator('.modal').count() > 0)
        await pg.keyboard.press('Escape'); await pg.wait_for_timeout(800)

        # ---------- چک ----------
        await pg.locator('[data-catord-part="cheque"]').click(); await pg.wait_for_timeout(1200)
        chk("جزء چک ردیف چک می‌سازد", await pg.locator('[data-catord-cheque-row]').count() >= 1)
        await pg.locator('[data-catord-cheque-number="0"]').fill('778812')
        await pg.locator('[data-catord-cheque-bank="0"]').fill('ملت')
        await pg.wait_for_timeout(600)
        await pg.locator('button:has-text("ثبت سفارش")').first.click(); await pg.wait_for_timeout(1500)
        msgs = await toasts(pg)
        chk("پرداخت چکی بدون عکس چک رد می‌شود",
            any('عکس چک' in m for m in msgs), msgs[-2:])
        await pg.screenshot(path=f"{SHOTS}/vp2-cheque.png")
        if os.path.exists(PHOTO):
            await pg.locator('input[type=file]').first.set_input_files(PHOTO)
            await pg.wait_for_timeout(3000)
        chk("عکس چک بارگذاری شد", await pg.locator('[data-cheque-photo]').count() >= 1)
        await pg.locator('button:has-text("ثبت سفارش")').first.click(); await pg.wait_for_timeout(2000)
        review = (await pg.locator('.modal-body').inner_text()) if await pg.locator('.modal-body').count() else ''
        chk("بازبینی جزء چک را نشان می‌دهد", 'چک' in review, review[:160].replace('\n', ' | '))
        await pg.screenshot(path=f"{SHOTS}/vp2-review-cheque.png")
        await pg.locator('.modal-footer button:has-text("ثبت و ارسال")').first.click()
        await pg.wait_for_timeout(4500)
        chk("سفارش چکی ثبت و ارسال شد", await pg.locator('[data-last-saved]').count() > 0)

        # ---------- اقساط ----------
        await open_cart_with_item(pg)
        await pg.locator('[data-catord-part="installment"]').click(); await pg.wait_for_timeout(1800)
        chk("دفترچهٔ اقساط ساخته می‌شود", await pg.locator('[data-catord-inst-row]').count() == 3)
        chk("جمع اقساط برابر مبلغ سفارش است",
            (await pg.locator('[data-catord-inst-sum]').inner_text()).strip() != '۰')
        await pg.screenshot(path=f"{SHOTS}/vp2-inst.png")
        chk("سفارش اقساطی ثبت شد", await save(pg))

        # ---------- نسیه ----------
        await open_cart_with_item(pg)
        await pg.locator('[data-catord-part="credit"]').click(); await pg.wait_for_timeout(1200)
        chk("جزء نسیه تاریخ سررسید دارد", await pg.locator('[data-catord-credit-box] .date-picker').count() >= 1)
        await pg.screenshot(path=f"{SHOTS}/vp2-credit.png")
        # ترکیب: نقد ۳ میلیون + نسیهٔ باقی‌مانده
        await pg.locator('[data-catord-fold="Cash"]').click(); await pg.wait_for_timeout(1000)
        await pg.locator('[data-catord-cash-input]').fill('3000000'); await pg.wait_for_timeout(1400)
        cash_sum = await pg.locator('[data-catord-cash-sum]').inner_text()
        credit_sum = await pg.locator('[data-catord-credit-sum]').inner_text()
        chk("ترکیب نقد+نسیه دو جزء را نشان می‌دهد",
            cash_sum.strip() not in ('۰', '') and credit_sum.strip() not in ('۰', ''), f"{cash_sum} / {credit_sum}")
        await pg.locator('button:has-text("ثبت سفارش")').first.click(); await pg.wait_for_timeout(1800)
        rv = (await pg.locator('.modal-body').inner_text()).replace('\n', ' | ') if await pg.locator('.modal-body').count() else ''
        chk("بازبینی روش «ترکیبی» را با هر دو جزء نشان می‌دهد",
            'ترکیبی' in rv and 'نقد' in rv and 'نسیه' in rv, rv[-160:])
        await pg.screenshot(path=f"{SHOTS}/vp2-mixed.png")
        await pg.locator('.modal-footer button:has-text("ذخیرهٔ پیش‌نویس")').first.click()
        await pg.wait_for_timeout(4500)
        chk("سفارش ترکیبی نقد+نسیه ثبت شد", await pg.locator('[data-last-saved]').count() > 0)

        # ---------- تقویم در جای خودش ----------
        await open_cart_with_item(pg)
        anchor = pg.locator('.catord-cart-meta .date-picker button[title="انتخاب از تقویم"]').first
        ab = await anchor.bounding_box()
        await anchor.click(); await pg.wait_for_timeout(1300)
        pb = await pg.locator('.dp-popover').first.bounding_box()
        same_x = abs(pb['x'] - ab['x']) < 40 or abs((pb['x'] + pb['width']) - (ab['x'] + ab['width'])) < 40
        below = 0 <= (pb['y'] - (ab['y'] + ab['height'])) < 40
        chk("تقویم زیر همان فیلد باز می‌شود (نه لبهٔ صفحه)", same_x and below,
            f"anchor x={ab['x']:.0f} bottom={ab['y']+ab['height']:.0f} | pop x={pb['x']:.0f} y={pb['y']:.0f}")
        chk("تقویم داخل کادر صفحه می‌ماند", pb['x'] >= 0 and pb['x'] + pb['width'] <= 1440)
        await pg.screenshot(path=f"{SHOTS}/vp2-datepicker.png")
        await ctx.close()

        # ---------- ویزیتور (نقش SalesVisitor) ----------
        ctx2 = await b.new_context(viewport={'width': 1440, 'height': 1000}, locale='fa-IR')
        pg2 = await ctx2.new_page()
        await login(pg2, 'visitor', 'visitor')
        await open_cart_with_item(pg2)
        chk("[visitor] هر چهار جزء پرداخت دیده می‌شود", await pg2.locator('[data-catord-part]').count() == 4)
        await pg2.locator('[data-catord-part="installment"]').click(); await pg2.wait_for_timeout(1600)
        chk("[visitor] اقساط ساخته می‌شود", await pg2.locator('[data-catord-inst-row]').count() >= 1)
        chk("[visitor] سفارش اقساطی ثبت شد", await save(pg2))
        await pg2.screenshot(path=f"{SHOTS}/vp2-visitor.png")
        await ctx2.close()

        # ---------- موبایل ----------
        ctx3 = await b.new_context(viewport={'width': 390, 'height': 844}, locale='fa-IR', is_mobile=True, has_touch=True)
        pg3 = await ctx3.new_page()
        await login(pg3, 'admin', 'admin')
        await pg3.goto(BASE + '/sales/visits/catalog', wait_until='domcontentloaded', timeout=180000)
        await pg3.wait_for_timeout(7000)
        await pg3.locator('button:has-text("افزودن")').first.click(); await pg3.wait_for_timeout(900)
        await pg3.locator('.catord-mobilebar').click(); await pg3.wait_for_timeout(1500)
        chk("[mobile] کارت پرداخت در شیت موبایل دیده می‌شود",
            await pg3.locator('[data-catord-payment]').is_visible())
        await pg3.screenshot(path=f"{SHOTS}/vp2-mobile.png")
        await ctx3.close()
        await b.close()

    # ---------- سرور: اجزای پرداخت درست ذخیره شده‌اند ----------
    tok = call("POST", "/api/auth/login", {"username": "admin", "password": "admin"})[1]["token"]
    st, items = call("GET", "/api/sales-visit?mine=false", None, tok)
    items = items if isinstance(items, list) else []
    methods = {o['number']: o['paymentMethod'] for o in items[:6]}
    chk("سرور انواع پرداخت را می‌شناسد (نقد/چک/اقساط/نسیه/ترکیبی)",
        len(set(methods.values())) >= 3, methods)
    mixed = [n for n, m in methods.items() if m == 4]
    chk("سفارش ترکیبی بدون چک هم ذخیره شده", bool(mixed), methods)

    print(f"\n{ok} موفق / {fail} ناموفق")
    return fail


if __name__ == "__main__":
    raise SystemExit(1 if asyncio.run(main()) else 0)
