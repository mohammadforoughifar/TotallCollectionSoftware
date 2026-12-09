from pathlib import Path
import unittest

SRC = Path(__file__).resolve().parents[2] / 'src/Inventory.Client'

class DetailFilterContract(unittest.TestCase):
    def test_detail_filter_labels_and_print_state(self):
        page = (SRC / 'Pages/Operations/PartyStatementsReport.razor').read_text()
        detail = page[page.index('<!-- جدول ریز تراکنش‌ها -->'):page.index('<div class="table-responsive">', page.index('<!-- جدول ریز تراکنش‌ها -->'))]
        self.assertIn('گردش اسناد و تسویه‌ها', detail)
        self.assertNotIn('خط‌به‌خط', detail)
        self.assertIn('for="statement-detail-from">از تاریخ', detail)
        self.assertIn('for="statement-detail-to">تا تاریخ', detail)
        self.assertIn('fin-detail-filter no-print', detail)
        self.assertIn('appliedDetailFromDate', detail)
        self.assertIn('appliedDetailToDate', detail)
        picker = (SRC / 'Shared/DatePicker.razor').read_text()
        self.assertIn('@attributes="AdditionalAttributes"', picker)

if __name__ == '__main__': unittest.main()
