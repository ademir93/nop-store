using System.Globalization;
using Nop.Core.Domain.Catalog;
using Nop.Core.Domain.Directory;
using Nop.Core.Domain.Orders;
using Nop.Core.Domain.Payments;
using Nop.Data;
using Nop.Plugin.Misc.DolibarrIntegration.Domain.Api.Reports;
using Nop.Services.Catalog;
using Nop.Services.Directory;
using Nop.Services.Helpers;

namespace Nop.Plugin.Misc.DolibarrIntegration.Services;

/// <summary>
/// Represents the service that builds the read-only reports Dolibarr asks for
/// </summary>
/// <remarks>
/// Nothing here changes the shop, and nothing here returns who the customer is. Text a customer typed
/// (order notes, checkout attributes, text product attributes) is left out for the same reason.
/// </remarks>
public class ShopReportService
{
    #region Fields

    //these payment statuses mean that the money was received at some point
    private static readonly int[] _paidStatusIds =
        [(int)PaymentStatus.Paid, (int)PaymentStatus.PartiallyRefunded, (int)PaymentStatus.Refunded];

    private readonly CurrencySettings _currencySettings;
    private readonly ICurrencyService _currencyService;
    private readonly IDateTimeHelper _dateTimeHelper;
    private readonly IProductAttributeParser _productAttributeParser;
    private readonly IProductAttributeService _productAttributeService;
    private readonly IProductService _productService;
    private readonly IRepository<Order> _orderRepository;
    private readonly IRepository<OrderItem> _orderItemRepository;
    private readonly IRepository<Product> _productRepository;
    private readonly IRepository<ProductAttributeCombination> _combinationRepository;
    private readonly IRepository<ReturnRequest> _returnRequestRepository;

    #endregion

    #region Ctor

    public ShopReportService(CurrencySettings currencySettings,
        ICurrencyService currencyService,
        IDateTimeHelper dateTimeHelper,
        IProductAttributeParser productAttributeParser,
        IProductAttributeService productAttributeService,
        IProductService productService,
        IRepository<Order> orderRepository,
        IRepository<OrderItem> orderItemRepository,
        IRepository<Product> productRepository,
        IRepository<ProductAttributeCombination> combinationRepository,
        IRepository<ReturnRequest> returnRequestRepository)
    {
        _currencySettings = currencySettings;
        _currencyService = currencyService;
        _dateTimeHelper = dateTimeHelper;
        _productAttributeParser = productAttributeParser;
        _productAttributeService = productAttributeService;
        _productService = productService;
        _orderRepository = orderRepository;
        _orderItemRepository = orderItemRepository;
        _productRepository = productRepository;
        _combinationRepository = combinationRepository;
        _returnRequestRepository = returnRequestRepository;
    }

    #endregion

    #region Utilities

    /// <summary>
    /// Convert the first moment of a store day to UTC
    /// </summary>
    /// <param name="day">Day in the store's time zone</param>
    /// <returns>Date and time in UTC</returns>
    protected DateTime StartOfDayUtc(DateOnly day)
    {
        return _dateTimeHelper.ConvertToUtcTime(day.ToDateTime(TimeOnly.MinValue), _dateTimeHelper.DefaultStoreTimeZone);
    }

    /// <summary>
    /// Convert a stored UTC time to the store's time zone
    /// </summary>
    /// <param name="utc">Date and time in UTC</param>
    /// <returns>Date and time in the store's time zone</returns>
    protected DateTime ToStoreTime(DateTime utc)
    {
        return _dateTimeHelper.ConvertToUserTime(DateTime.SpecifyKind(utc, DateTimeKind.Utc), TimeZoneInfo.Utc, _dateTimeHelper.DefaultStoreTimeZone);
    }

    /// <summary>
    /// Format a stored UTC time for a report
    /// </summary>
    /// <param name="utc">Date and time in UTC, or null</param>
    /// <returns>Text such as 2026-12-28 13:05 in the store's time zone, or null</returns>
    protected string FormatTime(DateTime? utc)
    {
        return utc.HasValue ? ToStoreTime(utc.Value).ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) : null;
    }

    /// <summary>
    /// Get the code of the currency that orders are stored in
    /// </summary>
    /// <returns>A task that represents the asynchronous operation. The task result contains the currency code</returns>
    protected async Task<string> GetCurrencyCodeAsync()
    {
        return (await _currencyService.GetCurrencyByIdAsync(_currencySettings.PrimaryStoreCurrencyId))?.CurrencyCode;
    }

    /// <summary>
    /// Describe the attribute values chosen from a list, e.g. "Veličina: M". Text a customer typed is not included
    /// </summary>
    /// <param name="attributesXml">Attributes in XML format</param>
    /// <returns>A task that represents the asynchronous operation. The task result contains the chosen values</returns>
    protected async Task<IList<ReportAttribute>> GetAttributesAsync(string attributesXml)
    {
        var attributes = new List<ReportAttribute>();
        if (string.IsNullOrEmpty(attributesXml))
            return attributes;

        foreach (var mapping in await _productAttributeParser.ParseProductAttributeMappingsAsync(attributesXml))
        {
            var attribute = await _productAttributeService.GetProductAttributeByIdAsync(mapping.ProductAttributeId);
            foreach (var value in await _productAttributeParser.ParseProductAttributeValuesAsync(attributesXml, mapping.Id))
                attributes.Add(new ReportAttribute { Name = attribute?.Name, Value = value.Name });
        }

        return attributes;
    }

    /// <summary>
    /// Get how many units of each order item came back: the return requests whose goods stayed at the store,
    /// the same ones that <see cref="ReversalEventConsumer"/> reports to Dolibarr
    /// </summary>
    /// <param name="orderIds">Query that selects the order ids</param>
    /// <returns>A task that represents the asynchronous operation. The task result contains quantities by order item id</returns>
    protected async Task<IDictionary<int, int>> GetReturnedQuantitiesAsync(IQueryable<int> orderIds)
    {
        var returns = await (from returnRequest in _returnRequestRepository.Table
                             join orderItem in _orderItemRepository.Table on returnRequest.OrderItemId equals orderItem.Id
                             where orderIds.Contains(orderItem.OrderId)
                                 && returnRequest.ReturnRequestStatusId == (int)ReturnRequestStatus.ItemsRefunded
                                 && returnRequest.ReturnedQuantity > 0
                             select new { returnRequest.OrderItemId, returnRequest.ReturnedQuantity }).ToListAsync();

        return returns.GroupBy(line => line.OrderItemId).ToDictionary(group => group.Key, group => group.Sum(line => line.ReturnedQuantity));
    }

    /// <summary>
    /// Get whether everything in an order came back: it was refunded in full, or cancelled after payment
    /// </summary>
    /// <param name="order">Order</param>
    /// <returns>True when nothing of the order counts as sold</returns>
    protected static bool IsReturnedInFull(Order order)
    {
        return order.PaymentStatus == PaymentStatus.Refunded || (order.OrderStatus == OrderStatus.Cancelled && order.PaidDateUtc.HasValue);
    }

    /// <summary>
    /// Get the returned quantity of an order item
    /// </summary>
    protected static int GetReturnedQuantity(Order order, OrderItem item, IDictionary<int, int> returned)
    {
        if (IsReturnedInFull(order))
            return item.Quantity;

        return returned.TryGetValue(item.Id, out var quantity) ? Math.Min(quantity, item.Quantity) : 0;
    }

    /// <summary>
    /// Get the value of the returned units of an order item, with tax
    /// </summary>
    protected static decimal GetReturnedAmount(OrderItem item, int returnedQuantity)
    {
        return item.Quantity > 0 ? item.PriceInclTax * returnedQuantity / item.Quantity : decimal.Zero;
    }

    #endregion

    #region Methods

    /// <summary>
    /// List orders, latest first, without any customer data
    /// </summary>
    /// <param name="from">First day the order was placed, in the store's time zone</param>
    /// <param name="to">Last day the order was placed, included</param>
    /// <param name="orderStatus">Order status</param>
    /// <param name="paymentStatus">Payment status</param>
    /// <param name="orderId">Order id</param>
    /// <param name="page">Page, from 1</param>
    /// <param name="limit">Orders per page</param>
    /// <returns>A task that represents the asynchronous operation. The task result contains the report</returns>
    public async Task<OrdersReport> GetOrdersAsync(DateOnly? from, DateOnly? to, OrderStatus? orderStatus,
        PaymentStatus? paymentStatus, int? orderId, int page, int limit)
    {
        var query = _orderRepository.Table.Where(order => !order.Deleted);
        if (from.HasValue)
        {
            var fromUtc = StartOfDayUtc(from.Value);
            query = query.Where(order => order.CreatedOnUtc >= fromUtc);
        }
        if (to.HasValue)
        {
            var toUtc = StartOfDayUtc(to.Value.AddDays(1));
            query = query.Where(order => order.CreatedOnUtc < toUtc);
        }
        if (orderStatus.HasValue)
            query = query.Where(order => order.OrderStatusId == (int)orderStatus.Value);
        if (paymentStatus.HasValue)
            query = query.Where(order => order.PaymentStatusId == (int)paymentStatus.Value);
        if (orderId.HasValue)
            query = query.Where(order => order.Id == orderId.Value);

        var total = await query.CountAsync();
        var orders = await query.OrderByDescending(order => order.CreatedOnUtc).ThenByDescending(order => order.Id)
            .Skip((page - 1) * limit).Take(limit).ToListAsync();

        var ids = orders.Select(order => order.Id).ToList();
        var items = (await (from item in _orderItemRepository.Table
                            join product in _productRepository.Table on item.ProductId equals product.Id
                            where ids.Contains(item.OrderId)
                            orderby item.Id
                            select new { Item = item, product.Name, product.Sku }).ToListAsync())
            .ToLookup(line => line.Item.OrderId);
        var returned = await GetReturnedQuantitiesAsync(_orderRepository.Table.Where(order => ids.Contains(order.Id)).Select(order => order.Id));

        var report = new OrdersReport
        {
            Currency = await GetCurrencyCodeAsync(),
            TimeZone = _dateTimeHelper.DefaultStoreTimeZone.Id,
            Total = total,
            Page = page,
            Limit = limit
        };
        foreach (var order in orders)
        {
            var row = new OrderRow
            {
                OrderId = order.Id,
                OrderNumber = order.CustomOrderNumber,
                Created = FormatTime(order.CreatedOnUtc),
                Paid = FormatTime(order.PaidDateUtc),
                OrderStatus = order.OrderStatus.ToString(),
                PaymentStatus = order.PaymentStatus.ToString(),
                ShippingStatus = order.ShippingStatus.ToString(),
                PaymentMethod = order.PaymentMethodSystemName,
                ShippingMethod = order.ShippingMethod,
                Shipping = order.OrderShippingInclTax,
                TotalAmount = order.OrderTotal,
                RefundedAmount = order.RefundedAmount
            };
            foreach (var line in items[order.Id])
            {
                row.Items.Add(new OrderRowItem
                {
                    ProductId = line.Item.ProductId,
                    Name = line.Name,
                    Sku = line.Sku,
                    Attributes = await GetAttributesAsync(line.Item.AttributesXml),
                    Quantity = line.Item.Quantity,
                    ReturnedQuantity = GetReturnedQuantity(order, line.Item, returned),
                    Amount = line.Item.PriceInclTax
                });
            }
            report.Rows.Add(row);
        }

        return report;
    }

    /// <summary>
    /// Add up the sales of a period: paid orders by the day they were paid, minus what came back
    /// </summary>
    /// <param name="from">First day, in the store's time zone</param>
    /// <param name="to">Last day, included</param>
    /// <param name="groupBy">Way to group the rows</param>
    /// <returns>A task that represents the asynchronous operation. The task result contains the report</returns>
    /// <remarks>
    /// A return is taken off the day its order was paid, whenever the goods came back. Accepted returns and
    /// refunds usually describe the same goods, so the larger of the two amounts is taken off, never both.
    /// Product rows hold line amounts, so shipping, order discounts and refunds without a return
    /// request only show in the totals and in the rows by day and month.
    /// </remarks>
    public async Task<SalesReport> GetSalesAsync(DateOnly from, DateOnly to, SalesGroupBy groupBy)
    {
        var fromUtc = StartOfDayUtc(from);
        var toUtc = StartOfDayUtc(to.AddDays(1));
        var query = _orderRepository.Table.Where(order => !order.Deleted
            && _paidStatusIds.Contains(order.PaymentStatusId)
            && order.PaidDateUtc >= fromUtc && order.PaidDateUtc < toUtc);
        var orderIds = query.Select(order => order.Id);

        var orders = await query.ToListAsync();
        var items = (await _orderItemRepository.Table.Where(item => orderIds.Contains(item.OrderId)).ToListAsync())
            .ToLookup(item => item.OrderId);
        var returned = await GetReturnedQuantitiesAsync(orderIds);

        var report = new SalesReport
        {
            Currency = await GetCurrencyCodeAsync(),
            TimeZone = _dateTimeHelper.DefaultStoreTimeZone.Id,
            From = from.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            To = to.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
        };
        var periods = new SortedDictionary<string, SalesFigures>(StringComparer.Ordinal);
        var lines = new List<(OrderItem Item, int Returned, decimal ReturnedAmount)>();

        foreach (var order in orders)
        {
            var figures = new SalesFigures { Orders = 1, Amount = order.OrderTotal };
            foreach (var item in items[order.Id])
            {
                var quantity = GetReturnedQuantity(order, item, returned);
                var amount = GetReturnedAmount(item, quantity);
                figures.QuantitySold += item.Quantity;
                figures.QuantityReturned += quantity;
                figures.ReturnedAmount += amount;
                lines.Add((item, quantity, amount));
            }
            figures.ReturnedAmount = IsReturnedInFull(order)
                ? order.OrderTotal
                : Math.Min(order.OrderTotal, Math.Max(order.RefundedAmount, figures.ReturnedAmount));

            report.Totals.Add(figures);
            if (groupBy == SalesGroupBy.Product)
                continue;

            var period = ToStoreTime(order.PaidDateUtc.Value)
                .ToString(groupBy == SalesGroupBy.Month ? "yyyy-MM" : "yyyy-MM-dd", CultureInfo.InvariantCulture);
            if (!periods.TryGetValue(period, out var row))
                periods[period] = row = new SalesFigures();
            row.Add(figures);
        }

        if (groupBy != SalesGroupBy.Product)
        {
            foreach (var (period, figures) in periods)
                report.Periods.Add(new PeriodSales { Period = period, Figures = figures });

            return report;
        }

        var products = new Dictionary<int, Product>();
        foreach (var chunk in lines.Select(line => line.Item.ProductId).Distinct().Chunk(500))
        {
            foreach (var product in await _productRepository.Table.Where(product => chunk.Contains(product.Id)).ToListAsync())
                products[product.Id] = product;
        }

        foreach (var productLines in lines.GroupBy(line => line.Item.ProductId))
        {
            products.TryGetValue(productLines.Key, out var product);
            var row = new ProductSales { ProductId = productLines.Key, Name = product?.Name, Sku = product?.Sku };

            //the same size can be stored under different XML, so sizes are grouped by what they say
            var sizes = new Dictionary<string, SizeSales>();
            foreach (var sizeLines in productLines.GroupBy(line => line.Item.AttributesXml ?? string.Empty))
            {
                var figures = new SalesFigures
                {
                    Orders = sizeLines.Select(line => line.Item.OrderId).Distinct().Count(),
                    QuantitySold = sizeLines.Sum(line => line.Item.Quantity),
                    QuantityReturned = sizeLines.Sum(line => line.Returned),
                    Amount = sizeLines.Sum(line => line.Item.PriceInclTax),
                    ReturnedAmount = sizeLines.Sum(line => line.ReturnedAmount)
                };
                row.Figures.Add(figures);

                var attributes = await GetAttributesAsync(sizeLines.Key);
                if (attributes.Count == 0)
                    continue;

                var key = string.Join("|", attributes.Select(attribute => $"{attribute.Name}:{attribute.Value}"));
                if (!sizes.TryGetValue(key, out var size))
                    sizes[key] = size = new SizeSales { Attributes = attributes };
                size.Quantity += figures.Quantity;
                size.NetAmount += figures.NetAmount;
            }
            //an order holding two sizes is still one order
            row.Figures.Orders = productLines.Select(line => line.Item.OrderId).Distinct().Count();
            row.Sizes = sizes.Values.OrderByDescending(size => size.Quantity).ToList();
            report.Products.Add(row);
        }
        report.Products = report.Products
            .OrderByDescending(row => row.Figures.Quantity).ThenByDescending(row => row.Figures.NetAmount).ThenBy(row => row.ProductId).ToList();

        return report;
    }

    /// <summary>
    /// List the stock of the products, with their sizes
    /// </summary>
    /// <param name="page">Page, from 1</param>
    /// <param name="limit">Products per page</param>
    /// <returns>A task that represents the asynchronous operation. The task result contains the report</returns>
    public async Task<StockReport> GetStockAsync(int page, int limit)
    {
        var query = _productRepository.Table.Where(product => !product.Deleted && product.ProductTypeId == (int)ProductType.SimpleProduct);
        var total = await query.CountAsync();
        var products = await query.OrderBy(product => product.Id).Skip((page - 1) * limit).Take(limit).ToListAsync();

        var ids = products.Select(product => product.Id).ToList();
        var combinations = (await _combinationRepository.Table.Where(combination => ids.Contains(combination.ProductId))
                .OrderBy(combination => combination.Id).ToListAsync())
            .ToLookup(combination => combination.ProductId);

        var report = new StockReport { Total = total, Page = page, Limit = limit };
        foreach (var product in products)
        {
            var row = new StockRow { ProductId = product.Id, Name = product.Name, Sku = product.Sku, Published = product.Published };
            switch (product.ManageInventoryMethod)
            {
                case ManageInventoryMethod.ManageStock:
                    row.Quantity = await _productService.GetTotalStockQuantityAsync(product, useReservedQuantity: false);
                    break;
                case ManageInventoryMethod.ManageStockByAttributes:
                    foreach (var combination in combinations[product.Id])
                    {
                        row.Sizes.Add(new StockSize
                        {
                            CombinationId = combination.Id,
                            Sku = combination.Sku,
                            Attributes = await GetAttributesAsync(combination.AttributesXml),
                            Quantity = combination.StockQuantity
                        });
                    }
                    row.Quantity = row.Sizes.Sum(size => size.Quantity);
                    break;
            }
            report.Rows.Add(row);
        }

        return report;
    }

    #endregion
}
