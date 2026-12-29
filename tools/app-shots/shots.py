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


emulator = subprocess.Popen([SDK + "/emulator/emulator", "-avd", "p", "-no-window", "-gpu", "swiftshader_indirect", "-no-snapshot", "-no-boot-anim", "-no-audio", "-memory", "4096", "-cores", "4"],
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

sh([ADB, "install", "-g", "/tmp/a.apk"])
adb(f"cmd locale set-app-locales {APP} --user 0 --locales de-DE")
uid = adb(f"stat -c %u /data/data/{APP}").decode().strip()
import http.server, threading, json, hashlib

GH = "http://10.0.2.2:8000/"
RELEASES = []


def release(version, apk):
    files = {f"Jotter-Android-{version}.apk": open(apk, "rb").read(), f"Jotter-Setup-v{version}-Release.exe": b"exe", f"Jotter-Wear-{version}.apk": b"watch"}
    return dict(tag_name="v" + version, prerelease=True, draft=False, html_url=f"{GH}Zytrel/Jotter/releases/tag/v{version}", files=files, assets=[
        dict(name=n, size=len(d), digest="sha256:" + hashlib.sha256(d).hexdigest(), browser_download_url=f"{GH}Zytrel/Jotter/releases/download/v{version}/{n}") for n, d in files.items()])


class Handler(http.server.BaseHTTPRequestHandler):
    def do_GET(self):
        print("GET", self.path, flush=True)
        name = self.path.rsplit("/", 1)[-1]
        body = json.dumps([{k: v for k, v in r.items() if k != "files"} for r in RELEASES]).encode() if "per_page" in self.path else next((r["files"][name] for r in RELEASES if name in r["files"]), b"")
        self.send_response(200); self.send_header("Content-Length", str(len(body))); self.end_headers(); self.wfile.write(body)

    def log_message(self, *a): pass


threading.Thread(target=http.server.ThreadingHTTPServer(("0.0.0.0", 8000), Handler).serve_forever, daemon=True).start()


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




def version():
    return re.search(r"versionName=(\S+)", adb(f"dumpsys package {APP}").decode()).group(1)


def notes():
    return re.findall(r"android.title=String \((.*?)\)", adb("dumpsys notification --noredact").decode(errors="replace"))


def log(k):
    print("==", k, "version", version(), "notifications", [n for n in notes() if "Jotter" in n or "Version" in n], flush=True)
    print(adb("logcat -d -s JotterUpdate PackageInstallerSession WM-WorkerWrapper AndroidRuntime", check=False).decode(errors="replace")[-2500:], flush=True)
    crash = adb("logcat -d -b crash", check=False).decode(errors="replace").strip()
    if crash: print("CRASH", crash[:3000], flush=True)


def fresh(allowed, look="classic", theme="light", extra=""):
    adb(f"pm uninstall {APP}", check=False)
    sh([ADB, "install", "-g", "/tmp/a.apk"])
    global uid
    uid = adb(f"stat -c %u /data/data/{APP}").decode().strip()
    adb(f"cmd locale set-app-locales {APP} --user 0 --locales de-DE")
    adb(f"appops set {APP} REQUEST_INSTALL_PACKAGES {'allow' if allowed else 'default'}")
    start(look, theme, extra)
    adb("logcat -c", check=False)


def start(look, theme, extra=""):
    adb(f"am force-stop {APP}")
    prefs("jotter_welcome", '<boolean name="done" value="true" />')
    prefs("jotter_settings", f'<string name="look">{look}</string><string name="theme">{theme}</string><string name="updateChannel">alpha</string><int name="levels" value="2" />' + extra)


def open_app():
    adb(f"am start -W -n {APP}/.MainActivity"); time.sleep(6)


def to_updates(look):
    if look == "classic": tap("Weitere Optionen")
    tap("Einstellungen")
    adb("input swipe 500 1800 500 600 300"); time.sleep(1.5)


def wait(want, seconds):
    end = time.time() + seconds
    while time.time() < end:
        if version() == want: return True
        time.sleep(3)
    return False


def pictures():
    RELEASES[:] = [release("1.3.0-Alpha2", "/tmp/b.apk")]
    for look, theme in (("classic", "dark"), ("modern", "light"), ("classic", "light"), ("modern", "dark")):
        fresh(False, look, theme)
        adb(f"cmd uimode night {'yes' if theme == 'dark' else 'no'}")
        open_app(); bar(); time.sleep(1)
        k = f"{look}-{theme}"
        shot(k + "-1-popup")
        if not tap("Später"): continue
        to_updates(look); shot(k + "-2-settings")
        tap("Updates"); shot(k + "-3-updates")
    log("pictures")


def update():
    RELEASES[:] = [release("1.3.0-Alpha2", "/tmp/b.apk")]
    # By hand, with Android's permission still missing.
    fresh(False); open_app(); shot("m1-popup")
    tap("Jetzt aktualisieren"); time.sleep(3); shot("m2-permission")
    adb(f"appops set {APP} REQUEST_INSTALL_PACKAGES allow"); back(); time.sleep(1)
    if APP not in adb("dumpsys activity activities | grep -m1 ResumedActivity", check=False).decode(): open_app()
    for i in range(4):
        shot(f"m3-{i}"); time.sleep(1)
    ok = wait("1.3.0-Alpha2", 40)
    if not ok: print("ON SCREEN", [n[0] for n in nodes() if n[0]])
    time.sleep(3); adb("cmd statusbar expand-notifications"); time.sleep(2); shot("m4-done"); adb("cmd statusbar collapse")
    log(f"BY HAND {ok}")
    # By itself, after the app was left.
    fresh(True); open_app(); shot("a1-open"); to_updates("classic"); tap("Updates"); shot("a2-updates")
    adb("input keyevent 3")
    ok = wait("1.3.0-Alpha2", 150)
    time.sleep(5); log(f"BY ITSELF {ok}")
    print(adb("dumpsys jobscheduler | grep -A25 app.jotter | head -60", check=False).decode(errors="replace") if not ok else "", flush=True)
    open_app(); shot("a3-after"); to_updates("classic"); tap("Updates"); tap("Jetzt prüfen"); shot("a4-uptodate")


def refuse():
    # Signed with another key: the old version stays, once told, no endless tries.
    RELEASES[:] = [release("1.3.0-Alpha2", "/tmp/other.apk")]
    fresh(True); open_app(); adb("input keyevent 3"); time.sleep(100)
    log("OTHER KEY, BY ITSELF")
    adb("cmd statusbar expand-notifications"); time.sleep(2); shot("r1-note"); adb("cmd statusbar collapse")
    open_app(); shot("r2-popup"); tap("Jetzt aktualisieren"); time.sleep(8); shot("r3-failed"); log("OTHER KEY, BY HAND")
    # Off: nothing is asked.
    fresh(True, extra='<boolean name="checkForUpdates" value="false" />'); print("-- off, no GET may follow"); open_app(); adb("input keyevent 3"); time.sleep(5); print("-- end"); log("OFF")


try:
    {"pictures": pictures, "update": update, "refuse": refuse}[sys.argv[1]]()
finally:
    for f in sorted(os.listdir(OUT)):
        p = f"{OUT}/{f}"
        subprocess.run(["pngquant", "--force", "--output", p, "--quality", "85-100", p])
        print(f"@@FILE {f}")
        data = base64.b64encode(open(p, "rb").read()).decode()
        for i in range(0, len(data), 4000):
            print("@@" + data[i:i + 4000])
        print("@@END", flush=True)
