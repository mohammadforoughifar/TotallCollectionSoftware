namespace Inventory.Client.Pages;

/// <summary>
/// قرارداد دادهٔ «نقشهٔ حرارتی ماه» — پاسخ <c>GET /api/hrm/HrAttendance/matrix</c>.
/// این رکوردها عمداً در یک فایل جدا هستند تا هم <c>AttendanceHub.razor</c> و هم تست‌های دیتابیس
/// دقیقاً یک شکل را ببینند؛ نوع هر فیلد باید با JSON واقعی سرور یکی باشد
/// (مثلاً <c>WeekDay</c> در سرور عدد است: ۰=شنبه … ۶=جمعه).
/// </summary>
public sealed record CellDto(int Day, string? Status, int WorkedMinutes, int LateMinutes);

public sealed record PersonMatrixDto(int PersonId, string Code, string Name, string? Unit,
    int Present, int Absent, int LateMinutes, int OvertimeMinutes, List<CellDto> Cells);

public sealed record MatrixDayDto(int Day, byte WeekDay, bool IsHoliday, string? Label);

public sealed record MatrixTotalsDto(int Present, int Absent, int LateMinutes, int OvertimeMinutes);

public sealed record MatrixDto(short Year, byte Month, List<MatrixDayDto> Days,
    List<PersonMatrixDto> Persons, MatrixTotalsDto Totals);
