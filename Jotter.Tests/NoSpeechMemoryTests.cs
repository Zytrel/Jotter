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
}
