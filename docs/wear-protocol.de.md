[English](wear-protocol.md) | Deutsch

# Übergabeprotokoll von Wear OS ans Handy (Version 1)

Die Uhr-App (Pixel Watch 1, Wear OS 3.5, API 30+) **nimmt nur auf** und **liefert aus**. Sie transkribiert nie. Die Handy-App ([android/](../android)) empfängt die Aufnahme, legt sie im Audio-Ordner der Nutzerin oder des Nutzers ab und verarbeitet sie wie jede andere Notiz.

Transport: die Wearable Data Layer (Google Play-Dienste, `com.google.android.gms:play-services-wearable`). Große Nutzdaten laufen über `ChannelClient` (ein Stream), kleine Steuernachrichten über `MessageClient`, und das Aussehen ist ein Data Item (`DataClient`).

Beide Apps müssen dieselbe **Application-ID** nutzen (`pjisoft.zytrel.jotter` auf dem Handy, `pjisoft.zytrel.jotter` auf der Uhr) und mit demselben Schlüssel signiert sein (für den Prototyp genügt der Debug-Schlüssel), sonst routet die Data Layer nicht zwischen ihnen.

## Bezeichner

| Name | Wert |
|---|---|
| Handy-Capability (von der Handy-App in `res/values/wear.xml` deklariert) | `jotter_phone_receiver` |
| Uhr-Capability (von der Uhr-App in `res/values/wear.xml` deklariert) | `jotter_watch_copies` |
| Kanalpfad (Uhr zum Handy) | `/jotter/recording/v1` |
| Ack-Nachrichtenpfad (Handy zur Uhr) | `/jotter/ack/v1` |
| Status-Nachrichtenpfad (Uhr zum Handy, optional) | `/jotter/ping/v1` |

## Aufnahmeformat

- Container MPEG-4-Audio, Endung `m4a`, MIME `audio/mp4`; AAC-LC, mono, 16 kHz, 64 kbit/s (`MediaRecorder.OutputFormat.MPEG_4`, `AudioEncoder.AAC`, Abtastrate 16000, Kanäle 1, Bitrate 64000). Etwa 0,5 MB pro Minute.
- Nur Sprache. Keine Lautstärke-Normalisierung auf der Uhr (das entscheidet die Handy-Seite).

## Auslieferung

1. Die Uhr behält jede fertige Aufnahme in ihrem app-privaten Speicher zusammen mit einer kleinen Sidecar-Datei (`<id>.json`), die den unten beschriebenen Header enthält, bis das Handy sie bestätigt hat.
2. Zum Ausliefern sucht die Uhr Knoten mit `CapabilityClient.getCapability("jotter_phone_receiver", FILTER_REACHABLE)` und wählt den nahen Knoten (der erste genügt; normalerweise gibt es genau einen).
3. Sie öffnet `ChannelClient.openChannel(nodeId, "/jotter/recording/v1")` und schreibt in den Ausgabestrom des Kanals:
   1. Eine UTF-8-JSON-Zeile (den Header), beendet mit `\n`.
   2. Genau `size` Bytes der Audiodatei.
4. Sie schließt den Ausgabestrom und den Kanal.
5. Das Handy antwortet mit einer `MessageClient`-Nachricht an den Uhr-Knoten auf `/jotter/ack/v1`, Nutzdaten = die Aufnahme-`id` als UTF-8, **nachdem** die Datei dauerhaft auf dem Handy gespeichert ist. Die Uhr löscht Aufnahme und Sidecar erst nach Erhalt dieses Acks.
6. Kein Ack innerhalb von 60 s oder kein erreichbares Handy: Datei behalten und später erneut versuchen (wenn das Handy verbunden ist, beim Start der App oder über einen periodischen `WorkManager`-Job, höchstens alle 15 Minuten). Dieselbe Aufnahme zweimal zu senden ist unproblematisch: Das Handy ignoriert bereits gespeicherte IDs und bestätigt nur erneut.

### Header (eine JSON-Zeile)

```json
{"v":1,"id":"3f2b7c0e-6c1f-4f2e-9a43-1f0f7d3b5a10","startedAt":"2026-12-07T06:15:30+01:00","durationMs":48210,"ext":"m4a","size":412345,"source":"wear","keeps":true}
```

| Feld | Typ | Bedeutung |
|---|---|---|
| `v` | int | Protokollversion, derzeit `1`. Das Handy lehnt andere Versionen ab (es schließt den Kanal ohne Ack). |
| `id` | string | Zufällige UUID pro Aufnahme, der Idempotenzschlüssel. |
| `startedAt` | string | Aufnahmebeginn, ISO-8601 mit dem UTC-Offset der Uhr. Das Handy leitet daraus den Dateinamen ab. |
| `durationMs` | int | Länge in Millisekunden (informativ). |
| `ext` | string | Dateiendung ohne Punkt. Version 1: `m4a`. |
| `size` | int | Bytelänge des Audios, das auf die Header-Zeile folgt. |
| `source` | string | Immer `wear`. |
| `keeps` | bool | Optional. `false`: Die Uhr löscht die Aufnahme, sobald sie bestätigt ist ("Nach Sync löschen"), das Handy schickt für sie also nichts zurück. Fehlt das Feld (ältere Uhr-App), gilt `true`. |

## Was das Handy tut

1. `JotterWearListenerService` (ein `WearableListenerService`) empfängt `onChannelOpened`, liest die Header-Zeile, dann `size` Bytes.
2. Er prüft die ID gegen seine Liste empfangener IDs (30 Tage aufbewahrt).
3. Er speichert das Audio als `JJJJ-MM-TT HHmmh.m4a` (Ortszeit von `startedAt`, mit ` (2)` usw., falls diese Minute belegt ist) im **Audio-Ordner**, den die Nutzerin oder der Nutzer in der App gewählt hat. Das ist ein Platzhaltername; die normale Pipeline (transkribieren, Titel, Umbenennen in `JJJJ-MM-TT HHmmh (n) - Titel.m4a`) benennt später um. Ist noch kein Ordner gewählt oder nicht beschreibbar, landet die Datei im privaten `inbox/` der App und wird in den Ordner verschoben, sobald einer verfügbar ist. Beide Orte gelten als dauerhaft gespeichert.
4. Sendet das Ack. Die Verarbeitung (Bearbeitung, Transkription, Titel, Umbenennen, Drive-Abgleich) läuft direkt nach dem Speichern der Datei im Hintergrund über einen WorkManager-Job (`WearProcessWorker`), auch bei geschlossener App; bei geöffneter App übernimmt das deren ViewModel; der grüne "Neue Notiz"-Punkt erscheint für die Aufnahme wie bei jeder neuen Notiz.

## Uhr-Einstellungen, die die Auslieferung beeinflussen

- **Auto-Sync zum Handy** (Standard: an). Aus: Fertige Notizen bleiben auf der Uhr in der Warteschlange und werden nur gesendet, wenn die Nutzerin oder der Nutzer im Uhr-Menü unter "Aufnahmen" auf "Jetzt senden" tippt. Beim Einschalten werden die wartenden Notizen sofort gesendet. Das Übertragungsprotokoll ändert sich nicht.
- **Nach Sync löschen** (Standard: an). Aus: Nach dem Ack des Handys entfernt die Uhr die Notiz aus ihrer Warteschlange, behält aber die Audiodatei. Die obigen Ack-Regeln bleiben unverändert.
- **Von der Uhr löschen** (nie oder nach 1, 7 oder 30 Tagen; Standard: nie; nur sichtbar, solange "Nach Sync löschen" aus ist). Entfernt eine behaltene Aufnahme so viele Tage nach dem Ack des Handys. Aufnahmen, die das Handy noch nicht bestätigt hat, werden nie automatisch entfernt.

- **Kompletter Sync** (Standard: aus; direkt unter "Nach Sync löschen", ausgegraut, solange das an ist). Die Uhr listet jede Aufnahme der Handy-App, siehe "Kompletter Sync" unten.

Der Menüeintrag "Aufnahmen" (nur vorhanden, solange Aufnahmen auf der Uhr liegen) listet die wartenden und die behaltenen Aufnahmen zum Abspielen und Löschen. Vor dem Löschen einer wartenden wird gewarnt, weil sie nirgends sonst liegt; eine Aufnahme, die gerade gesendet wird, lässt sich nicht löschen. Das Handy erfährt vom Löschen nur bei "Kompletter Sync".

## Bearbeitete Aufnahmen zurück auf die Uhr

Am Handy gibt es dafür keinen Schalter: Ob eine Uhr Aufnahmen behält, stellt man an der Uhr ein. Ersetzt wird die Kopie, die die Uhr behalten hat (**Nach Sync löschen** aus), wenn die Datei dieser Aufnahme am Handy nicht mehr den Inhalt hat, der auf der Uhr liegt, egal ob sie am Handy bearbeitet wurde oder die Änderung über Drive kam.

Das Handy merkt sich zu jeder empfangenen Aufnahme die `id`, den Uhr-Knoten, den Audioordner, den Dateinamen samt Umbenennungen und die SHA-256-Prüfsumme der Aufnahme auf der Uhr. Es sendet das Audio erst, wenn die Uhr danach fragt.

Die Zuordnung gilt für den Ordner, in dem das Handy die Aufnahme speichert. Das gilt auch beim Verschieben aus dem Posteingang. Nach einem Ordnerwechsel pausieren die Aktualisierungen für den bisherigen Ordner, selbst wenn der neue Ordner eine gleichnamige Datei enthält. Bei älteren Zuordnungen ohne Ordner prüft das Handy zuerst, ob das Audio mit der letzten bekannten Kopie auf dem Handy oder der Uhr übereinstimmt. Falls keine der beiden passt, überspringt es die Aktualisierung.

Alles aus diesem und dem nächsten Abschnitt geht nur an eine Uhr, die erreichbar ist und die Capability `jotter_watch_copies` deklariert (`CapabilityClient.getCapability("jotter_watch_copies", FILTER_REACHABLE)`). Eine ältere Uhr-App beantwortet diese Nachrichten nicht, eine Uhr außer Reichweite kann es nicht: Ohne die Prüfung würde das Handy bei jedem Nachsehen alles neu lesen und senden. Das Handy merkt sich außerdem, was es zu einer Datei ermittelt hat (SHA-256 des Audios, Inhalt der Textnachricht), zusammen mit Größe und Zeit der Datei, und liest beim Nachsehen nur Dateien, die sich geändert haben.

Das Handy meldet sich nur bei einem echten Unterschied bei der Uhr. Es sieht nach, wenn sich am Handy Titel, Transkript oder Audio geändert haben (eine Uhr-Aufnahme wurde verarbeitet, eine Bearbeitung in der App, ein Drive-Abgleich, der eine Aufnahme, einen Namen oder ein Transkript gebracht hat) und wenn die Uhr mit `check` darum bittet; nicht beim Start der App, beim Aktualisieren der Liste oder nach einem Drive-Abgleich ohne solche Änderung. Beim Nachsehen vergleicht es zuerst eine Auflistung des Audioordners mit dem, was die Uhren bestätigt haben. Zeigt die keinen Unterschied, endet es dort: keine Suche nach der Uhr, keine Nachricht.

| Pfad | Richtung | Art | Inhalt |
|---|---|---|---|
| `/jotter/offer/v1` | Handy an Uhr | Nachricht | `id` |
| `/jotter/want/v1` | Uhr an Handy | Nachricht | `id`: die Kopie ist da, bitte senden |
| `/jotter/gone/v1` | Uhr an Handy | Nachricht | `id`: nichts zu ersetzen; das Handy vergisst sie |
| `/jotter/replace/v1` | Handy an Uhr | Kanal | eine JSON-Zeile `{"v":1,"id":…,"size":…,"sha256":…,"durationMs":…}` und `\n`, dann `size` Bytes |
| `/jotter/replaced/v1` | Uhr an Handy | Nachricht | `id sha256` |
| `/jotter/check/v1` | Uhr an Handy | Nachricht | leer: jetzt nach Änderungen sehen |
| `/jotter/delete/v1` | Handy an Uhr | Nachricht | `id`: die Aufnahme wurde gelöscht, die behaltene Kopie entfernen |

Solange die Aufnahme noch in der Warteschlange oder im Player offen ist, antwortet die Uhr nicht; das Handy bietet sie beim nächsten Nachsehen erneut an (siehe oben). Die Uhr bittet darum, wenn ihre App geöffnet wird (höchstens einmal pro Minute und nur, solange sie eine gesendete Aufnahme behält). Das Handy sieht dann nach wie nach einer eigenen Änderung und schickt nur, was abweicht, auch Titel und Transkripte; eine ältere Handy-App ignoriert die Nachricht. Das neue Audio wird neben die alte Datei geschrieben und erst darüber umbenannt, wenn Größe und SHA-256 stimmen und die Aufnahme noch behalten ist: Eine abgebrochene Übertragung lässt die alte stehen, eine gelöschte Aufnahme kommt nicht zurück. Ein `durationMs` von 0 (das Handy konnte die Länge nicht lesen) lässt die Länge stehen, die die Uhr kennt. Aufnahmen, die vor diesem Stand der Handy-App ankamen, kennt sie nicht und ersetzt sie nicht.

## Gelöschte Aufnahmen

Wird eine Aufnahme in der Handy-App gelöscht, von Hand oder weil keine Sprache in ihr gefunden wurde, oder auf einem anderen Gerät und der Drive-Abgleich entfernt sie am Handy, verschwindet auch die Kopie, die die Uhr behalten hat. Das Handy behält den Eintrag der Aufnahme als gelöscht markiert und schickt beim nächsten Nachsehen `delete`; das folgt direkt auf das Löschen. Eine Uhr außer Reichweite erfährt es bei einem späteren Nachsehen, spätestens wenn ihre App geöffnet wird (`check`). Die Uhr entfernt die Kopie und antwortet mit `gone`, auch wenn sie die Aufnahme nicht mehr hat; das Handy vergisst den Eintrag dann. Eine Aufnahme, die im Player offen ist, verschwindet, wenn der Player geschlossen wird. Eine Aufnahme, die die Uhr noch nicht übergeben hat, wird so nie entfernt: Die Uhr antwortet nicht, und das Handy meldet es später erneut.

Nur ein solches Löschen zählt. Fehlt eine Datei aus einem anderen Grund (Ordner nicht lesbar oder gewechselt, Datei außerhalb von Jotter entfernt, ein Duplikat, das der Abgleich weggeräumt hat), bleibt die Kopie auf der Uhr. Kommt die Aufnahme aus "Zuletzt gelöscht" zurück, bevor die Uhr es erfahren hat, wird nichts gelöscht. Ein Löschen, das binnen 30 Tagen keine Uhr bestätigt hat (eine ältere Uhr-App kennt die Nachricht nicht), wird aufgegeben.

## Kompletter Sync

Ein Schalter in den Uhr-Einstellungen, standardmäßig aus, nur wählbar, solange "Nach Sync löschen" aus ist. Damit spiegelt die Uhr die Liste der Handy-App: jede Aufnahme des Audio-Ordners, auch am Handy aufgenommene oder über Drive gekommene, mit Titel und Transkript. Audio wird nicht vorab kopiert. Die Uhr holt es, wenn eine Aufnahme abgespielt wird.

| Pfad | Richtung | Art | Inhalt |
|---|---|---|---|
| `/jotter/mirror/v1` | Uhr an Handy | Nachricht | `1` oder `0`: die Option ist an oder aus |
| `/jotter/mirrored/v1` | Handy an Uhr | Nachricht | dasselbe `1` oder `0` |
| `/jotter/fetch/v1` | Uhr an Handy | Nachricht | `id`: das Audio dieser Aufnahme jetzt senden |
| `/jotter/dropped/v1` | Uhr an Handy | Nachricht | `id`, als Antwort auf ein Angebot: hier gelistet, aber ohne Audio |
| `/jotter/erase/v1` | Uhr an Handy | Nachricht | `{"v":1,"id":…,"startedAt":…}`: diese Aufnahme wurde auf der Uhr von Hand gelöscht |
| `/jotter/erased/v1` | Handy an Uhr | Nachricht | `id`: zur Kenntnis genommen |

**Einschalten.** Die Uhr sagt `mirror` `1`, bis das Handy antwortet (nach der Änderung, beim Öffnen der Uhr-App, wenn das Handy in Reichweite kommt). Von da an trägt jeder Blick des Handys (siehe "Bearbeitete Aufnahmen zurück auf die Uhr": nur nach einer echten Änderung oder wenn die Uhr mit `check` fragt) auch jede Audiodatei des Ordners ein, die diese Uhr noch nicht listet, die neuesten zuerst, unter einer neuen id, und sendet ihre Text-Nachricht mit zwei weiteren Feldern, `startedAt` und `durationMs`. Eine Uhr mit eingeschalteter Option listet aus so einer Nachricht eine Aufnahme, die sie nicht hat, ohne Audio; eine Text-Nachricht ohne diese Felder für eine unbekannte Aufnahme wird weiter mit `gone` beantwortet. Kommt `mirror` `1` erneut, sendet das Handy alle Titel und Transkripte neu, so bekommt eine Uhr mit neu installierter App ihre Liste zurück.

Auf diesem Weg kommen Aufnahmen nur dazu. Aus einer Aufnahme, die auf einer Seite fehlt, wird nie etwas geschlossen: Eine leere Uhr, ein nicht lesbarer oder gewechselter Audio-Ordner oder eine Neuinstallation löscht nie etwas. Löschungen gehen nur als ausdrückliche Nachrichten `delete` (Handy an Uhr) und `erase` (Uhr an Handy).

**Audio.** Für eine Aufnahme, die die Uhr ohne Audio listet, bietet das Handy nichts an. Spielt man sie ab, sendet die Uhr `fetch`, und das Handy schickt das Audio über `/jotter/replace/v1`, egal was "Bearbeitetes Audio zurück an die Uhr senden" sagt; die Uhr bestätigt wie üblich mit `replaced`. Eine Uhr, die ein Angebot für eine Aufnahme bekommt, deren Audio sie nicht hält, antwortet `dropped`, und das Handy bietet nicht weiter an.

**Von der Uhr löschen** (nach 1, 7 oder 30 Tagen) bleibt wählbar. Beim kompletten Sync räumt es nur das Audio weg; die Aufnahme bleibt in der Liste, und das Audio kommt beim Abspielen wieder. Die Frist zählt ab dem Ack des Handys oder ab dem letzten Holen des Audios bzw. dem letzten Öffnen der Aufnahme. Das ist Aufräumen und wird dem Handy nie gemeldet. Aufnahmen, die das Handy noch nicht bestätigt hat, werden nie angefasst.

**Löschen auf der Uhr.** Nur ein Löschen von Hand in der Liste der Uhr wird weitergegeben, nach einer Rückfrage, die das sagt. Die Uhr merkt es sich (`<id>.gone`) und sagt `erase`, bis das Handy mit `erased` antwortet, höchstens 30 Tage lang. Bis dahin beantwortet sie für diese id weder ein Angebot noch einen Text mit `gone`, damit das Handy die Datei nicht aus den Augen verliert. Das Handy löscht genau die Datei, die es mit dieser id verknüpft hat, auf dem Weg eines Löschens von Hand in der App: in "Zuletzt gelöscht", sofern das nicht abgeschaltet ist, und von dort über Drive zu den anderen Geräten. Es behält die Datei und antwortet trotzdem `erased`, wenn die Aufnahme einen Stern hat, wenn sie zu einem anderen Audio-Ordner gehört oder nie einer Datei zugeordnet wurde, oder wenn der Dateiname eine andere Zeit trägt als `startedAt`. Für eine Aufnahme mit Stern bietet die Uhr das Löschen gar nicht erst an; das hier deckt einen Stern ab, von dem die Uhr noch nichts weiß. Eine behaltene Aufnahme mit Stern steht beim nächsten Blick wieder auf der Uhr. Solange die Aufnahme noch im Eingang des Handys wartet oder der Ordner nicht lesbar ist, antwortet das Handy nicht, und die Uhr fragt erneut.

**Ausschalten.** Die Uhr fragt vorher nach, weil die Aufnahmen dabei von der Uhr verschwinden: Das X (oder Wegwischen) ändert nichts, der Mülleimer schaltet den kompletten Sync aus und entfernt sie. Die Handy-App behält alles, und noch nicht gesendete Aufnahmen bleiben. Die Uhr sagt `mirror` `0`, und das Handy vergisst, was es dort ohne Audio gelistet hat. Das Einschalten von "Nach Sync löschen" beendet den kompletten Sync genauso, nach derselben Rückfrage; beim Abbrechen bleiben beide Schalter, wie sie waren.

## Titel und Transkripte

Zu jeder Aufnahme, die die Uhr noch hat, schickt das Handy Titel und Transkript, egal ob auch Audio zurückgeht. Sie sind klein und gehen deshalb ohne vorheriges Angebot als Nachricht raus. Hat die Uhr die Aufnahme nicht mehr, antwortet sie mit `gone`.

| Pfad | Richtung | Art | Inhalt |
|---|---|---|---|
| `/jotter/text/v1` | Handy an Uhr | Nachricht | `{"v":1,"id":…,"title":…,"text":…}`; beide dürfen leer sein, `text` wird bei 30000 Zeichen gekürzt. Für eine Uhr mit komplettem Sync zusätzlich `"startedAt"` (ISO-8601 mit Offset) und `"durationMs"`. `"star":true` bei einer Aufnahme mit Stern (sonst weggelassen): Die Uhr zeigt den Stern und bietet kein Löschen dafür an |
| `/jotter/texted/v1` | Uhr an Handy | Nachricht | `id sha256` der empfangenen Nachricht; das Handy sendet neu, wenn sich sein Inhalt ändert |
| `/jotter/texts/v1` | Handy an Uhr | Nachricht | `{"v":1,"items":[…]}`; jeder Eintrag ist ein `text`-Inhalt als JSON-String, genau so, wie er einzeln gesendet würde |
| `/jotter/textsdone/v1` | Uhr an Handy | Nachricht | eine Zeile pro Eintrag: `id sha256` (der Bytes des Eintrags) für einen übernommenen, nur die `id` für eine Aufnahme, die die Uhr nicht hat (wie `gone`) |

**Mehrere auf einmal.** Hat das Handy mehr als einen Titel oder ein Transkript für eine Uhr, zum Beispiel bei der ersten Liste eines kompletten Syncs, gehen sie gemeinsam in `texts`-Nachrichten statt mit einer Nachricht und einer Antwort pro Aufnahme. Das bekommt nur eine Uhr-App, die die Capability `jotter_watch_text_batch` meldet; jede andere erhält wie bisher einzelne `text`-Nachrichten, und eine Uhr-App, die `texts` kennt, nimmt von einer älteren Handy-App weiterhin einzelne an. Ein Bündel fasst höchstens 60 KB und 300 Einträge, damit es und seine Antwort deutlich unter der Grenze einer Nachricht bleiben; ein Inhalt, der dafür zu groß ist, geht einzeln. Jedes Bündel wird für sich beantwortet. Was unbeantwortet bleibt, weil eine Nachricht verloren ging, die Verbindung abbrach oder ein Eintrag nicht lesbar war, ist einfach weiter offen und geht beim nächsten Blick erneut raus; einen Eintrag zweimal zu übernehmen ändert nichts.

## Die Uhr-App aktualisieren

Die Handy-App findet neue Versionen auf GitHub ([android.de.md](android.de.md#updates)). Ein Release kann auch die Uhr-App enthalten, `Jotter-Wear-<Version>.apk`. Das Handy lädt sie, prüft Größe und SHA-256 und schickt sie an die Uhr, die sie installiert.

| Pfad | Richtung | Art | Inhalt |
|---|---|---|---|
| `/jotter/appask/v1` | Handy an Uhr | Nachricht | leer: Welche Version bist du? |
| `/jotter/app/v1` | Uhr an Handy | Nachricht | `{"v":1,"version":…,"stage":…,"next":…,"why":…,"debug":…}` |
| `/jotter/update/v1` | Handy an Uhr | Kanal | eine JSON-Zeile `{"v":1,"version":…,"size":…,"sha256":…,"asked":…}` und `\n`, danach `size` Bytes |

`stage` ist leer oder sagt, was aus der Version `next` wurde: `waiting` (auf der Uhr, wird installiert, sobald nichts dagegen spricht), `ask` (muss auf der Uhr erlaubt oder bestätigt werden), `blocked` (diese Uhr lässt Jotter nichts installieren) oder `failed` (`why` nennt den Grund). Die Uhr meldet das auf Nachfrage, nach jeder Änderung und direkt nach einem Update. Eine Uhr-App, die nicht antwortet (eine ältere oder ein Build ohne diese Funktion), bekommt nichts geschickt.

- **Wann gesendet wird.** Das Handy fragt nach einer Suche, die eine Uhr-App gefunden hat, beim Öffnen der Seite „Updates“ und höchstens einmal pro Stunde beim Öffnen der App. Mit „Updates automatisch installieren“ sendet es dann von selbst, über eine Verbindung ohne Datenlimit. Sonst tippt man auf „Uhr aktualisieren“ (`asked`). „Aus Datei…“ sendet eine Uhr-APK, die auf dem Handy liegt.
- **Wann installiert wird.** Nie während einer Aufnahme oder Übertragung und nicht, solange eine Aufnahme noch nicht auf dem Handy ist, auch nicht beim Antippen. Von selbst nur, während die Uhr-App nicht offen ist. Eine Aufnahme, die in den Sekunden der Installation gestartet wird, lehnt die Uhr mit einem Hinweis ab, weil Android die App dann beendet.
- **Was die Uhr erlaubt.** Jotter braucht die Berechtigung „Unbekannte Apps installieren“. Beim ersten Mal öffnet ein Tipp auf das Update (Benachrichtigung oder Jotter-Menü) die Einstellung dafür. Danach installieren sich Updates ohne Rückfrage. Ausprobiert im Emulator mit Wear OS 4 und 5. Wear OS 3 hat weder diese Seite noch eine Installation für Apps, dort antwortet die Uhr `blocked`; eine neue Version kommt dann mit `adb install -r` auf die Uhr.
- **Während gesendet wird.** Das Handy gibt auf, wenn 60 Sekunden lang kein Byte durchkam; eine langsame Übertragung, die weitergeht, hat kein Zeitlimit. Hat die Uhr 5 Sekunden nach dem Ende nichts gesagt, fragt das Handy noch einmal (`appask`), und nach weiteren 30 Sekunden steht auf der Seite, dass die Bestätigung fehlt. Deshalb sendet es die App nie ein zweites Mal; eine späte Antwort zählt noch.
- **Wach gehalten.** Die Google-Play-Dienste wecken eine App nur für den Beginn einer Übertragung. Während jeder längeren (Aufnahmen, bearbeitetes und nachgeladenes Audio, die Uhr-App) hält ein Job die App auf beiden Seiten am Laufen (`TransferWorker`; Aufnahmen verlassen die Uhr im `SendWorker`). Ohne ihn friert Android 14 eine App, die nicht auf dem Bildschirm ist, nach 10 Sekunden mitten in der Datei ein, und der Kanal schließt sich.
- **Wenn es nicht geht.** Die installierte Version bleibt. Das Handy sagt es einmal, sendet eine Version von selbst höchstens dreimal und schickt keine erneut, die die Uhr abgelehnt hat.
- Die neue APK muss mit demselben Schlüssel signiert sein wie die installierte Uhr-App und einen höheren `versionCode` haben.
- Die erste Uhr-App mit dieser Funktion muss von Hand installiert werden. Ein Build mit `-Pjotter.selfUpdate=false` (Google Play) lässt sie weg.

## Aussehen

Die Uhr-App hat keine eigene Einstellung für ihr Aussehen. Sie übernimmt, was in der Handy-App unter "UI / Theme" eingestellt ist.

| Pfad | Richtung | Art | Nutzdaten |
|---|---|---|---|
| `/jotter/look/v1` | Handy an Uhr | Data Item (`DataClient`, urgent) | `{"v":1,"style":"classic" oder "modern","colors":{…}}` |

- **Wann.** Das Handy schreibt es, wenn sich Design, Farben oder Stil ändern und wenn die App geöffnet wird. Die Google-Play-Dienste behalten das Data Item und geben es weiter, sobald die Uhr in Reichweite kommt; dasselbe noch einmal zu schreiben, erreicht niemanden. Die Uhr behält das letzte Aussehen, auch ohne Handy, und liest das Data Item beim Start ihrer App noch einmal.
- **Farben** gibt es nur beim Design "Eigene Farben". Die Namen sind die von `LookColors` in der Uhr-App, jeder Wert ist `#RRGGBB`, und was fehlt, behält die Farbe der Uhr. Das Handy rechnet sie aus (`WatchLook` in `android/core`), damit alles lesbar ist; die Uhr zeichnet nur.
- **Design.** Bei System, Hell und Dunkel bleibt die Uhr dunkel: Ihr Bildschirm bleibt beim Aufnehmen an, und der schwarze Rand geht in das Gehäuse über. Aus demselben Grund wird ein heller eigener Hintergrund abgedunkelt und behält seinen Farbton. Rot heißt weiterhin, dass etwas verworfen wird.
- **Kompatibilität.** Eine ältere Uhr-App hört nicht auf diesen Pfad. Von einer älteren Handy-App kommt nichts an. In beiden Fällen sieht die Uhr aus wie bisher. Ein unbekannter Stil zählt als "classic", unbekannte Farben werden ignoriert.

## Auf dem Handy öffnen (Uhr-Menü)

Der Menüeintrag "Auf dem Handy öffnen" nutzt `RemoteActivityHelper.startRemoteActivity` mit `ACTION_VIEW`, Kategorie `BROWSABLE`, Daten `jotter://open` und Paket `pjisoft.zytrel.jotter`. Die Handy-App muss einen Activity-Intent-Filter für das Schema `jotter`, Host `open` (browsable) deklarieren, der den Hauptbildschirm öffnet. Es ist weder eine Nachricht noch ein Kanal beteiligt.

## Fehler

| Situation | Uhr | Handy |
|---|---|---|
| Handy-App nicht installiert | Die Capability-Suche liefert keinen Knoten. "Handy-App nicht gefunden" anzeigen, Datei behalten. | entfällt |
| Handy außer Reichweite | Behalten und später erneut versuchen. | entfällt |
| Kanal bricht mitten in der Übertragung ab | Behalten und die ganze Datei erneut versuchen. | Teildatei löschen, kein Ack senden. |
| Header hat unbekanntes `v` oder `size` passt nicht | entfällt | Kanal schließen, kein Ack. Die Uhr behält die Datei und zeigt "Handy-App aktualisieren". |

## Optionaler Status-Ping

Die Uhr darf eine leere `MessageClient`-Nachricht auf `/jotter/ping/v1` senden, um herauszufinden, ob die Handy-App erreichbar ist; das Handy antwortet mit `/jotter/ack/v1` und leeren Nutzdaten. Für die Auslieferung nicht nötig.

## Kompatibilitätsregeln für spätere Versionen

- Neue optionale Header-Felder dürfen ohne Änderung von `v` hinzukommen; beide Seiten ignorieren unbekannte Felder.
- Alles, was das Stream-Layout ändert, bekommt `v: 2` und den Pfad `/jotter/recording/v2`; das Handy lauscht dann auf beiden Pfaden.
