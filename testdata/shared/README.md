# Shared test cases

The Windows app (Jotter.Core, C#) and the Android app (android/core, Kotlin) implement the same rules twice: note names and
counters, note ids, the audio rules (silence trim, loudness, click filter, noise without speech) and the Google Drive sync. The files here hold test
cases for those rules as data. Both test suites read them and must give the same answers:

| File | Windows (Jotter.Tests) | Android (android/core tests) |
| --- | --- | --- |
| `note-naming.json` | `SharedCoreTests.Note_naming` | `SharedCoreTest.noteNaming` |
| `note-ids.json` | `SharedCoreTests.Note_ids` | `SharedCoreTest.noteIds` |
| `note-info.json` | `SharedCoreTests.Note_info` | `SharedCoreTest.noteInfo` |
| `transcript-source.json` | `SharedCoreTests.Transcript_source` | `SharedCoreTest.transcriptSource` |
| `stars.json` | `SharedCoreTests.Stars_rules` | `SharedCoreTest.starRules` |
| `recorded-date.json` | `SharedCoreTests.Recorded_date` | `SharedCoreTest.recordedDate` |
| `cloud-failure.json` | `SharedCoreTests.Cloud_failure` | `SharedCoreTest.cloudFailure` |
| `cloud-use.json` | `SharedCoreTests.Cloud_use` | `SharedCoreTest.cloudUse` |
| `annotations.json` | `SharedCoreTests.Annotation_rules` | `SharedCoreTest.annotationRules` |
| `titles.json` | `SharedCoreTests.Title_rules` | `SharedCoreTest.titleRules` |
| `audio.json` | `SharedCoreTests.Audio_rules` | `SharedCoreTest.audioRules` |
| `listening.json` | `SharedCoreTests.Listening_rules` | `SharedCoreTest.listeningRules` |
| `updates.json` | `SharedCoreTests.Update_rules` | `AppUpdatesTest.updateRules` |
| `colors.json` | `SharedColorsTests` | `SharedColorsTest` |
| `transcript-docs.json` | `SharedDocsTests` | `SharedDocsTest` |
| `drive-sync.json` | `SharedDriveSyncTests.Drive_sync` | `SharedDriveSyncTest.driveSync` |

The readers are `Jotter.Tests/SharedCases.cs` and `android/core/src/test/kotlin/app/jotter/core/SharedCases.kt`. Both find this
folder by walking up from where the tests run. The desktop CI runs on every change; the Android workflow also runs when
anything under `testdata/` changes.

A rule that both apps share gets its cases here, not in one app's tests. Tests in only one app are for what only that app has
(its file system, its reports, the calls it makes to Drive).

## Adding a case

Add an entry to the right section. Every case has `expect`; `case` (or the input itself) names it in the test list, `why` is a
note for readers. A case without `expect` fails and prints what that implementation gives, which helps to fill it in, but check
the value before you keep it: it is the rule, not a snapshot. When the two apps disagree, decide which one is right, fix the
other one, and keep the case.

## note-naming.json

One section per function: `isAlreadyNamed`, `timeFromFileName`, `build`, `nextCounter`, `renamedFor`, `recordingKey`,
`titleOf`, `sanitizeTitle`. Names are without extension. Times are wall-clock times as `yyyy-MM-ddTHH:mm`; `null` means "no
time". In `renamedFor`, `fallback` is the file time used when the name has none (Windows passes it as both file times).

## colors.json

The themes in colors. Colors are `[primary, secondary, background]`, `null` = no background chosen yet. `ready`: the colors of a ready
theme. `shades`: what is made of them; `page` is page, panel, raised, tonal, line, ink, muted, danger, wave; `primary` and `secondary`
are fill, on fill, high, low, mark, on mark, text, on text, quiet, loud, selected; `side` is the small round button: high, low, sign.
`start`: what "Custom" starts with while theme `name` is on. `picked`: were the colors of "Custom" chosen by the person?

## transcript-docs.json

Transcripts as Google Docs. `decode` and `html` are plain functions. A `passes` case gives the content of the Drive folder
(`files`, `[id, name, note, checksum]`), the docs folder (`folder`: its shared option, `null` = none yet) with its `docs`
(`[id, name, note, checksum it was made from]`, oldest first), and the option on this device (`local`, "on|time", with "|trash" when the docs are to go). `trash` is the mark on the docs folder that they are to go ("time|1") or went ("time|0"); `offMeanwhile` are
option and mark another device sets while this one writes (`null`: it deletes the folder and leaves the option on "Jotter"), or
with `early` between the listing and the first write. `main` is
the option on the "Jotter" folder, left there when the docs folder was deleted. `other` is a doc another device
makes while this one writes its first. `newer` is a file that arrives after the listing was read. `removeBeforeAgain` is a file ID removed between passes. `fail` names a doc that Drive refuses to write or trash. `expect`
is every request in order (`list folder`, `list docs`, `write <doc or new> <name>`, ...), `again` the requests of a second pass
with nothing changed, `option` the option afterwards (`optionAgain` after the second pass, when it differs).

## cloud-use.json

`goesOnline`: does the online service transcribe a recording of this length (`seconds`, `null` = unknown)? `online` is the
transcription by the service, `longOnly` "Use Cloud for long recordings (>2m) only".

## updates.json

`compare`: two versions, 1, 0 or -1 (`null`: `a` is no version). `channel`: the channel that offers a release first. `pick`: the
release each app takes from GitHub's list (`[tag, marked as pre-release, files]`) with the file it installs, as `windows` and
`android` (`null`: nothing to offer). `watch` is the watch app the phone finds in it for
the watch; without it there is none. All apps share one release, so each must find its own file among the others.

## note-ids.json

`settle`: `files` are `[file id, name, created (minutes), note id or ""]`; new ids are handed out as `new1`, `new2`, ... in the
order the rule asks for them; `expect` is the map of changes (file id to note id). Also `valid`, `freeName` (`taken` is compared
without case), `transcriptName` and `isTranscript`.

## titles.json

`clean`: the raw answer of a model and the title taken from it (`null`: no title). `usable`: whether a cleaned title is kept;
`false` means the model is asked once more and, if that answer is odd again, the note gets the plain title from its first words.

## cloud-failure.json

`status`: the HTTP status and body of a failed request to an online service. `Offline` and `Busy` pass by themselves and are tried
again later, `Account` (key, credit) and `Rejected` (this request) are not.

## audio.json

Everything is per analysis window, so the cases test the shared rules and not how each platform decodes audio.

- `silenceTrim`: `rms` is a signal of 20 ms windows (below); `expect` is `[start, end]` in seconds, or `null` to leave the
  recording alone.
- `computeGain`: sum of squares, peak and sample count; `expect` is the gain.
- `speechGain`: `windows` are runs of `[sum of squares, samples, peak, count]` per 20 ms window, `keep` is `[start, end]` or
  `null`, `trimmed` says whether the silence is cut off in the same edit.
- `clickFilter`: `windows` are runs of `[rms, mean step, count]` per 5 ms window at `rate`; `expect` is `null` (no thump) or
  the gains as runs of `[gain, count]`, rounded to 6 places.
- `gainAt`: the gain for one sample frame between window centres.
- `stockPhrase`: whether `text` is only a phrase that speech models invent for noise.
- `hasSound`: whether something in `rms` (20 ms windows, as for `silenceTrim`) could be a word.

A signal is `{"parts": [...], "set": [...], "scale": f}`. Each part is either `[level, windows]` or
`{"pattern": [[level, windows], ...], "windows": n}` (the pattern repeated over n windows). `set` then overwrites single
windows: `[index, [values...]]`, a negative index counts from the end. `scale` multiplies every window last. Values are 32-bit
floats, as the apps measure them. Expected values compare to 1e-9 (gains of the click filter to 1e-6).

## listening.json

For the view of a note while it plays. `pauses`: `levels` is a signal as in audio.json (loudness per 20 ms window); `expect` are the pauses
as `[start, end]` in ms, the end not included. `words` are `[ms, word]` as the speech model heard them. `paragraphs`: the text with a
new paragraph after a sentence that a pause follows. `follow`: the passage that is heard `at` a moment (ms) of a recording of
`duration` ms, `null` when there is none. `timedWords`: tokens of a model as `[text, seconds]` joined to words; `offset` (ms) is where
their piece of the recording begins.

## recorded-date.json

The recording date fixed on Drive (`jotterRecorded`). `decode`: what counts as a readable value. `toFix`: the value written for
a file (`changed`: when its content was last changed on the device that uploaded it, `latest`: the time of the upload), `null` when
nothing reliable is known. `age`: the date that decides whether a note is old.

## drive-sync.json

Each scenario starts from an empty Drive folder and empty devices (`devices`, default `["A"]`) and plays its `steps` in order.
One clock runs through the scenario: every step, and every change a sync makes on Drive or in a folder, is one tick later.
So a later step is always the newer change, which decides conflicts: when a file was changed on a device and on Drive since
the last sync, the later edit wins. An upload by a sync carries the time of the edit on its device (the file's time there),
so the order of the edits decides, not the order of the uploads. A Drive change made by a step carries no edit time and
counts with the moment of the step.

Steps:

- `{"drive": "put", "name": n, "content": c, "as": alias, "noteId": id, "created": t}`: a file another device put on Drive.
  `as` names it for later steps, `noteId` sets its note id, `created` (a clock value, 1 is older than everything) its creation time.
- `{"drive": "change", "file": alias, "name": n, "content": c}`: another device renamed and/or changed it. With neither
  `name` nor `content`, only a mark was set: Drive's modified time moves, the content and its edit time stay.
- `"origin": c` on a `put` or `change`: the Drive file is an edit of content `c`, which Drive keeps as a version (not with
  `"keptOriginal": false`).
- `{"drive": "trash", "file": alias}`: moved to the Drive trash elsewhere; `"restore"` takes it out again. Drive lists files
  in the order they were put, so a file that is put, trashed and restored later comes before newer ones.
- `{"local": "put", "name": n, "content": c, "device": d, "keepTime": true}`: a file written on a device (new or changed).
  `keepTime` keeps the file's time, as a tool does that keeps size and time.
- `{"local": "rename", "from": a, "to": b}`, `{"local": "delete", "name": n}`, `{"local": "loseState"}` (the sync state of
  the device is lost), `{"local": "useFolder", "name": f}` (another audio folder is chosen; the first one is `audio`), `{"local": "star", "name": n, "on": true, "device": d}` (the note is starred or unstarred there; `name`
  without extension). A `put` on Drive can carry `"star": value`, `"recorded": value` (the recording date fixed on Drive, also
  on a `change`) and `"edited": t` (the edit time its upload recorded, a clock value). A sync also exchanges the stars.
- `{"sync": d}`: one sync run on that device. Optional: `duringDownload` / `afterUpload` (steps played once, while the next
  file comes down / right after the next upload), `failUpdateAt` (the n-th content update of this run fails, as when the
  connection drops) with `"fails": true` (the run is expected to stop with an error), `locked` (names of local files that cannot
  be read during this run, as when another program has them open), `loseAnswer`
  (an alias: the first new file of this run arrives on Drive under it, but the answer is lost; use with `"fails": true`).

`expect`:

- `drive`: the files on Drive, name to content (a list of contents for several files of one name). Exactly these.
- `local`: per device, its files, name to content. Exactly these.
- `keptAside`: per device, the local versions kept before a newer one replaced them (Windows: the `.replaced` folder). None
  when left out.
- `problems`: per device, the local files whose note the last sync could not settle, with the reason: `file` (open elsewhere,
  or not readable, renamable or removable) or `name` (another file here has its Drive name). None when left out.
- `notes`: groups of Drive names; each group shares one note id, and each group is a note of its own.
- `noteOf`: Drive name to its note id.
- `files`: alias to name: that Drive file is still there under this name (renamed, not uploaded again).
- `trashed`: aliases that went to the Drive trash.
- `starred`: per device, the names of its starred notes.
- `recorded`: Drive name to the recording date fixed on that file (`null`: none). The clock starts at 2026-12-24 00:00 UTC,
  one tick is a second, and the devices are in UTC.
- `dates`: per device, note name (without extension) to the fixed date it knows (`null`: none it can read).
- `idle`: one more sync on every device changes nothing anywhere. Checked unless `"idle": false`.

`differences` lists scenarios where the two apps behave differently until it is decided, with what each does (`windows`, `android`).
They are not run. Once decided, the scenario moves to `scenarios` with the expected outcome.
