namespace PickToLightApi.Models;

/// <summary>
/// Exact DM register addresses extracted from KV Studio ladder logic.
/// DM value: 0 = Idle, 1 = InProcess (LED ON), 2 = Done (LED OFF)
/// </summary>
public static class PlcRegisterMap
{
    // Box labels A1-A8, B1-B8, C1-C8
    public static readonly string[] Boxes =
    {
        "A1","A2","A3","A4","A5","A6","A7","A8",
        "B1","B2","B3","B4","B5","B6","B7","B8",
        "C1","C2","C3","C4","C5","C6","C7","C8"
    };

    // Station config: BoxDmStart, TrqDmStart, TrqCount, ResetMrCoil
    public static readonly Dictionary<int, StationMap> Stations = new()
    {
        {
            1, new StationMap
            {
                StationNo   = 1,
                BoxDmStart  = 1,    // DM1–DM24   → LED A1–C8
                TrqDmStart  = 59,   // DM59–DM64  → TRQ 1–5 + PB
                TrqCount    = 6,
                ResetMrCoil = 5001  // MR5001 → RESET S1
            }
        },
        {
            2, new StationMap
            {
                StationNo   = 2,
                BoxDmStart  = 201,  // DM201–DM224 → LED A1–C8
                TrqDmStart  = 259,  // DM259–DM264 → TRQ 1–5 + PB
                TrqCount    = 6,
                ResetMrCoil = 5002  // MR5002 → RESET S2
            }
        },
        {
            3, new StationMap
            {
                StationNo   = 3,
                BoxDmStart  = 301,  // DM301–DM324 → LED A1–C8
                TrqDmStart  = 359,  // DM359–DM364 → TRQ 1–5 + PB
                TrqCount    = 6,
                ResetMrCoil = 5003  // MR5003 → RESET S3
            }
        },
        {
            4, new StationMap
            {
                StationNo   = 4,
                BoxDmStart  = 401,  // DM401–DM424 → LED A1–C8
                TrqDmStart  = 459,  // DM459–DM464 → TRQ 1–5 + PB
                TrqCount    = 6,
                ResetMrCoil = 5004  // MR5004 → RESET S4
            }
        }
    };

    // DM80 = shared PB / enter key signal (all stations write here)
    public const ushort DmPushButton = 80;

    // DM values
    public const short Idle      = 0;
    public const short InProcess = 1;   // LED ON
    public const short Done      = 2;   // LED OFF / confirmed
}

public class StationMap
{
    public int    StationNo   { get; init; }
    public ushort BoxDmStart  { get; init; }
    public ushort TrqDmStart  { get; init; }
    public int    TrqCount    { get; init; }
    public ushort ResetMrCoil { get; init; }
}