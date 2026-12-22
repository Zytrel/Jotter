# Release Notes

Wichtige Änderungen an Jotter für Windows, Android und Wear OS. Neueste zuerst. Englisch: [RELEASENOTES.md](RELEASENOTES.md).

Beide Dateien sind in die Apps eingebaut und stehen unter Settings > Release Notes. Bitte synchron halten: gleiche Überschriften ("## Unreleased" bzw. "## Version (Datum)") und gleich viele Einträge.

Einträge kurz halten: eine Zeile pro Änderung, in einfachen Worten was neu oder behoben ist, ohne Ursachen und Interna. Ab 1.1.3-Alpha3 unter "### Neu", "### Geändert" und "### Behoben" einordnen (leere weglassen) und jeden mit „Windows:“, „Android:“, „Uhr:“ oder „Windows und Android:“ beginnen; ohne Angabe gilt er für alle. Die Apps zeigen die eigene Plattform zuerst.

## 1.1.4-Alpha1 (2026-12-22)

### Neu

- Windows und Android: Ein Stern schützt eine Aufnahme vor dem Löschen, von Hand oder beim Aufräumen; Sterne werden über Google Drive abgeglichen.
- Windows und Android: Ein Info-Knopf zeigt Dateiname, Format, Bitrate und mehr zur Aufnahme, auch wie sie transkribiert wurde und ob sie synchronisiert ist.
- Windows: Notizen, die nur wegen eines kurzen Ausfalls des Online-Dienstes lokal transkribiert wurden, werden von selbst online neu transkribiert. Bearbeitete Notizen bleiben, wie sie sind.
- Android: Aufnahmen, die bei einem Ausfall des Cloud-Dienstes liegen geblieben sind, werden später von selbst transkribiert.
- Uhr: „Aufnahmen“ im Menü zeigt, was noch auf der Uhr liegt, zum Abspielen und Löschen.
- Uhr: Ist „Nach Sync löschen“ aus, lassen sich gesendete Aufnahmen nach 1, 7 oder 30 Tagen von der Uhr löschen.

## 1.1.3-Alpha3 (2026-12-22)

### Geändert

- Windows: Dropdown-Listen klappen weich auf und zu.

### Behoben

- Windows und Android: Eine gerade benutzte Datei stoppt den Google-Drive-Abgleich nicht mehr; sie folgt beim nächsten Mal.
- Windows und Android: Eine Aufnahme, die ein zweites Mal ankommt, erscheint nicht mehr als doppelte Notiz.

## 1.1.3-Alpha2 (2026-12-21)

- Windows: Release-Kanal wählbar (Release, Beta oder Alpha) statt des Alpha-Schalters.
- Windows: Kein Absturz mehr nach dem Hinweis zur Google-Drive-Anmeldung.
- Windows: Schalter gleiten weich, statt zu springen.
- Uhr: Die Kachel sieht aus wie die App: gleicher Hintergrund, Knopf und Schrift.
- Uhr: Der Start über die Kachel zeigt kein Splash-Symbol und blendet weich ein.
- Uhr: Eine laufende Aufnahme zeigt auf dem Zifferblatt die Jotter-Feder statt eines zweiten Mikrofons.
- Uhr: Das Menü ist zentriert und erscheint sofort vollständig.
- Uhr: Beim Einschalten von „Automatisch senden“ gehen wartende Aufnahmen sofort raus.
- Uhr: Keine falsche Versionswarnung mehr beim Senden.
- Windows und Android: „Stille kürzen“ schneidet auch eine spät gestoppte Aufnahme.
- Android: Die Wiedergabetaste einer Notiz ist eine goldene Scheibe wie die Aufnahmetaste.
- Android: „Aufnahme läuft…“ steht mittig unter der Zeit.
- Windows und Android: Die Marke „Installiert“ in den Release Notes sitzt jetzt richtig.
- Android: Die Notizliste zeigt beim Laden „Wird geladen …“ statt fälschlich einen leeren Ordner zu melden.
- Windows und Android: Aufnahmen mit nur Hintergrundrauschen bleiben nicht mehr als „Thank you“ stehen.
- Windows und Android: Der Google-Drive-Abgleich bewahrt Änderungen, wenn eine Datei gerade geladen wird oder auf Drive gelöscht wurde.

## 1.1.3-Alpha1 (2026-12-21)

- Android: Aufnahmen von der Uhr werden im Hintergrund verarbeitet, auch bei geschlossener App.
- Android: Klicks filtern, Normalisieren, Kürzen und Wiederherstellen wie unter Windows (standardmäßig aus).
- Android: neue Einstellungen „Mikrofon-Preset“ und „Klangqualität“.
- Windows und Android: Originale lassen sich auch in Google Drive behalten und auf anderen Geräten wiederherstellen.
- Windows und Android: Gruppe „Gestern“ in der Notizliste, About-Seite und Release Notes.
- Windows und Android: neue Animationen für Tasten, Status und Audio-Bearbeitung.
- Windows: Ein Klick auf Ordnersymbol oder Pfad öffnet den Audio-Ordner.
- Windows: Neue Aufnahmen werden auch im Tray erkannt, und Google Drive gleicht auch ohne „Auto-Transkription“ ab.
- Windows: Eine abgelaufene Google-Anmeldung wird jetzt angezeigt.
- Windows und Android: Die Suche findet Wörter in beliebiger Reihenfolge und ignoriert Akzente.
- Windows und Android: schnellerer Abgleich und schnelleres Entklicken; weniger CPU-Last im Hintergrund unter Windows.
- Windows und Android: viele Abgleich-Korrekturen, damit beim Umbenennen oder Bearbeiten auf zwei Geräten nichts mehr verloren geht oder doppelt erscheint.
- Windows und Android: „Stille kürzen“ schneidet keine leisen oder kurzen Wörter mehr ab.
- Wear OS: Das Menü lässt sich scrollen, öffnet zuverlässig und zeigt, warum Notizen warten; Wischen nach rechts geht zurück.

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
