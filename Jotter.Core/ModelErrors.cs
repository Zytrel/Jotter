namespace Jotter.Core;

/// <summary>The speech model could not be downloaded or loaded. The run stops instead of trying again for every recording.</summary>
public sealed class ModelLoadException(string message, Exception? inner = null) : InvalidOperationException(message, inner);

public static class ModelErrors
{
    /// <summary>
    /// True if the error comes from the native runtime (missing graphics or Visual C++ DLLs, wrong architecture) rather than from the
    /// model file. Downloading the model again cannot fix that, so the user is not asked to delete a good multi-GB file.
    /// </summary>
    public static bool IsNativeLibraryFailure(Exception ex)
    {
        for (var e = ex; e != null; e = e.InnerException)
        {
            if (e is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException or TypeInitializationException) return true;
            var m = e.Message;
            if (m.Contains("native library", StringComparison.OrdinalIgnoreCase) || m.Contains("native whisper library", StringComparison.OrdinalIgnoreCase)
                || m.Contains("cudart library", StringComparison.OrdinalIgnoreCase)) return true;
        }
        return false;
    }
}
