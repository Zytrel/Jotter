using Jotter.Core;



public class UntranscribedTests
{
    [Fact]
    public void NamedRecordingsWithoutTranscriptAreFound()
    {
        var dir = Directory.CreateTempSubdirectory().FullName;
        try
        {
            File.WriteAllText(Path.Combine(dir, "2026-12-03 0505h - Kratzen.m4a"), "x");          // named, no .txt
            File.WriteAllText(Path.Combine(dir, "2026-12-06 10-21 - Recording.m4a"), "x");         // recorder placeholder: still needs a title, normal processing
            File.WriteAllText(Path.Combine(dir, "2026-12-03 0902h GMX Backup.m4a"), "x");
            File.WriteAllText(Path.Combine(dir, "2026-12-03 0902h GMX Backup.txt"), "text");       // has a transcript
            File.WriteAllText(Path.Combine(dir, "Neue Aufnahme 12.m4a"), "x");                     // not named: normal processing
            var found = NoteProcessor.FindUntranscribed(dir).Select(Path.GetFileName).OrderBy(n => n).ToList();
            Assert.Equal(["2026-12-03 0505h - Kratzen.m4a"], found);
            Assert.Equal(["2026-12-06 10-21 - Recording.m4a", "Neue Aufnahme 12.m4a"], NoteProcessor.FindNew(dir).Select(Path.GetFileName).OrderBy(n => n).ToList());
        }
        finally { Directory.Delete(dir, true); }
    }
}
