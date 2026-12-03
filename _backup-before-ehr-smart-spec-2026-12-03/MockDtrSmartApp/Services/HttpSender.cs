using Microsoft.Extensions.Options;
using MockDtrSmartApp.Configuration;
using MockDtrSmartApp.Helpers;

namespace MockDtrSmartApp.Services;

/// <summary>Status code and body of one HTTP call.</summary>
public class HttpAnswer
{
    /// <summary>HTTP status code.</summary>
    public int Status { get; set; }

    /// <summary>Response body as text ("" when empty).</summary>
    public string Body { get; set; } = string.Empty;

    /// <summary>True for 2xx.</summary>
    public bool IsSuccess()
    {
        return Status >= 200 && Status < 300;
    }
}

/// <summary>
/// Sends one HTTP call with the configured timeout. Network problems and timeouts become a LaunchException for the
/// given step; HTTP error statuses are returned to the caller, which decides.
/// </summary>
public class HttpSender
{
    private readonly IHttpClientFactory _httpFactory;
    private readonly SmartAppSettings _settings;

    /// <summary>Created by dependency injection.</summary>
    public HttpSender(IHttpClientFactory httpFactory, IOptions<SmartAppSettings> settings)
    {
        _httpFactory = httpFactory;
        _settings = settings.Value;
    }

    /// <summary>Sends the request (and disposes it).</summary>
    public async Task<HttpAnswer> SendAsync(HttpRequestMessage request, string step, CancellationToken ct)
    {
        string target = request.Method.Method + " " + request.RequestUri;
        using (request)
        using (CancellationTokenSource timeout = CancellationTokenSource.CreateLinkedTokenSource(ct))
        {
            timeout.CancelAfter(TimeSpan.FromSeconds(Math.Max(1, _settings.TimeoutSeconds)));
            try
            {
                HttpClient http = _httpFactory.CreateClient();
                using (HttpResponseMessage response = await http.SendAsync(request, timeout.Token))
                {
                    HttpAnswer answer = new HttpAnswer();
                    answer.Status = (int)response.StatusCode;
                    answer.Body = await response.Content.ReadAsStringAsync(timeout.Token);
                    return answer;
                }
            }
            catch (OperationCanceledException ex)
            {
                if (ct.IsCancellationRequested)
                {
                    throw;   // the browser is gone
                }
                throw new LaunchException(step, target + " did not answer within " + _settings.TimeoutSeconds + " seconds.", null, ex);
            }
            catch (HttpRequestException ex)
            {
                throw new LaunchException(step, target + " failed: " + ex.Message, null, ex);
            }
        }
    }
}
