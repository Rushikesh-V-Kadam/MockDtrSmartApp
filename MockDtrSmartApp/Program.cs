// =====================================================================================================
// Mock payer SMART DTR app   -- TEST ONLY (local: http://localhost:5300)
//
// Plays the part of a payer's own DTR app (Da Vinci DTR 2.0.1, SMART App Launch 2.x EHR launch), following
// "PayerGatewayWebAPI - DTR SMART Launch API Specification":
//   1. CRD order-sign: the payer's card has a "smart" link (link.url = this app's /launch, link.appContext).
//   2. The clinician clicks the DTR button; the EHR's A1 (POST .../smart-launches) stores the launch and opens
//      {this app}/launch?iss={FHIR API base}&launch={LaunchID} in a new window.
//   3. This app: discovery at the FHIR API -> EHR S1 authorize (PKCE S256) -> EHR S3 token
//      (patient, encounter, fhirContext, appContext, id_token)                     Controllers/LaunchController
//   4. Reads the chart from the FHIR API with the token, gets the questionnaire from the payer
//      ($questionnaire-package), pre-fills it with the payer's CQL (simple patterns only) and saves the
//      QuestionnaireResponse to the FHIR API.                                     Controllers/FormController
//
// Registration at the EHR: PA_SMART_CLIENT row "payer1001-dtr-app", redirect URI {this app}/callback, public app.
// =====================================================================================================

using Microsoft.AspNetCore.HttpOverrides;
using MockDtrSmartApp.Configuration;
using MockDtrSmartApp.Services;

var builder = WebApplication.CreateBuilder(args);

builder.Services.Configure<SmartAppSettings>(builder.Configuration.GetSection(SmartAppSettings.SectionName));
builder.Services.Configure<PayerSettings>(builder.Configuration.GetSection(PayerSettings.SectionName));

// Session: the SMART launches of one browser (tokens stay on the server; the browser only gets the session cookie)
builder.Services.AddDistributedMemoryCache();
builder.Services.AddSession(SessionSetup.Configure);
builder.Services.AddMemoryCache();
builder.Services.AddHttpClient();

builder.Services.AddSingleton<SmartSessionStore>();
builder.Services.AddSingleton<HttpSender>();
builder.Services.AddSingleton<SmartAuthClient>();
builder.Services.AddSingleton<ProviderFhirClient>();
builder.Services.AddSingleton<PayerDtrClient>();
builder.Services.AddSingleton<PackageCache>();
builder.Services.AddSingleton<LaunchContextLoader>();
builder.Services.AddSingleton<FormBuilder>();
builder.Services.AddSingleton<AdaptiveFormService>();

builder.Services.AddControllersWithViews();

var app = builder.Build();

// Behind a reverse proxy that ends HTTPS: take the original scheme and client address from the X-Forwarded headers,
// so the session cookie and the links of the start page use https.
if (app.Configuration.GetValue<bool>("Hosting:UseForwardedHeaders"))
{
    ForwardedHeadersOptions forwarded = new ForwardedHeadersOptions();
    forwarded.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    // TODO: list the proxy addresses in KnownProxies / KnownNetworks for the environment; cleared here so any proxy is accepted.
    forwarded.KnownNetworks.Clear();
    forwarded.KnownProxies.Clear();
    app.UseForwardedHeaders(forwarded);
}

app.UseStaticFiles();
app.UseSession();
app.MapControllers();

app.Run();
