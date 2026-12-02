"""Focused integration guards for files intentionally outside a full API build."""
import unittest
from pathlib import Path
ROOT = Path(__file__).resolve().parents[2]
def source(path): return (ROOT/'src'/path).read_text(encoding='utf-8-sig')
class Contracts(unittest.TestCase):
    def test_model_startup_and_di(self):
        self.assertIn('DbSet<LetterReply> LetterReplies', source('Inventory.Api/Data/AppDbContext.cs'))
        self.assertIn('LetterReplySchemaV1.Configure(mb);', source('Inventory.Api/Data/AppDbContext.cs'))
        self.assertEqual(source('Inventory.Api/Data/DbInitializer.cs').count('await LetterReplySchemaV1.EnsureAsync(db);'),1)
        self.assertIn('AddScoped<LetterReplyService>()',source('Inventory.Api/Program.cs'))
    def test_existing_answer_routes_still_read_gated_and_source_bound(self):
        for file,kind in [('InnerLettersController.cs',1),('OutgoingLettersController.cs',2),('IncomingLettersController.cs',3)]:
            text=source('Inventory.Api/Controllers/Office/'+file)
            block=text.split('[HttpPost("erja/{erjaId:int}/answer")]')[1].split('[HttpPost')[0]
            self.assertIn('ForbiddenUnlessAsync(Module, "Read")',block)
            self.assertIn(f'expectedSourceType: {kind}',block)
    def test_report_viewall_is_not_private_reply_access(self):
        text=source('Inventory.Api/Services/ReportStudio/RsRowSource.cs')
        self.assertIn('Taeed = (e.ShowForAll || e.SenderUserId == uid || e.ReciverUserId == uid) ? e.TypeTaeed : 0',text)
        self.assertIn('Answer = (e.ShowForAll || e.SenderUserId == uid || e.ReciverUserId == uid) ? e.Answer : ""',text)
    def test_sent_summaries_do_not_leak_hidden_answer_existence(self):
        for file in ['InnerLetterService.cs','Outgoing/OutgoingLetterService.cs']:
            text=source('Inventory.Api/Services/Office/'+file)
            self.assertIn('HasAnswer = l.Source.Erjas.Any(e => !e.IsDelete && e.Answer != "" && (e.ShowForAll || e.SenderUserId == userId || e.ReciverUserId == userId))',text)
    def test_all_detail_entry_surfaces_use_shared_keyed_footer(self):
        for file,kind in [('LetterCartable.razor','inner'),('Outgoing/OutgoingLetterCartable.razor','outgoing'),('Outgoing/OutgoingLetterView.razor','outgoing'),('Incoming/IncomingLetterCartable.razor','incoming'),('Incoming/IncomingLetterViewModal.razor','incoming')]:
            text=source('Inventory.Client/Pages/Office/Letters/'+file)
            self.assertIn('<LetterConversation @key=',text)
            self.assertIn(f'Kind="{kind}" SourceId=',text)
        self.assertIn('<IncomingLetterViewModal ',source('Inventory.Client/Pages/Office/Letters/Incoming/IntegratedIncomingPanel.razor'))
    def test_root_forms_are_new_submissions_and_preserve_retry_drafts(self):
        for file in ['LetterCartable.razor','Outgoing/OutgoingLetterCartable.razor']:
            text=source('Inventory.Client/Pages/Office/Letters/'+file)
            block=text.split('private void OpenReply()')[1].split('private ')[0]
            self.assertIn('replyText = ""',block)
            self.assertNotIn('replyText = selected.MyErja.Answer',text)
            self.assertIn('if (await SubmitAnswerCore(replyText, replyPrivate, typeTaeed)) replyOpen = false;',text)
            block=text.split('private async Task<bool> SubmitAnswerCore')[1].split('private void OpenErjaSheet')[0]
            self.assertNotIn('LoadDetailAsync(',block)
            self.assertIn('RequestId = replyRequest.For(',block)
        sheet=source('Inventory.Client/Pages/Office/Letters/Incoming/IncomingErjaSheet.razor')
        self.assertIn('if (OnAnswered.HasDelegate) await OnAnswered.InvokeAsync();',sheet)
        self.assertIn('await ReloadDataAsync(refreshDetail: false)',source('Inventory.Client/Pages/Office/Letters/Incoming/IncomingLetterCartable.razor'))
    def test_history_controller_has_no_mutation_or_admin_message_bypass(self):
        controller=source('Inventory.Api/Controllers/Office/LetterRepliesController.cs')
        self.assertNotIn('[HttpPut',controller); self.assertNotIn('[HttpDelete',controller)
        service=source('Inventory.Api/Services/Office/LetterReplyService.cs')
        visible=service.split('private IQueryable<LetterReply> Visible')[1].split('private IQueryable<LetterReplyDto>')[0]
        self.assertIn('r.ShowForAll || r.AuthorUserId == userId || r.AddresseeUserId == userId',visible)
        self.assertNotIn('privileged',visible); self.assertNotIn('isAdmin',visible)
        self.assertNotIn('.IgnoreQueryFilters(',service)
    def test_ai_referral_redaction_precedes_filters_counts_and_exports(self):
        text=source('Inventory.Api/Services/Ai/AiDataExplorer.cs')
        block=text.split('private async Task<(bool Ok, string? Error, AiExploreResult? Result)> RunAsync<T>')[1].split('private IQueryable<T> ReadQuery<T>')[0]
        self.assertLess(block.index('ReadQuery<T>(plan.UserId)'),block.index('q = q.Where'))
        self.assertLess(block.index('ReadQuery<T>(plan.UserId)'),block.index('q.CountAsync'))
        self.assertIn('Answer = (e.ShowForAll || e.SenderUserId == userId || e.ReciverUserId == userId) ? e.Answer : ""',text)
        self.assertIn('if (typeof(T) != typeof(Erja)) return _db.Set<T>().AsNoTracking();',text)
    def test_ai_answer_action_matches_its_internal_letter_permission(self):
        text=source('Inventory.Api/Services/Ai/AiActionService.cs')
        self.assertIn('"answer_referral" => ("InnerLetters", "Read")',text)
        block=text.split('private async Task<string> ExecuteAnswerReferralAsync')[1].split('private async Task<string> ExecuteTicketAsync')[0]
        self.assertIn('expectedSourceType: 1',block)
    def test_overdue_widget_cannot_probe_private_answer_existence(self):
        text=source('Inventory.Api/Services/Dashboards/WidgetDataService.cs')
        block=text.split('case "off-inner-overdue":')[1].split('case "off-inner-by-urgency":')[0]
        self.assertIn('((e.ShowForAll || e.SenderUserId == userId || e.ReciverUserId == userId) ? e.Answer : "") == ""',block)
    def test_production_styles_and_company_boundary(self):
        self.assertIn('Inventory.Client.styles.css',source('Inventory.Client/wwwroot/index.html'))
        self.assertIn('Nav.NavigateTo(Nav.Uri, forceLoad: true)',source('Inventory.Client/Layout/MainLayout.razor'))
        component=source('Inventory.Client/Shared/LetterConversation.razor')
        self.assertIn('Auth.Changed += AuthChanged',component)
        self.assertIn('Auth.Changed -= AuthChanged',component)
        self.assertNotIn('MarkupString',component)
        self.assertIn('epoch != contextVersion',component)
if __name__=='__main__': unittest.main()
