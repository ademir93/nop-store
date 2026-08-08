using System;
using System.Collections.Generic;
using iTextSharp.text;
using iTextSharp.text.pdf;
using SkiaSharp;

namespace Nop.Plugin.Shipping.Dexpress.Services;

/// <summary>
/// Produces Code-128 barcodes for the D Express (Serbian courier) shipping label.
/// <para>
/// D Express requires the barcode to start in Code Set A and switch to Code Set C for
/// the run of digits ("compressed digits", two digits packed per symbol). For a typical
/// tracking code such as "TT0000000001" the produced code-set sequence is:
/// START_A, 'T' (A), 'T' (A), CODE_C-switch, then the 10 digits as 5 Code-C pairs,
/// followed by the auto-computed modulo-103 checksum and STOP.
/// </para>
/// </summary>
public static class DexpressBarcode
{
    // iTextSharp (LGPLv2.Core / iText 4.1.6) Code-128 raw symbol values.
    private const char START_A = (char)103; // start in Code Set A
    private const char START_C = (char)105; // start in Code Set C (used when there is no alphabetic prefix)
    private const char SWITCH_TO_C = (char)99;  // CODE_AB_TO_C: switch from A/B to C
    private const char SWITCH_TO_A = (char)101; // CODE_BC_TO_A: switch from B/C to A

    // Default rendering geometry. CreateDrawingImage renders 1 pixel per module (no anti-aliasing),
    // so we nearest-neighbour supersample the raster to keep bars crisp when the caller scales the
    // image up inside the PDF. The caller is expected to scale/position the returned image.
    private const float BarHeight = 40f;
    private const int SuperSample = 3;

    /// <summary>
    /// Creates a Code-128 barcode image for the supplied data, encoded per the D Express rule:
    /// start in Code Set A, then switch to Code Set C for runs of digits (compressed, two digits
    /// per symbol). The returned image carries no human-readable text under the bars.
    /// </summary>
    /// <param name="data">
    /// The value to encode, e.g. a tracking number like "TT0000000001" (2 uppercase letters + 10 digits).
    /// </param>
    /// <returns>
    /// An <see cref="iTextSharp.text.Image"/> rendering <paramref name="data"/> as a scannable Code-128
    /// barcode, suitable for placement in an <see cref="iTextSharp.text.pdf.PdfPCell"/>.
    /// </returns>
    /// <exception cref="ArgumentException">Thrown when <paramref name="data"/> is null, empty or whitespace.</exception>
    public static Image Create128(string data)
    {
        if (string.IsNullOrWhiteSpace(data))
            throw new ArgumentException("Barcode data must not be null or empty.", nameof(data));

        // Build the raw Code-128 symbol string (start code + data symbols + code-set switches).
        // The checksum and STOP symbol are appended automatically by iTextSharp for CODE128_RAW,
        // so they must NOT be included here.
        var rawCode = BuildRawCode128(data);

        var barcode = new Barcode128
        {
            CodeType = Barcode128.CODE128_RAW,
            Code = rawCode,
            BarHeight = BarHeight,
            // No human-readable text under the bars (the label prints the tracking number separately).
            Font = null,
            X = 1f
        };

        // CreateDrawingImage is standalone (no PdfContentByte / PdfWriter required) and renders bars
        // 1 pixel per module with no anti-aliasing. Encoding to PNG bytes yields a fully self-contained,
        // document-portable image (unlike template-based images, which are bound to a specific writer).
        using var raster = barcode.CreateDrawingImage(System.Drawing.Color.Black, System.Drawing.Color.White);
        using var crisp = SuperSample > 1 ? UpscaleNearest(raster, SuperSample) : raster;
        using var skImage = SKImage.FromBitmap(crisp);
        using var encoded = skImage.Encode(SKEncodedImageFormat.Png, 100);

        return Image.GetInstance(encoded.ToArray());
    }

    /// <summary>
    /// Builds the raw Code-128 symbol-value string for CODE128_RAW.
    /// <para>
    /// Encoding strategy (honouring the D Express requirement):
    /// non-digit characters are encoded in Code Set A; runs of digits are encoded in Code Set C
    /// (two digits per symbol). If the value begins with a digit run and has no alphabetic prefix,
    /// encoding starts directly in Code Set C. Because Code C requires digit pairs, an odd leading
    /// digit of a run is encoded singly in Code Set A before switching to Code C.
    /// </para>
    /// <para>
    /// For "TT0000000001" this yields the symbol values:
    /// 103 (START_A), 52 ('T'), 52 ('T'), 99 (switch to C), 00, 00, 00, 00, 01.
    /// iTextSharp then appends the modulo-103 checksum (49 for this input) and the STOP symbol (106).
    /// </para>
    /// </summary>
    private static string BuildRawCode128(string data)
    {
        var code = new List<char>();
        var started = false;
        var inCodeC = false;
        var pos = 0;
        var n = data.Length;

        while (pos < n)
        {
            if (IsAsciiDigit(data[pos]))
            {
                // Measure the full run of consecutive digits.
                var runStart = pos;
                while (pos < n && IsAsciiDigit(data[pos]))
                    pos++;
                var runLength = pos - runStart;

                // Code C needs an even number of digits; peel a single leading digit into Code A when odd.
                if (runLength % 2 == 1)
                {
                    EnsureCodeA(code, ref started, ref inCodeC);
                    code.Add(EncodeCodeA(data[runStart]));
                    runStart++;
                    runLength--;
                }

                if (runLength > 0)
                {
                    EnsureCodeC(code, ref started, ref inCodeC);
                    for (var j = runStart; j < runStart + runLength; j += 2)
                    {
                        var value = (data[j] - '0') * 10 + (data[j + 1] - '0');
                        code.Add((char)value);
                    }
                }
            }
            else
            {
                // Non-digit character: encode in Code Set A.
                EnsureCodeA(code, ref started, ref inCodeC);
                code.Add(EncodeCodeA(data[pos]));
                pos++;
            }
        }

        return new string(code.ToArray());
    }

    /// <summary>Ensures the encoder is in Code Set A, emitting a start or switch symbol as needed.</summary>
    private static void EnsureCodeA(List<char> code, ref bool started, ref bool inCodeC)
    {
        if (!started)
        {
            code.Add(START_A);
            started = true;
            inCodeC = false;
        }
        else if (inCodeC)
        {
            code.Add(SWITCH_TO_A);
            inCodeC = false;
        }
    }

    /// <summary>Ensures the encoder is in Code Set C, emitting a start or switch symbol as needed.</summary>
    private static void EnsureCodeC(List<char> code, ref bool started, ref bool inCodeC)
    {
        if (!started)
        {
            code.Add(START_C);
            started = true;
            inCodeC = true;
        }
        else if (!inCodeC)
        {
            code.Add(SWITCH_TO_C);
            inCodeC = true;
        }
    }

    /// <summary>
    /// Encodes a single character as a Code Set A symbol value.
    /// Code A covers ASCII 0..95: control chars 0..31 map to value+64, printable 32..95 map to value-32.
    /// </summary>
    private static char EncodeCodeA(char c)
    {
        if (c < 32)
            return (char)(c + 64);
        if (c < 96)
            return (char)(c - 32);

        throw new ArgumentException(
            $"Character '{c}' (0x{(int)c:X2}) cannot be encoded in Code Set A.");
    }

    private static bool IsAsciiDigit(char c)
    {
        return c >= '0' && c <= '9';
    }

    /// <summary>
    /// Nearest-neighbour integer upscale of the rasterised barcode. Keeps module edges perfectly crisp
    /// (no interpolation) while giving the PNG enough resolution to survive scaling inside the PDF.
    /// </summary>
    private static SKBitmap UpscaleNearest(SKBitmap source, int factor)
    {
        var target = new SKBitmap(source.Width * factor, source.Height * factor);

        for (var y = 0; y < source.Height; y++)
        {
            for (var x = 0; x < source.Width; x++)
            {
                var color = source.GetPixel(x, y);
                var baseX = x * factor;
                var baseY = y * factor;
                for (var dy = 0; dy < factor; dy++)
                    for (var dx = 0; dx < factor; dx++)
                        target.SetPixel(baseX + dx, baseY + dy, color);
            }
        }

        return target;
    }
}
