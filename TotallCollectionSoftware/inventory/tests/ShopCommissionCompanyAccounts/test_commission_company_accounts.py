"""Source regression contracts for active-company scoping of commission payment accounts.

In «ثبت پرداخت پورسانت» and «پرداخت گروهی پورسانت» (`/shop/commissions`),
`TrsAccount` is intentionally not covered by an EF Core global query filter in
`AppDbContext`, so `ShopCommissionService.GetAccountsAsync()` previously queried
`_db.TrsAccounts` directly and returned active banks/cash boxes from every
company (which also caused `TreasuryBalanceCalculator` to throw and get
swallowed).

Both listing and posting now reuse `SaleChequeTreasuryGuard`, matching the rest
of the shop payment flows, and the Razor page clears `accounts` before reloading
when opening either modal so stale choices cannot linger on failure.

These are static contracts; they do not replace a `.NET` build or a live
multi-company API/browser test. The .NET SDK is not available in this sandbox.

    python3 -m unittest discover -s inventory/tests/ShopCommissionCompanyAccounts -p 'test_*.py' -v
"""
import unittest
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2] / 'src'
SERVICE = (ROOT / 'Inventory.Api/Services/Catalog/ShopCommissionService.cs').read_text(encoding='utf-8')
CONTROLLER = (ROOT / 'Inventory.Api/Controllers/Catalog/ShopCommissionController.cs').read_text(encoding='utf-8')
GUARD = (ROOT / 'Inventory.Api/Services/Invoicing/SaleChequeTreasuryGuard.cs').read_text(encoding='utf-8')
PROGRAM = (ROOT / 'Inventory.Api/Program.cs').read_text(encoding='utf-8')
PAGE = (ROOT / 'Inventory.Client/Pages/Shop/Commissions.razor').read_text(encoding='utf-8')
API_SERVICES = (ROOT / 'Inventory.Client/Services/InventoryApiServices.cs').read_text(encoding='utf-8')


def method_block(source: str, signature: str) -> str:
    start = source.index(signature)
    depth = 0
    for i in range(source.index('{', start), len(source)):
        if source[i] == '{':
            depth += 1
        elif source[i] == '}':
            depth -= 1
            if depth == 0:
                return source[start:i + 1]
    raise AssertionError(f'Unclosed block for {signature}')


class ShopCommissionCompanyAccountsTests(unittest.TestCase):
    def test_get_accounts_uses_company_guard_and_skips_unscoped_query(self):
        self.assertIn('using Inventory.Api.Services.Invoicing;', SERVICE)
        block = method_block(SERVICE, 'public async Task<List<CommissionAccountOption>> GetAccountsAsync()')
        self.assertIn('await SaleChequeTreasuryGuard.ListCompanyAccountsAsync(_db);', block)
        self.assertNotIn('_db.TrsAccounts', block)
        self.assertIn('if (accounts.Count == 0) return accounts;', block)
        self.assertIn('.ToList();', block)
        self.assertNotIn('.ToListAsync()', block)
        self.assertIn('TreasuryBalanceCalculator.CalculateAsync(_db, accounts.Select(a => a.Id).ToList())', block)

    def test_payment_posting_verifies_account_company_ownership_before_active_check(self):
        core = method_block(SERVICE, 'private async Task<CommissionPaymentResultDto> CreatePaymentCoreAsync(')
        verify = 'await SaleChequeTreasuryGuard.VerifyCompanyOwnershipAsync(_db, account, referrer.CompanyId);'
        active_check = 'if (!account.IsActive)'
        self.assertIn(verify, core)
        self.assertLess(core.index(verify), core.index(active_check))

        single = method_block(SERVICE, 'public async Task<CommissionPaymentResultDto> AddPaymentAsync(')
        batch = method_block(SERVICE, 'public async Task<CommissionBatchResult> AddBatchAsync(')
        self.assertIn('CreatePaymentCoreAsync(', single)
        self.assertIn('CreatePaymentCoreAsync(', batch)

    def test_guard_scopes_list_to_active_company(self):
        listing = method_block(GUARD, 'public static async Task<List<TrsAccount>> ListCompanyAccountsAsync(')
        for token in (
            'var activeCompanyId = db.ActiveCompanyId;',
            'if (activeCompanyId == 0) return new List<TrsAccount>();',
            'var multiCompany = await db.SystemCompanies.CountAsync() > 1;',
            '.Where(a => a.IsActive)',
            'if (activeCompanyId is not > 0) return new List<TrsAccount>();',
            'q = q.Where(a => a.CompanyId == activeCompanyId);',
            'q = q.Where(a => a.CompanyId == null || a.CompanyId == activeCompanyId);',
        ):
            self.assertIn(token, listing)

    def test_endpoint_client_and_middleware_preserve_active_company_header(self):
        self.assertIn('[Route("api/shop-commissions")]', CONTROLLER)
        self.assertIn('[HttpGet("accounts")]', CONTROLLER)
        self.assertIn('return Ok(await _service.GetAccountsAsync());', CONTROLLER)
        self.assertIn('_api.GetAsync<List<CommissionAccountOption>>("api/shop-commissions/accounts")', API_SERVICES)
        self.assertLess(
            PROGRAM.index('app.UseAuthentication();'),
            PROGRAM.index('app.UseMiddleware<Inventory.Api.Infrastructure.ActiveCompanyMiddleware>();'),
        )

    def test_commission_modals_clear_accounts_before_reloading(self):
        for sig in ('private async Task OpenPay()', 'private async Task OpenBatch()'):
            with self.subTest(method=sig):
                block = method_block(PAGE, sig)
                self.assertIn('accounts = new();', block)
                self.assertIn('accounts = await CommissionSvc.GetAccountsAsync();', block)
                self.assertLess(
                    block.index('accounts = new();'),
                    block.index('accounts = await CommissionSvc.GetAccountsAsync();'),
                )


if __name__ == '__main__':
    unittest.main()
