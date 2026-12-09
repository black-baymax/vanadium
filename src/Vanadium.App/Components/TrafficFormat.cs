using System.Globalization;

namespace Vanadium.App.Components;

public static class TrafficFormat
{
    private static readonly string[] ByteUnits = ["B", "KB", "MB", "GB", "TB", "PB"];

    public static string FormatBytes(long bytes)
    {
        if (bytes <= 0)
        {
            return "0 B";
        }

        if (bytes < 1024)
        {
            return string.Create(CultureInfo.InvariantCulture, $"{bytes} B");
        }

        double value = bytes;
        var unit = 0;
        while (value >= 1024d && unit < ByteUnits.Length - 1)
        {
            value /= 1024d;
            unit++;
        }

        return string.Create(CultureInfo.InvariantCulture, $"{value:0.0} {ByteUnits[unit]}");
    }

    public static string FormatRate(long bytesPerSec)
    {
        if (bytesPerSec <= 0)
        {
            return "0.0 B/s";
        }

        return $"{FormatBytes(bytesPerSec)}/s";
    }

    public static string FormatKbRate(float kbPerSec)
    {
        if (!float.IsFinite(kbPerSec) || kbPerSec <= 0f)
        {
            return "0 KB/s";
        }

        if (kbPerSec < 1024f)
        {
            if (kbPerSec < 10f && MathF.Abs(kbPerSec - MathF.Round(kbPerSec)) >= 0.05f)
            {
                return string.Create(CultureInfo.InvariantCulture, $"{kbPerSec:0.0} KB/s");
            }

            return string.Create(CultureInfo.InvariantCulture, $"{MathF.Round(kbPerSec):0} KB/s");
        }

        var mbPerSec = kbPerSec / 1024f;
        if (mbPerSec < 1024f)
        {
            return string.Create(CultureInfo.InvariantCulture, $"{mbPerSec:0.0} MB/s");
        }

        var gbPerSec = mbPerSec / 1024f;
        return string.Create(CultureInfo.InvariantCulture, $"{gbPerSec:0.0} GB/s");
    }
}
