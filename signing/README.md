English | [Deutsch](README.de.md)

# Shared debug keystore

`jotter-debug.keystore` (store/key password `android`, alias `androiddebugkey`) is a **public, debug-only** key.
Both the phone app (`android/`) and the watch app (`wear/`) sign their debug builds with it, because the Wearable
Data Layer only connects apps with the same application ID **and** the same signing key. Without it, APKs from
different CI runners (or machines) would not talk to each other.

Never use it for release builds, the Play Store or anything that needs trust: anyone can sign with it.

## Release key

The release keystore is **not** in the repo. Create `keystore.properties` in the repo root (gitignored):

```
storeFile=C:/Development/Jotter.private/jotter-release.jks
storePassword=...
keyAlias=jotter
```

(`keyPassword` is optional and defaults to `storePassword`.) Alternatively set `JOTTER_KEYSTORE_FILE`,
`JOTTER_KEYSTORE_PASSWORD`, `JOTTER_KEY_ALIAS`, `JOTTER_KEY_PASSWORD`. Without them, release builds stay unsigned.
Phone and watch must be signed with the same release key.
