[English](cross-platform.md) | Deutsch

# Jotter auf weiteren Plattformen: Entwurf

Stand: Phase 0 (Fundament) ist erledigt; der Android-Prototyp und der Wear-OS-Recorder existieren (siehe [android.de.md](android.de.md) und [wear-protocol.de.md](wear-protocol.de.md)). Die Linux-App (`Jotter.App.Linux`) hat die Fenster der Windows-App; ein Paket dafür fehlt noch. Die Windows-App bleibt bei WPF.

## Ziele und Entscheidungen

- Reihenfolge der Plattformen: Android, Wear OS, Linux (Linux kann vorrücken, weil es nach Phase 0 fast von selbst entsteht). Apple-Plattformen (macOS, iOS) werden bewusst nicht unterstützt: geschlossene Ökosysteme.
- **Mobil**: Transkription auf dem Handy mit Parakeet v3 oder über die optionalen API-Backends; kein LLM auf Handys, Titel kommen von den API-Backends oder einer Regel.
- Das Verhalten bleibt überall identisch: Dateinamenformat `JJJJ-MM-TT 0902 (n) - Titel` (bis Dezember 2026 mit einem "h" nach der Uhrzeit; solche Namen werden weiterhin gelesen), die Zählerregel, Re-transcribe benennt um, Statuslichter CPU, GPU, Cloud.
- Code, Kommentare und Dateinamen sind englisch; die Oberfläche ist Englisch/Deutsch (Standard Englisch).

## Schichten

| Schicht | Projekt | Inhalt | Plattformen |
|---|---|---|---|
| Core | `Jotter.Core` | Benennung, Scan, Pipeline (`NoteProcessor`), API-Backends, Einstellungsmodell, `ISecretStore`, `IAudioTools`, die Plattform-Schnittstellen, `NoteFiles`, `FfmpegAudioTools`, `Loudness`, `ITranscriber`; keine nativen Pakete | jedes .NET-10-Ziel |
| Lokale Inferenz | `Jotter.Local` | `WhisperTranscriber`, `LocalLlm`, `ModelManager`, `WhisperModels`, GPU-Backend (Vulkan, Prüfung des Videospeichers, Absturz-Merker, llama-CPU-Preload) mit den nativen Paketen von Whisper.net und LLamaSharp | Desktop |
| Windows-Oberfläche | `Jotter.App` (WPF) | Oberfläche, Tray, Autostart, NAudio (`AudioTools`), DPAPI (`DpapiSecretStore`) | Windows |
| Desktop-Logik | `Jotter.Desktop` | was die Windows- und die Linux-App tun, ohne Oberfläche: `MainPresenter`, `IMainView`, `IDesktopPlatform`, Texte in beiden Sprachen | Windows, Linux |
| Linux-Oberfläche | `Jotter.App.Linux` (Avalonia) | die Fenster der Windows-App eins zu eins nachgebaut, Tray; nimmt Farben, Symbole und die Schrift Newsreader aus `Jotter.App` | Linux |
| Linux-Teile | `Jotter.Linux` | Wiedergabe und Aufnahme (libpulse, auch für PipeWire), Audiobearbeitung mit FFmpeg, Papierkorb, Schlüsselbund (Secret Service), Autostart, Erkennung der Grafikkarte | Linux |
| Hilfsprozess | `Jotter.LocalAI`, `Jotter.LocalAI.Linux` | `Jotter.LocalAI.exe` (Linux: `Jotter.LocalAI`): führt die lokalen Modelle außerhalb der App aus, damit ein Absturz des Grafiktreibers sie nicht beendet | Windows, Linux |
| Mobil | `android/`, `wear/` | Android-App und Wear-OS-Rekorder in nativem Kotlin, mit denselben Regeln wie Core (gemeinsame Testfälle in `testdata/shared`) | Android, Wear OS |

### Plattform-Nahtstellen (Schnittstellen)

- `IAudioTools` (Dekodieren zu 16-kHz-WAV, Normalisieren an Ort und Stelle). Windows: NAudio. Überall sonst: `FfmpegAudioTools` (FFmpeg-Kommandozeile, gesucht neben der App, im PATH oder über `JOTTER_FFMPEG`). Beide nutzen dieselbe Verstärkungsregel (`Loudness`), die Ergebnisse stimmen also überein. Android braucht eine eigene Implementierung (MediaCodec) oder ein mitgeliefertes FFmpeg.
- `ISecretStore` (API-Schlüssel schützen/entschlüsseln). Windows: DPAPI. Linux: der Schlüsselbund (Secret Service). Android hat einen eigenen im Keystore. Der Standard-Store speichert nichts, sodass ein fehlender Plattform-Store nie einen Schlüssel im Klartext schreibt.
- `ITrash`, `IAutostart`, `IAudioPlayer`, `ITray`, `IGpuDetector`: Windows implementiert sie in `Jotter.App` (Papierkorb, Registry-Run-Schlüssel, NAudio, NotifyIcon, Treiber-Registry), zusammengefasst in `PlatformServices`. Unter Linux stecken sie in `Jotter.Linux` (Freedesktop-Papierkorb, `~/.config/autostart`, libpulse, `/sys` und `nvidia-smi`), das Tray in `Jotter.App.Linux`.
- Dateinamen werden über `FileNames` verglichen (Groß-/Kleinschreibung wird nur unter Windows ignoriert); Auflisten, Umbenennen und Löschen von Notizen steckt in `NoteFiles`.
- Transkription: `ITranscriber`. Lokaler `WhisperTranscriber` (Desktop) oder ein API-Transkribierer (alle Plattformen).
- GPU-Laufzeit der lokalen Modelle: `IGpuBackend`, in `WhisperTranscriber` und `LocalLlm` injiziert. `VulkanBackend` ist das einzige.

## In Phase 0 erledigt

1. `Settings`, `ApiSettings`, `ProviderConfig`, `AudioFolder`, `AudioTime` nach Core verschoben.
2. Secret-Store und Audio-Werkzeuge hinter Schnittstellen; FFmpeg-Implementierung ergänzt; Tests für beides (FFmpeg-Tests werden übersprungen, wenn FFmpeg nicht installiert ist).
3. CI baut und testet unter Windows und Linux.
4. Dieser Entwurf und ein minimales Avalonia-Fenster als Machbarkeitsnachweis (im Januar 2027 durch `Jotter.App.Linux` ersetzt).

## Offene Punkte für die nächsten Phasen

- ~~Core aufteilen~~ (erledigt): lokale Inferenz liegt in `Jotter.Local`; `Jotter.Core` hat keine nativen Pakete.
- ~~Statuslichter und App-Zustand~~ (erledigt): Licht-Logik und Warteschlange liegen in `Jotter.Desktop`, ohne Oberfläche.
- **Pfade**: `Settings` nutzt bereits `Environment.SpecialFolder`, was unter Linux auf `~/.config` abgebildet wird. Android braucht einen app-spezifischen Pfadanbieter.
- ~~Avalonia-Gleichstand~~ (erledigt): Die Linux-App hat die Fenster der Windows-App. WPF bleibt die Windows-Oberfläche; eine Änderung an einem Fenster wird in `Jotter.App` und `Jotter.App.Linux` gemacht. Nicht unter Linux: „Updates automatisch installieren“, weil es keinen Installer gibt.
- **Paketierung**: AppImage/deb und Updates (Linux).
- **Wear OS** sendet Aufnahmen an die Handy-App; es transkribiert nie selbst.
