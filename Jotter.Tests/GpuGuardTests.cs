using Jotter.Local;
using Whisper.net.LibraryLoader;

namespace Jotter.Tests;

public class GpuGuardTests
{

    [Fact] public void Unknown_memory_size_does_not_block_the_card()
        => Assert.True(new VulkanBackend().HasRoom(100_000));

    [Fact] public void Vulkan_comes_first_and_CUDA_left_over_from_an_older_version_is_never_loaded()
    {
        Assert.Equal([RuntimeLibrary.Vulkan, RuntimeLibrary.Cpu, RuntimeLibrary.CpuNoAvx], ModelHost.WhisperRuntimes(cpuOnly: false));
        Assert.Equal([RuntimeLibrary.Cpu, RuntimeLibrary.CpuNoAvx], ModelHost.WhisperRuntimes(cpuOnly: true));
    }

    /// <summary>WhisperVulkan loads these by name, so a renamed or missing file would only show as "runs on the CPU".</summary>
    [Fact]
    public void WhispersVulkanFiles_AreWhereTheyAreLoadedFrom()
    {
        foreach (var file in WhisperVulkan.Files)
            Assert.True(File.Exists(Path.Combine(AppContext.BaseDirectory, "runtimes", "vulkan", "win-x64", file + ".dll")), file);
    }
}
