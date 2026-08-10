namespace Nop.Plugin.Payments.Intesa.Services;

/// <summary>
/// Ambient marker scope that tells <see cref="Infrastructure.OrderStatusEventConsumer"/> that the current
/// async flow is the Intesa payment callback marking an order as paid, so the automatic
/// Pending -> Processing order status change made by the core should be reverted.
/// <para>
/// An <see cref="AsyncLocal{T}"/> is used deliberately instead of a scoped DI service:
/// <c>OrderProcessingService.SetOrderStatusAsync</c> publishes <c>OrderStatusChangedEvent</c>
/// synchronously (awaited inline) within the same async flow as the payment callback that calls
/// <c>MarkOrderAsPaidAsync</c>. AsyncLocal flows with the async execution context, so the flag set
/// here is guaranteed to be visible to the event consumer invoked further down that same call chain,
/// while remaining invisible to any other request/thread (e.g. an admin manually changing the status).
/// </para>
/// </summary>
public static class IntesaOrderStatusScope
{
    private static readonly AsyncLocal<bool> _suppressed = new();

    /// <summary>
    /// Gets a value indicating whether the automatic order status change is currently suppressed
    /// (i.e. we are inside the Intesa payment callback flow)
    /// </summary>
    public static bool IsSuppressed => _suppressed.Value;

    /// <summary>
    /// Enables suppression of the automatic order status change until the returned scope is disposed.
    /// The previous flag value is restored on dispose (rather than blindly reset to false), so nested
    /// scopes compose correctly.
    /// </summary>
    /// <returns>A disposable scope; dispose it to restore the previous state (safe to dispose multiple times)</returns>
    public static IDisposable Suppress()
    {
        var scope = new SuppressionScope(_suppressed.Value);
        _suppressed.Value = true;

        return scope;
    }

    /// <summary>
    /// Restores the previous suppression flag value on dispose
    /// </summary>
    private sealed class SuppressionScope : IDisposable
    {
        private readonly bool _previousValue;
        private bool _disposed;

        public SuppressionScope(bool previousValue)
        {
            _previousValue = previousValue;
        }

        public void Dispose()
        {
            //safe to call more than once; only the first call restores the previous value
            if (_disposed)
                return;

            _disposed = true;
            _suppressed.Value = _previousValue;
        }
    }
}
