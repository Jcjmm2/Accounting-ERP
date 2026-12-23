using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Tyted.API.Data;
using Microsoft.AspNetCore.Authorization;
using Tyted.API.Models;
using Tyted.API.Services;

namespace Tyted.API.Controllers
{
    [Route("api/[controller]")]
    [ApiController]
    [Authorize]
    public class ComprasController : ControllerBase
    {
        private readonly TytedContext _context;
        private readonly CompraService _compraService;
        // Motor de asientos automáticos: genera el comprobante contable de la
        // compra (integración administrativo-contable, plan BE-F4).
        private readonly MotorAsientosAutomaticos _motor;
        private readonly EmpresaAccessService _access;
        private readonly ValidadorDuplicadoFiscalCompraService _validadorDuplicado;
        private readonly PagosProveedorService? _pagosProveedor;

        public ComprasController(
            TytedContext context,
            CompraService compraService,
            MotorAsientosAutomaticos motor,
            EmpresaAccessService access,
            ValidadorDuplicadoFiscalCompraService? validadorDuplicado = null,
            PagosProveedorService? pagosProveedor = null)
        {
            _context = context;
            _compraService = compraService;
            _motor = motor;
            _access = access;
            _validadorDuplicado = validadorDuplicado ?? new ValidadorDuplicadoFiscalCompraService(context);
            _pagosProveedor = pagosProveedor;
        }

        // GET: api/Compras
        [HttpGet]
        public async Task<ActionResult<IEnumerable<Compra>>> GetCompras(
            [FromQuery] DateTime? fechaInicio,
            [FromQuery] DateTime? fechaFin,
            [FromQuery] int empresaId,
            [FromQuery] string? origen)
        {
            // AISLAMIENTO POR EMPRESA
            if (empresaId <= 0)
                return BadRequest(new { message = "empresaId es obligatorio y debe ser mayor que cero." });
            await _access.ValidarAccesoYRolAsync(User, empresaId,
                "AdminEmpresa", "Contador", "Auditor", "AlmacenCompras");

            // Filtros opcionales del Libro de Compras fiscal: rango del periodo
            // contable activo, aislamiento multiempresa y origen del documento.
            var query = _context.Compras
                .Include(c => c.Proveedor)
                .Include(c => c.Detalles)
                .AsQueryable();

            query = query.Where(c => c.EmpresaId == empresaId);

            if (!string.IsNullOrWhiteSpace(origen))
                query = query.Where(c => c.Origen == origen);

            if (fechaInicio.HasValue)
                query = query.Where(c => (c.FechaRegistroFiscal ?? c.FechaCompra) >= fechaInicio.Value);

            // fechaFin inclusiva por día: cubre documentos con hora del último día
            // (filtra por FechaRegistroFiscal — imputación — con fallback a FechaCompra legado).
            if (fechaFin.HasValue)
                query = query.Where(c => (c.FechaRegistroFiscal ?? c.FechaCompra) < fechaFin.Value.Date.AddDays(1));

            return await query
                .OrderByDescending(c => c.FechaCompra)
                .ToListAsync();
        }

        /// <summary>
        /// Alta de compra desde el módulo FISCAL (Origen='Fiscal'): SIN aumento
        /// de stock, SIN costos y SIN kardex — no afecta el módulo de compras
        /// ni la gestión de inventario. Totales recalculados en servidor.
        /// </summary>
        [HttpPost("fiscal")]
        public async Task<ActionResult<Compra>> CrearCompraFiscal([FromBody] Compra compra)
        {
            if (compra is null)
                return BadRequest(new { message = "El cuerpo de la petición no es una compra válida." });

            if (compra.EmpresaId <= 0)
                return BadRequest(new { message = "empresaId es obligatorio y debe ser mayor que cero." });
            await _access.ValidarAccesoYRolAsync(User, compra.EmpresaId, "AdminEmpresa", "Contador");

            try
            {
                var creada = await _compraService.CrearCompraFiscalAsync(compra);
                return Ok(creada);
            }
            catch (DuplicadoFiscalException ex)
            {
                return Conflict(new
                {
                    message = ex.Message,
                    esAlertaMismoNumeroDistintoControl = ex.EsAlertaMismoNumeroDistintoControl,
                    detalle = ex.Detalle
                });
            }
            catch (Exception ex)
            {
                return BadRequest(new { message = ex.Message });
            }
        }

        [HttpGet("verificar-duplicado")]
        public async Task<ActionResult<ResultadoVerificacionDuplicadoFiscal>> VerificarDuplicado(
            [FromQuery] int empresaId,
            [FromQuery] int? codigoProv,
            [FromQuery] string? numeroFactura,
            [FromQuery] string? numeroControl,
            [FromQuery] string? tipoTransaccion,
            [FromQuery] int? excluirId,
            [FromQuery] string? excluirOrigen)
        {
            if (empresaId <= 0)
                return BadRequest(new { message = "empresaId es obligatorio y debe ser mayor que cero." });
            await _access.ValidarAccesoYRolAsync(User, empresaId,
                "AdminEmpresa", "Contador", "Auditor", "AlmacenCompras");

            var resultado = await _validadorDuplicado.VerificarAsync(
                empresaId,
                codigoProv,
                numeroFactura,
                numeroControl,
                tipoTransaccion,
                excluirId,
                excluirOrigen);
            return Ok(resultado);
        }

        // GET: api/Compras/5
        [HttpGet("{id}")]
        public async Task<ActionResult<Compra>> GetCompra(int id, [FromQuery] int empresaId)
        {
            if (empresaId <= 0)
                return BadRequest(new { message = "empresaId es obligatorio y debe ser mayor que cero." });
            await _access.ValidarAccesoYRolAsync(User, empresaId,
                "AdminEmpresa", "Contador", "Auditor", "AlmacenCompras");
            var compra = await _context.Compras
                .Include(c => c.Proveedor)
                .Include(c => c.Detalles)
                .FirstOrDefaultAsync(c => c.Id == id && c.EmpresaId == empresaId);

            if (compra == null) return NotFound();

            return compra;
        }

        // POST: api/Compras
        [HttpPost]
        public async Task<ActionResult<Compra>> PostCompra(Compra compra)
        {
            if (!ModelState.IsValid)
            {
                return BadRequest(ModelState); 
            }

            // AISLAMIENTO POR EMPRESA + periodo abierto
            if (compra.EmpresaId <= 0)
                return BadRequest(new { message = "empresaId es obligatorio y debe ser mayor que cero." });
            await _access.ValidarAccesoYRolAsync(User, compra.EmpresaId, "AdminEmpresa", "AlmacenCompras");
            await _access.ValidarPeriodoAbiertoAsync(compra.EmpresaId, compra.FechaCompra);

            try
            {
                var usuarioId = await ObtenerUsuarioIdAsync();
                var nuevaCompra = await _compraService.RegistrarCompraAsync(compra, usuarioId);
                return CreatedAtAction(nameof(GetCompra),
                    new { id = nuevaCompra.Id, empresaId = nuevaCompra.EmpresaId }, nuevaCompra);
            }
            catch (DuplicadoFiscalException ex)
            {
                return Conflict(new
                {
                    message = ex.Message,
                    esAlertaMismoNumeroDistintoControl = ex.EsAlertaMismoNumeroDistintoControl,
                    detalle = ex.Detalle
                });
            }
            catch (Exception ex)
            {
                return BadRequest(new { message = ex.Message });
            }            
        }

        [HttpPost("anular/{id}")]
        public async Task<IActionResult> AnularCompra(int id)
        {
            var compra = await _context.Compras.FindAsync(id);
            if (compra == null) return NotFound(new { message = "La compra no existe." });

            await _access.ValidarAccesoYRolAsync(User, compra.EmpresaId, "AdminEmpresa", "Contador");
            await _access.ValidarPeriodoAbiertoAsync(compra.EmpresaId, compra.FechaCompra);

            try
            {
                var usuarioId = await ObtenerUsuarioIdAsync();
                await _compraService.AnularCompraAsync(id, usuarioId);
                return Ok(new { message = "Compra, retenciones asociadas y asiento contable anulados exitosamente." });
            }
            catch (Exception ex)
            {
                return BadRequest(new { message = ex.Message });
            }
        }

        // ==========================================================
        // LIBRO DE COMPRAS FISCAL (SENIAT) E INTEGRACIÓN CONTABLE
        // ==========================================================

        /// <summary>
        /// Actualiza los campos fiscales de la compra: tipo de transacción SENIAT
        /// (01-Registro, 02-Complemento, 03-Anulación) y N° Control del proveedor.
        /// </summary>
        [HttpPut("{id}/fiscal")]
        public async Task<ActionResult<Compra>> ActualizarFiscalCompra(int id, [FromBody] ActualizarDocumentoFiscalDto dto)
        {
            var compra = await _context.Compras.FirstOrDefaultAsync(c => c.Id == id);
            if (compra == null) return NotFound(new { message = "La compra no existe." });
            if (compra.IsAnulada) return BadRequest(new { message = "No se puede editar una compra anulada." });
            await _access.ValidarAccesoYRolAsync(User, compra.EmpresaId, "AdminEmpresa", "Contador");

            var tiposValidos = new[] { "01", "02", "03" };
            if (dto is null || string.IsNullOrWhiteSpace(dto.TipoTransaccion) || !tiposValidos.Contains(dto.TipoTransaccion))
                return BadRequest(new { message = "Tipo de transacción inválido. Use 01 (Registro), 02 (Complemento) o 03 (Anulación)." });

            using var transaction = await _context.Database.BeginTransactionAsync();
            try
            {
                compra.TipoTransaccion = dto.TipoTransaccion;
                compra.NumeroControl = ValidadorDuplicadoFiscalCompraService.NormalizarDocumentoNullable(dto.NumeroControl);
                if (!string.IsNullOrWhiteSpace(dto.NumeroFactura))
                    compra.NumeroFactura = ValidadorDuplicadoFiscalCompraService.NormalizarDocumento(dto.NumeroFactura);

                // Proveedor solo si la factura aún no está contabilizada.
                if (!compra.AsientoContableId.HasValue && dto.ProveedorId.HasValue && dto.ProveedorId.Value > 0)
                {
                    if (!await _context.Proveedores.AnyAsync(p =>
                            p.CodigoProv == dto.ProveedorId.Value && p.EmpresaId == compra.EmpresaId))
                        return BadRequest("El proveedor no pertenece a la empresa de la compra.");
                    compra.CodigoProv = dto.ProveedorId.Value;
                }

                var compraBaseIslrDeclarada = await _context.RetencionesIslrEmitidas
                    .AsNoTracking()
                    .FirstOrDefaultAsync(r => r.CompraId == compra.Id && r.EmpresaId == compra.EmpresaId && r.Estado == "Emitida" && r.EstadoDeclaracion == "DECLARADA");
                if (compraBaseIslrDeclarada != null)
                    return BadRequest(new { message = $"El período {compraBaseIslrDeclarada.PeriodoEnterado} ya fue declarado y enterado al SENIAT; no se permiten anulaciones ni ajustes retroactivos de ISLR sin reabrir para Declaración Sustitutiva." });

                await _validadorDuplicado.ValidarYArrojarSiDuplicadoAsync(
                    compra.EmpresaId,
                    compra.CodigoProv,
                    compra.NumeroFactura,
                    compra.NumeroControl,
                    compra.TipoTransaccion,
                    dto.ConfirmarDuplicadoMaquinaDistinta,
                    excluirId: compra.Id,
                    excluirOrigen: "COMPRA");

                // Edición de fecha y/o periodo de imputación (permitida incluso con asiento
                // automático: valida periodos abiertos y sincroniza el comprobante contable).
                var fechaAnterior = compra.FechaCompra;
                var nuevaFecha = dto.Fecha ?? compra.FechaCompra;
                var cambioFecha = dto.Fecha.HasValue && dto.Fecha.Value.Date != fechaAnterior.Date;
                var cambioPeriodoSolicitado = dto.PeriodoFiscalId.HasValue && dto.PeriodoFiscalId.Value != compra.PeriodoFiscalId;

                if (cambioFecha || cambioPeriodoSolicitado)
                {
                    var targetPeriodo = await _context.ResolverPeriodoParaEdicionAsync(
                        compra.EmpresaId,
                        compra.PeriodoFiscalId,
                        dto.PeriodoFiscalId,
                        fechaAnterior,
                        nuevaFecha,
                        "la compra fiscal");

                    if (compra.PeriodoFiscalId.HasValue && targetPeriodo.Id != compra.PeriodoFiscalId.Value)
                    {
                        var tieneRetIva = await _context.RetencionesIvaEmitidas
                            .AnyAsync(r => r.CompraId == compra.Id && r.Estado == "Emitida");
                        var tieneRetIslr = await _context.RetencionesIslrEmitidas
                            .AnyAsync(r => r.CompraId == compra.Id && r.Estado == "Emitida");
                        if (tieneRetIva || tieneRetIslr)
                        {
                            return BadRequest(new
                            {
                                message = "Este documento posee retenciones de IVA/ISLR vigentes; anule las retenciones antes de cambiarlo de periodo contable."
                            });
                        }
                    }

                    if (cambioFecha)
                    {
                        var movBancos = await _context.MovimientosBancarios
                            .Where(m => m.EmpresaId == compra.EmpresaId
                                && m.OrigenModulo == "COMPRA"
                                && m.OrigenId == compra.Id
                                && m.EstadoConciliacion != "ANULADO")
                            .ToListAsync();
                        if (movBancos.Any(m => m.EstadoConciliacion == "CONCILIADO"))
                        {
                            return BadRequest(new
                            {
                                message = "No se puede modificar la fecha porque el pago bancario asociado ya fue conciliado."
                            });
                        }
                        foreach (var mov in movBancos)
                            mov.Fecha = nuevaFecha;

                        var cxp = await _context.CuentasPorPagar
                            .FirstOrDefaultAsync(c => c.CompraId == compra.Id && c.EmpresaId == compra.EmpresaId);
                        if (cxp != null && cxp.FechaRegistro.Date == fechaAnterior.Date)
                            cxp.FechaRegistro = nuevaFecha;
                    }

                    compra.FechaCompra = nuevaFecha;
                    compra.PeriodoFiscalId = targetPeriodo.Id;
                    compra.FechaRegistroFiscal = ValidacionPeriodoFiscal.FechaDentroDelPeriodo(nuevaFecha.Date, targetPeriodo);

                    if (compra.AsientoContableId.HasValue)
                    {
                        var usuarioId = await ObtenerUsuarioIdAsync();
                        await _motor.SincronizarFechaAsientoCompraAsync(compra, usuarioId);
                    }
                }

                await _context.SaveChangesAsync();
                await transaction.CommitAsync();
                return Ok(compra);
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
                    message = $"⛔ Factura duplicada: Ya existe una compra activa para este proveedor con la factura N° {compra.NumeroFactura} (Control: {compra.NumeroControl ?? "S/N"})."
                });
            }
            catch (InvalidOperationException ex)
            {
                await transaction.RollbackAsync();
                return BadRequest(new { message = ex.Message });
            }
        }

        /// <summary>
        /// Genera el comprobante contable de la compra (partida doble) mediante el
        /// motor de asientos automáticos y vincula el asiento a la compra.
        /// </summary>
        [HttpPost("{id}/contabilizar")]
        public async Task<ActionResult<MotorAsientosResponse>> ContabilizarCompra(int id)
        {
            var compra = await _context.Compras
                .Include(c => c.Detalles)
                .Include(c => c.Proveedor)
                .FirstOrDefaultAsync(c => c.Id == id);
            if (compra == null) return NotFound(new { message = "La compra no existe." });
            await _access.ValidarAccesoYRolAsync(User, compra.EmpresaId, "AdminEmpresa", "Contador");

            try
            {
                var usuarioId = await ObtenerUsuarioIdAsync();
                var respuesta = await _motor.GenerarAsientoCompraAsync(compra, usuarioId);
                return Ok(respuesta);
            }
            catch (InvalidOperationException ex)
            {
                return BadRequest(new { message = ex.Message });
            }
        }

        /// <summary>
        /// Registra el PAGO de una factura de compra a CRÉDITO y genera su
        /// comprobante: Debe Proveedores (total − ISLR retenido) | Haber Caja
        /// (efectivo) + Haber IVA Retenido por Entregar. Retenciones «al
        /// momento del pago». Idempotente: una sola vez por factura
        /// (Compra.AsientoPagoId). El cuerpo es opcional: { "fecha": "AAAA-MM-DD" }
        /// (default = hoy); la fecha debe caer en un periodo ABIERTO.
        /// </summary>
        [HttpPost("{id}/registrar-pago")]
        public async Task<ActionResult<MotorAsientosResponse>> RegistrarPago(int id, [FromBody] RegistrarPagoCompraRequest? request)
        {
            var compra = await _context.Compras.FindAsync(id);
            if (compra == null) return NotFound(new { message = "La compra no existe." });

            await _access.ValidarAccesoYRolAsync(User, compra.EmpresaId, "AdminEmpresa", "Contador", "AlmacenCompras");

            var fecha = request?.Fecha ?? DateTime.Now;
            try
            {
                var usuarioId = await ObtenerUsuarioIdAsync();
                var cxpPendiente = await _context.CuentasPorPagar
                    .AsNoTracking()
                    .FirstOrDefaultAsync(c => c.CompraId == id && c.EmpresaId == compra.EmpresaId && c.Estado != "Anulada" && c.SaldoPendienteUSD > 0.005m);
                if (cxpPendiente != null && _pagosProveedor != null)
                {
                    var usuarioNombre = User.FindFirst(System.Security.Claims.ClaimTypes.Name)?.Value ?? "SISTEMA";
                    var metodo = request?.CuentaBancariaId > 0 ? "Transferencia" : "Efectivo Bs.";
                    var resUnificado = await _pagosProveedor.AbonarCxpAsync(new DTOs.RegistrarAbonoDto
                    {
                        IdCuenta = cxpPendiente.Id,
                        MontoAbonadoMonedaBase = cxpPendiente.SaldoPendienteUSD,
                        FechaPago = fecha,
                        MetodoPago = metodo,
                        CuentaBancariaId = request?.CuentaBancariaId,
                        CuentaContableId = request?.CuentaCajaBancoId,
                        Referencia = request?.Referencia ?? compra.NumeroFactura,
                        Notas = $"Pago total Fact. {compra.NumeroFactura}"
                    }, compra.EmpresaId, usuarioId, usuarioNombre);
                    return Ok(new MotorAsientosResponse
                    {
                        Generada = true,
                        AsientoId = resUnificado.AsientoId,
                        NumeroComprobante = resUnificado.NumeroComprobante,
                        TotalDebe = resUnificado.MontoPagadoBs,
                        TotalHaber = resUnificado.MontoPagadoBs,
                        Mensaje = "Pago total de factura y cuenta por pagar contabilizados."
                    });
                }

                var respuesta = await _motor.GenerarAsientoPagoCompraAsync(compra, fecha, usuarioId);
                if (!respuesta.Generada)
                    return BadRequest(new { message = respuesta.Mensaje, advertencia = respuesta.Advertencia });
                return Ok(respuesta);
            }
            catch (InvalidOperationException ex)
            {
                return BadRequest(new { message = ex.Message });
            }
        }

        /// <summary>Id real del usuario autenticado (auditoría y comprobantes).</summary>
        private Task<int> ObtenerUsuarioIdAsync()
        {
            var usuarioId = _access.GetUsuarioId(User)
                ?? throw new ForbiddenAccessException("Token sin usuario válido.");
            return Task.FromResult(usuarioId);
        }

        // ==========================================================
        // ACTUALIZADO: AHORA GUARDA PRECIO 1, 2 Y 3
        // ==========================================================
        [HttpPost("confirmar-precios")]
        public async Task<IActionResult> ConfirmarPrecios(
            [FromBody] List<ConfirmarPrecioDto> propuestas,
            [FromQuery] int empresaId)
        {
            if (empresaId <= 0)
                return BadRequest(new { message = "empresaId es obligatorio y debe ser mayor que cero." });
            await _access.ValidarAccesoYRolAsync(User, empresaId, "AdminEmpresa", "AlmacenCompras");
            if (propuestas == null || !propuestas.Any()) 
                return BadRequest("No hay propuestas para procesar.");

            try
            {
                var tasaActual = await _context.TasaDeCambio
                    .Where(t => t.MonedaOrigen == "USD" && t.MonedaDestino == "VES"
                        && (t.EmpresaId == empresaId || t.EmpresaId == null))
                    .OrderByDescending(t => t.EmpresaId == empresaId)
                    .ThenByDescending(t => t.FechaVigencia)
                    .Select(t => t.Tasa)
                    .FirstOrDefaultAsync();

                foreach (var item in propuestas)
                {
                    var unidad = await _context.ProductosUnidad
                        .Include(u => u.Producto)
                        .FirstOrDefaultAsync(u => u.IdProductoUnidad == item.IdProductoUnidad
                            && u.Producto.EmpresaId == empresaId);
                    if (unidad == null)
                        return BadRequest($"La unidad {item.IdProductoUnidad} no pertenece a la empresa autorizada.");
                    if (unidad != null)
                    {
                        // VERIFICACIÓN DE PERTENENCIA MULTIEMPRESA: la unidad debe
                        // corresponder a un producto de una empresa a la que el
                        // usuario autenticado tenga acceso activo.
                        var producto = unidad.Producto;
                        if (producto != null)
                        {
                            if (producto.EmpresaId != empresaId)
                                return BadRequest($"El producto de la unidad {item.IdProductoUnidad} no pertenece a la empresa autorizada.");
                        }

                        // Actualizar Valores Base (USD)
                        unidad.CostoUnitarioMonedaBase = item.NuevoCostoBase;
                        unidad.PrecioMonedaBase = item.NuevoPrecioBase;
                        unidad.Precio2MonedaBase = item.NuevoPrecio2Base;
                        unidad.Precio3MonedaBase = item.NuevoPrecio3Base;

                        // ACTUALIZACIÓN DE TASAS: Sincronizar con la moneda extranjera (VES)
                        if (tasaActual > 0)
                        {
                            unidad.CostoUnitarioMonedaExt = item.NuevoCostoBase * tasaActual;
                            unidad.PrecioMonedaExt = item.NuevoPrecioBase * tasaActual;
                            unidad.Precio2MonedaExt = (item.NuevoPrecio2Base) * tasaActual;
                            unidad.Precio3MonedaExt = (item.NuevoPrecio3Base) * tasaActual;
                        }

                        _context.Entry(unidad).State = EntityState.Modified;
                    }
                }

                await _context.SaveChangesAsync();
                return Ok(new { message = "Precios y costos actualizados con éxito." });
            }
            catch (Exception ex)
            {
                return BadRequest(new { message = $"Error al actualizar precios: {ex.Message}" });
            }
        }
    }

    // ==========================================================
    // DTO ACTUALIZADO: INCLUYE LOS 3 PRECIOS
    // ==========================================================
    public class ConfirmarPrecioDto
    {
        public int IdProductoUnidad { get; set; }
        public decimal NuevoCostoBase { get; set; }
        public decimal NuevoPrecioBase { get; set; }  // Mapea al Precio 1
        public decimal NuevoPrecio2Base { get; set; } // Mapea al Precio 2
        public decimal NuevoPrecio3Base { get; set; } // Mapea al Precio 3
    }

    /// <summary>Solicitud de registro de pago de una factura de compra a crédito.</summary>
    public class RegistrarPagoCompraRequest
    {
        /// <summary>Fecha del pago (default = hoy); debe caer en un periodo contable abierto.</summary>
        public DateTime? Fecha { get; set; }
        public int? CuentaBancariaId { get; set; }
        public int? CuentaCajaBancoId { get; set; }
        public string? Referencia { get; set; }
    }
}