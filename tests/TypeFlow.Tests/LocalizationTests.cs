using System.Text.Json;
using TypeFlow.Core;
using Xunit;

namespace TypeFlow.Tests;

public sealed class LocalizationTests
{
    [Fact]
    public void PersianAndEnglishStringFilesHaveIdenticalNonEmptyKeys()
    {
        string dir = Path.Combine(AppContext.BaseDirectory, "Localization");
        Dictionary<string, string> fa = JsonSerializer.Deserialize<Dictionary<string, string>>(
            File.ReadAllText(Path.Combine(dir, "strings.fa.json")))!;
        Dictionary<string, string> en = JsonSerializer.Deserialize<Dictionary<string, string>>(
            File.ReadAllText(Path.Combine(dir, "strings.en.json")))!;

        Assert.NotEmpty(fa);
        Assert.Equal(fa.Keys.OrderBy(k => k), en.Keys.OrderBy(k => k));
        foreach (var pair in fa) Assert.False(string.IsNullOrWhiteSpace(pair.Value), "empty fa value: " + pair.Key);
        foreach (var pair in en) Assert.False(string.IsNullOrWhiteSpace(pair.Value), "empty en value: " + pair.Key);
    }

    [Fact]
    public void EnglishStringsDoNotContainPersianLetters()
    {
        string dir = Path.Combine(AppContext.BaseDirectory, "Localization");
        Dictionary<string, string> en = JsonSerializer.Deserialize<Dictionary<string, string>>(
            File.ReadAllText(Path.Combine(dir, "strings.en.json")))!;
        foreach (var pair in en)
        {
            bool hasPersian = pair.Value.Any(c => c >= '\u0600' && c <= '\u06FF');
            Assert.False(hasPersian, "untranslated English string: " + pair.Key);
        }
    }

    [Fact]
    public void ProductStringsDoNotMentionOriginalAppOrLegacyTerminology()
    {
        string dir = Path.Combine(AppContext.BaseDirectory, "Localization");
        Dictionary<string, string> fa = JsonSerializer.Deserialize<Dictionary<string, string>>(
            File.ReadAllText(Path.Combine(dir, "strings.fa.json")))!;
        Dictionary<string, string> en = JsonSerializer.Deserialize<Dictionary<string, string>>(
            File.ReadAllText(Path.Combine(dir, "strings.en.json")))!;

        foreach (Dictionary<string, string> strings in new[] { fa, en })
        {
            foreach (var pair in strings)
            {
                Assert.DoesNotContain("TypeFixer", pair.Value, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain("Oded", pair.Value, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain("TypeFixer", pair.Value, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain("TypeFlow", pair.Value, StringComparison.OrdinalIgnoreCase);
            }
        }
        foreach (var pair in fa)
            Assert.DoesNotContain("قطعه", pair.Value);
        foreach (var pair in en)
            Assert.DoesNotContain("snippet", pair.Value, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void SecondaryCoreLanguagesHaveBothDisplayNames()
    {
        foreach (LanguageOption option in LanguageCatalog.SecondaryCore)
        {
            Assert.False(string.IsNullOrWhiteSpace(option.DisplayName("fa")));
            Assert.False(string.IsNullOrWhiteSpace(option.DisplayName("en")));
            Assert.False(LanguageCatalog.IsEnglishLcid(option.Lcid));
            Assert.False(LanguageCatalog.IsRemovedLcid(option.Lcid));
        }
    }
}
