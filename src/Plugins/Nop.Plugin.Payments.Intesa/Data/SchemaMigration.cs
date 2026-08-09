using FluentMigrator;
using Nop.Data.Extensions;
using Nop.Data.Migrations;
using Nop.Plugin.Payments.Intesa.Domain;

namespace Nop.Plugin.Payments.Intesa.Data;

/// <summary>
/// Creates the plugin's transaction log table. MigrationProcessType.NoMatter (rather than
/// Installation) is deliberate: the plugin may already be installed, and the table must then be
/// created on the next application start. AutoReversingMigration drops the table automatically
/// on uninstall.
/// </summary>
[NopMigration("2026-08-09 12:00:00", "Payments.Intesa transaction log table", MigrationProcessType.NoMatter)]
public class SchemaMigration : AutoReversingMigration
{
    #region Methods

    /// <summary>
    /// Collect the UP migration expressions
    /// </summary>
    public override void Up()
    {
        Create.TableFor<IntesaTransaction>();
    }

    #endregion
}
