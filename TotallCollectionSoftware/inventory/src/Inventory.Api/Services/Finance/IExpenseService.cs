using Inventory.Shared.Dtos;

namespace Inventory.Api.Services;

/// <summary>قرارداد سرویس هزینه‌ها (دسته‌ها + اسناد هزینه).</summary>
public interface IExpenseService
{
    // ---------------- دسته‌های هزینه ----------------
    Task<List<ExpenseCategoryDto>> GetCategoriesAsync(bool activeOnly = false, Paging.Request? pagination = null);
    Task<ExpenseCategoryDto> SaveCategoryAsync(ExpenseCategoryDto dto);
    Task DeleteCategoryAsync(int id);

    // ---------------- اسناد هزینه ----------------
    Task<PagedResult<ExpenseDto>> GetExpensesAsync(string? search, int? categoryId, DateTime? from, DateTime? to, int page, int pageSize);
    Task<ExpenseDto?> GetExpenseAsync(int id);
    Task<ExpenseReportDto> GetReportAsync(int? categoryId, DateTime? from, DateTime? to, string? payment = null);
    Task<List<string>> SuggestPayeesAsync(string term);
    Task<ExpenseDto> SaveExpenseAsync(ExpenseDto dto);
    Task DeleteExpenseAsync(int id);

    /// <summary>جمع هزینه‌های یک بازه (برای داشبورد).</summary>
    Task<decimal> GetTotalAsync(DateTime from, DateTime to);
}
