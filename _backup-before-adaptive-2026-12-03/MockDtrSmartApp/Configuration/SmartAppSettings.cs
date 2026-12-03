namespace MockDtrSmartApp.Configuration;

/// <summary>
/// How this app is registered at the EHR (table PA_SMART_CLIENT) and launched from it (appsettings section "SmartApp").
/// </summary>
public class SmartAppSettings
{
    /// <summary>Name of the appsettings section.</summary>
    public const string SectionName = "SmartApp";

    /// <summary>The client_id registered at the EHR (PA_SMART_CLIENT.CLIENT_ID).</summary>
    public string ClientId { get; set; } = "payer1001-dtr-app";

    /// <summary>
    /// Client secret, only when the PA_SMART_CLIENT row is a confidential app (CLIENT_TYPE = confidential).
    /// Empty = public app (PKCE only, client_id in the token request). Never commit a real secret to source control.
    /// </summary>
    public string ClientSecret { get; set; } = string.Empty;

    /// <summary>
    /// Where the EHR (S2) sends the authorization code. Must be exactly one of the PA_SMART_CLIENT.REDIRECT_URIS_JSON values.
    /// TODO: local test address; set the app's public https address in each environment.
    /// </summary>
    public string RedirectUri { get; set; } = "http://localhost:5300/callback";

    /// <summary>
    /// Scopes asked for at authorize, separated by a space. Each must be in the FHIR API's scopes_supported
    /// (and in PA_SMART_CLIENT.ALLOWED_SCOPES when that column is filled).
    /// </summary>
    public string Scope { get; set; } = "launch openid fhirUser patient/Patient.rs patient/Coverage.rs patient/ServiceRequest.rs patient/MedicationRequest.rs patient/Observation.rs patient/Condition.rs patient/Procedure.rs patient/QuestionnaireResponse.cru";

    /// <summary>
    /// FHIR base URLs ("iss") this app trusts. A launch from any other server is refused, so a token is never asked
    /// for at (or sent to) an unknown server.
    /// TODO: local test address; list the provider FHIR API base URL of each environment.
    /// </summary>
    public List<string> AllowedIssuers { get; set; } = new List<string>();

    /// <summary>Timeout of each outgoing call, in seconds.</summary>
    public int TimeoutSeconds { get; set; } = 60;

    /// <summary>True when a client secret is configured (confidential app).</summary>
    public bool IsConfidential()
    {
        return !string.IsNullOrEmpty(ClientSecret);
    }
}
