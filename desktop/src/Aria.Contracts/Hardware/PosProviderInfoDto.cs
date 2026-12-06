namespace Aria.Contracts.Hardware;

public sealed record PosProviderInfoDto(
    string ProviderCode,
    string NameFa,
    string BankNameFa,
    string RelativeFolder,
    string PrimaryDll,
    IReadOnlyList<string> SupportedConnections,
    int DefaultPort,
    bool IsDriverInstalled);
