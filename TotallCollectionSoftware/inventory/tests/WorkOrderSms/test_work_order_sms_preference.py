"""Per-order SMS preference schema and wiring; real queue behavior is in WorkOrderSmsOffline."""
from pathlib import Path
import re
import sqlite3
import unittest

ROOT = Path(__file__).resolve().parents[2]

def read(path):
    return (ROOT / path).read_text(encoding='utf-8')

class WorkOrderSmsPreferenceTests(unittest.TestCase):
    def test_upgrade_defaults_existing_and_new_orders_on_and_preserves_opt_out(self):
        schema = read('src/Inventory.Api/Data/WorkOrderSmsPreferenceSchemaV1.cs')
        alter = re.search(r'public const string SqliteAlter = "(.*?)";', schema).group(1)
        with sqlite3.connect(':memory:') as db:
            db.execute('CREATE TABLE WorkOrders (Id INTEGER PRIMARY KEY, CompanyId INTEGER)')
            db.execute('INSERT INTO WorkOrders VALUES (1,1),(2,2)')
            def ensure():
                if 'SmsEnabled' not in [r[1] for r in db.execute('PRAGMA table_info(WorkOrders)')]:
                    db.execute(alter)
            ensure(); ensure()
            self.assertEqual(db.execute('SELECT SmsEnabled FROM WorkOrders ORDER BY Id').fetchall(), [(1,), (1,)])
            db.execute('UPDATE WorkOrders SET SmsEnabled=0 WHERE Id=1')
            ensure()
            db.execute('INSERT INTO WorkOrders (Id,CompanyId) VALUES (3,1)')
            self.assertEqual(db.execute('SELECT SmsEnabled FROM WorkOrders ORDER BY Id').fetchall(), [(0,), (1,), (1,)])
        self.assertIn("COL_LENGTH(N'dbo.WorkOrders', N'SmsEnabled') IS NULL", schema)
        self.assertNotIn('UPDATE ', schema)
        self.assertIn('WorkOrderSmsPreferenceSchemaV1.EnsureAsync(db)', read('src/Inventory.Api/Data/DbInitializer.cs'))
        self.assertIn('WorkOrderSmsPreferenceSchemaV1.SqlServer', read('src/Inventory.Api/Migrations/20261130110000_AddWorkOrderSmsPreference.cs'))
        self.assertIn('Property(x => x.SmsEnabled).HasDefaultValue(true)', read('src/Inventory.Api/Data/AppDbContext.cs'))

    def test_nullable_api_choice_is_saved_returned_and_part_of_request_identity(self):
        controller = read('src/Inventory.Api/Controllers/ItAssets/WorkOrdersController.cs')
        self.assertIn('public bool? SmsEnabled { get; set; }', controller)
        self.assertIn('SmsEnabled = dto.SmsEnabled ?? true', controller)
        self.assertIn('if (dto.SmsEnabled.HasValue) wo.SmsEnabled = dto.SmsEnabled.Value;', controller)
        self.assertIn('w.RecurrenceScheduledAt, w.SmsEnabled', controller)
        self.assertIn('dto.SmsEnabled == false || (operation == "edit" && dto.SmsEnabled.HasValue)', controller)
        self.assertIn('smsEnabled = dto.SmsEnabled.Value', controller)
        update = controller.split('Task<IActionResult> Update(', 1)[1].split('private static string ToFa', 1)[0]
        self.assertLess(update.index('wo.OwnerUserId != MyUserId'), update.index('wo.SmsEnabled ='))
        self.assertLess(update.index('CancelPendingForOrderAsync'), update.index('tx.CommitAsync()'))
        scheduling = read('src/Inventory.Api/Services/ItAssets/WorkOrderSchedulingService.cs')
        self.assertIn('SmsEnabled = first.SmsEnabled', scheduling)

    def test_ui_resets_on_every_new_form_and_preserves_choice_on_edit(self):
        ui = read('src/Inventory.Client/Pages/ItAssets/WorkOrders.razor')
        self.assertIn('private bool newSmsEnabled = true;', ui)
        new_form = ui.split('private async Task ShowNewFormAsync(', 1)[1].split('private ', 1)[0]
        self.assertIn('newSmsEnabled = true;', new_form)
        self.assertIn('newSmsEnabled = w.SmsEnabled;', ui)
        self.assertIn('smsEnabled = newSmsEnabled,', ui)
        self.assertIn('public bool SmsEnabled { get; set; } = true;', ui)
        self.assertIn('ارسال پیامک به گیرندگان', ui)
        self.assertIn('role="switch" @bind="newSmsEnabled" disabled="@busy"', ui)
        self.assertIn('aria-describedby="wo-sms-help"', ui)
        self.assertIn('هیچ پیامکی بابت ثبت، ارجاع یا پاسخ‌های این دستورکار', ui)

    def test_opt_out_is_checked_at_stage_dispatch_and_immediately_before_gateway(self):
        queue = read('src/Inventory.Api/Services/ItAssets/WorkOrderSmsQueue.cs')
        self.assertLess(queue.index('if (!order.SmsEnabled) return;'), queue.index('var ids = recipientIds'))
        self.assertIn('if (order is null || !order.SmsEnabled', queue)
        self.assertIn('w.CompanyId == job.CompanyId && w.SmsEnabled', queue)
        dispatch = queue.split('public sealed class WorkOrderSmsDispatcher', 1)[1]
        self.assertLess(dispatch.index('w.CompanyId == job.CompanyId && w.SmsEnabled'), dispatch.index('gateway.SendWorkOrderLookupAsync'))
        cancellation = queue.split('CancelPendingForOrderAsync', 1)[1].split('private sealed record Candidate', 1)[0]
        self.assertIn('n.CompanyId == companyId && n.WorkOrderId == orderId', cancellation)
        self.assertIn('n.Status == WorkOrderSmsStatus.Pending', cancellation)
        self.assertIn('WorkOrderSmsStatus.Cancelled', cancellation)
        service = read('src/Inventory.Api/Services/ItAssets/WorkOrderSmsService.cs')
        self.assertLess(service.index('db.ActiveCompanyId != authorizedCompanyId'), service.index('if (!order.SmsEnabled) return true;'))
        self.assertLess(service.index('if (!order.SmsEnabled) return true;'), service.index('transaction.SupportsSavepoints'))

if __name__ == '__main__':
    unittest.main()
