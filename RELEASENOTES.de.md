# Release Notes

Wichtige Änderungen an Jotter für Windows, Android und Wear OS. Neueste zuerst. Englisch: [RELEASENOTES.md](RELEASENOTES.md).

Beide Dateien sind in die Apps eingebaut und stehen unter Settings > Release Notes. Bitte synchron halten: gleiche Überschriften ("## Unreleased" bzw. "## Version (Datum)") und gleich viele Einträge.

## Unreleased

- Wear OS: „Warten auf Senden / Jetzt senden“ ist von den Einstellungen ins Hauptmenü gewandert, Wischen nach rechts geht einen Bildschirm zurück, statt die App zu verlassen, und Wischen nach oben öffnet auf dem Hauptbildschirm zuverlässig das Menü.
- Android: Einstellung „Mikrofon-Preset“ (Sprachnotizen, Meetings und Vorträge, Musik und Rohklang) wählt das Mikrofon und seine Verarbeitung.
- Android: Einstellung „Klangqualität“ (Hoch: 48 kHz, 160 kbps; Mittel: 44,1 kHz, 128 kbps; Niedrig: 32 kHz, 64 kbps) legt Abtastrate und Bitrate fest, beide lassen sich auch einzeln einstellen; die Anzeige des freien Speichers richtet sich nach der Bitrate.
- Neue Standardwerte für neue Installationen. Windows: Stille kürzen an, Groq als vorgewählter Online-Dienst, Alpha-Versionen bei der Update-Prüfung aus. Android: Cloud-Dienst aus, Audio-Ordner vor Medien-Apps versteckt.
- Windows und Android: About-Seite mit Version, Lizenz, Links und Mitwirkenden, dazu diese Release Notes als eigene Einstellungsseite.
- Android: Audio-Verarbeitung wie unter Windows. Neue Aufnahmen werden von Klicks befreit, normalisiert und gekürzt (Einstellungen > Verarbeitung, jeder Schritt lässt sich abschalten). Die Notiz zeigt den Stand in einer eigenen Zeile unter dem Datum; noch nicht erledigte Schritte lassen sich antippen, Wiederherstellen holt das Original aus dem Backup-Ordner zurück. Der Stand wird über Google Drive mit der Windows-App geteilt.

## 1.1.2-Alpha1 (2026-12-21)

- Neues Aussehen auf allen Plattformen: Graphit und Gold, Schrift Newsreader für Titel und Transkripte.
- Windows: Notizen gruppiert nach Heute, Diese Woche, Dieser Monat, Dieses Jahr und Älter; Titel über dem Transkript editierbar.
- Windows: Player mit Wellenform, nach Lautstärke gefärbt, ±5 Sekunden und Wiedergabetempo.
- Windows: Einstellungen öffnen sich als Blatt am rechten Fensterrand; Schalter statt Kontrollkästchen.
- Windows: Option „Stille kürzen“ neben „Lautstärke normalisieren“.
- Android: eine Liste mit goldenem Aufnahmeknopf, eigener Aufnahme-Bildschirm und Notiz-Bildschirm mit Wellenform-Player.
- Android: Seite „Transcription Cloud Service“ mit Hauptschalter und Modell-Listen vom Anbieter.
- Neues Dateinamenformat ohne „h“: „2026-12-05 1404 - Titel“. Ältere Namen werden weiter gelesen.
- Audio-Aktionen bleiben sichtbar; Originale lassen sich lokal wiederherstellen; der Bearbeitungsstatus wird über Google Drive abgeglichen.

## 1.0.1-Alpha1 (2026-12-20)

- Google-Drive-Abgleich unter Windows und Android mit „Mit Google anmelden“, in beide Richtungen.
- Gelesen- und Ungelesen-Punkte werden über Google Drive zwischen den Geräten abgeglichen.
- Windows: Wolken-Symbol (pulsiert beim Abgleich, rot bei Fehlern) und ein Aktualisieren-Knopf.
- Windows: In Drive gelöschte Dateien landen hier im Papierkorb, wenn sie unverändert sind.
- Windows: Lösch- und Schließen-Frage im Jotter-Design, beide mit „Nicht mehr fragen“.
- Windows: Suchfeld über der Notizliste.
- Android: Liste, Player und Einstellungen neu gestaltet; Ziehen zum Aktualisieren.
- Android: Anrufe und Benachrichtigungen während der Aufnahme komplett stumm (optional).
- Wear OS: App und Kachel neu gestaltet.
- Neues App-Symbol mit Feder.

## 1.0.0-Alpha3 (2026-12-11)

- Windows: Titel direkt in der Liste bearbeiten.
- Windows: tägliche Update-Prüfung mit eigener Einstellungsseite „Updates“, Alpha- oder Stable-Kanal, optional automatische Updates.
- Windows: weniger Flackern beim Öffnen des Hauptfensters.
- Korrekturen für Google-Drive-Ordner, die Dateien nachsynchronisieren, während Jotter läuft.
- Aktualisierte OpenAI-Standardmodelle.

## 1.0.0-Alpha2 (2026-12-08)

- Android-App und Wear-OS-App (auf der Uhr aufnehmen, ans Handy senden).
- Windows: Modell-Manager, Statuslichter für CPU, GPU und Cloud, Ungelesen-Punkte in der Liste.
- Windows: optionale Sicherung der Originale mit automatischer Aufräumfrist.
- Windows: Gelöschte Notizen landen im Papierkorb.
- Retranskribieren aktualisiert auch den Titel.
- Groq-Transkripte behalten ihre Großbuchstaben.

## 1.0.0-Alpha1 (2026-12-06)

- Erste öffentliche Alpha für Windows.
- Transkribiert Sprachaufnahmen lokal mit Whisper (mit GPU, wenn vorhanden) oder über einen Cloud-Anbieter (Groq, OpenAI und andere).
- Benennt jede Aufnahme nach Datum, Uhrzeit und einem kurzen Titel, legt das Transkript daneben, normalisiert die Lautstärke und entfernt Aufnahmen ohne Sprache.
- Oberfläche auf Englisch und Deutsch, helles, dunkles und System-Design, Tray-Modus, Start mit Windows.
