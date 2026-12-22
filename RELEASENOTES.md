# Release Notes

Notable changes to Jotter for Windows, Android and Wear OS. Newest first. German: [RELEASENOTES.de.md](RELEASENOTES.de.md).

Both files are built into the apps and shown under Settings > Release Notes. Keep them in step: same headings ("## Unreleased" or "## Version (date)") and the same number of entries.

Keep entries short: one line per change, saying what is new or fixed in plain words, without causes or internals. From 1.1.3-Alpha3 on, sort them under "### New", "### Changed" and "### Fixed" (leave out empty ones) and start each with "Windows:", "Android:", "Watch:" or "Windows and Android:"; no start means all. The apps list their own platform first.

## 1.1.4-Alpha1 (2026-12-22)

### New

- Windows and Android: star a recording to protect it from deleting, by hand or by clean-up; stars sync through Google Drive.
- Windows and Android: an info button shows file name, format, bitrate and more about a recording, including how it was transcribed and whether it is synced.
- Windows: notes transcribed locally because the online service was briefly away are transcribed again online by themselves. Edited notes stay as they are.
- Android: recordings left over while the cloud service was away are transcribed later by themselves.
- Watch: "Recordings" in the menu lists what is still on the watch, to play or delete it.
- Watch: with "Delete after sync" off, sent recordings can be deleted from the watch after 1, 7 or 30 days.

## 1.1.3-Alpha3 (2026-12-22)

### Changed

- Windows: dropdown lists unfold and fold back softly.

### Fixed

- Windows and Android: a file that is in use no longer stops Google Drive sync; it follows on the next sync.
- Windows and Android: a recording that arrives a second time no longer shows up as a duplicate note.

## 1.1.3-Alpha2 (2026-12-21)

- Windows: choose the release channel (Release, Beta or Alpha) instead of the alpha switch.
- Windows: no more crash after answering the Google Drive sign-in notice.
- Windows: switches slide softly instead of jumping.
- Watch: the tile looks like the app: same background, button and lettering.
- Watch: starting from the tile shows no splash icon and fades in softly.
- Watch: a running recording shows the Jotter feather on the watch face instead of a second microphone.
- Watch: the menu is centred and appears complete at once.
- Watch: switching on auto sync sends waiting recordings right away.
- Watch: no more false "Same app version?" warning while sending.
- Windows and Android: "Trim silence" also cuts a recording that was stopped late.
- Android: the note's Play button is a gold disc like the record button.
- Android: "Recording…" is centred under the time.
- Windows and Android: the "Installed" badge in the release notes is aligned.
- Android: the note list shows “Working …” while loading instead of wrongly reporting an empty folder.
- Windows and Android: recordings with only background noise are no longer kept as "Thank you".
- Windows and Android: Google Drive sync keeps edits made while a file is being downloaded or was deleted on Drive.

## 1.1.3-Alpha1 (2026-12-21)

- Android: recordings from the watch are processed in the background, even when the app is closed.
- Android: De-click, Normalize, Trim and Restore as on Windows (off by default).
- Android: new "Mic preset" and "Sound quality" settings.
- Windows and Android: originals can also be kept on Google Drive and restored on other devices.
- Windows and Android: "Yesterday" group in the note list, About page and release notes.
- Windows and Android: new animations for buttons, status and audio editing.
- Windows: a click on the folder symbol or path opens the audio folder.
- Windows: new recordings are detected while Jotter is in the tray, and Google Drive syncs without "Auto-transcribe".
- Windows: an expired Google sign-in is now shown.
- Windows and Android: the search finds words in any order and ignores accents.
- Windows and Android: faster syncing and De-click; less CPU use in the background on Windows.
- Windows and Android: many sync fixes, so that renaming or editing on two devices no longer loses or duplicates notes.
- Windows and Android: "Trim silence" no longer cuts off quiet or short words.
- Wear OS: the menu scrolls, opens reliably and says why notes are still waiting; swiping right goes back.

## 1.1.2-Alpha1 (2026-12-21)

- New look on all platforms: graphite and gold, Newsreader typeface for titles and transcripts.
- Windows: notes grouped by Today, This week, This month, This year and Older; title editable above the transcript.
- Windows: player with waveform coloured by loudness, ±5 seconds and playback speed.
- Windows: settings open as a sheet on the right side of the window; switches instead of check boxes.
- Windows: "Trim silence" option next to "Normalize volume".
- Android: one list with a gold record button, its own recording screen and a note screen with waveform player.
- Android: Transcription Cloud Service page with a main switch and model lists from the provider.
- New file name format without "h": "2026-12-05 1404 - Title". Older names are still read.
- Audio actions stay visible; originals can be restored locally; edit status syncs through Google Drive.

## 1.0.1-Alpha1 (2026-12-20)

- Google Drive sync on Windows and Android with "Sign in with Google", in both directions.
- Read and unread dots sync between devices through Google Drive.
- Windows: cloud icon (pulses while syncing, red when sync fails) and a refresh button.
- Windows: files deleted on Drive go to the Recycle Bin here when unchanged.
- Windows: themed delete question and close question, both with "Don't ask again".
- Windows: search box above the note list.
- Android: redesigned list, player and settings; pull-to-refresh.
- Android: calls and notifications fully muted while recording (optional).
- Wear OS: redesigned app and tile.
- New feather app icon.

## 1.0.0-Alpha3 (2026-12-11)

- Windows: edit a title directly in the list.
- Windows: daily update check with its own Updates settings page, alpha or stable channel, optional automatic updates.
- Windows: less flicker when the main window opens.
- Fixes for Google Drive folders that sync files in while Jotter runs.
- Updated default OpenAI models.

## 1.0.0-Alpha2 (2026-12-08)

- Android app and Wear OS app (record on the watch, send to the phone).
- Windows: model manager, status lights for CPU, GPU and cloud, unread dots in the list.
- Windows: optional backup of originals with an automatic clean-up period.
- Windows: deleted notes go to the Recycle Bin.
- Re-transcribe also updates the title.
- Groq transcripts keep their capital letters.

## 1.0.0-Alpha1 (2026-12-06)

- First public alpha for Windows.
- Transcribes voice recordings locally with Whisper (GPU when available) or with a cloud provider (Groq, OpenAI and others).
- Names each recording by date, time and a short title, keeps the transcript next to it, normalizes the volume and removes recordings without speech.
- English and German interface, light, dark and system theme, tray mode, start with Windows.
