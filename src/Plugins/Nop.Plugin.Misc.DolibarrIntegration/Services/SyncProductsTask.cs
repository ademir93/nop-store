using System.Text;
using System.Transactions;
using Newtonsoft.Json;
using Nop.Core.Caching;
using Nop.Core.Domain.Catalog;
using Nop.Core.Domain.Seo;
using Nop.Core.Domain.Tax;
using Nop.Data;
using Nop.Plugin.Misc.DolibarrIntegration.Domain;
using Nop.Plugin.Misc.DolibarrIntegration.Domain.Api.Transfers;
using Nop.Services.Catalog;
using Nop.Services.Logging;
using Nop.Services.ScheduleTasks;
using Nop.Services.Seo;

namespace Nop.Plugin.Misc.DolibarrIntegration.Services;

/// <summary>
/// Represents a schedule task that pulls the stock transfers waiting in Dolibarr into the webshop
/// </summary>
/// <remarks>
/// Dolibarr never calls nopCommerce. This task asks it for the pending transfers, finds or creates each
/// product (one product per Dolibarr parent, one attribute combination per variant), adds the transferred
/// quantity to its stock, then acknowledges the transfer. On a successful acknowledgement Dolibarr moves
/// its own stock into the webshop warehouse and links its product to the nopCommerce product id.
///
/// A transfer is applied all or nothing: if one line fails, nothing is added and the failure is
/// acknowledged, so Dolibarr offers the transfer again on the next run. Every applied line is recorded
/// (<see cref="AppliedTransferLine"/>) in the same transaction as its stock, so a transfer pulled again
/// because its acknowledgement was lost only sends the acknowledgement again and never adds the stock twice.
/// New products are created unpublished, for an administrator to review and publish.
/// </remarks>
public class SyncProductsTask : IScheduleTask
{
    #region Fields

    private readonly DolibarrHttpClient _dolibarrHttpClient;
    private readonly DolibarrIntegrationSettings _dolibarrIntegrationSettings;
    private readonly ILogger _logger;
    private readonly IProductAttributeParser _productAttributeParser;
    private readonly IProductAttributeService _productAttributeService;
    private readonly IProductService _productService;
    private readonly IRepository<AppliedTransferLine> _appliedTransferLineRepository;
    private readonly IStaticCacheManager _staticCacheManager;
    private readonly IUrlRecordService _urlRecordService;
    private readonly TaxSettings _taxSettings;

    #endregion

    #region Ctor

    public SyncProductsTask(DolibarrHttpClient dolibarrHttpClient,
        DolibarrIntegrationSettings dolibarrIntegrationSettings,
        ILogger logger,
        IProductAttributeParser productAttributeParser,
        IProductAttributeService productAttributeService,
        IProductService productService,
        IRepository<AppliedTransferLine> appliedTransferLineRepository,
        IStaticCacheManager staticCacheManager,
        IUrlRecordService urlRecordService,
        TaxSettings taxSettings)
    {
        _dolibarrHttpClient = dolibarrHttpClient;
        _dolibarrIntegrationSettings = dolibarrIntegrationSettings;
        _logger = logger;
        _productAttributeParser = productAttributeParser;
        _productAttributeService = productAttributeService;
        _productService = productService;
        _appliedTransferLineRepository = appliedTransferLineRepository;
        _staticCacheManager = staticCacheManager;
        _urlRecordService = urlRecordService;
        _taxSettings = taxSettings;
    }

    #endregion

    #region Utilities

    /// <summary>
    /// Trim a name and bring it to Unicode normalization form C, so a "č" typed as one character equals
    /// one typed as "c" followed by a combining caron
    /// </summary>
    /// <param name="name">Name</param>
    /// <returns>Normalized name, null when empty</returns>
    protected static string NormalizeName(string name)
    {
        return string.IsNullOrWhiteSpace(name) ? null : name.Trim().Normalize(NormalizationForm.FormC);
    }

    /// <summary>
    /// Compare a stored name with one sent by Dolibarr: normalized and case-insensitive
    /// </summary>
    /// <param name="stored">Name stored in nopCommerce</param>
    /// <param name="sent">Name sent by Dolibarr</param>
    /// <returns>True when both name the same thing</returns>
    protected static bool SameName(string stored, string sent)
    {
        return string.Equals(NormalizeName(stored), NormalizeName(sent), StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Map a Dolibarr transfer line to a new, unpublished nopCommerce product
    /// </summary>
    /// <param name="item">Transfer line</param>
    /// <param name="sku">Product SKU, the Dolibarr ref of the parent product for a variant</param>
    /// <returns>Product</returns>
    protected Product MapProduct(TransferLine item, string sku)
    {
        //variants are grouped under their Dolibarr parent product
        var name = item.IsVariant && item.Parent != null ? item.Parent.Label : item.Label;
        var hasAttributes = item.Attributes?.Any() == true;

        return new Product
        {
            ProductType = ProductType.SimpleProduct,
            VisibleIndividually = true,
            Name = string.IsNullOrWhiteSpace(name) ? sku : name,
            FullDescription = item.Description,
            Sku = sku,
            Gtin = hasAttributes ? null : item.Barcode,
            Price = _taxSettings.PricesIncludeTax ? item.PriceTtc : item.Price,
            //Dolibarr weight_units is a power of ten relative to kg (0 = kg, -3 = g); 99 = pound is not metric
            Weight = item.WeightUnits == 99 ? item.Weight : item.Weight * (decimal)Math.Pow(10, item.WeightUnits),
            TaxCategoryId = _taxSettings.DefaultTaxCategoryId,
            ManageInventoryMethod = hasAttributes ? ManageInventoryMethod.ManageStockByAttributes : ManageInventoryMethod.ManageStock,
            StockQuantity = 0,
            WarehouseId = _dolibarrIntegrationSettings.WarehouseId,
            UseMultipleWarehouses = false,
            NotifyAdminForQuantityBelow = 1,
            OrderMinimumQuantity = 1,
            OrderMaximumQuantity = 10000,
            IsShipEnabled = true,
            AllowCustomerReviews = true,
            //an administrator reviews the name, price and pictures before the product goes live
            Published = false,
            CreatedOnUtc = DateTime.UtcNow,
            UpdatedOnUtc = DateTime.UtcNow
        };
    }

    /// <summary>
    /// Get a product attribute by name or create it
    /// </summary>
    /// <param name="name">Attribute name</param>
    /// <returns>A task that represents the asynchronous operation. The task result contains the product attribute</returns>
    protected async Task<ProductAttribute> GetOrCreateProductAttributeAsync(string name)
    {
        //compare in memory, the database Contains filter is collation dependent
        var attributes = await _productAttributeService.GetAllProductAttributesAsync();
        var attribute = attributes.FirstOrDefault(pa => SameName(pa.Name, name));
        if (attribute != null)
            return attribute;

        attribute = new ProductAttribute { Name = NormalizeName(name) };
        await _productAttributeService.InsertProductAttributeAsync(attribute);

        return attribute;
    }

    /// <summary>
    /// Get the attribute mapping of a product or create it
    /// </summary>
    /// <param name="product">Product</param>
    /// <param name="attribute">Product attribute</param>
    /// <returns>A task that represents the asynchronous operation. The task result contains the product attribute mapping</returns>
    protected async Task<ProductAttributeMapping> GetOrCreateProductAttributeMappingAsync(Product product, ProductAttribute attribute)
    {
        var mappings = await _productAttributeService.GetProductAttributeMappingsByProductIdAsync(product.Id);
        var mapping = mappings.FirstOrDefault(pam => pam.ProductAttributeId == attribute.Id);
        if (mapping != null)
            return mapping;

        mapping = new ProductAttributeMapping
        {
            ProductId = product.Id,
            ProductAttributeId = attribute.Id,
            AttributeControlType = AttributeControlType.DropdownList,
            IsRequired = true,
            DisplayOrder = mappings.Count
        };
        await _productAttributeService.InsertProductAttributeMappingAsync(mapping);

        return mapping;
    }

    /// <summary>
    /// Get an attribute value by name or create it
    /// </summary>
    /// <param name="mapping">Product attribute mapping</param>
    /// <param name="name">Value name</param>
    /// <returns>A task that represents the asynchronous operation. The task result contains the product attribute value</returns>
    protected async Task<ProductAttributeValue> GetOrCreateProductAttributeValueAsync(ProductAttributeMapping mapping, string name)
    {
        var values = await _productAttributeService.GetProductAttributeValuesAsync(mapping.Id);
        var value = values.FirstOrDefault(pav => SameName(pav.Name, name));
        if (value != null)
            return value;

        value = new ProductAttributeValue
        {
            ProductAttributeMappingId = mapping.Id,
            AttributeValueType = AttributeValueType.Simple,
            Name = NormalizeName(name),
            Quantity = 1,
            DisplayOrder = values.Count
        };
        await _productAttributeService.InsertProductAttributeValueAsync(value);

        return value;
    }

    /// <summary>
    /// Remove cached catalog entries that may reference rolled back records
    /// </summary>
    /// <returns>A task that represents the asynchronous operation</returns>
    protected async Task ClearCatalogCacheAsync()
    {
        await _staticCacheManager.RemoveByPrefixAsync(NopEntityCacheDefaults<Product>.Prefix);
        await _staticCacheManager.RemoveByPrefixAsync(NopEntityCacheDefaults<ProductAttribute>.Prefix);
        await _staticCacheManager.RemoveByPrefixAsync(NopEntityCacheDefaults<ProductAttributeMapping>.Prefix);
        await _staticCacheManager.RemoveByPrefixAsync(NopEntityCacheDefaults<ProductAttributeValue>.Prefix);
        await _staticCacheManager.RemoveByPrefixAsync(NopEntityCacheDefaults<ProductAttributeCombination>.Prefix);
        await _staticCacheManager.RemoveByPrefixAsync(NopEntityCacheDefaults<UrlRecord>.Prefix);
    }

    /// <summary>
    /// Find the webshop product of a transfer line, or create it
    /// </summary>
    /// <param name="item">Transfer line</param>
    /// <returns>A task that represents the asynchronous operation. The task result contains the product</returns>
    /// <remarks>
    /// The product id Dolibarr remembers from an earlier acknowledgement wins, unless that product was
    /// deleted since. Otherwise the product is found by SKU, the Dolibarr ref of the parent product, so every
    /// variant of one Dolibarr product lands on the same webshop product
    /// </remarks>
    protected async Task<Product> GetOrCreateProductAsync(TransferLine item)
    {
        if (item.NopProductId is > 0)
        {
            var known = await _productService.GetProductByIdAsync(item.NopProductId.Value);
            if (known is { Deleted: false })
                return known;
        }

        var sku = NormalizeName(item.IsVariant && item.Parent != null ? item.Parent.Ref : item.Ref)
            ?? throw new InvalidOperationException($"Transfer line {item.LineId} has no product ref");

        var product = await _productService.GetProductBySkuAsync(sku);
        if (product != null)
            return product;

        product = MapProduct(item, sku);
        await _productService.InsertProductAsync(product);

        var seName = await _urlRecordService.ValidateSeNameAsync(product, null, product.Name, true);
        await _urlRecordService.SaveSlugAsync(product, seName, 0);

        return product;
    }

    /// <summary>
    /// Check what can be checked of a transfer line without touching the database, so a transfer with a
    /// malformed line is refused before anything is written
    /// </summary>
    /// <param name="item">Transfer line</param>
    /// <exception cref="InvalidOperationException">The line cannot be applied</exception>
    protected static void ValidateLine(TransferLine item)
    {
        //nopCommerce counts stock in whole units
        if (item.Qty <= 0 || item.Qty != decimal.Truncate(item.Qty) || item.Qty > int.MaxValue)
            throw new InvalidOperationException($"Transfer line {item.LineId} has a quantity of {item.Qty}, a positive whole number is required");

        if (NormalizeName(item.IsVariant && item.Parent != null ? item.Parent.Ref : item.Ref) == null)
            throw new InvalidOperationException($"Transfer line {item.LineId} has no product ref");

        foreach (var lineAttribute in item.Attributes ?? new List<TransferLineAttribute>())
        {
            if (NormalizeName(string.IsNullOrWhiteSpace(lineAttribute.AttributeLabel) ? lineAttribute.AttributeRef : lineAttribute.AttributeLabel) == null
                || NormalizeName(string.IsNullOrWhiteSpace(lineAttribute.ValueLabel) ? lineAttribute.ValueRef : lineAttribute.ValueLabel) == null)
                throw new InvalidOperationException($"Transfer line {item.LineId} has an attribute without a name or value");
        }
    }

    /// <summary>
    /// Add the stock of one transfer line to the webshop, creating the product, attribute and combination
    /// it needs, and record the line as applied
    /// </summary>
    /// <param name="transfer">Transfer</param>
    /// <param name="item">Transfer line</param>
    /// <returns>A task that represents the asynchronous operation. The task result contains the applied line</returns>
    protected async Task<AppliedTransferLine> ApplyLineAsync(Transfer transfer, TransferLine item)
    {
        var quantity = (int)item.Qty;

        var product = await GetOrCreateProductAsync(item);
        var message = $"Dolibarr transfer {transfer.Ref}, line {item.LineId}";
        ProductAttributeCombination combination = null;

        if (item.Attributes?.Any() == true)
        {
            if (product.ManageInventoryMethod != ManageInventoryMethod.ManageStockByAttributes)
                throw new InvalidOperationException($"Transfer line {item.LineId} has attributes, but product {product.Id} ({product.Sku}) does not manage its stock by attributes");

            //build attributes XML, e.g. Veličina = M
            var attributesXml = string.Empty;
            foreach (var lineAttribute in item.Attributes)
            {
                var attributeName = NormalizeName(string.IsNullOrWhiteSpace(lineAttribute.AttributeLabel) ? lineAttribute.AttributeRef : lineAttribute.AttributeLabel);
                var valueName = NormalizeName(string.IsNullOrWhiteSpace(lineAttribute.ValueLabel) ? lineAttribute.ValueRef : lineAttribute.ValueLabel);
                if (attributeName == null || valueName == null)
                    throw new InvalidOperationException($"Transfer line {item.LineId} has an attribute without a name or value");

                var attribute = await GetOrCreateProductAttributeAsync(attributeName);
                var mapping = await GetOrCreateProductAttributeMappingAsync(product, attribute);
                var value = await GetOrCreateProductAttributeValueAsync(mapping, valueName);

                attributesXml = _productAttributeParser.AddProductAttribute(attributesXml, mapping, value.Id.ToString());
            }

            combination = await _productAttributeParser.FindProductAttributeCombinationAsync(product, attributesXml, ignoreNonCombinableAttributes: false);
            if (combination == null)
            {
                combination = new ProductAttributeCombination
                {
                    ProductId = product.Id,
                    AttributesXml = attributesXml,
                    Sku = item.Ref,
                    Gtin = item.Barcode,
                    StockQuantity = 0,
                    NotifyAdminForQuantityBelow = 1
                };
                await _productAttributeService.InsertProductAttributeCombinationAsync(combination);
            }

            combination.StockQuantity += quantity;
            await _productAttributeService.UpdateProductAttributeCombinationAsync(combination);

            await _productService.AddStockQuantityHistoryEntryAsync(product, quantity, combination.StockQuantity,
                product.WarehouseId, message, combination.Id);
        }
        else
        {
            if (product.ManageInventoryMethod != ManageInventoryMethod.ManageStock)
                throw new InvalidOperationException($"Transfer line {item.LineId} has no attributes, but product {product.Id} ({product.Sku}) does not manage its stock as a whole");

            product.StockQuantity += quantity;

            await _productService.AddStockQuantityHistoryEntryAsync(product, quantity, product.StockQuantity,
                product.WarehouseId, message);
        }

        product.UpdatedOnUtc = DateTime.UtcNow;
        await _productService.UpdateProductAsync(product);

        var applied = new AppliedTransferLine
        {
            DolibarrLineId = item.LineId,
            DolibarrTransferId = transfer.TransferId,
            ProductId = product.Id,
            CombinationId = combination?.Id,
            Quantity = quantity,
            AppliedOnUtc = DateTime.UtcNow
        };
        await _appliedTransferLineRepository.InsertAsync(applied, false);

        return applied;
    }

    /// <summary>
    /// Apply every line of a transfer in one transaction, then acknowledge it
    /// </summary>
    /// <param name="transfer">Transfer</param>
    /// <returns>A task that represents the asynchronous operation. The task result is true when the stock is in the webshop and Dolibarr confirmed it</returns>
    protected async Task<bool> PullTransferAsync(Transfer transfer)
    {
        var lines = transfer.Lines ?? new List<TransferLine>();
        var transferDescription = $"transferId={transfer.TransferId}, ref={transfer.Ref}, lines={lines.Count}";

        //nothing is logged while the scope is open: a log entry written inside it would be rolled back
        //together with a failed transfer, taking away the very trail needed to diagnose it
        var results = new List<(TransferLine Line, AppliedTransferLine Applied, bool AlreadyApplied)>();
        TransferLine failedLine = null;
        Exception failure = null;
        try
        {
            foreach (var line in lines)
            {
                failedLine = line;
                ValidateLine(line);
            }

            using var transaction = new TransactionScope(TransactionScopeAsyncFlowOption.Enabled);

            var lineIds = lines.Select(line => line.LineId).ToList();
            var alreadyApplied = (await _appliedTransferLineRepository.Table
                    .Where(applied => lineIds.Contains(applied.DolibarrLineId))
                    .ToListAsync())
                .ToDictionary(applied => applied.DolibarrLineId);

            foreach (var line in lines)
            {
                failedLine = line;
                results.Add(alreadyApplied.TryGetValue(line.LineId, out var applied)
                    ? (line, applied, true)
                    : (line, await ApplyLineAsync(transfer, line), false));
            }

            failedLine = null;
            transaction.Complete();
        }
        catch (Exception exception)
        {
            //the transaction is rolled back, drop cache entries populated inside it
            await ClearCatalogCacheAsync();
            failure = exception;
        }

        TransferAckRequest request;
        if (failure == null)
        {
            foreach (var (line, applied, wasApplied) in results)
            {
                await _logger.InformationAsync(
                    $"Dolibarr transfer line {(wasApplied ? "was already in the webshop, stock not added again" : "applied")}: {transferDescription}, " +
                    $"lineId={line.LineId}, ref={line.Ref}, qty={line.Qty}, productId={applied.ProductId}, combinationId={applied.CombinationId}");
            }

            request = new TransferAckRequest
            {
                PullToken = transfer.PullToken,
                Success = true,
                Lines = results.Select(result => new TransferAckRequestLine
                {
                    LineId = result.Line.LineId,
                    Success = true,
                    NopProductId = result.Applied.ProductId,
                    NopCombinationId = result.Applied.CombinationId
                }).ToList()
            };
        }
        else
        {
            var error = failedLine != null ? $"Line {failedLine.LineId} ({failedLine.Ref}): {failure.Message}" : failure.Message;
            await _logger.ErrorAsync($"Dolibarr transfer failed, nothing was added to the webshop: {transferDescription}, error={error}", failure);

            request = new TransferAckRequest
            {
                PullToken = transfer.PullToken,
                Success = false,
                Error = error,
                Lines = failedLine == null
                    ? new List<TransferAckRequestLine>()
                    : [new TransferAckRequestLine { LineId = failedLine.LineId, Success = false, Error = failure.Message }]
            };
        }

        try
        {
            await _dolibarrHttpClient.AckTransferAsync(transfer.TransferId, request);
        }
        catch (Exception exception) when (exception is HttpRequestException or OperationCanceledException or JsonException)
        {
            //the client already logged the call; the applied lines are recorded, so the next run only acknowledges again
            await _logger.WarningAsync(
                $"Dolibarr transfer acknowledgement failed, it is sent again on the next run: {transferDescription}, success={request.Success}", exception);

            return false;
        }

        return failure == null;
    }

    #endregion

    #region Methods

    /// <summary>
    /// Executes a task
    /// </summary>
    /// <returns>A task that represents the asynchronous operation</returns>
    public async Task ExecuteAsync()
    {
        if (!DolibarrHttpClient.IsConfigured(_dolibarrIntegrationSettings))
        {
            await _logger.InformationAsync(
                $"Dolibarr product sync skipped: integration is not configured (enabled={_dolibarrIntegrationSettings.Enabled}, " +
                $"urlValid={DolibarrHttpClient.IsValidBaseUrl(_dolibarrIntegrationSettings.Url, out _)})");

            return;
        }

        if (_dolibarrIntegrationSettings.WarehouseId == 0)
        {
            await _logger.ErrorAsync("Dolibarr product sync skipped: the integration warehouse is not configured");

            return;
        }

        TransfersPendingResponse pending;
        try
        {
            pending = await _dolibarrHttpClient.GetPendingTransfersAsync();
        }
        catch (Exception exception) when (exception is HttpRequestException or OperationCanceledException or JsonException)
        {
            await _logger.ErrorAsync("Dolibarr product sync failed: the pending transfers could not be read", exception);

            return;
        }

        var transfers = pending?.Transfers ?? new List<Transfer>();
        if (transfers.Count == 0)
        {
            await _logger.InformationAsync("Dolibarr product sync idle: no transfer is waiting");

            return;
        }

        var succeeded = 0;
        foreach (var transfer in transfers)
        {
            if (await PullTransferAsync(transfer))
                succeeded++;
        }

        await _logger.InformationAsync($"Dolibarr product sync finished: transfers={transfers.Count}, succeeded={succeeded}, failed={transfers.Count - succeeded}");
    }

    #endregion
}
