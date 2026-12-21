using Jotter.Core;
using Xunit;

// How note ids are settled, checked and named is in testdata/shared/note-ids.json (SharedCoreTests, run by the Android tests too).
public class NoteIdTests
{
    [Fact] public void New_ids_are_valid_and_unique()
    {
        var a = NoteIds.New();
        Assert.True(NoteIds.Valid(a));
        Assert.NotEqual(a, NoteIds.New());
    }
}
