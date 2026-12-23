# Release Notes

Notable changes to Jotter for Windows, Android and Wear OS. Newest first. German: [RELEASENOTES.de.md](RELEASENOTES.de.md).

Both files are built into the apps and shown under Settings > Release Notes. Keep them in step: same headings ("## Unreleased" or "## Version (date)") and the same number of entries.

Keep entries short: one line per change, saying what is new or fixed in plain words, without causes or internals. Sort them under "### New", "### Changed" and "### Fixed" (leave out empty ones) and start each with "Windows:", "Android:", "Watch:" or "Windows and Android:"; no start means all. The apps list their own platform first.

## Unreleased

### New

- Watch: recordings kept on the watch show their title and transcript; swipe up in the player to read it.
- Android: edited recordings can be sent back to the watch (Settings > Advanced, off by default).
- Windows and Android: the info window of a locally transcribed note also says whether the graphics card (GPU) or the processor (CPU) did it.

### Changed

- Watch: the recordings list is grouped by date (Today, Yesterday, ...), newest first.
- Android: the switch "Force the audio file type" is gone.

### Fixed

- Windows and Android: titles no longer come out all in lowercase.
- Windows: buttons clicked with the mouse no longer stay highlighted, for example the info button after opening from the tray.

## 1.1.4-Alpha1 (2026-12-22)

### New

- Windows: a Cancel button stops a model download or a local transcription.
- Windows and Android: star a recording to protect it from deleting, by hand or by clean-up; stars sync through Google Drive.
- Windows and Android: an info button shows file name, format, bitrate and more about a recording, including how it was transcribed and whether it is synced.
- Windows: notes transcribed locally because the online service was briefly away are transcribed again online by themselves. Edited notes stay as they are.
- Android: recordings left over while the cloud service was away are transcribed later by themselves.
- Watch: "Recordings" in the menu lists what is still on the watch, to play or delete it.
- Watch: the player has buttons for quieter and louder and shows the volume.
- Watch: with "Delete after sync" off, sent recordings can be deleted from the watch after 1, 7 or 30 days.
- Windows: "Local models" marks the models your settings use with "(In-Use)".

### Changed

- Windows and Android: the list shows a clock for waiting and a warning sign for failed recordings; finished ones have no icon.
- Windows: the graphics card is used through Vulkan, so CUDA no longer has to be installed, and the installer is smaller.
- Windows: the local AI runs as a program of its own, Jotter.LocalAI.exe; a problem with the graphics card no longer closes Jotter.
- Windows: on a GeForce GTX 970 or 980 "Automatic" now transcribes on the graphics card with Large v3 Turbo, and falls back to Small on the CPU.
- Windows: local models are unloaded after 5 minutes without work, and at once in the tray without background processing.
- Android: deleting, backups and replaced copies are faster in large folders.
- Windows and Android: the waveform of a recording is remembered, so opening it again is faster.
- Watch: the screen stays on only during a recording, no longer the whole time Jotter is open.
- Windows: unclear words in transcripts are marked with proper quotation marks, „word“ in German and “word” otherwise.

### Fixed

- Windows: a model download is tried again after a short server or network problem and goes on where it stopped.
- Windows and Android: a long recording on a slow connection now reaches Google Drive instead of being cut off after ten minutes and starting over at every sync.
- Windows: a download from Google Drive that stalls no longer holds up the sync.
- Android: the hourly background sync waits while a recording is being transcribed or edited.
- Android: a recording that was not saved because the app was closed is picked up at the next start.
- Windows: an audio folder that is suddenly empty no longer sends all notes to the Google Drive trash.
- Watch: a new recording or a phone that comes back no longer restarts a transfer that is running.
- Windows: after the graphics card hung once, further recordings go straight to the CPU instead of waiting for the card every time.
- Windows: "CPU only" transcribes without loading the graphics card.
- Windows: big models on the CPU get enough time for long recordings.
- Windows: closing Jotter during a local transcription no longer starts it again on the CPU.
- Windows: a model update also replaces a model that is loaded.
- Windows: a Google Drive request that is refused once no longer asks for a new sign-in right away.
- Windows: unplugging headphones during playback can no longer close Jotter.
- Android: two rare crashes when opening or playing a note are fixed.
- Windows: a single hang of the graphics card no longer switches the setting from "Automatic" to "CPU only".
- Windows: with the AI model on the processor, the graphics driver is no longer loaded.
- Windows: the local AI model now really corrects unclear words, also in long transcripts.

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
