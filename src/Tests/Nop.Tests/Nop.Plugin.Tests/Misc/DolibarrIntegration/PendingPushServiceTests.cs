using FluentAssertions;
using FluentMigrator.Runner;
using Nop.Data;
using Nop.Plugin.Misc.DolibarrIntegration;
using Nop.Plugin.Misc.DolibarrIntegration.Domain;
using Nop.Plugin.Misc.DolibarrIntegration.Services;
using Nop.Tests.Nop.Services.Tests;
using NUnit.Framework;

namespace Nop.Tests.Nop.Plugin.Tests.Misc.DolibarrIntegration;

[TestFixture]
public class PendingPushServiceTests : ServiceTest
{
    [OneTimeSetUp]
    public void SetUpFixture()
    {
        PendingPushTestSchema.EnsureCreated(GetService<IMigrationRunner>());
    }

    [SetUp]
    public async Task SetUpAsync()
    {
        await GetService<IRepository<PendingPush>>().TruncateAsync();
    }

    private static PendingPushService CreateService() =>
        new(new DolibarrIntegrationSettings(), GetService<IRepository<PendingPush>>());

    private static PendingPush NewPendingPush(int orderId, int productId, PendingPushState state,
        int attemptCount = 0, DateTime? lastAttemptOnUtc = null, string lastError = null) => new()
    {
        OrderId = orderId,
        OrderItemId = orderId,
        ProductId = productId,
        Quantity = 1,
        MovementType = PendingPushMovementType.Sale,
        State = state,
        AttemptCount = attemptCount,
        LastAttemptOnUtc = lastAttemptOnUtc,
        LastError = lastError,
        CreatedOnUtc = DateTime.UtcNow
    };

    [Test]
    public async Task ItReportsNoLastSuccessfulPushWhenNothingHasEverBeenSent()
    {
        var service = CreateService();
        await service.InsertPendingPushesAsync([NewPendingPush(1001, 55, PendingPushState.Pending)]);

        (await service.GetLastSuccessfulPushOnUtcAsync()).Should().BeNull();
    }

    [Test]
    public async Task ItReportsTheMostRecentSuccessfulPush()
    {
        var service = CreateService();
        var earlier = DateTime.UtcNow.AddHours(-2);
        var later = DateTime.UtcNow.AddMinutes(-5);

        await service.InsertPendingPushesAsync(
        [
            NewPendingPush(1001, 55, PendingPushState.Sent, attemptCount: 1, lastAttemptOnUtc: earlier),
            NewPendingPush(1002, 66, PendingPushState.Sent, attemptCount: 1, lastAttemptOnUtc: later),
            NewPendingPush(1003, 77, PendingPushState.Pending)
        ]);

        var lastSuccessfulPushOnUtc = await service.GetLastSuccessfulPushOnUtcAsync();

        lastSuccessfulPushOnUtc.Should().BeCloseTo(later, TimeSpan.FromSeconds(1));
    }

    [Test]
    public async Task ItCountsOnlyPendingRowsAsPending()
    {
        var service = CreateService();
        await service.InsertPendingPushesAsync(
        [
            NewPendingPush(1001, 55, PendingPushState.Pending),
            NewPendingPush(1002, 66, PendingPushState.Pending),
            NewPendingPush(1003, 77, PendingPushState.Sent),
            NewPendingPush(1004, 88, PendingPushState.Failed)
        ]);

        (await service.GetPendingCountAsync()).Should().Be(2);
    }

    [Test]
    public async Task ItCountsOnlyFailedRowsAsFailed()
    {
        var service = CreateService();
        await service.InsertPendingPushesAsync(
        [
            NewPendingPush(1001, 55, PendingPushState.Pending),
            NewPendingPush(1002, 66, PendingPushState.Failed),
            NewPendingPush(1003, 77, PendingPushState.Failed),
            NewPendingPush(1004, 88, PendingPushState.Sent)
        ]);

        (await service.GetFailedCountAsync()).Should().Be(2);
    }

    [Test]
    public async Task ItReturnsRecentFailuresNewestAttemptFirstAndExcludesOtherStates()
    {
        var service = CreateService();
        var older = DateTime.UtcNow.AddHours(-1);
        var newer = DateTime.UtcNow.AddMinutes(-1);

        await service.InsertPendingPushesAsync(
        [
            NewPendingPush(1001, 55, PendingPushState.Failed, attemptCount: 5, lastAttemptOnUtc: older, lastError: "boom"),
            NewPendingPush(1002, 66, PendingPushState.Failed, attemptCount: 3, lastAttemptOnUtc: newer, lastError: "boom again"),
            NewPendingPush(1003, 77, PendingPushState.Pending),
            NewPendingPush(1004, 88, PendingPushState.Sent)
        ]);

        var recentFailures = await service.GetRecentFailuresAsync(10);

        recentFailures.Should().HaveCount(2);
        recentFailures[0].OrderId.Should().Be(1002);
        recentFailures[0].LastError.Should().Be("boom again");
        recentFailures[1].OrderId.Should().Be(1001);
    }

    [Test]
    public async Task ItBreaksATieOnLastAttemptOnUtcByIdSoOrderingIsDeterministic()
    {
        //RecordAttemptAsync stamps one attemptedOnUtc across a whole batch, so rows that fail together in
        //the same drain run share an identical LastAttemptOnUtc - order must still be deterministic
        var service = CreateService();
        var sharedAttemptOnUtc = DateTime.UtcNow;

        await service.InsertPendingPushesAsync(
        [
            NewPendingPush(1001, 55, PendingPushState.Failed, attemptCount: 1, lastAttemptOnUtc: sharedAttemptOnUtc),
            NewPendingPush(1002, 66, PendingPushState.Failed, attemptCount: 1, lastAttemptOnUtc: sharedAttemptOnUtc)
        ]);

        var recentFailures = await service.GetRecentFailuresAsync(10);

        recentFailures.Should().HaveCount(2);
        recentFailures[0].Id.Should().BeGreaterThan(recentFailures[1].Id);
    }

    [Test]
    public async Task ItLimitsTheNumberOfRecentFailuresReturned()
    {
        var service = CreateService();
        for (var orderId = 1; orderId <= 5; orderId++)
        {
            await service.InsertPendingPushesAsync(
                [NewPendingPush(orderId, orderId, PendingPushState.Failed, attemptCount: 1, lastAttemptOnUtc: DateTime.UtcNow)]);
        }

        var recentFailures = await service.GetRecentFailuresAsync(3);

        recentFailures.Should().HaveCount(3);
    }
}
