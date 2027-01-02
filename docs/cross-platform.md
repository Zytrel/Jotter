English | [Deutsch](cross-platform.de.md)

# Jotter on more platforms: design

Status: Phase 0 (foundation) is done; the Android prototype and the Wear OS recorder exist (see [android.md](android.md) and [wear-protocol.md](wear-protocol.md)). The Linux app (`Jotter.App.Linux`) has the windows of the Windows app; a package for it is still missing. The Windows app stays WPF.

## Goals and decisions

- Order of platforms: Android, Wear OS, Linux (Linux may move earlier because it comes almost free once Phase 0 is done). Apple platforms (macOS, iOS) are deliberately not supported: closed ecosystems.
- **Mobile**: transcription on the phone with Parakeet v3 or through the optional API backends; no LLM on phones, titles come from the API backends or a rule.
- Behaviour stays identical everywhere: file name format `YYYY-MM-DD 0902 (n) - Title` (until December 2026 with an "h" after the time; those names are still read), the counter rule, Re-transcribe renames, status lights CPU, GPU, Cloud.
- Code, comments and file names are English; the UI is English/German (default English).

## Layers

| Layer | Project | Contents | Platforms |
|---|---|---|---|
| Core | `Jotter.Core` | naming, scan, pipeline (`NoteProcessor`), API backends, settings model, `ISecretStore`, `IAudioTools`, the platform interfaces, `NoteFiles`, `FfmpegAudioTools`, `Loudness`, `ITranscriber`; no native packages | any .NET 10 target |
| Local inference | `Jotter.Local` | `WhisperTranscriber`, `LocalLlm`, `ModelManager`, `WhisperModels`, GPU backend (Vulkan, video memory check, crash marker, llama CPU preload) with the Whisper.net and LLamaSharp native packages | desktop |
| Windows UI | `Jotter.App` (WPF) | UI, tray, autostart, NAudio (`AudioTools`), DPAPI (`DpapiSecretStore`) | Windows |
| Desktop logic | `Jotter.Desktop` | what the Windows and the Linux app do, without any UI: `MainPresenter`, `IMainView`, `IDesktopPlatform`, texts in both languages | Windows, Linux |
| Linux UI | `Jotter.App.Linux` (Avalonia) | the windows of the Windows app rebuilt one to one, tray; takes colors, icons and the Newsreader font from `Jotter.App` | Linux |
| Linux parts | `Jotter.Linux` | playback and recording (libpulse, also for PipeWire), FFmpeg audio processing, trash, keyring (Secret Service), autostart, graphics card detection | Linux |
| Helper process | `Jotter.LocalAI`, `Jotter.LocalAI.Linux` | `Jotter.LocalAI.exe` (Linux: `Jotter.LocalAI`): runs the local models outside the app, so a crash of the graphics driver cannot end it | Windows, Linux |
| Mobile | `android/`, `wear/` | Android app and Wear OS recorder in native Kotlin, with the same rules as Core (shared test cases in `testdata/shared`) | Android, Wear OS |

### Platform seams (interfaces)

- `IAudioTools` (decode to 16 kHz WAV, normalize in place). Windows: NAudio. Everywhere else: `FfmpegAudioTools` (FFmpeg command line, looked up next to the app, on the PATH, or via `JOTTER_FFMPEG`). Both use the same gain rule (`Loudness`), so results match. Android will need its own implementation (MediaCodec) or a bundled FFmpeg.
- `ISecretStore` (protect/unprotect API keys). Windows: DPAPI. Linux: the keyring (Secret Service). Android has its own in the Keystore. The default store keeps nothing, so a missing platform store never writes a key in plain text.
- `ITrash`, `IAutostart`, `IAudioPlayer`, `ITray`, `IGpuDetector`: Windows implements them in `Jotter.App` (Recycle Bin, registry Run key, NAudio, NotifyIcon, driver registry), collected in `PlatformServices`. On Linux they are in `Jotter.Linux` (Freedesktop trash, `~/.config/autostart`, libpulse, `/sys` and `nvidia-smi`) and the tray in `Jotter.App.Linux`.
- File names are compared through `FileNames` (ignoring case on Windows only); listing, renaming and deleting notes are in `NoteFiles`.
- Transcription: `ITranscriber`. Local `WhisperTranscriber` (desktop) or an API transcriber (all platforms).
- GPU runtime of the local models: `IGpuBackend`, injected into `WhisperTranscriber` and `LocalLlm`. `VulkanBackend` is the only one.

## Done in Phase 0

1. `Settings`, `ApiSettings`, `ProviderConfig`, `AudioFolder`, `AudioTime` moved into Core.
2. Secret store and audio tools behind interfaces; FFmpeg implementation added; tests for both (they skip FFmpeg tests when it is not installed).
3. CI builds and tests on Windows and Linux.
4. This design and a minimal Avalonia window as a proof (replaced by `Jotter.App.Linux` in January 2027).

## Open items for the next phases

- ~~Split Core~~ (done): local inference lives in `Jotter.Local`; `Jotter.Core` has no native packages.
- ~~Status lights and app state~~ (done): the light logic and the processing queue live in `Jotter.Desktop`, without any UI.
- **Paths**: `Settings` already uses `Environment.SpecialFolder`, which maps to `~/.config` on Linux. Android needs an app-specific path provider.
- ~~Avalonia parity~~ (done): the Linux app has the windows of the Windows app. WPF stays the Windows UI; a change to a window is made in `Jotter.App` and `Jotter.App.Linux`. Not on Linux: "Install updates automatically", because there is no installer.
- **Packaging**: AppImage/deb and updates (Linux).
- **Wear OS** sends recordings to the phone app; it never transcribes itself.
