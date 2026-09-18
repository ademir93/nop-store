using FluentMigrator;
using Nop.Data.Migrations;
using Nop.Plugin.Misc.DolibarrIntegration.Domain;

namespace Nop.Plugin.Misc.DolibarrIntegration.Data;

/// <summary>
/// Adds the retry-backoff and claim columns to an already-installed PendingPush table. A brand new install
/// gets them for free from <see cref="SchemaMigration"/>, which builds the table from the entity's current
/// shape; this migration only matters for an environment where the plugin was installed before these columns
/// existed
/// </summary>
[NopMigration("2026-09-17 00:00:00", "Misc.DolibarrIntegration retry backoff and claim columns", MigrationProcessType.Update)]
public class RetryAndClaimMigration : MigrationBase
{
    #region Methods

    /// <summary>
    /// Collect the UP migration expressions
    /// </summary>
    public override void Up()
    {
        if (!Schema.Table(nameof(PendingPush)).Exists())
            return;

        if (!Schema.Table(nameof(PendingPush)).Column(nameof(PendingPush.NextAttemptOnUtc)).Exists())
            Alter.Table(nameof(PendingPush)).AddColumn(nameof(PendingPush.NextAttemptOnUtc)).AsDateTime2().Nullable();

        if (!Schema.Table(nameof(PendingPush)).Column(nameof(PendingPush.ClaimToken)).Exists())
            Alter.Table(nameof(PendingPush)).AddColumn(nameof(PendingPush.ClaimToken)).AsGuid().Nullable();

        if (!Schema.Table(nameof(PendingPush)).Column(nameof(PendingPush.ClaimedOnUtc)).Exists())
            Alter.Table(nameof(PendingPush)).AddColumn(nameof(PendingPush.ClaimedOnUtc)).AsDateTime2().Nullable();
    }

    /// <summary>
    /// Collects the DOWN migration expressions
    /// </summary>
    public override void Down()
    {
        //nothing
    }

    #endregion
}
