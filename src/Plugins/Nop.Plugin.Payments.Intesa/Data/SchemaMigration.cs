using FluentMigrator;
using Nop.Data.Extensions;
using Nop.Data.Migrations;
using Nop.Plugin.Payments.Intesa.Domain;

namespace Nop.Plugin.Payments.Intesa.Data;

/// <summary>
/// Creates the plugin's transaction log table.
/// IMPORTANT: plugin migrations are applied ONLY when PluginService.InsertPluginData runs - on
/// plugin install, or on the next application start AFTER plugin.json's "Version" is bumped
/// (PluginService.UpdatePluginsAsync skips a plugin whose installed version equals the descriptor
/// version). A plain application restart never applies them, regardless of
/// MigrationProcessType.NoMatter (which only makes the migration eligible for both the install
/// and the update pass). Therefore ANY future schema change to this plugin must be accompanied
/// by a plugin.json version bump. AutoReversingMigration drops the table automatically on
/// uninstall (provided the migration was recorded as applied).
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
