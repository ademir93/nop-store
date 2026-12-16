using Nop.Core.Domain.Common;
using Nop.Core.Domain.Customers;
using Nop.Core.Domain.Messages;
using Nop.Services.Common;
using Nop.Services.Customers;
using Nop.Services.Directory;
using Nop.Services.Localization;
using Nop.Services.Logging;
using Nop.Services.Messages;

namespace Nop.Plugin.Misc.Klaviyo.Services;

/// <summary>
/// Pushes customer profiles and newsletter consent to Klaviyo
/// </summary>
public class KlaviyoProfileService
{
    #region Fields

    private readonly IAddressService _addressService;
    private readonly ICountryService _countryService;
    private readonly ICustomerService _customerService;
    private readonly IGenericAttributeService _genericAttributeService;
    private readonly ILanguageService _languageService;
    private readonly ILogger _logger;
    private readonly INewsLetterSubscriptionService _newsLetterSubscriptionService;
    private readonly KlaviyoHttpClient _httpClient;
    private readonly KlaviyoSettings _settings;

    #endregion

    #region Ctor

    public KlaviyoProfileService(IAddressService addressService,
        ICountryService countryService,
        ICustomerService customerService,
        IGenericAttributeService genericAttributeService,
        ILanguageService languageService,
        ILogger logger,
        INewsLetterSubscriptionService newsLetterSubscriptionService,
        KlaviyoHttpClient httpClient,
        KlaviyoSettings settings)
    {
        _addressService = addressService;
        _countryService = countryService;
        _customerService = customerService;
        _genericAttributeService = genericAttributeService;
        _languageService = languageService;
        _logger = logger;
        _newsLetterSubscriptionService = newsLetterSubscriptionService;
        _httpClient = httpClient;
        _settings = settings;
    }

    #endregion

    #region Utilities

    private async Task<string> GetCountryNameAsync(int? countryId)
    {
        if (countryId is not > 0)
            return null;

        return (await _countryService.GetCountryByIdAsync(countryId.Value))?.Name;
    }

    private async Task<string> GetLocaleAsync(int? languageId)
    {
        if (languageId is not > 0)
            return null;

        return (await _languageService.GetLanguageByIdAsync(languageId.Value))?.LanguageCulture;
    }

    private bool IsExcluded(string company)
    {
        return KlaviyoPayloads.IsExcludedCompany(company, _settings.ExcludedCompanies);
    }

    /// <summary>
    /// Checks whether an email belongs to a customer of an excluded company.
    /// Newsletter subscriptions carry only an email, so the customer is looked up.
    /// </summary>
    private async Task<bool> IsExcludedEmailAsync(string email)
    {
        if (string.IsNullOrWhiteSpace(_settings.ExcludedCompanies))
            return false;

        var customer = await _customerService.GetCustomerByEmailAsync(email);

        return customer is not null && IsExcluded(customer.Company);
    }

    /// <summary>
    /// Gets the emails of all customers of excluded companies, for bulk sync
    /// </summary>
    private async Task<HashSet<string>> GetExcludedEmailsAsync()
    {
        var emails = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrWhiteSpace(_settings.ExcludedCompanies))
            return emails;

        foreach (var company in _settings.ExcludedCompanies.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            //the company filter is a "contains" search, so keep only exact matches
            var customers = await _customerService.GetAllCustomersAsync(company: company);
            foreach (var customer in customers.Where(customer => IsExcluded(customer.Company) && !string.IsNullOrWhiteSpace(customer.Email)))
                emails.Add(customer.Email.Trim());
        }

        return emails;
    }

    private static string Fingerprint(KlaviyoProfile profile)
    {
        return KlaviyoPayloads.Hash(string.Join('|', profile.Email, profile.Phone, profile.FirstName, profile.LastName,
            profile.Company, profile.Locale, profile.Address1, profile.City, profile.ZipPostalCode, profile.Country));
    }

    #endregion

    #region Methods

    /// <summary>
    /// Builds Klaviyo profile fields for a customer. Guests have no email on the customer record,
    /// so their billing address is used instead (filled in during checkout).
    /// </summary>
    /// <returns>The profile, or null when no email is known or the customer's company is excluded</returns>
    public async Task<KlaviyoProfile> BuildProfileAsync(Customer customer)
    {
        if (customer is null || customer.IsSystemAccount || customer.Deleted || await IsExcludedAsync(customer))
            return null;

        if (!string.IsNullOrWhiteSpace(customer.Email))
        {
            return new KlaviyoProfile
            {
                Email = customer.Email,
                Phone = customer.Phone,
                FirstName = customer.FirstName,
                LastName = customer.LastName,
                Company = customer.Company,
                Locale = await GetLocaleAsync(customer.LanguageId),
                Address1 = customer.StreetAddress,
                City = customer.City,
                ZipPostalCode = customer.ZipPostalCode,
                Country = await GetCountryNameAsync(customer.CountryId)
            };
        }

        var billingAddress = customer.BillingAddressId is > 0
            ? await _addressService.GetAddressByIdAsync(customer.BillingAddressId.Value)
            : null;

        return billingAddress is null ? null : await BuildProfileAsync(billingAddress, customer.LanguageId);
    }

    /// <summary>
    /// Checks whether a customer belongs to an excluded company, by their own Company field or their billing address
    /// </summary>
    public async Task<bool> IsExcludedAsync(Customer customer)
    {
        if (customer is null || string.IsNullOrWhiteSpace(_settings.ExcludedCompanies))
            return false;

        if (IsExcluded(customer.Company))
            return true;

        var billingAddress = customer.BillingAddressId is > 0
            ? await _addressService.GetAddressByIdAsync(customer.BillingAddressId.Value)
            : null;

        return IsExcluded(billingAddress?.Company);
    }

    /// <summary>
    /// Builds Klaviyo profile fields from an address (e.g. an order's billing address)
    /// </summary>
    /// <returns>The profile, or null when the address has no email or its company is excluded</returns>
    public async Task<KlaviyoProfile> BuildProfileAsync(Address address, int? languageId)
    {
        if (string.IsNullOrWhiteSpace(address?.Email) || IsExcluded(address.Company))
            return null;

        return new KlaviyoProfile
        {
            Email = address.Email,
            Phone = address.PhoneNumber,
            FirstName = address.FirstName,
            LastName = address.LastName,
            Company = address.Company,
            Locale = await GetLocaleAsync(languageId),
            Address1 = address.Address1,
            City = address.City,
            ZipPostalCode = address.ZipPostalCode,
            Country = await GetCountryNameAsync(address.CountryId)
        };
    }

    /// <summary>
    /// Creates or updates the customer's Klaviyo profile. Skipped when nothing changed since the last push,
    /// because customers are updated on most requests (last activity date).
    /// </summary>
    /// <param name="customer">Customer</param>
    /// <param name="force">Whether to push even when the profile looks unchanged</param>
    public async Task SyncProfileAsync(Customer customer, bool force = false)
    {
        if (!_settings.SyncProfiles || string.IsNullOrWhiteSpace(customer?.Email) || !await _customerService.IsRegisteredAsync(customer))
            return;

        var profile = await BuildProfileAsync(customer);
        if (profile is null)
            return;

        var fingerprint = Fingerprint(profile);
        if (!force && fingerprint == await _genericAttributeService.GetAttributeAsync<string>(customer, KlaviyoDefaults.ProfileHashAttribute))
            return;

        var response = await _httpClient.PostAsync("profile-import", KlaviyoPayloads.ProfileUpsert(profile, _settings.DefaultPhoneCountryCode));
        if (response.Success)
            await _genericAttributeService.SaveAttributeAsync(customer, KlaviyoDefaults.ProfileHashAttribute, fingerprint);
    }

    /// <summary>
    /// Subscribes a newsletter email to the configured Klaviyo list.
    /// Whether Klaviyo sends its own confirmation email depends on the list's opt-in setting.
    /// </summary>
    public async Task SubscribeAsync(NewsLetterSubscription subscription)
    {
        if (!_settings.SyncNewsletter || string.IsNullOrEmpty(_settings.NewsletterListId) || string.IsNullOrWhiteSpace(subscription?.Email))
            return;

        if (await IsExcludedEmailAsync(subscription.Email))
            return;

        await _httpClient.PostAsync("profile-subscription-bulk-create-jobs",
            KlaviyoPayloads.Subscribe([(subscription.Email, null)], _settings.NewsletterListId, historicalImport: false));
    }

    /// <summary>
    /// Unsubscribes a newsletter email from Klaviyo email marketing
    /// </summary>
    public async Task UnsubscribeAsync(NewsLetterSubscription subscription)
    {
        if (!_settings.SyncNewsletter || string.IsNullOrEmpty(_settings.NewsletterListId) || string.IsNullOrWhiteSpace(subscription?.Email))
            return;

        //an unsubscribe can create a suppressed profile in Klaviyo, so excluded customers are left out here too
        if (await IsExcludedEmailAsync(subscription.Email))
            return;

        await _httpClient.PostAsync("profile-subscription-bulk-delete-jobs",
            KlaviyoPayloads.Unsubscribe([subscription.Email], _settings.NewsletterListId));
    }

    /// <summary>
    /// Pushes all registered customers as profiles, then all active newsletter subscribers to the list
    /// with their original subscription date (no confirmation emails, no welcome flow).
    /// </summary>
    /// <returns>Counts of profiles and subscribers sent, and the first error if any</returns>
    public async Task<(int profiles, int subscribers, string error)> SyncAllAsync()
    {
        var profiles = 0;
        var registeredRole = await _customerService.GetCustomerRoleBySystemNameAsync(NopCustomerDefaults.RegisteredRoleName);

        for (var pageIndex = 0; ; pageIndex++)
        {
            var customers = await _customerService.GetAllCustomersAsync(customerRoleIds: [registeredRole.Id],
                isActive: true, pageIndex: pageIndex, pageSize: KlaviyoDefaults.BulkImportPageSize);

            var batch = new List<KlaviyoProfile>();
            foreach (var customer in customers.Where(customer => !string.IsNullOrWhiteSpace(customer.Email)))
            {
                if (await BuildProfileAsync(customer) is { } profile)
                    batch.Add(profile);
            }

            if (batch.Count > 0)
            {
                var response = await _httpClient.PostAsync("profile-bulk-import-jobs",
                    KlaviyoPayloads.BulkProfileImport(batch, _settings.DefaultPhoneCountryCode));
                if (!response.Success)
                    return (profiles, 0, response.Error);

                profiles += batch.Count;
            }

            if (!customers.HasNextPage)
                break;
        }

        if (string.IsNullOrEmpty(_settings.NewsletterListId))
            return (profiles, 0, null);

        var subscribers = 0;
        var excludedEmails = await GetExcludedEmailsAsync();
        for (var pageIndex = 0; ; pageIndex++)
        {
            var subscriptions = await _newsLetterSubscriptionService.GetAllNewsLetterSubscriptionsAsync(isActive: true,
                pageIndex: pageIndex, pageSize: KlaviyoDefaults.BulkSubscribePageSize);

            //Klaviyo requires historical consent times to be in the past
            var now = DateTime.UtcNow;
            var batch = subscriptions
                .Where(subscription => !string.IsNullOrWhiteSpace(subscription.Email) && !excludedEmails.Contains(subscription.Email.Trim()))
                .Select(subscription => (subscription.Email, (DateTime?)(subscription.CreatedOnUtc < now ? subscription.CreatedOnUtc : now.AddMinutes(-1))))
                .ToList();

            if (batch.Count > 0)
            {
                var response = await _httpClient.PostAsync("profile-subscription-bulk-create-jobs",
                    KlaviyoPayloads.Subscribe(batch, _settings.NewsletterListId, historicalImport: true));
                if (!response.Success)
                    return (profiles, subscribers, response.Error);

                subscribers += batch.Count;
            }

            if (!subscriptions.HasNextPage)
                break;
        }

        await _logger.InformationAsync($"{KlaviyoDefaults.SystemName}: sent {profiles} profiles and {subscribers} newsletter subscribers to Klaviyo");

        return (profiles, subscribers, null);
    }

    #endregion
}
