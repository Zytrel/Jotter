# Jotter

[English](README.md) | Deutsch

Windows-App (WPF, .NET 8), die deine Sprachnotizen automatisch aufräumt. Beim Öffnen verarbeitet sie jede Aufnahme, die noch keinen richtigen Namen hat:

1. Transkribiert sie lokal mit Whisper (Nvidia-GPU über CUDA, sonst CPU).
2. Löscht Aufnahmen ohne Sprache.
3. Normalisiert die Lautstärke.
4. Erzeugt lokal einen kurzen Titel mit einem kleinen lokalen KI-Modell (Qwen2.5 3B über LLamaSharp, kein Cloud-Dienst). Ist das Modell nicht verfügbar oder in den Einstellungen abgeschaltet, wird ein regelbasierter Titel verwendet.
5. Markiert Wörter, bei denen sich Whisper unsicher war, im Transkript als `("Wort"?)` und das lokale KI-Modell korrigiert sie und behält das Original: `korrigiertesWort ("Wort"?)`. Weicht eine Korrektur zu stark vom Original ab, wird sie verworfen.
6. Benennt die Datei in `JJJJ-MM-TT HHmmh (n) - Titel.m4a` um und schreibt das Transkript als `.txt` daneben. Die erste Aufnahme einer Minute hat keinen Zähler, weitere bekommen `(2)`, `(3)`, ...

Der Standardordner ist `Documents\Documents\Audio Notes` und lässt sich in der App ändern.

Das Zahnrad in der Kopfzeile öffnet die Einstellungen: Sprache der Oberfläche, Sprache der Erkennung, Audio-Ordner, Design (dunkel, hell, System folgen) und Tray-Optionen (in den Infobereich minimieren, beim Schließen im Infobereich weiterlaufen). Die Verarbeitung läuft weiter, solange die App im Tray lebt.

Die Oberfläche zeigt die Liste der Notizen, das Transkript der gewählten Notiz sowie die Buttons Abspielen / Umbenennen / Löschen. Die Oberflächensprache ist Englisch oder Deutsch (Standard: Englisch); die Sprache der Erkennung kann automatisch erkannt oder fest eingestellt werden.

> Die App benennt Dateien um und löscht sie vollautomatisch. Probiere sie zuerst an einer Kopie deines Ordners aus.

## Voraussetzungen

- Windows x64, [.NET 8 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/8.0)
- Optional, für GPU-Tempo: NVIDIA CUDA Toolkit 12 (sonst läuft Whisper auf der CPU)
- Beim ersten Start werden einmalig das Whisper-Modell (large-v3-turbo, etwa 1,6 GB) und das Titel-/Korrekturmodell (etwa 2 GB) geladen.

## Neu transkribieren

Der Button **Neu transkribieren** erzeugt das Transkript der gewählten Notiz neu (inklusive Korrektur). Das Audio bleibt unverändert und die Datei wird nie umbenannt; Umbenennen bleibt manuell über den Button Umbenennen. Wird keine Sprache gefunden, bleibt das alte Transkript erhalten.

## API-Backends (optional, standardmäßig aus)

Einstellungen, "API-Einstellungen (Cloud)…": Du kannst statt der lokalen Modelle einen Anbieter nutzen, getrennt für

- **Transkription**: jeder OpenAI-kompatible `/audio/transcriptions`-Endpunkt (Standard `https://api.openai.com/v1`, Modell `whisper-1`). Das Audio der Notiz wird an den Anbieter gesendet. Hinweis: API-Transkripte haben keine Markierungen für unklare Wörter.
- **Titel und Korrekturen**: OpenAI-kompatibel `/chat/completions` (Standard `gpt-4o-mini`) oder Anthropic `/v1/messages` (Standard `claude-haiku-5-5`). Der Transkripttext wird an den Anbieter gesendet.

Beim Einschalten eines Backends wird nachgefragt. API-Schlüssel werden mit Windows DPAPI für deinen Benutzer verschlüsselt gespeichert und nie geloggt. Es sind nur `https`-Endpunkte erlaubt (`http` nur für localhost, z. B. LM Studio oder Ollama). Schlägt ein API-Aufruf fehl, nutzt Jotter das lokale Modell und zeigt eine Warnung.

## Status und Log

Während der Arbeit zeigt die App die aktuelle Phase mit Fortschrittsbalken (z. B. "Lade Sprachmodell 45%", "Transkribiere 3/13"). Beim ersten Start werden die Modelle einmalig geladen, das kann einige Minuten dauern. Fehler bleiben in der App sichtbar und werden in `%LocalAppData%\Jotter\jotter.log` geschrieben (Einstellungen: "Logdatei öffnen"). Fehler und Warnungen im Statusstreifen haben einen Link "Log öffnen", ein Klick auf die Meldung öffnet das Log ebenfalls. Ist eine Modelldatei beschädigt oder nicht ladbar, fragt die App, ob sie gelöscht und neu heruntergeladen werden soll; ohne dein Ja wird nichts gelöscht.

## Bauen

```
dotnet test Jotter.Tests
dotnet publish Jotter.App -c Release -r win-x64 --self-contained false -o out
```

Der GitHub-Actions-Workflow (`.github/workflows/build.yml`) macht dasselbe bei jedem Push, jedem Pull Request und manuell und lädt `Jotter-win-x64.zip` als Artefakt hoch (Reiter Actions, Lauf, Artifacts; dein PC muss dafür nicht an sein). Ein Tag wie `v0.1.0` veröffentlicht die Zip-Datei zusätzlich als GitHub-Release. Die GPU-Transkription selbst läuft nur auf einem PC mit Nvidia-GPU.

## Aufbau

- `Jotter.Core`: Namensschema, Titelerzeugung, Whisper-Anbindung, Verarbeitung der Notizen (plattformunabhängig)
- `Jotter.App`: WPF-Oberfläche, Audio-Dekodierung und -Normalisierung mit NAudio
- `Jotter.Tests`: Unit-Tests
