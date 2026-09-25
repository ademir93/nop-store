using FluentMigrator;
using Nop.Data.Extensions;
using Nop.Data.Migrations;
using Nop.Plugin.Misc.DolibarrIntegration.Domain;

namespace Nop.Plugin.Misc.DolibarrIntegration.Data;

/// <summary>
/// Adds the AppliedTransferLine table to an already-installed plugin. A brand new install gets it from
/// <see cref="SchemaMigration"/>; this migration only matters for an environment where the plugin was
/// installed before the table existed
/// </summary>
[NopMigration("2026-09-25 12:00:00", "Misc.DolibarrIntegration applied transfer lines", MigrationProcessType.Update)]
public class AppliedTransferLineMigration : MigrationBase
{
    #region Methods

    /// <summary>
    /// Collect the UP migration expressions
    /// </summary>
    public override void Up()
    {
        if (Schema.Table(nameof(AppliedTransferLine)).Exists())
            return;

        Create.TableFor<AppliedTransferLine>();
        SchemaMigration.CreateAppliedTransferLineIndex(this);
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
