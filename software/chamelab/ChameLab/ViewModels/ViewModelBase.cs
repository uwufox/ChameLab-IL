using System;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Input;
using Avalonia;
using Avalonia.Threading;
using ChameLab.Controls;
using ChameLab.Services;
using ReactiveUI;

namespace ChameLab.ViewModels;

public abstract class ViewModelBase : ReactiveObject
{
    public PrivacySettings Privacy => PrivacySettings.Instance;

    protected static string? PrivateCardName(string? value) =>
        PrivacyTextBlock.Mask(value, PrivacySettings.Instance.HideCardNames, PrivacySettings.Instance.HideCardUidsEffective);

    protected static string? PrivateDictionaryName(string? value) =>
        PrivacyTextBlock.Mask(value, PrivacySettings.Instance.HideDictionaryNames, PrivacySettings.Instance.HideAllUids);

    protected static string? PrivateFolderName(string? value) =>
        PrivacyTextBlock.Mask(value, PrivacySettings.Instance.HideFolderNames, PrivacySettings.Instance.HideAllUids);

    protected static string? PrivateCardUid(string? value) =>
        PrivacyTextBlock.Mask(value, PrivacySettings.Instance.HideCardUidsEffective, false);

    protected static string? PrivateFileName(string? value) =>
        PrivacyTextBlock.Mask(value,
            PrivacySettings.Instance.HideCardNames || PrivacySettings.Instance.HideDictionaryNames
            || PrivacySettings.Instance.HideFolderNames,
            PrivacySettings.Instance.HideCardUidsEffective);

    /// <summary>
    /// True only in headless unit tests (no Avalonia application shell and not Browser WASM).
    /// GUI runs (Desktop, Android, iOS, Browser) always execute async SQLite operations without blocking.
    /// </summary>
    internal static bool IsHeadlessTest =>
        Application.Current is null && !OperatingSystem.IsBrowser();

    internal static void RunAsyncOrSyncInTests(Func<Task> work)
    {
        if (!IsHeadlessTest)
        {
            _ = work();
            return;
        }
        var prev = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(null);
        try { work().GetAwaiter().GetResult(); }
        finally { SynchronizationContext.SetSynchronizationContext(prev); }
    }

    internal static ICommand AsyncCommand(Func<Task> execute, IObservable<bool>? canExecute = null) =>
        IsHeadlessTest
            ? ReactiveCommand.Create(() => RunAsyncOrSyncInTests(execute), canExecute)
            : ReactiveCommand.CreateFromTask(execute, canExecute);

    internal static ICommand AsyncCommand<TParam>(Func<TParam, Task> execute, IObservable<bool>? canExecute = null) =>
        IsHeadlessTest
            ? ReactiveCommand.Create<TParam>(p => RunAsyncOrSyncInTests(() => execute(p)), canExecute)
            : ReactiveCommand.CreateFromTask(execute, canExecute);

    internal static void DispatchOrRun(Action action)
    {
        if (Application.Current is not null)
            Dispatcher.UIThread.Post(action);
        else
            action();
    }

    internal static async Task InvokeOnUiAsync(Action action)
    {
        if (Application.Current is not null)
            await Dispatcher.UIThread.InvokeAsync(action);
        else
            action();
    }

    internal sealed class PostedProgress<T>(Action<T> report) : IProgress<T>
    {
        public void Report(T value) => DispatchOrRun(() => report(value));
    }
}
