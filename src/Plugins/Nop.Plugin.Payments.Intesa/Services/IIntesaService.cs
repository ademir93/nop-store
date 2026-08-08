using Microsoft.AspNetCore.Http;
using Nop.Core.Domain.Orders;
using Nop.Plugin.Payments.Intesa.Models;

namespace Nop.Plugin.Payments.Intesa.Services;

/// <summary>
/// Represents the NestPay 3D Pay Hosting gateway service (request building, hashing, response validation)
/// </summary>
public interface IIntesaService
{
    /// <summary>
    /// Builds the full set of hidden form fields (including the request hash) for the redirect to the
    /// bank-hosted payment page. Also persists the generated nonce and the exact amount/currency strings
    /// on the order (generic attributes) and adds an order note.
    /// </summary>
    /// <param name="order">The order being paid</param>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains the gateway URL and the form field dictionary
    /// </returns>
    Task<(string gatewayUrl, IDictionary<string, string> parameters)> CreateRedirectParametersAsync(Order order);

    /// <summary>
    /// Processes an okUrl/failUrl callback POSTed by the bank through the customer's browser:
    /// validates the response hash, matches the order, reconciles amount/currency/nonce,
    /// marks the order as paid on success and records order notes at every decision point.
    /// </summary>
    /// <param name="form">The raw POSTed form</param>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains the parsed callback outcome
    /// </returns>
    Task<IntesaCallbackResult> ProcessCallbackAsync(IFormCollection form);
}
