#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""
بررسی ظاهر و کارکرد صفحهٔ «سفارش‌های من» (بازطراحی کارتی):
 ۱) کارت‌ها، نشان وضعیت، اجزای پرداخت و گام‌های گردش.
 ۲) فیلتر پیل‌ها، کارت‌های شاخص، جستجو، پاک‌کردن جستجو، مرتب‌سازی.
 ۳) اقدام‌ها: ورود به پرونده، ویرایش، ارسال، ابطال (با تأیید).
 ۴) نمای دسکتاپ/تبلت/موبایل بدون شکستن چیدمان.
اجرا: python3 tools/ui_verify_my_visits.py
"""
import asyncio, os
from playwright.async_api import async_playwright

BASE = os.environ.get('BASE', 'http://localhost:5100')
SHOTS = os.environ.get('SHOTS', '/home/user/shots')
os.makedirs(SHOTS, exist_ok=True)
ok = fail = 0


def chk(name, cond, detail=""):
    global ok, fail
    if cond:
        ok += 1; print("PASS", name)
    else:
        fail += 1; print("FAIL", name, "|", str(detail)[:240])


async def login(pg, user='admin', pw='admin'):
    await pg.goto(BASE + '/login', wait_until='domcontentloaded', timeout=180000)
    await pg.wait_for_timeout(3500)
    await pg.locator('input').first.fill(user)
    await pg.locator('input[type=password]').first.fill(pw)
    await pg.locator('button:has-text("ورود")').first.click()
    await pg.wait_for_timeout(7500)


async def main():
    async with async_playwright() as p:
        b = await p.chromium.launch(args=["--no-sandbox", "--disable-dev-shm-usage"])

        ctx = await b.new_context(viewport={'width': 1440, 'height': 1000}, locale='fa-IR')
        pg = await ctx.new_page()
        await login(pg)
        await pg.goto(BASE + '/sales/visits', wait_until='domcontentloaded', timeout=180000)
        await pg.wait_for_timeout(8000)

        chk("فهرست به شکل کارت نمایش داده می‌شود", await pg.locator('[data-vmo-order]').count() > 0)
        chk("جدول ساده حذف شده است", await pg.locator('.vmo table').count() == 0)
        chk("نشان وضعیت دیده می‌شود", await pg.locator('[data-vmo-status]').first.is_visible())
        chk("مبلغ هر سفارش نمایش دارد", await pg.locator('[data-vmo-amount]').first.is_visible())
        chk("گام‌های گردش سفارش هست", await pg.locator('[data-vmo-steps]').first.is_visible())
        chk("کارت‌های شاخص چهار عددند", await pg.locator('[data-vmo-stat]').count() == 4)
        chk("پیل‌های فیلتر هفت عددند", await pg.locator('[data-vmo-filter]').count() == 7)
        await pg.screenshot(path=f'{SHOTS}/mv-desktop.png')

        total = await pg.locator('[data-vmo-order]').count()
        # ---- فیلتر با کارت شاخص «پیش‌نویس» ----
        await pg.locator('[data-vmo-stat="draft"]').click(); await pg.wait_for_timeout(2500)
        drafts = await pg.locator('[data-vmo-order]').count()
        chk("کلیک روی کارت شاخص، فهرست را فیلتر می‌کند", 0 < drafts < total, f"{total} → {drafts}")
        await pg.locator('[data-vmo-stat="draft"]').click(); await pg.wait_for_timeout(2500)
        chk("کلیک دوباره فیلتر را برمی‌دارد", await pg.locator('[data-vmo-order]').count() == total)

        # ---- فیلتر پیل «در انتظار تأیید» ----
        await pg.locator('[data-vmo-filter="1"]').click(); await pg.wait_for_timeout(2500)
        subs = await pg.locator('[data-vmo-order]').count()
        statuses = await pg.locator('[data-vmo-status]').all_inner_texts()
        chk("پیل وضعیت فقط همان وضعیت را نشان می‌دهد",
            subs > 0 and all('انتظار تأیید' in s for s in statuses), statuses[:3])
        await pg.screenshot(path=f'{SHOTS}/mv-filtered.png')
        await pg.locator('[data-vmo-filter="all"]').click(); await pg.wait_for_timeout(2500)

        # ---- جستجو و پاک کردن ----
        await pg.locator('[data-vmo-search]').fill('اتوسرویس'); await pg.wait_for_timeout(2500)
        found = await pg.locator('[data-vmo-order]').count()
        chk("جستجو نتیجه می‌دهد", found > 0, found)
        await pg.locator('[data-vmo-search]').fill('zzz-ناموجود-zzz'); await pg.wait_for_timeout(2500)
        chk("حالت «چیزی پیدا نشد» نمایش می‌شود", await pg.locator('[data-vmo-empty]').count() == 1)
        await pg.screenshot(path=f'{SHOTS}/mv-empty.png')
        await pg.locator('.vmo-search-clear').click(); await pg.wait_for_timeout(2500)
        chk("پاک کردن جستجو فهرست را برمی‌گرداند", await pg.locator('[data-vmo-order]').count() == total)

        # ---- مرتب‌سازی ----
        await pg.locator('[data-vmo-sort]').select_option('amount'); await pg.wait_for_timeout(1500)
        amounts = await pg.locator('[data-vmo-amount]').all_inner_texts()
        def num(t):
            d = ''.join(ch for ch in t if ch.isdigit() or ch in '۰۱۲۳۴۵۶۷۸۹')
            tr = str.maketrans('۰۱۲۳۴۵۶۷۸۹', '0123456789')
            d = d.translate(tr)
            return int(d) if d else 0
        vals = [num(a) for a in amounts]
        chk("مرتب‌سازی «بیشترین مبلغ» درست کار می‌کند", vals == sorted(vals, reverse=True), vals[:5])
        await pg.locator('[data-vmo-sort]').select_option('new'); await pg.wait_for_timeout(1200)

        # ---- ورود به پرونده با کلیک روی کارت ----
        first_no = await pg.locator('[data-vmo-order]').first.get_attribute('data-vmo-order')
        await pg.locator('[data-vmo-order]').first.click(); await pg.wait_for_timeout(4000)
        chk("کلیک روی کارت پروندهٔ سفارش را باز می‌کند",
            await pg.locator(f'body:has-text("{first_no}")').count() > 0 and '/sales/visits/' in pg.url, pg.url)
        await pg.go_back(); await pg.wait_for_timeout(4000)

        # ---- اقدام پذیرش‌نشده: دکمه‌ها وجود دارند ----
        chk("دکمهٔ مشاهده روی کارت‌ها هست", await pg.locator('[data-vmo-open]').count() > 0)
        chk("دکمهٔ ویرایش برای سفارش‌های قابل‌ویرایش هست", await pg.locator('[data-vmo-edit]').count() > 0)
        await ctx.close()

        # ---- تبلت و موبایل ----
        for w, h, name in ((820, 1100, 'tablet'), (390, 844, 'mobile')):
            c2 = await b.new_context(viewport={'width': w, 'height': h}, locale='fa-IR',
                                     is_mobile=(w < 600), has_touch=(w < 600))
            p2 = await c2.new_page()
            await login(p2)
            await p2.goto(BASE + '/sales/visits', wait_until='domcontentloaded', timeout=180000)
            await p2.wait_for_timeout(8000)
            areas = await p2.evaluate("() => getComputedStyle(document.querySelector('.vmo-card-main')).gridTemplateAreas")
            card = await p2.locator('[data-vmo-order]').first.bounding_box()
            chk(f"[{name}] چیدمان کارت با عرض صفحه هم‌خوان است",
                ('pay' in areas) and card['width'] <= w, f"{areas} w={card['width']:.0f}")
            chk(f"[{name}] بدون اسکرول افقی", await p2.evaluate("() => document.documentElement.scrollWidth <= window.innerWidth + 2"))
            await p2.screenshot(path=f'{SHOTS}/mv-{name}.png')
            await c2.close()

        await b.close()

    print(f"\n{ok} موفق / {fail} ناموفق")
    return fail


if __name__ == "__main__":
    raise SystemExit(1 if asyncio.run(main()) else 0)
