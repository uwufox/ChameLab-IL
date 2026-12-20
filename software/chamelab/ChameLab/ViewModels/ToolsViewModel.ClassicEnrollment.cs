using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Input;
using Avalonia.Threading;
using ChameLab.Localization;
using ChameLab.Models;
using ChameLab.Protocol;
using ChameLab.Services;
using ReactiveUI;

namespace ChameLab.ViewModels;

public enum ClassicEnrollmentStep
{
    Setup = 1,
    Collect = 2,
    Emulate = 3,
    Result = 4,
}

/// <summary>One slot tile inside the ClassicEnrollment wizard's slot selector.</summary>
public sealed class ClassicEnrollmentSlotOption : ViewModelBase
{
    public ClassicEnrollmentSlotOption(SlotTargetViewModel slot, ICommand selectCommand)
    {
        Slot = slot;
        SelectCommand = selectCommand;
    }

    public SlotTargetViewModel Slot { get; }
    public ICommand SelectCommand { get; }
    public bool IsSelected { get; set => this.RaiseAndSetIfChanged(ref field, value); }
}

public sealed partial class ToolsViewModel
{
    private const string ClassicEnrollmentDefaultDictionaryName = "IL Enrolled Keys";
    private static string ClassicEnrollmentDefaultName(byte[] uid) => $"IL {Convert.ToHexString(uid)}";

    private DictionaryLibrary _classicEnrollmentDictionaries = null!;
    private CardLibrary _classicEnrollmentCards = null!;
    private CardSave? _classicEnrollmentSourceCard;
    private CardSave? _classicEnrollmentSlotCard;
    private int _classicEnrollmentTargetSlot = 1;
    private CancellationTokenSource? _classicEnrollmentPollCts;
    private CancellationTokenSource? _classicEnrollmentAdvanceCts;
    private bool _classicEnrollmentSawField;
    private bool _classicEnrollmentSwitchingCombo;
    private bool _classicEnrollmentCardSaved;
    private bool _classicEnrollmentSlotPickerOpen;
    private bool _classicEnrollmentDictionaryNameOpen;
    private string _classicEnrollmentResultFolder = string.Empty;
    private ClassicEnrollmentStep _classicEnrollmentStep = ClassicEnrollmentStep.Setup;

    private void InitClassicEnrollment(DictionaryLibrary dictionaries, CardLibrary cards, IObservable<bool> idle)
    {
        _classicEnrollmentDictionaries = dictionaries;
        _classicEnrollmentCards = cards;

        ClassicEnrollmentWriter = new MifareWriteViewModel(
            _device,
            dictionaries,
            () => ClassicEnrollmentResultCard,
            work => RunAwakeAsync(work),
            Notify,
            ReportError,
            isConnected: () => IsConnected,
            isHostBusy: () => IsBusy,
            generationSettingKey: "cardsWriteGeneration",
            gen2Block0SettingKey: null,
            defaultWriteGen2Block0: true,
            manageKeySources: true);
        this.WhenAnyValue(x => x.IsBusy).Subscribe(_ => ClassicEnrollmentWriter.RaiseHostStateChanged());
        ClassicEnrollmentWriter.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(MifareWriteViewModel.IsWriting))
                this.RaisePropertyChanged(nameof(HasActivity));
        };

        ClassicEnrollmentFolderRootOptions = new[] { new FolderOption(string.Empty, Strings.Cards_NoFolder) };
        RebuildDefaultClassicEnrollmentSlots();
        RollClassicEnrollmentUid();

        RollClassicEnrollmentUidCommand = ReactiveCommand.Create(RollClassicEnrollmentUid, idle);
        ReadClassicEnrollmentUidCommand = ReactiveCommand.CreateFromTask(ReadClassicEnrollmentUidAsync,
            this.WhenAnyValue(x => x.IsConnected, x => x.IsBusy, (online, busy) => online && !busy));
        OpenClassicEnrollmentCardPickerCommand = ReactiveCommand.Create(OpenClassicEnrollmentCardPicker, idle);
        CloseClassicEnrollmentCardPickerCommand = ReactiveCommand.Create(CloseClassicEnrollmentCardPicker);
        PrepareClassicEnrollmentSlotCommand = ReactiveCommand.CreateFromTask(PrepareClassicEnrollmentSlotAsync,
            this.WhenAnyValue(
                x => x.IsConnected,
                x => x.IsBusy,
                x => x.ClassicEnrollmentNewCard,
                x => x.ClassicEnrollmentUidError,
                x => x.HasClassicEnrollmentSourceCard,
                x => x.ClassicEnrollmentSelectedSlot,
                (online, busy, isNew, uidErr, hasSource, slot) =>
                    online && !busy && slot is >= 1 and <= 8 && (isNew ? uidErr is null : hasSource)));
        ClassicEnrollmentBackToSetupCommand = ReactiveCommand.CreateFromTask(BackToClassicEnrollmentSetupAsync, idle);
        ProceedToClassicEnrollmentEmulateCommand = ReactiveCommand.CreateFromTask(ProceedToClassicEnrollmentEmulateAsync,
            this.WhenAnyValue(x => x.IsConnected, x => x.IsBusy, x => x.CanProceedToClassicEnrollmentEmulate,
                (online, busy, ready) => online && !busy && ready));
        ClassicEnrollmentPrevCombinationCommand = ReactiveCommand.CreateFromTask(
            () => StepClassicEnrollmentCombinationAsync(-1),
            this.WhenAnyValue(x => x.IsConnected, x => x.IsBusy, x => x.HasMultipleClassicEnrollmentCombinations,
                (online, busy, multi) => online && !busy && multi));
        ClassicEnrollmentNextCombinationCommand = ReactiveCommand.CreateFromTask(
            () => StepClassicEnrollmentCombinationAsync(1),
            this.WhenAnyValue(x => x.IsConnected, x => x.IsBusy, x => x.HasMultipleClassicEnrollmentCombinations,
                (online, busy, multi) => online && !busy && multi));
        ConfirmClassicEnrollmentOpenedCommand = ReactiveCommand.CreateFromTask(ConfirmClassicEnrollmentOpenedAsync,
            this.WhenAnyValue(x => x.IsBusy, x => x.ClassicEnrollmentCurrentCombination,
                (busy, combo) => !busy && combo is not null));
        RetryClassicEnrollmentSlotSaveCommand = ReactiveCommand.CreateFromTask(RetryClassicEnrollmentSlotSaveAsync,
            this.WhenAnyValue(x => x.IsConnected, x => x.IsBusy, x => x.ClassicEnrollmentSlotSaveError,
                x => x.ClassicEnrollmentResultCard, x => x.ClassicEnrollmentConfirmedCombo,
                (connected, busy, error, card, combo) =>
                    connected && !busy && error is not null && card is not null && combo is not null));
        ToggleClassicEnrollmentWriteCommand = ReactiveCommand.Create(() =>
        {
            IsClassicEnrollmentWriteOpen = !IsClassicEnrollmentWriteOpen;
            if (!IsClassicEnrollmentWriteOpen) ClassicEnrollmentWriter.CancelWrite();
        }, this.WhenAnyValue(x => x.IsBusy, x => x.ClassicEnrollmentResultCard,
            (busy, card) => !busy && card is not null));
        ClassicEnrollmentBackToEmulateCommand = ReactiveCommand.Create(() =>
        {
            IsClassicEnrollmentWriteOpen = false;
            ClassicEnrollmentWriter.CancelWrite();
            ClassicEnrollmentStep = ClassicEnrollmentStep.Emulate;
            if (IsConnected && ClassicEnrollmentCurrentCombination is not null)
                _ = ApplyClassicEnrollmentCombinationAsync(ClassicEnrollmentCombinationIndex);
        }, this.WhenAnyValue(x => x.IsBusy, x => x.ClassicEnrollmentWriter.IsWriting,
            (busy, writing) => !busy && !writing));
        SaveClassicEnrollmentCardCommand = ReactiveCommand.CreateFromTask(SaveClassicEnrollmentCardAsync,
            this.WhenAnyValue(x => x.IsBusy, x => x.ClassicEnrollmentResultCard,
                (busy, card) => !busy && card is not null));
        SaveClassicEnrollmentCardAsNewCommand = ReactiveCommand.CreateFromTask(SaveClassicEnrollmentCardAsNewAsync,
            this.WhenAnyValue(x => x.IsBusy, x => x.CanSaveClassicEnrollmentCardAsNew,
                (busy, canSave) => !busy && canSave));
        OpenClassicEnrollmentSlotPickerCommand = ReactiveCommand.CreateFromTask(OpenClassicEnrollmentSlotPickerAsync,
            this.WhenAnyValue(x => x.IsConnected, x => x.IsBusy, x => x.ClassicEnrollmentResultCard,
                (connected, busy, card) => connected && !busy && card is not null));
        CloseClassicEnrollmentSlotPickerCommand = ReactiveCommand.Create(
            () =>
            {
                SelectedClassicEnrollmentWriteSlot = null;
                IsClassicEnrollmentSlotPickerOpen = false;
            },
            this.WhenAnyValue(x => x.IsBusy, busy => !busy));
        SelectClassicEnrollmentWriteSlotCommand = ReactiveCommand.Create<SlotTargetViewModel>(
            SelectClassicEnrollmentWriteSlot,
            this.WhenAnyValue(x => x.IsBusy, busy => !busy));
        LoadClassicEnrollmentToSlotCommand = ReactiveCommand.CreateFromTask(
            LoadClassicEnrollmentToSlotAsync,
            this.WhenAnyValue(x => x.IsConnected, x => x.IsBusy, x => x.ClassicEnrollmentResultCard,
                x => x.SelectedClassicEnrollmentWriteSlot,
                (connected, busy, card, target) => connected && !busy && card is not null && target is not null));
        OpenClassicEnrollmentDictionaryNameCommand = ReactiveCommand.Create(() =>
        {
            ClassicEnrollmentDictionaryName = ClassicEnrollmentDefaultDictionaryName;
            IsClassicEnrollmentDictionaryNameOpen = true;
        }, this.WhenAnyValue(x => x.IsBusy, x => x.CanSaveClassicEnrollmentKeys,
            (busy, canSave) => !busy && canSave));
        CloseClassicEnrollmentDictionaryNameCommand = ReactiveCommand.Create(
            () => IsClassicEnrollmentDictionaryNameOpen = false,
            this.WhenAnyValue(x => x.IsBusy, busy => !busy));
        SaveClassicEnrollmentKeysToNewDictionaryCommand = ReactiveCommand.CreateFromTask(
            SaveClassicEnrollmentKeysToNewDictionaryAsync,
            this.WhenAnyValue(x => x.IsBusy, x => x.CanSaveClassicEnrollmentKeys, x => x.ClassicEnrollmentDictionaryName,
                (busy, canSave, name) => !busy && canSave && !string.IsNullOrWhiteSpace(name)));
        SaveClassicEnrollmentKeysToFileCommand = ReactiveCommand.CreateFromTask(SaveClassicEnrollmentKeysToFileAsync);
        RestartClassicEnrollmentCommand = ReactiveCommand.Create(() =>
        {
            StopClassicEnrollmentBackgroundWork();
            IsClassicEnrollmentWriteOpen = false;
            ClassicEnrollmentWriter.Reset();
            ClassicEnrollmentConfirmedCombo = null;
            ClassicEnrollmentResultCard = null;
            ClassicEnrollmentSlotSaveError = null;
            _classicEnrollmentCardSaved = false;
            SelectedClassicEnrollmentWriteSlot = null;
            IsClassicEnrollmentSlotPickerOpen = false;
            IsClassicEnrollmentDictionaryNameOpen = false;
            ClassicEnrollmentDictionaryName = ClassicEnrollmentDefaultDictionaryName;
            ClassicEnrollmentWriteSlotName = string.Empty;
            ClassicEnrollmentSlotWriteProgress = null;
            _classicEnrollmentResultFolder = string.Empty;
            ClassicEnrollmentCombinations = Array.Empty<ClassicEnrollmentCombination>();
            ClassicEnrollmentCombinationIndex = 0;
            ClassicEnrollmentCapture?.CancelRecovery();
            ClassicEnrollmentCapture = null;
            if (ClassicEnrollmentNewCard) RollClassicEnrollmentUid();
            ClassicEnrollmentStep = ClassicEnrollmentStep.Setup;
            if (IsConnected) _ = RefreshClassicEnrollmentSlotsAsync();
        }, idle);

        _cards.Changed += () => DispatchOrRun(() => _ = OnClassicEnrollmentCardsChangedAsync());
        _cards.StateChanged += () => DispatchOrRun(() => _ = OnClassicEnrollmentCardsStateChangedAsync());
        dictionaries.Changed += () => DispatchOrRun(RebuildClassicEnrollmentKeysTargets);
        dictionaries.StateChanged += () => { if (_classicEnrollmentDictionaries.IsReady) DispatchOrRun(RebuildClassicEnrollmentKeysTargets); };
        LocalizationService.LanguageChanged += OnClassicEnrollmentLanguageChanged;
        _device.DeviceChanged += OnClassicEnrollmentDeviceChanged;
        RebuildClassicEnrollmentKeysTargets();
    }

    public bool IsClassicEnrollmentVisible => true;
    public MifareWriteViewModel ClassicEnrollmentWriter { get; private set; } = null!;

    public ClassicEnrollmentStep ClassicEnrollmentStep
    {
        get => _classicEnrollmentStep;
        private set
        {
            if (_classicEnrollmentStep == value) return;
            this.RaiseAndSetIfChanged(ref _classicEnrollmentStep, value);
            this.RaisePropertyChanged(nameof(ClassicEnrollmentStepLabel));
            this.RaisePropertyChanged(nameof(IsClassicEnrollmentSetup));
            this.RaisePropertyChanged(nameof(IsClassicEnrollmentCollect));
            this.RaisePropertyChanged(nameof(IsClassicEnrollmentEmulate));
            this.RaisePropertyChanged(nameof(IsClassicEnrollmentResult));
            this.RaisePropertyChanged(nameof(HasActivity));
        }
    }

    public string ClassicEnrollmentStepLabel => _classicEnrollmentStep switch
    {
        ClassicEnrollmentStep.Setup => Strings.Tools_ClassicEnrollmentStepSetup,
        ClassicEnrollmentStep.Collect => Strings.Tools_ClassicEnrollmentStepCollect,
        ClassicEnrollmentStep.Emulate => Strings.Tools_ClassicEnrollmentStepEmulate,
        _ => Strings.Tools_ClassicEnrollmentStepResult,
    };

    public bool IsClassicEnrollmentSetup => _classicEnrollmentStep == ClassicEnrollmentStep.Setup;
    public bool IsClassicEnrollmentCollect => _classicEnrollmentStep == ClassicEnrollmentStep.Collect;
    public bool IsClassicEnrollmentEmulate => _classicEnrollmentStep == ClassicEnrollmentStep.Emulate;
    public bool IsClassicEnrollmentResult => _classicEnrollmentStep == ClassicEnrollmentStep.Result;

    // ---- Step 1: Card & Slot ---------------------------------------------

    public bool ClassicEnrollmentNewCard
    {
        get;
        set
        {
            if (field == value) return;
            this.RaiseAndSetIfChanged(ref field, value);
            this.RaisePropertyChanged(nameof(ClassicEnrollmentExistingCardMode));
            this.RaisePropertyChanged(nameof(ClassicEnrollmentUidError));
            this.RaisePropertyChanged(nameof(ShowClassicEnrollmentFolderPicker));
        }
    } = true;

    public bool ClassicEnrollmentExistingCardMode
    {
        get => !ClassicEnrollmentNewCard;
        set => ClassicEnrollmentNewCard = !value;
    }

    public string? ClassicEnrollmentUidHex
    {
        get;
        set
        {
            if (field == value) return;
            this.RaiseAndSetIfChanged(ref field, value);
            this.RaisePropertyChanged(nameof(ClassicEnrollmentUidError));
        }
    }

    public string? ClassicEnrollmentUidError =>
        !ClassicEnrollmentNewCard ? null
        : !Hex.TryParse(ClassicEnrollmentUidHex, out var uid) ? Strings.Common_NotHex
        : uid.Length is 4 or 7 ? null
        : Strings.Tools_ClassicEnrollmentUidLengthError;

    /// <summary>Set while the read-UID button waits for the user to present a tag.</summary>
    public bool IsClassicEnrollmentReadingUid
    {
        get;
        private set => this.RaiseAndSetIfChanged(ref field, value);
    }

    public bool HasClassicEnrollmentSourceCard => _classicEnrollmentSourceCard is not null;
    public string? ClassicEnrollmentSourceCardName => _classicEnrollmentSourceCard?.Name;
    public string? ClassicEnrollmentSourceCardUid => _classicEnrollmentSourceCard is { } c ? Hex.Spaced(c.Uid) : null;
    public bool HasClassicEnrollmentSelectedCard => HasClassicEnrollmentSourceCard;
    public int ClassicEnrollmentNonceCount => ClassicEnrollmentCapture?.Count ?? 0;

    public bool IsClassicEnrollmentPicking
    {
        get;
        private set => this.RaiseAndSetIfChanged(ref field, value);
    }

    public ObservableCollection<CardItemViewModel> ClassicEnrollmentPickerCards { get; } = new();

    public CardItemViewModel? ClassicEnrollmentPickerSelected
    {
        get => null;
        set
        {
            if (value is null || !IsClassicEnrollmentPicking) return;
            _ = PickClassicEnrollmentCardAsync(value);
        }
    }

    public ObservableCollection<ClassicEnrollmentSlotOption> ClassicEnrollmentSlotOptions { get; } = new();
    public ObservableCollection<SlotTargetViewModel> ClassicEnrollmentWriteSlotTargets { get; } = new();

    public int ClassicEnrollmentSelectedSlot
    {
        get;
        private set
        {
            this.RaiseAndSetIfChanged(ref field, value);
            UpdateClassicEnrollmentSlotSelection();
        }
    } = 1;

    // ---- Step 2: Nonce Collection ----------------------------------------

    public EmulatorCaptureViewModel? ClassicEnrollmentCapture
    {
        get;
        private set
        {
            if (ReferenceEquals(field, value)) return;
            if (field is not null) field.PropertyChanged -= OnClassicEnrollmentCapturePropertyChanged;
            this.RaiseAndSetIfChanged(ref field, value);
            if (field is not null) field.PropertyChanged += OnClassicEnrollmentCapturePropertyChanged;
            RefreshClassicEnrollmentCollectStats();
        }
    }

    public bool CanProceedToClassicEnrollmentEmulate
    {
        get;
        private set => this.RaiseAndSetIfChanged(ref field, value);
    }

    // ---- Step 3: Combination Emulation -----------------------------------

    public IReadOnlyList<ClassicEnrollmentCombination> ClassicEnrollmentCombinations
    {
        get;
        private set
        {
            this.RaiseAndSetIfChanged(ref field, value);
            this.RaisePropertyChanged(nameof(HasMultipleClassicEnrollmentCombinations));
            this.RaisePropertyChanged(nameof(ClassicEnrollmentCombinationProgress));
            this.RaisePropertyChanged(nameof(ClassicEnrollmentCurrentCombination));
            this.RaisePropertyChanged(nameof(ClassicEnrollmentCurrentComboEntries));
        }
    } = Array.Empty<ClassicEnrollmentCombination>();

    public int ClassicEnrollmentCombinationIndex
    {
        get;
        private set
        {
            this.RaiseAndSetIfChanged(ref field, value);
            this.RaisePropertyChanged(nameof(ClassicEnrollmentCombinationProgress));
            this.RaisePropertyChanged(nameof(ClassicEnrollmentCurrentCombination));
            this.RaisePropertyChanged(nameof(ClassicEnrollmentCurrentComboEntries));
        }
    }

    public bool HasMultipleClassicEnrollmentCombinations => ClassicEnrollmentCombinations.Count > 1;

    public ClassicEnrollmentCombination? ClassicEnrollmentCurrentCombination =>
        ClassicEnrollmentCombinations.Count > 0 && ClassicEnrollmentCombinationIndex >= 0 && ClassicEnrollmentCombinationIndex < ClassicEnrollmentCombinations.Count
            ? ClassicEnrollmentCombinations[ClassicEnrollmentCombinationIndex]
            : null;

    public IReadOnlyList<ClassicEnrollmentKeyEntry> ClassicEnrollmentCurrentComboEntries =>
        ClassicEnrollmentCurrentCombination?.Entries ?? Array.Empty<ClassicEnrollmentKeyEntry>();

    public string ClassicEnrollmentCombinationProgress => ClassicEnrollmentCombinations.Count == 0
        ? string.Empty
        : string.Format(
            Strings.Tools_ClassicEnrollmentCombinationProgress,
            ClassicEnrollmentCombinationIndex + 1,
            ClassicEnrollmentCombinations.Count);

    public bool ClassicEnrollmentAutoAdvance
    {
        get;
        set
        {
            if (field == value) return;
            this.RaiseAndSetIfChanged(ref field, value);
            if (!value) _classicEnrollmentAdvanceCts?.Cancel();
        }
    } = false;

    public bool ClassicEnrollmentFieldActive
    {
        get;
        private set
        {
            this.RaiseAndSetIfChanged(ref field, value);
            this.RaisePropertyChanged(nameof(ClassicEnrollmentCombinationStatus));
        }
    }

    public string ClassicEnrollmentCombinationStatus => ClassicEnrollmentFieldActive
        ? Strings.Tools_ClassicEnrollmentFieldActive
        : Strings.Tools_ClassicEnrollmentWaitingForReader;

    public bool ClassicEnrollmentSupportsFieldDetect
    {
        get;
        private set => this.RaiseAndSetIfChanged(ref field, value);
    }

    // ---- Step 4: Confirmed Keys, Card Save & Tag Write -------------------

    public ClassicEnrollmentCombination? ClassicEnrollmentConfirmedCombo
    {
        get;
        private set
        {
            this.RaiseAndSetIfChanged(ref field, value);
            this.RaisePropertyChanged(nameof(ClassicEnrollmentConfirmedEntries));
            this.RaisePropertyChanged(nameof(CanSaveClassicEnrollmentKeys));
        }
    }

    public IReadOnlyList<ClassicEnrollmentKeyEntry> ClassicEnrollmentConfirmedEntries =>
        ClassicEnrollmentConfirmedCombo?.Entries ?? Array.Empty<ClassicEnrollmentKeyEntry>();

    public string? ClassicEnrollmentSlotSaveError
    {
        get;
        private set => this.RaiseAndSetIfChanged(ref field, value);
    }

    public ObservableCollection<KeysTargetViewModel> ClassicEnrollmentKeysTargets { get; } = new();
    public bool HasClassicEnrollmentKeysTargets => ClassicEnrollmentKeysTargets.Count > 0;
    public bool CanSaveClassicEnrollmentKeys => ClassicEnrollmentConfirmedEntries.Count > 0;

    public CardSave? ClassicEnrollmentResultCard
    {
        get;
        private set
        {
            this.RaiseAndSetIfChanged(ref field, value);
            this.RaisePropertyChanged(nameof(ClassicEnrollmentResultUid));
            this.RaisePropertyChanged(nameof(SaveClassicEnrollmentCardLabel));
            this.RaisePropertyChanged(nameof(CanSaveClassicEnrollmentCardAsNew));
        }
    }

    public string ClassicEnrollmentResultUid => ClassicEnrollmentResultCard is { } c ? Hex.Spaced(c.Uid) : string.Empty;

    public string ClassicEnrollmentResultName
    {
        get;
        set
        {
            if (field == value) return;
            this.RaiseAndSetIfChanged(ref field, value);
            if (ClassicEnrollmentResultCard is { } card) card.Name = value;
        }
    } = string.Empty;

    public bool ClassicEnrollmentKnownKeysSaved
    {
        get;
        private set => this.RaiseAndSetIfChanged(ref field, value);
    }

    public bool IsClassicEnrollmentWriteOpen
    {
        get;
        private set => this.RaiseAndSetIfChanged(ref field, value);
    }

    public bool IsClassicEnrollmentSlotPickerOpen
    {
        get => _classicEnrollmentSlotPickerOpen;
        private set => this.RaiseAndSetIfChanged(ref _classicEnrollmentSlotPickerOpen, value);
    }

    public SlotTargetViewModel? SelectedClassicEnrollmentWriteSlot
    {
        get;
        private set
        {
            this.RaiseAndSetIfChanged(ref field, value);
            this.RaisePropertyChanged(nameof(HasSelectedClassicEnrollmentWriteSlot));
            this.RaisePropertyChanged(nameof(ClassicEnrollmentWriteSelectedSlotLabel));
        }
    }

    public bool HasSelectedClassicEnrollmentWriteSlot => SelectedClassicEnrollmentWriteSlot is not null;
    public string ClassicEnrollmentWriteSelectedSlotLabel => SelectedClassicEnrollmentWriteSlot is { } target
        ? $"{string.Format(Strings.Slots_SlotN, target.Index)}: {target.Label}"
        : string.Empty;

    public string ClassicEnrollmentWriteSlotName
    {
        get;
        set => this.RaiseAndSetIfChanged(ref field, value);
    } = string.Empty;

    public bool IsClassicEnrollmentDictionaryNameOpen
    {
        get => _classicEnrollmentDictionaryNameOpen;
        private set => this.RaiseAndSetIfChanged(ref _classicEnrollmentDictionaryNameOpen, value);
    }

    public string ClassicEnrollmentDictionaryName
    {
        get;
        set => this.RaiseAndSetIfChanged(ref field, value);
    } = ClassicEnrollmentDefaultDictionaryName;

    public string? ClassicEnrollmentSlotWriteProgress
    {
        get;
        private set => this.RaiseAndSetIfChanged(ref field, value);
    }

    public bool ShowClassicEnrollmentFolderPicker => ClassicEnrollmentNewCard;
    public IReadOnlyList<FolderOption> ClassicEnrollmentFolderRootOptions { get; private set; } = Array.Empty<FolderOption>();
    public ObservableCollection<FolderOption> ClassicEnrollmentFolderOptions { get; } = new();
    public bool HasClassicEnrollmentFolders => ClassicEnrollmentFolderOptions.Count > 0;

    public FolderOption? ClassicEnrollmentSelectedFolderOption
    {
        get => new(_classicEnrollmentResultFolder, string.Empty);
        set
        {
            if (value is null || _classicEnrollmentResultFolder == value.Path) return;
            _classicEnrollmentResultFolder = value.Path;
            this.RaisePropertyChanged();
            this.RaisePropertyChanged(nameof(ClassicEnrollmentFolderLabel));
        }
    }

    public string ClassicEnrollmentFolderLabel => _classicEnrollmentResultFolder.Length == 0
        ? Strings.Cards_NoFolder
        : FolderPath.Name(_classicEnrollmentResultFolder);

    public string SaveClassicEnrollmentCardLabel => _classicEnrollmentCardSaved
        ? Strings.Tools_ClassicEnrollmentUpdateCard
        : Strings.Tools_ClassicEnrollmentSaveAsNewCard;
    public bool CanSaveClassicEnrollmentCardAsNew => _classicEnrollmentCardSaved && ClassicEnrollmentResultCard is not null;

    // ---- Commands --------------------------------------------------------

    public ICommand RollClassicEnrollmentUidCommand { get; private set; } = null!;
    public ICommand ReadClassicEnrollmentUidCommand { get; private set; } = null!;
    public ICommand OpenClassicEnrollmentCardPickerCommand { get; private set; } = null!;
    public ICommand CloseClassicEnrollmentCardPickerCommand { get; private set; } = null!;
    public ICommand PrepareClassicEnrollmentSlotCommand { get; private set; } = null!;
    public ICommand PrepareClassicEnrollmentCommand => PrepareClassicEnrollmentSlotCommand;
    public ICommand ClassicEnrollmentBackToSetupCommand { get; private set; } = null!;
    public ICommand ProceedToClassicEnrollmentEmulateCommand { get; private set; } = null!;
    public ICommand ClassicEnrollmentPrevCombinationCommand { get; private set; } = null!;
    public ICommand ClassicEnrollmentNextCombinationCommand { get; private set; } = null!;
    public ICommand ConfirmClassicEnrollmentOpenedCommand { get; private set; } = null!;
    public ICommand RetryClassicEnrollmentSlotSaveCommand { get; private set; } = null!;
    public ICommand ToggleClassicEnrollmentWriteCommand { get; private set; } = null!;
    public ICommand ClassicEnrollmentBackToEmulateCommand { get; private set; } = null!;
    public ICommand SaveClassicEnrollmentCardCommand { get; private set; } = null!;
    public ICommand SaveClassicEnrollmentCardAsNewCommand { get; private set; } = null!;
    public ICommand OpenClassicEnrollmentSlotPickerCommand { get; private set; } = null!;
    public ICommand CloseClassicEnrollmentSlotPickerCommand { get; private set; } = null!;
    public ICommand LoadClassicEnrollmentToSlotCommand { get; private set; } = null!;
    public ICommand SelectClassicEnrollmentWriteSlotCommand { get; private set; } = null!;
    public ICommand OpenClassicEnrollmentDictionaryNameCommand { get; private set; } = null!;
    public ICommand CloseClassicEnrollmentDictionaryNameCommand { get; private set; } = null!;
    public ICommand SaveClassicEnrollmentKeysToNewDictionaryCommand { get; private set; } = null!;
    public ICommand SaveClassicEnrollmentKeysToFileCommand { get; private set; } = null!;
    public ICommand RestartClassicEnrollmentCommand { get; private set; } = null!;

    // ---- Implementation --------------------------------------------------

    private bool IsClassicEnrollmentActive =>
        IsClassicEnrollment && (IsClassicEnrollmentCollect || IsClassicEnrollmentEmulate || ClassicEnrollmentWriter.IsWriting);

    private void RollClassicEnrollmentUid() =>
        ClassicEnrollmentUidHex = Hex.Spaced(RandomUid.Generate(TagSpecificType.Mifare1024, 4));

    /// <summary>How long the read button waits for a tag, and how often it retries.</summary>
    private static readonly TimeSpan ClassicEnrollmentUidReadWindow = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan ClassicEnrollmentUidReadInterval = TimeSpan.FromMilliseconds(150);

    /// <summary>
    /// Reads the UID of a tag presented to the device into the UID field, the third source beside
    /// the random roll and a saved library card. The scan needs reader mode, so the mode the device
    /// had before is restored afterwards; everything else about the wizard stays untouched.
    /// </summary>
    private Task ReadClassicEnrollmentUidAsync() => RunAwakeAsync(async () =>
    {
        var client = _device.Client ?? throw new InvalidOperationException(Strings.Common_ConnectFirst);
        var mode = await client.GetDeviceModeAsync();
        byte[]? uid = null;
        try
        {
            if (mode != DeviceMode.Reader) await client.SetDeviceModeAsync(DeviceMode.Reader);
            await InvokeOnUiAsync(() => IsClassicEnrollmentReadingUid = true);
            var deadline = DateTime.UtcNow + ClassicEnrollmentUidReadWindow;
            while (uid is null && DateTime.UtcNow < deadline)
            {
                try
                {
                    var tags = await client.Hf14aScanAsync();
                    if (tags.Count > 0) uid = tags[0].Uid;
                }
                catch (ChameleonException ex) when (ex.Status == Status.HfTagNo) { /* no tag yet */ }
                if (uid is null) await Task.Delay(ClassicEnrollmentUidReadInterval);
            }
        }
        finally
        {
            if (mode != DeviceMode.Reader)
                try { await client.SetDeviceModeAsync(mode); } catch { /* the read's outcome matters more */ }
            await InvokeOnUiAsync(() => IsClassicEnrollmentReadingUid = false);
        }

        if (uid is null)
        {
            ScanFeedback.Missed();
            throw new InvalidOperationException(Strings.Cards_NoHfTag);
        }
        if (uid.Length is not (4 or 7))
            throw new InvalidOperationException(Strings.Tools_ClassicEnrollmentUidLengthError);

        ScanFeedback.Found();
        var hex = Hex.Spaced(uid);
        await InvokeOnUiAsync(() => ClassicEnrollmentUidHex = hex);
        Notify(Strings.Tools_ClassicEnrollmentUidRead);
    });

    private void RebuildDefaultClassicEnrollmentSlots()
    {
        var defaults = Enumerable.Range(1, 8)
            .Select(i => new SlotInfo { Index = i })
            .ToArray();
        ApplyClassicEnrollmentSlots(defaults);
    }

    private async Task RefreshClassicEnrollmentSlotsAsync()
    {
        if (_device.Client is not { } client)
        {
            RebuildDefaultClassicEnrollmentSlots();
            return;
        }
        try
        {
            var slots = await client.GetAllSlotsAsync();
            await InvokeOnUiAsync(() => ApplyClassicEnrollmentSlots(slots));
        }
        catch { /* Keep last slot summary if disconnected mid-refresh. */ }
    }

    private void ApplyClassicEnrollmentSlots(IReadOnlyList<SlotInfo> slots)
    {
        var preferred = ClassicEnrollmentSelectedSlot;
        var currentActive = slots.FirstOrDefault(s => s.IsActive)?.Index ?? 0;
        var firstEmpty = slots.FirstOrDefault(s => s.HfType == TagSpecificType.Undefined || !s.HfEnabled)?.Index ?? 0;
        if (preferred is < 1 or > 8)
            preferred = firstEmpty > 0 ? firstEmpty : (currentActive > 0 ? currentActive : 1);

        ClassicEnrollmentSlotOptions.Clear();
        ClassicEnrollmentWriteSlotTargets.Clear();
        foreach (var info in slots)
        {
            var target = new SlotTargetViewModel(info, TagSenseType.Hf);
            ClassicEnrollmentWriteSlotTargets.Add(target);
            var index = target.Index;
            var option = new ClassicEnrollmentSlotOption(target, ReactiveCommand.Create(() => { ClassicEnrollmentSelectedSlot = index; }));
            option.IsSelected = index == preferred;
            ClassicEnrollmentSlotOptions.Add(option);
        }
        ClassicEnrollmentSelectedSlot = preferred;
    }

    private Task OpenClassicEnrollmentSlotPickerAsync() => RunAsync(async () =>
    {
        var client = _device.Client ?? throw new InvalidOperationException(Strings.Common_ConnectFirst);
        var slots = await client.GetAllSlotsAsync();
        await InvokeOnUiAsync(() =>
        {
            ApplyClassicEnrollmentSlots(slots);
            SelectedClassicEnrollmentWriteSlot = null;
            ClassicEnrollmentSlotWriteProgress = null;
            IsClassicEnrollmentSlotPickerOpen = true;
        });
    });

    private void SelectClassicEnrollmentWriteSlot(SlotTargetViewModel target)
    {
        SelectedClassicEnrollmentWriteSlot = target;
        ClassicEnrollmentSlotWriteProgress = null;
    }

    private Task LoadClassicEnrollmentToSlotAsync() => RunAsync(async () =>
    {
        var client = _device.Client ?? throw new InvalidOperationException(Strings.Common_ConnectFirst);
        var card = ClassicEnrollmentResultCard ?? throw new InvalidOperationException(Strings.Tools_ClassicEnrollmentConfirmBeforeSlotWriteError);
        var target = SelectedClassicEnrollmentWriteSlot
            ?? throw new InvalidOperationException(Strings.Tools_ClassicEnrollmentSelectSlotBeforeWriteError);
        var slotCard = card.Clone();
        slotCard.Name = string.IsNullOrWhiteSpace(ClassicEnrollmentWriteSlotName)
            ? ClassicEnrollmentDefaultName(card.Uid)
            : ClassicEnrollmentWriteSlotName.Trim();
        var progress = new Progress<MifareProgress>(p =>
            Dispatcher.UIThread.Post(() => ClassicEnrollmentSlotWriteProgress =
                string.Format(Strings.Common_UploadingProgress, p.Done, p.Total)));
        try
        {
            await client.LoadCardToSlotAsync(slotCard, target.Index, progress, activateSlot: true);
        }
        finally
        {
            await InvokeOnUiAsync(() => ClassicEnrollmentSlotWriteProgress = null);
        }

        var slots = await client.GetAllSlotsAsync();
        await InvokeOnUiAsync(() =>
        {
            ApplyClassicEnrollmentSlots(slots);
            SelectedClassicEnrollmentWriteSlot = null;
            IsClassicEnrollmentSlotPickerOpen = false;
        });
        Notify(string.Format(Strings.Cards_NowEmulated, PrivateCardName(slotCard.Name), target.Index));
    });

    private void UpdateClassicEnrollmentSlotSelection()
    {
        foreach (var option in ClassicEnrollmentSlotOptions)
            option.IsSelected = option.Slot.Index == ClassicEnrollmentSelectedSlot;
    }

    private void OpenClassicEnrollmentCardPicker()
    {
        IsClassicEnrollmentPicking = true;
        _ = RebuildClassicEnrollmentPickerAsync();
    }

    private void CloseClassicEnrollmentCardPicker()
    {
        ClassicEnrollmentPickerCards.Clear();
        IsClassicEnrollmentPicking = false;
    }

    private async Task RebuildClassicEnrollmentPickerAsync()
    {
        ClassicEnrollmentPickerCards.Clear();
        if (!_classicEnrollmentCards.IsReady || !IsClassicEnrollmentPicking) return;
        var summaries = await _classicEnrollmentCards.GetSummariesBySenseAsync(TagSenseType.Hf);
        if (!IsClassicEnrollmentPicking) return;
        foreach (var summary in summaries)
        {
            if (summary.Tag == TagSpecificType.Mifare1024)
                ClassicEnrollmentPickerCards.Add(new CardItemViewModel(summary));
        }
    }

    private async Task PickClassicEnrollmentCardAsync(CardItemViewModel item)
    {
        try
        {
            var loaded = item.LoadedCard ?? (_classicEnrollmentCards.IsReady ? await _classicEnrollmentCards.GetCardAsync(item.Id) : null);
            if (loaded is null || loaded.Tag != TagSpecificType.Mifare1024) return;
            await InvokeOnUiAsync(() =>
            {
                _classicEnrollmentSourceCard = loaded;
                ClassicEnrollmentNewCard = false;
                CloseClassicEnrollmentCardPicker();
                this.RaisePropertyChanged(nameof(HasClassicEnrollmentSourceCard));
                this.RaisePropertyChanged(nameof(ClassicEnrollmentSourceCardName));
                this.RaisePropertyChanged(nameof(ClassicEnrollmentSourceCardUid));
            });
        }
        catch (Exception ex) { ReportError(ex.Message); }
    }

    private async Task OnClassicEnrollmentCardsChangedAsync()
    {
        if (IsClassicEnrollmentPicking) await RebuildClassicEnrollmentPickerAsync();
        if (IsClassicEnrollmentResult) await RefreshClassicEnrollmentFoldersAsync();
    }

    private async Task OnClassicEnrollmentCardsStateChangedAsync()
    {
        if (!_classicEnrollmentCards.IsReady) return;
        if (IsClassicEnrollmentPicking) await RebuildClassicEnrollmentPickerAsync();
        if (IsClassicEnrollmentResult) await RefreshClassicEnrollmentFoldersAsync();
    }

    private Task PrepareClassicEnrollmentSlotAsync() => RunAwakeAsync(async () =>
    {
        if (_device.Client is not { } client) throw new InvalidOperationException(Strings.Common_ConnectFirst);
        var slot = ClassicEnrollmentSelectedSlot;
        byte[] uid;
        byte? sak = null;
        byte[]? atqa = null;

        if (ClassicEnrollmentNewCard)
        {
            if (!Hex.TryParse(ClassicEnrollmentUidHex, out var parsed) || parsed.Length is not (4 or 7))
                throw new InvalidOperationException(Strings.Tools_ClassicEnrollmentUidLengthError);
            uid = parsed;
        }
        else
        {
            var source = _classicEnrollmentSourceCard ?? throw new InvalidOperationException(Strings.Tools_ClassicEnrollmentChooseSourceCardError);
            uid = source.Uid;
            sak = source.Sak;
            atqa = source.Atqa;
        }

        var slotCard = ClassicEnrollmentEnrollment.CreateSlotBlankCard(uid, sak, atqa, name: ClassicEnrollmentDefaultName(uid));
        await client.WithSlotLockAsync(async () =>
        {
            await client.LoadCardToSlotAsync(slotCard, slot);
            await client.SetActiveSlotAsync(slot);
            await client.SetMf1WriteModeAsync(EmulatorWriteMode.Denied);
            await client.SetMf1DetectionEnableAsync(false);
            await client.SetMf1DetectionEnableAsync(true);
            await client.SetDeviceModeAsync(DeviceMode.Tag);
        });

        await InvokeOnUiAsync(() =>
        {
            _classicEnrollmentSlotCard = slotCard;
            _classicEnrollmentTargetSlot = slot;
            ClassicEnrollmentWriteSlotName = slotCard.Name;
            ClassicEnrollmentCombinations = Array.Empty<ClassicEnrollmentCombination>();
            ClassicEnrollmentCombinationIndex = 0;
            ClassicEnrollmentConfirmedCombo = null;
            ClassicEnrollmentResultCard = null;
            ClassicEnrollmentSlotSaveError = null;
            _classicEnrollmentCardSaved = !ClassicEnrollmentNewCard && _classicEnrollmentSourceCard is not null;
            ClassicEnrollmentCapture = new EmulatorCaptureViewModel(
                () => _device.Client, slot, isMifare: true, _classicEnrollmentDictionaries, rememberKnownKeys: false)
            {
                CollectionEnabled = true,
            };
            ClassicEnrollmentStep = ClassicEnrollmentStep.Collect;
            StartClassicEnrollmentPolling();
        });
    });

    private async Task BackToClassicEnrollmentSetupAsync()
    {
        StopClassicEnrollmentBackgroundWork();
        if (_device.Client is { } client)
        {
            try
            {
                await client.WithSlotLockAsync(async () =>
                {
                    await client.SetActiveSlotAsync(_classicEnrollmentTargetSlot);
                    await client.SetMf1DetectionEnableAsync(false);
                });
            }
            catch { /* Best effort when returning to setup. */ }
        }
        ClassicEnrollmentCapture?.CancelRecovery();
        ClassicEnrollmentCapture = null;
        ClassicEnrollmentStep = ClassicEnrollmentStep.Setup;
        if (IsConnected) _ = RefreshClassicEnrollmentSlotsAsync();
    }

    private void OnClassicEnrollmentCapturePropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(EmulatorCaptureViewModel.RecoveredKeys)
            or nameof(EmulatorCaptureViewModel.HasKeys)
            or nameof(EmulatorCaptureViewModel.IsRecovering)
            or nameof(EmulatorCaptureViewModel.Count))
        {
            RefreshClassicEnrollmentCollectStats();
        }
    }

    private void RefreshClassicEnrollmentCollectStats()
    {
        if (ClassicEnrollmentCapture is not { } capture)
        {
            CanProceedToClassicEnrollmentEmulate = false;
            return;
        }

        var entries = capture.RecoveredKeys
            .Select(k => new ClassicEnrollmentKeyEntry(k.Sector, k.KeyType, k.Key));
        var axes = ClassicEnrollmentEnrollment.BuildAxes(entries);

        CanProceedToClassicEnrollmentEmulate = capture.HasKeys && axes.Count > 0;
    }

    private Task ProceedToClassicEnrollmentEmulateAsync() => RunAwakeAsync(async () =>
    {
        if (_device.Client is not { } client) throw new InvalidOperationException(Strings.Common_ConnectFirst);
        if (ClassicEnrollmentCapture is not { } capture) return;

        StopClassicEnrollmentPolling();
        capture.CancelRecovery();

        var entries = capture.RecoveredKeys
            .Select(k => new ClassicEnrollmentKeyEntry(k.Sector, k.KeyType, k.Key));
        var axes = ClassicEnrollmentEnrollment.BuildAxes(entries);
        var combos = ClassicEnrollmentEnrollment.BuildCombinations(axes);
        if (combos.Count == 0) throw new InvalidOperationException(Strings.Tools_ClassicEnrollmentNoKeysError);

        var slot = _classicEnrollmentTargetSlot;
        var firstTrailers = ClassicEnrollmentEnrollment.BuildSlotTrailers(combos[0], _classicEnrollmentSlotCard?.Data);

        await client.WithSlotLockAsync(async () =>
        {
            await client.SetActiveSlotAsync(slot);
            await client.SetMf1DetectionEnableAsync(false);
            await client.SetMf1WriteModeAsync(EmulatorWriteMode.Normal);
            foreach (var (block, data) in firstTrailers)
                await client.Mf1WriteEmuBlockDataAsync(block, data);
            await client.SetDeviceModeAsync(DeviceMode.Tag);
        });

        await InvokeOnUiAsync(() =>
        {
            ClassicEnrollmentSupportsFieldDetect = client.Capabilities?.Contains((ushort)Command.DeviceState) == true;
            ClassicEnrollmentFieldActive = _device.LiveState?.FieldActive == true;
            _classicEnrollmentSawField = false;
            ClassicEnrollmentCombinations = combos;
            ClassicEnrollmentCombinationIndex = 0;
            ClassicEnrollmentStep = ClassicEnrollmentStep.Emulate;
        });
    });

    private async Task StepClassicEnrollmentCombinationAsync(int delta)
    {
        if (ClassicEnrollmentCombinations.Count == 0 || !IsClassicEnrollmentEmulate) return;
        _classicEnrollmentAdvanceCts?.Cancel();
        _classicEnrollmentSawField = false;
        var next = (ClassicEnrollmentCombinationIndex + delta) % ClassicEnrollmentCombinations.Count;
        if (next < 0) next += ClassicEnrollmentCombinations.Count;
        await ApplyClassicEnrollmentCombinationAsync(next);
    }

    private async Task ApplyClassicEnrollmentCombinationAsync(int index, CancellationToken ct = default)
    {
        if (_device.Client is not { } client) return;
        if (index < 0 || index >= ClassicEnrollmentCombinations.Count || _classicEnrollmentSwitchingCombo) return;
        _classicEnrollmentSwitchingCombo = true;
        try
        {
            var combo = ClassicEnrollmentCombinations[index];
            var trailers = ClassicEnrollmentEnrollment.BuildSlotTrailers(combo, _classicEnrollmentSlotCard?.Data);
            var slot = _classicEnrollmentTargetSlot;
            await client.WithSlotLockAsync(async () =>
            {
                await client.SetActiveSlotAsync(slot, ct);
                foreach (var (block, data) in trailers)
                    await client.Mf1WriteEmuBlockDataAsync(block, data, ct);
                await client.SetDeviceModeAsync(DeviceMode.Tag, ct);
            }, ct);
            await InvokeOnUiAsync(() =>
            {
                ClassicEnrollmentCombinationIndex = index;
                if (ClassicEnrollmentCombinations.Count > 1 && index == 0)
                    Notify(Strings.Tools_ClassicEnrollmentCombinationCycleRestarted);
            });
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { ReportError(ex.Message); }
        finally { _classicEnrollmentSwitchingCombo = false; }
    }

    private void OnClassicEnrollmentDeviceChanged(DeviceState state) => DispatchOrRun(() =>
    {
        if (!IsClassicEnrollment || !IsClassicEnrollmentEmulate) return;
        ClassicEnrollmentFieldActive = state.FieldActive;
        if (state.FieldActive)
        {
            _classicEnrollmentSawField = true;
            _classicEnrollmentAdvanceCts?.Cancel();
            return;
        }

        if (_classicEnrollmentSawField && ClassicEnrollmentAutoAdvance && ClassicEnrollmentCombinations.Count > 1 && !_classicEnrollmentSwitchingCombo)
        {
            _classicEnrollmentSawField = false;
            ScheduleClassicEnrollmentAutoAdvance();
        }
    });

    private void ScheduleClassicEnrollmentAutoAdvance()
    {
        _classicEnrollmentAdvanceCts?.Cancel();
        _classicEnrollmentAdvanceCts?.Dispose();
        var cts = _classicEnrollmentAdvanceCts = new CancellationTokenSource();
        _ = RunAutoAdvanceAfterDelayAsync(cts.Token);
    }

    private async Task RunAutoAdvanceAfterDelayAsync(CancellationToken ct)
    {
        try
        {
            await Task.Delay(850, ct);
            if (!IsClassicEnrollment || !IsClassicEnrollmentEmulate || !ClassicEnrollmentAutoAdvance || ClassicEnrollmentCombinations.Count <= 1) return;
            await StepClassicEnrollmentCombinationAsync(1);
        }
        catch (OperationCanceledException) { }
    }

    private Task ConfirmClassicEnrollmentOpenedAsync() => RunAwakeAsync(async () =>
    {
        if (ClassicEnrollmentCurrentCombination is not { } combo) return;
        _classicEnrollmentAdvanceCts?.Cancel();
        _classicEnrollmentSawField = false;

        CardSave resultCard;
        bool alreadySaved;
        if (!ClassicEnrollmentNewCard && _classicEnrollmentSourceCard is { } source)
        {
            resultCard = source.Clone();
            resultCard.Id = source.Id;
            alreadySaved = true;
        }
        else
        {
            var baseCard = _classicEnrollmentSlotCard ?? ClassicEnrollmentEnrollment.CreateSlotBlankCard(
                Hex.TryParse(ClassicEnrollmentUidHex, out var u) && u.Length > 0 ? u : RandomUid.Generate(TagSpecificType.Mifare1024, 4));
            resultCard = baseCard.Clone();
            var defaultName = ClassicEnrollmentDefaultName(resultCard.Uid);
            resultCard.Name = _classicEnrollmentCards.IsReady
                ? await _classicEnrollmentCards.FreeNameAsync(defaultName)
                : defaultName;
            alreadySaved = false;
        }

        var knownKeys = ClassicEnrollmentEnrollment.ApplyWinningKeysToCard(resultCard, combo.Entries);

        var knownSaved = false;
        if (_classicEnrollmentDictionaries.IsReady && knownKeys.Count > 0)
        {
            await _classicEnrollmentDictionaries.KnownKeys.RememberPositionsAsync(
                resultCard.Uid, knownKeys, TagSpecificType.Mifare1024);
            knownSaved = true;
        }

        var slotSaveError = await TrySaveClassicEnrollmentSlotAsync(resultCard, combo, verifyIdentity: false);

        await InvokeOnUiAsync(() =>
        {
            _classicEnrollmentCardSaved = alreadySaved;
            this.RaisePropertyChanged(nameof(CanSaveClassicEnrollmentCardAsNew));
            _classicEnrollmentResultFolder = alreadySaved ? resultCard.Folder : string.Empty;
            IsClassicEnrollmentWriteOpen = false;
            ClassicEnrollmentConfirmedCombo = combo;
            ClassicEnrollmentResultCard = resultCard;
            ClassicEnrollmentSlotSaveError = slotSaveError;
            ClassicEnrollmentResultName = string.IsNullOrWhiteSpace(resultCard.Name)
                ? ClassicEnrollmentDefaultName(resultCard.Uid)
                : resultCard.Name;
            ClassicEnrollmentKnownKeysSaved = knownSaved;
            this.RaisePropertyChanged(nameof(ClassicEnrollmentSelectedFolderOption));
            this.RaisePropertyChanged(nameof(ClassicEnrollmentFolderLabel));
            this.RaisePropertyChanged(nameof(SaveClassicEnrollmentCardLabel));
            this.RaisePropertyChanged(nameof(ShowClassicEnrollmentFolderPicker));
            ClassicEnrollmentWriter.Reset(resultCard);
            ClassicEnrollmentStep = ClassicEnrollmentStep.Result;
        });
        await RefreshClassicEnrollmentFoldersAsync();
    });

    private async Task<string?> TrySaveClassicEnrollmentSlotAsync(
        CardSave card, ClassicEnrollmentCombination combo, bool verifyIdentity)
    {
        try
        {
            var client = _device.Client ?? throw new InvalidOperationException(Strings.Common_ConnectFirst);
            var trailers = ClassicEnrollmentEnrollment.BuildSlotTrailers(combo, card.Data);
            await client.WithSlotLockAsync(async () =>
            {
                await client.SetActiveSlotAsync(_classicEnrollmentTargetSlot);
                if (verifyIdentity)
                {
                    var identity = await client.GetHf14aEmulatorIdentityAsync();
                    if (!identity.Uid.SequenceEqual(card.Uid) || !identity.Atqa.SequenceEqual(card.Atqa)
                        || identity.Sak != card.Sak)
                        throw new InvalidOperationException(Strings.Tools_ClassicEnrollmentSlotIdentityChanged);
                }
                foreach (var (block, data) in trailers)
                    await client.Mf1WriteEmuBlockDataAsync(block, data);
                await client.SetDeviceModeAsync(DeviceMode.Tag);
                await client.SaveSlotConfigAsync();
            });
            return null;
        }
        catch (Exception ex)
        {
            DiagnosticLog.Record("Saving ClassicEnrollment slot failed", ex);
            return string.Format(Strings.Tools_ClassicEnrollmentSlotSaveFailed, _classicEnrollmentTargetSlot, ex.Message);
        }
    }

    private Task RetryClassicEnrollmentSlotSaveAsync() => RunAwakeAsync(async () =>
    {
        if (ClassicEnrollmentResultCard is not { } card || ClassicEnrollmentConfirmedCombo is not { } combo)
            throw new InvalidOperationException(Strings.Tools_ClassicEnrollmentConfirmBeforeSlotWriteError);
        var error = await TrySaveClassicEnrollmentSlotAsync(card, combo, verifyIdentity: true);
        await InvokeOnUiAsync(() => ClassicEnrollmentSlotSaveError = error);
        if (error is null) Notify(Strings.Tools_ClassicEnrollmentSlotSaved);
    });

    private Task SaveClassicEnrollmentCardAsNewAsync() => RunAsync(async () =>
    {
        if (!_classicEnrollmentCards.IsReady || !CanSaveClassicEnrollmentCardAsNew
            || ClassicEnrollmentResultCard is not { } card) return;

        var copy = card.Clone();
        var fallback = ClassicEnrollmentDefaultName(copy.Uid);
        var name = string.IsNullOrWhiteSpace(ClassicEnrollmentResultName)
            ? fallback
            : ClassicEnrollmentResultName.Trim();
        copy.Name = await _classicEnrollmentCards.FreeNameAsync(name);
        if (ClassicEnrollmentNewCard) copy.Folder = _classicEnrollmentResultFolder;
        await _classicEnrollmentCards.AddAsync(copy);
        Notify(string.Format(Strings.Tools_ClassicEnrollmentCardSavedAsNew, PrivateCardName(copy.Name)));
    });

    private async Task RefreshClassicEnrollmentFoldersAsync()
    {
        var folders = _classicEnrollmentCards.IsReady
            ? await _classicEnrollmentCards.GetFoldersAsync()
            : Array.Empty<string>();
        await InvokeOnUiAsync(() =>
        {
            ClassicEnrollmentFolderOptions.Clear();
            foreach (var path in folders)
                ClassicEnrollmentFolderOptions.Add(new FolderOption(path, FolderPath.Name(path), 0));
            this.RaisePropertyChanged(nameof(HasClassicEnrollmentFolders));
        });
    }

    private Task SaveClassicEnrollmentCardAsync() => RunAsync(async () =>
    {
        if (!_classicEnrollmentCards.IsReady || ClassicEnrollmentResultCard is not { } card) return;
        var fallback = ClassicEnrollmentDefaultName(card.Uid);
        var name = string.IsNullOrWhiteSpace(ClassicEnrollmentResultName)
            ? await _classicEnrollmentCards.FreeNameAsync(fallback)
            : ClassicEnrollmentResultName.Trim();
        card.Name = name;
        if (ClassicEnrollmentNewCard) card.Folder = _classicEnrollmentResultFolder;

        if (!_classicEnrollmentCardSaved)
        {
            await _classicEnrollmentCards.AddAsync(card);
            _classicEnrollmentCardSaved = true;
            await InvokeOnUiAsync(() => this.RaisePropertyChanged(nameof(CanSaveClassicEnrollmentCardAsNew)));
            var snapshot = card.Clone();
            snapshot.Id = card.Id;
            _classicEnrollmentSourceCard = snapshot;
        }
        else
        {
            await _classicEnrollmentCards.UpdateAsync(card);
            if (!ClassicEnrollmentNewCard)
            {
                var snapshot = card.Clone();
                snapshot.Id = card.Id;
                _classicEnrollmentSourceCard = snapshot;
            }
        }

        await InvokeOnUiAsync(() =>
        {
            ClassicEnrollmentResultName = name;
            this.RaisePropertyChanged(nameof(SaveClassicEnrollmentCardLabel));
            Notify(string.Format(Strings.Tools_ClassicEnrollmentCardSaved, PrivateCardName(name)));
        });
    });

    private void StartClassicEnrollmentPolling()
    {
        StopClassicEnrollmentPolling();
        var cts = _classicEnrollmentPollCts = new CancellationTokenSource();
        _ = PollClassicEnrollmentCaptureAsync(cts.Token);
    }

    private void StopClassicEnrollmentPolling()
    {
        _classicEnrollmentPollCts?.Cancel();
        _classicEnrollmentPollCts?.Dispose();
        _classicEnrollmentPollCts = null;
    }

    private void StopClassicEnrollmentBackgroundWork()
    {
        StopClassicEnrollmentPolling();
        _classicEnrollmentAdvanceCts?.Cancel();
        _classicEnrollmentAdvanceCts?.Dispose();
        _classicEnrollmentAdvanceCts = null;
        _classicEnrollmentSawField = false;
        ClassicEnrollmentFieldActive = false;
    }

    private async Task PollClassicEnrollmentCaptureAsync(CancellationToken ct)
    {
        try
        {
            while (!ct.IsCancellationRequested && IsClassicEnrollment && IsClassicEnrollmentCollect)
            {
                if (IsConnected && ClassicEnrollmentCapture is { } capture && !capture.IsRefreshing && !capture.IsBusy)
                    await capture.RefreshAsync(ct, activate: true);
                await Task.Delay(500, ct);
            }
        }
        catch (OperationCanceledException) { }
    }

    private void OnClassicEnrollmentLanguageChanged() => DispatchOrRun(() =>
    {
        this.RaisePropertyChanged(nameof(IsClassicEnrollmentVisible));
        this.RaisePropertyChanged(nameof(ClassicEnrollmentStepLabel));
        this.RaisePropertyChanged(nameof(ClassicEnrollmentUidError));
        this.RaisePropertyChanged(nameof(ClassicEnrollmentCombinationProgress));
        this.RaisePropertyChanged(nameof(ClassicEnrollmentCombinationStatus));
        this.RaisePropertyChanged(nameof(SaveClassicEnrollmentCardLabel));
        this.RaisePropertyChanged(nameof(ClassicEnrollmentWriteSelectedSlotLabel));
        this.RaisePropertyChanged(nameof(ClassicEnrollmentFolderLabel));
        if (!IsClassicEnrollmentVisible && IsClassicEnrollment)
        {
            StopClassicEnrollmentBackgroundWork();
            IsClassicEnrollmentWriteOpen = false;
            ClassicEnrollmentWriter.CancelWrite();
            Tool = SniffTool.None;
        }
    });

    /// <summary>Confirmed keys deduplicated in display order for export, clipboard, or dictionary saving.</summary>
    private IReadOnlyList<byte[]> ClassicEnrollmentActionKeys()
    {
        if (ClassicEnrollmentConfirmedEntries.Count == 0) return Array.Empty<byte[]>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        return ClassicEnrollmentConfirmedEntries
            .Where(e => seen.Add(Convert.ToHexString(e.Key)))
            .Select(e => e.Key)
            .ToArray();
    }

    /// <summary>Confirmed keys, one hex key per line, for the clipboard; null when none are confirmed.</summary>
    public string? ClassicEnrollmentConfirmedKeysText() =>
        ClassicEnrollmentActionKeys() is { Count: > 0 } keys ? FormatKeysText(keys) : null;

    private string ClassicEnrollmentKeysBaseName() =>
        !string.IsNullOrWhiteSpace(ClassicEnrollmentResultName) ? ClassicEnrollmentResultName.Trim() : "Classic key enrollment";

    private void RebuildClassicEnrollmentKeysTargets() => RunAsyncOrSyncInTests(RebuildClassicEnrollmentKeysTargetsAsync);

    private Task RebuildClassicEnrollmentKeysTargetsAsync() => RebuildKeysTargetsCoreAsync(
        ClassicEnrollmentKeysTargets, nameof(HasClassicEnrollmentKeysTargets),
        summary => AddKeysToDictionaryAsync(summary, ClassicEnrollmentActionKeys()));

    private Task SaveClassicEnrollmentKeysToNewDictionaryAsync() => RunAsync(async () =>
    {
        var keys = ClassicEnrollmentActionKeys();
        if (keys.Count == 0 || !_classicEnrollmentDictionaries.IsReady) return;
        if (string.IsNullOrWhiteSpace(ClassicEnrollmentDictionaryName))
            throw new InvalidOperationException(Strings.Common_EnterName);

        var name = await _classicEnrollmentDictionaries.FreeNameAsync(ClassicEnrollmentDictionaryName.Trim());
        var dictionary = new KeyDictionary { Name = name, Keys = keys.Select(key => key.ToArray()).ToList() };
        await _classicEnrollmentDictionaries.AddAsync(dictionary);
        await InvokeOnUiAsync(() => IsClassicEnrollmentDictionaryNameOpen = false);
        Notify(string.Format(Strings.Cards_KeysSavedToNewDictionary, Loc.Plural(Strings.Plural_Keys, keys.Count), PrivateDictionaryName(name)));
    });

    private Task SaveClassicEnrollmentKeysToFileAsync()
    {
        var raw = ClassicEnrollmentKeysBaseName();
        var invalid = Path.GetInvalidFileNameChars();
        var clean = string.Concat(raw.Select(c => invalid.Contains(c) ? '_' : c)).Trim();
        var fileName = (clean.Length > 0 ? clean : "classic-enrollment-keys") + ".dic";
        return SaveKeysToFileCoreAsync(ClassicEnrollmentActionKeys(), fileName);
    }

    private void ResetClassicEnrollmentOnDisconnect()
    {
        StopClassicEnrollmentBackgroundWork();
        ClassicEnrollmentCapture?.CancelRecovery();
        ClassicEnrollmentWriter?.CancelWrite();
        IsClassicEnrollmentSlotPickerOpen = false;
        ClassicEnrollmentSlotWriteProgress = null;
        RebuildDefaultClassicEnrollmentSlots();
    }

    private async Task CleanupClassicEnrollmentOnLeaveAsync()
    {
        var wasCollecting = IsClassicEnrollmentCollect;
        StopClassicEnrollmentBackgroundWork();
        ClassicEnrollmentCapture?.CancelRecovery();
        ClassicEnrollmentWriter?.CancelWrite();
        if (wasCollecting && _device.Client is { } client)
        {
            try
            {
                await client.WithSlotLockAsync(async () =>
                {
                    await client.SetActiveSlotAsync(_classicEnrollmentTargetSlot);
                    await client.SetMf1DetectionEnableAsync(false);
                });
            }
            catch { /* Best effort when leaving tools page. */ }
        }
    }
}
