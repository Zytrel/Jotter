# Shared debug keystore

`jotter-debug.keystore` (store/key password `android`, alias `androiddebugkey`) is a **public, debug-only** key.
Both the phone app (`android/`) and the watch app (`wear/`) sign their debug builds with it, because the Wearable
Data Layer only connects apps with the same application ID **and** the same signing key. Without it, APKs from
different CI runners (or machines) would not talk to each other.

Never use it for release builds, the Play Store or anything that needs trust: anyone can sign with it.
