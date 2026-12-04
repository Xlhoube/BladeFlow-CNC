using System;
using System.Security.Cryptography;
using System.Text;

namespace BladeFlow.Core.Config;

/// <summary>
/// Verifies technician/administrator password access using constant-time SHA-256 comparison.
/// </summary>
public static class TechnicianAuthService
{
    // SHA-256 of uppercase normalized technician access code
    private static readonly byte[] ExpectedPasswordHash =
        Convert.FromHexString("eeb2d2bec53a678e3b7bc11d3cc9d2fe09822f46e7eb6077283fcbcfff67cc17");

    public static bool VerifyPassword(string? candidate)
    {
        if (string.IsNullOrWhiteSpace(candidate))
            return false;

        string normalized = candidate.Trim().ToUpperInvariant();
        byte[] actualHash = SHA256.HashData(Encoding.UTF8.GetBytes(normalized));
        return CryptographicOperations.FixedTimeEquals(actualHash, ExpectedPasswordHash);
    }
}
