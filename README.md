# xPrivacyGuard

**xPrivacyGuard is an all-in-one privacy, Zero Trust VPN, ad and tracker blocker, and browser fingerprint defense suite for Windows, Android, and Chrome.**

Instead of juggling separate VPN apps, DNS firewalls, ad blockers, and browser privacy extensions, xPrivacyGuard brings encrypted Cloudflare One MASQUE tunneling, on-device packet and DNS filtering, and anti-fingerprinting together under one fast, locally controlled roof.

> **Fresh setup:** See the [xPrivacyGuard Setup Guide](Guide.md) for Windows, Android phone, Chrome extension, and optional self-hosted filter-list installation.

---

## Why xPrivacyGuard?

- **Most VPNs only hide your IP** — they still let ads, tracking pixels, and telemetry slip through your tunnel.
- **Separate ad blockers and VPNs conflict** — especially on Android, where only one VPN service can run at a time.
- **Browser trackers follow you anyway** — through canvas/WebGL fingerprinting, tracking URL parameters, and persistent cookies.
- **xPrivacyGuard unifies every layer** — combining Zero Trust MASQUE & WireGuard tunneling, real-time DNS/SNI/HTTP filtering, and browser fingerprint defense across all your devices.

---

## Key Features

### Zero Trust VPN & Encrypted Tunneling
- **Cloudflare One MASQUE Tunnel** — Native raw-IP CONNECT-IP tunneling over HTTP/3 (QUIC) with HTTP/2 fallback, powered directly by the Aether core without needing the official Cloudflare app.
- **Fail-Closed Kill Switch** — Windows Filtering Platform (WFP) enforcement and Android socket protection ensure unencrypted traffic never leaks if a tunnel drops.
- **Per-App Split Tunneling** — Choose exactly which apps route through the encrypted VPN tunnel and which stay on your local network, with automatic RFC1918 LAN bypass.

### On-Device Ad, Tracker & Packet Filtering
- **Live DNS, TLS SNI & HTTP Inspection** — Blocks ad servers, trackers, and telemetry in real time before connections complete, across every app on your device.
- **Flexible Filter Lists** — Import remote Adblock Plus, uBlock, AdGuard, or hosts-style `filters.txt` lists, add custom rules, and verify rules instantly with the built-in Rule Tester.
- **Split & Private DNS** — Route internal domains to your local DNS server while protecting public queries through Cloudflare Zero Trust DNS (DoH, DoT, IPv4/IPv6).

### Browser Fingerprint & Privacy Shield
- **Anti-Fingerprinting & GPC** — Defends against browser fingerprinting, broadcasts Global Privacy Control (GPC), and strips tracking parameters from URLs automatically.
- **Built-In Cookie Manager** — Automatically clears unwanted site cookies while letting you whitelist trusted domains with one click.
- **Daily & Cautious Modes** — Switch protection strictness globally or per site, mute noisy tabs, and inspect live blocked/cosmetic filter counters from the popup.

---

## Platforms & Components

| Component | Platform | What It Does |
|---|---|---|
| **xPrivacyGuard for Windows** | Windows | Native WPF desktop app with always-on Cloudflare One MASQUE VPN, Wintun + WFP fail-closed kill switch, per-app split tunneling, live DNS/SNI/HTTP filtering, Split DNS, and device posture sync. |
| **xPrivacyGuard for Android** | Android | Full Android `VpnService` client with direct MASQUE and WireGuard tunneling, Cloudflare Zero Trust enrollment, per-app routing, and on-device ad/tracker filtering — no root required. |
| **xPrivacyGuard Lite** | Android (Lite) | Lightweight, battery-friendly local DNS firewall and ad/tracker blocker for Android devices that do not need full VPN tunneling. |
| **xPrivacyGuard Extension** | Chrome Extension | Manifest V3 browser shield with fingerprint protection, Global Privacy Control, URL parameter sanitization, built-in Cookie Manager, and network/cosmetic ad blocking. |
| **Privacy Filters** | Filter Lists | Curated Adblock-style ad, tracker, and streaming-safe filter lists ready for local import or self-hosting on your home network. |

---

## How It Works

1. **Enroll & Connect** — Sign in with your Cloudflare Zero Trust team (or WireGuard profile) on Windows or Android to establish an encrypted MASQUE tunnel.
2. **Inspect & Filter On-Device** — Every DNS lookup, TLS SNI handshake, and HTTP request is checked locally against your active filter lists before leaving your device.
3. **Shield Your Browser** — The Chrome extension blocks page-level ads and trackers, randomizes fingerprint surfaces, strips tracking parameters, and cleans unwanted cookies.
4. **Stay In Control** — Monitor live allowed and blocked traffic in real time, toggle per-app or per-site rules, and export settings locally anytime.

---

## Privacy & Security

- **Zero Telemetry & No Tracking** — No analytics beacons, no bundled accounts, and no third-party cloud lock-in.
- **Fail-Closed Network Protection** — Windows WFP rules and Android `VpnService.protect()` prevent tunnel loops and accidental traffic leaks.
- **Local-First Filter Execution** — Remote filter lists are treated as untrusted data and evaluated strictly on your device; no remote JavaScript is ever executed.
- **Open & Inspectable** — Licensed under GPL-3.0 with transparent, auditable components across every platform.

---

## How It Compares

| Capability | Typical VPN / Ad Blocker | xPrivacyGuard |
|---|---|---|
| **VPN + Filtering Together** | Separate apps that conflict on mobile | Unified VPN tunnel + on-device packet filter |
| **Browser Fingerprinting** | Ignored by network VPNs | Dedicated MV3 extension + Cookie Manager |
| **Leak Protection** | Optional or app-level only | Kernel WFP fail-closed kill switch & socket protection |
| **Ownership & Privacy** | Vendor accounts & background telemetry | 100% user-controlled, zero telemetry, self-hostable filters |

---

## Directory Layout & Builds

| Directory | Component | Build Command |
|---|---|---|
| `windows-vpn/` | Windows Desktop App (.NET WPF + Wintun + Aether) | `.\windows-vpn\.build.ps1` / `.\windows-vpn\.build-Installer.ps1` |
| `android-vpn/` | Android Full VPN & Filter Client (Kotlin + Aether) | `.\android-vpn\.build.ps1` |
| `android-vpn-lite/` | Android Lite Local DNS Firewall | `.\android-vpn-lite\.build.ps1` |
| `chrome-extension/` | Chrome Manifest V3 Privacy Extension | `.\chrome-extension\.build.ps1` |
| `privacy-filters/` | Curated Network & Privacy Filter Lists | Self-hosted from an HTTPS URL you configure, or imported locally |
| `assets/` | Shared Brand Icons (`icon.svg`, `icon-512.png`, `icon.ico`) | — |

## Design System

All components share a unified dark-gray and warm-orange aesthetic:
- **Background**: `#121214` · **Surface**: `#1A1A1E` · **Elevated**: `#222227` · **Border**: `#2C2C33`
- **Accent**: `#F38020` (highlight `#FAAD3F`)
- **Status Colors**: Connected `#22C55E` · Connecting `#FAAD3F` · Disconnected `#EF4444`

## License

Licensed under the **GNU General Public License v3.0**. See [LICENSE](LICENSE) for details.
