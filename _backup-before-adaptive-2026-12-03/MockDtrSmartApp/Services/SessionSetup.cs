using Microsoft.AspNetCore.Http;

namespace MockDtrSmartApp.Services;

/// <summary>Session cookie settings of the app.</summary>
public static class SessionSetup
{
    /// <summary>
    /// HttpOnly cookie, SameSite=Lax (the authorize callback is a top-level GET from the FHIR API, so the cookie is sent),
    /// 60 minutes idle time (the SMART token lives one hour).
    /// </summary>
    public static void Configure(SessionOptions options)
    {
        options.Cookie.Name = "MockDtrSmartApp.Session";
        options.Cookie.HttpOnly = true;
        options.Cookie.IsEssential = true;
        options.Cookie.SameSite = SameSiteMode.Lax;
        options.IdleTimeout = TimeSpan.FromMinutes(60);
    }
}
