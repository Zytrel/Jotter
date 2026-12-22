using Jotter.Core;
using Xunit;

namespace Jotter.Tests;

public class NoSpeechMemoryTests
{
    [Fact]
    public void RemembersUntilTheFileChanges()
    {
        var dir = Directory.CreateTempSubdirectory().FullName;
        try
        {
            var f = Path.Combine(dir, "a.m4a");
            File.WriteAllText(f, "x");
            var m = new NoSpeechMemory();
            Assert.False(m.Contains(f));
            m.Add(f);
            Assert.True(m.Contains(f));
            File.WriteAllText(f, "xyz");   // grew: must be checked again
            Assert.False(m.Contains(f));
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void WithAFileItIsStillKnownAfterARestart()
    {
        var dir = Directory.CreateTempSubdirectory().FullName;
        var state = Directory.CreateTempSubdirectory().FullName;
        try
        {
            var file = Path.Combine(state, "sub", "no-speech.json");
            var a = Path.Combine(dir, "a.m4a"); var b = Path.Combine(dir, "b.m4a"); var c = Path.Combine(dir, "c.m4a");
            foreach (var f in new[] { a, b, c }) File.WriteAllText(f, "x");
            var m = new NoSpeechMemory(file);
            m.Add(a); m.Add(b); m.Add(c);

            File.WriteAllText(b, "xyz");   // changed while the app was closed: checked again
            File.Delete(c);                // gone: forgotten
            var again = new NoSpeechMemory(file);
            Assert.True(again.Contains(a));
            Assert.False(again.Contains(b));
            File.WriteAllText(c, "x");     // a new recording of that name is not the old one
            File.SetLastWriteTimeUtc(c, File.GetLastWriteTimeUtc(a));
            Assert.False(again.Contains(c));

            Assert.True(new NoSpeechMemory(file).Contains(a));
            Assert.False(new NoSpeechMemory(file).Contains(b));   // what was dropped stays dropped
            Assert.False(new NoSpeechMemory().Contains(a));       // without a file nothing is kept

            File.WriteAllText(file, "not json");   // a damaged file only means checking again
            Assert.False(new NoSpeechMemory(file).Contains(a));
        }
        finally { Directory.Delete(dir, true); Directory.Delete(state, true); }
    }
}
