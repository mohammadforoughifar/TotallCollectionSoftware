using Xunit;

// هر تست دیتابیس موقت خودش را دارد، ولی اجرای موازی روی این محیط کم‌منبع
// (۲ هسته / ۲ گیگابایت) ریسک کمبود حافظه دارد؛ ترتیبی اجرا می‌شوند.
[assembly: CollectionBehavior(DisableTestParallelization = true)]
