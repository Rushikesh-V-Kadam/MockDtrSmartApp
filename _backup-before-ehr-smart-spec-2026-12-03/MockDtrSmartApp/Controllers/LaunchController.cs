using Microsoft.AspNetCore.Mvc;
using MockDtrSmartApp.Helpers;
using MockDtrSmartApp.Models;
using MockDtrSmartApp.Services;

namespace MockDtrSmartApp.Controllers;

/// <summary>
/// SMART EHR launch of this app:
///   GET /launch?iss={FHIR base}&amp;launch={id}   opened by the Payer Gateway (/dtr/launch/{linkId} redirects here)
///       -> discovery, then 302 to the FHIR API's authorize endpoint (PKCE S256)
///   GET /callback?code=...&amp;state=...           the FHIR API sends the browser back here
///       -> state check, token request, then 302 to /form
/// </summary>
public class LaunchController : Controller
{
    private readonly SmartAuthClient _auth;
    private readonly SmartSessionStore _sessions;
    private readonly ILogger<LaunchController> _logger;

    /// <summary>Created by dependency injection.</summary>
    public LaunchController(SmartAuthClient auth, SmartSessionStore sessions, ILogger<LaunchController> logger)
    {
        _auth = auth;
        _sessions = sessions;
        _logger = logger;
    }

    /// <summary>Launch URL registered for this app (PA_PAYER.DTR_APP_LAUNCH_URL or the payer's CRD card).</summary>
    /// <param name="iss">FHIR base URL of the provider.</param>
    /// <param name="launch">Opaque launch id created by the FHIR API.</param>
    /// <param name="ct">Cancelled when the browser disconnects.</param>
    [HttpGet("/launch")]
    public async Task<IActionResult> Launch([FromQuery] string? iss, [FromQuery] string? launch, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(iss) || string.IsNullOrWhiteSpace(launch))
        {
            return ErrorPage("Launch", "iss and launch are missing. Open this app from the documentation link in the EHR.", null);
        }
        if (!_auth.IsAllowedIssuer(iss))
        {
            // Never send the user (and later a code) to a FHIR server this app does not know
            return ErrorPage("Launch", "The FHIR server " + iss + " is not trusted by this app (SmartApp:AllowedIssuers).", null);
        }

        SmartSession session = new SmartSession();
        session.Id = Pkce.NewRandom(12);
        session.Issuer = iss.TrimEnd('/');
        session.Launch = launch;
        try
        {
            await _auth.DiscoverAsync(session, ct);
        }
        catch (LaunchException ex)
        {
            return ErrorPage(ex.Step, ex.Message, ex.OAuthError);
        }

        string authorizeUrl = _auth.BuildAuthorizeUrl(session);
        _sessions.Save(HttpContext, session);
        _sessions.SaveState(HttpContext, session.State, session.Id);
        _logger.LogInformation("SMART launch {SessionId} from {Iss}: redirecting to authorize", session.Id, session.Issuer);
        return Redirect(authorizeUrl);
    }

    /// <summary>Redirect URI registered for this app: receives the code (or an OAuth error).</summary>
    /// <param name="code">One-time authorization code.</param>
    /// <param name="state">Must be the state this browser sent to authorize.</param>
    /// <param name="error">OAuth error code from the FHIR API.</param>
    /// <param name="errorDescription">OAuth error text from the FHIR API.</param>
    /// <param name="ct">Cancelled when the browser disconnects.</param>
    [HttpGet("/callback")]
    public async Task<IActionResult> Callback([FromQuery] string? code, [FromQuery] string? state, [FromQuery] string? error,
        [FromQuery(Name = "error_description")] string? errorDescription, CancellationToken ct)
    {
        // The state must belong to a launch of THIS browser (protects against forged callbacks)
        SmartSession? session = _sessions.TakeByState(HttpContext, state);
        if (session == null)
        {
            return ErrorPage("Authorize", "Unknown or already used state. Open the documentation link again.", error);
        }
        if (!string.IsNullOrEmpty(error))
        {
            return ErrorPage("Authorize", errorDescription ?? "The FHIR API refused the authorization.", error);
        }
        if (string.IsNullOrEmpty(code))
        {
            return ErrorPage("Authorize", "The callback has no code.", null);
        }

        try
        {
            await _auth.ExchangeCodeAsync(session, code, ct);
        }
        catch (LaunchException ex)
        {
            return ErrorPage(ex.Step, ex.Message, ex.OAuthError);
        }
        _sessions.Save(HttpContext, session);
        _logger.LogInformation("SMART launch {SessionId}: token received for patient {PatientId}", session.Id, session.PatientId);
        return Redirect("/form?s=" + Uri.EscapeDataString(session.Id));
    }

    /// <summary>The error page.</summary>
    private IActionResult ErrorPage(string step, string message, string? oauthError)
    {
        ErrorPage model = new ErrorPage();
        model.Step = step;
        model.Message = message;
        model.OAuthError = oauthError;
        Response.StatusCode = 400;
        return View("Error", model);
    }
}
