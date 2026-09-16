using System.Net;
using FluentAssertions;
using FluentMigrator.Runner;
using Moq;
using Newtonsoft.Json.Linq;
using Nop.Core.Domain.Customers;
using Nop.Data;
using Nop.Plugin.Misc.DolibarrIntegration;
using Nop.Plugin.Misc.DolibarrIntegration.Domain;
using Nop.Plugin.Misc.DolibarrIntegration.Services;
using Nop.Services.Logging;
using Nop.Tests.Nop.Services.Tests;
using NUnit.Framework;

namespace Nop.Tests.Nop.Plugin.Tests.Misc.DolibarrIntegration;

[TestFixture]
public class DrainPendingPushesTaskTests : ServiceTest
{
    [OneTimeSetUp]
    public void SetUpFixture()
    {
        PendingPushTestSchema.EnsureCreated(GetService<IMigrationRunner>());
    }

    [SetUp]
    public async Task SetUpAsync()
    {
        //every test in this fixture asserts exact counts against the whole table - start each one from
        //an empty queue rather than isolating by order id
        await GetService<IRepository<PendingPush>>().TruncateAsync();
    }

    private static DolibarrIntegrationSettings ConfiguredSettings(int batchSize = 50) => new()
    {
        Enabled = true,
        Url = "https://dolibarr.example.com/",
        Token = "token",
        DrainBatchSize = batchSize
    };

    private static PendingPush NewPendingPush(int orderId, int orderItemId, int productId, int quantity) => new()
    {
        OrderId = orderId,
        OrderItemId = orderItemId,
        ProductId = productId,
        Quantity = quantity,
        MovementType = PendingPushMovementType.Sale,
        State = PendingPushState.Pending,
        CreatedOnUtc = DateTime.UtcNow
    };

    //a brand new repository/service/task, backed by the same underlying database, stands in for what the
    //process looks like after a restart: nothing survives in memory except what was persisted
    private static (PendingPushService PendingPushService, DrainPendingPushesTask Task) CreateFreshTask(
        FakeHttpMessageHandler handler, DolibarrIntegrationSettings settings, Mock<ILogger> logger = null)
    {
        var pendingPushService = new PendingPushService(GetService<IRepository<PendingPush>>());
        var dolibarrHttpClient = new DolibarrHttpClient(new HttpClient(handler), settings, (logger ?? new Mock<ILogger>()).Object);
        var task = new DrainPendingPushesTask(dolibarrHttpClient, settings, (logger ?? new Mock<ILogger>()).Object, pendingPushService);

        return (pendingPushService, task);
    }

    [Test]
    public async Task ItMarksRowsSentOnASuccessfulDrain()
    {
        var (pendingPushService, _) = CreateFreshTask(new FakeHttpMessageHandler(), ConfiguredSettings());
        await pendingPushService.InsertPendingPushesAsync([NewPendingPush(1001, 1, 55, 2)]);

        var handler = new FakeHttpMessageHandler();
        handler.EnqueueResponse(HttpStatusCode.OK, "{\"already_completed\":false,\"items\":[]}");
        var (_, task) = CreateFreshTask(handler, ConfiguredSettings());

        await task.ExecuteAsync();

        handler.Requests.Should().HaveCount(1);
        handler.Requests[0].Body.Should().Contain("\"orderid\":1001").And.Contain("\"productid\":55");

        var rows = await GetService<IRepository<PendingPush>>().Table.ToListAsync();
        rows.Should().ContainSingle();
        rows[0].State.Should().Be(PendingPushState.Sent);
        rows[0].AttemptCount.Should().Be(1);
        rows[0].LastError.Should().BeNull();
    }

    [Test]
    public async Task ItLeavesRowsPendingOnAServerError()
    {
        var (pendingPushService, _) = CreateFreshTask(new FakeHttpMessageHandler(), ConfiguredSettings());
        await pendingPushService.InsertPendingPushesAsync([NewPendingPush(1001, 1, 55, 2)]);

        var handler = new FakeHttpMessageHandler();
        handler.EnqueueResponse(HttpStatusCode.InternalServerError, "{\"error\":\"boom\"}");
        var (_, task) = CreateFreshTask(handler, ConfiguredSettings());

        await task.ExecuteAsync();

        handler.Requests.Should().HaveCount(1);

        var rows = await GetService<IRepository<PendingPush>>().Table.ToListAsync();
        rows.Should().ContainSingle();
        rows[0].State.Should().Be(PendingPushState.Pending);
        rows[0].AttemptCount.Should().Be(1);
        rows[0].LastError.Should().NotBeNullOrEmpty();
    }

    [Test]
    public async Task ItPreservesTheQueueAcrossARestart()
    {
        //queue the row with one instance, standing in for the process that handled the paid order
        var (writingService, _) = CreateFreshTask(new FakeHttpMessageHandler(), ConfiguredSettings());
        await writingService.InsertPendingPushesAsync([NewPendingPush(1001, 1, 55, 2)]);

        //drain it with an entirely fresh instance, standing in for the process after a restart - nothing
        //here is shared with the instance above except the underlying database
        var handler = new FakeHttpMessageHandler();
        handler.EnqueueResponse(HttpStatusCode.OK, "{\"already_completed\":false,\"items\":[]}");
        var (_, restartedTask) = CreateFreshTask(handler, ConfiguredSettings());

        await restartedTask.ExecuteAsync();

        handler.Requests.Should().HaveCount(1);
        var rows = await GetService<IRepository<PendingPush>>().Table.ToListAsync();
        rows[0].State.Should().Be(PendingPushState.Sent);
    }

    [Test]
    public async Task ItSendsNothingOnASecondDrainAfterSuccess()
    {
        var (pendingPushService, _) = CreateFreshTask(new FakeHttpMessageHandler(), ConfiguredSettings());
        await pendingPushService.InsertPendingPushesAsync([NewPendingPush(1001, 1, 55, 2)]);

        var handler = new FakeHttpMessageHandler();
        handler.EnqueueResponse(HttpStatusCode.OK, "{\"already_completed\":false,\"items\":[]}");
        var (_, firstTask) = CreateFreshTask(handler, ConfiguredSettings());
        await firstTask.ExecuteAsync();

        handler.Requests.Should().HaveCount(1);

        //a second drain, again from a fresh instance, must not touch a row that is already sent
        var (_, secondTask) = CreateFreshTask(handler, ConfiguredSettings());
        await secondTask.ExecuteAsync();

        handler.Requests.Should().HaveCount(1);
    }

    [Test]
    public async Task ItSendsAllPendingLinesOfAnOrderInOneCall()
    {
        var (pendingPushService, _) = CreateFreshTask(new FakeHttpMessageHandler(), ConfiguredSettings());
        await pendingPushService.InsertPendingPushesAsync(
        [
            NewPendingPush(1001, 1, 55, 2),
            NewPendingPush(1001, 2, 77, 1)
        ]);

        var handler = new FakeHttpMessageHandler();
        handler.EnqueueResponse(HttpStatusCode.OK, "{\"already_completed\":false,\"items\":[]}");
        var (_, task) = CreateFreshTask(handler, ConfiguredSettings());

        await task.ExecuteAsync();

        handler.Requests.Should().HaveCount(1);
        var body = handler.Requests[0].Body;
        body.Should().Contain("\"productid\":55").And.Contain("\"productid\":77");

        var rows = await GetService<IRepository<PendingPush>>().Table.ToListAsync();
        rows.Should().OnlyContain(row => row.State == PendingPushState.Sent);
    }

    [Test]
    public async Task ItDoesNotDrainMoreOrdersThanTheConfiguredBatchSize()
    {
        var (pendingPushService, _) = CreateFreshTask(new FakeHttpMessageHandler(), ConfiguredSettings());
        await pendingPushService.InsertPendingPushesAsync([NewPendingPush(1001, 1, 55, 1)]);
        await pendingPushService.InsertPendingPushesAsync([NewPendingPush(1002, 2, 77, 1)]);

        var handler = new FakeHttpMessageHandler();
        handler.EnqueueResponse(HttpStatusCode.OK, "{\"already_completed\":false,\"items\":[]}");
        var (_, task) = CreateFreshTask(handler, ConfiguredSettings(batchSize: 1));

        await task.ExecuteAsync();

        //exactly one order was drained; the other is untouched and still pending for the next run
        handler.Requests.Should().HaveCount(1);
        var repository = GetService<IRepository<PendingPush>>();
        var firstRow = (await repository.Table.Where(row => row.OrderId == 1001).ToListAsync()).Single();
        var secondRow = (await repository.Table.Where(row => row.OrderId == 1002).ToListAsync()).Single();
        (firstRow.State == PendingPushState.Sent ^ secondRow.State == PendingPushState.Sent).Should().BeTrue();
    }

    [Test]
    public async Task ItOmitsTheAttributePairInTheOutboundJsonForALineWithNoAttributes()
    {
        var (pendingPushService, _) = CreateFreshTask(new FakeHttpMessageHandler(), ConfiguredSettings());
        await pendingPushService.InsertPendingPushesAsync([NewPendingPush(1001, 1, 55, 2)]);

        var handler = new FakeHttpMessageHandler();
        handler.EnqueueResponse(HttpStatusCode.OK, "{\"already_completed\":false,\"items\":[]}");
        var (_, task) = CreateFreshTask(handler, ConfiguredSettings());

        await task.ExecuteAsync();

        var body = JObject.Parse(handler.Requests[0].Body);
        var item = (JObject)body["items"]![0];
        item.Property("attribute").Should().BeNull();
        item.Property("attributeValue").Should().BeNull();
    }

    [Test]
    public async Task ItTreatsAMalformedSuccessResponseAsAppliedRatherThanAbortingTheBatch()
    {
        var (pendingPushService, _) = CreateFreshTask(new FakeHttpMessageHandler(), ConfiguredSettings());
        await pendingPushService.InsertPendingPushesAsync([NewPendingPush(1001, 1, 55, 1)]);
        await pendingPushService.InsertPendingPushesAsync([NewPendingPush(1002, 2, 66, 1)]);

        var handler = new FakeHttpMessageHandler();
        //a 200 with an empty body deserializes to a null response - this must not crash the batch, and
        //the second (well-formed) order must still be drained in the same run
        handler.EnqueueResponse(HttpStatusCode.OK, "");
        handler.EnqueueResponse(HttpStatusCode.OK, "{\"already_completed\":false,\"items\":[]}");
        var (_, task) = CreateFreshTask(handler, ConfiguredSettings());

        Func<Task> act = () => task.ExecuteAsync();
        await act.Should().NotThrowAsync();

        handler.Requests.Should().HaveCount(2);
        var rows = await GetService<IRepository<PendingPush>>().Table.ToListAsync();
        rows.Should().OnlyContain(row => row.State == PendingPushState.Sent);
    }

    [Test]
    public async Task ItDoesNothingWhenUnconfigured()
    {
        var (pendingPushService, _) = CreateFreshTask(new FakeHttpMessageHandler(), ConfiguredSettings());
        await pendingPushService.InsertPendingPushesAsync([NewPendingPush(1001, 1, 55, 2)]);

        var handler = new FakeHttpMessageHandler();
        var (_, task) = CreateFreshTask(handler, new DolibarrIntegrationSettings());

        Func<Task> act = () => task.ExecuteAsync();

        await act.Should().NotThrowAsync();
        handler.Requests.Should().BeEmpty();

        var rows = await GetService<IRepository<PendingPush>>().Table.ToListAsync();
        rows[0].State.Should().Be(PendingPushState.Pending);
    }

    [Test]
    public async Task ItLogsTheBatchSizeAndTheAppliedAlreadyAppliedAndFailedCounts()
    {
        var (pendingPushService, _) = CreateFreshTask(new FakeHttpMessageHandler(), ConfiguredSettings());
        await pendingPushService.InsertPendingPushesAsync([NewPendingPush(1001, 1, 55, 1)]);
        await pendingPushService.InsertPendingPushesAsync([NewPendingPush(1002, 2, 66, 1)]);
        await pendingPushService.InsertPendingPushesAsync([NewPendingPush(1003, 3, 77, 1)]);

        var handler = new FakeHttpMessageHandler();
        //requests are handled strictly in the order they are sent: one applied, one already-applied, one failed
        handler.EnqueueResponse(HttpStatusCode.OK, "{\"already_completed\":false,\"items\":[]}");
        handler.EnqueueResponse(HttpStatusCode.OK, "{\"already_completed\":true,\"items\":[]}");
        handler.EnqueueResponse(HttpStatusCode.InternalServerError, "{\"error\":\"boom\"}");

        var logger = new Mock<ILogger>();
        var (_, task) = CreateFreshTask(handler, ConfiguredSettings(), logger);

        await task.ExecuteAsync();

        handler.Requests.Should().HaveCount(3);
        logger.Verify(l => l.InformationAsync(
            It.Is<string>(message =>
                message.Contains("batchSize=3") &&
                message.Contains("applied=1") &&
                message.Contains("alreadyApplied=1") &&
                message.Contains("failed=1")),
            It.IsAny<Exception>(),
            It.IsAny<Customer>()), Times.Once);
    }
}
