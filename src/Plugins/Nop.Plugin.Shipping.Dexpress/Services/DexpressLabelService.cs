using System.Globalization;
using iTextSharp.text;
using iTextSharp.text.pdf;
using Nop.Core.Domain.Common;
using Nop.Core.Domain.Payments;
using Nop.Core.Infrastructure;
using Nop.Data;
using Nop.Plugin.Shipping.Dexpress.Domain;
using Nop.Services.Common;
using Nop.Services.Logging;
using Nop.Services.Orders;
using Nop.Services.Shipping;

namespace Nop.Plugin.Shipping.Dexpress.Services;

/// <summary>
/// Renders the D Express A6 address label (packaging slip) with raw iTextSharp.
/// See <see cref="IDexpressLabelService"/> - this is print-only and does not talk to the D Express API.
/// </summary>
public class DexpressLabelService : IDexpressLabelService
{
    #region Fields

    private readonly IShipmentService _shipmentService;
    private readonly IOrderService _orderService;
    private readonly IAddressService _addressService;
    private readonly INopFileProvider _fileProvider;
    private readonly IRepository<Town> _townRepository;
    private readonly ILogger _logger;
    private readonly DexpressSettings _dexpressSettings;

    #endregion

    #region Ctor

    public DexpressLabelService(
        IShipmentService shipmentService,
        IOrderService orderService,
        IAddressService addressService,
        INopFileProvider fileProvider,
        IRepository<Town> townRepository,
        ILogger logger,
        DexpressSettings dexpressSettings)
    {
        _shipmentService = shipmentService;
        _orderService = orderService;
        _addressService = addressService;
        _fileProvider = fileProvider;
        _townRepository = townRepository;
        _logger = logger;
        _dexpressSettings = dexpressSettings;
    }

    #endregion

    #region Formatting helpers

    //Serbian-style number format built manually so it does NOT depend on the server culture / ICU data:
    //thousands separator '.', decimal separator ','.
    private static readonly NumberFormatInfo SrNumberFormat = new()
    {
        NumberDecimalSeparator = ",",
        NumberGroupSeparator = ".",
        NumberGroupSizes = new[] { 3 }
    };

    private const int NoBorder = Rectangle.NO_BORDER;
    private const int Box = Rectangle.BOX;

    private static string Money(decimal value) => value.ToString("N2", SrNumberFormat) + " RSD";

    private static string Weight(decimal value) => value.ToString("0.###", SrNumberFormat) + " kg";

    private static string Dash(string value) => string.IsNullOrWhiteSpace(value) ? "-" : value.Trim();

    /// <summary>
    /// Maps the configured D Express PaymentBy code to a human-readable "who pays" label.
    /// ASSUMPTION: codes are not confirmed against the API docs; default is "nalogodavac - virman".
    /// </summary>
    private static string PaymentByLabel(int paymentBy) => paymentBy switch
    {
        0 => "nalogodavac - virman",
        1 => "primalac",
        2 => "treće lice",
        _ => "nalogodavac - virman"
    };

    #endregion

    #region Utilities

    private BaseFont GetBaseFont()
    {
        //embed a Unicode font (IDENTITY_H) so Serbian-Latin characters render
        var fontPath = _fileProvider.MapPath(DexpressDefaults.LabelFontPath);
        return BaseFont.CreateFont(fontPath, BaseFont.IDENTITY_H, BaseFont.EMBEDDED);
    }

    private static PdfPCell TextCell(string text, Font font, int align = Element.ALIGN_LEFT, int border = NoBorder, float padding = 3f, int colspan = 1)
    {
        var cell = new PdfPCell(new Phrase(text ?? string.Empty, font))
        {
            Border = border,
            HorizontalAlignment = align,
            VerticalAlignment = Element.ALIGN_MIDDLE,
            Padding = padding,
            Colspan = colspan
        };
        return cell;
    }

    private static PdfPTable FullWidthTable(int columns, float[] widths = null)
    {
        var table = new PdfPTable(columns) { WidthPercentage = 100f };
        if (widths != null)
            table.SetWidths(widths);
        return table;
    }

    /// <summary>A label:value row rendered inside the left column of the details box.</summary>
    private static void AddDetailRow(PdfPTable table, string label, string value, Font labelFont, Font valueFont)
    {
        table.AddCell(TextCell(label, labelFont, Element.ALIGN_LEFT, NoBorder, 1f));
        table.AddCell(TextCell(value, valueFont, Element.ALIGN_LEFT, NoBorder, 1f));
    }

    #endregion

    #region Methods

    public async Task<byte[]> GenerateLabelPdfAsync(int shipmentId)
    {
        var shipment = await _shipmentService.GetShipmentByIdAsync(shipmentId);
        if (shipment == null)
            return null;

        var order = await _orderService.GetOrderByIdAsync(shipment.OrderId);

        Address shippingAddress = null;
        if (order?.ShippingAddressId != null)
            shippingAddress = await _addressService.GetAddressByIdAsync(order.ShippingAddressId.Value);

        //fonts
        var baseFont = GetBaseFont();
        Font Regular(float size) => new(baseFont, size, Font.NORMAL, BaseColor.Black);
        Font Bold(float size) => new(baseFont, size, Font.BOLD, BaseColor.Black);

        //A6 portrait: 105mm x 148mm at 1mm = 2.8346pt
        var pageSize = new Rectangle(297.64f, 419.53f);

        using var ms = new MemoryStream();
        var document = new Document(pageSize, 8f, 8f, 8f, 8f);
        PdfWriter.GetInstance(document, ms);
        document.Open();

        try
        {
            //1. Carrier header
            var header = FullWidthTable(1);
            header.AddCell(TextCell(DexpressDefaults.CarrierInfo, Bold(7f), Element.ALIGN_CENTER, Box, 3f));
            header.SpacingAfter = 3f;
            document.Add(header);

            //2. Sender + package-count row
            var senderCity = _dexpressSettings.SenderTownId > 0
                ? _townRepository.Table.FirstOrDefault(t => t.TId == _dexpressSettings.SenderTownId)?.Name
                : null;

            var senderLine1 = $"{Dash(_dexpressSettings.SenderName)}, " +
                              $"{Dash(_dexpressSettings.SenderAddress)} {(_dexpressSettings.SenderAddressNum ?? string.Empty).Trim()}".Trim() +
                              (string.IsNullOrWhiteSpace(senderCity) ? string.Empty : $", {senderCity}");
            var senderPhone = Dash(_dexpressSettings.SenderContactPhone);

            var senderTable = FullWidthTable(2, new[] { 78f, 22f });

            var senderBox = FullWidthTable(1);
            senderBox.AddCell(TextCell("Pošiljalac:", Bold(7f), Element.ALIGN_LEFT, NoBorder, 1f));
            senderBox.AddCell(TextCell(senderLine1, Regular(7.5f), Element.ALIGN_LEFT, NoBorder, 1f));
            senderBox.AddCell(TextCell(senderPhone, Regular(7.5f), Element.ALIGN_LEFT, NoBorder, 1f));
            senderTable.AddCell(new PdfPCell(senderBox) { Border = Box, Padding = 3f });

            //package count: this plugin models one package per shipment -> "1/1"
            senderTable.AddCell(TextCell("1/1", Bold(16f), Element.ALIGN_CENTER, Box, 3f));
            senderTable.SpacingAfter = 3f;
            document.Add(senderTable);

            //3. Barcode box (skipped gracefully when there is no tracking number)
            var barcodeTable = FullWidthTable(1);
            if (!string.IsNullOrWhiteSpace(shipment.TrackingNumber))
            {
                try
                {
                    var barcodeImage = DexpressBarcode.Create128(shipment.TrackingNumber);
                    barcodeImage.ScaleToFit(270f, 55f);
                    barcodeImage.Alignment = Element.ALIGN_CENTER;
                    var barcodeCell = new PdfPCell(barcodeImage, false)
                    {
                        Border = NoBorder,
                        HorizontalAlignment = Element.ALIGN_CENTER,
                        Padding = 3f
                    };
                    barcodeTable.AddCell(barcodeCell);
                }
                catch (Exception ex)
                {
                    //never fail label rendering because of the barcode - log and continue with the text only
                    await _logger.ErrorAsync($"Dexpress label: barcode generation failed for shipment {shipmentId}: {ex.Message}", ex);
                }

                barcodeTable.AddCell(TextCell(shipment.TrackingNumber, Bold(11f), Element.ALIGN_CENTER, NoBorder, 1f));
            }
            else
            {
                barcodeTable.AddCell(TextCell("-", Bold(11f), Element.ALIGN_CENTER, NoBorder, 6f));
            }

            //wrap the barcode content in a bordered box spanning the full width
            var barcodeWrapper = FullWidthTable(1);
            barcodeWrapper.AddCell(new PdfPCell(barcodeTable) { Border = Box, Padding = 4f });
            barcodeWrapper.SpacingAfter = 3f;
            document.Add(barcodeWrapper);

            //4. Recipient box (large bold, centered)
            var recipientBox = FullWidthTable(1);
            if (shippingAddress != null)
            {
                var name = $"{shippingAddress.FirstName} {shippingAddress.LastName}".Trim();
                recipientBox.AddCell(TextCell(Dash(name), Bold(15f), Element.ALIGN_CENTER, NoBorder, 1f));
                recipientBox.AddCell(TextCell(Dash(shippingAddress.Address1), Bold(14f), Element.ALIGN_CENTER, NoBorder, 1f));
                recipientBox.AddCell(TextCell($"{Dash(shippingAddress.ZipPostalCode)} {Dash(shippingAddress.City)}".Trim(), Bold(14f), Element.ALIGN_CENTER, NoBorder, 1f));
                recipientBox.AddCell(TextCell(Dash(shippingAddress.PhoneNumber), Bold(13f), Element.ALIGN_CENTER, NoBorder, 1f));
            }
            else
            {
                recipientBox.AddCell(TextCell("-", Bold(15f), Element.ALIGN_CENTER, NoBorder, 10f));
            }

            var recipientWrapper = FullWidthTable(1);
            recipientWrapper.AddCell(new PdfPCell(recipientBox) { Border = Box, Padding = 6f, MinimumHeight = 90f });
            recipientWrapper.SpacingAfter = 3f;
            document.Add(recipientWrapper);

            //5. Details box (two columns: left = label:value rows, right = note)
            var isCod = order != null && order.PaymentMethodSystemName == "Payments.CashOnDelivery";
            var reference = order == null
                ? "-"
                : (string.IsNullOrWhiteSpace(order.CustomOrderNumber) ? order.Id.ToString() : order.CustomOrderNumber);
            var otkupnina = isCod ? Money(order.OrderTotal) : "-";
            //An already paid order carries no value to collect, so print 0,00 instead of the order total
            var vrednost = order == null
                ? "-"
                : Money(order.PaymentStatus == PaymentStatus.Paid ? decimal.Zero : order.OrderTotal);
            var masa = shipment.TotalWeight.HasValue ? Weight(shipment.TotalWeight.Value) : "-";

            //Napomena: show the admin comment minus the internal bookkeeping lines - the "Dexpress SmID:"
            //marker and the "D Express status" lines never print, genuine human notes still do
            var note = string.Join(Environment.NewLine, (shipment.AdminComment ?? string.Empty)
                .Split(new[] { "\r\n", "\r", "\n" }, StringSplitOptions.RemoveEmptyEntries)
                .Where(line => !line.Trim().StartsWith("Dexpress SmID:", StringComparison.OrdinalIgnoreCase)
                    && !line.Trim().StartsWith("D Express status ", StringComparison.OrdinalIgnoreCase)));

            var detailsTable = FullWidthTable(2, new[] { 62f, 38f });

            var leftDetails = FullWidthTable(2, new[] { 42f, 58f });
            AddDetailRow(leftDetails, "Referentni broj:", reference, Bold(7f), Regular(7f));
            AddDetailRow(leftDetails, "Usluga plaća:", PaymentByLabel(_dexpressSettings.PaymentBy), Bold(7f), Regular(7f));
            AddDetailRow(leftDetails, "Povratna dokumentacija:", "-", Bold(7f), Regular(7f));
            AddDetailRow(leftDetails, "Otkupnina:", otkupnina, Bold(7f), Regular(7f));
            AddDetailRow(leftDetails, "Vrednost:", vrednost, Bold(7f), Regular(7f));
            AddDetailRow(leftDetails, "Sadržaj:", "Roba", Bold(7f), Regular(7f));
            AddDetailRow(leftDetails, "Masa:", masa, Bold(7f), Regular(7f));
            detailsTable.AddCell(new PdfPCell(leftDetails) { Border = Box, Padding = 3f });

            var rightDetails = FullWidthTable(1);
            rightDetails.AddCell(TextCell("Napomena:", Bold(7f), Element.ALIGN_LEFT, NoBorder, 1f));
            rightDetails.AddCell(TextCell(Dash(note), Regular(7f), Element.ALIGN_LEFT, NoBorder, 1f));
            detailsTable.AddCell(new PdfPCell(rightDetails) { Border = Box, Padding = 3f });
            detailsTable.SpacingAfter = 3f;
            document.Add(detailsTable);

            //6. Footer row
            var footer = FullWidthTable(1);
            footer.AddCell(TextCell($"vreme štampe: {DateTime.Now:dd.MM.yyyy HH:mm}", Regular(6.5f), Element.ALIGN_LEFT, Box, 2f));
            document.Add(footer);
        }
        finally
        {
            document.Close();
        }

        return ms.ToArray();
    }

    #endregion
}
