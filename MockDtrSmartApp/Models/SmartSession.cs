namespace MockDtrSmartApp.Models;

/// <summary>
/// One SMART launch of this app: what it learned at each step. Kept in the browser's ASP.NET session (server memory,
/// cookie "MockDtrSmartApp.Session"), so a token never reaches the browser.
/// </summary>
public class SmartSession
{
    /// <summary>Id of this launch inside the app (URL parameter "s"), so several launches can run in separate tabs.</summary>
    public string Id { get; set; } = string.Empty;

    // ------------------------------------------------------------------ step 1: launch + discovery

    /// <summary>FHIR base URL the EHR launched us with ("iss").</summary>
    public string Issuer { get; set; } = string.Empty;

    /// <summary>The "launch" value from the EHR, sent back at authorize.</summary>
    public string Launch { get; set; } = string.Empty;

    /// <summary>From .well-known/smart-configuration.</summary>
    public string AuthorizationEndpoint { get; set; } = string.Empty;

    /// <summary>From .well-known/smart-configuration.</summary>
    public string TokenEndpoint { get; set; } = string.Empty;

    /// <summary>Random value sent at authorize; the callback must return the same value.</summary>
    public string State { get; set; } = string.Empty;

    /// <summary>PKCE secret; its SHA-256 was sent at authorize as code_challenge.</summary>
    public string CodeVerifier { get; set; } = string.Empty;

    // ------------------------------------------------------------------ step 2: token + launch context

    /// <summary>Bearer token for the FHIR API. Empty until the token step succeeded.</summary>
    public string AccessToken { get; set; } = string.Empty;

    /// <summary>When the access token stops working (UTC).</summary>
    public DateTime TokenExpiresAt { get; set; }

    /// <summary>Scopes the FHIR API granted.</summary>
    public string GrantedScope { get; set; } = string.Empty;

    /// <summary>Patient in context (id only).</summary>
    public string PatientId { get; set; } = string.Empty;

    /// <summary>Encounter in context (id only), if any.</summary>
    public string? EncounterId { get; set; }

    /// <summary>Logged-in user, e.g. "Practitioner/prac-1".</summary>
    public string? FhirUser { get; set; }

    /// <summary>fhirContext references, e.g. "ServiceRequest/ord-1-hd", "Coverage/cov-1".</summary>
    public List<string> FhirContext { get; set; } = new List<string>();

    /// <summary>appContext from the payer's CRD card (text, usually JSON).</summary>
    public string? AppContext { get; set; }

    // ------------------------------------------------------------------ step 3: forms

    /// <summary>QuestionnaireResponse id saved per questionnaire URL, so a second save updates the same form.</summary>
    public Dictionary<string, string> SavedFormIds { get; set; } = new Dictionary<string, string>();

    /// <summary>Adaptive questionnaires ($next-question) in progress, by Questionnaire url.</summary>
    public Dictionary<string, AdaptiveState> Adaptive { get; set; } = new Dictionary<string, AdaptiveState>();

    /// <summary>True while the access token can be used.</summary>
    public bool HasValidToken()
    {
        return AccessToken.Length > 0 && TokenExpiresAt > DateTime.UtcNow;
    }
}
