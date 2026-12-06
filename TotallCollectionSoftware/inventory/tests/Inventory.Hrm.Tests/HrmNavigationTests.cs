using System.Text.RegularExpressions;
using Inventory.Client.Services;
using Xunit;

namespace Inventory.Hrm.Tests;

/// <summary>تست‌های ناوبری بخش‌های HRM — منطق خالص HrmNavigation و سازگاری آن با صفحه‌های واقعی.</summary>
public class HrmNavigationTests
{
    private static readonly string[] PayrollKeys =
        { "slips", "comp", "loans", "param", "statutory", "benefits", "accounting" };

    // ── ساختار زیرمنو ─────────────────────────────────────────────────────────

    [Fact]
    public void EveryGroup_HasValidDefaultSection()
    {
        foreach (var g in HrmNavigation.Groups)
        {
            Assert.NotNull(g.Find(g.DefaultSection));
            Assert.Equal(g.Default.Id, g.DefaultSection);
        }
    }

    [Fact]
    public void EveryGroup_CorrespondsToAModuleItem()
    {
        var hrefs = HrmNavigation.Items.Select(i => i.Href).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var g in HrmNavigation.Groups)
            Assert.Contains("hrm/" + g.Id, hrefs);
    }

    [Fact]
    public void SectionIds_AreUniqueWithinEachGroup()
    {
        foreach (var g in HrmNavigation.Groups)
        {
            var ids = g.Sections.Select(s => s.Id).ToList();
            Assert.Equal(ids.Count, ids.Distinct(StringComparer.OrdinalIgnoreCase).Count());
        }
    }

    [Fact]
    public void SectionHref_FollowsModuleSectionPattern()
    {
        foreach (var g in HrmNavigation.Groups)
            foreach (var s in g.Sections)
                Assert.Equal($"hrm/{g.Id}/{s.Id}", s.Href);
    }

    [Fact]
    public void SectionTitles_AreCleanText()
    {
        // عنوان بخش نباید حاوی کد Razor/HTML باشد (باگ قبلی: قطعهٔ Razor داخل رشتهٔ عنوان)
        foreach (var g in HrmNavigation.Groups)
            foreach (var s in g.Sections)
            {
                Assert.DoesNotContain("@", s.Title);
                Assert.DoesNotContain("{", s.Title);
                Assert.DoesNotContain("<", s.Title);
            }
    }

    [Fact]
    public void RequiredModules_HaveSubmenuGroups()
    {
        // ۱۶ ماژول هدف: پایه و سازمان، حضور و کارکرد، حقوق، عملکرد، آموزش، رفاه، روابط کار، گزارش‌ها،
        // میزکار پرسنلی، مهاجرت داده، جذب، جانشین‌پروری، استعداد/هوش مصنوعی، تحلیل منابع انسانی،
        // استودیوی داشبورد و پروندهٔ پرسنلی/کارگزینی
        var ids = HrmNavigation.Groups.Select(g => g.Id).ToHashSet(StringComparer.Ordinal);
        foreach (var id in new[]
                 {
                     "base", "attendance", "payroll", "performance", "training", "welfare", "labor", "reports",
                     "self-service", "migration", "recruitment", "succession", "talent-ai", "analytics",
                     "dashboard-studio", "personnel"
                 })
            Assert.Contains(id, ids);
    }

    // ── Locate ────────────────────────────────────────────────────────────────

    [Fact]
    public void Locate_ModuleRoot_ReturnsDefaultSection()
    {
        var (g, s) = HrmNavigation.Locate("hrm/payroll");
        Assert.NotNull(g);
        Assert.Equal("payroll", g!.Id);
        Assert.NotNull(s);
        Assert.Equal("slips", s!.Id);
    }

    [Fact]
    public void Locate_Section_IsCaseInsensitive()
    {
        var (_, s) = HrmNavigation.Locate("hrm/payroll/COMP");
        Assert.NotNull(s);
        Assert.Equal("comp", s!.Id);
    }

    [Fact]
    public void Locate_InvalidSection_ReturnsGroupWithoutSection()
    {
        var (g, s) = HrmNavigation.Locate("hrm/payroll/bogus");
        Assert.NotNull(g);
        Assert.Null(s);
    }

    [Fact]
    public void Locate_UnknownModule_ReturnsNulls()
    {
        var (g, s) = HrmNavigation.Locate("hrm/unknown/thing");
        Assert.Null(g);
        Assert.Null(s);
    }

    [Fact]
    public void Locate_IgnoresQueryStringAndTrailingSlash()
    {
        var (_, s) = HrmNavigation.Locate("hrm/payroll/loans/?section=comp");
        Assert.NotNull(s);
        Assert.Equal("loans", s!.Id);
    }

    [Fact]
    public void IsSectionActive_TrueOnlyForCurrentSection()
    {
        Assert.True(HrmNavigation.IsSectionActive("hrm/payroll/comp", "payroll", "comp"));
        Assert.False(HrmNavigation.IsSectionActive("hrm/payroll/comp", "payroll", "slips"));
        Assert.True(HrmNavigation.IsSectionActive("hrm/payroll", "payroll", "slips")); // ریشه = بخش پیش‌فرض
    }

    // ── ResolveSection ────────────────────────────────────────────────────────

    [Fact]
    public void ResolveSection_UsesRouteParameter()
    {
        Assert.Equal("comp", HrmNavigation.ResolveSection("comp", "hrm/payroll/comp", PayrollKeys));
    }

    [Fact]
    public void ResolveSection_RouteParameterWinsOverQuery()
    {
        Assert.Equal("comp", HrmNavigation.ResolveSection("comp", "hrm/payroll?section=loans", PayrollKeys));
    }

    [Fact]
    public void ResolveSection_FallsBackToLegacyQueryParameter()
    {
        Assert.Equal("loans", HrmNavigation.ResolveSection(null, "hrm/payroll?section=loans", PayrollKeys));
        Assert.Equal("loans", HrmNavigation.ResolveSection("", "hrm/payroll?x=1&SECTION=loans", PayrollKeys));
    }

    [Fact]
    public void ResolveSection_DecodesUrlEncodedQueryValue()
    {
        Assert.Equal("accounting", HrmNavigation.ResolveSection(null, "hrm/payroll?section=%61ccounting", PayrollKeys));
    }

    [Fact]
    public void ResolveSection_ReturnsCanonicalKey_RegardlessOfCase()
    {
        Assert.Equal("slips", HrmNavigation.ResolveSection("SLIPS", "hrm/payroll/SLIPS", PayrollKeys));
    }

    [Fact]
    public void ResolveSection_InvalidOrMissing_ReturnsNull()
    {
        Assert.Null(HrmNavigation.ResolveSection("bogus", "hrm/payroll/bogus", PayrollKeys));
        Assert.Null(HrmNavigation.ResolveSection(null, "hrm/payroll", PayrollKeys));
        Assert.Null(HrmNavigation.ResolveSection(null, "hrm/payroll?section=bogus", PayrollKeys));
        Assert.Null(HrmNavigation.ResolveSection(null, null, PayrollKeys));
    }

    [Fact]
    public void Href_BuildsModuleSectionPath()
    {
        Assert.Equal("hrm/self-service/requests", HrmNavigation.Href("self-service", "requests"));
    }

    // ── سازگاری زیرمنو با صفحه‌های واقعی ──────────────────────────────────────

    [Fact]
    public void Pages_ExposeSectionRouteAndKeys_ForEveryGroup()
    {
        var dir = FindHrmPagesDir();
        // اگر تست از بیرون مخزن اجرا شود (باینری کپی‌شده)، بررسی فایل‌ها انجام نمی‌شود.
        if (dir == null) return;

        foreach (var g in HrmNavigation.Groups)
        {
            var file = Directory.EnumerateFiles(dir!, "*.razor").FirstOrDefault(f =>
                Regex.IsMatch(File.ReadAllText(f), $@"@page\s+""/hrm/{Regex.Escape(g.Id)}"""));
            Assert.True(file != null, $"صفحهٔ ماژول «{g.Id}» با مسیر /hrm/{g.Id} پیدا نشد.");

            var src = File.ReadAllText(file!);
            var name = Path.GetFileName(file!);
            Assert.Matches(new Regex($@"@page\s+""/hrm/{Regex.Escape(g.Id)}/\{{Section\}}"""), src);

            var keysMatch = Regex.Match(src, @"SectionKeys\s*=\s*new\(StringComparer\.\w+\)\s*\{([^}]*)\}", RegexOptions.Singleline);
            Assert.True(keysMatch.Success, $"{name}: SectionKeys پیدا نشد.");
            var keys = Regex.Matches(keysMatch.Groups[1].Value, "\"([^\"]+)\"")
                .Select(m => m.Groups[1].Value).ToHashSet(StringComparer.Ordinal);
            foreach (var s in g.Sections)
                Assert.True(keys.Contains(s.Id), $"{name}: کلید بخش «{s.Id}» در SectionKeys نیست.");

            var def = Regex.Match(src, @"const string DefaultSection = ""([^""]+)"";");
            Assert.True(def.Success, $"{name}: DefaultSection پیدا نشد.");
            Assert.Equal(g.DefaultSection, def.Groups[1].Value);

            // نوار تب داخلی قدیمی نباید باقی مانده باشد
            Assert.DoesNotContain("_sectionLocked", src);
            Assert.DoesNotMatch(new Regex(@"@onclick=['""]\(\)\s*=>\s*(?:tab|hubTab)\s*=\s*"""), src);
            if (g.Id != "personnel")
            {
                // در «پروندهٔ پرسنلی» تب‌های درونی خودِ پرونده (هویت/اشتغال/تماس/...) عمداً باقی مانده‌اند
                Assert.DoesNotMatch(new Regex(@"private\s+void\s+(?:Tab|Show)\w+\(\)\s*=>\s*tab\s*="), src);
                Assert.DoesNotMatch(new Regex(@"private\s+string\s+Tab(?:Btn|Class)\("), src);
            }
        }
    }

    private static string? FindHrmPagesDir()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        for (var i = 0; i < 10 && dir != null; i++, dir = dir.Parent)
        {
            var candidate = Path.Combine(dir.FullName, "src", "Inventory.Client", "Pages", "Hrm");
            if (Directory.Exists(candidate)) return candidate;
        }
        return null;
    }
}
