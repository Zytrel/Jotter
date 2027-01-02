using Jotter.Linux;
using Jotter.Local;

// Started by Jotter only; on its own there is nothing to do.
if (args.Length >= 3 && args[0] == HostProcess.Argument)
{
    var card = new LinuxGpuDetector();
    VideoMemory.OtherSystem = card.UsedMb;
    HostProcess.RunHelper(args, new VulkanBackend(() => card.Detect()?.VramMb));
}
