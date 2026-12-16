using System.Text.Json.Nodes;
using ReactiveUI;

namespace ChameLab.Services;

public sealed class PrivacySettings : ReactiveObject
{
    public static PrivacySettings Instance { get; } = new();

    private static bool Read(string key) =>
        AppSettings.Get(key) is JsonValue value && value.TryGetValue<bool>(out var enabled) && enabled;

    private static bool ReadGroup(string key, params string[] legacyKeys)
    {
        if (AppSettings.Get(key) is JsonValue value && value.TryGetValue<bool>(out var enabled))
            return enabled;
        foreach (var legacyKey in legacyKeys)
            if (Read(legacyKey)) return true;
        return false;
    }

    public bool HideSensitiveData
    {
        get => ReadGroup("privacyHideSensitiveData", "privacyHideAllUids", "privacyHideSlotUids",
            "privacyHideCardUids", "privacyHideDumps");
        set
        {
            if (HideSensitiveData == value) return;
            AppSettings.Set("privacyHideSensitiveData", value);
            this.RaisePropertyChanged(nameof(HideSensitiveData));
            this.RaisePropertyChanged(nameof(HideAllUids));
            this.RaisePropertyChanged(nameof(HideSlotUidsEffective));
            this.RaisePropertyChanged(nameof(HideCardUidsEffective));
            this.RaisePropertyChanged(nameof(HideDumps));
        }
    }

    public bool HideNames
    {
        get => ReadGroup("privacyHideNames", "privacyHideSlotNames", "privacyHideCardNames",
            "privacyHideFolderNames", "privacyHideDictionaryNames");
        set
        {
            if (HideNames == value) return;
            AppSettings.Set("privacyHideNames", value);
            this.RaisePropertyChanged(nameof(HideNames));
            this.RaisePropertyChanged(nameof(HideSlotNames));
            this.RaisePropertyChanged(nameof(HideCardNames));
            this.RaisePropertyChanged(nameof(HideFolderNames));
            this.RaisePropertyChanged(nameof(HideDictionaryNames));
        }
    }

    public bool HideAllUids => HideSensitiveData;
    public bool HideSlotUidsEffective => HideSensitiveData;
    public bool HideCardUidsEffective => HideSensitiveData;
    public bool HideDumps => HideSensitiveData;
    public bool HideSlotNames => HideNames;
    public bool HideCardNames => HideNames;
    public bool HideFolderNames => HideNames;
    public bool HideDictionaryNames => HideNames;
}
