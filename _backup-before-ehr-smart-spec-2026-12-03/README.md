# Mock payer DTR SMART app (test only)

Stands in for a payer's own Da Vinci DTR app, so the SMART App Launch of the FHIR API can be tested end to end
(the same way `DaVinci.PriorAuth.Api` stands in for a payer). ASP.NET Core 8, no NuGet packages.

```
http://localhost:5300           start page (what the app is, its registration)
http://localhost:5300/launch    SMART launch URL   (?iss=...&launch=...)
http://localhost:5300/callback  SMART redirect URI
```

## What it does

| Step | Where | What |
|---|---|---|
| 1. Launch | `GET /launch?iss&launch` (`LaunchController`) | Checks `iss` is trusted (`SmartApp:AllowedIssuers`), reads `{iss}/.well-known/smart-configuration`, creates `state` and a PKCE pair, 302 to `authorize` with `client_id`, `redirect_uri`, `launch`, `scope`, `state`, `aud`, `code_challenge` (S256). |
| 2. Callback | `GET /callback?code&state` | Checks `state` belongs to this browser, posts `code` + `code_verifier` to `token`, keeps the token and launch context (`patient`, `encounter`, `fhirUser`, `fhirContext`, `appContext`) in the server-side session. |
| 3. Form | `GET /form?s&q` (`FormController`) | Reads the patient, the orders and the Coverage of `fhirContext` with the Bearer token; calls the mock payer's `$questionnaire-package` with them plus `appContext` (`questionnaire`, `coverage-assertion-id`); shows one tab per Questionnaire, pre-filled. |
| 4. Save | `POST /form/save` | Builds the DTR QuestionnaireResponse (subject, author = fhirUser, `qr-context` = orders + Coverage, `information-origin` per answer) and saves it with `PUT {iss}/QuestionnaireResponse/{id}` and the token. "Save draft" = `in-progress`, "Complete and save" = `completed` (required questions checked). Saving again updates the same id. |

**Pre-fill.** Items with an `sdc-questionnaire-initialExpression` (`text/cql`) are evaluated by `Services/Prefill/SimpleCqlEvaluator.cs`
against the chart (FHIR searches with the token). It is **not a CQL engine**: it understands the patterns the mock
payer's libraries use (`[Observation: "code"]`, `[Condition: "code"]`, `union`, `where ... 'active'`, `"Latest"`,
`"NumberOf"`, `"DateOf"`, `First` / `Min` ... `return`). An expression it does not understand is shown as
"Not pre-filled: ..." and the user answers it. Items without CQL get the Questionnaire's `initial` value ("Payer default").

**Not supported** (mock app): adaptive questionnaires (`$next-question`), `answerValueSet` expansion, enableWhen
operators other than `=`, `!=`, `exists`, and a real CQL engine.

## Registration at the FHIR API

| Setting | Value |
|---|---|
| `client_id` | `mock-payer-dtr-app` (the mock EHR adds this `PA_SMART_CLIENT` row the first time; payer 1001) |
| Redirect URI | `http://localhost:5300/callback` |
| Launch URL | `http://localhost:5300/launch`: on the mock payer's CRD card (`PayerOptions.DtrAppLaunchUrl`), or set `PA_PAYER.DTR_APP_LAUNCH_URL` |
| Client type | public (no secret; PKCE S256) |

## Running the flow

1. Start the mock EHR (5090), the FHIR API (5100), the mock payer (5080), the Payer Gateway (5200) and this app (5300).
2. Optional: make the EHR treat payer 1001 as a SMART-app payer, so the order-sign message says the link opens the
   payer's app: mock EHR Swagger, `PUT api/prior-auth-data/payers/1001` with `"dtrMode": "SmartApp"` and
   `"dtrAppLaunchUrl": "http://localhost:5300/launch"` (the other columns as in `GET payers/1001`). Without it the link
   still works; it then opens the URL on the payer's card (also this app).
3. Order-sign an order that needs documentation (e.g. in-center hemodialysis, CPT 90935). The response has a message with
   a link `http://localhost:5200/dtr/launch/{linkId}`.
4. Open that link in a browser. The gateway creates the launch at the FHIR API and redirects here; the authorize step
   sends you straight back (no login page: the EHR session is the authorization), and the form opens pre-filled.
5. Complete and save. The form is at `GET http://localhost:5100/fhir/r4/QuestionnaireResponse/{id}` (with the
   `X-Api-Key`), in the gateway's `GET /dtr/saved-forms`, and is attached by PAS.

## Settings (`appsettings.json`)

| Key | Meaning |
|---|---|
| `SmartApp:ClientId`, `SmartApp:RedirectUri`, `SmartApp:Scope` | Registration at the FHIR API and the scopes asked for |
| `SmartApp:AllowedIssuers` | FHIR servers (`iss`) the app accepts a launch from |
| `SmartApp:TimeoutSeconds` | Timeout of each outgoing call |
| `Payer:FhirBaseUrl` | The mock payer's FHIR base (`$questionnaire-package`) |
