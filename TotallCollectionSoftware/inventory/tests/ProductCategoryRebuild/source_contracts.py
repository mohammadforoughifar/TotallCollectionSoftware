"""Integration guards for the startup-only repair; no full API build required."""
import re
import unittest
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
def source(path):
    return (ROOT / 'src' / path).read_text(encoding='utf-8-sig')

class Contracts(unittest.TestCase):
    def test_common_initializer_calls_rebuilder_once(self):
        text = source('Inventory.Api/Data/DbInitializer.cs')
        call = 'await ProductCategoryRebuilder.RebuildAsync(db);'
        self.assertEqual(text.count(call), 1)
        self.assertLess(text.index('await SalesCompanySchemaV1.EnsureAsync(db);'), text.index(call))
        self.assertLess(text.index(call), text.index('// بازسازی واحدهای شمارش'))
        self.assertIn('if (rebuiltCategories > 0)', text)
        self.assertNotIn('var existing = db.ProductCategories.Select(c => c.Name).ToHashSet();', text)
        self.assertNotIn('db.ProductCategories.Add(new ProductCategory { Name = name', text)
    def test_real_company_scope_and_unique_index_remain(self):
        text = source('Inventory.Api/Data/AppDbContext.cs')
        self.assertIn('mb.Entity<ProductCategory>().HasIndex(c => new { c.CompanyId, c.Name }).IsUnique();', text)
        self.assertIn('mb.Entity<ProductCategory>().HasQueryFilter(x => ActiveCompanyId == null || x.CompanyId == ActiveCompanyId);', text)
        self.assertIn('mb.Entity<ProductCategory>().HasIndex(c => c.ParentId);', text)
        self.assertIn('entry.Entity.CompanyId = active is > 0 ? active', text)
    def test_scope_and_transaction_guards_precede_commands(self):
        text = source('Inventory.Api/Data/ProductCategoryRebuilder.cs')
        for guard in ['db.ActiveCompanyId.HasValue', 'db.Database.CurrentTransaction != null', 'System.Transactions.Transaction.Current != null']:
            self.assertLess(text.index(guard), text.index('BeginTransactionAsync'))
        self.assertIn('await using var transaction', text)
        self.assertIn('CreateExecutionStrategy().ExecuteAsync', text)
        self.assertIn('transaction.CommitAsync(cancellationToken)', text)
    def test_no_default_owner_or_application_name_comparer(self):
        text = source('Inventory.Api/Data/ProductCategoryRebuilder.cs')
        for forbidden in ['ResolveDefaultCompanyId', 'SystemCompanies', 'ToHashSet', 'OrdinalIgnoreCase', '.SaveChanges', '.Add(new ProductCategory', 'IgnoreQueryFilters']:
            self.assertNotIn(forbidden, text)
        self.assertIn('p.CompanyId > 0', text)
        self.assertIn('p."CompanyId" > 0', text)
    def test_actual_target_collation_controls_both_sqlserver_operations(self):
        text = source('Inventory.Api/Data/ProductCategoryRebuilder.cs').split('internal const string SqlServerSql =')[1]
        self.assertIn('c.collation_name', text)
        self.assertIn('sys.fn_helpcollations()', text)
        self.assertIn('IF @nameCollation IS NULL', text)
        self.assertEqual(text.count("p.Category COLLATE ' + @nameCollation + N'"), 2)
        self.assertNotIn('DATABASE_DEFAULT', text)
        self.assertNotIn('QUOTENAME(@nameCollation)', text)  # COLLATE rejects bracketed identifiers
        self.assertIn('PARTITION BY p.CompanyId', text)
        self.assertIn('c.CompanyId = p.CompanyId', text)
    def test_source_names_are_not_normalized_or_interpolated(self):
        text = source('Inventory.Api/Data/ProductCategoryRebuilder.cs')
        self.assertIn('SELECT p.CompanyId, p.Category, NULL, NULL, 1, @createdAt', text)
        self.assertIn('SELECT p."CompanyId", p."Category", NULL, NULL, 1, {0}', text)
        self.assertNotRegex(text, r'(?i)\b(LOWER|UPPER)\s*\(')
        self.assertNotIn('$"', text)
    def test_insert_only_and_targeted_conflict_handling(self):
        text = source('Inventory.Api/Data/ProductCategoryRebuilder.cs')
        sql = text.split('internal const string SqliteSql =')[1]
        self.assertNotRegex(sql, r'(?i)\b(UPDATE|DELETE|DROP|ALTER|MERGE)\b')
        self.assertIn('ON CONFLICT ("CompanyId", "Name") WHERE "CompanyId" IS NOT NULL DO NOTHING', text)
        self.assertNotIn('INSERT OR IGNORE', text)
        self.assertIn('WITH (UPDLOCK, HOLDLOCK)', text)
        self.assertIn("@LockOwner = 'Transaction'", text)
    def test_production_entity_columns_match_insert_defaults(self):
        text = source('Inventory.Api/Entities/Catalog/ProductCategory.cs')
        for property_name in ['CompanyId', 'Name', 'ParentId', 'Description', 'IsActive', 'CreatedAt', 'Code', 'SortOrder', 'Valuation']:
            self.assertRegex(text, r'\b' + property_name + r'\s*\{')
        self.assertIn('public bool IsActive { get; set; } = true;', text)
        self.assertIn('public int? CategoryId { get; set; }', source('Inventory.Api/Entities/Catalog/Product.cs'))
    def test_focused_harness_never_references_the_full_api(self):
        project = (ROOT / 'tests/ProductCategoryRebuild/ProductCategoryRebuild.csproj').read_text()
        self.assertIn('../../src/Inventory.Api/Data/ProductCategoryRebuilder.cs', project)
        self.assertNotIn('Inventory.Api.csproj', project)

if __name__ == '__main__':
    unittest.main()
