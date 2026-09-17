using FluentMigrator;
using Nop.Data.Migrations;
using Nop.Plugin.Misc.DolibarrIntegration.Domain;

namespace Nop.Plugin.Misc.DolibarrIntegration.Data;

/// <summary>
/// Adds the reversal id column to an already-installed PendingPush table. A brand new install gets it for
/// free from <see cref="SchemaMigration"/>, which builds the table from the entity's current shape; this
/// migration only matters for an environment where the plugin was installed before the column existed
/// </summary>
[NopMigration("2026-09-17 06:00:00", "Misc.DolibarrIntegration reversal id column", MigrationProcessType.Update)]
public class ReversalMigration : MigrationBase
{
    #region Methods

    /// <summary>
    /// Collect the UP migration expressions
    /// </summary>
    public override void Up()
    {
        if (!Schema.Table(nameof(PendingPush)).Exists())
            return;

        if (!Schema.Table(nameof(PendingPush)).Column(nameof(PendingPush.ReversalId)).Exists())
            Alter.Table(nameof(PendingPush)).AddColumn(nameof(PendingPush.ReversalId)).AsString(int.MaxValue).Nullable();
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
