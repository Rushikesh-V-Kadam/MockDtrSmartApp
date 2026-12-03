using Microsoft.Extensions.Caching.Memory;

namespace MockDtrSmartApp.Services;

/// <summary>
/// Keeps the payer's questionnaire package of each launch in server memory for an hour, so saving a form does not
/// call the payer again. Key = launch id.
/// </summary>
public class PackageCache
{
    private readonly IMemoryCache _cache;

    /// <summary>Created by dependency injection.</summary>
    public PackageCache(IMemoryCache cache)
    {
        _cache = cache;
    }

    /// <summary>The package of a launch, or null.</summary>
    public QuestionnairePackage? Get(string sessionId)
    {
        QuestionnairePackage? package;
        if (_cache.TryGetValue("package:" + sessionId, out package))
        {
            return package;
        }
        return null;
    }

    /// <summary>Stores the package of a launch.</summary>
    public void Set(string sessionId, QuestionnairePackage package)
    {
        _cache.Set("package:" + sessionId, package, TimeSpan.FromHours(1));
    }
}
