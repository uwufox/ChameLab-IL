using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Data.Converters;
using ChameLab.ViewModels;

namespace ChameLab.Controls;

public sealed partial class PrivacyTextBlock : TextBlock
{
    protected override Type StyleKeyOverride => typeof(TextBlock);

    public static readonly StyledProperty<string?> ValueProperty =
        AvaloniaProperty.Register<PrivacyTextBlock, string?>(nameof(Value));
    public static readonly StyledProperty<bool> HideValueProperty =
        AvaloniaProperty.Register<PrivacyTextBlock, bool>(nameof(HideValue));
    public static readonly StyledProperty<bool> HideUidProperty =
        AvaloniaProperty.Register<PrivacyTextBlock, bool>(nameof(HideUid));
    public static readonly StyledProperty<bool> CanHideValueProperty =
        AvaloniaProperty.Register<PrivacyTextBlock, bool>(nameof(CanHideValue), true);
    public static readonly StyledProperty<string?> KnownUidProperty =
        AvaloniaProperty.Register<PrivacyTextBlock, string?>(nameof(KnownUid));

    [GeneratedRegex(@"(?<![0-9a-f])(?:[0-9a-f]{2}[ :\-]?){3,}[0-9a-f]{2}(?![0-9a-f])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex UidPattern();

    public string? Value { get => GetValue(ValueProperty); set => SetValue(ValueProperty, value); }
    public bool HideValue { get => GetValue(HideValueProperty); set => SetValue(HideValueProperty, value); }
    public bool HideUid { get => GetValue(HideUidProperty); set => SetValue(HideUidProperty, value); }
    public bool CanHideValue { get => GetValue(CanHideValueProperty); set => SetValue(CanHideValueProperty, value); }
    public string? KnownUid { get => GetValue(KnownUidProperty); set => SetValue(KnownUidProperty, value); }

    internal static string? Mask(string? value, bool hideValue, bool hideUid, string? knownUid = null)
    {
        if (string.IsNullOrEmpty(value)) return value;
        if (hideValue) return "********";
        if (!hideUid) return value;
        if (!string.IsNullOrWhiteSpace(knownUid) && knownUid != "-")
            value = value.Replace(knownUid, "********", StringComparison.OrdinalIgnoreCase);
        return UidPattern().Replace(value, "********");
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == ValueProperty || change.Property == HideValueProperty
            || change.Property == HideUidProperty || change.Property == CanHideValueProperty
            || change.Property == KnownUidProperty)
            Text = Mask(Value, HideValue && CanHideValue, HideUid, KnownUid);
    }
}

public sealed class PrivacyMaskConverter : IMultiValueConverter
{
    public static readonly PrivacyMaskConverter Instance = new();

    public object? Convert(IList<object?> values, Type targetType, object? parameter, CultureInfo culture) =>
        values.Count == 3 && values[1] is bool hideValue && values[2] is bool hideUid
            ? PrivacyTextBlock.Mask(values[0] as string, hideValue, hideUid)
            : null;
}

public sealed class PrivacyNameInputConverter : IMultiValueConverter
{
    public static readonly PrivacyNameInputConverter Instance = new();

    public object Convert(IList<object?> values, Type targetType, object? parameter, CultureInfo culture)
    {
        if (values.Count != 3 || values[1] is not bool hideName || values[2] is not bool hideUid)
            return true;
        var value = values[0] as string;
        return hideName || hideUid && value != PrivacyTextBlock.Mask(value, false, true);
    }
}

public sealed class BackupPathPrivacyConverter : IMultiValueConverter
{
    public static readonly BackupPathPrivacyConverter Instance = new();

    public object? Convert(IList<object?> values, Type targetType, object? parameter, CultureInfo culture)
    {
        if (values.Count != 7 || values[1] is not bool isCard || values[2] is not bool hideCardNames
            || values[3] is not bool hideDictionaryNames || values[4] is not bool hideFolderNames
            || values[5] is not bool hideUid)
            return null;
        if (values[0] is not string path) return null;
        var separator = path.LastIndexOf('/');
        var folder = separator >= 0 ? path[..separator] : null;
        var name = separator >= 0 ? path[(separator + 1)..] : path;
        var knownUid = values[6] as string;
        var maskedName = PrivacyTextBlock.Mask(name, isCard ? hideCardNames : hideDictionaryNames, hideUid, knownUid);
        return folder is null ? maskedName
            : $"{PrivacyTextBlock.Mask(folder, hideFolderNames, hideUid, knownUid)}/{maskedName}";
    }
}

public sealed class EmbeddedPrivacyConverter : IMultiValueConverter
{
    public static readonly EmbeddedPrivacyConverter Instance = new();

    public object? Convert(IList<object?> values, Type targetType, object? parameter, CultureInfo culture)
    {
        if (values.Count != 4 || values[2] is not bool hideValue || values[3] is not bool hideUid)
            return null;
        var text = values[0] as string;
        var value = values[1] as string;
        if (text is not null && !string.IsNullOrEmpty(value) && hideValue)
            text = text.Replace(value, "********", StringComparison.Ordinal);
        return PrivacyTextBlock.Mask(text, false, hideUid);
    }
}

public sealed class SlotCardPrivacyConverter : IMultiValueConverter
{
    public static readonly SlotCardPrivacyConverter Instance = new();

    public object? Convert(IList<object?> values, Type targetType, object? parameter, CultureInfo culture)
    {
        if (values.Count != 6 || values[1] is not bool hasMatch
            || values[2] is not bool hideSlotNames || values[3] is not bool hideCardNames
            || values[4] is not bool hideSlotUids || values[5] is not bool hideCardUids)
            return null;

        var hideName = !Equals(parameter, "UidOnly") && (hideSlotNames || hasMatch && hideCardNames);
        return PrivacyTextBlock.Mask(values[0] as string, hideName, hideSlotUids || hasMatch && hideCardUids);
    }

}

public sealed class SlotLfNamesPrivacyConverter : IMultiValueConverter
{
    public static readonly SlotLfNamesPrivacyConverter Instance = new();

    public object? Convert(IList<object?> values, Type targetType, object? parameter, CultureInfo culture)
    {
        if (values.Count != 6 || values[0] is not SlotItemViewModel slot || values[1] is not string names
            || values[2] is not bool hideSlotNames || values[3] is not bool hideCardNames
            || values[4] is not bool hideSlotUids || values[5] is not bool hideCardUids)
            return null;
        if (hideSlotNames || !slot.HasLf)
            return PrivacyTextBlock.Mask(names, hideSlotNames, hideSlotUids);

        var result = new List<string?>
        {
            PrivacyTextBlock.Mask(slot.LfLabel, hideCardNames && !string.IsNullOrEmpty(slot.LfNick),
                hideSlotUids || hideCardUids)
        };
        foreach (var (name, isSaved) in slot.LfExtraNames())
            result.Add(PrivacyTextBlock.Mask(name, isSaved && hideCardNames, hideSlotUids || isSaved && hideCardUids));
        return string.Join("  •  ", result);
    }
}

public sealed class SlotSummaryPrivacyConverter : IMultiValueConverter
{
    public static readonly SlotSummaryPrivacyConverter Instance = new();

    public object? Convert(IList<object?> values, Type targetType, object? parameter, CultureInfo culture)
    {
        if (values.Count != 6 || values[0] is not SlotItemViewModel slot || values[1] is not string summary
            || values[2] is not bool hideSlotNames || values[3] is not bool hideCardNames
            || values[4] is not bool hideSlotUids || values[5] is not bool hideCardUids)
            return null;
        return PrivacyTextBlock.Mask(summary,
            hideSlotNames || hideCardNames && slot.HasLf && !string.IsNullOrEmpty(slot.LfNick),
            hideSlotUids || hideCardUids);
    }
}
