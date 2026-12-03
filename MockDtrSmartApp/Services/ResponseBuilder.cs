using System.Globalization;
using System.Text.Json.Nodes;
using MockDtrSmartApp.Helpers;
using MockDtrSmartApp.Models;

namespace MockDtrSmartApp.Services;

/// <summary>
/// Posted answers -> DTR QuestionnaireResponse (DTR 2.0.1, profile dtr-questionnaireresponse):
///   questionnaire = Questionnaire url|version, subject = the launch patient, author = fhirUser,
///   qr-context = each order of the launch and the Coverage (the gateway's PAS attaches the form by these),
///   information-origin on every answer: auto (kept as filled in), override (filled in, then changed), manual.
/// Items hidden by enableWhen are left out. With complete = true, every shown required question must be answered.
/// Adaptive questionnaire: the Questionnaire as asked so far (the payer's $next-question result) is contained in the
/// response (SDC adaptive form), and questionnaire stays the adaptive Questionnaire's url|version, which the FHIR API
/// stores as the form's questionnaire url.
/// </summary>
public class ResponseBuilder
{
    private const string ProfileUrl = "http://hl7.org/fhir/us/davinci-dtr/StructureDefinition/dtr-questionnaireresponse";
    private const string QrContextUrl = "http://hl7.org/fhir/us/davinci-dtr/StructureDefinition/qr-context";
    private const string InformationOriginUrl = "http://hl7.org/fhir/us/davinci-dtr/StructureDefinition/information-origin";

    /// <summary>Problems found, by linkId (empty = the response can be saved).</summary>
    public Dictionary<string, string> Errors { get; } = new Dictionary<string, string>();

    /// <summary>Id of the contained Questionnaire of an adaptive form.</summary>
    public const string ContainedQuestionnaireId = "adaptive-questionnaire";

    /// <summary>
    /// Builds the QuestionnaireResponse. Check Errors afterwards.
    /// containAdaptive = true: questionnaire (the adaptive Questionnaire as asked so far) is also put in "contained".
    /// </summary>
    public JsonObject Build(JsonObject questionnaire, QuestionnaireForm form, SmartSession session, string id, bool complete,
        bool containAdaptive = false)
    {
        Dictionary<string, string> answers = new Dictionary<string, string>();
        Dictionary<string, FormField> fields = new Dictionary<string, FormField>();
        foreach (FormField field in form.Fields)
        {
            answers[field.LinkId] = field.Value;
            fields[field.LinkId] = field;
        }

        JsonObject response = new JsonObject();
        response["resourceType"] = "QuestionnaireResponse";
        response["id"] = id;
        JsonObject meta = new JsonObject();
        meta["profile"] = new JsonArray(ProfileUrl);
        response["meta"] = meta;
        if (containAdaptive)
        {
            JsonObject contained = (JsonObject)questionnaire.DeepClone();
            contained["id"] = ContainedQuestionnaireId;
            response["contained"] = new JsonArray(contained);
        }

        JsonArray extensions = new JsonArray();
        foreach (string reference in session.FhirContext)
        {
            JsonObject context = new JsonObject();
            context["url"] = QrContextUrl;
            JsonObject value = new JsonObject();
            value["reference"] = reference;
            context["valueReference"] = value;
            extensions.Add(context);
        }
        if (extensions.Count > 0)
        {
            response["extension"] = extensions;
        }

        response["questionnaire"] = form.Canonical;
        response["status"] = complete ? "completed" : "in-progress";
        response["subject"] = Reference("Patient/" + session.PatientId);
        if (!string.IsNullOrEmpty(session.EncounterId))
        {
            response["encounter"] = Reference("Encounter/" + session.EncounterId);
        }
        response["authored"] = DateTime.UtcNow.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);
        if (!string.IsNullOrEmpty(session.FhirUser))
        {
            response["author"] = Reference(session.FhirUser);
        }

        JsonArray items = BuildItems(Json.Array(questionnaire, "item"), fields, answers, complete);
        if (items.Count > 0)
        {
            response["item"] = items;
        }
        return response;
    }

    /// <summary>Response items for the questionnaire items at one level.</summary>
    private JsonArray BuildItems(JsonArray questionItems, Dictionary<string, FormField> fields, Dictionary<string, string> answers, bool complete)
    {
        JsonArray result = new JsonArray();
        foreach (JsonNode? node in questionItems)
        {
            string linkId = Json.Text(node, "linkId") ?? string.Empty;
            FormField? field;
            if (!fields.TryGetValue(linkId, out field))
            {
                continue;
            }
            if (!AnswerText.IsEnabled(field.EnableWhen, field.EnableBehavior, answers))
            {
                continue;   // hidden by enableWhen: not answered, not required
            }
            if (field.IsDisplay())
            {
                continue;
            }

            JsonArray children = BuildItems(Json.Array(node, "item"), fields, answers, complete);
            JsonObject responseItem = new JsonObject();
            responseItem["linkId"] = linkId;
            responseItem["text"] = field.Text;

            if (field.IsGroup())
            {
                if (children.Count > 0)
                {
                    responseItem["item"] = children;
                    result.Add(responseItem);
                }
                continue;
            }

            string value = field.Value.Trim();
            if (value.Length == 0)
            {
                if (complete && field.Required)
                {
                    Errors[linkId] = "Required.";
                }
                continue;
            }

            JsonObject? answer = ToAnswer(field, value);
            if (answer == null)
            {
                continue;   // ToAnswer added the error
            }
            answer["extension"] = new JsonArray(InformationOrigin(Origin(field, value)));
            if (children.Count > 0)
            {
                answer["item"] = children;
            }
            responseItem["answer"] = new JsonArray(answer);
            result.Add(responseItem);
        }
        return result;
    }

    /// <summary>Page text -> FHIR answer of the item's type; null (and an error) when the text does not fit.</summary>
    private JsonObject? ToAnswer(FormField field, string value)
    {
        JsonObject answer = new JsonObject();
        if (field.Type == "boolean")
        {
            if (value != "true" && value != "false")
            {
                Errors[field.LinkId] = "Choose yes or no.";
                return null;
            }
            answer["valueBoolean"] = value == "true";
            return answer;
        }
        if (field.Type == "decimal" || field.Type == "quantity")
        {
            decimal number;
            if (!decimal.TryParse(value, NumberStyles.Number, CultureInfo.InvariantCulture, out number))
            {
                Errors[field.LinkId] = "'" + value + "' is not a number (use . for decimals).";
                return null;
            }
            answer["valueDecimal"] = number;
            return answer;
        }
        if (field.Type == "integer")
        {
            int whole;
            if (!int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out whole))
            {
                Errors[field.LinkId] = "'" + value + "' is not a whole number.";
                return null;
            }
            answer["valueInteger"] = whole;
            return answer;
        }
        if (field.Type == "date")
        {
            DateTime date;
            if (!DateTime.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out date))
            {
                Errors[field.LinkId] = "'" + value + "' is not a date (yyyy-MM-dd).";
                return null;
            }
            answer["valueDate"] = value;
            return answer;
        }
        if (field.Type == "dateTime")
        {
            answer["valueDateTime"] = value;
            return answer;
        }
        if (field.Type == "choice" || field.Type == "open-choice")
        {
            foreach (FormOption option in field.Options)
            {
                if (option.Key == value)
                {
                    int bar = value.IndexOf('|');
                    if (bar < 0)
                    {
                        answer["valueString"] = value;
                        return answer;
                    }
                    JsonObject coding = new JsonObject();
                    coding["system"] = value.Substring(0, bar);
                    coding["code"] = value.Substring(bar + 1);
                    coding["display"] = option.Display;
                    answer["valueCoding"] = coding;
                    return answer;
                }
            }
            if (field.Type == "open-choice")
            {
                answer["valueString"] = value;
                return answer;
            }
            Errors[field.LinkId] = "Choose one of the options.";
            return null;
        }
        answer["valueString"] = value;
        return answer;
    }

    /// <summary>auto / override / manual (DTR information-origin source codes).</summary>
    private static string Origin(FormField field, string value)
    {
        if (field.AutoValue.Length == 0)
        {
            return "manual";
        }
        return field.AutoValue == value ? "auto" : "override";
    }

    /// <summary>The DTR information-origin extension.</summary>
    private static JsonObject InformationOrigin(string source)
    {
        JsonObject part = new JsonObject();
        part["url"] = "source";
        part["valueCode"] = source;
        JsonObject origin = new JsonObject();
        origin["url"] = InformationOriginUrl;
        origin["extension"] = new JsonArray(part);
        return origin;
    }

    /// <summary>{ "reference": text }.</summary>
    private static JsonObject Reference(string reference)
    {
        JsonObject result = new JsonObject();
        result["reference"] = reference;
        return result;
    }
}
