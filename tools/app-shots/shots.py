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


# A microphone that hears a voice.
subprocess.run("pulseaudio --start --exit-idle-time=-1; pactl load-module module-null-sink sink_name=voice; pactl set-default-source voice.monitor; pactl set-default-sink voice", shell=True)
emulator = subprocess.Popen([SDK + "/emulator/emulator", "-avd", "p", "-no-window", "-gpu", "swiftshader_indirect", "-no-snapshot", "-no-boot-anim", "-allow-host-audio", "-memory", "4096", "-cores", "4"],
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


for look in ("modern", "classic"):
    for theme in ("light", "dark"):
        adb(f"am force-stop {APP}")
        prefs("jotter_welcome", '<boolean name="done" value="true" />')
        prefs("jotter_settings", f'<string name="look">{look}</string><string name="theme">{theme}</string><int name="levels" value="2" />')
        now = int(time.time() * 1000)
        prefs("jotter_stars", f'<string name="{names[2].lower()}.m4a">1|{now}</string>')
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
        if tap("Aufnehmen" if look == "modern" else "Aufnahme starten"):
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

for f in sorted(os.listdir(OUT)):
    p = f"{OUT}/{f}"
    subprocess.run(["pngquant", "--force", "--output", p, "--quality", "85-100", p])
    print(f"@@FILE {f}")
    data = base64.b64encode(open(p, "rb").read()).decode()
    for i in range(0, len(data), 4000):
        print("@@" + data[i:i + 4000])
    print("@@END", flush=True)
