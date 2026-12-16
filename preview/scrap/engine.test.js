'use strict';
const test = require('node:test');
const assert = require('node:assert/strict');
const E = require('./engine');
const input = (quantity = 4) => ({date:'2026-12-15',warehouseId:'1',lines:[{productId:'1',quantity,reason:'شکستگی'}]});
test('پیش نویس بدون گردش یا تغییر موجودی', () => {
  const s=E.createState('clean'), before=structuredClone(s.layers);
  E.saveDraft(s,input());
  assert.deepEqual(s.layers,before); assert.equal(s.movements.length,0); assert.equal(s.vouchers.length,0);
});
test('تأیید و برگشت: گردش تعدادی و ریالی با بهای تاریخی، بدون سند مالی', () => {
  const s=E.createState('clean'); const doc=E.saveDraft(s,input());
  E.confirmDraft(s,doc.id); assert.equal(E.stockQty(s,'1','1'),7);
  assert.deepEqual([s.movements[0].quantity,s.movements[0].unitCost,s.movements[0].amount],[-4,100000,400000]);
  const original=structuredClone(doc);
  E.createReturn(s,{docId:doc.id,date:'2026-12-16',reason:'سالم',lines:[{lineKey:doc.lines[0].key,quantity:1}]});
  assert.deepEqual(doc,original); assert.equal(E.stockQty(s,'1','1'),8);
  assert.deepEqual([s.movements[1].quantity,s.movements[1].unitCost,s.movements[1].amount],[1,100000,100000]);
  assert.equal(s.vouchers.length,0); assert.equal(E.netReport(s).totals.netQty,3); assert.equal(E.netReport(s).totals.netValue,300000);
  assert.throws(()=>E.createReturn(s,{docId:doc.id,date:'2026-12-16',reason:'اضافی',lines:[{lineKey:doc.lines[0].key,quantity:4}]}),/بیشتر/);
  E.assertErpUntouched(s);
});
test('کمبود موجودی مانع ثبت گردش می شود', () => {
 const s=E.createState('clean'),d=E.saveDraft(s,input(999));
 assert.throws(()=>E.confirmDraft(s,d.id),/موجودی/); assert.equal(s.movements.length,0); assert.equal(s.vouchers.length,0);
});
test('بهای FIFO چند لایه', () => {
 const s=E.createState('clean'),d=E.saveDraft(s,input(8)); E.confirmDraft(s,d.id);
 assert.equal(d.lines[0].amount,840000); assert.equal(s.movements[0].amount,840000);
});
test('تعریف علت جدید و جلوگیری از علت خالی، تکراری و بلند', () => {
 const s=E.createState('clean');
 assert.equal(E.addReason(s,'  رطوبت  انبار  '),'رطوبت انبار');
 assert.ok(E.clientState(s).reasons.includes('رطوبت انبار'));
 assert.throws(()=>E.addReason(s,'رطوبت   انبار'),/قبلاً/);
 assert.throws(()=>E.addReason(s,'   '),/الزامی/);
 assert.throws(()=>E.addReason(s,'الف'.repeat(101)),/۱۰۰/);
 assert.equal(s.reasons.filter(r=>r==='رطوبت انبار').length,1);
});
test('تأیید چند ردیف همان کالا را یک بار و فقط در انبار انتخابی کسر می کند', () => {
 const s=E.createState('clean'), before=E.stockQty(s,'1','1'), other=E.stockQty(s,'2','1');
 const d=E.saveDraft(s,{...input(),lines:[{productId:'1',quantity:2,reason:'خرابی'},{productId:'1',quantity:2,reason:'شکستگی'}]});
 assert.equal(E.stockQty(s,'1','1'),before);
 const q=E.quote(s,{warehouseId:d.warehouseId,lines:d.lines});
 assert.deepEqual(q.stockChanges,[{productId:'1',before:11,quantity:4,after:7}]);
 E.confirmDraft(s,d.id);
 assert.equal(E.stockQty(s,'1','1'),before-4); assert.equal(E.stockQty(s,'2','1'),other);
 assert.throws(()=>E.confirmDraft(s,d.id),/فقط پیش نویس/);
 assert.equal(E.stockQty(s,'1','1'),before-4);
});
test('کنترل موجودی مجموع ردیف های تکراری را بررسی می کند', () => {
 const s=E.createState('clean'),before=structuredClone(s.layers);
 const d=E.saveDraft(s,{...input(),lines:[{productId:'1',quantity:7,reason:'خرابی'},{productId:'1',quantity:5,reason:'شکستگی'}]});
 assert.throws(()=>E.confirmDraft(s,d.id),/موجودی/);
 assert.deepEqual(s.layers,before); assert.equal(s.movements.length,0); assert.equal(d.status,'draft');
});
test('سه روش بهایابی FIFO، LIFO و میانگین موزون در پیش‌نمایش و تأیید یکسان هستند', () => {
 for (const [method,expected] of [['FIFO',400000],['LIFO',480000],['AVERAGE',436363.64]]) {
  const s=E.createState('clean'); E.setSettings(s,{costingMethod:method});
  const d=E.saveDraft(s,input(4)); const quoted=E.quote(s,{warehouseId:'1',lines:d.lines});
  assert.equal(quoted.total,expected,method); assert.equal(E.stockQty(s,'1','1'),11);
  E.confirmDraft(s,d.id); assert.equal(d.lines[0].amount,expected,method);
  assert.equal(d.costingMethod,method); assert.equal(E.stockQty(s,'1','1'),7);
  assert.equal(s.movements[0].amount,expected);
 }
});
test('LIFO آخرین لایه را ابتدا مصرف می‌کند و برگشت بهای تاریخی را پس از تغییر تنظیمات حفظ می‌کند', () => {
 const s=E.createState('clean'); E.setSettings(s,{costingMethod:'LIFO'});
 const d=E.saveDraft(s,input(8)); E.confirmDraft(s,d.id);
 assert.equal(d.lines[0].amount,900000);
 assert.deepEqual(d.lines[0].consumed.map(x=>[x.qty,x.unitCost]),[[5,120000],[3,100000]]);
 assert.deepEqual(s.layers['1|1'].map(l=>[l.qty,l.unitCost]),[[3,100000]]);
 assert.throws(() => E.setSettings(s,{costingMethod:'FIFO'}), /اولین گردش/);
 const r=E.createReturn(s,{docId:d.id,date:'2026-12-16',reason:'اصلاح',lines:[{lineKey:d.lines[0].key,quantity:1}]});
 assert.equal(r.reversal.lines[0].unitCost,112500); assert.equal(r.reversal.lines[0].amount,112500);
 assert.equal(E.stockQty(s,'1','1'),4);
});
test('میانگین موزون پس از خروج بر موجودی باقیمانده نیز اعمال می‌شود', () => {
 const s=E.createState('clean'); E.setSettings(s,{costingMethod:'AVERAGE'});
 const d=E.saveDraft(s,input(4)); E.confirmDraft(s,d.id);
 assert.ok(s.layers['1|1'].every(l=>l.unitCost===109090.91));
 const next=E.saveDraft(s,input(1)); const q=E.quote(s,{warehouseId:'1',lines:next.lines});
 assert.equal(q.lines[0].unitCost,109090.91);
 E.confirmDraft(s,next.id); assert.equal(next.lines[0].unitCost,109090.91);
});
test('موجودی اولیه و پیش‌نویس روش را قفل نمی‌کنند؛ نخستین گردش عملیاتی قفل می‌کند', () => {
 const s=E.createState('clean');
 E.setSettings(s,{costingMethod:'LIFO'});
 const d=E.saveDraft(s,input(1));
 E.setSettings(s,{costingMethod:'FIFO'});
 assert.equal(E.clientState(s).settings.costingLocked,false);
 E.confirmDraft(s,d.id);
 assert.equal(E.clientState(s).settings.costingLocked,true);
 assert.throws(()=>E.setSettings(s,{costingMethod:'LIFO'}),/اولین گردش/);
 assert.equal(s.settings.costingMethod,'FIFO');
 E.setSettings(s,{costingMethod:'FIFO'});
 assert.throws(()=>E.setSettings(E.createState('example'),{costingMethod:'LIFO'}),/اولین گردش/);
});
