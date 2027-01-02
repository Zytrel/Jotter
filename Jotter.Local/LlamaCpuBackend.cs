using System.Runtime.InteropServices;
using System.Runtime.Intrinsics.X86;

using Jotter.Core;

namespace Jotter.Local;

/// <summary>
/// The GPU build of llama.cpp (ggml.dll) imports ggml-cpu.dll, which ships in four CPU variants with the same file name.
/// They live in "llama-cpu\&lt;variant&gt;\" next to the app. Loading the best one this CPU supports before LLamaSharp starts
/// lets Windows resolve ggml.dll's import to the already loaded module. Their own import of ggml-base.dll is preloaded the same way.
/// Linux works alike (see <see cref="PreloadOnLinux"/>).
/// </summary>
public static class LlamaCpuBackend
{
    public const string Folder = "llama-cpu";
    static int done;

    /// <summary>Variants this CPU can run, best first. The AVX2 build also uses FMA and F16C (llama.cpp's GGML_AVX2 preset).</summary>
    public static IReadOnlyList<string> SupportedVariants()
    {
        var list = new List<string>();
        if (Avx512F.IsSupported && Avx512F.VL.IsSupported && Avx512BW.IsSupported && Avx512DQ.IsSupported && Avx512CD.IsSupported) list.Add("avx512");
        if (Avx2.IsSupported && Fma.IsSupported) list.Add("avx2");
        if (Avx.IsSupported) list.Add("avx");
        list.Add("noavx");
        return list;
    }

    /// <summary>Loads ggml-cpu.dll once per process. Returns the variant loaded, or null when none could be loaded.</summary>
    public static string? Preload(string? baseDirectory = null)
    {
        if (Interlocked.Exchange(ref done, 1) == 1) return null;
        var root = baseDirectory ?? AppContext.BaseDirectory;
        if (OperatingSystem.IsLinux()) return PreloadOnLinux(root);
        if (!OperatingSystem.IsWindows()) return null;
        var dir = Path.Combine(root, Folder);
        // ggml-cpu.dll imports ggml-base.dll from the app folder, but Windows looks for it only next to the variant:
        // load it first by full path so the import resolves to the loaded module.
        var ggmlBase = Path.Combine(root, "ggml-base.dll");
        if (File.Exists(ggmlBase) && !NativeLibrary.TryLoad(ggmlBase, out _)) Log.Info($"AI model CPU backend: {ggmlBase} could not be loaded");
        foreach (var variant in SupportedVariants())
        {
            var path = Path.Combine(dir, variant, "ggml-cpu.dll");
            if (File.Exists(path) && NativeLibrary.TryLoad(path, out _))
            {
                Log.Info($"AI model CPU backend: {variant}");
                return variant;
            }
        }
        Log.Info($"AI model CPU backend: no ggml-cpu.dll could be loaded from {dir}");
        return null;
    }

    /// <summary>
    /// On Linux the libraries look for each other only in a folder of the computer they were built on, but one that is loaded already
    /// is taken by its name: so all are loaded here in order, and LLamaSharp is told where the last one is (by itself it would look
    /// for a graphics card with the program vulkaninfo, which hardly anyone has). "llama-cpu" holds all files of each variant there,
    /// because the graphics card build does not load at all without libvulkan.
    /// </summary>
    static string? PreloadOnLinux(string root)
    {
        var card = new[] { root, Path.Combine(root, "runtimes", "linux-x64", "native", "vulkan"), Path.Combine(root, "runtimes", "linux-x64", "native") }
            .FirstOrDefault(d => File.Exists(Path.Combine(d, "libggml-vulkan.so")));
        foreach (var variant in SupportedVariants())
        {
            var cpu = Path.Combine(root, Folder, variant);
            if (!File.Exists(Path.Combine(cpu, "libggml-cpu.so"))) continue;
            if (card != null && Load([(card, "libggml-base.so"), (cpu, "libggml-cpu.so"), (card, "libggml-vulkan.so"), (card, "libggml.so")])) return Use(card, variant, "");
            if (Load([(cpu, "libggml-base.so"), (cpu, "libggml-cpu.so"), (cpu, "libggml.so")])) return Use(cpu, variant, ", no Vulkan");
        }
        Log.Info($"AI model CPU backend: no libggml-cpu.so could be loaded from {Path.Combine(root, Folder)}");
        return null;

        static string Use(string folder, string variant, string more)
        {
            LLama.Native.NativeLibraryConfig.LLama.WithLibrary(Path.Combine(folder, "libllama.so"));
            Log.Info($"AI model CPU backend: {variant}{more}");
            return variant;
        }

        static bool Load((string Folder, string File)[] files)
        {
            var loaded = new Stack<nint>();
            foreach (var (folder, file) in files)
            {
                try { loaded.Push(NativeLibrary.Load(Path.Combine(folder, file))); }
                catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
                {
                    Log.Info($"AI model: {file} cannot be loaded: {ex.Message.Split('\n')[0]}");
                    while (loaded.TryPop(out var library)) NativeLibrary.Free(library);   // the next try has files of the same names
                    return false;
                }
            }
            return true;
        }
    }
}
