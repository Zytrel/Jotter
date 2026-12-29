English | [Deutsch](android.de.md)

# Jotter for Android (alpha)

Native Kotlin app (Jetpack Compose) in [`android/`](../android). Mobile is cloud-only: recordings are sent to an online provider for transcription and titles, chosen separately (Groq, Google Gemini, OpenAI, Anthropic for titles only, AssemblyAI and Deepgram for transcription only, or a custom OpenAI-compatible endpoint). Debug builds only, signed with the shared public debug key in [`signing/`](../signing).

## What it does

- Dark or light ("Theme" under Settings > Advanced and troubleshooting; a new installation follows the system). On tablets and a phone held sideways the list stays on the left and the note stands beside it. One list of notes grouped by date (Today, This week, ...) with title, date, duration and size, and search. A swipe to the left deletes a recording (with the same question as the delete button; starred ones are protected), a swipe to the right sets or removes its star. A gold record button opens the recording screen (pause, discard, save); recording continues with the screen off and a notification shows it and can stop it. Recordings are always AAC `.m4a`, in stereo when the microphone delivers it; the sound quality is chosen under Settings > Tuning (Medium: 44.1 kHz, 128 kbit/s).
- The note screen has the transcript and a player with a waveform colored by loudness (play, 5 seconds back and forward, speed); share (title and transcript as text, for example to Google Keep, the audio file, or both; the app of the last share stands on top) and delete are at the top; a tap on the title renames the note.
- Optional Google Drive sync, see [android-google-drive.md](android-google-drive.md).
- You choose an audio folder (Storage Access Framework). While the app is open it transcribes recordings that have no proper name yet, writes `<name>.txt` next to them and renames them to `YYYY-MM-DD HHmm (n) - Title.m4a` (the counter only appears from the second recording in a minute).
- New, not yet opened notes show a green dot. Open the transcript of a note to edit or re-transcribe it.
- Recordings without speech are deleted. With **Back up originals** (default on) they are copied to `Backup/` in the audio folder first.
- API keys are stored encrypted (Android Keystore). The key field stays empty and shows "Saved".
- English by default, German available (system language or Android's per-app language setting).
- Recordings from the Wear OS app arrive through the protocol in [wear-protocol.md](wear-protocol.md).

Not yet: local transcription.

## Build and install

There are no ready-made APKs in this repository; build the app from source. You need JDK 17 and the Android SDK (platform 36), for example from Android Studio.

1. In the folder `android`, run `./gradlew :app:assembleDebug` (on Windows `.\gradlew.bat :app:assembleDebug`). The watch app is built the same way in the folder `wear`.
2. The APK is then in `app/build/outputs/apk/debug/app-debug.apk`. Install it with `adb` as shown below, or copy it to the phone.
3. If you open the copied APK on the phone, allow "Install unknown apps" for the app you opened it from.
4. In Jotter: choose the audio folder, open the settings, pick a provider (Groq is free), enter its API key and save it.

With `adb` over USB (developer mode on):

```
adb install -r app/build/outputs/apk/debug/app-debug.apk
```
