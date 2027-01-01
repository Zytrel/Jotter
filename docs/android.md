English | [Deutsch](android.de.md)

# Jotter for Android (alpha)

Native Kotlin app (Jetpack Compose) in [`android/`](../android). Recordings are transcribed on the phone (see below) or sent to an online provider for transcription and titles, chosen separately (Groq, Google Gemini, OpenAI, Anthropic for titles only, AssemblyAI and Deepgram for transcription only, or a custom OpenAI-compatible endpoint). Debug builds only, signed with the shared public debug key in [`signing/`](../signing).

## What it does

| Notes | One note | More menu | Recording |
| --- | --- | --- | --- |
| ![List of notes](screenshots/android-list.png) | ![Note with transcript and player](screenshots/android-note.png) | ![More menu of a note](screenshots/android-menu.png) | ![Recording screen](screenshots/android-record.png) |

The screenshots show made-up demo notes in the **Modern** style. The app starts in the **Classic** style; the choice is under Settings > UI / Theme > Style. Both have the same functions unless noted, and both come in dark and light.

### List

- Notes grouped by date (Today, Yesterday, ...) with title, time and duration, a search field, filters for unread and starred notes and the sort order. Modern shows cards with the start of the transcript and also filters long recordings; Classic shows compact rows with date and size.
- Swipe a note to the left to delete it (with the same question as the delete button; starred ones are protected), to the right to set or remove its star. After every deletion, **Undo** brings the note back for a few seconds. Pull the list down to refresh it. New, not yet opened notes show a dot.
- **Record** opens the recording screen (discard, pause, save). Recording continues with the screen off, and a notification shows it and can stop it.

### Note

- The transcript can be edited in place; a tap on the title renames the note.
- The player has a waveform colored by loudness (play, 5 seconds back and forward, speed). Longer pauses in speech (1.5 s or more) have a soft golden background; "Skip silence during playback" (Settings > UI / Theme, off by default) jumps over them without changing the recording.
- While a recording plays, the passage being heard is marked in the transcript. The mark is exact for transcripts made on the phone; otherwise the place is estimated.
- Star, re-transcribe, share (title and transcript as text, the audio file, or both; the app of the last share stands on top), info and delete are at the top. Modern keeps the star there and puts the rest under **More**.
- For `.m4a` recordings: **Remove noise** (steady hiss, hum or fans), **De-click** (short, dull thumps such as the record button), **Trim silence** and **Normalize volume**. With the original kept, **Restore original recording** takes the changes back. Each step can also run by itself for new recordings (Settings, Processing): only while the app is on screen, a recording it has begun is finished. What a cloud service transcribed in the background is edited when the app is opened and keeps its transcript.

### Storage and files

- Recordings are kept in the app's own storage, which other apps and a computer can reach through Android's file picker under "Jotter". An own folder can be chosen instead (Settings, Storage), and the recordings of a folder can be moved into the app.
- Add audio files at the top of the list (Classic: in its menu), or share them to Jotter from another app. The originals stay where they are.
- Recordings are always AAC `.m4a`, in stereo when the microphone delivers it; the sound quality is chosen under Settings > Tuning (Medium: 44.1 kHz, 128 kbit/s).
- It transcribes recordings that have no proper name yet: with a cloud service right away, also in the background (from the watch, a widget or Drive; Android may delay it to save power), on the phone only while the app is on screen (one that has begun is finished). It writes `<name>.txt` next to them and renames them to `YYYY-MM-DD HHmm (n) - Title.m4a` (the counter only appears from the second recording in a minute).
- Recordings without speech are deleted. With **Back up originals** (default on) they are copied to `Backup/` first.

### Other

- Dark or light ("Theme" under Settings > UI / Theme; a new installation follows the system). "Custom" there is a theme in your own colors, one for what you tap, one for what only shows something and one for the background; text and cards adapt to it. On tablets and a phone held sideways the list stays on the left and the note stands beside it.
- Optional Google Drive sync, see [android-google-drive.md](android-google-drive.md).
- API keys are stored encrypted (Android Keystore). The key field stays empty and shows "Saved".
- English by default, German available (system language or Android's per-app language setting).
- Recordings from the Wear OS app arrive through the protocol in [wear-protocol.md](wear-protocol.md).

## On the phone

- **Transcribe on this phone** (Settings, Transcription; 64-bit phones): NVIDIA Parakeet v3 through sherpa-onnx. No audio is sent anywhere. With "Use Cloud for Titles" only the text goes to the title provider; with "Use Cloud for long recordings (>2m) only" the audio of recordings of 2 minutes or more goes to the transcription provider. Both are off by default. With "Cloud only" all audio goes to the provider; "Use Cloud for Titles" is there too. The page asks for the API key of every provider these settings need. The model (about 670 MB) is downloaded on request from a fixed revision on Hugging Face and checked by SHA-256. When the app leaves the screen, the recording being transcribed is finished in the background; the others wait until the app is opened again.
- **Live preview while recording** (only with "On the phone"; needs the speech model, or Android 13 with on-device speech recognition): Android writes along, Parakeet checks each phrase and differences are marked. Where Android hears nothing, usually for lack of its language pack, Parakeet writes alone. Its language is chosen below the switch (otherwise it is that of the phone); when the language pack is missing, Jotter offers there and while recording to have Android load it. The preview is not saved; the transcript is made from the recording afterwards. It reads along in the file the recorder writes (some phones give a second microphone stream only silence): such a recording is made as an ADTS stream and put into an `.m4a` when it ends, without encoding it again.

Not yet: titles from a model on the phone (without "Use Cloud for Titles" a simple rule makes them).

## Updates

Settings > Updates has the same choices as Jotter for Windows: check once a day (or with "Check now"), release channel, popup, and "Install updates automatically". The app reads the public release list of `Zytrel/Jotter` on GitHub and only takes a release that holds a phone APK of exactly that version, named `Jotter-Android-<Version>.apk`. The Windows installer in the same release is ignored; a watch APK goes to the watch, see [wear-protocol.md](wear-protocol.md#updating-the-watch-app). Size and SHA-256 are checked against GitHub before anything is installed.

What Android does differently from Windows:

- Jotter once needs the permission "Install unknown apps". The page says so and opens the right settings page.
- From Android 12 on, Android normally lets Jotter update itself without asking; it can still ask, and then the version is offered instead. Up to Android 11 it asks every time.
- Automatic updates are installed only while Jotter is closed and nothing is running (no recording, no transcription, no sync), and only over a connection that is not metered. Android ends the app for the update and does not open it again.
- The new APK must be signed with the same key as the installed one and have a higher `versionCode`. Otherwise Android refuses it and the installed version stays.
- Debug builds only report a new version.

Google Play does not allow an app to update itself in another way. A build for Play leaves the function out with `-Pjotter.selfUpdate=false`: no page, no check, no install permission.

## Moving from app.jotter

Up to 1.3.0-Alpha2 the package name of the phone and the watch app was `app.jotter`, now it is `pjisoft.zytrel.jotter`. For Android that is another app: it is installed next to the old one, the old one cannot update to it, and settings, API keys, widgets, the tile and the permissions have to be set up again. Phone and watch only find each other when both are old or both are new.

1. Let the old watch app send everything to the old phone app ("waiting to send" is gone), and open the old phone app until nothing is being processed.
2. With Google Drive: sync once more in the old app and check that the newest recordings are in the folder `Jotter` on Drive. Then sign out of Drive in the old app, so that two apps do not work on the same folder.
3. Install the new app on phone and watch. With Google Drive, sign in; the recordings come from there. Without it, use Settings > Storage > **Move recordings from a folder here** and pick the old "Jotter" in Android's file picker. A folder of your own is simply chosen again.
4. Remove the old apps only when all recordings are in the new one. Uninstalling deletes the old app's storage, with `Backup` and "Recently deleted", which are not on Drive.

## Build and install

There are no ready-made APKs in this repository; build the app from source. You need JDK 17 and the Android SDK (platform 36), for example from Android Studio.

1. In the folder `android`, run `./gradlew :app:assembleDebug` (on Windows `.\gradlew.bat :app:assembleDebug`). The watch app is built the same way in the folder `wear`.
2. The APK is then in `app/build/outputs/apk/debug/app-debug.apk`. Install it with `adb` as shown below, or copy it to the phone.
3. If you open the copied APK on the phone, allow "Install unknown apps" for the app you opened it from.
4. On the first start choose how to transcribe: on the phone (the model is downloaded), with a cloud service only (then pick a provider in the settings, Groq is free, and enter its API key) or not at all.

With `adb` over USB (developer mode on):

```
adb install -r app/build/outputs/apk/debug/app-debug.apk
```
