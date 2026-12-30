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
print("bucket after install", adb("am get-standby-bucket app.jotter").strip())
def run(state, mode):
    adb("am force-stop app.jotter"); time.sleep(1)
    if state=="used":   # opened once, left, then its process is gone
        adb("am start -n app.jotter/.wear.MainActivity"); time.sleep(5)
        adb("input keyevent KEYCODE_HOME"); time.sleep(3)
        adb("run-as app.jotter sh -c 'kill -9 $(pidof app.jotter)'"); time.sleep(2)
    print("\n=====",state,mode,"pid before:",adb("pidof app.jotter").strip(),"bucket",adb("am get-standby-bucket app.jotter").strip())
    adb("logcat -c")
    adb(f"am broadcast --include-stopped-packages -n app.jotter/.wear.TrialReceiver --es mode {mode}")
    for wait in (3,5,7,10):
        time.sleep(wait)
        print("--",adb("dumpsys activity processes | grep -A60 'app.jotter/' | grep -m3 -iE 'curProcState|frozen'").strip().replace("\n"," | ")[:220],"| last:",adb("logcat -d -s JotterTrial | tail -1").strip()[-30:],flush=True)
        if wait==3 and mode!="none":
            print(adb("dumpsys jobscheduler app.jotter | grep -A45 'JOB #.*app.jotter' | head -90"))
            print(adb("dumpsys jobscheduler | grep -iE 'app.jotter' | head -20"))
    print("TICKS", adb("logcat -d -s JotterTrial | grep -c tick").strip(), "in 25 s")
    print(adb("logcat -d | grep -iE 'WM-|JobSched|TrialJob|job started|job stopped|scheduled|AndroidRuntime' | head -25"))
for state in ("stopped","used"):
    for mode in ("none","worker","job"): run(state,mode)
