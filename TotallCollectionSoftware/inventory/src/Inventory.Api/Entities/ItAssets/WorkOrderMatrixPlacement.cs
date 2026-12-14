namespace Inventory.Api.Data;

/// <summary>
/// چیدمان شخصیِ ماتریس آیزنهاور — هر کاربر می‌تواند هر دستور کاری را که می‌بیند
/// (دستور خودش یا محول‌شده به او) در یکی از چهار خانهٔ مهم/فوری بگذارد.
/// نبودِ رکورد یعنی «چیدمان خودکار» بر اساس اولویت و مهلت.
/// </summary>
public class WorkOrderMatrixPlacement
{
    public int Id { get; set; }

    /// <summary>شناسهٔ دستور کار.</summary>
    public int OrderId { get; set; }

    /// <summary>کاربری که این چیدمان برای اوست.</summary>
    public int UserId { get; set; }

    /// <summary>۱=مهم و فوری | ۲=مهم و غیرفوری | ۳=غیرمهم و فوری | ۴=غیرمهم و غیرفوری</summary>
    public int Quadrant { get; set; }

    public DateTime UpdatedAt { get; set; } = DateTime.Now;
}
