using System.Net.Http.Headers;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Options;
using MockDtrSmartApp.Configuration;
using MockDtrSmartApp.Helpers;
using MockDtrSmartApp.Models;

namespace MockDtrSmartApp.Services;

/// <summary>
/// The SMART App Launch steps this app performs (SMART App Launch 2.x, EHR launch), as described in
/// "PayerGatewayWebAPI - DTR SMART Launch API Specification":
///   1. discovery:  GET {iss}/.well-known/smart-configuration   (FHIR API; it points to the EHR's S1 / S3 URLs)
///   2. authorize:  browser -> authorization_endpoint (EHR S1) with response_type, client_id, redirect_uri, launch,
///                  scope, state, aud, code_challenge (S256)
///   3. token:      POST token_endpoint (EHR S3) with grant_type, code, redirect_uri, code_verifier and client_id
///                  (public app) or HTTP Basic client_id:client_secret (confidential app).
///                  The answer carries the launch context: patient, encounter, fhirContext, appContext, id_token.
/// </summary>
public class SmartAuthClient
{
    private readonly HttpSender _http;
    private readonly SmartAppSettings _settings;

    /// <summary>Created by dependency injection.</summary>
    public SmartAuthClient(HttpSender http, IOptions<SmartAppSettings> settings)
    {
        _http = http;
        _settings = settings.Value;
    }

    /// <summary>True when the FHIR server (iss) is one this app trusts (SmartApp:AllowedIssuers).</summary>
    public bool IsAllowedIssuer(string iss)
    {
        foreach (string allowed in _settings.AllowedIssuers)
        {
            if (string.Equals(allowed.TrimEnd('/'), iss.TrimEnd('/'), StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }
        return false;
    }

    /// <summary>Step 1: reads the SMART configuration and fills the authorize / token endpoints of the session.</summary>
    public async Task DiscoverAsync(SmartSession session, CancellationToken ct)
    {
        string url = session.Issuer.TrimEnd('/') + "/.well-known/smart-configuration";
        HttpRequestMessage request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.Add("Accept", "application/json");
        HttpAnswer answer = await _http.SendAsync(request, "Discovery", ct);
        if (!answer.IsSuccess())
        {
            throw new LaunchException("Discovery", "GET " + url + " returned HTTP " + answer.Status + ".");
        }

        JsonObject? configuration = Json.ParseObject(answer.Body);
        string? authorize = Json.Text(configuration, "authorization_endpoint");
        string? token = Json.Text(configuration, "token_endpoint");
        if (string.IsNullOrEmpty(authorize) || string.IsNullOrEmpty(token))
        {
            throw new LaunchException("Discovery", "The SMART configuration has no authorization_endpoint / token_endpoint.");
        }
        if (!ListContains(Json.Array(configuration, "code_challenge_methods_supported"), "S256"))
        {
            throw new LaunchException("Discovery", "The server does not list S256 in code_challenge_methods_supported (PKCE is required).");
        }

        session.AuthorizationEndpoint = authorize;
        session.TokenEndpoint = token;
    }

    /// <summary>Step 2: the authorize URL (EHR S1) the browser is sent to. Creates the state and the PKCE pair.</summary>
    public string BuildAuthorizeUrl(SmartSession session)
    {
        session.State = Pkce.NewRandom(24);
        session.CodeVerifier = Pkce.NewRandom(32);

        List<string> query = new List<string>();
        query.Add("response_type=code");
        query.Add("client_id=" + Uri.EscapeDataString(_settings.ClientId));
        query.Add("redirect_uri=" + Uri.EscapeDataString(_settings.RedirectUri));
        query.Add("launch=" + Uri.EscapeDataString(session.Launch));
        query.Add("scope=" + Uri.EscapeDataString(_settings.Scope));
        query.Add("state=" + Uri.EscapeDataString(session.State));
        // aud = the FHIR API base URL exactly as received in iss (S1 compares it with its FhirBaseUrl setting)
        query.Add("aud=" + Uri.EscapeDataString(session.Issuer));
        query.Add("code_challenge=" + Uri.EscapeDataString(Pkce.Challenge(session.CodeVerifier)));
        query.Add("code_challenge_method=S256");

        string separator = session.AuthorizationEndpoint.Contains('?') ? "&" : "?";
        return session.AuthorizationEndpoint + separator + string.Join("&", query);
    }

    /// <summary>Step 3: exchanges the code at the EHR's token endpoint (S3) for the access token and the launch context.</summary>
    public async Task ExchangeCodeAsync(SmartSession session, string code, CancellationToken ct)
    {
        Dictionary<string, string> form = new Dictionary<string, string>();
        form["grant_type"] = "authorization_code";
        form["code"] = code;
        form["redirect_uri"] = _settings.RedirectUri;
        form["code_verifier"] = session.CodeVerifier;

        HttpRequestMessage request = new HttpRequestMessage(HttpMethod.Post, session.TokenEndpoint);
        if (_settings.IsConfidential())
        {
            // Confidential app (PA_SMART_CLIENT.CLIENT_TYPE = confidential): HTTP Basic client_id:client_secret
            string pair = Uri.EscapeDataString(_settings.ClientId) + ":" + Uri.EscapeDataString(_settings.ClientSecret);
            request.Headers.Authorization = new AuthenticationHeaderValue("Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes(pair)));
        }
        else
        {
            // Public app (PA_SMART_CLIENT.CLIENT_TYPE = public): client_id in the form, PKCE only
            form["client_id"] = _settings.ClientId;
        }
        request.Content = new FormUrlEncodedContent(form);
        request.Headers.Add("Accept", "application/json");
        HttpAnswer answer = await _http.SendAsync(request, "Token", ct);

        JsonObject? body = Json.ParseObject(answer.Body);
        if (!answer.IsSuccess())
        {
            string description = Json.Text(body, "error_description") ?? ("HTTP " + answer.Status);
            throw new LaunchException("Token", description, Json.Text(body, "error"));
        }

        string? accessToken = Json.Text(body, "access_token");
        if (string.IsNullOrEmpty(accessToken))
        {
            throw new LaunchException("Token", "The token response has no access_token.");
        }
        // EHR launch: S3 always returns the patient of the launch (PA_SMART_LAUNCH.PATIENT_ID)
        string? patient = Json.Text(body, "patient");
        if (string.IsNullOrEmpty(patient))
        {
            throw new LaunchException("Token", "The token response has no patient (launch context). Check that the launch row exists and S3 returns it.");
        }

        decimal? expiresIn = Json.Number(body, "expires_in");
        int seconds = expiresIn.HasValue ? (int)expiresIn.Value : 300;
        session.AccessToken = accessToken;
        session.TokenExpiresAt = DateTime.UtcNow.AddSeconds(seconds);
        session.GrantedScope = Json.Text(body, "scope") ?? string.Empty;

        // The code and verifier are used up
        session.CodeVerifier = string.Empty;
        session.State = string.Empty;

        ReadContext(body, session);
    }

    /// <summary>
    /// Copies the SMART launch context of the token response into the session:
    /// patient, encounter (left out by S3 when empty), fhirContext (orders, then Coverage), appContext (the payer's
    /// CRD appContext, unchanged) and the user (fhirUser of the id_token).
    /// </summary>
    private static void ReadContext(JsonObject? body, SmartSession session)
    {
        session.PatientId = Json.Text(body, "patient") ?? string.Empty;
        session.EncounterId = Json.Text(body, "encounter");
        session.AppContext = AppContextText(body);
        session.FhirContext = new List<string>();
        foreach (JsonNode? item in Json.Array(body, "fhirContext"))
        {
            string? reference = Json.Text(item, "reference");
            if (!string.IsNullOrEmpty(reference))
            {
                session.FhirContext.Add(reference);
            }
        }

        // fhirUser: S3 puts it in the id_token ("openid fhirUser" scopes); some servers also send it in the token response
        string? fhirUser = Json.Text(body, "fhirUser");
        if (string.IsNullOrEmpty(fhirUser))
        {
            fhirUser = Json.Text(Jwt.ReadPayloadUnverified(Json.Text(body, "id_token")), "fhirUser");
        }
        session.FhirUser = RelativeReference(fhirUser, session.Issuer);
    }

    /// <summary>
    /// appContext is a string in the specification (the CRD link.appContext, unchanged). A server may also send it as a
    /// JSON object; then it is kept as its JSON text.
    /// </summary>
    private static string? AppContextText(JsonObject? body)
    {
        if (body == null)
        {
            return null;
        }
        JsonNode? node = body["appContext"];
        if (node == null)
        {
            return null;
        }
        if (node is JsonObject || node is JsonArray)
        {
            return node.ToJsonString();
        }
        return Json.Text(body, "appContext");
    }

    /// <summary>
    /// fhirUser is an absolute URL ({FHIR base}/Practitioner/{id}). The QuestionnaireResponse author is stored as a
    /// relative reference ("Practitioner/{id}") when the URL is on the launching FHIR server; otherwise it is kept as is.
    /// </summary>
    private static string? RelativeReference(string? fhirUser, string issuer)
    {
        if (string.IsNullOrEmpty(fhirUser))
        {
            return null;
        }
        string prefix = issuer.TrimEnd('/') + "/";
        if (fhirUser.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
        {
            return fhirUser.Substring(prefix.Length);
        }
        return fhirUser;
    }

    /// <summary>True when a JSON array of text contains the value.</summary>
    private static bool ListContains(JsonArray array, string value)
    {
        foreach (JsonNode? item in array)
        {
            JsonValue? text = item as JsonValue;
            string? s;
            if (text != null && text.TryGetValue(out s) && s == value)
            {
                return true;
            }
        }
        return false;
    }
}
