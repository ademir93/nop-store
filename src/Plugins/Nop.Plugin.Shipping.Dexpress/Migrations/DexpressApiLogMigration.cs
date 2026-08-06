using FluentMigrator;
using Nop.Data.Extensions;
using Nop.Data.Migrations;
using Nop.Plugin.Shipping.Dexpress.Domain;

namespace Nop.Plugin.Shipping.Dexpress.Migrations;

[NopMigration("2026/08/06 10:00:00:0000001", "Shipping.Dexpress add DexpressApiLog table", MigrationProcessType.NoMatter)]
public class DexpressApiLogMigration : AutoReversingMigration
{
    public override void Up()
    {
        Create.TableFor<DexpressApiLog>();
    }
}
