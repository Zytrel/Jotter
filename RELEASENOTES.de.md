# Release Notes

Wichtige Änderungen an Jotter für Windows, Android und Wear OS. Neueste zuerst. Englisch: [RELEASENOTES.md](RELEASENOTES.md).

Beide Dateien sind in die Apps eingebaut und stehen unter Settings > Release Notes. Bitte synchron halten: gleiche Überschriften ("## Unreleased" bzw. "## Version (Datum)") und gleich viele Einträge.

Einträge kurz halten: eine Zeile pro Änderung, in einfachen Worten was neu oder behoben ist, ohne Ursachen und Interna. Unter "### Neu", "### Geändert" und "### Behoben" einordnen (leere weglassen) und jeden mit „Windows:“, „Android:“, „Uhr:“ oder „Windows und Android:“ beginnen; ohne Angabe gilt er für alle. Die Apps zeigen die eigene Plattform zuerst.

## Unreleased

### Neu

- Uhr: Aufnahmen, die auf der Uhr bleiben, zeigen Titel und Transkript; im Player nach oben wischen zum Lesen.
- Android: Bearbeitete Aufnahmen können zurück auf die Uhr geschickt werden (Einstellungen > Erweitert, standardmäßig aus).
- Windows und Android: Das Info-Fenster zeigt bei lokal transkribierten Notizen auch, ob die Grafikkarte (GPU) oder der Prozessor (CPU) gerechnet hat.

### Geändert

- Uhr: Die Aufnahmenliste ist nach Datum gruppiert (Heute, Gestern, ...), Neueste zuerst.
- Android: Der Schalter „Audio-Dateityp erzwingen“ entfällt.

### Behoben

- Windows und Android: Titel werden nicht mehr komplett kleingeschrieben.
- Windows: Mit der Maus geklickte Knöpfe bleiben nicht mehr hervorgehoben, zum Beispiel der Info-Knopf nach dem Öffnen über den Tray.

## 1.1.4-Alpha1 (2026-12-22)

### Neu

- Windows: ein Abbrechen-Knopf stoppt einen Modell-Download oder eine lokale Transkription.
- Windows und Android: Ein Stern schützt eine Aufnahme vor dem Löschen, von Hand oder beim Aufräumen; Sterne werden über Google Drive abgeglichen.
- Windows und Android: Ein Info-Knopf zeigt Dateiname, Format, Bitrate und mehr zur Aufnahme, auch wie sie transkribiert wurde und ob sie synchronisiert ist.
- Windows: Notizen, die nur wegen eines kurzen Ausfalls des Online-Dienstes lokal transkribiert wurden, werden von selbst online neu transkribiert. Bearbeitete Notizen bleiben, wie sie sind.
- Android: Aufnahmen, die bei einem Ausfall des Cloud-Dienstes liegen geblieben sind, werden später von selbst transkribiert.
- Uhr: „Aufnahmen“ im Menü zeigt, was noch auf der Uhr liegt, zum Abspielen und Löschen.
- Uhr: Der Player hat Knöpfe für leiser und lauter und zeigt die Lautstärke.
- Uhr: Ist „Nach Sync löschen“ aus, lassen sich gesendete Aufnahmen nach 1, 7 oder 30 Tagen von der Uhr löschen.
- Windows: „Lokale Modelle“ markiert die Modelle, die deine Einstellungen verwenden, mit „(In Verwendung)“.

### Geändert

- Windows und Android: Die Liste zeigt eine Uhr für wartende und ein Warnzeichen für fehlgeschlagene Aufnahmen; fertige haben kein Symbol.
- Windows: Die Grafikkarte wird über Vulkan genutzt; CUDA muss nicht mehr installiert werden, und der Installer ist kleiner.
- Windows: Die lokale KI läuft als eigenes Programm, Jotter.LocalAI.exe; ein Problem mit der Grafikkarte beendet Jotter nicht mehr.
- Windows: Auf einer GeForce GTX 970 oder 980 transkribiert „Automatisch“ jetzt mit Large v3 Turbo auf der Grafikkarte, notfalls mit Small auf der CPU.
- Windows: Lokale Modelle werden nach 5 Minuten ohne Arbeit entladen, im Tray ohne Hintergrundverarbeitung sofort.
- Android: Löschen, Sicherungen und ersetzte Kopien gehen in großen Ordnern schneller.
- Windows und Android: Die Wellenform einer Aufnahme wird gemerkt, erneutes Öffnen geht dadurch schneller.
- Uhr: Der Bildschirm bleibt nur während einer Aufnahme an, nicht mehr die ganze Zeit, in der Jotter offen ist.
- Windows: Unklare Wörter im Transkript stehen in richtigen Anführungszeichen, „Wort“ auf Deutsch, sonst “Wort”.

### Behoben

- Windows: ein Modell-Download wird nach einer kurzen Störung von Server oder Netz erneut versucht und macht dort weiter, wo er war.
- Windows und Android: Eine lange Aufnahme kommt auch über eine langsame Verbindung in Google Drive an, statt nach zehn Minuten abzubrechen und bei jedem Abgleich neu zu beginnen.
- Windows: Ein Download aus Google Drive, der hängen bleibt, hält den Abgleich nicht mehr auf.
- Android: Der stündliche Abgleich im Hintergrund wartet, solange eine Aufnahme transkribiert oder bearbeitet wird.
- Android: Eine Aufnahme, die nicht gespeichert wurde, weil die App geschlossen wurde, wird beim nächsten Start eingesammelt.
- Windows: Ein Audio-Ordner, der plötzlich leer ist, schickt nicht mehr alle Notizen in den Papierkorb von Google Drive.
- Uhr: Eine neue Aufnahme oder ein Handy, das wieder erreichbar ist, startet eine laufende Übertragung nicht mehr neu.
- Windows: Hat die Grafikkarte einmal gehangen, laufen weitere Aufnahmen direkt auf der CPU, statt jedes Mal wieder auf die Karte zu warten.
- Windows: „Nur CPU“ transkribiert, ohne die Grafikkarte zu laden.
- Windows: Große Modelle auf der CPU bekommen genug Zeit für lange Aufnahmen.
- Windows: Wird Jotter während einer lokalen Transkription geschlossen, startet sie nicht mehr auf der CPU neu.
- Windows: Ein Modell-Update ersetzt auch ein Modell, das gerade geladen ist.
- Windows: Eine einmal abgelehnte Anfrage an Google Drive verlangt nicht mehr sofort eine neue Anmeldung.
- Windows: Kopfhörer abziehen während der Wiedergabe kann Jotter nicht mehr beenden.
- Android: Zwei seltene Abstürze beim Öffnen und Abspielen einer Notiz sind behoben.
- Windows: Ein einzelner Hänger der Grafikkarte stellt die Einstellung nicht mehr von „Automatisch“ auf „Nur CPU“.
- Windows: Rechnet das KI-Modell auf dem Prozessor, wird der Grafiktreiber nicht mehr geladen.
- Windows: Das lokale KI-Modell korrigiert unklare Wörter jetzt wirklich, auch in langen Transkripten.

## 1.1.3-Alpha3 (2026-12-22)

### Geändert

- Windows: Dropdown-Listen klappen weich auf und zu.

### Behoben

- Windows und Android: Eine gerade benutzte Datei stoppt den Google-Drive-Abgleich nicht mehr; sie folgt beim nächsten Mal.
- Windows und Android: Eine Aufnahme, die ein zweites Mal ankommt, erscheint nicht mehr als doppelte Notiz.

## 1.1.3-Alpha2 (2026-12-21)

### Neu

- Windows: Release-Kanal wählbar (Release, Beta oder Alpha) statt des Alpha-Schalters.

### Geändert

- Windows: Schalter gleiten weich, statt zu springen.
- Android: Die Wiedergabetaste einer Notiz ist eine goldene Scheibe wie die Aufnahmetaste.
- Uhr: Die Kachel sieht aus wie die App: gleicher Hintergrund, Knopf und Schrift.
- Uhr: Der Start über die Kachel zeigt kein Splash-Symbol und blendet weich ein.
- Uhr: Eine laufende Aufnahme zeigt auf dem Zifferblatt die Jotter-Feder statt eines zweiten Mikrofons.

### Behoben

- Windows: Kein Absturz mehr nach dem Hinweis zur Google-Drive-Anmeldung.
- Windows und Android: „Stille kürzen“ schneidet auch eine spät gestoppte Aufnahme.
- Windows und Android: Die Marke „Installiert“ in den Release Notes sitzt jetzt richtig.
- Windows und Android: Aufnahmen mit nur Hintergrundrauschen bleiben nicht mehr als „Thank you“ stehen.
- Windows und Android: Der Google-Drive-Abgleich bewahrt Änderungen, wenn eine Datei gerade geladen wird oder auf Drive gelöscht wurde.
- Android: „Aufnahme läuft…“ steht mittig unter der Zeit.
- Android: Die Notizliste zeigt beim Laden „Wird geladen …“ statt fälschlich einen leeren Ordner zu melden.
- Uhr: Das Menü ist zentriert und erscheint sofort vollständig.
- Uhr: Beim Einschalten von „Automatisch senden“ gehen wartende Aufnahmen sofort raus.
- Uhr: Keine falsche Versionswarnung mehr beim Senden.

## 1.1.3-Alpha1 (2026-12-21)

### Neu

- Windows und Android: Originale lassen sich auch in Google Drive behalten und auf anderen Geräten wiederherstellen.
- Windows und Android: Gruppe „Gestern“ in der Notizliste, About-Seite und Release Notes.
- Windows: Ein Klick auf Ordnersymbol oder Pfad öffnet den Audio-Ordner.
- Android: Aufnahmen von der Uhr werden im Hintergrund verarbeitet, auch bei geschlossener App.
- Android: Klicks filtern, Normalisieren, Kürzen und Wiederherstellen wie unter Windows (standardmäßig aus).
- Android: neue Einstellungen „Mikrofon-Preset“ und „Klangqualität“.

### Geändert

- Windows und Android: neue Animationen für Tasten, Status und Audio-Bearbeitung.
- Windows: Neue Aufnahmen werden auch im Tray erkannt, und Google Drive gleicht auch ohne „Auto-Transkription“ ab.
- Windows und Android: schnellerer Abgleich und schnelleres Entklicken; weniger CPU-Last im Hintergrund unter Windows.

### Behoben

- Windows: Eine abgelaufene Google-Anmeldung wird jetzt angezeigt.
- Windows und Android: Die Suche findet Wörter in beliebiger Reihenfolge und ignoriert Akzente.
- Windows und Android: viele Abgleich-Korrekturen, damit beim Umbenennen oder Bearbeiten auf zwei Geräten nichts mehr verloren geht oder doppelt erscheint.
- Windows und Android: „Stille kürzen“ schneidet keine leisen oder kurzen Wörter mehr ab.
- Uhr: Das Menü lässt sich scrollen, öffnet zuverlässig und zeigt, warum Notizen warten; Wischen nach rechts geht zurück.

## 1.1.2-Alpha1 (2026-12-21)

### Neu

- Windows: Notizen gruppiert nach Heute, Diese Woche, Dieser Monat, Dieses Jahr und Älter; Titel über dem Transkript editierbar.
- Windows: Player mit Wellenform, nach Lautstärke gefärbt, ±5 Sekunden und Wiedergabetempo.
- Windows: Option „Stille kürzen“ neben „Lautstärke normalisieren“.
- Windows und Android: Audio-Aktionen bleiben sichtbar; Originale lassen sich lokal wiederherstellen; der Bearbeitungsstatus wird über Google Drive abgeglichen.
- Android: Seite „Transcription Cloud Service“ mit Hauptschalter und Modell-Listen vom Anbieter.

### Geändert

- Neues Aussehen auf allen Plattformen: Graphit und Gold, Schrift Newsreader für Titel und Transkripte.
- Neues Dateinamenformat ohne „h“: „2026-12-05 1404 - Titel“. Ältere Namen werden weiter gelesen.
- Windows: Einstellungen öffnen sich als Blatt am rechten Fensterrand; Schalter statt Kontrollkästchen.
- Android: eine Liste mit goldenem Aufnahmeknopf, eigener Aufnahme-Bildschirm und Notiz-Bildschirm mit Wellenform-Player.

## 1.0.1-Alpha1 (2026-12-20)

### Neu

- Windows und Android: Google-Drive-Abgleich mit „Mit Google anmelden“, in beide Richtungen.
- Windows und Android: Gelesen- und Ungelesen-Punkte werden über Google Drive zwischen den Geräten abgeglichen.
- Windows: Wolken-Symbol (pulsiert beim Abgleich, rot bei Fehlern) und ein Aktualisieren-Knopf.
- Windows: In Drive gelöschte Dateien landen hier im Papierkorb, wenn sie unverändert sind.
- Windows: Suchfeld über der Notizliste.
- Android: Anrufe und Benachrichtigungen während der Aufnahme komplett stumm (optional).

### Geändert

- Neues App-Symbol mit Feder.
- Windows: Lösch- und Schließen-Frage im Jotter-Design, beide mit „Nicht mehr fragen“.
- Android: Liste, Player und Einstellungen neu gestaltet; Ziehen zum Aktualisieren.
- Uhr: App und Kachel neu gestaltet.

## 1.0.0-Alpha3 (2026-12-11)

### Neu

- Windows: Titel direkt in der Liste bearbeiten.
- Windows: tägliche Update-Prüfung mit eigener Einstellungsseite „Updates“, Alpha- oder Stable-Kanal, optional automatische Updates.

### Geändert

- Windows und Android: aktualisierte OpenAI-Standardmodelle.

### Behoben

- Windows: weniger Flackern beim Öffnen des Hauptfensters.
- Windows: Korrekturen für Google-Drive-Ordner, die Dateien nachsynchronisieren, während Jotter läuft.

## 1.0.0-Alpha2 (2026-12-08)

### Neu

- Windows: Modell-Manager, Statuslichter für CPU, GPU und Cloud, Ungelesen-Punkte in der Liste.
- Windows: optionale Sicherung der Originale mit automatischer Aufräumfrist.
- Android und Uhr: neue Apps (auf der Uhr aufnehmen, ans Handy senden).

### Geändert

- Windows: Gelöschte Notizen landen im Papierkorb.
- Windows: Retranskribieren aktualisiert auch den Titel.

### Behoben

- Windows: Groq-Transkripte behalten ihre Großbuchstaben.

## 1.0.0-Alpha1 (2026-12-06)

### Neu

- Windows: erste öffentliche Alpha.
- Windows: transkribiert Sprachaufnahmen lokal mit Whisper (mit GPU, wenn vorhanden) oder über einen Cloud-Anbieter (Groq, OpenAI und andere).
- Windows: benennt jede Aufnahme nach Datum, Uhrzeit und einem kurzen Titel, legt das Transkript daneben, normalisiert die Lautstärke und entfernt Aufnahmen ohne Sprache.
- Windows: Oberfläche auf Englisch und Deutsch, helles, dunkles und System-Design, Tray-Modus, Start mit Windows.
