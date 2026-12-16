using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace Nop.Plugin.Misc.Klaviyo.Services;

/// <summary>
/// Builds Klaviyo JSON:API request bodies. Pure functions with no nopCommerce dependencies, so they can be unit tested.
/// </summary>
public static partial class KlaviyoPayloads
{
    #region Profiles

    /// <summary>
    /// Builds the "attributes" object of a profile; empty values are left out so they don't clear data in Klaviyo
    /// </summary>
    public static Dictionary<string, object> ProfileAttributes(KlaviyoProfile profile, string defaultPhoneCountryCode)
    {
        ArgumentNullException.ThrowIfNull(profile);

        var attributes = new Dictionary<string, object>();
        AddIfPresent(attributes, "email", profile.Email?.Trim());
        AddIfPresent(attributes, "phone_number", NormalizePhone(profile.Phone, defaultPhoneCountryCode));
        AddIfPresent(attributes, "first_name", profile.FirstName?.Trim());
        AddIfPresent(attributes, "last_name", profile.LastName?.Trim());
        AddIfPresent(attributes, "organization", profile.Company?.Trim());
        AddIfPresent(attributes, "locale", profile.Locale);

        var location = new Dictionary<string, object>();
        AddIfPresent(location, "address1", profile.Address1?.Trim());
        AddIfPresent(location, "city", profile.City?.Trim());
        AddIfPresent(location, "zip", profile.ZipPostalCode?.Trim());
        AddIfPresent(location, "country", profile.Country?.Trim());
        if (location.Count > 0)
            attributes["location"] = location;

        if (profile.Properties?.Count > 0)
            attributes["properties"] = profile.Properties;

        return attributes;
    }

    /// <summary>
    /// Builds the body of POST /api/profile-import (create or update one profile)
    /// </summary>
    public static object ProfileUpsert(KlaviyoProfile profile, string defaultPhoneCountryCode)
    {
        return new { data = new { type = "profile", attributes = ProfileAttributes(profile, defaultPhoneCountryCode) } };
    }

    /// <summary>
    /// Builds the body of POST /api/profile-bulk-import-jobs (up to 10,000 profiles)
    /// </summary>
    public static object BulkProfileImport(IEnumerable<KlaviyoProfile> profiles, string defaultPhoneCountryCode)
    {
        var data = profiles
            .Select(profile => new { type = "profile", attributes = ProfileAttributes(profile, defaultPhoneCountryCode) })
            .ToList();

        return new
        {
            data = new
            {
                type = "profile-bulk-import-job",
                attributes = new { profiles = new { data } }
            }
        };
    }

    #endregion

    #region Subscriptions

    /// <summary>
    /// Builds the body of POST /api/profile-subscription-bulk-create-jobs to subscribe emails to a list.
    /// With <paramref name="historicalImport"/> the original consent time is sent and the list's double opt-in is skipped;
    /// Klaviyo requires that time to be in the past.
    /// </summary>
    public static object Subscribe(IEnumerable<(string email, DateTime? consentedAtUtc)> subscribers, string listId, bool historicalImport)
    {
        var profiles = subscribers.Select(subscriber =>
        {
            var marketing = new Dictionary<string, object> { ["consent"] = "SUBSCRIBED" };
            if (historicalImport && subscriber.consentedAtUtc.HasValue)
                marketing["consented_at"] = FormatTime(subscriber.consentedAtUtc.Value);

            return new
            {
                type = "profile",
                attributes = new
                {
                    email = subscriber.email.Trim(),
                    subscriptions = new { email = new { marketing } }
                }
            };
        }).ToList();

        var attributes = new Dictionary<string, object>
        {
            ["custom_source"] = KlaviyoDefaults.ConsentSource,
            ["profiles"] = new { data = profiles }
        };
        if (historicalImport)
            attributes["historical_import"] = true;

        return new
        {
            data = new
            {
                type = "profile-subscription-bulk-create-job",
                attributes,
                relationships = new { list = new { data = new { type = "list", id = listId } } }
            }
        };
    }

    /// <summary>
    /// Builds the body of POST /api/profile-subscription-bulk-delete-jobs to unsubscribe emails from email marketing
    /// </summary>
    public static object Unsubscribe(IEnumerable<string> emails, string listId)
    {
        var profiles = emails.Select(email => new
        {
            type = "profile",
            attributes = new
            {
                email = email.Trim(),
                subscriptions = new { email = new { marketing = new { consent = "UNSUBSCRIBED" } } }
            }
        }).ToList();

        return new
        {
            data = new
            {
                type = "profile-subscription-bulk-delete-job",
                attributes = new { profiles = new { data = profiles } },
                relationships = new { list = new { data = new { type = "list", id = listId } } }
            }
        };
    }

    #endregion

    #region Events

    /// <summary>
    /// Builds the body of POST /api/events
    /// </summary>
    /// <param name="metric">Metric name, e.g. "Placed Order"</param>
    /// <param name="profile">Profile the event belongs to; needs an email</param>
    /// <param name="properties">Event properties; keep filterable values top-level</param>
    /// <param name="value">Monetary value of the event</param>
    /// <param name="currency">ISO 4217 code of <paramref name="value"/></param>
    /// <param name="uniqueId">Deduplication key: Klaviyo keeps only the first event per profile, metric and unique id</param>
    /// <param name="timeUtc">When the event happened</param>
    /// <param name="defaultPhoneCountryCode">Country calling code for local phone numbers</param>
    public static object Event(string metric, KlaviyoProfile profile, IDictionary<string, object> properties,
        decimal? value, string currency, string uniqueId, DateTime? timeUtc, string defaultPhoneCountryCode)
    {
        ArgumentException.ThrowIfNullOrEmpty(metric);

        var attributes = new Dictionary<string, object>
        {
            ["properties"] = properties ?? new Dictionary<string, object>(),
            ["metric"] = new { data = new { type = "metric", attributes = new { name = metric } } },
            ["profile"] = new { data = new { type = "profile", attributes = ProfileAttributes(profile, defaultPhoneCountryCode) } }
        };

        if (value.HasValue)
        {
            attributes["value"] = Math.Round(value.Value, 2);
            AddIfPresent(attributes, "value_currency", currency);
        }

        AddIfPresent(attributes, "unique_id", uniqueId);

        if (timeUtc.HasValue)
            attributes["time"] = FormatTime(timeUtc.Value);

        return new { data = new { type = "event", attributes } };
    }

    #endregion

    #region Helpers

    /// <summary>
    /// Formats a UTC time as ISO 8601 with offset, as Klaviyo expects
    /// </summary>
    public static string FormatTime(DateTime utc)
    {
        return DateTime.SpecifyKind(utc, DateTimeKind.Utc).ToString("yyyy-MM-ddTHH:mm:ss+00:00", CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// Converts a phone number to E.164, or returns null when it can't be done reliably.
    /// Klaviyo rejects the whole request for an invalid phone number, so it is better to leave it out.
    /// </summary>
    /// <param name="phone">Phone number as the customer typed it</param>
    /// <param name="defaultCountryCode">Calling code (digits) for numbers written in local form, e.g. 064...</param>
    public static string NormalizePhone(string phone, string defaultCountryCode)
    {
        if (string.IsNullOrWhiteSpace(phone))
            return null;

        var trimmed = phone.Trim();
        var digits = NonDigits().Replace(trimmed, string.Empty);
        if (digits.Length == 0)
            return null;

        string e164;
        if (trimmed.StartsWith('+'))
            e164 = "+" + digits;
        else if (digits.StartsWith("00"))
            e164 = "+" + digits[2..];
        else if (digits.StartsWith('0') && !string.IsNullOrEmpty(defaultCountryCode))
            e164 = "+" + NonDigits().Replace(defaultCountryCode, string.Empty) + digits[1..];
        else
            return null;

        return E164().IsMatch(e164) ? e164 : null;
    }

    /// <summary>
    /// Checks whether a company is on the exclusion list. Matches whole names, ignoring case and surrounding spaces.
    /// </summary>
    /// <param name="company">Customer's company</param>
    /// <param name="excludedCompanies">Comma-separated company names</param>
    public static bool IsExcludedCompany(string company, string excludedCompanies)
    {
        if (string.IsNullOrWhiteSpace(company) || string.IsNullOrWhiteSpace(excludedCompanies))
            return false;

        return excludedCompanies
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Any(excluded => excluded.Equals(company.Trim(), StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// Gets a short stable hash of a string; used to detect changed profiles and carts
    /// </summary>
    public static string Hash(string value)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(value ?? string.Empty));

        return Convert.ToHexString(bytes, 0, 12);
    }

    /// <summary>
    /// Creates a signed cart recovery token for a customer. The signature stops people from opening other customers' carts by changing the id.
    /// </summary>
    public static string CreateCartToken(int customerId, string secret)
    {
        ArgumentException.ThrowIfNullOrEmpty(secret);

        return $"{customerId}-{Sign(customerId, secret)}";
    }

    /// <summary>
    /// Validates a cart recovery token and returns the customer id it was issued for
    /// </summary>
    public static bool TryReadCartToken(string token, string secret, out int customerId)
    {
        customerId = 0;
        if (string.IsNullOrEmpty(token) || string.IsNullOrEmpty(secret))
            return false;

        var separator = token.IndexOf('-');
        if (separator <= 0 || !int.TryParse(token[..separator], NumberStyles.None, CultureInfo.InvariantCulture, out var id) || id <= 0)
            return false;

        var expected = Encoding.ASCII.GetBytes(Sign(id, secret));
        var actual = Encoding.ASCII.GetBytes(token[(separator + 1)..]);
        if (!CryptographicOperations.FixedTimeEquals(expected, actual))
            return false;

        customerId = id;

        return true;
    }

    private static string Sign(int customerId, string secret)
    {
        var mac = HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), Encoding.UTF8.GetBytes($"cart:{customerId}"));

        return Convert.ToHexString(mac, 0, 16).ToLowerInvariant();
    }

    private static void AddIfPresent(IDictionary<string, object> target, string key, string value)
    {
        if (!string.IsNullOrWhiteSpace(value))
            target[key] = value;
    }

    [GeneratedRegex(@"\D")]
    private static partial Regex NonDigits();

    [GeneratedRegex(@"^\+[1-9]\d{7,14}$")]
    private static partial Regex E164();

    #endregion
}

/// <summary>
/// Profile fields sent to Klaviyo
/// </summary>
public record KlaviyoProfile
{
    public string Email { get; init; }
    public string Phone { get; init; }
    public string FirstName { get; init; }
    public string LastName { get; init; }
    public string Company { get; init; }
    public string Locale { get; init; }
    public string Address1 { get; init; }
    public string City { get; init; }
    public string ZipPostalCode { get; init; }
    public string Country { get; init; }
    public IDictionary<string, object> Properties { get; init; }
}
