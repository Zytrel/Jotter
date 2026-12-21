# Release Notes

Wichtige Änderungen an Jotter für Windows, Android und Wear OS. Neueste zuerst. Englisch: [RELEASENOTES.md](RELEASENOTES.md).

Beide Dateien sind in die Apps eingebaut und stehen unter Settings > Release Notes. Bitte synchron halten: gleiche Überschriften ("## Unreleased" bzw. "## Version (Datum)") und gleich viele Einträge.

## Unreleased

- Windows und Android: „Stille kürzen“ schneidet jetzt auch eine Aufnahme, die erst spät gestoppt wurde und in der das Gesprochene weniger als ein Drittel ausmacht.
- Android: Die Wiedergabetaste einer Notiz ist jetzt dieselbe goldene Scheibe wie die Aufnahmetaste, mit einem Ring, der bei Wiedergabe pulsiert, und hat etwas mehr Platz um sich.
- Android: Im Aufnahmebildschirm stehen der Punkt und „Aufnahme läuft…“ gemeinsam mittig unter der Zeit.
- Windows und Android: In den Release Notes steht die Marke „Installiert“ mittig neben der Versionsnummer.

## 1.1.3-Alpha1 (2026-12-21)

- Windows und Android: Die Wiedergabetaste unter Windows und die Aufnahmetaste auf Android sind goldene Scheiben mit einem Ring, der bei Wiedergabe bzw. Aufnahme pulsiert. Die Statuslichter unter Windows pulsieren golden, solange sie arbeiten, und die Pegelbalken einer Aufnahme auf Android gleiten gleichmäßig.
- Windows: Animationen pausieren, solange das Fenster im Tray versteckt oder minimiert ist. Jotter braucht im Hintergrund dadurch weniger CPU.
- Windows: Benennt Google Drive eine Notiz auf den Namen einer anderen Aufnahme auf diesem PC um, wird diese Aufnahme nicht mehr von Drive zurückgehalten, bis eine der beiden von Hand umbenannt wird. Wie auf Android geht sie als eigene Notiz hoch, bekommt den nächsten Zähler („(2)“), und die umbenannte Notiz übernimmt danach ihren neuen Namen.
- Windows und Android: Das Suchen nach Klopfgeräuschen (Entklicken, unter Windows auch beim Öffnen einer Notiz) ist etwa zehnmal schneller, mit genau demselben Ergebnis. Eine 30-minütige Aufnahme brauchte dafür über eine Sekunde, jetzt etwa ein Zehntel.
- Windows: Eine noch unbetitelte Aufnahme vom Handy oder von der Uhr („2026-12-11 1930 (2)“) behält beim Betiteln hier ihre Aufnahmezeit und ihren Zähler. Bisher bekam sie die Zeit des Uploads zu Google Drive, oft eine spätere Minute, und kam dann auf den anderen Geräten als zweite Notiz an.
- Windows: Auch bei ausgeschalteter „Auto-Transkription“ gleicht Google Drive ab (beim Start, alle zwei Minuten und mit dem Abgleich-Knopf), neue Aufnahmen vom Handy erscheinen also. Bisher wurde Drive dann nur nach einer Änderung hier abgeglichen.
- Windows: Die Suche findet wieder jedes Wort in beliebiger Reihenfolge, ignoriert Akzente („munze“ findet „Münze“), durchsucht auch ungespeicherte Änderungen am offenen Transkript, und Strg+F springt hinein; Enter geht weiter zu den Treffern.
- Android: Auch die Suche nimmt jedes Wort einzeln und ignoriert Akzente, wie unter Windows.
- Android: Eine Datei, die auf Google Drive durch eine andere gleichnamige ersetzt wurde, wird hier nicht mehr zuerst entfernt (gleiche Regel wie unter Windows). Alte Backups werden höchstens einmal pro Stunde aufgeräumt statt bei jedem Aktualisieren.
- Wear OS: Beendet das System das Senden, gelten die übrigen Notizen nicht mehr als fehlgeschlagen.
- Windows und Android: Der Abgleich vieler Notizen ist deutlich schneller. Android schreibt den Sync-Zustand nicht mehr für jede Datei komplett neu, auch nicht, wenn sich nichts geändert hat, und beide Apps speichern ihn beim ersten Abgleich gebündelt und finden Notiz-IDs und Namen direkt, statt die Liste immer wieder zu durchsuchen.
- Windows und Android: Bevor eine neuere Fassung von Google Drive eine scheinbar unveränderte lokale Datei ersetzt, wird auch ihr Inhalt geprüft. Eine Änderung, die Größe und Zeit gleich ließ, wird so zur Seite gelegt statt verloren zu gehen.
- Windows und Android: Eine lokale Änderung, während Google Drive eine neuere Fassung derselben Notiz herunterlädt, wird nicht mehr überschrieben; die Notiz wartet auf den nächsten Abgleich. Downloads landen zuerst in einer Zwischendatei, Reste abgebrochener Downloads räumt Windows auf.
- Windows und Android: Eine Änderung während des Hochladens bleibt vorgemerkt und geht beim nächsten Abgleich hoch.
- Windows und Android: Beim ersten Abgleich wartet ein Transkript mit seiner Aufnahme, wenn diese zurückgehalten wird.
- Windows und Android: Lässt sich die Kopie einer lokalen Fassung, die gegen eine neuere auf Google Drive verliert, nicht sichern, wartet nur diese Notiz; der restliche Abgleich läuft weiter, und der nächste Abgleich versucht es erneut.
- Windows und Android: „Backups löschen, die älter sind als“ räumt nach derselben Frist jetzt auch alte Kopien ersetzter lokaler Fassungen auf („.replaced“ unter Windows, „Replaced“ auf Android).
- Windows und Android: Zwei gleichnamige Aufnahmen auf Google Drive behalten jeweils ihr eigenes Transkript, egal welche zuerst entstand oder transkribiert wurde, auch bei identischem Text oder Audio.
- Windows und Android: Kann eine Aufnahme ihren neuen Namen von Google Drive noch nicht übernehmen, wartet ihr Transkript mit ihr, statt zu früh herunterzukommen oder zurückzubleiben.
- Windows und Android: Lässt sich die Kopie einer lokalen Fassung, die gegen eine neuere auf Google Drive verliert, nicht sichern, wird die lokale Fassung nicht überschrieben. Unter Windows werden ältere Kopien in „.replaced“ auch nicht mehr überschrieben.
- Windows und Android: Neue Einstellung „Originale auch in Google Drive behalten“ (standardmäßig an; nur mit Sicherung der Originale und Google Drive). Ausgeschaltet bleiben die Originale nur auf dem Gerät. Auf Android heißt die Sicherung jetzt „Originale im Ordner „Backup“ behalten“, und beide Einstellungen erklären, was sie tun.
- Windows und Android: Ein abgebrochener Upload einer bearbeiteten Aufnahme (etwa durch eine unterbrochene Verbindung) holt beim nächsten Abgleich nicht mehr das unbearbeitete Original zurück; die Bearbeitung wird dann hochgeladen.
- Windows und Android: Das auf Google Drive behaltene Original gehört zu genau einer Aufnahme: Eine spätere andere Aufnahme unter demselben Namen bekommt ihr eigenes Original.
- Windows und Android: Zwei verschiedene Notizen mit demselben Namen auf Google Drive kommen beide an, jede unter einem eigenen Namen, statt dass eine fehlt oder mit der anderen vermischt wird.
- Windows und Android: Ein Transkript zu einer Aufnahme, deren Umbenennung noch wartet, bleibt nicht mehr als zusätzliche Textdatei zurück.
- Android: Die private Kopie des bisherigen Audios entsteht, bevor eine Datei ersetzt wird, und ist damit auch da, wenn das Schreiben wegen vollem Speicher scheitert.
- Wear OS: Eine Notiz, die das Handy noch während des Sendens bestätigt hat, landet nicht mehr wieder in der Warteschlange.
- Linux-Vorschau-App: Eine gespeicherte Google-Anmeldung wird nicht mehr verworfen, nur weil diese App sie nicht lesen kann.
- Windows und Android: Bei eingeschalteter Sicherung der Originale wird das unbearbeitete Original einer bearbeiteten Aufnahme jetzt als Version der Datei auf Google Drive behalten, und die anderen Geräte holen es in ihren Backup-Ordner. Wiederherstellen klappt dadurch auch auf einem Gerät, das die Bearbeitung nicht gemacht hat (zum Beispiel eine auf dem Handy normalisierte Aufnahme am Computer).
- Windows und Android: Jede Notiz hat jetzt eine feste ID auf Google Drive, die Aufnahme und Transkript gemeinsam tragen. Die Geräte ordnen beide über diese ID statt über den Dateinamen zu: Ein Transkript, das schon auf Drive liegt, folgt seiner Aufnahme, wenn ein anderes Gerät sie umbenennt, und eine Notiz, die auf zwei Geräten verschieden betitelt wurde, landet unter einem Namen. Vorhandene Notizen bekommen ihre ID beim ersten Abgleich; keine Datei wird umbenannt.
- Windows und Android: Eine in Google Drive erstellte Kopie („Kopie erstellen“) wird eine eigene Notiz, statt mit dem Original vermischt zu werden.
- Windows und Android: Ein Transkript, das hier zusammen mit seiner Aufnahme umbenannt wurde, während ein anderes Gerät die Aufnahme umbenannt hat, wird nicht mehr ein zweites Mal hochgeladen (und das alte in den Drive-Papierkorb verschoben).
- Windows: Solange das Fenster im Tray versteckt ist und „Stay active“ aus ist, werden neue Aufnahmen (aus dem Ordner oder von Google Drive) trotzdem erkannt: Sie erscheinen in der Liste und der Tray-Punkt leuchtet; nur Transkribieren und Audio-Verarbeitung warten, bis das Fenster geöffnet wird.
- Windows: Entklicken, Normalisieren und Trimmen laufen jetzt vor der Transkription, sodass das Transkript aus dem fertigen Audio entsteht.
- Wear OS: Das Menü zeigt, warum Notizen noch warten (Handy nicht erreichbar, Handy bestätigt nicht, Senden fehlgeschlagen), beim Öffnen der App wird sofort gesendet, und das Wischen nach oben folgt dem Finger und blendet das Menü weich ein.
- Windows: Eine Google-Drive-Anmeldung, die Google nicht mehr akzeptiert, wird nicht mehr als „Angemeldet“ gezeigt: Die Wolke wird rot mit „Anmeldung abgelaufen“, das gespeicherte Token wird verworfen, und ein einmaliger Hinweis bittet um eine neue Anmeldung.

- Android: Aufnahmen von der Uhr werden im Hintergrund verarbeitet, auch bei geschlossener App: gespeichert, wie eingestellt entrauscht/normalisiert/getrimmt, bei aktivem Cloud-Dienst transkribiert und betitelt (ohne Verbindung wird gewartet) und mit Google Drive abgeglichen.
- Android: Eine Offline-Bearbeitung auf dem Handy überschreibt keine neuere Fassung auf Drive mehr (und setzt deren Titel nicht zurück), solange eine Umbenennung von einem anderen Gerät noch nicht übernommen werden kann; die Notiz bleibt unangetastet, bis die Umbenennung klappt.
- Windows: Benennt Drive eine Aufnahme in einen Namen um, den lokal schon eine andere Aufnahme trägt, wartet die Umbenennung, statt die Drive-Datei der falschen Aufnahme zuzuordnen.
- Windows und Android: Ein hier erstelltes Transkript folgt der Aufnahme, wenn ein anderes Gerät sie umbenennt, sodass kein Transkript zurückbleibt.
- Android: Aufnahmen von der Uhr werden nicht mehr doppelt verarbeitet (auch nicht bei minimierter App), werden auch dann verarbeitet, wenn die Bestätigung an die Uhr scheitert, und warten, solange noch etwas anderes in sie schreibt.
- Android: Lässt sich eine Bearbeitung (Klicks filtern, Normalisieren, Kürzen) nicht schreiben und der alte Inhalt nicht zurücklegen, bleibt eine private Kopie des alten Audios erhalten.
- Windows: Eine Google-Anmeldung, die auf diesem Windows-Konto nicht gelesen werden kann, wird als abgelaufen gezeigt, sodass du dich neu anmelden kannst.
- Windows: Beim Update bleibt eine google-client.json, die du selbst neben das Programm gelegt hast.
- Android: Eine neuere Fassung auf Drive landet nicht mehr im Drive-Papierkorb, wenn sich eine Umbenennung nicht klären ließ (beide Geräte vergaben denselben Titel, ein Download scheiterte nach einer Umbenennung, oder die Datei ließ sich hier nicht umbenennen). Eine solche Notiz bleibt unangetastet, bis die Umbenennung klappt.
- Windows und Android: Geben beide Geräte einer neuen Aufnahme verschiedene Titel, folgt das Transkript der Aufnahme zum Drive-Titel, statt als zweites Transkript liegen zu bleiben.
- Android: Die Notizliste zeigt den neuen Titel, wenn eine Aufnahme den Titel eines anderen Geräts übernimmt.
- Android: Scheitert das Ersetzen einer Datei und auch das Zurückschreiben des alten Inhalts, bleibt dessen private Kopie erhalten, statt gelöscht zu werden.
- Windows und Android: Eine Notiz, die auf einem Gerät bearbeitet wurde, während ein anderes ihr einen Titel gab (oder sie ebenfalls bearbeitete), geht nicht mehr verloren: Die neuere Fassung gewinnt, die ältere bleibt erhalten, und eine Änderung vor dem Umbenennen wird weiterhin hochgeladen.
- Windows und Android: Eine Notiz, die auf einem Gerät umbenannt wird, während das andere sie bearbeitet, bleibt eine Notiz.
- Windows und Android: Eine Datei, die auf beiden Seiten mit gleicher Größe, aber anderem Inhalt liegt (etwa ein Transkript mit einer anderen Uhrzeit), gilt nicht mehr als dieselbe Datei.
- Windows und Android: Eine Aufnahme, die ein anderes Gerät nur markiert hat (normalisiert, schon in der Ziellautstärke), wird vor der ersten echten Bearbeitung hier trotzdem gesichert.
- Android: Verweigert der Speicher die temporäre Kopie beim Ersetzen einer Datei, behält Jotter stattdessen eine private Kopie, sodass ein fehlgeschlagener Schreibvorgang (etwa ein abgebrochener Drive-Download) rückgängig gemacht werden kann.
- Windows und Android: „Stille kürzen“ schneidet kein leises letztes Wort mehr ab und auch kein kurzes Wort wie „Ja.“ vor oder nach einer Pause.
- Windows und Android: Klicks filtern, Normalisieren und Kürzen führen in jeder Reihenfolge und auf jedem Gerät zum gleichen Ergebnis. Die Lautstärke wird am gesprochenen Teil gemessen, und solange das Original im Backup-Ordner liegt, geht jeder Schritt von ihm aus; das Audio wird so nur einmal komprimiert.
- Windows und Android: Das Original lässt sich auf dem Gerät wiederherstellen, das es aufbewahrt, auch nachdem ein anderes Gerät die Aufnahme bearbeitet oder umbenannt hat.
- Android: Im Transkript getippter Text bleibt beim Umbenennen der Notiz erhalten. Aufnahmen werden sicher geschrieben, ein unterbrochener Schreibvorgang hinterlässt keine beschädigte Datei mehr. Neue Aufnahmen werden verarbeitet, bevor sie ihren Titel bekommen, und Wiederherstellen wird nur angeboten, solange das Original existiert.
- Android: Das Öffnen einer Notiz und der Google-Drive-Abgleich sind schneller. Fehlermeldungen sind übersetzt, die Einstellungen sagen, dass Opus-Aufnahmen nicht verarbeitet werden, der Wiederherstellen-Pfeil ist grau, und die Wellenform zuckt bei der Wiedergabe nicht mehr.
- Windows: „Klicks filtern“ allein wird auf neue Aufnahmen angewendet, ein auf einem anderen Gerät gesetzter Bearbeitungsstatus kommt über Google Drive an, und Aufnahmen mit 16, 22,05 oder 32 kHz lassen sich bearbeiten. Die Statuszeile zeigt bei einer selbst gestarteten Bearbeitung Aktivität, und der Ungelesen-Filter zeigt die geöffnete Notiz nicht mehr.
- Windows und Android: Gruppe „Gestern“ in der Notizliste, zwischen Heute und Diese Woche.
- Windows: Ein Klick auf das Ordnersymbol oder den Pfad in der Statuszeile öffnet den Audio-Ordner.
- Windows und Android: Während ein selbst gestartetes Klicks filtern, Normalisieren oder Kürzen läuft, wandert eine Welle durch die Wellenform.
- Windows und Android: Eine Aufnahme, die ihren Titel bekommt, wird auf Drive umbenannt statt als neue Datei hochgeladen; das andere Gerät folgt der Umbenennung und bringt den alten Namen nicht mehr als zweite Notiz zurück.
- Android: Klicks filtern, Normalisieren und Kürzen sind für neue Aufnahmen standardmäßig aus (das Handy ist dafür langsam); von Hand in einer Notiz oder in den Einstellungen lassen sie sich weiter nutzen.
- Wear OS: Das Menü lässt sich scrollen, auch mit Krone oder Lünette.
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
