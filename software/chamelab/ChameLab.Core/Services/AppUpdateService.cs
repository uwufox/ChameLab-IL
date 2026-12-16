using System;
using System.Reflection;
using System.Collections.Generic;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using ChameLab.Localization;

namespace ChameLab.Services;

/// <summary>Which releases the app offers to update to.</summary>
public enum UpdateChannel
{
    /// <summary>Stable releases of the IL fork.</summary>
    StableIL,
    /// <summary>Stable releases of the original project.</summary>
    StableOfficial,
}

/// <summary>
/// A ChameLab release on GitHub. <paramref name="DevBuild"/> is the N of a <c>1.0.7-dev.N</c> build
/// (commits after v1.0.7), 0 for a tagged release; <paramref name="Tag"/> is the version as shown.
/// </summary>
public sealed record AppRelease(Version Version, int DevBuild, string Tag, string Name, string Notes, string PageUrl)
{
    public bool IsDevelopment => DevBuild > 0;
    public IReadOnlyList<AppInstallerAsset> Installers { get; init; } = [];
}

/// <summary>
/// Checks the selected repository's stable releases for a newer version of the app.
/// </summary>
public static partial class AppUpdateService
{
    private const string ChannelSetting = "updateChannel";
    public const string IlRepository = "uwufox/ChameLab-IL";

    /// <summary><c>v1.0.7</c>, <c>1.0.7-dev.3</c>, <c>1.0</c>: the numeric part and the dev build number, any other suffix is ignored.</summary>
    [GeneratedRegex(@"^(?:il-)?v?(\d+)\.(\d+)(?:\.(\d+))?(?:-dev\.(\d+))?(?:[-+]\S*)?$")]
    private static partial Regex VersionPattern();

    /// <summary>The version in the dev release's name, <c>ChameLab v1.0.7-dev.3 (development)</c>.</summary>
    [GeneratedRegex(@"\bv?(\d+\.\d+(?:\.\d+)?(?:-dev\.\d+)?)\b")]
    private static partial Regex VersionInText();

    private static Assembly VersionAssembly => Assembly.GetEntryAssembly() ?? Assembly.GetExecutingAssembly();

    /// <summary>The running app's version, from the assembly's informational version (no build metadata).</summary>
    public static string CurrentVersion { get; } =
        VersionAssembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion?.Split('+')[0]
        ?? VersionAssembly.GetName().Version?.ToString()
        ?? "dev";

    /// <summary>
    /// The web app is redeployed with every release, so only installed apps need checking.
    /// A local build (0.0.0-local) or one from an untagged repo (0.0.0-dev.N) has nothing to compare.
    /// </summary>
    public static bool IsSupported =>
        !OperatingSystem.IsBrowser() && !UpdatedByStore
        && TryParse(CurrentVersion, out var current, out _) && current > new Version(0, 0, 0);

    /// <summary>
    /// Set by the platform head when an app store installed the app and keeps it up to date
    /// (Google Play): store policies forbid pointing users to updates from elsewhere.
    /// </summary>
    public static bool UpdatedByStore { get; set; }

    /// <summary>The saved source; older channel settings default to the IL fork.</summary>
    public static UpdateChannel Channel
    {
        get => ParseChannel(AppSettings.GetString(ChannelSetting));
        set => AppSettings.Set(ChannelSetting, value.ToString());
    }

    internal static UpdateChannel ParseChannel(string? value) =>
        value == nameof(UpdateChannel.StableOfficial) ? UpdateChannel.StableOfficial : UpdateChannel.StableIL;

    /// <summary>The newest stable release from the selected repository.</summary>
    public static async Task<AppRelease> GetLatestAsync(UpdateChannel channel, CancellationToken ct = default)
    {
        using var doc = channel switch
        {
            UpdateChannel.StableIL => await ReleaseFeed.GetIlReleaseAsync(ct),
            UpdateChannel.StableOfficial => await ReleaseFeed.GetReleaseAsync("latest", ct),
            _ => throw new ArgumentOutOfRangeException(nameof(channel)),
        };
        if (doc is null) throw new InvalidOperationException(Strings.Update_NoRelease);
        return ReadRelease(doc.RootElement, channel);
    }

    /// <summary>
    /// Whether <paramref name="release"/> is newer than the running app: a higher version, or a
    /// later dev build of the same one. A dev build comes after the release it counts from.
    /// </summary>
    public static bool IsNewer(AppRelease release) => IsNewer(release.Version, release.DevBuild, CurrentVersion);

    /// <summary>Compares installed/downloaded versions with the same ordering as update checks.</summary>
    public static int? CompareVersions(string left, string right) =>
        TryParse(left, out var a, out var aBuild) && TryParse(right, out var b, out var bBuild)
            ? Compare(a, aBuild, b, bBuild) : null;

    internal static bool IsNewer(Version version, int devBuild, string current) =>
        TryParse(current, out var currentVersion, out var currentBuild)
        && Compare(version, devBuild, currentVersion, currentBuild) > 0;

    /// <summary>Reads a release and its version from the tag or release name.</summary>
    internal static AppRelease ReadRelease(JsonElement root, UpdateChannel channel)
    {
        var repository = channel switch
        {
            UpdateChannel.StableIL => IlRepository,
            UpdateChannel.StableOfficial => FirmwareUpdateService.Repository,
            _ => throw new ArgumentOutOfRangeException(nameof(channel)),
        };

        var tag = root.GetProperty("tag_name").GetString() ?? "";
        var name = root.TryGetProperty("name", out var n) && n.GetString() is { Length: > 0 } text ? text : tag;
        if (channel == UpdateChannel.StableIL && !TryParseIlTag(tag, out _))
            throw new InvalidOperationException(string.Format(Strings.Update_ReleaseNoVersion, tag));
        var shown = TryParse(tag, out _, out _) ? tag : VersionInText().Match(name) is { Success: true } m ? "v" + m.Groups[1].Value : tag;
        if (!TryParse(shown, out var version, out var build))
            throw new InvalidOperationException(string.Format(Strings.Update_ReleaseNoVersion, tag));

        return new AppRelease(
            version, build, shown, name,
            root.TryGetProperty("body", out var b) ? b.GetString() ?? "" : "",
            root.GetProperty("html_url").GetString() ?? $"https://github.com/{repository}/releases")
        { Installers = AppInstallerDownload.ReadAssets(root, repository) };
    }

    internal static bool TryParseIlTag(string tag, out Version version)
    {
        version = new Version();
        if (!tag.StartsWith("il-v", StringComparison.Ordinal)
            || !Version.TryParse(tag[4..], out var parsed) || parsed.Build < 0 || parsed.Revision >= 0)
            return false;
        version = parsed;
        return true;
    }

    private static int Compare(Version a, int aBuild, Version b, int bBuild) =>
        a != b ? a.CompareTo(b) : aBuild.CompareTo(bBuild);

    internal static bool TryParse(string text, out Version version, out int devBuild)
    {
        var m = VersionPattern().Match(text.Trim());
        version = m.Success
            ? new Version(int.Parse(m.Groups[1].Value), int.Parse(m.Groups[2].Value),
                m.Groups[3].Success ? int.Parse(m.Groups[3].Value) : 0)
            : new Version();
        devBuild = m.Success && m.Groups[4].Success ? int.Parse(m.Groups[4].Value) : 0;
        return m.Success;
    }
}
