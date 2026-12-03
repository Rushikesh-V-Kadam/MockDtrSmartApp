using System.Text.Json;
using System.Text.Json.Nodes;

namespace MockDtrSmartApp.Helpers;

/// <summary>
/// Small helpers to read FHIR JSON (System.Text.Json.Nodes) without exceptions.
/// </summary>
public static class Json
{
    /// <summary>Indented output for the pages.</summary>
    public static readonly JsonSerializerOptions Indented = new JsonSerializerOptions { WriteIndented = true };

    /// <summary>A text property, or null when missing or not text.</summary>
    public static string? Text(JsonNode? node, string property)
    {
        JsonObject? obj = node as JsonObject;
        if (obj == null)
        {
            return null;
        }
        JsonValue? value = obj[property] as JsonValue;
        if (value == null)
        {
            return null;
        }
        string? text;
        if (value.TryGetValue(out text))
        {
            return text;
        }
        return null;
    }

    /// <summary>A number property, or null.</summary>
    public static decimal? Number(JsonNode? node, string property)
    {
        JsonObject? obj = node as JsonObject;
        if (obj == null)
        {
            return null;
        }
        JsonValue? value = obj[property] as JsonValue;
        if (value == null)
        {
            return null;
        }
        decimal number;
        if (value.TryGetValue(out number))
        {
            return number;
        }
        return null;
    }

    /// <summary>A boolean property, or null.</summary>
    public static bool? Bool(JsonNode? node, string property)
    {
        JsonObject? obj = node as JsonObject;
        if (obj == null)
        {
            return null;
        }
        JsonValue? value = obj[property] as JsonValue;
        if (value == null)
        {
            return null;
        }
        bool flag;
        if (value.TryGetValue(out flag))
        {
            return flag;
        }
        return null;
    }

    /// <summary>An array property, or an empty array (never null).</summary>
    public static JsonArray Array(JsonNode? node, string property)
    {
        JsonObject? obj = node as JsonObject;
        if (obj == null)
        {
            return new JsonArray();
        }
        JsonArray? array = obj[property] as JsonArray;
        if (array == null)
        {
            return new JsonArray();
        }
        return array;
    }

    /// <summary>Text -> JSON object; null when the text is empty or not a JSON object.</summary>
    public static JsonObject? ParseObject(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }
        try
        {
            return JsonNode.Parse(text) as JsonObject;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>"Patient/pat-1" -> "Patient"; text without "/" -> "".</summary>
    public static string TypeOf(string reference)
    {
        int slash = reference.IndexOf('/');
        if (slash <= 0)
        {
            return string.Empty;
        }
        return reference.Substring(0, slash);
    }

    /// <summary>"Patient/pat-1" -> "pat-1".</summary>
    public static string IdOf(string reference)
    {
        int slash = reference.LastIndexOf('/');
        if (slash < 0)
        {
            return reference;
        }
        return reference.Substring(slash + 1);
    }
}
