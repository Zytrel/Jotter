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


def sound(name, seconds, hour=5):
    """Speech, twelve seconds of silence, speech, then silence at the end: there is something to trim."""
    sh(["espeak-ng", "-v", "en-us", "-s", "130", "-w", "/tmp/a.wav", "Tomorrow I want to buy bread, milk and coffee. Then I will call the garage about the car."])
    sh(["ffmpeg", "-y", "-loglevel", "error", "-stream_loop", "-1", "-i", "/tmp/a.wav", "-t", str(seconds), "-af", "adelay=8000,volume=0.2,apad=pad_dur=20", "-ar", "44100", "-c:a", "aac", "-b:a", "96k", "/tmp/raw.m4a"])
    sh([ADB, "push", "-a", "/tmp/raw.m4a", f"{FOLDER}/{name}.m4a"])
    adb(f"touch -d '{today}T0{hour}:00:00' '{FOLDER}/{name}.m4a'"); adb(f"chown -R {uid} {FOLDER}", check=False)


EDITS = '<boolean name="trimSilence" value="true" /><boolean name="normalizeAudio" value="true" />'
def sizes(): return {n: int(s) for s, n in (l.split("|", 1) for l in adb(f"cd {FOLDER} && stat -c '%s|%n' *.m4a", check=False).decode().splitlines() if "|" in l)}
def size(time): return next((s for n, s in sizes().items() if f" {time}" in n), None)
def editing(): return bool(adb(f"ls -d /data/data/{APP}/cache/audio-edit-*", check=False).strip())
def check(what, ok): say("PASS" if ok else "FAIL", what)
def owed(): return adb(f"cat /data/data/{APP}/shared_prefs/jotter_owed_edits.xml", check=False).decode()
def fresh_edits(extra):
    fresh(extra); adb(f"rm -f /data/data/{APP}/shared_prefs/jotter_owed_edits.xml /data/data/{APP}/shared_prefs/jotter_audio_edits.xml /data/data/{APP}/shared_prefs/jotter_silent.xml")


def server(log, delay):
    import http.server, threading
    class H(http.server.BaseHTTPRequestHandler):
        protocol_version = "HTTP/1.1"
        def do_POST(self):
            if self.headers.get("Content-Length"): self.rfile.read(int(self.headers["Content-Length"]))
            else:
                while (n := int(self.rfile.readline().strip() or b"0", 16)): self.rfile.read(n + 2)
                self.rfile.readline()
            log.append(self.path) if 'transcri' in self.path else None; time.sleep(delay[0])
            out = b'{"text": "Tomorrow I want to buy bread, milk and coffee."}'
            try:
                self.send_response(200); self.send_header("Content-Type", "application/json"); self.send_header("Content-Length", str(len(out))); self.end_headers(); self.wfile.write(out); self.wfile.flush()
            except Exception as e: say("SERVER client gone", e)
        def do_GET(self):
            self.send_response(404); self.send_header("Content-Length", "0"); self.end_headers()
        def log_message(self, *a): pass
    threading.Thread(target=http.server.ThreadingHTTPServer(("127.0.0.1", 8000), H).serve_forever, daemon=True).start()
    sh([ADB, "reverse", "tcp:8000", "tcp:8000"])


def text_of(time): return adb(f"cat {FOLDER}/*' {time}'*.txt", check=False).decode()


def editcloud():
    log = []; delay = [5]; server(log, delay)
    cloud = EDITS + '<boolean name="useCloud" value="true" /><string name="provider">custom</string><string name="customUrl">http://localhost:8000/v1</string><string name="transcribeModel">x</string>'
    say("E1 app not running: the cloud gets the recording as it is, the edit follows at the next opening")
    fresh_edits(cloud); sound(f"{today} 0940", 30); before = size("0940"); toggle(); time.sleep(4); toggle()
    say("text after", wait(lambda: text_of("0940"), 90)); time.sleep(20); say(sizes(), "requests", len(log), owed())
    check("transcribed in the background", bool(text_of("0940"))); check("audio untouched in the background", size("0940") == before)
    n = len(log); text = text_of("0940"); open_app()
    say("edited after", wait(lambda: size("0940") != before, 60)); time.sleep(20); say(names(), "requests", len(log), owed()); shot("e1")
    check("edited at the opening", size("0940") not in (None, before)); check("not sent again", len(log) == n)
    check("same text, one note", text_of("0940") == text and sum(" 0940" in x for x in sizes()) == 1); check("nothing owed", "boolean" not in owed())
    after = size("0940"); home(); time.sleep(3); open_app(); time.sleep(15); check("not edited twice", size("0940") == after and len(log) == n)
    tap("Tomorrow I want to buy bread, milk", last=True); time.sleep(4); shot("e1-note")
    say("E2 left during the first edit: it is finished, the cloud gets the others at once")
    fresh_edits(cloud); log.clear(); sound(f"{today} 0950", 150, 6); sound(f"{today} 0951", 150, 5); a, b = size("0950"), size("0951")
    open_app(); say("editing after", wait(editing, 40)); home(); say("HOME", sizes(), state())
    say("texts after", wait(lambda: len(texts()) >= 2, 240)); time.sleep(25); say(sizes(), "requests", len(log), owed(), state())
    changed = (size("0950") != a) + (size("0951") != b)
    check("exactly one edited in the background", changed == 1); check("both transcribed", len(texts()) == 2); check("two requests", len(log) == 2)
    open_app(); say("other one after", wait(lambda: size("0950") != a and size("0951") != b, 120)); time.sleep(10); say(names(), "requests", len(log), owed())
    check("the other one edited at the opening", size("0950") != a and size("0951") != b); check("still two requests", len(log) == 2)
    say("E3 on screen: edited first, as before"); fresh_edits(cloud); log.clear(); sound(f"{today} 0958", 30); c = size("0958"); open_app()
    say("text after", wait(lambda: text_of("0958"), 60), sizes(), owed()); say("edited after", wait(lambda: size("0958") != c, 60)); time.sleep(8)
    check("edited, transcribed once, nothing owed", size("0958") != c and "boolean" not in owed() and len(log) == 1)
    say("E4 on screen, no older work waiting: edited before it is sent"); open_app(); time.sleep(20); log.clear(); home(); time.sleep(8)
    say("jobs", adb(f"dumpsys jobscheduler {APP} | grep -c 'JOB #'", check=False).decode().strip())
    sound(f"{today} 0959", 30, 4); c = size("0959"); open_app()
    say("request after", wait(lambda: log, 60), "size", size("0959"), "before", c); check("edited before it was sent", size("0959") != c)
    say("text after", wait(lambda: text_of("0959"), 60), owed()); check("sent once", len(log) == 1)
    crash()


def editlocal():
    say("F1 no transcription: a recording in the background is not edited")
    fresh_edits(EDITS); sound(f"{today} 0940", 30); before = size("0940"); toggle(); time.sleep(4); toggle(); time.sleep(30)
    check("audio untouched in the background", size("0940") == before); open_app()
    say("edited after", wait(lambda: size("0940") != before, 60)); check("edited at the opening", size("0940") != before)
    adb(f"am force-stop {APP}"); adb(f"rm -rf {FOLDER}/*"); adb(f"rm -f /data/data/{APP}/shared_prefs/jotter_welcome.xml /data/data/{APP}/shared_prefs/jotter_settings.xml"); open_app(); time.sleep(5)
    tap("Modell laden und loslegen"); begun = time.time()
    while time.time() - begun < 420:
        t = [t for t, d, b in nodes() if t]
        if not any("%" in x for x in t) and time.time() - begun > 20: break
        time.sleep(5)
    say("MODEL", round(time.time() - begun))
    say("F2 transcribed on the phone: left during the first edit")
    fresh_edits(EDITS + '<boolean name="onDevice" value="true" />'); sound(f"{today} 0950", 150, 6); sound(f"{today} 0951", 150, 5); a, b = size("0950"), size("0951")
    open_app(); say("editing after", wait(editing, 40)); home(); say("HOME", sizes(), state())
    say("one edited after", wait(lambda: (size("0950") != a) + (size("0951") != b), 180)); time.sleep(40); say(sizes(), names(), state(), owed())
    check("exactly one edited in the background", (size("0950") != a) + (size("0951") != b) == 1); check("no transcription in the background", not texts())
    open_app(); say("other one after", wait(lambda: size("0950") != a and size("0951") != b, 120)); check("no text before both were edited", not texts())
    say("texts after", wait(lambda: len(texts()) == 2, 400)); say(names(), owed()); check("both transcribed", len(texts()) == 2); shot("f2")
    crash()


def titles_server(mode, log):
    import http.server, threading, json
    class H(http.server.BaseHTTPRequestHandler):
        protocol_version = "HTTP/1.1"
        def do_POST(self):
            if self.headers.get("Content-Length"): body = self.rfile.read(int(self.headers["Content-Length"]))
            else:
                body = b""
                while (n := int(self.rfile.readline().strip() or b"0", 16)): body += self.rfile.read(n + 2)[:-2]
                self.rfile.readline()
            log.append(self.path); say("SERVER", mode[0], self.path, body[-160:])
            code = mode[0]; out = json.dumps({"choices": [{"message": {"content": "Garage und Einkauf"}}]} if code == 200 else {"error": "model_not_found"}).encode()
            self.send_response(code); self.send_header("Content-Type", "application/json"); self.send_header("Content-Length", str(len(out))); self.end_headers(); self.wfile.write(out)
        def do_GET(self):
            self.send_response(404); self.send_header("Content-Length", "0"); self.end_headers()
        def log_message(self, *a): pass
    threading.Thread(target=http.server.ThreadingHTTPServer(("127.0.0.1", 8000), H).serve_forever, daemon=True).start()
    sh([ADB, "reverse", "tcp:8000", "tcp:8000"])


TITLES = '<boolean name="onDevice" value="true" /><boolean name="cloudTitles" value="true" /><string name="provider">groq</string><string name="textProvider">custom</string><string name="customUrl">http://localhost:8000/v1</string>'
def model():
    adb(f"am force-stop {APP}"); adb(f"rm -rf {FOLDER}/*"); open_app(); time.sleep(5)
    tap("Modell laden und loslegen"); begun = time.time()
    while time.time() - begun < 420:
        t = [t for t, d, b in nodes() if t]
        if not any("%" in x for x in t) and time.time() - begun > 20: break
        time.sleep(5)
    say("MODEL", round(time.time() - begun))
def has(time, title): return any(f" {time} - {title}" in n and n.endswith(".m4a") for n in names())
def owedt(): return adb(f"cat /data/data/{APP}/shared_prefs/jotter_owed_titles.xml", check=False).decode()
def fresh_titles(extra): fresh_edits(extra); adb(f"rm -f /data/data/{APP}/shared_prefs/jotter_owed_titles.xml")


def titles1():
    mode = [200]; log = []; titles_server(mode, log); model()
    say("T1 app open"); fresh_titles(TITLES); note(f"{today} 0930", 10); open_app()
    say("named after", wait(lambda: has("0930", "Garage und Einkauf"), 90), names()); check("title from the service after a local transcription", has("0930", "Garage und Einkauf"))
    check("one request, only text", len(log) == 1 and "chat" in log[0]); time.sleep(3); shot("t1")
    say("T2 app not running: a short, a long one, audio edits on"); fresh_titles(EDITS + TITLES); log.clear()
    sound(f"{today} 0940", 20); note(f"{today} 0941", 200); before = size("0940"); toggle(); time.sleep(4); toggle()
    say("named after", wait(lambda: has("0940", "Garage und Einkauf"), 120), state()); time.sleep(20); say(names(), owed())
    check("short one named in the background", has("0940", "Garage und Einkauf")); check("long one waits", f"{today} 0941.m4a" in " ".join(names()))
    check("audio not edited in the background", size("0940") == before); n = len(log); text = text_of("0940")
    open_app(); say("long one after", wait(lambda: has("0941", "Garage und Einkauf"), 150)); time.sleep(8); say(names(), owed(), "requests", len(log)); shot("t2")
    check("long one named once the app is open", has("0941", "Garage und Einkauf")); check("audio edited at the opening", size("0940") not in (None, before))
    check("same text, no second request", text_of("0940") == text and len(log) == n + 1)
    say("T3 app minimized"); home(); time.sleep(5); note(f"{today} 0950", 10); toggle(); time.sleep(4); toggle()
    say("named after", wait(lambda: has("0950", "Garage und Einkauf"), 120), names(), state()); check("minimized: named", has("0950", "Garage und Einkauf"))
    say("T4 without titles from the cloud a short one waits"); fresh_titles('<boolean name="onDevice" value="true" />'); note(f"{today} 0951", 10); toggle(); time.sleep(4); toggle(); time.sleep(40)
    check("still waits", not texts()); say(names()); crash()


def titles2():
    mode = [503]; log = []; titles_server(mode, log); model()
    say("U1 service busy, then it works: made up for with the app off screen"); fresh_titles(TITLES); note(f"{today} 0930", 10); note(f"{today} 0931", 10); open_app()
    say("texts after", wait(lambda: len(texts()) == 2, 120)); time.sleep(6); say(names(), owedt(), "requests", len(log)); plain = names()
    check("plain titles for now, one request", len(texts()) == 2 and not has("0930", "Garage und Einkauf") and len(log) == 1 and owedt().count("Away") == 2)
    tap("30", True); shot("u1"); back()
    old = [n for n in names() if " 0931" in n]; say("OLD", old)
    adb(f"cd {FOLDER} && for f in *0931*; do mv \"$f\" \"{today} 0931 - Mein Titel.${{f##*.}}\"; done"); text = text_of("0930")
    home(); mode[0] = 200; say("named after", wait(lambda: has("0930", "Garage und Einkauf"), 240), names(), "requests", len(log), owedt())
    check("title followed off screen", has("0930", "Garage und Einkauf")); check("own title stays", has("0931", "Mein Titel")); check("not transcribed again", text_of("0930") == text)
    say("U2 unknown model"); mode[0] = 404; fresh_titles(TITLES); log.clear(); note(f"{today} 0940", 10); open_app()
    say("text after", wait(texts, 90)); time.sleep(5); say(names(), owedt()); shot("u2-list")
    check("the list says so", any(t == "Noch kein Titel aus der Cloud" for t, d, b in nodes()))
    for t, d, b in nodes():
        if t and "Tomorrow" in t: adb(f"input tap {(b[0] + b[2]) // 2} {(b[1] + b[3]) // 2}"); break
    time.sleep(3); shot("u2-note"); hint = [b for t, d, b in nodes() if t and t.startswith("Vorerst")]; check("the note says why", bool(hint))
    if hint: b = hint[0]; adb(f"input tap {(b[0] + b[2]) // 2} {(b[1] + b[3]) // 2}"); time.sleep(3); adb("input swipe 500 1800 500 700 400"); time.sleep(2); shot("u2-settings")
    mode[0] = 200; home(); time.sleep(3); open_app(); say("named after", wait(lambda: has("0940", "Garage und Einkauf"), 40), names(), owedt()); check("named at the next opening", has("0940", "Garage und Einkauf")); time.sleep(3); shot("u2-after")
    crash()


try:
    {"titles1": titles1, "titles2": titles2, "bglocal": bglocal, "bgcloud": bgcloud, "editcloud": editcloud, "editlocal": editlocal}[sys.argv[1]]()
finally:
    for f in sorted(os.listdir(OUT)):
        p = f"{OUT}/{f}"
        subprocess.run(["pngquant", "--force", "--output", p, "--quality", "85-100", p])
        print(f"@@FILE {f}")
        data = base64.b64encode(open(p, "rb").read()).decode()
        for i in range(0, len(data), 4000):
            print("@@" + data[i:i + 4000])
        print("@@END", flush=True)
