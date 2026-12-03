namespace MockDtrSmartApp.Configuration;

/// <summary>
/// The payer this DTR app belongs to (appsettings section "Payer").
/// </summary>
public class PayerSettings
{
    /// <summary>Name of the appsettings section.</summary>
    public const string SectionName = "Payer";

    /// <summary>
    /// FHIR base URL of the payer: $questionnaire-package is called at {FhirBaseUrl}/Questionnaire/$questionnaire-package.
    /// TODO: local test address of the mock payer.
    /// </summary>
    public string FhirBaseUrl { get; set; } = "http://localhost:5080/fhir";

    /// <summary>FhirBaseUrl without a trailing slash.</summary>
    public string GetBaseUrl()
    {
        return FhirBaseUrl.TrimEnd('/');
    }
}
