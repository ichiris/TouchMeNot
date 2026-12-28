using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using TouchMeNot.Models;

namespace TouchMeNot.Services;

public sealed class ConfigService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    private readonly object _sync = new();
    private readonly string _configPath;
    private AppConfig _config;

    public static string GetDataDirectory()
    {
        var portableFlag = Path.Combine(AppContext.BaseDirectory, "portable.mode");
        var dir = File.Exists(portableFlag)
            ? Path.Combine(AppContext.BaseDirectory, "data")
            : Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "TouchMeNot");
        Directory.CreateDirectory(dir);
        return dir;
    }

    public ConfigService()
    {
        var appDataDir = GetDataDirectory();
        _configPath = Path.Combine(appDataDir, "config.json");
        _config = LoadInternal();
    }

    public AppConfig GetSnapshot()
    {
        lock (_sync)
        {
            var json = JsonSerializer.Serialize(_config, JsonOptions);
            return JsonSerializer.Deserialize<AppConfig>(json, JsonOptions) ?? new AppConfig();
        }
    }

    public bool HasPassword
    {
        get
        {
            lock (_sync)
            {
                return !string.IsNullOrWhiteSpace(_config.PasswordHash)
                    && !string.IsNullOrWhiteSpace(_config.PasswordSalt);
            }
        }
    }

    public void Update(Action<AppConfig> mutator)
    {
        lock (_sync)
        {
            mutator(_config);
            SaveInternal(_config);
        }
    }

    public void SetPassword(string plainPassword)
    {
        if (string.IsNullOrEmpty(plainPassword) || plainPassword.Length < 4)
        {
            throw new ArgumentException("密码长度至少 4 位", nameof(plainPassword));
        }

        const int iterations = 210_000;
        var salt = RandomNumberGenerator.GetBytes(16);
        var hash = Rfc2898DeriveBytes.Pbkdf2(
            plainPassword,
            salt,
            iterations,
            HashAlgorithmName.SHA256,
            32);

        Update(cfg =>
        {
            cfg.PasswordSalt = Convert.ToBase64String(salt);
            cfg.PasswordHash = Convert.ToBase64String(hash);
            cfg.PasswordIterations = iterations;
        });
    }

    public bool VerifyPassword(string plainPassword)
    {
        if (string.IsNullOrEmpty(plainPassword))
        {
            return false;
        }

        string? saltB64;
        string? hashB64;
        int iterations;

        lock (_sync)
        {
            saltB64 = _config.PasswordSalt;
            hashB64 = _config.PasswordHash;
            iterations = _config.PasswordIterations > 0 ? _config.PasswordIterations : 210_000;
        }

        if (string.IsNullOrWhiteSpace(saltB64) || string.IsNullOrWhiteSpace(hashB64))
        {
            return false;
        }

        try
        {
            var salt = Convert.FromBase64String(saltB64);
            var expected = Convert.FromBase64String(hashB64);
            var actual = Rfc2898DeriveBytes.Pbkdf2(
                plainPassword,
                salt,
                iterations,
                HashAlgorithmName.SHA256,
                expected.Length);

            return CryptographicOperations.FixedTimeEquals(actual, expected);
        }
        catch
        {
            return false;
        }
    }

    private AppConfig LoadInternal()
    {
        try
        {
            if (File.Exists(_configPath))
            {
                var json = File.ReadAllText(_configPath);
                var loaded = JsonSerializer.Deserialize<AppConfig>(json, JsonOptions);
                if (loaded is not null)
                {
                    loaded.LockedApps ??= new List<LockedAppEntry>();
                    return loaded;
                }
            }
        }
        catch
        {
            // Fall back to fresh config if file is corrupted.
        }

        return new AppConfig();
    }

    private void SaveInternal(AppConfig config)
    {
        var tempPath = _configPath + ".tmp";
        var json = JsonSerializer.Serialize(config, JsonOptions);
        File.WriteAllText(tempPath, json);
        File.Move(tempPath, _configPath, overwrite: true);
    }
}
