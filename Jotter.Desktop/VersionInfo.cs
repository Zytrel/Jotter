using System.Reflection;

namespace Jotter.Desktop;

/// <summary>Version, commit and build type of the running app, for the settings window and the log.</summary>
public static class VersionInfo
{
    /// <summary>For example "1.0.0 (a1b2c3d, Release)".</summary>
    public static string Text => Format(
        typeof(VersionInfo).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion,
#if DEBUG
        "Debug"
#else
        "Release"
#endif
    );

    /// <summary>Plain version for the update check, for example "1.0.0-Alpha3" (without the commit).</summary>
    public static string Current
    {
        get
        {
            var v = typeof(VersionInfo).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "";
            var plus = v.IndexOf('+');
            return plus < 0 ? v : v[..plus];
        }
    }

    /// <summary>True in the Debug build, which never installs updates (the installer puts the Release build in Program Files).</summary>
    public const bool IsDebug =
#if DEBUG
        true;
#else
        false;
#endif

    /// <summary>Informational version is "1.0.0+commithash" when built from a git checkout.</summary>
    public static string Format(string? informational, string buildType)
    {
        if (string.IsNullOrWhiteSpace(informational)) return $"unknown ({buildType})";
        var plus = informational.IndexOf('+');
        var version = plus < 0 ? informational : informational[..plus];
        var commit = plus < 0 ? "" : informational[(plus + 1)..];
        if (commit.Length > 7) commit = commit[..7];
        return commit.Length == 0 ? $"{version} ({buildType})" : $"{version} ({commit}, {buildType})";
    }
}
