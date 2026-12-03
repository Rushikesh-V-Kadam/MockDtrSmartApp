using System.Text.Json;
using System.Text.Json.Nodes;
using MockDtrSmartApp.Helpers;
using MockDtrSmartApp.Models;
using MockDtrSmartApp.Services.Prefill;

namespace MockDtrSmartApp.Services;

/// <summary>
/// Payer Questionnaire -> fields for the page, pre-filled:
///   1. sdc-questionnaire-initialExpression (text/cql): evaluated against the chart with SimpleCqlEvaluator
///   2. otherwise Questionnaire item "initial" (the payer's default)
/// </summary>
public class FormBuilder
{
    private const string InitialExpressionUrl = "http://hl7.org/fhir/uv/sdc/StructureDefinition/sdc-questionnaire-initialExpression";
    private const string AdaptiveUrl = "http://hl7.org/fhir/uv/sdc/StructureDefinition/sdc-questionnaire-questionnaireAdaptive";

    /// <summary>Builds the form of one Questionnaire. evaluator = null: no CQL (fields keep posted values only).</summary>
    public async Task<QuestionnaireForm> BuildAsync(JsonObject questionnaire, int index, SimpleCqlEvaluator? evaluator, CancellationToken ct)
    {
        QuestionnaireForm form = new QuestionnaireForm();
        form.Index = index;
        form.Url = Json.Text(questionnaire, "url") ?? string.Empty;
        string? version = Json.Text(questionnaire, "version");
        form.Canonical = string.IsNullOrEmpty(version) ? form.Url : form.Url + "|" + version;
        form.Title = Json.Text(questionnaire, "title") ?? Json.Text(questionnaire, "name") ?? form.Url;
        form.IsAdaptive = IsAdaptive(questionnaire);

        await AddItemsAsync(form, Json.Array(questionnaire, "item"), 0, evaluator, ct);
        return form;
    }

    /// <summary>True for an adaptive Questionnaire (extension sdc-questionnaire-questionnaireAdaptive = true).</summary>
    public static bool IsAdaptive(JsonObject questionnaire)
    {
        foreach (JsonNode? extension in Json.Array(questionnaire, "extension"))
        {
            if (Json.Text(extension, "url") == AdaptiveUrl && Json.Bool(extension, "valueBoolean") != false)
            {
                return true;
            }
        }
        return false;
    }

    /// <summary>Title of a Questionnaire (for the tabs).</summary>
    public static string TitleOf(JsonObject questionnaire)
    {
        return Json.Text(questionnaire, "title") ?? Json.Text(questionnaire, "name") ?? Json.Text(questionnaire, "url") ?? "Questionnaire";
    }

    /// <summary>Adds the items (and their children) in order.</summary>
    private async Task AddItemsAsync(QuestionnaireForm form, JsonArray items, int depth, SimpleCqlEvaluator? evaluator, CancellationToken ct)
    {
        foreach (JsonNode? node in items)
        {
            JsonObject? item = node as JsonObject;
            if (item == null)
            {
                continue;
            }
            FormField field = new FormField();
            field.LinkId = Json.Text(item, "linkId") ?? string.Empty;
            field.Text = Json.Text(item, "text") ?? field.LinkId;
            field.Type = Json.Text(item, "type") ?? "string";
            field.Required = Json.Bool(item, "required") == true;
            field.Depth = depth;
            AddOptions(field, item);
            AddEnableWhen(field, item);

            if (!field.IsGroup() && !field.IsDisplay())
            {
                await PrefillAsync(field, item, evaluator, ct);
            }
            form.Fields.Add(field);

            await AddItemsAsync(form, Json.Array(item, "item"), depth + 1, evaluator, ct);
        }
    }

    /// <summary>answerOption -> options. answerValueSet is not expanded by the mock app (free text then).</summary>
    private static void AddOptions(FormField field, JsonObject item)
    {
        foreach (JsonNode? option in Json.Array(item, "answerOption"))
        {
            string? key = AnswerText.FromValue(option, "value");
            if (key == null)
            {
                continue;
            }
            FormOption formOption = new FormOption();
            formOption.Key = key;
            JsonObject? coding = (option as JsonObject)?["valueCoding"] as JsonObject;
            formOption.Display = coding != null
                ? (Json.Text(coding, "display") ?? Json.Text(coding, "code") ?? key)
                : key;
            field.Options.Add(formOption);
        }
        if ((field.Type == "choice" || field.Type == "open-choice") && field.Options.Count == 0)
        {
            // TODO: answerValueSet is not expanded by the mock app; the user types the code
            field.Type = "string";
        }
    }

    /// <summary>enableWhen -> rules (and JSON for the page script).</summary>
    private static void AddEnableWhen(FormField field, JsonObject item)
    {
        foreach (JsonNode? condition in Json.Array(item, "enableWhen"))
        {
            EnableRule rule = new EnableRule();
            rule.Question = Json.Text(condition, "question") ?? string.Empty;
            rule.Operator = Json.Text(condition, "operator") ?? "=";
            rule.Answer = AnswerText.FromValue(condition, "answer") ?? string.Empty;
            field.EnableWhen.Add(rule);
        }
        field.EnableBehavior = Json.Text(item, "enableBehavior") ?? "all";
        if (field.EnableWhen.Count > 0)
        {
            field.EnableWhenJson = JsonSerializer.Serialize(field.EnableWhen, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        }
    }

    /// <summary>CQL initialExpression first, then the payer's initial value.</summary>
    private static async Task PrefillAsync(FormField field, JsonObject item, SimpleCqlEvaluator? evaluator, CancellationToken ct)
    {
        string? expression = InitialExpression(item);
        if (expression != null && evaluator != null)
        {
            try
            {
                object? value = await evaluator.EvaluateAsync(expression, ct);
                if (value != null)
                {
                    string? text = AnswerText.FromCqlValue(value, field);
                    if (text != null)
                    {
                        field.AutoValue = text;
                        field.AutoSource = "From chart (CQL " + DefineName(expression) + ")";
                    }
                    else
                    {
                        field.PrefillProblem = "The chart value '" + value + "' is not one of the answer options.";
                    }
                }
                else
                {
                    field.PrefillProblem = "No value in the chart (CQL " + DefineName(expression) + ").";
                }
            }
            catch (CqlNotSupportedException ex)
            {
                field.PrefillProblem = ex.Message;
            }
            catch (LaunchException ex)
            {
                // A chart search failed (e.g. the FHIR API answered an error): the user answers this item, the form still opens
                field.PrefillProblem = "Not pre-filled: the chart could not be read (" + ex.Message + ").";
            }
        }

        if (field.AutoValue.Length == 0)
        {
            JsonArray initial = Json.Array(item, "initial");
            if (initial.Count > 0)
            {
                string? text = AnswerText.FromValue(initial[0], "value");
                if (text != null)
                {
                    field.AutoValue = text;
                    field.AutoSource = "Payer default";
                }
            }
        }
        field.Value = field.AutoValue;
    }

    /// <summary>The text/cql initialExpression of an item, or null.</summary>
    private static string? InitialExpression(JsonObject item)
    {
        foreach (JsonNode? extension in Json.Array(item, "extension"))
        {
            if (Json.Text(extension, "url") != InitialExpressionUrl)
            {
                continue;
            }
            JsonNode? expression = (extension as JsonObject)?["valueExpression"];
            if (Json.Text(expression, "language") == "text/cql")
            {
                return Json.Text(expression, "expression");
            }
        }
        return null;
    }

    /// <summary>"\"DialysisPrepopulation\".LatestEgfr" -> "LatestEgfr".</summary>
    private static string DefineName(string expression)
    {
        int dot = expression.LastIndexOf('.');
        return dot < 0 ? expression : expression.Substring(dot + 1).Trim('"');
    }
}
