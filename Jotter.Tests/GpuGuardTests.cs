using Jotter.Local;
using Xunit;

namespace Jotter.Tests;

public class GpuGuardTests
{

    [Fact] public void Unknown_memory_size_does_not_block_the_card()
        => Assert.True(new VulkanBackend().HasRoom(100_000));
}
