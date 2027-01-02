using Jotter.Core;

namespace Jotter.Desktop;

/// <summary>How recordings become text, as chosen at the first start.</summary>
public enum TranscribeWay { OnThisPc, Cloud, Off }

/// <summary>What the user chose at the first start.</summary>
public sealed record WelcomeChoice(TranscribeWay Way, string Folder);

// The first start: one page with the notice about the alpha version, the audio folder and the question how recordings become text.
public sealed partial class MainPresenter
{
    /// <summary>The audio folder offered to a new installation: "Jotter" in the user's documents.</summary>
    static string DefaultFolder() => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments, Environment.SpecialFolderOption.DoNotVerify), "Jotter");

    /// <summary>
    /// Asks a new installation once. Until "Get started" nothing is created or read; a page that was closed comes again at the
    /// next start. An installation that has a folder already keeps it and is not asked.
    /// </summary>
    async Task WelcomeAsync()
    {
        if (await view.WelcomeAsync(defaultFolder) is not { } choice || Ending) return;
        try { Directory.CreateDirectory(choice.Folder); }
        catch (Exception ex)
        {
            Log.Error("The audio folder could not be created: " + choice.Folder, ex);
            await view.AskAsync(ex.Message, owned: false);
            return;
        }
        settings.Folder = choice.Folder;
        settings.AlphaNoticeShown = true;
        settings.AutoTranscribe = choice.Way == TranscribeWay.OnThisPc;
        recordingCount = null;
        Save();
        Log.Info("First start: transcription " + choice.Way);
        UpdatePauseUi();
        if (choice.Way != TranscribeWay.Cloud) return;
        await OpenSettingsAsync(false, openOnline: true);
        // Without a service and key nothing is switched on: the recordings must not go to the local model instead, which would be downloaded for it.
        if (Ending || !settings.Api.TranscribeEnabled) return;
        settings.AutoTranscribe = true;
        Save();
        UpdatePauseUi();

        void Save() { try { SaveSettings(); } catch (Exception ex) { Log.Error("Saving the settings failed", ex); } }
    }
}
