using Nop.Data;
using Nop.Plugin.Misc.DolibarrIntegration.Domain;

namespace Nop.Plugin.Misc.DolibarrIntegration.Services;

/// <summary>
/// Represents the service to manage rows queued for delivery to Dolibarr
/// </summary>
public class PendingPushService
{
    #region Fields

    protected readonly IRepository<PendingPush> _repository;

    #endregion

    #region Ctor

    public PendingPushService(IRepository<PendingPush> repository)
    {
        _repository = repository;
    }

    #endregion

    #region Utilities

    /// <summary>
    /// Stamp an attempt (count and timestamp) on every row and apply the outcome-specific change
    /// </summary>
    /// <param name="pendingPushes">Pending push rows</param>
    /// <param name="applyOutcome">Callback that applies the outcome-specific change to a row</param>
    /// <returns>A task that represents the asynchronous operation</returns>
    protected async Task RecordAttemptAsync(IList<PendingPush> pendingPushes, Action<PendingPush> applyOutcome)
    {
        var attemptedOnUtc = DateTime.UtcNow;
        foreach (var pendingPush in pendingPushes)
        {
            pendingPush.AttemptCount++;
            pendingPush.LastAttemptOnUtc = attemptedOnUtc;
            applyOutcome(pendingPush);
        }

        await _repository.UpdateAsync(pendingPushes, publishEvent: false);
    }

    #endregion

    #region Methods

    /// <summary>
    /// Insert pending push rows
    /// </summary>
    /// <param name="pendingPushes">Pending push rows</param>
    /// <returns>A task that represents the asynchronous operation</returns>
    public async Task InsertPendingPushesAsync(IList<PendingPush> pendingPushes)
    {
        await _repository.InsertAsync(pendingPushes, publishEvent: false);
    }

    /// <summary>
    /// Get the pending rows of a single order
    /// </summary>
    /// <param name="orderId">Order id</param>
    /// <returns>A task that represents the asynchronous operation. The task result contains the pending rows</returns>
    public async Task<IList<PendingPush>> GetPendingPushesByOrderIdAsync(int orderId)
    {
        return await _repository.GetAllAsync(query => query
            .Where(pendingPush => pendingPush.OrderId == orderId && pendingPush.StateId == (int)PendingPushState.Pending), null);
    }

    /// <summary>
    /// Get every pending row of the oldest orders, up to a batch size, in a single round trip
    /// </summary>
    /// <param name="batchSize">Maximum number of distinct orders to include</param>
    /// <returns>A task that represents the asynchronous operation. The task result contains the pending rows</returns>
    public async Task<IList<PendingPush>> GetPendingPushesForDrainAsync(int batchSize)
    {
        //select the batch by order, oldest first - grouping (rather than ordering a DISTINCT projection
        //directly by a column outside it) is what keeps this portable across the database engines nopCommerce
        //supports, where an ORDER BY column absent from a DISTINCT/GROUP BY projection is often rejected
        var orderIds = await _repository.Table
            .Where(pendingPush => pendingPush.StateId == (int)PendingPushState.Pending)
            .GroupBy(pendingPush => pendingPush.OrderId)
            .OrderBy(group => group.Min(pendingPush => pendingPush.CreatedOnUtc))
            .Select(group => group.Key)
            .Take(batchSize)
            .ToListAsync();

        if (orderIds.Count == 0)
            return [];

        //one more round trip for every pending row of those orders, rather than one round trip per order
        return await _repository.Table
            .Where(pendingPush => orderIds.Contains(pendingPush.OrderId) && pendingPush.StateId == (int)PendingPushState.Pending)
            .ToListAsync();
    }

    /// <summary>
    /// Mark rows as sent, following a call Dolibarr confirmed (applied or already applied)
    /// </summary>
    /// <param name="pendingPushes">Pending push rows</param>
    /// <returns>A task that represents the asynchronous operation</returns>
    public async Task MarkAsSentAsync(IList<PendingPush> pendingPushes)
    {
        await RecordAttemptAsync(pendingPushes, pendingPush =>
        {
            pendingPush.State = PendingPushState.Sent;
            pendingPush.LastError = null;
        });
    }

    /// <summary>
    /// Record a failed delivery attempt; the rows stay pending for the next drain
    /// </summary>
    /// <param name="pendingPushes">Pending push rows</param>
    /// <param name="error">The reason the attempt failed</param>
    /// <returns>A task that represents the asynchronous operation</returns>
    public async Task RecordFailedAttemptAsync(IList<PendingPush> pendingPushes, string error)
    {
        await RecordAttemptAsync(pendingPushes, pendingPush => pendingPush.LastError = error);
    }

    #endregion
}
