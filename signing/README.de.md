[English](README.md) | Deutsch

# Gemeinsamer Debug-Keystore

`jotter-debug.keystore` (Store-/Key-Passwort `android`, Alias `androiddebugkey`) ist ein **öffentlicher, reiner Debug-**Schlüssel.
Sowohl die Handy-App (`android/`) als auch die Uhr-App (`wear/`) signieren ihre Debug-Builds damit, weil die Wearable
Data Layer nur Apps verbindet, die dieselbe Application-ID **und** denselben Signaturschlüssel haben. Ohne ihn würden APKs
von verschiedenen CI-Runnern (oder Rechnern) nicht miteinander sprechen.

Nie für Release-Builds, den Play Store oder irgendetwas verwenden, das Vertrauen braucht: Jeder kann damit signieren.

## Release-Schlüssel

Der Release-Keystore ist **nicht** im Repo. Legen Sie `keystore.properties` im Repo-Stammordner an (gitignored):

```
storeFile=C:/Development/Jotter.private/jotter-release.jks
storePassword=...
keyAlias=jotter
```

(`keyPassword` ist optional und entspricht standardmäßig `storePassword`.) Alternativ `JOTTER_KEYSTORE_FILE`,
`JOTTER_KEYSTORE_PASSWORD`, `JOTTER_KEY_ALIAS`, `JOTTER_KEY_PASSWORD` setzen. Ohne sie bleiben Release-Builds unsigniert.
Handy und Uhr müssen mit demselben Release-Schlüssel signiert sein.
