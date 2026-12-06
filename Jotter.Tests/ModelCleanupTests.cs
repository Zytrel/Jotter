using Jotter.Core;
using Xunit;

public class ModelCleanupTests : IDisposable
{
    readonly string dir = Directory.CreateTempSubdirectory("jotter-models").FullName;
    public void Dispose() => Directory.Delete(dir, true);
    void Touch(string name) => File.WriteAllText(Path.Combine(dir, name), "x");
    string[] Names(IEnumerable<string> f) => f.Select(Path.GetFileName).OfType<string>().OrderBy(x => x).ToArray();

    [Fact] public void Other_whisper_models_are_obsolete_once_the_chosen_one_is_complete()
    {
        Touch("ggml-Small.bin"); Touch("ggml-Small.bin.etag"); Touch("ggml-LargeV3Turbo.bin"); Touch("ggml-Base.bin.part"); Touch("notes.txt");
        Assert.Equal(["ggml-LargeV3Turbo.bin"], Names(ModelCleanup.FindObsolete(dir, "ggml-Small.bin", true, true, "llm.gguf")));
    }

    [Fact] public void Nothing_is_removed_while_the_chosen_model_is_missing_or_incomplete()
    {
        Touch("ggml-LargeV3Turbo.bin");
        Assert.Empty(ModelCleanup.FindObsolete(dir, "ggml-Small.bin", false, true, "llm.gguf"));
    }

    [Fact] public void Llm_model_is_obsolete_only_when_local_ai_is_off_and_takes_its_etag()
    {
        Touch("llm.gguf"); Touch("llm.gguf.etag");
        Assert.Empty(ModelCleanup.FindObsolete(dir, "ggml-Small.bin", false, true, "llm.gguf"));
        Assert.Equal(["llm.gguf", "llm.gguf.etag"], Names(ModelCleanup.FindObsolete(dir, "ggml-Small.bin", false, false, "llm.gguf")));
    }

    [Fact] public void Delete_removes_the_files()
    {
        Touch("a.bin");
        ModelCleanup.Delete([Path.Combine(dir, "a.bin")]);
        Assert.Empty(Directory.GetFiles(dir));
    }
}
