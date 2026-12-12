using Jotter.Core;
using Jotter.Local;
using Xunit;

public class CudaRuntimeTests : IDisposable
{
    readonly string dir = Directory.CreateTempSubdirectory("jotter-cuda").FullName;
    public void Dispose() => Directory.Delete(dir, true);

    [Fact] public void Reports_all_dlls_missing_in_an_empty_folder()
        => Assert.Equal(CudaRuntime.RequiredDlls, CudaRuntime.FindMissing([dir]));

    [Fact] public void Finds_dlls_spread_over_several_folders()
    {
        var other = Directory.CreateDirectory(Path.Combine(dir, "bin")).FullName;
        File.WriteAllText(Path.Combine(dir, "cudart64_12.dll"), "x");
        File.WriteAllText(Path.Combine(other, "cublas64_12.dll"), "x");
        Assert.Equal(["cublasLt64_12.dll"], CudaRuntime.FindMissing([dir, other, "", "Z:\\does-not-exist"]));
    }

    [Fact] public void Explanation_names_the_missing_files()
        => Assert.Contains("cudart64_12.dll", CudaRuntime.Explain(["cudart64_12.dll"]));

    [Fact] public void Explanation_links_to_the_cuda_archive()
        => Assert.Contains("https://developer.nvidia.com/cuda-toolkit-archive", CudaRuntime.Explain(["cudart64_12.dll"]));
}
