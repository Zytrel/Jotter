using Jotter.App;
using Jotter.Local;

// Started by Jotter only; on its own there is nothing to do.
if (args.Length >= 3 && args[0] == HostProcess.Argument)
    HostProcess.RunHelper(args, new VulkanBackend(() => new WindowsGpuDetector().Detect()?.VramMb));
