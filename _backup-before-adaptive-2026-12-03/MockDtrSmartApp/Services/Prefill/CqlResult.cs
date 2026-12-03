using System.Text.Json.Nodes;

namespace MockDtrSmartApp.Services.Prefill;

/// <summary>
/// The value of a CQL expression as SimpleCqlEvaluator knows it: a list of FHIR resources, one resource,
/// or a list of plain values (decimal, date text "yyyy-MM-dd", code text, bool). Empty = CQL null.
/// </summary>
public class CqlResult
{
    /// <summary>A list of resources (a retrieve, a union, a where query).</summary>
    public List<JsonObject>? Resources { get; set; }

    /// <summary>One resource (Latest, First of a resource list).</summary>
    public JsonObject? Resource { get; set; }

    /// <summary>Plain values (from "return", or one value from NumberOf / DateOf / First / Min).</summary>
    public List<object>? Values { get; set; }

    /// <summary>A result with nothing in it.</summary>
    public static CqlResult Empty()
    {
        return new CqlResult();
    }

    /// <summary>A result with one plain value (null value = empty).</summary>
    public static CqlResult Of(object? value)
    {
        CqlResult result = new CqlResult();
        if (value != null)
        {
            result.Values = new List<object>();
            result.Values.Add(value);
        }
        return result;
    }

    /// <summary>A result with a list of resources.</summary>
    public static CqlResult OfResources(List<JsonObject> resources)
    {
        CqlResult result = new CqlResult();
        result.Resources = resources;
        return result;
    }

    /// <summary>A result with one resource (null = empty).</summary>
    public static CqlResult OfResource(JsonObject? resource)
    {
        CqlResult result = new CqlResult();
        result.Resource = resource;
        return result;
    }

    /// <summary>The single plain value, or null.</summary>
    public object? SingleValue()
    {
        if (Values == null || Values.Count == 0)
        {
            return null;
        }
        return Values[0];
    }

    /// <summary>The resources as a list: Resources, or the one Resource, or an empty list.</summary>
    public List<JsonObject> AsResourceList()
    {
        if (Resources != null)
        {
            return Resources;
        }
        List<JsonObject> list = new List<JsonObject>();
        if (Resource != null)
        {
            list.Add(Resource);
        }
        return list;
    }
}

/// <summary>A CQL expression this mock app cannot evaluate; the field is then left empty with this message.</summary>
public class CqlNotSupportedException : Exception
{
    /// <summary>Creates the exception.</summary>
    public CqlNotSupportedException(string message) : base(message)
    {
    }
}
