using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace Dpb2Supervisor.App.Services;

/// <summary>
/// Manages the local loopback API Bearer token stored at <c>%LOCALAPPDATA%\Dpb2Supervisor\api.token</c>.
/// Never logs or exposes the token value in responses.
/// </summary>
public sealed class ApiTokenManager
{
    private readonly string _tokenPath;
    private readonly string _token;
    private readonly byte[] _tokenBytes;

    public string TokenFilePath => _tokenPath;

    public ApiTokenManager(string? customTokenPath = null)
    {
        _tokenPath = string.IsNullOrWhiteSpace(customTokenPath)
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Dpb2Supervisor", "api.token")
            : customTokenPath;

        _token = LoadOrCreateToken(_tokenPath);
        _tokenBytes = Encoding.UTF8.GetBytes(_token);
    }

    /// <summary>
    /// Returns the local API token for loopback-only browser auto-authentication. Never log this value.
    /// </summary>
    public string GetTokenForLoopbackUi() => _token;

    public bool ValidateAuthorizationHeader(string? authorizationHeader)
    {
        if (string.IsNullOrWhiteSpace(authorizationHeader))
            return false;

        const string prefix = "Bearer ";
        if (!authorizationHeader.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            return false;

        string candidate = authorizationHeader.Substring(prefix.Length).Trim();
        if (candidate.Length == 0)
            return false;

        byte[] candidateBytes = Encoding.UTF8.GetBytes(candidate);
        return candidateBytes.Length == _tokenBytes.Length &&
               CryptographicOperations.FixedTimeEquals(candidateBytes, _tokenBytes);
    }

    private static string LoadOrCreateToken(string path)
    {
        if (File.Exists(path))
        {
            string existing = File.ReadAllText(path).Trim();
            if (existing.Length >= 32)
                return existing;
        }

        string dir = Path.GetDirectoryName(path) ?? string.Empty;
        if (!string.IsNullOrWhiteSpace(dir))
            Directory.CreateDirectory(dir);

        string generated = Convert.ToHexString(RandomNumberGenerator.GetBytes(32)).ToLowerInvariant();
        string tmp = $"{path}.{Guid.NewGuid():N}.tmp";
        File.WriteAllText(tmp, generated, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        File.Move(tmp, path, overwrite: true);
        return generated;
    }
}
