using Jotter.Local;

public class ModelManagerTests : IDisposable
{
    readonly string dir = Directory.CreateTempSubdirectory("jotter-mm").FullName;
    public void Dispose() => Directory.Delete(dir, true);
    static LocalModel Model(string id) => ModelManager.Catalog.First(m => m.Id == id);

    [Fact] public void Catalog_has_every_whisper_model_and_the_llm()
    {
        Assert.Equal(WhisperModels.All.Count + 1, ModelManager.Catalog.Count);
        Assert.All(ModelManager.Catalog, m => Assert.StartsWith("https://", m.Url));
    }

    [Fact] public void Downloaded_lists_only_existing_files_not_partial_downloads()
    {
        File.WriteAllText(Path.Combine(dir, Model("small").FileName), "x");
        File.WriteAllText(Path.Combine(dir, Model("base").FileName + ".part"), "x");
        Assert.Equal(["small"], ModelManager.Downloaded(dir).Select(m => m.Id));
    }

    [Fact] public void Delete_removes_file_etag_and_part()
    {
        var m = Model("small"); var p = ModelManager.PathOf(dir, m);
        File.WriteAllText(p, "x"); File.WriteAllText(p + ".etag", "t"); File.WriteAllText(p + ".part", "x");
        ModelManager.Delete(dir, m);
        Assert.Empty(Directory.GetFiles(dir));
    }

    [Fact] public void Used_local_only()
    {
        Assert.Equal(new[] { "large-v3-turbo", "small", ModelManager.LlmId }.Order(),
            ModelManager.Used("large-v3-turbo", "small", true, false, "never").Order());
        Assert.Equal(["medium"], ModelManager.Used("medium", null, false, false, "ask"));
    }

    [Theory]
    [InlineData("ask", true)]
    [InlineData("always", true)]
    [InlineData("never", false)]
    public void Used_online_counts_the_local_speech_model_only_as_stand_in(string fallbackMode, bool used)
    {
        var set = ModelManager.Used("small", null, true, true, fallbackMode);
        Assert.Equal(used, set.Contains("small"));
        Assert.Contains(ModelManager.LlmId, set);   // it also makes the titles of the service again
    }
}
