"""Temporary: pictures of the real app in an emulator with made-up notes, in both styles and both themes."""
import base64, datetime, os, re, subprocess, sys, time
import xml.etree.ElementTree as ET

SDK = os.environ["ANDROID_HOME"]
ADB = SDK + "/platform-tools/adb"
APP = "pjisoft.zytrel.jotter"
OLD = "app.jotter"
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
sh([ADB, "install", "-g", "/tmp/old.apk"])
sh([ADB, "install", "-g", "android/app/build/outputs/apk/debug/app-debug.apk"])
adb(f"cmd locale set-app-locales {APP} --user 0 --locales en-US")
adb("setprop persist.sys.timezone Europe/Berlin", check=False)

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


def shot(name):
    open(f"{OUT}/{name}.png", "wb").write(sh([ADB, "exec-out", "screencap", "-p"]))


def back():
    adb("input keyevent 4"); time.sleep(1.5)



def folder(app): return f"/sdcard/Android/data/{app}/files/Notes"
def listing(app): return adb(f"cd {folder(app)} && find . -type f | sort | xargs -d '\\n' md5sum", check=False).decode()
def texts(): return sorted({x for n in nodes() for x in n[:2] if x})


def start(app):
    adb(f"am start -W -n {app}/app.jotter.MainActivity"); time.sleep(8)


def move():
    print("PACKAGES", adb("pm list packages jotter").decode(), adb("dumpsys package providers | grep -i jotter", check=False).decode())
    for app in (OLD, APP):
        adb("logcat -c", check=False)
        start(app); shot("1-start-" + app); print("START", app, texts())
        print("CRASH", app, adb("logcat -d -b crash", check=False).decode(errors="replace")[:3000], flush=True)
        adb(f"am force-stop {app}")
    sh("espeak-ng -w /tmp/a.wav 'Tomorrow I want to buy bread and milk.' && ffmpeg -y -loglevel error -i /tmp/a.wav -ar 44100 -c:a aac /tmp/a.m4a && echo 'Tomorrow I want to buy bread and milk.' > /tmp/a.txt")
    f = folder(OLD)
    adb(f"mkdir -p {f}/Backup '{f}/Recently deleted'")
    for n in ("2026-12-30 0912 - Garden ideas", "2026-12-31 1830 - Shopping", "Backup/2026-12-30 0912 - Garden ideas"):
        for e in (".m4a", ".txt"):
            if n.startswith("Backup") and e == ".txt": continue
            sh([ADB, "push", "/tmp/a" + e, f"{f}/{n}{e}"])
    uid = adb(f"stat -c %u /data/data/{OLD}").decode().strip(); adb(f"chown -R {uid} {f}", check=False)
    print("OLD BEFORE", listing(OLD), "NEW BEFORE", listing(APP), flush=True)
    uid = adb(f"stat -c %u /data/data/{APP}").decode().strip()
    d = f"/data/data/{APP}/shared_prefs"
    for name, xml in (("jotter_welcome", '<boolean name="done" value="true" />'), ("jotter_settings", '<string name="look">classic</string><string name="theme">dark</string>')):
        sh([ADB, "shell", f"mkdir -p {d}; cat > {d}/{name}.xml; chown -R {uid}:{uid} {d}; chmod 660 {d}/{name}.xml; restorecon -R {d}"], data=f"<?xml version='1.0' encoding='utf-8' standalone='yes' ?><map>{xml}</map>".encode())
    start(APP); tap("More options"); tap("Settings"); tap("Storage"); shot("2-storage")
    tap("Move recordings from a folder here"); time.sleep(3); shot("3-picker"); print("PICKER", texts())
    for n in (0, 1):
        tap("Show roots"); shot(f"4-roots-{n}"); print("ROOTS", texts())
        hits = [b for t, c, b in nodes() if t == "Jotter" and b[0] < 800]
        if len(hits) <= n: print("only", hits); break
        b = hits[n]; adb(f"input tap {(b[0]+b[2])//2} {(b[1]+b[3])//2}"); time.sleep(3)
        now = texts(); shot(f"5-root-{n}"); print("ROOT", n, now, flush=True)
        if any("Garden ideas" in x for x in now): break
    for label in ("USE THIS FOLDER", "Use this folder"):
        if label in texts(): tap(label); break
    time.sleep(1); shot("6-allow"); print("ALLOW", texts())
    for label in ("ALLOW", "Allow"):
        if label in texts(): tap(label); break
    time.sleep(2); shot("7-question"); print("QUESTION", texts())
    tap("Move"); time.sleep(10); shot("8-after"); print("AFTER", texts())
    print("OLD AFTER", listing(OLD), "NEW AFTER", listing(APP))
    back(); back(); time.sleep(1); shot("9-list"); print("LIST", texts())
    sh([ADB, "uninstall", OLD]); time.sleep(3)
    print("NEW AFTER UNINSTALL", listing(APP))
    print("CRASH", adb("logcat -d -b crash", check=False).decode(errors="replace")[:4000])


try:
    move()
finally:
    for f in sorted(os.listdir(OUT)):
        p = f"{OUT}/{f}"
        subprocess.run(["pngquant", "--force", "--output", p, "--quality", "85-100", p])
        print(f"@@FILE {f}")
        data = base64.b64encode(open(p, "rb").read()).decode()
        for i in range(0, len(data), 4000):
            print("@@" + data[i:i + 4000])
        print("@@END", flush=True)
