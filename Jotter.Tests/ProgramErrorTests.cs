using Jotter.Core;

namespace Jotter.Tests;

public class ProgramErrorTests
{
    static Exception Thrown(Action act) { try { act(); } catch (Exception ex) { return ex; } throw new InvalidOperationException("Nothing was thrown"); }

    [Fact] public void A_mistake_in_the_program_is_named_by_kind_and_place()
    {
        string? nothing = null;
        Assert.Matches(@"^NullReferenceException, ProgramErrorTests\.cs:\d+$", ProgramError.Describe(Thrown(() => _ = nothing!.Length)));
        Assert.Equal("NullReferenceException", ProgramError.Describe(new NullReferenceException()));   // no place known
    }

    [Fact] public void Other_errors_keep_their_own_message()
    {
        Assert.Null(ProgramError.Describe(Thrown(() => throw new IOException("The disk is full"))));
        Assert.Null(ProgramError.Describe(new InvalidOperationException("The service said no")));
    }
}
