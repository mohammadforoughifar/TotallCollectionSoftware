"""Offline Chromium checks of actual HtmlRenderer output + production letter CSS.

Run the .NET suite first, passing an artifacts directory; then:
  python browser_check.py /path/to/artifacts
Requires Playwright/Chromium. Uses synthetic avatars and never production HTTP.
"""
from pathlib import Path
import base64
import json
import re
import sys
from playwright.sync_api import sync_playwright

ROOT = Path(__file__).resolve().parents[2]
OUT = Path(sys.argv[1]).resolve()
CLIENT = ROOT / 'src/Inventory.Client/wwwroot'
markup = (OUT/'sent-cartable-rendered.html').read_text()
css = (CLIENT/'css/letters.css').read_text()
font = base64.b64encode((CLIENT/'fonts/Vazirmatn-Regular.woff2').read_bytes()).decode()
icon_css = (CLIENT/'icons/bootstrap-icons.css').read_text()
icon_font = base64.b64encode((CLIENT/'icons/fonts/bootstrap-icons.woff2').read_bytes()).decode()
icon_css = re.sub(r'url\([^)]*\)', 'url(data:font/woff2;base64,'+icon_font+')', icon_css)

def avatar(match):
    value = int(match.group(1)) if match.group(1) else 0
    colors = ['#6374b8','#369b91','#b87f67','#9867ad','#688baa']
    color = colors[value % len(colors)]
    svg = f'<svg xmlns="http://www.w3.org/2000/svg" width="80" height="80" viewBox="0 0 80 80"><rect width="80" height="80" fill="{color}"/><circle cx="40" cy="29" r="14" fill="#f2dac7"/><path d="M11 82c1-24 13-35 29-35s28 11 29 35" fill="#f8fafc"/><path d="M26 29c-6-26 31-28 29 0-5-3-8-10-9-12-4 8-12 10-20 12" fill="#344155"/></svg>'
    return 'data:image/svg+xml;base64,'+base64.b64encode(svg.encode()).decode()

markup = re.sub(r'https://api\.test\.invalid/(?:api/auth/users/photo/(\d+)\?t=\d+|uploads/users/default\.jpg)', avatar, markup)
page_html = '''<!doctype html><html lang="fa" dir="rtl"><meta charset="utf-8"><meta name="viewport" content="width=device-width, initial-scale=1"><title>آزمون چیدمان گیرندگان اصلی</title><style>'''+f'''@font-face{{font-family:Vazirmatn;src:url(data:font/woff2;base64,{font})}}*{{box-sizing:border-box}}body{{margin:0;padding:12px;background:#f4f5fb;font-family:Vazirmatn,Tahoma,sans-serif}}.test-note{{font-size:12px;color:#64748b;margin:0 0 12px}}'''+icon_css+css+'''</style><p class="test-note">نمونهٔ آزمایشی با اطلاعات و آواتارهای ساختگی — گیرندگان اصلیِ نامه‌های ارسالی</p>'''+markup+'</html>'
(OUT/'sent-recipient-preview.html').write_text(page_html)

results = []
with sync_playwright() as playwright:
    browser = playwright.chromium.launch(headless=True, args=['--no-sandbox'])
    page = browser.new_page()
    page.route('http://**/*', lambda route: route.abort())
    page.route('https://**/*', lambda route: route.abort())
    for width in [320,360,390,480,768,1024,1440]:
        page.set_viewport_size({'width':width,'height':1000})
        page.goto((OUT/'sent-recipient-preview.html').as_uri())
        page.evaluate('document.fonts.ready')
        data = page.evaluate('''() => {
            const rows = [...document.querySelectorAll('.mail-sent-recipients')];
            const bounds = el => { const b=el.getBoundingClientRect(); return {x:b.x,right:b.right,width:b.width}; };
            return {width:innerWidth, pageOverflow:document.documentElement.scrollWidth>innerWidth+1,
                rows:rows.map(row => { const group=row.querySelector('.letter-recipient-avatars'); const body=row.querySelector('.mail-b');
                    return {row:bounds(row),group:bounds(group),body:bounds(body),overflow:row.scrollWidth>row.clientWidth+1,
                        photos:group.querySelectorAll('img').length,loaded:[...group.querySelectorAll('img')].every(img=>img.complete&&img.naturalWidth>0),
                        more:group.querySelector('.recipient-avatar-more')?.textContent.trim() || '',
                        moreFits:!group.querySelector('.recipient-avatar-more') || group.querySelector('.recipient-avatar-more bdi').getBoundingClientRect().width <= group.querySelector('.recipient-avatar-more').clientWidth+1,
                        nameOverflow:body.querySelector('.who-val')?.scrollWidth>body.querySelector('.who-val')?.clientWidth};
                })};
        }''')
        assert len(data['rows']) == 8, data
        assert not data['pageOverflow'], data
        for row in data['rows']:
            assert not row['overflow'], data
            assert row['group']['width'] <= 96.5, data
            assert row['photos'] <= 3 and row['loaded'] and row['moreFits'], data
            assert row['body']['width'] > 40, data
            assert row['body']['right'] <= row['group']['x'] + 1, data
        results.append(data)
        if width in [390,1440]:
            page.screenshot(path=str(OUT/f'sent-recipients-{width}.png'),full_page=True)
    page.emulate_media(reduced_motion='reduce')
    assert page.locator('.recipient-avatar').first.evaluate('(el)=>getComputedStyle(el).transitionDuration') == '0s'
    browser.close()
(OUT/'browser-checks.json').write_text(json.dumps({'viewports':results,'reduced_motion_passed':True,'mode':'offline actual rendered Razor and production CSS, synthetic photos; not live Blazor/WASM or HTTP/SQL'},ensure_ascii=False,indent=2)+'\n')
print('PASS: 7 widths / 56 rows; no horizontal row/page overflow, no avatar-text overlap, bounded group widths, at most 3 loaded images per row, reduced motion.')
