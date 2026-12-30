"""Temporary: pictures of the real app in an emulator with made-up notes, in both styles and both themes."""
import base64, datetime, os, re, subprocess, sys, time
import xml.etree.ElementTree as ET

SDK = os.environ["ANDROID_HOME"]
ADB = SDK + "/platform-tools/adb"
APP = "app.jotter"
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
adb(f"am start -W -n {APP}/.MainActivity"); time.sleep(6)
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
    adb(f"am start -W -n {APP}/.MainActivity"); time.sleep(5)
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
    adb(f"am start -W -n {APP}/.MainActivity")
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
                adb(f"am start -W -n {APP}/.MainActivity"); time.sleep(6)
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
            adb(f"am start -W -n {APP}/.MainActivity"); time.sleep(8); bar(); time.sleep(1)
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
        adb(f"am start -W -n {APP}/.MainActivity"); time.sleep(8); bar(); time.sleep(1)
        shot(f"r-{theme}-list")
        tap("Aufnahme starten"); time.sleep(4); shot(f"r-{theme}-record")
        tap("Verwerfen"); shot(f"r-{theme}-discard"); tap("Verwerfen", last=True); shot(f"r-{theme}-after")


def buttons():
    """The round buttons of the player and of the recording page: every theme, both styles, a pressed one, the tablet row."""
    def c(v): return int(v, 16) - (1 << 32)
    def own(p, b): return f'<int name="primaryColor" value="{c(p)}" /><int name="secondaryColor" value="{c(p)}" /><int name="backgroundColor" value="{c(b)}" />'
    cases = [("classic", "dark", ""), ("classic", "light", ""), ("classic", "custom", own("FF8FC7FF", "FF1C2A44")), ("classic", "custom", own("FF4E1C28", "FFF1E6CF")),
             ("classic", "custom", own("FFE0B050", "FF7A7A7A")), ("modern", "dark", ""), ("modern", "light", ""), ("classic", "dark", "tablet")]
    for i, (look, theme, extra) in enumerate(cases):
        if i % 2 != int(sys.argv[2]): continue
        adb(f"am force-stop {APP}")
        if extra == "tablet":
            adb("wm density 240"); extra = ""; theme = "dark"
        prefs("jotter_welcome", '<boolean name="done" value="true" />')
        prefs("jotter_settings", f'<string name="look">{look}</string><string name="theme">{theme}</string><int name="levels" value="2" />{extra}')
        adb(f"am start -W -n {APP}/.MainActivity"); time.sleep(8); bar(); time.sleep(1)
        k = f"{i}-{look}-{theme}"
        if tap(NOTES[0][2]):
            time.sleep(4); shot(f"{k}-note")
            if i == 0:
                b = next((b for t, d, b in nodes() if "5" in (d or "") and b[1] > 1500), None)
                print("SKIP", b, [(d, b) for t, d, b in nodes() if d])
                if b:
                    x, y = (b[0] + b[2]) // 2, (b[1] + b[3]) // 2
                    p = subprocess.Popen([ADB, "shell", f"input swipe {x} {y} {x} {y} 2500"]); time.sleep(1.2); shot(f"{k}-pressed"); p.wait()
            back()
        if tap("Aufnahme starten"):
            time.sleep(3); shot(f"{k}-record")
            tap("Verwerfen"); tap("Verwerfen", last=True)
        crash = adb("logcat -d -b crash", check=False).decode(errors="replace")
        if crash.strip(): print("CRASH", k, crash[:4000])


def scroll():
    adb("input swipe 540 1900 540 500 600"); time.sleep(1.5)


def cloud():
    """The page Settings > Transcription with the providers that the settings need."""
    B = lambda n, v: f'<boolean name="{n}" value="{str(v).lower()}" />'
    two = '<string name="provider">groq</string><string name="textProvider">gemini</string>'
    cases = [
        ("classic-dark-en-cloud-titles", "en-US", "classic", "dark", B("useCloud", True) + B("cloudTitles", True) + two),
        ("modern-light-de-phone-both", "de-DE", "modern", "light", B("onDevice", True) + B("cloudTitles", True) + B("cloudLong", True) + two),
        ("classic-light-de-default", "de-DE", "classic", "light", B("onDevice", True)),
        ("modern-dark-en-one-provider", "en-US", "modern", "dark", B("useCloud", True) + B("cloudTitles", True) + '<string name="provider">groq</string><string name="textProvider">groq</string>'),
        ("migrated-classic-dark-de", "de-DE", "classic", "dark", B("useCloud", True) + two),
    ]
    for k, lang, look, theme, extra in cases:
        adb(f"am force-stop {APP}")
        adb(f"cmd locale set-app-locales {APP} --user 0 --locales {lang}")
        prefs("jotter_welcome", '<boolean name="done" value="true" />')
        prefs("jotter_settings", f'<string name="look">{look}</string><string name="theme">{theme}</string><int name="levels" value="2" />{extra}')
        adb(f"cmd uimode night {'yes' if theme == 'dark' else 'no'}")
        adb(f"am start -W -n {APP}/.MainActivity"); time.sleep(8); bar(); time.sleep(1)
        de = lang == "de-DE"
        if look == "classic": tap("Weitere Optionen" if de else "More options")
        tap("Einstellungen" if de else "Settings"); shot(f"c-{k}-0")
        tap("Transkription" if de else "Transcription"); shot(f"c-{k}-1")
        scroll(); shot(f"c-{k}-2"); scroll(); shot(f"c-{k}-3")
        crash = adb("logcat -d -b crash", check=False).decode(errors="replace")
        if crash.strip(): print("CRASH", k, crash[:4000])
    print("SAVED", adb(f"cat /data/data/{APP}/shared_prefs/jotter_settings.xml").decode()[:3000])


def long():
    """Short recordings on the phone, long ones to the service: here an own server that nobody answers at."""
    adb(f"am force-stop {APP}"); adb(f"rm -f {FOLDER}/*")
    adb(f"am start -W -n {APP}/.MainActivity"); time.sleep(5)
    tap("Modell laden und loslegen"); begun = time.time()
    while time.time() - begun < 420:
        texts = [t for t, d, b in nodes() if t]
        if not any("%" in t for t in texts) and time.time() - begun > 20: break
        time.sleep(5)
    print("MODEL", round(time.time() - begun), adb(f"ls -l /data/data/{APP}/no_backup/speech/parakeet-v3", check=False).decode(), flush=True)
    adb(f"am force-stop {APP}")
    sh(["espeak-ng", "-v", "en-us", "-s", "130", "-w", "/tmp/a.wav", "Tomorrow I want to buy bread, milk and coffee. Then I will call the garage about the car."])
    for name, seconds in (("0940", 8), ("0950", 125)):
        sh(["ffmpeg", "-y", "-loglevel", "error", "-stream_loop", "-1", "-i", "/tmp/a.wav", "-t", str(seconds), "-ar", "44100", "-c:a", "aac", "-b:a", "96k", "/tmp/raw.m4a"])
        sh([ADB, "push", "/tmp/raw.m4a", f"{FOLDER}/{today} {name}.m4a"])
    adb(f"chown -R {uid} {FOLDER}", check=False)
    def run(title, extra, seconds):
        adb(f"am force-stop {APP}"); adb("logcat -c", check=False)
        prefs("jotter_welcome", '<boolean name="done" value="true" />')
        prefs("jotter_settings", f'<string name="look">classic</string><string name="theme">dark</string><int name="levels" value="2" /><boolean name="onDevice" value="true" />{extra}')
        adb(f"am start -W -n {APP}/.MainActivity"); time.sleep(seconds)
        print("RUN", title, *files(), sep="\n  ", flush=True); shot("l-" + title)
    run("1-long-to-server", '<boolean name="cloudLong" value="true" /><string name="provider">custom</string><string name="customUrl">https://127.0.0.1:9/v1</string>', 60)
    if tap("09:50") or tap(f"{today} 0950"): time.sleep(3); shot("l-1-note")
    run("2-no-key", '<boolean name="cloudLong" value="true" /><string name="provider">groq</string>', 90)
    print("CRASH", adb("logcat -d -b crash", check=False).decode(errors="replace")[:4000])


def ways():
    """Both ways, the move of the old setting, and the live preview, which only runs with "On the phone"."""
    B = lambda n, v: f'<boolean name="{n}" value="{str(v).lower()}" />'
    two = '<string name="provider">groq</string><string name="textProvider">gemini</string>'
    def stored(): return sorted(re.findall(r'name="(onDevice|useCloud|cloudLong|phoneCloudLong|livePreview)" value="(\w+)"', adb(f"cat /data/data/{APP}/shared_prefs/jotter_settings.xml").decode()))
    def page(de, look):
        adb(f"am start -W -n {APP}/.MainActivity"); time.sleep(8); bar(); time.sleep(1)
        if look == "classic": tap("Weitere Optionen" if de else "More options")
        tap("Einstellungen" if de else "Settings"); tap("Transkription" if de else "Transcription")
    for k, lang, look, theme, extra in [
        ("moved-classic-dark-en", "en-US", "classic", "dark", B("useCloud", True) + B("cloudLong", True) + B("cloudTitles", True) + B("livePreview", True) + two),
        ("modern-light-de", "de-DE", "modern", "light", B("onDevice", True) + B("phoneCloudLong", True) + B("cloudTitles", True) + B("livePreview", True) + two),
    ]:
        adb(f"am force-stop {APP}"); adb("logcat -c", check=False)
        adb(f"cmd locale set-app-locales {APP} --user 0 --locales {lang}")
        prefs("jotter_welcome", '<boolean name="done" value="true" />')
        prefs("jotter_settings", f'<string name="look">{look}</string><string name="theme">{theme}</string><int name="levels" value="2" />{extra}')
        adb(f"cmd uimode night {'yes' if theme == 'dark' else 'no'}")
        de = lang == "de-DE"
        page(de, look); shot(f"w-{k}-phone-1"); scroll(); shot(f"w-{k}-phone-2")
        adb("input swipe 540 600 540 2100 200"); adb("input swipe 540 600 540 2100 200"); time.sleep(1.5)
        tap("Nur Cloud" if de else "Cloud only"); shot(f"w-{k}-cloud-1"); print("WAY cloud", k, stored(), flush=True)
        scroll(); shot(f"w-{k}-cloud-2")
        adb(f"am force-stop {APP}"); page(de, look); shot(f"w-{k}-cloud-again")
        for way in ("cloud", "phone"):
            if way == "phone":
                tap("Auf dem Handy" if de else "On the phone"); print("WAY phone", k, stored(), flush=True)
            back(); back()
            tap("Aufnahme starten" if de else "Start recording"); time.sleep(5); shot(f"w-{k}-record-{way}")
            print("RECORD", way, sorted({x for n in nodes() for x in n[:2] if x}), flush=True)
            tap("Verwerfen" if de else "Discard"); tap("Verwerfen" if de else "Discard", last=True)
            if way == "cloud":
                adb(f"am force-stop {APP}"); page(de, look)
        crash = adb("logcat -d -b crash", check=False).decode(errors="replace")
        print("CRASH", k, crash[:4000])


try:
    {"ways": ways, "cloud": cloud, "long": long, "buttons": buttons, "pictures": pictures, "function": function, "undo": undo, "record": record}[sys.argv[1]]()
finally:
    for f in sorted(os.listdir(OUT)):
        p = f"{OUT}/{f}"
        subprocess.run(["pngquant", "--force", "--output", p, "--quality", "85-100", p])
        print(f"@@FILE {f}")
        data = base64.b64encode(open(p, "rb").read()).decode()
        for i in range(0, len(data), 4000):
            print("@@" + data[i:i + 4000])
        print("@@END", flush=True)
