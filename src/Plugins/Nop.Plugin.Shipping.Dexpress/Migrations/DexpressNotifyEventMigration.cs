using FluentMigrator;
using Nop.Data.Extensions;
using Nop.Data.Migrations;
using Nop.Plugin.Shipping.Dexpress.Domain;

namespace Nop.Plugin.Shipping.Dexpress.Migrations;

[NopMigration("2026/08/06 10:00:00:0000002", "Shipping.Dexpress add DexpressNotifyEvent table", MigrationProcessType.NoMatter)]
public class DexpressNotifyEventMigration : AutoReversingMigration
{
    public override void Up()
    {
        Create.TableFor<DexpressNotifyEvent>();
    }
}
