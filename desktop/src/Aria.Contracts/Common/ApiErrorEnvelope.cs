namespace Aria.Contracts.Common;

public sealed record ApiErrorEnvelope(
    string Code,
    string Message,
    object? Details = null);

public sealed record PagedResult<T>(
    IReadOnlyList<T> Items,
    int TotalCount,
    int Page,
    int PageSize);
