using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

/// <summary>
/// Reads the test cases under testdata/shared, which the Android tests (SharedCases.kt) run against the Kotlin port as well:
/// both apps must give the same answers. See testdata/shared/README.md.
/// </summary>
static class SharedCases
{
    public static readonly string Folder = Find();

    static string Find()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
        {
            var p = Path.Combine(d.FullName, "testdata", "shared");
            if (Directory.Exists(p)) return p;
        }
        throw new DirectoryNotFoundException("testdata/shared not found above " + AppContext.BaseDirectory);
    }

    static readonly Dictionary<string, JsonObject> Files = new();

    public static JsonObject Load(string name)
    {
        lock (Files)
        {
            if (!Files.TryGetValue(name, out var o)) Files[name] = o = JsonNode.Parse(System.IO.File.ReadAllText(Path.Combine(Folder, name)))!.AsObject();
            return o;
        }
    }

    /// <summary>The cases of one section, for a theory: section, index and a label that names the case in the test list.</summary>
    public static TheoryData<string, int, string> Of(string file, params string[] sections)
    {
        var data = new TheoryData<string, int, string>();
        foreach (var s in sections)
        {
            var list = Load(file)[s]!.AsArray();
            for (var i = 0; i < list.Count; i++) data.Add(s, i, Label(list[i]!));
        }
        return data;
    }

    static string Label(JsonNode c)
    {
        if (c is JsonObject o)
            foreach (var key in new[] { "case", "name", "old", "title", "id", "audio" })
                if (o[key] is JsonValue v && v.TryGetValue<string>(out var s)) return s;
        return c.ToJsonString();
    }

    public static JsonObject Case(string file, string section, int index) => Load(file)[section]![index]!.AsObject();

    /// <summary>The expected value of a case; a case without one fails and shows what it got, to fill it in.</summary>
    public static JsonNode? Expect(JsonObject c, object? actual)
    {
        if (!c.ContainsKey("expect")) Assert.Fail("No expected value. This implementation gives: " + JsonSerializer.Serialize(actual));
        return c["expect"];
    }

    public static DateTime Time(JsonNode? n) => DateTime.ParseExact(n!.GetValue<string>(), "yyyy-MM-dd'T'HH:mm", CultureInfo.InvariantCulture);
    public static string? Str(JsonNode? n) => n?.GetValue<string>();
    public static List<string> Strings(JsonNode? n) => n!.AsArray().Select(x => x!.GetValue<string>()).ToList();

    /// <summary>A run-length signal: parts of [level, windows] or {"pattern": [[level, windows], ...], "windows": n}, then "set", then "scale".</summary>
    public static List<float> Signal(JsonNode? n)
    {
        var o = n!.AsObject();
        var w = new List<float>();
        foreach (var part in o["parts"]!.AsArray())
        {
            if (part is JsonArray run) { w.AddRange(Enumerable.Repeat((float)run[0]!.GetValue<double>(), run[1]!.GetValue<int>())); continue; }
            var pattern = part!["pattern"]!.AsArray().SelectMany(r => Enumerable.Repeat((float)r![0]!.GetValue<double>(), r[1]!.GetValue<int>())).ToList();
            var count = part["windows"]!.GetValue<int>();
            for (var i = 0; i < count; i++) w.Add(pattern[i % pattern.Count]);
        }
        if (o["set"] is JsonArray sets)
            foreach (var s in sets)
            {
                var at = s![0]!.GetValue<int>();
                var values = s[1]!.AsArray();
                var start = at < 0 ? w.Count + at : at;
                for (var i = 0; i < values.Count; i++) w[start + i] = (float)values[i]!.GetValue<double>();
            }
        if (o["scale"] is JsonNode scale)
        {
            var f = (float)scale.GetValue<double>();
            for (var i = 0; i < w.Count; i++) w[i] *= f;
        }
        return w;
    }

    /// <summary>Gains as run-length pairs [gain, windows] with the gain rounded to 6 places, as the expected values hold them.</summary>
    public static List<object[]> Runs(float[] gains)
    {
        var runs = new List<object[]>();
        foreach (var g in gains)
        {
            var r = Math.Round((double)g, 6);
            if (runs.Count > 0 && (double)runs[^1][0] == r) runs[^1][1] = (int)runs[^1][1] + 1;
            else runs.Add([r, 1]);
        }
        return runs;
    }

    public static void Near(double expected, double actual, double tolerance, string what) =>
        Assert.True(Math.Abs(expected - actual) <= tolerance, $"{what}: expected {expected.ToString(CultureInfo.InvariantCulture)}, got {actual.ToString("R", CultureInfo.InvariantCulture)}");
}
