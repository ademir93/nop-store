using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Routing;
using Moq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Nop.Core.Domain.Catalog;
using Nop.Core.Domain.Directory;
using Nop.Core.Domain.Orders;
using Nop.Core.Domain.Payments;
using Nop.Core.Domain.Shipping;
using Nop.Data;
using Nop.Plugin.Misc.DolibarrIntegration;
using Nop.Plugin.Misc.DolibarrIntegration.Controllers;
using Nop.Plugin.Misc.DolibarrIntegration.Domain.Api.Reports;
using Nop.Plugin.Misc.DolibarrIntegration.Services;
using Nop.Services.Catalog;
using Nop.Services.Directory;
using Nop.Services.Helpers;
using Nop.Services.Logging;
using Nop.Tests.Nop.Services.Tests;
using NUnit.Framework;

namespace Nop.Tests.Nop.Plugin.Tests.Misc.DolibarrIntegration;

[TestFixture]
public class ShopReportTests : ServiceTest
{
    private const string Key = "0123456789abcdef0123456789abcdef";

    //every test uses its own year, so orders of other tests never add up
    private static int _year = 2030;

    private ShopReportService _reports;
    private Product _jeans;
    private string _sizeM;
    private string _sizeL;

    [OneTimeSetUp]
    public async Task SetUpFixture()
    {
        _reports = new ShopReportService(GetService<CurrencySettings>(), GetService<ICurrencyService>(), GetService<IDateTimeHelper>(),
            GetService<IProductAttributeParser>(), GetService<IProductAttributeService>(), GetService<IProductService>(),
            GetService<IRepository<Order>>(), GetService<IRepository<OrderItem>>(), GetService<IRepository<Product>>(),
            GetService<IRepository<ProductAttributeCombination>>(), GetService<IRepository<ReturnRequest>>());

        _jeans = new Product
        {
            Name = "Farmerke test", Sku = "REPORT-1", Published = true, ProductType = ProductType.SimpleProduct,
            ManageInventoryMethod = ManageInventoryMethod.ManageStockByAttributes, CreatedOnUtc = DateTime.UtcNow, UpdatedOnUtc = DateTime.UtcNow
        };
        await GetService<IProductService>().InsertProductAsync(_jeans);

        var attributes = GetService<IProductAttributeService>();
        var parser = GetService<IProductAttributeParser>();
        var size = new ProductAttribute { Name = "Report size" };
        await attributes.InsertProductAttributeAsync(size);
        var mapping = new ProductAttributeMapping { ProductId = _jeans.Id, ProductAttributeId = size.Id, AttributeControlType = AttributeControlType.DropdownList };
        await attributes.InsertProductAttributeMappingAsync(mapping);
        var typed = new ProductAttribute { Name = "Report note" };
        await attributes.InsertProductAttributeAsync(typed);
        var typedMapping = new ProductAttributeMapping { ProductId = _jeans.Id, ProductAttributeId = typed.Id, AttributeControlType = AttributeControlType.TextBox };
        await attributes.InsertProductAttributeMappingAsync(typedMapping);

        var xml = new List<string>();
        foreach (var name in new[] { "M", "L" })
        {
            var value = new ProductAttributeValue { ProductAttributeMappingId = mapping.Id, Name = name, Quantity = 1 };
            await attributes.InsertProductAttributeValueAsync(value);
            xml.Add(parser.AddProductAttribute(string.Empty, mapping, value.Id.ToString()));
            await attributes.InsertProductAttributeCombinationAsync(new ProductAttributeCombination
            {
                ProductId = _jeans.Id, AttributesXml = xml.Last(), Sku = $"REPORT-1_{name}", StockQuantity = name == "M" ? 7 : 3
            });
        }
        //a customer can type their own text into an attribute
        _sizeM = parser.AddProductAttribute(xml[0], typedMapping, "Petar Petrović 060123456");
        _sizeL = xml[1];
    }

    private async Task<(Order Order, List<OrderItem> Items)> OrderAsync(DateTime created, DateTime? paid, PaymentStatus paymentStatus,
        decimal total, params (string Xml, int Quantity, decimal Price)[] lines)
    {
        var order = new Order
        {
            OrderGuid = Guid.NewGuid(), CustomerId = 1, BillingAddressId = 1, StoreId = 1, CustomOrderNumber = "R1",
            OrderStatus = OrderStatus.Processing, PaymentStatus = paymentStatus, ShippingStatus = ShippingStatus.NotYetShipped,
            PaymentMethodSystemName = "Payments.Test", OrderTotal = total, CreatedOnUtc = created, PaidDateUtc = paid,
            CustomerIp = "203.0.113.9", CheckoutAttributeDescription = "Pozvati Petra"
        };
        await GetService<IRepository<Order>>().InsertAsync(order, false);
        var items = new List<OrderItem>();
        foreach (var (xml, quantity, price) in lines)
        {
            var item = new OrderItem { OrderItemGuid = Guid.NewGuid(), OrderId = order.Id, ProductId = _jeans.Id, AttributesXml = xml, Quantity = quantity, PriceInclTax = price };
            await GetService<IRepository<OrderItem>>().InsertAsync(item, false);
            items.Add(item);
        }

        return (order, items);
    }

    private static async Task ReturnAsync(OrderItem item, int quantity, ReturnRequestStatus status = ReturnRequestStatus.ItemsRefunded)
    {
        await GetService<IRepository<ReturnRequest>>().InsertAsync(new ReturnRequest
        {
            OrderItemId = item.Id, CustomerId = 1, StoreId = 1, Quantity = quantity, ReturnedQuantity = quantity, ReturnRequestStatus = status,
            ReasonForReturn = "x", RequestedAction = "x", CreatedOnUtc = DateTime.UtcNow, UpdatedOnUtc = DateTime.UtcNow
        }, false);
    }

    [Test]
    public async Task SalesCountPaidOrdersMinusReturns()
    {
        var year = _year++;
        var day = new DateTime(year, 5, 10, 12, 0, 0, DateTimeKind.Utc);

        //shipping of 300 is in the order total only
        var (_, sold) = await OrderAsync(day, day, PaymentStatus.Paid, 10300, (_sizeM, 2, 4000), (_sizeL, 3, 6000));
        await ReturnAsync(sold[0], 1);
        await ReturnAsync(sold[1], 1, ReturnRequestStatus.Pending); //not accepted, not subtracted
        await OrderAsync(day, null, PaymentStatus.Pending, 9999, (_sizeM, 9, 9999)); //never paid
        await OrderAsync(day, day.AddMonths(1), PaymentStatus.Refunded, 2000, (_sizeM, 1, 2000)); //all of it came back

        var report = await _reports.GetSalesAsync(new DateOnly(year, 1, 1), new DateOnly(year, 12, 31), SalesGroupBy.Month);

        report.Totals.Orders.Should().Be(2);
        report.Totals.QuantitySold.Should().Be(6);
        report.Totals.QuantityReturned.Should().Be(2);
        report.Totals.Quantity.Should().Be(4);
        report.Totals.Amount.Should().Be(12300);
        report.Totals.NetAmount.Should().Be(8300);
        report.Periods.Select(row => (row.Period, row.Figures.NetAmount)).Should().Equal(($"{year}-05", 8300M), ($"{year}-06", 0M));

        report = await _reports.GetSalesAsync(new DateOnly(year, 1, 1), new DateOnly(year, 12, 31), SalesGroupBy.Product);

        var jeans = report.Products.Single();
        jeans.Name.Should().Be("Farmerke test");
        jeans.Figures.Quantity.Should().Be(4);
        jeans.Figures.Orders.Should().Be(2);
        jeans.Figures.NetAmount.Should().Be(8000);
        jeans.Sizes.Select(size => (size.Attributes.Single().Value, size.Quantity)).Should().Equal(("L", 3), ("M", 1));
    }

    [Test]
    public async Task RefundAndReturnOfTheSameGoodsAreSubtractedOnce()
    {
        var year = _year++;
        var day = new DateTime(year, 5, 10, 12, 0, 0, DateTimeKind.Utc);
        var (order, items) = await OrderAsync(day, day, PaymentStatus.PartiallyRefunded, 4000, (_sizeM, 2, 4000));
        order.RefundedAmount = 2000;
        await GetService<IRepository<Order>>().UpdateAsync(order, false);
        await ReturnAsync(items[0], 1);

        var report = await _reports.GetSalesAsync(new DateOnly(year, 5, 10), new DateOnly(year, 5, 10), SalesGroupBy.Day);

        report.Totals.NetAmount.Should().Be(2000);
    }

    [Test]
    public async Task CancelledAfterPaymentIsNotSold()
    {
        var year = _year++;
        var day = new DateTime(year, 5, 10, 12, 0, 0, DateTimeKind.Utc);
        var (order, _) = await OrderAsync(day, day, PaymentStatus.Paid, 4000, (_sizeM, 2, 4000));
        order.OrderStatus = OrderStatus.Cancelled;
        await GetService<IRepository<Order>>().UpdateAsync(order, false);

        var report = await _reports.GetSalesAsync(new DateOnly(year, 5, 10), new DateOnly(year, 5, 10), SalesGroupBy.Day);

        report.Totals.Quantity.Should().Be(0);
        report.Totals.NetAmount.Should().Be(0);
    }

    [Test]
    public async Task DaysFollowTheTimeZoneOfTheStore()
    {
        var year = _year++;
        var zone = GetService<IDateTimeHelper>().DefaultStoreTimeZone;
        var firstMinute = TimeZoneInfo.ConvertTimeToUtc(new DateTime(year, 7, 2, 0, 1, 0), zone);
        await OrderAsync(firstMinute, firstMinute, PaymentStatus.Paid, 100, (_sizeM, 1, 100));

        (await _reports.GetSalesAsync(new DateOnly(year, 7, 1), new DateOnly(year, 7, 1), SalesGroupBy.Day)).Totals.Orders.Should().Be(0);
        var report = await _reports.GetSalesAsync(new DateOnly(year, 7, 2), new DateOnly(year, 7, 2), SalesGroupBy.Day);
        report.Periods.Single().Period.Should().Be($"{year}-07-02");
    }

    [Test]
    public async Task OrdersAreFilteredAndHoldNoCustomerData()
    {
        var year = _year++;
        var day = new DateTime(year, 5, 10, 12, 0, 0, DateTimeKind.Utc);
        await OrderAsync(day, day, PaymentStatus.Paid, 4000, (_sizeM, 2, 4000));
        await OrderAsync(day.AddDays(1), null, PaymentStatus.Pending, 2000, (_sizeL, 1, 2000));

        var from = new DateOnly(year, 1, 1);
        var to = new DateOnly(year, 12, 31);
        var all = await _reports.GetOrdersAsync(from, to, null, null, null, 1, 1);
        all.Total.Should().Be(2);
        all.Rows.Single().PaymentStatus.Should().Be("Pending");

        var paid = await _reports.GetOrdersAsync(from, to, null, PaymentStatus.Paid, null, 1, 50);
        var item = paid.Rows.Single().Items.Single();
        item.Name.Should().Be("Farmerke test");
        item.Attributes.Single().Value.Should().Be("M");

        var json = JsonConvert.SerializeObject(paid);
        json.Should().NotContain("Petar").And.NotContain("Petra").And.NotContain("203.0.113.9").And.NotContain("customer");
    }

    [Test]
    public async Task StockHoldsNamesAndSizes()
    {
        var first = await _reports.GetStockAsync(1, 10);
        first.Rows.Should().HaveCount(10);

        var row = (await _reports.GetStockAsync(1, 1000)).Rows.Single(product => product.ProductId == _jeans.Id);
        row.Name.Should().Be("Farmerke test");
        row.Quantity.Should().Be(10);
        row.Sizes.Select(size => (size.Sku, size.Attributes.Single().Value, size.Quantity)).Should().Equal(("REPORT-1_M", "M", 7), ("REPORT-1_L", "L", 3));
    }

    private DolibarrReportsController Controller(string configuredKey, string sentKey)
    {
        var controller = new DolibarrReportsController(new DolibarrIntegrationSettings { ReportsKey = configuredKey }, new Mock<ILogger>().Object, _reports)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() }
        };
        if (sentKey is not null)
            controller.Request.Headers[DolibarrIntegrationDefaults.ReportsKeyHeader] = sentKey;

        return controller;
    }

    [TestCase(Key, Key, true)]
    [TestCase(Key, "wrong", false)]
    [TestCase(Key, null, false)]
    [TestCase(Key, "", false)]
    [TestCase("", "", false)]
    [TestCase(null, null, false)]
    [TestCase("short", "short", false)]
    public async Task OnlyTheRightKeyOpensTheReports(string configuredKey, string sentKey, bool allowed)
    {
        var controller = Controller(configuredKey, sentKey);
        var context = new ActionExecutingContext(new ActionContext(controller.HttpContext, new RouteData(), new ActionDescriptor()),
            new List<IFilterMetadata>(), new Dictionary<string, object>(), controller);
        var ran = false;

        await controller.OnActionExecutionAsync(context, () =>
        {
            ran = true;
            return Task.FromResult(new ActionExecutedContext(context, context.Filters, controller));
        });

        ran.Should().Be(allowed);
        if (!allowed)
            context.Result.Should().BeOfType<ContentResult>().Which.StatusCode.Should().Be(401);
    }

    [Test]
    public async Task WrongParametersAreRefused()
    {
        var controller = Controller(Key, Key);
        foreach (var answer in new[]
                 {
                     await controller.Orders("28.12.2026", null, null, null, null),
                     await controller.Orders(null, null, "Sent", null, null),
                     await controller.Orders(null, null, "30", null, null),
                     await controller.Orders(null, null, null, null, null, page: 0),
                     await controller.Sales(null, null, null),
                     await controller.Sales("2026-12-02", "2026-12-01", null),
                     await controller.Sales("2026-12-01", "2026-12-02", "week"),
                     await controller.Stock(page: 0)
                 })
        {
            var content = answer.Should().BeOfType<ContentResult>().Subject;
            content.StatusCode.Should().Be(400);
            JObject.Parse(content.Content).Value<string>("error").Should().NotBeNullOrEmpty();
        }
    }
}
