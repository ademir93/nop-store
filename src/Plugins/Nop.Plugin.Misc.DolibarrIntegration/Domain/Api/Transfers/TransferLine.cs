using Newtonsoft.Json;

namespace Nop.Plugin.Misc.DolibarrIntegration.Domain.Api.Transfers;

/// <summary>
/// Represents a single product line within a pending transfer
/// </summary>
public class TransferLine
{
    /// <summary>
    /// Gets or sets the transfer line id
    /// </summary>
    [JsonProperty("line_id")]
    public int LineId { get; set; }

    /// <summary>
    /// Gets or sets the Dolibarr product id (source of the nopCommerce-product mapping)
    /// </summary>
    [JsonProperty("product_id")]
    public int ProductId { get; set; }

    /// <summary>
    /// Gets or sets the product reference
    /// </summary>
    [JsonProperty("ref")]
    public string Ref { get; set; }

    /// <summary>
    /// Gets or sets the product label
    /// </summary>
    [JsonProperty("label")]
    public string Label { get; set; }

    /// <summary>
    /// Gets or sets the product description
    /// </summary>
    [JsonProperty("description")]
    public string Description { get; set; }

    /// <summary>
    /// Gets or sets the product barcode
    /// </summary>
    [JsonProperty("barcode")]
    public string Barcode { get; set; }

    /// <summary>
    /// Gets or sets the product price, excluding tax
    /// </summary>
    [JsonProperty("price")]
    public decimal Price { get; set; }

    /// <summary>
    /// Gets or sets the product price, including tax
    /// </summary>
    [JsonProperty("price_ttc")]
    public decimal PriceTtc { get; set; }

    /// <summary>
    /// Gets or sets the tax rate
    /// </summary>
    [JsonProperty("tva_tx")]
    public decimal TvaTx { get; set; }

    /// <summary>
    /// Gets or sets the product weight
    /// </summary>
    [JsonProperty("weight")]
    public decimal Weight { get; set; }

    /// <summary>
    /// Gets or sets the product weight units
    /// </summary>
    [JsonProperty("weight_units")]
    public int WeightUnits { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether the product is a variant
    /// </summary>
    [JsonProperty("is_variant")]
    public bool IsVariant { get; set; }

    /// <summary>
    /// Gets or sets the parent product, set when <see cref="IsVariant"/> is true
    /// </summary>
    [JsonProperty("parent")]
    public TransferLineParent Parent { get; set; }

    /// <summary>
    /// Gets or sets the variant attributes
    /// </summary>
    [JsonProperty("attributes")]
    public IList<TransferLineAttribute> Attributes { get; set; } = new List<TransferLineAttribute>();

    /// <summary>
    /// Gets or sets the transferred quantity; Dolibarr sends it as a decimal, such as 50.0
    /// </summary>
    [JsonProperty("qty")]
    public decimal Qty { get; set; }

    /// <summary>
    /// Gets or sets the batch number
    /// </summary>
    [JsonProperty("batch")]
    public string Batch { get; set; }

    /// <summary>
    /// Gets or sets the resulting stock in the webshop warehouse
    /// </summary>
    [JsonProperty("stock_in_webshop_warehouse")]
    public decimal StockInWebshopWarehouse { get; set; }

    /// <summary>
    /// Gets or sets the resulting stock in the source warehouse
    /// </summary>
    [JsonProperty("stock_in_source_warehouse")]
    public decimal StockInSourceWarehouse { get; set; }

    /// <summary>
    /// Gets or sets the mapped nopCommerce product id, when already known to Dolibarr
    /// </summary>
    [JsonProperty("nop_product_id")]
    public int? NopProductId { get; set; }

    /// <summary>
    /// Gets or sets the mapped nopCommerce product attribute combination id, when already known to Dolibarr
    /// </summary>
    [JsonProperty("nop_combination_id")]
    public int? NopCombinationId { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether this line was already synced
    /// </summary>
    [JsonProperty("sync_flag")]
    public bool SyncFlag { get; set; }
}
