# کمبوی «صندوق/بانک/کارتخوان» در فرم سطری سفارش ویزیتوری

## درخواست
در ماژول «فروشگاهی‌کایر» › «سفارش ویزیتوری» › «ثبت سفارش ویزیتوری» در **سبک سطری**،
وقتی نوع پرداخت «نقدی» است، نقدی می‌تواند پول نقد، کارت به کارت یا دستگاه کارتخوان
باشد؛ پس کمبوی آن باید بانک‌ها/صندوق/کارتخوانِ تعریف‌شده در «اطلاعات پایه»
(`trs/accounts`) را نشان دهد.

## علت
1. `VisitForm.razor` فهرست حساب‌ها را با `AccountsForCashType(cashKind)` فیلتر می‌کرد.
   نوع دریافت پیش‌فرض `CashType.Cash` است و این فیلتر فقط `Cash | PettyCash` را نشان
   می‌داد؛ بنابراین حساب‌های بانکی و کارتخوان‌های «اطلاعات پایه» هرگز در کمبو دیده
   نمی‌شدند.
2. سرور (`VisOrderService.ApplyPaymentPlanAsync`) نوع حساب را با نوع دریافت نقدی
   می‌سنجد و اگر هم‌خوان نباشند خطای «نوع حساب با نوع دریافت نقدی انتخاب‌شده مطابقت
   ندارد.» می‌دهد؛ پس صرفِ نمایش همهٔ حساب‌ها کافی نبود.

## تغییر (فقط `Pages/SalesVisit/VisitForm.razor`)
- `CashAccountLookup` دیگر به نوع دریافت فیلتر نمی‌شود: **همهٔ حساب‌های فعال خزانه**
  (صندوق، تنخواه، بانک، کارتخوان) از `api/trs/accounts?activeOnly=true` — همان
  حساب‌های «اطلاعات پایه» — با عنوان `DisplayName` و زیرعنوان `KindTitle` نمایش
  داده می‌شوند. برچسب و placeholder هم «صندوق/بانک/کارتخوان» شد.
- `IsCompatibleCashAccount` همان قاعدهٔ سرور را دارد (Cash→Cash|PettyCash،
  CardReader→Pos|Bank، CardTransfer→Bank|Pos).
- `CashTypeForAccountKind`: انتخاب حساب بانک → «کارت به کارت» و کارتخوان →
  «کارت‌خوان (POS)»؛ صندوق/تنخواه → «وجه نقد».
- `SyncCashTypeWithAccount()` در `OnCashAccountPicked`، `OnQuickBankCreated`،
  `LoadPaymentPlanFrom`، `EnsureAccountsAsync` و پیش از ساخت فرمان در
  `ApplyPaymentPlanToModel` اجرا می‌شود تا نوع دریافت ارسالی با نوع حساب هم‌خوان باشد.
- `SelectDefaultAccount()` (در `EnsureAccountsAsync` و `ResetPaymentPlan`) ابتدا
  حساب پیش‌فرضِ هم‌سازگار با نوع دریافت جاری و در نبود آن پیش‌فرض کلی را انتخاب و
  نوع دریافت را با آن هم‌خوان می‌کند.
- دکمهٔ «تعریف صندوق/بانک جدید» و `OnQuickBankCreated`: حساب تازه‌ساخته‌شده بلافاصله
  انتخاب و نوع دریافت با آن هم‌خوان می‌شود (پیش‌تر حساب ناسازگار بی‌صدا نادیده گرفته
  می‌شد).

سبک عکسی (`VisitCatalog.razor`) دست‌نخورده است و فیلتر حساب بر اساس نوع دریافت را
عمداً نگه می‌دارد (تست `ui_verify_visitor_payment.py` همان رفتار را می‌سنجد).

## تست
`inventory/tests/SalesVisit/test_visit_cash_accounts_from_basic_data.py`
(۸ قرارداد سورس). اجرای کل مجموعهٔ SalesVisit بدون .NET SDK:

```bash
cd TotallCollectionSoftware
python3 -m unittest discover -s inventory/tests/SalesVisit -p 'test_*.py' -v
```

سه شکستِ از پیش موجود (روی کامیت پایه هم قرمز بودند) به این تغییر ربطی ندارند:
`test_compact_density_and_sticky_bar_clears_bottom_nav`،
`test_back_button_is_shared_accessible_and_responsive`،
`test_stays_below_anchor_and_inside_visible_viewport`.
