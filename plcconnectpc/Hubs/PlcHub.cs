using Microsoft.AspNetCore.SignalR;
using PickToLightApi.Models;

namespace PickToLightApi.Hubs;

/// <summary>
/// SignalR hub — frontend connects here for real-time PLC state updates.
/// Client JS: const conn = new signalR.HubConnectionBuilder().withUrl("/plchub").build();
///            conn.on("StationUpdated", (status) => { ... });
///            conn.on("AllStations",    (all)    => { ... });
/// </summary>
public class PlcHub : Hub
{
    // Called by server to push a single station update
    public static Task SendStationUpdate(IHubContext<PlcHub> hub, StationStatus status)
        => hub.Clients.All.SendAsync("StationUpdated", status);

    // Called by server to push all stations
    public static Task SendAllStations(IHubContext<PlcHub> hub, AllStationsStatus all)
        => hub.Clients.All.SendAsync("AllStations", all);

    // Client can call this to request a full refresh
    public async Task RequestRefresh()
        => await Clients.Caller.SendAsync("RefreshRequested");
}