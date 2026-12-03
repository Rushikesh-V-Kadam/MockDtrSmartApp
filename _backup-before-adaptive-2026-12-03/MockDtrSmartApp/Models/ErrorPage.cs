namespace MockDtrSmartApp.Models;

/// <summary>A launch step that failed, shown on Views/Shared/Error.cshtml.</summary>
public class ErrorPage
{
    /// <summary>Which step failed, e.g. "Authorize".</summary>
    public string Step { get; set; } = string.Empty;

    /// <summary>What went wrong.</summary>
    public string Message { get; set; } = string.Empty;

    /// <summary>OAuth error code from the FHIR API, if any (e.g. invalid_request).</summary>
    public string? OAuthError { get; set; }
}
