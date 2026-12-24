using System.IO.Ports;
using Tyted.FiscalAgent.Models;

namespace Tyted.FiscalAgent.Services;

/// <summary>Implementación nativa sobre System.IO.Ports.SerialPort para FISCAT HKA80 Ve2.05.</summary>
public sealed class SerialPortTransport : ITfhkaSerialTransport
{
    private readonly SerialPort _port;

    public SerialPortTransport(FiscalPrinterOptions options)
    {
        _port = new SerialPort(options.PuertoCom, options.BaudRate, Parity.Even, 8, StopBits.One)
        {
            ReadTimeout = options.ComandoTimeoutMs,
            WriteTimeout = options.ComandoTimeoutMs,
            Handshake = Handshake.None,
            DtrEnable = true,
            RtsEnable = true
        };
    }

    public bool IsOpen => _port.IsOpen;

    public void Open()
    {
        if (!_port.IsOpen)
            _port.Open();
    }

    public void Close()
    {
        if (_port.IsOpen)
            _port.Close();
    }

    public void DiscardInBuffer() => _port.DiscardInBuffer();

    public void Write(byte[] buffer, int offset, int count) => _port.Write(buffer, offset, count);

    public int ReadByte(int timeoutMs)
    {
        _port.ReadTimeout = timeoutMs;
        return _port.ReadByte();
    }

    public void Dispose()
    {
        if (_port.IsOpen)
        {
            try { _port.Close(); } catch { /* ignore */ }
        }
        _port.Dispose();
    }
}
