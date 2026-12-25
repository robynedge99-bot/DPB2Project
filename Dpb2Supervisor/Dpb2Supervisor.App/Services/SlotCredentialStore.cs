using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace Dpb2Supervisor.App.Services;

/// <summary>
/// Stores optional per-slot passwords encrypted with Windows DPAPI (<see cref="DataProtectionScope.CurrentUser"/>)
/// outside <c>orchestrator.json</c>. Passwords are never logged or returned to callers over HTTP.
/// </summary>
public sealed class SlotCredentialStore
{
    private readonly string _credentialsDir;

    public SlotCredentialStore(string? customCredentialsDir = null)
    {
        _credentialsDir = string.IsNullOrWhiteSpace(customCredentialsDir)
            ? Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Dpb2Supervisor",
                "credentials")
            : customCredentialsDir;
    }

    public bool HasPassword(string slotId) =>
        File.Exists(GetCredentialPath(slotId));

    public void SavePassword(string slotId, string password)
    {
        if (string.IsNullOrWhiteSpace(slotId))
            throw new ArgumentException("SlotId must not be empty.", nameof(slotId));
        if (string.IsNullOrEmpty(password))
            throw new ArgumentException("Password must not be empty.", nameof(password));

        Directory.CreateDirectory(_credentialsDir);
        byte[] plainBytes = Encoding.UTF8.GetBytes(password);
        byte[] protectedBytes = ProtectedData.Protect(plainBytes, GetEntropy(slotId), DataProtectionScope.CurrentUser);
        Array.Clear(plainBytes);

        string target = GetCredentialPath(slotId);
        string tmp = $"{target}.{Guid.NewGuid():N}.tmp";
        File.WriteAllBytes(tmp, protectedBytes);
        File.Move(tmp, target, overwrite: true);
    }

    public string? TryLoadPassword(string slotId)
    {
        string path = GetCredentialPath(slotId);
        if (!File.Exists(path))
            return null;

        byte[] protectedBytes = File.ReadAllBytes(path);
        byte[] plainBytes = ProtectedData.Unprotect(protectedBytes, GetEntropy(slotId), DataProtectionScope.CurrentUser);
        try
        {
            return Encoding.UTF8.GetString(plainBytes);
        }
        finally
        {
            Array.Clear(plainBytes);
        }
    }

    public bool DeletePassword(string slotId)
    {
        string path = GetCredentialPath(slotId);
        if (!File.Exists(path))
            return false;

        File.Delete(path);
        return true;
    }

    private string GetCredentialPath(string slotId)
    {
        string safe = SanitizeSlotId(slotId);
        return Path.Combine(_credentialsDir, $"{safe}.bin");
    }

    private static byte[] GetEntropy(string slotId) =>
        Encoding.UTF8.GetBytes($"Dpb2Supervisor.SlotCred:{slotId.Trim().ToLowerInvariant()}");

    private static string SanitizeSlotId(string slotId)
    {
        var sb = new StringBuilder(slotId.Length);
        foreach (char c in slotId.Trim())
        {
            sb.Append(char.IsLetterOrDigit(c) || c == '-' || c == '_' ? c : '_');
        }
        return sb.ToString();
    }
}
