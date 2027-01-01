using System.Globalization;
using System.Text.Json.Nodes;
using Jotter.Core;
using static SharedCases;

/// <summary>Names, note ids and the audio rules, from testdata/shared (the Android tests run the same cases).</summary>
public class SharedCoreTests
{
    public static TheoryData<string, int, string> Naming => Of("note-naming.json",
        "isAlreadyNamed", "timeFromFileName", "build", "nextCounter", "renamedFor", "recordingKey", "titleOf", "sanitizeTitle");

    [Theory, MemberData(nameof(Naming))]
    public void Note_naming(string section, int index, string label)
    {
        _ = label;
        var c = Case("note-naming.json", section, index);
        switch (section)
        {
            case "isAlreadyNamed":
            {
                var actual = NoteNaming.IsAlreadyNamed(Str(c["name"])!);
                Assert.Equal(Expect(c, actual)!.GetValue<bool>(), actual);
                break;
            }
            case "timeFromFileName":
            {
                var actual = NoteNaming.TimeFromFileName(Str(c["name"])!)?.ToString("yyyy-MM-dd'T'HH:mm");
                Assert.Equal(Str(Expect(c, actual)), actual);
                break;
            }
            case "build":
            {
                var actual = NoteNaming.Build(Time(c["time"]), c["counter"]!.GetValue<int>(), Str(c["title"])!);
                Assert.Equal(Str(Expect(c, actual)), actual);
                break;
            }
            case "nextCounter":
            {
                var actual = NoteNaming.NextCounter(Time(c["time"]), Strings(c["existing"]));
                Assert.Equal(Expect(c, actual)!.GetValue<int>(), actual);
                break;
            }
            case "renamedFor":
            {
                var fallback = Time(c["fallback"]);
                var actual = NoteNaming.RenamedFor(Str(c["old"])!, Str(c["title"])!, Strings(c["others"]), fallback, fallback);
                Assert.Equal(Str(Expect(c, actual)), actual);
                break;
            }
            case "recordingKey":
            {
                var actual = NoteNaming.RecordingKey(Str(c["name"])!);
                Assert.Equal(Str(Expect(c, actual)), actual);
                break;
            }
            case "titleOf":
            {
                var actual = NoteNaming.TitleOf(Str(c["name"])!);
                Assert.Equal(Str(Expect(c, actual)), actual);
                break;
            }
            case "sanitizeTitle":
            {
                var actual = NoteNaming.SanitizeTitle(Str(c["title"])!);
                Assert.Equal(Str(Expect(c, actual)), actual);
                break;
            }
            default: Assert.Fail("Unknown section " + section); break;
        }
    }

    public static TheoryData<string, int, string> Ids => Of("note-ids.json", "settle", "valid", "freeName", "transcriptName", "isTranscript");

    static readonly DateTime T0 = new(2026, 12, 21, 5, 3, 0, DateTimeKind.Utc);

    [Fact]
    public void Cloud_failure()
    {
        foreach (var c in SharedCases.Load("cloud-failure.json")["status"]!.AsArray())
        {
            Assert.Equal((string?)c!["expect"], CloudFailures.OfStatus((int)c["status"]!, (string)c["body"]!).ToString());
            Assert.Equal((bool?)c["noGeminiCredit"] ?? false, CloudFailures.NoGeminiCredit($"Gemini API returned {c["status"]}: {c["body"]}"));
        }
    }

    [Fact]
    public void Cloud_use()
    {
        foreach (var c in SharedCases.Load("cloud-use.json")["goesOnline"]!.AsArray())
            Assert.True((bool)c!["expect"]! == CloudUse.GoesOnline((bool)c["online"]!, (bool)c["longOnly"]!, (double?)c["seconds"] is { } s ? TimeSpan.FromSeconds(s) : null), c.ToJsonString());
    }

    [Fact]
    public void Transcript_source()
    {
        var all = SharedCases.Load("transcript-source.json");
        foreach (var c in all["property"]!.AsArray())
            Assert.Equal((string?)c!["expected"], TranscriptSource.FromProperty((string?)c["value"], (string)c["md5"]!)?.Encode());
        foreach (var c in all["details"]!.AsArray())
            Assert.Equal((string?)c!["expected"], TranscriptSource.Decode((string)c["source"]!)!.Details);
        foreach (var c in all["toProperty"]!.AsArray())
            Assert.Equal((string?)c!["expected"], TranscriptSource.ToProperty((string)c["md5"]!, TranscriptSource.Decode((string)c["source"]!)!));
        foreach (var c in all["stamp"]!.AsArray())
            Assert.Equal((string?)c!["expected"], TranscriptSource.NoteStamp((string)c["name"]!));
        foreach (var c in all["titleKey"]!.AsArray())
            Assert.Equal((string?)c!["expected"], TranscriptSource.TitleKey((string)c["name"]!));
        foreach (var c in all["decide"]!.AsArray())
            Assert.Equal((string?)c!["expected"], TranscriptSource.Decide(TranscriptSource.Decode((string?)c["local"]),
                c["dirty"]!.GetValue<bool>(), TranscriptSource.Decode((string?)c["remote"])).ToString());
    }

    [Fact]
    public void Update_rules()
    {
        var all = SharedCases.Load("updates.json");
        foreach (var c in all["compare"]!.AsArray())
        {
            var a = AppVersion.TryParse((string)c!["a"]!);
            Assert.Equal((int?)c["expect"], a == null ? null : Math.Sign(a.CompareTo(AppVersion.TryParse((string)c["b"]!))));
        }
        foreach (var c in all["channel"]!.AsArray())
            Assert.Equal((string)c!["expect"]!, ReleaseChannels.Of(AppVersion.TryParse((string)c["tag"]!)!, (bool)c["prerelease"]!).ToString().ToLowerInvariant());
        foreach (var c in all["pick"]!.AsArray())
        {
            var releases = new JsonArray(c!["releases"]!.AsArray().Select(r => (JsonNode)new JsonObject
            {
                ["tag_name"] = (string)r![0]!, ["prerelease"] = (bool)r[1]!,
                ["assets"] = new JsonArray(r[2]!.AsArray().Select(f => (JsonNode)new JsonObject { ["name"] = (string)f! }).ToArray()),
            }).ToArray());
            var found = UpdateChecker.Pick(releases.ToJsonString(), (string)c["current"]!, (string)c["channel"]!);
            Assert.Equal(c["windows"] is { } w ? Strings(w) : null, found == null ? null : new List<string> { found.Tag, found.AssetName });
        }
    }

    [Fact]
    public void Annotation_rules()
    {
        foreach (var c in SharedCases.Load("annotations.json")["strip"]!.AsArray())
            Assert.Equal((string?)c!["expect"], Annotations.Strip((string)c["text"]!));
    }

    [Fact]
    public void Unclear_passages()
    {
        foreach (var c in SharedCases.Load("annotations.json")["unclear"]!.AsArray())
        {
            var text = (string)c!["text"]!;
            var found = UnclearPassages.Find(text);
            Assert.Equal(c["passages"]!.AsArray().Select(p => ((string)p!["passage"]!, (string)p["keep"]!)),
                found.Select(p => (text.Substring(p.Start, p.Length), p.Keep)));
            foreach (var p in Enumerable.Reverse(found)) text = text[..p.Start] + p.Keep + text[p.End..];
            Assert.Equal((string)c["accepted"]!, text);
        }
    }

    [Fact]
    public void Title_rules()
    {
        var all = SharedCases.Load("titles.json");
        foreach (var c in all["clean"]!.AsArray())
            Assert.Equal((string?)c!["expect"], TextTasks.CleanTitle((string)c["raw"]!));
        foreach (var c in all["usable"]!.AsArray())
            Assert.True(c!["expect"]!.GetValue<bool>() == TextTasks.IsUsableTitle((string)c["title"]!, (string)c["transcript"]!), (string)c["case"]!);
    }

    [Fact]
    public void Recorded_date()
    {
        var all = SharedCases.Load("recorded-date.json");
        DateTime? At(JsonNode? n) => n == null ? null : Time(n);
        foreach (var c in all["decode"]!.AsArray())
            Assert.Equal(((string?)c!["value"], (string?)c["expected"]), ((string?)c["value"], RecordedDate.Decode((string?)c["value"]) is { } t ? RecordedDate.Encode(t) : null));
        foreach (var c in all["toFix"]!.AsArray())
            Assert.Equal(((string)c!["case"]!, (string?)c["expected"]), ((string)c["case"]!, RecordedDate.ToFix((string)c["file"]!, At(c["changed"]), Time(c["latest"]))));
        foreach (var c in all["age"]!.AsArray())
            Assert.Equal(((string)c!["case"]!, Time(c["expected"])), ((string)c["case"]!, OldRecordings.RecordedAt((string)c["name"]!, Time(c["fileTime"]), At(c["stored"]))));
    }

    [Fact]
    public void Stars_rules()
    {
        var all = SharedCases.Load("stars.json");
        foreach (var c in all["decode"]!.AsArray())
            Assert.Equal((string?)c!["expected"], Star.Decode((string?)c["value"])?.Encode());
        foreach (var c in all["decide"]!.AsArray())
            Assert.Equal((string?)c!["expected"], Star.Decide(Star.Decode((string?)c["local"]), Star.Decode((string?)c["remote"])).ToString());
    }

    [Fact]
    public void Note_info()
    {
        var all = SharedCases.Load("note-info.json");
        static CultureInfo Culture(System.Text.Json.Nodes.JsonNode c) => CultureInfo.GetCultureInfo(c["german"]!.GetValue<bool>() ? "de-DE" : "en-US");
        foreach (var c in all["formatName"]!.AsArray())
            Assert.Equal((string?)c!["expected"], NoteInfo.FormatName((string)c["extension"]!, (string?)c["codec"]));
        foreach (var c in all["size"]!.AsArray())
            Assert.Equal((string?)c!["expected"], NoteInfo.Size(c["bytes"]!.GetValue<long>(), Culture(c)));
        foreach (var c in all["averageBitrate"]!.AsArray())
        {
            var rate = NoteInfo.AverageBitrate(c!["bytes"]!.GetValue<long>(), c["durationMs"]!.GetValue<long>());
            Assert.Equal((string?)c["expected"], rate is { } r ? NoteInfo.Bitrate(r) : null);
        }
        foreach (var c in all["sampleRate"]!.AsArray())
            Assert.Equal((string?)c!["expected"], NoteInfo.SampleRate(c["hertz"]!.GetValue<int>(), Culture(c)));
        foreach (var c in all["channels"]!.AsArray())
            Assert.Equal((string?)c!["expected"], NoteInfo.Channels(c["count"]!.GetValue<int>()));
    }

    [Theory, MemberData(nameof(Ids))]
    public void Note_ids(string section, int index, string label)
    {
        _ = label;
        var c = Case("note-ids.json", section, index);
        switch (section)
        {
            case "settle":
            {
                var files = c["files"]!.AsArray().Select(f => new NoteIds.Item(Str(f![0])!, Str(f[1])!, T0.AddMinutes(f[2]!.GetValue<int>()), Str(f[3]))).ToList();
                var n = 0;
                var actual = NoteIds.Settle(files, () => "new" + ++n);
                var expected = Expect(c, actual)!.AsObject().ToDictionary(p => p.Key, p => Str(p.Value)!);
                Assert.Equal(expected.OrderBy(p => p.Key), actual.OrderBy(p => p.Key));
                break;
            }
            case "valid":
            {
                var actual = NoteIds.Valid(Str(c["id"]));
                Assert.Equal(Expect(c, actual)!.GetValue<bool>(), actual);
                break;
            }
            case "freeName":
            {
                var actual = NoteIds.FreeName(Str(c["name"])!, new HashSet<string>(Strings(c["taken"]), StringComparer.OrdinalIgnoreCase));
                Assert.Equal(Str(Expect(c, actual)), actual);
                break;
            }
            case "transcriptName":
            {
                var actual = NoteIds.TranscriptName(Str(c["audio"])!);
                Assert.Equal(Str(Expect(c, actual)), actual);
                break;
            }
            case "isTranscript":
            {
                var actual = NoteIds.IsTranscript(Str(c["name"])!);
                Assert.Equal(Expect(c, actual)!.GetValue<bool>(), actual);
                break;
            }
            default: Assert.Fail("Unknown section " + section); break;
        }
    }

    public static TheoryData<string, int, string> Listening => Of("listening.json", "pauses", "skips", "move", "paragraphs", "follow", "timedWords");

    [Theory, MemberData(nameof(Listening))]
    public void Listening_rules(string section, int index, string label)
    {
        _ = label;
        var c = Case("listening.json", section, index);
        List<TimedWord> Words() => c["words"]!.AsArray().Select(w => new TimedWord(w![0]!.GetValue<int>(), Str(w[1])!)).ToList();
        List<Pause> Stretches(string key) => c[key]!.AsArray().Select(p => new Pause(p![0]!.GetValue<int>(), p[1]!.GetValue<int>())).ToList();
        string? expected, actual;
        switch (section)
        {
            case "skips":
                actual = string.Join(" ", SilenceSkip.Find(Signal(c["levels"])).Select(p => $"{p.Start}-{p.End}"));
                expected = string.Join(" ", Expect(c, actual)!.AsArray().Select(p => $"{p![0]}-{p[1]}"));
                break;
            case "move":
                actual = SilenceSkip.Move(c["at"]!.GetValue<int>(), c["by"]!.GetValue<int>(), Stretches("skips")).ToString();
                expected = Expect(c, actual)!.GetValue<int>().ToString();
                break;
            case "pauses":
                actual = string.Join(" ", Pauses.Find(Signal(c["levels"])).Select(p => $"{p.Start}-{p.End}"));
                expected = string.Join(" ", Expect(c, actual)!.AsArray().Select(p => $"{p![0]}-{p[1]}"));
                break;
            case "paragraphs":
                actual = Pauses.Paragraphs(Str(c["text"])!, Words(), Stretches("pauses"));
                expected = Str(Expect(c, actual));
                break;
            case "follow":
                var text = Str(c["text"])!;
                actual = new TextFollow(text, Words(), c["duration"]!.GetValue<double>()).At(c["at"]!.GetValue<double>()) is { } heard ? text[heard.Start..heard.End] : null;
                expected = Str(Expect(c, actual));
                break;
            default:
                actual = string.Join(" ", TimedWord.Join(c["tokens"]!.AsArray().Select(t => (Str(t![0])!, t[1]!.GetValue<double>())), c["offset"]!.GetValue<int>()).Select(w => $"{w.StartMs}:{w.Word}"));
                expected = string.Join(" ", Expect(c, actual)!.AsArray().Select(w => $"{w![0]}:{Str(w[1])}"));
                break;
        }
        Assert.Equal(expected, actual);
    }

    public static TheoryData<string, int, string> Audio => Of("audio.json", "silenceTrim", "computeGain", "speechGain", "clickFilter", "gainAt", "stockPhrase", "hasSound");

    [Theory, MemberData(nameof(Audio))]
    public void Audio_rules(string section, int index, string label)
    {
        _ = label;
        var c = Case("audio.json", section, index);
        switch (section)
        {
            case "silenceTrim":
            {
                var keep = SilenceTrim.Range(Signal(c["rms"]));
                var expected = Expect(c, keep is { } k ? new[] { k.Start, k.End } : null);
                if (expected == null) { Assert.Null(keep); break; }
                Assert.NotNull(keep);
                Near(expected[0]!.GetValue<double>(), keep!.Value.Start, 1e-9, "start");
                Near(expected[1]!.GetValue<double>(), keep.Value.End, 1e-9, "end");
                break;
            }
            case "computeGain":
            {
                var actual = Loudness.ComputeGain(c["sumOfSquares"]!.GetValue<double>(), (float)c["peak"]!.GetValue<double>(), c["samples"]!.GetValue<long>());
                Near(Expect(c, actual)!.GetValue<double>(), actual, 1e-9, "gain");
                break;
            }
            case "speechGain":
            {
                List<double> squares = []; List<int> samples = []; List<float> peaks = [];
                foreach (var w in c["windows"]!.AsArray())
                    for (var i = 0; i < w![3]!.GetValue<int>(); i++)
                    {
                        squares.Add(w[0]!.GetValue<double>()); samples.Add(w[1]!.GetValue<int>()); peaks.Add((float)w[2]!.GetValue<double>());
                    }
                (double, double)? keep = c["keep"] is JsonArray k ? (k[0]!.GetValue<double>(), k[1]!.GetValue<double>()) : null;
                var actual = Loudness.SpeechGain(squares, samples, peaks, keep, c["trimmed"]!.GetValue<bool>());
                Near(Expect(c, actual)!.GetValue<double>(), actual, 1e-9, "gain");
                break;
            }
            case "clickFilter":
            {
                List<float> rms = [], steps = [];
                foreach (var w in c["windows"]!.AsArray())
                    for (var i = 0; i < w![2]!.GetValue<int>(); i++) { rms.Add((float)w[0]!.GetValue<double>()); steps.Add((float)w[1]!.GetValue<double>()); }
                var gains = ClickFilter.Gains(rms, steps, c["rate"]!.GetValue<int>());
                var expected = Expect(c, gains == null ? null : Runs(gains));
                if (expected == null) { Assert.Null(gains); break; }
                Assert.NotNull(gains);
                var runs = expected.AsArray();
                var at = 0;
                foreach (var r in runs)
                    for (var i = 0; i < r![1]!.GetValue<int>(); i++, at++) Near(r[0]!.GetValue<double>(), gains![at], 1e-6, "gain of window " + at);
                Assert.Equal(at, gains!.Length);
                break;
            }
            case "gainAt":
            {
                var gains = c["gains"]!.AsArray().Select(g => (float)g!.GetValue<double>()).ToArray();
                var actual = ClickFilter.GainAt(gains, c["frame"]!.GetValue<long>(), c["windowFrames"]!.GetValue<int>());
                Near(Expect(c, (double)actual)!.GetValue<double>(), actual, 1e-6, "gain");
                break;
            }
            case "stockPhrase":
            {
                var actual = PhantomText.IsStockPhrase(Str(c["text"])!);
                Assert.Equal(Expect(c, actual)!.GetValue<bool>(), actual);
                break;
            }
            case "hasSound":
            {
                var actual = PhantomText.HasSound(Signal(c["rms"]));
                Assert.Equal(Expect(c, actual)!.GetValue<bool>(), actual);
                break;
            }
            default: Assert.Fail("Unknown section " + section); break;
        }
    }
}
