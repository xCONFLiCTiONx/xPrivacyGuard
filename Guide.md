# xPrivacyGuard Setup Guide

This guide explains how to install xPrivacyGuard on a fresh Windows PC and Android phone, load its Chrome extension, and optionally host your own filter lists on an Ubuntu server. It deliberately separates device-side protection from optional server infrastructure.

- Project: https://github.com/xCONFLiCTiONx/xPrivacyGuard
- Releases: https://github.com/xCONFLiCTiONx/xPrivacyGuard/releases
- Android Studio: https://developer.android.com/studio
- Android SDK setup: https://developer.android.com/tools
- Android platform tools / ADB: https://developer.android.com/tools/releases/platform-tools
- Android NDK: https://developer.android.com/ndk/downloads
- JDK 17: https://adoptium.net/temurin/releases/?version=17
- Rust: https://www.rust-lang.org/tools/install
- cargo-ndk: https://github.com/bbqsrc/cargo-ndk
- Cloudflare Zero Trust: https://one.dash.cloudflare.com/
- Cloudflare device enrollment: https://developers.cloudflare.com/cloudflare-one/connections/connect-devices/warp/
- Chrome extension developer mode: https://developer.chrome.com/docs/extensions/get-started/tutorial/hello-world

## 1. Understand the components

| Component | Install location | Purpose |
|---|---|---|
| Windows VPN app | Windows 10/11 x64 PC | Cloudflare One/MASQUE or supported WireGuard transport, packet filtering, split tunneling and Windows firewall enforcement. |
| Android VPN app | Android 8.0+ phone or emulator | Native Android VPN service, tunnel, per-app routing, DNS and packet filtering. No root required. |
| Chrome extension | Chrome-based desktop browser | Page-level privacy, tracking-parameter cleanup, fingerprint protections, cookie controls and network/cosmetic rules. |
| Privacy filter lists | Local file, public raw URL, or your own server | Reusable rule lists downloaded by supported clients. |
| Optional xServer | Your own Linux server | Can serve filter-list files and other services you intentionally configure. It is not required for the VPN apps to work. |

The Windows and Android VPN clients are separate platform builds. The Chrome extension is an additional browser layer, not a replacement for the system VPN.

## 2. Clone the source

Install Git for Windows from https://git-scm.com/download/win if needed.

```powershell
git clone --recurse-submodules https://github.com/xCONFLiCTiONx/xPrivacyGuard.git
Set-Location .\xPrivacyGuard
```

The Android build uses a pinned Aether Git submodule. If you already cloned without submodules:

```powershell
git submodule update --init --recursive
```

Do not publish Cloudflare enrollment data, service tokens, WireGuard private keys, signing credentials, or local app settings.

## 3. Install xPrivacyGuard on Windows

### Requirements

- Windows 10/11 x64.
- .NET 8 SDK or newer with Windows Desktop support.
- Visual Studio Build Tools with **Desktop development with C++** and a Windows SDK.
- Rust stable MSVC toolchain targeting `x86_64-pc-windows-msvc`.
- NASM when rebuilding the native Aether/BoringSSL components.
- The native runtime files used by the app: `aether.dll` and `wintun.dll`.

Official setup links:
- [.NET downloads](https://dotnet.microsoft.com/en-us/download/dotnet/8.0)
- [Visual Studio downloads](https://visualstudio.microsoft.com/downloads/)
- [Rust installation](https://www.rust-lang.org/tools/install)
- [NASM](https://www.nasm.us/)
- [Wintun](https://www.wintun.net/)

### Build and deploy

Open a Visual Studio Developer PowerShell in the repository's `windows-vpn` directory.

For a quick WPF build when the required native DLLs are already present:

```powershell
dotnet build .\xPrivacyGuard.Windows.sln -c Release
```

For a full native build and publish:

```powershell
.\scripts\windows\build-test.ps1
```

The full script checks out the pinned Aether revision, applies the tracked integration patch, builds the native library, verifies required exports, and publishes the app with its native dependencies.

To republish without rebuilding Aether:

```powershell
.\scripts\windows\build-test.ps1 -SkipNativeRebuild
```

The wrapper deployment script is also available:

```powershell
.\.build.ps1
```

It deploys the Windows application under the current user's local application programs directory. A code-signing certificate is not included in the repository; if you use a signed release, verify its publisher and signature independently.

### First run

1. Launch xPrivacyGuard.
2. Review the tunnel transport and authentication options.
3. If using Cloudflare One, use your own Zero Trust organization/team and complete the supported email-code enrollment or your organization's configured service-token flow.
4. Approve the Windows networking/adapter prompts required by the app.
5. Configure the tunnel and connect.
6. Confirm the app reports a connected state before relying on it.
7. Add filter-list URLs or import local text files.
8. Configure per-app routing and private/split DNS only after understanding which traffic should bypass the tunnel.
9. Test access to ordinary websites and any local services you need.

Cloudflare Zero Trust enrollment is tied to the organization you control. This guide does not provide a team name, account, enrollment token, certificate, or device identity.

## 4. Install xPrivacyGuard on Android

### Requirements

- Android 8.0 / API 26 or later.
- Android SDK and Android NDK.
- JDK 17.
- Rust stable and Android Rust targets.
- cargo-ndk.
- PowerShell 5.1 or later for the supplied Windows build scripts.

Install Android Studio and use **SDK Manager** to install:
- Android SDK Platform for the app's configured compile/target level.
- Android SDK Build-Tools.
- Android SDK Platform-Tools (includes ADB).
- Android NDK (side by side).
- Android Emulator only if you also want to test in an emulator.

Set `JAVA_HOME` to JDK 17 and `ANDROID_HOME` or `ANDROID_SDK_ROOT` to your SDK directory. Android Studio's bundled JBR may be used if it is compatible with the project's required JDK; the current project requirements specify JDK 17.

Install the Rust Android targets and cargo-ndk:

```powershell
rustup target add aarch64-linux-android
rustup target add x86_64-linux-android
cargo install cargo-ndk
```

### Build the native Aether libraries and APK

From the repository root:

```powershell
Set-Location .\android-vpn
.\scripts\build-aether-android.ps1
.\.build.ps1
```

The native build creates libraries for the supported `arm64-v8a` and `x86_64` ABIs and applies the tracked Android integration patches to the local Aether submodule. The app build script creates the Release APK and installs/launches it if an authorized ADB device is connected.

To build without a phone attached:

```powershell
.\gradlew.bat :app:assembleRelease
```

The APK is produced under `app\build\outputs\apk\release\`.

### Connect your physical phone

1. On the phone, enable Developer options by tapping **Build number** repeatedly in Android's About phone settings.
2. Enable **USB debugging**.
3. Connect the phone to the Windows PC with a data-capable USB cable.
4. Accept the debugging authorization prompt on the phone.
5. In PowerShell, verify the device:

```powershell
adb devices
```

6. Run `android-vpn\.build.ps1` again, or install the built APK with:

```powershell
adb install -r .\app\build\outputs\apk\release\app-release.apk
```

7. Open xPrivacyGuard on the phone and approve Android's VPN connection request.
8. Enroll using your own Cloudflare Zero Trust organization or configure your own WireGuard profile if using that transport.
9. Configure DNS, filters and per-app routing, then test normal connectivity and any apps you intentionally exclude.

Android allows only one active VPN service at a time. Disconnect other VPN applications before connecting xPrivacyGuard. Do not import someone else's WireGuard profile or Cloudflare enrollment material.

If the app is already installed with a different signing key, Android may reject an update. The supplied build script intentionally does not uninstall the existing app or erase its data. Use the same signing key for updates or make a separate, verified backup before changing signatures.

## 5. Install the Chrome extension

The extension source is in `chrome-extension/`.

1. Open Chrome and visit `chrome://extensions`.
2. Enable **Developer mode**.
3. Select **Load unpacked**.
4. Choose the repository's `chrome-extension` directory.
5. Pin the extension if desired.
6. Open its settings and add only the filter lists you want.
7. Review optional permissions before granting them.

When developing or updating the extension, use **Reload** on its extension card after changing files. Keep the browser and extension updated.

The extension stores its settings and list data locally in browser extension storage/IndexedDB. Remote filter lists are treated as data; they are not executed as remote JavaScript. Its supported rule syntax is a documented subset, not full uBlock Origin compatibility.

## 6. Configure filter lists

You can use filters in three ways:

1. Import a downloaded `.txt` file locally.
2. Subscribe to a raw HTTPS URL hosted by a public source you trust.
3. Host your own copy on a server you control.

The repository's filter-list directory contains general and site-specific lists. Example public raw URLs follow this pattern:

```text
https://raw.githubusercontent.com/xCONFLiCTiONx/xPrivacyGuard/main/privacy-filters/xCONFLiCTiONx/filters.txt
https://raw.githubusercontent.com/xCONFLiCTiONx/xPrivacyGuard/main/privacy-filters/Peacock/filters.txt
https://raw.githubusercontent.com/xCONFLiCTiONx/xPrivacyGuard/main/privacy-filters/Tubi/filters.txt
```

Review each list before enabling it. Aggressive rules can break websites or streaming playback. Start with one list, verify the sites and apps you use, then add more.

## 7. Optional: host filter lists on your own xServer

The filter files are ordinary text files. An Ubuntu server can host them using a web server such as Caddy or Nginx. This is optional; xPrivacyGuard does not require xServer.

A safe pattern is:

1. Clone the repository on your own server or transfer only the `privacy-filters/` directory.
2. Configure your web server to serve that directory as static files.
3. Use a hostname and DNS record that you create in your own network.
4. Keep the origin private to your LAN/VPN unless you have a deliberate reason to publish the lists.
5. Add the resulting HTTPS list URL to each client.
6. Confirm the URL returns plain text and does not expose server administration or other directories.

Do not copy a private hostname, LAN address, DNS configuration, tunnel token, or firewall rule from someone else's setup. Use your own values. A local-only hostname will not resolve on a phone outside your home network unless you provide a secure remote DNS/access path.

The filter list content itself is not secret, but the server's management interface and credentials are. Never expose those just to serve text files.

## 8. Updates and recovery

Update source code on a development PC:

```powershell
git pull --ff-only
git submodule update --init --recursive
```

Review release notes before installing a new build. Back up app settings using the application's supported export feature before major changes. Do not assume Android app-private enrollment data can be restored by copying repository files.

If a tunnel fails, disconnect and inspect the app's status/logs, verify your own Cloudflare organization or WireGuard configuration, check system time and network reachability, and confirm no other VPN is active. If filtering causes a site to fail, disable the newest list/rule first and retest.

## 9. Privacy checklist

- Use your own Cloudflare Zero Trust organization and credentials.
- Keep service tokens, enrollment material, WireGuard private keys and signing keys out of Git.
- Never post unredacted logs, settings exports, screenshots or device identifiers publicly.
- Use only filter URLs you trust; lists can block legitimate traffic.
- Keep private filter hosting on a network you control.
- Review the source and permissions before deploying in a sensitive environment.

For help, use the [GitHub issues page](https://github.com/xCONFLiCTiONx/xPrivacyGuard/issues). Remove personal information from diagnostic output before posting.
