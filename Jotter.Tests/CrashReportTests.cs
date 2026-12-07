using Jotter.App;
using Xunit;

public class CrashReportTests
{
    [Fact]
    public void NamesTheErrorAndTheLogFile()
    {
        var text = CrashReport.Text(new InvalidOperationException("boom"), @"C:\logs\jotter.log");
        Assert.Contains("InvalidOperationException: boom", text);
        Assert.Contains(@"C:\logs\jotter.log", text);
    }

    [Fact]
    public void AlphaNoticeIsNotShownYetForNewSettings() => Assert.False(new Settings().AlphaNoticeShown);
}
