# Android: getting recordings to Google Drive / the PC

Two ways. The first needs nothing from Google's developer console and is the recommended default.

## Option 1 (default): a sync app on the phone

Jotter keeps its audio folder on the phone. A sync app copies that folder to Google Drive (or straight to the PC) in both directions.
Jotter cannot do this itself through Android's folder picker: Google Drive does not support picking a folder there (`ACTION_OPEN_DOCUMENT_TREE`).

1. In Jotter, Settings > Folder: pick a normal folder on the phone, e.g. `Documents/Jotter`.
2. Install a sync app, for example FolderSync or Autosync (Drive) or Syncthing (phone to PC, no cloud).
3. Create a sync pair: the Jotter folder on the phone and a Drive folder (or the PC), direction two-way, run on change or on a schedule.
4. On the PC, point Jotter at the same Drive folder through the Google Drive desktop client (or the Syncthing folder).

Two-way matters: Jotter on the phone renames recordings and adds transcripts, and the PC may do the same.

## Option 2 (optional): Sign in with Google inside Jotter

Optional, one-way upload of the audio folder (recordings and transcripts) to a folder named `Jotter` in the user's Google Drive.

- **Sign-in:** Google Play services Authorization API. No client secret and no refresh token in the app; Play services keeps the grant.
- **Scope:** `drive.file` only (non-sensitive, no Google verification needed). The app sees only the folder and files it created itself.
- **Direction:** phone to Drive. Files deleted or renamed on the phone go to the Drive trash. Nothing is downloaded.
- **Code:** `android/core/.../DriveApi.kt`, `DriveSyncPlan.kt` (tested) and `android/app/.../cloud/`, UI in `ui/DriveSection.kt`.

The Windows app signs in the same way (installed-app OAuth, `drive.file`) with a Desktop client of the same Google Cloud project and uses the same `Jotter` folder in My Drive, in both directions. `drive.file` only sees files that were created by clients of the same project, so keep the Android and the Desktop client in one project. Files that someone adds to the folder by hand are not visible to either app.

### One-time Google Cloud Console setup (per signing key, free)

No paid verification is needed: `drive.file` is a non-sensitive scope and the app stays in *Testing* with your own account as test user.

1. Create or pick a project, then **APIs & Services > Library > Google Drive API > Enable**.
2. **OAuth consent screen** (Google Auth Platform): user type External, app name Jotter, add `.../auth/drive.file` as a scope. Leave it in *Testing* and add your Google account under **Test users** (a personal app needs no verification).
3. **Credentials > Create credentials > OAuth client ID > Android**: package name `app.jotter`, SHA-1 of the signing key. For the shared debug key (`signing/jotter-debug.keystore`) it is `8B:C2:26:1F:E2:D1:CB:70:83:5B:25:06:FC:BE:D1:7E:DB:57:AC:D6`.
4. Nothing goes into the app. Install, then Settings > Cloud upload: Google Drive > Sign in with Google.

A release build signed with another key needs its own Android OAuth client with that key's SHA-1 (the Play App Signing key if published there).

### Desktop client (Windows app)

**Credentials > Create credentials > OAuth client ID > Desktop app.** The client ID is built into the Windows app (`GoogleClientConfig`); the secret goes into the git-ignored `google-client.json` in the repository root, which the build copies next to the exe and the installer ships.
