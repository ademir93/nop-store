using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Http;
using Nop.Core;
using Nop.Core.Domain.Directory;
using Nop.Core.Domain.Orders;
using Nop.Core.Domain.Payments;
using Nop.Data;
using Nop.Plugin.Payments.Intesa.Domain;
using Nop.Plugin.Payments.Intesa.Models;
using Nop.Services.Common;
using Nop.Services.Configuration;
using Nop.Services.Directory;
using Nop.Services.Localization;
using Nop.Services.Logging;
using Nop.Services.Orders;
using Nop.Services.Security;

namespace Nop.Plugin.Payments.Intesa.Services;

/// <summary>
/// Represents the NestPay 3D Pay Hosting gateway service (request building, hashing, response validation)
/// </summary>
public class IntesaService : IIntesaService
{
    #region Fields

    protected readonly CurrencySettings _currencySettings;
    protected readonly IAddressService _addressService;
    protected readonly ICountryService _countryService;
    protected readonly ICurrencyService _currencyService;
    protected readonly IEncryptionService _encryptionService;
    protected readonly IGenericAttributeService _genericAttributeService;
    protected readonly IHttpContextAccessor _httpContextAccessor;
    protected readonly ILanguageService _languageService;
    protected readonly ILogger _logger;
    protected readonly IntesaMessageService _intesaMessageService;
    protected readonly IOrderProcessingService _orderProcessingService;
    protected readonly IOrderService _orderService;
    protected readonly IRepository<IntesaTransaction> _transactionRepository;
    protected readonly ISettingService _settingService;
    protected readonly IStateProvinceService _stateProvinceService;
    protected readonly IStoreContext _storeContext;
    protected readonly IWebHelper _webHelper;

    /// <summary>
    /// ISO 4217 alphabetic to numeric currency code map (NestPay requires the numeric code on the wire)
    /// </summary>
    protected static readonly IReadOnlyDictionary<string, string> _currencyCodes =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["RSD"] = "941",
            ["EUR"] = "978",
            ["USD"] = "840",
            ["TRY"] = "949",
            ["GBP"] = "826",
            ["CHF"] = "756",
            ["BAM"] = "977",
            ["MKD"] = "807",
            ["HUF"] = "348",
            ["RON"] = "946",
            ["BGN"] = "975",
            ["CZK"] = "203",
            ["PLN"] = "985",
            ["SEK"] = "752",
            ["NOK"] = "578",
            ["DKK"] = "208",
            ["CAD"] = "124",
            ["AUD"] = "036",
            ["JPY"] = "392"
        };

    /// <summary>
    /// ISO 4217 numeric to alphabetic reverse lookup, derived from <see cref="_currencyCodes"/> so
    /// the alpha table stays the single source of truth (declared after it: static initializers run
    /// in textual order)
    /// </summary>
    protected static readonly IReadOnlyDictionary<string, string> _numericCurrencyCodes =
        _currencyCodes.ToDictionary(pair => pair.Value, pair => pair.Key, StringComparer.Ordinal);

    /// <summary>
    /// mdStatus values for which the gateway proceeds with the payment (full 3D or half 3D)
    /// </summary>
    protected static readonly HashSet<string> _successfulMdStatuses = new() { "1", "2", "3", "4" };

    /// <summary>
    /// Alphabet used for the "rnd" nonce
    /// </summary>
    protected const string RndChars = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789";

    /// <summary>
    /// Field names excluded from the "ver3" RESPONSE hash (compared case-insensitively):
    /// the hash itself plus the fields NestPay documents as never participating
    /// </summary>
    private static readonly HashSet<string> _ver3ResponseExcludedFields =
        new(StringComparer.OrdinalIgnoreCase) { "hash", "encoding", "countdown", "nationalidno" };

    #endregion

    #region Ctor

    public IntesaService(CurrencySettings currencySettings,
        IAddressService addressService,
        ICountryService countryService,
        ICurrencyService currencyService,
        IEncryptionService encryptionService,
        IGenericAttributeService genericAttributeService,
        IHttpContextAccessor httpContextAccessor,
        ILanguageService languageService,
        ILogger logger,
        IntesaMessageService intesaMessageService,
        IOrderProcessingService orderProcessingService,
        IOrderService orderService,
        IRepository<IntesaTransaction> transactionRepository,
        ISettingService settingService,
        IStateProvinceService stateProvinceService,
        IStoreContext storeContext,
        IWebHelper webHelper)
    {
        _currencySettings = currencySettings;
        _addressService = addressService;
        _countryService = countryService;
        _currencyService = currencyService;
        _encryptionService = encryptionService;
        _genericAttributeService = genericAttributeService;
        _httpContextAccessor = httpContextAccessor;
        _languageService = languageService;
        _logger = logger;
        _intesaMessageService = intesaMessageService;
        _orderProcessingService = orderProcessingService;
        _orderService = orderService;
        _transactionRepository = transactionRepository;
        _settingService = settingService;
        _stateProvinceService = stateProvinceService;
        _storeContext = storeContext;
        _webHelper = webHelper;
    }

    #endregion

    #region Utilities

    /// <summary>
    /// Applies the NestPay hash escaping rule to a single value: backslash first, then pipe
    /// </summary>
    /// <param name="value">Raw value</param>
    /// <returns>Escaped value</returns>
    protected static string Escape(string value)
    {
        return (value ?? string.Empty).Replace("\\", "\\\\").Replace("|", "\\|");
    }

    /// <summary>
    /// Computes Base64(SHA512(utf8 bytes of plaintext))
    /// </summary>
    /// <param name="plaintext">The pipe-joined plaintext</param>
    /// <returns>Base64-encoded hash</returns>
    protected static string ComputeHash(string plaintext)
    {
        return Convert.ToBase64String(SHA512.HashData(Encoding.UTF8.GetBytes(plaintext)));
    }

    /// <summary>
    /// Generates a 20-character alphanumeric nonce using a cryptographic random source
    /// </summary>
    /// <returns>The nonce</returns>
    protected static string GenerateRnd()
    {
        return new string(RandomNumberGenerator.GetItems<char>(RndChars, 20));
    }

    /// <summary>
    /// Maps an ISO 4217 numeric currency code (the wire value, e.g. "941") to its alphabetic code
    /// (e.g. "RSD") through the plugin's single currency table; returns null when the code is not
    /// recognised, so callers can fall back to the raw wire value
    /// </summary>
    /// <param name="numericCode">The numeric currency code</param>
    /// <returns>The alphabetic code, or null when unrecognised</returns>
    public static string GetAlphaCurrencyCode(string numericCode)
    {
        return !string.IsNullOrWhiteSpace(numericCode) && _numericCurrencyCodes.TryGetValue(numericCode.Trim(), out var alphaCode)
            ? alphaCode
            : null;
    }

    /// <summary>
    /// Formats a monetary amount exactly the way it is sent to the gateway: invariant culture,
    /// dot decimal separator, two decimals, no grouping. This is the single shared code path used
    /// both when building the request and when reconciling the callback echo, so the two cannot
    /// drift (e.g. Math.Round banker's rounding vs. "0.00" away-from-zero formatting).
    /// </summary>
    /// <param name="value">The amount</param>
    /// <returns>The wire-format amount string</returns>
    protected static string FormatAmount(decimal value)
    {
        return value.ToString("0.00", CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// Returns every raw POSTed value for the given field name.
    /// IMPORTANT: ASP.NET Core's form accumulator merges keys case-insensitively (OrdinalIgnoreCase).
    /// We POST "hash" to the gateway and the gateway echoes ALL merchant input parameters back
    /// alongside the response "HASH", so both values land in ONE form entry (stored under whichever
    /// casing arrived first) whose StringValues holds both values. Key casing therefore cannot
    /// separate them: this helper deliberately returns ALL values of the (merged) case-insensitive
    /// entry, and disambiguation happens downstream - the response hash is found by testing every
    /// candidate against the locally computed digest, and other duplicated echoes are collapsed to
    /// their single distinct value (see GetFormValue). A plain indexer .ToString() read would
    /// return the values comma-joined and no comparison could ever succeed.
    /// </summary>
    /// <param name="form">The raw POSTed form</param>
    /// <param name="fieldName">The field name</param>
    /// <returns>All values posted under the name</returns>
    protected static IReadOnlyList<string> GetFormValues(IFormCollection form, string fieldName)
    {
        return form.TryGetValue(fieldName, out var values)
            ? values.Where(value => value != null).ToArray()
            : Array.Empty<string>();
    }

    /// <summary>
    /// Returns the single value of a POSTed field. When the gateway posts a field twice with the
    /// same value (e.g. "rnd" is both an echoed input and a response parameter) the duplicate is
    /// collapsed; genuinely ambiguous multi-value entries are returned merged so that every
    /// downstream comparison fails closed.
    /// </summary>
    /// <param name="form">The raw POSTed form</param>
    /// <param name="fieldName">The field name</param>
    /// <returns>The field value (empty string when absent)</returns>
    protected static string GetFormValue(IFormCollection form, string fieldName)
    {
        var values = GetFormValues(form, fieldName);
        if (values.Count == 0)
            return string.Empty;

        var distinct = values.Distinct(StringComparer.Ordinal).ToArray();

        return distinct.Length == 1 ? distinct[0] : string.Join(",", values);
    }

    /// <summary>
    /// Builds the "ver2" request hash plaintext (spec section 3.1). The four consecutive pipes are literal:
    /// three reserved/empty fields sit between rnd and currency.
    /// plaintext = clientid|oid|amount|okUrl|failUrl|trantype|instalment|rnd||||currency|storeKey
    /// </summary>
    /// <param name="parameters">The request form fields</param>
    /// <param name="storeKey">The secret store key</param>
    /// <returns>Base64(SHA512) request hash</returns>
    protected static string ComputeRequestHashVer2(IDictionary<string, string> parameters, string storeKey)
    {
        string get(string key) => parameters.TryGetValue(key, out var value) ? value : string.Empty;

        var orderedValues = new[]
        {
            get(IntesaDefaults.Fields.ClientId),
            get(IntesaDefaults.Fields.Oid),
            get(IntesaDefaults.Fields.Amount),
            get(IntesaDefaults.Fields.OkUrl),
            get(IntesaDefaults.Fields.FailUrl),
            get(IntesaDefaults.Fields.TranType),
            get(IntesaDefaults.Fields.Instalment),
            get(IntesaDefaults.Fields.Rnd),
            string.Empty,
            string.Empty,
            string.Empty,
            get(IntesaDefaults.Fields.Currency),
            storeKey
        };

        var plaintext = string.Join("|", orderedValues.Select(Escape));

        return ComputeHash(plaintext);
    }

    /// <summary>
    /// Builds the "ver3" request hash (spec section 3.2): every POSTed parameter except "hash" and
    /// "encoding", sorted by parameter name case-insensitively, escaped values joined with "|",
    /// then "|" + escaped storeKey.
    /// StringComparer.InvariantCultureIgnoreCase is used deliberately: it matches NestPay's published
    /// ver3 reference implementation, and it can diverge from ordinal ordering once a field name
    /// contains non-alphanumeric characters such as '.', '_' or '-' (e.g. the EXTRA.* fields).
    /// </summary>
    /// <param name="parameters">The request form fields</param>
    /// <param name="storeKey">The secret store key</param>
    /// <returns>Base64(SHA512) request hash</returns>
    protected static string ComputeRequestHashVer3(IDictionary<string, string> parameters, string storeKey)
    {
        var orderedValues = parameters
            .Where(pair => !pair.Key.Equals(IntesaDefaults.Fields.Hash, StringComparison.OrdinalIgnoreCase) &&
                           !pair.Key.Equals(IntesaDefaults.Fields.Encoding, StringComparison.OrdinalIgnoreCase))
            .OrderBy(pair => pair.Key, StringComparer.InvariantCultureIgnoreCase)
            .Select(pair => Escape(pair.Value));

        var plaintext = string.Join("|", orderedValues) + "|" + Escape(storeKey);

        return ComputeHash(plaintext);
    }

    /// <summary>
    /// Computes the legacy "ver1" RESPONSE hash digest: the values of the fields named in HASHPARAMS
    /// (in order, empty string when absent) concatenated with NO separator and NO escaping, then the
    /// storeKey appended directly (no separator); SHA1 over the UTF-8 bytes.
    /// </summary>
    /// <param name="form">The raw POSTed form</param>
    /// <param name="paramNames">The field names parsed from HASHPARAMS</param>
    /// <param name="storeKey">The secret store key</param>
    /// <returns>The raw 20 digest bytes</returns>
    protected static byte[] ComputeResponseHashVer1(IFormCollection form, string[] paramNames, string storeKey)
    {
        var plaintext = string.Concat(paramNames.Select(name => GetFormValue(form, name))) + storeKey;

        return SHA1.HashData(Encoding.UTF8.GetBytes(plaintext));
    }

    /// <summary>
    /// Computes the "ver2" RESPONSE hash digest: the values of the fields named in HASHPARAMS
    /// (in order, empty string when absent), each escaped, joined with "|", then "|" + escaped
    /// storeKey; SHA512 over the UTF-8 bytes.
    /// </summary>
    /// <param name="form">The raw POSTed form</param>
    /// <param name="paramNames">The field names parsed from HASHPARAMS</param>
    /// <param name="storeKey">The secret store key</param>
    /// <returns>The raw 64 digest bytes</returns>
    protected static byte[] ComputeResponseHashVer2(IFormCollection form, string[] paramNames, string storeKey)
    {
        var plaintext = string.Join("|", paramNames.Select(name => Escape(GetFormValue(form, name)))) + "|" + Escape(storeKey);

        return SHA512.HashData(Encoding.UTF8.GetBytes(plaintext));
    }

    /// <summary>
    /// Computes the "ver3" RESPONSE hash digest (no HASHPARAMS is sent under this scheme): every
    /// POSTed parameter except hash/encoding/countdown/nationalidno (excluded case-insensitively),
    /// sorted by parameter NAME case-insensitively, each value escaped, joined with "|", then
    /// "|" + escaped storeKey; SHA512 over the UTF-8 bytes.
    /// NOTE: sources disagree on whether the bank sorts field names naturally or ordinally; the two
    /// orderings agree for the standard NestPay response field set (plain ASCII letters/digits), so
    /// StringComparer.OrdinalIgnoreCase is used here.
    /// NOTE: all values are hashed as UTF-8 bytes. If a ver3 response ever fails validation while
    /// carrying non-ASCII values (e.g. Serbian diacritics in BillToName), the posted "encoding"
    /// field is the next suspect - the bank may have hashed a different byte representation.
    /// </summary>
    /// <param name="form">The raw POSTed form</param>
    /// <param name="storeKey">The secret store key</param>
    /// <returns>The raw 64 digest bytes</returns>
    protected static byte[] ComputeResponseHashVer3(IFormCollection form, string storeKey)
    {
        var orderedValues = form.Keys
            .Where(key => !_ver3ResponseExcludedFields.Contains(key))
            .OrderBy(key => key, StringComparer.OrdinalIgnoreCase)
            .Select(key => Escape(GetFormValue(form, key)));

        var plaintext = string.Join("|", orderedValues) + "|" + Escape(storeKey);

        return SHA512.HashData(Encoding.UTF8.GetBytes(plaintext));
    }

    /// <summary>
    /// Validates the response hash. The gateway signs its callback under one of three schemes, and
    /// the RESPONSE SHAPE decides which are possible - deliberately NOT the
    /// IntesaPaymentSettings.HashAlgorithm setting, which governs only the request we send:
    /// - ver1 (legacy): HASHPARAMS is ":"-separated field names (trailing ":"); SHA1 over the
    ///   unescaped, unseparated value concatenation + storeKey;
    /// - ver2: HASHPARAMS is "|"-separated field names; SHA512 over the escaped, "|"-joined values
    ///   + "|" + escaped storeKey;
    /// - ver3: HASHPARAMS is not sent at all; every posted field participates (see
    ///   ComputeResponseHashVer3).
    /// Because public documentation of these schemes is not authoritative for this bank, the method
    /// computes every candidate the response shape allows and accepts if ANY matches a posted HASH.
    /// That is safe: every scheme requires the secret storeKey, so an attacker cannot produce a
    /// match under any of them. The mandatory-field guarantee (clientid, oid and Response must be
    /// covered by the hash) is enforced as a POST-condition on the scheme that actually matched,
    /// not as a pre-filter on HASHPARAMS parsing.
    /// Comparison is constant-time over the decoded bytes; because the "hash"/"HASH" form entries
    /// merge case-insensitively (see GetFormValues), every posted candidate value is tried.
    /// This method runs BEFORE any database write keyed on the request and writes exactly ONE error
    /// entry per rejected callback (the diagnostic entry on total mismatch includes the sanitised
    /// form dump but never the storeKey, HASHPARAMSVAL or any rebuilt plaintext).
    /// </summary>
    /// <param name="form">The raw POSTed form</param>
    /// <param name="storeKey">The secret store key</param>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains true when the hash is valid
    /// </returns>
    protected virtual async Task<bool> ValidateResponseHashAsync(IFormCollection form, string storeKey)
    {
        var postedHashes = GetFormValues(form, IntesaDefaults.Fields.ResponseHash);
        if (postedHashes.Count == 0)
        {
            await _logger.ErrorAsync("Intesa payment callback: HASH is missing; the request was not processed");
            return false;
        }

        var hashParams = GetFormValue(form, IntesaDefaults.Fields.HashParams);

        //candidate schemes allowed by the response shape, in preference order
        var candidates = new List<(string Scheme, string[] ParamNames, byte[] Expected)>();
        char? separator = null;
        if (!string.IsNullOrEmpty(hashParams))
        {
            //ver2 separates the field names with "|", ver1 with ":" - infer from the content.
            //NOTE: RemoveEmptyEntries also drops INTERIOR empty tokens (e.g. "a::b"), where Java's
            //String.split - which NestPay's reference code uses - would keep them as empty field
            //names. Divergence is only possible if the gateway ever emits an empty name.
            separator = hashParams.Contains('|') ? '|' : ':';
            var paramNames = hashParams.Split(separator.Value, StringSplitOptions.RemoveEmptyEntries);

            candidates.Add(("ver2", paramNames, ComputeResponseHashVer2(form, paramNames, storeKey)));
            candidates.Add(("ver1", paramNames, ComputeResponseHashVer1(form, paramNames, storeKey)));
        }

        //ver3 sends no HASHPARAMS, but is tried unconditionally: a match still requires the storeKey
        candidates.Add(("ver3", null, ComputeResponseHashVer3(form, storeKey)));

        (string Scheme, string[] ParamNames, byte[] Expected)? match = null;
        foreach (var candidate in candidates)
        {
            foreach (var posted in postedHashes)
            {
                byte[] postedBytes;
                try
                {
                    postedBytes = Convert.FromBase64String(posted.Trim());
                }
                catch (FormatException)
                {
                    continue;
                }

                if (CryptographicOperations.FixedTimeEquals(candidate.Expected, postedBytes))
                {
                    match = candidate;
                    break;
                }
            }

            if (match != null)
                break;
        }

        if (match == null)
        {
            await LogResponseHashMismatchAsync(form, hashParams, separator, candidates, postedHashes);
            return false;
        }

        var (scheme, matchedParamNames, _) = match.Value;

        //POST-condition: the doc mandates that at least clientid, oid and Response participate in
        //the hash; a hash that covered only unrelated fields could be replayed to forge an outcome
        if (matchedParamNames != null)
        {
            //ver1/ver2: the matched HASHPARAMS tokens must name the mandatory fields.
            //Exact token equality (OrdinalIgnoreCase): "ReturnOid" must NOT satisfy "oid"
            var mandatoryNames = new[] { IntesaDefaults.Fields.ClientId, IntesaDefaults.Fields.Oid, IntesaDefaults.Fields.Response };
            if (mandatoryNames.Any(name => !matchedParamNames.Contains(name, StringComparer.OrdinalIgnoreCase)))
            {
                await _logger.ErrorAsync($"Intesa payment callback: the response hash validated using {scheme} but HASHPARAMS ('{hashParams}') does not contain the mandatory fields (clientid, oid, Response); the request was not processed");
                return false;
            }
        }
        else
        {
            //ver3: every posted field participates in the hash, so instead assert the form actually
            //contains non-empty mandatory fields (ReturnOid is an acceptable stand-in for oid)
            if (string.IsNullOrEmpty(GetFormValue(form, IntesaDefaults.Fields.ClientId)) ||
                string.IsNullOrEmpty(GetFormValue(form, IntesaDefaults.Fields.Response)) ||
                (string.IsNullOrEmpty(GetFormValue(form, IntesaDefaults.Fields.Oid)) &&
                 string.IsNullOrEmpty(GetFormValue(form, IntesaDefaults.Fields.ReturnOid))))
            {
                await _logger.ErrorAsync($"Intesa payment callback: the response hash validated using {scheme} but the form does not contain the mandatory fields (clientid, oid/ReturnOid, Response); the request was not processed");
                return false;
            }

            //no HASHPARAMSVAL cross-check for ver3: the scheme does not send it
        }

        //cross-check only after the hash proved authenticity, so this warning cannot be spammed;
        //rebuild the exact plaintext the matched scheme hashed (ver1: bare concatenation, ver2:
        //escaped "|"-join) - HASHPARAMSVAL is never trusted as hash input, only cross-checked
        if (matchedParamNames != null)
        {
            var builtValue = scheme == "ver1"
                ? string.Concat(matchedParamNames.Select(name => GetFormValue(form, name)))
                : string.Join("|", matchedParamNames.Select(name => Escape(GetFormValue(form, name))));

            var postedHashParamsVal = GetFormValue(form, IntesaDefaults.Fields.HashParamsVal);
            if (!string.Equals(builtValue, postedHashParamsVal, StringComparison.Ordinal))
                await _logger.WarningAsync($"Intesa payment callback: locally built {scheme} HASHPARAMS values do not equal the posted HASHPARAMSVAL (the hash itself validated against the locally built plaintext)");
        }

        await _logger.InformationAsync($"Intesa payment callback: response hash validated using {scheme}");

        return true;
    }

    /// <summary>
    /// Writes the SINGLE diagnostic error entry for a callback whose posted HASH matched no
    /// candidate scheme. Includes the raw HASHPARAMS (field NAMES, not secrets), the inferred
    /// separator, every computed candidate hash, the posted HASH value(s) and the sanitised form
    /// dump - enough to diagnose a scheme/escaping divergence from the log alone. Never includes
    /// the storeKey, HASHPARAMSVAL or any rebuilt plaintext (they carry 3-D Secure material such
    /// as cavv/md); for HASHPARAMSVAL only the lengths and an equality flag against the ver2
    /// rebuilt plaintext are logged.
    /// </summary>
    /// <param name="form">The raw POSTed form</param>
    /// <param name="hashParams">The raw HASHPARAMS value (may be empty)</param>
    /// <param name="separator">The separator inferred from HASHPARAMS, or null when it was absent</param>
    /// <param name="candidates">The evaluated candidates</param>
    /// <param name="postedHashes">The posted HASH values</param>
    /// <returns>A task that represents the asynchronous operation</returns>
    protected virtual async Task LogResponseHashMismatchAsync(IFormCollection form, string hashParams, char? separator,
        IReadOnlyList<(string Scheme, string[] ParamNames, byte[] Expected)> candidates, IReadOnlyList<string> postedHashes)
    {
        var message = new StringBuilder("Intesa payment callback: response hash validation failed under every candidate scheme; the request was not processed.");
        message.Append(separator == null
            ? " HASHPARAMS was not posted (only ver3 was tried)."
            : $" HASHPARAMS='{hashParams}' (inferred separator: '{separator}').");
        message.Append($" Schemes tried: {string.Join(", ", candidates.Select(candidate => candidate.Scheme))}.");
        foreach (var candidate in candidates)
            message.Append($" Computed {candidate.Scheme} hash: {Convert.ToBase64String(candidate.Expected)}.");
        message.Append($" Posted HASH value(s): {string.Join(", ", postedHashes)}.");

        //escaping-divergence hint without leaking 3-D Secure values
        var postedHashParamsVal = GetFormValue(form, IntesaDefaults.Fields.HashParamsVal);
        var ver2Candidate = candidates.FirstOrDefault(candidate => candidate.Scheme == "ver2");
        if (!string.IsNullOrEmpty(postedHashParamsVal) && ver2Candidate.ParamNames != null)
        {
            var rebuilt = string.Join("|", ver2Candidate.ParamNames.Select(name => Escape(GetFormValue(form, name))));
            message.Append($" ver2 plaintext vs posted HASHPARAMSVAL: rebuiltLength={rebuilt.Length}; postedHashParamsValLength={postedHashParamsVal.Length}; equal={string.Equals(rebuilt, postedHashParamsVal, StringComparison.Ordinal)}.");
        }

        message.Append($" Fields: {BuildSanitisedFormDump(form)}");

        await _logger.ErrorAsync(message.ToString());
    }

    /// <summary>
    /// PURE computation of the amount string and the ISO 4217 numeric currency code for an order
    /// (no logging, no order notes - callers decide how to surface a failure; see
    /// <see cref="ResolveAmountAndCurrencyAsync"/> for the redirect path and
    /// <see cref="ReconcileEchoedValuesAsync"/> for the callback fallback).
    /// The CurrencyCode setting accepts BOTH ISO 4217 forms: a 3-digit value is treated as the
    /// numeric code (e.g. "941" - what actually goes on the wire and what the bank's docs show)
    /// and reverse-mapped to its alpha code through the single currency table; anything else is
    /// treated as an alpha code (e.g. "RSD"), case-insensitively.
    /// order.OrderTotal is stored in the PRIMARY STORE currency, so:
    /// - blank setting, or a code resolving to the primary store currency => total unconverted,
    ///   and the published-currency lookup is never touched (no conversion is needed);
    /// - a code resolving to a different currency => convert the total into it (the merchant
    ///   account at the bank is denominated in that currency); the target must then be a published
    ///   store currency, otherwise fail closed rather than post a mislabelled amount.
    /// The customer's presentment currency (order.CustomerCurrencyCode) is deliberately never used:
    /// pairing its ISO code with the primary-currency numeral would charge the wrong amount.
    /// </summary>
    /// <param name="order">The order</param>
    /// <param name="settings">The plugin settings</param>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains the wire amount string and numeric currency code (failureReason
    /// null), or a null value and a human-readable failure reason
    /// </returns>
    protected virtual async Task<((string amount, string currencyNumericCode)? value, string failureReason)> ComputeAmountAndCurrencyAsync(Order order, IntesaPaymentSettings settings)
    {
        var primaryCurrency = await _currencyService.GetCurrencyByIdAsync(_currencySettings.PrimaryStoreCurrencyId);
        if (primaryCurrency == null)
            return (null, "the primary store currency could not be loaded");

        var amountValue = order.OrderTotal;
        var alphaCode = primaryCurrency.CurrencyCode;

        var targetCode = settings.CurrencyCode?.Trim();
        if (!string.IsNullOrEmpty(targetCode))
        {
            //3 digits => ISO numeric code; reverse-map it to the alpha code first
            if (targetCode.Length == 3 && targetCode.All(char.IsAsciiDigit))
            {
                if (!_numericCurrencyCodes.TryGetValue(targetCode, out var mappedAlphaCode))
                    return (null, $"the configured currency code '{targetCode}' is not recognised; expected an ISO 4217 alpha code (e.g. RSD) or numeric code (e.g. 941)");

                targetCode = mappedAlphaCode;
            }

            //conversion (and the published-currency lookup) only when the resolved code actually
            //differs from the primary store currency
            if (!string.Equals(targetCode, primaryCurrency.CurrencyCode, StringComparison.OrdinalIgnoreCase))
            {
                var targetCurrency = await _currencyService.GetCurrencyByCodeAsync(targetCode);
                if (targetCurrency == null || !targetCurrency.Published)
                    return (null, $"the configured currency '{targetCode}' differs from the primary store currency '{primaryCurrency.CurrencyCode}' but is not a published store currency, so the order total cannot be converted");

                amountValue = await _currencyService.ConvertFromPrimaryStoreCurrencyAsync(order.OrderTotal, targetCurrency);
                alphaCode = targetCurrency.CurrencyCode;
            }
        }

        if (!_currencyCodes.TryGetValue(alphaCode, out var numericCode))
            return (null, $"currency code '{alphaCode}' is not recognised; expected an ISO 4217 alpha code (e.g. RSD) or numeric code (e.g. 941)");

        return ((FormatAmount(amountValue), numericCode), null);
    }

    /// <summary>
    /// Resolves the amount string and the ISO 4217 numeric currency code to send to the gateway
    /// (the redirect path): delegates the computation to <see cref="ComputeAmountAndCurrencyAsync"/>
    /// and, on failure, writes the redirect-flavoured error log and order note
    /// </summary>
    /// <param name="order">The order</param>
    /// <param name="settings">The plugin settings</param>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains the wire amount string and numeric currency code, or null on failure
    /// </returns>
    protected virtual async Task<(string amount, string currencyNumericCode)?> ResolveAmountAndCurrencyAsync(Order order, IntesaPaymentSettings settings)
    {
        var (value, failureReason) = await ComputeAmountAndCurrencyAsync(order, settings);
        if (value == null)
        {
            await _logger.ErrorAsync($"Intesa payment: {failureReason}; cannot redirect order {order.CustomOrderNumber}");
            await AddOrderNoteAsync(order, $"Intesa payment: redirect aborted, {failureReason}");
        }

        return value;
    }

    /// <summary>
    /// Adds a (non customer-visible) order note
    /// </summary>
    /// <param name="order">The order</param>
    /// <param name="note">The note text</param>
    /// <returns>A task that represents the asynchronous operation</returns>
    protected virtual async Task AddOrderNoteAsync(Order order, string note)
    {
        await _orderService.InsertOrderNoteAsync(new OrderNote
        {
            OrderId = order.Id,
            Note = note,
            DisplayToCustomer = false,
            CreatedOnUtc = DateTime.UtcNow
        });
    }

    /// <summary>
    /// Records the parsed callback as a transaction row, so every attempt on an order is retained
    /// and the receipt page can be rendered from structured data rather than parsed order notes.
    /// Failures are swallowed BY DESIGN (logged, never rethrown): the transaction log is an audit
    /// record, never a precondition of the payment, and at the success call site the order is
    /// already marked as paid by the time this runs - an insert failure (e.g. missing table,
    /// column truncation) must not abort a callback that has already been authenticated and
    /// dump the customer on the homepage.
    /// </summary>
    /// <param name="result">The parsed callback outcome</param>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains the inserted transaction, or null when nothing was recorded
    /// (no matched order, or the insert failed) - callers must tolerate a null
    /// </returns>
    protected virtual async Task<IntesaTransaction> SaveTransactionAsync(IntesaCallbackResult result)
    {
        if (result.Order == null)
            return null;

        try
        {
            var transaction = new IntesaTransaction
            {
                OrderId = result.Order.Id,
                Oid = result.Oid,
                AuthCode = result.AuthCode,
                Response = result.Response,
                ProcReturnCode = result.ProcReturnCode,
                TrxDate = result.TrxDate,
                MdStatus = result.MdStatus,
                TransId = result.TransId,
                HostRefNum = result.HostRefNum,
                ErrMsg = result.ErrMsg,
                MdErrorMsg = result.MdErrorMsg,
                MaskedPan = result.MaskedPan,
                CardBrand = result.CardBrand,
                Amount = result.Amount,
                Currency = result.Currency,
                Success = result.Success,
                CreatedOnUtc = DateTime.UtcNow
            };
            await _transactionRepository.InsertAsync(transaction, false);

            return transaction;
        }
        catch (Exception exception)
        {
            //the transaction log is an audit record, never a precondition of the payment: a failure
            //here (missing table, column truncation) must not abort a callback that has already been
            //authenticated - and at the success call site the order is ALREADY marked paid by now
            await _logger.ErrorAsync("Intesa payment: could not record the gateway transaction (the payment flow was not affected)", exception);

            return null;
        }
    }

    /// <summary>
    /// Emails the customer the outcome of a recorded transaction through the plugin's message
    /// template. Failures are swallowed BY DESIGN (logged, never rethrown), mirroring
    /// <see cref="SaveTransactionAsync"/>: the notification is a courtesy, never a precondition of
    /// the payment - a mail/template problem must not abort a callback that has already been
    /// authenticated (and, at the success call site, already marked the order as paid).
    /// </summary>
    /// <param name="order">The order the callback was matched to</param>
    /// <param name="transaction">The recorded transaction (null when the insert failed - nothing is sent)</param>
    /// <param name="status">The terminal transaction status</param>
    /// <returns>A task that represents the asynchronous operation</returns>
    protected virtual async Task NotifyCustomerAsync(Order order, IntesaTransaction transaction, IntesaTransactionStatus status)
    {
        if (order == null || transaction == null)
            return;

        try
        {
            //order.CustomerLanguageId is the language snapshot core takes at order placement -
            //the same source WorkflowMessageService uses for every order email
            await _intesaMessageService.SendTransactionStatusChangedCustomerNotificationAsync(order, transaction, status, order.CustomerLanguageId);
        }
        catch (Exception exception)
        {
            await _logger.ErrorAsync($"Intesa payment: could not send the transaction status notification ({status}) to the customer of order {order.CustomOrderNumber} (the payment flow was not affected)", exception);
        }
    }

    /// <summary>
    /// Builds a sanitised single-line dump of the callback fields for order notes/logs.
    /// Hash secret material (hash/HASH, HASHPARAMSVAL) and 3-D Secure authentication material
    /// (cavv, md, eci, xid) are never included.
    /// </summary>
    /// <param name="form">The raw POSTed form</param>
    /// <returns>The sanitised dump</returns>
    protected static string BuildSanitisedFormDump(IFormCollection form)
    {
        //"hash" matches both the echoed request "hash" and the response "HASH" (case-insensitive),
        //so the merged entry is excluded regardless of which casing it was stored under
        var skippedKeys = new[]
        {
            IntesaDefaults.Fields.Hash,
            IntesaDefaults.Fields.HashParamsVal,
            "cavv", "md", "eci", "xid"
        };

        var pairs = form.Keys
            .Where(key => !skippedKeys.Contains(key, StringComparer.OrdinalIgnoreCase))
            .Select(key => $"{key}={form[key]}");

        return string.Join("; ", pairs);
    }

    /// <summary>
    /// Resolves the "lang" value posted to the hosted payment page. Derived from the language the
    /// order was placed in (order.CustomerLanguageId, the order-time snapshot) so the bank page
    /// matches the storefront language; a culture outside sr/en falls back to the configured value,
    /// and a blank setting falls back to "sr" - posting lang="" makes the bank silently default to
    /// English.
    /// </summary>
    /// <param name="order">The order being paid</param>
    /// <param name="settings">The plugin settings loaded for the order's store</param>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains the two-letter gateway language code
    /// </returns>
    protected virtual async Task<string> ResolveGatewayLanguageAsync(Order order, IntesaPaymentSettings settings)
    {
        var customerLanguage = await _languageService.GetLanguageByIdAsync(order.CustomerLanguageId);
        var culture = customerLanguage?.LanguageCulture;

        if (culture?.StartsWith("sr", StringComparison.OrdinalIgnoreCase) ?? false)
            return IntesaDefaults.Languages.Serbian;

        if (culture?.StartsWith("en", StringComparison.OrdinalIgnoreCase) ?? false)
            return IntesaDefaults.Languages.English;

        return string.IsNullOrWhiteSpace(settings.Language)
            ? IntesaDefaults.Languages.Serbian
            : settings.Language.Trim();
    }

    #endregion

    #region Methods

    /// <summary>
    /// Builds the full set of hidden form fields (including the request hash) for the redirect to the
    /// bank-hosted payment page. Also appends the attempt (nonce + exact amount/currency strings sent)
    /// to the order's generic attributes and adds an order note.
    /// </summary>
    /// <param name="order">The order being paid</param>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains the gateway URL and the form field dictionary
    /// </returns>
    public virtual async Task<(string gatewayUrl, IDictionary<string, string> parameters)> CreateRedirectParametersAsync(Order order)
    {
        ArgumentNullException.ThrowIfNull(order);

        var settings = await _settingService.LoadSettingAsync<IntesaPaymentSettings>(order.StoreId);

        if (string.IsNullOrWhiteSpace(settings.ClientId) || string.IsNullOrWhiteSpace(settings.StoreKey) || string.IsNullOrWhiteSpace(settings.GatewayUrl))
        {
            await _logger.ErrorAsync($"Intesa payment: the plugin is not configured (ClientId/StoreKey/GatewayUrl missing); cannot redirect order {order.CustomOrderNumber}");
            return (null, null);
        }

        var amountAndCurrency = await ResolveAmountAndCurrencyAsync(order, settings);
        if (amountAndCurrency == null)
            return (null, null);
        var (amount, currency) = amountAndCurrency.Value;

        var oid = order.CustomOrderNumber;
        if (string.IsNullOrWhiteSpace(oid) || oid.Length > 64)
        {
            await _logger.ErrorAsync($"Intesa payment: order number '{oid}' is empty or exceeds the 64-character gateway limit; cannot redirect order {order.Id}");
            return (null, null);
        }

        var rnd = GenerateRnd();
        var storeLocation = _webHelper.GetStoreLocation();

        //normalise the hash algorithm once: the posted "hashAlgorithm" literal and the branch that
        //actually computes the hash must always agree (a raw setting value like " Ver3 " would
        //otherwise be posted verbatim while the ver2 branch signed the request)
        var useVer3 = string.Equals(settings.HashAlgorithm?.Trim(), IntesaDefaults.HashAlgorithms.Ver3, StringComparison.OrdinalIgnoreCase);
        var hashAlgorithm = useVer3 ? IntesaDefaults.HashAlgorithms.Ver3 : IntesaDefaults.HashAlgorithms.Ver2;

        var language = await ResolveGatewayLanguageAsync(order, settings);

        var parameters = new Dictionary<string, string>
        {
            [IntesaDefaults.Fields.ClientId] = settings.ClientId,
            [IntesaDefaults.Fields.StoreType] = settings.StoreType,
            [IntesaDefaults.Fields.TranType] = settings.TransactionType,
            [IntesaDefaults.Fields.Amount] = amount,
            [IntesaDefaults.Fields.Currency] = currency,
            [IntesaDefaults.Fields.Oid] = oid,
            [IntesaDefaults.Fields.OkUrl] = $"{storeLocation}{IntesaDefaults.SuccessPath}",
            [IntesaDefaults.Fields.FailUrl] = $"{storeLocation}{IntesaDefaults.FailPath}",
            [IntesaDefaults.Fields.Language] = language,
            [IntesaDefaults.Fields.Rnd] = rnd,
            [IntesaDefaults.Fields.HashAlgorithm] = hashAlgorithm,
            [IntesaDefaults.Fields.Encoding] = "utf-8"
        };

        //"back to order" button target on the hosted page; blank setting => the store location
        parameters[IntesaDefaults.Fields.ShopUrl] = string.IsNullOrWhiteSpace(settings.ShopUrl)
            ? storeLocation
            : settings.ShopUrl.Trim();

        if (settings.RefreshTime > 0)
            parameters[IntesaDefaults.Fields.RefreshTime] = settings.RefreshTime.ToString(CultureInfo.InvariantCulture);

        if (!string.IsNullOrWhiteSpace(settings.Instalment))
            parameters[IntesaDefaults.Fields.Instalment] = settings.Instalment.Trim();

        if (settings.PassBillingInfo)
        {
            await AddBillingInfoAsync(parameters, order);
            await AddShippingInfoAsync(parameters, order);
        }

        //the hash goes over the final parameter set (relevant for ver3, which covers every posted field)
        parameters[IntesaDefaults.Fields.Hash] = useVer3
            ? ComputeRequestHashVer3(parameters, settings.StoreKey)
            : ComputeRequestHashVer2(parameters, settings.StoreKey);

        //persist the attempt so the callback can be reconciled; one keyed attribute per attempt,
        //because a customer can start several attempts (retry, second tab) and a genuine late
        //callback for an earlier attempt must still reconcile against ITS nonce and amount
        await StoreAttemptAsync(order, rnd, amount, currency);

        await AddOrderNoteAsync(order, $"Intesa payment: customer redirected to the bank-hosted payment page. oid={oid}; rnd={rnd}; amount={amount}; currency={currency}");

        return (settings.GatewayUrl, parameters);
    }

    /// <summary>
    /// Stores a redirect attempt under its OWN generic-attribute key
    /// ("Payments.Intesa.Attempt.{rnd}" = "{amount}:{currency}"). A single keyed write per attempt:
    /// there is no shared list and therefore no read-modify-write, so two overlapping redirects for
    /// the same order can never drop each other's nonce (GenericAttributeService has no optimistic
    /// concurrency, which made an append-to-list design lose updates).
    /// </summary>
    /// <param name="order">The order</param>
    /// <param name="rnd">The nonce sent</param>
    /// <param name="amount">The exact amount string sent</param>
    /// <param name="currency">The exact numeric currency string sent</param>
    /// <returns>A task that represents the asynchronous operation</returns>
    protected virtual async Task StoreAttemptAsync(Order order, string rnd, string amount, string currency)
    {
        await _genericAttributeService.SaveAttributeAsync(order,
            $"{IntesaDefaults.AttemptAttributeNamePrefix}{rnd}", $"{amount}:{currency}");
    }

    /// <summary>
    /// Adds the customer billing fields to the gateway request
    /// </summary>
    /// <param name="parameters">The request form fields</param>
    /// <param name="order">The order</param>
    /// <returns>A task that represents the asynchronous operation</returns>
    protected virtual async Task AddBillingInfoAsync(IDictionary<string, string> parameters, Order order)
    {
        var billingAddress = await _addressService.GetAddressByIdAsync(order.BillingAddressId);
        if (billingAddress == null)
            return;

        void addIfNotEmpty(string key, string value)
        {
            if (!string.IsNullOrWhiteSpace(value))
                parameters[key] = value.Trim();
        }

        addIfNotEmpty(IntesaDefaults.Fields.BillToName, $"{billingAddress.FirstName} {billingAddress.LastName}".Trim());
        addIfNotEmpty(IntesaDefaults.Fields.BillToCompany, billingAddress.Company);
        addIfNotEmpty(IntesaDefaults.Fields.BillToStreet1, billingAddress.Address1);
        addIfNotEmpty(IntesaDefaults.Fields.BillToCity, billingAddress.City);
        addIfNotEmpty(IntesaDefaults.Fields.BillToPostalCode, billingAddress.ZipPostalCode);
        addIfNotEmpty(IntesaDefaults.Fields.Email, billingAddress.Email);
        addIfNotEmpty(IntesaDefaults.Fields.Tel, billingAddress.PhoneNumber);

        var country = await _countryService.GetCountryByAddressAsync(billingAddress);
        if (country != null)
            parameters[IntesaDefaults.Fields.BillToCountry] = country.NumericIsoCode.ToString("D3", CultureInfo.InvariantCulture);

        if (billingAddress.StateProvinceId.HasValue &&
            await _stateProvinceService.GetStateProvinceByIdAsync(billingAddress.StateProvinceId.Value) is { } stateProvince)
            addIfNotEmpty(IntesaDefaults.Fields.BillToStateProv, stateProvince.Name);
    }

    /// <summary>
    /// Adds the customer shipping fields to the gateway request; skipped cleanly for orders without
    /// a shipping address (virtual/downloadable orders)
    /// </summary>
    /// <param name="parameters">The request form fields</param>
    /// <param name="order">The order</param>
    /// <returns>A task that represents the asynchronous operation</returns>
    protected virtual async Task AddShippingInfoAsync(IDictionary<string, string> parameters, Order order)
    {
        if (!order.ShippingAddressId.HasValue)
            return;

        var shippingAddress = await _addressService.GetAddressByIdAsync(order.ShippingAddressId.Value);
        if (shippingAddress == null)
            return;

        void addIfNotEmpty(string key, string value)
        {
            if (!string.IsNullOrWhiteSpace(value))
                parameters[key] = value.Trim();
        }

        addIfNotEmpty(IntesaDefaults.Fields.ShipToName, $"{shippingAddress.FirstName} {shippingAddress.LastName}".Trim());
        addIfNotEmpty(IntesaDefaults.Fields.ShipToStreet1, shippingAddress.Address1);
        addIfNotEmpty(IntesaDefaults.Fields.ShipToStreet2, shippingAddress.Address2);
        addIfNotEmpty(IntesaDefaults.Fields.ShipToCity, shippingAddress.City);
        addIfNotEmpty(IntesaDefaults.Fields.ShipToPostalCode, shippingAddress.ZipPostalCode);

        if (shippingAddress.StateProvinceId.HasValue &&
            await _stateProvinceService.GetStateProvinceByIdAsync(shippingAddress.StateProvinceId.Value) is { } stateProvince)
            addIfNotEmpty(IntesaDefaults.Fields.ShipToStateProv, stateProvince.Name);
    }

    /// <summary>
    /// Processes an okUrl/failUrl callback POSTed by the bank through the customer's browser.
    /// Processing order (deliberate, reconciling authentication-first with store matching):
    /// 1. configuration guard + response-hash validation FIRST, before ANY database write keyed on
    ///    the request (no order lookup, no order notes, no logs reflecting form content): until the
    ///    hash proves the POST was produced with the bank's storeKey, every field is
    ///    attacker-suppliable and must leave no trace beyond a single log entry (a sanitised
    ///    diagnostic dump on hash mismatch, terse fixed strings otherwise);
    /// 2. the storeKey used is that of the store the callback arrived at (okUrl/failUrl always
    ///    point at the store's own domain); the matched order must then belong to that same store -
    ///    a hash that validated under store A's key can never pay an order of store B;
    /// 3. only after the order passes the sanity checks are notes written, idempotency applied,
    ///    the echo reconciled and the outcome decided.
    /// </summary>
    /// <param name="form">The raw POSTed form</param>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains the parsed callback outcome
    /// </returns>
    public virtual async Task<IntesaCallbackResult> ProcessCallbackAsync(IFormCollection form)
    {
        ArgumentNullException.ThrowIfNull(form);

        var result = new IntesaCallbackResult();

        var store = await _storeContext.GetCurrentStoreAsync();
        var settings = await _settingService.LoadSettingAsync<IntesaPaymentSettings>(store.Id);

        //an unconfigured store must never validate: Escape(null) would otherwise hash against an
        //empty secret and any caller could forge a valid HASH
        if (string.IsNullOrWhiteSpace(settings.StoreKey) || string.IsNullOrWhiteSpace(settings.ClientId))
        {
            await _logger.ErrorAsync("Intesa payment callback received but the plugin is not configured (StoreKey/ClientId missing); the request was not processed");
            return result;
        }

        result.HashValid = await ValidateResponseHashAsync(form, settings.StoreKey);
        if (!result.HashValid)
            return result; //terse logging already done inside; no order lookup, no notes

        //the merchant id echoed back must be ours
        if (!string.Equals(GetFormValue(form, IntesaDefaults.Fields.ClientId), settings.ClientId, StringComparison.Ordinal))
        {
            await _logger.ErrorAsync("Intesa payment callback: the echoed clientid does not match the configured ClientId; the request was not processed");
            return result;
        }

        //the hash validated: the fields are authentic, parse them
        ParseCallbackFields(form, result);

        var order = string.IsNullOrEmpty(result.Oid) ? null : await _orderService.GetOrderByCustomOrderNumberAsync(result.Oid);
        if (order == null)
        {
            await _logger.ErrorAsync($"Intesa payment callback: no order found for oid '{result.Oid}'. Fields: {BuildSanitisedFormDump(form)}");
            return result;
        }

        //order sanity checks: deleted orders, orders of other payment methods and orders of another
        //store (whose storeKey did NOT validate this hash) are all rejected
        if (order.Deleted ||
            !string.Equals(order.PaymentMethodSystemName, IntesaDefaults.SystemName, StringComparison.OrdinalIgnoreCase) ||
            order.StoreId != store.Id)
        {
            await _logger.ErrorAsync($"Intesa payment callback: order '{result.Oid}' failed the sanity checks (deleted={order.Deleted}; paymentMethod={order.PaymentMethodSystemName}; orderStoreId={order.StoreId}; callbackStoreId={store.Id}); the request was not processed");
            return result;
        }

        result.Order = order;

        await AddOrderNoteAsync(order, $"Intesa payment: callback received, response hash validated successfully. {BuildSanitisedFormDump(form)}");

        //idempotency: the customer can replay the browser POST; never process a paid order twice.
        //NOTE: this check and MarkOrderAsPaidAsync below are not transactional - two concurrent
        //replays could both pass this line; CanMarkOrderAsPaid inside MarkOrderAsPaidAsync narrows
        //(but does not fully close) that race window
        if (order.PaymentStatus == PaymentStatus.Paid)
        {
            result.AlreadyPaid = true;
            var replayedTransaction = await SaveTransactionAsync(result);
            await NotifyCustomerAsync(order, replayedTransaction, IntesaTransactionStatus.AlreadyPaid);
            return result;
        }

        //reconcile the echoed amount/currency/rnd against the attempts stored at redirect time
        if (!await ReconcileEchoedValuesAsync(order, result, settings))
        {
            var failedTransaction = await SaveTransactionAsync(result);
            await NotifyCustomerAsync(order, failedTransaction, IntesaTransactionStatus.ReconciliationFailed);
            return result;
        }

        //the payment succeeded only if every gateway condition holds
        var approved = string.Equals(result.Response, "Approved", StringComparison.OrdinalIgnoreCase);
        var authorized = string.Equals(result.ProcReturnCode, "00", StringComparison.Ordinal);
        var mdStatusOk = _successfulMdStatuses.Contains(result.MdStatus ?? string.Empty);

        if (approved && authorized && mdStatusOk)
        {
            result.Success = true;
            await MarkOrderAsPaidAsync(order, result);
        }
        else
        {
            await _logger.ErrorAsync($"Intesa payment callback: payment failed/declined for order {result.Oid}. Response={result.Response}; ProcReturnCode={result.ProcReturnCode}; mdStatus={result.MdStatus}; ErrMsg={result.ErrMsg}; mdErrorMsg={result.MdErrorMsg}; AuthCode={result.AuthCode}; TransId={result.TransId}");
            await AddOrderNoteAsync(order, $"Intesa payment: payment failed. Response={result.Response}; ProcReturnCode={result.ProcReturnCode}; mdStatus={result.MdStatus}; ErrMsg={result.ErrMsg}; mdErrorMsg={result.MdErrorMsg}; AuthCode={result.AuthCode}; TransId={result.TransId}");
            //the order intentionally stays Pending so the customer can retry the payment
        }

        //record the attempt only after result.Success has its final value
        var transaction = await SaveTransactionAsync(result);
        await NotifyCustomerAsync(order, transaction, result.Success ? IntesaTransactionStatus.Approved : IntesaTransactionStatus.Declined);

        return result;
    }

    /// <summary>
    /// Gets the most recent transaction row recorded for an order (null when the order has none).
    /// Query failures are swallowed BY DESIGN (logged, never rethrown), mirroring
    /// <see cref="SaveTransactionAsync"/>: this feeds the customer-facing receipt page, and the
    /// transaction log is an audit record rather than a precondition of it. A failure here (e.g.
    /// the table is missing because the plugin was upgraded without a plugin.json version bump)
    /// must degrade the receipt to the values already held on the order, never throw a 500 at a
    /// customer who has just been charged.
    /// </summary>
    /// <param name="orderId">The order identifier</param>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains the latest transaction or null
    /// </returns>
    public virtual async Task<IntesaTransaction> GetLatestTransactionAsync(int orderId)
    {
        try
        {
            return await _transactionRepository.Table
                .Where(transaction => transaction.OrderId == orderId)
                .OrderByDescending(transaction => transaction.Id)
                .FirstOrDefaultAsync();
        }
        catch (Exception exception)
        {
            await _logger.ErrorAsync($"Intesa payment: could not read the gateway transaction log for order {orderId}; the receipt page will fall back to the order's own values", exception);

            return null;
        }
    }

    /// <summary>
    /// Parses the authenticated callback fields into the result. The decision fields (Response,
    /// ProcReturnCode, mdStatus) and the reconciliation fields (amount, currency, rnd) are trimmed
    /// consistently so that incidental whitespace (e.g. " 00") cannot flip an approved payment
    /// into a decline.
    /// </summary>
    /// <param name="form">The raw POSTed form</param>
    /// <param name="result">The result to fill</param>
    protected static void ParseCallbackFields(IFormCollection form, IntesaCallbackResult result)
    {
        result.Response = GetFormValue(form, IntesaDefaults.Fields.Response).Trim();
        result.ProcReturnCode = GetFormValue(form, IntesaDefaults.Fields.ProcReturnCode).Trim();
        result.MdStatus = GetFormValue(form, IntesaDefaults.Fields.MdStatus).Trim();
        result.AuthCode = GetFormValue(form, IntesaDefaults.Fields.AuthCode);
        result.TransId = GetFormValue(form, IntesaDefaults.Fields.TransId);
        result.HostRefNum = GetFormValue(form, IntesaDefaults.Fields.HostRefNum);
        result.TrxDate = GetFormValue(form, IntesaDefaults.Fields.TrxDate);
        result.ErrMsg = GetFormValue(form, IntesaDefaults.Fields.ErrMsg);
        result.MdErrorMsg = GetFormValue(form, IntesaDefaults.Fields.MdErrorMsg);
        result.MaskedPan = GetFormValue(form, IntesaDefaults.Fields.MaskedPan);
        result.CardBrand = GetFormValue(form, IntesaDefaults.Fields.CardBrand);
        result.Amount = GetFormValue(form, IntesaDefaults.Fields.Amount).Trim();
        result.Currency = GetFormValue(form, IntesaDefaults.Fields.Currency).Trim();
        result.Rnd = GetFormValue(form, IntesaDefaults.Fields.Rnd).Trim();

        var oid = GetFormValue(form, IntesaDefaults.Fields.Oid);
        if (string.IsNullOrEmpty(oid))
            oid = GetFormValue(form, IntesaDefaults.Fields.ReturnOid);
        result.Oid = oid;
    }

    /// <summary>
    /// Compares the echoed amount/currency against expected values, in two tiers:
    /// 1. STRONG path - when the echoed rnd matches a redirect attempt stored on the order (a
    ///    single direct keyed read of "Payments.Intesa.Attempt.{rnd}"), the echoed amount/currency
    ///    must equal exactly what THAT attempt sent; the echoed amount is normalised through the
    ///    same FormatAmount code path used to build the request, so formatting/rounding
    ///    differences cannot cause drift. An unparseable stored attempt fails closed.
    /// 2. FALLBACK path - when the echoed rnd is NOT among the issued nonces, the callback is NOT
    ///    rejected: NestPay gateways are observed to return their OWN response nonce in "rnd"
    ///    rather than echoing ours, so an unknown nonce is expected on genuine callbacks. The
    ///    fallback logs a warning, records an order note, recomputes the order's expected
    ///    amount/currency (<see cref="ComputeAmountAndCurrencyAsync"/>) and compares the echo
    ///    against THAT, failing closed on any mismatch.
    /// The fallback is safe because the response hash - validated before this method runs - covers
    /// rnd, amount, currency and oid: if the hash validated, every echoed field is authentic and
    /// untampered, and replay of an old genuine callback is already handled by the
    /// PaymentStatus == Paid idempotency guard earlier in ProcessCallbackAsync. The nonce match
    /// merely selects the strongest comparison source; it is not itself a security control.
    /// </summary>
    /// <param name="order">The order</param>
    /// <param name="result">The parsed callback</param>
    /// <param name="settings">The plugin settings (already loaded by the caller)</param>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains true when everything matches
    /// </returns>
    protected virtual async Task<bool> ReconcileEchoedValuesAsync(Order order, IntesaCallbackResult result, IntesaPaymentSettings settings)
    {
        async Task<bool> failAsync(string reason)
        {
            await _logger.ErrorAsync($"Intesa payment callback: reconciliation failed for order {order.CustomOrderNumber} - treating as tampering, payment NOT processed. {reason}");
            await AddOrderNoteAsync(order, $"Intesa payment: callback rejected, reconciliation failed: {reason}");
            return false;
        }

        var attemptRaw = string.IsNullOrEmpty(result.Rnd)
            ? null
            : await _genericAttributeService.GetAttributeAsync<string>(order, $"{IntesaDefaults.AttemptAttributeNamePrefix}{result.Rnd}");

        string expectedAmount;
        string expectedCurrency;
        string expectedSource;
        if (!string.IsNullOrEmpty(attemptRaw))
        {
            //strong path: the gateway echoed one of our nonces - compare against exactly what
            //that attempt sent
            var attempt = attemptRaw.Split(':');
            if (attempt.Length != 2)
                return await failAsync("the stored redirect attempt is unparseable (fail closed)");

            expectedAmount = attempt[0];
            expectedCurrency = attempt[1];
            expectedSource = "sent";
        }
        else
        {
            //fallback path: the echoed rnd is not among the issued nonces. This is expected when
            //the gateway returns its own response nonce instead of echoing ours; the hash already
            //authenticated every echoed field, so degrade to the order's own expected values
            //rather than failing closed
            await _logger.WarningAsync($"Intesa payment callback: echoed rnd '{result.Rnd}' is not among the issued nonces for order {order.CustomOrderNumber}. This is expected when the gateway returns its own response nonce rather than echoing ours; reconciliation is falling back to the order's own expected amount/currency (the response hash has already authenticated the echoed fields)");
            await AddOrderNoteAsync(order, $"Intesa payment: echoed rnd '{result.Rnd}' is not among the issued nonces (the gateway returned its own response nonce); reconciling against the order's expected amount/currency instead");

            var (recomputed, failureReason) = await ComputeAmountAndCurrencyAsync(order, settings);
            if (recomputed == null)
                return await failAsync($"the echoed rnd was unknown and the order's expected amount/currency could not be recomputed for the fallback check ({failureReason})");

            (expectedAmount, expectedCurrency) = recomputed.Value;
            expectedSource = "order's expected";
        }

        if (!decimal.TryParse(result.Amount, NumberStyles.Number, CultureInfo.InvariantCulture, out var echoedAmount))
            return await failAsync($"unparsable echoed amount '{result.Amount}'");

        //normalise the echo through the shared wire-format path (tolerates e.g. "10.0" vs "10.00")
        if (!string.Equals(FormatAmount(echoedAmount), expectedAmount, StringComparison.Ordinal))
            return await failAsync($"echoed amount '{result.Amount}' does not equal the {expectedSource} amount '{expectedAmount}'");

        if (!string.Equals(result.Currency, expectedCurrency, StringComparison.Ordinal))
            return await failAsync($"echoed currency '{result.Currency}' does not equal the {expectedSource} currency '{expectedCurrency}'");

        return true;
    }

    /// <summary>
    /// Records the transaction details on the order and marks it as paid through the standard
    /// order-processing workflow (which fires the whole paid pipeline including notifications)
    /// </summary>
    /// <param name="order">The order</param>
    /// <param name="result">The parsed callback</param>
    /// <returns>A task that represents the asynchronous operation</returns>
    protected virtual async Task MarkOrderAsPaidAsync(Order order, IntesaCallbackResult result)
    {
        order.AuthorizationTransactionId = result.TransId;
        order.AuthorizationTransactionCode = result.AuthCode;
        order.AuthorizationTransactionResult = $"Response={result.Response}; ProcReturnCode={result.ProcReturnCode}; mdStatus={result.MdStatus}; AuthCode={result.AuthCode}; HostRefNum={result.HostRefNum}";
        //these Order columns are contractually stored encrypted (see OrderProcessingService),
        //and the admin order page decrypts them unconditionally, so plaintext throws FormatException
        if (!string.IsNullOrEmpty(result.MaskedPan))
            order.MaskedCreditCardNumber = _encryptionService.EncryptText(result.MaskedPan);
        if (!string.IsNullOrEmpty(result.CardBrand))
            order.CardType = _encryptionService.EncryptText(result.CardBrand);
        await _orderService.UpdateOrderAsync(order);

        if (_orderProcessingService.CanMarkOrderAsPaid(order))
        {
            //flag the current request so that shipping plugins (Nop.Plugin.Shipping.Dexpress) do not
            //auto-create a shipment for the transient Pending -> Processing transition that the core
            //MarkOrderAsPaidAsync performs (and which the scope below reverts right afterwards);
            //the flag lives only for this request, so it never needs to be removed
            var httpContext = _httpContextAccessor.HttpContext;
            if (httpContext != null)
                httpContext.Items[IntesaDefaults.SuppressAutoShipmentCreationKey] = true;

            //the scope tells the plugin's OrderStatusChangedEvent consumer to revert the automatic
            //Pending -> Processing transition: the merchant wants the order status left untouched by payment
            using (IntesaOrderStatusScope.Suppress())
                await _orderProcessingService.MarkOrderAsPaidAsync(order);
            await AddOrderNoteAsync(order, $"Intesa payment: payment approved and order marked as paid. TransId={result.TransId}; AuthCode={result.AuthCode}; HostRefNum={result.HostRefNum}; mdStatus={result.MdStatus}; MaskedPan={result.MaskedPan}; CardBrand={result.CardBrand}");
            await _logger.InformationAsync($"Intesa payment: order {order.CustomOrderNumber} marked as paid. TransId={result.TransId}; AuthCode={result.AuthCode}");
        }
        else
        {
            await _logger.WarningAsync($"Intesa payment: callback approved order {order.CustomOrderNumber} but it cannot be marked as paid (current payment status: {order.PaymentStatus})");
            await AddOrderNoteAsync(order, "Intesa payment: payment approved by the gateway, but the order could not be marked as paid in its current state");
        }
    }

    #endregion
}
