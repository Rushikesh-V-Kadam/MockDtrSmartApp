using System.Text.Json.Nodes;
using Microsoft.Extensions.Options;
using MockDtrSmartApp.Configuration;
using MockDtrSmartApp.Helpers;
using MockDtrSmartApp.Models;

namespace MockDtrSmartApp.Services;

/// <summary>
/// The SMART App Launch steps this app performs as a public client (SMART App Launch 2.x, EHR launch):
///   1. discovery:  GET {iss}/.well-known/smart-configuration
///   2. authorize:  browser -> authorization_endpoint (response_type, client_id, redirect_uri, launch, scope, state, aud, PKCE S256)
///   3. token:      POST token_endpoint (grant_type, code, redirect_uri, client_id, code_verifier)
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

    /// <summary>Step 2: the authorize URL the browser is sent to. Creates the state and the PKCE pair.</summary>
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
        query.Add("aud=" + Uri.EscapeDataString(session.Issuer));
        query.Add("code_challenge=" + Uri.EscapeDataString(Pkce.Challenge(session.CodeVerifier)));
        query.Add("code_challenge_method=S256");

        string separator = session.AuthorizationEndpoint.Contains('?') ? "&" : "?";
        return session.AuthorizationEndpoint + separator + string.Join("&", query);
    }

    /// <summary>Step 3: exchanges the code for the access token and the launch context (stored in the session).</summary>
    public async Task ExchangeCodeAsync(SmartSession session, string code, CancellationToken ct)
    {
        Dictionary<string, string> form = new Dictionary<string, string>();
        form["grant_type"] = "authorization_code";
        form["code"] = code;
        form["redirect_uri"] = _settings.RedirectUri;
        form["client_id"] = _settings.ClientId;
        form["code_verifier"] = session.CodeVerifier;

        HttpRequestMessage request = new HttpRequestMessage(HttpMethod.Post, session.TokenEndpoint);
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
        string? patient = Json.Text(body, "patient");
        if (string.IsNullOrEmpty(accessToken) || string.IsNullOrEmpty(patient))
        {
            throw new LaunchException("Token", "The token response has no access_token or no patient.");
        }

        decimal? expiresIn = Json.Number(body, "expires_in");
        int seconds = expiresIn.HasValue ? (int)expiresIn.Value : 300;

        session.AccessToken = accessToken;
        session.TokenExpiresAt = DateTime.UtcNow.AddSeconds(seconds);
        session.GrantedScope = Json.Text(body, "scope") ?? string.Empty;
        session.PatientId = patient;
        session.EncounterId = Json.Text(body, "encounter");
        session.FhirUser = Json.Text(body, "fhirUser");
        session.AppContext = Json.Text(body, "appContext");
        session.FhirContext = new List<string>();
        foreach (JsonNode? item in Json.Array(body, "fhirContext"))
        {
            string? reference = Json.Text(item, "reference");
            if (!string.IsNullOrEmpty(reference))
            {
                session.FhirContext.Add(reference);
            }
        }

        // The code and verifier are used up
        session.CodeVerifier = string.Empty;
        session.State = string.Empty;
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
