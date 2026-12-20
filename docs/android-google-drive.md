# Android: Google Drive upload ("Sign in with Google")

Optional, one-way upload of the audio folder (recordings and transcripts) to a folder named `Jotter` in the user's Google Drive.

- **Sign-in:** Google Play services Authorization API. No client secret and no refresh token in the app; Play services keeps the grant.
- **Scope:** `drive.file` only (non-sensitive, no Google verification needed). The app sees only the folder and files it created itself.
- **Direction:** phone to Drive. Files deleted or renamed on the phone go to the Drive trash. Nothing is downloaded.
- **Code:** `android/core/.../DriveApi.kt`, `DriveSyncPlan.kt` (tested) and `android/app/.../cloud/`, UI in `ui/DriveSection.kt`.

The Windows app uses the full `drive` scope and a folder of its choice, so it can be pointed at the `Jotter` folder the phone creates.
The other way round does not work: with `drive.file` the phone cannot see files the Windows app created.

## One-time Google Cloud Console setup (per signing key)

1. Create or pick a project, then **APIs & Services > Library > Google Drive API > Enable**.
2. **OAuth consent screen** (Google Auth Platform): user type External, app name Jotter, add `.../auth/drive.file` as a scope. Leave it in *Testing* and add your Google account under **Test users** (a personal app needs no verification).
3. **Credentials > Create credentials > OAuth client ID > Android**: package name `app.jotter`, SHA-1 of the signing key. For the shared debug key (`signing/jotter-debug.keystore`) it is `8B:C2:26:1F:E2:D1:CB:70:83:5B:25:06:FC:BE:D1:7E:DB:57:AC:D6`.
4. Nothing goes into the app. Install, then Settings > Cloud upload: Google Drive > Sign in with Google.

A release build signed with another key needs its own Android OAuth client with that key's SHA-1 (the Play App Signing key if published there).
