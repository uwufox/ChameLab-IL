using System;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using ChameLab.Localization;
using ChameLab.Services;
using ChameLab.ViewModels;
using Xunit;

namespace ChameLab.Tests;

[Collection(AppSettingsCollection.Name)]
public class AppUpdateServiceTests
{
    [Theory]
    [InlineData("v1.3.32", 1, 3, 32, 0)]
    [InlineData("il-v1.15.82", 1, 15, 82, 0)]
    [InlineData("1.3.32-dev.5", 1, 3, 32, 5)]
    [InlineData("v1.3", 1, 3, 0, 0)]
    [InlineData("0.0.0-local", 0, 0, 0, 0)]
    public void ParsesVersionAndDevBuild(string text, int major, int minor, int patch, int build)
    {
        Assert.True(AppUpdateService.TryParse(text, out var version, out var devBuild));
        Assert.Equal(new Version(major, minor, patch), version);
        Assert.Equal(build, devBuild);
    }

    [Theory]
    // Stable releases: only a higher version counts, a dev build already follows its release.
    [InlineData("1.3.33", 0, "1.3.32", true)]
    [InlineData("1.3.32", 0, "1.3.32", false)]
    [InlineData("1.3.32", 0, "1.3.32-dev.4", false)]
    [InlineData("1.3.33", 0, "1.3.32-dev.40", true)]
    // Dev builds: a later build of the same version, or of a higher one.
    [InlineData("1.3.32", 5, "1.3.32-dev.4", true)]
    [InlineData("1.3.32", 4, "1.3.32-dev.4", false)]
    [InlineData("1.3.32", 1, "1.3.32", true)]
    [InlineData("1.3.32", 9, "1.3.33", false)]
    public void ComparesDevBuildsWithinAVersion(string release, int devBuild, string current, bool newer) =>
        Assert.Equal(newer, AppUpdateService.IsNewer(Version.Parse(release), devBuild, current));

    [Theory]
    [InlineData(null, UpdateChannel.StableIL)]
    [InlineData("Stable", UpdateChannel.StableIL)]
    [InlineData("Dev", UpdateChannel.StableIL)]
    [InlineData("StableIL", UpdateChannel.StableIL)]
    [InlineData("StableOfficial", UpdateChannel.StableOfficial)]
    public void DefaultsAndMigratesOldChannelsToIl(string? saved, UpdateChannel expected) =>
        Assert.Equal(expected, AppUpdateService.ParseChannel(saved));

    [Fact]
    public void SourceChoiceIsSaved()
    {
        var original = AppSettings.Get("updateChannel");
        try
        {
            AppUpdateService.Channel = UpdateChannel.StableOfficial;
            Assert.Equal(UpdateChannel.StableOfficial, AppUpdateService.Channel);
            Assert.Equal("StableOfficial", AppSettings.GetString("updateChannel"));
            AppUpdateService.Channel = UpdateChannel.StableIL;
            Assert.Equal(UpdateChannel.StableIL, AppUpdateService.Channel);
        }
        finally { AppSettings.Set("updateChannel", original); }
    }

    [Fact]
    public async Task IlFeedSelectsHighestStableIlTagAcrossPages()
    {
        var firstPage = Enumerable.Repeat(new { tag_name = "v99.0.0", draft = false, prerelease = false }, 97)
            .Concat([
                new { tag_name = "il-v1.15.82", draft = false, prerelease = false },
                new { tag_name = "il-v9.0.0", draft = false, prerelease = true },
                new { tag_name = "il-v8.0.0", draft = true, prerelease = false },
            ]).ToArray();
        var secondPage = new[] {
            new { tag_name = "il-v1.15.90", draft = false, prerelease = false },
            new { tag_name = "il-v10.0.0-rc.1", draft = false, prerelease = false },
        };
        var handler = new FeedHandler(JsonSerializer.Serialize(firstPage), JsonSerializer.Serialize(secondPage));
        using var http = new HttpClient(handler);

        using var result = await ReleaseFeed.GetIlReleaseAsync(http, CancellationToken.None);

        Assert.NotNull(result);
        Assert.Equal("il-v1.15.90", result.RootElement.GetProperty("tag_name").GetString());
        Assert.Equal(2, handler.RequestCount);
    }

    [Fact]
    public async Task IlFeedReportsHttpFailures()
    {
        using var http = new HttpClient(new FeedHandler(HttpStatusCode.Forbidden));
        await Assert.ThrowsAsync<HttpRequestException>(() => ReleaseFeed.GetIlReleaseAsync(http, CancellationToken.None));
    }

    [Fact]
    public async Task IlFeedReturnsNoReleaseWhenNoStableIlTagExists()
    {
        using var http = new HttpClient(new FeedHandler("""[{"tag_name":"v1.0.0","draft":false,"prerelease":false}]"""));
        Assert.Null(await ReleaseFeed.GetIlReleaseAsync(http, CancellationToken.None));
    }

    [Fact]
    public void SettingsExposeOnlyBothStableSources()
    {
        var options = new AppUpdateViewModel().Channels;
        Assert.Equal([UpdateChannel.StableIL, UpdateChannel.StableOfficial], options.Select(option => option.Channel));
    }

    [Theory]
    [InlineData("ru")]
    [InlineData("en")]
    [InlineData("de")]
    [InlineData("es")]
    [InlineData("fr")]
    [InlineData("it")]
    [InlineData("ja")]
    [InlineData("ko")]
    [InlineData("pt")]
    [InlineData("zh-Hans")]
    public void SettingsLinksFollowUpdateChannel(string language)
    {
        var originalStore = AppServices.Store;
        var previousCulture = CultureInfo.CurrentUICulture;
        var previousStoreStatus = AppUpdateService.UpdatedByStore;
        var store = new MemoryKeyValueStore();
        AppServices.Register([], store);
        AppSettings.Reload();
        AppUpdateService.UpdatedByStore = true;
        try
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(language);
            var update = new AppUpdateViewModel();
            var settings = new SettingsViewModel(new CardLibrary(store), new DictionaryLibrary(store), update);
            var linkChanges = 0;
            settings.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(settings.SocialLinks)) linkChanges++; };
            var fork = Assert.Single(settings.SocialLinks);
            Assert.Equal(SettingsViewModel.IlRepositoryUrl, fork.Url);
            Assert.Equal("ilFork", fork.IconKey);
            Assert.Equal(Strings.Settings_IlFork, fork.Name);

            update.Channel = update.Channels.Single(c => c.Channel == UpdateChannel.StableOfficial);
            Assert.DoesNotContain(settings.SocialLinks, link => link.Name is "Boosty" or "Patreon");
            var reloaded = new SettingsViewModel(new CardLibrary(store), new DictionaryLibrary(store), new AppUpdateViewModel());
            Assert.Equal(SettingsViewModel.IlRepositoryUrl, reloaded.SocialLinks[^1].Url);
            Assert.True(reloaded.SocialLinks.Count > 1);
            AppUpdateService.UpdatedByStore = false;
            var links = settings.SocialLinks;
            Assert.Equal(SettingsViewModel.WebsiteUrl, links[0].Url);
            Assert.Equal(SettingsViewModel.IlRepositoryUrl, links[^1].Url);
            Assert.Equal("ilFork", links[^1].IconKey);
            var authorLinks = links.Skip(1).SkipLast(1).Select(link => link.Name).ToArray();
            if (language == "ru")
                Assert.Equal(OperatingSystem.IsIOS() ? ["Telegram", "MAX"] : ["Boosty", "Telegram", "MAX"], authorLinks);
            else
                Assert.Equal(OperatingSystem.IsIOS() ? ["Discord"] : ["Patreon", "Discord"], authorLinks);

            AppUpdateService.UpdatedByStore = true;
            update.Channel = update.Channels.Single(c => c.Channel == UpdateChannel.StableIL);
            Assert.Equal(SettingsViewModel.IlRepositoryUrl, Assert.Single(settings.SocialLinks).Url);
            Assert.Equal(2, linkChanges);
        }
        finally
        {
            AppUpdateService.UpdatedByStore = previousStoreStatus;
            CultureInfo.CurrentUICulture = previousCulture;
            AppServices.Register([], originalStore);
            AppSettings.Reload();
        }
    }

    [Fact]
    public void OfficialReleaseKeepsOfficialInstaller()
    {
        using var doc = JsonDocument.Parse("""
            {"tag_name":"v1.15.82","name":"Official","html_url":"https://github.com/m0n5ter/ChameLab/releases/tag/v1.15.82","assets":[
              {"name":"chamelab-1.15.82-win-x64.exe","browser_download_url":"https://github.com/m0n5ter/ChameLab/releases/download/v1.15.82/chamelab-1.15.82-win-x64.exe","size":10,"digest":"sha256:aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa"}
            ]}
            """);
        var release = AppUpdateService.ReadRelease(doc.RootElement, UpdateChannel.StableOfficial);
        Assert.Equal(new Version(1, 15, 82), release.Version);
        Assert.NotNull(AppInstallerDownload.Select(release, "win-x64", ".exe"));
        Assert.Empty(AppInstallerDownload.ReadAssets(doc.RootElement, AppUpdateService.IlRepository));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task UpdateButtonUsesInstallerWithoutOpeningReleasePage(bool installed)
    {
        var oldUpdate = DesktopInstallation.UpdateAsync;
        var oldInstaller = DesktopInstallation.OpenUpdateInstallerAsync;
        var called = "";
        var release = new AppRelease(new Version(1, 15, 82), 0, "il-v1.15.82", "", "", "");
        var pending = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        try
        {
            DesktopInstallation.UpdateAsync = installed ? _ => { called = "installed"; return pending.Task; } : null;
            DesktopInstallation.OpenUpdateInstallerAsync = _ => { called = "portable"; return pending.Task; };
            var vm = new AppUpdateViewModel();

            var opening = vm.OpenDownloadAsync(release);
            Assert.Equal(installed ? "installed" : "portable", called);
            Assert.Equal(Strings.Setup_Downloading, vm.Message);
            pending.SetResult();
            await opening;
            Assert.Equal(string.Format(Strings.Update_AppAvailable, release.Tag), vm.Message);
        }
        finally
        {
            DesktopInstallation.UpdateAsync = oldUpdate;
            DesktopInstallation.OpenUpdateInstallerAsync = oldInstaller;
        }
    }

    [Fact]
    public async Task InstallerDownloadFailureIsReportedWithoutBrowserFallback()
    {
        var oldUpdate = DesktopInstallation.UpdateAsync;
        var oldInstaller = DesktopInstallation.OpenUpdateInstallerAsync;
        try
        {
            DesktopInstallation.UpdateAsync = null;
            DesktopInstallation.OpenUpdateInstallerAsync = _ => Task.FromException(new InvalidOperationException("download failed"));
            var vm = new AppUpdateViewModel();
            await vm.OpenDownloadAsync(new AppRelease(new Version(1, 15, 82), 0, "il-v1.15.82", "", "", ""));
            Assert.Equal(string.Format(Strings.Setup_Failed, "download failed"), vm.Message);
        }
        finally
        {
            DesktopInstallation.UpdateAsync = oldUpdate;
            DesktopInstallation.OpenUpdateInstallerAsync = oldInstaller;
        }
    }

    [Fact]
    public void IlReleaseSelectsOnlyVerifiedIlInstaller()
    {
        using var doc = JsonDocument.Parse("""
            {"tag_name":"il-v1.15.82","name":"IL","html_url":"https://github.com/uwufox/ChameLab-IL/releases/tag/il-v1.15.82","assets":[
              {"name":"chamelab-1.15.82-win-x64.exe","browser_download_url":"https://github.com/uwufox/ChameLab-IL/releases/download/il-v1.15.82/chamelab-1.15.82-win-x64.exe","size":10,"digest":"sha256:aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa"},
              {"name":"chamelab-1.15.82-linux-x64.deb","browser_download_url":"https://github.com/m0n5ter/ChameLab/releases/download/v1.15.82/chamelab-1.15.82-linux-x64.deb","size":10,"digest":"sha256:aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa"}
            ]}
            """);
        var release = AppUpdateService.ReadRelease(doc.RootElement, UpdateChannel.StableIL);
        Assert.Equal(new Version(1, 15, 82), release.Version);
        Assert.Single(release.Installers);
        Assert.NotNull(AppInstallerDownload.Select(release, "win-x64", ".exe"));
        Assert.Null(AppInstallerDownload.Select(release, "linux-x64", ".deb"));
        Assert.Null(AppInstallerDownload.Select(release, "osx-arm64", ".pkg"));
        Assert.DoesNotContain(AppInstallerDownload.ReadAssets(doc.RootElement, FirmwareUpdateService.Repository),
            a => a.Url.Host == "github.com" && a.Url.AbsolutePath.StartsWith("/uwufox/", StringComparison.Ordinal));
    }

    private sealed class FeedHandler : HttpMessageHandler
    {
        private readonly string[] _pages;
        private readonly HttpStatusCode _status;
        public int RequestCount { get; private set; }

        public FeedHandler(params string[] pages) { _pages = pages; _status = HttpStatusCode.OK; }
        public FeedHandler(HttpStatusCode status) { _pages = []; _status = status; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Assert.Equal($"https://api.github.com/repos/uwufox/ChameLab-IL/releases?per_page=100&page={RequestCount + 1}",
                request.RequestUri?.AbsoluteUri);
            var body = _status == HttpStatusCode.OK ? _pages[RequestCount] : "";
            RequestCount++;
            return Task.FromResult(new HttpResponseMessage(_status) { Content = new StringContent(body, Encoding.UTF8, "application/json") });
        }
    }
}
