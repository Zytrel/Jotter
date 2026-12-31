# Release Notes

Notable changes to Jotter for Windows, Android and Wear OS. Newest first. German: [RELEASENOTES.de.md](RELEASENOTES.de.md).

Both files are built into the apps and shown under Settings > Release Notes. Keep them in step: same headings ("## Unreleased" or "## Version (date)") and the same number of entries.

Keep entries short: one line per change, saying what is new or fixed in plain words, without causes or internals. Sort them under "### New", "### Changed" and "### Fixed" (leave out empty ones) and start each with "Windows:", "Android:", "Watch:" or "Windows and Android:"; no start means all. The apps list their own platform first.

## 1.3.0-Alpha1 (2026-12-29)

### New

- Windows and Android: a second style, "Modern", in light and dark (on Windows under Settings > General > Style, on Android under Settings, UI Theme, Style): notes as cards with the first words of the transcript, filters for unread, starred and long recordings, on Android also large buttons while recording. "Classic" stays the default. By Fabloan.
- Windows: with a local speech model, the transcript already appears in the open note while it is being made. It is muted and cannot be edited until corrections and title are done.
- Android: swipe a recording in the list to the left to delete it, or to the right to set or remove its star. By Fabloan.
- Android: a theme in your own colors (Settings, UI Theme, Theme, Custom): one for buttons, switches and links, one for dots, stars, icons and the waveform, and one for the background. It starts with the colors of the theme you had; if you picked some before, the app asks whether to replace them. Theme and style moved to the new page "UI Theme".
- Android: four themes in color, "Ink", "Aurora", "Sunset" and "Sage" (Settings, UI Theme). All themes are now chosen from small pictures.
- Android: each widget can have any theme of the app. With "Custom" it follows your colors in the app until you change one in its settings.
- Watch: the watch app and its tile take over the themes in color and your own colors from the phone (Settings, UI Theme). A bright background becomes a dark one of the same hue there.
- Watch: the style "Modern" chosen on the phone now also applies to the watch app and its tile: flat buttons with rounded corners, rows in groups.
- Windows and Android: Parakeet v3 by NVIDIA can be chosen as the local speech model (Settings, Transcription), after a download of about 670 MB. It understands 25 European languages. On Android it makes transcription on the phone possible, on Windows it is much faster than Whisper on the CPU. By Fabloan.
- Android: optional live preview of what is being said while recording. By Fabloan.
- Android: the language of the live preview can be chosen, and Jotter can have Android load the language pack for it.
- Android: with the speech model on the phone, the text of a longer recording already appears in the open note while it is being transcribed.
- Windows and Android: add audio files with the button above the list, on Windows also by dropping them on the window, on Android also by sharing them to Jotter from another app. They keep their name and are transcribed. By Fabloan.
- Windows and Android: while a recording plays, the passage being heard is highlighted in the transcript. By Fabloan.
- Windows and Android: longer pauses in speech are shown in the waveform, and transcripts from a local speech model start a new paragraph after them. By Fabloan.
- Windows and Android: "Remove noise" turns down hiss, hum and fans in a recording, by hand in the open note or for all new recordings. Restore brings the original back. By Fabloan.
- Windows and Android: a deleted recording can be brought back with "Undo" for a few seconds. By Fabloan.
- Android: the list widget can show the filters for unread, starred and long recordings and a button that adds audio files. Both are off by default and can be switched on in the settings of the widget.
- Windows: "Benchmark…" (Settings > Transcription) shows how fast each downloaded speech model is on this PC, on the graphics card and on the CPU, and which ones are too big for the card.
- Windows: Whisper Large v3 can be chosen as the local speech model, for graphics cards from 6 GB.
- Windows: "Retranscribe with a stronger model" (Settings > Transcription) transcribes recordings again whose transcript is from a weaker model or an online service. Edited transcripts and titles stay. Off by default.
- Windows and Android: "Use Cloud for long recordings (>2m) only" (Settings; on Windows under Online services, on Android under Transcription) sends only recordings of 2 minutes or more to the online service; shorter ones are transcribed locally. Off by default.
- Android: "Use Cloud for Titles" (Settings, Transcription) lets a provider suggest the titles, also for recordings transcribed on the phone. Off by default; whoever had titles from the provider keeps them.
- Windows and Android: ">2m" next to the star filter shows only recordings of 2 minutes or more, in the style "Classic" too. By Fabloan.
- Android: Jotter looks for new versions by itself and can install them (Settings, Updates), with the same options as on Windows. Android has to allow it once.
- Watch: The phone app can send a new version of the watch app to the watch. It installs there from Wear OS 4 on.

### Changed

- Windows: "Local AI for titles and corrections" is greyed out while an online service makes the titles.
- Windows: in the tray, recordings are now always transcribed when an online service does it. The audio processing follows when you open the window. The tray option only decides about the local model and is now called "Stay active in the tray (keep transcribing with local model)".
- Android: a cloud service now transcribes right away in the background too: recordings that arrive through Google Drive, and those still in progress when you leave the app. The speech model on the phone only starts while the app is on screen; when you leave, it finishes the recording it is working on, and the others wait until you are back.
- Android: the transcription settings show every provider that needs an API key with the current settings, instead of a menu to choose one.
- Android: the choice "Cloud service" is now "Cloud only" (Settings, Transcription) and no longer shows the options for transcription on the phone. The live preview and "Use Cloud for long recordings (>2m) only" belong to "On the phone"; whoever had the latter on with the cloud service is moved there.
- Windows and Android: a new installation asks at the first start how recordings become text. On Windows, an audio folder is already filled in there (Documents\Jotter). By Fabloan.
- Windows: the record button only shows while a microphone is connected. It comes and goes by itself when you plug one in or out.
- Android: new installations keep recordings in the app's own storage, so no folder has to be chosen. A chosen folder stays, and its recordings can be moved into the app. By Fabloan.
- Android: the settings are regrouped, with pages of their own for transcription, storage and sync. By Fabloan.
- Windows and Android: in the style "Classic", the round buttons for back, forward, discard and save look as on the watch: a curved disc with a fine rim.
- Windows: the button that adds audio files is a small disc with a gold rim.
- Windows: the About page has a link to the page of the Android app.
- Android: the homepage link on the About page opens the page of the Android app.

### Fixed

- Windows and Android: a recording that arrives a second time is only removed when the same recording is certain to be kept under its title.
- Windows: the text above the progress bar stays readable when you switch between light and dark while Jotter is transcribing.
- Windows: opening the window while Jotter is still starting no longer leads to the error "Object reference not set to an instance of an object".
- Windows: the light on the tray icon for new transcripts goes out by itself once they were all read on another device or deleted.
- Android: in an open note, the title and the transcript stay in place when the line about the audio processing fills in, wraps or gets its restore button.
- Windows and Android: in an open note, the line about the audio processing no longer begins with a dot when it wraps.
- Windows: date, audio processing and title of a note no longer jump when you open it or go to another one.
- Android: in the settings, a tap anywhere in a row works, also on the text: it turns a switch on or off, or opens the list of choices.
- Android: the settings show that an API key is stored, as ****** with a line below, like on Windows.
- Android: the live preview while recording also works when Android itself recognizes no speech, hears quiet voices, and says so when it cannot write.
- Android: the live preview works on phones that give the microphone to one listener only.
- Android: an open note goes back to the list when its recording is deleted elsewhere, and stays open when it gets another name.
- Android: a finished transcript appears in the open note by itself.
- Android: a recording can be renamed while it is being transcribed: it gets its transcript and keeps your title.
- Android: the list no longer closes the app when two recordings have the same name and differ only in the file type, for example .m4a and .mp3.
- Android: working files left behind when Android ended Jotter in the middle of its work no longer take up space.
- Windows: an automatic update waits when a transcription has begun while it was downloading.
- Android: when recordings are moved into the app, deleted or restored, each one keeps its own transcript, also when two have the same name.
- Windows: a new long recording shows in the list while the filter ">2m" is on.
- Android: an update no longer installs itself when automatic updates were switched off during its download.
- Android: an open recording can still be played after it was processed or transcribed.
- Windows: in the settings, the field for a model has a single frame while you type in it, no longer a second one inside.
- Android: "Recently deleted", the filter ">2m" and a new list widget say "Working …" while they are still reading, no longer that there are no recordings.
- Android: when the audio folder cannot be read for a moment, the list stays and a line says so; it no longer looks as if there were no recordings.
- Windows and Android: audio processing and transcripts that finish late no longer end up in a recording or text that was changed meanwhile.
- Android: when the storage refuses a new name, a recording and its transcript keep their old one together.
- Windows: with the filter ">2m" on, the list says "Working …" while the lengths are still being read, no longer "No notes found".
- Watch: long recordings and edited audio no longer break off on the way between phone and watch while Jotter is not on screen.

## 1.2.1-Alpha2 (2026-12-26)

### New

- Windows and Android: when Google Gemini has no credit left, Jotter explains it in plain words, with the steps to the free tier and a link to Google AI Studio.

### Changed

- Windows: a recording saved while others are being transcribed goes to Google Drive when it is finished, with its transcript and title, not first as recorded.
- Android: when a recording does not start in stereo with a microphone twice in a row, Jotter remembers it and records in mono with it right away.
- Windows and Android: Re-transcribe first does the audio processing that is switched on but missing on this recording, for example Trim silence. Recordings you restored stay as they are, and so do those that could not be restored afterwards.
- Windows and Android: the click filter also takes out the pop a watch's microphone makes as a recording starts, so the silence before the first word is trimmed there too.

### Fixed

- Windows and Android: after choosing another folder for the recordings, Jotter gets all notes from Google Drive into it. On Android the new folder stayed empty, and the notes on Drive could end up in the trash.
- Windows and Android: "Save transcripts as Google Docs" stays off once you switch it off, also when you deleted the folder "Transcripts" on Google Drive by hand.
- Windows: recordings from a watch get their silence trimmed and their thumps removed again; both were left out lately.
- Windows and Android: "Delete old recordings" waits until the setting on Google Drive could be read again. Before, it could go by an older one.
- Windows and Android: when a transcript is deleted first and its recording later, the Google Doc now goes to the trash too.

## 1.2.1-Alpha1 (2026-12-25)

### New

- Windows: record right in Jotter with the gold microphone button over the note list. If Jotter or the computer stops meanwhile, what was recorded is saved at the next start.
- Windows and Android: "Save transcripts as Google Docs" in the Google Drive settings, off by default. Every transcript is then also a Google Doc in the folder "Transcripts" and follows changes made in Jotter; edits in the document do not come back.
- Windows and Android: corrections in the transcript have a dotted gold line. A click or tap keeps the correction, or the word that was only unclear, and removes the mark.
- Windows and Android: "How to get API keys" in the settings of the online services explains the providers and links to their key pages.
- Android: Google Gemini, Anthropic, AssemblyAI and Deepgram as online services. Transcription and titles can use different providers.
- Android: Share on a note can now send title and transcript as text, for example to Google Keep, the audio file as before, or both. The app you shared with last stands on top of the menu.
- Windows: a star behind "Unread" shows starred notes only. It works together with "Unread" and the search.
- Android: search, "Unread" and a star for starred recordings only stand in one row above the list, on phones and tablets. They work together.
- Android: "Ask before deletion" in the settings under "Files", on by default. "Don't ask again" in the question switches it off.

### Changed

- Android: the waveform while recording looks like the one in the player. Quiet speech shows clearly, and the bars run evenly instead of jumping.
- Windows and Android: recordings are made in stereo when the microphone delivers it. Loudness is adjusted for both channels together.
- Android: the logo on the start screen is slightly larger on tablets.
- Android: a new recording shows in the list right away, also while Jotter syncs or transcribes another one.
- Windows: new recordings in the folder show in the list after about a second instead of 15.
- Windows and Android: a note you open loses its green dot on your other devices sooner.
- Windows and Android: with Google Drive the recording date stays fixed, also after a rename. The info window and "Delete old recordings" use it; recordings already on Drive get theirs bit by bit.
- Windows: the settings page "Recordings" is now "Files"; the new page "Tuning" holds the microphone, the sound quality and the processing.
- Windows: processed recordings keep their sound quality instead of always being saved with 96 kbps.
- Windows: the refresh button also takes up recordings that still wait for their transcript, even after "Cancel", as long as Auto-transcribe is on.
- Windows and Android: the online providers with a free tier come first in the lists.
- Windows: Deepgram is told with every request not to use the audio to improve its models.
- Android: recordings are always saved as .m4a. The Opus format is gone because Jotter for Windows cannot process it; Opus recordings you have still play.
- Android: the sound quality "Low" uses 96 instead of 64 kbps.
- Android: while recording, an outlined bin discards the recording instead of an X.
- Android: on tablets sorting has its own button at the top again.
- Android: the switch "Send edited audio back to the watch" is gone. A watch that keeps its recordings ("Delete after sync" off on the watch) now gets edited audio by itself, like title and transcript.

### Fixed

- Windows: saving an edited transcript no longer fails when the file is in use for a moment. If it cannot be saved, a message says so and the text stays.
- Android: a second recording from the widget or the watch that arrives while the first one is being worked on is now processed (volume, silence, clicks) before it is transcribed, too.
- Windows: titles and corrections from Anthropic and the larger Gemini models could fail or come back empty.

## 1.2.0-Alpha2 (2026-12-25)

### New

- Windows and Android: "Delete old recordings", off by default. Recordings older than the period you choose (1 day to 3 years) are removed with their transcripts the way a deletion by hand goes; starred recordings always stay. With Google Drive the setting is the same on all your devices.
- Windows: the feather in the tray fades to gold and back while recordings are processed in the background; its tooltip says which one is on.
- Android: a home screen widget that records. A tap starts a recording without opening the app, the next tap stops and saves it.
- Android: a home screen widget with your recordings as a list that scrolls. A tap opens a recording in Jotter.
- Windows and Android: how often Jotter looks at Google Drive can be set in the Google Drive settings: while Jotter is open (1 to 10 minutes or only by hand) and in the tray or in the background (up to "Off"). Your own changes still go up right away.
- Watch: "Full sync" in the watch settings, off by default. The watch then lists every recording of the phone app with title and transcript and fetches the audio when you play one. Deleting a recording on the watch deletes it in the phone app too, after a question that says so. "Delete on watch" then only clears the audio from the watch again.
- Watch: recordings starred in the phone app show their star on the watch and cannot be deleted there.
- Android: each widget has its own settings with a preview: tile or button, feather, record and stop button each in gold, red or dark, list layout, a light, dark or your own background color, how round the corners are and how see-through the background is.
- Android: on tablets, unfolded foldables and a phone held sideways the list stays on the left and the note with its player stands beside it, as in the Windows app. A recording and the settings open on the right; narrow windows keep the phone layout.
- Android: a light theme. "Theme" under Settings > Advanced and troubleshooting chooses System, Light or Dark; if you already use Jotter, it stays dark until you choose.

### Changed

- Windows: the program behind the window is now separate from the window itself, as preparation for Linux. Nothing looks or works differently.
- Windows: every entry of the note list has its own delete button after the star while the mouse is over it. Starred notes show none, their star sits at the right edge.
- Windows: the Auto-transcribe switch no longer shows a long text when the mouse rests on it.
- Windows: an edited transcript or title is saved with "Save changes" (or Ctrl+S), as on Android, and no longer by itself. Jotter asks before unsaved edits are lost.
- Android: while the app is open it looks at Google Drive every 2 minutes, like Windows, so changes from other devices show without leaving the app. With nothing new on Drive this is one small request.
- Android: in the background the app syncs with Google Drive about every 30 minutes instead of once an hour.
- Android: the list of recordings is there right away when the app starts, instead of filling in after a moment. What changed while the app was closed shows a moment later.
- Watch: the bin beside the record button is gold again, in the app and on the tile; it is red only where it asks to be confirmed.
- Windows and Android: the bars of the waveform are softly shaded: full in the middle, fading out towards the top and bottom. Quiet parts stay as visible as before.
- Watch: at the end of a recording the ring in the player softly runs out at the top instead of jumping back.
- Android: the buttons for 5 seconds back and forward in the player are grey like the icons at the top of the note.

### Fixed

- Windows and Android: titles no longer come out as glued-together words like "WearAndroidListSync", in another language than the note or as a list of everything in it. Titles you already have stay as they are.
- Windows: recordings you delete while they still wait for their transcript no longer end the run with an error. They are left out and only noted in the log.
- Windows: the Google Drive settings window no longer flashes white when it opens.
- Windows: the window no longer flashes white when Jotter is started for the first time.
- Windows: the usual tray icon no longer flashes up while the feather fades to gold; the icons with the green dot have clean edges again.
- Windows: a transcript that another program holds open no longer ends Jotter when you choose the note. It shows as soon as it can be read.
- Windows: the status line says "off" right away when Auto-transcribe is switched off during a run.
- Windows: the note list no longer jerks when you click a star.
- Windows: the waveform of a note now also shows while Jotter is transcribing. Until now it only appeared after the run.
- Windows: a transcript saved with "Save changes" and a new title for a note without recording go to Google Drive right away, also with "Manual only". They used to wait for the next look at Drive.
- Windows: the note you have open stays open when it gets another name meanwhile, from a run or from another device. What you typed in it stays and can be saved. Until now the page closed, and typed changes could no longer be saved.
- Android: the recordings no longer all turn unread after the audio folder could not be read for a moment.
- Android: a recording from the watch or from the phone that is being written into the audio folder when the app ends no longer leaves a cut-off file there, and it does not show up twice afterwards.
- Windows: the note list no longer flickers when a recording is deleted, added or renamed, and the open note stays as it is meanwhile.

## 1.1.4-Alpha2 (2026-12-24)

### Changed

- Windows and Android: long recordings are transcribed online in full; they go to the service in pieces, cut in pauses.
- Watch: tapping the mic on the tile starts recording right there, without opening the app.
- Windows: the local AI corrects unclear words in long transcripts faster.
- Windows: with "Automatic", the local AI for titles loads on the processor while the card still transcribes.
- Windows: the local AI makes titles and corrections for short notes much faster: it reads its instructions only once.
- Windows: "Graphics card only" now keeps titles and corrections on the card too. On a card too small for both local models they take turns, and a run first makes all transcripts, then all titles.
- Windows: with "Automatic" on such a card, Jotter does the same when so many recordings wait that it is faster than titles on the processor.
- Android: the phone only contacts the watch when a title, transcript or audio really changed.
- Watch: the progress ring in the player fades out softly behind its tip.
- Watch: swiping down in the menu goes back to the main screen.
- Watch: the small buttons beside the record button look like the ones in the player, in the app and on the tile; discarding is a red bin.
- Watch: a small sign at the bottom of the main screen shows that swiping up opens the menu; tapping it opens it too.
- Windows and Android: when a note was changed on two devices, the later edit wins, not the one that reached Google Drive last. The other version is kept aside as before.
- Android: fewer rounds with Google Drive: a refresh or several quick changes are synced once, not several times in a row.
- Android: a new recording goes to Google Drive once, when it is finished, also when it arrives while another one is processed.
- Windows: changes made while a sync with Google Drive is running go up together right after it, not minutes later.
- Windows and Android: several stars set in a row go to Google Drive with one sync.
- Windows: a new recording in the audio folder goes to Google Drive once, when it has its title and transcript, not first as it was recorded.
- Windows: the look at Google Drive every 2 minutes only asks whether anything changed; the whole list is fetched when something did, and every 30 minutes.
- Windows: when a run that first makes all transcripts is stopped or the app closes before the titles, the next run continues with those transcripts instead of making them again.

### Fixed

- Windows and Android: transcripts the online service returns all in lowercase get capitals and punctuation, short ones too.
- Windows and Android: a list that is at the top stays there when new recordings arrive, so they are in view.
- Android: after a change of the audio folder, the watch no longer gets title, transcript or audio from another recording with the same name.
- Windows: the CPU light now shows when the local AI makes titles and corrections on the processor (the GPU light was on instead).
- Watch: the time on the tile counts on during a recording.
- Watch: the tile asks before it discards a recording, like the app.
- Android and Watch: a recording deleted on the phone or on Windows also disappears from the watch.
- Watch: the recordings list stays where it was after going back from the player.
- Watch: the time no longer flashes when going back to a scrolled recordings list; it fades in and out softly.
- Watch: the title in the player no longer flickers after going back from the transcript.
- Watch: starting a recording from the tile no longer shows a short fade.
- Watch: the big button no longer shifts by a few pixels when a recording starts, in the app and on the tile.
- Windows and Android: a recording just over the length limit of an online service no longer leaves a tiny last piece, which could fail or add invented words.
- Android: a recording that went to Google Drive unfinished while the online service was away is not transcribed a second time when another device has finished it meanwhile.

## 1.1.4-Alpha1 (2026-12-23)

### New

- Windows and Android: star a recording to protect it from deleting.
- Windows and Android: an info button shows details about a recording, including how it was transcribed.
- Windows and Android: after the online service was away, Jotter transcribes online later by itself.
- Windows: a Cancel button stops a model download or a local transcription.
- Windows: "Local models" marks the models in use.
- Android: edited recordings can be sent back to the watch (off by default).
- Watch: a list of the recordings on the watch with title and transcript, to play and delete.
- Watch: the player has volume buttons.
- Watch: sent recordings can be deleted from the watch automatically after 1, 7 or 30 days.

### Changed

- Windows and Android: new symbols in the list for waiting and failed recordings.
- Windows and Android: opening a recording again is faster.
- Windows: the graphics card is used without CUDA, and the installer is smaller.
- Windows: the local AI runs separately, so graphics card problems no longer close Jotter.
- Windows: a GeForce GTX 970 or 980 now uses the better Large v3 Turbo model with "Automatic".
- Windows: local models free their memory when idle.
- Android: deleting and backups are faster in large folders.
- Android: the switch "Force the audio file type" is gone.
- Watch: the screen stays on only during a recording.

### Fixed

- Windows and Android: Google Drive sync copes better with long recordings and slow connections.
- Windows and Android: titles no longer come out all in lowercase.
- Windows: the local AI now really corrects unclear words.
- Windows: an audio folder that is suddenly empty no longer empties Google Drive too.
- Windows: interrupted model downloads are resumed.
- Windows: unplugging headphones no longer closes Jotter.
- Windows: clicked buttons no longer stay highlighted.
- Android: two rare crashes when opening or playing a note.
- Android: a recording is no longer left behind when the app was closed.
- Watch: a running transfer is no longer started over.

## 1.1.3-Alpha3 (2026-12-22)

### Changed

- Windows: dropdown lists unfold and fold back softly.

### Fixed

- Windows and Android: a file that is in use no longer stops Google Drive sync; it follows on the next sync.
- Windows and Android: a recording that arrives a second time no longer shows up as a duplicate note.

## 1.1.3-Alpha2 (2026-12-21)

### New

- Windows: choose the release channel (Release, Beta or Alpha) instead of the alpha switch.

### Changed

- Windows: switches slide softly instead of jumping.
- Android: the note's Play button is a gold disc like the record button.
- Watch: the tile looks like the app: same background, button and lettering.
- Watch: starting from the tile shows no splash icon and fades in softly.
- Watch: a running recording shows the Jotter feather on the watch face instead of a second microphone.

### Fixed

- Windows: no more crash after answering the Google Drive sign-in notice.
- Windows and Android: "Trim silence" also cuts a recording that was stopped late.
- Windows and Android: the "Installed" badge in the release notes is aligned.
- Windows and Android: recordings with only background noise are no longer kept as "Thank you".
- Windows and Android: Google Drive sync keeps edits made while a file is being downloaded or was deleted on Drive.
- Android: "Recording…" is centred under the time.
- Android: the note list shows “Working …” while loading instead of wrongly reporting an empty folder.
- Watch: the menu is centred and appears complete at once.
- Watch: switching on auto sync sends waiting recordings right away.
- Watch: no more false "Same app version?" warning while sending.

## 1.1.3-Alpha1 (2026-12-21)

### New

- Windows and Android: originals can also be kept on Google Drive and restored on other devices.
- Windows and Android: "Yesterday" group in the note list, About page and release notes.
- Windows: a click on the folder symbol or path opens the audio folder.
- Android: recordings from the watch are processed in the background, even when the app is closed.
- Android: De-click, Normalize, Trim and Restore as on Windows (off by default).
- Android: new "Mic preset" and "Sound quality" settings.

### Changed

- Windows and Android: new animations for buttons, status and audio editing.
- Windows: new recordings are detected while Jotter is in the tray, and Google Drive syncs without "Auto-transcribe".
- Windows and Android: faster syncing and De-click; less CPU use in the background on Windows.

### Fixed

- Windows: an expired Google sign-in is now shown.
- Windows and Android: the search finds words in any order and ignores accents.
- Windows and Android: many sync fixes, so that renaming or editing on two devices no longer loses or duplicates notes.
- Windows and Android: "Trim silence" no longer cuts off quiet or short words.
- Watch: the menu scrolls, opens reliably and says why notes are still waiting; swiping right goes back.

## 1.1.2-Alpha1 (2026-12-21)

### New

- Windows: notes grouped by Today, This week, This month, This year and Older; title editable above the transcript.
- Windows: player with waveform coloured by loudness, ±5 seconds and playback speed.
- Windows: "Trim silence" option next to "Normalize volume".
- Windows and Android: audio actions stay visible; originals can be restored locally; edit status syncs through Google Drive.
- Android: Transcription Cloud Service page with a main switch and model lists from the provider.

### Changed

- New look on all platforms: graphite and gold, Newsreader typeface for titles and transcripts.
- New file name format without "h": "2026-12-05 1404 - Title". Older names are still read.
- Windows: settings open as a sheet on the right side of the window; switches instead of check boxes.
- Android: one list with a gold record button, its own recording screen and a note screen with waveform player.

## 1.0.1-Alpha1 (2026-12-20)

### New

- Windows and Android: Google Drive sync with "Sign in with Google", in both directions.
- Windows and Android: read and unread dots sync between devices through Google Drive.
- Windows: cloud icon (pulses while syncing, red when sync fails) and a refresh button.
- Windows: files deleted on Drive go to the Recycle Bin here when unchanged.
- Windows: search box above the note list.
- Android: calls and notifications fully muted while recording (optional).

### Changed

- New feather app icon.
- Windows: themed delete question and close question, both with "Don't ask again".
- Android: redesigned list, player and settings; pull-to-refresh.
- Watch: redesigned app and tile.

## 1.0.0-Alpha3 (2026-12-11)

### New

- Windows: edit a title directly in the list.
- Windows: daily update check with its own Updates settings page, alpha or stable channel, optional automatic updates.

### Changed

- Windows and Android: updated default OpenAI models.

### Fixed

- Windows: less flicker when the main window opens.
- Windows: fixes for Google Drive folders that sync files in while Jotter runs.

## 1.0.0-Alpha2 (2026-12-08)

### New

- Windows: model manager, status lights for CPU, GPU and cloud, unread dots in the list.
- Windows: optional backup of originals with an automatic clean-up period.
- Android and Watch: new apps (record on the watch, send to the phone).

### Changed

- Windows: deleted notes go to the Recycle Bin.
- Windows: Re-transcribe also updates the title.

### Fixed

- Windows: Groq transcripts keep their capital letters.

## 1.0.0-Alpha1 (2026-12-06)

### New

- Windows: first public alpha.
- Windows: transcribes voice recordings locally with Whisper (GPU when available) or with a cloud provider (Groq, OpenAI and others).
- Windows: names each recording by date, time and a short title, keeps the transcript next to it, normalizes the volume and removes recordings without speech.
- Windows: English and German interface, light, dark and system theme, tray mode, start with Windows.
