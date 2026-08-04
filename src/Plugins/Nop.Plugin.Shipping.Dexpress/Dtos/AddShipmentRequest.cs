using System.Text.Json.Serialization;

namespace Nop.Plugin.Shipping.Dexpress.Dtos;

/// <summary>
/// Represents the body of a Dexpress AddShipment request.
/// C*  = client/account holder (Nalogodavac)
/// Pu* = pickup location (Pošiljalac)
/// R*  = recipient (Primalac = the customer)
/// TownID fields are Dexpress external town ids. Mass is expressed in grams.
/// </summary>
public class AddShipmentRequest
{
    //client / account holder (Nalogodavac)
    [JsonPropertyName("CClientID")]
    public string CClientID { get; set; }

    [JsonPropertyName("CName")]
    public string CName { get; set; }

    [JsonPropertyName("CAddress")]
    public string CAddress { get; set; }

    [JsonPropertyName("CAddressNum")]
    public string CAddressNum { get; set; }

    [JsonPropertyName("CTownID")]
    public int CTownID { get; set; }

    [JsonPropertyName("CCName")]
    public string CCName { get; set; }

    [JsonPropertyName("CCPhone")]
    public string CCPhone { get; set; }

    //pickup location (Pošiljalac)
    [JsonPropertyName("PuClientID")]
    public string PuClientID { get; set; }

    [JsonPropertyName("PuName")]
    public string PuName { get; set; }

    [JsonPropertyName("PuAddress")]
    public string PuAddress { get; set; }

    [JsonPropertyName("PuAddressNum")]
    public string PuAddressNum { get; set; }

    [JsonPropertyName("PuTownID")]
    public int PuTownID { get; set; }

    [JsonPropertyName("PuCName")]
    public string PuCName { get; set; }

    [JsonPropertyName("PuCPhone")]
    public string PuCPhone { get; set; }

    //recipient (Primalac = the customer)
    [JsonPropertyName("RClientID")]
    public string RClientID { get; set; }

    [JsonPropertyName("RName")]
    public string RName { get; set; }

    [JsonPropertyName("RAddress")]
    public string RAddress { get; set; }

    [JsonPropertyName("RAddressNum")]
    public string RAddressNum { get; set; }

    [JsonPropertyName("RTownID")]
    public int RTownID { get; set; }

    [JsonPropertyName("RCName")]
    public string RCName { get; set; }

    [JsonPropertyName("RCPhone")]
    public string RCPhone { get; set; }

    //shipment options
    [JsonPropertyName("DlTypeID")]
    public int DlTypeID { get; set; }

    [JsonPropertyName("PaymentBy")]
    public int PaymentBy { get; set; }

    [JsonPropertyName("PaymentType")]
    public int PaymentType { get; set; }

    [JsonPropertyName("BuyOut")]
    public int BuyOut { get; set; }

    [JsonPropertyName("BuyOutFor")]
    public int BuyOutFor { get; set; }

    [JsonPropertyName("BuyOutAccount")]
    public string BuyOutAccount { get; set; }

    [JsonPropertyName("Value")]
    public int Value { get; set; }

    [JsonPropertyName("Content")]
    public string Content { get; set; }

    [JsonPropertyName("Mass")]
    public int Mass { get; set; }

    [JsonPropertyName("Note")]
    public string Note { get; set; }

    [JsonPropertyName("ReferenceID")]
    public string ReferenceID { get; set; }

    [JsonPropertyName("ReturnDoc")]
    public int ReturnDoc { get; set; }

    [JsonPropertyName("PackageList")]
    public List<AddShipmentPackage> PackageList { get; set; } = new();
}
