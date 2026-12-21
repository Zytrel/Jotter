# Release Notes

Notable changes to Jotter for Windows, Android and Wear OS. Newest first. German: [RELEASENOTES.de.md](RELEASENOTES.de.md).

Both files are built into the apps and shown under Settings > Release Notes. Keep them in step: same headings ("## Unreleased" or "## Version (date)") and the same number of entries.

## Unreleased

- Wear OS: "waiting to send / Send now" moved from Settings to the main menu, swiping right goes back one screen instead of leaving the app, and swiping up on the main screen reliably opens the menu.
- Android: "Mic preset" setting (Voice notes, Meetings and lectures, Music and raw sound) picks the microphone and its processing.
- Android: "Sound quality" setting (High: 48 kHz, 160 kbps; Medium: 44.1 kHz, 128 kbps; Low: 32 kHz, 64 kbps) sets sample rate and bitrate, and both can also be adjusted on their own; the free-space estimate follows the bitrate.
- New defaults for new installations. Windows: trim silence on, Groq as the preselected online service, alpha versions off in the update check. Android: cloud service off, audio folder hidden from media apps.
- Windows and Android: About page with version, license, links and credits, and these release notes as a settings page of their own.
- Android: audio processing like on Windows. New recordings are de-clicked, normalized and trimmed (Settings > Processing, each step can be switched off). The note view shows the state on its own line below the date; a step not done yet can be tapped, and Restore brings back the original from the Backup folder. The state is shared with the Windows app through Google Drive.

## 1.1.2-Alpha1 (2026-12-21)

- New look on all platforms: graphite and gold, Newsreader typeface for titles and transcripts.
- Windows: notes grouped by Today, This week, This month, This year and Older; title editable above the transcript.
- Windows: player with waveform coloured by loudness, ±5 seconds and playback speed.
- Windows: settings open as a sheet on the right side of the window; switches instead of check boxes.
- Windows: "Trim silence" option next to "Normalize volume".
- Android: one list with a gold record button, its own recording screen and a note screen with waveform player.
- Android: Transcription Cloud Service page with a main switch and model lists from the provider.
- New file name format without "h": "2026-12-05 1404 - Title". Older names are still read.
- Audio actions stay visible; originals can be restored locally; edit status syncs through Google Drive.

## 1.0.1-Alpha1 (2026-12-20)

- Google Drive sync on Windows and Android with "Sign in with Google", in both directions.
- Read and unread dots sync between devices through Google Drive.
- Windows: cloud icon (pulses while syncing, red when sync fails) and a refresh button.
- Windows: files deleted on Drive go to the Recycle Bin here when unchanged.
- Windows: themed delete question and close question, both with "Don't ask again".
- Windows: search box above the note list.
- Android: redesigned list, player and settings; pull-to-refresh.
- Android: calls and notifications fully muted while recording (optional).
- Wear OS: redesigned app and tile.
- New feather app icon.

## 1.0.0-Alpha3 (2026-12-11)

- Windows: edit a title directly in the list.
- Windows: daily update check with its own Updates settings page, alpha or stable channel, optional automatic updates.
- Windows: less flicker when the main window opens.
- Fixes for Google Drive folders that sync files in while Jotter runs.
- Updated default OpenAI models.

## 1.0.0-Alpha2 (2026-12-08)

- Android app and Wear OS app (record on the watch, send to the phone).
- Windows: model manager, status lights for CPU, GPU and cloud, unread dots in the list.
- Windows: optional backup of originals with an automatic clean-up period.
- Windows: deleted notes go to the Recycle Bin.
- Re-transcribe also updates the title.
- Groq transcripts keep their capital letters.

## 1.0.0-Alpha1 (2026-12-06)

- First public alpha for Windows.
- Transcribes voice recordings locally with Whisper (GPU when available) or with a cloud provider (Groq, OpenAI and others).
- Names each recording by date, time and a short title, keeps the transcript next to it, normalizes the volume and removes recordings without speech.
- English and German interface, light, dark and system theme, tray mode, start with Windows.
