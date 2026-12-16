using System.Linq;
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
            PrivacySettings.Instance.HideCardNames = true;
            window.UpdateLayout();
            Assert.DoesNotContain(tile.GetVisualDescendants().OfType<TextBlock>(), t => t.Text == "Private LF");
            Assert.Contains(tile.GetVisualDescendants().OfType<TextBlock>(), t => t.Text == "********");
            PrivacySettings.Instance.HideCardNames = false;
            window.UpdateLayout();
            Assert.Contains(tile.GetVisualDescendants().OfType<TextBlock>(), t => t.Text == "Private LF");

            var store = new MemoryKeyValueStore();
            var settings = new SettingsView
            {
                DataContext = new SettingsViewModel(new CardLibrary(store), new DictionaryLibrary(store), new AppUpdateViewModel())
            };
            window.Content = settings;
            window.UpdateLayout();
            ToggleSwitch ToggleFor(string label) => settings.GetVisualDescendants().OfType<Grid>()
                .Where(g => g.Children.OfType<TextBlock>().Any(t => t.Text == label))
                .SelectMany(g => g.Children.OfType<ToggleSwitch>()).Single();
            var dumps = ToggleFor(Strings.Privacy_Dumps);
            var cardUids = ToggleFor(Strings.Privacy_CardUids);
            Assert.False(dumps.IsChecked);
            dumps.IsChecked = true;
            Assert.True(cardUids.IsChecked);
            Assert.False(cardUids.IsEnabled);
            var allUids = ToggleFor(Strings.Privacy_AllUids);
            allUids.IsChecked = true;
            Assert.False(cardUids.IsEffectivelyVisible);
            allUids.IsChecked = false;
            Assert.True(cardUids.IsChecked);
            Assert.False(cardUids.IsEnabled);
            dumps.IsChecked = false;
            Assert.True(cardUids.IsChecked);
            Assert.True(cardUids.IsEnabled);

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
            PrivacySettings.Instance.HideCardNames = true;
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
            PrivacySettings.Instance.HideDumps = true;
            window.UpdateLayout();
            Assert.True(dumpShield.Hide);
            Assert.True(PrivacySettings.Instance.HideCardUids);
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

            var toolsVm = new ToolsViewModel(new DeviceService([]), new DictionaryLibrary(store), new CardLibrary(store));
            toolsVm.OpenComparison(compareA, compareB);
            var toolsView = new ToolsView { DataContext = toolsVm };
            window.Content = toolsView;
            PrivacySettings.Instance.HideCardNames = true;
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
            PrivacySettings.Instance.HideDumps = false;
            PrivacySettings.Instance.HideCardUids = false;
            PrivacySettings.Instance.HideCardNames = false;
            window.UpdateLayout();
            Assert.All(comparedUids, s => Assert.False(s.Hide));
            Assert.False(comparedMemory.Hide);
            Assert.Contains(toolsView.GetVisualDescendants().OfType<TextBlock>(), t => t.Text == "Private A");

            PrivacySettings.Instance.HideDumps = true;
            toolsVm.OpenPcf7931Command.Execute(null);
            window.UpdateLayout();
            var byteShield = toolsView.GetVisualDescendants().OfType<PrivacyShield>()
                .Single(s => s.IsEffectivelyVisible && ReferenceEquals(s.RevealScope, toolsVm.Pcf7931SingleBlockBuffer)
                    && s.Content is HexBox);
            RevealButton(byteShield).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            toolsVm.Pcf7931ByteIndex = 1;
            Assert.True(RevealButton(byteShield).IsEffectivelyVisible);
            RevealButton(byteShield).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            toolsVm.Pcf7931SelectedBlock = 3;
            Assert.True(RevealButton(byteShield).IsEffectivelyVisible);

            var device = new DeviceService([]);
            var mainVm = new MainViewModel(device, new CardLibrary(store), new DictionaryLibrary(store),
                new FirmwareUpdateService(device, []));
            var main = new MainView { DataContext = mainVm };
            window.Content = main;
            PrivacySettings.Instance.HideCardNames = true;
            PrivacySettings.Instance.HideCardUids = true;
            Assert.True(mainVm.Cards.Mfkey32.OpenAsync(compareA).IsCompletedSuccessfully);
            window.UpdateLayout();
            var mfkeyHeader = main.GetVisualDescendants().OfType<TextBlock>()
                .Where(t => t.IsEffectivelyVisible && t.Inlines is not null)
                .Single(t => t.Inlines!.OfType<Run>().Any(r => r.Text == "********")
                    && t.Inlines!.OfType<Run>().Count() == 3);
            Assert.All(mfkeyHeader.Inlines!.OfType<Run>().Where(r => r.Text != "  "), r => Assert.Equal("********", r.Text));
        }
        finally { window.Close(); }
    }

    public sealed class TestApp : App
    {
        public override void OnFrameworkInitializationCompleted() { }
    }
}
