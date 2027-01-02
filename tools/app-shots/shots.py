"""Temporary: pictures of the real app in an emulator with made-up notes, in both styles and both themes."""
import base64, datetime, os, re, subprocess, sys, time
import xml.etree.ElementTree as ET

SDK = os.environ["ANDROID_HOME"]
ADB = SDK + "/platform-tools/adb"
APP = "pjisoft.zytrel.jotter"
OUT = "/tmp/shots"
os.makedirs(OUT, exist_ok=True)


def sh(cmd, check=True, data=None):
    r = subprocess.run(cmd, shell=isinstance(cmd, str), input=data, capture_output=True, timeout=180)
    if check and r.returncode:
        raise SystemExit(f"{cmd}: {r.stdout.decode()} {r.stderr.decode()}")
    return r.stdout


def adb(cmd, **k):
    return sh([ADB, "shell", cmd], **k)


emulator = subprocess.Popen([SDK + "/emulator/emulator", "-avd", "p", "-no-window", "-gpu", "lavapipe", "-no-snapshot", "-no-boot-anim", "-no-audio", "-memory", "4096", "-cores", "4"],
                 stdout=open("/tmp/emu.log", "w"), stderr=subprocess.STDOUT)
time.sleep(15)
print(open("/tmp/emu.log").read()[-3000:], flush=True)
if emulator.poll() is not None:
    raise SystemExit("the emulator ended")
sh([ADB, "wait-for-device"])
for _ in range(120):
    if adb("getprop sys.boot_completed", check=False).strip() == b"1":
        break
    time.sleep(2)
sh([ADB, "root"]); time.sleep(4); sh([ADB, "wait-for-device"])
for s in ("window_animation_scale", "transition_animation_scale", "animator_duration_scale"):
    adb(f"settings put global {s} 0")
adb("settings put system time_12_24 24")
adb("settings put global sysui_demo_allowed 1")
sh([ADB, "install", "-g", "android/app/build/outputs/apk/debug/app-debug.apk"])
adb(f"cmd locale set-app-locales {APP} --user 0 --locales de-DE")
adb("setprop persist.sys.timezone Europe/Berlin", check=False)

today = datetime.datetime.now(datetime.timezone(datetime.timedelta(hours=1))).date()
NOTES = [
    (0, "0912", "Ideen für den Garten", 48, "Im Frühjahr will ich das Hochbeet neu aufbauen, diesmal mit Lärchenholz. Vorne kommen die Kräuter hin, dahinter Tomaten und Zucchini.\n\nAn der Südseite könnte noch eine Bank stehen, dann hat man abends die Sonne. Und die Regentonne muss näher ans Beet, sonst schleppe ich wieder den ganzen Sommer Gießkannen."),
    (0, "0805", "Einkauf fürs Wochenende", 14, "Brot, Milch, zwei Zitronen, Kaffee und das gute Olivenöl. Und Batterien für die Küchenuhr."),
    (1, "1830", "Telefonat mit der Werkstatt", 95, "Das Auto ist am Donnerstag fertig. Die Bremsbeläge vorne werden getauscht, hinten reichen sie noch bis zum Sommer. Abholen geht bis achtzehn Uhr."),
    (1, "1107", "Buchtipp von Jana", 21, "Jana hat mir einen Roman über eine Leuchtturmwärterin empfohlen. Den Titel schickt sie mir noch."),
    (6, "2015", "Rezept Linsensuppe", 72, "Rote Linsen mit Zwiebeln und Kreuzkümmel anbraten, dann mit Brühe ablöschen. Am Ende Zitrone und Petersilie dazu."),
    (13, "1642", "Vortrag Notizen", 1290, "Der erste Teil ging um die Geschichte der Wetterbeobachtung, der zweite um Messstationen in den Bergen."),
]
os.makedirs("/tmp/notes", exist_ok=True)
names = []
for days, clock, title, seconds, text in NOTES:
    day = today - datetime.timedelta(days=days)
    name = f"{day} {clock} - {title}"
    names.append(name)
    open("/tmp/say.txt", "w").write(text)
    sh(["espeak-ng", "-v", "de", "-s", "140", "-f", "/tmp/say.txt", "-w", "/tmp/say.wav"])
    sh(["ffmpeg", "-y", "-loglevel", "error", "-stream_loop", "-1", "-i", "/tmp/say.wav", "-t", str(seconds), "-ar", "44100", "-c:a", "aac", "-b:a", "96k", f"/tmp/notes/{name}.m4a"])
    open(f"/tmp/notes/{name}.txt", "w").write(text)
FOLDER = f"/sdcard/Android/data/{APP}/files/Notes"
adb(f"am start -W -n {APP}/app.jotter.MainActivity"); time.sleep(6)
sh([ADB, "exec-out", "screencap", "-p"])
open(f"{OUT}/0-start.png", "wb").write(sh([ADB, "exec-out", "screencap", "-p"]))
adb(f"am force-stop {APP}")
adb(f"mkdir -p {FOLDER}")
for f in sorted(os.listdir("/tmp/notes")):
    sh([ADB, "push", "/tmp/notes/" + f, FOLDER + "/" + f])
uid = adb(f"stat -c %u /data/data/{APP}").decode().strip()
adb(f"chown -R {uid} {FOLDER}", check=False)


def prefs(name, body):
    path = f"/data/data/{APP}/shared_prefs/{name}.xml"
    sh([ADB, "shell", f"mkdir -p /data/data/{APP}/shared_prefs; cat > {path}; chown -R {uid}:{uid} /data/data/{APP}/shared_prefs; chmod 660 {path}; restorecon -R /data/data/{APP}/shared_prefs"],
       data=("<?xml version='1.0' encoding='utf-8' standalone='yes' ?>\n<map>" + body + "</map>").encode())


def nodes():
    for _ in range(4):
        adb("uiautomator dump /sdcard/ui.xml", check=False)
        try:
            return [(n.get("text"), n.get("content-desc"), [int(v) for v in re.findall(r"\d+", n.get("bounds"))]) for n in ET.fromstring(adb("cat /sdcard/ui.xml")).iter("node")]
        except Exception:
            time.sleep(1)
    return []


def tap(label, last=False):
    for _ in range(6):
        hits = [b for t, d, b in nodes() if label in (t, d)]
        if hits:
            b = hits[-1 if last else 0]
            adb(f"input tap {(b[0] + b[2]) // 2} {(b[1] + b[3]) // 2}")
            time.sleep(2)
            return True
        time.sleep(1)
    print("NOT FOUND", label, sorted({x for n in nodes() for x in n[:2] if x}))
    return False


def bar():
    for c in ("enter", "clock -e hhmm 0930", "battery -e level 100 -e plugged false", "network -e wifi show -e level 4 -e fully true", "network -e mobile hide", "notifications -e visible false"):
        adb("am broadcast -a com.android.systemui.demo -e command " + c)


def shot(name):
    data = sh([ADB, "exec-out", "screencap", "-p"], check=False)
    if emulator.poll() is not None:
        print("EMULATOR ENDED", name, emulator.returncode, open("/tmp/emu.log").read()[-3000:], flush=True)
        raise SystemExit(1)
    if data: open(f"{OUT}/{name}.png", "wb").write(data)


def back():
    adb("input keyevent 4"); time.sleep(1.5)


def files():
    return sorted(adb(f"ls -l {FOLDER}").decode().splitlines())


def function():
    """The first start with the model on the phone, a transcription with it, deleting with Undo and noise removal."""
    adb(f"am force-stop {APP}")
    adb(f"rm -f {FOLDER}/*")
    adb(f"am start -W -n {APP}/app.jotter.MainActivity"); time.sleep(5)
    tap("Modell laden und loslegen")
    begun = time.time()
    while time.time() - begun < 420:
        texts = [t for t, d, b in nodes() if t]
        if not any("%" in t for t in texts) and time.time() - begun > 20:
            break
        time.sleep(5)
    print("MODEL", round(time.time() - begun), "s", texts, adb(f"ls -l /data/data/{APP}/no_backup/speech/parakeet-v3", check=False).decode(), flush=True)
    shot("f1-welcome"); tap("Loslegen")
    sh(["espeak-ng", "-v", "en-us", "-s", "130", "-w", "/tmp/a.wav", "Tomorrow I want to buy bread, milk and coffee."])
    sh(["espeak-ng", "-v", "en-us", "-s", "130", "-w", "/tmp/b.wav", "Then I will call the garage about the car."])
    sh(["ffmpeg", "-y", "-loglevel", "error", "-i", "/tmp/a.wav", "-i", "/tmp/b.wav", "-f", "lavfi", "-t", "3", "-i", "anullsrc=r=22050:cl=mono", "-filter_complex",
        "[0][2][1]concat=n=3:v=0:a=1,aresample=44100[s];anoisesrc=r=44100:a=0.01:d=30[n];[s][n]amix=inputs=2:duration=first:normalize=0", "-c:a", "aac", "-b:a", "96k", "/tmp/raw.m4a"])
    adb(f"am force-stop {APP}")
    sh([ADB, "push", "/tmp/raw.m4a", f"{FOLDER}/{today} 0940.m4a"]); adb(f"chown -R {uid} {FOLDER}", check=False)
    adb("logcat -c", check=False)
    adb(f"am start -W -n {APP}/app.jotter.MainActivity")
    begun = time.time()
    while time.time() - begun < 150 and not any(f.endswith(".txt") for f in files()):
        time.sleep(3)
    print("TRANSCRIBED", round(time.time() - begun), "s", files(), adb(f"cat {FOLDER}/*.txt", check=False).decode(), flush=True)
    time.sleep(4); shot("f2-list")
    title = next((f.split(" - ", 1)[1][:-4] for f in files() if f.endswith(".txt") and " - " in f), None)
    if title and tap(title):
        time.sleep(5); shot("f3-note"); before = files()
        tap("Rauschen entfernen"); time.sleep(12); shot("f4-denoised"); print("DENOISE", before, files())
        back()
        rows = [b for t, d, b in nodes() if t == title]
        y = (rows[0][1] + rows[0][3]) // 2
        adb(f"input swipe 900 {y} 150 {y} 500"); time.sleep(1.5); shot("f5-question")
        tap("Löschen", last=True); shot("f6-undo"); tap("Rückgängig"); time.sleep(6); shot("f7-back"); print("UNDONE", files())
        adb(f"input swipe 900 {y} 150 {y} 500"); time.sleep(1.5); tap("Löschen", last=True); time.sleep(8); print("DELETED", files())
    print("CRASH", adb("logcat -d -b crash", check=False).decode(errors="replace")[:4000])



def undo():
    """Deleting by swipe and Undo, with and without system animations, alone in the list and among others, in both styles."""
    notes = sorted(os.listdir("/tmp/notes"))
    for look in ("classic", "modern"):
        for scale in ("1", "0"):
            for many in (False, True):
                k = f"u-{look}-anim{scale}-{'many' if many else 'one'}"
                adb(f"am force-stop {APP}")
                for s in ("window_animation_scale", "transition_animation_scale", "animator_duration_scale"):
                    adb(f"settings put global {s} {scale}")
                adb(f"rm -rf {FOLDER}/*")
                for f in notes:
                    if names[0] in f or many and names[1] in f or many and names[2] in f:
                        sh([ADB, "push", "/tmp/notes/" + f, FOLDER + "/" + f])
                adb(f"chown -R {uid} {FOLDER}", check=False)
                prefs("jotter_welcome", '<boolean name="done" value="true" />')
                prefs("jotter_settings", f'<string name="look">{look}</string><string name="theme">light</string><int name="levels" value="2" />')
                adb(f"am start -W -n {APP}/app.jotter.MainActivity"); time.sleep(6)
                b = next(b for t, d, b in nodes() if t == NOTES[0][2]); y = (b[1] + b[3]) // 2
                adb(f"input swipe 900 {y} 150 {y} 500"); time.sleep(1.5)
                b = [b for t, d, b in nodes() if t == "Löschen"][-1]
                adb(f"input tap {(b[0] + b[2]) // 2} {(b[1] + b[3]) // 2}")
                time.sleep(0.7); shot(k + "-a"); time.sleep(0.9); shot(k + "-b")
                adb("input tap 897 2216"); time.sleep(1.5); shot(k + "-c"); time.sleep(4)
                print("UNDO", k, len([f for f in files() if NOTES[0][2] in f]), flush=True)
                adb(f"input swipe 900 {y} 150 {y} 500"); time.sleep(1.5); tap("Löschen", last=True); time.sleep(6)
                print("GONE", k, len([f for f in files() if NOTES[0][2] in f]), flush=True)
    print("CRASH", adb("logcat -d -b crash", check=False).decode(errors="replace")[:4000])


def pictures():
    for look in ("modern", "classic"):
        for theme in ("light", "dark"):
            adb(f"am force-stop {APP}")
            prefs("jotter_welcome", '<boolean name="done" value="true" />')
            prefs("jotter_settings", f'<string name="look">{look}</string><string name="theme">{theme}</string><int name="levels" value="2" />')
            now = int(time.time() * 1000)
            prefs("jotter_stars", f'<string name="{names[2].lower()}">1|{now}</string>')
            adb(f"cmd uimode night {'yes' if theme == 'dark' else 'no'}")
            adb("logcat -c", check=False)
            adb(f"am start -W -n {APP}/app.jotter.MainActivity"); time.sleep(8); bar(); time.sleep(1)
            k = f"{look}-{theme}"
            shot(f"{k}-1-list")
            if tap("Ideen für den Garten"):
                time.sleep(5); shot(f"{k}-2-note")
                if look == "modern" and tap("Weitere Optionen"):
                    shot(f"{k}-3-more"); back()
                back()
            voice = subprocess.Popen("while true; do espeak-ng -v de -s 140 -f /tmp/say.txt; done", shell=True, start_new_session=True)
            if tap("Aufnahme starten"):
                time.sleep(7); shot(f"{k}-4-record")
                tap("Verwerfen"); shot(f"{k}-4b-discard"); tap("Verwerfen", last=True)
            os.killpg(voice.pid, 15)
            if look == "classic":
                tap("Weitere Optionen")
            if tap("Einstellungen"):
                shot(f"{k}-5-settings")
                if tap("Erweitert und Fehlersuche"):
                    shot(f"{k}-6-advanced")
            crash = adb("logcat -d -b crash", check=False).decode(errors="replace")
            if crash.strip():
                print("CRASH", k, crash[:4000])


def record():
    for theme in ("light", "dark"):
        adb(f"am force-stop {APP}")
        prefs("jotter_welcome", '<boolean name="done" value="true" />')
        prefs("jotter_settings", f'<string name="look">modern</string><string name="theme">{theme}</string><int name="levels" value="2" />')
        prefs("jotter_stars", f'<string name="{names[2].lower()}">1|{int(time.time() * 1000)}</string>')
        adb(f"cmd uimode night {'yes' if theme == 'dark' else 'no'}")
        adb(f"am start -W -n {APP}/app.jotter.MainActivity"); time.sleep(8); bar(); time.sleep(1)
        shot(f"r-{theme}-list")
        tap("Aufnahme starten"); time.sleep(4); shot(f"r-{theme}-record")
        tap("Verwerfen"); shot(f"r-{theme}-discard"); tap("Verwerfen", last=True); shot(f"r-{theme}-after")


def themes():
    """The four themes in colors: the choice, the list, the open note and recording."""
    cases = [("classic", "sunset"), ("classic", "sage"), ("classic", "light"), ("classic", "dark"), ("modern", "sunset"), ("modern", "sage")]
    for i, (look, theme) in enumerate(cases):
        adb(f"am force-stop {APP}")
        prefs("jotter_welcome", '<boolean name="done" value="true" />')
        prefs("jotter_settings", f'<string name="look">{look}</string><string name="theme">{theme}</string><int name="levels" value="2" />')
        prefs("jotter_stars", f'<string name="{names[2].lower()}">1|{int(time.time() * 1000)}</string>')
        adb(f"am start -W -n {APP}/app.jotter.MainActivity"); time.sleep(8); bar(); time.sleep(1)
        k = f"{look}-{theme}"
        shot(f"{k}-list")
        if tap(NOTES[0][2]):
            time.sleep(4); shot(f"{k}-note"); back()
        if tap("Aufnahme starten"):
            time.sleep(4); shot(f"{k}-record")
            tap("Verwerfen"); tap("Verwerfen", last=True)
        if look == "classic": tap("Weitere Optionen")
        if tap("Einstellungen") and tap("UI Theme"):
            shot(f"{k}-theme")
            if theme == "ink" and look == "classic":
                for name in ("Papier", "Abendrot", "Eigene Farben"):
                    tap(name); shot(f"switch-{name[:6]}")
                print("PREFS", re.findall(r'(theme|Color)" ?(?:value=)?>?"?([\w-]+)', adb(f"cat /data/data/{APP}/shared_prefs/jotter_settings.xml").decode()))
        crash = adb("logcat -d -b crash", check=False).decode(errors="replace")
        if crash.strip(): print("CRASH", k, crash[:4000])


def widgets():
    """The widgets in the four themes, their settings, and "Custom" that follows the app until it has colors of its own."""
    def c(v): return int("FF" + v, 16) - (1 << 32)
    adb(f"am force-stop {APP}")
    prefs("jotter_welcome", '<boolean name="done" value="true" />')
    prefs("jotter_settings", f'<string name="look">classic</string><string name="theme">custom</string><int name="levels" value="2" /><int name="primaryColor" value="{c("E58A5B")}" /><int name="secondaryColor" value="{c("F1E6CF")}" /><int name="backgroundColor" value="{c("2A3A33")}" />')
    prefs("jotter_stars", f'<string name="{names[2].lower()}">1|{int(time.time() * 1000)}</string>')
    adb(f"appwidget grantbind --package {APP} --user 0")
    adb(f"am start -W -n {APP}/app.jotter.MainActivity"); time.sleep(8); bar()
    adb("logcat -c", check=False)
    T = ("ink", "aurora", "sunset", "sage")
    def home(spec, name):
        adb(f"am start -W -S -n {APP}/app.jotter.widget.ShotsActivity --es widgets '{spec}'"); time.sleep(9); shot(name)
    grid = [f"list,{8 + 200 * (i % 2)},{50 + 250 * (i // 2)},192,240,{t},gold,-,0" for i, t in enumerate(T)]
    grid += [f"tile,{12 + 100 * i},560,84,84,{t},gold,-,0" for i, t in enumerate(T)]
    grid += [f"tile,{12 + 100 * i},655,84,84,{t},dark_gold,-,25" for i, t in enumerate(T)]
    grid += [f"button,{12 + 100 * i},745,84,84,{t},gold,-,0" for i, t in enumerate(T)]
    home(";".join(grid), "w-1-themes")
    if tap("Aufnahme starten"): time.sleep(3); shot("w-2-recording"); tap("Aufnahme beenden"); time.sleep(3)
    # Following, own colors, a cream background from before, and the usual dark one.
    home("list,8,50,395,170,custom,gold,-,0;list,8,230,395,170,custom,gold,8FC7FF/FFC46B/1C2A44,0;list,8,410,395,170,custom,gold,F1E6CF,25;list,8,590,395,170,dark,gold,-,25;tile,12,775,84,84,custom,gold,-,0;tile,112,775,84,84,custom,gold,8FC7FF/FFC46B/1C2A44,0;tile,212,775,84,84,custom,gold,F1E6CF,25;tile,312,775,84,84,system,red,-,25", "w-3-custom")
    ids = re.findall(r"widget (\d+) bound", adb("logcat -d -s SHOTS", check=False).decode())[-8:]
    # Another color in the app: only the first ones follow.
    adb(f"am start -W -n {APP}/app.jotter.MainActivity"); time.sleep(4)
    if tap("Weitere Optionen") and tap("Einstellungen") and tap("UI Theme"):
        tap("Hintergrundfarbe"); shot("w-4-app-before"); tap("#4E1C28"); time.sleep(3); shot("w-4-app")
    adb(f"am start -W -n {APP}/app.jotter.widget.ShotsActivity"); time.sleep(4); shot("w-5-followed")
    print("LABELS", adb("dumpsys activity activities | grep -i -E 'Hist|topResumed' | head", check=False).decode()[:900])
    def settings(n, name):
        adb(f"am start -W -n {APP}/app.jotter.widget.WidgetConfigActivity --ei appWidgetId {ids[n]}"); time.sleep(5); shot(name + "-top")
        adb("input swipe 540 2000 540 1100 600"); time.sleep(2); shot(name)
    def down(): adb("input swipe 540 1900 540 1200 600"); time.sleep(1.5)
    def up(): adb("input swipe 540 1300 540 1900 600"); time.sleep(1.5)
    settings(0, "w-6-list-follows"); down(); shot("w-6-colors")
    if tap("Hintergrundfarbe", last=True): down(); shot("w-7-picker"); tap("#1F3A2E"); time.sleep(1); shot("w-7-own"); tap("Hintergrundfarbe", last=True)
    up(); shot("w-7-own-text")
    tap("Tinte"); time.sleep(1); shot("w-7-ink"); tap("Eigene Farben"); time.sleep(1); shot("w-7-own-again")
    tap("Speichern"); time.sleep(3)
    adb(f"am start -W -n {APP}/app.jotter.widget.ShotsActivity"); time.sleep(5); shot("w-8-saved-own")
    settings(0, "w-8-reopened"); down(); up(); tap("Wie in der App"); time.sleep(1); shot("w-9-reset"); tap("Speichern"); time.sleep(3)
    adb(f"am start -W -n {APP}/app.jotter.widget.ShotsActivity"); time.sleep(5); shot("w-9-saved-reset")
    print("PREFS", adb(f"cat /data/data/{APP}/shared_prefs/jotter_widgets.xml", check=False).decode()[:200].replace("\n", " "))
    print("CRASH", adb("logcat -d -b crash", check=False).decode(errors="replace")[:4000])


def start(look, theme, done=True):
    adb(f"am force-stop {APP}")
    prefs("jotter_welcome", '<boolean name="done" value="true" />' if done else "")
    prefs("jotter_settings", f'<string name="look">{look}</string><string name="theme">{theme}</string><int name="levels" value="2" />')
    prefs("jotter_stars", f'<string name="{names[2].lower()}">1|{int(time.time() * 1000)}</string>')
    adb(f"am start -W -n {APP}/app.jotter.MainActivity"); time.sleep(7); bar(); time.sleep(1)


def feather():
    """The feather in the app (header, first start, empty list) and in both widgets on many backgrounds."""
    adb("cmd uimode night yes")
    for look, theme in (("classic", "dark"), ("classic", "light"), ("modern", "dark"), ("modern", "light"), ("classic", "aurora"), ("classic", "sage"), ("classic", "ink")):
        start(look, theme); shot(f"app-{look}-{theme}")
    for theme in ("dark", "light"):
        start("modern", theme, done=False); shot(f"welcome-{theme}")
    start("classic", "dark")
    adb(f"appwidget grantbind --package {APP} --user 0")
    def home(spec, name):
        adb(f"am start -W -S -n {APP}/app.jotter.widget.ShotsActivity --es widgets '{spec}'"); time.sleep(9); shot(name)
    G = "D9A441/D9A441/"
    looks = [("dark", "-", 25), ("light", "-", 25), ("aurora", "-", 0), ("sage", "-", 0), ("custom", G + "F1E6CF", 0), ("custom", G + "4E1C28", 0), ("custom", G + "D9A441", 0), ("custom", "7CA8FF/8FC7FF/7F8790", 0)]
    grid = [f"list,{8 + 200 * (i % 2)},{50 + 118 * (i // 2)},192,110,{t},gold,{own},{see}" for i, (t, own, see) in enumerate(looks)]
    grid += [f"tile,{12 + 100 * (i % 4)},{530 + 92 * (i // 4)},84,84,{t},gold,{own},{see}" for i, (t, own, see) in enumerate(looks)]
    grid += ["list,8,720,395,160,system,gold,-,25"]
    adb("logcat -c", check=False)
    home(";".join(grid), "w-grid")
    if tap("Aufnahme starten"): time.sleep(3); shot("w-recording"); tap("Aufnahme beenden"); time.sleep(3)
    adb("cmd uimode night no"); time.sleep(6); shot("w-grid-system-light")
    adb("cmd uimode night yes"); time.sleep(3)
    adb(f"rm -rf {FOLDER}/*"); start("modern", "dark"); shot("empty-dark")
    start("modern", "light"); shot("empty-light")
    print("CRASH", adb("logcat -d -b crash", check=False).decode(errors="replace")[:4000])


try:
    {"feather": feather, "widgets": widgets, "themes": themes, "pictures": pictures, "function": function, "undo": undo, "record": record}[sys.argv[1]]()
finally:
    for f in sorted(os.listdir(OUT)):
        p = f"{OUT}/{f}"
        subprocess.run(["pngquant", "--force", "--output", p, "--quality", "85-100", p])
        print(f"@@FILE {f}")
        data = base64.b64encode(open(p, "rb").read()).decode()
        for i in range(0, len(data), 4000):
            print("@@" + data[i:i + 4000])
        print("@@END", flush=True)
