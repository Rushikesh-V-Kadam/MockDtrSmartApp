using System.Text.Json;
using MockDtrSmartApp.Models;

namespace MockDtrSmartApp.Services;

/// <summary>
/// Keeps the SMART launches of one browser in its ASP.NET session (server memory, the browser only gets the session
/// cookie). Several launches can run at once in separate tabs: each has its own id ("s" in the URL).
///   "smart:{id}"     the SmartSession as JSON
///   "state:{state}"  launch id waiting for its authorize callback
/// </summary>
public class SmartSessionStore
{
    private const string SessionPrefix = "smart:";
    private const string StatePrefix = "state:";

    /// <summary>Saves (insert or replace) a launch.</summary>
    public void Save(HttpContext context, SmartSession session)
    {
        context.Session.SetString(SessionPrefix + session.Id, JsonSerializer.Serialize(session));
    }

    /// <summary>A launch of this browser by its id, or null.</summary>
    public SmartSession? Get(HttpContext context, string? id)
    {
        if (string.IsNullOrEmpty(id))
        {
            return null;
        }
        string? json = context.Session.GetString(SessionPrefix + id);
        if (string.IsNullOrEmpty(json))
        {
            return null;
        }
        return JsonSerializer.Deserialize<SmartSession>(json);
    }

    /// <summary>Remembers which launch is waiting for this state value.</summary>
    public void SaveState(HttpContext context, string state, string sessionId)
    {
        context.Session.SetString(StatePrefix + state, sessionId);
    }

    /// <summary>The launch waiting for this state value, and forgets the state (it works once). Null when unknown.</summary>
    public SmartSession? TakeByState(HttpContext context, string? state)
    {
        if (string.IsNullOrEmpty(state))
        {
            return null;
        }
        string? sessionId = context.Session.GetString(StatePrefix + state);
        if (string.IsNullOrEmpty(sessionId))
        {
            return null;
        }
        context.Session.Remove(StatePrefix + state);
        return Get(context, sessionId);
    }
}
