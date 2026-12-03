using System.Net.Http.Headers;
using System.Text;
using System.Text.Json.Nodes;
using MockDtrSmartApp.Helpers;
using MockDtrSmartApp.Models;

namespace MockDtrSmartApp.Services;

/// <summary>
/// Calls the provider's FHIR API ({iss}) with the SMART access token ("Authorization: Bearer ...").
///   GET {iss}/{Type}/{id}, GET {iss}/{Type}?...   chart data
///   PUT {iss}/QuestionnaireResponse/{id}          saves the completed form
/// </summary>
public class ProviderFhirClient
{
    private const string FhirJson = "application/fhir+json";

    private readonly HttpSender _http;

    /// <summary>Created by dependency injection.</summary>
    public ProviderFhirClient(HttpSender http)
    {
        _http = http;
    }

    /// <summary>Reads one resource ("Patient/pat-1"); null when the server answers 404.</summary>
    public async Task<JsonObject?> ReadAsync(SmartSession session, string reference, CancellationToken ct)
    {
        string url = session.Issuer.TrimEnd('/') + "/" + reference;
        HttpAnswer answer = await _http.SendAsync(NewRequest(HttpMethod.Get, url, session), "Read chart", ct);
        if (answer.Status == 404)
        {
            return null;
        }
        if (!answer.IsSuccess())
        {
            throw new LaunchException("Read chart", "GET " + reference + " returned HTTP " + answer.Status + ": " + Shorten(answer.Body));
        }
        return Json.ParseObject(answer.Body);
    }

    /// <summary>Runs a search ("Observation?patient=pat-1&amp;code=...") and returns the resources of the Bundle.</summary>
    public async Task<List<JsonObject>> SearchAsync(SmartSession session, string query, CancellationToken ct)
    {
        string url = session.Issuer.TrimEnd('/') + "/" + query;
        HttpAnswer answer = await _http.SendAsync(NewRequest(HttpMethod.Get, url, session), "Read chart", ct);
        if (!answer.IsSuccess())
        {
            throw new LaunchException("Read chart", "GET " + query + " returned HTTP " + answer.Status + ": " + Shorten(answer.Body));
        }

        List<JsonObject> resources = new List<JsonObject>();
        JsonObject? bundle = Json.ParseObject(answer.Body);
        foreach (JsonNode? entry in Json.Array(bundle, "entry"))
        {
            JsonObject? resource = (entry as JsonObject)?["resource"] as JsonObject;
            if (resource != null)
            {
                resources.Add(resource);
            }
        }
        return resources;
    }

    /// <summary>Saves the form with PUT (create or update). Returns the stored resource.</summary>
    public async Task<JsonObject?> PutQuestionnaireResponseAsync(SmartSession session, JsonObject questionnaireResponse, CancellationToken ct)
    {
        string id = Json.Text(questionnaireResponse, "id") ?? string.Empty;
        string url = session.Issuer.TrimEnd('/') + "/QuestionnaireResponse/" + Uri.EscapeDataString(id);
        HttpRequestMessage request = NewRequest(HttpMethod.Put, url, session);
        request.Content = new StringContent(questionnaireResponse.ToJsonString(), Encoding.UTF8, FhirJson);
        HttpAnswer answer = await _http.SendAsync(request, "Save form", ct);
        if (!answer.IsSuccess())
        {
            throw new LaunchException("Save form", "PUT QuestionnaireResponse/" + id + " returned HTTP " + answer.Status + ": " + Shorten(answer.Body));
        }
        return Json.ParseObject(answer.Body);
    }

    /// <summary>A request with the bearer token and the FHIR Accept header.</summary>
    private static HttpRequestMessage NewRequest(HttpMethod method, string url, SmartSession session)
    {
        HttpRequestMessage request = new HttpRequestMessage(method, url);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", session.AccessToken);
        request.Headers.Add("Accept", FhirJson);
        return request;
    }

    /// <summary>First 300 characters of an error body.</summary>
    private static string Shorten(string text)
    {
        if (text.Length <= 300)
        {
            return text;
        }
        return text.Substring(0, 300) + "...";
    }
}
