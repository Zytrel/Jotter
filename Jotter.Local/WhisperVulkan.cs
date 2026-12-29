using System.Runtime.InteropServices;

using Jotter.Core;

using Whisper.net;
using Whisper.net.LibraryLoader;

namespace Jotter.Local;

/// <summary>
/// Loads Whisper's native Vulkan files (Whisper.net.Runtime.Vulkan 1.9.0, whisper.cpp 1.8.2). They stay behind the C# library on
/// purpose: from 1.9.1 on, multiplying 16-bit matrices takes more than twice as long on cards without 16-bit arithmetic
/// (GTX 970, turbo: 7.5 instead of 5 s for 43 s of speech). Whisper.net's own loader refuses them, because it looks for three
/// functions of its newer speech detection that Jotter never calls. So Jotter loads them and tells Whisper.net, which is the
/// way it offers for that (<see cref="RuntimeOptions.LoadedLibrary"/>). The structures passed to them are the same in both versions:
/// compare include/whisper.h of whisper.cpp again before raising Whisper.net's version.
/// </summary>
public static class WhisperVulkan
{
    /// <summary>Each file needs the ones before it.</summary>
    public static readonly string[] Files = ["ggml-base-whisper", "ggml-cpu-whisper", "ggml-vulkan-whisper", "ggml-whisper", "whisper"];
    static readonly object Gate = new();
    static bool tried;

    /// <summary>Once per process, before the first Whisper model. Without a Vulkan driver, Whisper.net goes on with the CPU files.</summary>
    public static void Prepare()
    {
        lock (Gate)
        {
            if (tried || RuntimeOptions.LoadedLibrary != null || !RuntimeOptions.RuntimeLibraryOrder.Contains(RuntimeLibrary.Vulkan)) return;
            tried = true;
            var windows = OperatingSystem.IsWindows();
            var folder = Path.Combine(AppContext.BaseDirectory, "runtimes", "vulkan", windows ? "win-x64" : "linux-x64");
            var loaded = new Stack<nint>();
            try
            {
                foreach (var file in Files) loaded.Push(NativeLibrary.Load(Path.Combine(folder, windows ? file + ".dll" : $"lib{file}.so")));
            }
            catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
            {
                Log.Info("Whisper's Vulkan files cannot be loaded, using the CPU: " + ex.Message);
                // Without a Vulkan driver the first files are loaded already. They have the names of the newer CPU files that
                // Whisper.net loads now, and Windows would connect those with the old ones.
                foreach (var library in loaded) NativeLibrary.Free(library);
                RuntimeOptions.RuntimeLibraryOrder = [.. RuntimeOptions.RuntimeLibraryOrder.Where(l => l != RuntimeLibrary.Vulkan)];
                return;
            }
            var whisper = loaded.Peek();
            NativeLibrary.SetDllImportResolver(typeof(WhisperFactory).Assembly, (name, _, _) => name == "libwhisper" ? whisper : 0);
            RuntimeOptions.LoadedLibrary = RuntimeLibrary.Vulkan;
        }
    }
}
