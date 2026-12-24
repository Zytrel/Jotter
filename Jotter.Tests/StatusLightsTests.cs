using Jotter.Core;

public class StatusLightsTests
{
    static LightInputs Local(bool gpuSpeech = true, bool llm = true, bool gpuText = true) => new(false, false, llm, gpuText, gpuSpeech);

    [Fact] public void IdleShowsNothing() => Assert.Null(new StatusLights().Current(Local()));

    [Fact] public void LocalSpeechFollowsItsDevice()
    {
        var l = new StatusLights { Activity = ProgressKind.Transcribing };
        Assert.Equal(Backend.Gpu, l.Current(Local(gpuSpeech: true)));
        Assert.Equal(Backend.Cpu, l.Current(Local(gpuSpeech: false)));
    }

    [Fact] public void TextStepUsesGpuOnlyWithLlmAndCard()
    {
        var l = new StatusLights { Activity = ProgressKind.Titling };
        Assert.Equal(Backend.Gpu, l.Current(Local()));
        Assert.Equal(Backend.Cpu, l.Current(Local(llm: false)));
    }

    // A 4 GB card: the speech model has the card, the AI model for titles and corrections runs on the CPU.
    [Theory]
    [InlineData(ProgressKind.LoadingLlm)]
    [InlineData(ProgressKind.Correcting)]
    [InlineData(ProgressKind.Titling)]
    public void TextStepFollowsTheTextModelNotTheSpeechModel(ProgressKind step)
    {
        var l = new StatusLights { Activity = step };
        Assert.Equal(Backend.Cpu, l.Current(Local(gpuSpeech: true, gpuText: false)));
        Assert.Equal(Backend.Gpu, l.Current(Local(gpuSpeech: false, gpuText: true)));
        l.Activity = ProgressKind.Transcribing;
        Assert.Equal(Backend.Gpu, l.Current(Local(gpuSpeech: true, gpuText: false)));
    }

    [Fact] public void FailedTextStepBlamesTheTextModelsDevice()
    {
        var l = new StatusLights { Activity = ProgressKind.Titling };
        l.MarkFailed(Local(gpuSpeech: true, gpuText: false));
        Assert.True(l.CpuFailed);
        Assert.False(l.GpuFailed);
    }

    [Fact] public void ApiIsShownUntilItFailsThenLocalTakesOver()
    {
        var l = new StatusLights { Activity = ProgressKind.Transcribing };
        var api = new LightInputs(true, false, true, true, false);
        Assert.Equal(Backend.Cloud, l.Current(api));
        l.MarkCloudFailed(text: false);
        Assert.True(l.CloudFailed);
        Assert.Equal(Backend.Cpu, l.Current(api));
    }

    [Fact] public void ModelLoadingNeverCountsAsCloud()
    {
        var l = new StatusLights { Activity = ProgressKind.LoadingModel };
        Assert.Equal(Backend.Cpu, l.Current(new LightInputs(true, true, true, true, false)));
    }

    [Fact] public void FailureOutsideAStepBlamesTheSpeechBackend()
    {
        var l = new StatusLights();
        l.MarkFailed(new LightInputs(true, false, false, false, false));
        Assert.True(l.CloudFailed);
        var m = new StatusLights(); m.MarkFailed(Local(gpuSpeech: true));
        Assert.True(m.GpuFailed);
        var c = new StatusLights(); c.MarkFailed(Local(gpuSpeech: false));
        Assert.True(c.CpuFailed);
    }

    [Fact] public void NewRunForgetsFailures()
    {
        var l = new StatusLights();
        l.MarkCloudFailed(true); l.MarkGpuFailed();
        l.ResetFailures();
        Assert.False(l.CloudFailed); Assert.False(l.GpuFailed); Assert.False(l.TextFellBack);
    }
}
