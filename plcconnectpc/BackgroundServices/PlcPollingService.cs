using PickToLightApi.Models;
using PickToLightApi.Services;

namespace PickToLightApi.BackgroundServices;

/// <summary>
/// Polls all 4 stations every 500ms and updates PlcStateCache.
/// Pushes real-time updates via SignalR PlcHub.
/// Auto-reconnects if PLC connection drops.
/// </summary>
public class PlcPollingService : BackgroundService
{
    private readonly PlcService            _plc;
    private readonly PickToLightService    _ptl;
    private readonly PlcStateCache         _cache;
    private readonly IConfiguration        _config;
    private readonly ILogger<PlcPollingService> _logger;

    private const int PollIntervalMs   = 500;
    private const int ReconnectDelayMs = 3000;

    public PlcPollingService(
        PlcService plc,
        PickToLightService ptl,
        PlcStateCache cache,
        IConfiguration config,
        ILogger<PlcPollingService> logger)
    {
        _plc    = plc;
        _ptl    = ptl;
        _cache  = cache;
        _config = config;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        string ip   = _config["Plc:IpAddress"] ?? "192.168.1.100";
        int    port = int.Parse(_config["Plc:Port"] ?? "502");

        _logger.LogInformation("Polling service starting → {IP}:{Port}", ip, port);

        while (!stoppingToken.IsCancellationRequested)
        {
            // ── Connect ──────────────────────────────────────────────────────
            if (!_plc.IsConnected)
            {
                bool ok = await _plc.ConnectAsync(ip, port);
                if (!ok)
                {
                    _cache.SetOffline();
                    _logger.LogWarning("PLC offline — retrying in {Delay}ms", ReconnectDelayMs);
                    await Task.Delay(ReconnectDelayMs, stoppingToken);
                    continue;
                }
            }

            // ── Poll all stations ─────────────────────────────────────────────
            try
            {
                for (int s = 1; s <= 4; s++)
                {
                    if (stoppingToken.IsCancellationRequested) break;

                    var status = await _ptl.ReadStationAsync(s);
                    if (status is not null)
                    {
                        _cache.UpdateStation(status);
                    }
                    else
                    {
                        _logger.LogWarning("Station {S} read returned null", s);
                    }
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Poll cycle error — marking PLC offline");
                _cache.SetOffline();
            }

            await Task.Delay(PollIntervalMs, stoppingToken);
        }

        _logger.LogInformation("Polling service stopped");
    }
}