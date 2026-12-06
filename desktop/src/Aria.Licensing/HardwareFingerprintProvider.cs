using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace Aria.Licensing;

/// <summary>
/// Strict 5-factor hardware fingerprint bound to motherboard, BIOS, CPU, OS disk, and Windows MachineGuid.
/// </summary>
public sealed record HardwareComponents(
    string MotherboardHash,
    string BiosHash,
    string CpuHash,
    string DiskHash,
    string MachineGuidHash)
{
    public IReadOnlyList<string> AsList() => [MotherboardHash, BiosHash, CpuHash, DiskHash, MachineGuidHash];
}

public interface IHardwareFingerprintProvider
{
    HardwareComponents GetComponents();
    string GetFormattedFingerprint();
    string GetOfflineRequestCode();
}

public sealed class HardwareFingerprintProvider : IHardwareFingerprintProvider
{
    private const string Salt = "ARIA-STRICT-HW-FP-V2:";
    private const string CrockfordAlphabet = "0123456789ABCDEFGHJKMNPQRSTVWXYZ";

    public HardwareComponents GetComponents()
    {
        if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
        {
            var mb = QueryWmiWindows("Win32_ComputerSystemProduct", "UUID") ?? Environment.MachineName;
            var bios = QueryWmiWindows("Win32_BIOS", "SerialNumber") ?? Environment.MachineName;
            var cpu = QueryWmiWindows("Win32_Processor", "ProcessorId") ?? Environment.ProcessorCount.ToString();
            var disk = QueryWmiWindows("Win32_DiskDrive", "SerialNumber") ?? Environment.OSVersion.VersionString;
            var guid = ReadWindowsMachineGuid() ?? Environment.MachineName;
            return new HardwareComponents(
                HashComponent("MB", mb),
                HashComponent("BIOS", bios),
                HashComponent("CPU", cpu),
                HashComponent("DSK", disk),
                HashComponent("GUID", guid));
        }

        // Deterministic fallback for non-Windows dev/CI environments
        var host = Environment.MachineName;
        var os = Environment.OSVersion.Platform.ToString();
        var user = Environment.UserName;
        return new HardwareComponents(
            HashComponent("MB", host),
            HashComponent("BIOS", $"{host}-BIOS"),
            HashComponent("CPU", os),
            HashComponent("DSK", user),
            HashComponent("GUID", $"{host}-{user}"));
    }

    public string GetFormattedFingerprint()
    {
        var c = GetComponents();
        var joined = string.Join("|", c.AsList());
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(joined));
        var encoded = EncodeCrockfordBase32(bytes.AsSpan(0, 15));
        return string.Join("-", Enumerable.Range(0, 6).Select(i => encoded.Substring(i * 4, 4)));
    }

    public string GetOfflineRequestCode()
    {
        var c = GetComponents();
        var raw = Encoding.UTF8.GetBytes(string.Join(":", c.AsList()));
        return Base64UrlEncode(raw);
    }

    /// <summary>
    /// Strict anti-copy verification: ALL hardware components in the license MUST match the current machine.
    /// Zero tolerance for copying the software or database to another PC or cloned VM.
    /// </summary>
    public static bool MatchesHardwareStrict(IReadOnlyList<string> licensedHashes, HardwareComponents current)
    {
        var currentList = current.AsList();
        if (licensedHashes.Count != currentList.Count)
            return false;

        for (var i = 0; i < currentList.Count; i++)
        {
            if (!string.Equals(licensedHashes[i], currentList[i], StringComparison.OrdinalIgnoreCase))
                return false;
        }

        return true;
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
        catch { }

        return null;
    }

    private static string? ReadWindowsMachineGuid()
    {
        try
        {
#pragma warning disable CA1416
            using var key = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Cryptography");
            return key?.GetValue("MachineGuid")?.ToString()?.Trim();
#pragma warning restore CA1416
        }
        catch
        {
            return null;
        }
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
