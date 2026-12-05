"""Build a self-contained, non-interactive application sample from real Razor artifacts.
Usage: python make_preview.py DEFAULT_ARTIFACTS OUTGOING_ARTIFACTS OUTPUT_HTML
Requires beautifulsoup4; browser_check.py/.NET suites produce the input artifacts.
"""
from pathlib import Path
import base64
import html
import json
import mimetypes
import re
import sys
from urllib.parse import urlparse
from bs4 import BeautifulSoup

artifacts, outgoing, output = (Path(x).resolve() for x in sys.argv[1:4])
client = Path(__file__).resolve().parents[2] / 'src/Inventory.Client/wwwroot'
fragments = json.loads((artifacts / 'fragments.json').read_text())
responses = json.loads((artifacts / 'image-responses.json').read_text())
default = (artifacts / 'default-data-url.txt').read_text()
def style(relative):
    path = client / relative
    def asset(match):
        name = match.group(1).strip(' \"\'')
        if name.startswith('data:'): return match.group(0)
        file = (path.parent / name.split('?')[0]).resolve()
        assert file.is_relative_to(client.resolve()) and file.is_file(), name
        return 'url("data:' + (mimetypes.guess_type(file)[0] or 'application/octet-stream') + ';base64,' + base64.b64encode(file.read_bytes()).decode() + '")'
    return re.sub(r'url\(([^)]+)\)', asset, path.read_text(encoding='utf-8-sig'))
styles = '\n'.join(style(f) for f in ['css/bootstrap.min.css','icons/bootstrap-icons.css','css/app.css','css/letters.css'])

def offline(markup):
    soup = BeautifulSoup(markup, 'html.parser')
    for img in soup.select('img'):
        path = urlparse(img.get('src', '')).path
        if path in responses and responses[path]['Status'] == 200:
            r = responses[path]
            img['src'] = 'data:' + r['ContentType'] + ';base64,' + r['Base64']
        elif '/api/auth/users/photo/' in path:
            uid = int(path.rsplit('/', 1)[-1])
            r = responses['/api/auth/users/photo/11']
            img['src'] = 'data:' + r['ContentType'] + ';base64,' + r['Base64'] if uid in [11, 21, 41] else default
        elif img.get('src', '').startswith(('http:', 'https:', '/')):
            img['src'] = default
    # Samples display production markup but must not pretend to save/edit records.
    for control in soup.select('input,button,select,textarea'): control['disabled'] = ''
    for link in soup.select('a[href]'):
        link.attrs.pop('href', None)
    return str(soup)

def photo_pick(key):
    node = BeautifulSoup(fragments[key], 'html.parser').select_one('.photo-pick')
    assert node is not None
    return offline(str(node))

users = '<main class="samples"><div class="sample-grid">'
for title, key in [('کاربر جدید', 'login-new'), ('ویرایش کاربر', 'login-edit'), ('کاربران سیستم', 'system-new')]:
    users += '<section class="sample-card"><h2>' + title + '</h2>' + photo_pick(key) + '</section>'
users += '</div><section class="sample-list">' + offline(fragments['system-list']) + '</section></main>'
sent = offline((outgoing / 'self-sent-rendered.html').read_text())
detail = offline((outgoing / 'outgoing-complete-detail-rendered.html').read_text())

def doc(markup):
    return '<!doctype html><html lang="fa" dir="rtl"><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1"><style>' + styles + '''
body{margin:0;padding:14px;background:#f5f6fb}.samples{max-width:1260px;margin:auto}.sample-grid{display:grid;grid-template-columns:repeat(3,minmax(0,1fr));gap:16px}.sample-card{background:#fff;border:1px solid #e2e6f0;border-radius:18px;padding:20px;min-width:0}.sample-card h2{font-size:16px;font-weight:800;margin:0 0 20px}.sample-card .photo-pick>.d-flex{flex-wrap:wrap}.sample-list{margin-top:22px}.sample-list>.card{padding:0 16px 16px}.sample-card .photo-pick{margin-bottom:0!important}@media(max-width:800px){.sample-grid{grid-template-columns:1fr}.sample-card{padding:16px}}
</style><body>''' + markup + '</body></html>'

font = base64.b64encode((client / 'fonts/Vazirmatn-Regular.woff2').read_bytes()).decode()
header = '''<!doctype html><html lang="fa" dir="rtl"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1"><title>تصویر کاربران</title><style>
@font-face{font-family:Preview;src:url(data:font/woff2;base64,FONT)}*{box-sizing:border-box}body{margin:0;background:#f5f6fb;color:#23314c;font-family:Preview,sans-serif}.preview-head{display:flex;align-items:center;justify-content:space-between;gap:16px;padding:20px 24px 14px;background:white;border-bottom:1px solid #e3e7f0;flex-wrap:wrap}.preview-title{display:flex;align-items:center;gap:12px}.preview-title img{width:44px;height:44px;border-radius:50%}h1{font-size:19px;margin:0}small{font-size:11px;color:#78839a}nav{display:flex;gap:6px;flex-wrap:wrap}button{font:inherit;font-size:13px;cursor:pointer;color:#67748c;background:#f5f6fb;border:1px solid transparent;border-radius:10px;padding:9px 16px}button[aria-selected=true]{background:#edeafa;color:#6553a5;border-color:#ddd5f2}button:focus-visible{outline:2px solid #7969b7;outline-offset:2px}.panel{padding:10px}iframe{display:block;width:100%;height:calc(100vh - 118px);min-height:640px;border:0;border-radius:16px;background:#f5f6fb}[hidden]{display:none!important}@media(max-width:600px){.preview-head{padding:16px;gap:12px}h1{font-size:17px}nav{width:100%}nav button{padding:8px 12px;flex:1}.panel{padding:4px}iframe{min-height:740px}}
</style></head><body><header class="preview-head"><div class="preview-title"><img src="DEFAULT" alt="عکس پیش‌فرض"><div><h1>تصویر کاربران</h1><small>پیش‌نمایش</small></div></div><nav role="tablist" aria-label="بخش‌ها">'''.replace('FONT', font).replace('DEFAULT', default)
panels = [('users','کاربران',users),('sent','کارتابل',sent),('detail','جزئیات و گردش',detail)]
for i,(key,title,_) in enumerate(panels):
    header += f'<button type="button" role="tab" id="tab-{key}" data-tab="{key}" aria-controls="panel-{key}" aria-selected="{str(i==0).lower()}">{title}</button>'
header += '</nav></header>'
for i,(key,title,markup) in enumerate(panels):
    header += f'<section class="panel" role="tabpanel" id="panel-{key}" aria-labelledby="tab-{key}"' + (' hidden' if i else '') + '><iframe title="' + title + '" sandbox="allow-scripts" srcdoc="' + html.escape(doc(markup), quote=True) + '"></iframe></section>'
header += '''<script>const tabs=[...document.querySelectorAll('[data-tab]')];function activate(tab){tabs.forEach(t=>{const on=t===tab;t.setAttribute('aria-selected',String(on));document.getElementById('panel-'+t.dataset.tab).hidden=!on;});}tabs.forEach(t=>t.addEventListener('click',()=>activate(t)));document.querySelector('nav').addEventListener('keydown',e=>{if(!['ArrowLeft','ArrowRight','Home','End'].includes(e.key))return;e.preventDefault();let i=tabs.indexOf(document.activeElement);if(i<0)i=0;i=e.key==='Home'?0:e.key==='End'?tabs.length-1:(i+(e.key==='ArrowLeft'?1:-1)+tabs.length)%tabs.length;activate(tabs[i]);tabs[i].focus();});</script></body></html>'''
output.write_text(header)
print('Created', output, 'from production Razor with synthetic/local-only photos; controls are display-only.')
