using PickToLightApi.Models;

namespace PickToLightApi.Services;

/// <summary>
/// Pick-to-light business logic.
/// Translates box names (A1–C8) and station numbers (1–4)
/// to exact DM register addresses from the Keyence ladder.
/// </summary>
public class PickToLightService
{
    private readonly PlcService _plc;
    private readonly ILogger<PickToLightService> _logger;

    public PickToLightService(PlcService plc, ILogger<PickToLightService> logger)
    {
        _plc    = plc;
        _logger = logger;
    }

    // ─── Helpers ─────────────────────────────────────────────────────────────

    private static int BoxIndex(string box)
    {
        int idx = Array.IndexOf(PlcRegisterMap.Boxes, box.ToUpper());
        if (idx < 0) throw new ArgumentException($"Invalid box '{box}'. Valid: A1–A8, B1–B8, C1–C8");
        return idx;
    }

    private static ushort BoxDmAddress(int station, string box)
    {
        var map = PlcRegisterMap.Stations[station];
        return (ushort)(map.BoxDmStart + BoxIndex(box));
    }

    private static string DmValueToStatus(short v) => v switch
    {
        PlcRegisterMap.InProcess => "InProcess",
        PlcRegisterMap.Done      => "Done",
        _                        => "Idle"
    };

    // ─── LED ON: write DM = 1 ────────────────────────────────────────────────

    /// <summary>Light the LED for a specific box. Called when operator clicks Next.</summary>
    public async Task<bool> LightBoxAsync(int station, string box)
    {
        ValidateStation(station);
        ushort addr = BoxDmAddress(station, box);
        _logger.LogInformation("S{Station} LED ON → {Box} (DM{Addr})", station, box, addr);
        return await _plc.WriteDMAsync(addr, PlcRegisterMap.InProcess);
    }

    /// <summary>Confirm a box done. LED turns off (DM = 2).</summary>
    public async Task<bool> ConfirmBoxAsync(int station, string box)
    {
        ValidateStation(station);
        ushort addr = BoxDmAddress(station, box);
        _logger.LogInformation("S{Station} Confirmed → {Box} (DM{Addr})", station, box, addr);
        return await _plc.WriteDMAsync(addr, PlcRegisterMap.Done);
    }

    /// <summary>Confirm current box and immediately light the next box.</summary>
    public async Task<(bool Success, string? NextBox)> ConfirmAndNextAsync(int station, string box)
    {
        ValidateStation(station);
        bool ok = await ConfirmBoxAsync(station, box);

        int current = BoxIndex(box);
        if (current < PlcRegisterMap.Boxes.Length - 1)
        {
            string nextBox = PlcRegisterMap.Boxes[current + 1];
            bool lit = await LightBoxAsync(station, nextBox);
            return (ok && lit, nextBox);
        }

        return (ok, null); // all 24 boxes done
    }

    /// <summary>Clear a box back to idle (DM = 0).</summary>
    public async Task<bool> ClearBoxAsync(int station, string box)
    {
        ValidateStation(station);
        ushort addr = BoxDmAddress(station, box);
        return await _plc.WriteDMAsync(addr, PlcRegisterMap.Idle);
    }

    // ─── Reset station (MR5001–MR5004 pulse) ─────────────────────────────────

    /// <summary>
    /// Reset all DM registers for a station.
    /// Triggers FMOV #0 → DM(start) #24 in the RESET ladder rung.
    /// MR5001=S1, MR5002=S2, MR5003=S3, MR5004=S4.
    /// </summary>
    public async Task<bool> ResetStationAsync(int station)
    {
        ValidateStation(station);
        ushort mrAddr = PlcRegisterMap.Stations[station].ResetMrCoil;
        _logger.LogInformation("RESET S{Station} → Pulse MR{Addr}", station, mrAddr);
        return await _plc.PulseCoilAsync(mrAddr, durationMs: 150);
    }

    // ─── PushButton / Enter key (DM80 = 1) ───────────────────────────────────

    public async Task<bool> PushButtonAsync()
        => await _plc.WriteDMAsync(PlcRegisterMap.DmPushButton, 1);

    // ─── Read station status ──────────────────────────────────────────────────

    public async Task<StationStatus?> ReadStationAsync(int station)
    {
        ValidateStation(station);
        var map = PlcRegisterMap.Stations[station];

        // Read 24 box DM registers in one Modbus request
        var boxData = await _plc.ReadDMAsync(map.BoxDmStart, 24);
        if (boxData is null) return null;

        // Read torque DM registers (TRQ1–TRQ5 + PB) in one request
        var trqData = await _plc.ReadDMAsync(map.TrqDmStart, (ushort)map.TrqCount);
        if (trqData is null) return null;

        var boxes = PlcRegisterMap.Boxes.Select((box, i) => new BoxStatus
        {
            Box       = box,
            DmAddress = map.BoxDmStart + i,
            RawValue  = boxData[i],
            Status    = DmValueToStatus(boxData[i])
        }).ToList();

        var torques = Enumerable.Range(1, 5).Select(t => new TorqueStatus
        {
            TrqNo     = t,
            DmAddress = map.TrqDmStart + t - 1,
            RawValue  = trqData[t - 1]
        }).ToList();

        int doneCount = boxes.Count(b => b.RawValue == PlcRegisterMap.Done);
        bool allDone  = doneCount == 24;
        bool hasError = false; // extend with your error logic if needed
        string? activeBox = boxes.FirstOrDefault(b => b.Status == "InProcess")?.Box;

        string overall = allDone   ? "Complete"
                       : hasError  ? "Error"
                       : activeBox != null ? "Running"
                       : "Idle";

        return new StationStatus
        {
            StationNo     = station,
            OverallStatus = overall,
            AllDone       = allDone,
            HasError      = hasError,
            DoneCount     = doneCount,
            TotalBoxes    = 24,
            Boxes         = boxes,
            Torques       = torques,
            ActiveBox     = activeBox,
            ReadAt        = DateTime.UtcNow
        };
    }

    // ─── Read all 4 stations ──────────────────────────────────────────────────

    public async Task<AllStationsStatus> ReadAllStationsAsync()
    {
        var tasks = PlcRegisterMap.Stations.Keys
                        .Select(s => ReadStationAsync(s))
                        .ToArray();

        var results = await Task.WhenAll(tasks);
        bool online  = results.Any(r => r is not null);

        return new AllStationsStatus
        {
            Stations  = results.OfType<StationStatus>().ToList(),
            ReadAt    = DateTime.UtcNow,
            PlcOnline = online
        };
    }

    // ─── Validation ───────────────────────────────────────────────────────────

    private static void ValidateStation(int station)
    {
        if (!PlcRegisterMap.Stations.ContainsKey(station))
            throw new ArgumentOutOfRangeException(nameof(station), "Station must be 1, 2, 3 or 4");
    }
}