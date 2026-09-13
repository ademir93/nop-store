using Nop.Services.ScheduleTasks;

namespace Nop.Plugin.Misc.DolibarrIntegration.Services;

/// <summary>
/// Represents a schedule task to synchronize products with Dolibarr
/// </summary>
public class SyncProductsTask : IScheduleTask
{
    #region Methods

    /// <summary>
    /// Executes a task
    /// </summary>
    /// <returns>A task that represents the asynchronous operation</returns>
    public Task ExecuteAsync()
    {
        return Task.CompletedTask;
    }

    #endregion
}
