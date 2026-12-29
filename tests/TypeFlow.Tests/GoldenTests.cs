using System.Text.Json;
using TypeFlow.Core;
using Xunit;

namespace TypeFlow.Tests;

public sealed class GoldenFixtures
{
    public List<GoldenLocale> Locales { get; set; } = new();
    public List<GoldenPair> FaNoIgnoreUpper { get; set; } = new();
    public sealed class GoldenLocale
    {
        public int Lcid { get; set; }
        public bool SupportsCaps { get; set; }
        public string Hello { get; set; } = "";
        public List<GoldenPair> Virtual { get; set; } = new();
        public List<GoldenPair> Reverse { get; set; } = new();
        public List<GoldenPair> UpperLower { get; set; } = new();
        public List<GoldenPair> SingleAscii { get; set; } = new();
    }
    public sealed class GoldenPair
    {
        public string Input { get; set; } = "";
        public string Output { get; set; } = "";
    }
}

public sealed class GoldenTests
{
    private static readonly GoldenFixtures Fixtures = Load();

    private static GoldenFixtures Load()
    {
        string path = Path.Combine(AppContext.BaseDirectory, "fixtures", "golden.json");
        string json = File.ReadAllText(path);
        return JsonSerializer.Deserialize<GoldenFixtures>(json, new JsonSerializerOptions { PropertyNameCaseInsensitive = true })!;
    }

    public static IEnumerable<object[]> LocaleIds() => Fixtures.Locales.Select(l => new object[] { l.Lcid });

    private static GoldenFixtures.GoldenLocale Locale(int lcid) => Fixtures.Locales.First(l => l.Lcid == lcid);

    [Fact]
    public void AllEmbeddedKeyboardMapsLoad()
    {
        Assert.Equal(205, KeyboardMaps.All.Count);
        Assert.True(KeyboardMaps.All.Sum(p => p.Value.Count) >= 39000);
        Assert.NotNull(KeyboardMaps.ForLcid(1065));
        Assert.NotNull(KeyboardMaps.ForLcid(1033));
        Assert.Null(KeyboardMaps.ForLcid(1037));
    }

    [Theory]
    [MemberData(nameof(LocaleIds))]
    public void VirtualConversionMatchesOriginalSdk(int lcid)
    {
        var locale = Locale(lcid);
        var converter = new LayoutConverter(lcid, ignoreUpperCase: !locale.SupportsCaps, useWindowsLayoutApi: false);
        Assert.Equal(locale.SupportsCaps, converter.SupportsCapitalChars);
        foreach (var pair in locale.Virtual)
        {
            string actual = converter.ConvertVirtual(pair.Input, activeWindowLangEnglish: false);
            Assert.True(pair.Output == actual,
                $"LCID {lcid} virtual [{Escape(pair.Input)}]: expected [{Escape(pair.Output)}] got [{Escape(actual)}]");
        }
    }

    [Theory]
    [MemberData(nameof(LocaleIds))]
    public void SingleAsciiMatchesOriginalSdk(int lcid)
    {
        var locale = Locale(lcid);
        var converter = new LayoutConverter(lcid, ignoreUpperCase: !locale.SupportsCaps, useWindowsLayoutApi: false);
        foreach (var pair in locale.SingleAscii)
        {
            char input = pair.Input[0];
            char expected = pair.Output.Length > 0 ? pair.Output[0] : '\0';
            char actual = converter.ConvertVirtual(pair.Input)[0];
            Assert.True(expected == actual,
                $"LCID {lcid} single U+{(int)input:X4}: expected U+{(int)expected:X4} got U+{(int)actual:X4}");
        }
    }

    [Theory]
    [MemberData(nameof(LocaleIds))]
    public void ReverseMatchesOriginalSdk(int lcid)
    {
        var locale = Locale(lcid);
        foreach (var pair in locale.Reverse)
        {
            string actual = LayoutConverter.ConvertReverse(pair.Input, ignoreEnglishWhenReverse: true);
            Assert.True(pair.Output == actual,
                $"LCID {lcid} reverse [{Escape(pair.Input)}]: expected [{Escape(pair.Output)}] got [{Escape(actual)}]");
        }
    }

    [Theory]
    [MemberData(nameof(LocaleIds))]
    public void UpperLowerMatchesOriginalSdk(int lcid)
    {
        var locale = Locale(lcid);
        foreach (var pair in locale.UpperLower)
        {
            string actual = LayoutConverter.ConvertUpperLower(pair.Input);
            Assert.True(pair.Output == actual,
                $"LCID {lcid} upperLower [{Escape(pair.Input)}]: expected [{Escape(pair.Output)}] got [{Escape(actual)}]");
        }
    }

    [Fact]
    public void PersianWithCaseSensitivityDisabledMatchesOriginalSdk()
    {
        var converter = new LayoutConverter(1065, ignoreUpperCase: false, useWindowsLayoutApi: false);
        foreach (var pair in Fixtures.FaNoIgnoreUpper)
        {
            string actual = converter.ConvertVirtual(pair.Input);
            Assert.True(pair.Output == actual,
                $"fa no-ignore [{Escape(pair.Input)}]: expected [{Escape(pair.Output)}] got [{Escape(actual)}]");
        }
    }

    [Fact]
    public void PersianSamplesAreAsExpectedByHand()
    {
        var fa = new LayoutConverter(1065, ignoreUpperCase: true);
        Assert.Equal("سلام دنیا", fa.ConvertVirtual("sghl nkdh"));
        Assert.Equal("sghl nkdh", fa.ConvertVirtual("سلام دنیا"));
        Assert.Equal("d;\\'", fa.ConvertVirtual("یکپگ"));
        Assert.Equal("سلامودنیا", fa.ConvertVirtual("sghl,nkdh"));
        Assert.Equal("سلامکدنیا", fa.ConvertVirtual("sghl;nkdh"));
        Assert.Equal("ایند مالس", LayoutConverter.ConvertReverse("سلام دنیا", true));
        Assert.Equal("", LayoutConverter.ConvertUpperLower("سلام"));
        Assert.Equal("hello", LayoutConverter.ConvertUpperLower("Hello"));
    }

    private static string Escape(string s) => string.Concat(s.Select(c => c < 32 || c > 126 ? $"\\u{(int)c:X4}" : c.ToString()));
}
