using LinqToDB;
using Nop.Data;
using Nop.Plugin.Misc.DolibarrIntegration.Domain;
using Nop.Services.Logging;

namespace Nop.Plugin.Misc.DolibarrIntegration.Services;

/// <summary>
/// Represents the service to manage rows queued for delivery to Dolibarr
/// </summary>
public class PendingPushService
{
    #region Fields

    protected readonly DolibarrIntegrationSettings _dolibarrIntegrationSettings;
    protected readonly ILogger _logger;
    protected readonly IRepository<PendingPush> _repository;

    #endregion

    #region Ctor

    public PendingPushService(DolibarrIntegrationSettings dolibarrIntegrationSettings,
        ILogger logger,
        IRepository<PendingPush> repository)
    {
        _dolibarrIntegrationSettings = dolibarrIntegrationSettings;
        _logger = logger;
        _repository = repository;
    }

    #endregion

    #region Utilities

    /// <summary>
    /// Describe rows for a log entry: the order, the product, the quantity and, when queued that way, the
    /// reversal id and the size attribute
    /// </summary>
    /// <param name="pendingPushes">Pending push rows</param>
    /// <param name="includeAttempt">Whether to include each row's attempt count and next attempt</param>
    private static string DescribeRows(IEnumerable<PendingPush> pendingPushes, bool includeAttempt = false)
    {
        return string.Join("; ", pendingPushes.Select(pendingPush =>
        {
            //a row that is not persisted yet has no id to show
            var description = (pendingPush.Id > 0 ? $"id={pendingPush.Id} " : string.Empty) +
                $"type={pendingPush.MovementType} orderId={pendingPush.OrderId} " +
                $"orderItemId={pendingPush.OrderItemId} productId={pendingPush.ProductId} qty={pendingPush.Quantity}";

            if (!string.IsNullOrEmpty(pendingPush.ReversalId))
                description += $" reversalId={pendingPush.ReversalId}";

            if (!string.IsNullOrEmpty(pendingPush.Attribute))
                description += $" {pendingPush.Attribute}={pendingPush.AttributeValue}";

            if (includeAttempt)
                description += $" attempt={pendingPush.AttemptCount} nextAttemptOnUtc={pendingPush.NextAttemptOnUtc:O}";

            return description;
        }));
    }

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

    /// <summary>
    /// Compute the next moment (UTC) a failed row becomes eligible for another attempt
    /// </summary>
    /// <param name="attemptCount">The row's attempt count, already including the attempt that just failed</param>
    /// <param name="attemptedOnUtc">The date and time (UTC) of the attempt that just failed</param>
    /// <returns>The date and time (UTC) of the next eligible attempt</returns>
    protected DateTime ComputeNextAttemptOnUtc(int attemptCount, DateTime attemptedOnUtc)
    {
        var baseSeconds = _dolibarrIntegrationSettings.RetryBackoffBaseSeconds > 0
            ? _dolibarrIntegrationSettings.RetryBackoffBaseSeconds
            : DolibarrIntegrationDefaults.DefaultRetryBackoffBaseSeconds;
        var maxSeconds = _dolibarrIntegrationSettings.RetryBackoffMaxSeconds > 0
            ? _dolibarrIntegrationSettings.RetryBackoffMaxSeconds
            : DolibarrIntegrationDefaults.DefaultRetryBackoffMaxSeconds;

        //exponential backoff (base, 2x, 4x, ...), capped so a row that keeps failing is still retried at a
        //bounded rate rather than being pushed further and further out forever
        var delaySeconds = Math.Min(maxSeconds, baseSeconds * Math.Pow(2, attemptCount - 1));

        return attemptedOnUtc.AddSeconds(delaySeconds);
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

        await _logger.InformationAsync(
            $"Dolibarr queue: inserted {pendingPushes.Count} pending row(s): [{DescribeRows(pendingPushes)}]");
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
    /// Get whether a reversal has already been queued for an order under a given reversal id, in any
    /// state - used by the compensating-event consumers to stay idempotent when the triggering domain
    /// event (e.g. a return request update) fires more than once for the same underlying reversal
    /// </summary>
    /// <param name="orderId">Order id</param>
    /// <param name="reversalId">Reversal id</param>
    /// <returns>A task that represents the asynchronous operation. The task result contains true if already queued</returns>
    public async Task<bool> HasReversalAsync(int orderId, string reversalId)
    {
        return await _repository.Table
            .AnyAsync(pendingPush => pendingPush.OrderId == orderId && pendingPush.ReversalId == reversalId);
    }

    /// <summary>
    /// Get the quantity of a single order item already claimed by another reversal - pending delivery or
    /// already sent. Used before queuing a whole-order reversal (a cancellation or a full refund) so it
    /// only claims what a prior, narrower reversal (e.g. an accepted return of part of the line) has not
    /// already claimed; Dolibarr itself would otherwise refuse the whole call as over-reversing that line
    /// </summary>
    /// <param name="orderItemId">Order item id</param>
    /// <returns>A task that represents the asynchronous operation. The task result contains the claimed quantity</returns>
    public async Task<int> GetClaimedReversalQuantityAsync(int orderItemId)
    {
        return await _repository.Table
            .Where(pendingPush => pendingPush.OrderItemId == orderItemId
                && pendingPush.MovementTypeId == (int)PendingPushMovementType.Reversal
                && pendingPush.StateId != (int)PendingPushState.Failed)
            .SumAsync(pendingPush => (int?)pendingPush.Quantity) ?? 0;
    }

    /// <summary>
    /// Claim every eligible row of the oldest orders, up to a batch size, so no other drain run can claim
    /// the same rows until they are released by <see cref="MarkAsSentAsync"/> or <see cref="RecordFailedAttemptAsync"/>
    /// </summary>
    /// <param name="batchSize">Maximum number of distinct orders to include</param>
    /// <returns>A task that represents the asynchronous operation. The task result contains the claimed rows</returns>
    public async Task<IList<PendingPush>> ClaimPendingPushesForDrainAsync(int batchSize)
    {
        var now = DateTime.UtcNow;
        var leaseCutoff = now - DolibarrIntegrationDefaults.ClaimLeaseDuration;

        //select the batch by order, oldest first - grouping (rather than ordering a DISTINCT projection
        //directly by a column outside it) is what keeps this portable across the database engines nopCommerce
        //supports, where an ORDER BY column absent from a DISTINCT/GROUP BY projection is often rejected
        var orderIds = await _repository.Table
            .Where(pendingPush => pendingPush.StateId == (int)PendingPushState.Pending
                && (pendingPush.NextAttemptOnUtc == null || pendingPush.NextAttemptOnUtc <= now)
                && (pendingPush.ClaimToken == null || pendingPush.ClaimedOnUtc <= leaseCutoff))
            .GroupBy(pendingPush => pendingPush.OrderId)
            .OrderBy(group => group.Min(pendingPush => pendingPush.CreatedOnUtc))
            .Select(group => group.Key)
            .Take(batchSize)
            .ToListAsync();

        if (orderIds.Count == 0)
            return [];

        //claim every eligible row of those orders with a single atomic UPDATE. A second drain run - started
        //concurrently, or on another node - repeats the same selection and the same claim update; since this
        //update only touches rows still claimable, it wins none of the rows the first run already (and still
        //validly) claimed. A plain select-then-update here would leave a window where both runs read the rows
        //as pending and would both deliver (and both decrement stock for) the same sale
        var claimToken = Guid.NewGuid();
        await _repository.Table
            .Where(pendingPush => orderIds.Contains(pendingPush.OrderId)
                && pendingPush.StateId == (int)PendingPushState.Pending
                && (pendingPush.NextAttemptOnUtc == null || pendingPush.NextAttemptOnUtc <= now)
                && (pendingPush.ClaimToken == null || pendingPush.ClaimedOnUtc <= leaseCutoff))
            .Set(pendingPush => pendingPush.ClaimToken, claimToken)
            .Set(pendingPush => pendingPush.ClaimedOnUtc, now)
            .UpdateAsync();

        var claimed = await _repository.Table
            .Where(pendingPush => pendingPush.ClaimToken == claimToken)
            .ToListAsync();

        await _logger.InformationAsync(
            $"Dolibarr queue: claimed {claimed.Count} row(s) of {orderIds.Count} order(s) for delivery " +
            $"(batchSize={batchSize}, claimToken={claimToken}): [{DescribeRows(claimed)}]");

        return claimed;
    }

    /// <summary>
    /// Mark rows as sent, following a call Dolibarr confirmed (applied or already applied), and release their claim
    /// </summary>
    /// <param name="pendingPushes">Pending push rows</param>
    /// <returns>A task that represents the asynchronous operation</returns>
    public async Task MarkAsSentAsync(IList<PendingPush> pendingPushes)
    {
        await RecordAttemptAsync(pendingPushes, pendingPush =>
        {
            pendingPush.State = PendingPushState.Sent;
            pendingPush.LastError = null;
            pendingPush.NextAttemptOnUtc = null;
            pendingPush.ClaimToken = null;
            pendingPush.ClaimedOnUtc = null;
        });

        await _logger.InformationAsync(
            $"Dolibarr queue: marked {pendingPushes.Count} row(s) as sent: [{DescribeRows(pendingPushes, includeAttempt: true)}]");
    }

    /// <summary>
    /// Record a failed delivery attempt and release the rows' claim. A row that has not yet reached the
    /// configured attempt ceiling stays pending, eligible again after an exponential backoff delay; a row
    /// that has reached the ceiling is parked as failed and is no longer retried automatically
    /// </summary>
    /// <param name="pendingPushes">Pending push rows</param>
    /// <param name="error">The reason the attempt failed</param>
    /// <returns>A task that represents the asynchronous operation</returns>
    public async Task RecordFailedAttemptAsync(IList<PendingPush> pendingPushes, string error)
    {
        var maxAttempts = _dolibarrIntegrationSettings.MaxAttempts > 0
            ? _dolibarrIntegrationSettings.MaxAttempts
            : DolibarrIntegrationDefaults.DefaultMaxAttempts;

        await RecordAttemptAsync(pendingPushes, pendingPush =>
        {
            pendingPush.LastError = error;
            pendingPush.ClaimToken = null;
            pendingPush.ClaimedOnUtc = null;

            if (pendingPush.AttemptCount >= maxAttempts)
            {
                pendingPush.State = PendingPushState.Failed;
                pendingPush.NextAttemptOnUtc = null;
            }
            else
            {
                pendingPush.NextAttemptOnUtc = ComputeNextAttemptOnUtc(pendingPush.AttemptCount, pendingPush.LastAttemptOnUtc.Value);
            }
        });

        var parked = pendingPushes.Where(pendingPush => pendingPush.State == PendingPushState.Failed).ToList();
        var retrying = pendingPushes.Where(pendingPush => pendingPush.State != PendingPushState.Failed).ToList();

        if (retrying.Count > 0)
        {
            await _logger.WarningAsync(
                $"Dolibarr queue: delivery failed, {retrying.Count} row(s) will be retried after backoff (maxAttempts={maxAttempts}): " +
                $"[{DescribeRows(retrying, includeAttempt: true)}], error={error}");
        }

        if (parked.Count > 0)
        {
            await _logger.ErrorAsync(
                $"Dolibarr queue: delivery failed, {parked.Count} row(s) parked as failed after reaching maxAttempts={maxAttempts}, " +
                $"no automatic retry: [{DescribeRows(parked, includeAttempt: true)}], error={error}");
        }
    }

    /// <summary>
    /// Get the date and time (UTC) of the most recent successful push, or null if none has ever succeeded
    /// </summary>
    /// <returns>A task that represents the asynchronous operation. The task result contains the date and time, or null</returns>
    public async Task<DateTime?> GetLastSuccessfulPushOnUtcAsync()
    {
        return await _repository.Table
            .Where(pendingPush => pendingPush.StateId == (int)PendingPushState.Sent)
            .Select(pendingPush => pendingPush.LastAttemptOnUtc)
            .MaxAsync();
    }

    /// <summary>
    /// Get the number of rows currently pending delivery
    /// </summary>
    /// <returns>A task that represents the asynchronous operation. The task result contains the count</returns>
    public async Task<int> GetPendingCountAsync()
    {
        return await _repository.Table.CountAsync(pendingPush => pendingPush.StateId == (int)PendingPushState.Pending);
    }

    /// <summary>
    /// Get the number of rows parked as failed
    /// </summary>
    /// <returns>A task that represents the asynchronous operation. The task result contains the count</returns>
    public async Task<int> GetFailedCountAsync()
    {
        return await _repository.Table.CountAsync(pendingPush => pendingPush.StateId == (int)PendingPushState.Failed);
    }

    /// <summary>
    /// Get the most recently attempted rows parked as failed, together with their reason
    /// </summary>
    /// <param name="count">Maximum number of rows to return</param>
    /// <returns>A task that represents the asynchronous operation. The task result contains the rows</returns>
    public async Task<IList<PendingPush>> GetRecentFailuresAsync(int count)
    {
        return await _repository.Table
            .Where(pendingPush => pendingPush.StateId == (int)PendingPushState.Failed)
            //rows failed in the same drain run share one LastAttemptOnUtc (RecordAttemptAsync stamps the
            //whole batch at once) - break the tie by id so "most recent first" is deterministic
            .OrderByDescending(pendingPush => pendingPush.LastAttemptOnUtc)
            .ThenByDescending(pendingPush => pendingPush.Id)
            .Take(count)
            .ToListAsync();
    }

    /// <summary>
    /// Deliberately requeue every failed row of an order, resetting it to pending as if it had never been
    /// attempted; the next drain will pick it up
    /// </summary>
    /// <param name="orderId">Order id</param>
    /// <returns>A task that represents the asynchronous operation. The task result contains the number of rows requeued</returns>
    public async Task<int> RequeueFailedPushesByOrderIdAsync(int orderId)
    {
        var failedPushes = await _repository.GetAllAsync(query => query
            .Where(pendingPush => pendingPush.OrderId == orderId && pendingPush.StateId == (int)PendingPushState.Failed), null);

        if (failedPushes.Count == 0)
        {
            await _logger.InformationAsync($"Dolibarr queue: requeue requested for order {orderId}, but it has no rows parked as failed");

            return 0;
        }

        foreach (var pendingPush in failedPushes)
        {
            pendingPush.State = PendingPushState.Pending;
            pendingPush.AttemptCount = 0;
            pendingPush.NextAttemptOnUtc = null;
            pendingPush.ClaimToken = null;
            pendingPush.ClaimedOnUtc = null;
        }

        await _repository.UpdateAsync(failedPushes, publishEvent: false);

        await _logger.InformationAsync(
            $"Dolibarr queue: requeued {failedPushes.Count} failed row(s) of order {orderId} as pending: [{DescribeRows(failedPushes)}]");

        return failedPushes.Count;
    }

    #endregion
}
