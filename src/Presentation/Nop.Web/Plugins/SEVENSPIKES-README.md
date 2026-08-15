# Seven Spikes plugins (Voyage theme package)

These 16 `SevenSpikes.*` folders are the Seven Spikes "Voyage" theme package for
nopCommerce 4.90, installed from `NopVoyageTheme_4.9.14.231`. The plugins are
pre-compiled (net9.0), vendor-supplied binaries with no source available — they
cannot be rebuilt from this repository.

The companion theme content lives at `src/Presentation/Nop.Web/Themes/Voyage/`
(tracked; discovered automatically by ThemeProvider via `theme.json`, needs no
registration).

## Install order (admin UI)

`SevenSpikes.Core` must be installed and enabled first. All 15 other plugins
declare `DependsOnSystemNames: ["SevenSpikes.Core"]`, and the Core plugin is
what registers the view-location expander that resolves each plugin's per-theme
`Themes/Voyage/*.cshtml` overrides. Without it, theme-specific plugin views do
not resolve.

## Build/solution notes

Nothing is registered in `NopCommerce.sln` — there are no projects.
`Nop.Web.csproj` publishes `Plugins/**` from disk, which is how these reach the
image.

**Warning — maintenance hazard:** `dotnet build` runs the `NopClear` target
(`src/Build/ClearPluginAssemblies.proj`), which deletes from every plugin
folder any `*.dll`/`*.pdb` whose filename also appears in `Nop.Web/bin/<Config>`.
Today no vendor DLL name collides, so nothing is deleted. But if a future NuGet
package adds `Lucene.Net*`, `J2N`, or `dotless.Core` to Nop.Web's output, those
tracked vendor DLLs will be silently deleted from the working tree on build.
If `git status` ever shows deleted DLLs here, that is the cause —
`git checkout` them and reconcile the dependency.

The vendor's bundled `Lucene.Net 4.8.0-beta00013`, `J2N`, and `dotless.Core`
are .NET-Standard-era binaries (2018–2020) loaded into net9.0.

## Upgrading

Replace the folder contents from a new vendor package; there is no
source-level merge.
