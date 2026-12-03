using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Mvc;
using MockDtrSmartApp.Helpers;
using MockDtrSmartApp.Models;
using MockDtrSmartApp.Services;
using MockDtrSmartApp.Services.Prefill;

namespace MockDtrSmartApp.Controllers;

/// <summary>
/// The DTR form after the SMART launch:
///   GET  /form?s={launch}&amp;q={index}   questionnaire q of the payer package, pre-filled from the chart (CQL)
///   POST /form/save                      mode = draft | complete: saves it to the FHIR API (PUT QuestionnaireResponse/{id})
///                                        mode = next (adaptive questionnaire): asks the payer for the next question
/// Every FHIR call uses the SMART access token of the launch. Adaptive questionnaires: see AdaptiveFormService.
/// </summary>
public class FormController : Controller
{
    private readonly SmartSessionStore _sessions;
    private readonly LaunchContextLoader _loader;
    private readonly ProviderFhirClient _fhir;
    private readonly FormBuilder _builder;
    private readonly AdaptiveFormService _adaptive;
    private readonly ILogger<FormController> _logger;

    /// <summary>Created by dependency injection.</summary>
    public FormController(SmartSessionStore sessions, LaunchContextLoader loader, ProviderFhirClient fhir, FormBuilder builder,
        AdaptiveFormService adaptive, ILogger<FormController> logger)
    {
        _sessions = sessions;
        _loader = loader;
        _fhir = fhir;
        _builder = builder;
        _adaptive = adaptive;
        _logger = logger;
    }

    /// <summary>Shows one questionnaire, pre-filled.</summary>
    /// <param name="s">Launch id.</param>
    /// <param name="q">Questionnaire index in the package (default 0).</param>
    /// <param name="ct">Cancelled when the browser disconnects.</param>
    [HttpGet("/form")]
    public async Task<IActionResult> Index([FromQuery] string? s, [FromQuery] int q, CancellationToken ct)
    {
        SmartSession? session = _sessions.Get(HttpContext, s);
        if (session == null || !session.HasValidToken())
        {
            return ErrorPage("Form", "This launch is unknown or its access token has expired. Open the payer documentation again from the EHR's DTR button.");
        }

        try
        {
            LaunchData data = await _loader.LoadAsync(session, ct);
            FormPage page = LaunchContextLoader.NewPage(session, data);
            if (q >= 0 && q < data.Package.Questionnaires.Count)
            {
                JsonObject questionnaire = data.Package.Questionnaires[q];
                bool adaptive = FormBuilder.IsAdaptive(questionnaire);
                if (adaptive)
                {
                    // Adaptive: the questions the payer has asked so far (the first one is asked here the first time)
                    questionnaire = await _adaptive.GetAskedQuestionnaireAsync(session, questionnaire, ct);
                    _sessions.Save(HttpContext, session);
                }
                SimpleCqlEvaluator evaluator = new SimpleCqlEvaluator(_fhir, session, data.Package.Libraries);
                page.Current = await _builder.BuildAsync(questionnaire, q, evaluator, ct);
                if (adaptive)
                {
                    page.Current.IsAdaptive = true;
                    AdaptiveFormService.ApplyValues(session, page.Current.Url, page.Current);
                }
                page.Current.SavedId = SavedIdOf(session, page.Current.Url);
                MarkCurrentTab(page, q);
            }
            return View("Index", page);
        }
        catch (LaunchException ex)
        {
            return ErrorPage(ex.Step, ex.Message);
        }
    }

    /// <summary>Saves the posted answers as a QuestionnaireResponse, or (adaptive) asks the payer for the next question.</summary>
    /// <param name="s">Launch id.</param>
    /// <param name="q">Questionnaire index in the package.</param>
    /// <param name="mode">
    /// "draft" (status in-progress), "complete" (status completed, required questions checked) or "next" (adaptive
    /// questionnaire: send the answers to the payer's $next-question, nothing is saved).
    /// </param>
    /// <param name="ct">Cancelled when the browser disconnects.</param>
    [HttpPost("/form/save")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Save([FromForm] string? s, [FromForm] int q, [FromForm] string? mode, CancellationToken ct)
    {
        SmartSession? session = _sessions.Get(HttpContext, s);
        if (session == null || !session.HasValidToken())
        {
            return ErrorPage("Save form", "This launch is unknown or its access token has expired. Open the payer documentation again from the EHR's DTR button.");
        }

        try
        {
            LaunchData data = await _loader.LoadAsync(session, ct);
            if (q < 0 || q >= data.Package.Questionnaires.Count)
            {
                return ErrorPage("Save form", "Unknown questionnaire " + q + ".");
            }
            JsonObject questionnaire = data.Package.Questionnaires[q];
            bool adaptive = FormBuilder.IsAdaptive(questionnaire);
            if (adaptive)
            {
                questionnaire = await _adaptive.GetAskedQuestionnaireAsync(session, questionnaire, ct);
            }
            FormPage page = LaunchContextLoader.NewPage(session, data);

            // The fields again, without CQL: the values and the filled-in values come from the post
            QuestionnaireForm form = await _builder.BuildAsync(questionnaire, q, null, ct);
            ReadPostedValues(form);
            form.IsAdaptive = adaptive;
            page.Current = form;
            MarkCurrentTab(page, q);
            if (adaptive)
            {
                AdaptiveFormService.RememberValues(session, form.Url, form);
                AdaptiveState? state = AdaptiveFormService.StateOf(session, form.Url);
                form.AdaptiveFinished = state != null && state.Finished;
                _sessions.Save(HttpContext, session);
            }

            bool complete = mode == "complete";
            bool next = mode == "next" && adaptive;
            string id = SavedIdOf(session, form.Url) ?? ("qr-smart-" + Guid.NewGuid().ToString("N").Substring(0, 12));
            ResponseBuilder responseBuilder = new ResponseBuilder();
            JsonObject response = responseBuilder.Build(questionnaire, form, session, id, complete && !next, adaptive);
            if (ShowErrors(form, responseBuilder))
            {
                return View("Index", page);
            }

            // Adaptive: "Next question", and also "Complete and save", go to the payer first. Completing is allowed only
            // when the payer has no more questions for these answers (an earlier answer may have opened a new branch).
            if (adaptive && (next || complete))
            {
                FormField? waiting = AdaptiveFormService.UnansweredLastRequired(form);
                if (waiting != null)
                {
                    waiting.Error = "Answer this question first: the payer gives the next question after it.";
                    form.Message = "The payer needs this answer before it can give the next question.";
                    form.MessageIsError = true;
                    return View("Index", page);
                }

                JsonObject nextRequest = responseBuilder.Build(questionnaire, form, session, id, false, true);
                AdaptiveStep step = await _adaptive.NextAsync(session, form.Url, questionnaire, nextRequest, ct);
                _sessions.Save(HttpContext, session);
                if (next || step.AddedQuestions > 0 || !step.Finished)
                {
                    return await AdaptivePageAsync(session, data, q, step, complete, ct);
                }
                // complete and the payer has no more questions: save the form with the final contained Questionnaire
                questionnaire = step.Questionnaire;
                response = responseBuilder.Build(questionnaire, form, session, id, true, true);
                form.AdaptiveFinished = true;
                if (ShowErrors(form, responseBuilder))
                {
                    return View("Index", page);
                }
            }

            JsonObject? saved = await _fhir.PutQuestionnaireResponseAsync(session, response, ct);
            session.SavedFormIds[form.Url] = id;
            _sessions.Save(HttpContext, session);
            _logger.LogInformation("SMART launch {SessionId}: saved QuestionnaireResponse/{Id} ({Status})", session.Id, id, complete ? "completed" : "in-progress");

            form.SavedId = id;
            form.Message = complete
                ? "Saved as completed: QuestionnaireResponse/" + id + ". The EHR finds it in PA_QUESTIONNAIRE_RESPONSE and sends PAS."
                : "Saved as a draft (in-progress): QuestionnaireResponse/" + id + ".";
            form.SavedJson = (saved ?? response).ToJsonString(MockDtrSmartApp.Helpers.Json.Indented);
            foreach (FormTab tab in page.Tabs)
            {
                if (tab.Index == q)
                {
                    tab.SavedId = id;
                }
            }
            return View("Index", page);
        }
        catch (LaunchException ex)
        {
            return ErrorPage(ex.Step, ex.Message);
        }
    }

    /// <summary>
    /// The page after a $next-question step: the questions asked so far, the new one pre-filled from the chart (CQL),
    /// the earlier ones with the user's answers.
    /// </summary>
    private async Task<IActionResult> AdaptivePageAsync(SmartSession session, LaunchData data, int q, AdaptiveStep step,
        bool triedToComplete, CancellationToken ct)
    {
        FormPage page = LaunchContextLoader.NewPage(session, data);
        SimpleCqlEvaluator evaluator = new SimpleCqlEvaluator(_fhir, session, data.Package.Libraries);
        QuestionnaireForm form = await _builder.BuildAsync(step.Questionnaire, q, evaluator, ct);
        form.IsAdaptive = true;
        AdaptiveFormService.ApplyValues(session, form.Url, form);
        form.SavedId = SavedIdOf(session, form.Url);
        page.Current = form;
        MarkCurrentTab(page, q);

        if (step.AddedQuestions > 0)
        {
            form.Message = triedToComplete
                ? "Not saved yet: the payer has another question for these answers. Answer it, then complete again."
                : "The payer added the next question.";
            form.MessageIsError = triedToComplete;
        }
        else if (step.Finished)
        {
            form.Message = "The payer has no more questions. Check the answers and click \"Complete and save\".";
        }
        else
        {
            form.Message = "The payer gave no new question. Answer the questions above and click \"Next question\" again.";
            form.MessageIsError = true;
        }
        return View("Index", page);
    }

    /// <summary>Puts the ResponseBuilder problems on the fields. True when there are problems (nothing is sent).</summary>
    private static bool ShowErrors(QuestionnaireForm form, ResponseBuilder responseBuilder)
    {
        if (responseBuilder.Errors.Count == 0)
        {
            return false;
        }
        foreach (FormField field in form.Fields)
        {
            string? error;
            if (responseBuilder.Errors.TryGetValue(field.LinkId, out error))
            {
                field.Error = error;
            }
        }
        form.Message = "Nothing was saved: " + responseBuilder.Errors.Count + " answer(s) need attention.";
        form.MessageIsError = true;
        return true;
    }

    // ================================================================== helpers

    /// <summary>Posted field values ("a.{linkId}") and the filled-in values ("o.{linkId}", "src.{linkId}").</summary>
    private void ReadPostedValues(QuestionnaireForm form)
    {
        foreach (FormField field in form.Fields)
        {
            field.Value = Request.Form["a." + field.LinkId].ToString();
            field.AutoValue = Request.Form["o." + field.LinkId].ToString();
            string source = Request.Form["src." + field.LinkId].ToString();
            field.AutoSource = source.Length > 0 ? source : null;
        }
    }

    /// <summary>Id of the form saved for this questionnaire in this launch, or null.</summary>
    private static string? SavedIdOf(SmartSession session, string questionnaireUrl)
    {
        string? id;
        if (session.SavedFormIds.TryGetValue(questionnaireUrl, out id))
        {
            return id;
        }
        return null;
    }

    /// <summary>Marks the tab on screen.</summary>
    private static void MarkCurrentTab(FormPage page, int index)
    {
        foreach (FormTab tab in page.Tabs)
        {
            tab.IsCurrent = tab.Index == index;
        }
    }

    /// <summary>The error page.</summary>
    private IActionResult ErrorPage(string step, string message)
    {
        ErrorPage model = new ErrorPage();
        model.Step = step;
        model.Message = message;
        Response.StatusCode = 400;
        return View("Error", model);
    }
}
