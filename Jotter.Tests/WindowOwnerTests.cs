using System.Text.RegularExpressions;

namespace Jotter.Tests;

/// <summary>Dialogs get their owner through WindowOwner.OwnedBy: setting Owner directly crashes when that window was closed meanwhile.</summary>
public class WindowOwnerTests
{
    [Fact]
    public void OwnerIsOnlySetByTheHelper()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d != null && !Directory.Exists(Path.Combine(d.FullName, "Jotter.App"))) d = d.Parent;
        var app = Path.Combine(d!.FullName, "Jotter.App");
        var direct = Directory.EnumerateFiles(app, "*.cs", SearchOption.AllDirectories)
            .Where(f => Path.GetFileName(f) != "WindowOwner.cs" && !Path.GetRelativePath(app, f).StartsWith("obj"))
            .SelectMany(f => File.ReadLines(f).Where(l => Regex.IsMatch(l, @"\bOwner\s*=(?![=>])")).Select(l => Path.GetFileName(f) + ": " + l.Trim()));
        Assert.Empty(direct);
    }
}
