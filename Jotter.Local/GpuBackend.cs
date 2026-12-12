using Jotter.Core;

namespace Jotter.Local;

/// <summary>
/// The graphics card runtime the local models use. CUDA (Nvidia) today; Vulkan can be added as a second implementation,
/// together with its native Whisper and LLamaSharp packages.
/// </summary>
public interface IGpuBackend
{
    /// <summary>Short name for messages and the log, e.g. "CUDA".</summary>
    string Name { get; }
    /// <summary>Why this backend cannot be used on this PC (a message for the user); null when nothing is known against it.</summary>
    string? FindProblem();
    /// <summary>Whether the native library Whisper.net reports as loaded is this backend (it falls back to the CPU silently).</summary>
    bool IsLoadedRuntime(string loadedLibrary);
    /// <summary>True for cards on which "auto" should use the CPU instead.</summary>
    bool PreferCpu(GpuInfo? gpu);
    /// <summary>Runs before the text model (title and corrections) touches its native library.</summary>
    void PrepareTextModel();
}

/// <summary>Nvidia CUDA 12. The user installs the runtime; Jotter does not ship it.</summary>
public sealed class CudaBackend : IGpuBackend
{
    public string Name => "CUDA";

    // The file names checked are the Windows ones; elsewhere the load itself shows whether CUDA works.
    public string? FindProblem()
    {
        if (!OperatingSystem.IsWindows()) return null;
        var missing = CudaRuntime.FindMissing(CudaRuntime.SearchDirectories());
        return missing.Count > 0 ? CudaRuntime.Explain(missing) : null;
    }

    public bool IsLoadedRuntime(string loadedLibrary) => loadedLibrary.Contains("Cuda", StringComparison.OrdinalIgnoreCase);

    public bool PreferCpu(GpuInfo? gpu) => WhisperModels.PreferCpu(gpu?.Name, gpu?.VramMb);

    public void PrepareTextModel() => LlamaCpuBackend.Preload();   // the CUDA build of llama.cpp needs ggml-cpu.dll loaded first
}
