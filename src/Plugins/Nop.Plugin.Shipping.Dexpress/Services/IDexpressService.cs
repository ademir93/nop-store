using Nop.Core.Domain.Catalog;
using Nop.Core.Domain.Common;
using Nop.Core.Domain.Orders;
using Nop.Core.Domain.Shipping;
using Nop.Plugin.Shipping.Dexpress.Domain;
using Nop.Plugin.Shipping.Dexpress.Dtos;
using Nop.Services.Shipping;

namespace Nop.Plugin.Shipping.Dexpress.Services;

public interface IDexpressService
{
    Task<GetShippingOptionResponse> GetRatesAsync(GetShippingOptionRequest shippingOptionRequest);
    Task<bool> SyncMunicipalityAsync();
    Task<bool> SyncTownsAsync();
    Task<bool> SyncStreetsAsync();
    Task<IList<Municipality>> GetAllMunicipalitiesAsync();
    Task<Municipality> GetMunicipalityByMIdAsync(int municipalityId);
    Task<IList<Town>> GetTownsByMunicipalityIdAsync(int municipalityId);
    Task<IList<Street>> GetStreetsByTownIdAsync(int townId);
    Task<string> GetShippmentCodeAsync();
    Task<Shipment> CreateDexpressShipmentAsync(Order order, int warehouseId, List<OrderItem> orderItems, List<Product> products);
    Task<AddShipmentResponse> AddShipmentAsync(AddShipmentRequest request, int orderId = 0);
    Task<CheckAddressResponse> CheckAddressAsync(CheckAddressRequest request, int orderId = 0);
    Task<DexpressNotifyEvent> InsertNotifyEventAsync(DexpressNotifyEvent notifyEvent);
    Task<IList<DexpressNotifyEvent>> GetNotifyEventsByOrderIdAsync(int orderId);
    Task ProcessNotifyEventAsync(DexpressNotifyEvent notifyEvent);
    Task<int> ReconcileUnprocessedNotifyEventsAsync(int maxEvents = 200);
    Task<bool> CheckIsOrderFlagByDexpress(IList<OrderNote> orderNotes);
    Task<DexpressOrder> GetDexpressOrderAsync(int orderId);
    Task<DexpressOrder> PostDexpressOrderAsync(DexpressOrder dexpressOrder);
    Task DeleteDexAddressAsync(DexAddress address);
    Task<DexAddress> GetDexAddressByIdAsync(int addressId);
    Task<DexAddress> GetDexAddressByAddressIdAsync(int addressId);
    Task InsertDexAddressAsync(DexAddress address);
    Task UpdateDexAddressAsync(DexAddress address);
    Task ApplyDexpressLocationAsync(Address address, int municipalityId, int townId, int streetId);
    Task PersistDexpressLocationFromFormAsync(Address address);
}
