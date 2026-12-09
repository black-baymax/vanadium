using System.Globalization;

namespace Vanadium.App.Updates;

public readonly record struct SemVer : IComparable<SemVer>
{
    public int Major { get; }
    public int Minor { get; }
    public int Patch { get; }
    public string PreRelease { get; }

    public bool IsPreRelease => !string.IsNullOrEmpty(PreRelease);

    public SemVer(int major, int minor, int patch, string? preRelease = null)
    {
        Major = major;
        Minor = minor;
        Patch = patch;
        PreRelease = preRelease ?? string.Empty;
    }

    public static bool TryParse(string? raw, out SemVer version)
    {
        version = default;
        if (string.IsNullOrWhiteSpace(raw))
        {
            return false;
        }

        var span = raw.AsSpan().Trim();
        if (span.StartsWith("v", StringComparison.OrdinalIgnoreCase))
        {
            span = span[1..];
        }

        // Strip +buildmetadata
        var plusIdx = span.IndexOf('+');
        if (plusIdx >= 0)
        {
            span = span[..plusIdx];
        }

        string? pre = null;
        var dashIdx = span.IndexOf('-');
        if (dashIdx >= 0)
        {
            pre = span[(dashIdx + 1)..].ToString();
            span = span[..dashIdx];
        }

        var parts = span.ToString().Split('.');
        if (parts.Length < 2 || parts.Length > 3)
        {
            return false;
        }

        if (!int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out var major) ||
            !int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var minor))
        {
            return false;
        }

        var patch = 0;
        if (parts.Length == 3 &&
            !int.TryParse(parts[2], NumberStyles.None, CultureInfo.InvariantCulture, out patch))
        {
            return false;
        }

        version = new SemVer(major, minor, patch, pre);
        return true;
    }

    public int CompareTo(SemVer other)
    {
        var c = Major.CompareTo(other.Major);
        if (c != 0) return c;

        c = Minor.CompareTo(other.Minor);
        if (c != 0) return c;

        c = Patch.CompareTo(other.Patch);
        if (c != 0) return c;

        var selfPre = IsPreRelease;
        var otherPre = other.IsPreRelease;
        if (!selfPre && !otherPre) return 0;
        if (!selfPre && otherPre) return 1;  // 1.0.0 > 1.0.0-rc.1
        if (selfPre && !otherPre) return -1;

        var left = PreRelease.Split('.');
        var right = other.PreRelease.Split('.');
        var len = Math.Max(left.Length, right.Length);

        for (var i = 0; i < len; i++)
        {
            if (i >= left.Length) return -1;
            if (i >= right.Length) return 1;

            var l = left[i];
            var r = right[i];
            var lNum = int.TryParse(l, NumberStyles.None, CultureInfo.InvariantCulture, out var li);
            var rNum = int.TryParse(r, NumberStyles.None, CultureInfo.InvariantCulture, out var ri);

            if (lNum && rNum)
            {
                c = li.CompareTo(ri);
                if (c != 0) return c;
            }
            else if (lNum)
            {
                return -1; // Numeric identifiers always have lower precedence than non-numeric
            }
            else if (rNum)
            {
                return 1;
            }
            else
            {
                c = string.CompareOrdinal(l, r);
                if (c != 0) return c;
            }
        }

        return 0;
    }

    public override string ToString()
        => IsPreRelease ? $"{Major}.{Minor}.{Patch}-{PreRelease}" : $"{Major}.{Minor}.{Patch}";
}
