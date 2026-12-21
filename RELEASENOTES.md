# Release Notes

Notable changes to Jotter for Windows, Android and Wear OS. Newest first. German: [RELEASENOTES.de.md](RELEASENOTES.de.md).

Both files are built into the apps and shown under Settings > Release Notes. Keep them in step: same headings ("## Unreleased" or "## Version (date)") and the same number of entries.

## Unreleased

- Windows and Android: "Trim silence" now also cuts a recording that was stopped late, where the speech is less than a third of the whole.
- Android: the Play button of a note is now the same gold disc as the record button, with a ring that pulses during playback, and has a little more room around it.
- Android: on the recording screen, the dot and "Recording…" are centred together under the time.
- Windows and Android: in the release notes, the "Installed" badge is centred on the version number.

## 1.1.3-Alpha1 (2026-12-21)

- Windows and Android: the Play button on Windows and the record button on Android are gold discs with a ring that pulses during playback or recording. The status lights on Windows pulse in gold while they work, and the level bars of a recording on Android slide smoothly.
- Windows: animations pause while the window is hidden in the tray or minimized, so Jotter uses less CPU in the background.
- Windows: when Google Drive renames a note to the name of another recording on this PC, that recording is no longer held back from Drive until one of them is renamed by hand. As on Android, it goes up as a note of its own, gets the next counter ("(2)") and the renamed note then takes its new name.
- Windows and Android: finding thumps (De-click, and opening a note on Windows) is about ten times faster; the result is exactly the same. A 30-minute recording took over a second for this, now about a tenth.
- Windows: an untitled recording from the phone or the watch ("2026-12-11 1930 (2)") keeps its recording time and counter when it gets its title here. It used to take the time of the Google Drive upload, often a later minute, and then came back on the other devices as a second note.
- Windows: with "Auto-transcribe" off, Google Drive still syncs (at the start, every two minutes and with the refresh button), so new recordings from the phone show up. Before, Drive was only synced after a change made here.
- Windows: the search finds every word again in any order, ignores accents ("munze" finds "Münze"), also searches unsaved edits of the open transcript, and Ctrl+F jumps to it; Enter goes on to the results.
- Android: the search also takes every word on its own and ignores accents, like on Windows.
- Android: a file replaced on Google Drive by another one of the same name is no longer removed here first (same rule as on Windows). Old backups are cleaned up at most once an hour instead of on every refresh.
- Wear OS: when sending is stopped by the system, the remaining notes are no longer marked as failed.
- Windows and Android: syncing many notes is much faster. Android no longer writes its whole sync state once per file, also when nothing changed, and both apps save it in batches during a first sync and look up note IDs and names directly instead of searching the list again and again.
- Windows and Android: before a newer version from Google Drive replaces a local file that looks unchanged, its content is checked too, so an edit that kept the file's size and time is kept aside instead of being lost.
- Windows and Android: a local edit made while Google Drive downloads a newer version of the same note is no longer overwritten; the note waits for the next sync. Downloads are staged first, and leftovers from an interrupted download are cleaned up on Windows.
- Windows and Android: a change made while a note is being uploaded stays marked and goes up on the next sync.
- Windows and Android: on the first sync, a transcript waits with its recording when the recording is held back.
- Windows and Android: if the copy of a local version that loses against a newer one from Google Drive cannot be saved, only that note waits; the rest of the sync goes on, and the next sync tries again.
- Windows and Android: "Delete backups older than" now also clears old copies of replaced local versions (".replaced" on Windows, "Replaced" on Android) after the same period.
- Windows and Android: two recordings with the same name on Google Drive each keep their own transcript, whichever was created or transcribed first, also when their text or audio is identical.
- Windows and Android: when a recording cannot take its new name from Google Drive yet, its transcript waits with it instead of coming down early or staying behind.
- Windows and Android: if the copy of a local version that loses against a newer one from Google Drive cannot be saved, the local version is not overwritten. On Windows, earlier copies in ".replaced" are no longer overwritten either.
- Windows and Android: new setting "Keep originals in Google Drive too" (on by default; only with backups of originals and Google Drive). Switched off, originals stay on the device only. On Android the backup setting is now called "Keep originals in the Backup folder", and both settings say what they do.
- Windows and Android: an upload of an edited recording that is cut short (for example by a lost connection) no longer brings back the unedited original on the next sync; the edit is uploaded then.
- Windows and Android: the original kept on Google Drive belongs to one recording: another recording saved later under the same name gets its own kept original.
- Windows and Android: two different notes with the same name on Google Drive both arrive, each under its own name, instead of one being left out or mixed up with the other.
- Windows and Android: a transcript made for a recording whose rename is still waiting no longer stays behind as an extra text file.
- Android: the private copy of the previous audio is made before a file is replaced, so it is there even when the write fails because the storage is full.
- Wear OS: a note the phone confirmed while it was still being sent no longer goes back into the queue.
- Linux preview app: a stored Google sign-in is no longer dropped just because this app cannot read it.
- Windows and Android: with backups of originals on, the untouched original of an edited recording is now kept on Google Drive as a version of the file, and the other devices fetch it into their backup folder. Restore therefore also works on a device that did not make the edit (for example, a recording normalized on the phone can be restored on the computer).
- Windows and Android: every note now has a fixed ID on Google Drive, shared by the recording and its transcript. Devices pair the two by this ID instead of by the file name, so a transcript that is already on Drive follows its recording when another device renames it, and a note titled differently on two devices ends up under one name. Existing notes get their ID on the first sync; no file is renamed.
- Windows and Android: a copy made in Google Drive ("Make a copy") becomes a note of its own instead of being mixed up with the original.
- Windows and Android: a transcript renamed here together with its recording, while another device renamed the recording, is no longer uploaded a second time with the old one moved to the Drive trash.
- Windows: while the window is hidden in the tray with "Stay active" off, new recordings (from the folder or Google Drive) are still detected: they appear in the list and the tray dot lights up; only transcribing and audio processing wait until the window is opened.
- Windows: de-click, normalize and trim now run before the transcription, so the transcript is made from the final audio.
- Wear OS: the menu says why notes are still waiting (phone not reachable, phone not confirming, sending failed), opening the app tries to send right away, and swiping up now follows the finger and slides the menu in smoothly.
- Windows: a Google Drive sign-in that Google no longer accepts is no longer shown as "Signed in": the cloud icon turns red with "Sign-in expired", the stored token is dropped, and a one-time notice asks for a new sign-in.

- Android: recordings sent from the watch are processed in the background, also when the app is closed: saved, de-clicked/normalized/trimmed as set, transcribed and titled when the cloud service is on (waiting for a connection if offline), and synced to Google Drive.
- Android: an offline edit on the phone no longer overwrites a newer version on Drive (or rolls back its title) while a rename from another device cannot be applied yet; the note stays untouched until the rename works.
- Windows: when Drive renames a recording to a name another local recording already has, the rename waits instead of pairing the Drive file with the wrong recording.
- Windows and Android: a transcript created here while another device renames the recording follows it to the new name, so no transcript is left behind.
- Android: recordings from the watch are no longer processed twice (also not while the app is minimized), are still processed when the confirmation to the watch fails, and wait while something else is still writing them.
- Android: if an edit (de-click, normalize, trim) cannot be written and the old content cannot be put back, a private copy of the old audio is kept.
- Windows: a Google sign-in that cannot be read on this Windows account is shown as expired, so you can sign in again.
- Windows: updating keeps a google-client.json you put next to the program yourself.
- Android: a newer version on Drive is no longer moved to the Drive trash when a rename could not be settled (both devices gave the same title, a download failed after a rename, or the file could not be renamed here). Such a note is left alone until the rename works.
- Windows and Android: when both devices title a new recording differently, the transcript follows the recording to the Drive title instead of staying behind as a second transcript.
- Android: the note list shows the new title when a recording takes the title another device gave it.
- Android: if replacing a file fails and putting the old content back fails too, the private copy of it is kept instead of being deleted.
- Windows and Android: a note edited on one device while another gave it a title (or edited it too) is no longer lost: the newer version wins, the older one is kept, and an edit made before a rename is still uploaded.
- Windows and Android: a note renamed on one device while the other edits it stays one note.
- Windows and Android: a file that already exists on both sides with the same size but other content (such as a transcript with another time in it) is no longer taken for the same file.
- Windows and Android: a recording that another device only marked (normalized, already at the target loudness) is still backed up before the first real edit here.
- Android: if the storage refuses the temporary copy used while a file is replaced, a private copy is kept instead, so a failed write (such as an interrupted Drive download) can be undone.
- Windows and Android: "Trim silence" no longer cuts off a quiet last word, or a short word such as "Yes." before or after a pause.
- Windows and Android: de-click, normalize and trim give the same result in any order and on either device. The volume is measured on the spoken part, and while the original is in the Backup folder every step starts from it, so the audio is compressed only once.
- Windows and Android: the original can be restored on the device that keeps it, also after another device edited or renamed the recording.
- Android: text typed into a transcript survives renaming the note. Recordings are written safely, so an interrupted write no longer leaves a damaged file. New recordings are processed before they get their title, and Restore is only offered while the original exists.
- Android: opening a note and the Google Drive sync are faster. Error messages are translated, the settings say that Opus recordings are not processed, the restore arrow is grey, and the waveform no longer twitches during playback.
- Windows: "De-click" alone is applied to new recordings, an edit status set on another device arrives through Google Drive, and recordings with 16, 22.05 or 32 kHz can be edited. The status line shows activity during an edit you started, and the Unread filter no longer shows the open note.
- Windows and Android: "Yesterday" group in the note list, between Today and This week.
- Windows: a click on the folder symbol or the path in the status line opens the audio folder.
- Windows and Android: while a De-click, Normalize or Trim you started is running, a wave runs through the waveform.
- Windows and Android: a recording that gets its title is renamed on Drive instead of being uploaded as a new file; the other device follows the rename and no longer brings the old name back as a second note.
- Android: De-click, Normalize and Trim of new recordings are off by default (the phone is slow at it); you can still run them by hand from a note or switch them on in the settings.
- Wear OS: the menu scrolls, also with the crown or bezel.
- Wear OS: "waiting to send / Send now" moved from Settings to the main menu, swiping right goes back one screen instead of leaving the app, and swiping up on the main screen reliably opens the menu.
- Android: "Mic preset" setting (Voice notes, Meetings and lectures, Music and raw sound) picks the microphone and its processing.
- Android: "Sound quality" setting (High: 48 kHz, 160 kbps; Medium: 44.1 kHz, 128 kbps; Low: 32 kHz, 64 kbps) sets sample rate and bitrate, and both can also be adjusted on their own; the free-space estimate follows the bitrate.
- New defaults for new installations. Windows: trim silence on, Groq as the preselected online service, alpha versions off in the update check. Android: cloud service off, audio folder hidden from media apps.
- Windows and Android: About page with version, license, links and credits, and these release notes as a settings page of their own.
- Android: audio processing like on Windows. New recordings are de-clicked, normalized and trimmed (Settings > Processing, each step can be switched off). The note view shows the state on its own line below the date; a step not done yet can be tapped, and Restore brings back the original from the Backup folder. The state is shared with the Windows app through Google Drive.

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
