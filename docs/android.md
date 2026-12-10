# Jotter for Android (prototype)

Native Kotlin app (Jetpack Compose) in [`android/`](../android). Mobile is cloud-only: recordings are sent to an OpenAI-compatible provider (Groq, OpenAI or a custom endpoint) for transcription and titles. Debug builds only, signed with the shared public debug key in [`signing/`](../signing).

## What it does

- You choose an audio folder (Storage Access Framework). While the app is open it transcribes recordings that have no proper name yet, writes `<name>.txt` next to them and renames them to `YYYY-MM-DD HHmmh (n) - Title.m4a` (the counter only appears from the second recording in a minute).
- New, not yet opened notes show a green dot. Open a note to play it, rename it, delete it, re-transcribe it or edit its transcript.
- Recordings without speech are deleted. With **Back up originals** (default on) they are copied to `Backup/` in the audio folder first.
- API keys are stored encrypted (Android Keystore). The key field stays empty and shows "Saved".
- English by default, German available (system language or Android's per-app language setting).
- Recordings from the Wear OS app arrive through the protocol in [wear-protocol.md](wear-protocol.md).

Not yet: loudness normalization, other providers than OpenAI-compatible ones, background processing (it only runs while the app is open).

## Install on a phone

1. Open the repository's **Actions** tab, the latest successful **Android** run on `main`, and download the artifact `Jotter-android-debug` (a zip with `app-debug.apk`).
2. Unzip it and copy `app-debug.apk` to the phone, or open the zip on the phone.
3. Open the APK on the phone and allow "Install unknown apps" for the app you opened it from.
4. In Jotter: choose the audio folder, open the settings, pick a provider (Groq is free), enter its API key and save it.

With `adb` over USB (developer mode on):

```
adb install -r app-debug.apk
```
