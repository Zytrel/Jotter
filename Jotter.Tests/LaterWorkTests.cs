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

    [Fact] public void Identical_size_and_time_do_not_mix_up_edits_and_titles()
    {
        var one = Recording("One");
        var two = Recording("Two");
        File.SetLastWriteTimeUtc(two, File.GetLastWriteTimeUtc(one));
        var later = new LaterWork(ListFile);
        later.Add(one, edits: true, simpleTitle: false);
        later.Add(two, edits: false, simpleTitle: false, cloudTitle: true);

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
        later.Add(two, edits: false, simpleTitle: false, cloudTitle: true, waits: true);
        later.Add(one, edits: true, simpleTitle: false);
        File.Delete(one);
        Assert.Empty(later.Take(Notes));
        later.Opened();
        Assert.True(Assert.Single(later.Take(Notes)).NewTitle);
    }

    [Fact] public void A_cloud_title_survives_an_audio_edit_even_if_another_file_has_the_old_stamp()
    {
        var one = Recording("One");
        var two = Recording("Two");
        File.SetLastWriteTimeUtc(two, File.GetLastWriteTimeUtc(one));
        var later = new LaterWork(ListFile);
        later.Add(one, edits: false, simpleTitle: false, cloudTitle: true);
        File.AppendAllText(one, " edited");
        Assert.Equal(one, Assert.Single(later.Take(Notes)).AudioPath);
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
        Assert.True(work is { NewTitle: true, Entry: { Edits: true, Waits: false, CloudName: null } });
    }
}
