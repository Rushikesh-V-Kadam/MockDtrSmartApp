namespace MockDtrSmartApp.Configuration;

/// <summary>
/// How this app registers and launches at the provider's FHIR server (appsettings section "SmartApp").
/// </summary>
public class SmartAppSettings
{
    /// <summary>Name of the appsettings section.</summary>
    public const string SectionName = "SmartApp";

    /// <summary>The client_id registered at the FHIR API (table PA_SMART_CLIENT).</summary>
    public string ClientId { get; set; } = "mock-payer-dtr-app";

    /// <summary>
    /// Where the FHIR API sends the authorization code. Must be registered for ClientId.
    /// TODO: local test address; set the app's public address in each environment.
    /// </summary>
    public string RedirectUri { get; set; } = "http://localhost:5300/callback";

    /// <summary>Scopes asked for at authorize, separated by a space.</summary>
    public string Scope { get; set; } = "launch fhirUser patient/*.rs patient/QuestionnaireResponse.cu";

    /// <summary>
    /// FHIR base URLs ("iss") this app trusts. A launch from any other server is refused, so a token is never asked
    /// for at (or sent to) an unknown server.
    /// TODO: local test address; list the provider FHIR servers the payer works with.
    /// </summary>
    public List<string> AllowedIssuers { get; set; } = new List<string>();

    /// <summary>Timeout of each outgoing call, in seconds.</summary>
    public int TimeoutSeconds { get; set; } = 60;
}
