using System.Globalization;

namespace Nop.Plugin.Shipping.Dexpress.Services;

/// <summary>
/// Static catalogue of D Express shipment status codes, together with their default English
/// and Serbian labels. Used to interpret the "code" query parameter received on the D Express
/// notify callback (see <see cref="Domain.DexpressNotifyEvent.Code"/>) and to build the matching
/// localization resource keys.
/// </summary>
public static class DexpressStatusCodes
{
    /// <summary>
    /// Prefix used to build the localization resource key for a status code (see <see cref="GetLocaleKey"/>).
    /// Also used by the uninstall path to remove all status locale resources by prefix.
    /// </summary>
    public const string LOCALE_KEY_PREFIX = "Plugins.Shipping.Dexpress.Status.";

    /// <summary>
    /// Status code -> default English label.
    /// </summary>
    public static IReadOnlyDictionary<int, string> EnglishNames { get; } = new Dictionary<int, string>
    {
        [-13] = "Shipments is totally lost",
        [-12] = "Shipments is totally damaged",
        [-11] = "Shipment is confiscated by the authorities",
        [-2] = "Shipment is removed from D Express system",
        [-1] = "Shipment delivery canceled ( undelivered )",
        [0] = "Shipment is created in D Express system",
        [1] = "Shipment is delivered",
        [3] = "Shipment picked-up by courier",
        [4] = "Out for delivery",
        [5] = "Shipment rejected by receiver",
        [6] = "There was no one at address",
        [7] = "Receiver is on vacation",
        [8] = "Delivery address is wrong",
        [9] = "Receiver doesn't have money to pay COD",
        [10] = "Shipment content is not Ok",
        [11] = "Shipment is damaged",
        [12] = "Receiver postponed delivery",
        [17] = "Only specific days delivery",
        [18] = "Shipment will be pickedup in couriers warehouse",
        [19] = "Recipiant's phone is not valid",
        [20] = "Shipment is returned to pickup location",
        [21] = "Shipment will be returned to pickup location",
        [22] = "Shipment restored from returning state",
        [23] = "Canceled delivery by order of the sender",
        [25] = "Recipient does not answer the phone",
        [30] = "International shipment - In transit",
        [105] = "New attempt, shipment rejected by receiver",
        [106] = "New attempt, no one was at address",
        [107] = "New attempt, receiver is on vacation",
        [108] = "New attempt, delivery address is wrong",
        [109] = "Receiver doesn't have money to pay COD",
        [110] = "New attempt, shipment content is not Ok",
        [111] = "New attempt , shipment is damaged",
        [112] = "New attempt, receiver postponed delivery",
        [118] = "Shipment will be pickedup in couriers warehouse",
        [119] = "Recipiant's phone is not valid",
        [123] = "Canceled delivery by order of the sender",
        [125] = "Recipient does not answer the phone",
        [820] = "Package redirected on Parcelbox",
        [822] = "Shipment cannot be delivered via Parcelbox",
        [830] = "Package left in Parcelbox",
        [831] = "Package removed from Parcelbox",
        [840] = "Redirected on Parcelshop",
        [841] = "Shipment cannot be delivered via Parcelshop",
        [842] = "Shipment left in Parcelshop",
        [843] = "Shipment collected from Parcelshop"
    };

    /// <summary>
    /// Status code -> Serbian label.
    /// </summary>
    public static IReadOnlyDictionary<int, string> SerbianNames { get; } = new Dictionary<int, string>
    {
        [-13] = "Nepovratno izgubljena",
        [-12] = "Totalno oštećena",
        [-11] = "Zaplenjena od strane inspekcije",
        [-2] = "Obrisana pošiljka",
        [-1] = "Storno isporuke",
        [0] = "Čeka na preuzimanje",
        [1] = "Pošiljka je isporučena primaocu",
        [3] = "Pošiljka je preuzeta od pošiljaoca",
        [4] = "Pošiljka zadužena za isporuku",
        [5] = "Pošiljka je odbijena od strane primaoca",
        [6] = "Pokušana isporuka, nema nikoga na adresi",
        [7] = "Pokušana isporuka, primalac je na godišnjem odmoru",
        [8] = "Pokušana isporuka, netačna je adresa primaoca",
        [9] = "Pokušana isporuka, primalac nema novac",
        [10] = "Sadržaj pošiljke nije odgovarajući",
        [11] = "Pošiljka je oštećena-reklamacioni postupak",
        [12] = "Isporuka odložena u dogovoru sa primaocem",
        [17] = "Isporuka samo određenim danima",
        [18] = "Primalac će doći po paket u magacin",
        [19] = "Telefon primaoca netačan",
        [20] = "Pošiljka je vraćena pošiljaocu",
        [21] = "Pošiljka se vraća pošiljaocu",
        [22] = "Ukinut povrat pošiljke",
        [23] = "Zahtevan povrat po nalogu pošiljaoca",
        [25] = "Primalac se ne javlja na telefonski poziv",
        [30] = "Međunarodna pošiljka - u tranzitu",
        [105] = "Pošiljka je odbijena od strane primaoca",
        [106] = "Ponovni pokušaj isporuke, nema nikoga na adresi",
        [107] = "Ponovni pokušaj isporuke, primalac je na odmoru",
        [108] = "Ponovni pokušaj isporuke, netačna adresa primaoca",
        [109] = "Ponovni pokušaj isporuke, primalac nema novac",
        [110] = "Sadržaj pošiljke nije odgovarajući",
        [111] = "Pošiljka je oštećena-reklamacioni postupak",
        [112] = "Isporuka odložena u dogovoru sa primaocem",
        [118] = "Primalac će doći po paket u magacin",
        [119] = "Telefon primaoca netačan",
        [123] = "Zahtevan povrat po nalogu pošiljaoca",
        [125] = "Primalac se ne javlja na telefonski poziv",
        [820] = "Preusmerena na paketomat",
        [822] = "Pošiljka ne može biti ispručena putem paketomata",
        [830] = "Paket ostavljen u paketomatu",
        [831] = "Paket izvađen iz paketomata",
        [840] = "Preusmerena na paket šop",
        [841] = "Pošiljka ne može biti ispručena putem paket šopa",
        [842] = "Pošiljka ostavljena u paket šopu",
        [843] = "Pošiljka iznešena iz paket šopa"
    };

    /// <summary>
    /// Builds the localization resource key for a status code, e.g. "Plugins.Shipping.Dexpress.Status.-13".
    /// </summary>
    /// <param name="code">Status code.</param>
    /// <returns>Localization resource key.</returns>
    public static string GetLocaleKey(int code)
    {
        return LOCALE_KEY_PREFIX + code.ToString(CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// Parses the raw string Code coming from the D Express notify callback.
    /// </summary>
    /// <param name="rawCode">Raw status code as received from D Express (query param "code").</param>
    /// <param name="code">Parsed status code when the method returns true; otherwise 0.</param>
    /// <returns>True when <paramref name="rawCode"/> is a known status code; otherwise false.</returns>
    public static bool TryParse(string rawCode, out int code)
    {
        code = 0;

        if (string.IsNullOrWhiteSpace(rawCode))
            return false;

        if (!int.TryParse(rawCode.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsedCode))
            return false;

        if (!EnglishNames.ContainsKey(parsedCode))
            return false;

        code = parsedCode;
        return true;
    }
}
