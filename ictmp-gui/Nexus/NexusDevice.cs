using System;
using System.Linq;
using HidSharp;

namespace IcTmp.Gui.Nexus;

/// <summary>
/// Minimal user-mode driver for the Corsair iCUE Nexus — a 640x48 BGRX HID touch strip
/// (VID 0x1B1C / PID 0x1B8E). No kernel driver or handshake needed: open the HID interface,
/// set brightness, then stream frames. Clean-room from the MIT projects nexus-open + linexus.
/// </summary>
internal sealed class NexusDevice : IDisposable
{
    public const int Width = 640, Height = 48;
    public const int FrameBytes = Width * Height * 4; // 122,880

    private readonly HidStream _stream;
    private readonly int _featLen;
    private readonly byte[] _out = new byte[1024];
    private readonly byte[] _in = new byte[512];

    private NexusDevice(HidStream stream, int featLen) { _stream = stream; _featLen = featLen; }

    /// <summary>Find and open the Nexus display interface. Returns null with a reason in
    /// <paramref name="message"/> (most often: iCUE is still holding the device).</summary>
    public static NexusDevice? Open(out string message)
    {
        HidDevice? dev;
        try
        {
            dev = DeviceList.Local.GetHidDevices(0x1B1C, 0x1B8E).FirstOrDefault(d =>
            {
                try { return d.GetMaxOutputReportLength() == 1024 && d.GetMaxInputReportLength() == 512; }
                catch { return false; }
            });
        }
        catch (Exception ex) { message = "HID enumeration failed: " + ex.Message; return null; }

        if (dev == null) { message = "No iCUE Nexus found."; return null; }

        HidStream? stream;
        try
        {
            if (!dev.TryOpen(out stream)) { message = "Nexus found but busy — is iCUE still running?"; return null; }
        }
        catch (Exception ex) { message = "Nexus open failed: " + ex.Message; return null; }

        int fl; try { fl = dev.GetMaxFeatureReportLength(); } catch { fl = 32; }
        if (fl < 4) fl = 32;
        stream.ReadTimeout = 2;    // tiny: the loop drains all queued touch reports, then renders once
        message = "Nexus connected.";
        return new NexusDevice(stream, fl);
    }

    public void SetBrightness(int pct) => Feature(0x01, (byte)Math.Clamp(pct, 0, 100));
    public void Blank() => Feature(0x04);
    /// <summary>Hand the panel back to Corsair's built-in idle animation so it isn't left frozen.</summary>
    public void PlayIdleAnimation() { var f = Feat(); f[1] = 0x0D; f[2] = 0x01; f[3] = 0x01; TrySetFeature(f); }

    private void Feature(byte cmd, byte? arg = null) { var f = Feat(); f[1] = cmd; if (arg is byte a) f[2] = a; TrySetFeature(f); }
    private byte[] Feat() { var f = new byte[_featLen]; f[0] = 0x03; return f; }
    private void TrySetFeature(byte[] f) { try { _stream.SetFeature(f); } catch { /* best effort */ } }

    /// <summary>Push one full 640x48 BGRX frame (122,880 bytes) as 121 HID output reports.</summary>
    public void PushFrame(byte[] bgra)
    {
        if (bgra.Length < FrameBytes) throw new ArgumentException($"frame must be {FrameBytes} bytes");
        int offset = 0;
        for (int block = 0; block <= 120; block++)
        {
            int len = block < 120 ? 1016 : 960;       // 120*1016 + 960 == 122,880
            Array.Clear(_out, 0, _out.Length);
            _out[0] = 0x02;                            // output report id
            _out[1] = 0x05;                            // image command
            _out[2] = 0x40;
            _out[3] = (byte)(block == 120 ? 0x01 : 0x00); // last-block flag
            _out[4] = (byte)(block & 0xFF);            // block index, little-endian
            _out[5] = (byte)(block >> 8);
            _out[6] = (byte)(len & 0xFF);              // payload length, little-endian
            _out[7] = (byte)(len >> 8);
            Buffer.BlockCopy(bgra, offset, _out, 8, len);
            offset += len;
            _stream.Write(_out, 0, _out.Length);
        }
    }

    /// <summary>Read one touch report (honours ReadTimeout). X is 0..639; there is no Y axis.
    /// A lift-off reports contact=false (and X=0), so callers should remember the last X.</summary>
    public bool TryReadTouch(out bool contact, out int x)
    {
        contact = false; x = 0;
        int n;
        try { n = _stream.Read(_in, 0, _in.Length); }
        catch (TimeoutException) { return false; }
        catch { return false; }
        if (n >= 8 && _in[0] == 0x01) { contact = _in[5] != 0; x = _in[6] | (_in[7] << 8); return true; }
        return false;
    }

    public void Dispose()
    {
        try { SetBrightness(100); PlayIdleAnimation(); } catch { /* ignore */ }
        try { _stream.Dispose(); } catch { /* ignore */ }
    }
}
