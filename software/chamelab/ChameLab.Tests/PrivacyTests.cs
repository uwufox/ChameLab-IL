using System;
using System.Collections.Generic;
using System.Globalization;
using Avalonia;
using ChameLab.Controls;
using ChameLab.Services;
using Xunit;

namespace ChameLab.Tests;

[Collection(AppSettingsCollection.Name)]
public sealed class PrivacyTests
{
    [Fact]
    public void SettingsDefaultOffPersistAndGlobalUidTakesPriority()
    {
        var originalStore = AppServices.Store;
        AppServices.Register([], new MemoryKeyValueStore());
        AppSettings.Reload();
        try
        {
            var privacy = PrivacySettings.Instance;
            Assert.False(privacy.HideAllUids);
            Assert.False(privacy.HideSlotNames);
            Assert.False(privacy.HideSlotUidsEffective);
            Assert.False(privacy.HideCardNames);
            Assert.False(privacy.HideCardUidsEffective);
            Assert.False(privacy.HideFolderNames);
            Assert.False(privacy.HideDictionaryNames);

            var changes = new List<string?>();
            void Changed(object? sender, System.ComponentModel.PropertyChangedEventArgs e) => changes.Add(e.PropertyName);
            privacy.PropertyChanged += Changed;
            try
            {
                privacy.HideSlotUids = true;
                privacy.HideAllUids = true;
                Assert.True(privacy.HideSlotUidsEffective);
                Assert.True(privacy.HideCardUidsEffective);
                Assert.Contains(nameof(privacy.HideCardUidsEffective), changes);
                AppSettings.Reload();
                Assert.True(privacy.HideAllUids);
                Assert.True(privacy.HideSlotUids);
                privacy.HideAllUids = false;
                Assert.True(privacy.HideSlotUidsEffective);
                Assert.False(privacy.HideCardUidsEffective);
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
