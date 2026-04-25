using PickToLightApi.Models;
using System.Collections.Concurrent;

namespace PickToLightApi.Services;

/// <summary>
/// Thread-safe in-memory cache for latest PLC state.
/// Updated every 500ms by PlcPollingService.
/// Read by controllers without hitting the PLC on every HTTP request.
/// </summary>
public class PlcStateCache
{
    private readonly ConcurrentDictionary<int, StationStatus> _stations = new();
    private bool   _plcOnline;
    private DateTime _lastUpdate = DateTime.MinValue;

    public bool     PlcOnline  => _plcOnline;
    public DateTime LastUpdate => _lastUpdate;

    public void UpdateStation(StationStatus status)
    {
        _stations[status.StationNo] = status;
        _plcOnline  = true;
        _lastUpdate = DateTime.UtcNow;
    }

    public void SetOffline()
    {
        _plcOnline = false;
    }

    public StationStatus? GetStation(int station)
        => _stations.TryGetValue(station, out var s) ? s : null;

    public AllStationsStatus GetAll() => new()
    {
        Stations  = _stations.Values.OrderBy(s => s.StationNo).ToList(),
        ReadAt    = _lastUpdate,
        PlcOnline = _plcOnline
    };

    public bool HasData => _stations.Count > 0;
}