using System.Security.Cryptography;
using System.Text;

namespace MockDtrSmartApp.Helpers;

/// <summary>
/// Random values for the SMART launch: state and the PKCE code_verifier / code_challenge (RFC 7636, method S256).
/// </summary>
public static class Pkce
{
    /// <summary>A random URL-safe value from the given number of random bytes (32 bytes = 43 characters).</summary>
    public static string NewRandom(int bytes)
    {
        return Base64Url(RandomNumberGenerator.GetBytes(bytes));
    }

    /// <summary>S256 code_challenge of a code_verifier: base64url(SHA-256(ASCII(verifier))).</summary>
    public static string Challenge(string verifier)
    {
        byte[] hash = SHA256.HashData(Encoding.ASCII.GetBytes(verifier));
        return Base64Url(hash);
    }

    /// <summary>Base64 without padding, with - and _ instead of + and /.</summary>
    private static string Base64Url(byte[] bytes)
    {
        return Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    }
}
