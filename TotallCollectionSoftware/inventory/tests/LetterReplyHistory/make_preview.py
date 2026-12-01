#!/usr/bin/env python3
"""Export real Razor fixture states to a network-free, read-only Persian preview."""
import argparse,base64,json,mimetypes,re
from pathlib import Path
from playwright.sync_api import sync_playwright,expect
p=argparse.ArgumentParser();p.add_argument('--url',default='http://127.0.0.1:5187');p.add_argument('--output',required=True);a=p.parse_args()
root=Path(__file__).resolve().parents[2];web=root/'src/Inventory.Client/wwwroot'
def data(path):
    return 'data:'+(mimetypes.guess_type(path.name)[0] or 'application/octet-stream')+';base64,'+base64.b64encode(path.read_bytes()).decode()
def css(path):
    text=path.read_text()
    def embed(m):
        val=m.group(1).strip('"\' ')
        if val.startswith('data:'):return m.group(0)
        file=(path.parent/val.split('?')[0]).resolve()
        return 'url("'+data(file)+'")' if file.is_file() else 'none'
    return re.sub(r'url\(([^)]+)\)',embed,text)
cases={}
with sync_playwright() as pw:
    browser=pw.chromium.launch(headless=True,args=['--no-sandbox']);page=browser.new_page(viewport={'width':1000,'height':1000})
    page.goto(a.url,wait_until='networkidle');expect(page.locator('[data-reply-id="4"]')).to_be_visible()
    for kind in ['inner','incoming','outgoing']:
        page.get_by_label('نوع نامه').select_option(kind)
        page.locator('[data-test="reset"]').click();expect(page.locator('.lc-message')).to_have_count(3)
        page.get_by_role('button',name='نمایش پاسخ‌های قدیمی‌تر',exact=True).click();expect(page.locator('.lc-message')).to_have_count(4)
        for viewer in ['party','other']:
            if viewer=='other':
                page.locator('[data-test="other-user"]').click();expect(page.locator('.lc-message')).to_have_count(1)
            html=page.evaluate('''() => {
                const wrap=document.createElement('div');
                for(const sel of ['.fixture-letter','.letter-conversation']) wrap.append(document.querySelector(sel).cloneNode(true));
                for(const img of wrap.querySelectorAll('img')) img.src=img.getAttribute('data-default-avatar');
                for(const button of wrap.querySelectorAll('button')) {button.disabled=true;button.title='پیش‌نمایش فقط خواندنی';}
                for(const input of wrap.querySelectorAll('input,textarea')) {input.disabled=true;if(input.type==='checkbox')input.toggleAttribute('checked',input.checked);}
                return wrap.innerHTML;
            }''')
            cases[kind+'-'+viewer]=re.sub(r'<!--.*?-->','',html,flags=re.S)
    browser.close()
styles=css(web/'css/bootstrap.min.css')+'\n'+css(web/'icons/bootstrap-icons.css')+'\n'+(root/'src/Inventory.Client/Shared/LetterConversation.razor.css').read_text().replace('::deep ','')
font_regular=data(web/'fonts/Vazirmatn-Regular.woff2');font_bold=data(web/'fonts/Vazirmatn-Bold.woff2')
styles+='''
@font-face{font-family:Vazirmatn;src:url("'''+font_regular+'''")}@font-face{font-family:Vazirmatn;src:url("'''+font_bold+'''");font-weight:700}*{box-sizing:border-box}body{font-family:Vazirmatn,Tahoma,sans-serif;background:#eff3f8;color:#334155;margin:0}.preview-wrap{max-width:920px;margin:32px auto;padding:0 16px 32px}.preview-intro{margin-bottom:20px}.preview-tag{color:#43658f;font-size:11px;letter-spacing:.4px}.preview-intro h1{font-weight:700;font-size:24px;color:#203a60;margin:9px 0}.preview-intro p{font-size:12px;color:#667991;line-height:2;max-width:700px;margin-bottom:14px}.preview-tools{display:flex;flex-wrap:wrap;align-items:center;gap:8px;background:#e5ecf5;padding:9px;border-radius:12px}.preview-tools button{font-family:inherit;border:0;background:transparent;border-radius:8px;color:#51647f;padding:9px 12px;font-size:12px}.preview-tools button.active{background:white;box-shadow:0 2px 6px #243f6510;color:#234777}.preview-tools select{font-family:inherit;padding:8px;border:1px solid #d3deed;border-radius:8px;background:white;color:#425a7c;font-size:11px;margin-inline-start:auto}.fixture-letter{padding:22px;background:white;border:1px solid #dce4ee;border-radius:14px}.fixture-letter h1{font-size:18px;font-weight:700;margin:6px 0 12px;color:#213b61}.fixture-letter p{font-size:12px;line-height:2;margin:0}.fixture-meta{display:flex;gap:16px;flex-wrap:wrap;font-size:11px;color:#7b8ba3}.user-avatar{border-radius:50%;object-fit:cover;flex-shrink:0}.preview-note{font-size:11px;color:#6f829a;line-height:2;margin:18px 3px 0}.letter-conversation button:disabled{opacity:.8}.lc-send:disabled{opacity:.5}.lc-input:disabled{background:#fff}.preview-footer{display:flex;align-items:center;gap:8px;color:#6f829a;margin-top:14px;font-size:10px}@media(max-width:540px){.preview-wrap{padding:0 8px;margin:18px auto}.preview-intro h1{font-size:20px}.preview-tools select{width:100%;margin:0}.fixture-letter{padding:16px}}'''
parts=['<!DOCTYPE html><html lang="fa" dir="rtl"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1"><title>پاسخ‌ها و گفت‌وگوی نامه</title><style>'+styles+'</style></head><body><main class="preview-wrap">',
'''<header class="preview-intro"><span class="preview-tag">اتوماسیون اداری · پیش‌نمایش قابلیت</span><h1>گفت‌وگو، در ادامهٔ هر نامه</h1><p>پاسخ‌های پیوسته، ارجاع به پیام‌های قبلی و گفت‌وگوی خصوصی با مخاطب مشخص؛ همه در پایین جزئیات نامه، بدون حذف پاسخ‌های پیشین.</p><nav class="preview-tools" aria-label="انتخاب نمونه"><button class="active" data-kind="inner">نامه داخلی</button><button data-kind="incoming">نامه وارده</button><button data-kind="outgoing">نامه صادره</button><select id="viewer" aria-label="نمای مشاهده"><option value="party">نمای یکی از طرف‌های گفتگو</option><option value="other">نمای بینندهٔ غیرطرف</option></select></nav></header><div id="preview-content"></div><p class="preview-note"><b>نمونهٔ نمایشی و فقط خواندنی:</b> تمام نامه‌ها، نام‌ها و پیام‌های این فایل ساختگی‌اند. در برنامهٔ اصلی، دسترسی پیام خصوصی پیش از ارسال پاسخ API بررسی می‌شود؛ مدیرِ غیرطرف نیز پیام خصوصی را دریافت نمی‌کند.</p><footer class="preview-footer"><i class="bi bi-lock"></i> پاسخ‌های قدیمی بازنویسی نمی‌شوند · محتوای ازدست‌رفتهٔ قبل از این تغییر فقط با نسخهٔ پشتیبان قابل بازیابی است.</footer>''']
for key,html in cases.items():parts.append('<template id="case-'+key+'">'+html+'</template>')
parts.append('''</main><script>let kind='inner';const viewer=document.getElementById('viewer');function draw(){document.getElementById('preview-content').replaceChildren(document.getElementById('case-'+kind+'-'+viewer.value).content.cloneNode(true));document.querySelectorAll('[data-kind]').forEach(b=>b.classList.toggle('active',b.dataset.kind===kind));}document.querySelectorAll('[data-kind]').forEach(b=>b.addEventListener('click',()=>{kind=b.dataset.kind;draw();}));viewer.addEventListener('change',draw);draw();</script></body></html>''')
output=Path(a.output);output.parent.mkdir(parents=True,exist_ok=True);output.write_text(''.join(parts))
print('Exported',len(cases),'real-Razor synthetic view states to',output)
