using System.Text.RegularExpressions;

namespace Jotter.Tests;

/// <summary>Every theme brush the UI refers to must exist in both the light and the dark theme.</summary>
public class ThemeResourceTests
{
    static string AppDir()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d != null && !Directory.Exists(Path.Combine(d.FullName, "Jotter.App"))) d = d.Parent;
        return Path.Combine(d!.FullName, "Jotter.App");
    }

    static HashSet<string> Keys(string file) =>
        Regex.Matches(File.ReadAllText(file), "x:Key=\"([^\"]+)\"").Select(m => m.Groups[1].Value).ToHashSet();

    [Fact]
    public void LightAndDarkDefineTheSameKeys()
    {
        var dir = Path.Combine(AppDir(), "Themes");
        Assert.True(Keys(Path.Combine(dir, "Light.xaml")).SetEquals(Keys(Path.Combine(dir, "Dark.xaml"))));
    }

    [Fact]
    public void EveryReferencedBrushExistsInTheThemes()
    {
        var app = AppDir();
        var theme = Keys(Path.Combine(app, "Themes", "Dark.xaml"));
        var local = new HashSet<string>();
        var used = new HashSet<string>();
        foreach (var f in Directory.GetFiles(app, "*.xaml", SearchOption.AllDirectories).Where(f => !f.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar) && !f.Contains(Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar)))
        {
            var text = File.ReadAllText(f);
            foreach (var k in Keys(f)) local.Add(k);
            foreach (Match m in Regex.Matches(text, @"\{(?:Dynamic|Static)Resource\s+([A-Za-z0-9_]+)\}")) used.Add(m.Groups[1].Value);
        }
        foreach (var f in Directory.GetFiles(app, "*.cs", SearchOption.AllDirectories).Where(f => !f.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar)))
            foreach (Match m in Regex.Matches(File.ReadAllText(f), @"(?:FindResource|Res)\(""([A-Za-z0-9_]+)""\)")) used.Add(m.Groups[1].Value);
        var missing = used.Where(k => !theme.Contains(k) && !local.Contains(k)).OrderBy(k => k).ToList();
        Assert.True(missing.Count == 0, "Undefined resources: " + string.Join(", ", missing));
    }
}
