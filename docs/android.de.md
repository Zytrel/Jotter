[English](android.md) | Deutsch

# Jotter für Android (Alpha)

Native Kotlin-App (Jetpack Compose) in [`android/`](../android). Mobil gibt es nur Cloud: Aufnahmen werden zur Transkription und Titelerzeugung an Online-Anbieter gesendet, getrennt wählbar (Groq, Google Gemini, OpenAI, Anthropic nur für Titel, AssemblyAI und Deepgram nur für Transkription, oder ein eigener OpenAI-kompatibler Endpunkt). Nur Debug-Builds, signiert mit dem gemeinsamen öffentlichen Debug-Schlüssel in [`signing/`](../signing).

## Was die App kann

- Dunkel oder hell („Design“ unter Einstellungen > Erweitert und Fehlersuche; eine neue Installation folgt dem System). Auf Tablets und einem quer gehaltenen Handy bleibt die Liste links stehen, die Notiz steht daneben. Eine Liste der Notizen nach Datum gruppiert (Heute, Diese Woche, ...) mit Titel, Datum, Dauer und Größe sowie Suche. Ein goldener Aufnahme-Knopf öffnet den Aufnahmebildschirm (Pause, Verwerfen, Speichern); die Aufnahme läuft bei ausgeschaltetem Bildschirm weiter, und eine Benachrichtigung zeigt sie an und kann sie beenden. Aufnahmen sind immer AAC-`.m4a`, in Stereo, wenn das Mikrofon es liefert; die Klangqualität steht unter Einstellungen > Feinabstimmung (Mittel: 44,1 kHz, 128 kbit/s).
- Der Notizbildschirm zeigt das Transkript und einen Player mit nach Lautstärke eingefärbter Wellenform (Abspielen, 5 Sekunden zurück und vor, Tempo); Teilen (Titel und Transkript als Text, zum Beispiel an Google Keep, die Audiodatei oder beides; die zuletzt benutzte App steht oben) und Löschen sind oben; ein Tipp auf den Titel benennt die Notiz um.
- Optionale Google-Drive-Synchronisierung, siehe [android-google-drive.de.md](android-google-drive.de.md).
- Sie wählen einen Audio-Ordner (Storage Access Framework). Solange die App geöffnet ist, transkribiert sie Aufnahmen ohne richtigen Namen, schreibt `<Name>.txt` daneben und benennt sie in `JJJJ-MM-TT HHmm (n) - Titel.m4a` um (der Zähler erscheint erst ab der zweiten Aufnahme in einer Minute).
- Neue, noch nicht geöffnete Notizen zeigen einen grünen Punkt. Öffnen Sie das Transkript einer Notiz, um es zu bearbeiten oder erneut zu transkribieren.
- Aufnahmen ohne Sprache werden gelöscht. Mit **Originale sichern** (Standard: an) werden sie vorher nach `Backup/` im Audio-Ordner kopiert.
- API-Schlüssel werden verschlüsselt gespeichert (Android Keystore). Das Schlüsselfeld bleibt leer und zeigt "Gespeichert".
- Standardmäßig Englisch, Deutsch verfügbar (Systemsprache oder Android-Einstellung "Sprache pro App").
- Aufnahmen der Wear-OS-App kommen über das Protokoll in [wear-protocol.de.md](wear-protocol.de.md) an.

Noch nicht: lokale Transkription.

## Bauen und installieren

Fertige APKs gibt es in diesem Repository nicht; bauen Sie die App aus dem Quellcode. Sie brauchen JDK 17 und das Android SDK (Plattform 36), zum Beispiel über Android Studio.

1. Führen Sie im Ordner `android` den Befehl `./gradlew :app:assembleDebug` aus (unter Windows `.\gradlew.bat :app:assembleDebug`). Die Uhr-App wird im Ordner `wear` genauso gebaut.
2. Die APK liegt danach unter `app/build/outputs/apk/debug/app-debug.apk`. Installieren Sie sie wie unten gezeigt mit `adb`, oder kopieren Sie sie aufs Handy.
3. Wenn Sie die kopierte APK auf dem Handy öffnen, erlauben Sie "Unbekannte Apps installieren" für die App, mit der Sie sie geöffnet haben.
4. In Jotter: Audio-Ordner wählen, die Einstellungen öffnen, einen Anbieter wählen (Groq ist kostenlos), den API-Schlüssel eingeben und speichern.

Mit `adb` über USB (Entwickleroptionen an):

```
adb install -r app/build/outputs/apk/debug/app-debug.apk
```
