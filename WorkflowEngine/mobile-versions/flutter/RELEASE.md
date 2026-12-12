# Releasing the Flutter app (Google Play, then App Store)

Everything is built by GitHub Actions: **Actions → "Flutter release (Android APK/AAB + iOS)" → Run workflow**
(or push a tag such as `v1.0.0`). The result is attached to a GitHub Release: `WorkflowERP-<version>.apk` (install directly),
`WorkflowERP-<version>.aab` (upload to Google Play) and the iOS build.

The `android/` and `ios/` folders are generated in CI by `flutter create` and patched by `tool/prepare_platforms.py`
(INTERNET permission, app name, release signing), so they are not stored in the repository.

## One-time setup
Repository → Settings → Secrets and variables → Actions.

**Variable (optional):** `APP_ID` - your permanent package/bundle id, e.g. `com.yourcompany.workflowerp` (default `com.workflowerp.mobile`).
It cannot be changed after the first Play upload.

**Android signing (required for Google Play).** Create an upload key once and keep the file safe:

    keytool -genkey -v -keystore upload-keystore.jks -keyalg RSA -keysize 2048 -validity 10000 -alias upload
    base64 -w0 upload-keystore.jks      # macOS: base64 -i upload-keystore.jks

Secrets: `ANDROID_KEYSTORE_BASE64` (that base64 text), `ANDROID_KEYSTORE_PASSWORD`, `ANDROID_KEY_ALIAS` (`upload`), `ANDROID_KEY_PASSWORD` (optional, defaults to the store password).
Without them the APK is signed with the debug key: fine for testing, rejected by Google Play.

**iOS signing (required for the App Store; needs an Apple Developer account).** Secrets: `IOS_CERT_P12_BASE64` (Apple Distribution certificate exported as .p12, base64),
`IOS_CERT_PASSWORD`, `IOS_PROFILE_BASE64` (App Store provisioning profile for `APP_ID`, base64), `IOS_TEAM_ID`.
Optional, to upload to TestFlight automatically: `APPSTORE_API_KEY_P8`, `APPSTORE_API_KEY_ID`, `APPSTORE_ISSUER_ID`.
Without them only an unsigned `.app` zip is produced.

## Google Play
1. Create the app in Play Console, then upload the `.aab` to an Internal testing track first (enrol in Play App Signing when asked).
2. The app talks to your own server: the login screen takes the server address. Use an **https** address for production.
   `allow_cleartext` (workflow input) permits plain `http://` for test servers only.
3. Fill in the store listing, privacy policy and Data safety form (the app sends login and ERP data to your server).

## Version numbers
`version_name` is the input (or the tag) and `versionCode`/build number is the workflow run number, so every upload is higher than the last.
