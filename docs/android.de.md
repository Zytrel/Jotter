[English](android.md) | Deutsch

# Jotter für Android (Alpha)

Native Kotlin-App (Jetpack Compose) in [`android/`](../android). Aufnahmen werden auf dem Handy transkribiert (siehe unten) oder zur Transkription und Titelerzeugung an Online-Anbieter gesendet, getrennt wählbar (Groq, Google Gemini, OpenAI, Anthropic nur für Titel, AssemblyAI und Deepgram nur für Transkription, oder ein eigener OpenAI-kompatibler Endpunkt). Nur Debug-Builds, signiert mit dem gemeinsamen öffentlichen Debug-Schlüssel in [`signing/`](../signing).

## Was die App kann

| Notizen | Eine Notiz | Mehr-Menü | Aufnahme |
| --- | --- | --- | --- |
| ![Liste der Notizen](screenshots/android-list-de.png) | ![Notiz mit Transkript und Player](screenshots/android-note-de.png) | ![Mehr-Menü einer Notiz](screenshots/android-menu-de.png) | ![Aufnahmebildschirm](screenshots/android-record-de.png) |

Die Bilder zeigen erfundene Demo-Notizen im Stil **Modern**. Die App startet im Stil **Classic**; die Auswahl steht unter Einstellungen > UI / Theme > Stil. Beide können dasselbe, wenn nichts anderes dabeisteht, und beide gibt es in Dunkel und Hell.

### Liste

- Notizen nach Datum gruppiert (Heute, Gestern, ...) mit Titel, Uhrzeit und Dauer, ein Suchfeld, Filter für ungelesene und markierte Notizen und die Sortierung. Modern zeigt Karten mit dem Anfang des Transkripts und filtert auch lange Aufnahmen; Classic zeigt kompakte Zeilen mit Datum und Größe.
- Nach links wischen löscht eine Notiz (mit derselben Rückfrage wie der Löschknopf; markierte sind geschützt), nach rechts wischen setzt oder entfernt ihren Stern. Nach jedem Löschen holt **Rückgängig** die Notiz einige Sekunden lang zurück. Liste nach unten ziehen aktualisiert sie. Neue, noch nicht geöffnete Notizen zeigen einen Punkt.
- **Aufnehmen** öffnet den Aufnahmebildschirm (Verwerfen, Pause, Speichern). Die Aufnahme läuft bei ausgeschaltetem Bildschirm weiter, und eine Benachrichtigung zeigt sie an und kann sie beenden.

### Notiz

- Das Transkript lässt sich direkt bearbeiten; ein Tipp auf den Titel benennt die Notiz um.
- Der Player hat eine nach Lautstärke eingefärbte Wellenform (Abspielen, 5 Sekunden zurück und vor, Tempo). Längere Sprechpausen (ab 1,5 s) sind zart golden hinterlegt; „Stille beim Abspielen überspringen“ (Einstellungen > UI / Theme, standardmäßig aus) springt darüber hinweg, ohne die Aufnahme zu verändern.
- Beim Abspielen ist die gerade gehörte Textstelle im Transkript markiert. Genau ist die Markierung bei Transkripten vom Handy; sonst wird die Stelle geschätzt.
- Stern, Neu transkribieren, Teilen (Titel und Transkript als Text, die Audiodatei oder beides; die zuletzt benutzte App steht oben), Info und Löschen sitzen oben. Modern lässt dort den Stern und legt den Rest unter **Mehr**.
- Für `.m4a`-Aufnahmen: **Rauschen entfernen** (gleichmäßiges Rauschen, Brummen oder Lüfter), **Klicks filtern** (kurze, dumpfe Stöße wie der Aufnahmeknopf), **Stille kürzen** und **Lautstärke normalisieren**. Wurde das Original gesichert, macht **Originalaufnahme wiederherstellen** alles rückgängig. Jeder Schritt kann auch von selbst für neue Aufnahmen laufen (Einstellungen, Verarbeitung): nur, solange die App auf dem Bildschirm ist, eine angefangene Aufnahme wird fertig. Was ein Clouddienst im Hintergrund transkribiert hat, wird beim Öffnen der App bearbeitet und behält sein Transkript.

### Speicher und Dateien

- Aufnahmen liegen im Speicher der App; andere Apps und ein Rechner erreichen ihn über Androids Dateiauswahl unter "Jotter". Stattdessen lässt sich ein eigener Ordner wählen (Einstellungen, Speicher), und Aufnahmen eines Ordners lassen sich in die App verschieben.
- Audiodateien kommen oben in der Liste dazu (Classic: im Menü) oder indem man sie aus einer anderen App an Jotter teilt. Die Originale bleiben, wo sie sind.
- Aufnahmen sind immer AAC-`.m4a`, in Stereo, wenn das Mikrofon es liefert; die Klangqualität steht unter Einstellungen > Feinabstimmung (Mittel: 44,1 kHz, 128 kbit/s).
- Aufnahmen ohne richtigen Namen werden transkribiert: mit einem Clouddienst sofort, auch im Hintergrund (von der Uhr, einem Widget oder aus Drive; Android kann das verzögern, um Akku zu sparen), auf dem Handy nur, solange die App auf dem Bildschirm ist (Angefangenes wird fertig). Sie schreibt `<Name>.txt` daneben und benennt sie in `JJJJ-MM-TT HHmm (n) - Titel.m4a` um (der Zähler erscheint erst ab der zweiten Aufnahme in einer Minute).
- Aufnahmen ohne Sprache werden gelöscht. Mit **Originale sichern** (Standard: an) werden sie vorher nach `Backup/` kopiert.

### Sonstiges

- Dunkel oder hell („Design“ unter Einstellungen > UI / Theme; eine neue Installation folgt dem System). „Eigene Farben“ ist dort ein Design in drei selbst gewählten Farben: für alles zum Antippen, für alles, was nur anzeigt, und für den Hintergrund; Texte und Karten passen sich an. Auf Tablets und einem quer gehaltenen Handy bleibt die Liste links stehen, die Notiz steht daneben.
- Optionale Google-Drive-Synchronisierung, siehe [android-google-drive.de.md](android-google-drive.de.md).
- API-Schlüssel werden verschlüsselt gespeichert (Android Keystore). Das Schlüsselfeld bleibt leer und zeigt "Gespeichert".
- Standardmäßig Englisch, Deutsch verfügbar (Systemsprache oder Android-Einstellung "Sprache pro App").
- Aufnahmen der Wear-OS-App kommen über das Protokoll in [wear-protocol.de.md](wear-protocol.de.md) an.

## Auf dem Handy

- **Auf diesem Handy transkribieren** (Einstellungen, Transkription; 64-Bit-Handys): NVIDIA Parakeet v3 über sherpa-onnx. Es wird kein Audio verschickt. Mit „Cloud für Titel nutzen“ geht nur der Text an den Titel-Anbieter, mit „Cloud nur für lange Aufnahmen (>2m) nutzen“ das Audio von Aufnahmen ab 2 Minuten an den Anbieter für die Transkription. Beides ist standardmäßig aus. Mit „Nur Cloud“ geht alles Audio an den Anbieter; „Cloud für Titel nutzen“ gibt es auch dort. Die Seite fragt nach dem API-Schlüssel jedes Anbieters, den diese Einstellungen brauchen. Das Modell (etwa 670 MB) wird auf Wunsch aus einem festen Stand bei Hugging Face geladen und per SHA-256 geprüft. Verschwindet die App vom Bildschirm, wird die angefangene Aufnahme im Hintergrund fertig transkribiert; die übrigen warten, bis die App wieder geöffnet wird.
- **Live-Vorschau beim Aufnehmen** (nur mit „Auf dem Handy“; braucht das Sprachmodell oder Android 13 mit Spracherkennung auf dem Gerät): Android schreibt mit, Parakeet prüft jeden Satz, Abweichungen sind markiert. Hört Android nichts, meist weil sein Sprachpaket fehlt, schreibt Parakeet allein. Die Sprache dafür steht unter dem Schalter (sonst gilt die des Handys); fehlt ihr Sprachpaket, bietet Jotter dort und beim Aufnehmen an, es von Android laden zu lassen. Die Vorschau wird nicht gespeichert; das Transkript entsteht danach aus der Aufnahme. Sie liest in der Datei mit, die der Rekorder schreibt (manche Handys geben einem zweiten Mikrofon-Zugriff nur Stille): Eine solche Aufnahme entsteht als ADTS-Strom und kommt am Ende ohne neues Kodieren in eine `.m4a`.

Noch nicht: Titel von einem Modell auf dem Handy (ohne „Cloud für Titel nutzen“ entstehen sie nach einer einfachen Regel).

## Updates

Einstellungen > Updates hat dieselben Optionen wie Jotter für Windows: einmal täglich suchen (oder mit „Jetzt prüfen“), Release-Kanal, Popup und „Updates automatisch installieren“. Die App liest die öffentliche Release-Liste von `Zytrel/Jotter` auf GitHub und nimmt nur ein Release, in dem eine Handy-APK genau dieser Version liegt, mit dem Namen `Jotter-Android-<Version>.apk`. Der Windows-Installer im selben Release wird übergangen; eine Uhr-APK geht an die Uhr, siehe [wear-protocol.de.md](wear-protocol.de.md#die-uhr-app-aktualisieren). Größe und SHA-256 werden vor dem Installieren gegen GitHub geprüft.

Was Android anders macht als Windows:

- Jotter braucht einmal die Berechtigung „Unbekannte Apps installieren“. Die Seite weist darauf hin und öffnet die passende Android-Einstellung.
- Ab Android 12 darf sich Jotter normalerweise ohne Rückfrage aktualisieren; Android kann trotzdem fragen, dann wird die Version nur angeboten. Bis Android 11 fragt es jedes Mal.
- Automatische Updates werden nur installiert, während Jotter geschlossen ist und nichts läuft (keine Aufnahme, keine Transkription, kein Abgleich), und nur über eine Verbindung ohne Datenlimit. Android beendet die App für das Update und öffnet sie nicht wieder.
- Die neue APK muss mit demselben Schlüssel signiert sein wie die installierte und einen höheren `versionCode` haben. Sonst lehnt Android sie ab, und die installierte Version bleibt.
- Debug-Builds melden eine neue Version nur.

Google Play erlaubt nicht, dass sich eine App auf anderem Weg selbst aktualisiert. Ein Build für Play lässt die Funktion mit `-Pjotter.selfUpdate=false` weg: keine Seite, keine Suche, keine Installations-Berechtigung.

## Umzug von app.jotter

Bis 1.3.0-Alpha2 hieß das Paket der Handy- und der Uhr-App `app.jotter`, jetzt `pjisoft.zytrel.jotter`. Für Android ist das eine andere App: Sie wird neben der alten installiert, die alte kann sich nicht auf sie aktualisieren, und Einstellungen, API-Schlüssel, Widgets, die Kachel und die Berechtigungen müssen neu eingerichtet werden. Handy und Uhr finden sich nur, wenn beide alt oder beide neu sind.

1. Die alte Uhr-App alles an die alte Handy-App senden lassen („warten auf Versand“ ist weg) und die alte Handy-App öffnen, bis nichts mehr verarbeitet wird.
2. Mit Google Drive: in der alten App noch einmal synchronisieren und prüfen, dass die neuesten Aufnahmen im Drive-Ordner `Jotter` liegen. Danach in der alten App von Drive abmelden, damit nicht zwei Apps am selben Ordner arbeiten.
3. Die neue App auf Handy und Uhr installieren. Mit Google Drive anmelden; die Aufnahmen kommen von dort. Ohne Drive: Einstellungen > Speicher > **Aufnahmen aus einem Ordner hierher verschieben** und in Androids Dateiauswahl das alte „Jotter“ wählen. Ein eigener Ordner wird einfach wieder ausgewählt.
4. Die alten Apps erst entfernen, wenn alle Aufnahmen in der neuen sind. Das Deinstallieren löscht den Speicher der alten App, mit `Backup` und „Zuletzt gelöscht“, die nicht auf Drive liegen.

## Bauen und installieren

Fertige APKs gibt es in diesem Repository nicht; bauen Sie die App aus dem Quellcode. Sie brauchen JDK 17 und das Android SDK (Plattform 36), zum Beispiel über Android Studio.

1. Führen Sie im Ordner `android` den Befehl `./gradlew :app:assembleDebug` aus (unter Windows `.\gradlew.bat :app:assembleDebug`). Die Uhr-App wird im Ordner `wear` genauso gebaut.
2. Die APK liegt danach unter `app/build/outputs/apk/debug/app-debug.apk`. Installieren Sie sie wie unten gezeigt mit `adb`, oder kopieren Sie sie aufs Handy.
3. Wenn Sie die kopierte APK auf dem Handy öffnen, erlauben Sie "Unbekannte Apps installieren" für die App, mit der Sie sie geöffnet haben.
4. Beim ersten Start wählen, wie transkribiert wird: auf dem Handy (das Modell wird geladen), nur mit einem Online-Dienst (dann in den Einstellungen einen Anbieter wählen, Groq ist kostenlos, und den API-Schlüssel eingeben) oder gar nicht.

Mit `adb` über USB (Entwickleroptionen an):

```
adb install -r app/build/outputs/apk/debug/app-debug.apk
```
