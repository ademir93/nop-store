using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Newtonsoft.Json;
using Nop.Core;
using Nop.Core.Domain.Orders;
using Nop.Core.Domain.Payments;
using Nop.Plugin.Misc.DolibarrIntegration.Domain.Api.Reports;
using Nop.Plugin.Misc.DolibarrIntegration.Services;
using Nop.Services.Logging;

namespace Nop.Plugin.Misc.DolibarrIntegration.Controllers;

/// <summary>
/// Represents the read-only reports that Dolibarr asks for. Every action is a GET, needs the reports key
/// and returns no customer data
/// </summary>
/// <remarks>
/// Not based on the public store controllers on purpose: a caller is a server, so it must not be
/// redirected to a language or to a "store closed" page
/// </remarks>
public class DolibarrReportsController : Controller
{
    #region Fields

    private const int DefaultLimit = 50;
    private const int MaxLimit = 200;

    private readonly DolibarrIntegrationSettings _dolibarrIntegrationSettings;
    private readonly ILogger _logger;
    private readonly ShopReportService _shopReportService;

    #endregion

    #region Ctor

    public DolibarrReportsController(DolibarrIntegrationSettings dolibarrIntegrationSettings,
        ILogger logger,
        ShopReportService shopReportService)
    {
        _dolibarrIntegrationSettings = dolibarrIntegrationSettings;
        _logger = logger;
        _shopReportService = shopReportService;
    }

    #endregion

    #region Utilities

    /// <summary>
    /// Check the key of the reports, in a time that does not depend on how much of it is right
    /// </summary>
    /// <param name="key">Key sent by the caller</param>
    /// <returns>True when a key is configured and matches</returns>
    protected bool IsKeyValid(string key)
    {
        var expected = _dolibarrIntegrationSettings.ReportsKey;
        if (string.IsNullOrEmpty(key) || string.IsNullOrEmpty(expected) || expected.Length < DolibarrIntegrationDefaults.ReportsKeyMinLength)
            return false;

        return CryptographicOperations.FixedTimeEquals(SHA256.HashData(Encoding.UTF8.GetBytes(key)), SHA256.HashData(Encoding.UTF8.GetBytes(expected)));
    }

    /// <summary>
    /// Build a JSON answer that no proxy may keep
    /// </summary>
    protected IActionResult JsonAnswer(object data, int statusCode = 200)
    {
        Response.Headers.CacheControl = "no-store";

        return new ContentResult { Content = JsonConvert.SerializeObject(data), ContentType = MimeTypes.ApplicationJson, StatusCode = statusCode };
    }

    /// <summary>
    /// Build the answer to a wrong parameter
    /// </summary>
    protected IActionResult BadParameter(string message)
    {
        return JsonAnswer(new { error = message }, 400);
    }

    /// <summary>
    /// Read an optional day such as 2026-12-28
    /// </summary>
    protected static bool TryReadDay(string text, out DateOnly? day)
    {
        day = null;
        if (string.IsNullOrEmpty(text))
            return true;
        if (!DateOnly.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed)
            || parsed.Year is < 2000 or > 2999)
            return false;
        day = parsed;

        return true;
    }

    /// <summary>
    /// Read an optional name of an enumeration. Numbers are refused
    /// </summary>
    protected static bool TryReadName<T>(string text, out T? value) where T : struct, Enum
    {
        value = null;
        if (string.IsNullOrEmpty(text))
            return true;
        var name = Enum.GetNames<T>().FirstOrDefault(known => known.Equals(text, StringComparison.OrdinalIgnoreCase));
        if (name is null)
            return false;
        value = Enum.Parse<T>(name);

        return true;
    }

    #endregion

    #region Methods

    /// <summary>
    /// Refuse every call without the right key
    /// </summary>
    [NonAction]
    public override async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        if (!IsKeyValid(Request.Headers[DolibarrIntegrationDefaults.ReportsKeyHeader]))
        {
            context.Result = JsonAnswer(new { error = "Wrong or missing key" }, 401);

            return;
        }

        var executed = await next();
        if (executed.Exception is not null && !executed.ExceptionHandled)
        {
            await _logger.ErrorAsync($"Dolibarr report {Request.Path} failed", executed.Exception);
            executed.ExceptionHandled = true;
            executed.Result = JsonAnswer(new { error = "The report could not be built" }, 500);
        }
    }

    /// <summary>
    /// List orders, latest first
    /// </summary>
    [HttpGet]
    public async Task<IActionResult> Orders(string from, string to, string status, string payment_status, int? order_id, int page = 1, int limit = DefaultLimit)
    {
        if (!TryReadDay(from, out var fromDay) || !TryReadDay(to, out var toDay))
            return BadParameter("from and to must be days such as 2026-12-28");
        if (!TryReadName<OrderStatus>(status, out var orderStatus))
            return BadParameter($"status must be one of: {string.Join(", ", Enum.GetNames<OrderStatus>())}");
        if (!TryReadName<PaymentStatus>(payment_status, out var paymentStatus))
            return BadParameter($"payment_status must be one of: {string.Join(", ", Enum.GetNames<PaymentStatus>())}");
        if (!ModelState.IsValid || page is < 1 or > 1000000)
            return BadParameter("order_id, page and limit must be positive numbers");

        return JsonAnswer(await _shopReportService.GetOrdersAsync(fromDay, toDay, orderStatus, paymentStatus, order_id, page, Math.Clamp(limit, 1, MaxLimit)));
    }

    /// <summary>
    /// Add up the sales of a period
    /// </summary>
    [HttpGet]
    public async Task<IActionResult> Sales(string from, string to, string group_by)
    {
        if (!TryReadDay(from, out var fromDay) || !TryReadDay(to, out var toDay) || fromDay is null || toDay is null || fromDay > toDay)
            return BadParameter("from and to are required, as days such as 2026-12-28");
        if (!TryReadName<SalesGroupBy>(group_by, out var groupBy))
            return BadParameter("group_by must be day, month or product");

        return JsonAnswer(await _shopReportService.GetSalesAsync(fromDay.Value, toDay.Value, groupBy ?? SalesGroupBy.Day));
    }

    /// <summary>
    /// List the stock of the products
    /// </summary>
    [HttpGet]
    public async Task<IActionResult> Stock(int page = 1, int limit = MaxLimit)
    {
        if (!ModelState.IsValid || page is < 1 or > 1000000)
            return BadParameter("page and limit must be positive numbers");

        return JsonAnswer(await _shopReportService.GetStockAsync(page, Math.Clamp(limit, 1, MaxLimit)));
    }

    #endregion
}
