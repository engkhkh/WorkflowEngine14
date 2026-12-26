#!/usr/bin/env python3
"""Patches the android/ and ios/ folders that `flutter create` generates so a release build can be signed and can reach the server.
Usage: prepare_platforms.py <flutter-project-dir>   (env: APP_LABEL, ALLOW_CLEARTEXT=true|false, KEYSTORE_PROPERTIES=1 when android/key.properties exists)"""
import os, re, sys

root = sys.argv[1]
label = os.environ.get("APP_LABEL", "Workflow ERP")
cleartext = os.environ.get("ALLOW_CLEARTEXT", "false").lower() == "true"
signed = os.path.exists(os.path.join(root, "android", "key.properties"))

# ---- AndroidManifest: INTERNET permission (the generated main manifest only has it in debug/profile), app label, optional cleartext
mf = os.path.join(root, "android/app/src/main/AndroidManifest.xml")
t = open(mf, encoding="utf-8").read()
if "android.permission.INTERNET" not in t:
    t = t.replace("<application", '<uses-permission android:name="android.permission.INTERNET"/>\n    <application', 1)
t = re.sub(r'android:label="[^"]*"', f'android:label="{label}"', t, count=1)
if cleartext and "usesCleartextTraffic" not in t:
    t = t.replace("<application", '<application android:usesCleartextTraffic="true"', 1)
open(mf, "w", encoding="utf-8").write(t)

# ---- local notifications (prayer reminders): permission, boot/alarm receivers, core-library desugaring
t = open(mf, encoding="utf-8").read()
if "POST_NOTIFICATIONS" not in t:
    t = t.replace("<application", '<uses-permission android:name="android.permission.POST_NOTIFICATIONS"/>\n    <uses-permission android:name="android.permission.RECEIVE_BOOT_COMPLETED"/>\n    <uses-permission android:name="android.permission.VIBRATE"/>\n    <application', 1)
if "ScheduledNotificationReceiver" not in t:
    t = t.replace("</application>", """<receiver android:exported="false" android:name="com.dexterous.flutterlocalnotifications.ScheduledNotificationReceiver"/>
        <receiver android:exported="false" android:name="com.dexterous.flutterlocalnotifications.ScheduledNotificationBootReceiver">
            <intent-filter>
                <action android:name="android.intent.action.BOOT_COMPLETED"/>
                <action android:name="android.intent.action.MY_PACKAGE_REPLACED"/>
                <action android:name="android.intent.action.QUICKBOOT_POWERON"/>
                <action android:name="com.htc.intent.action.QUICKBOOT_POWERON"/>
            </intent-filter>
        </receiver>
    </application>""", 1)
open(mf, "w", encoding="utf-8").write(t)
for gf in ("android/app/build.gradle.kts", "android/app/build.gradle"):
    gp = os.path.join(root, gf)
    if not os.path.exists(gp): continue
    s = open(gp, encoding="utf-8").read()
    if "coreLibraryDesugaring" in s: continue
    if gf.endswith(".kts"):
        s = re.sub(r"compileOptions\s*\{", "compileOptions {\n        isCoreLibraryDesugaringEnabled = true", s, count=1)
        s += '\ndependencies {\n    coreLibraryDesugaring("com.android.tools:desugar_jdk_libs:2.0.4")\n}\n'
    else:
        s = re.sub(r"compileOptions\s*\{", "compileOptions {\n        coreLibraryDesugaringEnabled true", s, count=1)
        s += "\ndependencies {\n    coreLibraryDesugaring 'com.android.tools:desugar_jdk_libs:2.0.4'\n}\n"
    open(gp, "w", encoding="utf-8").write(s)

# ---- release signing
if signed:
    kts = os.path.join(root, "android/app/build.gradle.kts")
    gr = os.path.join(root, "android/app/build.gradle")
    if os.path.exists(kts):
        s = open(kts, encoding="utf-8").read()
        if "keystoreProperties" not in s:
            s = 'import java.util.Properties\nimport java.io.FileInputStream\n\n' + s
            s = s.replace("android {", '''val keystoreProperties = Properties().apply {
    val f = rootProject.file("key.properties")
    if (f.exists()) load(FileInputStream(f))
}

android {''', 1)
            s = s.replace("buildTypes {", '''signingConfigs {
        create("release") {
            keyAlias = keystoreProperties["keyAlias"] as String
            keyPassword = keystoreProperties["keyPassword"] as String
            storeFile = file(keystoreProperties["storeFile"] as String)
            storePassword = keystoreProperties["storePassword"] as String
        }
    }
    buildTypes {''', 1)
            s = re.sub(r'signingConfig\s*=\s*signingConfigs\.getByName\("debug"\)', 'signingConfig = signingConfigs.getByName("release")', s)
            open(kts, "w", encoding="utf-8").write(s)
    elif os.path.exists(gr):
        s = open(gr, encoding="utf-8").read()
        if "keystoreProperties" not in s:
            s = s.replace("android {", '''def keystoreProperties = new Properties()
def keystorePropertiesFile = rootProject.file('key.properties')
if (keystorePropertiesFile.exists()) { keystoreProperties.load(new FileInputStream(keystorePropertiesFile)) }

android {''', 1)
            s = s.replace("buildTypes {", '''signingConfigs {
        release {
            keyAlias keystoreProperties['keyAlias']
            keyPassword keystoreProperties['keyPassword']
            storeFile keystoreProperties['storeFile'] ? file(keystoreProperties['storeFile']) : null
            storePassword keystoreProperties['storePassword']
        }
    }
    buildTypes {''', 1)
            s = s.replace("signingConfig signingConfigs.debug", "signingConfig signingConfigs.release")
            open(gr, "w", encoding="utf-8").write(s)

# ---- iOS display name
pl = os.path.join(root, "ios/Runner/Info.plist")
if os.path.exists(pl):
    p = open(pl, encoding="utf-8").read()
    p = re.sub(r"(<key>CFBundleDisplayName</key>\s*<string>)[^<]*(</string>)", rf"\g<1>{label}\g<2>", p)
    open(pl, "w", encoding="utf-8").write(p)
print("platforms prepared; signed =", signed, "cleartext =", cleartext)
