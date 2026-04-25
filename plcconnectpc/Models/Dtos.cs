namespace PickToLightApi.Models;

// ─── Box status ───────────────────────────────────────────────────────────────

public record BoxStatus
{
    public string Box       { get; init; } = "";
    public int    DmAddress { get; init; }
    public short  RawValue  { get; init; }
    public string Status    { get; init; } = "Idle";   // Idle | InProcess | Done
    public bool   LedOn     => Status == "InProcess";
}

// ─── Torque status ────────────────────────────────────────────────────────────

public record TorqueStatus
{
    public int    TrqNo     { get; init; }
    public int    DmAddress { get; init; }
    public short  RawValue  { get; init; }
    public bool   Confirmed => RawValue == 1;
}

// ─── Station status ───────────────────────────────────────────────────────────

public record StationStatus
{
    public int                StationNo     { get; init; }
    public string             OverallStatus { get; init; } = "Idle"; // Idle | Running | Complete | Error
    public bool               AllDone       { get; init; }
    public bool               HasError      { get; init; }
    public int                DoneCount     { get; init; }
    public int                TotalBoxes    { get; init; }
    public List<BoxStatus>    Boxes         { get; init; } = new();
    public List<TorqueStatus> Torques       { get; init; } = new();
    public string?            ActiveBox     { get; init; }  // currently lit box
    public DateTime           ReadAt        { get; init; }
}

// ─── All stations snapshot ────────────────────────────────────────────────────

public record AllStationsStatus
{
    public List<StationStatus> Stations { get; init; } = new();
    public DateTime            ReadAt   { get; init; }
    public bool                PlcOnline { get; init; }
}

// ─── Request bodies ───────────────────────────────────────────────────────────

public record LightBoxRequest
{
    public int    Station { get; init; }    // 1–4
    public string Box     { get; init; } = ""; // A1–C8
}

public record WriteRegisterRequest
{
    public int   Station { get; init; }
    public string Box    { get; init; } = "";
    public short Value   { get; init; }     // 0, 1 or 2
}

public record ResetStationRequest
{
    public int Station { get; init; }       // 1–4
}

// ─── Generic API response wrapper ─────────────────────────────────────────────

public record ApiResult<T>
{
    public bool   Success { get; init; }
    public string Message { get; init; } = "";
    public T?     Data    { get; init; }

    public static ApiResult<T> Ok(T data, string msg = "Success")
        => new() { Success = true, Message = msg, Data = data };

    public static ApiResult<T> Fail(string msg)
        => new() { Success = false, Message = msg };
}