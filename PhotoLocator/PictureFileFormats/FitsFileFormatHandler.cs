using nom.tam.fits;
using PhotoLocator.Helpers;
using PhotoLocator.Metadata;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace PhotoLocator.PictureFileFormats;

class FitsFileFormatHandler
{
    /// <summary>
    /// Takes extension in lower case including .
    /// </summary>
    public static bool CanLoad(string extension)
    {
        return extension is ".fits" or ".fit" or ".fts" or ".fz";
    }

    private static string BuildMetadataString(ImageHDU hdu, int width, int height, DateTimeOffset? timeStamp)
    {
        var selectedStrings = new List<string>();
        string? value;
        if ((value = hdu.Instrument) is not null)
            selectedStrings.Add(value);
        if ((value = hdu.GetTrimmedString("FILTER")) is not null)
            selectedStrings.Add(value);
        if ((value = hdu.Object) is not null)
            selectedStrings.Add(value);
        if ((value = hdu.Header.FindCard("EXPTIME")?.Value) is not null)
            selectedStrings.Add(value.TrimEnd('.') + "s");
        selectedStrings.Add($"{width}x{height}");
        if (timeStamp.HasValue)
            selectedStrings.Add(ExifHandler.FormatTimestampForDisplay(timeStamp.Value));
        return string.Join(", ", selectedStrings);
    }

    /*private static string BuildMetadataString(ImageHDU hdu, int width, int height)
    {
        var selectedStrings = new List<string>();
        var metadata = BuildMetadataDictionary(hdu);

        if (metadata.TryGetValue("INSTRUME", out var ins))
            selectedStrings.Add(ins);
        if (metadata.TryGetValue("FILTER", out var fil))
            selectedStrings.Add(fil);
        if (metadata.TryGetValue("OBJECT", out var obj))
            selectedStrings.Add(obj);
        if (metadata.TryGetValue("EXPTIME", out var et))
            selectedStrings.Add(et.TrimEnd('.') + "s");
        selectedStrings.Add($"{width}x{height}");
        if (metadata.TryGetValue("DATE-OBS", out var dt))
            selectedStrings.Add(dt);
        return string.Join(", ", selectedStrings);
    }
    
    private static Dictionary<string, string> BuildMetadataDictionary(ImageHDU hdu)
    {
        var metadata = new Dictionary<string, string>();
        foreach (DictionaryEntry data in hdu.Header)
            if (data.Key is string key && data.Value is HeaderCard value)
                metadata[key] = value.Value;
        return metadata;
    }*/

    public static (BitmapSource bitmap, DateTimeOffset? timeStamp, string metadataString) LoadFromFile(string fileName, 
        bool preservePixelFormatAndMetadata, CancellationToken ct)
    {
        using var fits = new Fits(fileName, FileAccess.Read);
        var basicHdu = fits.ReadHDU();
        ImageHDU? hdu = null;
        while (basicHdu is not null && ((hdu = basicHdu as ImageHDU) is null || hdu.BitPix is not (BasicHDU.BITPIX_SHORT or BasicHDU.BITPIX_FLOAT)))
            basicHdu = fits.ReadHDU();
        if (hdu is null)
            throw new FileFormatException("No supported image HDU found in FITS file.");

        var format = hdu.BitPix;
        var axes = hdu.Axes;
        var (channels, height, width) = axes.Length == 2 ? (1, axes[0], axes[1]) : (axes[0], axes[1], axes[2]);

        var observationDate = hdu.ObservationDate;
        DateTimeOffset? timeStamp = observationDate == default ? null : observationDate;
        var metadataString = BuildMetadataString(hdu, width, height, timeStamp);

        BitmapSource? bitmap = null;
        if (format == BasicHDU.BITPIX_SHORT)
        {
            var offset = IntMath.Round(hdu.BZero);
            if (offset == 0)
                offset = 32768;
            //var scale = hdu.BScale;

            if (channels == 1)
            {
                var ch0 = (short[,])hdu.GetChannel(0);
                if (preservePixelFormatAndMetadata)
                {
                    var pixels = new ushort[width * height];
                    Parallel.For(0, height, y =>
                    {
                        var iDst = (height - 1 - y) * width;
                        for (int x = 0; x < width; x++)
                            pixels[iDst++] = (ushort)(ch0[y, x] + offset);
                        ct.ThrowIfCancellationRequested();
                    });
                    bitmap = BitmapSource.Create(width, height, 96, 96, PixelFormats.Gray16, null, pixels, width * 2);
                }
                else
                {
                    int max = 1;
                    unsafe
                    {
                        fixed (short* src = ch0)
                        {
                            int length = width * height;
                            for (int i = 0; i < length; i++)
                            {
                                int value = src[i] + offset;
                                if (value > max)
                                    max = value;
                            }
                        }
                    }
                    var scale = 255.0 / max;

                    var pixels = new byte[width * height];
                    Parallel.For(0, height, y =>
                    {
                        var iDst = (height - 1 - y) * width;
                        for (int x = 0; x < width; x++)
                            pixels[iDst++] = (byte)((ch0[y, x] + offset) * scale + 0.5);
                        ct.ThrowIfCancellationRequested();
                    });
                    bitmap = BitmapSource.Create(width, height, 96, 96, PixelFormats.Gray8, null, pixels, width);
                }
            }
            else if (channels == 3)
            {
                var ch0 = (short[,])hdu.GetChannel(0);
                var ch1 = (short[,])hdu.GetChannel(1);
                var ch2 = (short[,])hdu.GetChannel(2);
                if (preservePixelFormatAndMetadata)
                {
                    var pixels = new ushort[width * height * 3];
                    Parallel.For(0, height, y =>
                    {
                        var iDst = (height - 1 - y) * width * 3;
                        for (int x = 0; x < width; x++)
                        {
                            pixels[iDst++] = (ushort)(ch0[y, x] + offset);
                            pixels[iDst++] = (ushort)(ch1[y, x] + offset);
                            pixels[iDst++] = (ushort)(ch2[y, x] + offset);
                        }
                        ct.ThrowIfCancellationRequested();
                    });
                    bitmap = BitmapSource.Create(width, height, 96, 96, PixelFormats.Rgb48, null, pixels, width * 2 * 3);
                }
                else
                {
                    var pixels = new byte[width * height * 3];
                    Parallel.For(0, height, y =>
                    {
                        var iDst = (height - 1 - y) * width * 3;
                        for (int x = 0; x < width; x++)
                        {
                            pixels[iDst++] = (byte)((ch0[y, x] + offset) >> 8);
                            pixels[iDst++] = (byte)((ch1[y, x] + offset) >> 8);
                            pixels[iDst++] = (byte)((ch2[y, x] + offset) >> 8);
                        }
                        ct.ThrowIfCancellationRequested();
                    });
                    bitmap = BitmapSource.Create(width, height, 96, 96, PixelFormats.Rgb24, null, pixels, width * 3);
                }
            }
        }
        else if (format == BasicHDU.BITPIX_FLOAT)
        {
            //var offset = hdu.BZero;

            if (channels == 1)
            {
                var ch0 = (float[,])hdu.GetChannel(0);
                if (preservePixelFormatAndMetadata)
                {
                    var scale = hdu.BScale * ushort.MaxValue;
                    var offset = hdu.BZero * ushort.MaxValue;
                    var pixels = new ushort[width * height];
                    Parallel.For(0, height, y =>
                    {
                        var iDst = (height - 1 - y) * width;
                        for (int x = 0; x < width; x++)
                            pixels[iDst++] = (ushort)(Math.Clamp(ch0[y, x] * scale + offset, 0, ushort.MaxValue));
                        ct.ThrowIfCancellationRequested();
                    });
                    bitmap = BitmapSource.Create(width, height, 96, 96, PixelFormats.Gray16, null, pixels, width * 2);
                }
                else
                {
                    var scale = hdu.BScale * byte.MaxValue;
                    var offset = hdu.BZero * byte.MaxValue;
                    var pixels = new byte[width * height];
                    Parallel.For(0, height, y =>
                    {
                        var iDst = (height - 1 - y) * width;
                        for (int x = 0; x < width; x++)
                            pixels[iDst++] = (byte)(Math.Clamp(ch0[y, x] * scale + offset, 0, byte.MaxValue));
                        ct.ThrowIfCancellationRequested();
                    });
                    bitmap = BitmapSource.Create(width, height, 96, 96, PixelFormats.Gray8, null, pixels, width);
                }
            }
            else if (channels == 3)
            {
                var ch0 = (float[,])hdu.GetChannel(0);
                var ch1 = (float[,])hdu.GetChannel(1);
                var ch2 = (float[,])hdu.GetChannel(2);
                if (preservePixelFormatAndMetadata)
                {
                    var scale = hdu.BScale * ushort.MaxValue;
                    var offset = hdu.BZero * ushort.MaxValue;
                    var pixels = new ushort[width * height * 3];
                    Parallel.For(0, height, y =>
                    {
                        var iDst = (height - 1 - y) * width * 3;
                        for (int x = 0; x < width; x++)
                        {
                            pixels[iDst++] = (ushort)(Math.Clamp(ch0[y, x] * scale + offset, 0, ushort.MaxValue));
                            pixels[iDst++] = (ushort)(Math.Clamp(ch1[y, x] * scale + offset, 0, ushort.MaxValue));
                            pixels[iDst++] = (ushort)(Math.Clamp(ch2[y, x] * scale + offset, 0, ushort.MaxValue));
                        }
                        ct.ThrowIfCancellationRequested();
                    });
                    bitmap = BitmapSource.Create(width, height, 96, 96, PixelFormats.Rgb48, null, pixels, width * 2 * 3);
                }
                else
                {
                    var scale = hdu.BScale * byte.MaxValue;
                    var offset = hdu.BZero * byte.MaxValue;
                    var pixels = new byte[width * height * 3];
                    Parallel.For(0, height, y =>
                    {
                        var iDst = (height - 1 - y) * width * 3;
                        for (int x = 0; x < width; x++)
                        {
                            pixels[iDst++] = (byte)(Math.Clamp(ch0[y, x] * scale + offset, 0, byte.MaxValue));
                            pixels[iDst++] = (byte)(Math.Clamp(ch1[y, x] * scale + offset, 0, byte.MaxValue));
                            pixels[iDst++] = (byte)(Math.Clamp(ch2[y, x] * scale + offset, 0, byte.MaxValue));
                        }
                        ct.ThrowIfCancellationRequested();
                    });
                    bitmap = BitmapSource.Create(width, height, 96, 96, PixelFormats.Rgb24, null, pixels, width * 3);
                }
            }
        }
        if (bitmap is null)
            throw new FileFormatException("Unsupported FITS format: " + format + " with " + channels + " channels");

        bitmap.Freeze();
        if (preservePixelFormatAndMetadata)
        {
            var metadata = new BitmapMetadata("jpg");
            string value;
            if (!string.IsNullOrEmpty(value = hdu.Instrument))
                metadata.CameraModel = value;
            if (!string.IsNullOrEmpty(value = hdu.Object))
                metadata.Subject = value;
            if (timeStamp.HasValue)
                ExifHandler.SetDateTaken(metadata, timeStamp.Value);
            var expTimeStr = hdu.Header.FindCard("EXPTIME")?.Value;
            if (expTimeStr is not null && double.TryParse(expTimeStr.TrimEnd('.'), CultureInfo.InvariantCulture, out var expTime) && expTime > 1e-6)
            {
                var denominator = 1;
                while (expTime * denominator < 1)
                    denominator *= 10;
                metadata.SetQuery(ExifHandler.ExposureTimeQuery1, new Rational(IntMath.Round(expTime * denominator), denominator).Bytes);
            }
            metadata.Freeze();

            var result = BitmapFrame.Create(bitmap, thumbnail: null, metadata, colorContexts: null);
            result.Freeze();
            return (result, timeStamp, metadataString);
        }
        return (bitmap, timeStamp, metadataString);
    }
}
