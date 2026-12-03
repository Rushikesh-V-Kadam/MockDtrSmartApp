using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using MockDtrSmartApp.Helpers;
using MockDtrSmartApp.Models;

namespace MockDtrSmartApp.Services.Prefill;

/// <summary>
/// A very small CQL evaluator for the payer's pre-population libraries (test only).
/// A real DTR app compiles the CQL to ELM and runs a full CQL engine; this mock understands only these forms:
///   [Observation: "Code"], [Condition: "Code"]          retrieve (FHIR search by patient and code, with the token)
///   A union B                                            list union
///   (list) C where ... 'active' / ... 'final' ...        clinicalStatus = active, or status final / amended / corrected
///   "Final"(x)  "Latest"(x)  "NumberOf"(x)  "DateOf"(x)  the helper functions of the libraries
///   First / Last / Min / Max (list C return C.code... | C.onset ... | C.value ...)
///   exists(x)  Count(x)
///   "OtherDefine"                                        reference to another define of the same library
/// Anything else throws CqlNotSupportedException: the field is left for the user.
/// </summary>
public class SimpleCqlEvaluator
{
    /// <summary>Guard against defines that refer to each other in a loop.</summary>
    private const int MaxDepth = 25;

    private static readonly string[] FinalStatuses = { "final", "amended", "corrected" };

    private readonly ProviderFhirClient _fhir;
    private readonly SmartSession _session;
    private readonly Dictionary<string, CqlLibrary> _libraries;

    /// <summary>Results of defines already evaluated on this page (library.define -> result).</summary>
    private readonly Dictionary<string, CqlResult> _defineCache = new Dictionary<string, CqlResult>();

    /// <summary>Results of FHIR searches already made on this page (query -> resources).</summary>
    private readonly Dictionary<string, List<JsonObject>> _searchCache = new Dictionary<string, List<JsonObject>>();

    /// <summary>One evaluator per page: it caches defines and searches.</summary>
    public SimpleCqlEvaluator(ProviderFhirClient fhir, SmartSession session, Dictionary<string, CqlLibrary> libraries)
    {
        _fhir = fhir;
        _session = session;
        _libraries = libraries;
    }

    /// <summary>
    /// Evaluates an initialExpression such as "\"DialysisPrepopulation\".LatestEgfr" and returns its plain value
    /// (decimal, date text, code text or bool), or null when the chart has no value.
    /// </summary>
    public async Task<object?> EvaluateAsync(string expression, CancellationToken ct)
    {
        Match m = Regex.Match(expression.Trim(), "^\"?([A-Za-z0-9_]+)\"?\\.\"?([^\"]+?)\"?$");
        if (!m.Success)
        {
            throw new CqlNotSupportedException("Expression form not supported: " + expression);
        }
        string libraryName = m.Groups[1].Value;
        CqlLibrary? library;
        if (!_libraries.TryGetValue(libraryName, out library))
        {
            throw new CqlNotSupportedException("Library " + libraryName + " is not in the payer's package.");
        }

        CqlResult result = await EvaluateDefineAsync(library, m.Groups[2].Value, 0, ct);
        if (result.Values != null)
        {
            return result.SingleValue();
        }
        if (result.Resource != null || (result.Resources != null && result.Resources.Count > 0))
        {
            throw new CqlNotSupportedException("The define returns resources, not an answer value.");
        }
        return null;
    }

    // ================================================================== evaluation

    /// <summary>One define of a library (cached).</summary>
    private async Task<CqlResult> EvaluateDefineAsync(CqlLibrary library, string name, int depth, CancellationToken ct)
    {
        string key = library.Name + "." + name;
        CqlResult? cached;
        if (_defineCache.TryGetValue(key, out cached))
        {
            return cached;
        }
        string? body;
        if (!library.Defines.TryGetValue(name, out body))
        {
            throw new CqlNotSupportedException("define \"" + name + "\" is not in library " + library.Name + ".");
        }
        CqlResult result = await EvalAsync(library, body, depth + 1, ct);
        _defineCache[key] = result;
        return result;
    }

    /// <summary>One expression.</summary>
    private async Task<CqlResult> EvalAsync(CqlLibrary library, string expression, int depth, CancellationToken ct)
    {
        if (depth > MaxDepth)
        {
            throw new CqlNotSupportedException("Expressions nested too deep.");
        }
        string e = StripOuterParens(expression.Trim());

        // 1. function call that spans the whole expression: Name(args)
        Match call = Regex.Match(e, "^\"?([A-Za-z]+)\"?\\(");
        if (call.Success && FindClose(e, call.Length - 1) == e.Length - 1)
        {
            string function = call.Groups[1].Value;
            string inner = e.Substring(call.Length, e.Length - call.Length - 1);
            return await CallAsync(library, function, inner, depth, ct);
        }

        // 2. query: source alias where ... / source alias return ...
        int whereAt = IndexOfTopLevel(e, " where ");
        int returnAt = IndexOfTopLevel(e, " return ");
        if (whereAt > 0 || returnAt > 0)
        {
            return await QueryAsync(library, e, whereAt, returnAt, depth, ct);
        }

        // 3. union
        List<string> unionParts = SplitTopLevel(e, " union ");
        if (unionParts.Count > 1)
        {
            List<JsonObject> all = new List<JsonObject>();
            foreach (string part in unionParts)
            {
                CqlResult partResult = await EvalAsync(library, part, depth + 1, ct);
                AddDistinct(all, partResult.AsResourceList());
            }
            return CqlResult.OfResources(all);
        }

        // 4. retrieve: [Observation: "Code"]
        Match retrieve = Regex.Match(e, "^\\[\\s*(Observation|Condition)\\s*:\\s*\"([^\"]+)\"\\s*\\]$");
        if (retrieve.Success)
        {
            return CqlResult.OfResources(await RetrieveAsync(library, retrieve.Groups[1].Value, retrieve.Groups[2].Value, ct));
        }

        // 5. reference to another define
        Match reference = Regex.Match(e, "^\"([^\"]+)\"$");
        if (reference.Success)
        {
            return await EvaluateDefineAsync(library, reference.Groups[1].Value, depth, ct);
        }

        throw new CqlNotSupportedException("Not supported by the mock app: " + Shorten(e));
    }

    /// <summary>The functions of the libraries plus a few CQL system functions.</summary>
    private async Task<CqlResult> CallAsync(CqlLibrary library, string function, string inner, int depth, CancellationToken ct)
    {
        if (function == "Final")
        {
            CqlResult list = await EvalAsync(library, inner, depth + 1, ct);
            return CqlResult.OfResources(OnlyFinal(list.AsResourceList()));
        }
        if (function == "Latest")
        {
            CqlResult list = await EvalAsync(library, inner, depth + 1, ct);
            return CqlResult.OfResource(LatestOf(OnlyFinal(list.AsResourceList())));
        }
        if (function == "NumberOf")
        {
            CqlResult one = await EvalAsync(library, inner, depth + 1, ct);
            return CqlResult.Of(NumberOf(one.Resource));
        }
        if (function == "DateOf")
        {
            CqlResult one = await EvalAsync(library, inner, depth + 1, ct);
            return CqlResult.Of(DateOf(one.Resource));
        }
        if (function == "exists" || function == "Exists")
        {
            CqlResult list = await EvalAsync(library, inner, depth + 1, ct);
            bool any = list.AsResourceList().Count > 0 || (list.Values != null && list.Values.Count > 0);
            return CqlResult.Of(any);
        }
        if (function == "Count")
        {
            CqlResult list = await EvalAsync(library, inner, depth + 1, ct);
            int count = list.Values != null ? list.Values.Count : list.AsResourceList().Count;
            return CqlResult.Of((decimal)count);
        }
        if (function == "First" || function == "Last" || function == "Min" || function == "Max")
        {
            CqlResult list = await EvalAsync(library, inner, depth + 1, ct);
            return PickOne(function, list);
        }
        throw new CqlNotSupportedException("Function " + function + " is not supported by the mock app.");
    }

    /// <summary>"source alias where condition return expression" (where and return are both optional).</summary>
    private async Task<CqlResult> QueryAsync(CqlLibrary library, string e, int whereAt, int returnAt, int depth, CancellationToken ct)
    {
        int headEnd = whereAt > 0 ? whereAt : returnAt;
        string head = e.Substring(0, headEnd).Trim();
        Match alias = Regex.Match(head, "^(.+)\\s+([A-Za-z]\\w*)$");
        if (!alias.Success)
        {
            throw new CqlNotSupportedException("Query without an alias: " + Shorten(e));
        }
        CqlResult source = await EvalAsync(library, alias.Groups[1].Value, depth + 1, ct);
        List<JsonObject> rows = source.AsResourceList();

        if (whereAt > 0)
        {
            int whereEnd = returnAt > whereAt ? returnAt : e.Length;
            string condition = e.Substring(whereAt + 7, whereEnd - whereAt - 7);
            rows = Filter(rows, condition);
        }
        if (returnAt <= 0)
        {
            return CqlResult.OfResources(rows);
        }

        string returnExpression = e.Substring(returnAt + 8);
        List<object> values = new List<object>();
        foreach (JsonObject row in rows)
        {
            object? value = ReturnValue(row, returnExpression);
            if (value != null)
            {
                values.Add(value);
            }
        }
        CqlResult result = new CqlResult();
        result.Values = values;
        return result;
    }

    // ================================================================== FHIR data

    /// <summary>Resources of the patient with this code (FHIR search with the access token, cached per page).</summary>
    private async Task<List<JsonObject>> RetrieveAsync(CqlLibrary library, string resourceType, string codeName, CancellationToken ct)
    {
        CqlCode? code;
        if (!library.Codes.TryGetValue(codeName, out code))
        {
            throw new CqlNotSupportedException("\"" + codeName + "\" is not a code of library " + library.Name + " (value sets are not supported).");
        }
        string query = resourceType + "?patient=" + Uri.EscapeDataString(_session.PatientId)
                       + "&code=" + Uri.EscapeDataString(code.System + "|" + code.Code);

        List<JsonObject>? found;
        if (!_searchCache.TryGetValue(query, out found))
        {
            found = await _fhir.SearchAsync(_session, query, ct);
            _searchCache[query] = found;
        }

        // keep only resources that really have the code (the server may match more widely)
        List<JsonObject> matching = new List<JsonObject>();
        foreach (JsonObject resource in found)
        {
            if (HasCoding(resource["code"], code.System, code.Code))
            {
                matching.Add(resource);
            }
        }
        return matching;
    }

    /// <summary>The "where" conditions the libraries use.</summary>
    private static List<JsonObject> Filter(List<JsonObject> rows, string condition)
    {
        if (condition.Contains("clinicalStatus") && condition.Contains("'active'"))
        {
            List<JsonObject> active = new List<JsonObject>();
            foreach (JsonObject row in rows)
            {
                if (FirstCode(row["clinicalStatus"]) == "active")
                {
                    active.Add(row);
                }
            }
            return active;
        }
        if (condition.Contains("status") && condition.Contains("'final'"))
        {
            return OnlyFinal(rows);
        }
        throw new CqlNotSupportedException("where condition not supported by the mock app: " + Shorten(condition));
    }

    /// <summary>The "return" expressions the libraries use: a code, an onset date, or a value.</summary>
    private static object? ReturnValue(JsonObject row, string expression)
    {
        if (expression.Contains("onset"))
        {
            string? onset = Json.Text(row, "onsetDateTime") ?? Json.Text(row["onsetPeriod"], "start");
            return ShortDate(onset);
        }
        if (expression.Contains(".code"))
        {
            return FirstCode(row["code"]);
        }
        if (expression.Contains("value"))
        {
            return NumberOf(row);
        }
        throw new CqlNotSupportedException("return expression not supported by the mock app: " + Shorten(expression));
    }

    /// <summary>First / Last / Min / Max of a list of values or resources.</summary>
    private static CqlResult PickOne(string function, CqlResult list)
    {
        if (list.Values == null)
        {
            List<JsonObject> resources = list.AsResourceList();
            if (resources.Count == 0)
            {
                return CqlResult.Empty();
            }
            if (function == "First")
            {
                return CqlResult.OfResource(resources[0]);
            }
            if (function == "Last")
            {
                return CqlResult.OfResource(resources[resources.Count - 1]);
            }
            throw new CqlNotSupportedException(function + " of resources is not supported.");
        }

        if (list.Values.Count == 0)
        {
            return CqlResult.Empty();
        }
        if (function == "First")
        {
            return CqlResult.Of(list.Values[0]);
        }
        if (function == "Last")
        {
            return CqlResult.Of(list.Values[list.Values.Count - 1]);
        }
        object best = list.Values[0];
        foreach (object value in list.Values)
        {
            int compared = Compare(value, best);
            if ((function == "Min" && compared < 0) || (function == "Max" && compared > 0))
            {
                best = value;
            }
        }
        return CqlResult.Of(best);
    }

    // ================================================================== resource helpers

    /// <summary>Observations whose status is final, amended or corrected.</summary>
    private static List<JsonObject> OnlyFinal(List<JsonObject> rows)
    {
        List<JsonObject> result = new List<JsonObject>();
        foreach (JsonObject row in rows)
        {
            string? status = Json.Text(row, "status");
            if (status != null && Array.IndexOf(FinalStatuses, status) >= 0)
            {
                result.Add(row);
            }
        }
        return result;
    }

    /// <summary>The observation with the latest effective date, or null.</summary>
    private static JsonObject? LatestOf(List<JsonObject> rows)
    {
        JsonObject? latest = null;
        string latestDate = string.Empty;
        foreach (JsonObject row in rows)
        {
            string date = EffectiveOf(row) ?? string.Empty;
            if (latest == null || string.CompareOrdinal(date, latestDate) > 0)
            {
                latest = row;
                latestDate = date;
            }
        }
        return latest;
    }

    /// <summary>effectiveDateTime, effectivePeriod.start or issued.</summary>
    private static string? EffectiveOf(JsonObject row)
    {
        return Json.Text(row, "effectiveDateTime") ?? Json.Text(row["effectivePeriod"], "start") ?? Json.Text(row, "issued");
    }

    /// <summary>valueQuantity.value (or valueInteger / valueDecimal) of an observation; null when none.</summary>
    private static decimal? NumberOf(JsonObject? observation)
    {
        if (observation == null)
        {
            return null;
        }
        decimal? quantity = Json.Number(observation["valueQuantity"], "value");
        if (quantity.HasValue)
        {
            return quantity;
        }
        decimal? integer = Json.Number(observation, "valueInteger");
        if (integer.HasValue)
        {
            return integer;
        }
        return Json.Number(observation, "valueDecimal");
    }

    /// <summary>The date part of the observation's effective time; null when none.</summary>
    private static string? DateOf(JsonObject? observation)
    {
        if (observation == null)
        {
            return null;
        }
        return ShortDate(EffectiveOf(observation));
    }

    /// <summary>"2026-09-22T07:00:00Z" -> "2026-09-22".</summary>
    private static string? ShortDate(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return null;
        }
        return value.Length >= 10 ? value.Substring(0, 10) : value;
    }

    /// <summary>True when a CodeableConcept has a coding with this system and code.</summary>
    private static bool HasCoding(JsonNode? concept, string system, string code)
    {
        foreach (JsonNode? coding in Json.Array(concept, "coding"))
        {
            if (Json.Text(coding, "code") == code && (Json.Text(coding, "system") == system || Json.Text(coding, "system") == null))
            {
                return true;
            }
        }
        return false;
    }

    /// <summary>The code of the first coding of a CodeableConcept, or null.</summary>
    private static string? FirstCode(JsonNode? concept)
    {
        JsonArray codings = Json.Array(concept, "coding");
        if (codings.Count == 0)
        {
            return null;
        }
        return Json.Text(codings[0], "code");
    }

    /// <summary>Adds resources not yet in the list (same resourceType and id).</summary>
    private static void AddDistinct(List<JsonObject> target, List<JsonObject> source)
    {
        foreach (JsonObject resource in source)
        {
            bool found = false;
            foreach (JsonObject existing in target)
            {
                if (Json.Text(existing, "id") == Json.Text(resource, "id")
                    && Json.Text(existing, "resourceType") == Json.Text(resource, "resourceType"))
                {
                    found = true;
                    break;
                }
            }
            if (!found)
            {
                target.Add(resource);
            }
        }
    }

    /// <summary>Compares two plain values (numbers as numbers, everything else as text).</summary>
    private static int Compare(object a, object b)
    {
        if (a is decimal && b is decimal)
        {
            return ((decimal)a).CompareTo((decimal)b);
        }
        return string.CompareOrdinal(Convert.ToString(a, CultureInfo.InvariantCulture), Convert.ToString(b, CultureInfo.InvariantCulture));
    }

    // ================================================================== text helpers

    /// <summary>"((x))" -> "x".</summary>
    private static string StripOuterParens(string e)
    {
        string result = e;
        while (result.StartsWith('(') && FindClose(result, 0) == result.Length - 1)
        {
            result = result.Substring(1, result.Length - 2).Trim();
        }
        return result;
    }

    /// <summary>Index of the bracket that closes the one at openIndex ("(" or "["), skipping quoted text; -1 when none.</summary>
    private static int FindClose(string e, int openIndex)
    {
        int depth = 0;
        char quote = '\0';
        for (int i = openIndex; i < e.Length; i++)
        {
            char c = e[i];
            if (quote != '\0')
            {
                if (c == quote)
                {
                    quote = '\0';
                }
                continue;
            }
            if (c == '"' || c == '\'')
            {
                quote = c;
            }
            else if (c == '(' || c == '[')
            {
                depth++;
            }
            else if (c == ')' || c == ']')
            {
                depth--;
                if (depth == 0)
                {
                    return i;
                }
            }
        }
        return -1;
    }

    /// <summary>Index of a keyword outside brackets and quotes; -1 when none.</summary>
    private static int IndexOfTopLevel(string e, string keyword)
    {
        int depth = 0;
        char quote = '\0';
        for (int i = 0; i < e.Length; i++)
        {
            char c = e[i];
            if (quote != '\0')
            {
                if (c == quote)
                {
                    quote = '\0';
                }
                continue;
            }
            if (c == '"' || c == '\'')
            {
                quote = c;
            }
            else if (c == '(' || c == '[')
            {
                depth++;
            }
            else if (c == ')' || c == ']')
            {
                depth--;
            }
            else if (depth == 0 && string.CompareOrdinal(e, i, keyword, 0, keyword.Length) == 0)
            {
                return i;
            }
        }
        return -1;
    }

    /// <summary>Splits on a keyword outside brackets and quotes.</summary>
    private static List<string> SplitTopLevel(string e, string keyword)
    {
        List<string> parts = new List<string>();
        string rest = e;
        int at = IndexOfTopLevel(rest, keyword);
        while (at >= 0)
        {
            parts.Add(rest.Substring(0, at));
            rest = rest.Substring(at + keyword.Length);
            at = IndexOfTopLevel(rest, keyword);
        }
        parts.Add(rest);
        return parts;
    }

    /// <summary>First 120 characters, for messages.</summary>
    private static string Shorten(string text)
    {
        if (text.Length <= 120)
        {
            return text;
        }
        return text.Substring(0, 120) + "...";
    }
}
