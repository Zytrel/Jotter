namespace Jotter.Core;

/// <summary>Finds and removes model files that are no longer needed (another model was chosen, or the local AI is off).</summary>
public static class ModelCleanup
{
    /// <summary>
    /// Whisper files (ggml-*.bin) other than the one in use are obsolete, but only once the one in use is complete, so a model is
    /// never removed before its replacement exists. The title/correction model is obsolete when the local AI is off.
    /// Partial downloads (.part) and unknown files are never touched. Sidecar .etag files go with their model.
    /// </summary>
    public static IReadOnlyList<string> FindObsolete(string modelsDir, string keepWhisperFile, bool keepWhisperIsComplete, bool keepLlm, string llmFile)
    {
        var result = new List<string>();
        if (!Directory.Exists(modelsDir)) return result;
        if (keepWhisperIsComplete)
            foreach (var f in Directory.EnumerateFiles(modelsDir, "ggml-*.bin"))
                if (!string.Equals(Path.GetFileName(f), keepWhisperFile, StringComparison.OrdinalIgnoreCase)) result.Add(f);
        var llm = Path.Combine(modelsDir, llmFile);
        if (!keepLlm && File.Exists(llm)) result.Add(llm);
        foreach (var f in result.ToList())
            if (File.Exists(f + ".etag")) result.Add(f + ".etag");
        return result;
    }

    public static void Delete(IEnumerable<string> files)
    {
        foreach (var f in files)
        {
            try { var mb = new FileInfo(f).Length / 1_000_000; File.Delete(f); Log.Info($"Deleted unused model file {Path.GetFileName(f)} ({mb} MB)"); }
            catch (Exception ex) { Log.Error("Could not delete unused model file " + f, ex); }
        }
    }
}
