using Microsoft.AspNetCore.Mvc;
using Tyted.FiscalAgent.Models;
using Tyted.FiscalAgent.Services;

namespace Tyted.FiscalAgent.Controllers;

[Route("api/fiscal")]
[ApiController]
public class FiscalController : ControllerBase
{
    private readonly TfhkaSerialClient _client;

    public FiscalController(TfhkaSerialClient client)
    {
        _client = client;
    }

    [HttpGet("estado")]
    public async Task<IActionResult> GetEstado(CancellationToken ct)
        => await EjecutarAsync(() => _client.GetEstadoAsync(ct));

    [HttpGet("subtotal")]
    public async Task<IActionResult> GetSubtotal(CancellationToken ct)
        => await EjecutarAsync(async () => (object)await _client.GetSubtotalAsync(ct));

    [HttpPost("factura")]
    public async Task<IActionResult> EmitirFactura([FromBody] FacturaFiscalRequest request, CancellationToken ct)
        => await EjecutarAsync(() => _client.EmitirFacturaAsync(request, ct));

    [HttpPost("nota-credito")]
    public async Task<IActionResult> EmitirNotaCredito([FromBody] NotaAjusteFiscalRequest request, CancellationToken ct)
        => await EjecutarAsync(() => _client.EmitirNotaCreditoAsync(request, ct));

    [HttpPost("nota-debito")]
    public async Task<IActionResult> EmitirNotaDebito([FromBody] NotaAjusteFiscalRequest request, CancellationToken ct)
        => await EjecutarAsync(() => _client.EmitirNotaDebitoAsync(request, ct));

    [HttpPost("reporte-x")]
    public async Task<IActionResult> EmitirReporteX(CancellationToken ct)
        => await EjecutarAsync(() => _client.EmitirReporteXAsync(ct));

    [HttpPost("reporte-z")]
    public async Task<IActionResult> EmitirReporteZ([FromBody] ReporteZRequest? request, CancellationToken ct)
        => await EjecutarAsync(() => _client.EmitirReporteZAsync(request, ct));

    [HttpPost("documento-no-fiscal")]
    public async Task<IActionResult> EmitirDocumentoNoFiscal([FromBody] DocumentoNoFiscalRequest request, CancellationToken ct)
        => await EjecutarAsync(() => _client.EmitirDocumentoNoFiscalAsync(request, ct));

    [HttpPost("anular-abierto")]
    public async Task<IActionResult> AnularAbierto(CancellationToken ct)
        => await EjecutarAsync(() => _client.AnularDocumentoAbiertoAsync(ct));

    private async Task<IActionResult> EjecutarAsync(Func<Task<object>> action)
    {
        try
        {
            var result = await action();
            return Ok(result);
        }
        catch (FiscalConflictException ex)
        {
            return Conflict(new { ok = false, message = ex.Message });
        }
        catch (FiscalValidationException ex)
        {
            return BadRequest(new { ok = false, message = ex.Message });
        }
        catch (ArgumentException ex)
        {
            return BadRequest(new { ok = false, message = ex.Message });
        }
        catch (FiscalProtocolException ex)
        {
            return StatusCode(StatusCodes.Status502BadGateway, new
            {
                ok = false,
                message = ex.Message,
                enq = ex.EnqEstado
            });
        }
        catch (Exception ex)
        {
            return StatusCode(StatusCodes.Status500InternalServerError, new
            {
                ok = false,
                message = $"Error en agente fiscal: {ex.Message}"
            });
        }
    }
}
