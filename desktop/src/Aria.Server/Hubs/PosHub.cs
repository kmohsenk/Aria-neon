using Microsoft.AspNetCore.SignalR;

namespace Aria.Server.Hubs;

public sealed class PosHub : Hub
{
    public async Task JoinGroup(string groupName)
    {
        if (groupName is "cashiers" or "waiters" or "kds:all" || groupName.StartsWith("kds:station:", StringComparison.Ordinal))
        {
            await Groups.AddToGroupAsync(Context.ConnectionId, groupName);
        }
    }
}
