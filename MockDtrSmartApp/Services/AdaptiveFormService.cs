using System.Text.Json.Nodes;
using MockDtrSmartApp.Helpers;
using MockDtrSmartApp.Models;

namespace MockDtrSmartApp.Services;

/// <summary>Result of one $next-question step.</summary>
public class AdaptiveStep
{
    /// <summary>The Questionnaire as asked after this step (the payer's contained Questionnaire).</summary>
    public JsonObject Questionnaire { get; set; } = new JsonObject();

    /// <summary>Number of questions the payer added in this step (0 or 1 with the mock payer).</summary>
    public int AddedQuestions { get; set; }

    /// <summary>True when the payer answered status "completed": it has no more questions.</summary>
    public bool Finished { get; set; }
}

/// <summary>
/// Adaptive questionnaires (SDC adaptive form, DTR 2.0.1): $questionnaire-package returns the Questionnaire with
/// extension sdc-questionnaire-questionnaireAdaptive and (usually) no questions. The app then asks the payer for the
/// questions one step at a time:
///   1. start: a QuestionnaireResponse with the Questionnaire contained and no answers -> $next-question -> first question
///   2. next:  the QuestionnaireResponse with the questions asked so far (contained) and their answers -> $next-question
///             -> the next question, or status "completed" when the payer has nothing more to ask
/// The Questionnaire as asked so far and the answers are kept per launch in SmartSession.Adaptive (by Questionnaire url).
/// </summary>
public class AdaptiveFormService
{
    private readonly PayerDtrClient _payer;

    /// <summary>Created by dependency injection.</summary>
    public AdaptiveFormService(PayerDtrClient payer)
    {
        _payer = payer;
    }

    /// <summary>The state of an adaptive questionnaire in this launch, or null when it has not been started.</summary>
    public static AdaptiveState? StateOf(SmartSession session, string questionnaireUrl)
    {
        AdaptiveState? state;
        if (session.Adaptive.TryGetValue(questionnaireUrl, out state))
        {
            return state;
        }
        return null;
    }

    /// <summary>
    /// The Questionnaire as asked so far. The first time, asks the payer for the first question (step 1).
    /// The caller saves the session afterwards.
    /// </summary>
    public async Task<JsonObject> GetAskedQuestionnaireAsync(SmartSession session, JsonObject packageQuestionnaire, CancellationToken ct)
    {
        string url = Json.Text(packageQuestionnaire, "url") ?? string.Empty;
        AdaptiveState? state = StateOf(session, url);
        if (state != null)
        {
            JsonObject? asked = Json.ParseObject(state.QuestionnaireJson);
            if (asked != null)
            {
                return asked;
            }
        }

        // Step 1: the package Questionnaire with the questions it already has (usually none), no answers
        JsonObject start = (JsonObject)packageQuestionnaire.DeepClone();
        if (start["item"] == null)
        {
            start["item"] = new JsonArray();
        }
        QuestionnaireForm emptyForm = new QuestionnaireForm();
        emptyForm.Url = url;
        string? version = Json.Text(packageQuestionnaire, "version");
        emptyForm.Canonical = string.IsNullOrEmpty(version) ? url : url + "|" + version;
        ResponseBuilder builder = new ResponseBuilder();
        JsonObject response = builder.Build(start, emptyForm, session, "adaptive-start", false, true);

        AdaptiveStep step = await NextAsync(session, url, start, response, ct);
        return step.Questionnaire;
    }

    /// <summary>
    /// One $next-question call with the QuestionnaireResponse built from the page (step 2). Stores the payer's
    /// Questionnaire as asked so far and whether it is finished. The caller saves the session afterwards.
    /// </summary>
    public async Task<AdaptiveStep> NextAsync(SmartSession session, string questionnaireUrl, JsonObject askedQuestionnaire,
        JsonObject questionnaireResponse, CancellationToken ct)
    {
        JsonObject answer = await _payer.NextQuestionAsync(questionnaireResponse, ct);

        JsonObject? returned = null;
        foreach (JsonNode? contained in Json.Array(answer, "contained"))
        {
            if (Json.Text(contained, "resourceType") == "Questionnaire")
            {
                returned = (JsonObject)contained!.DeepClone();
                break;
            }
        }
        if (returned == null)
        {
            throw new LaunchException("Next question", "The payer's $next-question answer has no contained Questionnaire.");
        }

        // The page keeps working with the url / version of the adaptive Questionnaire, even if the payer left them out
        if (Json.Text(returned, "url") == null)
        {
            returned["url"] = questionnaireUrl;
        }
        string? version = Json.Text(askedQuestionnaire, "version");
        if (Json.Text(returned, "version") == null && version != null)
        {
            returned["version"] = version;
        }

        AdaptiveStep step = new AdaptiveStep();
        step.Questionnaire = returned;
        step.AddedQuestions = Math.Max(0, CountItems(returned) - CountItems(askedQuestionnaire));
        step.Finished = Json.Text(answer, "status") == "completed";

        AdaptiveState? state = StateOf(session, questionnaireUrl);
        if (state == null)
        {
            state = new AdaptiveState();
            session.Adaptive[questionnaireUrl] = state;
        }
        state.QuestionnaireJson = returned.ToJsonString();
        state.Finished = step.Finished;
        return step;
    }

    /// <summary>Stores the answers posted from the page, so they stay when the next question is added.</summary>
    public static void RememberValues(SmartSession session, string questionnaireUrl, QuestionnaireForm form)
    {
        AdaptiveState? state = StateOf(session, questionnaireUrl);
        if (state == null)
        {
            return;
        }
        foreach (FormField field in form.Fields)
        {
            state.Values[field.LinkId] = field.Value;
        }
    }

    /// <summary>Puts the stored answers back on the fields (fields without a stored answer keep their pre-filled value).</summary>
    public static void ApplyValues(SmartSession session, string questionnaireUrl, QuestionnaireForm form)
    {
        AdaptiveState? state = StateOf(session, questionnaireUrl);
        if (state == null)
        {
            return;
        }
        form.AdaptiveFinished = state.Finished;
        foreach (FormField field in form.Fields)
        {
            string? value;
            if (state.Values.TryGetValue(field.LinkId, out value))
            {
                field.Value = value;
            }
        }
    }

    /// <summary>
    /// The question asked last that is required and has no answer, or null. The payer waits for its answer before it
    /// gives the next question.
    /// </summary>
    public static FormField? UnansweredLastRequired(QuestionnaireForm form)
    {
        FormField? last = null;
        Dictionary<string, string> answers = new Dictionary<string, string>();
        foreach (FormField field in form.Fields)
        {
            answers[field.LinkId] = field.Value;
            if (!field.IsGroup() && !field.IsDisplay())
            {
                last = field;
            }
        }
        // A question hidden by an earlier answer (enableWhen) cannot be answered and does not block
        if (last != null && last.Required && last.Value.Trim().Length == 0
            && AnswerText.IsEnabled(last.EnableWhen, last.EnableBehavior, answers))
        {
            return last;
        }
        return null;
    }

    /// <summary>Number of items (all levels) of a Questionnaire.</summary>
    private static int CountItems(JsonObject questionnaire)
    {
        return CountItems(Json.Array(questionnaire, "item"));
    }

    /// <summary>Number of items in an item list, children included.</summary>
    private static int CountItems(JsonArray items)
    {
        int count = 0;
        foreach (JsonNode? item in items)
        {
            count = count + 1 + CountItems(Json.Array(item, "item"));
        }
        return count;
    }
}
