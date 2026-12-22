using System.Runtime.InteropServices;

using Jotter.Core;

namespace Jotter.Local;

/// <summary>The graphics card runtime the local models use: Vulkan, which works with the driver of any current card.</summary>
public interface IGpuBackend
{
    /// <summary>Short name for messages and the log, e.g. "Vulkan".</summary>
    string Name { get; }
    /// <summary>Why this backend cannot be used on this PC (a message for the user); null when nothing is known against it.</summary>
    string? FindProblem();
    /// <summary>Whether the native library Whisper.net reports as loaded is this backend (it falls back to the CPU silently).</summary>
    bool IsLoadedRuntime(string loadedLibrary);
    /// <summary>True for cards on which "auto" should use the CPU instead.</summary>
    bool PreferCpu(GpuInfo? gpu);
    /// <summary>
    /// False when the card is known to have less free video memory than that. Running out of it can end the whole process
    /// inside the driver, which no exception handling catches, so it is checked before.
    /// </summary>
    bool HasRoom(long neededMb);
    /// <summary>Runs before the text model (title and corrections) touches its native library.</summary>
    void PrepareTextModel();
}

/// <param name="totalVideoMemoryMb">Size of the card's memory; null (or a null result): the free memory is unknown.</param>
public sealed class VulkanBackend(Func<long?>? totalVideoMemoryMb = null) : IGpuBackend
{
    public string Name => "Vulkan";

    public string? FindProblem()
    {
        var library = OperatingSystem.IsWindows() ? "vulkan-1.dll" : "libvulkan.so.1";
        if (!NativeLibrary.TryLoad(library, out var handle))
            return $"Vulkan is not available on this PC (missing: {library}). It comes with the graphics driver.";
        NativeLibrary.Free(handle);
        return null;
    }

    public bool IsLoadedRuntime(string loadedLibrary) => loadedLibrary.Contains("Vulkan", StringComparison.OrdinalIgnoreCase);

    public bool PreferCpu(GpuInfo? gpu) => WhisperModels.PreferCpu(gpu?.Name, gpu?.VramMb);

    public bool HasRoom(long neededMb)
    {
        if (totalVideoMemoryMb?.Invoke() is not { } total || VideoMemory.UsedMb() is not { } used) return true;
        if (total - used >= neededMb) return true;
        Log.Info($"Video memory: {total - used} MB of {total} MB free, {neededMb} MB needed");
        return false;
    }

    public void PrepareTextModel() => LlamaCpuBackend.Preload();   // the GPU build of llama.cpp needs ggml-cpu.dll loaded first
}
