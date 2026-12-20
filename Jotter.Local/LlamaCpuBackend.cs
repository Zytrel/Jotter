using System.Runtime.InteropServices;
using System.Runtime.Intrinsics.X86;

using Jotter.Core;

namespace Jotter.Local;

/// <summary>
/// The CUDA build of llama.cpp (ggml.dll) imports ggml-cpu.dll, which ships in four CPU variants with the same file name.
/// They live in "llama-cpu\&lt;variant&gt;\" next to the app. Loading the best one this CPU supports before LLamaSharp starts
/// lets Windows resolve ggml.dll's import to the already loaded module. Their own import of ggml-base.dll is preloaded the same way.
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
        if (!OperatingSystem.IsWindows() || Interlocked.Exchange(ref done, 1) == 1) return null;
        var root = baseDirectory ?? AppContext.BaseDirectory;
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
}
