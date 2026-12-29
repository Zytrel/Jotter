"""Temporary: does Wear OS let the watch app update itself? Tried in an emulator, without a phone."""
import base64, hashlib, json, os, re, subprocess, sys, time
import xml.etree.ElementTree as ET

SDK = os.environ["ANDROID_HOME"]
ADB = SDK + "/platform-tools/adb"
APP = "app.jotter"
OUT = "/tmp/shots"
os.makedirs(OUT, exist_ok=True)


def sh(cmd, check=True, data=None):
    r = subprocess.run(cmd, input=data, capture_output=True, timeout=240)
    if check and r.returncode:
        raise SystemExit(f"{cmd}: {r.stdout.decode()} {r.stderr.decode()}")
    return r.stdout


def adb(cmd, **k):
    return sh([ADB, "shell", cmd], **k).decode(errors="replace")


subprocess.Popen([SDK + "/emulator/emulator", "-avd", "p", "-no-window", "-gpu", "swiftshader_indirect", "-no-snapshot", "-no-boot-anim", "-no-audio", "-memory", "3072", "-cores", "4"],
                 stdout=open("/tmp/emu.log", "w"), stderr=subprocess.STDOUT)
sh([ADB, "wait-for-device"])
for _ in range(120):
    if adb("getprop sys.boot_completed", check=False).strip() == "1":
        break
    time.sleep(2)
print(sh([ADB, "root"]).decode()); time.sleep(4); sh([ADB, "wait-for-device"])
print("API", adb("getprop ro.build.version.sdk"), adb("getprop ro.build.characteristics"), adb("id"))
adb("svc power stayon true", check=False); adb("settings put global device_provisioned 1", check=False)


def nodes():
    for _ in range(4):
        adb("uiautomator dump /data/local/tmp/ui.xml", check=False)
        try:
            return [(n.get("text"), n.get("content-desc"), [int(v) for v in re.findall(r"\d+", n.get("bounds"))]) for n in ET.fromstring(adb("cat /data/local/tmp/ui.xml")).iter("node")]
        except Exception:
            time.sleep(1)
    return []


def texts(): return [x for n in nodes() for x in n[:2] if x]


def tap(*labels):
    for _ in range(3):
        for t, d, b in nodes():
            if t in labels or d in labels:
                adb(f"input tap {(b[0] + b[2]) // 2} {(b[1] + b[3]) // 2}"); time.sleep(2)
                return True
        time.sleep(1)
    print("NOT FOUND", labels, texts(), flush=True)
    return False


def shot(name): open(f"{OUT}/{name}.png", "wb").write(sh([ADB, "exec-out", "screencap", "-p"]))
def version(): return re.search(r"versionName=(\S+)", adb(f"dumpsys package {APP}")).group(1)
def top(): return adb("dumpsys activity activities | grep -m1 -i resumedactivity", check=False).strip()
def home(): adb("input keyevent 3"); time.sleep(1)


def stage(): return re.sub(r"\s+", " ", adb(f"cat /data/data/{APP}/shared_prefs/update.xml", check=False))


def log(k):
    print("==", k, "| version", version(), "|", stage(), "|", top(), flush=True)
    print(adb("logcat -d -s JotterUpdate PackageInstallerSession AndroidRuntime ActivityTaskManager:W", check=False)[-1800:], flush=True)
    crash = adb("logcat -d -b crash", check=False).strip()
    if crash: print("CRASH", crash[:3000], flush=True)
    adb("logcat -c", check=False)


def own(path):
    uid = adb(f"stat -c %u /data/data/{APP}").strip()
    adb(f"chown -R {uid}:{uid} {path}; restorecon -R {path}")


def fresh(allowed, grant=True):
    adb(f"pm uninstall {APP}", check=False)
    sh([ADB, "install", "-g", "/tmp/a.apk"])
    if allowed: adb(f"appops set {APP} REQUEST_INSTALL_PACKAGES allow")
    adb(f"mkdir -p /data/data/{APP}/files/notes"); own(f"/data/data/{APP}/files")


def arrive(apk="/tmp/b.apk", asked=False, ver="1.3.0-Alpha2"):
    d = open(apk, "rb").read()
    line = json.dumps(dict(v=1, version=ver, size=len(d), sha256=hashlib.sha256(d).hexdigest(), asked=asked)) + "\n"
    open("/tmp/trial", "wb").write(line.encode() + d)
    f = f"/data/data/{APP}/files/trial"
    sh([ADB, "push", "/tmp/trial", f]); own(f)
    adb(f"am broadcast -n {APP}/.wear.TrialReceiver --es file trial")


def wait(want, seconds):
    end = time.time() + seconds
    while time.time() < end:
        if version() == want: return True
        time.sleep(2)
    return False


NEW = "1.3.0-Alpha2"


def note():
    d = f"/data/data/{APP}/files/notes"
    adb(f"""echo audio > {d}/n1.m4a; echo '{{"id":"n1","startedAt":"2026-12-29T10:00:00+01:00","durationMs":4000}}' > {d}/n1.json""")
    own(d)


def run(name, what):
    print(f"\n######## {name}", flush=True)
    try: what()
    except BaseException as e: print("ERROR", name, repr(e), flush=True)
    log(name)


def by_itself():
    fresh(True); adb(f"am start -W -n {APP}/.wear.MainActivity"); time.sleep(3); home()
    adb(f"echo kept > /data/data/{APP}/files/keep"); own(f"/data/data/{APP}/files")
    arrive(); print("BY ITSELF", wait(NEW, 90), "data kept:", adb(f"cat /data/data/{APP}/files/keep", check=False).strip()); time.sleep(4)


def by_hand():
    fresh(False); adb(f"am start -W -n {APP}/.wear.MainActivity"); time.sleep(3); home()
    arrive(); time.sleep(12); log("NOT ALLOWED YET"); print("NOTE", re.findall(r"android.title=String \((.*?)\)", adb("dumpsys notification --noredact")))
    adb(f"am start -W -n {APP}/.wear.MainActivity"); time.sleep(3)
    adb("input swipe 200 330 200 60 300"); time.sleep(2); shot("h1-menu"); print("MENU", texts())
    tap("Update to " + NEW); time.sleep(3); shot("h2-allow"); print("PAGE", top(), texts()); log("ALLOW PAGE")
    adb(f"appops set {APP} REQUEST_INSTALL_PACKAGES allow")
    if APP + "/" not in top(): adb("input keyevent 4"); time.sleep(3)
    for i in range(3): shot(f"h3-{i}"); time.sleep(1)
    ok = wait(NEW, 40)
    if not ok:
        print("SCREEN", top(), texts()); adb(f"am start -W -n {APP}/.wear.MainActivity --ez app.jotter.wear.UPDATE true"); time.sleep(5); shot("h4"); print("SCREEN", top(), texts()); ok = wait(NEW, 40)
    print("BY HAND", ok)


def unsent():
    fresh(True); note(); arrive(); time.sleep(100)
    print("UNSENT keeps", version() == "1.3.0-Alpha1", adb(f"ls /data/data/{APP}/files/notes")); adb(f"am start -W -n {APP}/.wear.MainActivity"); time.sleep(3)
    adb("input swipe 200 330 200 60 300"); time.sleep(2); shot("u1-menu"); print("MENU", texts())


def recording():
    fresh(True); adb(f"am start -W -n {APP}/.wear.MainActivity"); time.sleep(3); tap("Record"); time.sleep(3); shot("c1"); home()
    arrive(asked=True); time.sleep(90)
    print("RECORDING keeps", version() == "1.3.0-Alpha1", adb(f"dumpsys activity services {APP} | grep -i isForeground", check=False), adb(f"ls -l /data/data/{APP}/files/notes"))


def other_key():
    fresh(True); arrive("/tmp/other.apk"); time.sleep(25); adb(f"am start -W -n {APP}/.wear.MainActivity"); time.sleep(3)
    adb("input swipe 200 330 200 60 300"); time.sleep(2); shot("k1-menu"); print("MENU", texts())


try:
    for name in ("by_itself", "by_hand", "other_key", "unsent", "recording"): run(name, globals()[name])
finally:
    for f in sorted(os.listdir(OUT)):
        p = f"{OUT}/{f}"
        print(f"@@FILE {f}")
        data = base64.b64encode(open(p, "rb").read()).decode()
        for i in range(0, len(data), 4000): print("@@" + data[i:i + 4000])
        print("@@END", flush=True)
