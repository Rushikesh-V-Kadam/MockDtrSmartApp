namespace MockDtrSmartApp.Models;

/// <summary>
/// One payer Questionnaire on the page, with its fields and save result.
/// </summary>
public class QuestionnaireForm
{
    /// <summary>Position in the package (posted back with the form).</summary>
    public int Index { get; set; }

    /// <summary>Questionnaire.url|version, saved as QuestionnaireResponse.questionnaire.</summary>
    public string Canonical { get; set; } = string.Empty;

    /// <summary>Questionnaire.url (without version).</summary>
    public string Url { get; set; } = string.Empty;

    /// <summary>Questionnaire title.</summary>
    public string Title { get; set; } = string.Empty;

    /// <summary>The fields, flattened in order.</summary>
    public List<FormField> Fields { get; set; } = new List<FormField>();

    /// <summary>
    /// Adaptive questionnaire (sdc-questionnaire-questionnaireAdaptive): the payer gives the questions one at a time
    /// through $next-question.
    /// </summary>
    public bool IsAdaptive { get; set; }

    /// <summary>Adaptive only: true when the payer has no more questions (the form can be completed).</summary>
    public bool AdaptiveFinished { get; set; }

    /// <summary>Id of the QuestionnaireResponse saved for this questionnaire in this launch, if any.</summary>
    public string? SavedId { get; set; }

    /// <summary>Message shown above the form after a save (success or validation problems).</summary>
    public string? Message { get; set; }

    /// <summary>True when Message is a problem.</summary>
    public bool MessageIsError { get; set; }

    /// <summary>The saved QuestionnaireResponse JSON returned by the FHIR API, shown after a save.</summary>
    public string? SavedJson { get; set; }
}
