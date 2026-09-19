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

    private static PendingPush NewReversalPendingPush(int orderId, int orderItemId, int productId, int quantity, string reversalId) => new()
    {
        OrderId = orderId,
        OrderItemId = orderItemId,
        ProductId = productId,
        Quantity = quantity,
        MovementType = PendingPushMovementType.Reversal,
        ReversalId = reversalId,
        State = PendingPushState.Pending,
        CreatedOnUtc = DateTime.UtcNow
    };

    //a brand new repository/service/task, backed by the same underlying database, stands in for what the
    //process looks like after a restart: nothing survives in memory except what was persisted
    private static (PendingPushService PendingPushService, DrainPendingPushesTask Task) CreateFreshTask(
        FakeHttpMessageHandler handler, DolibarrIntegrationSettings settings, Mock<ILogger> logger = null)
    {
        logger ??= new Mock<ILogger>();
        var pendingPushService = new PendingPushService(settings, logger.Object, GetService<IRepository<PendingPush>>());
        var dolibarrHttpClient = new DolibarrHttpClient(new HttpClient(handler), settings, logger.Object);
        var task = new DrainPendingPushesTask(dolibarrHttpClient, settings, logger.Object, pendingPushService);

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
    public async Task ItLogsWhyADrainWasSkippedWhenUnconfigured()
    {
        var logger = new Mock<ILogger>();
        var (_, task) = CreateFreshTask(new FakeHttpMessageHandler(), new DolibarrIntegrationSettings { Enabled = false }, logger);

        await task.ExecuteAsync();

        logger.Verify(l => l.InformationAsync(
            It.Is<string>(message => message.Contains("drain skipped") && message.Contains("enabled=False") && message.Contains("urlValid=False")),
            It.IsAny<Exception>(),
            It.IsAny<Customer>()), Times.Once);
    }

    [Test]
    public async Task ItLogsAnIdleDrainWhenNothingIsEligible()
    {
        var logger = new Mock<ILogger>();
        var (_, task) = CreateFreshTask(new FakeHttpMessageHandler(), ConfiguredSettings(), logger);

        await task.ExecuteAsync();

        logger.Verify(l => l.InformationAsync(
            It.Is<string>(message => message.Contains("drain idle")),
            It.IsAny<Exception>(),
            It.IsAny<Customer>()), Times.Once);
    }

    [Test]
    public async Task ItLogsEachStepOfADeliveredOrderWithoutTheToken()
    {
        var logger = new Mock<ILogger>();
        var handler = new FakeHttpMessageHandler();
        handler.EnqueueResponse(HttpStatusCode.OK,
            "{\"already_completed\":false,\"items\":[{\"fk_product\":55,\"stock_movement_id\":900,\"stock_reel\":8}]}");
        var settings = ConfiguredSettings();
        settings.Token = "sekretni-drain-token-98765";
        var (pendingPushService, task) = CreateFreshTask(handler, settings, logger);
        await pendingPushService.InsertPendingPushesAsync([NewPendingPush(7001, 1, 55, 2)]);

        await task.ExecuteAsync();

        var messages = logger.Invocations
            .Where(invocation => invocation.Method.Name == nameof(ILogger.InformationAsync))
            .Select(invocation => (string)invocation.Arguments[0])
            .ToList();

        messages.Should().Contain(message => message.Contains("inserted 1 pending row(s)") && message.Contains("orderId=7001"));
        messages.Should().Contain(message => message.Contains("claimed 1 row(s) of 1 order(s)"));
        messages.Should().Contain(message => message.Contains("drain started") && message.Contains("rows=1"));
        messages.Should().Contain(message => message.Contains("API call started") && message.Contains(DolibarrIntegrationDefaults.OrderCompletedPath)
            && message.Contains("orderId=7001") && message.Contains("productId=55 qty=2") && message.Contains("target=https://dolibarr.example.com:443"));
        messages.Should().Contain(message => message.Contains("API call succeeded") && message.Contains("status=200 (OK)")
            && message.Contains("movementId=900") && message.Contains("elapsedMs="));
        messages.Should().Contain(message => message.Contains("marked 1 row(s) as sent"));
        messages.Should().Contain(message => message.Contains("drain completed") && message.Contains("elapsedMs="));

        //no entry, at any level, may ever carry the API token
        logger.Invocations.SelectMany(invocation => invocation.Arguments)
            .OfType<string>()
            .Should().NotContain(argument => argument.Contains(settings.Token));
    }

    [Test]
    public async Task ItLogsARetryWarningThenParksTheRowWithAnErrorOnceTheAttemptCeilingIsReached()
    {
        var logger = new Mock<ILogger>();
        var settings = ConfiguredSettings();
        settings.MaxAttempts = 2;
        settings.RetryBackoffBaseSeconds = 1;
        var handler = new FakeHttpMessageHandler();
        handler.EnqueueResponse(HttpStatusCode.InternalServerError, "{\"error\":\"boom\"}");
        handler.EnqueueResponse(HttpStatusCode.InternalServerError, "{\"error\":\"boom\"}");
        var (pendingPushService, task) = CreateFreshTask(handler, settings, logger);
        await pendingPushService.InsertPendingPushesAsync([NewPendingPush(7002, 1, 55, 1)]);

        await task.ExecuteAsync();

        logger.Verify(l => l.WarningAsync(
            It.Is<string>(message => message.Contains("will be retried after backoff") && message.Contains("orderId=7002") && message.Contains("attempt=1")),
            It.IsAny<Exception>(),
            It.IsAny<Customer>()), Times.Once);

        //make the row eligible again without waiting out the backoff
        var repository = GetService<IRepository<PendingPush>>();
        var row = (await repository.Table.ToListAsync()).Single();
        row.NextAttemptOnUtc = DateTime.UtcNow.AddSeconds(-1);
        await repository.UpdateAsync(row);

        await task.ExecuteAsync();

        logger.Verify(l => l.ErrorAsync(
            It.Is<string>(message => message.Contains("parked as failed after reaching maxAttempts=2") && message.Contains("orderId=7002")),
            It.IsAny<Exception>(),
            It.IsAny<Customer>()), Times.Once);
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

    [Test]
    public async Task ItBacksOffBeforeRetryingAFailedRowRatherThanRetryingOnTheVeryNextDrain()
    {
        var settings = ConfiguredSettings();
        var (pendingPushService, _) = CreateFreshTask(new FakeHttpMessageHandler(), settings);
        await pendingPushService.InsertPendingPushesAsync([NewPendingPush(4001, 1, 55, 1)]);

        var handler = new FakeHttpMessageHandler();
        handler.EnqueueResponse(HttpStatusCode.InternalServerError, "{\"error\":\"boom\"}");
        var (_, firstTask) = CreateFreshTask(handler, settings);
        await firstTask.ExecuteAsync();

        var repository = GetService<IRepository<PendingPush>>();
        var row = (await repository.Table.ToListAsync()).Single();
        row.State.Should().Be(PendingPushState.Pending);
        row.NextAttemptOnUtc.Should().NotBeNull();
        row.NextAttemptOnUtc.Should().BeAfter(DateTime.UtcNow);

        //a drain run right after must not retry it - the backoff window has not elapsed yet
        var (_, secondTask) = CreateFreshTask(handler, settings);
        await secondTask.ExecuteAsync();

        handler.Requests.Should().HaveCount(1);
    }

    [Test]
    public async Task ItGrowsTheBackoffDelayBetweenSuccessiveFailedAttempts()
    {
        var settings = ConfiguredSettings();
        var (pendingPushService, _) = CreateFreshTask(new FakeHttpMessageHandler(), settings);
        await pendingPushService.InsertPendingPushesAsync([NewPendingPush(4101, 1, 55, 1)]);

        var repository = GetService<IRepository<PendingPush>>();

        var handler = new FakeHttpMessageHandler();
        handler.EnqueueResponse(HttpStatusCode.InternalServerError, "{\"error\":\"boom\"}");
        var (_, firstTask) = CreateFreshTask(handler, settings);
        await firstTask.ExecuteAsync();
        var afterFirstAttempt = (await repository.Table.ToListAsync()).Single();
        var firstDelay = afterFirstAttempt.NextAttemptOnUtc!.Value - afterFirstAttempt.LastAttemptOnUtc!.Value;

        //the backoff window has not elapsed for real; make the row eligible again immediately, standing
        //in for the passage of time rather than actually waiting it out in the test
        afterFirstAttempt.NextAttemptOnUtc = DateTime.UtcNow.AddSeconds(-1);
        await repository.UpdateAsync(afterFirstAttempt, publishEvent: false);

        handler.EnqueueResponse(HttpStatusCode.InternalServerError, "{\"error\":\"boom again\"}");
        var (_, secondTask) = CreateFreshTask(handler, settings);
        await secondTask.ExecuteAsync();
        var afterSecondAttempt = (await repository.Table.ToListAsync()).Single();
        var secondDelay = afterSecondAttempt.NextAttemptOnUtc!.Value - afterSecondAttempt.LastAttemptOnUtc!.Value;

        secondDelay.Should().BeGreaterThan(firstDelay);
    }

    [Test]
    public async Task ItParksARowAsFailedAfterReachingTheAttemptCeilingAndStopsRetryingItAutomatically()
    {
        var settings = ConfiguredSettings();
        settings.MaxAttempts = 2;
        var (pendingPushService, _) = CreateFreshTask(new FakeHttpMessageHandler(), settings);
        await pendingPushService.InsertPendingPushesAsync([NewPendingPush(5001, 1, 55, 1)]);

        var repository = GetService<IRepository<PendingPush>>();

        var handler = new FakeHttpMessageHandler();
        handler.EnqueueResponse(HttpStatusCode.InternalServerError, "{\"error\":\"boom\"}");
        var (_, firstAttemptTask) = CreateFreshTask(handler, settings);
        await firstAttemptTask.ExecuteAsync();

        var afterFirstAttempt = (await repository.Table.ToListAsync()).Single();
        afterFirstAttempt.State.Should().Be(PendingPushState.Pending);
        afterFirstAttempt.AttemptCount.Should().Be(1);

        //make the row eligible again immediately, standing in for the backoff window having elapsed
        afterFirstAttempt.NextAttemptOnUtc = DateTime.UtcNow.AddSeconds(-1);
        await repository.UpdateAsync(afterFirstAttempt, publishEvent: false);

        handler.EnqueueResponse(HttpStatusCode.InternalServerError, "{\"error\":\"boom again\"}");
        var (_, secondAttemptTask) = CreateFreshTask(handler, settings);
        await secondAttemptTask.ExecuteAsync();

        var afterSecondAttempt = (await repository.Table.ToListAsync()).Single();
        afterSecondAttempt.State.Should().Be(PendingPushState.Failed);
        afterSecondAttempt.AttemptCount.Should().Be(2);
        afterSecondAttempt.LastError.Should().Contain("boom again");
        afterSecondAttempt.NextAttemptOnUtc.Should().BeNull();

        //a parked row is never picked up automatically again, even though nothing is time-gating it anymore
        handler.EnqueueResponse(HttpStatusCode.OK, "{\"already_completed\":false,\"items\":[]}");
        var (_, thirdAttemptTask) = CreateFreshTask(handler, settings);
        await thirdAttemptTask.ExecuteAsync();

        handler.Requests.Should().HaveCount(2);
    }

    [Test]
    public async Task ItCanBeDeliberatelyRequeuedAfterBeingParkedAsFailed()
    {
        var settings = ConfiguredSettings();
        settings.MaxAttempts = 1;
        var (pendingPushService, _) = CreateFreshTask(new FakeHttpMessageHandler(), settings);
        await pendingPushService.InsertPendingPushesAsync([NewPendingPush(6001, 1, 55, 1)]);

        var handler = new FakeHttpMessageHandler();
        handler.EnqueueResponse(HttpStatusCode.InternalServerError, "{\"error\":\"boom\"}");
        var (_, failingTask) = CreateFreshTask(handler, settings);
        await failingTask.ExecuteAsync();

        var repository = GetService<IRepository<PendingPush>>();
        (await repository.Table.ToListAsync()).Single().State.Should().Be(PendingPushState.Failed);

        var requeuedCount = await pendingPushService.RequeueFailedPushesByOrderIdAsync(6001);
        requeuedCount.Should().Be(1);

        var requeuedRow = (await repository.Table.ToListAsync()).Single();
        requeuedRow.State.Should().Be(PendingPushState.Pending);
        requeuedRow.AttemptCount.Should().Be(0);
        requeuedRow.NextAttemptOnUtc.Should().BeNull();

        //the next drain picks it back up as if it had never failed
        handler.EnqueueResponse(HttpStatusCode.OK, "{\"already_completed\":false,\"items\":[]}");
        var (_, retryTask) = CreateFreshTask(handler, settings);
        await retryTask.ExecuteAsync();

        handler.Requests.Should().HaveCount(2);
        (await repository.Table.ToListAsync()).Single().State.Should().Be(PendingPushState.Sent);
    }

    [Test]
    public async Task AStuckClaimBecomesReclaimableOnceItsLeaseExpires()
    {
        var settings = ConfiguredSettings();
        var (pendingPushService, _) = CreateFreshTask(new FakeHttpMessageHandler(), settings);
        await pendingPushService.InsertPendingPushesAsync([NewPendingPush(9001, 1, 55, 1)]);

        //claim it but never record an outcome, standing in for a run that crashed - or failed to persist its
        //outcome - before it could release the claim
        var claimed = await pendingPushService.ClaimPendingPushesForDrainAsync(10);
        claimed.Should().ContainSingle();

        //the claim is still fresh; nothing else can take the row yet
        (await pendingPushService.ClaimPendingPushesForDrainAsync(10)).Should().BeEmpty();

        //age the claim past the lease, standing in for the passage of time
        var repository = GetService<IRepository<PendingPush>>();
        var stuckRow = (await repository.Table.ToListAsync()).Single();
        stuckRow.ClaimedOnUtc = DateTime.UtcNow - DolibarrIntegrationDefaults.ClaimLeaseDuration - TimeSpan.FromSeconds(1);
        await repository.UpdateAsync(stuckRow, publishEvent: false);

        var reclaimed = await pendingPushService.ClaimPendingPushesForDrainAsync(10);
        reclaimed.Should().ContainSingle();
    }

    [Test]
    public async Task ASecondOverlappingDrainNeverClaimsRowsTheFirstAlreadyClaimed()
    {
        var settings = ConfiguredSettings(batchSize: 10);
        var (pendingPushService, _) = CreateFreshTask(new FakeHttpMessageHandler(), settings);
        for (var orderId = 7001; orderId <= 7005; orderId++)
            await pendingPushService.InsertPendingPushesAsync([NewPendingPush(orderId, orderId, 55, 1)]);

        //simulate the claim step of two overlapping drain runs (two schedule ticks, or two web farm nodes)
        //racing for the same batch: the first claims before either has recorded an outcome, so the rows are
        //still marked claimed - not yet sent or failed - when the second tries
        var firstClaim = await pendingPushService.ClaimPendingPushesForDrainAsync(10);
        var secondClaim = await pendingPushService.ClaimPendingPushesForDrainAsync(10);

        firstClaim.Should().HaveCount(5);
        secondClaim.Should().BeEmpty();
    }

    [Test]
    public async Task ItSendsAReversalToTheOrderReversalEndpointAndMarksItSent()
    {
        var (pendingPushService, _) = CreateFreshTask(new FakeHttpMessageHandler(), ConfiguredSettings());
        await pendingPushService.InsertPendingPushesAsync([NewReversalPendingPush(2001, 1, 55, 2, "CANCEL-2001")]);

        var handler = new FakeHttpMessageHandler();
        handler.EnqueueResponse(HttpStatusCode.OK, "{\"already_reversed\":false,\"items\":[]}");
        var (_, task) = CreateFreshTask(handler, ConfiguredSettings());

        await task.ExecuteAsync();

        handler.Requests.Should().HaveCount(1);
        handler.Requests[0].Uri.AbsolutePath.Should().EndWith("/order_reversal");
        handler.Requests[0].Body.Should().Contain("\"orderid\":2001").And.Contain("\"reversalid\":\"CANCEL-2001\"").And.Contain("\"productid\":55");

        var rows = await GetService<IRepository<PendingPush>>().Table.ToListAsync();
        rows.Should().ContainSingle();
        rows[0].State.Should().Be(PendingPushState.Sent);
    }

    [Test]
    public async Task ItLeavesAReversalPendingOnAServerErrorAndRetriesItLater()
    {
        var (pendingPushService, _) = CreateFreshTask(new FakeHttpMessageHandler(), ConfiguredSettings());
        await pendingPushService.InsertPendingPushesAsync([NewReversalPendingPush(2002, 1, 55, 1, "CANCEL-2002")]);

        var handler = new FakeHttpMessageHandler();
        handler.EnqueueResponse(HttpStatusCode.InternalServerError, "{\"error\":\"boom\"}");
        var (_, task) = CreateFreshTask(handler, ConfiguredSettings());

        await task.ExecuteAsync();

        var rows = await GetService<IRepository<PendingPush>>().Table.ToListAsync();
        rows.Should().ContainSingle();
        rows[0].State.Should().Be(PendingPushState.Pending);
        rows[0].AttemptCount.Should().Be(1);
        rows[0].LastError.Should().NotBeNullOrEmpty();
    }

    [Test]
    public async Task ItSendsNothingForAReversalOnASecondDrainAfterSuccess()
    {
        var (pendingPushService, _) = CreateFreshTask(new FakeHttpMessageHandler(), ConfiguredSettings());
        await pendingPushService.InsertPendingPushesAsync([NewReversalPendingPush(2003, 1, 55, 1, "CANCEL-2003")]);

        var handler = new FakeHttpMessageHandler();
        handler.EnqueueResponse(HttpStatusCode.OK, "{\"already_reversed\":false,\"items\":[]}");
        var (_, firstTask) = CreateFreshTask(handler, ConfiguredSettings());
        await firstTask.ExecuteAsync();

        var (_, secondTask) = CreateFreshTask(handler, ConfiguredSettings());
        await secondTask.ExecuteAsync();

        handler.Requests.Should().HaveCount(1);
    }

    [Test]
    public async Task ItSendsThePendingSaleAndThePendingReversalOfTheSameOrderAsTwoSeparateCalls()
    {
        var (pendingPushService, _) = CreateFreshTask(new FakeHttpMessageHandler(), ConfiguredSettings());
        await pendingPushService.InsertPendingPushesAsync(
        [
            NewPendingPush(3001, 1, 55, 2),
            NewReversalPendingPush(3001, 1, 55, 2, "CANCEL-3001")
        ]);

        var handler = new FakeHttpMessageHandler();
        handler.EnqueueResponse(HttpStatusCode.OK, "{\"already_completed\":false,\"items\":[]}");
        handler.EnqueueResponse(HttpStatusCode.OK, "{\"already_reversed\":false,\"items\":[]}");
        var (_, task) = CreateFreshTask(handler, ConfiguredSettings());

        await task.ExecuteAsync();

        handler.Requests.Should().HaveCount(2);
        handler.Requests[0].Uri.AbsolutePath.Should().EndWith("/order_completed");
        handler.Requests[1].Uri.AbsolutePath.Should().EndWith("/order_reversal");

        var rows = await GetService<IRepository<PendingPush>>().Table.ToListAsync();
        rows.Should().OnlyContain(row => row.State == PendingPushState.Sent);
    }

    [Test]
    public async Task ItLogsTheReversalAppliedAlreadyAppliedAndFailedCounts()
    {
        var (pendingPushService, _) = CreateFreshTask(new FakeHttpMessageHandler(), ConfiguredSettings());
        await pendingPushService.InsertPendingPushesAsync([NewReversalPendingPush(3101, 1, 55, 1, "CANCEL-3101")]);
        await pendingPushService.InsertPendingPushesAsync([NewReversalPendingPush(3102, 2, 66, 1, "CANCEL-3102")]);
        await pendingPushService.InsertPendingPushesAsync([NewReversalPendingPush(3103, 3, 77, 1, "CANCEL-3103")]);

        var handler = new FakeHttpMessageHandler();
        handler.EnqueueResponse(HttpStatusCode.OK, "{\"already_reversed\":false,\"items\":[]}");
        handler.EnqueueResponse(HttpStatusCode.OK, "{\"already_reversed\":true,\"items\":[]}");
        handler.EnqueueResponse(HttpStatusCode.InternalServerError, "{\"error\":\"boom\"}");

        var logger = new Mock<ILogger>();
        var (_, task) = CreateFreshTask(handler, ConfiguredSettings(), logger);

        await task.ExecuteAsync();

        logger.Verify(l => l.InformationAsync(
            It.Is<string>(message =>
                message.Contains("reversalApplied=1") &&
                message.Contains("reversalAlreadyApplied=1") &&
                message.Contains("reversalFailed=1")),
            It.IsAny<Exception>(),
            It.IsAny<Customer>()), Times.Once);
    }

    [Test]
    public async Task NoOrderIsSentTwiceWhenTwoDrainsExecuteConcurrently()
    {
        var (pendingPushService, _) = CreateFreshTask(new FakeHttpMessageHandler(), ConfiguredSettings());
        for (var orderId = 8001; orderId <= 8010; orderId++)
            await pendingPushService.InsertPendingPushesAsync([NewPendingPush(orderId, orderId, 55, 1)]);

        var firstHandler = new FakeHttpMessageHandler();
        var secondHandler = new FakeHttpMessageHandler();
        for (var i = 0; i < 10; i++)
        {
            firstHandler.EnqueueResponse(HttpStatusCode.OK, "{\"already_completed\":false,\"items\":[]}");
            secondHandler.EnqueueResponse(HttpStatusCode.OK, "{\"already_completed\":false,\"items\":[]}");
        }

        var (_, firstTask) = CreateFreshTask(firstHandler, ConfiguredSettings(batchSize: 10));
        var (_, secondTask) = CreateFreshTask(secondHandler, ConfiguredSettings(batchSize: 10));

        await Task.WhenAll(firstTask.ExecuteAsync(), secondTask.ExecuteAsync());

        //every order was delivered exactly once, however the two runs happened to split the claim
        (firstHandler.Requests.Count + secondHandler.Requests.Count).Should().Be(10);
        var rows = await GetService<IRepository<PendingPush>>().Table.ToListAsync();
        rows.Should().HaveCount(10);
        rows.Should().OnlyContain(row => row.State == PendingPushState.Sent);
        rows.Select(row => row.OrderId).Distinct().Should().HaveCount(10);
    }
}
