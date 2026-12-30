"""Temporary: pictures of the real app in an emulator with made-up notes, in both styles and both themes."""
import base64, datetime, os, re, subprocess, sys, time
import xml.etree.ElementTree as ET

SDK = os.environ["ANDROID_HOME"]
ADB = SDK + "/platform-tools/adb"
APP = "app.jotter"
OUT = "/tmp/shots"
os.makedirs(OUT, exist_ok=True)


def sh(cmd, check=True, data=None):
    for attempt in range(5):
        r = subprocess.run(cmd, shell=isinstance(cmd, str), input=data, capture_output=True, timeout=180)
        if not (r.returncode and cmd[0] == ADB and re.search(rb"offline|not found|no devices|closed", r.stderr)):
            break
        print("ADB", r.stderr.decode().strip(), "emulator ended:", emulator.poll(), flush=True)
        if emulator.poll() is not None:
            print(open("/tmp/emu.log").read()[-3000:], flush=True)
            break
        subprocess.run([ADB, "reconnect", "offline"], capture_output=True, timeout=60); time.sleep(8)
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
    open(f"{OUT}/{name}.png", "wb").write(sh([ADB, "exec-out", "screencap", "-p"]))


def back():
    adb("input keyevent 4"); time.sleep(1.5)


def files():
    return sorted(adb(f"ls -l {FOLDER}").decode().splitlines())



def start(wait=5):
    adb(f"am start -W -n {APP}/.MainActivity"); time.sleep(wait)


def put(src, name):
    sh([ADB, "push", src, f"{FOLDER}/{name}"]); adb(f"chown -R {uid} {FOLDER}", check=False)


def look(name, theme):
    """Sets style and theme and keeps the other settings."""
    path = f"/data/data/{APP}/shared_prefs/jotter_settings.xml"
    old = adb(f"cat {path}", check=False).decode()
    body = old[old.index("<map>") + 5:old.index("</map>")] if "<map>" in old else ""
    body = re.sub(r'\s*<string name="(look|theme)">[^<]*</string>', "", body)
    prefs("jotter_settings", body + f'<string name="look">{name}</string><string name="theme">{theme}</string>')


def page():
    """What the screen says, without the status bar."""
    return [t or d for t, d, b in nodes() if (t or d) and b[1] > 100]


SAY = ("Im Frühjahr will ich das Hochbeet neu aufbauen, diesmal mit Lärchenholz. Vorne kommen die Kräuter hin, dahinter Tomaten und Zucchini. "
       "An der Südseite könnte noch eine Bank stehen, dann hat man abends die Sonne. Die Regentonne muss näher ans Beet. "
       "Danach möchte ich den alten Zaun reparieren und die Pfosten neu streichen. Für das Wochenende brauchen wir Brot, Milch, Kaffee und Zitronen. "
       "Das Auto ist am Donnerstag fertig, die Bremsen vorne werden getauscht. Am Abend rufe ich meine Schwester an und frage nach dem Buch. ")


def live(style):
    adb(f"am force-stop {APP}"); adb(f"rm -rf {FOLDER}/*")
    start(); tap("Modell laden und loslegen")
    begun = time.time()
    while time.time() - begun < 420:
        if b"tokens.txt" in adb(f"ls /data/data/{APP}/no_backup/speech/parakeet-v3", check=False) and not any("%" in t for t in page()):
            break
        time.sleep(4)
    print("MODEL", round(time.time() - begun), "s", flush=True)
    tap("Loslegen"); time.sleep(2)
    adb(f"am force-stop {APP}"); look(style, "dark" if style == "classic" else "light")
    open("/tmp/say.txt", "w").write(SAY * 3)
    sh(["espeak-ng", "-v", "de", "-s", "130", "-f", "/tmp/say.txt", "-w", "/tmp/long.wav"])
    sh(["ffmpeg", "-y", "-loglevel", "error", "-i", "/tmp/long.wav", "-ar", "44100", "-c:a", "aac", "-b:a", "96k", "/tmp/long.m4a"])
    sh(["ffmpeg", "-y", "-loglevel", "error", "-f", "lavfi", "-t", "8", "-i", "anullsrc=r=44100:cl=mono", "-c:a", "aac", "-b:a", "96k", "/tmp/silent.m4a"])
    put("/tmp/silent.m4a", f"{today} 0815.m4a"); time.sleep(2)
    put("/tmp/long.m4a", f"{today} 0940.m4a")   # the newest is worked on first
    time.sleep(4)
    adb("logcat -c", check=False)
    start(1); tap(f"{today} 0940")
    begun, last, n, moved = time.time(), None, 0, False
    while time.time() - begun < 300:
        now = page()
        text = max(now, key=len, default="")
        if now != last:
            n += 1
            print("LIVE", round(time.time() - begun), "s", len(text), "Vorläufiger Text, noch in Arbeit" in now, [t[:60] for t in now], files()[-3:], flush=True)
            if n < 14: shot(f"{style}-{n:02}")
        if len(text) > 700 and "Vorläufiger Text, noch in Arbeit" in now and not moved:
            moved = True
            adb("input swipe 500 1500 500 1100 400"); time.sleep(1); shot(f"{style}-scrolled")
        last = now
        if any(f.endswith(".txt") for f in files()) and "Vorläufiger Text, noch in Arbeit" not in now:
            break
    time.sleep(2); shot(f"{style}-done"); print("DONE", page(), files(), flush=True)
    time.sleep(8); print("SILENT GONE", files())
    # Once more, now over the transcript that is there, and a silent recording that is open while it is sorted out.
    back(); put("/tmp/silent.m4a", f"{today} 1015.m4a"); time.sleep(4)
    adb("input keyevent 3"); time.sleep(1); start(0.3)
    begun = time.time(); tap(f"{today} 1015")
    for i in range(8):
        now = page(); print("SORTED OUT", round(time.time() - begun), "s", now, flush=True)
        if any("keine Sprache" in t for t in now): shot(f"{style}-silent"); break
    print("CRASH", adb("logcat -d -b crash", check=False).decode(errors="replace")[:4000])


def gone(size):
    def again():
        adb("input keyevent 3"); time.sleep(1); start(2)
    def fresh(*which):
        adb(f"am force-stop {APP}"); adb(f"rm -rf {FOLDER}/*")
        for i in which:
            for e in ("m4a", "txt"): put(f"/tmp/notes/{names[i]}.{e}", f"{names[i]}.{e}")
        prefs("jotter_welcome", '<boolean name="done" value="true" />')
        prefs("jotter_settings", '<string name="look">' + ("modern" if size == "phone-modern" else "classic") + '</string><string name="theme">dark</string><int name="levels" value="2" />')
        start(6)
    if size == "tablet":
        adb("wm size 1280x800"); adb("wm density 160"); time.sleep(4)
    fresh(0, 1, 2)
    tap(NOTES[0][2]); shot(f"g-{size}-1-open")
    new = names[0].replace(NOTES[0][2], "Hochbeet und Bank")
    for e in ("m4a", "txt"): adb(f"mv '{FOLDER}/{names[0]}.{e}' '{FOLDER}/{new}.{e}'")
    again(); print("RENAMED", size, page()); shot(f"g-{size}-2-renamed")
    adb(f"echo 'Neuer Text von einem anderen Gerät.' > '{FOLDER}/{new}.txt'")
    again(); print("TEXT", size, page())
    adb(f"rm '{FOLDER}/{new}.m4a' '{FOLDER}/{new}.txt'")
    again(); shot(f"g-{size}-3-gone"); print("GONE", size, page())
    time.sleep(6)
    tap(NOTES[1][2]); tap("Transkript"); adb("input text Getippt"); time.sleep(1); adb("input keyevent 111")
    print("TYPED", size, page())
    adb(f"rm '{FOLDER}/{names[1]}.m4a' '{FOLDER}/{names[1]}.txt'")
    again(); shot(f"g-{size}-4-typed"); print("TYPED GONE", size, page())
    time.sleep(8)
    # The last one: the folder is empty then.
    tap(NOTES[2][2]); adb(f"rm '{FOLDER}/{names[2]}.m4a' '{FOLDER}/{names[2]}.txt'")
    again(); print("LAST GONE", size, page())
    print("CRASH", adb("logcat -d -b crash", check=False).decode(errors="replace")[:4000])


try:
    live(sys.argv[1][5:]) if sys.argv[1].startswith("live") else gone(sys.argv[1][5:])
finally:
    for f in sorted(os.listdir(OUT)):
        p = f"{OUT}/{f}"
        subprocess.run(["pngquant", "--force", "--output", p, "--quality", "85-100", p])
        print(f"@@FILE {f}")
        data = base64.b64encode(open(p, "rb").read()).decode()
        for i in range(0, len(data), 4000):
            print("@@" + data[i:i + 4000])
        print("@@END", flush=True)
