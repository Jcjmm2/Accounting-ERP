namespace Tyted.FiscalAgent.Services;

/// <summary>Abstracción de transporte serie para desacoplar hardware real (COMx) y pruebas.</summary>
public interface ITfhkaSerialTransport : IDisposable
{
    bool IsOpen { get; }
    void Open();
    void Close();
    void DiscardInBuffer();
    void Write(byte[] buffer, int offset, int count);
    int ReadByte(int timeoutMs);
}
