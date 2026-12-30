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
for awake in ("false","true"):
    adb("am force-stop app.jotter"); time.sleep(2); adb("logcat -c")
    adb(f"am broadcast --include-stopped-packages -n app.jotter/.wear.TrialReceiver --ez awake {awake}")
    for i in range(4):
        time.sleep(10)
        print("==",awake,(i+1)*10,"s",adb("dumpsys activity processes | grep -A60 'app.jotter/' | grep -m4 -iE 'curAdj|curProcState|frozen'").strip().replace("\n"," | "),flush=True)
        print("   last:",adb("logcat -d -s JotterTrial | tail -1").strip(),flush=True)
    print(adb("logcat -d | grep -iE 'freez|froze' | grep -iE 'jotter|app.jotter' | head"))
    print("TICKS", adb("logcat -d -s JotterTrial | grep -c tick").strip(), "in 40 s")
    print(adb("logcat -d -s WM-WorkerWrapper WM-SystemJobService JotterTrial AndroidRuntime | tail -5"))
print(adb("dumpsys activity exit-info app.jotter")[:3000])
