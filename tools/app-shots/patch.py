import re
R = "android/app/src/main/"
K = R + "kotlin/app/jotter/"
def sub(f, a, b):
    t = open(f).read(); assert a in t, (f, a); open(f, "w").write(t.replace(a, b, 1))
open(K + "data/Trial.kt", "w").write(open("tools/app-shots/Trial.kt").read())
sub(R + "AndroidManifest.xml", "\n    </application>", '\n        <receiver android:name=".data.TrialReceiver" android:exported="true" />\n    </application>')
t = open(K + "cloud/DriveManager.kt").read()
t, n = re.subn(r"(private suspend fun run\(noteStore: NoteStore[^\n]*\{\n)", r"\1        if (store.enabled) return Trial.drive(app, noteStore)\n", t); assert n == 1
t = t.replace("\nimport app.jotter.data.UnreadTracker\n", "\nimport app.jotter.data.UnreadTracker\nimport app.jotter.data.Trial\n", 1); assert "data.Trial\n" in t
open(K + "cloud/DriveManager.kt", "w").write(t)
sub(K + "data/WearProcessWorker.kt", "override suspend fun doWork(): Result {\n", 'override suspend fun doWork(): Result {\n        Trial.say("WORKER online=${Connectivity.isOnline(applicationContext)} visible=${AppScreen.visible} attempt=$runAttemptCount")\n')
