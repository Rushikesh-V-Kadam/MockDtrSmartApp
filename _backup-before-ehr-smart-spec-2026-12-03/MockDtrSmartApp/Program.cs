// =====================================================================================================
// Mock payer SMART DTR app  (http://localhost:5300)   -- TEST ONLY
//
// Plays the part of a payer's own DTR app (Da Vinci DTR 2.0.1) so the SMART App Launch of the FHIR API can be tested
// end to end:
//   1. Order-sign: the mock payer's CRD card has a "smart" link to http://localhost:5300/launch; the Payer Gateway keeps
//      the launch context and gives the EHR /dtr/launch/{linkId}.
//   2. The user opens that link: the gateway creates the launch at the FHIR API and redirects here with iss + launch.
//   3. This app: discovery -> authorize (PKCE S256) -> token (patient, fhirContext, appContext)   Controllers/LaunchController
//   4. Reads the chart with the token, gets the questionnaire from the mock payer ($questionnaire-package), pre-fills it
//      with the payer's CQL (simple patterns only), and saves the QuestionnaireResponse to the FHIR API. Controllers/FormController
//
// Registration at the FHIR API: client_id "mock-payer-dtr-app", redirect URI http://localhost:5300/callback
// (mock EHR table PA_SMART_CLIENT). No secrets: a public SMART client.
// =====================================================================================================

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

builder.Services.AddControllersWithViews();

var app = builder.Build();

app.UseStaticFiles();
app.UseSession();
app.MapControllers();

app.Run();
