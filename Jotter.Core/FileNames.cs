namespace Jotter.Core;

/// <summary>How the file system compares names: Windows ignores case, Linux does not.</summary>
public static class FileNames
{
    public static StringComparison Comparison { get; } = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
    public static StringComparer Comparer { get; } = StringComparer.FromComparison(Comparison);

    public static bool Same(string a, string b) => string.Equals(a, b, Comparison);
}
