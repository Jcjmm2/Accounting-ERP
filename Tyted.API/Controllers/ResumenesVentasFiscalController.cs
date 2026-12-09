using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Tyted.API.Data;
using Tyted.API.Models;
using Tyted.API.Services;

namespace Tyted.API.Controllers
{
    /// <summary>
    /// Resúmenes de ventas de la máquina fiscal (cierre Z) del Libro de Ventas
    /// SENIAT: documento declarativo con el N° de control de la máquina, el N° Z
    /// y el rango de facturas del resumen. Cada resumen se contabiliza con UN
    /// asiento de diario (Debe Caja | Haber Ingresos + IVA Débito Fiscal).
    /// </summary>
    [Route("api/resumenes-ventas-fiscal")]
    [ApiController]
    [Authorize]
    public class ResumenesVentasFiscalController : ControllerBase
    {
        private readonly TytedContext _context;
        // Motor de asientos automáticos: 1 comprobante por resumen (idempotente).
        private readonly MotorAsientosAutomaticos _motor;
        private readonly EmpresaAccessService _access;

        public ResumenesVentasFiscalController(TytedContext context, MotorAsientosAutomaticos motor, EmpresaAccessService access)
        {
            _context = context;
            _motor = motor;
            _access = access;
        }

        // GET: api/resumenes-ventas-fiscal?fechaInicio=&fechaFin=&empresaId=
        [HttpGet]
        public async Task<ActionResult<IEnumerable<ResumenVentaFiscal>>> GetResumenes(
            [FromQuery] DateTime? fechaInicio,
            [FromQuery] DateTime? fechaFin,
            [FromQuery] int empresaId)
        {
            if (empresaId <= 0)
                return BadRequest(new { message = "empresaId es obligatorio y debe ser mayor que cero." });
            await _access.ValidarAccesoYRolAsync(User, empresaId,
                "AdminEmpresa", "Contador", "Auditor");

            var query = _context.ResumenesVentasFiscales
                // Desglose por alícuota del cierre Z (tasas 8/16/31) para la
                // vista previa, el libro y el Forma 30.
                .Include(r => r.Detalles)
                .AsNoTracking()
                .AsQueryable();

            query = query.Where(r => r.EmpresaId == empresaId);

            if (fechaInicio.HasValue)
                query = query.Where(r => r.Fecha >= fechaInicio.Value);

            // fechaFin inclusiva por día (mismo criterio que los libros de IVA)
            if (fechaFin.HasValue)
                query = query.Where(r => r.Fecha < fechaFin.Value.Date.AddDays(1));

            return await query.OrderByDescending(r => r.Fecha).ThenByDescending(r => r.Id).ToListAsync();
        }

        // POST: api/resumenes-ventas-fiscal
        [HttpPost]
        public async Task<ActionResult<ResumenVentaFiscal>> PostResumen(ResumenVentaFiscal resumen)
        {
            if (resumen is null)
                return BadRequest(new { message = "El cuerpo de la petición no es un resumen válido." });
            if (string.IsNullOrWhiteSpace(resumen.NumeroControlMaquina))
                return BadRequest(new { message = "El N° de control de la máquina fiscal es obligatorio." });
            if (string.IsNullOrWhiteSpace(resumen.NumeroZ))
                return BadRequest(new { message = "El N° Z es obligatorio." });
            if (string.IsNullOrWhiteSpace(resumen.FacturaDesde) || string.IsNullOrWhiteSpace(resumen.FacturaHasta))
                return BadRequest(new { message = "Indique el rango de facturas (Desde/Hasta) del resumen." });
            if (resumen.EmpresaId <= 0)
                return BadRequest(new { message = "Indique la empresa a la que pertenece el resumen." });

            await _access.ValidarAccesoYRolAsync(User, resumen.EmpresaId, "AdminEmpresa", "Contador");

            // El rango debe ser coherente (comparación numérica; los números
            // vienen con relleno de ceros, p. ej. 00000940 <= 00000952).
            resumen.FacturaDesde = resumen.FacturaDesde.Trim();
            resumen.FacturaHasta = resumen.FacturaHasta.Trim();
            if (long.TryParse(resumen.FacturaDesde, out var desde) &&
                long.TryParse(resumen.FacturaHasta, out var hasta) &&
                desde > hasta)
            {
                return BadRequest(new { message = "La factura 'Desde' no puede ser mayor que la 'Hasta'." });
            }

            // DETALLE POR ALÍCUOTA (cierres Z con varias tasas: 8%, 16%, 31%):
            // el servidor calcula el IVA por línea y DERIVA los totales planos
            // que usan el libro y el motor de asientos (fuente única de verdad
            // y cuadre de la partida doble garantizado). Sin detalle se
            // conserva el flujo de sólo totales planos (compatibilidad).
            var lineasZ = resumen.Detalles?
                .Where(l => l.BaseBs > 0m)
                .ToList();
            if (lineasZ != null && lineasZ.Count > 0)
            {
                decimal sumaBase = 0m, sumaIva = 0m;
                foreach (var linea in lineasZ)
                {
                    if (linea.TasaIVA <= 0m || linea.TasaIVA > 100m)
                        return BadRequest(new { message = $"Tasa de IVA inválida ({linea.TasaIVA}%) en el detalle del resumen." });
                    linea.Id = 0;                    // fila nueva (evita ids del cliente)
                    linea.ResumenVentaFiscalId = 0;  // la fija el contexto al guardar
                    linea.IvaBs = Math.Round(linea.BaseBs * (linea.TasaIVA / 100m), 2, MidpointRounding.AwayFromZero);
                    sumaBase += linea.BaseBs;
                    sumaIva += linea.IvaBs;
                }
                resumen.Detalles = lineasZ;
                resumen.BaseGravada = sumaBase;
                resumen.Iva = sumaIva;
                resumen.Total = resumen.Exento + sumaBase + sumaIva;
            }
            else
            {
                resumen.Detalles = new List<ResumenVentaFiscalDetalle>();
                // Cuadre de montos: Total = Exento + Base gravada + IVA
                var totalCalculado = resumen.Exento + resumen.BaseGravada + resumen.Iva;
                if (resumen.Total <= 0m)
                    resumen.Total = totalCalculado;
                else if (Math.Abs(resumen.Total - totalCalculado) > 0.005m)
                    return BadRequest(new { message = "El total del resumen debe ser igual a Exento + Base gravada + IVA." });
            }

            // Cierre Z en cero (día sin ventas): sólo válido cuando FacturaDesde == FacturaHasta
            if (resumen.Total <= 0m
                && !string.Equals(resumen.FacturaDesde, resumen.FacturaHasta, StringComparison.OrdinalIgnoreCase))
            {
                return BadRequest(new { message = "Para registrar un cierre Z en cero (sin ventas), Factura Desde y Factura Hasta deben ser iguales." });
            }

            // Un solo resumen por N° Z por máquina fiscal (el cierre Z es único por
            // día y por máquina). Con el Maestro de Máquinas Fiscales, dos cajas
            // distintas de la misma empresa pueden compartir fecha sin colisionar.
            var serialNormalizado = resumen.NumeroControlMaquina.Trim().ToUpper();
            var zNormalizado = resumen.NumeroZ.Trim();

            var zDuplicado = await _context.ResumenesVentasFiscales.AnyAsync(r =>
                r.EmpresaId == resumen.EmpresaId
                && !r.IsAnulada
                && r.NumeroControlMaquina.ToUpper() == serialNormalizado
                && r.NumeroZ == zNormalizado);

            if (zDuplicado)
                return Conflict(new { message = $"El cierre Z N° {zNormalizado} ya está registrado para la máquina {serialNormalizado}." });

            // Si viene sin MaquinaFiscalId, intenta enlazar automáticamente con el
            // catálogo por serial; si no existe la máquina aún, el maestro la
            // auto-registrará en su próxima consulta (auto-sincronización).
            if (resumen.MaquinaFiscalId == null)
            {
                var maquina = await _context.MaquinasFiscales
                    .FirstOrDefaultAsync(m => m.EmpresaId == resumen.EmpresaId && m.NumeroControl == serialNormalizado);
                resumen.MaquinaFiscalId = maquina?.Id;
            }

            resumen.Origen = "Fiscal";
            resumen.IsAnulada = false;
            resumen.AsientoContableId = null;
            resumen.Usuario = User.Identity?.Name
                ?? throw new ForbiddenAccessException("Token sin usuario válido.");
            if (resumen.Fecha == default)
                resumen.Fecha = DateTime.UtcNow;

            // Integridad contable: el resumen Z sólo puede nacer dentro de un
            // periodo ABIERTO de la empresa (el periodo al que afecta lo
            // define la FECHA del cierre; regla «fecha ∈ periodo»).
            try
            {
                await _context.ValidarPeriodoAbiertoParaDocumentoAsync(resumen.EmpresaId, resumen.Fecha, "el resumen Z");
            }
            catch (InvalidOperationException ex)
            {
                return BadRequest(new { message = ex.Message });
            }

            _context.ResumenesVentasFiscales.Add(resumen);
            await _context.SaveChangesAsync();
            return Ok(resumen);
        }

        // PUT: api/resumenes-ventas-fiscal/5/fiscal
        [HttpPut("{id:int}/fiscal")]
        public async Task<ActionResult<ResumenVentaFiscal>> ActualizarFiscal(int id, [FromBody] ActualizarResumenVentaFiscalDto dto)
        {
            var resumen = await _context.ResumenesVentasFiscales
                .Include(r => r.Detalles)
                .FirstOrDefaultAsync(r => r.Id == id);
            if (resumen == null)
                return NotFound(new { message = "El resumen de ventas no existe." });

            await _access.ValidarAccesoYRolAsync(User, resumen.EmpresaId, "AdminEmpresa", "Contador");

            var tiposValidos = new[] { "01", "02", "03" };
            if (dto is null || string.IsNullOrWhiteSpace(dto.TipoTransaccion) || !tiposValidos.Contains(dto.TipoTransaccion))
                return BadRequest(new { message = "Tipo de transacción inválido. Use 01 (Registro), 02 (Complemento) o 03 (Anulación)." });

            var nuevoZ = string.IsNullOrWhiteSpace(dto.NumeroZ) ? resumen.NumeroZ : dto.NumeroZ.Trim();
            var nuevaDesde = string.IsNullOrWhiteSpace(dto.FacturaDesde) ? resumen.FacturaDesde : dto.FacturaDesde.Trim();
            var nuevaHasta = string.IsNullOrWhiteSpace(dto.FacturaHasta) ? resumen.FacturaHasta : dto.FacturaHasta.Trim();

            if (long.TryParse(nuevaDesde, out var desdeNum)
                && long.TryParse(nuevaHasta, out var hastaNum)
                && desdeNum > hastaNum)
            {
                return BadRequest(new { message = "La factura 'Desde' no puede ser mayor que la 'Hasta'." });
            }

            if (resumen.Total <= 0m && !string.Equals(nuevaDesde, nuevaHasta, StringComparison.OrdinalIgnoreCase))
            {
                return BadRequest(new { message = "Un cierre Z en cero requiere que Factura Desde y Factura Hasta sean iguales." });
            }

            var serialNorm = resumen.NumeroControlMaquina.Trim().ToUpper();
            if (!string.Equals(nuevoZ, resumen.NumeroZ.Trim(), StringComparison.Ordinal)
                && await _context.ResumenesVentasFiscales.AsNoTracking().AnyAsync(r =>
                    r.EmpresaId == resumen.EmpresaId
                    && r.Id != resumen.Id
                    && !r.IsAnulada
                    && r.NumeroControlMaquina.ToUpper() == serialNorm
                    && r.NumeroZ == nuevoZ))
            {
                return Conflict(new { message = $"El cierre Z N° {nuevoZ} ya está registrado para la máquina {serialNorm}." });
            }

            using var transaction = await _context.Database.BeginTransactionAsync();
            try
            {
                if (dto.Fecha.HasValue && dto.Fecha.Value.Date != resumen.Fecha.Date)
                {
                    var nuevaFecha = dto.Fecha.Value.Date.AddHours(12);
                    await _context.ResolverPeriodoParaEdicionAsync(
                        resumen.EmpresaId,
                        null,
                        dto.PeriodoFiscalId,
                        resumen.Fecha,
                        nuevaFecha,
                        "el resumen Z");

                    resumen.Fecha = nuevaFecha;
                    if (resumen.AsientoContableId.HasValue)
                    {
                        var usuarioId = _access.GetUsuarioId(User) ?? 1;
                        await _motor.SincronizarFechaAsientoResumenVentaAsync(resumen, usuarioId);
                    }
                }

                resumen.TipoTransaccion = dto.TipoTransaccion;
                resumen.NumeroZ = nuevoZ;
                resumen.FacturaDesde = nuevaDesde;
                resumen.FacturaHasta = nuevaHasta;
                await _context.SaveChangesAsync();
                await transaction.CommitAsync();
                return Ok(resumen);
            }
            catch (InvalidOperationException ex)
            {
                await transaction.RollbackAsync();
                return BadRequest(new { message = ex.Message });
            }
        }

        // POST: api/resumenes-ventas-fiscal/5/contabilizar
        [HttpPost("{id}/contabilizar")]
        public async Task<IActionResult> Contabilizar(int id)
        {
            var resumen = await _context.ResumenesVentasFiscales.FindAsync(id);
            if (resumen == null)
                return NotFound(new { message = "El resumen de ventas no existe." });
            await _access.ValidarAccesoYRolAsync(User, resumen.EmpresaId, "AdminEmpresa", "Contador");

            try
            {
                var resultado = await _motor.GenerarAsientoResumenVentaAsync(resumen);
                return Ok(resultado);
            }
            catch (InvalidOperationException ex)
            {
                // Sin periodo contable abierto u otras validaciones de negocio
                return BadRequest(new { message = ex.Message });
            }
            catch (Exception ex)
            {
                return BadRequest(new { message = $"No se pudo contabilizar el resumen: {ex.Message}" });
            }
        }
    }

    public class ActualizarResumenVentaFiscalDto
    {
        public string TipoTransaccion { get; set; } = "01";
        public DateTime? Fecha { get; set; }
        public int? PeriodoFiscalId { get; set; }
        public string? NumeroZ { get; set; }
        public string? FacturaDesde { get; set; }
        public string? FacturaHasta { get; set; }
    }
}
