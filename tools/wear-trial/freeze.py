APP=__import__("sys").argv[1]
import os, subprocess, time
SDK=os.environ["ANDROID_HOME"]; ADB=SDK+"/platform-tools/adb"
def sh(*c, check=False, t=240):
    r=subprocess.run(c,capture_output=True,timeout=t); return (r.stdout+r.stderr).decode(errors="replace")
def adb(c): return sh(ADB,"shell",c)
subprocess.Popen([SDK+"/emulator/emulator","-avd","p","-no-window","-gpu","swiftshader_indirect","-no-snapshot","-no-boot-anim","-no-audio","-memory","3072","-cores","4"],stdout=open("/tmp/emu.log","w"),stderr=subprocess.STDOUT)
def boot():
    sh(ADB,"wait-for-device")
    for _ in range(120):
        if adb("getprop sys.boot_completed").strip()=="1": break
        time.sleep(2)
boot()
adb("settings put global cached_apps_freezer enabled"); sh(ADB,"reboot"); time.sleep(15); boot(); time.sleep(20)
print("API",adb("getprop ro.build.version.sdk"),adb("dumpsys activity | grep -i -m5 freezer"))
print(sh(ADB,"install","-g","/tmp/a.apk"))
ACT=".wear.MainActivity" if APP=="wear" else ".MainActivity"; REC="app.jotter.wear.TrialReceiver" if APP=="wear" else "app.jotter.data.TrialReceiver"
def run(mode, bucket="active", doze=False):
    adb("dumpsys deviceidle unforce"); adb("am force-stop app.jotter"); time.sleep(1)
    print(adb("am start -n app.jotter/"+ACT).strip()); time.sleep(6)
    adb("input keyevent KEYCODE_HOME"); time.sleep(3)
    adb("run-as app.jotter sh -c 'kill -9 $(pidof app.jotter)'"); time.sleep(2)
    adb("am set-standby-bucket app.jotter "+bucket)
    if doze: adb("dumpsys battery unplug"); adb("input keyevent KEYCODE_SLEEP"); print(adb("dumpsys deviceidle force-idle").strip())
    print("=====",APP,mode,bucket,"doze",doze,"pid before:",adb("pidof app.jotter").strip(),"bucket",adb("am get-standby-bucket app.jotter").strip())
    adb("logcat -c")
    adb(f"am broadcast --include-stopped-packages -n app.jotter/{REC} --es mode {mode}")
    for wait in (4,18):
        time.sleep(wait)
        print("--",adb("dumpsys activity processes | grep -A60 'app.jotter/' | grep -m3 -iE 'curProcState|frozen'").strip().replace("\n"," | ")[:200],flush=True)
    print("TICKS", adb("logcat -d -s JotterTrial | grep -c tick").strip(), "in 22 s")
    print(adb("logcat -d | grep -iE 'WM-|AndroidRuntime|Not kept' | head -12"))
    if doze: adb("dumpsys deviceidle unforce"); adb("dumpsys battery reset"); adb("input keyevent KEYCODE_WAKEUP"); adb("wm dismiss-keyguard")
run("none"); run("worker"); run("worker","rare"); run("worker","active",True); run("worker","rare",True)
