# Agent Notes — xPrivacyGuard

## Pending Security Fixes
- **Encrypt tokens at rest (Windows)**: In `windows-vpn/src/xPrivacyGuard/Services/SettingsStore.cs`, encrypt `CloudflareOne.AccessToken`, `ServiceClientSecret`, and `XSecurityApiKey` using Windows DPAPI (`ProtectedData.Protect` with `DataProtectionScope.CurrentUser`) before saving `settings.json`, and strip or warn before including secrets in backup exports.
- **Chrome extension cleanup (optional)**: Review whether `file:///*` in `chrome-extension/manifest.json` `host_permissions` is actually needed; remove it if not.
