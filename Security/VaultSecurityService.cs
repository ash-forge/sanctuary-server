using System;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using SanctuaryServer.Data;

namespace SanctuaryServer.Security;

public sealed record VaultStatus(bool HasPin, bool IsLocked, int LockoutSecondsRemaining);

public sealed class VaultSecurityService
{
    private const int Pbkdf2Iterations = 100_000;
    private const int MaxFailedAttempts = 5;
    private static readonly TimeSpan LockoutDuration = TimeSpan.FromSeconds(30);

    private readonly Database _db;
    private readonly object _lock = new();
    private int _failedAttempts;
    private DateTime _lockoutUntilUtc = DateTime.MinValue;
    private volatile bool _isLockedCached;
    private volatile bool _hasPinCached;

    public VaultSecurityService(Database db)
    {
        _db = db;
        RefreshCacheSync();
    }

    public bool IsLocked => _isLockedCached;
    public bool HasPin => _hasPinCached;

    private void RefreshCacheSync()
    {
        try
        {
            var hash = _db.GetSetting("vault_pin_hash").GetAwaiter().GetResult();
            var locked = _db.GetSetting("vault_locked").GetAwaiter().GetResult();
            _hasPinCached = !string.IsNullOrWhiteSpace(hash);
            _isLockedCached = _hasPinCached && string.Equals(locked, "true", StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            _hasPinCached = false;
            _isLockedCached = false;
        }
    }

    public async Task<VaultStatus> GetStatusAsync()
    {
        var hash = await _db.GetSetting("vault_pin_hash");
        var locked = await _db.GetSetting("vault_locked");
        _hasPinCached = !string.IsNullOrWhiteSpace(hash);
        _isLockedCached = _hasPinCached && string.Equals(locked, "true", StringComparison.OrdinalIgnoreCase);

        int remaining = 0;
        lock (_lock)
        {
            if (_lockoutUntilUtc > DateTime.UtcNow)
                remaining = (int)Math.Ceiling((_lockoutUntilUtc - DateTime.UtcNow).TotalSeconds);
        }

        return new VaultStatus(_hasPinCached, _isLockedCached, remaining);
    }

    public async Task<(bool Ok, string Message)> SetPinAsync(string newPin, string? currentPin = null)
    {
        if (string.IsNullOrWhiteSpace(newPin) || newPin.Trim().Length < 4)
            return (false, "PIN must be at least 4 characters.");

        var existingHash = await _db.GetSetting("vault_pin_hash");
        if (!string.IsNullOrWhiteSpace(existingHash))
        {
            if (string.IsNullOrWhiteSpace(currentPin) || !await VerifyPinInternalAsync(currentPin))
                return (false, "Current PIN is incorrect.");
        }

        var salt = RandomNumberGenerator.GetBytes(16);
        var hash = HashPin(newPin.Trim(), salt);

        await _db.SetSetting("vault_pin_salt", Convert.ToBase64String(salt));
        await _db.SetSetting("vault_pin_hash", Convert.ToBase64String(hash));
        _hasPinCached = true;

        return (true, "Privacy Vault PIN configured with PBKDF2-SHA256.");
    }

    public async Task<(bool Ok, string Message)> LockAsync(string? pin = null)
    {
        var existingHash = await _db.GetSetting("vault_pin_hash");
        if (string.IsNullOrWhiteSpace(existingHash))
        {
            if (string.IsNullOrWhiteSpace(pin) || pin.Trim().Length < 4)
                return (false, "Set a PIN (at least 4 characters) to lock the Privacy Vault.");

            var (setOk, setMsg) = await SetPinAsync(pin);
            if (!setOk) return (false, setMsg);
        }

        await _db.SetSetting("vault_locked", "true");
        _isLockedCached = true;
        return (true, "Sanctuary Privacy Vault locked.");
    }

    public async Task<(bool Ok, string Message, int RetryAfterSeconds)> UnlockAsync(string pin)
    {
        lock (_lock)
        {
            if (_lockoutUntilUtc > DateTime.UtcNow)
            {
                var secs = (int)Math.Ceiling((_lockoutUntilUtc - DateTime.UtcNow).TotalSeconds);
                return (false, $"Too many failed PIN attempts. Try again in {secs}s.", secs);
            }
        }

        var existingHash = await _db.GetSetting("vault_pin_hash");
        if (string.IsNullOrWhiteSpace(existingHash))
        {
            await _db.SetSetting("vault_locked", "false");
            _isLockedCached = false;
            return (true, "Vault unlocked.", 0);
        }

        if (string.IsNullOrWhiteSpace(pin) || !await VerifyPinInternalAsync(pin))
        {
            int retryAfter = 0;
            lock (_lock)
            {
                _failedAttempts++;
                if (_failedAttempts >= MaxFailedAttempts)
                {
                    _lockoutUntilUtc = DateTime.UtcNow.Add(LockoutDuration);
                    _failedAttempts = 0;
                    retryAfter = (int)LockoutDuration.TotalSeconds;
                }
            }
            return (false, retryAfter > 0
                ? $"Incorrect PIN. Locked for {retryAfter}s."
                : "Incorrect Privacy Vault PIN.", retryAfter);
        }

        lock (_lock)
        {
            _failedAttempts = 0;
            _lockoutUntilUtc = DateTime.MinValue;
        }

        await _db.SetSetting("vault_locked", "false");
        _isLockedCached = false;
        return (true, "Sanctuary Privacy Vault unlocked.", 0);
    }

    public async Task<(bool Ok, string Message)> ClearPinAsync(string currentPin)
    {
        var existingHash = await _db.GetSetting("vault_pin_hash");
        if (string.IsNullOrWhiteSpace(existingHash))
            return (true, "No Privacy PIN was set.");

        if (string.IsNullOrWhiteSpace(currentPin) || !await VerifyPinInternalAsync(currentPin))
            return (false, "Current PIN is incorrect.");

        await _db.SetSetting("vault_pin_hash", "");
        await _db.SetSetting("vault_pin_salt", "");
        await _db.SetSetting("vault_locked", "false");
        _hasPinCached = false;
        _isLockedCached = false;
        return (true, "Privacy Vault PIN removed.");
    }

    private async Task<bool> VerifyPinInternalAsync(string candidatePin)
    {
        var saltB64 = await _db.GetSetting("vault_pin_salt");
        var hashB64 = await _db.GetSetting("vault_pin_hash");
        if (string.IsNullOrWhiteSpace(saltB64) || string.IsNullOrWhiteSpace(hashB64))
            return false;

        try
        {
            var salt = Convert.FromBase64String(saltB64);
            var expected = Convert.FromBase64String(hashB64);
            var actual = HashPin(candidatePin.Trim(), salt);
            return CryptographicOperations.FixedTimeEquals(actual, expected);
        }
        catch
        {
            return false;
        }
    }

    private static byte[] HashPin(string pin, byte[] salt)
    {
        return Rfc2898DeriveBytes.Pbkdf2(
            Encoding.UTF8.GetBytes(pin),
            salt,
            Pbkdf2Iterations,
            HashAlgorithmName.SHA256,
            32);
    }
}
