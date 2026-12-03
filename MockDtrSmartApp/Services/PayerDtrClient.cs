using System.Text;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Options;
using MockDtrSmartApp.Configuration;
using MockDtrSmartApp.Helpers;
using MockDtrSmartApp.Services.Prefill;

namespace MockDtrSmartApp.Services;

/// <summary>What the payer's $questionnaire-package returned.</summary>
public class QuestionnairePackage
{
    /// <summary>The Questionnaires, in package order.</summary>
    public List<JsonObject> Questionnaires { get; set; } = new List<JsonObject>();

    /// <summary>CQL libraries of the package by library name (e.g. "DialysisPrepopulation").</summary>
    public Dictionary<string, CqlLibrary> Libraries { get; set; } = new Dictionary<string, CqlLibrary>();

    /// <summary>OperationOutcome messages from the payer.</summary>
    public List<string> Notes { get; set; } = new List<string>();
}

/// <summary>
/// Calls this app's own payer (the payer that owns the DTR app):
///   POST {Payer:FhirBaseUrl}/Questionnaire/$questionnaire-package   (DTR 2.0.1)
///   POST {Payer:FhirBaseUrl}/Questionnaire/$next-question           (SDC adaptive forms, DTR 2.0.1)
/// Input Parameters: coverage (Coverage), order (each order), questionnaire (canonicals from appContext),
/// context (coverage-assertion-id from appContext).
/// The mock payer has no authentication.
/// TODO: a real payer protects this endpoint; add the payer's own client credentials token here.
/// </summary>
public class PayerDtrClient
{
    private readonly HttpSender _http;
    private readonly PayerSettings _payer;

    /// <summary>Created by dependency injection.</summary>
    public PayerDtrClient(HttpSender http, IOptions<PayerSettings> payer)
    {
        _http = http;
        _payer = payer.Value;
    }

    /// <summary>Gets the questionnaires (and their CQL) for the orders of this launch.</summary>
    public async Task<QuestionnairePackage> GetPackageAsync(JsonObject? coverage, List<JsonObject> orders,
        List<string> questionnaireCanonicals, string? context, CancellationToken ct)
    {
        JsonArray parameters = new JsonArray();
        if (coverage != null)
        {
            parameters.Add(ResourceParameter("coverage", coverage));
        }
        foreach (JsonObject order in orders)
        {
            parameters.Add(ResourceParameter("order", order));
        }
        foreach (string canonical in questionnaireCanonicals)
        {
            JsonObject parameter = new JsonObject();
            parameter["name"] = "questionnaire";
            parameter["valueCanonical"] = canonical;
            parameters.Add(parameter);
        }
        if (!string.IsNullOrEmpty(context))
        {
            JsonObject parameter = new JsonObject();
            parameter["name"] = "context";
            parameter["valueString"] = context;
            parameters.Add(parameter);
        }
        JsonObject input = new JsonObject();
        input["resourceType"] = "Parameters";
        input["parameter"] = parameters;

        string url = _payer.GetBaseUrl() + "/Questionnaire/$questionnaire-package";
        HttpRequestMessage request = new HttpRequestMessage(HttpMethod.Post, url);
        request.Content = new StringContent(input.ToJsonString(), Encoding.UTF8, "application/fhir+json");
        request.Headers.Add("Accept", "application/fhir+json");
        HttpAnswer answer = await _http.SendAsync(request, "Questionnaire package", ct);
        if (!answer.IsSuccess())
        {
            throw new LaunchException("Questionnaire package", "The payer answered HTTP " + answer.Status + " to $questionnaire-package.");
        }

        return ReadPackage(Json.ParseObject(answer.Body));
    }

    /// <summary>
    /// SDC $next-question: sends the QuestionnaireResponse (with the adaptive Questionnaire contained in it and the
    /// answers so far) as input parameter "questionnaire-response"; the payer answers the same QuestionnaireResponse
    /// with the next question added to the contained Questionnaire, or with status "completed" when nothing is left.
    /// The answer may be the QuestionnaireResponse itself or a Parameters resource with output parameter "return".
    /// </summary>
    public async Task<JsonObject> NextQuestionAsync(JsonObject questionnaireResponse, CancellationToken ct)
    {
        JsonObject parameter = new JsonObject();
        parameter["name"] = "questionnaire-response";
        parameter["resource"] = questionnaireResponse.DeepClone();
        JsonObject input = new JsonObject();
        input["resourceType"] = "Parameters";
        input["parameter"] = new JsonArray(parameter);

        string url = _payer.GetBaseUrl() + "/Questionnaire/$next-question";
        HttpRequestMessage request = new HttpRequestMessage(HttpMethod.Post, url);
        request.Content = new StringContent(input.ToJsonString(), Encoding.UTF8, "application/fhir+json");
        request.Headers.Add("Accept", "application/fhir+json");
        HttpAnswer answer = await _http.SendAsync(request, "Next question", ct);
        JsonObject? body = Json.ParseObject(answer.Body);
        if (!answer.IsSuccess())
        {
            throw new LaunchException("Next question", "The payer answered HTTP " + answer.Status + " to $next-question: " + OutcomeText(body));
        }

        if (Json.Text(body, "resourceType") == "Parameters")
        {
            foreach (JsonNode? output in Json.Array(body, "parameter"))
            {
                if (Json.Text(output, "name") == "return")
                {
                    body = (output as JsonObject)?["resource"] as JsonObject;
                    break;
                }
            }
        }
        if (Json.Text(body, "resourceType") != "QuestionnaireResponse")
        {
            throw new LaunchException("Next question", "The payer's $next-question answer has no QuestionnaireResponse.");
        }
        return body!;
    }

    /// <summary>The diagnostics of an OperationOutcome, or "" when there are none.</summary>
    private static string OutcomeText(JsonObject? outcome)
    {
        List<string> texts = new List<string>();
        foreach (JsonNode? issue in Json.Array(outcome, "issue"))
        {
            string? text = Json.Text(issue, "diagnostics");
            if (!string.IsNullOrEmpty(text))
            {
                texts.Add(text);
            }
        }
        return string.Join(" ", texts);
    }

    /// <summary>Output Parameters -> questionnaires, libraries and messages.</summary>
    private static QuestionnairePackage ReadPackage(JsonObject? output)
    {
        QuestionnairePackage package = new QuestionnairePackage();
        foreach (JsonNode? parameter in Json.Array(output, "parameter"))
        {
            JsonObject? resource = (parameter as JsonObject)?["resource"] as JsonObject;
            string? type = Json.Text(resource, "resourceType");
            if (type == "Bundle")
            {
                ReadBundle(resource!, package);
            }
            else if (type == "OperationOutcome")
            {
                foreach (JsonNode? issue in Json.Array(resource, "issue"))
                {
                    string? text = Json.Text(issue, "diagnostics");
                    if (!string.IsNullOrEmpty(text))
                    {
                        package.Notes.Add("Payer: " + text);
                    }
                }
            }
        }
        return package;
    }

    /// <summary>One package Bundle: its Questionnaire and the CQL Libraries.</summary>
    private static void ReadBundle(JsonObject bundle, QuestionnairePackage package)
    {
        foreach (JsonNode? entry in Json.Array(bundle, "entry"))
        {
            JsonObject? resource = (entry as JsonObject)?["resource"] as JsonObject;
            string? type = Json.Text(resource, "resourceType");
            if (type == "Questionnaire")
            {
                package.Questionnaires.Add(resource!);
            }
            else if (type == "Library")
            {
                CqlLibrary? library = ReadLibrary(resource!);
                if (library != null && !package.Libraries.ContainsKey(library.Name))
                {
                    package.Libraries[library.Name] = library;
                }
            }
        }
    }

    /// <summary>The text/cql content of a Library, parsed. Null when it has no CQL.</summary>
    private static CqlLibrary? ReadLibrary(JsonObject library)
    {
        foreach (JsonNode? content in Json.Array(library, "content"))
        {
            if (Json.Text(content, "contentType") != "text/cql")
            {
                continue;
            }
            string? data = Json.Text(content, "data");
            if (string.IsNullOrEmpty(data))
            {
                continue;
            }
            string cql = Encoding.UTF8.GetString(Convert.FromBase64String(data));
            return CqlLibrary.Parse(cql, Json.Text(library, "name"));
        }
        return null;
    }

    /// <summary>{ "name": name, "resource": resource }.</summary>
    private static JsonObject ResourceParameter(string name, JsonObject resource)
    {
        JsonObject parameter = new JsonObject();
        parameter["name"] = name;
        parameter["resource"] = resource.DeepClone();
        return parameter;
    }
}
