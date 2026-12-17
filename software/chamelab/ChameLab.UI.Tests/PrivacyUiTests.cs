using System.Linq;
using System;
using System.Collections.Generic;
using System.Collections.Concurrent;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Templates;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using ChameLab;
using ChameLab.Controls;
using ChameLab.Services;
using ChameLab.Models;
using ChameLab.Protocol;
using ChameLab.ViewModels;
using ChameLab.Views;
using ChameLab.Localization;
using ChameLab.Sqlite;
using ChameLab.Transport;
using Xunit;

namespace ChameLab.UI.Tests;

public sealed class PrivacyUiTests
{
    [Fact]
    public void ShieldMasksRevealsAndRemasksWithoutChangingContent()
    {
        AppServices.Register([], new MemoryKeyValueStore());
        NativeSqliteRegistration.Register();
        AppSettings.Reload();
        AppBuilder.Configure<TestApp>().UseHeadless(new AvaloniaHeadlessPlatformOptions()).SetupWithoutStarting();

        var sensitive = new TextBox { Text = "Private 04A1B2C3" };
        var shield = new PrivacyShield { Hide = true, Content = sensitive };
        var window = new Window { Content = shield, Width = 400, Height = 200 };
        try
        {
            window.Show();
            window.UpdateLayout();
            var reveal = shield.GetVisualDescendants().OfType<Button>().Single(b => Equals(b.Content, "********"));
            Assert.True(reveal.IsVisible);
            Assert.False(shield.GetVisualDescendants().Contains(sensitive) && sensitive.IsEffectivelyVisible);

            reveal.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            window.UpdateLayout();
            Assert.Contains(sensitive, shield.GetVisualDescendants());
            Assert.True(sensitive.IsEffectivelyVisible);
            Assert.Equal("Private 04A1B2C3", sensitive.Text);

            shield.Hide = false;
            shield.Hide = true;
            Assert.False(shield.GetVisualDescendants().Contains(sensitive) && sensitive.IsEffectivelyVisible);
            Assert.True(reveal.IsVisible);
            Assert.Equal("Private 04A1B2C3", sensitive.Text);

            window.Content = null;
            window.UpdateLayout();
            var otherShield = new PrivacyShield { Hide = true, Content = new TextBox { Text = "Other card" } };
            var container = new StackPanel { Children = { shield, otherShield } };
            window.Content = container;
            window.UpdateLayout();
            shield.RevealScope = new object();
            reveal.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            window.UpdateLayout();
            var otherReveal = otherShield.GetVisualDescendants().OfType<Button>().Single(b => Equals(b.Content, "********"));
            Assert.True(sensitive.IsEffectivelyVisible);
            Assert.True(otherReveal.IsEffectivelyVisible);
            sensitive.Text = "Edited without closing";
            Assert.True(sensitive.IsEffectivelyVisible);
            shield.RevealScope = new object();
            Assert.True(reveal.IsEffectivelyVisible);
            shield.RevealScope2 = 1;
            reveal.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            shield.RevealScope2 = 2;
            Assert.True(reveal.IsEffectivelyVisible);
            reveal.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            container.IsVisible = false;
            container.IsVisible = true;
            window.UpdateLayout();
            Assert.True(reveal.IsEffectivelyVisible);
            Assert.True(otherReveal.IsEffectivelyVisible);

            var slots = new SlotsView();
            var template = Assert.IsAssignableFrom<IDataTemplate>(slots.Resources["SlotTile"]);
            var slot = new SlotItemViewModel(new SlotInfo
            {
                Index = 1, LfType = TagSpecificType.Em410x, LfNick = "Private LF"
            });
            var tile = Assert.IsAssignableFrom<Control>(template.Build(slot));
            tile.DataContext = slot;
            window.Content = tile;
            window.UpdateLayout();
            Assert.Contains(tile.GetVisualDescendants().OfType<TextBlock>(), t => t.Text == "Private LF");
            PrivacySettings.Instance.HideNames = true;
            window.UpdateLayout();
            Assert.DoesNotContain(tile.GetVisualDescendants().OfType<TextBlock>(), t => t.Text == "Private LF");
            Assert.Contains(tile.GetVisualDescendants().OfType<TextBlock>(), t => t.Text == "********");
            PrivacySettings.Instance.HideNames = false;
            window.UpdateLayout();
            Assert.Contains(tile.GetVisualDescendants().OfType<TextBlock>(), t => t.Text == "Private LF");

            var store = new MemoryKeyValueStore();
            var settings = new SettingsView
            {
                DataContext = new SettingsViewModel(new CardLibrary(store), new DictionaryLibrary(store), new AppUpdateViewModel())
            };
            window.Content = settings;
            window.UpdateLayout();
            var updateRow = settings.GetVisualDescendants().OfType<SettingRow>()
                .Single(row => row.Children.OfType<TextBlock>().Any(text => text.Text == Strings.Settings_UpdateChannelCaption));
            ((Control)updateRow.Parent!).IsVisible = true;
            window.UpdateLayout();
            var updateCaption = updateRow.Children.OfType<TextBlock>()
                .Single(text => text.Text == Strings.Settings_UpdateChannelCaption);
            Assert.True(updateCaption.Bounds.Height > updateCaption.FontSize * 2);
            Assert.True(updateCaption.Bounds.Right <= updateRow.Bounds.Width);
            var forkLink = settings.GetVisualDescendants().OfType<Button>()
                .Single(button => Equals(button.CommandParameter, SettingsViewModel.IlRepositoryUrl));
            Assert.True(forkLink.IsEffectivelyVisible);
            var settingsVm = (SettingsViewModel)settings.DataContext!;
            Assert.Same(settingsVm.OpenLinkCommand, forkLink.Command);
            Assert.NotNull(forkLink.GetVisualDescendants().OfType<PathIcon>().Single().Data);
            var storeStatus = AppUpdateService.UpdatedByStore;
            AppUpdateService.UpdatedByStore = true;
            try
            {
                settingsVm.AppUpdate.Channel = settingsVm.AppUpdate.Channels.Single(c => c.Channel == UpdateChannel.StableOfficial);
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                var linkBar = settings.GetVisualDescendants().OfType<ItemsControl>().Single(c => c.Classes.Contains("links"));
                var buttons = linkBar.GetVisualDescendants().OfType<Button>().ToArray();
                Assert.True(buttons.Length > 1);
                Assert.Equal(SettingsViewModel.IlRepositoryUrl, buttons[^1].CommandParameter);
                settingsVm.AppUpdate.Channel = settingsVm.AppUpdate.Channels.Single(c => c.Channel == UpdateChannel.StableIL);
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                Assert.Equal(SettingsViewModel.IlRepositoryUrl,
                    Assert.Single(linkBar.GetVisualDescendants().OfType<Button>()).CommandParameter);
            }
            finally { AppUpdateService.UpdatedByStore = storeStatus; }

            ToggleSwitch ToggleFor(string label) => settings.GetVisualDescendants().OfType<Grid>()
                .Where(g => g.Children.OfType<TextBlock>().Any(t => t.Text == label))
                .SelectMany(g => g.Children.OfType<ToggleSwitch>()).Single();
            var sensitiveToggle = ToggleFor(Strings.Privacy_AllUids);
            var names = ToggleFor(Strings.Privacy_SlotNames);
            var privacyGroup = Assert.IsType<StackPanel>(Assert.IsType<Grid>(sensitiveToggle.Parent).Parent);
            Assert.Equal(2, privacyGroup.Children.OfType<Grid>().SelectMany(g => g.Children.OfType<ToggleSwitch>()).Count());
            Assert.False(sensitiveToggle.IsChecked);
            Assert.False(names.IsChecked);
            sensitiveToggle.IsChecked = true;
            Assert.True(PrivacySettings.Instance.HideDumps);
            Assert.True(PrivacySettings.Instance.HideCardUidsEffective);
            Assert.True(PrivacySettings.Instance.HideSlotUidsEffective);
            Assert.False(names.IsChecked);
            sensitiveToggle.IsChecked = false;
            names.IsChecked = true;
            Assert.True(PrivacySettings.Instance.HideCardNames);
            Assert.True(PrivacySettings.Instance.HideSlotNames);
            Assert.True(PrivacySettings.Instance.HideFolderNames);
            Assert.False(sensitiveToggle.IsChecked);
            names.IsChecked = false;

            var cardsVm = new CardsViewModel(new DeviceService([]), new CardLibrary(store), new DictionaryLibrary(store));
            var cardsView = new CardsView { DataContext = cardsVm };
            window.Content = cardsView;
            cardsVm.AddCommand.Execute(null);
            cardsVm.ManualCommand.Execute(null);
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            Assert.NotNull(cardsVm.Form);
            Assert.True(cardsVm.ShowMemoryEditor);
            cardsVm.Form!.Name = "Secret card";
            cardsVm.Form.Uid = "01 02 03 04";
            cardsVm.NotifyLinkCopied();
            Dispatcher.UIThread.RunJobs();
            Assert.Contains("Secret card", cardsVm.Notice);
            PrivacySettings.Instance.HideNames = true;
            Assert.Null(cardsVm.Notice);
            cardsVm.NotifyLinkCopied();
            Dispatcher.UIThread.RunJobs();
            Assert.NotNull(cardsVm.Notice);
            Assert.DoesNotContain("Secret card", cardsVm.Notice);
            Assert.Contains("********", cardsVm.Notice);
            var memory = cardsView.FindControl<Border>("MemoryCard");
            Assert.NotNull(memory);
            var dumpShield = Assert.IsType<PrivacyShield>(memory.Child);
            Assert.False(dumpShield.Hide);
            PrivacySettings.Instance.HideSensitiveData = true;
            window.UpdateLayout();
            Assert.True(dumpShield.Hide);
            Assert.True(PrivacySettings.Instance.HideCardUidsEffective);
            Assert.Contains(dumpShield.GetVisualDescendants().OfType<Button>(),
                b => Equals(b.Content, "********") && b.IsEffectivelyVisible);
            var dumpContent = Assert.IsAssignableFrom<Control>(dumpShield.Content);
            Assert.False(dumpShield.GetVisualDescendants().Contains(dumpContent) && dumpContent.IsEffectivelyVisible);
            var uidShield = cardsView.GetVisualDescendants().OfType<PrivacyShield>()
                .Single(s => s.Content is HexBox hex && hex.ByteLengths == cardsVm.Form!.UidLengths);
            Assert.True(uidShield.Hide);
            var uidContent = Assert.IsAssignableFrom<Control>(uidShield.Content);
            Assert.False(uidShield.GetVisualDescendants().Contains(uidContent) && uidContent.IsEffectivelyVisible);

            cardsVm.ShareQrCommand.Execute(null);
            window.UpdateLayout();
            Assert.True(cardsVm.IsQrOpen);
            var qrShield = cardsView.GetVisualDescendants().OfType<PrivacyShield>()
                .Single(s => s.Content is QrCodeView);
            Assert.True(qrShield.Hide);
            var qr = Assert.IsType<QrCodeView>(qrShield.Content);
            Assert.False(qrShield.GetVisualDescendants().Contains(qr) && qr.IsEffectivelyVisible);
            var qrReveal = qrShield.GetVisualDescendants().OfType<Button>().Single(b => Equals(b.Content, "********"));
            qrReveal.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            cardsVm.CloseActionCommand.Execute(null);
            cardsVm.ShareQrCommand.Execute(null);
            window.UpdateLayout();
            Assert.True(qrReveal.IsEffectivelyVisible);
            cardsVm.CloseActionCommand.Execute(null);

            var compareA = new CardSave { Name = "Private A", Tag = TagSpecificType.Mifare1024,
                Uid = [1, 2, 3, 4], Data = [new byte[16]] };
            var compareB = new CardSave { Name = "Private B", Tag = TagSpecificType.Mifare1024,
                Uid = [5, 6, 7, 8], Data = [new byte[16]] };
            compareB.Data[0][0] = 0x42;

            var switchingVm = new CardsViewModel(new DeviceService([]), new CardLibrary(store), new DictionaryLibrary(store));
            var switchingView = new CardsView { DataContext = switchingVm };
            window.Content = switchingView;
            switchingVm.Selected = new CardItemViewModel(compareA);
            window.UpdateLayout();
            var nameShield = switchingView.GetVisualDescendants().OfType<PrivacyShield>()
                .Single(s => s.IsEffectivelyVisible && ReferenceEquals(s.DataContext, switchingVm)
                    && s.Content is TextBox text && text.Classes.Contains("titlebox"));
            var switchingUid = switchingView.GetVisualDescendants().OfType<PrivacyShield>()
                .Single(s => s.IsEffectivelyVisible && ReferenceEquals(s.DataContext, switchingVm)
                    && s.Content is HexBox hex && hex.ByteLengths == switchingVm.Form!.UidLengths);
            var switchingMemory = Assert.IsType<PrivacyShield>(switchingView.FindControl<Border>("MemoryCard")!.Child);
            Button RevealButton(PrivacyShield s) => s.GetVisualDescendants().OfType<Button>()
                .Single(b => Equals(b.Content, "********"));
            RevealButton(nameShield).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            window.UpdateLayout();
            Assert.True(((Control)nameShield.Content!).IsEffectivelyVisible);
            Assert.True(RevealButton(switchingUid).IsEffectivelyVisible);
            Assert.True(RevealButton(switchingMemory).IsEffectivelyVisible);
            RevealButton(switchingUid).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            RevealButton(switchingMemory).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            switchingVm.Selected = new CardItemViewModel(compareB);
            window.UpdateLayout();
            Assert.Equal("Private B", switchingVm.Form!.Name);
            Assert.True(RevealButton(nameShield).IsEffectivelyVisible);
            Assert.True(RevealButton(switchingUid).IsEffectivelyVisible);
            Assert.True(RevealButton(switchingMemory).IsEffectivelyVisible);
            switchingVm.Selected = new CardItemViewModel(compareA);
            window.UpdateLayout();
            Assert.True(RevealButton(nameShield).IsEffectivelyVisible);
            Assert.True(RevealButton(switchingUid).IsEffectivelyVisible);
            Assert.True(RevealButton(switchingMemory).IsEffectivelyVisible);

            RevealButton(nameShield).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            RevealButton(switchingUid).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            RevealButton(switchingMemory).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var sameForm = switchingVm.Form!;
            sameForm.ReplaceContent(compareB.Clone());
            window.UpdateLayout();
            Assert.Same(sameForm, switchingVm.Form);
            Assert.Equal("05 06 07 08", sameForm.Uid);
            Assert.True(RevealButton(nameShield).IsEffectivelyVisible);
            Assert.True(RevealButton(switchingUid).IsEffectivelyVisible);
            Assert.True(RevealButton(switchingMemory).IsEffectivelyVisible);

            switchingVm.Selected = new CardItemViewModel(new CardSave
            {
                Name = "Pyramid", Tag = TagSpecificType.FarpointePyramid, Uid = PyramidFrame.Encode26(12, 3456)
            });
            if (switchingVm.IsConfirmingLeave) switchingVm.DiscardAndLeaveCommand.Execute(null);
            window.UpdateLayout();
            var pyramidFields = switchingView.GetVisualDescendants().OfType<PrivacyShield>()
                .Where(s => s.IsEffectivelyVisible && ReferenceEquals(s.RevealScope, switchingVm.Form)
                    && s.Content is TextBox text && text.PlaceholderText == Strings.Cards_26BitFormat).ToArray();
            Assert.Equal(2, pyramidFields.Length);
            RevealButton(pyramidFields[0]).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            window.UpdateLayout();
            Assert.True(((Control)pyramidFields[0].Content!).IsEffectivelyVisible);
            Assert.True(RevealButton(pyramidFields[1]).IsEffectivelyVisible);
            switchingVm.Form!.PyramidFacility = "13";
            window.UpdateLayout();
            Assert.True(((Control)pyramidFields[0].Content!).IsEffectivelyVisible);
            Assert.True(RevealButton(pyramidFields[1]).IsEffectivelyVisible);
            var decodedFields = switchingView.GetVisualDescendants().OfType<PrivacyShield>()
                .Where(s => s.IsEffectivelyVisible && s.DataContext is ScanResultRow && s.Content is Button).ToArray();
            Assert.True(decodedFields.Length >= 2);
            Assert.All(decodedFields, s => Assert.True(s.Hide));
            RevealButton(decodedFields[0]).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.True(RevealButton(decodedFields[1]).IsEffectivelyVisible);

            var toolsDevice = new DeviceService([]);
            var toolsVm = new ToolsViewModel(toolsDevice, new DictionaryLibrary(store), new CardLibrary(store));
            toolsVm.OpenComparison(compareA, compareB);
            var toolsView = new ToolsView { DataContext = toolsVm };
            window.Content = toolsView;
            PrivacySettings.Instance.HideNames = true;
            window.UpdateLayout();
            var visibleTexts = toolsView.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible).ToArray();
            Assert.DoesNotContain(visibleTexts, t => t.Text == "Private A" || t.Text == "Private B");
            var comparedUids = toolsView.GetVisualDescendants().OfType<PrivacyShield>()
                .Where(s => s.DataContext is CompareFieldRow { IsUid: true }).ToArray();
            Assert.Equal(2, comparedUids.Length);
            Assert.All(comparedUids, s => Assert.True(s.Hide));
            var comparedMemory = toolsView.GetVisualDescendants().OfType<PrivacyShield>()
                .Single(s => s.Content is ScrollViewer scroll && scroll.Content is HexEditor);
            Assert.True(comparedMemory.Hide);
            RevealButton(comparedUids[0]).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.True(RevealButton(comparedUids[1]).IsEffectivelyVisible);
            Assert.True(RevealButton(comparedMemory).IsEffectivelyVisible);
            RevealButton(comparedMemory).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.False(RevealButton(comparedMemory).IsVisible);
            toolsVm.OpenComparison(compareB, compareA);
            window.UpdateLayout();
            Assert.True(RevealButton(comparedMemory).IsEffectivelyVisible);
            Assert.Equal("Private A", compareA.Name);
            Assert.Equal(new byte[] { 1, 2, 3, 4 }, compareA.Uid);
            PrivacySettings.Instance.HideSensitiveData = false;
            PrivacySettings.Instance.HideNames = false;
            window.UpdateLayout();
            Assert.All(comparedUids, s => Assert.False(s.Hide));
            Assert.False(comparedMemory.Hide);
            Assert.Contains(toolsView.GetVisualDescendants().OfType<TextBlock>(), t => t.Text == "Private A");

            toolsVm.OpenClassicEnrollmentCommand.Execute(null);
            typeof(ToolsViewModel).GetProperty(nameof(ToolsViewModel.ClassicEnrollmentStep))!
                .SetValue(toolsVm, ClassicEnrollmentStep.Result);
            typeof(ToolsViewModel).GetProperty(nameof(ToolsViewModel.ClassicEnrollmentSlotSaveError))!
                .SetValue(toolsVm, "Slot save failed");
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            var slotError = toolsView.GetVisualDescendants().OfType<TextBlock>()
                .Single(t => t.Text == "Slot save failed");
            var retrySlot = toolsView.GetVisualDescendants().OfType<Button>()
                .Single(b => ReferenceEquals(b.Command, toolsVm.RetryClassicEnrollmentSlotSaveCommand));
            Assert.True(slotError.IsEffectivelyVisible);
            Assert.True(retrySlot.IsEffectivelyVisible);
            Assert.False(retrySlot.IsEffectivelyEnabled);
            typeof(ToolsViewModel).GetProperty(nameof(ToolsViewModel.ClassicEnrollmentSlotSaveError))!
                .SetValue(toolsVm, null);
            window.UpdateLayout();
            Assert.False(slotError.IsEffectivelyVisible);
            Assert.False(retrySlot.IsEffectivelyVisible);

            PrivacySettings.Instance.HideSensitiveData = true;
            toolsVm.ClassicEnrollmentResultName = "IL DEADBEEF";
            var resultCombo = new ClassicEnrollmentCombination([
                new ClassicEnrollmentKeyEntry(0, MfKeyType.A, System.Convert.FromHexString("112233445566")),
                new ClassicEnrollmentKeyEntry(1, MfKeyType.A, System.Convert.FromHexString("AABBCCDDEEFF")),
            ]);
            typeof(ToolsViewModel).GetProperty(nameof(ToolsViewModel.ClassicEnrollmentConfirmedCombo))!
                .SetValue(toolsVm, resultCombo);
            window.UpdateLayout();
            var resultName = toolsView.GetVisualDescendants().OfType<PrivacyShield>()
                .Single(s => s.IsEffectivelyVisible && s.Content is TextBox { Text: "IL DEADBEEF" });
            Assert.True(resultName.Hide);
            var resultKeys = toolsView.GetVisualDescendants().OfType<PrivacyShield>()
                .Where(s => s.IsEffectivelyVisible && s.Content is TextBlock t
                    && (t.Text == "112233445566" || t.Text == "AABBCCDDEEFF")).ToArray();
            Assert.Equal(2, resultKeys.Length);
            Assert.All(resultKeys, s => Assert.True(RevealButton(s).IsEffectivelyVisible));
            RevealButton(resultKeys[0]).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.False(RevealButton(resultKeys[0]).IsVisible);
            Assert.True(RevealButton(resultKeys[1]).IsEffectivelyVisible);
            toolsVm.ClassicEnrollmentResultName = "Office";
            window.UpdateLayout();
            Assert.False(resultName.Hide);

            toolsVm.OpenPcf7931Command.Execute(null);
            window.UpdateLayout();
            var byteShield = toolsView.GetVisualDescendants().OfType<PrivacyShield>()
                .Single(s => s.IsEffectivelyVisible && ReferenceEquals(s.RevealScope, toolsVm.Pcf7931SingleBlockBuffer)
                    && s.Content is HexBox { ByteLengths: "1" });
            RevealButton(byteShield).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            toolsVm.Pcf7931ByteIndex = 1;
            Assert.True(RevealButton(byteShield).IsEffectivelyVisible);
            RevealButton(byteShield).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            toolsVm.Pcf7931SelectedBlock = 3;
            Assert.True(RevealButton(byteShield).IsEffectivelyVisible);

            toolsVm.OpenConsoleCommand.Execute(null);
            window.UpdateLayout();
            var consoleInput = toolsView.GetVisualDescendants().OfType<PrivacyShield>()
                .Single(s => s.Content is TextBox { Name: "ConsoleInput" });
            var consoleOutput = toolsView.GetVisualDescendants().OfType<PrivacyShield>()
                .Single(s => s.Content is ScrollViewer { Name: "ConsoleScroller" });
            Assert.True(RevealButton(consoleInput).IsEffectivelyVisible);
            Assert.True(RevealButton(consoleOutput).IsEffectivelyVisible);
            RevealButton(consoleOutput).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.True(RevealButton(consoleInput).IsEffectivelyVisible);
            typeof(ToolsViewModel).GetProperty(nameof(ToolsViewModel.ConsoleText))!
                .SetValue(toolsVm, new ConsoleOutput("04A1B2C3", []));
            Assert.True(RevealButton(consoleOutput).IsEffectivelyVisible);
            PrivacySettings.Instance.HideSensitiveData = false;
            PrivacySettings.Instance.HideNames = true;
            window.UpdateLayout();
            Assert.False(consoleInput.Hide);
            Assert.False(consoleOutput.Hide);

            typeof(ToolsViewModel).GetProperty(nameof(ToolsViewModel.ClassicEnrollmentStep))!
                .SetValue(toolsVm, ClassicEnrollmentStep.Result);
            typeof(ToolsViewModel).GetProperty(nameof(ToolsViewModel.ClassicEnrollmentResultCard))!
                .SetValue(toolsVm, compareA);
            var setDeviceState = typeof(DeviceService).GetMethod("SetState",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
            setDeviceState.Invoke(toolsDevice, [ConnectionState.Connected]);
            Dispatcher.UIThread.RunJobs();
            toolsVm.SelectClassicEnrollmentWriteSlotCommand.Execute(toolsVm.ClassicEnrollmentWriteSlotTargets[2]);
            Assert.True(toolsVm.OpenClassicEnrollmentSlotPickerCommand.CanExecute(null));
            Assert.True(toolsVm.LoadClassicEnrollmentToSlotCommand.CanExecute(null));
            Assert.True(toolsVm.ClassicEnrollmentBackToEmulateCommand.CanExecute(null));
            setDeviceState.Invoke(toolsDevice, [ConnectionState.Disconnected]);
            Dispatcher.UIThread.RunJobs();
            Assert.False(toolsVm.OpenClassicEnrollmentSlotPickerCommand.CanExecute(null));
            Assert.False(toolsVm.LoadClassicEnrollmentToSlotCommand.CanExecute(null));
            Assert.True(toolsVm.ClassicEnrollmentBackToEmulateCommand.CanExecute(null));
            setDeviceState.Invoke(toolsDevice, [ConnectionState.Connected]);
            Dispatcher.UIThread.RunJobs();
            Assert.True(toolsVm.OpenClassicEnrollmentSlotPickerCommand.CanExecute(null));
            Assert.True(toolsVm.LoadClassicEnrollmentToSlotCommand.CanExecute(null));
            Assert.True(toolsVm.ClassicEnrollmentBackToEmulateCommand.CanExecute(null));

            var device = new DeviceService([]);
            var mainVm = new MainViewModel(device, new CardLibrary(store), new DictionaryLibrary(store),
                new FirmwareUpdateService(device, []));
            var main = new MainView { DataContext = mainVm };
            window.Content = main;
            PrivacySettings.Instance.HideNames = true;
            PrivacySettings.Instance.HideSensitiveData = true;
            Assert.True(mainVm.Cards.Mfkey32.OpenAsync(compareA).IsCompletedSuccessfully);
            window.UpdateLayout();
            var mfkeyHeader = main.GetVisualDescendants().OfType<TextBlock>()
                .Where(t => t.IsEffectivelyVisible && t.Inlines is not null)
                .Single(t => t.Inlines!.OfType<Run>().Any(r => r.Text == "********")
                    && t.Inlines!.OfType<Run>().Count() == 3);
            Assert.All(mfkeyHeader.Inlines!.OfType<Run>().Where(r => r.Text != "  "), r => Assert.Equal("********", r.Text));

            var scanner = new WizardReconnectScanner();
            var reconnectDevice = new DeviceService([scanner]);
            void PumpUntil(Func<bool> done)
            {
                var until = DateTime.UtcNow.AddSeconds(10);
                while (!done() && DateTime.UtcNow < until)
                {
                    Dispatcher.UIThread.RunJobs();
                    Thread.Sleep(20);
                }
                Assert.True(done());
                Dispatcher.UIThread.RunJobs();
            }
            var connectTask = Task.Run(() => reconnectDevice.ConnectAsync(WizardReconnectScanner.Candidate));
            PumpUntil(() => connectTask.IsCompleted);
            Assert.True(connectTask.IsCompletedSuccessfully, connectTask.Exception?.ToString());
            var reconnectMain = new MainViewModel(reconnectDevice, new CardLibrary(store), new DictionaryLibrary(store),
                new FirmwareUpdateService(reconnectDevice, []));
            typeof(MainViewModel).GetProperty(nameof(MainViewModel.CurrentPage))!.SetValue(reconnectMain, reconnectMain.Tools);
            typeof(ToolsViewModel).GetProperty(nameof(ToolsViewModel.Tool))!
                .SetValue(reconnectMain.Tools, SniffTool.ClassicEnrollment);
            typeof(ToolsViewModel).GetProperty(nameof(ToolsViewModel.ClassicEnrollmentStep))!
                .SetValue(reconnectMain.Tools, ClassicEnrollmentStep.Collect);
            typeof(ToolsViewModel).GetProperty(nameof(ToolsViewModel.ClassicEnrollmentResultCard))!
                .SetValue(reconnectMain.Tools, compareA);
            scanner.LastTransport!.Drop();
            PumpUntil(() => reconnectDevice.State == ConnectionState.Disconnected && reconnectMain.ConnectionLostMessage is not null);
            Assert.Equal(1, scanner.Connections);
            Assert.Equal(Strings.Main_ConnectionLostManual, reconnectMain.ConnectionLostMessage);
            var lossView = new MainView { DataContext = reconnectMain };
            window.Content = lossView;
            window.UpdateLayout();
            Assert.Contains(lossView.GetVisualDescendants().OfType<TextBlock>(),
                text => text.IsEffectivelyVisible && text.Text == Strings.Main_ConnectionLostManual);

            typeof(PageViewModelBase).GetProperty(nameof(PageViewModelBase.IsBusy))!.SetValue(reconnectMain.Cards, true);
            reconnectMain.Connect.Selected = WizardReconnectScanner.Candidate;
            reconnectMain.Connect.AutoConnectSelected = true;
            var scansWhileBusy = scanner.Scans;
            Thread.Sleep(300);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(1, scanner.Connections);
            Assert.Equal(scansWhileBusy, scanner.Scans);
            Assert.Equal(ConnectionState.Disconnected, reconnectDevice.State);
            Assert.Equal(Strings.Main_ConnectionLostAuto, reconnectMain.ConnectionLostMessage);
            typeof(PageViewModelBase).GetProperty(nameof(PageViewModelBase.IsBusy))!.SetValue(reconnectMain.Cards, false);
            PumpUntil(() => reconnectDevice.State == ConnectionState.Connected);
            Assert.Equal(2, scanner.Connections);
            PumpUntil(() => reconnectMain.ConnectionLostMessage is null);

            typeof(ToolsViewModel).GetProperty(nameof(ToolsViewModel.ClassicEnrollmentStep))!
                .SetValue(reconnectMain.Tools, ClassicEnrollmentStep.Result);
            PumpUntil(() => reconnectMain.Tools.OpenClassicEnrollmentSlotPickerCommand.CanExecute(null));
            Assert.True(reconnectMain.Tools.OpenClassicEnrollmentSlotPickerCommand.CanExecute(null));
            Assert.True(reconnectMain.Tools.ClassicEnrollmentBackToEmulateCommand.CanExecute(null));
            typeof(ToolsViewModel).GetProperty(nameof(ToolsViewModel.ClassicEnrollmentStep))!
                .SetValue(reconnectMain.Tools, ClassicEnrollmentStep.Setup);
            typeof(MainViewModel).GetProperty(nameof(MainViewModel.CurrentPage))!.SetValue(reconnectMain, reconnectMain.Cards);
            scanner.Available = false;
            scanner.LastTransport!.HoldBlockWrite = true;
            var interruptedWrite = Task.Run(() => reconnectDevice.Client!.Mf1WriteBlockAsync(1, MfKeyType.A, new byte[6], new byte[16]));
            PumpUntil(() => scanner.LastTransport.WriteStarted.Task.IsCompleted);
            scanner.LastTransport!.Drop();
            PumpUntil(() => interruptedWrite.IsCompleted && reconnectDevice.State == ConnectionState.Disconnected
                && reconnectMain.ConnectionLostMessage is not null);
            Assert.True(interruptedWrite.IsFaulted);
            Assert.Equal(Strings.Main_ConnectionLostAuto, reconnectMain.ConnectionLostMessage);
            PumpUntil(() => scanner.Scans >= 2);
            scanner.Available = true;
            var poll = (Task)typeof(ConnectViewModel).GetMethod("AutoScanAsync",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
                .Invoke(reconnectMain.Connect, [AutoScan.Poll, CancellationToken.None])!;
            PumpUntil(() => poll.IsCompleted && reconnectDevice.State == ConnectionState.Connected);
            Assert.Equal(3, scanner.Connections);
            Assert.DoesNotContain(Command.Mf1WriteOneBlock, scanner.LastTransport!.Commands);
            PumpUntil(() => reconnectMain.ConnectionLostMessage is null);

            var disconnectTask = (Task)typeof(MainViewModel).GetMethod("DisconnectAsync",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.Invoke(reconnectMain, null)!;
            PumpUntil(() => disconnectTask.IsCompleted);
            Assert.True(disconnectTask.IsCompletedSuccessfully, disconnectTask.Exception?.ToString());
            Thread.Sleep(2200);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(3, scanner.Connections);
            Assert.Null(reconnectMain.ConnectionLostMessage);
            AutoConnectDevices.Set(WizardReconnectScanner.Candidate, false);

            var bleScanner = new WizardBleReconnectScanner();
            var bleDevice = new DeviceService([bleScanner]);
            connectTask = Task.Run(() => bleDevice.ConnectAsync(WizardBleReconnectScanner.Candidate));
            PumpUntil(() => connectTask.IsCompleted);
            Assert.True(connectTask.IsCompletedSuccessfully, connectTask.Exception?.ToString());
            var bleMain = new MainViewModel(bleDevice, new CardLibrary(store), new DictionaryLibrary(store),
                new FirmwareUpdateService(bleDevice, []));
            typeof(MainViewModel).GetProperty(nameof(MainViewModel.CurrentPage))!.SetValue(bleMain, bleMain.Tools);
            typeof(ToolsViewModel).GetProperty(nameof(ToolsViewModel.Tool))!
                .SetValue(bleMain.Tools, SniffTool.ClassicEnrollment);
            typeof(ToolsViewModel).GetProperty(nameof(ToolsViewModel.ClassicEnrollmentStep))!
                .SetValue(bleMain.Tools, ClassicEnrollmentStep.Result);
            typeof(ToolsViewModel).GetProperty(nameof(ToolsViewModel.ClassicEnrollmentResultCard))!
                .SetValue(bleMain.Tools, compareA);
            bleScanner.LastTransport!.Drop();
            PumpUntil(() => bleDevice.State == ConnectionState.Disconnected && bleMain.ConnectionLostMessage is not null);
            Assert.Equal(1, bleScanner.Connections);
            Assert.False(bleScanner.IsWatching);
            typeof(ToolsViewModel).GetProperty(nameof(ToolsViewModel.ClassicEnrollmentStep))!
                .SetValue(bleMain.Tools, ClassicEnrollmentStep.Collect);
            bleMain.Connect.Selected = WizardBleReconnectScanner.Candidate;
            bleMain.Connect.AutoConnectSelected = true;
            PumpUntil(() => bleDevice.State == ConnectionState.Connected);
            Assert.Equal(2, bleScanner.Connections);
            Assert.False(bleScanner.ConnectedWhileWatching);
            typeof(ToolsViewModel).GetProperty(nameof(ToolsViewModel.ClassicEnrollmentStep))!
                .SetValue(bleMain.Tools, ClassicEnrollmentStep.Setup);
            disconnectTask = Task.Run(() => bleDevice.DisconnectAsync());
            PumpUntil(() => disconnectTask.IsCompleted);
            Assert.True(disconnectTask.IsCompletedSuccessfully, disconnectTask.Exception?.ToString());
            AutoConnectDevices.Set(WizardBleReconnectScanner.Candidate, false);

            AutoConnectDevices.Set(WizardReconnectScanner.Candidate, true);
            var startupScanner = new WizardReconnectScanner { Available = false };
            var startupDevice = new DeviceService([startupScanner]);
            var startupMain = new MainViewModel(startupDevice, new CardLibrary(store), new DictionaryLibrary(store),
                new FirmwareUpdateService(startupDevice, []));
            typeof(MainViewModel).GetProperty(nameof(MainViewModel.CurrentPage))!.SetValue(startupMain, startupMain.Tools);
            PumpUntil(() => startupScanner.Scans > 0);
            startupScanner.Available = true;
            poll = (Task)typeof(ConnectViewModel).GetMethod("AutoScanAsync",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
                .Invoke(startupMain.Connect, [AutoScan.Poll, CancellationToken.None])!;
            PumpUntil(() => poll.IsCompleted && startupDevice.State == ConnectionState.Connected);
            Assert.Equal(1, startupScanner.Connections);
            startupMain.Connect.SuppressAutoConnect();
            disconnectTask = Task.Run(() => startupDevice.DisconnectAsync());
            PumpUntil(() => disconnectTask.IsCompleted);
            AutoConnectDevices.Set(WizardReconnectScanner.Candidate, false);
        }
        finally { window.Close(); }
    }

    public sealed class TestApp : App
    {
        public override void OnFrameworkInitializationCompleted() { }
    }

    private sealed class WizardReconnectScanner : ITransportScanner
    {
        public static readonly TransportCandidate Candidate = new(TransportKind.Serial, "test-wizard", "Test device");
        private int _connections;
        private int _scans;
        public int Connections => Volatile.Read(ref _connections);
        public int Scans => Volatile.Read(ref _scans);
        public bool Available { get; set; } = true;
        public WizardReconnectTransport? LastTransport { get; private set; }
        public TransportKind Kind => TransportKind.Serial;
        public string DisplayName => "Test scanner";
        public AutoScan AutoScan => AutoScan.Poll;
        public Task<IReadOnlyList<TransportCandidate>> ScanAsync(CancellationToken ct = default)
        {
            Interlocked.Increment(ref _scans);
            return Task.FromResult<IReadOnlyList<TransportCandidate>>(Available ? [Candidate] : []);
        }
        public ITransport Create(TransportCandidate candidate)
        {
            Interlocked.Increment(ref _connections);
            return LastTransport = new WizardReconnectTransport(TransportKind.Serial);
        }
    }

    private sealed class WizardBleReconnectScanner : ITransportScanner, ITransportWatcher
    {
        public static readonly TransportCandidate Candidate = new(TransportKind.Ble, "test-ble", "Test BLE device");
        public int Connections { get; private set; }
        public bool IsWatching { get; private set; }
        public bool ConnectedWhileWatching { get; private set; }
        public WizardReconnectTransport? LastTransport { get; private set; }
        public TransportKind Kind => TransportKind.Ble;
        public string DisplayName => "Test BLE scanner";
        public Task<IReadOnlyList<TransportCandidate>> ScanAsync(CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<TransportCandidate>>([Candidate]);
        public void StartWatching(Action<IReadOnlyList<TransportCandidate>> changed)
        {
            IsWatching = true;
            changed([Candidate]);
        }
        public void StopWatching() => IsWatching = false;
        public ITransport Create(TransportCandidate candidate)
        {
            Connections++;
            ConnectedWhileWatching |= IsWatching;
            return LastTransport = new WizardReconnectTransport(TransportKind.Ble);
        }
    }

    private sealed class WizardReconnectTransport(TransportKind kind) : ITransport
    {
        private readonly Channel<byte[]> _replies = Channel.CreateUnbounded<byte[]>();
        private readonly FrameParser _parser = new();
        public TransportKind Kind => kind;
        public string DisplayName => "Test device";
        public bool IsConnected { get; private set; }
        public bool HoldBlockWrite { get; set; }
        public TaskCompletionSource WriteStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public ConcurrentQueue<Command> Commands { get; } = new();
        public void Drop() => _replies.Writer.TryComplete(new InvalidOperationException("Simulated connection loss"));
        public Task ConnectAsync(CancellationToken ct = default)
        {
            IsConnected = true;
            return Task.CompletedTask;
        }
        public Task WriteAsync(ReadOnlyMemory<byte> data, CancellationToken ct = default)
        {
            foreach (var request in _parser.Push(data))
            {
                Commands.Enqueue(request.Command);
                if (HoldBlockWrite && request.Command == Command.Mf1WriteOneBlock)
                {
                    WriteStarted.TrySetResult();
                    continue;
                }
                byte[] payload = request.Command switch
                {
                    Command.GetAppVersion => [2, 4],
                    Command.GetDeviceModel => [0],
                    Command.GetDeviceChipId => [1, 2, 3, 4, 5, 6, 7, 8],
                    Command.GetDeviceAddress => [1, 2, 3, 4, 5, 6],
                    Command.GetDeviceMode => [(byte)DeviceMode.Tag],
                    Command.GetActiveSlot => [0],
                    Command.GetSlotInfo or Command.GetEnabledSlots => new byte[16],
                    _ => [],
                };
                _replies.Writer.TryWrite(FrameCodec.Encode(request.Command, payload, (ushort)Status.Success));
            }
            return Task.CompletedTask;
        }
        public async Task<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default)
        {
            var reply = await _replies.Reader.ReadAsync(ct);
            reply.CopyTo(buffer);
            return reply.Length;
        }
        public ValueTask DisposeAsync()
        {
            IsConnected = false;
            return ValueTask.CompletedTask;
        }
    }
}
