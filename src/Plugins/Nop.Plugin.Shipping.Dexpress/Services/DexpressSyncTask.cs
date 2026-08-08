using Nop.Services.ScheduleTasks;

namespace Nop.Plugin.Shipping.Dexpress.Services;

public class DexpressSyncTask : IScheduleTask
{
    private readonly IDexpressService _dexpressService;
    
    public DexpressSyncTask(IDexpressService dexpressService)
    {
        _dexpressService = dexpressService;
    }
    
    public async Task ExecuteAsync()
    {
        await _dexpressService.SyncMunicipalityAsync();
        await _dexpressService.SyncTownsAsync();
        await _dexpressService.SyncStreetsAsync();

        //the notify endpoint replies "OK" as soon as the event is stored, so D Express never re-sends an
        //event we failed to act on; this sweep is the only thing that picks those up. It self-limits and
        //logs per event, matching how the sync steps above swallow their own errors.
        await _dexpressService.ReconcileUnprocessedNotifyEventsAsync();
    }
}