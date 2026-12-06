using System.Collections.Concurrent;
using System.Net.Sockets;
using System.Reflection;
using Aria.Application.Abstractions;
using Aria.Contracts.Hardware;

namespace Aria.Infrastructure.Hardware.PosDrivers;

public sealed record PosProviderDefinition(
    string ProviderCode,
    string NameFa,
    string BankNameFa,
    string RelativeFolder,
    string PrimaryDll,
    IReadOnlyList<string> SupportedConnections,
    int DefaultPort);

public sealed class PosDriverOptions
{
    public string? DriversRootPath { get; set; }
}

public sealed class PosDriverCatalog
{
    public static readonly IReadOnlyList<PosProviderDefinition> AllProviders =
    [
        new("NOVIN_PARDAKHT", "پرداخت نوین آرین", "بانک اقتصاد نوین", "EghtesadNovin/NovinPardakht", "pna.pcpos.dll", ["LAN", "COM"], 1362),
        new("MASKAN", "کارتخوان بانک مسکن", "بانک مسکن", "Maskan/Maskan", "PC DLL.dll", ["LAN"], 10000),
        new("ASAN_PARDAKHT", "آسان پرداخت (آپ)", "بانک ملت", "Mellat/AsanPardakht", "PosInterface.dll", ["LAN", "COM"], 1362),
        new("BEHPARDAKHT", "به‌پرداخت ملت", "بانک ملت", "Mellat/BehPardakht", "POS_PC.dll", ["LAN", "COM"], 1024),
        new("BEHPARDAKHT_V3", "به‌پرداخت ملت (نسخه ۳)", "بانک ملت", "Mellat/BehPardakhtV3", "POS_PC_v3.dll", ["LAN", "COM"], 1024),
        new("SADAD", "سداد (ملی)", "بانک ملی", "Melli/Sadad", "Sadad.PcPos.Core.dll", ["LAN", "COM"], 8888),
        new("MABNA_CARD", "مبناکارت آریا", "سایر بانک‌ها", "Other/MabnaCard", "VPCPOS.dll", ["LAN", "COM"], 1362),
        new("PARSIAN", "تجارت الکترونیک پارسیان (پک)", "بانک پارسیان", "Parsian/Parsian", "pec.pcpos.dll", ["LAN", "COM"], 1362),
        new("PARSIAN_KALABARG", "پارسیان (کالابرگ)", "بانک پارسیان", "Parsian/ParsianKalabarg", "pec.pcpos.dll", ["LAN", "COM"], 1362),
        new("PASARGAD", "پرداخت الکترونیک پاسارگاد", "بانک پاسارگاد", "Pasargad/Pasargad", "PcPosClassLibrary.dll", ["LAN", "COM"], 1362),
        new("SEPEHR", "پرداخت الکترونیک سپهر", "بانک صادرات", "Saderat/Sepehr", "SepehrPcPos.dll", ["LAN", "COM"], 1362),
        new("SAMAN_KISH", "سامان کیش (سپ)", "بانک سامان", "Saman/SamanKish", "Sep.Pc2Pos.dll", ["LAN", "COM"], 1362),
        new("SAMAN_KISH_NET", "سامان کیش شبکه‌ای (SSP1126)", "بانک سامان", "Saman/SamanKishNetwork", "SSP1126.PcPos.dll", ["LAN"], 1362),
        new("OMID_PAY", "امیدپی (سپه)", "بانک سپه", "Sepah/OmidPay", "OmidPayPcPos.dll", ["LAN", "COM"], 1362),
        new("IRAN_KISH", "ایران کیش", "بانک تجارت", "Tejarat/IranKish", "Kiccc.Ing.PcPos.dll", ["LAN"], 1362)
    ];

    private readonly string _rootPath;
    private readonly ConcurrentDictionary<string, Assembly> _loadedAssemblies = new(StringComparer.OrdinalIgnoreCase);

    public PosDriverCatalog(PosDriverOptions options)
    {
        _rootPath = ResolveRootPath(options.DriversRootPath);
    }

    public string RootPath => _rootPath;

    public IReadOnlyList<PosProviderInfoDto> GetAllProviderInfos() =>
        AllProviders.Select(p =>
        {
            var dllPath = GetPrimaryDllPath(p);
            return new PosProviderInfoDto(
                p.ProviderCode, p.NameFa, p.BankNameFa, p.RelativeFolder, p.PrimaryDll,
                p.SupportedConnections, p.DefaultPort, File.Exists(dllPath));
        }).ToList();

    public string GetPrimaryDllPath(PosProviderDefinition def) =>
        Path.Combine(_rootPath, def.RelativeFolder.Replace('/', Path.DirectorySeparatorChar), def.PrimaryDll);

    public Assembly LoadDriverAssembly(PosProviderDefinition def)
    {
        return _loadedAssemblies.GetOrAdd(def.ProviderCode, _ =>
        {
            var folder = Path.Combine(_rootPath, def.RelativeFolder.Replace('/', Path.DirectorySeparatorChar));
            var shared = Path.Combine(_rootPath, "_Shared");
            var dllPath = Path.Combine(folder, def.PrimaryDll);
            if (!File.Exists(dllPath))
                throw new FileNotFoundException($"فایل درایور کارتخوان «{def.PrimaryDll}» در مسیر «{folder}» یافت نشد.", dllPath);

            var ctx = new PosDriverLoadContext(folder, shared);
            return ctx.LoadFromAssemblyPath(dllPath);
        });
    }

    private static string ResolveRootPath(string? configured)
    {
        if (!string.IsNullOrWhiteSpace(configured) && Directory.Exists(configured))
            return configured;

        // Probe common dev & production locations
        var candidates = new[]
        {
            Path.Combine(AppContext.BaseDirectory, "drivers", "pos"),
            Path.Combine(AppContext.BaseDirectory, "POS Driver"),
            Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "..", "POS Driver")),
            Path.GetFullPath(Path.Combine(Directory.GetCurrentDirectory(), "..", "..", "POS Driver")),
            Path.GetFullPath(Path.Combine(Directory.GetCurrentDirectory(), "POS Driver"))
        };

        return candidates.FirstOrDefault(Directory.Exists) ?? candidates[0];
    }
}

/// <summary>
/// Generic serialized adapter wrapping each Iranian PSP driver DLL inside its isolated AssemblyLoadContext.
/// Ensures one transaction at a time per terminal endpoint (per PSP hardware requirements).
/// </summary>
public sealed class IranianPspTerminalAdapter(
    PosProviderDefinition definition,
    PosDriverCatalog catalog) : IPosTerminalAdapter
{
    private static readonly ConcurrentDictionary<string, SemaphoreSlim> TerminalLocks = new(StringComparer.OrdinalIgnoreCase);

    public string ProviderCode => definition.ProviderCode;

    public async Task<PosTerminalPaymentResponse> SendAmountAsync(
        PosTerminalDto terminal,
        SendPosTerminalPaymentRequest request,
        CancellationToken ct = default)
    {
        if (request.AmountRial <= 0)
            return new PosTerminalPaymentResponse(false, null, null, null, "مبلغ ارسالی به کارتخوان باید بزرگ‌تر از صفر باشد.");

        var gate = TerminalLocks.GetOrAdd($"{terminal.Provider}:{terminal.Endpoint}", _ => new SemaphoreSlim(1, 1));
        if (!await gate.WaitAsync(TimeSpan.FromSeconds(2), ct))
        {
            return new PosTerminalPaymentResponse(false, null, null, null,
                "دستگاه کارتخوان هم‌اکنون در حال انجام تراکنش دیگری است؛ لطفاً چند لحظه صبر کنید.");
        }

        try
        {
            Assembly assembly;
            try
            {
                assembly = catalog.LoadDriverAssembly(definition);
            }
            catch (Exception ex)
            {
                return new PosTerminalPaymentResponse(false, null, null, null,
                    $"خطا در بارگذاری درایور {definition.NameFa} ({definition.PrimaryDll}): {ex.Message}");
            }

            if (!OperatingSystem.IsWindows())
            {
                return new PosTerminalPaymentResponse(false, null, null, null,
                    $"درایور {definition.NameFa} ({assembly.GetName().Name}) بارگذاری شد اما اجرای مستقیم آن روی سیستم‌عامل ویندوز پشتیبانی می‌شود.");
            }

            var (host, port) = ParseEndpoint(terminal.Endpoint, definition.DefaultPort);
            if (terminal.ConnectionType.Equals("LAN", StringComparison.OrdinalIgnoreCase) ||
                terminal.ConnectionType.Equals("TCP", StringComparison.OrdinalIgnoreCase))
            {
                var reachable = await CheckTcpAsync(host, port, ct);
                if (!reachable)
                {
                    return new PosTerminalPaymentResponse(false, null, null, null,
                        $"ارتباط شبکه با کارتخوان {definition.NameFa} در آدرس {host}:{port} برقرار نشد.");
                }
            }

            return await Task.Run(() => InvokeDriverTransaction(assembly, terminal, request, host, port), ct);
        }
        finally
        {
            gate.Release();
        }
    }

    public async Task<bool> PingAsync(PosTerminalDto terminal, CancellationToken ct = default)
    {
        var (host, port) = ParseEndpoint(terminal.Endpoint, definition.DefaultPort);
        return await CheckTcpAsync(host, port, ct);
    }

    private PosTerminalPaymentResponse InvokeDriverTransaction(
        Assembly assembly,
        PosTerminalDto terminal,
        SendPosTerminalPaymentRequest request,
        string host,
        int port)
    {
        // Locate primary PcPos / PosInterface / Payment entry type inside the loaded vendor assembly
        var exported = assembly.GetExportedTypes();
        var entryType = exported.FirstOrDefault(t =>
            t.IsClass && !t.IsAbstract &&
            (t.Name.Contains("PcPos", StringComparison.OrdinalIgnoreCase) ||
             t.Name.Contains("PosInterface", StringComparison.OrdinalIgnoreCase) ||
             t.Name.Contains("PCPOS", StringComparison.OrdinalIgnoreCase) ||
             t.Name.Contains("MainWindow", StringComparison.OrdinalIgnoreCase) ||
             t.Name.Contains("Payment", StringComparison.OrdinalIgnoreCase)));

        if (entryType is null)
        {
            return new PosTerminalPaymentResponse(false, null, null, null,
                $"کلاس ارتباطی در کتابخانه {definition.PrimaryDll} شناسایی نشد.");
        }

        try
        {
            var instance = Activator.CreateInstance(entryType);
            if (instance is null)
                return new PosTerminalPaymentResponse(false, null, null, null, $"امکان ساخت نمونه از {entryType.Name} وجود ندارد.");

            // Apply common LAN/COM configuration properties if present on the vendor class
            SetPropertyIfExists(entryType, instance, ["Ip", "IP", "IpAddress", "Host", "TerminalIp"], host);
            SetPropertyIfExists(entryType, instance, ["Port", "PortNumber", "TcpPort"], port);
            SetPropertyIfExists(entryType, instance, ["ComPort", "SerialPort", "PortName"], terminal.Endpoint);
            SetPropertyIfExists(entryType, instance, ["TerminalId", "TerminalID", "MerchantId"], terminal.TerminalId ?? string.Empty);

            // Find standard Sale / Pay / SendAmount method
            var payMethod = entryType.GetMethods(BindingFlags.Public | BindingFlags.Instance)
                .FirstOrDefault(m =>
                    m.Name.Contains("Sale", StringComparison.OrdinalIgnoreCase) ||
                    m.Name.Contains("Pay", StringComparison.OrdinalIgnoreCase) ||
                    m.Name.Contains("Purchase", StringComparison.OrdinalIgnoreCase) ||
                    m.Name.Contains("Send", StringComparison.OrdinalIgnoreCase));

            if (payMethod is null)
            {
                return new PosTerminalPaymentResponse(false, null, null, null,
                    $"متد ارسال مبلغ در کلاس {entryType.Name} ({definition.PrimaryDll}) یافت نشد.");
            }

            var parameters = payMethod.GetParameters();
            var args = BuildInvocationArgs(parameters, request, host, port, terminal.TerminalId);
            var rawResult = payMethod.Invoke(instance, args);

            return ExtractResult(rawResult);
        }
        catch (TargetInvocationException tie)
        {
            return new PosTerminalPaymentResponse(false, null, null, null,
                $"خطای کارتخوان {definition.NameFa}: {tie.InnerException?.Message ?? tie.Message}");
        }
        catch (Exception ex)
        {
            return new PosTerminalPaymentResponse(false, null, null, null,
                $"خطا در ارتباط با کارتخوان {definition.NameFa}: {ex.Message}");
        }
    }

    private static object?[] BuildInvocationArgs(
        ParameterInfo[] parameters,
        SendPosTerminalPaymentRequest request,
        string host,
        int port,
        string? terminalId)
    {
        var args = new object?[parameters.Length];
        for (var i = 0; i < parameters.Length; i++)
        {
            var p = parameters[i];
            var name = p.Name?.ToLowerInvariant() ?? string.Empty;
            if (name.Contains("amount") || name.Contains("price") || i == 0)
            {
                args[i] = p.ParameterType == typeof(string) ? request.AmountRial.ToString()
                    : p.ParameterType == typeof(long) ? request.AmountRial
                    : p.ParameterType == typeof(int) ? (int)Math.Min(int.MaxValue, request.AmountRial)
                    : Convert.ChangeType(request.AmountRial, p.ParameterType);
            }
            else if (name.Contains("ip") || name.Contains("host"))
                args[i] = host;
            else if (name.Contains("port"))
                args[i] = p.ParameterType == typeof(string) ? port.ToString() : port;
            else if (name.Contains("terminal"))
                args[i] = terminalId ?? string.Empty;
            else if (name.Contains("invoice") || name.Contains("order") || name.Contains("bill"))
                args[i] = request.InvoiceNumber;
            else if (p.HasDefaultValue)
                args[i] = p.DefaultValue;
            else if (p.ParameterType == typeof(string))
                args[i] = string.Empty;
            else if (p.ParameterType.IsValueType)
                args[i] = Activator.CreateInstance(p.ParameterType);
        }
        return args;
    }

    private static PosTerminalPaymentResponse ExtractResult(object? raw)
    {
        if (raw is null)
            return new PosTerminalPaymentResponse(false, null, null, null, "پاسخی از کارتخوان دریافت نشد.");

        var type = raw.GetType();
        var rrn = ReadStringProp(type, raw, ["RRN", "Rrn", "ReferenceNumber", "RefNo", "RefNumber", "SerialNumber"]);
        var trace = ReadStringProp(type, raw, ["TraceNo", "TraceNumber", "Stan", "Serial"]);
        var card = ReadStringProp(type, raw, ["CardNumber", "CardMask", "Pan", "MaskedPan"]);
        var respCode = ReadStringProp(type, raw, ["ResponseCode", "RespCode", "ResultCode", "ReturnCode"]);
        var errMsg = ReadStringProp(type, raw, ["ErrorMessage", "Message", "Description", "Error"]);

        var success = respCode is "00" or "0" or "OK" || (!string.IsNullOrWhiteSpace(rrn) && string.IsNullOrWhiteSpace(errMsg));
        return new PosTerminalPaymentResponse(success, rrn, trace, card, success ? null : (errMsg ?? $"کد خطای پایانه: {respCode}"));
    }

    private static void SetPropertyIfExists(Type type, object instance, string[] names, object value)
    {
        foreach (var n in names)
        {
            var prop = type.GetProperty(n, BindingFlags.Public | BindingFlags.Instance | BindingFlags.IgnoreCase);
            if (prop is null || !prop.CanWrite) continue;
            try
            {
                var converted = prop.PropertyType == value.GetType() ? value : Convert.ChangeType(value, prop.PropertyType);
                prop.SetValue(instance, converted);
                return;
            }
            catch { }
        }
    }

    private static string? ReadStringProp(Type type, object instance, string[] names)
    {
        foreach (var n in names)
        {
            var prop = type.GetProperty(n, BindingFlags.Public | BindingFlags.Instance | BindingFlags.IgnoreCase);
            if (prop is null) continue;
            var val = prop.GetValue(instance)?.ToString();
            if (!string.IsNullOrWhiteSpace(val)) return val;
        }
        return null;
    }

    private static (string Host, int Port) ParseEndpoint(string endpoint, int defaultPort)
    {
        var parts = (endpoint ?? string.Empty).Split(':');
        var host = parts[0].Trim();
        var port = parts.Length > 1 && int.TryParse(parts[1], out var p) ? p : defaultPort;
        return (host, port);
    }

    private static async Task<bool> CheckTcpAsync(string host, int port, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(host)) return false;
        try
        {
            using var client = new TcpClient();
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(TimeSpan.FromSeconds(3));
            await client.ConnectAsync(host, port, cts.Token);
            return client.Connected;
        }
        catch
        {
            return false;
        }
    }
}
