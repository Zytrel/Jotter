<p align="center"><img src="docs/icon.png" alt="Jotter" width="128"></p>

# Jotter

[English](README.md) | Deutsch

Jotter räumt deine Sprachnotizen automatisch auf. Es ist eine Windows-App (WPF, .NET 10) im dunklen „Graphit und Gold“-Design mit optionalem Google-Drive-Abgleich, dazu gibt es eine Android- und eine Wear-OS-App zum Aufnehmen unterwegs.

Die Windows-App: Sobald du einen Audio-Ordner gewählt hast, verarbeitet sie beim Öffnen jede Aufnahme darin, die noch keinen richtigen Namen hat:

1. Transkribiert sie lokal mit Whisper (Grafikkarte über Vulkan, sonst CPU).
2. Löscht Aufnahmen ohne Sprache.
3. Sichert die Original-Aufnahme (Option in den Einstellungen, standardmäßig an; siehe unten) und normalisiert dann die Lautstärke.
4. Erzeugt lokal einen kurzen Titel mit einem kleinen lokalen KI-Modell (Qwen2.5 3B über LLamaSharp, kein Cloud-Dienst). Ist das Modell nicht verfügbar oder in den Einstellungen abgeschaltet, wird ein regelbasierter Titel verwendet.
5. Markiert Wörter, bei denen sich Whisper unsicher war, im Transkript als `(„Wort“?)` (englisch: `(“word”?)`) und das lokale KI-Modell korrigiert sie und behält das Original: `korrigiertesWort („Wort“?)`. Weicht eine Korrektur zu stark vom Original ab, wird sie verworfen. In der App sind diese Stellen golden punktiert unterstrichen: Ein Klick (oder Tippen) behält die Korrektur und entfernt die Markierung.
6. Benennt die Datei in `JJJJ-MM-TT HHmm (n) - Titel.m4a` um und schreibt das Transkript als `.txt` daneben. Die erste Aufnahme einer Minute hat keinen Zähler, weitere bekommen `(2)`, `(3)`, ...

Der erste Start zeigt eine Seite: wie Aufnahmen zu Text werden (auf diesem PC, mit einem Clouddienst oder gar nicht) und den Audio-Ordner, eingetragen ist `Dokumente\Jotter`; ein anderer lässt sich dort oder später in den Einstellungen wählen. Bis du auf „Loslegen“ klickst, wird nichts angelegt, gescannt, überwacht, umbenannt, normalisiert oder gelöscht; ohne Ordner steht das in der Statuszeile. Ein früher gewählter Ordner bleibt erhalten; verschwindet er später, bittet Jotter dich, einen neuen zu wählen.

**Backup:** Ist "Original-Aufnahmen sichern" an (Standard), wird jede Aufnahme unverändert in einen Ordner `Backup` im Audio-Ordner (oder einen selbst gewählten Ordner) kopiert, bevor ihre Lautstärke normalisiert oder sie wegen fehlender Sprache gelöscht wird. Was Jotter löscht (auch über den Löschen-Button, samt Transkript), landet im Papierkorb. Vor dem Löschen per Button fragt Jotter nach; mit „Nicht mehr fragen“ entfällt die Frage (wieder einschaltbar in den Einstellungen unter Dateien). Schlägt die Kopie fehl, bleibt die Aufnahme unangetastet und wird erneut versucht. Dateien im Backup-Ordner werden nie verarbeitet. Das braucht etwa so viel zusätzlichen Speicher wie die Aufnahmen; in den Einstellungen abschaltbar. Optional löscht "Backups löschen, die älter sind als N Tage/Wochen/Monate" alte Backups dauerhaft (Standard: aus; gezählt ab dem Zeitpunkt der Kopie; Prüfung beim Start und täglich; nur Audiodateien direkt im Backup-Ordner).

Das Zahnrad in der Kopfzeile öffnet die Einstellungen (ein Blatt am rechten Fensterrand mit Seiten wie Allgemein, Dateien, Feinabstimmung, Online-Dienste, Google Drive und Updates): Sprache der Oberfläche, Sprache der Erkennung, Audio-Ordner (oder Google-Drive-Ordner, siehe unten), Design (hell, dunkel, wie das System, vier farbige oder eigene Farben), was beim Schließen des Fensters passiert und ob Jotter im Tray oder mit Windows startet (siehe Tray) sowie Modell- und Geräte-Wahl. Die drei kleinen Statuslichter in der Kopfzeile (GPU, CPU, Cloud) pulsieren golden, solange dieser Teil arbeitet, und zeigen ein rotes x, wenn im letzten Durchlauf etwas fehlgeschlagen ist.

Die Oberfläche zeigt die nach Datum gruppierte Liste der Notizen (Heute, Gestern, Diese Woche, Diesen Monat, Dieses Jahr, Älter; ein Ungelesen-Punkt markiert neue Notizen) und zur gewählten Notiz den Titel (anklicken zum Ändern; Enter oder „Änderungen speichern“ benennt die Dateien um), das Transkript (du kannst es bearbeiten; „Änderungen speichern“ oder Strg+S speichert es, und Jotter fragt nach, bevor ungespeicherte Änderungen verloren gehen) sowie einen Player mit nach Lautstärke gefärbter Wellenform, Positionsbalken, 5-Sekunden-Sprüngen und Wiedergabegeschwindigkeit. Retranskribieren und Löschen stehen neben dem Titel. Alte Namen, die die Uhrzeit mit `h` beenden, werden weiter gelesen und beim nächsten neuen Titel umgestellt. Benannte Aufnahmen ohne Transkript bekommen ein Transkript, ohne umbenannt zu werden. Die Oberflächensprache ist Englisch oder Deutsch (Standard: Englisch); die Sprache der Erkennung kann automatisch erkannt oder fest eingestellt werden.

> Die App benennt Dateien um und löscht sie vollautomatisch. Probiere sie zuerst an einer Kopie deines Ordners aus.

![Jotter-Hauptfenster (dunkles Design)](docs/screenshots/main-dark-de.png)

*Das Hauptfenster: links die nach Datum gruppierten Notizen, rechts Titel, Transkript und Player mit Wellenform. Alle gezeigten Notizen sind ausgedachte Demo-Daten.*

![Einstellungen, Seite Allgemein (dunkles Design)](docs/screenshots/settings-dark-de.png)

## Funktionen im Überblick

- Tägliche Suche nach neuen Jotter-Versionen (Alpha- oder Stable-Kanal) mit automatischem Update (standardmäßig an, in den Einstellungen abschaltbar).
- Neues dunkles „Graphit und Gold“-Design mit nach Datum gruppierter Liste und Player mit Wellenform, 5-Sekunden-Sprung und Geschwindigkeit.
- Vollautomatische Verarbeitung: lokale Whisper-Transkription, Entfernen von Aufnahmen ohne Sprache, Lautstärke-Normalisierung, lokaler oder Cloud-Titel samt Korrektur, Umbenennen in `JJJJ-MM-TT HHmm (n) - Titel.m4a` (siehe oben).
- Modellverwaltung (laden, neu laden, löschen) und täglicher Update-Check der lokalen Modelle (Download nur nach Rückfrage).
- Optionale Cloud-Anbieter (OpenAI, Groq, Google Gemini, Deepgram, AssemblyAI, Anthropic, eigener OpenAI-kompatibler Server), standardmäßig aus; Schlüssel werden verschlüsselt gespeichert (DPAPI).
- Drei Statuslichter (GPU, CPU, Cloud) zeigen, welcher Teil arbeitet, und bei Fehlern ein rotes x.
- Backups der Original-Aufnahmen, optional mit automatischer Löschfrist.
- Tray-Symbol mit optionalem Beobachten im Hintergrund, minimiertem Start und Autostart mit Windows.
- Aufnahme-Knopf über der Notizliste, sichtbar, solange ein Mikrofon angeschlossen ist: nimmt mit einem Mikrofon Ihrer Wahl auf, in Stereo, wenn es das liefert; die Aufnahme wird eine neue Notiz. Klangqualität und Mikrofon stehen in den Einstellungen unter Feinabstimmung. Endet Jotter oder der Computer mittendrin, wird das Aufgenommene beim nächsten Start gespeichert.
- Bearbeitbares Transkript, Ungelesen-Punkt (grün) für neue Notizen, Positionsbalken, Retranskribieren, Umbenennen und Löschen.
- Hebt beim Abspielen die Stelle hervor, die gerade zu hören ist, und zeigt längere Sprechpausen in der Wellenform. „Stille beim Abspielen überspringen“ (Einstellungen > Allgemein > Player, standardmäßig aus) springt darüber hinweg; die Aufnahme selbst bleibt unverändert.
- Rauschen (auch Brummen und Lüfter) aus einer Aufnahme entfernen, von Hand oder bei allen neuen; Wiederherstellen holt das Original zurück.
- Audiodateien mit dem Knopf über der Liste hinzufügen oder auf das Fenster ziehen. Die Dateien bleiben, wo sie sind; die Kopien behalten ihren Namen als Titel und werden transkribiert.
- „Rückgängig“ für einige Sekunden, nachdem eine Notiz gelöscht wurde.
- Suchfeld über der Liste (Strg+F): filtert die Notizen nach Datum, Uhrzeit, Titel und Transkripttext; jedes Wort muss vorkommen, Groß-/Kleinschreibung und Akzente spielen keine Rolle.
- Dunkles, helles oder System-Design, vier farbige Designs (Tinte, Polarlicht, Abendrot, Salbei) oder eigene Farben, jeweils in zwei Stilen: „Classic“ und „Modern“ (aus dem Android-Fork von Fabloan); Oberfläche auf Englisch und Deutsch.
- Optionaler Google-Drive-Abgleich deiner Notizen, gemeinsam mit der Android-App (siehe Google Drive).
- Android-App und Wear-OS-Rekorder im selben Repository (siehe Andere Plattformen).

## Andere Plattformen

Die **Android-App** in [`android/`](android) (dunkle oder helle Oberfläche, eine Notizliste mit goldenem Aufnahme-Knopf und Player mit Wellenform, Transkription auf dem Handy oder in der Cloud, optionaler Google-Drive-Abgleich mit demselben Ordner `Jotter` wie die Windows-App, Uhr-Aufnahmen werden im Hintergrund verarbeitet) ist in [docs/android.de.md](docs/android.de.md) und [docs/android-google-drive.de.md](docs/android-google-drive.de.md) beschrieben. Die **Wear-OS-App** in [`wear/`](wear) nimmt auf der Uhr auf (Aufnahme-Knopf, Pause, Verwerfen, Speichern; App und Kachel) und sendet die Aufnahmen an die Handy-App ([Protokoll](docs/wear-protocol.de.md)). Beide sind noch Alpha und werden hier nicht als fertige APKs angeboten: Bauen Sie sie aus dem Quellcode ([Anleitung](docs/android.de.md#bauen-und-installieren)). Plattform-Plan: [docs/cross-platform.de.md](docs/cross-platform.de.md).

## Voraussetzungen

- Windows x64. Der Installer enthält die .NET-Laufzeit; nur eine selbst gebaute oder gezippte Version braucht die [.NET 10 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/10.0)
- Optional, für GPU-Tempo: eine Grafikkarte mit aktuellem Treiber (sonst ist nichts zu installieren; ohne sie läuft Whisper auf der CPU)
- Beim ersten Start wird einmalig das Whisper-Modell geladen (standardmäßig passend zum Videospeicher deiner Grafikkarte gewählt, z. B. "small" mit etwa 470 MB bei 4 GB, "large-v3-turbo" mit etwa 1,6 GB ab 8 GB) sowie das Titel-/Korrekturmodell (etwa 2 GB). Statt Whisper lässt sich in den Einstellungen Parakeet v3 von NVIDIA wählen (etwa 670 MB, 25 europäische Sprachen): auf der CPU viel schneller.

## Modelle und Einstellungen

- Einstellungen, "Modelle verwalten…": zeigt die geladenen lokalen Modelle (Sprachmodelle und KI-Modell) mit **Neu laden** und **Löschen**. Löschen fragt vorher nach, und ein Modell, das während der Verarbeitung gerade benutzt wird, lässt sich weder löschen noch neu laden.
- Einstellungen, "Benchmark…": misst, wie lange jedes geladene Sprachmodell auf diesem PC für eine Minute Sprache braucht, auf der Grafikkarte und auf der CPU. Gemessen wird nur das Tempo, und von selbst wird nichts heruntergeladen.
- Einstellungen: Sprachmodell (tiny, base, small, medium, large-v3-turbo, large-v3, parakeet-v3 oder automatisch) und Rechengerät (automatisch, nur Grafikkarte, nur CPU). Die Transkription blockiert das Fenster nie. Antwortet die Grafikkarte nicht innerhalb einer Zeitgrenze, wechselt Jotter auf die CPU, meldet das und merkt es sich.
- Einmal täglich beim Start prüft Jotter (kleine Header-Anfrage, kein Download), ob es neuere Versionen der gewählten Modelle gibt, und fragt vor jedem Download nach; das alte Modell bleibt bis zum fertigen Download in Benutzung. In den Einstellungen abschaltbar. Für Aufgaben, bei denen du ein API-Backend gewählt hast, entfällt die Prüfung: Diese lokalen Modelle werden dann weder geprüft noch geladen.

## Installation

`Jotter-Setup-v<Version>-Release.exe` von der [Releases](https://github.com/Zytrel/Jotter/releases)-Seite laden und starten. Standardmäßig wird pro Benutzer installiert (keine Adminrechte nötig); die .NET-Laufzeit ist enthalten, es muss nichts weiter installiert werden. Einstellungen, Modelle und Logs bleiben beim Deinstallieren erhalten. Den Installer selbst bauen: `pwsh installer/build-installer.ps1 [-Configuration Release|Debug]` (braucht das .NET-8-SDK und [Inno Setup 6](https://jrsoftware.org/isinfo.php)).

## Retranskribieren

Der Button **Retranskribieren** erzeugt das Transkript der gewählten Notiz neu (inklusive Korrektur), erzeugt einen neuen Titel und benennt Aufnahme und Transkript passend um (Datum und Uhrzeit im Namen bleiben; ältere Namensformate werden ins aktuelle Format gebracht). Audioverarbeitung, die eingeschaltet ist, bei dieser Aufnahme aber fehlt (zum Beispiel das Kürzen der Stille), wird zuerst nachgeholt; wiederhergestellte Aufnahmen bleiben, wie sie sind. Wird keine Sprache gefunden, bleiben das alte Transkript und der Name erhalten. Benannte Aufnahmen, denen nur das Transkript fehlt, bekommen weiterhin nur das Transkript, ohne Umbenennung.

## API-Anbieter (optional, standardmäßig aus)

Einstellungen, Seite "Online-Dienste": Du kannst statt der lokalen Modelle einen Online-Anbieter nutzen, getrennt für die Transkription und für Titel/Korrekturen. Jeder Anbieter hat eigene Angaben (Endpunkt, Modelle, Schlüssel; angezeigt für den gewählten) mit Voreinstellungen, die du überschreiben kannst; ein kleines **?** neben jeder Eigenschaft erklärt sie beim Darüberfahren kurz (was es ist, was es kostet bzw. Gratis-Tarif, was mit den Daten passiert). „So bekommst du API-Schlüssel“ auf dieser Seite listet die Anbieter mit einem Link zu der Seite, die den Schlüssel erstellt.

„Cloud nur für lange Aufnahmen (>2m) nutzen“ (auf dieser Seite unter "Transkription", standardmäßig aus) schickt nur Aufnahmen ab 2 Minuten an den Online-Dienst, kürzere transkribiert das lokale Modell. Ist "Transkription" aus, ist der Schalter grau, weil dann alles auf diesem PC transkribiert wird. Titel folgen ihrer eigenen Einstellung: Mit einem Anbieter für "Titel und Korrekturen" ist "Lokale KI für Titel und Korrekturen" (Seite "Transkription") grau und springt nur ein, wenn der Dienst ausfällt.

| Anbieter | Transkription | Titel/Korrekturen | Hinweise |
|---|---|---|---|
| Groq | ja (`whisper-large-v3-turbo`) | ja (`qwen/qwen3.8-27b`) | OpenAI-kompatible API |
| Google Gemini | ja (`gemini-3.5-flash-lite`) | ja (`gemini-3.5-flash-lite`) | Audio wird direkt mitgesendet |
| OpenAI | ja (`gpt-transcribe`) | ja (`gpt-6-luna`) | OpenAI-kompatible API |
| Anthropic | nein (keine Spracherkennung) | ja (`claude-haiku-5-5`) | nur Titel/Korrekturen |
| AssemblyAI | ja (Standardmodell des Anbieters) | nein | Upload, danach Abfrage des Ergebnisses |
| Deepgram | ja (`nova-3`) | nein | nur Transkription |
| Eigener OpenAI-kompatibler Server | ja | ja | z. B. Azure OpenAI (vollständige Deployment-URL einfügen), LM Studio, Ollama |

Standard-Endpunkte und -Modelle können sich mit der Zeit ändern; es sind nur Voreinstellungen, die du überschreiben kannst. Beim Einschalten eines Anbieters wird nachgefragt: Das Audio (Transkription) bzw. der Transkripttext (Titel/Korrekturen) wird dann an diesen Anbieter gesendet, und Gratis-Tarife dürfen Daten teils zur Produktverbesserung nutzen. API-Schlüssel werden mit Windows DPAPI für deinen Benutzer verschlüsselt gespeichert und nie geloggt. Es sind nur `https`-Endpunkte erlaubt (`http` nur für localhost). Schlägt ein API-Aufruf fehl, nutzt Jotter das lokale Modell und zeigt eine Warnung. API-Transkripte haben keine Markierungen für unklare Wörter. Lange Notizen können die Upload-Grenzen der Anbieter überschreiten (dann wird das lokale Modell genutzt).

## Google Drive (optional, standardmäßig aus)

Einstellungen, "Google Drive": Wähle zuerst deinen lokalen **Audio-Ordner**, hake dann „Google Drive verwenden“ an und klicke **Mit Google anmelden** (der Browser öffnet sich; mehr ist nicht einzurichten). Jotter nutzt den Ordner **Jotter** in „Mein Drive“ (die Android-App nutzt denselben; er wird angelegt, falls er fehlt). Der Audio-Ordner ist die lokale Kopie davon und wird in beide Richtungen abgeglichen: Aufnahmen und Transkripte, die schon im Audio-Ordner liegen, werden beim Einschalten einmal hochgeladen (gleiche Namen werden nicht doppelt angelegt), neue Drive-Dateien werden in ihn heruntergeladen.

- Zu Beginn jedes Durchlaufs (und alle 2 Minuten, solange Jotter offen ist oder im Hintergrund verarbeitet) werden neue Aufnahmen aus dem Drive-Ordner heruntergeladen und wie gewohnt verarbeitet. Eine Aufnahme, die das Handy schon transkribiert, aber nicht am Audio verarbeitet hat, bekommt die hier eingeschaltete Verarbeitung; Text und Titel bleiben.
- Danach werden die umbenannten/normalisierten Aufnahmen und die Transkripte in denselben Ordner hochgeladen. Umbenennen, Löschen und Retranskribieren in Jotter werden ebenfalls abgeglichen.
- Nichts wird endgültig gelöscht: Entfernte Notizen (und Aufnahmen ohne Sprache) landen im Drive-Papierkorb. Eine auf Drive gelöschte Datei landet auf dem PC im Papierkorb (wenn du sie seit dem letzten Abgleich nicht geändert hast; sonst bleibt sie und wird neu hochgeladen). Wurde eine Datei auf beiden Seiten geändert (oder existiert lokal eine andere Datei mit demselben Namen), gewinnt die **neuere Version** (die spätere Bearbeitung, nicht der spätere Upload); die ältere lokale Version bleibt in `.replaced` in der Arbeitskopie (wird nie abgeglichen). Unterordner werden nicht durchsucht.
- „Transkripte als Google Docs ablegen“ (standardmäßig aus, gilt auf allen deinen Geräten) legt jedes Transkript zusätzlich als Google Doc im Unterordner `Transcripts` ab. Vorhandene Transkripte folgen nach und nach, 25 pro Abgleich. Nur in eine Richtung: Ein geändertes Transkript überschreibt sein Dokument, ein neuer Titel benennt es um, beim Löschen der Notiz kommt es in den Drive-Papierkorb; Änderungen im Dokument kommen nicht zurück. Willst du ein bearbeitetes Dokument behalten, verschiebe es aus dem Ordner. Beim Ausschalten fragt Jotter, ob die Dokumente bleiben oder in den Drive-Papierkorb kommen; der Ordner kommt mit, wenn sonst nichts darin liegt. Dateien, die du selbst hineingelegt hast, sieht Jotter nicht: Verschieb sie vorher.
- Schlägt der Abgleich fehl (offline, Anmeldung abgelaufen), läuft die lokale Verarbeitung weiter und eine Warnung mit Log-Link erscheint.
- Beim Ausschalten von Drive bleibt der Audio-Ordner unverändert; nichts wird gelöscht. Liegt der Audio-Ordner im Ordner von „Google Drive für Desktop“, warnt Jotter, weil beide ihn abgleichen würden.

**Was Jotter sehen kann.** Jotter fragt nur den Google-Zugriff `drive.file` („von dieser App erstellte Dateien“) an: Es sieht den Ordner `Jotter` und die Dateien darin, die Jotter oder die Jotter-Android-App erstellt haben, sonst nichts in deinem Drive. Dateien, die du von Hand in diesen Ordner legst, sind für diesen Zugriff nicht sichtbar. Willst du einen Ordner deiner Wahl nutzen, installiere „Google Drive für Desktop“ und stelle den Audio-Ordner darauf; das funktioniert ohne Anmeldung.

Die Anmeldung nutzt den OAuth-Ablauf für installierte Apps (System-Browser, Loopback-Weiterleitung, PKCE). Das Anmelde-Token wird mit Windows-DPAPI für deinen Benutzer verschlüsselt gespeichert und nie protokolliert; „Abmelden“ widerruft es auch bei Google. Aufnahmen werden nur zwischen deinem PC und deinem eigenen Drive ausgetauscht; bei eingeschalteten optionalen API-Anbietern gehen Audio/Text an diese Anbieter, wie oben beschrieben.

**Eigener Google-Client (erweitert, für Forks).** Jotter bringt den Client des Jotter-Google-Cloud-Projekts eingebaut mit (`GoogleClientConfig`); der Build liest ihn aus einer per Git ignorierten `google-client.json` im Repository-Hauptordner (wird nie committet) und bettet ihn leicht verschleiert ein, neben der exe muss nichts mehr liegen. Für ein eigenes Projekt: Projekt anlegen, die **Google Drive API** aktivieren, den OAuth-Zustimmungsbildschirm einrichten (Extern, Bereich `drive.file`, dein Konto als Testnutzer), einen OAuth-Client vom Typ **Desktop-App** erstellen und dessen ID und Secret unter „Erweitert“ im Drive-Dialog eintragen, die heruntergeladene JSON-Datei dort importieren, sie als `google-client.json` neben `Jotter.App.exe` legen oder `JOTTER_GOOGLE_CLIENT_ID` und `JOTTER_GOOGLE_CLIENT_SECRET` setzen. Das Secret eines Desktop-Clients ist im Google-Modell nicht vertraulich. Beachte: `drive.file` sieht nur Dateien desselben Google-Cloud-Projekts; Android-App und PC müssen also Clients desselben Projekts nutzen, um den Ordner zu teilen.

## Updates

Jotter sucht einmal täglich nach einer neueren Version (ein GET der öffentlichen GitHub-Release-Liste von `Zytrel/Jotter`; es werden keine Daten über dich gesendet). Eine neue Version erscheint als Popup (mit „Nicht mehr anzeigen“ für diese Version), als Hinweis in den Einstellungen und als Eintrag im Tray-Menü. In den Einstellungen (Seite „Updates“) kannst du

- die Suche abschalten und mit „Jetzt prüfen“ sofort prüfen,
- den Release-Kanal wählen: „Release“ (Standard) bietet nur Releases an, „Beta“ Betas und Releases, „Alpha“ jede Version. Eine ältere als die installierte Version wird nie angeboten,
- „Updates automatisch installieren“ (standardmäßig an, hier abschaltbar): Jotter lädt den Installer (`Jotter-Setup-v<Version>-Release.exe`), prüft Größe und SHA-256-Prüfsumme gegen GitHub, beendet sich, installiert still und startet neu. Ohne Prüfsumme von GitHub wird nichts automatisch installiert (stattdessen öffnet sich die Release-Seite). Der Debug-Build meldet nur.

Die Android-App hat dieselbe Seite mit denselben Einstellungen, siehe [docs/android.de.md](docs/android.de.md#updates).

## Tray

Das Tray-Symbol ist immer sichtbar, solange Jotter läuft; wie das Fenster- und Taskleisten-Symbol ist es im dunklen Design dunkel. Solange das Fenster offen ist, wird der Audio-Ordner beobachtet, sodass auch später kopierte oder synchronisierte Aufnahmen verarbeitet werden. Einstellungen für das Tray und für den Start von Jotter:

1. **Beim Schließen in den Tray verschieben** (Standard: an). Aus: Das Schließen beendet die App.
2. **Im Tray aktiv bleiben (mit lokalem Modell weiter transkribieren)** (nur wenn 1 an ist; Standard: aus). An: Jotter beobachtet weiter den Audio-Ordner und transkribiert neue Aufnahmen (nach kurzer Ruhezeit). Aus: Im Tray nutzt Jotter weder Prozessor noch Grafikkarte zum Transkribieren. Aufnahmen, die an einen Online-Dienst gehen, werden dort trotzdem transkribiert; ihre Audioverarbeitung und ein Titel des lokalen KI-Modells folgen, wenn du Jotter wieder öffnest. Alle anderen Aufnahmen warten bis dahin. Läuft beim Schließen in diesem Modus gerade eine Verarbeitung, fragt Jotter, ob sie im Hintergrund fertig werden soll oder das Fenster offen bleibt. Mit „Nicht mehr fragen“ merkt sich Jotter die Antwort; ändern kannst du sie in den Einstellungen unter **Schließen während der Verarbeitung** (Nachfragen, In den Tray und fertig machen, Fenster geöffnet lassen).

3. **Minimiert im Tray starten** (nur wenn 1 an ist; Standard: aus). An: Jotter startet bei jedem Start versteckt im Tray; aus: das Fenster ist sichtbar. Unabhängig von der nächsten Option.
4. **Beim Windows-Start starten** (Standard: aus). Startet Jotter bei der Anmeldung an Windows (ein Wert unter `HKCU\...\Run`, keine Adminrechte). Die Debug-Version hat einen eigenen Eintrag.

In der Kopfzeile gibt es einen Schalter **Auto-Transkription** (auch im Tray-Menü). Beim **allerersten Start ist er aus**; einschalten, um neue Aufnahmen automatisch zu verarbeiten. Die Einstellung wird gespeichert. Ausschalten bricht sofort alles ab, auch die gerade laufende Datei; es bleibt nichts halb fertig (Aufnahme, Name und vorhandenes Transkript bleiben unverändert) und die Datei wird beim erneuten Einschalten verarbeitet. Manuelles "Retranskribieren" funktioniert auch bei ausgeschaltetem Schalter. Wer Jotter schon vorher benutzt hat, behält ihn eingeschaltet.

Schlägt die Verarbeitung einer Aufnahme fehl, hat die Fehlermeldung im Statusstreifen einen Button **Erneut versuchen**, der genau die fehlgeschlagenen Aufnahmen noch einmal verarbeitet (eine fehlgeschlagene Aufnahme wird nie umbenannt und bleibt in der Warteschlange). Ein fehlgeschlagenes "Retranskribieren" wird für dieselbe Notiz wiederholt.

Bevor Jotter einen fehlgeschlagenen Online-Dienst (API) durch das lokale Modell ersetzt, fragt es nach (einmal pro Aufgabe und Lauf); bei Nein bleibt die Aufnahme in der Warteschlange und kann erneut versucht werden. Gespeicherte API-Schlüssel erscheinen im Feld als `******` und bleiben verschlüsselt; zum Ersetzen einen neuen Schlüssel eingeben. Nicht mehr benötigte Modelldateien (andere Whisper-Modelle, sobald das gewählte komplett ist, das KI-Modell bei abgeschalteter lokaler KI) werden automatisch gelöscht und im Log vermerkt.

Unter dem Transkript gibt es einen Positionsbalken fürs Audio mit abgelaufener Zeit und Gesamtlänge (z. B. `0:03 / 0:09`). Er läuft beim Abspielen mit; ein Klick oder Ziehen im Balken springt an die Stelle, auch im gestoppten Zustand (Play startet dann dort). Der Play/Stop-Button macht dort weiter, wo gestoppt wurde.

Minimieren funktioniert immer normal (Taskleiste). Linksklick auf das Symbol oder das Menü (Rechtsklick) "Öffnen"/"Beenden". Ein zweiter Start von Jotter holt das laufende Fenster nach vorn, statt ein weiteres zu öffnen.

## Status und Log

Während der Arbeit zeigt die App die aktuelle Phase mit Fortschrittsbalken (z. B. "Lade Sprachmodell 45%", "Transkribiere 3/13"). Beim ersten Start werden die Modelle einmalig geladen, das kann einige Minuten dauern. Fehler bleiben in der App sichtbar und werden in `%LocalAppData%\Jotter\jotter.log` geschrieben (Einstellungen: "Logdatei öffnen"). Fehler und Warnungen im Statusstreifen haben einen Link "Log öffnen", ein Klick auf die Meldung öffnet das Log ebenfalls. Ist eine Modelldatei beschädigt oder nicht ladbar, fragt die App, ob sie gelöscht und neu heruntergeladen werden soll; ohne dein Ja wird nichts gelöscht.

## Bauen

```
dotnet test Jotter.Tests
dotnet publish Jotter.App -c Release -r win-x64 --self-contained false -o out
```

Der GitHub-Actions-Workflow (`.github/workflows/build.yml`) macht dasselbe (Test, Publish) bei jedem Push auf `main` und bei jedem Pull Request und lässt sich auch manuell starten: Reiter Actions, Build, Run workflow. Er lädt den veröffentlichten Ordner als Artefakt `Jotter-win-x64` hoch (3 Tage aufbewahrt). Er legt nie Tags oder Releases an. Die GPU-Transkription selbst läuft nur auf einem PC mit Grafikkarte.

### Linux (in Vorbereitung)

Die Linux-App läuft, es gibt aber noch kein Paket und keine automatischen Updates; bis dahin wird sie aus dem Quelltext gebaut (.NET-10-SDK, x64):

```
dotnet publish Jotter.App.Linux -c Release -r linux-x64 --self-contained false -o out-linux
./out-linux/Jotter
```

Sie braucht FFmpeg (`ffmpeg` und `ffprobe`) und einen Soundserver mit PulseAudio-Schnittstelle (PulseAudio, oder PipeWire mit `pipewire-pulse`). API-Schlüssel und die Google-Anmeldung liegen im Schlüsselbund des Desktops (GNOME Keyring, KWallet oder ein anderer mit Secret-Service-Schnittstelle); ohne Schlüsselbund werden sie nicht gespeichert. Das Tray-Symbol braucht einen Desktop, der Statussymbole zeigt (StatusNotifierItem). Alles andere ist wie in der Windows-App.

## Aufbau

Ein Repository, mehrere Apps:

- `Jotter.Core`: Namensschema, Titelerzeugung, API-Anbieter, Abgleich mit Google Drive, Verarbeitung der Notizen (plattformunabhängig, ohne native Pakete)
- `Jotter.Local`: die lokalen Modelle (Whisper und llama.cpp) mit ihren nativen Laufzeiten
- `Jotter.LocalAI`: `Jotter.LocalAI.exe`, der Hilfsprozess, in dem die lokalen Modelle laufen, neben `Jotter.App.exe`
- `Jotter.App`: die Windows-App (WPF-Oberfläche, Tray, Audio-Dekodierung und -Normalisierung mit NAudio, DPAPI)
- `Jotter.Desktop`: was die Windows- und die Linux-App tun, ohne Oberfläche
- `Jotter.App.Linux`: die Linux-App (Avalonia-Oberfläche), eins zu eins nach der Windows-App gebaut
- `Jotter.Linux`: was Linux auf eigene Art macht (Soundserver, FFmpeg, Papierkorb, Schlüsselbund, Autostart)
- `Jotter.LocalAI.Linux`: der Hilfsprozess für die lokalen Modelle unter Linux
- `Jotter.Tests`, `Jotter.Linux.Tests`: Unit-Tests; `Jotter.App.Tests`, `Jotter.App.Linux.Tests`: Tests, die die echten Fenster öffnen und bedienen
- `android/`: Android-App (Kotlin, Jetpack Compose)
- `wear/`: Wear-OS-Rekorder, der Aufnahmen an die Android-App übergibt
- `testdata/shared/`: Testfälle, die beide Apps ausführen (Namen, Notiz-IDs, Audio-Regeln, Drive-Abgleich), siehe dortiges [README](testdata/shared/README.md) (englisch)
- `installer/`: Inno-Setup-Skript und Build-Skript für den Windows-Installer
- `signing/`: gemeinsamer öffentlicher Debug-Schlüssel für die Debug-Builds von Android und Wear OS
- `docs/`: Screenshots und Entwurfsnotizen

## Lizenz

Jotter ist freie Software: Sie können es unter den Bedingungen der GNU General Public License, wie von der Free Software Foundation veröffentlicht, weitergeben und/oder ändern, entweder gemäß Version 3 der Lizenz oder (nach Ihrer Wahl) jeder späteren Version (SPDX: `GPL-3.0-or-later`). Siehe [LICENSE](LICENSE) (englischer Originaltext). Drittkomponenten und heruntergeladene KI-Modelle behalten ihre eigenen Lizenzen, siehe [THIRD-PARTY-NOTICES.de.md](THIRD-PARTY-NOTICES.de.md).
