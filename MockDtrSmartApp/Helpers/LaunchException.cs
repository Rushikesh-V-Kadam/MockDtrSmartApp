namespace MockDtrSmartApp.Helpers;

/// <summary>
/// A launch step that cannot go on (unknown iss, discovery failed, token refused, FHIR call failed ...).
/// The controllers show it on the error page.
/// </summary>
public class LaunchException : Exception
{
    /// <summary>Which step failed, e.g. "Discovery".</summary>
    public string Step { get; }

    /// <summary>OAuth error code, when the FHIR API sent one.</summary>
    public string? OAuthError { get; }

    /// <summary>Creates the exception.</summary>
    public LaunchException(string step, string message, string? oauthError = null, Exception? inner = null)
        : base(message, inner)
    {
        Step = step;
        OAuthError = oauthError;
    }
}
