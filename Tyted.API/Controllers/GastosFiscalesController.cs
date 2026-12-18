using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Tyted.API.Data;
using Tyted.API.Models;
using Tyted.API.Services;

namespace Tyted.API.Controllers;

/// <summary>
/// Actualización de GASTOS fiscales desde el modal unificado de Consulta/Edición
/// (endpoint PUT /api/fiscal/gastos/{id}). Aplica protección contable: cuando el
/// gasto ya tiene comprobante (AsientoContableId) o una retención de ISLR emitida,
/// sólo se permiten corregir metadatos fiscales (N° factura / N° control / tipo
/// SENIAT / descripción); los montos, proveedor, fecha y concepto contable quedan
/// bloqueados para no romper el cuadre.
/// </summary>
[Route("api/fiscal/gastos")]
[ApiController]
[Authorize]
public class GastosFiscalesController : ControllerBase
{
    private readonly TytedContext _context;
    private readonly EmpresaAccessService _access;
    private readonly MotorAsientosAutomaticos? _motor;
    private readonly ValidadorDuplicadoFiscalCompraService _validadorDuplicado;

    public GastosFiscalesController(
        TytedContext context,
        EmpresaAccessService access,
        MotorAsientosAutomaticos? motor = null,
        ValidadorDuplicadoFiscalCompraService? validadorDuplicado = null)
    {
        _context = context;
        _access = access;
        _motor = motor;
        _validadorDuplicado = validadorDuplicado ?? new ValidadorDuplicadoFiscalCompraService(context);
    }

    [HttpPut("{id:int}")]
    public async Task<IActionResult> Actualizar(int id, [FromBody] ActualizarGastoFiscalDto dto)
    {
        var gasto = await _context.Gastos
            .Include(g => g.Proveedor)
            .Include(g => g.Detalles)
            .FirstOrDefaultAsync(g => g.Id == id);
        if (gasto == null) return NotFound(new { message = "Gasto fiscal no encontrado." });
        if (gasto.IsAnulada) return BadRequest(new { message = "No se puede editar un gasto anulado." });

        await _access.ValidarAccesoYRolAsync(User, gasto.EmpresaId, "AdminEmpresa", "Contador");

        // Protección contable: asiento contable o retención de ISLR vigente.
        var tieneRetencion = await _context.RetencionesIslrEmitidas
            .AnyAsync(r => r.GastoId == id && r.Estado == "Emitida");
        bool bloqueadoContable = gasto.AsientoContableId.HasValue || tieneRetencion;

        if (dto is null)
            return BadRequest(new { message = "Cuerpo de actualización inválido." });

        using var transaction = await _context.Database.BeginTransactionAsync();
        try
        {
            // Metadatos fiscales SIEMPRE editables (no alteran el cuadre contable).
            if (!string.IsNullOrWhiteSpace(dto.NumeroFactura))
                gasto.NumeroFactura = ValidadorDuplicadoFiscalCompraService.NormalizarDocumento(dto.NumeroFactura);
            if (!string.IsNullOrWhiteSpace(dto.NumeroControl))
                gasto.NumeroControl = ValidadorDuplicadoFiscalCompraService.NormalizarDocumento(dto.NumeroControl);
            if (!string.IsNullOrWhiteSpace(dto.TipoTransaccion))
            {
                if (dto.TipoTransaccion is not ("01" or "02" or "03"))
                    return BadRequest(new { message = "El tipo de transacción SENIAT debe ser 01, 02 o 03." });
                gasto.TipoTransaccion = dto.TipoTransaccion;
            }
            if (!string.IsNullOrWhiteSpace(dto.Concepto))
                gasto.Concepto = dto.Concepto.Trim();

            var proveedorObjetivo = !bloqueadoContable ? dto.ProveedorId : gasto.CodigoProv;
            await _validadorDuplicado.ValidarYArrojarSiDuplicadoAsync(
                gasto.EmpresaId,
                proveedorObjetivo,
                gasto.NumeroFactura,
                gasto.NumeroControl,
                gasto.TipoTransaccion,
                dto.ConfirmarDuplicadoMaquinaDistinta,
                excluirId: gasto.Id,
                excluirOrigen: "GASTO");

            // Datos con impacto contable/tributario en montos/terceros: solo si no está bloqueado.
            if (!bloqueadoContable)
            {
                // Permitido en ambos sentidos: elegir proveedor o dejarlo en «SIN PROVEEDOR».
                gasto.CodigoProv = dto.ProveedorId;
                gasto.ConceptoOperacionalId = dto.ConceptoOperacionalId;

                // Montos congelados en Bs.: base = exento + gravada; IVA por separado.
                decimal baseBs = Math.Round((dto.Exento ?? 0m) + (dto.BaseGravada ?? 0m), 2, MidpointRounding.AwayFromZero);
                decimal ivaBs = Math.Round(dto.Iva ?? 0m, 2, MidpointRounding.AwayFromZero);
                bool cambioMontos = baseBs > 0 &&
                    (Math.Abs(baseBs - gasto.MontoMonedaExt) > 0.005m ||
                     Math.Abs(ivaBs - gasto.IvaMonedaExt) > 0.005m);
                if (cambioMontos)
                {
                    gasto.MontoMonedaExt = Math.Round(baseBs, 2, MidpointRounding.AwayFromZero);
                    gasto.IvaMonedaExt = ivaBs;
                    gasto.TotalMonedaExt = Math.Round(baseBs + ivaBs, 2, MidpointRounding.AwayFromZero);
                    var baseExenta = Math.Round(dto.Exento ?? 0m, 2, MidpointRounding.AwayFromZero);
                    var baseGravada = Math.Round(dto.BaseGravada ?? 0m, 2, MidpointRounding.AwayFromZero);
                    gasto.Base8 = gasto.Iva8 = gasto.Base16 = gasto.Iva16 = gasto.Base31 = gasto.Iva31 = 0m;
                    var tasa = dto.TasaIVA ?? 16m;
                    if (tasa == 0m)
                    {
                        baseExenta = baseBs;
                        baseGravada = 0m;
                    }
                    gasto.Exento = baseExenta;
                    if (tasa == 8m) { gasto.Base8 = baseGravada; gasto.Iva8 = ivaBs; }
                    else if (tasa == 31m) { gasto.Base31 = baseGravada; gasto.Iva31 = ivaBs; }
                    else if (tasa != 0m) { gasto.Base16 = baseGravada; gasto.Iva16 = ivaBs; }
                    gasto.Detalles.Clear();
                    if (baseExenta > 0m)
                    {
                        gasto.Detalles.Add(new GastoDetalle
                        {
                            ConceptoOperacionalId = gasto.ConceptoOperacionalId,
                            Descripcion = gasto.Concepto,
                            MontoBase = baseExenta,
                            TasaIVA = 0m,
                            TotalLinea = baseExenta
                        });
                    }
                    if (baseGravada > 0m)
                    {
                        gasto.Detalles.Add(new GastoDetalle
                        {
                            ConceptoOperacionalId = gasto.ConceptoOperacionalId,
                            Descripcion = gasto.Concepto,
                            MontoBase = baseGravada,
                            TasaIVA = tasa,
                            MontoIva = ivaBs,
                            TotalLinea = Math.Round(baseGravada + ivaBs, 2, MidpointRounding.AwayFromZero)
                        });
                    }
                    // Moneda base (USD) derivada con la tasa congelada para el asiento.
                    if (gasto.TasaDeCambio > 0)
                        gasto.Monto = Math.Round(baseBs / gasto.TasaDeCambio, 2, MidpointRounding.AwayFromZero);
                }
            }

            // Fecha y/o periodo de imputación: editables incluso con comprobante contable
            // (valida periodos abiertos y sincroniza automáticamente el asiento vinculado).
            var fechaAnterior = gasto.Fecha;
            var nuevaFecha = dto.Fecha != default ? dto.Fecha : gasto.Fecha;
            var cambioFecha = dto.Fecha != default && dto.Fecha.Date != fechaAnterior.Date;
            var cambioPeriodoSolicitado = dto.PeriodoFiscalId.HasValue && dto.PeriodoFiscalId.Value != gasto.PeriodoFiscalId;

            if (cambioFecha || cambioPeriodoSolicitado)
            {
                var targetPeriodo = await _context.ResolverPeriodoParaEdicionAsync(
                    gasto.EmpresaId,
                    gasto.PeriodoFiscalId,
                    dto.PeriodoFiscalId,
                    fechaAnterior,
                    nuevaFecha,
                    "el gasto fiscal");

                if (gasto.PeriodoFiscalId.HasValue && targetPeriodo.Id != gasto.PeriodoFiscalId.Value && tieneRetencion)
                {
                    return BadRequest(new
                    {
                        message = "Este gasto posee una retención de ISLR vigente; anule la retención antes de cambiarlo de periodo contable."
                    });
                }

                gasto.Fecha = nuevaFecha;
                gasto.PeriodoFiscalId = targetPeriodo.Id;
                gasto.FechaRegistroFiscal = ValidacionPeriodoFiscal.FechaDentroDelPeriodo(nuevaFecha.Date, targetPeriodo);

                if (gasto.AsientoContableId.HasValue && _motor != null)
                {
                    var usuarioId = _access.GetUsuarioId(User) ?? 1;
                    await _motor.SincronizarFechaAsientoGastoAsync(gasto, usuarioId);
                }
            }

            await _context.SaveChangesAsync();
            await transaction.CommitAsync();
            return Ok(gasto);
        }
        catch (DuplicadoFiscalException ex)
        {
            await transaction.RollbackAsync();
            return Conflict(new
            {
                message = ex.Message,
                esAlertaMismoNumeroDistintoControl = ex.EsAlertaMismoNumeroDistintoControl,
                detalle = ex.Detalle
            });
        }
        catch (DbUpdateException ex) when (ValidadorDuplicadoFiscalCompraService.EsViolacionIndiceUnicoPostgres(ex))
        {
            await transaction.RollbackAsync();
            return Conflict(new
            {
                message = $"⛔ Factura duplicada: Ya existe un gasto activo para este proveedor con la factura N° {gasto.NumeroFactura} (Control: {gasto.NumeroControl ?? "S/N"})."
            });
        }
        catch (InvalidOperationException ex)
        {
            await transaction.RollbackAsync();
            return BadRequest(new { message = ex.Message });
        }
    }
}

/// <summary>Cuerpo del PUT /api/fiscal/gastos/{id} (nombres del modal de edición).</summary>
public class ActualizarGastoFiscalDto
{
    public DateTime Fecha { get; set; }
    public int? PeriodoFiscalId { get; set; }
    public int? ProveedorId { get; set; }
    public string? NumeroFactura { get; set; }
    public string? NumeroControl { get; set; }
    public string? TipoTransaccion { get; set; }
    public int? ConceptoOperacionalId { get; set; }
    public string? Concepto { get; set; }
    public decimal? Exento { get; set; }
    public decimal? BaseGravada { get; set; }
    public decimal? TasaIVA { get; set; }
    public decimal? Iva { get; set; }
    public decimal? Total { get; set; }
    public bool ConfirmarDuplicadoMaquinaDistinta { get; set; }
}
