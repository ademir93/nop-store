using System.Diagnostics;
using Nop.Plugin.Misc.DolibarrIntegration.Domain;
using Nop.Plugin.Misc.DolibarrIntegration.Domain.Api.Orders;
using Nop.Plugin.Misc.DolibarrIntegration.Exceptions;
using Nop.Services.Logging;
using Nop.Services.ScheduleTasks;

namespace Nop.Plugin.Misc.DolibarrIntegration.Services;

/// <summary>
/// Represents a schedule task that drains rows queued for Dolibarr, in batches, and advances each row's
/// state only once Dolibarr has confirmed it
/// </summary>
public class DrainPendingPushesTask : IScheduleTask
{
    #region Fields

    protected readonly DolibarrHttpClient _dolibarrHttpClient;
    protected readonly DolibarrIntegrationSettings _dolibarrIntegrationSettings;
    protected readonly ILogger _logger;
    protected readonly PendingPushService _pendingPushService;

    #endregion

    #region Ctor

    public DrainPendingPushesTask(DolibarrHttpClient dolibarrHttpClient,
        DolibarrIntegrationSettings dolibarrIntegrationSettings,
        ILogger logger,
        PendingPushService pendingPushService)
    {
        _dolibarrHttpClient = dolibarrHttpClient;
        _dolibarrIntegrationSettings = dolibarrIntegrationSettings;
        _logger = logger;
        _pendingPushService = pendingPushService;
    }

    #endregion

    #region Utilities

    /// <summary>
    /// Deliver every pending sale row of a single order in one call, and advance their state accordingly
    /// </summary>
    /// <param name="orderId">Order id</param>
    /// <param name="pendingPushes">The order's pending sale rows; never empty</param>
    /// <returns>The asynchronous task whose result indicates how the order's rows were resolved</returns>
    protected async Task<DrainOutcome> DrainSaleAsync(int orderId, IList<PendingPush> pendingPushes)
    {
        var request = new OrderCompletedRequest
        {
            OrderId = orderId,
            Items = pendingPushes.Select(pendingPush => new OrderCompletedRequestItem
            {
                ProductId = pendingPush.ProductId,
                Attribute = pendingPush.Attribute,
                AttributeValue = pendingPush.AttributeValue,
                Quantity = pendingPush.Quantity
            }).ToList()
        };

        try
        {
            var response = await _dolibarrHttpClient.NotifyOrderCompletedAsync(request);
            await _pendingPushService.MarkAsSentAsync(pendingPushes);

            //a malformed or empty 2xx body deserializes to null rather than throwing; the call still
            //succeeded, so the rows are still sent - a null response only leaves the applied/already-applied
            //split (a pure counting distinction) undecidable, which defaults to "applied"
            return response?.AlreadyCompleted == true ? DrainOutcome.AlreadyApplied : DrainOutcome.Applied;
        }
        catch (DolibarrApiException exception)
        {
            //the transport already logged the failure with the order, its lines, the endpoint and the
            //status; here we only need to record the attempt against the rows
            await _pendingPushService.RecordFailedAttemptAsync(pendingPushes, exception.Message);

            return AllParked(pendingPushes) ? DrainOutcome.Parked : DrainOutcome.Failed;
        }
        catch (Exception exception)
        {
            //anything else (a database error, an unexpected bug) is unlogged so far - unlike
            //DolibarrApiException, nothing upstream has recorded it, and it must not abort the rest of
            //the batch just because this one order misbehaved
            await _logger.ErrorAsync($"Unexpected error draining Dolibarr order {orderId}", exception);
            await _pendingPushService.RecordFailedAttemptAsync(pendingPushes, exception.Message);

            return AllParked(pendingPushes) ? DrainOutcome.Parked : DrainOutcome.Failed;
        }
    }

    /// <summary>
    /// Deliver every pending reversal row queued under a single (order, reversal id) in one call, and
    /// advance their state accordingly
    /// </summary>
    /// <param name="orderId">Order id</param>
    /// <param name="reversalId">Reversal id every row in <paramref name="pendingPushes"/> shares</param>
    /// <param name="pendingPushes">The reversal's pending rows; never empty</param>
    /// <returns>The asynchronous task whose result indicates how the reversal's rows were resolved</returns>
    protected async Task<DrainOutcome> DrainReversalAsync(int orderId, string reversalId, IList<PendingPush> pendingPushes)
    {
        var request = new OrderReversalRequest
        {
            OrderId = orderId,
            ReversalId = reversalId,
            Items = pendingPushes.Select(pendingPush => new OrderReversalRequestItem
            {
                ProductId = pendingPush.ProductId,
                Quantity = pendingPush.Quantity
            }).ToList()
        };

        try
        {
            var response = await _dolibarrHttpClient.NotifyOrderReversalAsync(request);
            await _pendingPushService.MarkAsSentAsync(pendingPushes);

            return response?.AlreadyReversed == true ? DrainOutcome.AlreadyApplied : DrainOutcome.Applied;
        }
        catch (DolibarrApiException exception)
        {
            await _pendingPushService.RecordFailedAttemptAsync(pendingPushes, exception.Message);

            return AllParked(pendingPushes) ? DrainOutcome.Parked : DrainOutcome.Failed;
        }
        catch (Exception exception)
        {
            await _logger.ErrorAsync($"Unexpected error draining Dolibarr reversal {reversalId} for order {orderId}", exception);
            await _pendingPushService.RecordFailedAttemptAsync(pendingPushes, exception.Message);

            return AllParked(pendingPushes) ? DrainOutcome.Parked : DrainOutcome.Failed;
        }
    }

    /// <summary>
    /// Check whether a failed attempt parked every row of the order as failed (attempt ceiling reached)
    /// rather than leaving them pending for a backed-off retry
    /// </summary>
    /// <param name="pendingPushes">The order's pending rows, after <see cref="PendingPushService.RecordFailedAttemptAsync"/> ran</param>
    private static bool AllParked(IList<PendingPush> pendingPushes)
    {
        return pendingPushes.All(pendingPush => pendingPush.State == PendingPushState.Failed);
    }

    #endregion

    #region Methods

    /// <summary>
    /// Executes the task: drains a batch of pending orders to Dolibarr
    /// </summary>
    /// <returns>A task that represents the asynchronous operation</returns>
    public async Task ExecuteAsync()
    {
        if (!DolibarrHttpClient.IsConfigured(_dolibarrIntegrationSettings))
        {
            await _logger.InformationAsync(
                $"Dolibarr drain skipped: integration is not configured (enabled={_dolibarrIntegrationSettings.Enabled}, " +
                $"urlValid={DolibarrHttpClient.IsValidBaseUrl(_dolibarrIntegrationSettings.Url, out _)})");

            return;
        }

        var stopwatch = Stopwatch.StartNew();

        var batchSize = _dolibarrIntegrationSettings.DrainBatchSize > 0
            ? _dolibarrIntegrationSettings.DrainBatchSize
            : DolibarrIntegrationDefaults.DefaultDrainBatchSize;

        var pendingPushes = await _pendingPushService.ClaimPendingPushesForDrainAsync(batchSize);
        if (pendingPushes.Count == 0)
        {
            await _logger.InformationAsync($"Dolibarr drain idle: no rows eligible for delivery (batchSize={batchSize})");

            return;
        }

        var orderGroups = pendingPushes.GroupBy(pendingPush => pendingPush.OrderId).ToList();

        await _logger.InformationAsync(
            $"Dolibarr drain started: rows={pendingPushes.Count}, orders={orderGroups.Count}, batchSize={batchSize}");

        var applied = 0;
        var alreadyApplied = 0;
        var failed = 0;
        var parked = 0;
        var reversalApplied = 0;
        var reversalAlreadyApplied = 0;
        var reversalFailed = 0;
        var reversalParked = 0;

        foreach (var orderGroup in orderGroups)
        {
            //a single order can carry both a still-pending sale and a reversal at once (e.g. cancelled
            //before the sale was ever drained) - each is its own call to Dolibarr, grouped by movement
            //type and, for a reversal, by the reversal id it was queued under
            var pushGroups = orderGroup.GroupBy(pendingPush => (pendingPush.MovementType, pendingPush.ReversalId)).ToList();

            foreach (var pushGroup in pushGroups)
            {
                if (pushGroup.Key.MovementType == PendingPushMovementType.Sale)
                {
                    switch (await DrainSaleAsync(orderGroup.Key, pushGroup.ToList()))
                    {
                        case DrainOutcome.Applied:
                            applied++;
                            break;
                        case DrainOutcome.AlreadyApplied:
                            alreadyApplied++;
                            break;
                        case DrainOutcome.Failed:
                            failed++;
                            break;
                        case DrainOutcome.Parked:
                            parked++;
                            break;
                    }
                }
                else
                {
                    switch (await DrainReversalAsync(orderGroup.Key, pushGroup.Key.ReversalId, pushGroup.ToList()))
                    {
                        case DrainOutcome.Applied:
                            reversalApplied++;
                            break;
                        case DrainOutcome.AlreadyApplied:
                            reversalAlreadyApplied++;
                            break;
                        case DrainOutcome.Failed:
                            reversalFailed++;
                            break;
                        case DrainOutcome.Parked:
                            reversalParked++;
                            break;
                    }
                }
            }
        }

        await _logger.InformationAsync(
            $"Dolibarr drain completed: batchSize={orderGroups.Count}, applied={applied}, alreadyApplied={alreadyApplied}, failed={failed}, parked={parked}, " +
            $"reversalApplied={reversalApplied}, reversalAlreadyApplied={reversalAlreadyApplied}, reversalFailed={reversalFailed}, reversalParked={reversalParked}, " +
            $"elapsedMs={stopwatch.ElapsedMilliseconds}");
    }

    #endregion

    #region Nested types

    /// <summary>
    /// Represents how a single order's drain attempt was resolved
    /// </summary>
    protected enum DrainOutcome
    {
        /// <summary>
        /// Dolibarr applied the movement for the first time
        /// </summary>
        Applied,

        /// <summary>
        /// Dolibarr reported the order as already completed; no stock moved again
        /// </summary>
        AlreadyApplied,

        /// <summary>
        /// The call failed; the rows remain pending for a backed-off retry
        /// </summary>
        Failed,

        /// <summary>
        /// The call failed and the attempt ceiling was reached; the rows are parked as failed and are no
        /// longer retried automatically
        /// </summary>
        Parked
    }

    #endregion
}
