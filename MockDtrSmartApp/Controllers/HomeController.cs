using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using MockDtrSmartApp.Configuration;

namespace MockDtrSmartApp.Controllers;

/// <summary>GET / : what this app is and how to open it (it must be launched from the EHR's DTR button).</summary>
public class HomeController : Controller
{
    private readonly SmartAppSettings _settings;
    private readonly PayerSettings _payer;

    /// <summary>Created by dependency injection.</summary>
    public HomeController(IOptions<SmartAppSettings> settings, IOptions<PayerSettings> payer)
    {
        _settings = settings.Value;
        _payer = payer.Value;
    }

    /// <summary>The start page.</summary>
    [HttpGet("/")]
    public IActionResult Index()
    {
        // This app's own addresses, as the browser reached it (scheme, host and virtual directory)
        string appBase = Request.Scheme + "://" + Request.Host + Request.PathBase;
        ViewData["LaunchUrl"] = appBase + "/launch";
        ViewData["ClientType"] = _settings.IsConfidential() ? "confidential (client secret, HTTP Basic)" : "public (PKCE S256, no secret)";
        ViewData["ClientId"] = _settings.ClientId;
        ViewData["RedirectUri"] = _settings.RedirectUri;
        ViewData["Scope"] = _settings.Scope;
        ViewData["Issuers"] = string.Join(", ", _settings.AllowedIssuers);
        ViewData["Payer"] = _payer.GetBaseUrl();
        return View();
    }
}
