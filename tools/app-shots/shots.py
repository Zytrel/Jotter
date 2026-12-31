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


def bglocal():
    adb(f"am force-stop {APP}"); adb(f"rm -rf {FOLDER}/*"); open_app(); time.sleep(5)
    tap("Modell laden und loslegen"); begun = time.time()
    while time.time() - begun < 420:
        t = [t for t, d, b in nodes() if t]
        if not any("%" in x for x in t) and time.time() - begun > 20: break
        time.sleep(5)
    say("MODEL", round(time.time() - begun))
    phone = '<boolean name="onDevice" value="true" />'
    fresh(phone)
    say("L1 leave during a transcription, another one waits")
    note(f"{today} 0930", 10); adb(f"touch -d '{today}T04:00:00' '{FOLDER}/{today} 0930.m4a'"); note(f"{today} 0940", 900)
    open_app(); say("first piece after", wait(lambda: heard(), 90)); time.sleep(2)
    home(); say("HOME, pieces", len(heard()), state()); time.sleep(15); say("15 s later, pieces", len(heard()), "texts", texts(), state())
    say(adb("dumpsys activity services app.jotter | grep -iE 'ServiceRecord|isForeground'", check=False).decode())
    say("text after", wait(lambda: any("0940" in t for t in texts()), 200), state()); time.sleep(25); say("the other one", names(), len(heard()))
    say("L2 a recording from the widget while the app is minimized"); n = len(heard()); toggle(); time.sleep(4); toggle(); time.sleep(20)
    say("new pieces", len(heard()) - n, names())
    open_app(); say("texts for the waiting ones after", wait(lambda: any("0930" in t for t in texts()), 90)); time.sleep(3); say(names())
    say("L3 app not running: widget recording, and a waiting one")
    fresh(phone); note(f"{today} 0941", 10); toggle(); time.sleep(4); toggle(); time.sleep(25)
    say("pieces", heard(), names())
    open_app(); say("text after", wait(lambda: any("0941" in t for t in texts()), 90)); time.sleep(3); say(names()); shot("l3")
    say("L4 re-transcribe, leaving with the screen off")
    fresh(phone); note(f"{today} 0942 - Garage", 400); sh([ADB, "shell", f"echo old > '{FOLDER}/{today} 0942 - Garage.txt'"]); adb(f"chown -R {uid} {FOLDER}", check=False)
    open_app(); time.sleep(6); tap("Garage"); time.sleep(3); tap("Weitere Optionen"); tap("Retranskribieren"); shot("l4")
    say("first piece after", wait(lambda: heard(), 60)); adb("input keyevent 223")
    say("new text after", wait(lambda: "garage" in adb(f"cat {FOLDER}/*.txt").decode(), 150), len(heard()))
    crash()


def bgcloud():
    import http.server, threading
    log = []; delay = [25]
    class H(http.server.BaseHTTPRequestHandler):
        protocol_version = "HTTP/1.1"
        def do_POST(self):
            self.rfile.read(int(self.headers.get("Content-Length") or 0)) if self.headers.get("Content-Length") else self.chunks()
            log.append(self.path); say("SERVER got", self.path); time.sleep(delay[0])
            out = b'{"text": "Tomorrow I want to buy bread, milk and coffee."}'
            try:
                self.send_response(200); self.send_header("Content-Type", "application/json"); self.send_header("Content-Length", str(len(out))); self.end_headers(); self.wfile.write(out); self.wfile.flush(); say("SERVER answered")
            except Exception as e: say("SERVER client gone", e)
        def chunks(self):
            while (n := int(self.rfile.readline().strip() or b"0", 16)): self.rfile.read(n + 2)
            self.rfile.readline()
        def do_GET(self):
            self.send_response(404); self.send_header("Content-Length", "0"); self.end_headers()
        def log_message(self, *a): pass
    threading.Thread(target=http.server.ThreadingHTTPServer(("127.0.0.1", 8000), H).serve_forever, daemon=True).start()
    sh([ADB, "reverse", "tcp:8000", "tcp:8000"])
    cloud = '<boolean name="useCloud" value="true" /><string name="provider">custom</string><string name="customUrl">http://localhost:8000/v1</string><string name="transcribeModel">x</string>'
    say("C1 app not running: widget recording"); fresh(cloud); toggle(); time.sleep(4); toggle()
    say("text after", wait(texts, 90), names(), state())
    say("C2 leave during the request"); fresh(cloud); note(f"{today} 0940", 8); delay[0] = 40; log.clear()
    open_app(); say("request after", wait(lambda: log, 40)); home(); time.sleep(20); say("state", state())
    say("text after", wait(texts, 90), names(), "requests", len(log)); shot("c2")
    say("C3 minimized, screen off, widget recording"); delay[0] = 25; n = len(texts()); adb("input keyevent 223"); toggle(); time.sleep(4); toggle()
    say("text after", wait(lambda: len(texts()) > n, 90), names())
    say("C4 the same without a network, then with one"); n = len(texts()); adb("input keyevent 224"); adb("svc wifi disable; svc data disable"); time.sleep(5); toggle(); time.sleep(4); toggle(); time.sleep(30)
    say("offline", len(texts()) - n, names()); adb("svc wifi enable; svc data enable"); say("text after", wait(lambda: len(texts()) > n, 150), names())
    say("C5 doze"); n = len(texts()); adb("dumpsys battery unplug"); adb("input keyevent 223"); time.sleep(2); say(adb("dumpsys deviceidle force-idle", check=False).decode().strip()); toggle(); time.sleep(4); toggle()
    say("text after", wait(lambda: len(texts()) > n, 120), names())
    crash()


try:
    {"bglocal": bglocal, "bgcloud": bgcloud}[sys.argv[1]]()
finally:
    for f in sorted(os.listdir(OUT)):
        p = f"{OUT}/{f}"
        subprocess.run(["pngquant", "--force", "--output", p, "--quality", "85-100", p])
        print(f"@@FILE {f}")
        data = base64.b64encode(open(p, "rb").read()).decode()
        for i in range(0, len(data), 4000):
            print("@@" + data[i:i + 4000])
        print("@@END", flush=True)
