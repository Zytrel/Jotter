"""Temporary: pictures of the watch app and its tile in an emulator, in several looks, with made-up recordings."""
import base64, datetime, json, os, re, subprocess, sys, time
import xml.etree.ElementTree as ET

SDK = os.environ["ANDROID_HOME"]
ADB = SDK + "/platform-tools/adb"
APP = "app.jotter"
OUT = "/tmp/shots"
os.makedirs(OUT, exist_ok=True)
CASES = {
    "classic": '{"v":1,"style":"classic"}',
    "modern": '{"v":1,"style":"modern"}',
    "blue-classic": '{"v":1,"style":"classic","colors":{"page":"#0F1B2D","surface":"#162233","buttonHigh":"#313B4A","buttonLow":"#192435","tonal":"#202B3C","badge":"#2B3545","ink":"#ECEAE4","muted":"#A5A8A9","danger":"#E88B80","dangerHigh":"#43434F","dangerLow":"#2E2E3D","error":"#FF8A80","primary":"#4FC3F7","primaryHigh":"#79D1F9","primaryLow":"#44A8D4","primaryText":"#4FC3F7","onPrimary":"#1B1D20","primaryShine":"#D3F0FD","pressedHigh":"#34495B","pressedLow":"#1E3448","secondary":"#FF8A65","secondaryHigh":"#FFA68A","secondaryLow":"#DB7757","secondaryText":"#FF8A65"}}',
    "blue-modern": '{"v":1,"style":"modern","colors":{"page":"#0F1B2D","surface":"#162233","buttonHigh":"#313B4A","buttonLow":"#192435","tonal":"#202B3C","badge":"#2B3545","ink":"#ECEAE4","muted":"#A5A8A9","danger":"#E88B80","dangerHigh":"#43434F","dangerLow":"#2E2E3D","error":"#FF8A80","primary":"#4FC3F7","primaryHigh":"#79D1F9","primaryLow":"#44A8D4","primaryText":"#4FC3F7","onPrimary":"#1B1D20","primaryShine":"#D3F0FD","pressedHigh":"#34495B","pressedLow":"#1E3448","secondary":"#FF8A65","secondaryHigh":"#FFA68A","secondaryLow":"#DB7757","secondaryText":"#FF8A65"}}',
    "cream-classic": '{"v":1,"style":"classic","colors":{"page":"#2B2924","surface":"#312F2B","buttonHigh":"#494743","buttonLow":"#33322D","tonal":"#3A3833","badge":"#43423D","ink":"#ECEAE4","muted":"#B8B6B1","danger":"#FF9B90","dangerHigh":"#5B4F4B","dangerLow":"#473D37","error":"#FF9A92","primary":"#38993D","primaryHigh":"#68B16C","primaryLow":"#308434","primaryText":"#4CCF53","onPrimary":"#1B1D20","primaryShine":"#CDE6CF","pressedHigh":"#474F42","pressedLow":"#343C2F","secondary":"#D436FE","secondaryHigh":"#DE66FE","secondaryLow":"#B62EDA","secondaryText":"#E997FF"}}',
    "cream-modern": '{"v":1,"style":"modern","colors":{"page":"#2B2924","surface":"#312F2B","buttonHigh":"#494743","buttonLow":"#33322D","tonal":"#3A3833","badge":"#43423D","ink":"#ECEAE4","muted":"#B8B6B1","danger":"#FF9B90","dangerHigh":"#5B4F4B","dangerLow":"#473D37","error":"#FF9A92","primary":"#38993D","primaryHigh":"#68B16C","primaryLow":"#308434","primaryText":"#4CCF53","onPrimary":"#1B1D20","primaryShine":"#CDE6CF","pressedHigh":"#474F42","pressedLow":"#343C2F","secondary":"#D436FE","secondaryHigh":"#DE66FE","secondaryLow":"#B62EDA","secondaryText":"#E997FF"}}'
}


def sh(cmd, check=True, data=None):
    r = subprocess.run(cmd, shell=isinstance(cmd, str), input=data, capture_output=True, timeout=180)
    if check and r.returncode:
        raise SystemExit(f"{cmd}: {r.stdout.decode()} {r.stderr.decode()}")
    return r.stdout


def adb(cmd, **k):
    return sh([ADB, "shell", cmd], **k)


def shot(name):
    open(f"{OUT}/{name}.png", "wb").write(sh([ADB, "exec-out", "screencap", "-p"]))


def private(path, data):
    sh([ADB, "shell", f"run-as {APP} sh -c 'mkdir -p {os.path.dirname(path)}; cat > {path}'"], data=data)


def prefs(name, body):
    private(f"shared_prefs/{name}.xml", ("<?xml version='1.0' encoding='utf-8' standalone='yes' ?>\n<map>" + body + "</map>").encode())


def nodes():
    for _ in range(4):
        adb("uiautomator dump /sdcard/ui.xml", check=False)
        try:
            return [(n.get("text"), n.get("content-desc"), [int(v) for v in re.findall(r"\d+", n.get("bounds"))]) for n in ET.fromstring(adb("cat /sdcard/ui.xml")).iter("node")]
        except Exception:
            time.sleep(1)
    return []


def tap(label, last=False):
    for _ in range(5):
        hits = [b for t, d, b in nodes() if label in (t, d)]
        if hits:
            b = hits[-1 if last else 0]
            adb(f"input tap {(b[0] + b[2]) // 2} {(b[1] + b[3]) // 2}")
            time.sleep(2)
            return True
        time.sleep(1)
    print("NOT FOUND", label, sorted({x for n in nodes() for x in n[:2] if x}), flush=True)
    return False


def back():
    adb("input keyevent 4"); time.sleep(1.5)


def surface(op, extra):
    r = adb(f"am broadcast -a com.google.android.wearable.app.DEBUG_SURFACE --es operation {op} {extra}", check=False).decode()
    print("SURFACE", op, r.strip().replace("\n", " ")[-200:], flush=True)


def start():
    adb(f"am start -W -n {APP}/.wear.MainActivity"); time.sleep(5)


def look(name):
    adb(f"am force-stop {APP}")
    prefs("look", "" if name is None else '<string name="look">' + CASES[name].replace('"', "&quot;") + "</string>")


def pictures(k):
    look(k)
    adb("logcat -c", check=False)
    start(); shot(f"{k}-1-start")
    if tap("Aufnehmen"):
        time.sleep(3); shot(f"{k}-2-record")
        if tap("Verwerfen"):
            shot(f"{k}-3-discard"); tap("Verwerfen", last=True)
    if tap("Menü"):
        shot(f"{k}-4-menu")
        if tap("Aufnahmen"):
            shot(f"{k}-5-list")
            if tap("Ideen für den Garten"):
                time.sleep(1); tap("Abspielen"); time.sleep(4); shot(f"{k}-6-player"); back()
            back()
        if tap("Einstellungen"):
            shot(f"{k}-7-settings"); back()
    crash = adb("logcat -d -b crash", check=False).decode(errors="replace")
    if crash.strip():
        print("CRASH", k, crash[:4000])


def tile(k):
    look(k)
    adb("input keyevent 3"); time.sleep(2)
    print("SURFACE", adb("am broadcast -a com.google.android.wearable.app.DEBUG_SYSUI --es operation show-tile --ei index 0", check=False).decode()[-150:].replace("\n", " "), flush=True); time.sleep(7)
    shot(f"{k}-8-tile")
    b = [b for t, d, b in nodes() if "Aufnehmen" in (t, d)]
    print("CASE tile", k, b, flush=True)
    adb("input tap %d %d" % (((b[0][0] + b[0][2]) // 2, (b[0][1] + b[0][3]) // 2) if b else (192, 175))); time.sleep(6)
    shot(f"{k}-9-tile-record")
    if tap("Verwerfen"):
        time.sleep(1); shot(f"{k}-10-tile-discard")


def probe():
    """The data item, from Google Play services through the listener service to the screen and the tile."""
    look(None); start(); shot("probe-1-before")
    print("PREFS before", adb(f"run-as {APP} cat shared_prefs/look.xml", check=False).decode()[:200])
    data = base64.b64encode(CASES["blue-modern"].encode()).decode()
    print("CASE", adb(f"am broadcast -a app.jotter.wear.PROBE -n {APP}/.wear.LookProbe --es look {data}", check=False).decode()[-200:])
    time.sleep(6); shot("probe-2-after")
    print("PREFS after", adb(f"run-as {APP} cat shared_prefs/look.xml", check=False).decode()[:300])
    print("CASE log", adb("logcat -d -s LookProbe Jotter WearableLS", check=False).decode()[-1500:])
    # Told before this version was installed: read when the app starts.
    look(None); start(); shot("probe-3-catch-up")
    print("PREFS catch-up", adb(f"run-as {APP} cat shared_prefs/look.xml", check=False).decode()[:300])


emulator = subprocess.Popen([SDK + "/emulator/emulator", "-avd", "p", "-no-window", "-gpu", "lavapipe", "-no-snapshot", "-no-boot-anim", "-no-audio", "-memory", "3072", "-cores", "4"],
                 stdout=open("/tmp/emu.log", "w"), stderr=subprocess.STDOUT)
try:
    time.sleep(15)
    if emulator.poll() is not None:
        raise SystemExit("the emulator ended " + open("/tmp/emu.log").read()[-3000:])
    sh([ADB, "wait-for-device"])
    for _ in range(150):
        if adb("getprop sys.boot_completed", check=False).strip() == b"1":
            break
        time.sleep(2)
    time.sleep(20)
    adb("settings put system time_12_24 24", check=False)
    adb("settings put system screen_off_timeout 1800000", check=False)
    adb("svc power stayon true", check=False)
    adb("setprop persist.sys.timezone Europe/Berlin", check=False)
    sh([ADB, "install", "-g", "wear/app/build/outputs/apk/debug/app-debug.apk"])
    adb(f"cmd locale set-app-locales {APP} --user 0 --locales de-DE", check=False)
    print("CASE", adb("wm size; wm density; getprop ro.build.version.release", check=False).decode().replace("\n", " "), flush=True)
    start(); shot("0-first")
    print("LABELS", [n[:2] for n in nodes()], flush=True)
    adb(f"am force-stop {APP}")
    prefs("settings", '<boolean name="delete_after_sync" value="false" /><boolean name="full_sync" value="true" />')
    now = datetime.datetime.now(datetime.timezone(datetime.timedelta(hours=1))).replace(microsecond=0)
    subprocess.run("ffmpeg -y -loglevel error -f lavfi -i anoisesrc=d=48:a=0.05 -ar 16000 -ac 1 -c:a aac -b:a 64k /tmp/n.m4a", shell=True, check=True)
    for n, (days, title, seconds, star, sent) in enumerate([(0, "Ideen für den Garten", 48, True, True), (0, "", 14, False, False), (0, "Einkauf fürs Wochenende", 14, False, True), (1, "Telefonat mit der Werkstatt", 95, False, True)]):
        i = f"00000000-0000-4000-8000-00000000000{n}"
        meta = {"id": i, "startedAt": (now - datetime.timedelta(days=days, minutes=7 * n + 3)).isoformat(), "durationMs": seconds * 1000, "lastSentAt": 0}
        if sent:
            meta["sentAt"] = int(time.time() * 1000)
            private(f"files/notes/{i}.text", json.dumps({"title": title, "text": "Im Frühjahr will ich das Hochbeet neu aufbauen.", "star": star}).encode())
        private(f"files/notes/{i}." + ("sent" if sent else "json"), json.dumps(meta).encode())
        private(f"files/notes/{i}.m4a", open("/tmp/n.m4a", "rb").read())
    def put(k):
        print("CASE put", k, time.strftime("%X"), flush=True)
        adb(f"am broadcast -a app.jotter.wear.PROBE -n {APP}/.wear.LookProbe --es look " + base64.b64encode(CASES[k].encode()).decode())

    def show():
        adb("am broadcast -a com.google.android.wearable.app.DEBUG_SYSUI --es operation show-tile --ei index 0"); time.sleep(5)

    def stored():
        x = adb(f"run-as {APP} cat shared_prefs/look.xml", check=False).decode()
        print("PREFS", time.strftime("%X"), "modern" in x, re.findall(r"page&quot;:&quot;(#\w+)", x), flush=True)

    start(); adb("input keyevent 3"); time.sleep(2)
    surface("add-tile", f"--ecn component {APP}/app.jotter.wear.RecordTileService"); time.sleep(8)
    show(); shot("t0-default")
    # Several changes in a row while the tile is on screen.
    put("cream-modern"); time.sleep(5); put("blue-classic"); time.sleep(5); put("blue-modern")
    for n in (6, 20, 30, 30):
        time.sleep(n); stored(); shot(f"t1-rapid-{n}-{int(time.time()) % 1000}")
    # And while it is not.
    adb("input keyevent 3"); time.sleep(3)
    put("cream-classic"); time.sleep(4); put("modern"); time.sleep(4); put("cream-modern"); time.sleep(4); stored()
    show(); shot("t2-hidden-0"); time.sleep(30); shot("t2-hidden-30")
    for k in ("classic", "modern", "blue-classic", "blue-modern", "cream-classic"):
        put(k); time.sleep(40); show(); shot(f"{k}-8-tile")
        adb("input tap 192 160"); time.sleep(6); shot(f"{k}-9-tile-record")
        adb("input tap 54 160"); time.sleep(4); shot(f"{k}-10-tile-discard")
        adb("input tap 236 215"); time.sleep(4); shot(f"{k}-11-tile-after")
    print("CASE tile log", adb("logcat -d -t 4000 | grep -i tile | tail -60", check=False).decode()[-9000:])
finally:
    for f in sorted(os.listdir(OUT)):
        p = f"{OUT}/{f}"
        subprocess.run(["pngquant", "--force", "--output", p, "--quality", "85-100", p])
        print(f"@@FILE {f}")
        data = base64.b64encode(open(p, "rb").read()).decode()
        for i in range(0, len(data), 4000):
            print("@@" + data[i:i + 4000])
        print("@@END", flush=True)
    emulator.kill()
