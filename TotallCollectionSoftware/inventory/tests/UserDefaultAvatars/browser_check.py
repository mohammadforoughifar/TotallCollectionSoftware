#!/usr/bin/env python3
"""Real Razor and shared handlers, production styles, controller-produced image bytes.
All HTTP image responses are intercepted fixture data; never contacts a live app.
Usage: python browser_check.py ARTIFACTS_DIR INVENTORY_ROOT
"""
import base64
import json
import re
import sys
from pathlib import Path
from urllib.parse import urlparse
from playwright.sync_api import sync_playwright

out = Path(sys.argv[1]).resolve()
root = Path(sys.argv[2]).resolve() if len(sys.argv) > 2 else Path(__file__).resolve().parents[2]
fragments = json.loads((out / 'fragments.json').read_text())
responses = json.loads((out / 'image-responses.json').read_text())
default = (out / 'default-data-url.txt').read_text()
client = root / 'src/Inventory.Client/wwwroot'
def embedded_styles(relative):
    import mimetypes
    path = client / relative
    def asset(match):
        source = match.group(1).strip(' \\\"\\\'')
        if source.startswith('data:'):
            return match.group(0)
        file = (path.parent / source.split('?')[0]).resolve()
        assert file.is_relative_to(client.resolve()) and file.is_file(), source
        mime = mimetypes.guess_type(file)[0] or 'application/octet-stream'
        return 'url("data:' + mime + ';base64,' + base64.b64encode(file.read_bytes()).decode() + '")'
    return re.sub(r'url\(([^)]+)\)', asset, path.read_text(encoding='utf-8-sig'))
# Match production stylesheet order, including Bootstrap's box-sizing reset.
css = '\n'.join(embedded_styles(p) for p in ['css/bootstrap.min.css', 'icons/bootstrap-icons.css', 'css/app.css'])
css += '\nbody{margin:0;padding:20px;background:#f6f7fb;color:#23314c;direction:rtl}.test-grid{display:grid;grid-template-columns:repeat(auto-fit,minmax(120px,1fr));gap:14px}.test-cell{padding:14px;background:white;border-radius:14px;min-width:0;display:flex;align-items:center;justify-content:center;min-height:80px}.test-cell span{font-size:12px}.tile-grid{display:flex;flex-wrap:wrap;gap:20px}.ss-menu{position:relative!important;top:auto!important;left:auto!important;right:auto!important;width:100%!important}.pop-overlay{display:none!important}.ss,.mss{width:100%;max-width:500px}.case-heading{font:700 14px sans-serif;margin:0 0 10px}.form-tile{width:120px;display:flex;flex-direction:column;align-items:center;gap:12px}'
checks = []
requests = []
errors = []

def check(condition, label):
    assert condition, label
    checks.append(label)
    print('PASS:', label)

def document(markup):
    return '<!doctype html><html lang="fa" dir="rtl"><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1"><style>' + css + '</style><body>' + markup + '</body></html>'

def tile(fragment):
    found = re.search(r'<div class="pp-preview">(.*?)</div>', fragment, re.S)
    assert found
    return '<div class="pp-preview">' + found.group(1) + '</div>'

with sync_playwright() as p:
    browser = p.chromium.launch(headless=True, args=['--no-sandbox'])
    context = browser.new_context(viewport={'width': 1024, 'height': 800}, reduced_motion='reduce')
    page = context.new_page()
    page.on('pageerror', lambda err: errors.append(str(err)))
    def handle(route):
        requests.append(route.request.url)
        path = urlparse(route.request.url).path
        # Explicit connection failure, plus 401/404/500 and malformed responses.
        if path == '/api/auth/users/photo/73':
            route.abort('failed')
            return
        image = responses.get(path)
        if image:
            route.fulfill(status=image['Status'], content_type=image['ContentType'], body=base64.b64decode(image['Base64']))
        else:
            route.abort('blockedbyclient')
    context.route('**/*', handle)
    avatar_keys = [k for k in fragments if re.fullmatch(r'(?:login|system)-\d+|no-id--?\d+', k)]
    markup = '<main class="test-grid">' + ''.join('<div class="test-cell" id="' + k + '">' + fragments[k] + '</div>' for k in avatar_keys) + '</main>'
    (out / 'browser-matrix.html').write_text(document(markup))
    page.set_content(document(markup), wait_until='load')
    page.wait_for_function('Array.from(document.images).every(i=>i.complete&&i.naturalWidth>1)')
    for key in avatar_keys:
        image = page.locator('#' + key + ' img')
        result = image.evaluate('(i)=>({src:i.src,w:i.naturalWidth,h:i.naturalHeight,default:i.dataset.defaultAvatar,handler:typeof i.onerror,load:typeof i.onload})')
        check(result['w'] > 1 and result['h'] > 1, key + ': image decodes visibly, not a blank/broken pixel')
        if key in ['login-11', 'system-11']:
            check(result['src'].startswith('https://api.test.invalid/') and result['w'] == 300, key + ': valid personal image is not replaced')
        elif key in ['login-12', 'login-13', 'login-999', 'system-12', 'system-13']:
            check(result['src'].startswith('https://api.test.invalid/') and result['w'] == 128, key + ': controller delivers the shared SVG with correct content type')
        else:
            check(result['src'] == default and result['w'] == 128, key + ': same local fallback survives missing network/error/legacy pixel')
    # Compare actual decoded pixels, not just dimensions/URLs, across API and inline.
    pixels = page.evaluate('''() => {
        const result={}; for(const id of ['login-12','login-13','system-12','login-71','login-401','no-id-0']){
            const i=document.querySelector('#'+id+' img'), c=document.createElement('canvas');
            c.width=128;c.height=128;
            // Cross-origin API responses cannot be read without CORS; inspect a
            // data-URI copy of the exact controller bytes separately below.
            if(i.src.startsWith('data:')) {c.getContext('2d').drawImage(i,0,0,128,128);result[id]=c.toDataURL();}
        }return result;
    }''')
    check(len(set(pixels.values())) == 1, 'legacy/error/no-ID fallbacks decode to pixel-identical portraits')
    # Exact endpoint byte equality was asserted in C#; inspect actual default contrast.
    contrast = page.locator('#no-id-0 img').evaluate('''i=>{const c=document.createElement('canvas');c.width=128;c.height=128;const x=c.getContext('2d');x.drawImage(i,0,0);return [Array.from(x.getImageData(64,45,1,1).data),Array.from(x.getImageData(10,40,1,1).data)]}''')
    check(contrast[0] != contrast[1] and contrast[0][3] == 255, 'default has a visible opaque head against a contrasting background')
    # Prove 1px HTTP200 is handled by onload, even with no error event.
    pixel_png = page.evaluate('()=>{const c=document.createElement("canvas");c.width=c.height=1;const x=c.getContext("2d");x.fillStyle="white";x.fillRect(0,0,1,1);return c.toDataURL()}')
    page.locator('#login-71 img').evaluate('(i,src)=>{window.pixelErrors=0;i.addEventListener("error",()=>window.pixelErrors++);i.src=src;}', pixel_png)
    page.wait_for_function('(d)=>document.querySelector("#login-71 img").src===d&&document.querySelector("#login-71 img").naturalWidth===128', arg=default)
    check(page.evaluate('window.pixelErrors') == 0, 'successful legacy 1x1 image is repaired through load, not merely HTTP error handling')
    # Same DOM node is reused by Blazor on parameter changes; handlers must survive.
    image = page.locator('#login-404 img')
    image.evaluate('i=>i.src="https://api.test.invalid/api/auth/users/photo/11?t=991"')
    page.wait_for_function('document.querySelector("#login-404 img").naturalWidth===300')
    image.evaluate('i=>i.src="https://api.test.invalid/api/auth/users/photo/500?t=992"')
    page.wait_for_function('(d)=>{let i=document.querySelector("#login-404 img");return i.src===d&&i.naturalWidth===128}', arg=default)
    check(image.evaluate('i=>typeof i.onerror==="function"&&typeof i.onload==="function"'), 'reused image still falls back after saved-photo/identity/cache-key changes')
    # Simulate a blocked/invalid fallback: the guarded handler never retries itself.
    guard = page.evaluate('''() => {
        const i=document.createElement('img');i.dataset.defaultAvatar='data:image/svg+xml;base64,invalid';
        i.src=i.dataset.defaultAvatar;
        const handler=document.querySelector('#no-id-0 img').getAttribute('onerror');
        let writes=0; const original=i.src;
        Object.defineProperty(i,'src',{get:()=>original,set:()=>writes++});
        const f=new Function(handler); for(let n=0;n<20;n++) f.call(i);return writes;
    }''')
    check(guard == 0, 'failed fallback is guarded against an endless image retry loop')
    check(not any('/uploads/users/default.jpg' in u or '/photo/0' in u or '/photo/-' in u for u in requests), 'browser never requests old deployment default or fabricated/nonpositive identity')
    for width in [320, 360, 390, 480, 768, 1024, 1440]:
        page.set_viewport_size({'width': width, 'height': 900})
        check(page.evaluate('document.documentElement.scrollWidth<=innerWidth+1'), f'{width}px: shared-avatar matrix stays within viewport')
    page.screenshot(path=str(out / 'avatar-matrix.png'), full_page=True)

    form_keys = ['login-new','login-edit','login-edit-missing','login-pending','system-new','system-edit','quick-user-new']
    form_markup = '<div class="tile-grid">' + ''.join('<section class="form-tile" id="' + k + '">' + tile(fragments[k]) + '</section>' for k in form_keys) + '</div>'
    page.set_content(document(form_markup), wait_until='load')
    page.wait_for_function('Array.from(document.images).every(i=>i.complete&&i.naturalWidth>1)')
    for key in form_keys:
        result = page.locator('#' + key + ' img').evaluate('i=>({src:i.src,w:i.naturalWidth,box:i.getBoundingClientRect().width})')
        check(result['w'] > 1 and 60 <= result['box'] <= 74, key + ': actual form preview fills its 72px tile without blank icon')
        if key.endswith('new'):
            check(result['src'] == default, key + ': new forms all share the exact common default')
        elif key == 'login-pending':
            check(result['src'].startswith('data:image/png;base64,'), 'pending selection remains separate from the common fallback')
        elif key == 'system-edit':
            check('/api/SystemUsers/photo/11' in result['src'], 'system edit preserves the system-user namespace')
        else:
            check('/api/auth/users/photo/' in result['src'], key + ': edit preview uses saved login identity')
    page.screenshot(path=str(out / 'form-tiles.png'), full_page=True)
    for key in ['search-options', 'multi-options', 'multi-selected']:
        page.set_content(document(fragments[key]), wait_until='load')
        # lazy-loaded option images are now on screen.
        page.wait_for_function('Array.from(document.images).every(i=>i.complete&&i.naturalWidth>1)')
        check(page.locator('img').count() == 2 and page.locator('img[data-default-avatar]').count() == 2, key + ': selected/options display both user photos without adding generic-item images')
        page.screenshot(path=str(out / (key + '.png')), full_page=True)
    check(not errors, 'no JavaScript errors from real fallback handlers')
    browser.close()

(out / 'browser-checks.json').write_text(json.dumps({'count': len(checks), 'checks': checks, 'requests': requests, 'page_errors': errors,
    'limitations': 'Rendered production Razor/handlers/styles with mocked HTTP carrying actual controller-result bytes; not a production endpoint or full WASM session.'}, ensure_ascii=False, indent=2))
print(f'ALL {len(checks)} DEFAULT-AVATAR BROWSER CHECKS PASSED.')
