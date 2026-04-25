using System.Net.Sockets;
using System.Text;

namespace PickToLightApi.Services;

/// <summary>
/// Keyence KV PLC communication via MC Protocol (KV STUDIO Upper Link)
/// Port: 8501 (default Keyence MC Protocol port)
/// Protocol: ASCII text-based request/response over TCP
///
/// MC Protocol frame format (Keyence KV):
///   Request:  CR  (command string ending with CR = 0x0D)
///   Response: data + CR
///
/// Read DM: "RDS DM{addr} {count}\r"  → returns space-separated decimal values
/// Write DM: "WRS DM{addr} {count} {val1} {val2}...\r"
/// Write bit: "ST MR{addr}\r" (set ON) / "RS MR{addr}\r" (reset OFF)
/// </summary>
public class PlcService : IDisposable
{
    private TcpClient?      _tcp;
    private NetworkStream?  _stream;
    private readonly SemaphoreSlim          _lock   = new(1, 1);
    private readonly ILogger<PlcService>    _logger;

    private string _ip   = "";
    private int    _port = 8501;

    public bool IsConnected => _tcp?.Connected ?? false;

    public PlcService(ILogger<PlcService> logger)
    {
        _logger = logger;
    }

    // ─── Connection ──────────────────────────────────────────────────────────

    public async Task<bool> ConnectAsync(string ipAddress, int port = 8501)
    {
        _ip   = ipAddress;
        _port = port;

        try
        {
            _tcp    = new TcpClient();
            _tcp.ReceiveTimeout = 3000;
            _tcp.SendTimeout    = 3000;
            await _tcp.ConnectAsync(ipAddress, port);
            _stream = _tcp.GetStream();
            _logger.LogInformation("PLC connected: {IP}:{Port}", ipAddress, port);
            return true;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "PLC connection failed: {IP}:{Port}", ipAddress, port);
            CleanupConnection();
            return false;
        }
    }

    private void CleanupConnection()
    {
        try { _stream?.Dispose(); } catch { }
        try { _tcp?.Dispose();    } catch { }
        _stream = null;
        _tcp    = null;
    }

    // ─── Send command and receive response ───────────────────────────────────

    private async Task<string?> SendCommandAsync(string command)
    {
        if (_stream is null || _tcp is null || !_tcp.Connected)
            return null;

        try
        {
            // Send: command + CR
            byte[] request = Encoding.ASCII.GetBytes(command + "\r");
            await _stream.WriteAsync(request);
            await _stream.FlushAsync();

            // Receive until CR
            var buffer = new byte[4096];
            var response = new StringBuilder();
            int totalRead = 0;

            while (true)
            {
                int bytesRead = await _stream.ReadAsync(buffer, 0, buffer.Length);
                if (bytesRead == 0) break;

                string chunk = Encoding.ASCII.GetString(buffer, 0, bytesRead);
                response.Append(chunk);
                totalRead += bytesRead;

                // CR marks end of response
                if (chunk.Contains('\r') || chunk.Contains('\n'))
                    break;

                if (totalRead > 4000) break; // safety limit
            }

            string result = response.ToString().Trim('\r', '\n', ' ');
            _logger.LogDebug("CMD: [{Cmd}] → [{Resp}]", command.Trim(), result);
            return result;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Command failed: {Cmd}", command.Trim());
            CleanupConnection();
            return null;
        }
    }

    // ─── Read DM registers ───────────────────────────────────────────────────

    /// <summary>
    /// Read multiple DM word registers.
    /// MC Protocol command: "RDS DM{startAddress} {count}"
    /// Response: space-separated decimal values e.g. "0 1 2 0 ..."
    /// </summary>
    public async Task<short[]?> ReadDMAsync(ushort startAddress, ushort count)
    {
        await _lock.WaitAsync();
        try
        {
            string cmd      = $"RDS DM{startAddress} {count}";
            string? response = await SendCommandAsync(cmd);

            if (response is null || response.StartsWith("!"))
            {
                _logger.LogWarning("Read DM{Addr}[{Count}] failed. Response: {R}", startAddress, count, response);
                return null;
            }

            // Parse space-separated decimal values
            string[] parts  = response.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            short[]  values = new short[count];

            for (int i = 0; i < count && i < parts.Length; i++)
            {
                if (short.TryParse(parts[i], out short val))
                    values[i] = val;
            }

            return values;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "ReadDM exception DM{Addr}", startAddress);
            return null;
        }
        finally
        {
            _lock.Release();
        }
    }

    // ─── Write single DM register ────────────────────────────────────────────

    /// <summary>
    /// Write a single DM word register.
    /// MC Protocol command: "WRS DM{address} 1 {value}"
    /// Response: "OK" on success, "!..." on error
    /// </summary>
    public async Task<bool> WriteDMAsync(ushort address, short value)
    {
        await _lock.WaitAsync();
        try
        {
            string cmd      = $"WRS DM{address} 1 {value}";
            string? response = await SendCommandAsync(cmd);

            bool ok = response is not null && !response.StartsWith("!");
            if (!ok)
                _logger.LogWarning("Write DM{Addr}={Val} failed. Response: {R}", address, value, response);
            else
                _logger.LogDebug("Write DM{Addr} = {Value} OK", address, value);

            return ok;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "WriteDM exception DM{Addr}", address);
            return false;
        }
        finally
        {
            _lock.Release();
        }
    }

    // ─── Set MR relay bit ON ─────────────────────────────────────────────────

    /// <summary>
    /// Set an MR relay coil ON.
    /// MC Protocol command: "ST MR{address}"
    /// Used for MR5001–MR5004 RESET triggers.
    /// </summary>
    public async Task<bool> SetCoilAsync(ushort address)
    {
        await _lock.WaitAsync();
        try
        {
            string cmd      = $"ST MR{address}";
            string? response = await SendCommandAsync(cmd);
            bool ok = response is not null && !response.StartsWith("!");
            _logger.LogDebug("SET MR{Addr} → {R}", address, response);
            return ok;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "SetCoil MR{Addr} failed", address);
            return false;
        }
        finally
        {
            _lock.Release();
        }
    }

    // ─── Reset MR relay bit OFF ───────────────────────────────────────────────

    /// <summary>
    /// Reset an MR relay coil OFF.
    /// MC Protocol command: "RS MR{address}"
    /// </summary>
    public async Task<bool> ResetCoilAsync(ushort address)
    {
        await _lock.WaitAsync();
        try
        {
            string cmd      = $"RS MR{address}";
            string? response = await SendCommandAsync(cmd);
            bool ok = response is not null && !response.StartsWith("!");
            _logger.LogDebug("RESET MR{Addr} → {R}", address, response);
            return ok;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "ResetCoil MR{Addr} failed", address);
            return false;
        }
        finally
        {
            _lock.Release();
        }
    }

    // ─── Pulse MR coil ON → OFF (RESET station trigger) ──────────────────────

    public async Task<bool> PulseCoilAsync(ushort address, int durationMs = 150)
    {
        bool on  = await SetCoilAsync(address);
        await Task.Delay(durationMs);
        bool off = await ResetCoilAsync(address);
        return on && off;
    }

    // ─── Write coil (alias keeping old interface compatible) ─────────────────

    public async Task<bool> WriteCoilAsync(ushort address, bool value)
        => value ? await SetCoilAsync(address) : await ResetCoilAsync(address);

    public void Dispose()
    {
        _lock.Dispose();
        CleanupConnection();
    }
}