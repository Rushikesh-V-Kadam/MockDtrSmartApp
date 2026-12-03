# Mock payer DTR SMART app (test only)

Stands in for a payer's own Da Vinci DTR SMART app, so the DTR SMART App Launch built by the EHR team (A1, S1-S4 in
`PayerGatewayWebAPI - DTR SMART Launch API Specification.docx`) can be tested end to end, locally and in the client's
test environment. ASP.NET Core 8, no NuGet packages.

```
{app}/           start page (what the app is, its registration)
{app}/launch     SMART launch URL   (?iss=...&launch=...)   -> payer CRD card link.url, A1 AppUrl
{app}/callback   SMART redirect URI                          -> PA_SMART_CLIENT.REDIRECT_URIS_JSON
```

Local: `{app}` = `http://localhost:5300`. Deployed: the app's public https address (it also works under an IIS
virtual directory, e.g. `https://server/MockDtrSmartApp`).

## What it does

| Step | Where | What |
|---|---|---|
| 1. Launch | `GET /launch?iss&launch` (`LaunchController`) | Opened by the EHR (A1 `LaunchUrl`). Checks `iss` is trusted (`SmartApp:AllowedIssuers`), reads `{iss}/.well-known/smart-configuration` (FHIR API, which points to the EHR's S1 / S3), creates `state` and a PKCE pair, 302 to the EHR's authorize (S1) with `response_type`, `client_id`, `redirect_uri`, `launch`, `scope`, `state`, `aud` (= `iss`), `code_challenge` (S256). |
| 2. Callback | `GET /callback?code&state` (or `?error&error_description&state`) | Checks `state` belongs to this browser, posts `code` + `code_verifier` to the EHR's token endpoint (S3): `client_id` in the form (public app) or HTTP Basic (confidential app, `SmartApp:ClientSecret`). Keeps the token and the launch context (`patient`, `encounter`, `fhirContext`, `appContext`, and `fhirUser` from the `id_token`) in the server-side session. |
| 3. Form | `GET /form?s&q` (`FormController`) | Reads the patient, the orders and the Coverage of `fhirContext` with the Bearer token; calls the mock payer's `$questionnaire-package` with them plus `appContext` (`questionnaire`, `coverage-assertion-id`); shows one tab per Questionnaire, pre-filled. |
| 4. Save | `POST /form/save` | Builds the DTR QuestionnaireResponse (subject, author = fhirUser, `qr-context` = orders + Coverage, `information-origin` per answer) and saves it with `PUT {iss}/QuestionnaireResponse/{id}` and the token (stored in `PA_QUESTIONNAIRE_RESPONSE`). "Save draft" = `in-progress`, "Complete and save" = `completed` (required questions checked). Saving again updates the same id. |

The `id_token` is read without checking its signature (mock app only; a real payer app checks it with the EHR's
`jwks_uri`, S4). It is used only for the user shown on the page and the QuestionnaireResponse author.

**Pre-fill.** Items with an `sdc-questionnaire-initialExpression` (`text/cql`) are evaluated by `Services/Prefill/SimpleCqlEvaluator.cs`
against the chart (FHIR searches with the token). It is **not a CQL engine**: it understands the patterns the mock
payer's libraries use (`[Observation: "code"]`, `[Condition: "code"]`, `union`, `where ... 'active'`, `"Latest"`,
`"NumberOf"`, `"DateOf"`, `First` / `Min` ... `return`). An expression it does not understand is shown as
"Not pre-filled: ..." and the user answers it. Items without CQL get the Questionnaire's `initial` value ("Payer default").

**Adaptive questionnaires** (extension `sdc-questionnaire-questionnaireAdaptive`, e.g. home dialysis CPT 90945 / 90999):
the payer gives the questions one at a time (`Services/AdaptiveFormService.cs`). On opening, the app sends the payer
`POST {Payer:FhirBaseUrl}/Questionnaire/$next-question` with a QuestionnaireResponse that contains the Questionnaire
and gets the first question. **Next question** sends the answers so far and gets the next one (each new question is
pre-filled from the chart). The payer waits until the last required question is answered. **Complete and save** asks
the payer once more and saves only when it has no more questions (an earlier answer may open a new branch). The saved
QuestionnaireResponse contains the Questionnaire as asked (`contained`, id `adaptive-questionnaire`); its
`questionnaire` stays the adaptive Questionnaire's `url|version`, which the FHIR API stores as the form's questionnaire.

**Not supported** (mock app): `answerValueSet` expansion, enableWhen operators other than `=`, `!=`, `exists`, and a
real CQL engine.

## How the gateway brings this app's link

PayerGatewayWebAPI does not change DTR links. CRD `POST {gateway}/crd/order-sign` returns, for a decision with
`callDtr = true`, a message whose `link` (type `smart`, `url`, `appContext`) is the payer's card link unchanged. For the
mock payer, `url` is its setting `Payer.DtrAppLaunchUrl` (default `http://localhost:5300/launch`): set it to
`{app}/launch` in each environment. The EHR then calls A1 with that `url` and `appContext`.

## Registration at the EHR (PA_SMART_CLIENT)

The EHR team inserts this row (Specification, section 5). For the deployed app, replace the redirect URI with the app's
public address, the same value as `SmartApp:RedirectUri`.

```sql
INSERT INTO PA_SMART_CLIENT (CLIENT_ID, INSURANCE_PLAN_ID, CLIENT_NAME, CLIENT_TYPE, CLIENT_SECRET_HASH,
                             REDIRECT_URIS_JSON, ALLOWED_SCOPES, ENABLED)
VALUES ('payer1001-dtr-app', 1001, 'Mock payer DTR app (test)', 'public', NULL,
        '["https://{app}/callback"]', NULL, 1);
```

| Setting | Value |
|---|---|
| `client_id` | `payer1001-dtr-app` |
| Client type | public (no secret; PKCE S256). For a confidential row, put the secret in `SmartApp:ClientSecret`. |
| Redirect URI | `{app}/callback` |
| Launch URL | `{app}/launch`: the mock payer's CRD card `link.url` (`DtrAppLaunchUrl` of DaVinci.PriorAuth.Api) |
| Scopes asked | `launch openid fhirUser patient/Patient.rs patient/Coverage.rs patient/ServiceRequest.rs patient/MedicationRequest.rs patient/Observation.rs patient/Condition.rs patient/Procedure.rs patient/QuestionnaireResponse.cru` (all in the FHIR API's `ScopesSupported`) |

## Running the flow

1. Start the FHIR API, the mock payer (DaVinci.PriorAuth.Api), the Payer Gateway, the EHR (with A1 and S1-S4) and this app.
2. The FHIR API `SmartConfiguration` settings hold the EHR's S1, S3, S4 URLs and issuer (Specification, section 4).
3. The mock payer's CRD card link (`DtrAppLaunchUrl`) is `{app}/launch`.
4. Order-sign an order that needs documentation (e.g. CPT 90935). The decision has `callDtr = true` and a message with
   `link.type = "smart"`.
5. Click the DTR button in the EHR: A1 creates the launch and opens `{app}/launch?iss=...&launch=...` in a new window.
6. Sign in at the EHR's IdP if asked (S1 / S2); the app gets the token (S3) and the form opens pre-filled.
7. Complete and save. The form is in `PA_QUESTIONNAIRE_RESPONSE`; the EHR then sends PAS.

## Settings (`appsettings.json`) and deployment

The app is a normal ASP.NET Core 8 web app (IIS with the ASP.NET Core Hosting Bundle, or behind a reverse proxy).

| Key | Meaning / value when deployed |
|---|---|
| `SmartApp:ClientId`, `SmartApp:ClientSecret` | As in the PA_SMART_CLIENT row (secret only for a confidential row; empty = public) |
| `SmartApp:RedirectUri` | `https://{app}/callback`, the same value as in `PA_SMART_CLIENT.REDIRECT_URIS_JSON` |
| `SmartApp:Scope` | Scopes asked for at S1 |
| `SmartApp:AllowedIssuers` | The FHIR API base URL exactly as the EHR's A1 sends it as `iss` (its `FhirBaseUrl` setting) |
| `SmartApp:TimeoutSeconds` | Timeout of each outgoing call |
| `Payer:FhirBaseUrl` | The deployed mock payer's FHIR base (`.../fhir`, `$questionnaire-package`), reachable from this server |
| `Hosting:UseForwardedHeaders` | `true` only behind a proxy that ends HTTPS and sends `X-Forwarded-Proto`; `false` under IIS |

- Listening address: set by the host (IIS) or `ASPNETCORE_URLS`. `appsettings.json` has no `Urls`; local runs use
  `Properties/launchSettings.json` (port 5300).
- The CRD card `link.url` (A1 `AppUrl`) must be an absolute https URL (A1 accepts http only for localhost tests), so
  the deployed app needs https.
- This server must reach the FHIR API, the EHR's token endpoint (S3) and the mock payer.
