using Jotter.Core;
using Xunit;

namespace Jotter.Tests;

public sealed class LaterWorkTests : IDisposable
{
    readonly string dir = Directory.CreateTempSubdirectory("jotter-later-").FullName;
    string ListFile => Path.Combine(dir, "later.json");
    string Notes => Directory.CreateDirectory(Path.Combine(dir, "notes")).FullName;
    public void Dispose() => Directory.Delete(dir, true);

    string Recording(string name)
    {
        var path = Path.Combine(Notes, name + ".m4a");
        File.WriteAllText(path, name);
        return path;
    }

    [Fact] public void A_title_of_the_service_waits_for_the_next_opening_also_after_Cancel_and_a_restart()
    {
        var later = new LaterWork(ListFile);
        later.Add(Recording("One"), edits: false, simpleTitle: false, cloudTitle: true, waits: true);
        Assert.False(later.Any(Notes));
        Assert.Empty(later.Take(Notes));

        later = new LaterWork(ListFile);
        later.Opened();
        Assert.True(Assert.Single(later.Take(Notes)).NewTitle);
        later.Postpone();   // "Cancel"
        Assert.False(later.Any(Notes));

        later = new LaterWork(ListFile);
        later.Opened();
        later.Done(Assert.Single(later.Take(Notes)).Entry);
        Assert.False(File.Exists(ListFile));
    }

    [Fact] public void A_name_the_user_chose_gets_no_new_title()
    {
        var later = new LaterWork(ListFile);
        var path = Recording("One");
        later.Add(path, edits: false, simpleTitle: false, cloudTitle: true);
        File.Move(path, Path.Combine(Notes, "Mine.m4a"));
        Assert.False(Assert.Single(later.Take(Notes)).NewTitle);
    }

    [Fact] public void A_list_of_the_version_before_is_still_read()
    {
        var f = new FileInfo(Recording("One"));
        File.WriteAllText(ListFile, System.Text.Json.JsonSerializer.Serialize(new[] { new { Folder = Notes, f.Length, f.LastWriteTimeUtc.Ticks, Edits = true, SimpleName = "One" } }));
        var work = Assert.Single(new LaterWork(ListFile).Take(Notes));
        Assert.True(work is { NewTitle: true, Entry: { Edits: true, Waits: false, CloudName: null } });
    }
}
