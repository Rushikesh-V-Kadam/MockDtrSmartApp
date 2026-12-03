namespace MockDtrSmartApp.Models;

/// <summary>
/// One Questionnaire item as shown on the page (groups and questions, flattened in order with a depth).
/// </summary>
public class FormField
{
    /// <summary>Questionnaire item linkId.</summary>
    public string LinkId { get; set; } = string.Empty;

    /// <summary>Question text.</summary>
    public string Text { get; set; } = string.Empty;

    /// <summary>FHIR item type: group, display, boolean, decimal, integer, date, dateTime, string, text, choice, open-choice ...</summary>
    public string Type { get; set; } = string.Empty;

    /// <summary>Nesting level (0 = top).</summary>
    public int Depth { get; set; }

    /// <summary>The item must be answered before the form can be completed.</summary>
    public bool Required { get; set; }

    /// <summary>Answer options of a choice item.</summary>
    public List<FormOption> Options { get; set; } = new List<FormOption>();

    /// <summary>The current value as text (posted value, or the pre-filled one on first display).</summary>
    public string Value { get; set; } = string.Empty;

    /// <summary>The value filled in by the app (CQL from the chart, or the payer's initial value). Empty = none.</summary>
    public string AutoValue { get; set; } = string.Empty;

    /// <summary>Where AutoValue came from, shown next to the field, e.g. "From chart (CQL LatestEgfr)".</summary>
    public string? AutoSource { get; set; }

    /// <summary>Why a CQL expression could not be used (shown to the tester), or null.</summary>
    public string? PrefillProblem { get; set; }

    /// <summary>enableWhen conditions of the item (empty = always shown).</summary>
    public List<EnableRule> EnableWhen { get; set; } = new List<EnableRule>();

    /// <summary>enableWhen as JSON for wwwroot/js/form.js, or null when the item has none.</summary>
    public string? EnableWhenJson { get; set; }

    /// <summary>"any" or "all" (default) for several enableWhen conditions.</summary>
    public string EnableBehavior { get; set; } = "all";

    /// <summary>Validation message for this field, or null.</summary>
    public string? Error { get; set; }

    /// <summary>True for group items (headers only).</summary>
    public bool IsGroup()
    {
        return Type == "group";
    }

    /// <summary>True for display items (text only, no answer).</summary>
    public bool IsDisplay()
    {
        return Type == "display";
    }
}

/// <summary>One answer option of a choice item. Key is what the page posts back.</summary>
public class FormOption
{
    /// <summary>"system|code" for a coding, or the text for a string option.</summary>
    public string Key { get; set; } = string.Empty;

    /// <summary>Shown to the user.</summary>
    public string Display { get; set; } = string.Empty;
}
