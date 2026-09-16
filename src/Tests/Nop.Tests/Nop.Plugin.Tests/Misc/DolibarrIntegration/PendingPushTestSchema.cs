using FluentMigrator.Runner;
using Nop.Plugin.Misc.DolibarrIntegration.Data;

namespace Nop.Tests.Nop.Plugin.Tests.Misc.DolibarrIntegration;

/// <summary>
/// Creates the plugin's PendingPush table directly against the migration runner, once per test process.
/// The runner's assembly scan is fixed at DI container build time (see BaseNopTest's static constructor),
/// which normally happens before the plugin assembly is ever loaded, so <see cref="IMigrationManager"/>
/// never discovers this migration on its own - running the migration instance directly sidesteps that
/// </summary>
internal static class PendingPushTestSchema
{
    //the test assembly runs with [assembly: LevelOfParallelism(1)] (see AssemblyInfo.cs), so this can
    //never be entered concurrently - a plain guard is enough, no lock needed
    private static bool _created;

    internal static void EnsureCreated(IMigrationRunner migrationRunner)
    {
        if (_created)
            return;

        migrationRunner.Up(new SchemaMigration());
        _created = true;
    }
}
