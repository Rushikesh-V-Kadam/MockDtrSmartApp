using System.Text;
using System.Text.RegularExpressions;

namespace MockDtrSmartApp.Services.Prefill;

/// <summary>One CQL code declaration: code "Name": 'code' from "System".</summary>
public class CqlCode
{
    /// <summary>Code system URL, e.g. http://loinc.org.</summary>
    public string System { get; set; } = string.Empty;

    /// <summary>The code, e.g. 33914-3.</summary>
    public string Code { get; set; } = string.Empty;
}

/// <summary>
/// The parts of a CQL library this mock app reads: code systems, codes and the "define" statements (name -> body).
/// It is NOT a CQL compiler: SimpleCqlEvaluator understands only the patterns the payer's pre-population libraries use.
/// </summary>
public class CqlLibrary
{
    /// <summary>Library name, e.g. DialysisPrepopulation.</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>codesystem "LOINC": 'http://loinc.org' -> LOINC -> URL.</summary>
    public Dictionary<string, string> CodeSystems { get; set; } = new Dictionary<string, string>();

    /// <summary>code "Hemoglobin": '718-7' from "LOINC" -> Hemoglobin -> code.</summary>
    public Dictionary<string, CqlCode> Codes { get; set; } = new Dictionary<string, CqlCode>();

    /// <summary>define "LatestEgfr": ... -> LatestEgfr -> body (one line, spaces collapsed). Functions are left out.</summary>
    public Dictionary<string, string> Defines { get; set; } = new Dictionary<string, string>();

    /// <summary>Reads a CQL text. fallbackName is used when the text has no "library" line.</summary>
    public static CqlLibrary Parse(string cql, string? fallbackName)
    {
        CqlLibrary library = new CqlLibrary();
        string text = RemoveComments(cql);

        Match header = Regex.Match(text, "library\\s+\"?(\\w+)\"?");
        library.Name = header.Success ? header.Groups[1].Value : (fallbackName ?? string.Empty);

        foreach (Match m in Regex.Matches(text, "codesystem\\s+\"([^\"]+)\"\\s*:\\s*'([^']+)'"))
        {
            library.CodeSystems[m.Groups[1].Value] = m.Groups[2].Value;
        }
        foreach (Match m in Regex.Matches(text, "(?<!\\w)code\\s+\"([^\"]+)\"\\s*:\\s*'([^']+)'\\s+from\\s+\"([^\"]+)\""))
        {
            CqlCode code = new CqlCode();
            code.Code = m.Groups[2].Value;
            string systemName = m.Groups[3].Value;
            string? systemUrl;
            code.System = library.CodeSystems.TryGetValue(systemName, out systemUrl) ? systemUrl : systemName;
            library.Codes[m.Groups[1].Value] = code;
        }

        // Each statement starts at a line beginning with "define"; it ends where the next statement starts
        string[] parts = Regex.Split(text, "\\n(?=\\s*(?:define|context)\\s)");
        foreach (string part in parts)
        {
            Match define = Regex.Match(part, "^\\s*define\\s+\"([^\"]+)\"\\s*:\\s*(.+)$", RegexOptions.Singleline);
            if (!define.Success)
            {
                continue;   // header, context, or "define function ..." (functions are known to the evaluator)
            }
            string body = Regex.Replace(define.Groups[2].Value, "\\s+", " ").Trim();
            library.Defines[define.Groups[1].Value] = body;
        }
        return library;
    }

    /// <summary>Removes // line comments and /* */ block comments (but not // inside 'text', e.g. 'http://loinc.org').</summary>
    private static string RemoveComments(string cql)
    {
        StringBuilder result = new StringBuilder();
        bool inText = false;
        int i = 0;
        while (i < cql.Length)
        {
            char c = cql[i];
            if (c == '\'')
            {
                inText = !inText;
                result.Append(c);
                i++;
                continue;
            }
            if (!inText && c == '/' && i + 1 < cql.Length && cql[i + 1] == '/')
            {
                while (i < cql.Length && cql[i] != '\n')
                {
                    i++;
                }
                continue;
            }
            if (!inText && c == '/' && i + 1 < cql.Length && cql[i + 1] == '*')
            {
                int end = cql.IndexOf("*/", i + 2, StringComparison.Ordinal);
                i = end < 0 ? cql.Length : end + 2;
                continue;
            }
            result.Append(c);
            i++;
        }
        return result.ToString();
    }
}
