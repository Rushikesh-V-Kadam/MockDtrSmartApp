namespace MockDtrSmartApp.Models;

/// <summary>
/// Progress of one adaptive questionnaire (SDC $next-question) in a launch. Kept in the SmartSession, so it lives in
/// the browser's server-side session.
/// </summary>
public class AdaptiveState
{
    /// <summary>
    /// The Questionnaire as the payer has grown it so far: the questions asked, in order (JSON text). It is sent back to
    /// the payer, contained in the QuestionnaireResponse, at every $next-question call.
    /// </summary>
    public string QuestionnaireJson { get; set; } = string.Empty;

    /// <summary>True when the payer's last $next-question answer had status "completed": it has no more questions.</summary>
    public bool Finished { get; set; }

    /// <summary>The user's answers by linkId, as the page posted them ("" = not answered).</summary>
    public Dictionary<string, string> Values { get; set; } = new Dictionary<string, string>();
}
