using Microsoft.AspNetCore.Mvc;
using PickToLightApi.Models;
using PickToLightApi.Services;

namespace PickToLightApi.Controllers;

/// <summary>
/// REST API for the pick-to-light frontend.
///
/// GET  /api/station/all              → all 4 stations status (from cache)
/// GET  /api/station/{id}             → single station status (from cache)
/// GET  /api/station/{id}/live        → single station status (direct PLC read)
/// POST /api/station/light            → light a box LED (DM = 1)
/// POST /api/station/confirm          → confirm box done (DM = 2)
/// POST /api/station/confirm-next     → confirm current box and light next
/// POST /api/station/clear            → clear box to idle (DM = 0)
/// POST /api/station/{id}/reset       → reset entire station (pulse MR500x)
/// POST /api/station/pushbutton       → send PB enter signal (DM80 = 1)
/// GET  /api/station/health           → PLC connection status
/// </summary>
[ApiController]
[Route("api/station")]
[Produces("application/json")]
public class StationController : ControllerBase
{
    private readonly PickToLightService _ptl;
    private readonly PlcStateCache      _cache;
    private readonly ILogger<StationController> _logger;

    public StationController(
        PickToLightService ptl,
        PlcStateCache cache,
        ILogger<StationController> logger)
    {
        _ptl    = ptl;
        _cache  = cache;
        _logger = logger;
    }

    // ─── GET: all stations (from cache, fast) ─────────────────────────────────

    /// <summary>Get latest status of all 4 stations from cache (updated every 500ms).</summary>
    [HttpGet("all")]
    [ProducesResponseType(typeof(ApiResult<AllStationsStatus>), 200)]
    [ProducesResponseType(503)]
    public IActionResult GetAll()
    {
        if (!_cache.HasData)
            return StatusCode(503, ApiResult<string>.Fail("PLC data not yet available"));

        return Ok(ApiResult<AllStationsStatus>.Ok(_cache.GetAll()));
    }

    // ─── GET: single station (from cache) ────────────────────────────────────

    /// <summary>Get latest status of one station from cache.</summary>
    [HttpGet("{id:int}")]
    [ProducesResponseType(typeof(ApiResult<StationStatus>), 200)]
    [ProducesResponseType(400)]
    [ProducesResponseType(503)]
    public IActionResult GetStation(int id)
    {
        if (id < 1 || id > 4)
            return BadRequest(ApiResult<string>.Fail("Station must be 1, 2, 3 or 4"));

        var status = _cache.GetStation(id);
        if (status is null)
            return StatusCode(503, ApiResult<string>.Fail($"Station {id} data not yet available"));

        return Ok(ApiResult<StationStatus>.Ok(status));
    }

    // ─── GET: single station live (direct PLC read) ───────────────────────────

    /// <summary>Read station status directly from PLC (bypasses cache).</summary>
    [HttpGet("{id:int}/live")]
    [ProducesResponseType(typeof(ApiResult<StationStatus>), 200)]
    [ProducesResponseType(502)]
    public async Task<IActionResult> GetStationLive(int id)
    {
        if (id < 1 || id > 4)
            return BadRequest(ApiResult<string>.Fail("Station must be 1–4"));

        var status = await _ptl.ReadStationAsync(id);
        if (status is null)
            return StatusCode(502, ApiResult<string>.Fail("PLC read failed"));

        return Ok(ApiResult<StationStatus>.Ok(status));
    }

    // ─── POST: light a box (DM = 1, LED ON) ──────────────────────────────────

    /// <summary>
    /// Light the LED for a box. Call this when operator clicks Next.
    /// Body: { "station": 2, "box": "A1" }
    /// </summary>
    [HttpPost("light")]
    [ProducesResponseType(typeof(ApiResult<object>), 200)]
    public async Task<IActionResult> LightBox([FromBody] LightBoxRequest req)
    {
        if (!ValidStation(req.Station, out var err)) return BadRequest(err);

        try
        {
            bool ok = await _ptl.LightBoxAsync(req.Station, req.Box);
            if (!ok) return StatusCode(502, ApiResult<string>.Fail("PLC write failed"));

            return Ok(ApiResult<object>.Ok(new
            {
                station = req.Station,
                box     = req.Box.ToUpper(),
                led     = "ON",
                action  = "LightBox"
            }));
        }
        catch (ArgumentException ex)
        {
            return BadRequest(ApiResult<string>.Fail(ex.Message));
        }
    }

    // ─── POST: confirm box done (DM = 2, LED OFF) ─────────────────────────────

    /// <summary>
    /// Mark a box as confirmed/done. LED turns off.
    /// Body: { "station": 2, "box": "A1" }
    /// </summary>
    [HttpPost("confirm")]
    [ProducesResponseType(typeof(ApiResult<object>), 200)]
    public async Task<IActionResult> ConfirmBox([FromBody] LightBoxRequest req)
    {
        if (!ValidStation(req.Station, out var err)) return BadRequest(err);

        try
        {
            bool ok = await _ptl.ConfirmBoxAsync(req.Station, req.Box);
            if (!ok) return StatusCode(502, ApiResult<string>.Fail("PLC write failed"));

            return Ok(ApiResult<object>.Ok(new
            {
                station = req.Station,
                box     = req.Box.ToUpper(),
                led     = "OFF",
                status  = "Done",
                action  = "Confirm"
            }));
        }
        catch (ArgumentException ex)
        {
            return BadRequest(ApiResult<string>.Fail(ex.Message));
        }
    }

    // ─── POST: confirm current box and light next automatically ───────────────

    /// <summary>
    /// Confirm current box and automatically light the next box.
    /// Frontend just calls this on every "Next" button click.
    /// Body: { "station": 2, "box": "A1" }
    /// Returns: which box was lit next (null = all 24 done)
    /// </summary>
    [HttpPost("confirm-next")]
    [ProducesResponseType(typeof(ApiResult<object>), 200)]
    public async Task<IActionResult> ConfirmAndNext([FromBody] LightBoxRequest req)
    {
        if (!ValidStation(req.Station, out var err)) return BadRequest(err);

        try
        {
            var (ok, nextBox) = await _ptl.ConfirmAndNextAsync(req.Station, req.Box);
            if (!ok) return StatusCode(502, ApiResult<string>.Fail("PLC write failed"));

            return Ok(ApiResult<object>.Ok(new
            {
                station    = req.Station,
                confirmed  = req.Box.ToUpper(),
                nextBox    = nextBox,
                allDone    = nextBox is null,
                action     = "ConfirmAndNext"
            }));
        }
        catch (ArgumentException ex)
        {
            return BadRequest(ApiResult<string>.Fail(ex.Message));
        }
    }

    // ─── POST: clear box to idle (DM = 0) ────────────────────────────────────

    /// <summary>Clear a box back to idle (DM = 0, LED off).</summary>
    [HttpPost("clear")]
    [ProducesResponseType(typeof(ApiResult<object>), 200)]
    public async Task<IActionResult> ClearBox([FromBody] LightBoxRequest req)
    {
        if (!ValidStation(req.Station, out var err)) return BadRequest(err);

        try
        {
            bool ok = await _ptl.ClearBoxAsync(req.Station, req.Box);
            if (!ok) return StatusCode(502, ApiResult<string>.Fail("PLC write failed"));

            return Ok(ApiResult<object>.Ok(new
            {
                station = req.Station,
                box     = req.Box.ToUpper(),
                status  = "Idle"
            }));
        }
        catch (ArgumentException ex)
        {
            return BadRequest(ApiResult<string>.Fail(ex.Message));
        }
    }

    // ─── POST: reset station (MR5001–MR5004 pulse) ───────────────────────────

    /// <summary>
    /// Reset all DM registers for a station to 0 (all LEDs off).
    /// Triggers FMOV #0 → DM block via MR5001–MR5004 coil pulse.
    /// </summary>
    [HttpPost("{id:int}/reset")]
    [ProducesResponseType(typeof(ApiResult<object>), 200)]
    public async Task<IActionResult> ResetStation(int id)
    {
        if (id < 1 || id > 4)
            return BadRequest(ApiResult<string>.Fail("Station must be 1–4"));

        bool ok = await _ptl.ResetStationAsync(id);
        if (!ok) return StatusCode(502, ApiResult<string>.Fail("PLC reset failed"));

        return Ok(ApiResult<object>.Ok(new
        {
            station = id,
            action  = "Reset",
            message = $"Station {id} reset — all LEDs off"
        }));
    }

    // ─── POST: pushbutton / enter key ─────────────────────────────────────────

    /// <summary>Simulate PB enter key press (DM80 = 1).</summary>
    [HttpPost("pushbutton")]
    [ProducesResponseType(typeof(ApiResult<object>), 200)]
    public async Task<IActionResult> PushButton()
    {
        bool ok = await _ptl.PushButtonAsync();
        if (!ok) return StatusCode(502, ApiResult<string>.Fail("PLC write failed"));

        return Ok(ApiResult<object>.Ok(new { dm80 = 1, action = "PushButton" }));
    }

    // ─── GET: health / PLC connection status ──────────────────────────────────

    /// <summary>Check if PLC is online and when data was last updated.</summary>
    [HttpGet("health")]
    [ProducesResponseType(200)]
    public IActionResult Health()
    {
        return Ok(new
        {
            plcOnline  = _cache.PlcOnline,
            lastUpdate = _cache.LastUpdate,
            cacheReady = _cache.HasData,
            timestamp  = DateTime.UtcNow
        });
    }

    // ─── Shared validation ────────────────────────────────────────────────────

    private static bool ValidStation(int station, out IActionResult? error)
    {
        error = null;
        if (station >= 1 && station <= 4) return true;
        error = new BadRequestObjectResult(ApiResult<string>.Fail("Station must be 1, 2, 3 or 4"));
        return false;
    }
}