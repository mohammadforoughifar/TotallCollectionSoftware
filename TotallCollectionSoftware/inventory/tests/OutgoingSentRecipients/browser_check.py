"""Offline Chromium checks: actual outgoing Razor + production styles/fonts.

First run the .NET suite with an evidence directory, then:
    python browser_check.py /path/to/evidence
Requires Playwright/Chromium. Avatars are synthetic; HTTP is blocked.
This is not a live Blazor/WASM or production photo/API test.
"""
from pathlib import Path
import base64
import json
import mimetypes
import re
import sys
from playwright.sync_api import sync_playwright

ROOT = Path(__file__).resolve().parents[2]
OUT = Path(sys.argv[1]).resolve()
CLIENT = ROOT / 'src/Inventory.Client/wwwroot'


def embedded_styles(relative):
    path = CLIENT / relative

    def asset(match):
        source = match.group(1).strip(' \"\'')
        if source.startswith('data:'):
            return match.group(0)
        file = (path.parent / source.split('?')[0]).resolve()
        assert file.is_relative_to(CLIENT.resolve()) and file.is_file(), source
        mime = mimetypes.guess_type(file)[0] or 'application/octet-stream'
        encoded = base64.b64encode(file.read_bytes()).decode()
        return f'url("data:{mime};base64,{encoded}")'

    return re.sub(r'url\(([^)]+)\)', asset, path.read_text())


def avatar(match):
    value = int(match.group(1)) if match.group(1) else 0
    colors = ['#6374b8', '#369b91', '#b87f67', '#9867ad', '#688baa']
    color = colors[value % len(colors)]
    svg = f'<svg xmlns="http://www.w3.org/2000/svg" width="80" height="80" viewBox="0 0 80 80"><rect width="80" height="80" fill="{color}"/><circle cx="40" cy="29" r="14" fill="#f2dac7"/><path d="M11 82c1-24 13-35 29-35s28 11 29 35" fill="#f8fafc"/><path d="M26 29c-6-26 31-28 29 0-5-3-8-10-9-12-4 8-12 10-20 12" fill="#344155"/></svg>'
    return 'data:image/svg+xml;base64,' + base64.b64encode(svg.encode()).decode()


markup = (OUT / 'outgoing-cartable-rendered.html').read_text()
markup = re.sub(r'https://api\.test\.invalid/(?:api/auth/users/photo/(\d+)\?t=\d+|uploads/users/default\.jpg)', avatar, markup)
styles = '\n'.join(embedded_styles(path) for path in ['css/bootstrap.min.css', 'icons/bootstrap-icons.css', 'css/app.css', 'css/letters.css'])
# Only the outer page scaffold is synthetic; no row-layout overrides are added.
page_html = '''<!doctype html><html lang="fa" dir="rtl"><meta charset="utf-8"><meta name="viewport" content="width=device-width, initial-scale=1"><title>گیرندگان و امضاکنندگان نامهٔ صادره — پیش‌نمایش آزمایشی</title><style>''' + styles + '''
body{margin:0;padding:12px;background:#f4f5fb}.test-note{font-size:12px;color:#64748b;margin:0 0 12px}
</style><p class="test-note">پیش‌نمایش آفلاین با اطلاعات و عکس‌های ساختگی — گیرندگان اصلی و امضاکنندگان کنار هم؛ هر شخص یک عکس و مقصد بیرونی جداگانه</p>''' + markup + '</html>'
preview = OUT / 'outgoing-recipient-signer-preview.html'
preview.write_text(page_html)
results = []
counts = [1, 1, 1, 2, 3, 7, 15, 1000, 1005, 0, 2, 3]
# Both nonempty roles must be represented within the visible three-photo cap.
roles = [(True, False), (False, True), (True, True), (True, True), (True, True),
         (True, True), (True, True), (True, True), (True, True), (False, False),
         (False, True), (True, False)]
with sync_playwright() as playwright:
    browser = playwright.chromium.launch(headless=True, args=['--no-sandbox'])
    page = browser.new_page()
    page.route('http://**/*', lambda route: route.abort())
    page.route('https://**/*', lambda route: route.abort())
    for width in [320, 360, 390, 480, 481, 600, 768, 1024, 1440]:
        page.set_viewport_size({'width': width, 'height': 1000})
        page.goto(preview.as_uri())
        page.evaluate('document.fonts.ready')
        page.locator('.mail-sent-recipients').last.scroll_into_view_if_needed()
        page.locator('.mail-sent-recipients').first.scroll_into_view_if_needed()
        data = page.evaluate('''() => {
            const rows = [...document.querySelectorAll('.mail-sent-recipients')];
            const bounds = el => { const b = el.getBoundingClientRect(); return {x:b.x,y:b.y,right:b.right,bottom:b.bottom,width:b.width}; };
            return {width:innerWidth,pageOverflow:document.documentElement.scrollWidth>innerWidth+1,
                rows:rows.map(row => {
                    const group=row.querySelector('.letter-recipient-avatars') || row.querySelector('.avt');
                    const body=row.querySelector('.mail-b');
                    const more=group.querySelector('.recipient-avatar-more');
                    const destination=body.querySelector('.outgoing-external-recipient');
                    const name=body.querySelector('.who-val');
                    const controls=[row.querySelector('.outgoing-sent-select'),group,row.querySelector('.dd')].filter(Boolean).map(bounds);
                    const controlsFit=controls.every(a=>a.x>=bounds(row).x && a.right<=bounds(row).right)
                        && controls.every((a,i)=>controls.slice(i+1).every(b=>a.right<=b.x+1 || b.right<=a.x+1));
                    return {row:bounds(row),group:bounds(group),body:bounds(body),controlsFit,overflow:row.scrollWidth>row.clientWidth+1,
                        photos:group.querySelectorAll('img').length,loaded:[...group.querySelectorAll('img')].every(img=>img.complete&&img.naturalWidth>0),
                        roles:[...group.querySelectorAll('.recipient-avatar')].map(el=>el.getAttribute('aria-label')),
                        groupLabel:group.getAttribute('aria-label'),groupTooltip:group.getAttribute('title'),caption:name.textContent,
                        more:more?.textContent.trim() || '',moreLabel:more?.getAttribute('aria-label') || '',
                        moreFits:!more || more.querySelector('bdi').getBoundingClientRect().width<=more.clientWidth+1,
                        nameFits:bounds(name).right<=bounds(body).right+1 && bounds(name).x>=bounds(body).x-1,
                        destination:destination?.textContent || '',destinationFits:!destination || bounds(destination).width<=bounds(body).width+1};
                })};
        }''')
        assert len(data['rows']) == len(counts), data
        assert not data['pageOverflow'], data
        for row, count, (has_primary, has_signer) in zip(data['rows'], counts, roles):
            assert not row['overflow'], data
            assert row['group']['width'] <= 96.5, data
            assert row['photos'] == min(count, 3), data
            assert any('گیرندهٔ اصلی' in label for label in row['roles']) == has_primary, data
            assert any('امضاکننده' in label for label in row['roles']) == has_signer, data
            if count:
                assert 'گیرندگان' in row['groupLabel'] if has_primary else 'امضاکنندگان' in row['groupLabel'], data
                assert row['groupTooltip'].count(' — ') <= 12, data
            assert row['loaded'] and row['moreFits'] and row['nameFits'] and row['destinationFits'] and row['controlsFit'], data
            assert row['body']['width'] > 100, data
            if width <= 480:
                assert row['body']['y'] >= row['group']['bottom'] - 1, data
            else:
                assert row['body']['right'] <= row['group']['x'] + 1, data
            assert bool(row['destination']) == (count > 0), data
            if count > 0:
                assert 'مقصد بیرونی:' in row['destination'], data
            if count == 1005:
                assert row['more'] == '۹۹۹+' and '۱۰۰۲' in row['moreLabel'], data
        results.append(data)
        if width in [390, 1440]:
            page.screenshot(path=str(OUT / f'outgoing-recipient-signer-{width}.png'), full_page=True)
            page.locator('.mail-sent-recipients').last.scroll_into_view_if_needed()
            page.screenshot(path=str(OUT / f'outgoing-recipient-signer-{width}-overflow.png'), full_page=True)
    page.emulate_media(reduced_motion='reduce')
    assert page.locator('.recipient-avatar').first.evaluate('(el)=>getComputedStyle(el).transitionDuration') == '0s'
    browser.close()
(OUT / 'browser-checks.json').write_text(json.dumps({
    'viewports': results, 'reduced_motion_passed': True,
    'styles': 'production bootstrap + app + letters + icons + embedded font weights',
    'mode': 'offline actual rendered Razor with synthetic photos; not live Blazor/WASM or production HTTP/SQL'
}, ensure_ascii=False, indent=2) + '\n')
print(f'PASS: {len(results)} widths / {len(results) * len(counts)} outgoing rows; no page/row overflow or avatar-text/control overlap; usable text widths; exact bounded photo counts with both roles visible and bounded role tooltips; external destination and counters fit; reduced motion.')
