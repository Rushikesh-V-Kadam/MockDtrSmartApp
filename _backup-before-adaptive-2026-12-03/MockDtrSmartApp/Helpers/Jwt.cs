using System.Text;
using System.Text.Json.Nodes;

namespace MockDtrSmartApp.Helpers;

/// <summary>Reads the claims of a JWT (the id_token of the token response).</summary>
public static class Jwt
{
    /// <summary>
    /// The payload (claims) of a JWT as JSON, or null when the text is not a JWT.
    /// MOCK APP ONLY: the signature is NOT verified. The claims are used only to show the user and to fill the
    /// QuestionnaireResponse author. A real payer app verifies the id_token with the EHR's public keys (S4 jwks_uri).
    /// </summary>
    public static JsonObject? ReadPayloadUnverified(string? token)
    {
        if (string.IsNullOrEmpty(token))
        {
            return null;
        }
        string[] parts = token.Split('.');
        if (parts.Length != 3)
        {
            return null;
        }
        try
        {
            string base64 = parts[1].Replace('-', '+').Replace('_', '/');
            int padding = base64.Length % 4;
            if (padding > 0)
            {
                base64 = base64 + new string('=', 4 - padding);
            }
            string json = Encoding.UTF8.GetString(Convert.FromBase64String(base64));
            return Json.ParseObject(json);
        }
        catch (FormatException)
        {
            return null;
        }
    }
}
