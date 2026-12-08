namespace DMTVR.Launcher.Core.Versioning;

/// <summary>
/// Semantic Versioning 2.0.0 (https://semver.org): MAJOR.MINOR.PATCH[-pre.release][+build].
/// A leading "v" (as in Git tags such as "v1.2.0") is accepted. Build metadata is kept but
/// ignored for ordering and equality, as the specification requires.
/// </summary>
public sealed class SemVersion : IComparable<SemVersion>, IEquatable<SemVersion>
{
    public int Major { get; }
    public int Minor { get; }
    public int Patch { get; }
    public IReadOnlyList<string> PreRelease { get; }
    public string Build { get; }
    public bool IsPreRelease => PreRelease.Count > 0;

    public SemVersion(int major, int minor, int patch, IReadOnlyList<string>? preRelease = null, string build = "")
    {
        if (major < 0 || minor < 0 || patch < 0) throw new ArgumentOutOfRangeException(nameof(major), "Version numbers cannot be negative.");
        Major = major; Minor = minor; Patch = patch;
        PreRelease = preRelease ?? Array.Empty<string>();
        Build = build;
    }

    public static SemVersion Parse(string text) =>
        TryParse(text, out var v) ? v! : throw new FormatException($"'{text}' is not a semantic version.");

    public static bool TryParse(string? text, out SemVersion? version)
    {
        version = null;
        if (string.IsNullOrWhiteSpace(text)) return false;
        var s = text.Trim();
        if (s.Length > 256) return false;
        if (s[0] is 'v' or 'V') s = s[1..];

        string build = "";
        int plus = s.IndexOf('+');
        if (plus >= 0)
        {
            build = s[(plus + 1)..];
            s = s[..plus];
            if (!ValidIdentifiers(build, numericRule: false)) return false;
        }

        string pre = "";
        int dash = s.IndexOf('-');
        if (dash >= 0)
        {
            pre = s[(dash + 1)..];
            s = s[..dash];
            if (!ValidIdentifiers(pre, numericRule: true)) return false;
        }

        var core = s.Split('.');
        if (core.Length != 3) return false;
        var nums = new int[3];
        for (int i = 0; i < 3; i++)
            if (!TryNumeric(core[i], out nums[i])) return false;

        version = new SemVersion(nums[0], nums[1], nums[2], pre.Length == 0 ? Array.Empty<string>() : pre.Split('.'), build);
        return true;
    }

    static bool TryNumeric(string part, out int value)
    {
        value = 0;
        if (part.Length == 0 || part.Length > 9) return false;
        if (part.Length > 1 && part[0] == '0') return false;
        foreach (var c in part) if (c < '0' || c > '9') return false;
        value = int.Parse(part, System.Globalization.CultureInfo.InvariantCulture);
        return true;
    }

    static bool ValidIdentifiers(string ids, bool numericRule)
    {
        if (ids.Length == 0) return false;
        foreach (var id in ids.Split('.'))
        {
            if (id.Length == 0) return false;
            bool allDigits = true;
            foreach (var c in id)
            {
                bool ok = c is >= '0' and <= '9' or >= 'a' and <= 'z' or >= 'A' and <= 'Z' or '-';
                if (!ok) return false;
                if (c is < '0' or > '9') allDigits = false;
            }
            if (numericRule && allDigits && id.Length > 1 && id[0] == '0') return false;
        }
        return true;
    }

    public int CompareTo(SemVersion? other)
    {
        if (other is null) return 1;
        int c = Major.CompareTo(other.Major); if (c != 0) return c;
        c = Minor.CompareTo(other.Minor); if (c != 0) return c;
        c = Patch.CompareTo(other.Patch); if (c != 0) return c;

        // A version without a pre-release has higher precedence than one with.
        if (!IsPreRelease && !other.IsPreRelease) return 0;
        if (!IsPreRelease) return 1;
        if (!other.IsPreRelease) return -1;

        int n = Math.Min(PreRelease.Count, other.PreRelease.Count);
        for (int i = 0; i < n; i++)
        {
            var a = PreRelease[i]; var b = other.PreRelease[i];
            bool an = IsDigits(a), bn = IsDigits(b);
            if (an && bn)
            {
                c = a.Length != b.Length ? a.Length.CompareTo(b.Length) : string.CompareOrdinal(a, b);
            }
            else if (an) c = -1;      // numeric identifiers sort before alphanumeric ones
            else if (bn) c = 1;
            else c = string.CompareOrdinal(a, b);
            if (c != 0) return Math.Sign(c);
        }
        return PreRelease.Count.CompareTo(other.PreRelease.Count);
    }

    static bool IsDigits(string s) { foreach (var c in s) if (c is < '0' or > '9') return false; return true; }

    public bool Equals(SemVersion? other) => other is not null && CompareTo(other) == 0;
    public override bool Equals(object? obj) => obj is SemVersion v && Equals(v);
    public override int GetHashCode() => HashCode.Combine(Major, Minor, Patch, string.Join('.', PreRelease));
    public static bool operator >(SemVersion a, SemVersion b) => a.CompareTo(b) > 0;
    public static bool operator <(SemVersion a, SemVersion b) => a.CompareTo(b) < 0;
    public static bool operator >=(SemVersion a, SemVersion b) => a.CompareTo(b) >= 0;
    public static bool operator <=(SemVersion a, SemVersion b) => a.CompareTo(b) <= 0;

    public override string ToString()
    {
        var s = $"{Major}.{Minor}.{Patch}";
        if (IsPreRelease) s += "-" + string.Join('.', PreRelease);
        if (Build.Length > 0) s += "+" + Build;
        return s;
    }
}
