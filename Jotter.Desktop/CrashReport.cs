namespace Jotter.Desktop;

/// <summary>Text shown when an unexpected error ends the app.</summary>
public static class CrashReport
{
    public static string Text(Exception ex, string logPath) =>
        Strings.Get("CrashMessage", $"{ex.GetType().Name}: {ex.Message}", logPath);
}
