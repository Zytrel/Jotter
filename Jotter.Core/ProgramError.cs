using System.Diagnostics;

namespace Jotter.Core;

/// <summary>Errors that are a mistake in the program, not something the user or the computer did.</summary>
public static class ProgramError
{
    /// <summary>Kind and place of such an error, e.g. "NullReferenceException, MainPresenter.Run.cs:178"; null for all others, whose message says what is wrong.</summary>
    public static string? Describe(Exception ex)
    {
        if (ex is not (NullReferenceException or IndexOutOfRangeException or InvalidCastException or KeyNotFoundException or ArgumentNullException or ObjectDisposedException)) return null;
        var place = new StackTrace(ex, true).GetFrames().FirstOrDefault(f => f.GetFileName() != null);   // the first one in Jotter's own code: only that has files
        // The files were compiled under Windows, whatever system reads the path now.
        return ex.GetType().Name + (place == null ? "" : $", {place.GetFileName()!.Split('/', '\\')[^1]}:{place.GetFileLineNumber()}");
    }
}
