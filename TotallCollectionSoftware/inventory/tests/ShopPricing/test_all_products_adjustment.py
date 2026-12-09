"""Contracts for the explicit all-goods option in bulk selling-price adjustments.

The production EF/SQLite probe in Program.cs exercises increase, decrease,
company isolation, idempotency, category-less goods and unchanged invoices
when a .NET SDK is available.
"""
from pathlib import Path
import unittest

ROOT = Path(__file__).resolve().parents[2]
SRC = ROOT / 'src'
UI = (SRC / 'Inventory.Client/Pages/Shop/Pricing.razor').read_text(encoding='utf-8')
DTO = (SRC / 'Inventory.Shared/Dtos/ShopPricingDtos.cs').read_text(encoding='utf-8')
SERVICE = (SRC / 'Inventory.Api/Services/Catalog/ShopPricingService.cs').read_text(encoding='utf-8')
PROBE = (ROOT / 'tests/ShopPricing/Program.cs').read_text(encoding='utf-8')


class AllProductsPricing(unittest.TestCase):
    def test_all_is_explicit_and_missing_scope_is_rejected(self):
        self.assertIn('public int CategoryId { get; set; } = -1;', DTO)
        self.assertIn('<option value="-1">انتخاب گروه…</option>', UI)
        self.assertIn('<option value="0">همهٔ گروه‌ها انتخاب شده‌اند</option>', UI)
        self.assertIn('id="priceSelectAllGroups"', UI)
        self.assertIn('checked="@(categoryId == 0)"', UI)
        self.assertIn('@onchange="ToggleSelectAllGroups"', UI)
        self.assertIn('categoryId = e.Value is bool selected && selected ? 0 : -1;', UI)
        self.assertIn('disabled="@(!CanManage || busy || categoryId == 0)"', UI)
        self.assertLess(UI.index('id="priceSelectAllGroups"'), UI.index('id="priceGroup"'))
        self.assertIn('includeDescendants = SelectedCategoryHasChildren;', UI)
        self.assertIn('private bool SelectedCategoryHasChildren => categories.FirstOrDefault(c => c.Id == categoryId)?.HasChildren == true;', UI)
        self.assertIn('HasChildren = parentIds.Contains(c.Id)', SERVICE)
        self.assertIn('public bool HasChildren { get; set; }', (SRC / 'Inventory.Shared/Dtos/CatalogDtos.cs').read_text(encoding='utf-8'))
        self.assertIn('c.HasChildren ? " — گروه والد" : ""', UI)
        self.assertIn('برای گروه والد، این گزینه به‌صورت پیش‌فرض فعال است', UI)
        self.assertIn('preview = null;', UI.split('private void OnScopeChanged()', 1)[1].split('private bool CanManage', 1)[0])
        self.assertIn('private int categoryId = -1;', UI)
        self.assertIn('if (categoryId < 0', UI)
        self.assertIn('if (request.CategoryId < 0', SERVICE)

    def test_all_uses_the_existing_preview_hash_and_atomic_apply(self):
        self.assertIn('IncludeDescendants = categoryId > 0 && includeDescendants', UI)
        self.assertIn('disabled="@(!CanManage || busy || categoryId <= 0 || !SelectedCategoryHasChildren)"', UI)
        self.assertIn('current.CategoryId != previewRequest.CategoryId', UI)
        self.assertIn('current.CategoryId == 0 && !await JS.InvokeAsync<bool>("confirm",', UI)
        self.assertIn('PreviewHash = preview.PreviewHash, OperationId = operationId', UI)
        self.assertIn('preview.PreviewHash, cmd.PreviewHash', SERVICE)
        self.assertIn('IsolationLevel.Serializable', SERVICE)
        self.assertIn('Source = "group", OperationId = cmd.OperationId', SERVICE)
        self.assertIn('preview.Rows.Take(previewRequest?.CategoryId == 0 ? 200 : int.MaxValue)', UI)

    def test_server_filters_only_active_company_and_goods(self):
        self.assertIn('p.CompanyId == company && !p.IsService', SERVICE)
        self.assertIn('if (request.CategoryId > 0)\n            // ID takes precedence', SERVICE)
        self.assertIn('request.CategoryId > 0 && p.CategoryId == null', SERVICE)
        for text in ('all-products increase includes first group', 'all-products increase includes another group',
                     'all-products increase includes inactive uncategorized goods',
                     'all-products decrease lowers prices', 'all-products adjustment excludes services',
                     'all-products preview only selects the active company',
                     'all-products apply does not change another company',
                     'all-products adjustment never changes existing invoices'):
            with self.subTest(case=text):
                self.assertIn(text, PROBE)


if __name__ == '__main__':
    unittest.main()
