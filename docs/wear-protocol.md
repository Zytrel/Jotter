# Wear OS ⇄ phone hand-off protocol (version 1)

How the Jotter watch app (`wear/`) hands a voice note to the Jotter Android app. Both sides implement this document;
change it first, then the code. The watch never talks to the cloud: the phone does all transcription and titling.

## Identifiers

| Item | Value |
| --- | --- |
| Application ID (both apps) | `app.jotter` for the phone, `app.jotter` for the watch (same ID is **required** by the Data Layer) |
| Phone capability | `jotter_phone` (declared in the phone app's `res/values/wear.xml`, `android_wear_capabilities`) |
| Channel path | `/jotter/note/v1` |
| Ack message path | `/jotter/note-ack/v1` |

The watch and the phone app must share the application ID and be signed with the same key (debug keystores are
different per machine, so for sideloaded debug builds both are built on the same machine/CI with the same keystore).

## Discovery

The watch calls `CapabilityClient.getCapability("jotter_phone", FILTER_REACHABLE)`. No node with the capability means
the phone is out of reach or the app is not installed: the note stays queued.

## Transfer (watch → phone)

The watch opens a `ChannelClient` channel to the node at path `/jotter/note/v1` and writes one stream:

1. 4 bytes, big-endian: length `N` of the header.
2. `N` bytes: UTF-8 JSON header, for example
   `{"version":1,"id":"6f1c…","recordedAt":"2026-12-07T09:02:11+01:00","durationMs":8420,"mimeType":"audio/mp4","extension":"m4a"}`
   - `id`: random UUID, unique per note, also used for de-duplication on the phone.
   - `recordedAt`: ISO-8601 with the watch's local UTC offset; the phone uses it for the file name.
   - `durationMs`: length of the recording in milliseconds.
3. The audio bytes (AAC in an MP4 container, mono, 16 kHz, about 32 kbit/s) until the stream is closed.

The watch closes the channel after the last byte. Any error means the transfer failed; the watch retries later.

## Confirmation (phone → watch)

Only after the audio is completely written to the phone's storage does the phone send a message to the originating
node on `/jotter/note-ack/v1`. The payload is the note `id` as UTF-8. If the phone already has that `id`, it sends the
ack again without storing a second copy (idempotent). The watch deletes its local file only after receiving the ack.

## Watch behaviour

- Notes are stored in the app's private storage with a small queue index; they survive reboots.
- The watch tries to send when a recording finishes, when the phone connects (capability change), when the app
  starts, and periodically with backoff while notes are pending.
- A note with no ack is sent again; the phone de-duplicates by `id`.
- Unknown header fields must be ignored; a `version` greater than the phone supports is not acked.
