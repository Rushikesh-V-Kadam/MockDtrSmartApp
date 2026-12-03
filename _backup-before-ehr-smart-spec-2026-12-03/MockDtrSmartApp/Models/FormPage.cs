namespace MockDtrSmartApp.Models;

/// <summary>
/// Everything the form page shows: patient banner, launch context, one tab per payer Questionnaire and the open one.
/// </summary>
public class FormPage
{
    /// <summary>Launch id inside the app (URL parameter "s").</summary>
    public string SessionId { get; set; } = string.Empty;

    /// <summary>Patient name, gender and birth date for the banner.</summary>
    public string PatientBanner { get; set; } = string.Empty;

    /// <summary>Patient id in context.</summary>
    public string PatientId { get; set; } = string.Empty;

    /// <summary>Orders in context, e.g. "ServiceRequest/ord-1-hd: 90935 Hemodialysis".</summary>
    public List<string> Orders { get; set; } = new List<string>();

    /// <summary>Coverage in context, e.g. "Coverage/cov-1: member 123".</summary>
    public string? Coverage { get; set; }

    /// <summary>Logged-in user (fhirUser).</summary>
    public string? User { get; set; }

    /// <summary>Scopes granted to this app.</summary>
    public string GrantedScope { get; set; } = string.Empty;

    /// <summary>When the access token expires (UTC).</summary>
    public DateTime TokenExpiresAt { get; set; }

    /// <summary>appContext from the payer's card, as received.</summary>
    public string? AppContext { get; set; }

    /// <summary>Messages from the payer ($questionnaire-package OperationOutcome) or the app.</summary>
    public List<string> Notes { get; set; } = new List<string>();

    /// <summary>One tab per payer Questionnaire.</summary>
    public List<FormTab> Tabs { get; set; } = new List<FormTab>();

    /// <summary>The questionnaire shown (null when the payer returned none).</summary>
    public QuestionnaireForm? Current { get; set; }
}

/// <summary>One questionnaire tab.</summary>
public class FormTab
{
    /// <summary>Position in the package ("q" in the URL).</summary>
    public int Index { get; set; }

    /// <summary>Questionnaire title.</summary>
    public string Title { get; set; } = string.Empty;

    /// <summary>Id of the form saved in this launch, if any.</summary>
    public string? SavedId { get; set; }

    /// <summary>True for the tab on screen.</summary>
    public bool IsCurrent { get; set; }
}
