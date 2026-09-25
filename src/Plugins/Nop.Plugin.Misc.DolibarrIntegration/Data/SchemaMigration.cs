using FluentMigrator;
using Nop.Data.Extensions;
using Nop.Data.Migrations;
using Nop.Plugin.Misc.DolibarrIntegration.Domain;

namespace Nop.Plugin.Misc.DolibarrIntegration.Data;

[NopMigration("2026-09-16 12:00:00", "Misc.DolibarrIntegration base schema", MigrationProcessType.Installation)]
public class SchemaMigration : AutoReversingMigration
{
    #region Utilities

    /// <summary>
    /// Make a Dolibarr transfer line recordable only once
    /// </summary>
    /// <param name="migration">Migration creating the index</param>
    internal static void CreateAppliedTransferLineIndex(MigrationBase migration)
    {
        migration.Create.Index($"IX_{nameof(AppliedTransferLine)}_{nameof(AppliedTransferLine.DolibarrLineId)}")
            .OnTable(nameof(AppliedTransferLine))
            .OnColumn(nameof(AppliedTransferLine.DolibarrLineId)).Ascending()
            .WithOptions().Unique();
    }

    #endregion

    #region Methods

    /// <summary>
    /// Collect the UP migration expressions
    /// </summary>
    public override void Up()
    {
        Create.TableFor<PendingPush>();
        Create.TableFor<AppliedTransferLine>();
        CreateAppliedTransferLineIndex(this);
    }

    #endregion
}
