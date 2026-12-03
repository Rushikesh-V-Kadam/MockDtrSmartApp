using System.Globalization;
using System.Text.Json.Nodes;
using MockDtrSmartApp.Helpers;
using MockDtrSmartApp.Models;

namespace MockDtrSmartApp.Services;

/// <summary>
/// Converts FHIR answer values (answerOption, initial, enableWhen answer[x]) to the text the page posts, so posted
/// values, pre-filled values and enableWhen answers can be compared as text:
///   coding -> "system|code",  boolean -> "true"/"false",  number -> invariant text,  date / string -> as is.
/// </summary>
public static class AnswerText
{
    /// <summary>The value[x] (or answer[x]) of an object as page text; null when it has none.</summary>
    public static string? FromValue(JsonNode? holder, string prefix)
    {
        JsonObject? obj = holder as JsonObject;
        if (obj == null)
        {
            return null;
        }
        JsonObject? coding = obj[prefix + "Coding"] as JsonObject;
        if (coding != null)
        {
            return CodingKey(coding);
        }
        bool? flag = Json.Bool(obj, prefix + "Boolean");
        if (flag.HasValue)
        {
            return flag.Value ? "true" : "false";
        }
        decimal? integer = Json.Number(obj, prefix + "Integer");
        if (integer.HasValue)
        {
            return integer.Value.ToString(CultureInfo.InvariantCulture);
        }
        decimal? number = Json.Number(obj, prefix + "Decimal");
        if (number.HasValue)
        {
            return number.Value.ToString(CultureInfo.InvariantCulture);
        }
        string[] textKinds = { "String", "Date", "DateTime", "Time" };
        foreach (string kind in textKinds)
        {
            string? text = Json.Text(obj, prefix + kind);
            if (text != null)
            {
                return text;
            }
        }
        return null;
    }

    /// <summary>"system|code" of a Coding.</summary>
    public static string CodingKey(JsonObject coding)
    {
        return (Json.Text(coding, "system") ?? string.Empty) + "|" + (Json.Text(coding, "code") ?? string.Empty);
    }

    /// <summary>
    /// A value computed by the CQL evaluator (decimal, date text, code text, bool) as page text for this field.
    /// Null when it does not fit the field (e.g. a code that is not one of the answer options).
    /// </summary>
    public static string? FromCqlValue(object value, FormField field)
    {
        if (value is bool)
        {
            return (bool)value ? "true" : "false";
        }
        if (value is decimal)
        {
            decimal number = (decimal)value;
            if (field.Type == "integer")
            {
                return Math.Round(number).ToString(CultureInfo.InvariantCulture);
            }
            return number.ToString(CultureInfo.InvariantCulture);
        }

        string text = Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty;
        if (field.Type == "choice" || field.Type == "open-choice")
        {
            // CQL returns the code only: find the option with that code
            foreach (FormOption option in field.Options)
            {
                if (option.Key == text || option.Key.EndsWith("|" + text, StringComparison.Ordinal))
                {
                    return option.Key;
                }
            }
            if (field.Type == "open-choice")
            {
                return text;
            }
            return null;
        }
        return text;
    }

    /// <summary>
    /// True when an item is enabled for these answers (linkId -> page text). No conditions = enabled.
    /// behavior "any": one condition is enough; otherwise all must hold.
    /// </summary>
    public static bool IsEnabled(List<EnableRule> rules, string behavior, Dictionary<string, string> answers)
    {
        if (rules.Count == 0)
        {
            return true;
        }
        bool any = behavior == "any";
        foreach (EnableRule rule in rules)
        {
            bool holds = RuleHolds(rule, answers);
            if (any && holds)
            {
                return true;
            }
            if (!any && !holds)
            {
                return false;
            }
        }
        return !any;
    }

    /// <summary>One enableWhen condition.</summary>
    private static bool RuleHolds(EnableRule rule, Dictionary<string, string> answers)
    {
        string? answer;
        answers.TryGetValue(rule.Question, out answer);
        bool hasAnswer = !string.IsNullOrEmpty(answer);
        if (rule.Operator == "exists")
        {
            return hasAnswer == (rule.Answer == "true");
        }
        if (rule.Operator == "=")
        {
            return hasAnswer && answer == rule.Answer;
        }
        if (rule.Operator == "!=")
        {
            return hasAnswer && answer != rule.Answer;
        }
        // TODO: >, <, >=, <= are not used by the mock payer's questionnaires and are not supported here
        return false;
    }
}
