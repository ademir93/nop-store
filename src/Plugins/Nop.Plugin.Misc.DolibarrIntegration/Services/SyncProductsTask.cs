using System.Transactions;
using Nop.Core.Caching;
using Nop.Core.Domain.Catalog;
using Nop.Core.Domain.Seo;
using Nop.Core.Domain.Tax;
using Nop.Plugin.Misc.DolibarrIntegration.Domain.Api.Transfers;
using Nop.Services.Catalog;
using Nop.Services.Logging;
using Nop.Services.ScheduleTasks;
using Nop.Services.Seo;

namespace Nop.Plugin.Misc.DolibarrIntegration.Services;

/// <summary>
/// Represents a schedule task to synchronize products with Dolibarr
/// </summary>
/// <remarks>
/// Deferred: the inbound flow (Dolibarr pushing transfers, products and stock into nopCommerce) is not
/// wired up. <see cref="ExecuteAsync"/> is intentionally a no-op and the task is registered disabled
/// (see DolibarrIntegrationPlugin.InstallAsync). The methods below implement the pull side against the
/// endpoints the Dolibarr module already provides, but nothing in this repository calls them yet.
/// </remarks>
public class SyncProductsTask : IScheduleTask
{
    #region Fields

    private readonly DolibarrIntegrationSettings _dolibarrIntegrationSettings;
    private readonly ILogger _logger;
    private readonly IProductAttributeParser _productAttributeParser;
    private readonly IProductAttributeService _productAttributeService;
    private readonly IProductService _productService;
    private readonly IStaticCacheManager _staticCacheManager;
    private readonly IUrlRecordService _urlRecordService;
    private readonly TaxSettings _taxSettings;

    #endregion

    #region Ctor

    public SyncProductsTask(DolibarrIntegrationSettings dolibarrIntegrationSettings,
        ILogger logger,
        IProductAttributeParser productAttributeParser,
        IProductAttributeService productAttributeService,
        IProductService productService,
        IStaticCacheManager staticCacheManager,
        IUrlRecordService urlRecordService,
        TaxSettings taxSettings)
    {
        _dolibarrIntegrationSettings = dolibarrIntegrationSettings;
        _logger = logger;
        _productAttributeParser = productAttributeParser;
        _productAttributeService = productAttributeService;
        _productService = productService;
        _staticCacheManager = staticCacheManager;
        _urlRecordService = urlRecordService;
        _taxSettings = taxSettings;
    }

    #endregion

    #region Utilities

    /// <summary>
    /// Map a Dolibarr transfer line to a new nopCommerce product
    /// </summary>
    /// <param name="item">Transfer line</param>
    /// <returns>Product</returns>
    protected Product MapProduct(TransferLine item)
    {
        //variants are grouped under their Dolibarr parent product
        var name = item.IsVariant && item.Parent != null ? item.Parent.Label : item.Label;
        var sku = item.IsVariant && item.Parent != null ? item.Parent.Ref : item.Ref;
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
            NotifyAdminForQuantityBelow = 1,
            OrderMinimumQuantity = 1,
            OrderMaximumQuantity = 10000,
            IsShipEnabled = true,
            AllowCustomerReviews = true,
            Published = true,
            CreatedOnUtc = DateTime.UtcNow,
            UpdatedOnUtc = DateTime.UtcNow
        };
    }

    /// <summary>
    /// Get a product attribute by name (case-insensitive) or create it
    /// </summary>
    /// <param name="name">Attribute name</param>
    /// <returns>A task that represents the asynchronous operation. The task result contains the product attribute</returns>
    protected async Task<ProductAttribute> GetOrCreateProductAttributeAsync(string name)
    {
        //compare in memory, the database Contains filter is collation dependent
        var attributes = await _productAttributeService.GetAllProductAttributesAsync();
        var attribute = attributes.FirstOrDefault(pa => string.Equals(pa.Name?.Trim(), name, StringComparison.OrdinalIgnoreCase));
        if (attribute != null)
            return attribute;

        attribute = new ProductAttribute { Name = name };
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
    /// Get an attribute value by name (case-insensitive) or create it
    /// </summary>
    /// <param name="mapping">Product attribute mapping</param>
    /// <param name="name">Value name</param>
    /// <returns>A task that represents the asynchronous operation. The task result contains the product attribute value</returns>
    protected async Task<ProductAttributeValue> GetOrCreateProductAttributeValueAsync(ProductAttributeMapping mapping, string name)
    {
        var values = await _productAttributeService.GetProductAttributeValuesAsync(mapping.Id);
        var value = values.FirstOrDefault(pav => string.Equals(pav.Name?.Trim(), name, StringComparison.OrdinalIgnoreCase));
        if (value != null)
            return value;

        value = new ProductAttributeValue
        {
            ProductAttributeMappingId = mapping.Id,
            AttributeValueType = AttributeValueType.Simple,
            Name = name,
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
    /// Create a product (with its attribute combination) from a transfer line
    /// </summary>
    /// <param name="item">Transfer line</param>
    /// <returns>A task that represents the asynchronous operation. The task result contains the product and the combination (null when the line has no attributes)</returns>
    protected async Task<(Product product, ProductAttributeCombination combination)> CreateProductAsync(TransferLine item)
    {
        var mappedProduct = MapProduct(item);
        var hasAttributes = item.Attributes?.Any() == true;

        //other variants of the same Dolibarr parent may already have created the product
        var product = hasAttributes && !string.IsNullOrEmpty(mappedProduct.Sku)
            ? await _productService.GetProductBySkuAsync(mappedProduct.Sku)
            : null;

        if (product == null)
        {
            product = mappedProduct;
            await _productService.InsertProductAsync(product);

            var seName = await _urlRecordService.ValidateSeNameAsync(product, null, product.Name, true);
            await _urlRecordService.SaveSlugAsync(product, seName, 0);
        }

        ProductAttributeCombination combination = null;

        if (hasAttributes)
        {
            //build attributes XML, e.g. Size = S
            var attributesXml = string.Empty;
            foreach (var lineAttribute in item.Attributes)
            {
                var attributeName = (string.IsNullOrWhiteSpace(lineAttribute.AttributeLabel) ? lineAttribute.AttributeRef : lineAttribute.AttributeLabel)?.Trim();
                var valueName = (string.IsNullOrWhiteSpace(lineAttribute.ValueLabel) ? lineAttribute.ValueRef : lineAttribute.ValueLabel)?.Trim();
                if (string.IsNullOrEmpty(attributeName) || string.IsNullOrEmpty(valueName))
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
                    StockQuantity = item.Qty,
                    NotifyAdminForQuantityBelow = 1
                };
                await _productAttributeService.InsertProductAttributeCombinationAsync(combination);

                await _productService.AddStockQuantityHistoryEntryAsync(product, item.Qty, combination.StockQuantity,
                    _dolibarrIntegrationSettings.WarehouseId, $"Dolibarr transfer line {item.LineId}", combination.Id);
            }
            else
            {
                //the transfer moves additional stock into the webshop
                combination.StockQuantity += item.Qty;
                await _productAttributeService.UpdateProductAttributeCombinationAsync(combination);

                await _productService.AddStockQuantityHistoryEntryAsync(product, item.Qty, combination.StockQuantity,
                    _dolibarrIntegrationSettings.WarehouseId, $"Dolibarr transfer line {item.LineId}", combination.Id);
            }
        }
        else
        {
            product.StockQuantity = item.Qty;

            await _productService.AddStockQuantityHistoryEntryAsync(product, item.Qty, product.StockQuantity,
                _dolibarrIntegrationSettings.WarehouseId, $"Dolibarr transfer line {item.LineId}");
        }

        //everything passed, assign the product to the configured warehouse
        product.WarehouseId = _dolibarrIntegrationSettings.WarehouseId;
        product.UseMultipleWarehouses = false;
        product.UpdatedOnUtc = DateTime.UtcNow;
        await _productService.UpdateProductAsync(product);

        return (product, combination);
    }

    /// <summary>
    /// Update the stock of an existing product (or its attribute combination) from a transfer line
    /// </summary>
    /// <param name="item">Transfer line with a nopCommerce product id</param>
    /// <returns>A task that represents the asynchronous operation. The task result contains the product and the combination (null when the line has no attributes)</returns>
    protected async Task<(Product product, ProductAttributeCombination combination)> UpdateProductAsync(TransferLine item)
    {
        var product = await _productService.GetProductByIdAsync(item.NopProductId!.Value);
        if (product == null || product.Deleted)
            throw new InvalidOperationException($"Product {item.NopProductId} of transfer line {item.LineId} was not found");

        if (item.Attributes?.Any() != true)
        {
            product.StockQuantity += item.Qty;
            product.UpdatedOnUtc = DateTime.UtcNow;
            await _productService.UpdateProductAsync(product);

            await _productService.AddStockQuantityHistoryEntryAsync(product, item.Qty, product.StockQuantity,
                product.WarehouseId, $"Dolibarr transfer line {item.LineId}");

            return (product, null);
        }

        //find attributes XML, e.g. Size = S; nothing is created on update
        var attributes = await _productAttributeService.GetAllProductAttributesAsync();
        var mappings = await _productAttributeService.GetProductAttributeMappingsByProductIdAsync(product.Id);
        var attributesXml = string.Empty;
        foreach (var lineAttribute in item.Attributes)
        {
            var attributeName = (string.IsNullOrWhiteSpace(lineAttribute.AttributeLabel) ? lineAttribute.AttributeRef : lineAttribute.AttributeLabel)?.Trim();
            var valueName = (string.IsNullOrWhiteSpace(lineAttribute.ValueLabel) ? lineAttribute.ValueRef : lineAttribute.ValueLabel)?.Trim();

            var attribute = attributes.FirstOrDefault(pa => string.Equals(pa.Name?.Trim(), attributeName, StringComparison.OrdinalIgnoreCase))
                ?? throw new InvalidOperationException($"Product attribute '{attributeName}' of transfer line {item.LineId} was not found");

            var mapping = mappings.FirstOrDefault(pam => pam.ProductAttributeId == attribute.Id)
                ?? throw new InvalidOperationException($"Product {product.Id} has no attribute '{attributeName}' (transfer line {item.LineId})");

            var values = await _productAttributeService.GetProductAttributeValuesAsync(mapping.Id);
            var value = values.FirstOrDefault(pav => string.Equals(pav.Name?.Trim(), valueName, StringComparison.OrdinalIgnoreCase))
                ?? throw new InvalidOperationException($"Product {product.Id} has no value '{valueName}' for attribute '{attributeName}' (transfer line {item.LineId})");

            attributesXml = _productAttributeParser.AddProductAttribute(attributesXml, mapping, value.Id.ToString());
        }

        var combination = await _productAttributeParser.FindProductAttributeCombinationAsync(product, attributesXml, ignoreNonCombinableAttributes: false)
            ?? throw new InvalidOperationException($"Product {product.Id} has no attribute combination for transfer line {item.LineId}");

        //the transfer moves additional stock into the webshop
        combination.StockQuantity += item.Qty;
        await _productAttributeService.UpdateProductAttributeCombinationAsync(combination);

        await _productService.AddStockQuantityHistoryEntryAsync(product, item.Qty, combination.StockQuantity,
            product.WarehouseId, $"Dolibarr transfer line {item.LineId}", combination.Id);

        return (product, combination);
    }

    #endregion

    #region Methods

    /// <summary>
    /// Executes a task
    /// </summary>
    /// <returns>A task that represents the asynchronous operation</returns>
    /// <remarks>
    /// Deliberately a no-op: the inbound pull flow is deferred (see the type-level remarks) and this
    /// task is registered disabled, so nopCommerce never calls this method on its own. Kept as the
    /// entry point the pull flow will use once it is implemented.
    /// </remarks>
    public async Task ExecuteAsync()
    {
        //without this line an enabled task looks like it ran and found nothing to do
        await _logger.InformationAsync("Dolibarr product sync skipped: the inbound pull flow (Dolibarr to nopCommerce) is not implemented, nothing was pulled");
    }

    /// <summary>
    /// Synchronize a single transfer line product with nopCommerce
    /// </summary>
    /// <param name="item">Transfer line to synchronize</param>
    /// <returns>A task that represents the asynchronous operation. The task result contains the product and the combination (null when the line has no attributes)</returns>
    /// <remarks>
    /// Deferred: part of the unwired inbound pull flow (see the type-level remarks). Not called by
    /// <see cref="ExecuteAsync"/> or anything else in this repository yet.
    /// </remarks>
    public async Task<(Product product, ProductAttributeCombination combination)> SyncProductAsync(TransferLine item)
    {
        ArgumentNullException.ThrowIfNull(item);

        var isUpdate = item.NopProductId.HasValue;

        var lineDescription = $"transferLineId={item.LineId}, ref={item.Ref}, qty={item.Qty}, " +
            $"attributes={item.Attributes?.Count ?? 0}, nopProductId={item.NopProductId}";

        if (!isUpdate && _dolibarrIntegrationSettings.WarehouseId == 0)
        {
            await _logger.ErrorAsync($"Dolibarr product sync failed: the integration warehouse is not configured, {lineDescription}");

            throw new InvalidOperationException("Dolibarr integration warehouse is not configured");
        }

        await _logger.InformationAsync($"Dolibarr product sync started ({(isUpdate ? "update" : "create")}): {lineDescription}");

        //create or update runs atomically. Nothing is logged while the scope is open: a log entry written
        //inside it would be rolled back together with a failed sync, taking away the very trail needed to
        //diagnose it
        (Product product, ProductAttributeCombination combination) result;
        try
        {
            using (var transaction = new TransactionScope(TransactionScopeAsyncFlowOption.Enabled))
            {
                result = isUpdate ? await UpdateProductAsync(item) : await CreateProductAsync(item);
                transaction.Complete();
            }
        }
        catch (Exception exception)
        {
            //the transaction is rolled back, drop cache entries populated inside it
            await ClearCatalogCacheAsync();
            await _logger.ErrorAsync($"Dolibarr product sync failed and was rolled back: {lineDescription}", exception);
            throw;
        }

        await _logger.InformationAsync(
            $"Dolibarr product sync succeeded ({(isUpdate ? "update" : "create")}): {lineDescription}, productId={result.product.Id}, " +
            $"combinationId={result.combination?.Id}, stockQuantity={result.combination?.StockQuantity ?? result.product.StockQuantity}");

        return result;
    }

    #endregion
}
