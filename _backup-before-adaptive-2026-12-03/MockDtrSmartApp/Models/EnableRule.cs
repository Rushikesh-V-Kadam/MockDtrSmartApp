namespace MockDtrSmartApp.Models;

/// <summary>
/// One enableWhen condition of a Questionnaire item, with the expected answer as the same text the page posts
/// ("system|code", "true", "3.5", "2026-01-01" ...). Used by FormBuilder, ResponseBuilder and wwwroot/js/form.js.
/// </summary>
public class EnableRule
{
    /// <summary>linkId of the question the condition looks at.</summary>
    public string Question { get; set; } = string.Empty;

    /// <summary>=, !=, exists (other operators are treated as "not enabled" by the mock app).</summary>
    public string Operator { get; set; } = "=";

    /// <summary>Expected answer as page text; for "exists": "true" or "false".</summary>
    public string Answer { get; set; } = string.Empty;
}
