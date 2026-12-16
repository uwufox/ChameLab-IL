using System.Text.Json.Nodes;
using ReactiveUI;

namespace ChameLab.Services;

public sealed class PrivacySettings : ReactiveObject
{
    public static PrivacySettings Instance { get; } = new();

    private static bool Read(string key) =>
        AppSettings.Get(key) is JsonValue value && value.TryGetValue<bool>(out var enabled) && enabled;

    private void Set(string key, bool value, string property)
    {
        if (Read(key) == value) return;
        AppSettings.Set(key, value);
        this.RaisePropertyChanged(property);
        this.RaisePropertyChanged(nameof(HideSlotUidsEffective));
        this.RaisePropertyChanged(nameof(HideCardUidsEffective));
    }

    public bool HideAllUids
    {
        get => Read("privacyHideAllUids");
        set => Set("privacyHideAllUids", value, nameof(HideAllUids));
    }

    public bool HideSlotNames
    {
        get => Read("privacyHideSlotNames");
        set => Set("privacyHideSlotNames", value, nameof(HideSlotNames));
    }

    public bool HideSlotUids
    {
        get => Read("privacyHideSlotUids");
        set => Set("privacyHideSlotUids", value, nameof(HideSlotUids));
    }

    public bool HideCardNames
    {
        get => Read("privacyHideCardNames");
        set => Set("privacyHideCardNames", value, nameof(HideCardNames));
    }

    public bool HideCardUids
    {
        get => Read("privacyHideCardUids");
        set => Set("privacyHideCardUids", value || HideDumps, nameof(HideCardUids));
    }

    public bool HideFolderNames
    {
        get => Read("privacyHideFolderNames");
        set => Set("privacyHideFolderNames", value, nameof(HideFolderNames));
    }

    public bool HideDictionaryNames
    {
        get => Read("privacyHideDictionaryNames");
        set => Set("privacyHideDictionaryNames", value, nameof(HideDictionaryNames));
    }

    public bool HideDumps
    {
        get => Read("privacyHideDumps");
        set
        {
            if (value) HideCardUids = true;
            Set("privacyHideDumps", value, nameof(HideDumps));
        }
    }

    public bool HideSlotUidsEffective => HideAllUids || HideSlotUids;
    public bool HideCardUidsEffective => HideAllUids || HideCardUids || HideDumps;
}
