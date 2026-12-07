using Jotter.Core;
using Xunit;

namespace Jotter.Tests;

public class UnreadTrackerTests : IDisposable
{
    readonly string dir = Directory.CreateTempSubdirectory("jotter-unread").FullName;
    string StateFile => Path.Combine(dir, "unread.json");
    public void Dispose() => Directory.Delete(dir, true);

    [Fact]
    public void ExistingNotesAreReadOnFirstRun()
    {
        var t = new UnreadTracker(StateFile);
        t.Sync("A", ["n1", "n2"]);
        Assert.False(t.Any);
    }

    [Fact]
    public void NewNoteIsUnreadUntilOpened_AndSurvivesRestart()
    {
        var t = new UnreadTracker(StateFile);
        t.Sync("A", ["n1"]);
        t.Sync("A", ["n1", "n2"]);
        Assert.True(t.IsUnread("n2"));
        Assert.False(t.IsUnread("n1"));

        var again = new UnreadTracker(StateFile);   // restart
        again.Sync("A", ["n1", "n2"]);
        Assert.True(again.IsUnread("n2"));
        Assert.True(again.MarkRead("n2"));
        Assert.False(again.MarkRead("n2"));

        var third = new UnreadTracker(StateFile);
        third.Sync("A", ["n1", "n2"]);
        Assert.False(third.Any);
    }

    [Fact]
    public void NoteAddedWhileAppWasClosedIsUnread()
    {
        new UnreadTracker(StateFile).Sync("A", ["n1"]);
        var t = new UnreadTracker(StateFile);
        t.Sync("A", ["n1", "n2"]);
        Assert.True(t.IsUnread("n2"));
    }

    [Fact]
    public void RenameKeepsState()
    {
        var t = new UnreadTracker(StateFile);
        t.Sync("A", ["n1"]);
        t.Sync("A", ["n1", "n2"]);
        t.Rename("n2", "n3");
        t.Rename("n1", "n4");
        t.Sync("A", ["n3", "n4"]);
        Assert.True(t.IsUnread("n3"));
        Assert.False(t.IsUnread("n4"));
    }

    [Fact]
    public void DeletedNotesAreForgotten_AndFolderChangeResets()
    {
        var t = new UnreadTracker(StateFile);
        t.Sync("A", ["n1"]);
        t.Sync("A", ["n1", "n2"]);
        t.Sync("A", ["n1"]);
        Assert.False(t.Any);
        t.Sync("B", ["x", "y"]);
        Assert.False(t.Any);
    }

    [Fact]
    public void BrokenStateFileIsTreatedAsFirstRun()
    {
        File.WriteAllText(StateFile, "{ not json");
        var t = new UnreadTracker(StateFile);
        t.Sync("A", ["n1"]);
        Assert.False(t.Any);
    }
}
