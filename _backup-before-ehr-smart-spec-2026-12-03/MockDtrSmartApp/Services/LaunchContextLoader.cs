using System.Text.Json.Nodes;
using MockDtrSmartApp.Helpers;
using MockDtrSmartApp.Models;

namespace MockDtrSmartApp.Services;

/// <summary>The chart data and payer package of one launch.</summary>
public class LaunchData
{
    /// <summary>The patient in context.</summary>
    public JsonObject? Patient { get; set; }

    /// <summary>The orders in fhirContext (ServiceRequest, MedicationRequest ...).</summary>
    public List<JsonObject> Orders { get; set; } = new List<JsonObject>();

    /// <summary>The Coverage in fhirContext, if any.</summary>
    public JsonObject? Coverage { get; set; }

    /// <summary>The payer's questionnaires and CQL.</summary>
    public QuestionnairePackage Package { get; set; } = new QuestionnairePackage();
}

/// <summary>
/// Reads what the launch is about from the FHIR API (patient, orders and coverage of fhirContext) and gets the
/// payer's questionnaire package once per launch (then kept in PackageCache):
///   questionnaire = appContext "questionnaire" (from the payer's CRD card), context = appContext "coverage-assertion-id".
/// </summary>
public class LaunchContextLoader
{
    private readonly ProviderFhirClient _fhir;
    private readonly PayerDtrClient _payer;
    private readonly PackageCache _cache;

    /// <summary>Created by dependency injection.</summary>
    public LaunchContextLoader(ProviderFhirClient fhir, PayerDtrClient payer, PackageCache cache)
    {
        _fhir = fhir;
        _payer = payer;
        _cache = cache;
    }

    /// <summary>Loads the chart data and the package of a launch.</summary>
    public async Task<LaunchData> LoadAsync(SmartSession session, CancellationToken ct)
    {
        LaunchData data = new LaunchData();
        data.Patient = await _fhir.ReadAsync(session, "Patient/" + session.PatientId, ct);
        if (data.Patient == null)
        {
            throw new LaunchException("Read chart", "Patient/" + session.PatientId + " was not found.");
        }

        foreach (string reference in session.FhirContext)
        {
            JsonObject? resource = await _fhir.ReadAsync(session, reference, ct);
            if (resource == null)
            {
                continue;
            }
            if (Json.TypeOf(reference) == "Coverage")
            {
                data.Coverage = resource;
            }
            else
            {
                data.Orders.Add(resource);
            }
        }

        QuestionnairePackage? package = _cache.Get(session.Id);
        if (package == null)
        {
            JsonObject? appContext = Json.ParseObject(session.AppContext);
            List<string> canonicals = TextList(appContext, "questionnaire");
            string? assertionId = Json.Text(appContext, "coverage-assertion-id");
            package = await _payer.GetPackageAsync(data.Coverage, data.Orders, canonicals, assertionId, ct);
            if (!string.IsNullOrEmpty(session.AppContext) && appContext == null)
            {
                package.Notes.Add("appContext is not JSON; the payer chose the questionnaires from the orders.");
            }
            _cache.Set(session.Id, package);
        }
        data.Package = package;
        return data;
    }

    /// <summary>The page header: banner, orders, coverage, user, token details.</summary>
    public static FormPage NewPage(SmartSession session, LaunchData data)
    {
        FormPage page = new FormPage();
        page.SessionId = session.Id;
        page.PatientId = session.PatientId;
        page.PatientBanner = Banner(data.Patient);
        page.User = session.FhirUser;
        page.GrantedScope = session.GrantedScope;
        page.TokenExpiresAt = session.TokenExpiresAt;
        page.AppContext = session.AppContext;
        foreach (JsonObject order in data.Orders)
        {
            page.Orders.Add(Describe(order));
        }
        if (data.Coverage != null)
        {
            page.Coverage = "Coverage/" + Json.Text(data.Coverage, "id") + ": member " + (Json.Text(data.Coverage, "subscriberId") ?? "?");
        }
        foreach (string note in data.Package.Notes)
        {
            page.Notes.Add(note);
        }
        for (int i = 0; i < data.Package.Questionnaires.Count; i++)
        {
            JsonObject questionnaire = data.Package.Questionnaires[i];
            FormTab tab = new FormTab();
            tab.Index = i;
            tab.Title = FormBuilder.TitleOf(questionnaire);
            string? savedId;
            string url = Json.Text(questionnaire, "url") ?? string.Empty;
            if (session.SavedFormIds.TryGetValue(url, out savedId))
            {
                tab.SavedId = savedId;
            }
            page.Tabs.Add(tab);
        }
        return page;
    }

    /// <summary>"Jane Doe, female, born 1958-04-12".</summary>
    private static string Banner(JsonObject? patient)
    {
        if (patient == null)
        {
            return string.Empty;
        }
        string name = string.Empty;
        JsonArray names = Json.Array(patient, "name");
        if (names.Count > 0)
        {
            List<string> parts = new List<string>();
            foreach (JsonNode? given in Json.Array(names[0], "given"))
            {
                string? text = given?.GetValue<string>();
                if (!string.IsNullOrEmpty(text))
                {
                    parts.Add(text);
                }
            }
            string? family = Json.Text(names[0], "family");
            if (!string.IsNullOrEmpty(family))
            {
                parts.Add(family);
            }
            name = string.Join(" ", parts);
        }
        List<string> banner = new List<string>();
        banner.Add(name.Length > 0 ? name : "Patient/" + Json.Text(patient, "id"));
        string? gender = Json.Text(patient, "gender");
        if (!string.IsNullOrEmpty(gender))
        {
            banner.Add(gender);
        }
        string? birthDate = Json.Text(patient, "birthDate");
        if (!string.IsNullOrEmpty(birthDate))
        {
            banner.Add("born " + birthDate);
        }
        return string.Join(", ", banner);
    }

    /// <summary>"ServiceRequest/ord-1-hd: 90935 Hemodialysis".</summary>
    private static string Describe(JsonObject order)
    {
        string reference = Json.Text(order, "resourceType") + "/" + Json.Text(order, "id");
        JsonNode? concept = order["code"] ?? order["medicationCodeableConcept"];
        JsonArray codings = Json.Array(concept, "coding");
        if (codings.Count == 0)
        {
            return reference;
        }
        string code = Json.Text(codings[0], "code") ?? string.Empty;
        string display = Json.Text(codings[0], "display") ?? Json.Text(concept, "text") ?? string.Empty;
        return reference + ": " + code + " " + display;
    }

    /// <summary>A property that is a text or an array of texts -> list.</summary>
    private static List<string> TextList(JsonObject? holder, string property)
    {
        List<string> result = new List<string>();
        if (holder == null)
        {
            return result;
        }
        JsonNode? node = holder[property];
        if (node is JsonArray array)
        {
            foreach (JsonNode? item in array)
            {
                JsonValue? value = item as JsonValue;
                string? text;
                if (value != null && value.TryGetValue(out text) && !string.IsNullOrEmpty(text))
                {
                    result.Add(text);
                }
            }
        }
        else
        {
            string? single = Json.Text(holder, property);
            if (!string.IsNullOrEmpty(single))
            {
                result.Add(single);
            }
        }
        return result;
    }
}
