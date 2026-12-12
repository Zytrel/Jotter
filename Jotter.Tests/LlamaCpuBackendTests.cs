using Jotter.Core;
using Jotter.Local;
using Xunit;

public class LlamaCpuBackendTests
{
    [Fact] public void Variants_always_end_with_the_noavx_fallback()
    {
        var v = LlamaCpuBackend.SupportedVariants();
        Assert.Equal("noavx", v[^1]);
        Assert.Equal(v.Count, v.Distinct().Count());
        Assert.All(v, x => Assert.Contains(x, new[] { "avx512", "avx2", "avx", "noavx" }));
    }

    /// <summary>Regression: without ggml-cpu.dll the CUDA build's ggml.dll could not load, so the AI model never worked.</summary>
    [Fact] public void App_output_ships_every_cpu_variant()
    {
        var csproj = File.ReadAllText(Path.Combine(RepoRoot(), "Jotter.App", "Jotter.App.csproj"));
        Assert.Contains("ggml-cpu.dll", csproj);
        Assert.Contains(LlamaCpuBackend.Folder, csproj);
    }

    static string RepoRoot()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d != null && !File.Exists(Path.Combine(d.FullName, "Jotter.sln"))) d = d.Parent;
        return d?.FullName ?? throw new DirectoryNotFoundException("Jotter.sln");
    }
}
