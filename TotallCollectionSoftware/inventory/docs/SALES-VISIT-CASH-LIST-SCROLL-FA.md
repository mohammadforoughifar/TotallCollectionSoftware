# لیست «صندوق/بانک/کارتخوان» در ثبت سفارش ویزیتوری (سبک سطری) — بازشدن کامل و اسکرول

## مشکل گزارش‌شده

در «ثبت سفارش ویزیتوری» با **سبک سطری**، وقتی نوع پرداخت «نقدی» است،
لیست «صندوق/بانک/کارتخوان» باز می‌شود ولی فقط دو ردیف دیده می‌شود و
اسکرول نمی‌خورد.

## علت

دو اشکال جدا در `wwwroot/js/order-entry.js`:

1. **آستانهٔ جای‌گذاری فرم ویزیت (۶۴px):**
   `preferBelow = !!anchor.closest('.vis-form') && below >= 64` باعث می‌شد هرگاه
   زیر فیلد حتی ~۶۴px (حدود دو ردیف) جا باشد، منو به‌جای باز شدن کامل بالای
   فیلد، روی همان فضای کم «فشرده» شود. در گوشی، ترکیب نوار اقدام چسبان و
   کیبورد عملاً فقط ~۹۴px زیر فیلد باقی می‌گذاشت و لیست به دو ردیف کوتاه می‌شد.
2. **اسکرول داخل خود منو = جای‌گذاری دوباره:**
   `window.addEventListener('scroll', placeOpenMenus, true)` هر رویداد `scroll`
   را در فاز capture — از جمله اسکرولِ داخل `.ss-menu` — می‌گرفت و برای هر منوی
   باز `placeSearchMenu` را اجرا می‌کرد. آن تابع:
   - `menu.style.maxHeight` را موقتاً به `MENU_MAX_HEIGHT` (250px) برمی‌گرداند
     تا ارتفاع طبیعی را اندازه بگیرد (جا بازشدن محتوا ⇒ `scrollTop` به بالا
     برمی‌گشت)، و
   - `scrollTop` را حفظ نمی‌کرد.
   نتیجه: هر کشیدنِ انگشت روی لیست، آن را به ردیف اول برمی‌گرداند و کاربر
   فکر می‌کرد لیست اسکرول نمی‌خورد.

## اصلاح

| فایل | تغییر |
| --- | --- |
| `wwwroot/js/order-entry.js` | `VISIT_MENU_MIN_BELOW = 135` (~سه ردیف): منوی فرم ویزیت فقط اگر حداقل این مقدار (یا ارتفاع کامل منو، اگر کوچک‌تر بود) زیر فیلد جا شود، زیر فیلد می‌نشیند؛ وگرنه **کامل بالای فیلد** باز می‌شود. `placeSearchMenu` دیگر `maxHeight` را موقتاً به سقف برنمی‌گرداند و `scrollTop` لیست را در طول جای‌گذاری حفظ می‌کند. `placeOpenMenus` رویدادهای `scroll` با `target` داخل `.ss-menu` را نادیده می‌گیرد. |
| `wwwroot/css/app.css` | `.ss-menu` با `overscroll-behavior: contain` و `-webkit-overflow-scrolling: touch`؛ اسکرول داخل لیست روی موبایل نرم است و صفحه/فرم پشت را نمی‌کشد. |
| `wwwroot/index.html` | نسخهٔ کش: `order-entry.js?v=17`، `app.css?v=46`. |

رفتارهای دیگر دست‌نخورده است: منوهای مودال فاکتور (غیر `.vis-form`) و اعداد
آزمون‌های `keyboard.test.cjs` بدون تغییر؛ منو همچنان یا دقیقاً زیر فیلد
(`anchor.bottom + 4`) یا دقیقاً بالای آن (`anchor.top − height − 4`) می‌نشیند و
داخل کادر دیدنی viewport/مودال می‌ماند.

## تضمین «هرگز وسط صفحه»

- **قاعدهٔ چسبندگی:** خروجی `placeSearchMenu` همیشه یا `top = field.bottom + 4`
  است یا `top + height = field.top − 4`؛ حالت سومی وجود ندارد. آزمون
  `menu never floats mid-page: always glued to its field and inside the box` این
  را روی صدها موقعیت فیلد در گوشی (۳۹۰×۸۴۴) جاروب می‌کند.
- **ناظر چیدمان برای فرم بدون مودال:** `watchMenuLayout` قبلاً فقط `.modal-content`
  را مشاهده می‌کرد؛ فرم سطری ویزیت مودال ندارد، پس اگر ارتفاع/چیدمان فرم در حین
  باز بودن منو عوض می‌شد (مثلاً نمایش پیام خطا یا تغییر ردیف‌ها) هیچ ناظری منو را
  به فیلد برنمی‌گرداند. حالا در نبود مودال، خود `.vis-form` مشاهده می‌شود
  (`menu.closest('.modal-content') || menu.closest('.vis-form')`).
- **بدون نمایش با مختصات کهنه:** منو تا موفقیت جای‌گذاری `visibility:hidden` است
  و `Popover.Below` سمت C# هم مختصات containing block (`fixedOrigin`) را کم می‌کند.

## آزمون

```bash
cd TotallCollectionSoftware/inventory
node --test tests/InvoiceBankMenu/menu-placement.test.cjs tests/PurchaseWizard/keyboard.test.cjs
python3 -m unittest discover -s tests/InvoiceBankMenu -p 'test_*.py'
```

آزمون‌های تازه:
- `visit bank list opens fully above the field when less than three rows fit below`
- `scrolling inside the open list does not re-place the menu or reset its scroll`
- `ViewBankListStaysUsableAndScrollable` (چهار قرارداد متنی: آستانه، نادیده‌گرفتن اسکرول داخلی، حفظ `scrollTop`/عدم بازکردن موقت `max-height`، و `overscroll-behavior`).
