[English](android-google-drive.md) | Deutsch

# Android: Aufnahmen zu Google Drive / auf den PC bringen

Zwei Wege. Der erste braucht nichts aus der Google-Entwicklerkonsole und ist der empfohlene Standard.

## Option 1 (Standard): eine Sync-App auf dem Handy

Jotter hält seinen Audio-Ordner auf dem Handy. Eine Sync-App kopiert diesen Ordner in beide Richtungen zu Google Drive (oder direkt auf den PC).
Jotter kann das nicht selbst über die Ordnerauswahl von Android: Google Drive unterstützt dort keine Ordnerauswahl (`ACTION_OPEN_DOCUMENT_TREE`).

1. In Jotter, Einstellungen > Ordner: einen normalen Ordner auf dem Handy wählen, z. B. `Documents/Jotter`.
2. Eine Sync-App installieren, zum Beispiel FolderSync oder Autosync (Drive) oder Syncthing (Handy zum PC, ohne Cloud).
3. Ein Sync-Paar anlegen: der Jotter-Ordner auf dem Handy und ein Drive-Ordner (oder der PC), Richtung beidseitig, bei Änderung oder nach Zeitplan ausführen.
4. Auf dem PC Jotter über den Google-Drive-Desktop-Client (oder den Syncthing-Ordner) auf denselben Drive-Ordner zeigen lassen.

Beidseitig ist wichtig: Jotter auf dem Handy benennt Aufnahmen um und fügt Transkripte hinzu, und der PC kann dasselbe tun.

## Option 2 (optional): In Jotter mit Google anmelden

Optionale, beidseitige Synchronisierung des Audio-Ordners (Aufnahmen und Transkripte) mit einem Ordner namens `Jotter` im Google Drive der Nutzerin oder des Nutzers: derselbe Ordner und dieselben Regeln wie in der Windows-App.

- **Anmeldung:** Authorization API der Google Play-Dienste. Kein Client-Secret und kein Refresh-Token in der App; die Play-Dienste behalten die Freigabe.
- **Scope:** nur `drive.file` (nicht sensibel, keine Google-Verifizierung nötig). Die App sieht nur den Ordner und die Dateien, die von Clients desselben Google-Cloud-Projekts erstellt wurden (diese App und die Windows-App).
- **Richtung:** in beide Richtungen. Neue und geänderte Drive-Dateien werden in den Zielordner des Handys heruntergeladen (er dient als lokaler Cache); Umbenennungen in Drive (z. B. der Titel, den die Windows-App einer Aufnahme gibt) werden lokal übernommen; in Drive entfernte Dateien werden lokal entfernt, in "Zuletzt gelöscht", wenn diese Einstellung an ist. Neue und geänderte lokale Dateien werden hochgeladen; auf dem Handy entfernte oder umbenannte Dateien kommen in den Drive-Papierkorb. In Drive wird nichts endgültig gelöscht.
- **Sicherheitsregeln:** Eine Datei, die in Drive entfernt, aber seit dem letzten Abgleich auf dem Handy geändert wurde, bleibt erhalten und wird erneut hochgeladen. Eine leere Drive- oder Handy-Auflistung entfernt nie etwas. Haben beide Seiten eine Datei geändert, gewinnt die spätere Bearbeitung (nicht der spätere Upload), und die unterlegene wird in den Unterordner `Replaced` kopiert. Downloads laufen über eine temporäre Datei, sodass ein abgebrochener Download nie eine lokale Datei beschädigt.
- **Google Docs (optional, standardmäßig aus):** jedes Transkript zusätzlich als Google Doc im Unterordner `Transcripts`, nur in eine Richtung, mit denselben Regeln und demselben gemeinsamen Schalter wie in der Windows-App (`TranscriptDocs.kt`; siehe README).
- **Wann es läuft:** bei "Jetzt synchronisieren", wenn die App geöffnet wird oder sich Notizen ändern (Sterne und zum ersten Mal geöffnete Notizen warten ein paar Sekunden auf weitere; beim Verlassen der App übernimmt sie der Hintergrundlauf), alle 2 Minuten, solange die App zu sehen ist (eine kleine Anfrage, wenn sich in Drive nichts geändert hat), und im Hintergrund etwa alle 30 Minuten bei Netzwerkverbindung (WorkManager; Android kann das verschieben). Beide Zeiten lassen sich in den Google-Drive-Einstellungen ändern.
- **Zustand:** die Drive-Datei-ID jeder synchronisierten Datei mit der Prüfsumme/Zeit, die Drive hatte, und der Größe/Zeit, die die lokale Datei danach hatte (App-privater Speicher). Heruntergeladene Dateien werden daher nie zurückgeladen. Der von der früheren einseitigen Version geschriebene Zustand wird übernommen.
- **Einschränkung von `drive.file`:** Eine Datei im Ordner `Jotter`, die nicht von diesem Google-Cloud-Projekt erstellt wurde (von Hand in der Drive-Weboberfläche hinzugefügt oder von einem anderen OAuth-Client), ist für die App unsichtbar und wird daher nie heruntergeladen. Die Windows-App nutzt dasselbe Projekt, ihre Dateien sind also sichtbar.
- **Code:** `android/core/.../DriveSync.kt` (der Abgleich, getestet mit einem Fake-Drive und einem Fake-Ordner), `DriveApi.kt` und `android/app/.../cloud/` (`DriveManager`, `SafLocalFolder`, `DriveSyncWorker`), Oberfläche in `ui/DriveSection.kt`.

Die Windows-App meldet sich genauso an (Installed-App-OAuth, `drive.file`) mit einem Desktop-Client desselben Google-Cloud-Projekts und nutzt in beide Richtungen denselben Ordner `Jotter` in Meine Ablage. `drive.file` sieht nur Dateien, die von Clients desselben Projekts erstellt wurden, daher müssen der Android- und der Desktop-Client in einem Projekt liegen. Dateien, die jemand von Hand in den Ordner legt, sind für keine der beiden Apps sichtbar.

### Einmalige Einrichtung in der Google Cloud Console (pro Signaturschlüssel, kostenlos)

Es ist keine kostenpflichtige Verifizierung nötig: `drive.file` ist ein nicht sensibler Scope, und die App bleibt im Status *Testing* mit Ihrem eigenen Konto als Testnutzer.

1. Ein Projekt anlegen oder wählen, dann **APIs & Services > Library > Google Drive API > Enable**.
2. **OAuth consent screen** (Google Auth Platform): Nutzertyp External, App-Name Jotter, `.../auth/drive.file` als Scope hinzufügen. Im Status *Testing* lassen und Ihr Google-Konto unter **Test users** eintragen (eine persönliche App braucht keine Verifizierung).
3. **Credentials > Create credentials > OAuth client ID > Android**: Paketname `pjisoft.zytrel.jotter`, SHA-1 des Signaturschlüssels. Für den gemeinsamen Debug-Schlüssel (`signing/jotter-debug.keystore`) ist das `8B:C2:26:1F:E2:D1:CB:70:83:5B:25:06:FC:BE:D1:7E:DB:57:AC:D6`.
4. In die App kommt nichts hinein. Installieren, dann Einstellungen > Cloud-Upload: Google Drive > Mit Google anmelden.

Ein Release-Build, der mit einem anderen Schlüssel signiert ist, braucht einen eigenen Android-OAuth-Client mit der SHA-1 dieses Schlüssels (dem Play-App-Signing-Schlüssel, wenn er dort veröffentlicht wird).

### Desktop-Client (Windows-App)

**Credentials > Create credentials > OAuth client ID > Desktop app.** Der Windows-Build kompiliert den Client (ID und Secret) leicht verschleiert aus der git-ignorierten `google-client.json` im Repository-Stammordner ein (`GoogleClientConfig`); neben die exe wird nichts kopiert.
