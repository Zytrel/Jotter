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


WHAT = sys.argv[1]
emulator = subprocess.Popen([SDK + "/emulator/emulator", "-avd", "p", "-no-window", "-gpu", {"guest": "guest", "lavapipe": "lavapipe", "software": "software"}.get(os.environ["WAY"], "swiftshader_indirect"), "-no-snapshot", "-no-boot-anim", "-no-audio", *(["-grpc", "8554"] if os.environ["WAY"] == "grpc" else []), "-memory", "4096", "-cores", "4"],
                            stdout=open("/tmp/emu.log", "w"), stderr=subprocess.STDOUT)
time.sleep(12)
if emulator.poll() is not None:
    raise SystemExit("the emulator ended " + open("/tmp/emu.log").read()[-3000:])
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


FOLDER = f"/sdcard/Android/data/{APP}/files/Notes"
WHAT = sys.argv[1]
WAVS = ['17113436913741548046.wav', '4963712857525084701.wav', '12482370299689904904.wav', '14996476656149482093.wav']
adb(f"am start -W -n {APP}/.MainActivity"); time.sleep(5); adb(f"am force-stop {APP}")
uid = adb(f"stat -c %u /data/data/{APP}").decode().strip()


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



def shot(name):
    open(f"{OUT}/{name}.png", "wb").write(sh([ADB, "exec-out", "screencap", "-p"]))


def log():
    return "\n".join(l for l in adb("logcat -d", check=False).decode(errors="replace").splitlines() if "JotterPreview" in l or "JotterRecorder" in l or "FATAL" in l or "Jotter  :" in l or "JotterPlayer" in l or "MediaPlayer:" in l or "lowmemory" in l)


def level(path):
    return [l for l in sh(["ffmpeg", "-i", path, "-af", "volumedetect,silencedetect=n=-60dB:d=2", "-f", "null", "-"], check=False) .decode().splitlines()]



REC = f"/data/data/{APP}/files/recording"
SETTINGS = '<string name="look">classic</string><string name="theme">dark</string><string name="language">de</string><int name="levels" value="2" />'


def start():
    adb(f"am start -W -n {APP}/.MainActivity"); time.sleep(5)


def recording():
    return adb(f"ls -l {REC}", check=False).decode().strip().splitlines()[1:]


def notes():
    return sorted(l.split(None, 7)[-1] for l in adb(f"ls -l {FOLDER}", check=False).decode().splitlines()[1:])


def look(name):
    sh([ADB, "pull", f"{FOLDER}/{name}", "/tmp/one.m4a"])
    return subprocess.run("ffprobe -v error -show_entries stream=codec_name,profile,sample_rate,channels,bit_rate,duration,nb_frames:format=format_name -of csv /tmp/one.m4a; ffmpeg -v error -i /tmp/one.m4a -f null - && echo decodes", shell=True, capture_output=True, text=True)


def newest(before, wait=40):
    for _ in range(wait):
        new = [n for n in notes() if n not in before and n.endswith(".m4a")]
        if new:
            time.sleep(1); r = look(new[0]); return new[0], (r.stdout + r.stderr).split("\n")
        time.sleep(1)
    return None, recording()


def real():
    """The recorder itself: stream, pause, end, discard, the end of the app in the middle, and without the preview."""
    prefs("jotter_settings", SETTINGS + '<boolean name="livePreview" value="true" />')
    start(); had = notes()
    tap("Aufnahme starten"); begun = time.time()
    for _ in range(4):
        print("GROWS", round(time.time() - begun, 1), recording(), flush=True); time.sleep(2)
    shot("r1-recording"); tap("Pause"); paused = time.time() - begun
    time.sleep(2); print("PAUSED at", round(paused, 1), recording()); time.sleep(8); print("PAUSED still", recording()); shot("r2-paused")
    tap("Fortsetzen"); again = time.time(); time.sleep(6); print("RESUMED", recording(), [t for t, d, b in nodes() if t], flush=True)
    tap("Stoppen und speichern"); print("EXPECT between", round(paused - 3, 1), "and", round(paused + time.time() - again + 3, 1), "s"); print("NOTE 1", newest(had), "left", recording(), flush=True)
    had = notes(); tap("Aufnahme starten"); time.sleep(5); print("DISCARD", recording()); tap("Verwerfen"); tap("Verwerfen", last=True); time.sleep(3); print("DISCARDED", recording(), notes() == had, flush=True)
    had = notes(); tap("Aufnahme starten"); time.sleep(8); print("KILL", recording()); adb(f"kill -9 $(pidof {APP})"); time.sleep(3); print("AFTER THE KILL", recording(), flush=True)
    start(); print("NOTE 2, taken in again", newest(had), "left", recording(), flush=True)
    adb(f"am force-stop {APP}"); prefs("jotter_settings", SETTINGS); start()
    had = notes(); tap("Aufnahme starten"); time.sleep(6); print("WITHOUT PREVIEW", recording()); shot("r3-without"); tap("Stoppen und speichern"); print("NOTE 3", newest(had), "left", recording(), flush=True)


def stereo():
    """A stream with two different channels, cut off inside a frame, left behind as if the app had ended."""
    sh("ffmpeg -y -loglevel error -f lavfi -i 'sine=440:duration=20' -f lavfi -i 'anoisesrc=d=20:a=0.2' -filter_complex '[0][1]join=inputs=2:channel_layout=stereo' -ar 44100 -b:a 192k -f adts /tmp/all.aac")
    data = open("/tmp/all.aac", "rb").read()[:-100]; open("/tmp/cut.aac", "wb").write(data)
    adb(f"mkdir -p {REC}"); sh([ADB, "push", "/tmp/cut.aac", f"{REC}/{int((time.time() - 60) * 1000)}.aac"]); adb(f"chown -R {uid}:{uid} /data/data/{APP}/files; restorecon -R /data/data/{APP}")
    prefs("jotter_settings", SETTINGS); print("BEFORE", recording()); start(); print("STEREO", newest([]), "left", recording())
    for f in ("/tmp/cut.aac", "/tmp/one.m4a"):
        print("SAME SOUND", f, subprocess.run(f"ffmpeg -v error -i {f} -map 0:a -c copy -f data - | wc -c; ffmpeg -v quiet -i {f} -map 0:a -f s16le - | wc -c; ffmpeg -v quiet -i {f} -map 0:a -f s16le - | head -c 3400000 | md5sum", shell=True, capture_output=True, text=True).stdout.split(), flush=True)


def scroll():
    adb("input swipe 500 1700 500 900 300"); time.sleep(1)


def model():
    D = f"/data/data/{APP}/no_backup/speech/parakeet-v3"
    adb(f"mkdir -p {D}")
    for f in os.listdir("/tmp/model"):
        subprocess.run([ADB, "push", "/tmp/model/" + f, D + "/" + f], check=True, capture_output=True)
    adb(f"chown -R {uid}:{uid} /data/data/{APP}/files /data/data/{APP}/no_backup; restorecon -R /data/data/{APP}")


def texts():
    return [t or d for t, d, b in nodes() if t or d]


def say():
    sh(["ffmpeg", "-y", "-loglevel", "error"] + [x for w in WAVS for x in ("-i", f"/tmp/speech/test/{w}")] + ["-filter_complex", "".join(f"[{i}]loudnorm,volume=0.2,apad=pad_dur=1[a{i}];" for i in range(len(WAVS))) + "".join(f"[a{i}]" for i in range(len(WAVS))) + f"concat=n={len(WAVS)}:v=0:a=1[o]", "-map", "[o]", "-ar", "44100", "-ac", "2", "-b:a", "128k", "-f", "adts", "/tmp/say.aac"])
    adb(f"mkdir -p /data/data/{APP}/files"); sh([ADB, "push", "/tmp/say.aac", f"/data/data/{APP}/files/say.aac"])


def pack():
    """The language of the live preview and Android's pack for it."""
    say(); adb(f"chown -R {uid}:{uid} /data/data/{APP}/files; restorecon -R /data/data/{APP}")
    prefs("jotter_settings", SETTINGS + '<boolean name="livePreview" value="true" /><boolean name="onDevice" value="true" />')
    start(); print("MAIN", texts()); tap("Weitere Optionen"); tap("Einstellungen"); tap("Transkription"); print("PAGE", texts(), flush=True); shot("p1-page")
    scroll(); shot("p2-phone"); print("PHONE", texts())
    tap("Wie das Handy (Englisch)") or tap("Wie das Handy (Deutsch)"); shot("p3-menu"); tap("Deutsch", last=True); time.sleep(4); shot("p4-german"); print("GERMAN", texts(), flush=True)
    adb("input keyevent BACK"); time.sleep(1); adb("input keyevent BACK"); time.sleep(2)
    tap("Aufnahme starten"); time.sleep(8); shot("p5-recording"); print("RECORDING", texts(), flush=True)
    tap("Sprachpaket laden"); time.sleep(3); shot("p6-dialog"); tap("Download")
    for i in range(10):
        print("LOADING", i, texts()[1:-4], flush=True)
        if i in (0, 3, 9): shot(f"p6-load{i}")
        time.sleep(3)
    tap("Stoppen und speichern"); time.sleep(4)
    tap("Aufnahme starten")
    for i in range(6):
        time.sleep(3); print("AGAIN", texts()[1:-4], flush=True)
        if i in (1, 3, 5): shot(f"p7-again{i}")


def play():
    """A new recording is open in the player while it is processed (trimmed: five seconds of silence at both ends) and transcribed."""
    sh(f"ffmpeg -y -loglevel error -i /tmp/speech/test/{WAVS[0]} -af 'loudnorm,volume=0.3,adelay=5000,apad=pad_dur=5' -ar 44100 -b:a 128k -f adts /tmp/say.aac")
    adb(f"mkdir -p {REC}"); sh([ADB, "push", "/tmp/say.aac", f"{REC}/{int((time.time() - 60) * 1000)}.aac"]); model()
    prefs("jotter_settings", SETTINGS + '<boolean name="onDevice" value="true" /><boolean name="trimSilence" value="true" /><boolean name="normalizeAudio" value="true" />')
    adb(f"am start -W -n {APP}/.MainActivity")
    for _ in range(20):
        row = [t for t in texts() if t.startswith("2026-")]
        if row: break
    print("ROW", row); tap(row[0]); shot("q1-open"); print("OPEN", texts(), flush=True)
    tap("Abspielen")
    for i in range(14):
        t = texts(); print("PLAYING", i, [x for x in t if len(x) < 60], flush=True)
        if i in (0, 13): shot(f"q2-{i}")
        if i % 3 == 2 and "Abspielen" in t: tap("Abspielen")
        time.sleep(4)
    # The media service dies while the note is open.
    adb("kill -9 $(pidof media.extractor) $(pidof mediaserver)"); time.sleep(3)
    print("SERVICE DIED", [x for x in texts() if len(x) < 60]); 
    if "Abspielen" in texts(): tap("Abspielen")
    time.sleep(3); print("AFTER", [x for x in texts() if len(x) < 60]); shot("q3-after")
    print("NOTES", notes())


def speech():
    say()
    D = f"/data/data/{APP}/no_backup/speech/parakeet-v3"
    adb(f"mkdir -p {D}")
    for f in os.listdir("/tmp/model"):
        subprocess.run([ADB, "push", "/tmp/model/" + f, D + "/" + f], check=True, capture_output=True)
    adb(f"chown -R {uid}:{uid} /data/data/{APP}/files /data/data/{APP}/no_backup; restorecon -R /data/data/{APP}")
    prefs("jotter_settings", SETTINGS + '<boolean name="livePreview" value="true" />')
    start(); tap("Aufnahme starten"); begun = time.time()
    for i in range(1, 8):
        time.sleep(max(0, i * 11 - (time.time() - begun))); shot(f"s{i}-{int(time.time() - begun)}s")
    print("SHOWN", [t for t, d, b in nodes() if t], flush=True)
    tap("Stoppen und speichern"); time.sleep(5)


try:
    adb(f"rm -rf {FOLDER}; mkdir -p {FOLDER}; rm -rf {REC}", check=False); adb(f"chown -R {uid} {FOLDER}", check=False)
    prefs("jotter_welcome", '<boolean name="done" value="true" />')
    adb("logcat -c", check=False)
    {"speech": speech, "pack": pack, "play": play, "playold": play, "stereo": stereo}.get(WHAT, real)()
finally:
    print("EMU", emulator.poll())
    print("LOG", log()[-7000:], adb("logcat -d -b crash", check=False).decode(errors="replace")[-3000:], flush=True)
    for f in sorted(os.listdir(OUT)):
        p = f"{OUT}/{f}"
        subprocess.run(["pngquant", "--force", "--output", p, "--quality", "85-100", p])
        print(f"@@FILE {f}")
        data = base64.b64encode(open(p, "rb").read()).decode()
        for i in range(0, len(data), 4000):
            print("@@" + data[i:i + 4000])
        print("@@END", flush=True)
