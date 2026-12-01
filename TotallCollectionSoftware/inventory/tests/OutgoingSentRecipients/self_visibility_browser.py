"""Offline current-signer visibility/layout checks using actual rendered Razor.

Run the .NET suite with an evidence directory first, then pass that directory here.
Production CSS/fonts; synthetic portraits; all HTTP blocked. Not live WASM/API.
"""
from pathlib import Path
import base64
import json
import mimetypes
import re
import sys
from playwright.sync_api import sync_playwright

ROOT = Path(__file__).resolve().parents[2]
CLIENT = ROOT / 'src/Inventory.Client/wwwroot'
OUT = Path(sys.argv[1]).resolve()


def embedded_style(relative):
    path = CLIENT / relative

    def replace(match):
        source = match.group(1).strip(' \"\'')
        if source.startswith('data:'):
            return match.group(0)
        asset = (path.parent / source.split('?')[0]).resolve()
        assert asset.is_relative_to(CLIENT.resolve()) and asset.is_file(), source
        mime = mimetypes.guess_type(asset)[0] or 'application/octet-stream'
        return 'url("data:' + mime + ';base64,' + base64.b64encode(asset.read_bytes()).decode() + '")'

    return re.sub(r'url\(([^)]+)\)', replace, path.read_text())


def portrait(value):
    color = ['#6374b8', '#369b91', '#b87f67', '#9867ad', '#688baa'][value % 5]
    svg = f'<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 80 80"><rect width="80" height="80" fill="{color}"/><circle cx="40" cy="29" r="14" fill="#f2dac7"/><path d="M11 82c1-24 13-35 29-35s28 11 29 35" fill="#f8fafc"/><path d="M26 29c-6-26 31-28 29 0-5-3-8-10-9-12-4 8-12 10-20 12" fill="#344155"/></svg>'
    return 'data:image/svg+xml;base64,' + base64.b64encode(svg.encode()).decode()


styles = '\n'.join(embedded_style(path) for path in ['css/bootstrap.min.css', 'icons/bootstrap-icons.css', 'css/app.css', 'css/letters.css'])


def preview(markup, label, filename):
    markup = re.sub(r'(<img[^>]*?)src="https://api\.test\.invalid/api/auth/users/photo/(\d+)\?t=\d+"',
                    lambda match: match.group(1) + f'data-login-user="{match.group(2)}" src="{portrait(int(match.group(2)))}"', markup)
    markup = markup.replace('https://api.test.invalid/uploads/users/default.jpg', portrait(0))
    html = '<!doctype html><html lang="fa" dir="rtl"><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1"><title>' + label + '</title><style>' + styles + '''
body{margin:0;padding:12px;background:#f4f5fb}.test-note{font-size:12px;color:#64748b;margin:0 0 12px}
</style><p class="test-note">''' + label + ' — پیش‌نمایش آزمایشی با اطلاعات و عکس‌های ساختگی</p>' + markup + '</html>'
    path = OUT / filename
    path.write_text(html)
    return path


fixtures = json.loads((OUT / 'self-browser-cases.json').read_text())
widths = [320, 360, 390, 480, 481, 600, 768, 1024, 1440]
results = []
with sync_playwright() as playwright:
    browser = playwright.chromium.launch(headless=True, args=['--no-sandbox'])
    page = browser.new_page()
    page.route('http://**/*', lambda route: route.abort())
    page.route('https://**/*', lambda route: route.abort())
    for fixture in fixtures:
        folder = fixture['folder']
        path = preview((OUT / fixture['filename']).read_text(),
                       'کارتابل ' + ('صادره' if folder == 'sent' else 'امضا'), f'self-{folder}-preview.html')
        for width in widths:
            page.set_viewport_size({'width': width, 'height': 1000})
            page.goto(path.as_uri())
            page.evaluate('document.fonts.ready')
            data = page.evaluate('''() => {
                const bounds = el => {const b=el.getBoundingClientRect();return {x:b.x,y:b.y,right:b.right,bottom:b.bottom,width:b.width,height:b.height};};
                return {width:innerWidth,pageOverflow:document.documentElement.scrollWidth>innerWidth+1,
                    rows:[...document.querySelectorAll('.mail[data-avatar-context]')].map(row => {
                        const group=row.querySelector('.letter-recipient-avatars') || row.querySelector('.avt');
                        const body=row.querySelector('.mail-b'), name=body.querySelector('.who-val');
                        const select=row.querySelector('.outgoing-sent-select'), menu=row.querySelector('.dd');
                        const controls=[select,group,menu].filter(Boolean).map(bounds);
                        const more=group?.querySelector('.recipient-avatar-more');
                        return {row:bounds(row),body:bounds(body),group:group?bounds(group):null,select:select?bounds(select):null,
                            noAvatar:row.classList.contains('mail-outgoing-no-avatar'),
                            overflow:row.scrollWidth>row.clientWidth+1,
                            photos:[...row.querySelectorAll('img')].map(img=>Number(img.dataset.loginUser)),
                            loaded:[...row.querySelectorAll('img')].every(img=>img.complete&&img.naturalWidth>0),
                            groupLabel:group?.getAttribute('aria-label') || '',
                            controlsFit:controls.every(a=>a.x>=bounds(row).x-1&&a.right<=bounds(row).right+1)
                                &&controls.every((a,i)=>controls.slice(i+1).every(b=>a.right<=b.x+1||b.right<=a.x+1)),
                            nameFits:bounds(name).x>=bounds(body).x-1 && bounds(name).right<=bounds(body).right+1,
                            more:more?.textContent.trim() || '',moreLabel:more?.getAttribute('aria-label') || '',
                            moreFits:!more || more.querySelector('bdi').getBoundingClientRect().width<=more.clientWidth+1};
                    })};
            }''')
            assert len(data['rows']) == len(fixture['cases']) and not data['pageOverflow'], (folder, data)
            for row, expected in zip(data['rows'], fixture['cases']):
                assert row['photos'] == expected['visible'], (folder, width, expected, row)
                assert row['noAvatar'] == expected['noAvatar'], (folder, width, expected, row)
                assert row['loaded'] and not row['overflow'] and row['controlsFit'] and row['nameFits'] and row['moreFits'], (folder, width, expected, row)
                assert row['body']['width'] > 100, (folder, width, expected, row)
                assert len(row['photos']) <= 3, (folder, width, expected, row)
                if expected['noAvatar']:
                    assert row['group'] is None, (folder, width, expected, row)
                    # No empty avatar row is left above the text on mobile.
                    assert row['body']['y'] - row['row']['y'] < 25, (folder, width, expected, row)
                elif row['group']:
                    assert row['group']['width'] <= 96.5, (folder, width, expected, row)
                    if width <= 480:
                        assert row['body']['y'] >= row['group']['bottom'] - 1, (folder, width, expected, row)
                    else:
                        assert row['body']['right'] <= row['group']['x'] + 1, (folder, width, expected, row)
                if expected['total'] == 1005:
                    assert row['more'] == '۹۹۹+' and '۱۰۰۲' in row['moreLabel'], (folder, width, expected, row)
            results.append({'folder': folder, **data})
            if width in [390, 1440]:
                page.screenshot(path=str(OUT / f'self-{folder}-{width}.png'), full_page=True)
                page.locator('.mail[data-avatar-context]').last.scroll_into_view_if_needed()
                page.screenshot(path=str(OUT / f'self-{folder}-{width}-overflow.png'), full_page=True)
        page.emulate_media(reduced_motion='reduce')
        assert page.locator('.recipient-avatar').first.evaluate('(el)=>getComputedStyle(el).transitionDuration') == '0s'
        page.emulate_media(reduced_motion='no-preference')

    # Full detail reader is production markup; assert its new complete roster has
    # all real fixture identities, no max-three cap and no hidden self participant.
    detail_path = preview((OUT / 'outgoing-complete-detail-rendered.html').read_text(), 'جزئیات نامه؛ همهٔ افراد گردش', 'complete-detail-preview.html')
    detail_results = []
    for width in widths:
        page.set_viewport_size({'width': width, 'height': 1000})
        page.goto(detail_path.as_uri())
        page.evaluate('document.fonts.ready')
        roster = page.locator('.outgoing-circulation-people')
        roster.scroll_into_view_if_needed()
        data = roster.evaluate('''el => ({width:innerWidth,overflow:el.scrollWidth>el.clientWidth+1,
            people:[...el.querySelectorAll('img')].map(img=>Number(img.dataset.loginUser)),
            photosLoaded:[...el.querySelectorAll('img')].every(img=>img.complete&&img.naturalWidth>0),
            rowsFit:[...el.querySelectorAll('.pp')].every(p=>p.scrollWidth<=p.clientWidth+1)})''')
        assert sorted(data['people']) == [11, 21, 22, 23, 24, 31, 32, 41] and data['photosLoaded'] and data['rowsFit'] and not data['overflow'], data
        detail_results.append(data)
        if width in [390, 1440]:
            page.screenshot(path=str(OUT / f'complete-detail-{width}.png'), full_page=True)
    browser.close()
(OUT / 'self-browser-checks.json').write_text(json.dumps({
    'lists': results, 'detail_rosters': detail_results, 'reduced_motion_passed': True,
    'mode': 'actual rendered Razor and production styles/fonts; synthetic portraits, blocked HTTP; not live WASM/API/SQL'
}, ensure_ascii=False, indent=2) + '\n')
print(f'PASS: sent/signing {len(widths)} widths / {sum(len(item["rows"]) for item in results)} rows; exact self/other photo identities, no empty avatar frames/space, no overflow/overlap; complete detail roster at {len(detail_results)} widths; reduced motion.')
