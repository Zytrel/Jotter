English | [Deutsch](wear-protocol.de.md)

# Wear OS to phone hand-off protocol (version 1)

The watch app (Pixel Watch 1, Wear OS 3.5, API 30+) only **records** and **delivers**. It never transcribes. The phone app ([android/](../android)) receives the recording, stores it in the user's audio folder and processes it like any other note.

Transport: the Wearable Data Layer (Google Play services, `com.google.android.gms:play-services-wearable`). Large payloads use `ChannelClient` (a stream), small control messages use `MessageClient`, and the look is one data item (`DataClient`).

Both apps must use the same **application id** (`pjisoft.zytrel.jotter` on the phone, `pjisoft.zytrel.jotter` on the watch) and be signed with the same key (the debug key is fine for the prototype), otherwise the Data Layer does not route between them.

## Identifiers

| Name | Value |
|---|---|
| Phone capability (declared by the phone app in `res/values/wear.xml`) | `jotter_phone_receiver` |
| Watch capability (declared by the watch app in `res/values/wear.xml`) | `jotter_watch_copies` |
| Channel path (watch to phone) | `/jotter/recording/v1` |
| Ack message path (phone to watch) | `/jotter/ack/v1` |
| Status message path (watch to phone, optional) | `/jotter/ping/v1` |

## Recording format

- Container MPEG-4 audio, extension `m4a`, MIME `audio/mp4`; AAC-LC, mono, 16 kHz, 64 kbit/s (`MediaRecorder.OutputFormat.MPEG_4`, `AudioEncoder.AAC`, sampling rate 16000, channels 1, bit rate 64000). Roughly 0.5 MB per minute.
- Speech-only. No loudness normalization on the watch (the phone side decides).

## Delivery

1. The watch keeps every finished recording in its app-private storage together with a small sidecar (`<id>.json`) holding the header below, until the phone has acknowledged it.
2. To deliver, the watch looks up nodes with `CapabilityClient.getCapability("jotter_phone_receiver", FILTER_REACHABLE)` and picks the nearby node (the first one is fine; there is normally exactly one).
3. It opens `ChannelClient.openChannel(nodeId, "/jotter/recording/v1")` and writes to the channel's output stream:
   1. One UTF-8 JSON line (the header), terminated by `\n`.
   2. Exactly `size` bytes of the audio file.
4. It closes the output stream and the channel.
5. The phone answers with a `MessageClient` message to the watch node on `/jotter/ack/v1`, payload = the recording `id` as UTF-8, **after** the file is durably stored on the phone. The watch deletes the recording and its sidecar only after receiving this ack.
6. No ack within 60 s, or no reachable phone: keep the file and retry later (when the phone connects, when the app starts, or from a periodic `WorkManager` job, at most every 15 minutes). Sending the same recording twice is safe: the phone ignores ids it has already stored and just acks again. A pass that is sending is not restarted for a new recording or a phone that reconnects: it finishes the transfer and then sends what arrived meanwhile.

### Header (one JSON line)

```json
{"v":1,"id":"3f2b7c0e-6c1f-4f2e-9a43-1f0f7d3b5a10","startedAt":"2026-12-07T06:15:30+01:00","durationMs":48210,"ext":"m4a","size":412345,"source":"wear","keeps":true}
```

| Field | Type | Meaning |
|---|---|---|
| `v` | int | Protocol version, currently `1`. The phone rejects other versions (it closes the channel without an ack). |
| `id` | string | Random UUID per recording, the idempotency key. |
| `startedAt` | string | Recording start, ISO-8601 with the watch's UTC offset. The phone derives the file name from it. |
| `durationMs` | int | Length in milliseconds (informational). |
| `ext` | string | File extension without dot. Version 1: `m4a`. |
| `size` | int | Byte length of the audio that follows the header line. |
| `source` | string | Always `wear`. |
| `keeps` | bool | Optional. `false`: the watch deletes the recording once it is confirmed ("Delete after sync"), so the phone sends nothing back for it. Missing (older watch app) counts as `true`. |

## What the phone does

1. `JotterWearListenerService` (a `WearableListenerService`) receives `onChannelOpened`, reads the header line, then `size` bytes.
2. It checks the id against its list of received ids (kept for 30 days).
3. It saves the audio as `YYYY-MM-DD HHmmh.m4a` (local time of `startedAt`, with ` (2)` etc. if that minute is taken) into the **audio folder** that the user chose in the app. That is a placeholder name; the normal pipeline (transcribe, title, rename to `YYYY-MM-DD HHmmh (n) - Title.m4a`) renames it later. If no folder is chosen yet, or it is not writable, the file goes to the app's private `inbox/` and is moved into the folder as soon as one is available. Either place counts as durably stored. In the folder the file is written under a temporary name (`<name>.<start of its SHA-256>.part`), read back and only then given its name, so a write that is cut off leaves no recording behind; a recording the folder already holds with the same content (the app ended before it could note the id, and the watch sent it again) is not stored a second time.
4. Sends the ack. Processing (editing, transcription, titles, renaming, Drive sync) runs in the background right after the file is stored, via a WorkManager job (`WearProcessWorker`), also when the app is closed; while the app is open its view model does it; the green "new note" dot appears for the recording like for any other new note.

## Watch settings that affect delivery

- **Auto sync to phone** (default on). Off: finished notes stay queued on the watch and are only sent when the user taps "Send now" in the watch menu under "Recordings". Switching it on sends the queued notes right away. The wire protocol does not change.
- **Delete after sync** (default on). Off: after the phone's ack the watch removes the note from its queue but keeps the audio file. The ack rules above are unchanged.
- **Delete on watch** (never, or after 1, 7 or 30 days; default never; only shown while "Delete after sync" is off). Removes a kept recording that many days after the phone's ack. Recordings the phone has not acknowledged are never removed automatically.

- **Full sync** (default off; directly under "Delete after sync", greyed out while that is on). The watch lists every recording of the phone app, see "Full sync" below.

The menu entry "Recordings" (only there while recordings are on the watch) lists the queued and the kept recordings to play or delete them. Deleting a queued one asks first, because it exists nowhere else; a recording that is just being sent cannot be deleted. The phone is told about a deletion only with "Full sync".

## Edited recordings back to the watch

There is no switch for this on the phone: whether a watch keeps recordings is the watch's own setting. The phone replaces the copy the watch kept (**Delete after sync** off) when the phone's file of that recording no longer has the content the watch holds, whether it was edited on the phone or elsewhere and arrived through Drive.

The phone remembers each recording's `id`, watch node, audio folder, file name (following renames) and the SHA-256 of the audio on the watch. It sends audio only when the watch requests it.

The link follows the folder where the recording was saved, including recordings moved out of the inbox. Choosing another folder pauses updates for the original folder, even when both contain a file of the same name. For older links without a folder, the phone first checks that the audio matches the last known phone or watch copy. If neither matches, it skips the update.

Everything in this section and the next goes only to a watch that is in reach and declares the capability `jotter_watch_copies` (`CapabilityClient.getCapability("jotter_watch_copies", FILTER_REACHABLE)`). An older watch app does not answer these messages, and a watch out of reach cannot: without the check the phone would read and send everything again each time it looks. The phone also remembers what it worked out for a file (the audio's SHA-256, the text's payload) with the file's size and time, so a look reads only files that changed.

The phone gets in touch with the watch only for a real difference. It looks after a title, transcript or audio changed on the phone (a watch recording was processed, an edit in the app, a Drive sync that brought a recording, name or transcript), and when the watch asks with `check`; not at the start of the app, on a refresh of the list or after a Drive sync without such a change. A look first compares one listing of the audio folder with what the watches confirmed. While that shows no difference, it ends there: no search for the watch, no message.

| Path | Direction | Kind | Payload |
|---|---|---|---|
| `/jotter/offer/v1` | phone to watch | message | `id` |
| `/jotter/want/v1` | watch to phone | message | `id`: the kept copy is there, send it |
| `/jotter/gone/v1` | watch to phone | message | `id`: nothing to replace; the phone forgets it |
| `/jotter/replace/v1` | phone to watch | channel | one JSON line `{"v":1,"id":…,"size":…,"sha256":…,"durationMs":…}` and `\n`, then `size` bytes |
| `/jotter/replaced/v1` | watch to phone | message | `id sha256` |
| `/jotter/check/v1` | watch to phone | message | empty: look for changes now |
| `/jotter/delete/v1` | phone to watch | message | `id`: the recording was deleted, remove the kept copy |

The watch does not answer an offer while the recording is still queued or open in the player; the phone offers it again at its next look (see above). The watch asks when its app is opened (at most once a minute, and only while it keeps a sent recording). The phone then looks as after a change of its own and sends only what differs, titles and transcripts included; an older phone app ignores the message. The new audio is written beside the old file and renamed over it only when size and SHA-256 match and the recording is still kept, so a broken transfer leaves the old one and a deleted recording does not come back. A `durationMs` of 0 (the phone could not read the length) leaves the length the watch knows. Recordings received before the phone app had this are not known to it and are not replaced.

## Deleted recordings

When a recording is deleted in the phone app, by a person or because no speech was found in it, or on another device and the Drive sync removes it on the phone, the copy the watch kept goes too. The phone keeps the recording's entry marked as deleted and sends `delete` at its next look, which follows the deletion at once; a watch out of reach is told at a later look, at the latest when its app is opened (`check`). The watch removes the copy and answers `gone`, also when it does not have the recording any more; the phone then forgets the entry. A recording that is open in the player goes when the player closes. A recording the watch has not handed over yet is never removed this way: the watch does not answer and the phone says it again later.

Only such a deletion counts. A file that is missing for another reason (an unreadable or changed folder, a file removed outside Jotter, a duplicate the sync cleared away) leaves the watch's copy alone. If the recording comes back from "Recently deleted" before the watch was told, nothing is deleted. The same holds when a file of its name is in the folder again without the phone app having brought it back (another device did, through Drive): the watch's entry goes on when that file is what the watch has, which is so for a recording it lists without audio (full sync) and for one whose audio it holds when the file is the same audio; otherwise the phone forgets the link and sends nothing more for it. A deletion no watch confirmed within 30 days (an older watch app does not know the message) is given up.

## Full sync

A switch in the watch settings, off by default, only available while "Delete after sync" is off. With it the watch mirrors the phone app's list: every recording of the audio folder, also those made on the phone or brought by Drive, with title and transcript. Audio is not copied ahead. The watch fetches it when a recording is played.

| Path | Direction | Kind | Payload |
|---|---|---|---|
| `/jotter/mirror/v1` | watch to phone | message | `1` or `0`: the option is on or off |
| `/jotter/mirrored/v1` | phone to watch | message | the same `1` or `0` |
| `/jotter/fetch/v1` | watch to phone | message | `id`: send this recording's audio now |
| `/jotter/dropped/v1` | watch to phone | message | `id`, in answer to an offer: listed here, but without audio |
| `/jotter/erase/v1` | watch to phone | message | `{"v":1,"id":…,"startedAt":…}`: the user deleted this recording on the watch |
| `/jotter/erased/v1` | phone to watch | message | `id`: taken note of |

**Switching on.** The watch says `mirror` `1` until the phone answers (after the change, when the watch app is opened, when the phone comes into reach). From then on each look of the phone (see "Edited recordings back to the watch": only after a real change, or when the watch asks with `check`) also enters every audio file of the folder that this watch does not list yet, newest first, under a new id, and sends its text message with two more fields, `startedAt` and `durationMs`. A watch with the option on lists a recording it does not have from such a message, without audio; a text message without these fields for an unknown recording is still answered `gone`. A `mirror` `1` that comes again makes the phone send every title and transcript anew, so a watch whose app was installed anew gets its list back.

Recordings are only ever added this way. Nothing is concluded from a recording that is missing on either side: an empty watch, an unreadable or changed audio folder or a new installation never deletes anything. Deletions travel only as the explicit messages `delete` (phone to watch) and `erase` (watch to phone).

**Audio.** For a recording the watch lists without audio the phone offers nothing. When the user plays it, the watch sends `fetch` and the phone sends the audio over `/jotter/replace/v1`, whatever "Send edited audio back to the watch" says; the watch confirms with `replaced` as usual. A watch that gets an offer for a recording whose audio it does not hold answers `dropped`, and the phone stops offering.

**Delete on watch** (after 1, 7 or 30 days) stays available. With full sync it clears away only the audio; the recording stays in the list and its audio comes back when it is played. The time counts from the phone's ack, or from when the audio was last fetched or the recording last opened. This is housekeeping and is never told to the phone. Recordings the phone has not acknowledged are never touched.

**Deleting on the watch.** Only a deletion by hand in the watch's list is passed on, after a question that says so. The watch notes it (`<id>.gone`) and says `erase` until the phone answers `erased`, at most for 30 days. A request the phone cannot carry out yet (the recording still waits in its inbox, the audio folder is not usable) is noted there and not answered; the note counts for a day, after that only a request the watch says again is carried out, so that one the watch has given up or forgotten never deletes later. Until then it answers neither an offer nor a text for that id with `gone`, so the phone does not lose track of the file. The phone deletes the one file it has linked to that id, the way a deletion by hand in the app goes: into "Recently deleted" unless that is switched off, and from there through Drive to the other devices. It keeps the file, and still answers `erased`, when the recording is starred, when it belongs to another audio folder or was never matched to a file, or when the file's name carries another time than `startedAt`. The watch offers no deletion for a starred recording in the first place; this covers a star the watch has not heard of yet. A starred recording that was kept is listed on the watch again at the next look. While the recording still waits in the phone's inbox or the folder cannot be read, the phone does not answer and the watch asks again.

**Switching off.** The watch asks first, because the recordings leave the watch with it: the X (or swiping the question away) changes nothing, the bin switches full sync off and removes them. The phone app keeps everything, and recordings that were not sent yet stay. The watch says `mirror` `0`, and the phone forgets what it listed there without audio. Switching "Delete after sync" on ends full sync the same way, after the same question; cancelling leaves both switches as they were.

## Titles and transcripts

For every recording the watch still keeps, the phone sends the title and transcript, whether or not audio goes back. They are small, so they go as a message without an offer first. A watch without the recording answers `gone`.

| Path | Direction | Kind | Payload |
|---|---|---|---|
| `/jotter/text/v1` | phone to watch | message | `{"v":1,"id":…,"title":…,"text":…}`; both may be empty, `text` is cut at 30000 characters. For a watch with full sync also `"startedAt"` (ISO-8601 with offset) and `"durationMs"`. `"star":true` for a starred recording (left out otherwise): the watch shows the star and offers no deletion for it |
| `/jotter/texted/v1` | watch to phone | message | `id sha256` of the payload as received; the phone sends again when its payload changes |
| `/jotter/texts/v1` | phone to watch | message | `{"v":1,"items":[…]}`; each item is one `text` payload as a JSON string, exactly as it would go out alone |
| `/jotter/textsdone/v1` | watch to phone | message | one line per item: `id sha256` (of the item's bytes) for one the watch took, the `id` alone for a recording it does not have (as `gone`) |

**Several at once.** When the phone has more than one title or transcript for a watch, for example the first listing of a full sync, they travel together in `texts` messages instead of one message and one answer per recording. Only a watch app that declares the capability `jotter_watch_text_batch` gets them; any other gets single `text` messages as before, and a watch app that knows `texts` still takes single ones from an older phone app. A batch holds at most 60 KB and 300 items, so that it and its answer stay well under the limit of a message; a payload that is too large for that goes alone. Each batch is answered on its own. Whatever is not answered, because a message was lost, the connection broke or an item could not be read, is simply still due and goes out again at the next look; taking an item twice changes nothing.

## Updating the watch app

The phone app finds new versions on GitHub ([android.md](android.md#updates)). A release may also hold the watch app, `Jotter-Wear-<Version>.apk`. The phone downloads it, checks size and SHA-256 and sends it to the watch, which installs it.

| Path | Direction | Kind | Payload |
|---|---|---|---|
| `/jotter/appask/v1` | phone to watch | message | empty: which version are you? |
| `/jotter/app/v1` | watch to phone | message | `{"v":1,"version":…,"stage":…,"next":…,"why":…,"debug":…}` |
| `/jotter/update/v1` | phone to watch | channel | one JSON line `{"v":1,"version":…,"size":…,"sha256":…,"asked":…}` and `\n`, then `size` bytes |

`stage` is empty, or says what became of version `next`: `waiting` (on the watch, installed when nothing speaks against it), `ask` (the user has to allow or confirm it on the watch), `blocked` (this watch does not let Jotter install anything) or `failed` (`why` says the reason). The watch says it when asked, after every change and right after an update. A watch app that does not answer (an older one, or a build without this function) is sent nothing.

- **When it is sent.** The phone asks after a check that found a watch app, when its "Updates" page is opened, and at most once an hour when the app is opened. With "Install updates automatically" it then sends by itself, over a connection that is not metered. Otherwise the user taps "Update watch" (`asked`). "From file…" sends a watch APK that is on the phone.
- **When it is installed.** Never while a recording runs or a transfer is going on, nor while a recording has not reached the phone yet, also not when the user taps. By itself only while the watch app is not on screen. A recording that is started in the seconds in which Android installs is refused with a message, because Android ends the app then.
- **What the watch allows.** Jotter needs the permission "Install unknown apps". The first time, a tap on the update (notification, or in the Jotter menu) opens the settings page for it. After that, updates install without a question. Tried in the emulator with Wear OS 4 and 5. Wear OS 3 has neither that page nor an installer for apps, so the watch answers `blocked`; there a new version is installed with `adb install -r`.
- **While it is sent.** The phone gives up when no byte got through for 60 seconds; a slow transfer that goes on has no limit. When the watch has said nothing 5 seconds after the end, the phone asks once more (`appask`), and after another 30 seconds the page says that there is no confirmation. It never sends the app a second time for that; a late answer still counts.
- **Kept awake.** Google Play services only wake an app for the start of a transfer. During every longer one (recordings, edited and fetched audio, the watch app) a job keeps the app on both sides running (`TransferWorker`; recordings leave the watch in `SendWorker`). It ends with the transfer, and after an hour at the latest, so that one that hangs does not empty the battery. Without it Android 14 freezes an app that is not on screen after 10 seconds, in the middle of the file, and the channel closes.
- **When it does not work.** The installed version stays. The phone says so once, sends a version at most three times by itself, and does not send one again that the watch refused.
- Both APKs must be signed with the same key as the installed watch app, and the new one needs a higher `versionCode`.
- The first watch app with this function has to be installed by hand. A build with `-Pjotter.selfUpdate=false` (Google Play) leaves it out.

## Look

The watch app has no setting for its look. It takes over what is set in the phone app under "UI / Theme".

| Path | Direction | Kind | Payload |
|---|---|---|---|
| `/jotter/look/v1` | phone to watch | data item (`DataClient`, urgent) | `{"v":1,"style":"classic" or "modern","colors":{…}}` |

- **When.** The phone writes it when theme, colors or style change and when the app is opened. Google Play services keep the item and pass it on when the watch comes within reach; writing the same again reaches nobody. The watch keeps the last look, also without the phone, and reads the item once more when its app starts.
- **Colors** are there only with a theme in colors: "Custom", or one of the ready ones, which the watch need not know by name. The names are those of `LookColors` in the watch app, each value is `#RRGGBB`, and one that is missing is the watch's own. The phone works them out (`WatchLook` in `android/core`), so that everything can be read; the watch only draws.
- **Theme.** System, light and dark leave the watch dark: its screen stays on while recording, and the black rim blends into the bezel. For the same reason a bright background of the user's own is darkened and keeps its hue. Red still means throwing something away.
- **Compatibility.** An older watch app does not listen to this path. With an older phone app nothing arrives. In both cases the watch looks as before. An unknown style counts as "classic", unknown colors are ignored.

## Open on phone (watch menu)

The watch menu entry "Open on phone" uses `RemoteActivityHelper.startRemoteActivity` with `ACTION_VIEW`, category `BROWSABLE`, data `jotter://open` and package `pjisoft.zytrel.jotter`. The phone app must declare an activity intent filter for the `jotter` scheme, host `open` (browsable) that opens the main screen. No message or channel is involved.

## Errors

| Situation | Watch | Phone |
|---|---|---|
| Phone app not installed | Capability lookup returns no node. Show "Phone app not found", keep the file. | n/a |
| Phone out of range | Keep and retry later. | n/a |
| Channel breaks mid-transfer | Keep and retry the whole file. | Delete the partial file, send no ack. |
| Header has an unknown `v` or `size` does not match | n/a | Close the channel, no ack. The watch keeps the file and shows "Update the phone app". |

## Optional status ping

The watch may send an empty `MessageClient` message on `/jotter/ping/v1` to find out if the phone app is reachable; the phone answers with `/jotter/ack/v1` and an empty payload. Not needed for delivery.

## Compatibility rules for later versions

- New optional header fields may be added without changing `v`; both sides ignore unknown fields.
- Anything that changes the stream layout gets `v: 2` and the path `/jotter/recording/v2`; the phone then keeps listening on both paths.
