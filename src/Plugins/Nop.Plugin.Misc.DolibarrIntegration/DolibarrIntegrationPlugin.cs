using Nop.Core;
using Nop.Services.Common;
using Nop.Services.Configuration;
using Nop.Services.Localization;
using Nop.Services.Logging;
using Nop.Services.Plugins;
using Nop.Services.ScheduleTasks;

namespace Nop.Plugin.Misc.DolibarrIntegration;

/// <summary>
/// Represents Dolibarr integration plugin
/// </summary>
public class DolibarrIntegrationPlugin : BasePlugin, IMiscPlugin
{
    #region Fields

    private readonly ILanguageService _languageService;
    private readonly ILocalizationService _localizationService;
    private readonly ILogger _logger;
    private readonly IScheduleTaskService _scheduleTaskService;
    private readonly ISettingService _settingService;
    private readonly IWebHelper _webHelper;

    #endregion

    #region Ctor

    public DolibarrIntegrationPlugin(ILanguageService languageService,
        ILocalizationService localizationService,
        ILogger logger,
        IScheduleTaskService scheduleTaskService,
        ISettingService settingService,
        IWebHelper webHelper)
    {
        _languageService = languageService;
        _localizationService = localizationService;
        _logger = logger;
        _scheduleTaskService = scheduleTaskService;
        _settingService = settingService;
        _webHelper = webHelper;
    }

    #endregion

    #region Methods

    /// <summary>
    /// Gets a configuration page URL
    /// </summary>
    public override string GetConfigurationPageUrl()
    {
        return $"{_webHelper.GetStoreLocation()}Admin/DolibarrIntegration/Configure";
    }

    /// <summary>
    /// Install the plugin
    /// </summary>
    /// <returns>A task that represents the asynchronous operation</returns>
    public override async Task InstallAsync()
    {
        await _logger.InformationAsync("Dolibarr plugin install started");

        await _settingService.SaveSettingAsync(new DolibarrIntegrationSettings
        {
            Enabled = true,
            SizeAttributeName = DolibarrIntegrationDefaults.DefaultSizeAttributeName,
            DrainBatchSize = DolibarrIntegrationDefaults.DefaultDrainBatchSize,
            MaxAttempts = DolibarrIntegrationDefaults.DefaultMaxAttempts,
            RetryBackoffBaseSeconds = DolibarrIntegrationDefaults.DefaultRetryBackoffBaseSeconds,
            RetryBackoffMaxSeconds = DolibarrIntegrationDefaults.DefaultRetryBackoffMaxSeconds
        });

        if (await _scheduleTaskService.GetTaskByTypeAsync(DolibarrIntegrationDefaults.SyncProductsTask.Type) is null)
        {
            await _scheduleTaskService.InsertTaskAsync(new()
            {
                Enabled = true,
                StopOnError = false,
                LastEnabledUtc = DateTime.UtcNow,
                Name = DolibarrIntegrationDefaults.SyncProductsTask.Name,
                Type = DolibarrIntegrationDefaults.SyncProductsTask.Type,
                Seconds = DolibarrIntegrationDefaults.SyncProductsTask.Period
            });
        }

        if (await _scheduleTaskService.GetTaskByTypeAsync(DolibarrIntegrationDefaults.DrainPendingPushesTask.Type) is null)
        {
            await _scheduleTaskService.InsertTaskAsync(new()
            {
                Enabled = true,
                StopOnError = false,
                LastEnabledUtc = DateTime.UtcNow,
                Name = DolibarrIntegrationDefaults.DrainPendingPushesTask.Name,
                Type = DolibarrIntegrationDefaults.DrainPendingPushesTask.Type,
                Seconds = DolibarrIntegrationDefaults.DrainPendingPushesTask.Period
            });
        }

        await AddLocaleResourcesAsync();

        await base.InstallAsync();

        await _logger.InformationAsync(
            $"Dolibarr plugin installed: settings saved with defaults, schedule tasks registered ({DolibarrIntegrationDefaults.SyncProductsTask.Name} enabled every {DolibarrIntegrationDefaults.SyncProductsTask.Period}s, " +
            $"{DolibarrIntegrationDefaults.DrainPendingPushesTask.Name} enabled every {DolibarrIntegrationDefaults.DrainPendingPushesTask.Period}s), locale resources added");
    }

    /// <summary>
    /// Runs on the plugin-update path (triggered by a plugin.json version bump). Registers the
    /// locale resources so a store where this plugin is already installed also picks up the
    /// Serbian translations, since InstallAsync only ever runs once.
    /// </summary>
    /// <param name="currentVersion">Current version of plugin</param>
    /// <param name="targetVersion">New version of plugin</param>
    /// <returns>A task that represents the asynchronous operation</returns>
    public override async Task UpdateAsync(string currentVersion, string targetVersion)
    {
        await AddLocaleResourcesAsync();

        //before 4.90.3 the product sync was a stub and its task was registered disabled; it now pulls transfers
        var syncEnabled = false;
        if (Version.TryParse(currentVersion, out var current) && current < new Version(4, 90, 3))
        {
            var scheduleTask = await _scheduleTaskService.GetTaskByTypeAsync(DolibarrIntegrationDefaults.SyncProductsTask.Type);
            if (scheduleTask is { Enabled: false })
            {
                scheduleTask.Enabled = true;
                scheduleTask.LastEnabledUtc = DateTime.UtcNow;
                await _scheduleTaskService.UpdateTaskAsync(scheduleTask);
                syncEnabled = true;
            }
        }

        await base.UpdateAsync(currentVersion, targetVersion);

        await _logger.InformationAsync($"Dolibarr plugin updated from {currentVersion} to {targetVersion}: locale resources refreshed" +
            (syncEnabled ? $", {DolibarrIntegrationDefaults.SyncProductsTask.Name} enabled" : string.Empty));
    }

    /// <summary>
    /// Uninstall the plugin
    /// </summary>
    /// <returns>A task that represents the asynchronous operation</returns>
    public override async Task UninstallAsync()
    {
        await _logger.InformationAsync("Dolibarr plugin uninstall started");

        await _settingService.DeleteSettingAsync<DolibarrIntegrationSettings>();

        var scheduleTask = await _scheduleTaskService.GetTaskByTypeAsync(DolibarrIntegrationDefaults.SyncProductsTask.Type);
        if (scheduleTask is not null)
            await _scheduleTaskService.DeleteTaskAsync(scheduleTask);

        var drainTask = await _scheduleTaskService.GetTaskByTypeAsync(DolibarrIntegrationDefaults.DrainPendingPushesTask.Type);
        if (drainTask is not null)
            await _scheduleTaskService.DeleteTaskAsync(drainTask);

        await _localizationService.DeleteLocaleResourcesAsync("Plugins.Misc.DolibarrIntegration");

        await base.UninstallAsync();

        await _logger.InformationAsync("Dolibarr plugin uninstalled: settings, schedule tasks and locale resources removed");
    }

    /// <summary>
    /// Add or update the English locale resources for the configuration screen, plus their Serbian
    /// (sr-Latn) translations for any installed language whose culture starts with "sr" - the store's
    /// admin audience works in a Serbian-language admin. Called from both InstallAsync and UpdateAsync
    /// since the latter is what runs for a store where this plugin is already installed.
    /// </summary>
    /// <returns>A task that represents the asynchronous operation</returns>
    protected virtual async Task AddLocaleResourcesAsync()
    {
        await _localizationService.AddOrUpdateLocaleResourceAsync(new Dictionary<string, string>
        {
            ["Plugins.Misc.DolibarrIntegration.Configuration.Fields.Enabled"] = "Enabled",
            ["Plugins.Misc.DolibarrIntegration.Configuration.Fields.Enabled.Hint"] = "Enable or disable sending paid orders to Dolibarr. While disabled, no data is sent and no configuration error can affect checkout.",
            ["Plugins.Misc.DolibarrIntegration.Configuration.Fields.Url"] = "URL",
            ["Plugins.Misc.DolibarrIntegration.Configuration.Fields.Url.Hint"] = "Enter the base URL of your Dolibarr instance API endpoint.",
            ["Plugins.Misc.DolibarrIntegration.Configuration.Fields.Url.NotAbsolute"] = "The URL must be a complete, absolute address, e.g. https://your-dolibarr-instance.example.com/",
            ["Plugins.Misc.DolibarrIntegration.Configuration.Fields.Url.InvalidScheme"] = "The URL must start with http:// or https://",
            ["Plugins.Misc.DolibarrIntegration.Configuration.Fields.Token"] = "API token",
            ["Plugins.Misc.DolibarrIntegration.Configuration.Fields.Token.Hint"] = "Enter the API token used to authenticate with the Dolibarr API.",
            ["Plugins.Misc.DolibarrIntegration.Configuration.Fields.WarehouseId"] = "Warehouse",
            ["Plugins.Misc.DolibarrIntegration.Configuration.Fields.WarehouseId.Hint"] = "Select the nopCommerce warehouse to synchronize stock with Dolibarr.",
            ["Plugins.Misc.DolibarrIntegration.Configuration.Fields.SizeAttributeName"] = "Size attribute name",
            ["Plugins.Misc.DolibarrIntegration.Configuration.Fields.SizeAttributeName.Hint"] = "Enter the name of the product attribute that represents size. Only this attribute is sent to Dolibarr when an order is paid.",
            ["Plugins.Misc.DolibarrIntegration.Configuration.Fields.SizeAttributeName.Required"] = "The size attribute name cannot be empty while the integration is enabled: every paid order with product attributes would fail to send.",
            ["Plugins.Misc.DolibarrIntegration.Configuration.Fields.ReportsKey"] = "Reports key",
            ["Plugins.Misc.DolibarrIntegration.Configuration.Fields.ReportsKey.Hint"] = "Dolibarr sends this key to read orders, sales and stock of this shop. It can only read, and gets no customer data. Leave it empty to turn the reports off.",
            ["Plugins.Misc.DolibarrIntegration.Configuration.Fields.ReportsKey.Generate"] = "Generate key",
            ["Plugins.Misc.DolibarrIntegration.Configuration.Fields.ReportsKey.GenerateHint"] = "Copy the key to the nopCommerce module in Dolibarr, then save here.",
            ["Plugins.Misc.DolibarrIntegration.Configuration.Fields.ReportsKey.TooShort"] = "The reports key must have at least 32 characters.",
            ["Plugins.Misc.DolibarrIntegration.Configuration.RequeueFailedPushes.Title"] = "Requeue a failed order",
            ["Plugins.Misc.DolibarrIntegration.Configuration.RequeueFailedPushes.OrderId"] = "Order ID",
            ["Plugins.Misc.DolibarrIntegration.Configuration.RequeueFailedPushes.Hint"] = "A push is parked as failed once it exhausts its retry attempts and is no longer retried automatically. Enter the order ID here to reset its failed rows to pending; the next scheduled drain will retry them.",
            ["Plugins.Misc.DolibarrIntegration.Configuration.RequeueFailedPushes.Button"] = "Requeue",
            ["Plugins.Misc.DolibarrIntegration.Configuration.RequeueFailedPushes.Success"] = "{0} row(s) of order {1} were reset to pending and will be retried on the next drain.",
            ["Plugins.Misc.DolibarrIntegration.Configuration.RequeueFailedPushes.NothingToRequeue"] = "Order {0} has no rows parked as failed.",
            ["Plugins.Misc.DolibarrIntegration.Configuration.Status.Title"] = "Status",
            ["Plugins.Misc.DolibarrIntegration.Configuration.Status.LastSuccessfulPush"] = "Last successful push",
            ["Plugins.Misc.DolibarrIntegration.Configuration.Status.LastSuccessfulPush.Never"] = "Never",
            ["Plugins.Misc.DolibarrIntegration.Configuration.Status.PendingCount"] = "Pending",
            ["Plugins.Misc.DolibarrIntegration.Configuration.Status.FailedCount"] = "Failed",
            ["Plugins.Misc.DolibarrIntegration.Configuration.Status.RecentFailures.Title"] = "Recent failures",
            ["Plugins.Misc.DolibarrIntegration.Configuration.Status.RecentFailures.Empty"] = "No pushes are currently parked as failed.",
            ["Plugins.Misc.DolibarrIntegration.Configuration.Status.RecentFailures.OrderId"] = "Order",
            ["Plugins.Misc.DolibarrIntegration.Configuration.Status.RecentFailures.ProductId"] = "Product",
            ["Plugins.Misc.DolibarrIntegration.Configuration.Status.RecentFailures.AttemptCount"] = "Attempts",
            ["Plugins.Misc.DolibarrIntegration.Configuration.Status.RecentFailures.LastAttemptOn"] = "Last attempt",
            ["Plugins.Misc.DolibarrIntegration.Configuration.Status.RecentFailures.LastError"] = "Reason",
            ["Plugins.Misc.DolibarrIntegration.Configuration.Status.RecentFailures.Retry"] = "Retry",
            ["Plugins.Misc.DolibarrIntegration.Configuration.TestConnection.Button"] = "Test connection",
            ["Plugins.Misc.DolibarrIntegration.Configuration.TestConnection.InvalidUrl"] = "Enter a valid URL (starting with http:// or https://) before testing the connection.",
            ["Plugins.Misc.DolibarrIntegration.Configuration.TestConnection.Success"] = "Connected. Dolibarr {0}, module {1}.",
            ["Plugins.Misc.DolibarrIntegration.Configuration.TestConnection.Timeout"] = "The request timed out. Dolibarr did not respond in time - check the network path.",
            ["Plugins.Misc.DolibarrIntegration.Configuration.TestConnection.ConnectionFailure"] = "Could not reach the host. Check the URL and the network path.",
            ["Plugins.Misc.DolibarrIntegration.Configuration.TestConnection.AuthenticationRejected"] = "The API token was rejected.",
            ["Plugins.Misc.DolibarrIntegration.Configuration.TestConnection.EndpointNotFound"] = "The endpoint was not found. The Dolibarr module may be missing or disabled.",
            ["Plugins.Misc.DolibarrIntegration.Configuration.TestConnection.RequestFailed"] = "The request failed."
        });

        //Serbian (sr-Latn) translations of the configuration screen - the store's admin audience works
        //in a Serbian-language admin; registered further below per installed language whose culture
        //starts with "sr" (see Nop.Plugin.Payments.Intesa.IntesaPaymentProcessor.AddLocaleResourcesAsync
        //for why: AddOrUpdateLocaleResourceAsync matches LanguageCulture with an exact ordinal
        //comparison, so a hardcoded culture list would miss e.g. a language recorded as "sr-Latn",
        //"sr-RS" or plain "sr")
        var serbianResources = new Dictionary<string, string>
        {
            ["Plugins.Misc.DolibarrIntegration.Configuration.Fields.Enabled"] = "Omogućeno",
            ["Plugins.Misc.DolibarrIntegration.Configuration.Fields.Enabled.Hint"] = "Omogućite ili onemogućite slanje plaćenih narudžbina u Dolibarr. Dok je onemogućeno, podaci se ne šalju i greška u podešavanjima ne može uticati na proces plaćanja.",
            ["Plugins.Misc.DolibarrIntegration.Configuration.Fields.Url"] = "URL",
            ["Plugins.Misc.DolibarrIntegration.Configuration.Fields.Url.Hint"] = "Unesite osnovni URL API krajnje tačke vaše Dolibarr instance.",
            ["Plugins.Misc.DolibarrIntegration.Configuration.Fields.Url.NotAbsolute"] = "URL mora biti potpuna, apsolutna adresa, npr. https://vasa-dolibarr-instanca.example.com/",
            ["Plugins.Misc.DolibarrIntegration.Configuration.Fields.Url.InvalidScheme"] = "URL mora počinjati sa http:// ili https://",
            ["Plugins.Misc.DolibarrIntegration.Configuration.Fields.Token"] = "API token",
            ["Plugins.Misc.DolibarrIntegration.Configuration.Fields.Token.Hint"] = "Unesite API token koji se koristi za autentifikaciju sa Dolibarr API-jem.",
            ["Plugins.Misc.DolibarrIntegration.Configuration.Fields.WarehouseId"] = "Skladište",
            ["Plugins.Misc.DolibarrIntegration.Configuration.Fields.WarehouseId.Hint"] = "Izaberite nopCommerce skladište čije se zalihe sinhronizuju sa Dolibarr-om.",
            ["Plugins.Misc.DolibarrIntegration.Configuration.Fields.SizeAttributeName"] = "Naziv atributa za veličinu",
            ["Plugins.Misc.DolibarrIntegration.Configuration.Fields.SizeAttributeName.Hint"] = "Unesite naziv atributa proizvoda koji predstavlja veličinu. Samo ovaj atribut se šalje u Dolibarr kada je narudžbina plaćena.",
            ["Plugins.Misc.DolibarrIntegration.Configuration.Fields.SizeAttributeName.Required"] = "Naziv atributa za veličinu ne sme biti prazan dok je integracija omogućena: slanje bi bilo neuspešno za svaku plaćenu narudžbinu sa atributima proizvoda.",
            ["Plugins.Misc.DolibarrIntegration.Configuration.Fields.ReportsKey"] = "Ključ za izveštaje",
            ["Plugins.Misc.DolibarrIntegration.Configuration.Fields.ReportsKey.Hint"] = "Dolibarr šalje ovaj ključ da bi čitao narudžbine, prodaju i zalihe ove prodavnice. Može samo da čita i ne dobija podatke o kupcima. Ostavite prazno da isključite izveštaje.",
            ["Plugins.Misc.DolibarrIntegration.Configuration.Fields.ReportsKey.Generate"] = "Napravi ključ",
            ["Plugins.Misc.DolibarrIntegration.Configuration.Fields.ReportsKey.GenerateHint"] = "Kopirajte ključ u nopCommerce modul u Dolibarr-u, pa sačuvajte ovde.",
            ["Plugins.Misc.DolibarrIntegration.Configuration.Fields.ReportsKey.TooShort"] = "Ključ za izveštaje mora imati najmanje 32 znaka.",
            ["Plugins.Misc.DolibarrIntegration.Configuration.RequeueFailedPushes.Title"] = "Ponovo pošalji neuspelu narudžbinu",
            ["Plugins.Misc.DolibarrIntegration.Configuration.RequeueFailedPushes.OrderId"] = "ID narudžbine",
            ["Plugins.Misc.DolibarrIntegration.Configuration.RequeueFailedPushes.Hint"] = "Slanje se označava kao neuspelo kada potroši sve pokušaje ponavljanja i više se ne pokušava automatski. Unesite ID narudžbine ovde da biste njene neuspele stavke vratili u status na čekanju; sledeće zakazano pražnjenje reda će ih ponovo pokušati.",
            ["Plugins.Misc.DolibarrIntegration.Configuration.RequeueFailedPushes.Button"] = "Ponovo pošalji",
            ["Plugins.Misc.DolibarrIntegration.Configuration.RequeueFailedPushes.Success"] = "{0} stavka(e) narudžbine {1} vraćeno je u status na čekanju i biće ponovo poslato prilikom sledećeg pražnjenja reda.",
            ["Plugins.Misc.DolibarrIntegration.Configuration.RequeueFailedPushes.NothingToRequeue"] = "Narudžbina {0} nema stavki označenih kao neuspele.",
            ["Plugins.Misc.DolibarrIntegration.Configuration.Status.Title"] = "Status",
            ["Plugins.Misc.DolibarrIntegration.Configuration.Status.LastSuccessfulPush"] = "Poslednje uspešno slanje",
            ["Plugins.Misc.DolibarrIntegration.Configuration.Status.LastSuccessfulPush.Never"] = "Nikada",
            ["Plugins.Misc.DolibarrIntegration.Configuration.Status.PendingCount"] = "Na čekanju",
            ["Plugins.Misc.DolibarrIntegration.Configuration.Status.FailedCount"] = "Neuspešno",
            ["Plugins.Misc.DolibarrIntegration.Configuration.Status.RecentFailures.Title"] = "Nedavni neuspesi",
            ["Plugins.Misc.DolibarrIntegration.Configuration.Status.RecentFailures.Empty"] = "Trenutno nema slanja označenih kao neuspešna.",
            ["Plugins.Misc.DolibarrIntegration.Configuration.Status.RecentFailures.OrderId"] = "Narudžbina",
            ["Plugins.Misc.DolibarrIntegration.Configuration.Status.RecentFailures.ProductId"] = "Proizvod",
            ["Plugins.Misc.DolibarrIntegration.Configuration.Status.RecentFailures.AttemptCount"] = "Pokušaji",
            ["Plugins.Misc.DolibarrIntegration.Configuration.Status.RecentFailures.LastAttemptOn"] = "Poslednji pokušaj",
            ["Plugins.Misc.DolibarrIntegration.Configuration.Status.RecentFailures.LastError"] = "Razlog",
            ["Plugins.Misc.DolibarrIntegration.Configuration.Status.RecentFailures.Retry"] = "Pokušaj ponovo",
            ["Plugins.Misc.DolibarrIntegration.Configuration.TestConnection.Button"] = "Testiraj konekciju",
            ["Plugins.Misc.DolibarrIntegration.Configuration.TestConnection.InvalidUrl"] = "Unesite ispravan URL (koji počinje sa http:// ili https://) pre testiranja konekcije.",
            ["Plugins.Misc.DolibarrIntegration.Configuration.TestConnection.Success"] = "Povezano. Dolibarr {0}, modul {1}.",
            ["Plugins.Misc.DolibarrIntegration.Configuration.TestConnection.Timeout"] = "Zahtev je istekao. Dolibarr nije odgovorio na vreme - proverite mrežnu putanju.",
            ["Plugins.Misc.DolibarrIntegration.Configuration.TestConnection.ConnectionFailure"] = "Host nije dostupan. Proverite URL i mrežnu putanju.",
            ["Plugins.Misc.DolibarrIntegration.Configuration.TestConnection.AuthenticationRejected"] = "API token je odbijen.",
            ["Plugins.Misc.DolibarrIntegration.Configuration.TestConnection.EndpointNotFound"] = "Krajnja tačka nije pronađena. Dolibarr modul možda nedostaje ili je onemogućen.",
            ["Plugins.Misc.DolibarrIntegration.Configuration.TestConnection.RequestFailed"] = "Zahtev nije uspeo."
        };

        foreach (var language in await _languageService.GetAllLanguagesAsync(showHidden: true))
        {
            if (language.LanguageCulture?.StartsWith("sr", StringComparison.InvariantCultureIgnoreCase) ?? false)
                await _localizationService.AddOrUpdateLocaleResourceAsync(serbianResources, language.Id);
        }
    }

    #endregion
}
