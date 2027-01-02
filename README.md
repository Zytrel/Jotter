<p align="center"><img src="docs/icon.png" alt="Jotter" width="128"></p>

# Jotter

English | [Deutsch](README.de.md)

Jotter tidies your voice notes automatically. It is a Windows app (WPF, .NET 10) with a dark "graphite and gold" design, optional Google Drive sync, and an Android and a Wear OS app that record on the go.

The Windows app: Once you have chosen an audio folder, it processes every recording in it that has no proper name yet when the app opens:

1. Transcribes it locally with Whisper (graphics card via Vulkan, otherwise CPU).
2. Deletes recordings without speech.
3. Backs up the original recording (settings option, on by default; see below), then normalizes the loudness.
4. Creates a short title locally with a small local AI model (Qwen2.5 3B via LLamaSharp, no cloud service). If the model is unavailable or switched off in the settings, a rule-based title is used.
5. Marks words Whisper was unsure about as `(“word”?)` in the transcript (German: `(„Wort“?)`) and the local AI model corrects them, keeping the original: `correctedword (“word”?)`. A correction is discarded if it differs too much from the original. In the app these passages have a dotted gold line: a click (or tap) keeps the correction and removes the mark.
6. Renames the file to `YYYY-MM-DD HHmm (n) - Title.m4a` and writes the transcript to a `.txt` file next to it. The first recording of a minute has no counter; further ones get `(2)`, `(3)`, ...

The first start shows one page: how recordings become text (on this PC, with a cloud service, or not at all) and the audio folder, filled in with `Documents\Jotter`; any other folder can be chosen there or later in the settings. Until you click "Get started" nothing is created, scanned, watched, renamed, normalized or deleted; without a folder the status line says so. A folder you chose earlier is kept; if it disappears later, Jotter asks you to pick a new one.

**Backup:** with "Back up original recordings" on (default), each recording is copied unchanged to a `Backup` folder inside the audio folder (or a folder you choose) before its loudness is normalized or it is deleted for having no speech. Whatever Jotter deletes (also with the Delete button, including the transcript) goes to the Recycle Bin. Before the Delete button moves a note there, Jotter asks; tick "Don't ask again" to skip the question (switch it back on in the settings under Files). If the copy fails, the recording is left untouched and retried. Files in the backup folder are never processed. This needs about as much extra disk space as the recordings; switch it off in the settings if you do not want it. Optionally, "Delete backups older than N days/weeks/months" removes old backups permanently (off by default; counted from when the copy was made; checked at start and daily; only audio files directly in the backup folder).

The gear button in the header opens the settings (a sheet at the right edge of the window, with pages such as General, Files, Tuning, Online services, Google Drive and Updates): interface language, speech recognition language, audio folder (or a Google Drive folder, see below), theme (light, dark, as the system, four in colors or your own colors), what happens when the window is closed and whether Jotter starts in the tray or with Windows (see Tray), and the model/device choice. The three small status lights in the header (GPU, CPU, Cloud) pulse in gold while that part is working, and show a red x if something failed in the last run.

The UI shows the list of notes grouped by date (Today, Yesterday, This week, This month, This year, Older; an unread dot marks new notes), and for the selected note its title (click to edit; Enter or "Save changes" renames the files), the transcript (you can edit it; "Save changes" or Ctrl+S saves it, and Jotter asks before unsaved edits are lost) and a player with a waveform colored by loudness, a position bar, 5-second back and forward buttons and playback speed. Re-transcribe and Delete are next to the title. Old names that still end the time with `h` are still read, and are converted when a note gets a new title. Named recordings that have no transcript yet get a transcript, without being renamed. The UI language is English or German (default: English); the speech language can be auto-detected or set.

> The app renames and deletes files fully automatically. Try it on a copy of your folder first.

![Jotter main window (dark theme)](docs/screenshots/main-dark.png)

*The main window: notes grouped by date on the left; title, transcript and player with waveform on the right. All notes shown are made-up demo data.*

![Settings, General page (dark theme)](docs/screenshots/settings-dark.png)

## Features at a glance

- Daily check for new Jotter versions (alpha or stable channel) with automatic update (on by default, can be switched off in the settings).
- New dark "graphite and gold" design, with notes grouped by date and a player with waveform, 5-second skip and playback speed.
- Fully automatic pipeline: local Whisper transcription, silence removal, loudness normalization, local or cloud title and correction, renaming to `YYYY-MM-DD HHmm (n) - Title.m4a` (see above).
- Model manager (download, re-download, delete) and a daily update check for the local models (it asks before downloading anything).
- Optional cloud backends (OpenAI, Groq, Google Gemini, Deepgram, AssemblyAI, Anthropic, custom OpenAI-compatible), off by default; keys are stored encrypted (DPAPI).
- Three status lights (GPU, CPU, Cloud) show which part is working and show a red x on failure.
- Backups of original recordings, with an optional automatic prune period.
- Tray icon with optional background watching, start minimized and autostart with Windows.
- Record button over the note list, shown while a microphone is connected: records with a microphone of your choice, in stereo when it delivers it; the recording becomes a new note. Sound quality and microphone are in the settings under Tuning. If Jotter or the computer stops meanwhile, what was recorded is saved at the next start.
- Editable transcript, unread indicator (green dot) for new notes, audio position bar, Re-transcribe, Rename and Delete.
- Highlights the passage being heard while a recording plays, and shows longer pauses in the waveform. "Skip silence during playback" (Settings > General > Player, off by default) jumps over them; the recording itself stays unchanged.
- Remove noise (hiss, hum, fans) from a recording, by hand or for all new ones; Restore brings the original back.
- Add audio files with the button above the list or by dropping them on the window. The files stay where they are; the copies keep their name as the title and are transcribed.
- Undo for a few seconds after a note was deleted.
- Search box above the list (Ctrl+F): filters the notes by date, time, title and transcript text; every word must match, case and accents do not matter.
- Dark, light or system theme, four themes in colors (Ink, Aurora, Sunset, Sage) or your own colors, each in two styles: "Classic" and "Modern" (from the Android fork by Fabloan); English and German interface.
- Optional Google Drive sync of your notes, shared with the Android app (see Google Drive).
- Android app and Wear OS recorder in the same repository (see Other platforms).

## Other platforms

The **Android app** in [`android/`](android) (dark or light UI, one list of notes with a gold record button and a player with waveform, transcription on the phone or in the cloud, optional Google Drive sync with the same `Jotter` folder as the Windows app, watch recordings processed in the background) is described in [docs/android.md](docs/android.md) and [docs/android-google-drive.md](docs/android-google-drive.md). The **Wear OS app** in [`wear/`](wear) records on the watch (record button, pause, discard, save; app and tile) and sends the recordings to the phone app ([protocol](docs/wear-protocol.md)). Both are still alpha and are not offered as ready-made APKs here: build them from source ([how to](docs/android.md#build-and-install)). Platform plan: [docs/cross-platform.md](docs/cross-platform.md).

## Requirements

- Windows x64. The installer includes the .NET runtime; only a self-built or zipped version needs the [.NET 10 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/10.0)
- Optional, for GPU speed: a graphics card with a current driver (nothing else to install; otherwise Whisper runs on the CPU)
- The first run downloads the Whisper model (by default chosen from your graphics card's video memory, e.g. "small" about 470 MB for a 4 GB card, "large-v3-turbo" about 1.6 GB for 8 GB or more) and the title/correction model (about 2 GB) once. Parakeet v3 by NVIDIA (about 670 MB, 25 European languages) can be chosen instead of Whisper in the settings: much faster on the CPU.
- Debug and Release builds keep separate settings and logs (Debug: `%APPDATA%\Jotter\Debug\settings.json` and `%LOCALAPPDATA%\Jotter\Debug\jotter.log`; Release: the original files). On its first start the Debug build copies the existing settings once. Downloaded models are shared.

## Models and settings

- Settings, "Manage models…": lists the downloaded local models (speech models and the AI model) with **Re-download** and **Delete**. Delete asks first, and a model that is in use while recordings are processed cannot be deleted or re-downloaded.
- Settings, "Benchmark…": measures how long each downloaded speech model takes for a minute of speech on this PC, on the graphics card and on the CPU. It measures speed only, and downloads nothing by itself.
- Settings: choose the speech model (tiny, base, small, medium, large-v3-turbo, large-v3, parakeet-v3 or automatic) and the compute device (automatic, graphics card only, CPU only). Transcription never blocks the window. If the graphics card does not answer within a time limit, Jotter switches to the CPU, tells you and remembers it.
- Once a day at startup Jotter checks (a small header request, no download) whether newer versions of the chosen models exist and asks before downloading anything; the old model stays in use until the new one is complete. Can be switched off in the settings. It is skipped for any task where you chose an API backend: those local models are then neither checked nor downloaded.

## Installation

Download `Jotter-Setup-v<version>-Release.exe` from the [Releases](https://github.com/Zytrel/Jotter/releases) page and run it. It installs per user by default (no admin rights needed) and includes the .NET runtime, so nothing else has to be installed. Settings, models and logs are kept when you uninstall. To build the installer yourself: `pwsh installer/build-installer.ps1 [-Configuration Release|Debug]` (needs the .NET 10 SDK and [Inno Setup 6](https://jrsoftware.org/isinfo.php)).

## Re-transcribe

The **Re-transcribe** button creates the transcript of the selected note again (and runs the correction), makes a new title and renames the recording and its transcript to match (the date and time in the name stay; older name formats are converted to the current one). Audio processing that is switched on but missing on this recording (for example trimming silence) is done first; restored recordings stay as they are. If no speech is found, the old transcript and the name are kept. Named recordings that only lack a transcript still get just the transcript, without renaming.

## API providers (optional, off by default)

Settings, page "Online services": you can use an online provider instead of the local models, separately for transcription and for titles/corrections. Each provider has its own endpoint, models and key (shown for the one you pick), with defaults you can override; a small **?** next to each property explains it on hover (what it is, cost / free tier, privacy). "How to get API keys" on that page lists the providers with a link to the page that creates the key.

"Use Cloud for long recordings (>2m) only" (below "Transcription" on that page, off by default) sends only recordings of 2 minutes or more to the online service and leaves the shorter ones to the local model. It is greyed out while "Transcription" is off, because everything is transcribed on this PC then. Titles follow their own setting: with a provider for "Titles and corrections", "Local AI for titles and corrections" (page "Transcription") is greyed out and only stands in when the service fails.

| Provider | Transcription | Titles/corrections | Notes |
|---|---|---|---|
| Groq | yes (`whisper-large-v3-turbo`) | yes (`qwen/qwen3.8-27b`) | OpenAI-compatible API |
| Google Gemini | yes (`gemini-3.5-flash-lite`) | yes (`gemini-3.5-flash-lite`) | audio sent inline |
| OpenAI | yes (`gpt-transcribe`) | yes (`gpt-6-luna`) | OpenAI-compatible API |
| Anthropic | no (no speech-to-text) | yes (`claude-haiku-5-5`) | titles/corrections only |
| AssemblyAI | yes (provider default model) | no | upload, then polling |
| Deepgram | yes (`nova-3`) | no | transcription only |
| Custom OpenAI-compatible | yes | yes | e.g. Azure OpenAI (paste the full deployment URL), LM Studio, Ollama |

Defaults for endpoints and models can change over time; they are only presets and can be overwritten. Switching a provider on asks for confirmation: the audio (transcription) or the transcript text (titles/corrections) is then sent to that provider, and free tiers may use data to improve the provider's products. API keys are stored encrypted with Windows DPAPI for your user and are never logged. Only `https` endpoints are accepted (`http` only for localhost). If an API call fails, Jotter uses the local model and shows a warning. API transcripts have no "unclear word" marks. Long notes may exceed provider upload limits (then the local model is used).

## Google Drive (optional)

Settings, "Google Drive": choose your local **audio folder** first, then tick "Use Google Drive" and click **Sign in with Google** (your browser opens; nothing else to set up). Jotter uses the folder **Jotter** in your My Drive (the Android app uses the same one; it is created if missing). The audio folder is the local copy of it, synced both ways: recordings and transcripts that are already in the audio folder are uploaded once when you switch Drive on (same names are not duplicated), and new Drive files are downloaded into it.

- At the start of every run (and every 2 minutes while Jotter is open or processing in the background) new recordings are downloaded from the Drive folder and processed as usual. A recording that the phone has already transcribed, but without any audio processing, gets the processing that is switched on here; its text and title stay.
- Afterwards the renamed/normalized recordings and the transcripts are uploaded to the same folder. Renaming, deleting and re-transcribing in Jotter are synced as well.
- Nothing is deleted for good: notes you remove (and recordings without speech) go to the Drive trash. A file deleted on Drive goes to the Recycle Bin on your PC (if you did not change it since the last sync; otherwise it stays and is uploaded again). If a file was changed on both sides (or a different local file with the same name exists), the **newer version wins** (the later edit, not the later upload); the older local version is kept in `.replaced` inside the working copy (never synced). Sub-folders are not scanned.
- "Save transcripts as Google Docs" (off by default, the same on all your devices) also keeps every transcript as a Google Doc in the sub-folder `Transcripts`. Existing transcripts follow bit by bit, 25 per sync. One way only: a changed transcript is written over its doc, a new title renames it, a deleted note moves it to the Drive trash; edits in the doc do not come back. To keep an edited doc, move it out of the folder. When you switch the option off, Jotter asks whether the docs stay or go to the Drive trash; the folder goes too if nothing else is in it. Jotter does not see files you put there yourself, so move those out first.
- If the sync fails (offline, sign-in expired), local processing continues and a warning with a log link is shown.
- Switching Drive off leaves the audio folder as it is; nothing is deleted. If you put the audio folder inside the "Google Drive for desktop" folder, Jotter warns, because both would sync it.

**What Jotter can see.** Jotter asks only for the Google scope `drive.file` ("files created by this app"): it sees the `Jotter` folder and the files in it that Jotter or the Jotter Android app created, and nothing else in your Drive. Files that you drop into that folder by hand are not visible to this scope. If you want to use a folder of your own choice, install Google's Drive for desktop and point the audio folder at it instead; that works without signing in.

The sign-in is the OAuth "installed app" flow (system browser, loopback redirect, PKCE). The sign-in token is stored encrypted with Windows DPAPI for your user and is never logged. "Sign out" also revokes it at Google. Recordings are only exchanged between your PC and your own Drive; with the optional API backends switched on, audio/text goes to those providers as described above.

**Own Google client (advanced, for forks).** Jotter has the client of the Jotter Google Cloud project compiled in (`GoogleClientConfig`); the build reads it from a git-ignored `google-client.json` in the repository root (never committed) and embeds it lightly obfuscated, so nothing has to be shipped next to the exe. To use your own project instead: create a project, enable the **Google Drive API**, set up the OAuth consent screen (External, scope `drive.file`, your account as test user), create an OAuth client of type **Desktop app**, and either enter its id and secret under "Advanced" in the Drive dialog, import its downloaded JSON there, put it next to `Jotter.App.exe` as `google-client.json`, or set `JOTTER_GOOGLE_CLIENT_ID` and `JOTTER_GOOGLE_CLIENT_SECRET`. A desktop client's secret is not confidential in Google's model. Note that `drive.file` only sees files created by the same Google Cloud project, so the Android app and the PC must use clients of the same project to share the folder.

## Updates

Jotter looks once a day for a newer version (one GET of the public GitHub release list of `Zytrel/Jotter`; nothing about you is sent). A new version is shown as a popup (with "Don't show again" for that version), as a hint in the settings and as an entry in the tray menu. In the settings (the "Updates" page) you can

- switch the check off, and press "Check now" for an immediate check,
- choose the release channel: "Release" (default) offers releases only, "Beta" offers betas and releases, "Alpha" offers every version. An older version than the installed one is never offered,
- "Install updates automatically" (on by default, switch it off here): Jotter downloads the installer (`Jotter-Setup-v<Version>-Release.exe`), verifies size and SHA-256 checksum against GitHub, closes itself, installs silently and starts again. Without a checksum from GitHub nothing is installed automatically (the release page opens instead). The Debug build only notifies.

The Android app has the same page and the same choices, see [docs/android.md](docs/android.md#updates).

## Tray

The tray icon is always shown while Jotter runs; like the window and taskbar icon it is dark while the dark theme is shown. While the window is open, the audio folder is watched, so recordings that are copied or synced in later are processed too. Settings for the tray and for starting Jotter:

1. **Move to the tray when the window is closed** (default: on). Off: closing ends the app.
2. **Stay active in the tray (keep transcribing with local model)** (only if 1 is on; default: off). On: Jotter keeps watching the audio folder and transcribes new recordings (after a short quiet period). Off: while hidden, Jotter uses neither the processor nor the graphics card for transcribing. Recordings that go to an online service are still transcribed there; their audio processing, and a title by the local AI model, follow when you open Jotter again. All other recordings wait until then. If processing is running when you close in this mode, Jotter asks whether to finish in the background or keep the window open. Tick "Don't ask again" to remember the answer; you can change it later in the settings under **Closing while processing** (Ask, Move to the tray and finish, Keep the window open).

3. **Start minimized in the tray** (only if 1 is on; default: off). On: Jotter starts hidden in the tray on every start; off: the window is shown. It is independent of the next option.
4. **Run at startup** (default: off). Starts Jotter when you sign in to Windows (a value under `HKCU\...\Run`, no admin rights). The Debug build uses its own entry.

The header has an **Auto-transcribe** switch (also in the tray menu). It is **off on the very first start**; switch it on to process new recordings automatically. The setting is saved. Switching it off aborts everything at once, including the file being processed; nothing is left half-done (the recording, its name and any existing transcript stay unchanged) and the file is processed again when you switch it back on. Manual "Re-transcribe" still works while it is off. If you already used Jotter before this switch existed, it stays on.

If processing a recording fails, the error in the status strip has a **Retry** button that processes exactly the failed recordings again (a failed recording is never renamed, so it stays in the queue). A failed "Re-transcribe" is retried for the same note.

Before Jotter replaces a failed online service (API) by the local model, it asks you (once per kind of task and run); if you decline, the recording stays queued and can be retried. Stored API keys are shown as `******` in the key field and stay encrypted; type a new key to replace one. Model files that are no longer needed (other Whisper models once the chosen one is complete, the AI model when the local AI is off) are deleted automatically and logged.

Below the transcript there is an audio position bar with elapsed time and total length (for example `0:03 / 0:09`). It moves while the note plays; click or drag in the bar to jump to that place, also while stopped (Play then starts there). The Play/Stop button continues from where it was stopped.

Minimizing always behaves as usual (taskbar). Click the icon (left click) or use the menu (right click) "Open"/"Exit". Starting Jotter a second time brings the running window to the front instead of opening another one.

## Status and log

While it works, the app shows the current phase with a progress bar (for example "Downloading speech model 45%", "Transcribing 3/13"). On the first start the models are downloaded once, which can take a few minutes. Errors stay visible in the app and are written to `%LocalAppData%\Jotter\jotter.log` (settings: "Open log file"). Errors and warnings in the status strip have an "Open log" link, and clicking the message opens the log too. If a model file is damaged or cannot be loaded, the app asks whether to delete it and download it again; nothing is deleted without your yes.

## Build

```
dotnet test Jotter.Tests
dotnet publish Jotter.App -c Release -r win-x64 --self-contained false -o out
```

The GitHub Actions workflow (`.github/workflows/build.yml`) does the same (test, publish) on every push to `main` and on every pull request, and can also be started manually: Actions tab, Build, Run workflow. It uploads the published folder as the artifact `Jotter-win-x64` (kept 3 days). It never creates tags or releases. GPU transcription itself only runs on a PC with a graphics card.

### Linux (in preparation)

The Linux app works, but there is no package and no automatic update yet; for now it is built from source (.NET 10 SDK, x64):

```
dotnet publish Jotter.App.Linux -c Release -r linux-x64 --self-contained false -o out-linux
./out-linux/Jotter
```

It needs FFmpeg (`ffmpeg` and `ffprobe`) and a sound server with the PulseAudio interface (PulseAudio, or PipeWire with `pipewire-pulse`). API keys and the Google sign-in are kept in the keyring of the desktop (GNOME Keyring, KWallet or another one with the Secret Service interface); without a keyring they are not saved. The tray icon needs a desktop that shows status icons (StatusNotifierItem). Everything else is as in the Windows app.

## Layout

One repository, several apps:

- `Jotter.Core`: naming scheme, title generation, API backends, Google Drive sync, note processing (platform independent, no native packages)
- `Jotter.Local`: the local models (Whisper and llama.cpp) with their native runtimes
- `Jotter.LocalAI`: `Jotter.LocalAI.exe`, the helper process the local models run in, next to `Jotter.App.exe`
- `Jotter.App`: the Windows app (WPF UI, tray, audio decoding/normalization with NAudio, DPAPI)
- `Jotter.Desktop`: what the Windows and the Linux app do, without any UI
- `Jotter.App.Linux`: the Linux app (Avalonia UI), rebuilt one to one after the Windows app
- `Jotter.Linux`: what Linux does in its own way (sound server, FFmpeg, trash, keyring, autostart)
- `Jotter.LocalAI.Linux`: the helper process for the local models on Linux
- `Jotter.Tests`, `Jotter.Linux.Tests`: unit tests; `Jotter.App.Tests`, `Jotter.App.Linux.Tests`: tests that open and use the real windows
- `android/`: Android app (Kotlin, Jetpack Compose)
- `wear/`: Wear OS recorder that hands recordings to the Android app
- `testdata/shared/`: test cases both apps run (names, note ids, audio rules, Drive sync), see its [README](testdata/shared/README.md)
- `installer/`: Inno Setup script and build script for the Windows installer
- `signing/`: shared public debug key for the Android and Wear OS debug builds
- `docs/`: screenshots and design notes

## License

Jotter is free software: you can redistribute it and/or modify it under the terms of the GNU General Public License as published by the Free Software Foundation, either version 3 of the License, or (at your option) any later version (SPDX: `GPL-3.0-or-later`). See [LICENSE](LICENSE). Third-party components and downloaded AI models keep their own licenses, see [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).
