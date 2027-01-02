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

    [Fact] public void Titles_of_the_service_that_one_build_listed_are_left_alone()
    {
        FileInfo one = new(Recording("One")), two = new(Recording("Two")), three = new(Recording("Three"));
        object Listed(FileInfo f, bool edits, bool waits) => new { Folder = Notes, f.Length, f.LastWriteTimeUtc.Ticks, Edits = edits, SimpleName = (string?)null, CloudName = Path.GetFileNameWithoutExtension(f.Name), Waits = waits, FileName = f.Name };
        File.WriteAllText(ListFile, System.Text.Json.JsonSerializer.Serialize(new[] { Listed(one, false, true), Listed(two, false, false) }));
        Assert.False(new LaterWork(ListFile).Any(Notes));
        File.WriteAllText(ListFile, System.Text.Json.JsonSerializer.Serialize(new[] { Listed(one, false, true), Listed(three, true, false) }));
        var work = Assert.Single(new LaterWork(ListFile).Take(Notes));   // the audio edits still follow, without a new title
        Assert.True(work is { NewTitle: false, Entry.Edits: true } && work.AudioPath == three.FullName);
    }

    [Theory, InlineData(false), InlineData(true)]
    public void Adding_audio_edits_keeps_a_pending_title_only_for_the_same_recording(bool replaced)
    {
        var later = new LaterWork(ListFile);
        var path = Recording("One");
        later.Add(path, edits: false, simpleTitle: true);
        if (replaced) File.AppendAllText(path, "other audio");
        later.Add(path, edits: true, simpleTitle: false);
        var work = Assert.Single(new LaterWork(ListFile).Take(Notes));
        Assert.True(work.Entry.Edits);
        Assert.Equal(!replaced, work.NewTitle);
    }

    [Fact] public void A_name_the_user_chose_gets_no_new_title()
    {
        var later = new LaterWork(ListFile);
        var path = Recording("One");
        later.Add(path, edits: false, simpleTitle: true);
        File.Move(path, Path.Combine(Notes, "Mine.m4a"));
        Assert.False(Assert.Single(later.Take(Notes)).NewTitle);
    }

    [Fact] public void Identical_size_and_time_do_not_mix_up_edits_and_titles()
    {
        var one = Recording("One");
        var two = Recording("Two");
        File.SetLastWriteTimeUtc(two, File.GetLastWriteTimeUtc(one));
        var later = new LaterWork(ListFile);
        later.Add(one, edits: true, simpleTitle: false);
        later.Add(two, edits: false, simpleTitle: true);

        var work = new LaterWork(ListFile).Take(Notes);
        Assert.Equal(2, work.Count);
        Assert.Equal(one, Assert.Single(work, w => w.Entry.Edits).AudioPath);
        Assert.Equal(two, Assert.Single(work, w => w.NewTitle).AudioPath);
    }

    [Fact] public void A_missing_recording_does_not_pass_its_edits_to_the_other_queued_note()
    {
        var one = Recording("One");
        var two = Recording("Two");
        File.SetLastWriteTimeUtc(two, File.GetLastWriteTimeUtc(one));
        var later = new LaterWork(ListFile);
        later.Add(two, edits: false, simpleTitle: true);
        later.Add(one, edits: true, simpleTitle: false);
        File.Delete(one);
        Assert.True(Assert.Single(later.Take(Notes)).NewTitle);
    }

    [Fact] public void A_rename_keeps_the_edits_but_a_different_recording_does_not_inherit_them()
    {
        var one = Recording("2026-12-03 0505 - One");
        var later = new LaterWork(ListFile);
        later.Add(one, edits: true, simpleTitle: true);
        var mine = Path.Combine(Notes, "2026-12-03 0505 - Mine.m4a");
        File.Move(one, mine);
        var work = Assert.Single(later.Take(Notes));
        Assert.False(work.NewTitle);
        Assert.True(work.CanFinish(mine));
        File.Move(mine, Path.Combine(Notes, "2026-12-03 0506 - Two.m4a"));
        Assert.Empty(later.Take(Notes));
        File.WriteAllText(mine, "replacement");
        Assert.False(work.CanFinish(mine));
    }

    [Fact] public void A_list_of_the_version_before_is_still_read()
    {
        var f = new FileInfo(Recording("One"));
        File.WriteAllText(ListFile, System.Text.Json.JsonSerializer.Serialize(new[] { new { Folder = Notes, f.Length, f.LastWriteTimeUtc.Ticks, Edits = true, SimpleName = "One" } }));
        var work = Assert.Single(new LaterWork(ListFile).Take(Notes));
        Assert.True(work is { NewTitle: true, Entry.Edits: true });
    }
}
