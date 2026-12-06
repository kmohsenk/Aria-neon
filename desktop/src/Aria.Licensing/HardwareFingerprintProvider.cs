using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace Aria.Licensing;

public sealed record HardwareComponents(
    string MotherboardHash,
    string CpuHash,
    string DiskHash)
{
    public IReadOnlyList<string> AsList() => [MotherboardHash, CpuHash, DiskHash];
}

public interface IHardwareFingerprintProvider
{
    HardwareComponents GetComponents();
    string GetFormattedFingerprint();
    string GetOfflineRequestCode();
}

public sealed class HardwareFingerprintProvider : IHardwareFingerprintProvider
{
    private const string Salt = "ARIA-HW-FP-V1:";
    private const string CrockfordAlphabet = "0123456789ABCDEFGHJKMNPQRSTVWXYZ";

    public HardwareComponents GetComponents()
    {
        if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
        {
            var mb = QueryWmiWindows("Win32_ComputerSystemProduct", "UUID") ?? Environment.MachineName;
            var cpu = QueryWmiWindows("Win32_Processor", "ProcessorId") ?? Environment.ProcessorCount.ToString();
            var disk = QueryWmiWindows("Win32_DiskDrive", "SerialNumber") ?? Environment.OSVersion.VersionString;
            return new HardwareComponents(HashComponent("MB", mb), HashComponent("CPU", cpu), HashComponent("DSK", disk));
        }

        // Deterministic fallback for non-Windows dev/CI environments
        var host = Environment.MachineName;
        var os = Environment.OSVersion.Platform.ToString();
        var user = Environment.UserName;
        return new HardwareComponents(HashComponent("MB", host), HashComponent("CPU", os), HashComponent("DSK", user));
    }

    public string GetFormattedFingerprint()
    {
        var c = GetComponents();
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes($"{c.MotherboardHash}|{c.CpuHash}|{c.DiskHash}"));
        var encoded = EncodeCrockfordBase32(bytes.AsSpan(0, 15)); // 24 chars
        return string.Join("-", Enumerable.Range(0, 6).Select(i => encoded.Substring(i * 4, 4)));
    }

    public string GetOfflineRequestCode()
    {
        var c = GetComponents();
        var json = $"{c.MotherboardHash[..12]}:{c.CpuHash[..12]}:{c.DiskHash[..12]}";
        var raw = Encoding.UTF8.GetBytes(json);
        return Base64UrlEncode(raw);
    }

    public static bool MatchesHardware(IReadOnlyList<string> licensedHashes, HardwareComponents current)
    {
        if (licensedHashes.Count == 0)
            return false;

        var currentSet = current.AsList().ToHashSet(StringComparer.OrdinalIgnoreCase);
        var matches = licensedHashes.Count(h => currentSet.Contains(h));
        return matches >= Math.Min(2, licensedHashes.Count);
    }

    public static string HashComponent(string prefix, string rawValue)
    {
        var normalized = (rawValue ?? string.Empty).Trim().ToUpperInvariant();
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes($"{Salt}{prefix}:{normalized}"));
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    private static string? QueryWmiWindows(string wmiClass, string propertyName)
    {
        try
        {
#pragma warning disable CA1416
            using var searcher = new System.Management.ManagementObjectSearcher($"SELECT {propertyName} FROM {wmiClass}");
            foreach (var obj in searcher.Get())
            {
                var val = obj[propertyName]?.ToString()?.Trim();
                if (!string.IsNullOrWhiteSpace(val))
                    return val;
            }
#pragma warning restore CA1416
        }
        catch
        {
            // Fallback handled by caller
        }

        return null;
    }

    private static string EncodeCrockfordBase32(ReadOnlySpan<byte> data)
    {
        var sb = new StringBuilder();
        var buffer = 0;
        var bitsLeft = 0;
        foreach (var b in data)
        {
            buffer = (buffer << 8) | b;
            bitsLeft += 8;
            while (bitsLeft >= 5)
            {
                sb.Append(CrockfordAlphabet[(buffer >> (bitsLeft - 5)) & 31]);
                bitsLeft -= 5;
            }
        }
        if (bitsLeft > 0)
            sb.Append(CrockfordAlphabet[(buffer << (5 - bitsLeft)) & 31]);
        return sb.ToString();
    }

    internal static string Base64UrlEncode(byte[] bytes) =>
        Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    internal static byte[] Base64UrlDecode(string input)
    {
        var s = input.Replace('-', '+').Replace('_', '/');
        switch (s.Length % 4)
        {
            case 2: s += "=="; break;
            case 3: s += "="; break;
        }
        return Convert.FromBase64String(s);
    }
}
