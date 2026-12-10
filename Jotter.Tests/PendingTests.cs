using Jotter.Core;

public class PendingTests
{
    [Fact]
    public void FilesThatArriveLaterArePendingButSilentAndFailedOnesAreNot()
    {
        var dir = Directory.CreateTempSubdirectory().FullName;
        try
        {
            NoSpeechMemory noSpeech = new(), failed = new();
            Assert.False(NoteProcessor.HasPending(dir, noSpeech, failed));
            var late = Path.Combine(dir, "2026-12-08 06-19 - Recording.m4a");   // synced in after the first scan
            File.WriteAllText(late, "x");
            Assert.True(NoteProcessor.HasPending(dir, noSpeech, failed));
            failed.Add(late);
            Assert.False(NoteProcessor.HasPending(dir, noSpeech, failed));
            File.AppendAllText(late, "more");                                  // changed: try again
            Assert.True(NoteProcessor.HasPending(dir, noSpeech, failed));
            File.Delete(late);
            var silent = Path.Combine(dir, "2026-12-03 0505h - Silent.m4a");
            File.WriteAllText(silent, "x");
            noSpeech.Add(silent);
            Assert.False(NoteProcessor.HasPending(dir, noSpeech, failed));
        }
        finally { Directory.Delete(dir, true); }
    }
}
