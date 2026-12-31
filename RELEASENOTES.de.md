# Release Notes

Wichtige Änderungen an Jotter für Windows, Android und Wear OS. Neueste zuerst. Englisch: [RELEASENOTES.md](RELEASENOTES.md).

Beide Dateien sind in die Apps eingebaut und stehen unter Settings > Release Notes. Bitte synchron halten: gleiche Überschriften ("## Unreleased" bzw. "## Version (Datum)") und gleich viele Einträge.

Einträge kurz halten: eine Zeile pro Änderung, in einfachen Worten was neu oder behoben ist, ohne Ursachen und Interna. Unter "### Neu", "### Geändert" und "### Behoben" einordnen (leere weglassen) und jeden mit „Windows:“, „Android:“, „Uhr:“ oder „Windows und Android:“ beginnen; ohne Angabe gilt er für alle. Die Apps zeigen die eigene Plattform zuerst.

## 1.3.0-Alpha1 (2026-12-29)

### Neu

- Windows und Android: Ein zweiter Stil „Modern“, hell und dunkel (unter Windows in Einstellungen > Allgemein > Stil, auf Android in Einstellungen, UI Theme, Stil): Notizen als Karten mit den ersten Worten des Transkripts, Filter für ungelesene, markierte und lange Aufnahmen, auf Android auch große Knöpfe beim Aufnehmen. „Classic“ bleibt der Standard. Von Fabloan.
- Windows: Mit einem lokalen Sprachmodell erscheint das Transkript schon während der Transkription in der geöffneten Notiz. Es ist blasser dargestellt und erst bearbeitbar, wenn Korrekturen und Titel fertig sind.
- Android: Wische eine Aufnahme in der Liste nach links, um sie zu löschen, oder nach rechts, um ihren Stern zu setzen oder zu entfernen. Von Fabloan.
- Android: Ein Design in eigenen Farben (Einstellungen, UI Theme, Design, Eigene Farben): eine für Knöpfe, Schalter und Links, eine für Punkte, Sterne, Icons und die Wellenform und eine für den Hintergrund. Es beginnt mit den Farben des bisherigen Designs; hast du schon eigene ausgesucht, fragt die App, ob sie überschrieben werden sollen. Design und Stil sind auf die neue Seite „UI Theme“ umgezogen.
- Android: Vier farbige Designs, „Tinte“, „Polarlicht“, „Abendrot“ und „Salbei“ (Einstellungen, UI Theme). Alle Designs werden jetzt über kleine Bilder ausgewählt.
- Android: Jedes Widget kann jedes Design der App haben. Mit „Eigene Farben“ folgt es deinen Farben in der App, bis du in seinen Einstellungen eine änderst.
- Uhr: Die Uhr-App und ihre Kachel übernehmen die farbigen Designs und deine eigenen Farben vom Handy (Einstellungen, UI Theme). Aus einem hellen Hintergrund wird dort ein dunkler im selben Farbton.
- Uhr: Der auf dem Handy gewählte Stil „Modern“ gilt jetzt auch für die Uhr-App und ihre Kachel: flache Knöpfe mit runden Ecken, Zeilen in Gruppen.
- Windows und Android: Als lokales Sprachmodell lässt sich Parakeet v3 von NVIDIA wählen (Einstellungen, Transkription), nach einem Download von etwa 670 MB. Es versteht 25 europäische Sprachen. Auf Android wird damit die Transkription auf dem Handy möglich, unter Windows ist es auf der CPU viel schneller als Whisper. Von Fabloan.
- Android: Auf Wunsch eine Live-Vorschau des Gesagten beim Aufnehmen. Von Fabloan.
- Android: Die Sprache der Live-Vorschau ist wählbar, und Jotter kann das Sprachpaket dafür von Android laden lassen.
- Android: Mit dem Sprachmodell auf dem Handy erscheint der Text einer längeren Aufnahme schon während der Transkription in der geöffneten Notiz.
- Windows und Android: Audiodateien lassen sich mit dem Knopf über der Liste hinzufügen, unter Windows auch auf das Fenster ziehen, auf Android auch aus anderen Apps an Jotter teilen. Sie behalten ihren Namen und werden transkribiert. Von Fabloan.
- Windows und Android: Beim Abspielen ist die Stelle, die gerade zu hören ist, im Transkript hervorgehoben. Von Fabloan.
- Windows und Android: Längere Sprechpausen sind in der Wellenform zu sehen, und Transkripte eines lokalen Sprachmodells beginnen danach einen neuen Absatz. Von Fabloan.
- Windows und Android: „Rauschen entfernen“ dämpft Rauschen, Brummen und Lüfter in einer Aufnahme, von Hand in der geöffneten Notiz oder bei allen neuen Aufnahmen. Wiederherstellen holt das Original zurück. Von Fabloan.
- Windows und Android: Eine gelöschte Aufnahme lässt sich einige Sekunden lang mit „Rückgängig“ zurückholen. Von Fabloan.
- Android: Das Listen-Widget kann die Filter für ungelesene, markierte und lange Aufnahmen und einen Knopf zum Hinzufügen von Audiodateien zeigen. Beides ist standardmäßig aus und lässt sich in den Einstellungen des Widgets einschalten.
- Windows: „Benchmark…“ (Einstellungen > Transkription) zeigt, wie schnell jedes geladene Sprachmodell auf diesem PC ist, auf der Grafikkarte und auf der CPU, und welche für die Karte zu groß sind.
- Windows: Als lokales Sprachmodell lässt sich Whisper Large v3 wählen, für Grafikkarten ab 6 GB.
- Windows: „Mit einem stärkeren Modell neu transkribieren“ (Einstellungen > Transkription) transkribiert Aufnahmen neu, deren Transkript von einem schwächeren Modell oder einem Online-Dienst stammt. Bearbeitete Transkripte und Titel bleiben. Standardmäßig aus.
- Windows und Android: „Cloud nur für lange Aufnahmen (>2m) nutzen“ (Einstellungen; unter Windows bei Online-Dienste, unter Android bei Transkription) schickt nur Aufnahmen ab 2 Minuten an den Online-Dienst; kürzere werden lokal transkribiert. Standardmäßig aus.
- Android: Mit „Cloud für Titel nutzen“ (Einstellungen, Transkription) schlägt ein Anbieter die Titel vor, auch bei Aufnahmen, die auf dem Handy transkribiert werden. Standardmäßig aus; wer schon Titel vom Anbieter hatte, behält sie.
- Windows und Android: „>2m“ neben dem Stern-Filter zeigt nur Aufnahmen ab 2 Minuten, jetzt auch im Stil „Classic“. Von Fabloan.
- Android: Jotter sucht selbst nach neuen Versionen und kann sie installieren (Einstellungen, Updates), mit denselben Optionen wie unter Windows. Android muss das einmal erlauben.
- Uhr: Die Handy-App kann der Uhr eine neue Version der Uhr-App schicken. Installieren lässt sie sich dort ab Wear OS 4.

### Geändert

- Windows: „Lokale KI für Titel und Korrekturen“ ist grau, solange ein Online-Dienst die Titel macht.
- Windows: Im Tray werden Aufnahmen jetzt immer transkribiert, wenn ein Online-Dienst das übernimmt. Die Audioverarbeitung folgt, wenn du das Fenster öffnest. Die Tray-Option entscheidet nur noch über das lokale Modell und heißt jetzt „Im Tray aktiv bleiben (mit lokalem Modell weiter transkribieren)“.
- Android: Ein Clouddienst transkribiert jetzt auch im Hintergrund sofort: Aufnahmen, die über Google Drive ankommen, und solche, die beim Verlassen der App noch in Arbeit sind. Das Sprachmodell auf dem Handy fängt nur an, solange die App auf dem Bildschirm ist; beim Verlassen macht es die angefangene Aufnahme fertig, die übrigen warten, bis du zurück bist.
- Android: Die Transkriptions-Einstellungen zeigen alle Anbieter, die mit den aktuellen Einstellungen einen API-Schlüssel brauchen, statt eines Menüs zur Auswahl.
- Android: Die Auswahl „Clouddienst“ heißt jetzt „Nur Cloud“ (Einstellungen, Transkription) und zeigt keine Optionen mehr für die Transkription auf dem Handy. Die Live-Vorschau und „Cloud nur für lange Aufnahmen (>2m) nutzen“ gehören zu „Auf dem Handy“; wer Letzteres beim Clouddienst an hatte, landet dort.
- Windows und Android: Eine neue Installation fragt beim ersten Start, wie Aufnahmen zu Text werden. Unter Windows ist dort schon ein Audio-Ordner eingetragen (Dokumente\Jotter). Von Fabloan.
- Windows: Der Aufnahmeknopf ist nur da, solange ein Mikrofon angeschlossen ist. Er kommt und geht von selbst, wenn du eines ein- oder aussteckst.
- Android: Neue Installationen behalten Aufnahmen im Speicher der App, ein Ordner muss nicht mehr gewählt werden. Ein gewählter Ordner bleibt, seine Aufnahmen lassen sich in die App verschieben. Von Fabloan.
- Android: Die Einstellungen sind neu gegliedert, mit eigenen Seiten für Transkription, Speicher und Abgleich. Von Fabloan.
- Windows und Android: Im Stil „Classic“ sehen die runden Knöpfe für Zurück, Vor, Verwerfen und Speichern aus wie auf der Uhr: gewölbt, mit feinem Rand.
- Windows: Der Knopf zum Hinzufügen von Audiodateien ist eine kleine Scheibe mit goldenem Rand.
- Windows: Die About-Seite hat einen Link zur Seite der Android-App.
- Android: Der Homepage-Link auf der About-Seite öffnet die Seite der Android-App.

### Behoben

- Windows und Android: Eine Aufnahme, die ein zweites Mal ankommt, wird nur noch entfernt, wenn dieselbe Aufnahme sicher unter ihrem Titel erhalten bleibt.
- Windows: Der Text über dem Fortschrittsbalken bleibt lesbar, wenn du während einer Transkription zwischen Hell und Dunkel wechselst.
- Windows: Das Fenster zu öffnen, während Jotter noch startet, führt nicht mehr zum Fehler „Object reference not set to an instance of an object“.
- Windows: Das Licht am Tray-Symbol für neue Transkripte geht von selbst aus, sobald alle auf einem anderen Gerät gelesen oder gelöscht wurden.
- Android: In einer geöffneten Notiz bleiben Titel und Transkript an ihrem Platz, wenn die Zeile zur Audioverarbeitung sich füllt, umbricht oder den Knopf zum Wiederherstellen bekommt.
- Windows und Android: In einer geöffneten Notiz beginnt die Zeile zur Audioverarbeitung nicht mehr mit einem Punkt, wenn sie umbricht.
- Windows: Datum, Audioverarbeitung und Titel einer Notiz springen nicht mehr, wenn du sie öffnest oder zu einer anderen wechselst.
- Android: In den Einstellungen reagiert die ganze Zeile auf einen Tipp, auch der Text: Er legt den Schalter um oder öffnet die Auswahl.
- Android: Die Einstellungen zeigen, dass ein API-Schlüssel gespeichert ist, als ****** mit einer Zeile darunter, wie unter Windows.
- Android: Die Live-Vorschau beim Aufnehmen läuft auch, wenn Android selbst keine Sprache erkennt, hört leise Stimmen und sagt, wenn sie nicht mitschreiben kann.
- Android: Die Live-Vorschau läuft auch auf Handys, die das Mikrofon nur einmal hergeben.
- Android: Eine geöffnete Notiz kehrt zur Liste zurück, wenn ihre Aufnahme anderswo gelöscht wurde, und bleibt offen, wenn sie nur einen neuen Namen bekommt.
- Android: Ein fertiges Transkript erscheint von selbst in der geöffneten Notiz.
- Android: Eine Aufnahme lässt sich umbenennen, während sie transkribiert wird: Sie bekommt ihr Transkript und behält deinen Titel.
- Android: Die Liste beendet die App nicht mehr, wenn zwei Aufnahmen gleich heißen und sich nur im Dateityp unterscheiden, zum Beispiel .m4a und .mp3.
- Android: Arbeitsdateien, die übrig bleiben, wenn Android Jotter mitten in der Arbeit beendet, belegen keinen Platz mehr.
- Windows: Ein automatisches Update wartet, wenn während seines Downloads eine Transkription begonnen hat.
- Android: Beim Verschieben in die App, Löschen und Wiederherstellen behält jede Aufnahme ihr eigenes Transkript, auch wenn zwei gleich heißen.
- Windows: Eine neue lange Aufnahme erscheint auch bei eingeschaltetem Filter „>2m“ in der Liste.
- Android: Ein Update installiert sich nicht mehr von selbst, wenn automatische Updates während des Downloads ausgeschaltet wurden.
- Android: Eine geöffnete Aufnahme lässt sich weiter abspielen, wenn sie inzwischen bearbeitet oder transkribiert wurde.
- Windows: In den Einstellungen hat das Feld für ein Modell beim Tippen nur noch einen Rahmen, keinen zweiten mehr im Inneren.
- Android: „Zuletzt gelöscht“, der Filter „>2m“ und ein neues Listen-Widget zeigen „Wird geladen …“, solange sie noch lesen, und nicht mehr, dass es keine Aufnahmen gibt.
- Android: Lässt sich der Audio-Ordner gerade nicht lesen, bleibt die Liste stehen und eine Zeile sagt es; es sieht nicht mehr so aus, als gäbe es keine Aufnahmen.
- Windows und Android: Audioverarbeitung und Transkripte, die spät fertig werden, landen nicht mehr in einer Aufnahme oder einem Text, der sich inzwischen geändert hat.
- Android: Lehnt der Speicher einen neuen Namen ab, behalten Aufnahme und Transkript gemeinsam den alten.
- Windows: Beim Filter „>2m“ steht in der Liste „Wird geladen …“, solange die Längen noch gelesen werden, und nicht mehr „Keine Notizen gefunden“.
- Uhr: Lange Aufnahmen und bearbeitetes Audio brechen auf dem Weg zwischen Handy und Uhr nicht mehr ab, während Jotter nicht auf dem Bildschirm ist.

## 1.2.1-Alpha2 (2026-12-26)

### Neu

- Windows und Android: Hat Google Gemini kein Guthaben mehr, erklärt Jotter das in einfachen Worten, mit den Schritten zum Gratis-Tarif und einem Link zu Google AI Studio.

### Geändert

- Windows: Eine Aufnahme, die gespeichert wird, während andere transkribiert werden, geht erst fertig nach Google Drive, mit Transkript und Titel, nicht zuerst so, wie sie aufgenommen wurde.
- Android: Startet eine Aufnahme mit einem Mikrofon zweimal nacheinander nicht in Stereo, merkt sich Jotter das und nimmt damit gleich in Mono auf.
- Windows und Android: Retranskribieren holt zuerst die Audioverarbeitung nach, die eingeschaltet ist, bei dieser Aufnahme aber fehlt, zum Beispiel das Kürzen der Stille. Wiederhergestellte Aufnahmen bleiben, wie sie sind, ebenso solche, die sich danach nicht wiederherstellen ließen.
- Windows und Android: Der Klickfilter entfernt auch den Klick, mit dem das Mikrofon der Uhr am Anfang einer Aufnahme angeht; so wird auch dort die Stille vor dem ersten Wort gekürzt.

### Behoben

- Windows und Android: Nach der Wahl eines anderen Ordners für die Aufnahmen holt Jotter alle Notizen aus Google Drive dorthin. Auf Android blieb der neue Ordner leer, und die Notizen auf Drive konnten im Papierkorb landen.
- Windows und Android: „Transkripte als Google Docs ablegen“ bleibt nach dem Ausschalten aus, auch wenn du den Ordner „Transcripts“ auf Google Drive von Hand gelöscht hast.
- Windows: Bei Aufnahmen von der Uhr wird die Stille wieder gekürzt und Klicks werden wieder entfernt; beides blieb zuletzt aus.
- Windows und Android: „Alte Aufnahmen löschen“ wartet, bis die Einstellung auf Google Drive wieder gelesen werden konnte. Vorher konnte es nach einem älteren Stand gehen.
- Windows und Android: Wird erst das Transkript und später die Aufnahme gelöscht, kommt jetzt auch das zugehörige Google-Dokument in den Papierkorb.

## 1.2.1-Alpha1 (2026-12-25)

### Neu

- Windows: Aufnehmen direkt in Jotter mit dem goldenen Mikrofon-Knopf über der Notizliste. Endet Jotter oder der Computer mittendrin, wird das Aufgenommene beim nächsten Start gespeichert.
- Windows und Android: „Transkripte als Google Docs ablegen“ in den Google-Drive-Einstellungen, standardmäßig aus. Jedes Transkript liegt dann auch als Google Doc im Ordner „Transcripts“ und folgt Änderungen in Jotter; Änderungen im Dokument kommen nicht zurück.
- Windows und Android: Korrekturen im Transkript sind golden punktiert unterstrichen. Ein Klick oder Tipp behält die Korrektur, oder das nur unklare Wort, und entfernt die Markierung.
- Windows und Android: „So bekommst du API-Schlüssel“ in den Einstellungen der Online-Dienste erklärt die Anbieter und verlinkt ihre Schlüsselseiten.
- Android: Google Gemini, Anthropic, AssemblyAI und Deepgram als Online-Dienste. Transkription und Titel können verschiedene Anbieter nutzen.
- Android: Teilen in einer Notiz kann jetzt Titel und Transkript als Text verschicken, zum Beispiel an Google Keep, wie bisher die Audiodatei oder beides. Die zuletzt benutzte App steht oben im Menü.
- Windows: Ein Stern hinter „Ungelesen“ zeigt nur Notizen mit Stern. Er lässt sich mit „Ungelesen“ und der Suche kombinieren.
- Android: Suche, „Ungelesen“ und ein Stern für markierte Aufnahmen stehen in einer Zeile über der Liste, auf Handy und Tablet. Alle drei lassen sich kombinieren.
- Android: „Vor dem Löschen nachfragen“ in den Einstellungen unter „Dateien“, standardmäßig an. „Nicht mehr fragen“ in der Rückfrage schaltet es aus.

### Geändert

- Android: Die Wellenform beim Aufnehmen sieht aus wie die im Player. Leise Sprache ist gut zu sehen, und die Balken laufen gleichmäßig statt zu springen.
- Windows und Android: Aufnahmen werden in Stereo gemacht, wenn das Mikrofon Stereo liefert. Die Lautstärke wird für beide Kanäle gemeinsam angepasst.
- Android: Das Logo auf dem Startbildschirm ist auf Tablets etwas größer.
- Android: Eine neue Aufnahme steht sofort in der Liste, auch während Jotter abgleicht oder eine andere transkribiert.
- Windows: Neue Aufnahmen im Ordner stehen nach etwa einer Sekunde in der Liste statt erst nach 15.
- Windows und Android: Eine geöffnete Notiz verliert ihren grünen Punkt schneller auch auf deinen anderen Geräten.
- Windows und Android: Mit Google Drive bleibt das Aufnahmedatum fest, auch nach einem Umbenennen. Das Info-Fenster und „Alte Aufnahmen löschen“ nutzen es; Aufnahmen, die schon auf Drive liegen, bekommen es nach und nach.
- Windows: Die Einstellungsseite „Aufnahmen“ heißt jetzt „Dateien“; die neue Seite „Feinabstimmung“ enthält Mikrofon, Klangqualität und Verarbeitung.
- Windows: Verarbeitete Aufnahmen behalten ihre Klangqualität, statt immer mit 96 kbps gespeichert zu werden.
- Windows: Der Aktualisieren-Knopf stößt auch noch offene Transkriptionen an, auch nach „Abbrechen“, solange Auto-Transkription an ist.
- Windows und Android: Die Online-Anbieter mit Gratis-Tarif stehen in den Listen zuerst.
- Windows: Deepgram bekommt mit jeder Anfrage gesagt, das Audio nicht zur Verbesserung der Modelle zu nutzen.
- Android: Aufnahmen werden immer als .m4a gespeichert. Das Format Opus entfällt, weil Jotter für Windows es nicht verarbeiten kann; vorhandene Opus-Aufnahmen lassen sich weiter abspielen.
- Android: Die Klangqualität „Niedrig“ nutzt 96 statt 64 kbps.
- Android: Beim Aufnehmen verwirft ein umrandeter Mülleimer die Aufnahme statt des X.
- Android: Auf Tablets hat die Sortierung oben wieder einen eigenen Knopf.
- Android: Der Schalter „Bearbeitete Aufnahmen zurück auf die Uhr“ ist weg. Eine Uhr, die ihre Aufnahmen behält („Nach Sync löschen“ an der Uhr aus), bekommt bearbeitetes Audio jetzt von selbst, wie Titel und Transkript.

### Behoben

- Windows: Das Speichern eines bearbeiteten Transkripts scheitert nicht mehr, wenn die Datei kurz in Gebrauch ist. Geht es doch nicht, sagt das eine Meldung, und der Text bleibt stehen.
- Android: Auch eine zweite Aufnahme über Widget oder Uhr, die während der Arbeit an der ersten dazukommt, wird jetzt vor dem Transkribieren bearbeitet (Lautstärke, Stille, Klicks).
- Windows: Titel und Korrekturen von Anthropic und den größeren Gemini-Modellen konnten fehlschlagen oder leer zurückkommen.

## 1.2.0-Alpha2 (2026-12-25)

### Neu

- Windows und Android: „Alte Aufnahmen löschen“, standardmäßig aus. Aufnahmen, die älter sind als die gewählte Frist (1 Tag bis 3 Jahre), werden samt Transkript so entfernt wie beim Löschen von Hand; Aufnahmen mit Stern bleiben immer. Mit Google Drive gilt die Einstellung auf allen deinen Geräten.
- Windows: die Feder im Tray blendet golden auf und ab, solange im Hintergrund Aufnahmen verarbeitet werden; der Tooltip zeigt, welche gerade dran ist.
- Android: ein Widget für den Startbildschirm, das aufnimmt. Ein Tipp startet eine Aufnahme, ohne die App zu öffnen, der nächste Tipp stoppt und speichert sie.
- Android: ein Widget für den Startbildschirm mit deinen Aufnahmen als scrollbare Liste. Ein Tipp öffnet eine Aufnahme in Jotter.
- Windows und Android: Wie oft Jotter in Google Drive nachsieht, lässt sich in den Google-Drive-Einstellungen wählen: solange Jotter offen ist (1 bis 10 Minuten oder nur manuell) und im Tray bzw. im Hintergrund (bis „Aus“). Eigene Änderungen gehen weiterhin sofort hoch.
- Uhr: „Kompletter Sync“ in den Einstellungen der Uhr, standardmäßig aus. Die Uhr listet dann jede Aufnahme der Handy-App mit Titel und Transkript und holt das Audio, wenn du eine abspielst. Löschst du eine Aufnahme auf der Uhr, wird sie nach einer Rückfrage auch in der Handy-App gelöscht. „Von der Uhr löschen“ räumt dann nur das Audio wieder von der Uhr.
- Uhr: In der Handy-App markierte Aufnahmen zeigen ihren Stern auf der Uhr und lassen sich dort nicht löschen.
- Android: Jedes Widget hat eigene Einstellungen mit Vorschau: Kachel oder Knopf, Feder, Aufnahme- und Stopp-Knopf je in Gold, Rot oder dunkel, Listen-Layout, heller, dunkler oder eigener Hintergrund, wie rund die Ecken sind und wie durchsichtig der Hintergrund ist.
- Android: Auf Tablets, aufgeklappten Foldables und einem quer gehaltenen Handy bleibt die Liste links stehen, die Notiz mit ihrem Player steht daneben, wie in der Windows-App. Eine Aufnahme und die Einstellungen öffnen sich rechts; schmale Fenster behalten die Handy-Ansicht.
- Android: ein helles Design. „Design“ unter Einstellungen > Erweitert und Fehlersuche wählt System, Hell oder Dunkel; wer Jotter schon nutzt, behält Dunkel, bis er etwas anderes wählt.

### Geändert

- Windows: Das Programm hinter dem Fenster ist jetzt vom Fenster selbst getrennt, als Vorbereitung für Linux. Aussehen und Bedienung bleiben gleich.
- Windows: Jeder Eintrag der Notizliste hat hinter dem Stern einen eigenen Löschen-Knopf, solange die Maus darüber ist. Notizen mit Stern zeigen keinen, ihr Stern sitzt am rechten Rand.
- Windows: Der Schalter Auto-Transkription zeigt keinen langen Text mehr, wenn die Maus darauf steht.
- Windows: Ein bearbeitetes Transkript oder ein bearbeiteter Titel wird wie in Android mit „Änderungen speichern“ (oder Strg+S) gespeichert, nicht mehr von selbst. Jotter fragt nach, bevor ungespeicherte Änderungen verloren gehen.
- Android: Solange die App offen ist, sieht sie wie Windows alle 2 Minuten in Google Drive nach. Änderungen von anderen Geräten erscheinen so, ohne die App zu verlassen. Gibt es in Drive nichts Neues, ist das nur eine kleine Anfrage.
- Android: Im Hintergrund gleicht die App etwa alle 30 Minuten mit Google Drive ab statt einmal pro Stunde.
- Android: Die Liste der Aufnahmen ist beim Start der App sofort da, statt sich erst nach einem Moment zu füllen. Was sich bei geschlossener App geändert hat, erscheint einen Moment später.
- Uhr: Der Mülleimer neben dem Aufnahmeknopf ist wieder golden, in der App und auf der Kachel; rot ist er nur dort, wo nachgefragt wird.
- Windows und Android: Die Balken der Wellenform sind sanft schattiert: in der Mitte voll, nach oben und unten laufen sie aus. Leise Stellen bleiben so sichtbar wie bisher.
- Uhr: Am Ende einer Aufnahme läuft der Ring im Player oben weich aus, statt zurückzuspringen.
- Android: Die Knöpfe für 5 Sekunden zurück und vor im Player sind grau wie die Symbole oben in der Notiz.

### Behoben

- Windows und Android: Titel kommen nicht mehr als zusammengeklebte Wörter wie „WearAndroidListSync“, in einer anderen Sprache als die Notiz oder als Aufzählung ihres ganzen Inhalts. Vorhandene Titel bleiben, wie sie sind.
- Windows: Aufnahmen, die du löschst, während sie noch auf ihr Transkript warten, beenden den Lauf nicht mehr mit einem Fehler. Sie werden ausgelassen und nur im Log vermerkt.
- Windows: Das Fenster mit den Google-Drive-Einstellungen blitzt beim Öffnen nicht mehr weiß auf.
- Windows: Das Fenster blitzt beim ersten Start von Jotter nicht mehr weiß auf.
- Windows: das normale Tray-Symbol blitzt beim goldenen Blenden der Feder nicht mehr auf; auch die Symbole mit dem grünen Punkt haben wieder saubere Kanten.
- Windows: Ein Transkript, das ein anderes Programm geöffnet hält, beendet Jotter beim Auswählen der Notiz nicht mehr. Es erscheint, sobald es lesbar ist.
- Windows: Die Statuszeile zeigt sofort „aus“, wenn Auto-Transkription während eines Laufs abgeschaltet wird.
- Windows: Die Notizliste zuckt beim Klick auf einen Stern nicht mehr.
- Windows: Die Wellenform einer Notiz erscheint jetzt auch, während Jotter transkribiert. Bisher kam sie erst nach dem Durchlauf.
- Windows: Ein mit „Änderungen speichern“ gespeichertes Transkript und ein neuer Titel für eine Notiz ohne Aufnahme gehen sofort zu Google Drive, auch bei „Nur manuell“. Bisher warteten sie auf den nächsten Blick in Drive.
- Windows: Die geöffnete Notiz bleibt offen, wenn sie zwischendurch einen anderen Namen bekommt, durch einen Lauf oder von einem anderen Gerät. Was du in ihr getippt hast, bleibt und lässt sich speichern. Bisher schloss sich die Seite, und Getipptes ließ sich nicht mehr speichern.
- Android: Die Aufnahmen werden nicht mehr alle ungelesen, nachdem der Audio-Ordner einen Moment lang nicht lesbar war.
- Android: Eine Aufnahme von der Uhr oder vom Handy, die gerade in den Audio-Ordner geschrieben wird, wenn die App endet, hinterlässt dort keine angeschnittene Datei mehr und taucht danach auch nicht doppelt auf.
- Windows: Die Notizliste flackert nicht mehr, wenn eine Aufnahme gelöscht wird, dazukommt oder umbenannt wird, und die offene Notiz bleibt dabei unverändert.

## 1.1.4-Alpha2 (2026-12-24)

### Geändert

- Windows und Android: lange Aufnahmen werden online vollständig transkribiert; sie gehen in Teilen an den Dienst, geschnitten in Sprechpausen.
- Uhr: Antippen des Mikrofons auf der Kachel nimmt direkt auf, ohne die App zu öffnen.
- Windows: die lokale KI korrigiert unklare Wörter in langen Transkripten schneller.
- Windows: mit "Automatisch" lädt die lokale KI für Titel schon auf dem Prozessor, während die Karte noch transkribiert.
- Windows: die lokale KI macht Titel und Korrekturen für kurze Notizen deutlich schneller: sie liest ihre Anweisungen nur noch einmal.
- Windows: "Nur Grafikkarte" hält jetzt auch Titel und Korrekturen auf der Karte. Auf einer Karte, die für beide lokalen Modelle zu klein ist, wechseln sie sich ab, und ein Durchlauf macht erst alle Transkripte, dann alle Titel.
- Windows: mit "Automatisch" macht Jotter das auf so einer Karte genauso, wenn so viele Aufnahmen warten, dass es schneller ist als Titel auf dem Prozessor.
- Android: das Handy meldet sich nur noch bei der Uhr, wenn sich Titel, Transkript oder Audio wirklich geändert haben.
- Uhr: der Fortschrittskreis im Player läuft hinter der Spitze weich aus.
- Uhr: Wischen nach unten im Menü führt zurück zum Startbildschirm.
- Uhr: die kleinen Knöpfe neben dem Aufnahmeknopf sehen aus wie die im Player, in der App und auf der Kachel; Verwerfen ist ein roter Mülleimer.
- Uhr: ein kleines Zeichen unten im Startbildschirm zeigt, dass Hochwischen das Menü öffnet; Antippen öffnet es auch.
- Windows und Android: wurde eine Notiz auf zwei Geräten geändert, gewinnt die spätere Bearbeitung, nicht die, die zuletzt bei Google Drive ankam. Die andere Fassung wird wie bisher aufgehoben.
- Android: weniger Abgleiche mit Google Drive: ein Aktualisieren oder mehrere schnelle Änderungen werden einmal abgeglichen, nicht mehrmals hintereinander.
- Android: eine neue Aufnahme geht einmal zu Google Drive, wenn sie fertig ist, auch wenn sie ankommt, während eine andere verarbeitet wird.
- Windows: Änderungen während eines laufenden Abgleichs mit Google Drive gehen direkt danach gemeinsam hoch, nicht erst Minuten später.
- Windows und Android: mehrere Sterne hintereinander gehen mit einem Abgleich zu Google Drive.
- Windows: eine neue Aufnahme im Audio-Ordner geht einmal zu Google Drive, wenn sie Titel und Transkript hat, nicht vorher schon so, wie sie aufgenommen wurde.
- Windows: der Blick nach Google Drive alle 2 Minuten fragt nur noch, ob sich etwas geändert hat; die ganze Liste wird geholt, wenn das so ist, und alle 30 Minuten.
- Windows: wird ein Durchlauf, der erst alle Transkripte macht, vor den Titeln gestoppt oder die App geschlossen, macht der nächste mit diesen Transkripten weiter, statt sie neu zu erstellen.

### Behoben

- Windows und Android: Transkripte, die der Online-Dienst komplett klein liefert, bekommen Großschreibung und Satzzeichen, auch kurze.
- Windows und Android: steht die Liste ganz oben, bleibt sie bei neuen Aufnahmen dort, sodass diese sofort zu sehen sind.
- Android: nach einem Wechsel des Audio-Ordners bekommt die Uhr Titel, Transkript oder Audio nicht mehr von einer anderen Aufnahme mit gleichem Namen.
- Windows: das CPU-Licht leuchtet jetzt, wenn die lokale KI Titel und Korrekturen auf dem Prozessor macht (bisher leuchtete das GPU-Licht).
- Uhr: die Zeit auf der Kachel läuft während der Aufnahme mit.
- Uhr: die Kachel fragt vor dem Verwerfen einer Aufnahme nach, wie die App.
- Android und Uhr: eine am Handy oder unter Windows gelöschte Aufnahme verschwindet auch von der Uhr.
- Uhr: die Aufnahmenliste steht nach dem Zurückwischen aus dem Player wieder an derselben Stelle.
- Uhr: die Uhrzeit blitzt beim Zurückwischen in eine gescrollte Aufnahmenliste nicht mehr auf; sie blendet weich ein und aus.
- Uhr: der Titel im Player flackert nach dem Zurückwischen aus dem Transkript nicht mehr.
- Uhr: der Start einer Aufnahme über die Kachel zeigt keine kurze Überblendung mehr.
- Uhr: der große Knopf verschiebt sich beim Start einer Aufnahme nicht mehr um ein paar Pixel, in der App und auf der Kachel.
- Windows und Android: eine Aufnahme knapp über der Längengrenze eines Online-Dienstes hinterlässt kein winziges letztes Teil mehr, das scheitern oder erfundene Wörter anhängen konnte.
- Android: eine Aufnahme, die unfertig zu Google Drive ging, während der Online-Dienst ausfiel, wird nicht ein zweites Mal transkribiert, wenn ein anderes Gerät sie inzwischen fertig gemacht hat.

## 1.1.4-Alpha1 (2026-12-23)

### Neu

- Windows und Android: einen Stern setzen, um eine Aufnahme vor dem Löschen zu schützen.
- Windows und Android: ein Info-Knopf zeigt Details zur Aufnahme, auch wie sie transkribiert wurde.
- Windows und Android: nach einem Ausfall des Online-Dienstes holt Jotter die Online-Transkription von selbst nach.
- Windows: ein Abbrechen-Knopf stoppt einen Modell-Download oder eine lokale Transkription.
- Windows: „Lokale Modelle“ markiert die verwendeten Modelle.
- Android: bearbeitete Aufnahmen lassen sich zurück auf die Uhr schicken (standardmäßig aus).
- Uhr: Liste der Aufnahmen auf der Uhr mit Titel und Transkript, zum Abspielen und Löschen.
- Uhr: der Player hat Lautstärke-Knöpfe.
- Uhr: gesendete Aufnahmen lassen sich nach 1, 7 oder 30 Tagen von selbst löschen.

### Geändert

- Windows und Android: neue Symbole in der Liste für wartende und fehlgeschlagene Aufnahmen.
- Windows und Android: erneutes Öffnen einer Aufnahme geht schneller.
- Windows: die Grafikkarte läuft ohne CUDA, und der Installer ist kleiner.
- Windows: die lokale KI läuft getrennt, Probleme mit der Grafikkarte beenden Jotter nicht mehr.
- Windows: eine GeForce GTX 970 oder 980 nutzt bei „Automatisch“ jetzt das bessere Modell Large v3 Turbo.
- Windows: lokale Modelle geben ohne Arbeit den Speicher wieder frei.
- Android: Löschen und Sicherungen gehen in großen Ordnern schneller.
- Android: der Schalter „Audio-Dateityp erzwingen“ entfällt.
- Uhr: der Bildschirm bleibt nur während einer Aufnahme an.

### Behoben

- Windows und Android: der Google-Drive-Abgleich kommt mit langen Aufnahmen und langsamen Verbindungen besser zurecht.
- Windows und Android: Titel werden nicht mehr komplett kleingeschrieben.
- Windows: die lokale KI korrigiert unklare Wörter jetzt wirklich.
- Windows: ein plötzlich leerer Audio-Ordner leert nicht mehr auch Google Drive.
- Windows: unterbrochene Modell-Downloads werden fortgesetzt.
- Windows: Kopfhörer abziehen beendet Jotter nicht mehr.
- Windows: angeklickte Knöpfe bleiben nicht mehr hervorgehoben.
- Android: zwei seltene Abstürze beim Öffnen und Abspielen einer Notiz.
- Android: eine Aufnahme geht nicht mehr verloren, wenn die App geschlossen wurde.
- Uhr: eine laufende Übertragung beginnt nicht mehr von vorn.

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
