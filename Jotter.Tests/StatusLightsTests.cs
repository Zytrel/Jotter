using Jotter.Core;
using Xunit;

public class StatusLightsTests
{
    static LightInputs Local(bool gpuSpeech = true, bool llm = true) => new(false, false, llm, true, gpuSpeech);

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
