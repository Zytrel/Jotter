namespace Jotter.Core;

public enum Backend { Cpu, Gpu, Cloud }

/// <summary>What the lights need to know about the current settings and loaded models; supplied by the UI at each call.</summary>
/// <param name="LocalTextOnGpu">The local AI model for titles and corrections runs on the graphics card (not merely: there is a card).</param>
public readonly record struct LightInputs(bool TranscribeApi, bool TextApi, bool UseLlm, bool LocalTextOnGpu, bool LocalSpeechOnGpu);

/// <summary>
/// State behind the three status lights (CPU, GPU, Cloud): which backend does the current step and which one failed in the last
/// run. UI independent, so every front end shows the same lights.
/// </summary>
public sealed class StatusLights
{
    /// <summary>What the run is doing right now (null: nothing that uses a backend).</summary>
    public ProgressKind? Activity { get; set; }
    public bool GpuFailed { get; private set; }
    public bool CpuFailed { get; private set; }
    public bool CloudFailed { get; private set; }
    /// <summary>The online service failed in this run: the local model does that step now.</summary>
    public bool TranscribeFellBack { get; private set; }
    public bool TextFellBack { get; private set; }

    /// <summary>A new run starts: forget the failures of the last one.</summary>
    public void ResetFailures() { GpuFailed = CpuFailed = CloudFailed = false; TranscribeFellBack = TextFellBack = false; }

    public void MarkCloudFailed(bool text) { CloudFailed = true; if (text) TextFellBack = true; else TranscribeFellBack = true; }
    public void MarkGpuFailed() => GpuFailed = true;

    /// <summary>
    /// The backend that does the current step: the online service when it is switched on for that step and has not failed in
    /// this run; otherwise the local model of that step. Each local model follows its own device: the speech model is on the CPU
    /// on old or small cards, and the AI model for titles and corrections is on the CPU while the speech model needs a small card.
    /// Without the AI model the simple title is made on the CPU.
    /// </summary>
    public Backend? Current(LightInputs i)
    {
        if (Activity is not { } a) return null;
        var text = a is ProgressKind.Correcting or ProgressKind.Titling or ProgressKind.LoadingLlm;
        var work = a is ProgressKind.Transcribing or ProgressKind.Correcting or ProgressKind.Titling or ProgressKind.LoadingModel or ProgressKind.LoadingLlm;
        if (!work) return null;
        if (a is not (ProgressKind.LoadingModel or ProgressKind.LoadingLlm) && (text ? i.TextApi && !TextFellBack : i.TranscribeApi && !TranscribeFellBack)) return Backend.Cloud;
        return (text ? i.UseLlm && i.LocalTextOnGpu : i.LocalSpeechOnGpu) ? Backend.Gpu : Backend.Cpu;
    }

    /// <summary>Marks the backend that was working when something failed.</summary>
    public void MarkFailed(LightInputs i)
    {
        switch (Current(i))
        {
            case Backend.Cloud: CloudFailed = true; break;
            case Backend.Gpu: GpuFailed = true; break;
            case Backend.Cpu: CpuFailed = true; break;
            default:   // failed outside of a step (e.g. while reading the file): blame the backend of the speech step
                if (i.TranscribeApi && !TranscribeFellBack) CloudFailed = true; else if (i.LocalSpeechOnGpu) GpuFailed = true; else CpuFailed = true;
                break;
        }
    }
}
