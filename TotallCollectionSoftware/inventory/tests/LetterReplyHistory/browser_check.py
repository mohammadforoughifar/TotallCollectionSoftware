#!/usr/bin/env python3
"""Interactive real-Razor browser checks; all data/API responses are synthetic."""
import argparse, json
from pathlib import Path
from playwright.sync_api import sync_playwright, expect

p = argparse.ArgumentParser()
p.add_argument('--url', default='http://127.0.0.1:5187')
p.add_argument('--output', default='artifacts/browser')
a = p.parse_args()
out = Path(a.output); out.mkdir(parents=True, exist_ok=True)
checks = []
def check(condition, label):
    if not condition: raise AssertionError(label)
    checks.append(label)

def no_overflow(page, label):
    dims = page.evaluate('''() => ({width:innerWidth, scroll:document.documentElement.scrollWidth,
      bad:[...document.querySelectorAll('.letter-conversation,.lc-message,.lc-compose,.lc-input')].filter(e=>{const r=e.getBoundingClientRect();return r.left < -1 || r.right > innerWidth+1;}).map(e=>e.className)})''')
    check(dims['scroll'] <= dims['width'] + 1 and not dims['bad'], label + ': no horizontal overflow/clipped conversation')

with sync_playwright() as pw:
    browser = pw.chromium.launch(headless=True, args=['--no-sandbox'])
    page = browser.new_page(viewport={'width': 1060, 'height': 1000}, reduced_motion='reduce')
    errors=[]
    page.on('pageerror', lambda e: errors.append(str(e)))
    page.on('console', lambda m: errors.append(m.text) if m.type=='error' else None)
    page.goto(a.url, wait_until='networkidle')
    expect(page.locator('[data-reply-id="4"]')).to_be_visible()
    for kind in ['inner','incoming','outgoing']:
        page.get_by_label('نوع نامه').select_option(kind)
        expect(page.locator(f'[data-letter-conversation="{kind}"]')).to_be_visible()
        expect(page.locator('.lc-message')).to_have_count(3)
        check(page.locator('.lc-private').count()==2, kind+': public and private rows render with different badges')
        for width in [320,375,480,768,1060,1440]:
            page.set_viewport_size({'width':width,'height':1000})
            no_overflow(page, f'{kind}/{width}')
            check(page.locator('.lc-input').get_attribute('maxlength') == '4000', f'{kind}/{width}: bounded plain-text composer')
        page.set_viewport_size({'width':1060,'height':1000})
        page.get_by_role('button',name='نمایش پاسخ‌های قدیمی‌تر',exact=True).click()
        expect(page.locator('.lc-message')).to_have_count(4)
        check(page.get_by_text('زمان پاسخ قبلی ثبت نشده',exact=True).count()==1, kind+': older legacy row keeps unknown timestamp')
        page.locator('[data-reply-id="3"] .lc-reply').click()
        expect(page.locator('.lc-input')).to_be_focused()
        privacy=page.locator('.lc-privacy input')
        check(privacy.is_checked() and privacy.is_disabled(), kind+': private reply locks audience and focuses composer')
        text=f'پیگیری برنامهٔ اجرایی — {kind}'
        page.locator('.lc-input').fill(text)
        page.locator('.lc-send').click()
        expect(page.locator('.lc-message .lc-text',has_text=text)).to_have_count(1)
        expect(page.locator('.lc-input')).to_have_value('')
        check(page.locator('.lc-message').count()==5, kind+': threaded submit appends without replacing earlier rows')
        page.screenshot(path=str(out/f'{kind}-thread-desktop.png'),full_page=True)
        page.locator('[data-test="reset"]').click()
        expect(page.locator('.lc-message')).to_have_count(3)
    # A committed submission whose acknowledgement is lost must reuse its key.
    page.get_by_label('نوع نامه').select_option('inner')
    page.locator('[data-reply-id="2"] .lc-reply').click()
    check(not page.locator('.lc-privacy input').is_disabled(), 'public parent may be narrowed privately')
    page.locator('.lc-privacy input').check()
    page.locator('.lc-input').fill('پاسخی که تأیید ثبت آن موقتاً دریافت نمی‌شود')
    page.locator('[data-test="lost-ack"]').click()
    page.locator('.lc-send').click()
    expect(page.locator('.lc-compose .lc-error')).to_contain_text('بدون ثبت تکراری')
    check(page.locator('.lc-input').input_value()!='', 'ambiguous acknowledgement retains typed draft')
    page.locator('.lc-send').click()
    expect(page.locator('.lc-message .lc-text',has_text='پاسخی که تأیید ثبت آن')).to_have_count(1)
    check(page.locator('[data-reply-id="5"]').count()==1 and page.locator('[data-reply-id="6"]').count()==0, 'browser retry resolves to one message, not two')
    # Refresh failure, explicit retry and empty state.
    page.locator('[data-test="load-error"]').click()
    expect(page.locator('.lc-error')).to_contain_text('دریافت پاسخ‌ها انجام نشد')
    check(page.locator('.lc-message').count()==0 and page.locator('.lc-compose').count()==0, 'failed refresh clears stale private rows and compose permission')
    page.get_by_role('button',name='تلاش دوباره',exact=True).click()
    expect(page.locator('[data-reply-id="5"]')).to_be_visible()
    page.locator('[data-test="empty"]').click()
    expect(page.get_by_text('هنوز پاسخی برای نمایش ندارید',exact=True)).to_be_visible()
    check(page.locator('.lc-send').is_disabled(), 'empty composer blocks blank submission')
    page.screenshot(path=str(out/'empty-state.png'),full_page=True)
    # Account changes, quotes and messages are supplied only by the current session.
    page.locator('[data-test="reset"]').click()
    expect(page.locator('[data-reply-id="4"]')).to_be_visible()
    page.locator('[data-test="other-user"]').click()
    expect(page.locator('.lc-message')).to_have_count(1)
    check(page.locator('.lc-private').count()==0 and page.locator('.lc-compose').count()==0, 'switching account removes prior private rows and old composer')
    check(page.locator('.lc-quote').count()==0, 'private parent quotes do not survive account change')
    # Encoding through an actual browser send, not only static HTML.
    page.locator('[data-test="reset"]').click()
    expect(page.locator('.lc-message')).to_have_count(3)
    attack='<script>window.replyXss=true</script><img src=x onerror="window.replyXss=true">'
    page.locator('.lc-input').fill(attack)
    page.locator('.lc-send').click()
    expect(page.locator('.lc-message .lc-text',has_text=attack)).to_have_count(1)
    check(page.evaluate('window.replyXss !== true') and page.locator('.lc-text script,.lc-text img').count()==0, 'submitted markup is shown as text and never executes')
    # Extremely long unbroken words on narrow screens.
    page.locator('[data-test="long"]').click()
    expect(page.locator('[data-reply-id="4"] .lc-text')).to_contain_text('ژ'*100)
    for width in [320,375,480,768,1060]:
        page.set_viewport_size({'width':width,'height':1000})
        no_overflow(page,f'long-text/{width}')
    page.locator('[data-test="reset"]').click()
    page.set_viewport_size({'width':375,'height':900})
    expect(page.locator('[data-reply-id="4"]')).to_be_visible()
    page.screenshot(path=str(out/'conversation-mobile.png'),full_page=True)
    # Check shared portrait sizing/no reserved suppressed row behavior is changed.
    avatars=page.locator('.lc-message .user-avatar').evaluate_all('(els)=>els.map(e=>({w:e.width,h:e.height,ok:e.complete&&e.naturalWidth>0}))')
    check(all(x['w']==32 and x['h']==32 and x['ok'] for x in avatars), 'detail authors retain compact actual/default photos at 32×32')
    check(not errors, 'interactive browser has no JavaScript/circuit errors: '+str(errors))
    result={'checks':len(checks),'browser':browser.version,'fixture':'real shared Razor, synthetic API and accounts','assertions':checks,'errors':errors}
    (out/'verification.json').write_text(json.dumps(result,ensure_ascii=False,indent=2)+'\n')
    browser.close()
print(f'ALL {len(checks)} interactive browser checks passed.')
