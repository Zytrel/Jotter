using Jotter.Core;

namespace Jotter.Tests;

public sealed class AudioEditHistoryTests : IDisposable
{
    readonly string dir = Directory.CreateTempSubdirectory("jotter-audio-").FullName;
    public void Dispose() => Directory.Delete(dir, true);

    string Write(string name, string content)
    {
        var path = Path.Combine(dir, name);
        File.WriteAllText(path, content);
        return path;
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Both_edit_orders_restore_the_same_original_after_rename_and_restart(bool trimFirst)
    {
        var history = new AudioEditHistory(dir);
        var path = Write("recording.wav", "original");
        var backup = new OriginalBackup(Path.Combine(dir, "Backup")).Backup(path);
        history.Commit(path, Write("encoded.wav", "first"), !trimFirst, trimFirst, backup);
        Assert.Equal(trimFirst, history.Read(path)!.Trimmed);
        var renamed = Path.Combine(dir, "new title.wav");
        File.Move(path, renamed);
        history.Commit(renamed, Write("encoded.wav", "second"), trimFirst, !trimFirst, null);
        var reopened = new AudioEditHistory(dir);
        var edit = reopened.Read(renamed)!;
        Assert.True(edit.Normalized && edit.Trimmed);
        Assert.Equal(backup, edit.Original);
        reopened.Restore(renamed, edit);
        Assert.Equal("original", File.ReadAllText(renamed));
        Assert.Equal("original", File.ReadAllText(backup));
        // Back to the original: no edit recorded, so both actions are offered again, but the backup stays linked.
        Assert.Equal(new AudioEditHistory.Edit(false, false, backup, edit.OriginalHash), reopened.Read(renamed));
        Assert.Null(reopened.ExportMark(renamed)?.Mark);
        Assert.Empty(Directory.GetFiles(dir, "*.tmp*"));
    }

    [Fact]
    public void A_restored_recording_is_known_as_such_here_and_on_another_device()
    {
        var history = new AudioEditHistory(Path.Combine(dir, "edits"));
        var path = Write("a.wav", "original");
        var backup = Write("backup.wav", "original");
        Assert.False(history.WasRestored(path));
        history.Commit(path, Write("b.wav", "normalized"), true, false, backup);
        Assert.False(history.WasRestored(path));
        history.Restore(path, history.Read(path)!);
        Assert.True(history.WasRestored(path));
        // Restored by another device: no receipt for the file here, but the audio is an original that was edited before.
        var synced = Write("synced.wav", "original");
        File.SetLastWriteTimeUtc(synced, DateTime.UtcNow.AddMinutes(-5));
        Assert.True(history.WasRestored(synced));
        history.Commit(path, Write("b.wav", "trimmed"), false, true, null);
        Assert.False(history.WasRestored(path));
    }

    [Fact]
    public void An_edit_after_restore_changes_only_its_own_state_and_reuses_the_backup()
    {
        var history = new AudioEditHistory(dir);
        var path = Write("a.wav", "original");
        var backup = Write("backup.wav", "original");
        history.Commit(path, Write("b.wav", "normalized"), true, false, backup);
        history.Commit(path, Write("b.wav", "both"), false, true, null);
        history.Restore(path, history.Read(path)!);

        history.Commit(path, Write("b.wav", "trimmed"), false, true, null);
        var edit = history.Read(path)!;
        Assert.False(edit.Normalized);
        Assert.True(edit.Trimmed);
        Assert.Equal(backup, edit.Original);
        Assert.Equal("T:", history.ExportMark(path)!.Value.Mark[..2]);
        Assert.Single(Directory.GetFiles(dir, "backup*"));
    }

    [Fact]
    public void Normalizing_a_file_already_at_the_target_only_records_it()
    {
        var history = new AudioEditHistory(dir);
        var path = Write("a.wav", "original");
        var backup = Write("backup.wav", "original");
        history.Commit(path, Write("b.wav", "trimmed"), false, true, backup);
        history.Restore(path, history.Read(path)!);
        var before = File.GetLastWriteTimeUtc(path);
        Thread.Sleep(20);

        history.Mark(path, normalized: true, touch: true);
        Assert.Equal("original", File.ReadAllText(path));
        Assert.True(File.GetLastWriteTimeUtc(path) > before);   // Drive sync uploads it with the new mark
        Assert.Equal(new AudioEditHistory.Edit(true, false, backup, history.Read(path)!.OriginalHash), history.Read(path));
        Assert.StartsWith("N:", history.ExportMark(path)?.Mark);

        // A trim afterwards keeps "normalized".
        history.Commit(path, Write("b.wav", "trimmed"), false, true, null);
        Assert.True(history.Read(path) is { Normalized: true, Trimmed: true });
    }

    [Fact]
    public void De_click_is_a_state_of_its_own_and_travels_with_the_mark()
    {
        var history = new AudioEditHistory(Path.Combine(dir, "local"));
        var other = new AudioEditHistory(Path.Combine(dir, "other"));
        var path = Write("a.wav", "original");
        var backup = Write("backup.wav", "original");
        history.Commit(path, Write("b.wav", "declicked"), false, false, backup, declicked: true);
        Assert.Equal(new AudioEditHistory.Edit(false, false, backup, history.Read(path)!.OriginalHash, true), history.Read(path));
        Assert.StartsWith("D:", history.ExportMark(path)?.Mark);

        // Normalize and trim keep it; the mark lists all three in a fixed order.
        history.Commit(path, Write("b.wav", "trimmed"), false, true, null);
        history.Mark(path, normalized: true);
        var mark = history.ExportMark(path)!.Value.Mark;
        Assert.StartsWith("NTD:", mark);
        other.Import(path, mark);
        Assert.True(other.Read(path) is { Normalized: true, Trimmed: true, Declicked: true, Original: null });

        // Unknown or out-of-order letters are not imported.
        var third = new AudioEditHistory(Path.Combine(dir, "third"));
        third.Import(path, "DN:" + mark.Split(':')[1]);
        Assert.Null(third.Read(path));

        history.Restore(path, history.Read(path)!);
        Assert.False(history.Read(path)!.Declicked);
        Assert.Null(history.ExportMark(path)?.Mark);
    }

    [Fact]
    public void Noise_removed_on_the_phone_is_taken_over_and_kept_by_later_edits()
    {
        var pc = new AudioEditHistory(Path.Combine(dir, "pc"));
        var original = Write("backup.wav", "original");
        var before = Write("before.wav", "original");
        pc.Commit(before, Write("b.wav", "trimmed here"), false, true, original);
        var origin = pc.ExportMark(before)!.Value.Origin!;

        // The phone removed the noise, from the same original.
        var path = Write("a.wav", "without noise");
        var digest = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(path)));
        Assert.True(pc.Import(path, "NR:" + digest, origin));
        Assert.True(pc.Read(path) is { Normalized: true, Trimmed: false, Declicked: false, Denoised: true, Any: true, Unsaved: false });
        Assert.Equal(original, pc.Read(path)!.Original);
        Assert.Equal(("NR:" + digest, origin), pc.ExportMark(path));
        // The quick look says the same, without reading the recording.
        Assert.True(pc.TryPeek(path, out var peek));
        Assert.Equal(pc.Read(path), peek);
        Assert.True(pc.TryPeek(Write("other.wav", "never edited by Jotter"), out var none) && none == null);
        // Another recording of the same size and time: the quick look does not give it the state of the first one.
        var twin = Write("twin.wav", "without NOISE");
        File.SetLastWriteTimeUtc(twin, File.GetLastWriteTimeUtc(path));
        Assert.False(pc.TryPeek(twin, out _));
        Assert.Null(pc.Read(twin));
        File.Delete(twin);

        pc.Commit(path, Write("b.wav", "without noise, trimmed"), false, true, null);
        Assert.True(pc.Read(path) is { Normalized: true, Trimmed: true, Denoised: true });
        Assert.StartsWith("NTR:", pc.ExportMark(path)!.Value.Mark);

        pc.Restore(path, pc.Read(path)!);
        Assert.False(pc.Read(path)!.Denoised);
        Assert.Equal("original", File.ReadAllText(path));
    }

    [Fact]
    public void A_recording_that_was_only_marked_still_gets_its_original_kept_by_the_first_real_edit()
    {
        // "Normalize" on a recording already at the target loudness only records the state. The trim after it used to count
        // as a second edit: no copy of the original was kept and Restore was never offered.
        var history = new AudioEditHistory(dir);
        var path = Write("a.wav", "original");
        history.Mark(path, normalized: true);
        Assert.True(history.Read(path)!.Unsaved);
        var backup = Write("backup.wav", "original");
        history.Commit(path, Write("b.wav", "trimmed"), false, true, backup);
        var edit = history.Read(path)!;
        Assert.True(edit is { Normalized: true, Trimmed: true, Pristine: false });
        Assert.Equal(backup, edit.Original);
        history.Restore(path, edit);
        Assert.Equal("original", File.ReadAllText(path));
    }

    [Fact]
    public void A_recording_only_marked_on_one_device_is_still_backed_up_before_the_first_real_edit_on_another()
    {
        var history = new AudioEditHistory(Path.Combine(dir, "local"));
        var phone = new AudioEditHistory(Path.Combine(dir, "phone"));
        var path = Write("a.wav", "original");

        // Already at the target loudness: Normalize only records the state, the audio stays as it was made.
        history.Mark(path, normalized: true);
        var (mark, origin) = history.ExportMark(path)!.Value;
        Assert.Equal(mark.Split(':')[1], origin);   // its own digest: it is still the original

        phone.Import(path, mark, origin);
        var edit = phone.Read(path)!;
        Assert.True(edit is { Normalized: true, Original: null, Unsaved: true });   // so the first real edit keeps a copy
        var backup = Write("backup.wav", "original");
        phone.Commit(path, Write("b.wav", "trimmed"), true, true, backup);
        Assert.Equal(backup, phone.Read(path)!.Original);
        phone.Restore(path, phone.Read(path)!);
        Assert.Equal("original", File.ReadAllText(path));
    }

    [Fact]
    public void A_mark_of_an_edited_recording_without_a_copy_is_not_taken_for_an_untouched_one()
    {
        var history = new AudioEditHistory(Path.Combine(dir, "local"));
        var phone = new AudioEditHistory(Path.Combine(dir, "phone"));
        var path = Write("a.wav", "original");
        history.Commit(path, Write("b.wav", "normalized"), true, false, null);   // edited without keeping the original
        var (mark, origin) = history.ExportMark(path)!.Value;
        Assert.Null(origin);
        phone.Import(path, mark, origin);
        Assert.False(phone.Read(path)!.Unsaved);   // an edited recording is never kept as "the original"
    }

    [Fact]
    public void The_original_is_found_again_when_another_device_edited_or_renamed_the_recording()
    {
        var history = new AudioEditHistory(Path.Combine(dir, "local"));
        var phone = new AudioEditHistory(Path.Combine(dir, "phone"));
        var path = Write("a.wav", "original");
        var backup = Write("backup.wav", "original");
        history.Commit(path, Write("b.wav", "normalized"), true, false, backup);
        var (mark, origin) = history.ExportMark(path)!.Value;
        Assert.Matches("^[A-F0-9]{64}$", origin);

        // The phone gets the recording with both Drive properties, trims it and sends it back with the same origin.
        phone.Import(path, mark, origin);
        Assert.Null(phone.Read(path)!.Original);   // the copy itself stays on the computer that made it
        phone.Commit(path, Write("b.wav", "normalized and trimmed"), false, true, null);
        var (mark2, origin2) = phone.ExportMark(path)!.Value;
        Assert.StartsWith("NT:", mark2);
        Assert.Equal(origin, origin2);

        // Back here the audio is new (and so is its write time, as after a download): the first original is still the one to restore.
        File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddMinutes(5));
        var reopened = new AudioEditHistory(Path.Combine(dir, "local"));
        Assert.True(reopened.Import(path, mark2, origin2));
        var edit = reopened.Read(path)!;
        Assert.True(edit is { Normalized: true, Trimmed: true });
        Assert.Equal(backup, edit.Original);
        reopened.Restore(path, edit);
        Assert.Equal("original", File.ReadAllText(path));

        // Without the copy there is nothing to restore, and a made-up origin finds nothing.
        File.Delete(backup);
        Assert.Null(reopened.Read(path)!.Original);
        var other = Write("c.wav", "something else");
        var hash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(other)));
        reopened.Import(other, "N:" + hash, new string('A', 64));
        Assert.Null(reopened.Read(other)!.Original);
    }

    [Fact]
    public void A_status_recorded_elsewhere_for_the_same_audio_is_added_and_the_own_original_stays()
    {
        var history = new AudioEditHistory(dir);
        var path = Write("a.wav", "original");
        var backup = Write("backup.wav", "original");
        history.Commit(path, Write("b.wav", "trimmed"), false, true, backup);
        var digest = history.ExportMark(path)!.Value.Mark.Split(':')[1];
        Assert.True(history.Import(path, "NT:" + digest));    // the phone recorded "normalized" for the same audio
        Assert.False(history.Import(path, "NT:" + digest));   // nothing new the second time
        var edit = history.Read(path)!;
        Assert.True(edit is { Normalized: true, Trimmed: true });
        Assert.Equal(backup, edit.Original);
    }

    [Fact]
    public void A_file_without_receipt_can_be_marked_normalized_without_an_original()
    {
        var history = new AudioEditHistory(dir);
        var path = Write("a.wav", "level");
        history.Mark(path, normalized: true);
        Assert.Equal(new AudioEditHistory.Edit(true, false, null, null, Pristine: true), history.Read(path));
    }

    [Fact]
    public void No_change_means_no_restore()
    {
        var history = new AudioEditHistory(dir);
        var path = Write("a.wav", "same");
        history.Commit(path, Write("b.wav", "other"), false, false, null);
        history.Commit(path, Write("b.wav", "same"), true, false, null);
        Assert.Null(history.Read(path));
        Assert.Equal("same", File.ReadAllText(path));
    }

    [Fact]
    public void A_replaced_or_missing_backup_is_not_an_original()
    {
        var history = new AudioEditHistory(dir);
        var path = Write("a.wav", "before");
        var original = Write("backup.wav", "before");
        history.Commit(path, Write("b.wav", "after"), false, true, original);
        var edit = history.Read(path)!;
        File.WriteAllText(original, "unrelated");
        Assert.Null(history.Read(path)!.Original);
        Assert.Throws<IOException>(() => history.Restore(path, edit));
        File.Delete(original);
        Assert.Null(history.Read(path)!.Original);
        Assert.Equal("after", File.ReadAllText(path));
    }

    [Fact]
    public void Only_the_matching_version_gets_the_status_and_the_original_stays_local()
    {
        var history = new AudioEditHistory(Path.Combine(dir, "local"));
        var other = new AudioEditHistory(Path.Combine(dir, "other"));
        var path = Write("a.wav", "before");
        history.Commit(path, Write("encoded.wav", "after"), true, false, Write("backup.wav", "before"));
        var mark = history.ExportMark(path)!.Value.Mark;
        Assert.Matches("^N:[A-F0-9]{64}$", mark);
        other.Import(path, mark);
        var imported = other.Read(path)!;
        Assert.True(imported.Normalized);
        Assert.False(imported.Trimmed);
        Assert.Null(imported.Original);
        var timestamp = File.GetLastWriteTimeUtc(path);
        File.WriteAllText(path, "other");
        File.SetLastWriteTimeUtc(path, timestamp);
        other.Import(path, mark);
        Assert.Null(other.Read(path));
        Assert.Null(history.Read(path));
    }
}
