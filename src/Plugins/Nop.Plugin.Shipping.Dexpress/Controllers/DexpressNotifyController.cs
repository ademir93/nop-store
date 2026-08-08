using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Nop.Plugin.Shipping.Dexpress.Domain;
using Nop.Plugin.Shipping.Dexpress.Services;
using Nop.Services.Logging;

namespace Nop.Plugin.Shipping.Dexpress.Controllers;

/// <summary>
/// Public, anonymous endpoint that receives real-time shipment status notifications from D Express.
/// Contract: store the event verbatim FIRST, then reply with the literal "OK" on a successful insert;
/// reply with the literal "ERROR" only when the request is malformed or the database is unavailable
/// (D Express pauses the service after 10 consecutive ERROR replies and re-sends unsent events on resume).
/// </summary>
public class DexpressNotifyController : Controller
{
    protected readonly IDexpressService _dexpressService;
    protected readonly ILogger _logger;

    public DexpressNotifyController(IDexpressService dexpressService, ILogger logger)
    {
        _dexpressService = dexpressService;
        _logger = logger;
    }

    /// <summary>
    /// Receives a single D Express status notification. Both verbs are accepted:
    ///   PUT  api/Notify?cc={cc}&amp;nID={nID}&amp;code={code}&amp;rID={rID}&amp;sID={sID}&amp;dt={dt}
    ///   POST api/Notify   (same fields via query string, form body, or a JSON body)
    /// The six fields bind automatically from the query string and form-urlencoded bodies; for a JSON
    /// body they are read from <see cref="ReadFieldsFromJsonBodyAsync"/>. Values are still stored raw.
    /// </summary>
    [HttpPut]
    [HttpPost]
    public virtual async Task<IActionResult> Notify(string cc, string nID, string code, string rID, string sID, string dt)
    {
        //POST callers may deliver the fields as a JSON body, which the simple parameters do not bind;
        //fall back to the raw JSON for any field still missing. This does NOT interpret the values.
        if (HasJsonBody())
        {
            var json = await ReadJsonBodyAsync();
            cc = FirstNonEmpty(cc, GetJsonField(json, "cc"));
            nID = FirstNonEmpty(nID, GetJsonField(json, "nID"));
            code = FirstNonEmpty(code, GetJsonField(json, "code"));
            rID = FirstNonEmpty(rID, GetJsonField(json, "rID"));
            sID = FirstNonEmpty(sID, GetJsonField(json, "sID"));
            dt = FirstNonEmpty(dt, GetJsonField(json, "dt"));
        }

        //structure check only - a status notification must at least carry a status code and a shipment
        //identifier. Anything else is accepted and stored raw; we do NOT interpret the values here.
        if (string.IsNullOrWhiteSpace(code) ||
            (string.IsNullOrWhiteSpace(sID) && string.IsNullOrWhiteSpace(cc) && string.IsNullOrWhiteSpace(rID)))
            return Content("ERROR", "text/plain");

        try
        {
            //insert verbatim FIRST; matching the event to the local shipment happens in a later step
            var notifyEvent = await _dexpressService.InsertNotifyEventAsync(new DexpressNotifyEvent
            {
                Cc = cc,
                NID = nID,
                Code = code,
                RID = rID,
                SID = sID,
                Dt = dt,
                CreatedOnUtc = DateTime.UtcNow,
                Processed = false
            });

            //emailing the customer must never affect the reply - D Express pauses after 10 consecutive ERRORs,
            //and the event is already safely stored, so a failure here is logged and swallowed
            try
            {
                await _dexpressService.ProcessNotifyEventAsync(notifyEvent);
            }
            catch (Exception ex)
            {
                try
                {
                    await _logger.ErrorAsync($"Dexpress Notify processing failed (nID={nID}): {ex.Message}", ex);
                }
                catch
                {
                    //the reply contract outranks the log: letting a failing logger escape would turn an
                    //already-stored event into an "ERROR" reply and make D Express re-send it
                }
            }

            return Content("OK", "text/plain");
        }
        catch (Exception ex)
        {
            //database unavailable / insert failed -> reply "ERROR" so D Express re-sends the event later
            await _logger.ErrorAsync($"Dexpress Notify insert failed (nID={nID}, sID={sID}, code={code}): {ex.Message}", ex);
            return Content("ERROR", "text/plain");
        }
    }

    /// <summary>
    /// True when the request carries a non-empty body whose content type looks like JSON
    /// (covers both "application/json" and "text/json").
    /// </summary>
    protected virtual bool HasJsonBody()
    {
        return Request.ContentLength is > 0
            && (Request.ContentType?.Contains("json", StringComparison.OrdinalIgnoreCase) ?? false);
    }

    /// <summary>
    /// Parses the request body as a JSON object, returning null if the body is empty or not valid JSON.
    /// Never throws - a malformed body simply yields null and the request is treated as having no body fields.
    /// </summary>
    protected virtual async Task<JsonElement?> ReadJsonBodyAsync()
    {
        try
        {
            using var doc = await JsonDocument.ParseAsync(Request.Body);
            return doc.RootElement.ValueKind == JsonValueKind.Object ? doc.RootElement.Clone() : null;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// Reads a single named field from a parsed JSON object (case-insensitive), as a raw string.
    /// </summary>
    protected static string GetJsonField(JsonElement? json, string name)
    {
        if (json is not { ValueKind: JsonValueKind.Object } element)
            return null;

        foreach (var property in element.EnumerateObject())
        {
            if (!string.Equals(property.Name, name, StringComparison.OrdinalIgnoreCase))
                continue;

            return property.Value.ValueKind == JsonValueKind.String
                ? property.Value.GetString()
                : property.Value.ToString();
        }

        return null;
    }

    /// <summary>
    /// Returns the first of the two values that is not null/whitespace (the bound value wins over the body).
    /// </summary>
    protected static string FirstNonEmpty(string primary, string fallback)
    {
        return string.IsNullOrWhiteSpace(primary) ? fallback : primary;
    }
}
