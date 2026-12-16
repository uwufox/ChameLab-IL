using System;
using System.Collections.Generic;
using System.Globalization;
using Avalonia;
using ChameLab.Controls;
using ChameLab.Services;
using ChameLab.Models;
using ChameLab.Protocol;
using ChameLab.ViewModels;
using Xunit;

namespace ChameLab.Tests;

[Collection(AppSettingsCollection.Name)]
public sealed class PrivacyTests
{
    [Fact]
    public void TwoSettingsAreIndependentPersistAndNotifyExistingBindings()
    {
        var originalStore = AppServices.Store;
        AppServices.Register([], new MemoryKeyValueStore());
        AppSettings.Reload();
        try
        {
            var privacy = PrivacySettings.Instance;
            Assert.False(privacy.HideSensitiveData);
            Assert.False(privacy.HideNames);

            var changes = new List<string?>();
            void Changed(object? sender, System.ComponentModel.PropertyChangedEventArgs e) => changes.Add(e.PropertyName);
            privacy.PropertyChanged += Changed;
            try
            {
                privacy.HideSensitiveData = true;
                Assert.True(privacy.HideSlotUidsEffective);
                Assert.True(privacy.HideCardUidsEffective);
                Assert.True(privacy.HideDumps);
                Assert.False(privacy.HideNames);
                Assert.Contains(nameof(privacy.HideCardUidsEffective), changes);
                Assert.Contains(nameof(privacy.HideDumps), changes);
                privacy.HideNames = true;
                Assert.True(privacy.HideSlotNames);
                Assert.True(privacy.HideCardNames);
                Assert.True(privacy.HideFolderNames);
                Assert.True(privacy.HideDictionaryNames);
                Assert.Contains(nameof(privacy.HideFolderNames), changes);
                AppSettings.Reload();
                Assert.True(privacy.HideSensitiveData);
                Assert.True(privacy.HideNames);
                privacy.HideSensitiveData = false;
                Assert.False(privacy.HideCardUidsEffective);
                Assert.False(privacy.HideDumps);
                Assert.True(privacy.HideNames);
            }
            finally { privacy.PropertyChanged -= Changed; }
        }
        finally
        {
            AppServices.Register([], originalStore);
            AppSettings.Reload();
        }
    }

    [Theory]
    [InlineData("privacyHideAllUids", true)]
    [InlineData("privacyHideSlotUids", true)]
    [InlineData("privacyHideCardUids", true)]
    [InlineData("privacyHideDumps", true)]
    [InlineData("privacyHideSlotNames", false)]
    [InlineData("privacyHideCardNames", false)]
    [InlineData("privacyHideFolderNames", false)]
    [InlineData("privacyHideDictionaryNames", false)]
    public void LegacySettingsMigrateWithoutExposingData(string key, bool sensitive)
    {
        var originalStore = AppServices.Store;
        AppServices.Register([], new MemoryKeyValueStore());
        AppSettings.Reload();
        try
        {
            var privacy = PrivacySettings.Instance;
            AppSettings.Set(key, true);
            Assert.Equal(sensitive, privacy.HideSensitiveData);
            Assert.Equal(!sensitive, privacy.HideNames);
            if (sensitive)
            {
                privacy.HideSensitiveData = false;
                AppSettings.Reload();
                Assert.False(privacy.HideCardUidsEffective);
            }
            else
            {
                privacy.HideNames = false;
                AppSettings.Reload();
                Assert.False(privacy.HideNames);
            }
        }
        finally
        {
            AppServices.Register([], originalStore);
            AppSettings.Reload();
        }
    }

    [Fact]
    public void LfSlotMasksSavedNamesWithoutHidingUnmatchedTypes()
    {
        var library = new CardLibrary(new MemoryKeyValueStore());
        library.Add(new CardSave { Name = "Private extra", Tag = TagSpecificType.Em410x, Uid = [1, 2, 3, 4, 5] });
        var slot = new SlotItemViewModel(new SlotInfo
        {
            Index = 1, LfType = TagSpecificType.Em410x, LfNick = "Private main",
            LfCycle = new LfCardCycle([
                new LfCycleCard(TagSpecificType.Em410x, [1, 2, 3, 4, 5]),
                new LfCycleCard(TagSpecificType.Em410x, [6, 7, 8, 9, 10])
            ])
        }, library);
        object? Convert(bool hideNames, bool hideUids) =>
            SlotLfNamesPrivacyConverter.Instance.Convert(
                [slot, slot.LfNames, false, hideNames, false, hideUids],
                typeof(string), null, CultureInfo.InvariantCulture);

        var hidden = Assert.IsType<string>(Convert(true, false));
        Assert.DoesNotContain("Private main", hidden);
        Assert.DoesNotContain("Private extra", hidden);
        Assert.Contains("EM", hidden, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Private extra", Assert.IsType<string>(Convert(false, false)));
        Assert.Contains("Private extra", slot.LfNames);
    }

    [Theory]
    [InlineData("MIFARE · UID 04 A1 B2 C3", "MIFARE · UID ********")]
    [InlineData("EM410X 1122334455  •  EM410X AA:BB:CC:DD:EE", "EM410X ********  •  EM410X ********")]
    [InlineData("MIFARE · UID 01 02 03 04 05 06 07 08 09 0A", "MIFARE · UID ********")]
    public void UidsAreMaskedInsideListText(string text, string expected) =>
        Assert.Equal(expected, PrivacyTextBlock.Mask(text, hideValue: false, hideUid: true));

    [Fact]
    public void KnownUidAndNamesAreMaskedWithoutChangingTheirSource()
    {
        const string text = "Card · UID 01 02 03 04 05 06 07 08 09 0A 0B";
        const string uid = "01 02 03 04 05 06 07 08 09 0A 0B";
        Assert.Equal("Card · UID ********", PrivacyTextBlock.Mask(text, false, true, uid));
        Assert.Equal("********", PrivacyTextBlock.Mask(text, true, false));
        Assert.Equal(text, PrivacyTextBlock.Mask(text, false, false, uid));
        Assert.Equal("-", PrivacyTextBlock.Mask("-", false, true, "-"));
    }

    [Theory]
    [InlineData("IL DEADBEEF", false, true, true)]
    [InlineData("Office", false, true, false)]
    [InlineData("Office", true, false, true)]
    [InlineData("IL DEADBEEF", false, false, false)]
    public void NameInputHidesEmbeddedUidWithoutHidingOtherNames(string value, bool hideNames, bool hideData, bool expected) =>
        Assert.Equal(expected, PrivacyNameInputConverter.Instance.Convert(
            [value, hideNames, hideData], typeof(bool), null, CultureInfo.InvariantCulture));

    [Fact]
    public void TooltipMaskWaitsForPrivacyStateAndRestoresOriginalWhenDisabled()
    {
        var converter = PrivacyMaskConverter.Instance;
        object? Convert(object? hidden, object? uid) =>
            converter.Convert(["Private 04A1B2C3", hidden, uid], typeof(string), null, CultureInfo.InvariantCulture);

        Assert.Null(Convert(AvaloniaProperty.UnsetValue, false));
        Assert.Equal("********", Convert(true, false));
        Assert.Equal("Private ********", Convert(false, true));
        Assert.Equal("Private 04A1B2C3", Convert(false, false));
    }

    [Theory]
    [InlineData(true, false, false, false, "Secret folder/Card")]
    [InlineData(true, true, false, false, "Secret folder/********")]
    [InlineData(true, false, false, true, "********/Card")]
    [InlineData(false, false, true, false, "Secret folder/********")]
    [InlineData(false, true, false, false, "Secret folder/Card")]
    public void BackupPathMasksOnlyTheSelectedCategory(bool isCard, bool hideCards, bool hideDictionaries,
        bool hideFolders, string expected)
    {
        var result = BackupPathPrivacyConverter.Instance.Convert(
            ["Secret folder/Card", isCard, hideCards, hideDictionaries, hideFolders, false, null],
            typeof(string), null, CultureInfo.InvariantCulture);
        Assert.Equal(expected, result);
    }

    [Fact]
    public void BackupPathMasksKnownShortUid()
    {
        var result = BackupPathPrivacyConverter.Instance.Convert(
            ["Folder/01 02", true, false, false, false, true, "01 02"],
            typeof(string), null, CultureInfo.InvariantCulture);
        Assert.Equal("Folder/********", result);
    }

    [Fact]
    public void EmbeddedNameMaskKeepsTheQuestionAndWaitsForSettings()
    {
        var converter = EmbeddedPrivacyConverter.Instance;
        object? Convert(object? hideName, object? hideUid) => converter.Convert(
            ["Save Secret Card?", "Secret Card", hideName, hideUid], typeof(string), null, CultureInfo.InvariantCulture);
        Assert.Equal("Save ********?", Convert(true, false));
        Assert.Equal("Save Secret Card?", Convert(false, false));
        Assert.Null(Convert(AvaloniaProperty.UnsetValue, false));
    }

    [Theory]
    [InlineData(true, false, true, false, false, "********")]
    [InlineData(false, false, true, false, false, "Private 04A1B2C3")]
    [InlineData(false, true, false, false, false, "********")]
    [InlineData(false, false, false, true, false, "Private ********")]
    [InlineData(true, false, false, false, true, "Private ********")]
    [InlineData(false, false, false, false, true, "Private 04A1B2C3")]
    public void SlotCardNamesAndUidsRespectTheirOwnSettings(bool hasMatch, bool hideSlotNames,
        bool hideCardNames, bool hideSlotUids, bool hideCardUids, string expected)
    {
        var result = SlotCardPrivacyConverter.Instance.Convert(
            ["Private 04A1B2C3", hasMatch, hideSlotNames, hideCardNames, hideSlotUids, hideCardUids],
            typeof(string), null, CultureInfo.InvariantCulture);
        Assert.Equal(expected, result);
    }

    [Fact]
    public void HidingSlotNamesDoesNotHideTypeAndUidSubtitle()
    {
        var converter = SlotCardPrivacyConverter.Instance;
        var values = new object?[] { "MIFARE · UID 04 A1 B2 C3", true, true, true, false, false };
        Assert.Equal("MIFARE · UID 04 A1 B2 C3",
            converter.Convert(values, typeof(string), "UidOnly", CultureInfo.InvariantCulture));
        values[4] = true;
        Assert.Equal("MIFARE · UID ********",
            converter.Convert(values, typeof(string), "UidOnly", CultureInfo.InvariantCulture));
        values[1] = AvaloniaProperty.UnsetValue;
        Assert.Null(converter.Convert(values, typeof(string), "UidOnly", CultureInfo.InvariantCulture));
    }

}
