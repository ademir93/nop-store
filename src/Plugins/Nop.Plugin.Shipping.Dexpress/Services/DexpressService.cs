using System.Globalization;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Http;
using Nop.Core;
using Nop.Core.Domain.Catalog;
using Nop.Core.Domain.Common;
using Nop.Core.Domain.Orders;
using Nop.Core.Domain.Payments;
using Nop.Core.Domain.Shipping;
using Nop.Data;
using Nop.Plugin.Shipping.Dexpress.Domain;
using Nop.Plugin.Shipping.Dexpress.Dtos;
using Nop.Services.Common;
using Nop.Services.Customers;
using Nop.Services.Logging;
using Nop.Services.Orders;
using Nop.Services.Shipping;
using NUglify.Helpers;

namespace Nop.Plugin.Shipping.Dexpress.Services;

public class DexpressService : IDexpressService
{
    private readonly ILogger _logger;
    private readonly IRepository<Municipality> _municipalityRepository;
    private readonly IRepository<Town> _townRepository;
    private readonly IRepository<Street> _streetRepository;
    private readonly DexpressSettings _dexpressSettings;
    private readonly IRepository<Shipment> _shipmentRepository;
    private readonly IRepository<DexpressOrder> _orderRepository;
    private readonly IShipmentService _shipmentService;
    private readonly IRepository<DexAddress> _dexAddressRepository;
    private readonly IRepository<DexpressApiLog> _apiLogRepository;
    private readonly IRepository<DexpressNotifyEvent> _notifyEventRepository;
    private readonly ICustomerService _customerService;
    private readonly IAddressService _addressService;
    private readonly IOrderService _orderService;
    private readonly IOrderProcessingService _orderProcessingService;
    private readonly DexpressMessageService _dexpressMessageService;
    private readonly IHttpContextAccessor _httpContextAccessor;

    private string _dexApiUrl;
    private string _username;
    private string _password;
    private string _dateDex;
    private string _prefix;
    private int _rangeFrom;
    private int _rangeTo;
    
    public DexpressService(
        ILogger logger,
        IRepository<Municipality> municipalityRepository,
        IRepository<Town> townRepository,
        IRepository<Street> streetRepository,
        DexpressSettings dexpressSettings,
        IRepository<Shipment> shipmentRepository,
        IRepository<DexpressOrder> orderRepository,
        IShipmentService shipmentService,
        IRepository<DexAddress> dexAddressRepository,
        IRepository<DexpressApiLog> apiLogRepository,
        IRepository<DexpressNotifyEvent> notifyEventRepository,
        ICustomerService customerService,
        IAddressService addressService,
        IOrderService orderService,
        IOrderProcessingService orderProcessingService,
        DexpressMessageService dexpressMessageService,
        IHttpContextAccessor httpContextAccessor
        )
    {
        _logger = logger;
        _municipalityRepository = municipalityRepository;
        _townRepository = townRepository;
        _streetRepository = streetRepository;
        _dexpressSettings = dexpressSettings;
        _shipmentRepository = shipmentRepository;
        _orderRepository = orderRepository;
        _shipmentService = shipmentService;
        _dexAddressRepository = dexAddressRepository;
        _apiLogRepository = apiLogRepository;
        _notifyEventRepository = notifyEventRepository;
        _customerService = customerService;
        _addressService = addressService;
        _orderService = orderService;
        _orderProcessingService = orderProcessingService;
        _dexpressMessageService = dexpressMessageService;
        _httpContextAccessor = httpContextAccessor;

        _dexApiUrl = _dexpressSettings.ApiUrl;
        _username = _dexpressSettings.Username;
        _password = _dexpressSettings.Password;
        _dateDex = _dexpressSettings.Datetime;
    }
    
    public virtual async Task<GetShippingOptionResponse> GetRatesAsync(GetShippingOptionRequest shippingOptionRequest)
    {
        var response = new GetShippingOptionResponse();

        //get regular rates
        var (shippingOptions, error) = await GetShippingOptionsAsync(shippingOptionRequest);
        response.ShippingOptions.Add(shippingOptions);

        if (!string.IsNullOrEmpty(error))
            response.Errors.Add(error);

        return response;
    }

    private async Task<(ShippingOption shippingOptions, string error)> GetShippingOptionsAsync(GetShippingOptionRequest shippingOptionRequest,
        bool saturdayDelivery = false)
    {
        try
        {
            var shippingOptions = new ShippingOption();
            shippingOptions.Name = DexpressDefaults.SystemName;
            shippingOptions.TransitDays = 1;
            shippingOptions.DisplayOrder = 0;
            shippingOptions.Description = string.Empty;
            shippingOptions.Rate = _dexpressSettings.ShippingPrice; //flat shipping price from plugin settings

            return (shippingOptions, "");
        }
        catch (Exception exception)
        {
            //log errors
            var message = $"Error while getting Dex rates{Environment.NewLine}{exception.Message}";
            await _logger.ErrorAsync(message, exception, shippingOptionRequest.Customer);

            return (new ShippingOption(), message);
        }
    }

    public async Task<string> GetShippmentCodeAsync()
    {   
        string prefix = _dexpressSettings.Prefix ?? string.Empty;
        int rangeFrom = _dexpressSettings.RangeFrom;
        int rangeTo = _dexpressSettings.RangeTo;

        const int totalLength = 12;
        int numericLength = totalLength - prefix.Length;
        if (numericLength <= 0)
        {
            await _logger.ErrorAsync("Invalid prefix length for shipment code.");
            return null;
        }

        // get latest matching tracking number (string ordering works because numeric part is zero-padded)
        var lastTracking = _shipmentRepository.Table
            .Where(s => !string.IsNullOrEmpty(s.TrackingNumber)
                        && s.TrackingNumber.StartsWith(prefix)
                        && s.TrackingNumber.Length == totalLength)
            .OrderByDescending(s => s.TrackingNumber)
            .Select(s => s.TrackingNumber)
            .FirstOrDefault();

        int nextNumber;
        if (!string.IsNullOrEmpty(lastTracking))
        {
            var numericPartStr = lastTracking.Substring(prefix.Length);
            if (!int.TryParse(numericPartStr, NumberStyles.None, CultureInfo.InvariantCulture, out var lastNum))
            {
                await _logger.ErrorAsync("Failed to parse numeric part of last tracking number.");
                return null;
            }

            nextNumber = lastNum + 1;
        }
        else
        {
            nextNumber = rangeFrom;
        }

        if (nextNumber > rangeTo)
        {
            await _logger.ErrorAsync($"Shipment number exceeded configured range: {rangeTo}.");
            return null;
        }

        var numericPart = nextNumber.ToString(CultureInfo.InvariantCulture).PadLeft(numericLength, '0');
        return prefix + numericPart;
    }

    public async Task<Shipment> CreateDexpressShipmentAsync(Order order, int warehouseId, List<OrderItem> orderItems, List<Product> products)
    {
        var dateTimeNow = DateTime.UtcNow;
        var trackingNumber = await GetShippmentCodeAsync();
        if (string.IsNullOrEmpty(trackingNumber))
            return null;

        var shipment = new Shipment
        {
            OrderId = order.Id,
            TrackingNumber = trackingNumber,
            TotalWeight = null,
            AdminComment = null,
            CreatedOnUtc = dateTimeNow,
        };

        await _shipmentRepository.InsertAsync(shipment);

        if (shipment.Id <= 0)
            return null;

        //one shipment item per order item so the shipment mirrors the order exactly
        var shipmentItems = orderItems.Select(orderItem =>
        {
            var product = products.FirstOrDefault(p => p.Id == orderItem.ProductId);
            return new ShipmentItem
            {
                ShipmentId = shipment.Id,
                OrderItemId = orderItem.Id,
                WarehouseId = product?.WarehouseId ?? warehouseId,
                Quantity = orderItem.Quantity
            };
        }).ToList();

        foreach (var item in shipmentItems)
        {
            await _shipmentService.InsertShipmentItemAsync(item);
        }

        //register the shipment with Dexpress (POST AddShipment)
        await SendShipmentToDexpressAsync(order, orderItems, products, shipment, trackingNumber);

        return shipment;
    }

    /// <summary>
    /// Builds the AddShipment request for a locally-created shipment and POSTs it to Dexpress.
    /// On success the returned Dexpress shipment id is stored on the shipment; on failure an order
    /// note is added. This never throws - the local shipment is always kept.
    /// </summary>
    private async Task SendShipmentToDexpressAsync(Order order, List<OrderItem> orderItems, List<Product> products, Shipment shipment, string trackingNumber)
    {
        try
        {
            //compute total mass in grams for this warehouse group
            var massGrams = 0;
            foreach (var orderItem in orderItems)
            {
                var product = products.FirstOrDefault(p => p.Id == orderItem.ProductId);
                if (product != null)
                    massGrams += (int)(product.Weight * orderItem.Quantity * 1000); //Product.Weight is in kg
            }

            if (massGrams <= 0)
                massGrams = DexpressDefaults.DefaultMassGrams;

            //short content summary from distinct product names (truncated)
            var content = string.Join(", ", products.Where(p => p != null).Select(p => p.Name).Distinct());
            if (content.Length > 100)
                content = content[..100];

            //resolve the recipient (Primalac) from the order's shipping address
            if (order.ShippingAddressId == null)
            {
                await _logger.ErrorAsync($"Dexpress AddShipment skipped: order {order.Id} has no shipping address.");
                await AddOrderNoteAsync(order.Id, "Dexpress AddShipment failed: order has no shipping address.");
                return;
            }

            var shippingAddress = await _addressService.GetAddressByIdAsync(order.ShippingAddressId.Value);
            if (shippingAddress == null)
            {
                await _logger.ErrorAsync($"Dexpress AddShipment skipped: shipping address {order.ShippingAddressId} not found for order {order.Id}.");
                await AddOrderNoteAsync(order.Id, "Dexpress AddShipment failed: shipping address not found.");
                return;
            }

            //resolve recipient town/street ids (handles the cloned-snapshot address problem - see below)
            var (rTownId, rAddress, rAddressNum) = await ResolveRecipientLocationAsync(order, shippingAddress);
            if (rTownId <= 0)
            {
                //never send an invalid shipment with TownID 0
                await _logger.ErrorAsync($"Dexpress AddShipment skipped: could not resolve recipient town id for order {order.Id}.");
                await AddOrderNoteAsync(order.Id, "Dexpress AddShipment failed: could not resolve recipient Dexpress town id.");
                return;
            }

            var recipientName = $"{shippingAddress.FirstName} {shippingAddress.LastName}".Trim();
            var recipientPhone = NormalizePhone(shippingAddress.PhoneNumber);

            //cash-on-delivery (otkupnina) handling
            var isCod = order.PaymentMethodSystemName == "Payments.CashOnDelivery";
            //ASSUMPTION: the money unit for BuyOut/Value (RSD dinars vs para) is NOT confirmed with Dexpress.
            //We currently send whole dinars (cast of OrderTotal). Confirm the expected unit against the API docs.
            var buyOut = isCod ? (int)order.OrderTotal : 0;

            //ASSUMPTION (MVP): the client (C*) and pickup (Pu*) blocks use the same Sender* settings.
            //Split these into separate configuration if the account holder and the physical pickup location differ.
            var request = new AddShipmentRequest
            {
                //client / account holder (Nalogodavac)
                CClientID = _dexpressSettings.CClientId,
                CName = _dexpressSettings.SenderName,
                CAddress = _dexpressSettings.SenderAddress,
                CAddressNum = _dexpressSettings.SenderAddressNum,
                CTownID = _dexpressSettings.SenderTownId,
                CCName = _dexpressSettings.SenderContactName,
                CCPhone = _dexpressSettings.SenderContactPhone,

                //pickup location (Pošiljalac)
                PuClientID = _dexpressSettings.CClientId,
                PuName = _dexpressSettings.SenderName,
                PuAddress = _dexpressSettings.SenderAddress,
                PuAddressNum = _dexpressSettings.SenderAddressNum,
                PuTownID = _dexpressSettings.SenderTownId,
                PuCName = _dexpressSettings.SenderContactName,
                PuCPhone = _dexpressSettings.SenderContactPhone,

                //recipient (Primalac = the customer)
                RClientID = "",
                RName = recipientName,
                RAddress = rAddress,
                RAddressNum = rAddressNum,
                RTownID = rTownId,
                RCName = recipientName,
                RCPhone = recipientPhone,

                //shipment options
                DlTypeID = _dexpressSettings.DeliveryTypeId,
                PaymentBy = _dexpressSettings.PaymentBy,
                PaymentType = _dexpressSettings.PaymentType,
                BuyOut = buyOut,
                BuyOutFor = 0,
                BuyOutAccount = isCod ? _dexpressSettings.BuyOutAccount : "",
                Value = 0,
                Content = string.IsNullOrEmpty(content) ? "-" : content,
                Mass = massGrams,
                Note = "",
                ReferenceID = string.IsNullOrEmpty(order.CustomOrderNumber) ? order.Id.ToString() : order.CustomOrderNumber,
                ReturnDoc = DexpressDefaults.ReturnDoc,
                //PackageList: single package = the tracking code generated from this plugin's number range
                PackageList = new List<AddShipmentPackage>
                {
                    new() { Code = trackingNumber, Mass = massGrams }
                }
            };

            //validate the recipient address with Dexpress before creating the shipment
            var checkAddress = await CheckAddressAsync(new CheckAddressRequest
            {
                RName = recipientName,
                RAddress = rAddress,
                RAddressNum = rAddressNum,
                RTownID = rTownId,
                RCName = recipientName,
                RCPhone = recipientPhone
            }, order.Id);

            if (!checkAddress.IsValid)
            {
                //do not send an AddShipment for an address Dexpress has rejected
                await _logger.ErrorAsync($"Dexpress AddShipment skipped: address check failed for order {order.Id}: {checkAddress.Message}");
                await AddOrderNoteAsync(order.Id, $"Dexpress AddShipment failed: address check rejected ({checkAddress.Message}).");
                return;
            }

            var response = await AddShipmentAsync(request, order.Id);

            if (response is { IsSuccess: true })
            {
                //store the returned Dexpress shipment id on the local shipment for traceability
                shipment.AdminComment = $"Dexpress SmID: {response.SmID}";
                await _shipmentService.UpdateShipmentAsync(shipment);
            }
            else
            {
                var error = response?.ErrorMessage ?? response?.Error ?? "unknown error";
                await AddOrderNoteAsync(order.Id, $"Dexpress AddShipment failed: {error}");
                //TODO: there is no retry mechanism in this MVP. A failed AddShipment must be re-sent manually.
            }
        }
        catch (Exception ex)
        {
            //never let a Dexpress failure break local shipment creation
            await _logger.ErrorAsync($"Dexpress AddShipment error for order {order.Id}: {ex.Message}", ex);
            await AddOrderNoteAsync(order.Id, $"Dexpress AddShipment failed: {ex.Message}");
        }
    }

    /// <summary>
    /// Resolves the recipient's Dexpress town id and street name/number for the AddShipment request.
    /// order.ShippingAddressId is a CLONED snapshot whose Id differs from the customer's saved address
    /// that owns the DexAddress row, so several fallbacks are attempted in order.
    /// </summary>
    private async Task<(int townId, string address, string addressNum)> ResolveRecipientLocationAsync(Order order, Address shippingAddress)
    {
        //(a) direct match on the snapshot address id
        var dexAddress = _dexAddressRepository.Table.FirstOrDefault(a => a.AddressId == order.ShippingAddressId.Value);
        var sourceAddress = shippingAddress;

        //(b) fall back to the customer's saved addresses, matching on the address fields
        if (dexAddress == null)
        {
            var customerAddresses = await _customerService.GetAddressesByCustomerIdAsync(order.CustomerId);
            var matched = customerAddresses.FirstOrDefault(a =>
                string.Equals(a.Address1, shippingAddress.Address1, StringComparison.OrdinalIgnoreCase)
                && string.Equals(a.ZipPostalCode, shippingAddress.ZipPostalCode, StringComparison.OrdinalIgnoreCase)
                && string.Equals(a.City, shippingAddress.City, StringComparison.OrdinalIgnoreCase)
                && (string.IsNullOrEmpty(shippingAddress.PhoneNumber)
                    || string.Equals(a.PhoneNumber, shippingAddress.PhoneNumber, StringComparison.OrdinalIgnoreCase)));

            if (matched != null)
            {
                dexAddress = _dexAddressRepository.Table.FirstOrDefault(a => a.AddressId == matched.Id);
                if (dexAddress != null)
                    sourceAddress = matched;
            }
        }

        //(c) DexAddress found: use its Dexpress ids
        if (dexAddress != null)
        {
            //The customer address form captures the street NAME via the Dexpress Street dropdown
            //(StreetId -> Street.Name) and the "Broj" (house number) in Address1. Note that
            //ApplyDexpressLocationAsync stores Address1 as "{StreetName} {Broj}" (a full street line, so the
            //address passes core validation), so RAddress = resolved Street.Name and RAddressNum = the bare
            //number recovered by stripping that street-name prefix from Address1. If the street name cannot
            //be resolved we fall back to Address1 as the street and Address2 as the number.
            var streetName = _streetRepository.Table.FirstOrDefault(s => s.SId == dexAddress.StreetId)?.Name;
            if (!string.IsNullOrEmpty(streetName))
            {
                var line = (sourceAddress.Address1 ?? string.Empty).Trim();
                var number = line.StartsWith(streetName, StringComparison.OrdinalIgnoreCase)
                    ? line[streetName.Length..].Trim()
                    : line;
                return (dexAddress.TownId, streetName, number);
            }

            return (dexAddress.TownId, sourceAddress.Address1 ?? string.Empty, sourceAddress.Address2 ?? string.Empty);
        }

        //(d) no DexAddress: try to match a Dexpress town by name/dname to the address City
        var town = _townRepository.Table.FirstOrDefault(t =>
            (t.Name != null && t.Name.ToLower() == (shippingAddress.City ?? string.Empty).ToLower())
            || (t.DName != null && t.DName.ToLower() == (shippingAddress.City ?? string.Empty).ToLower()));

        if (town != null)
        {
            await _logger.WarningAsync($"Dexpress AddShipment: DexAddress ids unavailable for order {order.Id}; resolved town by city name '{shippingAddress.City}'.");
            return (town.TId, shippingAddress.Address1 ?? string.Empty, shippingAddress.Address2 ?? string.Empty);
        }

        //(e) nothing resolved
        return (0, shippingAddress.Address1 ?? string.Empty, shippingAddress.Address2 ?? string.Empty);
    }

    /// <summary>
    /// Validates a recipient address against the Dexpress "data/checkaddress" endpoint.
    /// The API returns a (JSON-quoted) string: "OK" (production) or "TEST" (test username) on success,
    /// otherwise an error description. Never throws - failures are returned on the response object.
    /// </summary>
    public async Task<CheckAddressResponse> CheckAddressAsync(CheckAddressRequest request, int orderId = 0)
    {
        //endpoint path mirrors AddShipment: "data/checkaddress" appended to the configured ApiUrl
        var endpoint = $"{_dexApiUrl}/data/checkaddress";

        //rely on the [JsonPropertyName] attributes for the exact field names - do NOT apply a camelCase policy
        var jsonOptions = new JsonSerializerOptions
        {
            PropertyNamingPolicy = null,
            DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull
        };

        //serialize up-front so the exact payload sent to Dexpress can be logged (the Basic-auth header is NOT logged)
        var payload = JsonSerializer.Serialize(request, jsonOptions);

        try
        {
            using var httpClient = new HttpClient();
            var credentials = Convert.ToBase64String(Encoding.ASCII.GetBytes($"{this._username}:{this._password}"));
            httpClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Basic", credentials);

            //log the full endpoint and the exact payload before sending
            await _logger.InformationAsync(
                $"Dexpress CheckAddress request.{Environment.NewLine}Endpoint: POST {endpoint}{Environment.NewLine}Payload: {payload}");

            using var content = new StringContent(payload, Encoding.UTF8, "application/json");
            var httpResponse = await httpClient.PostAsync(endpoint, content);
            var body = await httpResponse.Content.ReadAsStringAsync();

            //always log the full response (status + body) so nothing is lost when the shape differs
            await _logger.InformationAsync(
                $"Dexpress CheckAddress response.{Environment.NewLine}Endpoint: POST {endpoint}{Environment.NewLine}Status: {(int)httpResponse.StatusCode}{Environment.NewLine}Response: {body}");

            //persist the transaction (request + response) to the Dexpress API log table
            await LogTransactionAsync(orderId, "CheckAddress", endpoint, payload, (int)httpResponse.StatusCode, body);

            //the body is a JSON string literal (e.g. "OK"); unwrap it, falling back to the trimmed raw body
            var message = body;
            if (!string.IsNullOrWhiteSpace(body))
            {
                try
                {
                    message = JsonSerializer.Deserialize<string>(body, jsonOptions);
                }
                catch (JsonException)
                {
                    message = body.Trim().Trim('"');
                }
            }

            var isValid = httpResponse.IsSuccessStatusCode
                && (string.Equals(message, "OK", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(message, "TEST", StringComparison.OrdinalIgnoreCase));

            if (!isValid)
                await _logger.ErrorAsync($"Dexpress CheckAddress rejected: {message}");

            return new CheckAddressResponse
            {
                IsValid = isValid,
                Message = message,
                RawResponse = body
            };
        }
        catch (Exception ex)
        {
            //log the full endpoint and payload alongside the error so the failed request can be inspected
            await _logger.ErrorAsync(
                $"Dexpress CheckAddress request error.{Environment.NewLine}Endpoint: POST {endpoint}{Environment.NewLine}Payload: {payload}{Environment.NewLine}Error: {ex.Message}",
                ex);
            //record the failed transaction (no HTTP status code was received)
            await LogTransactionAsync(orderId, "CheckAddress", endpoint, payload, null, ex.Message);
            return new CheckAddressResponse { IsValid = false, Message = ex.Message, RawResponse = null };
        }
    }

    public async Task<AddShipmentResponse> AddShipmentAsync(AddShipmentRequest request, int orderId = 0)
    {
        //endpoint path confirmed by the store owner: "data/addshipment" appended to the configured ApiUrl
        var endpoint = $"{_dexApiUrl}/data/addshipment";

        //rely on the [JsonPropertyName] attributes for the exact field names - do NOT apply a camelCase policy
        var jsonOptions = new JsonSerializerOptions
        {
            PropertyNamingPolicy = null,
            DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull
        };

        //serialize up-front so the exact payload sent to Dexpress can be logged (the Basic-auth header is NOT logged)
        var payload = JsonSerializer.Serialize(request, jsonOptions);

        try
        {
            using var httpClient = new HttpClient();
            var credentials = Convert.ToBase64String(Encoding.ASCII.GetBytes($"{this._username}:{this._password}"));
            httpClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Basic", credentials);

            //log the full endpoint and the exact payload before sending
            await _logger.InformationAsync(
                $"Dexpress AddShipment request.{Environment.NewLine}Endpoint: POST {endpoint}{Environment.NewLine}Payload: {payload}");

            using var content = new StringContent(payload, Encoding.UTF8, "application/json");
            var httpResponse = await httpClient.PostAsync(endpoint, content);
            var body = await httpResponse.Content.ReadAsStringAsync();

            //always log the full response (status + body) so nothing is lost when the shape differs
            await _logger.InformationAsync(
                $"Dexpress AddShipment response.{Environment.NewLine}Endpoint: POST {endpoint}{Environment.NewLine}Status: {(int)httpResponse.StatusCode}{Environment.NewLine}Response: {body}");

            //persist the transaction (request + response) to the Dexpress API log table
            await LogTransactionAsync(orderId, "AddShipment", endpoint, payload, (int)httpResponse.StatusCode, body);

            AddShipmentResponse result = null;
            if (!string.IsNullOrWhiteSpace(body))
            {
                try
                {
                    result = JsonSerializer.Deserialize<AddShipmentResponse>(body, jsonOptions);
                }
                catch (JsonException)
                {
                    //body was not the expected JSON shape - keep raw only
                }
            }

            result ??= new AddShipmentResponse();
            result.RawResponse = body;

            if (!httpResponse.IsSuccessStatusCode || !string.IsNullOrEmpty(result.Error))
            {
                result.IsSuccess = false;
                result.ErrorMessage = !string.IsNullOrEmpty(result.Error)
                    ? result.Error
                    : $"HTTP {(int)httpResponse.StatusCode}: {body}";
                await _logger.ErrorAsync($"Dexpress AddShipment failed: {result.ErrorMessage}");
            }
            else
            {
                result.IsSuccess = true;
            }

            return result;
        }
        catch (Exception ex)
        {
            //log the full endpoint and payload alongside the error so the failed request can be inspected
            await _logger.ErrorAsync(
                $"Dexpress AddShipment request error.{Environment.NewLine}Endpoint: POST {endpoint}{Environment.NewLine}Payload: {payload}{Environment.NewLine}Error: {ex.Message}",
                ex);
            //record the failed transaction (no HTTP status code was received)
            await LogTransactionAsync(orderId, "AddShipment", endpoint, payload, null, ex.Message);
            return new AddShipmentResponse { IsSuccess = false, ErrorMessage = ex.Message };
        }
    }

    /// <summary>
    /// Stores a raw inbound D Express status-notification event verbatim. Intentionally does NOT
    /// interpret the data - matching to a local shipment is a separate, later step. Any exception
    /// propagates so the controller can reply "ERROR" (e.g. when the database is unavailable).
    /// </summary>
    public async Task<DexpressNotifyEvent> InsertNotifyEventAsync(DexpressNotifyEvent notifyEvent)
    {
        await _notifyEventRepository.InsertAsync(notifyEvent);
        return notifyEvent;
    }

    /// <summary>
    /// Returns all notify events that belong to the given order, newest first. Events are matched by
    /// their raw <c>RID</c> against the same reference we send to D Express as ReferenceID -
    /// the order's CustomOrderNumber when set, otherwise the order id (see AddShipmentRequest.ReferenceID).
    /// </summary>
    public async Task<IList<DexpressNotifyEvent>> GetNotifyEventsByOrderIdAsync(int orderId)
    {
        var order = await _orderService.GetOrderByIdAsync(orderId);

        var references = new List<string> { orderId.ToString() };
        if (order != null && !string.IsNullOrEmpty(order.CustomOrderNumber))
            references.Add(order.CustomOrderNumber);

        return await _notifyEventRepository.Table
            .Where(e => references.Contains(e.RID))
            .OrderByDescending(e => e.CreatedOnUtc)
            .ToListAsync();
    }

    /// <summary>
    /// Interprets an already-stored notify event: keeps the local shipment in step with the carrier
    /// (shipped/delivered), records the latest status for staff and, when the event is one the customer
    /// cares about and notifications are enabled, emails them the new shipment status. Runs AFTER the
    /// verbatim insert on purpose so that a failure here can never cost D Express its "OK" reply.
    /// </summary>
    public virtual async Task ProcessNotifyEventAsync(DexpressNotifyEvent notifyEvent)
    {
        if (notifyEvent == null)
            return;

        //an unknown/unparseable code was still evaluated - mark it processed so it is not retried forever
        if (!DexpressStatusCodes.TryParse(notifyEvent.Code, out var statusCode))
        {
            await MarkNotifyEventProcessedAsync(notifyEvent);
            return;
        }

        //D Express re-sends unsent events after a pause, so the same status can arrive more than once
        if (await IsDuplicateNotifyEventAsync(notifyEvent))
        {
            await MarkNotifyEventProcessedAsync(notifyEvent);
            return;
        }

        var order = await GetOrderByNotifyReferenceAsync(notifyEvent.RID);
        if (order == null)
            //deliberately left unprocessed: the event may belong to an order that is not visible yet,
            //so keeping it pending allows a later reconciliation to pick it up
            return;

        //the shipment transition and the status comment are back-office bookkeeping, so they run
        //regardless of the customer notification settings - those gate the email only
        var shipment = await ApplyShipmentStatusAsync(order, notifyEvent, statusCode);
        if (shipment != null)
            await UpdateShipmentStatusCommentAsync(shipment, notifyEvent, statusCode);

        if (_dexpressSettings.NotifyCustomerOnStatusChange && GetCustomerNotifyStatusCodes().Contains(statusCode))
        {
            var customer = await _customerService.GetCustomerByIdAsync(order.CustomerId);
            var languageId = customer?.LanguageId ?? 0;

            //the customer-facing label is resolved inside the message service, after it has corrected the
            //language against the store - see SendShipmentStatusChangedCustomerNotificationAsync
            await _dexpressMessageService.SendShipmentStatusChangedCustomerNotificationAsync(
                order, notifyEvent, statusCode, languageId);
        }

        //audit trail of every status the carrier reported, kept whether or not an email went out. The English name is
        //used verbatim here on purpose: an order note is read by store staff, not by the customer, so it
        //should not follow the customer's language - and a stable English wording keeps notes greppable
        var noteStatusName = DexpressStatusCodes.EnglishNames.TryGetValue(statusCode, out var englishName)
            ? englishName
            : statusCode.ToString(CultureInfo.InvariantCulture);

        await AddOrderNoteAsync(order.Id, $"D Express status {statusCode}: {noteStatusName}");

        await MarkNotifyEventProcessedAsync(notifyEvent);
    }

    /// <summary>
    /// Re-runs <see cref="ProcessNotifyEventAsync"/> over events that were stored but never acted on.
    /// D Express only re-sends events it never got an "OK" for, and the notify endpoint always replies
    /// "OK" once the row is inserted - so anything left unprocessed (feature was off, order not visible
    /// yet, send threw) would otherwise be stranded forever.
    /// </summary>
    /// <param name="maxEvents">Upper bound on the events examined in one sweep</param>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains the number of events successfully processed
    /// </returns>
    public virtual async Task<int> ReconcileUnprocessedNotifyEventsAsync(int maxEvents = 200)
    {
        //the sweep runs even when customer notifications are off: shipment transitions and the admin
        //comment are back-office bookkeeping that must catch up regardless. ProcessNotifyEventAsync
        //applies the email gate itself, so flipping the setting on can no longer blast the backlog out
        //as a surprise batch - by then those events have long been processed and marked
        var events = await _notifyEventRepository.Table
            .Where(e => !e.Processed)
            .OrderBy(e => e.Id)
            .Take(maxEvents)
            .ToListAsync();

        //anything older than the cutoff is stale news; retire it instead of emailing it, so it also stops
        //being re-scanned by every later sweep
        var cutoffUtc = DateTime.UtcNow.AddDays(-DexpressDefaults.NOTIFY_EVENT_RECONCILE_MAX_AGE_DAYS);

        var processedCount = 0;
        foreach (var notifyEvent in events)
        {
            try
            {
                if (notifyEvent.CreatedOnUtc < cutoffUtc)
                {
                    await MarkNotifyEventProcessedAsync(notifyEvent);
                    continue;
                }

                await ProcessNotifyEventAsync(notifyEvent);
                processedCount++;
            }
            catch (Exception ex)
            {
                //one poisoned event must not abort the sweep - the rest of the backlog still deserves a try
                await _logger.ErrorAsync(
                    $"Dexpress notify event reconciliation failed for event {notifyEvent.Id} (nID={notifyEvent.NID}): {ex.Message}", ex);
            }
        }

        return processedCount;
    }

    /// <summary>
    /// Returns the configured set of notifiable status codes, falling back to the built-in defaults
    /// when the setting is blank or contains nothing parseable.
    /// </summary>
    private HashSet<int> GetCustomerNotifyStatusCodes()
    {
        var configured = ParseStatusCodeCsv(_dexpressSettings.CustomerNotifyStatusCodes);

        return configured.Count > 0
            ? configured
            : ParseStatusCodeCsv(DexpressDefaults.DEFAULT_CUSTOMER_NOTIFY_STATUS_CODES);
    }

    /// <summary>
    /// Parses a comma-separated list of status codes, tolerating spaces and empty entries.
    /// </summary>
    private static HashSet<int> ParseStatusCodeCsv(string csv)
    {
        var result = new HashSet<int>();
        if (string.IsNullOrWhiteSpace(csv))
            return result;

        foreach (var part in csv.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (int.TryParse(part, NumberStyles.Integer, CultureInfo.InvariantCulture, out var code))
                result.Add(code);
        }

        return result;
    }

    /// <summary>
    /// True when an earlier row already represents the same notification AND was actually acted on.
    /// Only a Processed row counts: D Express re-sends events it believes were not handled, and if the
    /// first arrival failed (order not visible yet, send threw) the resend is the customer's only chance
    /// to hear about the status - treating the mere existence of a prior row as a duplicate would swallow it.
    /// nID is the carrier's own event id; when it is missing we fall back to "same reference + same code",
    /// keeping only the earliest row (lowest Id) as the one that sends.
    /// </summary>
    private async Task<bool> IsDuplicateNotifyEventAsync(DexpressNotifyEvent notifyEvent)
    {
        if (!string.IsNullOrWhiteSpace(notifyEvent.NID))
        {
            //Code is part of the match because two events carrying DIFFERENT statuses are never re-sends of
            //one another, whatever their nID: a genuine re-send repeats the status it failed to deliver.
            //Without it, "picked up" (3) silently swallows the "delivered" (1) that follows it whenever the
            //carrier reuses an nID - the status would be marked processed and never applied to the order.
            //The extra RID match is defensive: the D Express documentation does not state whether nID is
            //globally unique or only a per-shipment counter, so without it an nID collision between two
            //different shipments could suppress a genuine notification
            var query = _notifyEventRepository.Table
                .Where(e => e.NID == notifyEvent.NID && e.Code == notifyEvent.Code && e.Processed && e.Id != notifyEvent.Id);

            var rid = notifyEvent.RID;
            if (!string.IsNullOrWhiteSpace(rid))
                query = query.Where(e => e.RID == rid);

            return await query.AnyAsync();
        }

        return await _notifyEventRepository.Table
            .AnyAsync(e => e.RID == notifyEvent.RID
                && e.Code == notifyEvent.Code
                && e.Processed
                && e.Id < notifyEvent.Id);
    }

    /// <summary>
    /// Resolves the order behind a raw D Express reference id, using the same rule we used when
    /// sending it (CustomOrderNumber when set, otherwise the order id) - see GetNotifyEventsByOrderIdAsync.
    /// </summary>
    private async Task<Order> GetOrderByNotifyReferenceAsync(string reference)
    {
        if (string.IsNullOrWhiteSpace(reference))
            return null;

        var order = await _orderService.GetOrderByCustomOrderNumberAsync(reference);
        if (order != null)
            return order;

        return int.TryParse(reference, NumberStyles.Integer, CultureInfo.InvariantCulture, out var orderId)
            ? await _orderService.GetOrderByIdAsync(orderId)
            : null;
    }

    /// <summary>
    /// Resolves the shipment behind a notify event and, for the pickup (3) and delivered (1) codes,
    /// transitions it through the core order pipeline. Every other code is a no-op transition-wise.
    /// A failure here is logged and swallowed: the notify flow must never bubble an exception, so that
    /// api/Notify can still answer "OK" to D Express.
    /// </summary>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains the resolved shipment, or null when none could be matched
    /// </returns>
    private async Task<Shipment> ApplyShipmentStatusAsync(Order order, DexpressNotifyEvent notifyEvent, int statusCode)
    {
        Shipment shipment = null;
        try
        {
            var shipments = await _shipmentService.GetShipmentsByOrderIdAsync(order.Id);

            //prefer the shipment carrying the event's package code as its tracking number; an order is
            //normally a single Dexpress shipment, so a lone shipment is a safe fallback when cc is blank
            if (!string.IsNullOrWhiteSpace(notifyEvent.Cc))
                shipment = shipments.FirstOrDefault(s => string.Equals(s.TrackingNumber, notifyEvent.Cc, StringComparison.OrdinalIgnoreCase));
            if (shipment == null && shipments.Count == 1)
                shipment = shipments[0];

            if (shipment == null)
            {
                await _logger.WarningAsync(
                    $"Dexpress notify event could not be matched to a shipment of order {order.Id} (cc={notifyEvent.Cc})");
                return null;
            }

            //notifyCustomer is always false: the plugin sends its own branded customer email through
            //DexpressMessageService, so letting core also email would double-notify the customer.
            //All transitions are guarded because D Express re-sends events
            switch (statusCode)
            {
                //code 3: picked up by courier
                case 3:
                    if (shipment.ShippedDateUtc.HasValue)
                        break;

                    if (order.PickupInStore)
                        await _orderProcessingService.ReadyForPickupAsync(shipment, false);
                    else
                        await _orderProcessingService.ShipAsync(shipment, false);
                    break;

                //code 1: delivered
                case 1:
                    if (shipment.DeliveryDateUtc.HasValue)
                        break;

                    //a delivered notice can arrive without the pickup notice when a webhook is missed,
                    //so mark the shipment shipped first to satisfy the core "not shipped yet" guard
                    if (!order.PickupInStore && !shipment.ShippedDateUtc.HasValue)
                        await _orderProcessingService.ShipAsync(shipment, false);

                    await _orderProcessingService.DeliverAsync(shipment, false);

                    await MarkDeliveredOrderPaidAsync(order.Id);
                    break;
            }
        }
        catch (Exception ex)
        {
            await _logger.ErrorAsync(
                $"Dexpress shipment status transition failed for order {order.Id} (code={statusCode}): {ex.Message}", ex);
        }

        return shipment;
    }

    /// <summary>
    /// Marks a just-delivered order as paid so it can reach Complete. Core only completes an order whose
    /// PaymentStatus is Paid (see CheckAndSaveOrderStatusAsync), and with cash on delivery the courier
    /// collects the money at the door - so delivery IS the payment. MarkOrderAsPaidAsync runs
    /// CheckOrderStatusAsync itself, which is what actually moves the order to Complete.
    /// </summary>
    /// <param name="orderId">Identifier of the delivered order</param>
    /// <returns>A task that represents the asynchronous operation</returns>
    private async Task MarkDeliveredOrderPaidAsync(int orderId)
    {
        //deliberately re-read the order: DeliverAsync loaded and updated its own instance, so the one we
        //were handed is stale and writing it back would undo the shipping status core just set
        var order = await _orderService.GetOrderByIdAsync(orderId);
        if (order == null)
            return;

        //already paid - DeliverAsync's own CheckOrderStatusAsync has completed the order
        if (order.PaymentStatus == PaymentStatus.Paid)
            return;

        //cancelled, refunded or voided: the money is settled elsewhere and MarkOrderAsPaidAsync would throw
        if (!_orderProcessingService.CanMarkOrderAsPaid(order))
        {
            await _logger.WarningAsync(
                $"Dexpress delivery could not mark order {order.Id} as paid (order status {order.OrderStatus}, payment status {order.PaymentStatus})");
            return;
        }

        await _orderProcessingService.MarkOrderAsPaidAsync(order);
    }

    /// <summary>
    /// Records the latest D Express status on the shipment's AdminComment, keeping the first-line
    /// "Dexpress SmID:" marker (label suppression depends on it) and any human-typed note intact.
    /// Only the latest status line is kept - the order notes already carry the full history.
    /// </summary>
    private async Task UpdateShipmentStatusCommentAsync(Shipment shipment, DexpressNotifyEvent notifyEvent, int statusCode)
    {
        //same convention as the order note: the English name is staff-facing, stable and greppable
        var statusName = DexpressStatusCodes.EnglishNames.TryGetValue(statusCode, out var englishName)
            ? englishName
            : statusCode.ToString(CultureInfo.InvariantCulture);

        //prefer the carrier's own raw timestamp; fall back to when we received the event
        var timestamp = !string.IsNullOrWhiteSpace(notifyEvent.Dt)
            ? notifyEvent.Dt
            : notifyEvent.CreatedOnUtc.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);

        var lines = (shipment.AdminComment ?? string.Empty)
            .Split(new[] { "\r\n", "\r", "\n" }, StringSplitOptions.RemoveEmptyEntries)
            .Where(line => !line.StartsWith("D Express status ", StringComparison.OrdinalIgnoreCase))
            .ToList();

        lines.Add($"D Express status {statusCode}: {statusName} ({timestamp})");

        var comment = string.Join(Environment.NewLine, lines);
        if (string.Equals(comment, shipment.AdminComment, StringComparison.Ordinal))
            return;

        shipment.AdminComment = comment;
        await _shipmentService.UpdateShipmentAsync(shipment);
    }

    private async Task MarkNotifyEventProcessedAsync(DexpressNotifyEvent notifyEvent)
    {
        notifyEvent.Processed = true;
        await _notifyEventRepository.UpdateAsync(notifyEvent);
    }

    /// <summary>
    /// Persists a single Dexpress API transaction (request + response) to the DexpressApiLog table.
    /// Logging must never break the shipment flow, so any failure here is swallowed (only logged).
    /// </summary>
    private async Task LogTransactionAsync(int orderId, string requestType, string endpoint, string payload, int? statusCode, string response)
    {
        try
        {
            await _apiLogRepository.InsertAsync(new DexpressApiLog
            {
                OrderId = orderId,
                RequestType = requestType,
                Endpoint = endpoint,
                Payload = payload,
                ResponseStatusCode = statusCode,
                Response = response,
                CreatedOnUtc = DateTime.UtcNow
            });
        }
        catch (Exception ex)
        {
            await _logger.ErrorAsync($"Dexpress API log insert failed for order {orderId} ({requestType}): {ex.Message}", ex);
        }
    }

    private async Task AddOrderNoteAsync(int orderId, string note)
    {
        await _orderService.InsertOrderNoteAsync(new OrderNote
        {
            OrderId = orderId,
            Note = note,
            DisplayToCustomer = false,
            CreatedOnUtc = DateTime.UtcNow
        });
    }

    /// <summary>
    /// Normalizes a phone number to the Serbian international format (381xxxxxxxxx):
    /// strips non-digits; a leading 0 is replaced with 381; already-381 numbers are kept; otherwise 381 is prefixed.
    /// </summary>
    private static string NormalizePhone(string phone)
    {
        if (string.IsNullOrWhiteSpace(phone))
            return string.Empty;

        var digits = Regex.Replace(phone, "[^0-9]", "");
        if (string.IsNullOrEmpty(digits))
            return string.Empty;

        if (digits.StartsWith("381"))
            return digits;
        if (digits.StartsWith("0"))
            return "381" + digits[1..];

        return "381" + digits;
    }
    
    public async Task<bool> CheckIsOrderFlagByDexpress(IList<OrderNote> orderNotes)
    {
        return await Task.FromResult(orderNotes.Any(note => note.Note.Contains("SentToDexpress")));
    }

    public async Task<DexpressOrder> PostDexpressOrderAsync(DexpressOrder dexpressOrder)
    {
        await _orderRepository.InsertAsync(dexpressOrder);
        return dexpressOrder;
    }
    
    public async Task<DexpressOrder> GetDexpressOrderAsync(int orderId)
    {
        return await _orderRepository.Table.FirstOrDefaultAsync(o => o.OrderId == orderId);
    }

    public async Task<bool> SyncMunicipalityAsync()
    {
        try
        {
            using var httpClient = new HttpClient();
            var credentials = Convert.ToBase64String(System.Text.Encoding.ASCII.GetBytes($"{this._username}:{this._password}"));
            httpClient.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Basic", credentials);
            var response = await httpClient.GetAsync($"{this._dexApiUrl}/data/municipalities?date={this._dateDex}");
            response.EnsureSuccessStatusCode();
        
            var municipalities = await response.Content.ReadFromJsonAsync<Municipality[]>();

            if (municipalities.Length > 0)
            {
                municipalities.ForEach(municipality =>
                {
                    var existingMunicipality = _municipalityRepository.Table.FirstOrDefault(m => m.MId == municipality.Id);
                    if (existingMunicipality == null)
                    {
                        municipality.MId = municipality.Id;
                        _municipalityRepository.Insert(municipality);
                    }
                    else
                    {
                        existingMunicipality.Name = municipality.Name;
                        existingMunicipality.PttNo = municipality.PttNo;
                        existingMunicipality.O = municipality.O;
                        _municipalityRepository.Update(existingMunicipality);
                    }
                });
            }
        
            return true;
        }
        catch (Exception ex)
        {
            await _logger.ErrorAsync($"Error syncing municipalities: {ex.Message}", ex);
            return false;
        }
    }
    
    public async Task<bool> SyncTownsAsync()
    {
        try
        {
            using var httpClient = new HttpClient();
            var credentials = Convert.ToBase64String(System.Text.Encoding.ASCII.GetBytes($"{this._username}:{this._password}"));
            httpClient.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Basic", credentials);
            var response = await httpClient.GetAsync($"{this._dexApiUrl}/data/towns?date={this._dateDex}");
            response.EnsureSuccessStatusCode();
        
            var towns = await response.Content.ReadFromJsonAsync<Town[]>();

            if (towns.Length > 0)
            {
                towns.ForEach(town =>
                {
                    var existingTown = _townRepository.Table.FirstOrDefault(t => t.TId == town.Id);
                    if (existingTown == null)
                    {
                        town.TId = town.Id;
                        _townRepository.Insert(town);
                    }
                    else
                    {
                        existingTown.Name = town.Name;
                        existingTown.DName = town.DName;
                        existingTown.CentarId = town.CentarId;
                        existingTown.MId = town.MId;
                        existingTown.PttNo = town.PttNo;
                        existingTown.O = town.O;
                        existingTown.DeliveryDays = town.DeliveryDays;
                        existingTown.CutOffPickupTime = town.CutOffPickupTime;
                        _townRepository.Update(existingTown);
                    }
                });
            }
        
            return true;
        }
        catch (Exception ex)
        {
            await _logger.ErrorAsync($"Error syncing towns: {ex.Message}", ex);
            return false;
        }
    }
    
    public async Task<bool> SyncStreetsAsync()
    {
        try
        {
            using var httpClient = new HttpClient();
            var credentials = Convert.ToBase64String(System.Text.Encoding.ASCII.GetBytes($"{this._username}:{this._password}"));
            httpClient.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Basic", credentials);
            var response = await httpClient.GetAsync($"{this._dexApiUrl}/data/streets?date={this._dateDex}");
            response.EnsureSuccessStatusCode();
        
            var streets = await response.Content.ReadFromJsonAsync<Street[]>();

            if (streets.Length > 0)
            {
                streets.ForEach(street =>
                {
                    var existingStreet = _streetRepository.Table.FirstOrDefault(t => t.TId == street.Id);
                    if (existingStreet == null)
                    {
                        street.SId = street.Id;
                        _streetRepository.Insert(street);
                    }
                    else
                    {
                        existingStreet.Name = street.Name;
                        existingStreet.TId = street.TId;
                        existingStreet.Del = street.Del;
                        _streetRepository.Update(existingStreet);
                    }
                });
            }
        
            return true;
        }
        catch (Exception ex)
        {
            await _logger.ErrorAsync($"Error syncing streets: {ex.Message}", ex);
            return false;
        }
    }
    
    public async Task<IList<Municipality>> GetAllMunicipalitiesAsync()
    {
        return await _municipalityRepository.Table.ToListAsync();
    }

    public async Task<Municipality> GetMunicipalityByMIdAsync(int municipalityId)
    {
        return await _municipalityRepository.Table.FirstOrDefaultAsync(m => m.MId == municipalityId);
    }
    
    public async Task<IList<Town>> GetTownsByMunicipalityIdAsync(int municipalityId)
    {
        return await _townRepository.Table.Where(t => t.MId == municipalityId).ToListAsync();
    }
    
    public async Task<IList<Street>> GetStreetsByTownIdAsync(int townId)
    {
        return await _streetRepository.Table.Where(s => s.TId == townId).ToListAsync();
    }

    public async Task InsertDexAddressAsync(DexAddress address)
    {
        await _dexAddressRepository.InsertAsync(address);
    }

    public async Task<DexAddress> GetDexAddressByIdAsync(int addressId)
    {
        return await _dexAddressRepository.GetByIdAsync(addressId, cache => default, useShortTermCache: true);
    }

    public async Task<DexAddress> GetDexAddressByAddressIdAsync(int addressId)
    {
        return await _dexAddressRepository.Table.FirstOrDefaultAsync(a => a.AddressId == addressId);
    }

    public async Task UpdateDexAddressAsync(DexAddress address)
    {
        await _dexAddressRepository.UpdateAsync(address);
    }

    public async Task DeleteDexAddressAsync(DexAddress address)
    {
        await _dexAddressRepository.DeleteAsync(address);
    }
    
    /// <summary>
    /// Persists the Dexpress municipality/town/street posted with the CURRENT request's address
    /// form onto the given address: upserts the DexAddress side record and maps the selection onto
    /// the core Address via <see cref="ApplyDexpressLocationAsync"/>. A strict no-op when the
    /// current request does not carry a complete Dexpress selection.
    /// Called from two places that can both fire for one save: the <see cref="EventConsumer"/>
    /// (address insert/update events - My Account, checkout's new-address path) and the
    /// <see cref="Infrastructure.DexpressAddressFilter"/> (checkout's address-REUSE path, where no
    /// entity event fires at all). The HttpContext.Items guard below makes whichever runs second a
    /// no-op, and also swallows the re-entrant EntityUpdatedEvent raised by UpdateAddressAsync.
    /// </summary>
    public virtual async Task PersistDexpressLocationFromFormAsync(Address address)
    {
        if (address == null || address.Id == 0)
            return;

        var httpContext = _httpContextAccessor.HttpContext;
        if (httpContext == null || !httpContext.Request.HasFormContentType)
            return;

        var guardKey = $"Dexpress.AddressLocationApplied.{address.Id}";
        if (httpContext.Items.ContainsKey(guardKey))
            return;

        //not a Dexpress address form (or nothing selected yet) - leave the address untouched
        if (!TryGetDexpressLocation(httpContext.Request.Form, out _, out var municipalityId, out var townId, out var streetId))
            return;

        httpContext.Items[guardKey] = true;

        //map town -> City/ZipPostalCode and street name -> Address1 prefix FIRST:
        //ApplyDexpressLocationAsync reads the PREVIOUS street off the still-unmodified DexAddress
        //row, so it must run before the row is upserted below
        await ApplyDexpressLocationAsync(address, municipalityId, townId, streetId);

        //UPSERT the side record: checkout's save paths call FindAddress first and can REUSE an
        //existing Address (no insert event fires then), so blindly inserting would create duplicates
        var dexAddress = await GetDexAddressByAddressIdAsync(address.Id);
        if (dexAddress != null)
        {
            dexAddress.MunicipalityId = municipalityId;
            dexAddress.TownId = townId;
            dexAddress.StreetId = streetId;
            await UpdateDexAddressAsync(dexAddress);
        }
        else
        {
            await InsertDexAddressAsync(new DexAddress
            {
                AddressId = address.Id,
                MunicipalityId = municipalityId,
                TownId = townId,
                StreetId = streetId,
            });
        }

        //persist the mapped City/Zip/Address1 so the saved address passes
        //IAddressService.IsAddressValidAsync (the guard above swallows the resulting update event)
        await _addressService.UpdateAddressAsync(address);
    }

    /// <summary>
    /// Extracts the Dexpress cascade selection from a posted address form. The widget posts the
    /// ids as "&lt;prefix&gt;MunicipalityId/TownId/StreetId" (prefix = "Address.",
    /// "BillingNewAddress.", "ShippingNewAddress.", ...). All three ids are taken from the SAME
    /// prefix - a form cannot mix keys of different models into one selection - and empty or
    /// non-positive values are skipped (scanning continues), so the undefined ordering of
    /// IFormCollection.Keys cannot make the result nondeterministic. Returns the matched prefix so
    /// callers can scope ModelState handling to exactly that model.
    /// </summary>
    public static bool TryGetDexpressLocation(IFormCollection form, out string prefix, out int municipalityId, out int townId, out int streetId)
    {
        const string municipalitySuffix = "MunicipalityId";

        foreach (var key in form.Keys)
        {
            if (!key.EndsWith(municipalitySuffix, StringComparison.OrdinalIgnoreCase))
                continue;

            var candidatePrefix = key[..^municipalitySuffix.Length];
            if (TryGetPositiveInt(form, key, out municipalityId)
                && TryGetPositiveInt(form, candidatePrefix + "TownId", out townId)
                && TryGetPositiveInt(form, candidatePrefix + "StreetId", out streetId))
            {
                prefix = candidatePrefix;
                return true;
            }
        }

        prefix = null;
        municipalityId = townId = streetId = 0;
        return false;
    }

    /// <summary>
    /// Returns the first positive int posted under the given form key; empty/unparsable values are
    /// skipped rather than terminating the search.
    /// </summary>
    private static bool TryGetPositiveInt(IFormCollection form, string key, out int value)
    {
        if (form.TryGetValue(key, out var values))
        {
            foreach (var raw in values)
            {
                if (int.TryParse(raw, out var parsed) && parsed > 0)
                {
                    value = parsed;
                    return true;
                }
            }
        }

        value = 0;
        return false;
    }

    /// <summary>
    /// Maps a selected Dexpress municipality/town/street onto the core Address so it passes
    /// IAddressService.IsAddressValidAsync (checkout only lists addresses that pass it): the town
    /// supplies City, the municipality supplies ZipPostalCode (falling back to the town's PttNo),
    /// and the street name is prefixed onto the free-text house
    /// number so Address1 holds a complete street line. The Address1 prefixing is idempotent.
    /// Reads the PREVIOUS street from the existing DexAddress row, so it must be called BEFORE
    /// that row is updated with the new selection.
    /// </summary>
    public virtual async Task ApplyDexpressLocationAsync(Address address, int municipalityId, int townId, int streetId)
    {
        var towns = await GetTownsByMunicipalityIdAsync(municipalityId);
        var town = towns.FirstOrDefault(t => t.TId == townId);

        //never silently skip the City/Zip mapping: the DexpressAddressFilter may already have
        //forgiven a missing City on this very save (the widget hides and mirrors the City field),
        //so an unresolvable town would otherwise persist an address with an empty City/Zip that
        //checkout could never list
        if (town == null)
            throw new NopException($"Dexpress town {townId} (municipality {municipalityId}) could not be resolved; address {address.Id} was not updated.");

        address.City = town.Name;

        //the zip comes from the MUNICIPALITY (the widget's "Grad" dropdown), not the town. But
        //Municipality.PttNo is deserialized straight from the D Express /data/municipalities feed
        //with no [JsonPropertyName] mapping, so a feed that omits the field silently stores 0 -
        //never write "0" into a customer's postal code: fall back to the town's PttNo, and when
        //neither is positive leave ZipPostalCode untouched rather than writing a bogus value
        var municipality = await GetMunicipalityByMIdAsync(municipalityId);
        var pttNo = municipality != null && municipality.PttNo > 0 ? municipality.PttNo : town.PttNo;
        if (pttNo > 0)
            address.ZipPostalCode = pttNo.ToString();

        var streets = await GetStreetsByTownIdAsync(townId);
        var street = streets.FirstOrDefault(s => s.SId == streetId);
        if (street != null && !string.IsNullOrWhiteSpace(street.Name))
        {
            var line = (address.Address1 ?? string.Empty).Trim();

            //Address1 already holds "{previous street name} {house number}" when this address went
            //through the widget before. When the customer picks a DIFFERENT street, prefixing the
            //new name without first stripping the old one would stack street names
            //("Knez Mihailova Cara Dušana 12") - corrupting the house number that
            //ResolveRecipientLocationAsync later recovers by prefix-stripping - so the previous
            //street's name (looked up via the not-yet-updated DexAddress row) is removed first
            var previousDexAddress = await GetDexAddressByAddressIdAsync(address.Id);
            if (previousDexAddress != null && previousDexAddress.StreetId != streetId)
            {
                var previousStreetName = _streetRepository.Table.FirstOrDefault(s => s.SId == previousDexAddress.StreetId)?.Name;
                if (!string.IsNullOrWhiteSpace(previousStreetName)
                    && line.StartsWith(previousStreetName, StringComparison.OrdinalIgnoreCase))
                    line = line[previousStreetName.Length..].Trim();
            }

            address.Address1 = line.StartsWith(street.Name, StringComparison.OrdinalIgnoreCase)
                ? line
                : $"{street.Name} {line}".Trim();
        }
    }
}