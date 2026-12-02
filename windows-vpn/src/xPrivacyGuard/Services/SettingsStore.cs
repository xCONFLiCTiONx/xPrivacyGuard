using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using xPrivacyGuard.Models;

namespace xPrivacyGuard.Services;

public sealed class SettingsStore
{
    private const string DpapiPrefix = "dpapi:v1:";
    private static readonly byte[] DpapiEntropy = Encoding.UTF8.GetBytes("xPrivacyGuard.SettingsStore.v1");

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    public string AppDataDirectory { get; }

    public string IdentityDirectory => Path.Combine(AppDataDirectory, "aether-identity");
    private string SettingsPath => Path.Combine(AppDataDirectory, "settings.json");

    public SettingsStore()
    {
        AppDataDirectory = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "xCONFLiCTiONx", "xPrivacyGuard");
        TryMigrateLegacyAppData();
    }

    public SettingsStore(string appDataDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(appDataDirectory);
        AppDataDirectory = appDataDirectory;
    }

    public static bool HasSecrets(AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        return !string.IsNullOrWhiteSpace(settings.CloudflareOne?.AccessToken)
               || !string.IsNullOrWhiteSpace(settings.CloudflareOne?.ServiceClientSecret)
               || !string.IsNullOrWhiteSpace(settings.XSecurityApiKey);
    }

    private void TryMigrateLegacyAppData()
    {
        try
        {
            if (File.Exists(SettingsPath)) return;
            var legacyDir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "xCONFLiCTiONx", "xPrivacyVPN");
            if (!Directory.Exists(legacyDir)) return;
            Directory.CreateDirectory(AppDataDirectory);
            foreach (var dir in Directory.GetDirectories(legacyDir, "*", SearchOption.AllDirectories))
            {
                Directory.CreateDirectory(dir.Replace(legacyDir, AppDataDirectory, StringComparison.OrdinalIgnoreCase));
            }
            foreach (var file in Directory.GetFiles(legacyDir, "*", SearchOption.AllDirectories))
            {
                var dest = file.Replace(legacyDir, AppDataDirectory, StringComparison.OrdinalIgnoreCase);
                if (!File.Exists(dest)) File.Copy(file, dest);
            }
        }
        catch { }
    }

    public AppSettings Load()
    {
        try
        {
            if (!File.Exists(SettingsPath)) return new AppSettings();
            var settings = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(SettingsPath), JsonOptions)
                           ?? new AppSettings();
            settings.CloudflareOne ??= new CloudflareOneConfig();

            var migratedPlaintext = UnprotectSecretsInPlace(settings);
            if (migratedPlaintext)
            {
                try { Save(settings); } catch { }
            }

            return settings;
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            return new AppSettings();
        }
    }

    public void Save(AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        Directory.CreateDirectory(AppDataDirectory);

        var copy = CloneSettings(settings);
        copy.CloudflareOne.AccessToken = ProtectSecret(copy.CloudflareOne.AccessToken);
        copy.CloudflareOne.ServiceClientSecret = ProtectSecret(copy.CloudflareOne.ServiceClientSecret);
        copy.XSecurityApiKey = ProtectSecret(copy.XSecurityApiKey);

        var tmp = SettingsPath + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(copy, JsonOptions));
        File.Move(tmp, SettingsPath, overwrite: true);
    }

    public void ExportBackup(string destinationFile, AppSettings settings, IEnumerable<string> excludedApps, bool includeSecrets = false)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var copy = CloneSettings(settings);
        if (includeSecrets)
        {
            UnprotectSecretsInPlace(copy);
        }
        else
        {
            copy.CloudflareOne.AccessToken = "";
            copy.CloudflareOne.ServiceClientSecret = "";
            copy.XSecurityApiKey = "";
        }

        var backup = new SettingsBackupDocument
        {
            Version = 1,
            ExportedAtUtc = DateTimeOffset.UtcNow,
            SecretsExcluded = !includeSecrets,
            Settings = copy,
            IncludedApplications = excludedApps.ToArray()
        };
        File.WriteAllText(destinationFile, JsonSerializer.Serialize(backup, JsonOptions));
    }

    public SettingsBackupDocument? ImportBackup(string sourceFile)
    {
        if (!File.Exists(sourceFile)) return null;
        var doc = JsonSerializer.Deserialize<SettingsBackupDocument>(File.ReadAllText(sourceFile), JsonOptions);
        if (doc?.Settings is not null)
        {
            doc.Settings.CloudflareOne ??= new CloudflareOneConfig();
            UnprotectSecretsInPlace(doc.Settings);
        }
        return doc;
    }

    private static AppSettings CloneSettings(AppSettings source)
    {
        var clone = JsonSerializer.Deserialize<AppSettings>(JsonSerializer.Serialize(source, JsonOptions), JsonOptions)
                    ?? new AppSettings();
        clone.CloudflareOne ??= new CloudflareOneConfig();
        return clone;
    }

    private static bool UnprotectSecretsInPlace(AppSettings settings)
    {
        settings.CloudflareOne.AccessToken = UnprotectSecret(
            settings.CloudflareOne.AccessToken, "CloudflareOne.AccessToken", out var accessPlaintext);
        settings.CloudflareOne.ServiceClientSecret = UnprotectSecret(
            settings.CloudflareOne.ServiceClientSecret, "CloudflareOne.ServiceClientSecret", out var secretPlaintext);
        settings.XSecurityApiKey = UnprotectSecret(
            settings.XSecurityApiKey, "XSecurityApiKey", out var apiKeyPlaintext);
        return accessPlaintext || secretPlaintext || apiKeyPlaintext;
    }

    private static string ProtectSecret(string? plaintext)
    {
        if (string.IsNullOrEmpty(plaintext)) return "";
        if (plaintext.StartsWith(DpapiPrefix, StringComparison.Ordinal)) return plaintext;

        var bytes = Encoding.UTF8.GetBytes(plaintext);
        var protectedBytes = ProtectedData.Protect(bytes, DpapiEntropy, DataProtectionScope.CurrentUser);
        return DpapiPrefix + Convert.ToBase64String(protectedBytes);
    }

    private static string UnprotectSecret(string? stored, string fieldName, out bool wasPlaintext)
    {
        wasPlaintext = false;
        if (string.IsNullOrEmpty(stored)) return "";
        if (!stored.StartsWith(DpapiPrefix, StringComparison.Ordinal))
        {
            wasPlaintext = true;
            return stored;
        }

        try
        {
            var protectedBytes = Convert.FromBase64String(stored[DpapiPrefix.Length..]);
            var bytes = ProtectedData.Unprotect(protectedBytes, DpapiEntropy, DataProtectionScope.CurrentUser);
            return Encoding.UTF8.GetString(bytes);
        }
        catch (Exception ex) when (ex is CryptographicException or FormatException)
        {
            VpnLogger.Warn("Settings", $"Could not decrypt {fieldName}; clearing stored value.");
            return "";
        }
    }
}

public sealed class SettingsBackupDocument
{
    public int Version { get; set; } = 1;
    public DateTimeOffset ExportedAtUtc { get; set; }
    public bool SecretsExcluded { get; set; }
    public AppSettings Settings { get; set; } = new();
    public string[] IncludedApplications { get; set; } = [];
    public FilterSourceBackup[] FilterSources { get; set; } = [];
}

public sealed class FilterSourceBackup
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public FilterSourceType Type { get; set; }
    public string UrlOrPath { get; set; } = "";
    public bool Enabled { get; set; } = true;
    public string Content { get; set; } = "";
}
