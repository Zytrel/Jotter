using Jotter.Local;
using Xunit;

namespace Jotter.Tests;

public class GpuGuardTests : IDisposable
{
    readonly string dir = Directory.CreateTempSubdirectory("jotter-gpu").FullName;
    public void Dispose() => Directory.Delete(dir, true);

    [Fact] public void Marker_exists_only_while_the_card_works()
    {
        var file = Path.Combine(dir, "gpu-running");
        Assert.False(GpuMarker.Init(file));
        var outer = GpuMarker.Enter();
        using (GpuMarker.Enter()) Assert.True(File.Exists(file));
        Assert.True(File.Exists(file));   // still one run
        outer.Dispose(); outer.Dispose();
        Assert.False(File.Exists(file));
    }

    [Fact] public void A_marker_left_behind_is_reported_once()
    {
        var file = Path.Combine(dir, "gpu-running");
        File.WriteAllText(file, "x");
        Assert.True(GpuMarker.Init(file));
        Assert.False(GpuMarker.Init(file));
    }

    [Fact] public void Unknown_memory_size_does_not_block_the_card()
        => Assert.True(new VulkanBackend().HasRoom(100_000));
}
