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
for _ in range(12):
    sh([ADB, "root"], check=False); time.sleep(4); sh([ADB, "wait-for-device"], check=False)
    if adb("id -u", check=False).strip() == b"0": break
for s in ("window_animation_scale", "transition_animation_scale", "animator_duration_scale"):
    adb(f"settings put global {s} 0")
adb("settings put system time_12_24 24")
adb("settings put global sysui_demo_allowed 1")
sh([ADB, "install", "-g", "android/app/build/outputs/apk/debug/app-debug.apk"])
adb(f"cmd locale set-app-locales {APP} --user 0 --locales de-DE")
adb("setprop persist.sys.timezone Europe/Berlin", check=False)

today = datetime.datetime.now(datetime.timezone(datetime.timedelta(hours=1))).date()
FOLDER = f"/sdcard/Android/data/{APP}/files/Notes"
adb(f"am start -W -n {APP}/.MainActivity"); time.sleep(6)
sh([ADB, "exec-out", "screencap", "-p"])
open(f"{OUT}/0-start.png", "wb").write(sh([ADB, "exec-out", "screencap", "-p"]))
adb(f"am force-stop {APP}")
adb(f"mkdir -p {FOLDER}")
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



def note(name, seconds):
    sh(["espeak-ng", "-v", "en-us", "-s", "130", "-w", "/tmp/a.wav", "Tomorrow I want to buy bread, milk and coffee. Then I will call the garage about the car."])
    sh(["ffmpeg", "-y", "-loglevel", "error", "-stream_loop", "-1", "-i", "/tmp/a.wav", "-t", str(seconds), "-ar", "44100", "-c:a", "aac", "-b:a", "96k", "/tmp/raw.m4a"])
    sh([ADB, "push", "-a", "/tmp/raw.m4a", f"{FOLDER}/{name}.m4a"])
    adb(f"touch -d '{today}T05:00:00' '{FOLDER}/{name}.m4a'"); adb(f"chown -R {uid} {FOLDER}", check=False)


T0 = time.time()
def say(*a): print(f"[{time.time() - T0:6.1f}]", *a, flush=True)
def heard(): return re.findall(r"(\d\d:\d\d:\d\d\.\d+).*HEAR\s*: (.*)", adb("logcat -d -s HEAR:I", check=False).decode())
def names(): return [f.split(" ", 7)[-1] if " " in f else f for f in files()]
def open_app(): adb(f"am start -W -n {APP}/.MainActivity")
def home(): adb("input keyevent 3")
def toggle(): say("TOGGLE", adb(f"am start-foreground-service -n {APP}/.audio.RecordingService -a app.jotter.record.TOGGLE", check=False).decode().strip())
def state(): return adb(f"dumpsys activity processes {APP} | grep -iE 'isFrozen|curProcState|mCurProcState|setProcState' | head -4", check=False).decode().split()
def wait(what, seconds):
    begun = time.time()
    while time.time() - begun < seconds:
        if what(): return round(time.time() - begun)
        time.sleep(1.5)
    return None
def settings(extra):
    prefs("jotter_welcome", '<boolean name="done" value="true" />')
    prefs("jotter_settings", f'<string name="look">classic</string><string name="theme">dark</string><int name="levels" value="2" />{extra}')
def texts(): return [n for n in names() if n.endswith(".txt")]
def fresh(extra):
    adb(f"am force-stop {APP}"); adb(f"rm -rf {FOLDER}/*"); adb("logcat -c", check=False); settings(extra)
def crash(): say("CRASH", adb("logcat -d -b crash", check=False).decode(errors="replace")[:3000]); say("LOG", adb("logcat -d -s JotterWear:* JotterRecorder:* Jotter:*", check=False).decode()[-2500:])



def log(): return [l.split("): ", 1)[1].strip() for l in adb("logcat -d -v time -s TRIAL:I", check=False).decode().splitlines() if "I/TRIAL" in l and "): " in l]
def lines(): return adb("logcat -d -v time -s TRIAL:I JotterWear:* Jotter:I", check=False).decode()
def watch(): adb(f"am broadcast --include-stopped-packages -n {APP}/.data.TrialReceiver", check=False)
def up(n): return lambda: len([l for l in log() if l.startswith("UPLOADED")]) > n
SET = '<int name="drivePollBackground" value="0" />'
def kill(): adb(f"kill -9 $(pidof {APP})", check=False); time.sleep(2)
def awake():
    adb("dumpsys deviceidle unforce", check=False); adb("cmd power set-mode 0", check=False); adb("dumpsys battery reset", check=False)
    adb("input keyevent 224"); adb("wm dismiss-keyguard", check=False); time.sleep(3)
def doze():
    adb("dumpsys battery unplug"); adb("input keyevent 223"); time.sleep(3); say("doze", adb("dumpsys deviceidle force-idle", check=False).decode().strip())
GROUPS = {'a': ['watch, app minimized', 'watch, app dead', 'widget, app dead', 'watch, minimized, doze'], 'b': ['watch, dead, doze', 'widget, dead, doze', 'watch, dead, doze, bucket rare', 'watch, dead, battery saver'], 'c': ['watch, dead, no network, then network', 'widget, dead, no network, then network']}
def case(name, prepare, record, limit=110, during=None):
    if name not in GROUPS[sys.argv[2]]: return
    awake(); adb(f"am force-stop {APP}"); adb(f"rm -rf {FOLDER}/*"); settings(SET); prefs("jotter_drive", '<boolean name="enabled" value="true" />')
    open_app(); time.sleep(6); home(); time.sleep(3)
    prepare(); adb("logcat -c", check=False); time.sleep(1)
    begun = time.time(); record(); 
    if during: during(); begun = time.time()
    took = wait(up(0), limit)
    say("RESULT", sys.argv[1], name, "uploaded after", took, "s"); print(lines()[-1800:], flush=True)
def widget(): toggle(); time.sleep(4); toggle()
def offline(): adb("cmd connectivity airplane-mode enable"); time.sleep(6)
def online(): time.sleep(25); adb("cmd connectivity airplane-mode disable")

def sync():
    say("ANDROID", adb("getprop ro.build.version.sdk").decode().strip())
    sh(["espeak-ng", "-v", "en-us", "-w", "/tmp/a.wav", "Tomorrow I want to buy bread, milk and coffee."])
    sh(["ffmpeg", "-y", "-loglevel", "error", "-i", "/tmp/a.wav", "-ar", "44100", "-c:a", "aac", "/tmp/raw.m4a"])
    sh([ADB, "push", "/tmp/raw.m4a", f"/data/data/{APP}/files/sample.m4a"]); adb(f"chown {uid}:{uid} /data/data/{APP}/files/sample.m4a; restorecon -R /data/data/{APP}/files")
    case("watch, app minimized", lambda: None, watch)
    case("watch, app dead", kill, watch)
    case("widget, app dead", kill, widget)
    case("watch, minimized, doze", doze, watch)
    case("watch, dead, doze", lambda: (kill(), doze()), watch)
    case("widget, dead, doze", lambda: (kill(), doze()), widget)
    case("watch, dead, doze, bucket rare", lambda: (kill(), adb(f"am set-standby-bucket {APP} rare"), doze()), watch)
    case("watch, dead, battery saver", lambda: (kill(), adb("dumpsys battery unplug"), adb("cmd power set-mode 1"), adb("input keyevent 223"), time.sleep(8)), watch)
    case("watch, dead, no network, then network", lambda: (kill(), offline()), watch, 150, online)
    case("widget, dead, no network, then network", lambda: (kill(), offline()), widget, 150, online)
    crash()


try:
    sync()
finally:
    awake()
