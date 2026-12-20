from pathlib import Path
import unittest

ROOT = Path(__file__).resolve().parents[2] / 'src'
CLIENT = ROOT / 'Inventory.Client'

class CostingGuardContract(unittest.TestCase):
    def test_current_movements_are_checked_globally_and_opening_is_exempt(self):
        guard = (ROOT / 'Inventory.Api/Services/Catalog/ShopCostingGuard.cs').read_text()
        self.assertIn('Transactions.IgnoreQueryFilters()', guard)
        self.assertIn('TransactionType.Initial', guard)
        self.assertIn('StartsWith("[OPENING:")', guard)
        self.assertIn('InvDocStatus.Confirmed', guard)
        self.assertIn('type.Code != "RC-OPEN"', guard)
        service = (ROOT / 'Inventory.Api/Services/Catalog/InventoryService.cs').read_text()
        save = service[service.index('public async Task<AppSettings> SaveSettingsAsync'):service.index('private static string? MaskKey')]
        self.assertIn('IsolationLevel.Serializable', save)
        self.assertIn('ShopCostingGuard.HasOperationalMovementAsync(_db)', save)

    def test_persistent_lock_is_written_with_movement_and_backfilled(self):
        context = (ROOT / 'Inventory.Api/Data/AppDbContext.cs').read_text()
        self.assertIn('MarkCostingLockAsync(cancellationToken)', context)
        self.assertIn('setting.CostingMethodLocked = true', context)
        self.assertIn('Property(x => x.CostingMethodLocked).IsConcurrencyToken()', context)
        self.assertIn('Property(x => x.CostingMethod).IsConcurrencyToken()', context)
        initializer = (ROOT / 'Inventory.Api/Data/DbInitializer.cs').read_text()
        self.assertIn('CostingLockSchemaV1.EnsureAsync(db)', initializer)
        self.assertIn('costingSetting.CostingMethodLocked = true', initializer)
        controller = (ROOT / 'Inventory.Api/Controllers/System/CostingSettingsController.cs').read_text()
        self.assertIn('[Authorize]', controller)
        self.assertNotIn('ApiControllerBase', controller)
        self.assertIn('[RequirePermission("Shop", "Costing.Manage")]', controller)
        schema = (ROOT / 'Inventory.Api/Data/CostingLockSchemaV1.cs').read_text()
        self.assertIn('ADD COLUMN [CostingMethodLocked] INTEGER NOT NULL DEFAULT 0', schema)
        self.assertIn('ADD [CostingMethodLocked] bit NOT NULL', schema)

    def test_warehouse_product_and_category_overrides_are_ignored(self):
        service = (ROOT / 'Inventory.Api/Services/Warehousing/WarehousingService.cs').read_text()
        method = service[service.index('private Task<ValuationMethod> GetEffectiveMethodAsync'):service.index('private async Task<ValuationMethod> GetSettingsMethodAsync')]
        self.assertIn('=> GetSettingsMethodAsync()', method)
        self.assertGreaterEqual(service.count('entity.Valuation = null;'), 3)
        product_page = (CLIENT / 'Pages/Warehousing/InvProducts.razor').read_text()
        category_page = (CLIENT / 'Pages/Warehousing/InvCategories.razor').read_text()
        warehouse_page = (CLIENT / 'Pages/Warehousing/InvWarehouses.razor').read_text()
        self.assertNotIn('@bind="valuationStr"', product_page)
        self.assertNotIn('@bind="valuationStr"', category_page)
        self.assertNotIn('@bind="valuationStr"', warehouse_page)

    def test_secondary_settings_cannot_change_method(self):
        warehouse = (ROOT / 'Inventory.Api/Services/Warehousing/WarehousingService.cs').read_text()
        save = warehouse[warehouse.index('public async Task<WarehousingSettingsDto> SaveWarehousingSettingsAsync'):warehouse.index('//  انبارها', warehouse.index('public async Task<WarehousingSettingsDto> SaveWarehousingSettingsAsync'))]
        self.assertIn('!string.Equals(dto.CostingMethod.Trim()', save)
        self.assertNotIn('s.CostingMethod = dto.CostingMethod', save)
        controller = (ROOT / 'Inventory.Api/Controllers/System/SettingsController.cs').read_text()
        self.assertIn('Authorize(Roles = "Admin")', controller)
        page = (ROOT / 'Inventory.Client/Pages/Warehousing/InvSettings.razor').read_text()
        self.assertNotIn('@bind="settings.CostingMethod"', page)

if __name__ == '__main__':
    unittest.main()
