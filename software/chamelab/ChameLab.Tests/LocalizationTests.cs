using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using ChameLab.Localization;
using Xunit;

namespace ChameLab.Tests;

/// <summary>Translations cover English strings or use the documented wizard fallback.</summary>
public sealed partial class LocalizationTests
{
    public static TheoryData<string> Translations => ["de", "es", "fr", "it", "ja", "ko", "pt", "ru", "zh-Hans"];

    [Theory]
    [InlineData("")]
    [InlineData("de")]
    [InlineData("es")]
    [InlineData("fr")]
    [InlineData("it")]
    [InlineData("ja")]
    [InlineData("ko")]
    [InlineData("pt")]
    [InlineData("ru")]
    [InlineData("zh-Hans")]
    public void InstallerIdentifiesIlOnWelcomeAndVersionHeader(string language)
    {
        var strings = Read(CultureInfo.GetCultureInfo(language));
        Assert.Contains("ChameLab IL", strings["Setup_Title"]);
        Assert.Contains("ChameLab IL", strings["Setup_Choose"]);
        Assert.Contains("ChameLab IL", strings["Setup_Versions"]);
    }

    private static readonly HashSet<string> ClassicEnrollmentEnglishFallback =
    [
        "Tools_SaveAsNewCard",
        "Tools_ClassicEnrollmentTitle",
        "Tools_ClassicEnrollmentTileTitle",
        "Tools_ClassicEnrollmentTileHint",
        "Tools_ClassicEnrollmentBack",
        "Tools_ClassicEnrollmentSetupHint",
        "Tools_ClassicEnrollmentStepSetup",
        "Tools_ClassicEnrollmentCardType",
        "Tools_ClassicEnrollmentNewCard",
        "Tools_ClassicEnrollmentSavedCard",
        "Tools_ClassicEnrollmentChooseCard",
        "Tools_ClassicEnrollmentTargetSlot",
        "Tools_ClassicEnrollmentPrepareStart",
        "Tools_ClassicEnrollmentCollectHint",
        "Tools_ClassicEnrollmentStepCollect",
        "Tools_ClassicEnrollmentNextEmulate",
        "Tools_ClassicEnrollmentEmulateHint",
        "Tools_ClassicEnrollmentEmulateInstructions",
        "Tools_ClassicEnrollmentCombinationProgress",
        "Tools_ClassicEnrollmentStepEmulate",
        "Tools_ClassicEnrollmentAutoAdvance",
        "Tools_ClassicEnrollmentPrevious",
        "Tools_ClassicEnrollmentNext",
        "Tools_ClassicEnrollmentFieldActive",
        "Tools_ClassicEnrollmentWaitingForReader",
        "Tools_ClassicEnrollmentReaderOpened",
        "Tools_ClassicEnrollmentStepResult",
        "Tools_ClassicEnrollmentUpdateCard",
        "Tools_ClassicEnrollmentSaveAsNewCard",
        "Tools_ClassicEnrollmentWriteToTag",
        "Tools_ClassicEnrollmentStartOver",
        "Tools_ClassicEnrollmentUidLengthError",
        "Tools_ClassicEnrollmentReadUid",
        "Tools_ClassicEnrollmentReadingUid",
        "Tools_ClassicEnrollmentUidRead",
        "Tools_ClassicEnrollmentChooseSourceCardError",
        "Tools_ClassicEnrollmentConfirmBeforeSlotWriteError",
        "Tools_ClassicEnrollmentSelectSlotBeforeWriteError",
        "Tools_ClassicEnrollmentNoKeysError",
        "Tools_ClassicEnrollmentSlotSaveFailed",
        "Tools_ClassicEnrollmentSlotIdentityChanged",
        "Tools_ClassicEnrollmentRetrySlotSave",
        "Tools_ClassicEnrollmentSlotSaved",
        "Tools_ClassicEnrollmentCombinationCycleRestarted",
        "Tools_ClassicEnrollmentCardSavedAsNew",
        "Tools_ClassicEnrollmentCardSaved",
        "Tools_SaveKeysToNewDictionary",
        "Tools_WriteToSlot",
    ];

    [Theory]
    [MemberData(nameof(Translations))]
    public void Translation_HasEveryStringOrFallsBackForClassicEnrollment(string language)
    {
        var english = Read(CultureInfo.InvariantCulture);
        var culture = CultureInfo.GetCultureInfo(language);
        var translated = Read(culture);
        var missing = english.Keys.Except(translated.Keys).Order().ToArray();

        Assert.All(missing, key =>
        {
            Assert.Contains(key, ClassicEnrollmentEnglishFallback);
            Assert.NotEqual("ru", language);
            Assert.Equal(english[key], Strings.ResourceManager.GetString(key, culture));
        });
        Assert.Empty(translated.Keys.Except(english.Keys).Order());
    }

    [Theory]
    [MemberData(nameof(Translations))]
    public void Translation_KeepsPlaceholders(string language)
    {
        var english = Read(CultureInfo.InvariantCulture);
        var translated = Read(CultureInfo.GetCultureInfo(language));

        var mismatched = english.Keys.Intersect(translated.Keys)
            .Where(key => !Placeholders(english[key]).SetEquals(Placeholders(translated[key])))
            .Order()
            .ToArray();
        Assert.Empty(mismatched);
    }

    [Theory]
    [InlineData("", 2)]
    [InlineData("de", 2)]
    [InlineData("es", 2)]
    [InlineData("fr", 2)]
    [InlineData("it", 2)]
    [InlineData("ja", 1)]
    [InlineData("ko", 1)]
    [InlineData("pt", 2)]
    [InlineData("ru", 3)]
    [InlineData("zh-Hans", 1)]
    public void PluralStrings_HaveEveryForm(string language, int forms)
    {
        var strings = Read(language.Length == 0 ? CultureInfo.InvariantCulture : CultureInfo.GetCultureInfo(language));

        var wrong = strings.Where(e => e.Key.StartsWith("Plural_", StringComparison.Ordinal) && e.Value.Split('|').Length != forms)
            .Select(e => e.Key).Order().ToArray();
        Assert.Empty(wrong);
    }

    [Theory]
    [InlineData(1, "{0} карта")]
    [InlineData(3, "{0} карты")]
    [InlineData(5, "{0} карт")]
    [InlineData(11, "{0} карт")]
    [InlineData(21, "{0} карта")]
    [InlineData(112, "{0} карт")]
    public void Plural_PicksRussianForm(int count, string expected)
    {
        var previous = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("ru");
        try
        {
            Assert.Equal(string.Format(expected, count), Loc.Plural("{0} карта|{0} карты|{0} карт", count));
        }
        finally { CultureInfo.CurrentUICulture = previous; }
    }

    /// <summary>The strings stored for exactly this culture, without falling back to English.</summary>
    private static Dictionary<string, string> Read(CultureInfo culture)
    {
        var set = Strings.ResourceManager.GetResourceSet(culture, createIfNotExists: true, tryParents: false);
        Assert.NotNull(set);
        return set.Cast<DictionaryEntry>().ToDictionary(e => (string)e.Key, e => (string)e.Value!);
    }

    private static HashSet<string> Placeholders(string text) =>
        PlaceholderRegex().Matches(text).Select(m => m.Groups[1].Value).ToHashSet();

    [GeneratedRegex(@"\{(\d+)(?:[,:][^}]*)?\}")]
    private static partial Regex PlaceholderRegex();
}
