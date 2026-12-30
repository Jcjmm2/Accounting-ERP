using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using System.Security.Claims;
using Tyted.API.Data;
using Tyted.API.Helpers;
using Tyted.API.Models;
using Tyted.API.Models.DTOs;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.Configuration;
using Tyted.API.Services;
using Tyted.API.Services.ImprentaDigital;

namespace Tyted.API.Controllers
{
    [Route("api/[controller]")]
    [ApiController]
    [Authorize]
    public class VentasController : ControllerBase
    {
        private readonly VentaService _ventaService;
        private readonly TytedContext _context;
        // Motor de asientos automáticos: genera el comprobante contable de la
        // venta (integración administrativo-contable, plan BE-F4).
        private readonly MotorAsientosAutomaticos _motor;
        private readonly EmpresaAccessService _access;
        private readonly LibroVentasService _libroVentas;
        private readonly ImprentaDigitalService? _imprentaService;
        private readonly ReporteCajaService _reporteCajaService;
        private readonly IConfiguration? _config;

        public VentasController(
            VentaService ventaService,
            TytedContext context,
            MotorAsientosAutomaticos motor,
            EmpresaAccessService access,
            LibroVentasService? libroVentas = null,
            ImprentaDigitalService? imprentaService = null,
            ReporteCajaService? reporteCajaService = null,
            IConfiguration? config = null)
        {
            _ventaService = ventaService;
            _context = context;
            _motor = motor;
            _access = access;
            _libroVentas = libroVentas ?? new LibroVentasService(context);
            _imprentaService = imprentaService;
            _reporteCajaService = reporteCajaService ?? new ReporteCajaService(context);
            _config = config;
        }
        // --- GESTIÓN DE VENTAS ---

        [HttpGet("libro-ventas")]
        public async Task<ActionResult<LibroVentasResponseDto>> GetLibroVentas(
            [FromQuery] int empresaId,
            [FromQuery] DateTime fechaInicio,
            [FromQuery] DateTime fechaFin)
        {
            if (empresaId <= 0)
                return BadRequest(new { message = "empresaId es obligatorio y debe ser mayor que cero." });
            if (fechaInicio == default || fechaFin == default)
                return BadRequest(new { message = "fechaInicio y fechaFin son obligatorios." });

            await _access.ValidarAccesoYRolAsync(User, empresaId,
                "AdminEmpresa", "Contador", "Auditor");

            var libro = await _libroVentas.GenerarLibroVentasAsync(empresaId, fechaInicio, fechaFin);
            return Ok(libro);
        }

        [HttpGet]
        public async Task<ActionResult<IEnumerable<Venta>>> GetVentas(
            [FromQuery] DateTime? fechaInicio,
            [FromQuery] DateTime? fechaFin,
            [FromQuery] int empresaId,
            [FromQuery] string? origen)
        {
            if (empresaId <= 0)
                return BadRequest(new { message = "empresaId es obligatorio y debe ser mayor que cero." });

            await _access.ValidarAccesoYRolAsync(User, empresaId,
                "AdminEmpresa", "Contador", "Auditor", "FacturacionCaja", "AlmacenCompras");

            // Filtros opcionales del Libro de Ventas fiscal: rango del periodo
            // contable activo, aislamiento multiempresa y origen del documento
            // ("POS" para el historial del caja, sin parámetros = todas).
            var ventasFiltradas = await _ventaService.ObtenerFiltradasAsync(fechaInicio, fechaFin, empresaId, origen);
            return Ok(ventasFiltradas);
        }

        /// <summary>
        /// Alta de venta desde el módulo FISCAL (Origen='Fiscal'): SIN sesión de
        /// caja, SIN descuento de stock y SIN kardex — no afecta el POS ni la
        /// gestión de inventario. Los totales se recalculan en servidor.
        /// </summary>
        [HttpPost("fiscal")]
        public async Task<IActionResult> CrearVentaFiscal([FromBody] CrearVentaFiscalDto solicitud)
        {
            if (solicitud is null)
                return BadRequest(new { message = "El cuerpo de la petición no es una venta válida." });

            if (solicitud.EmpresaId <= 0)
                return BadRequest(new { message = "empresaId es obligatorio y debe ser mayor que cero." });
            await _access.ValidarAccesoYRolAsync(User, solicitud.EmpresaId, "AdminEmpresa", "Contador");
            if (!solicitud.EsFormaLibreAnulada
                && !string.IsNullOrWhiteSpace(solicitud.NumeroFactura)
                && !await PuedeGestionarNumeroFacturaManualAsync(solicitud.EmpresaId))
            {
                return BadRequest(new { message = "En empresas con perfil Clínica, solo usuarios con rol Contador o AdministradorSistema pueden asignar manualmente el N° de Factura." });
            }
            solicitud.Usuario = ObtenerUsuarioAutenticado();

            try
            {
                var creada = await _ventaService.CrearVentaFiscalAsync(solicitud, await ObtenerUsuarioIdAsync());
                return Ok(creada);
            }
            catch (Exception ex)
            {
                return BadRequest(new { message = ex.Message });
            }
        }

        [HttpPost]
        public async Task<IActionResult> RegistrarVenta([FromBody] Venta venta)
        {
            if (venta is null)
                return BadRequest("El cuerpo de la petición no es una venta válida.");

            if (venta.EmpresaId <= 0)
                return BadRequest("empresaId es obligatorio y debe ser mayor que cero.");
            await _access.ValidarAccesoYRolAsync(User, venta.EmpresaId, "AdminEmpresa", "FacturacionCaja");

            string? usuarioActual = ObtenerUsuarioAutenticado();
            if (string.IsNullOrWhiteSpace(usuarioActual))
                return Unauthorized("No se pudo identificar al usuario.");

            // Auditoría desde JWT: se ignora cualquier usuario enviado en el body.
            venta.Usuario = usuarioActual;

            var caja = await _context.CajaSesiones
                .FirstOrDefaultAsync(c => c.IsAbierta
                    && c.EmpresaId == venta.EmpresaId
                    && c.Usuario == usuarioActual);

            if (caja == null)
                return BadRequest($"OPERACIÓN DENEGADA: El usuario {usuarioActual} no tiene una sesión de caja abierta en esta empresa.");

            venta.CajaSesionId = caja.Id;

            if (venta.TasaDeCambio <= 0)
                return BadRequest("La tasa de cambio debe ser mayor que cero.");

            if (venta.ClienteId <= 0)
                return BadRequest("El cliente fiscal seleccionado no es válido para esta empresa.");

            var clienteExiste = await _context.Clientes
                .AsNoTracking()
                .AnyAsync(c => c.Id == venta.ClienteId && c.EmpresaId == venta.EmpresaId);
            if (!clienteExiste)
                return BadRequest("El cliente fiscal seleccionado no es válido para esta empresa.");

            if (venta.FechaVenta == default)
                venta.FechaVenta = DateHelper.GetVenezuelaTime();

            venta.UsaTasaHistoricaOrigen = venta.UsaTasaHistoricaOrigen || venta.UsarTasaHistoricaOrigen;
            if (venta.NotaCreditoReemplazoId.HasValue && venta.NotaCreditoReemplazoId.Value > 0)
            {
                var ncOrig = await _context.Ventas
                    .AsNoTracking()
                    .Include(n => n.FacturaOrigen)
                    .FirstOrDefaultAsync(n => n.VentaId == venta.NotaCreditoReemplazoId.Value && n.EmpresaId == venta.EmpresaId);
                if (ncOrig == null
                    || !string.Equals(ncOrig.TipoDocumento, "NC", StringComparison.OrdinalIgnoreCase)
                    || ncOrig.IsAnulada
                    || !string.Equals(ncOrig.DestinoExcedenteNC, "DEVOLUCION_CAJA_CONTADO", StringComparison.OrdinalIgnoreCase))
                {
                    return BadRequest("La Nota de Crédito seleccionada para re-facturación no es válida o no generó devolución a caja.");
                }

                var yaConsumida = await _context.Ventas.AsNoTracking()
                    .AnyAsync(v => v.EmpresaId == venta.EmpresaId && !v.IsAnulada && v.NotaCreditoReemplazoId == ncOrig.VentaId);
                if (yaConsumida)
                    return BadRequest($"La Nota de Crédito #{ncOrig.NumeroFactura} ya fue consumida por otra re-facturación.");

                if (venta.UsaTasaHistoricaOrigen)
                {
                    var fechaHoyVen = FechaVenezuelaHelper.HoyVenezuela();
                    var fechaOrigVen = DateOnly.FromDateTime(ncOrig.FacturaOrigen?.FechaVenta ?? ncOrig.FechaVenta);
                    if (fechaHoyVen != fechaOrigVen)
                    {
                        try
                        {
                            venta.SupervisorAutorizadorTasa = await SupervisorAuthHelper.ValidarAutorizacionSupervisorAsync(
                                _context,
                                _access,
                                venta.EmpresaId,
                                User,
                                venta.ClaveSupervisor,
                                venta.UsernameSupervisor,
                                "Se requiere autorización de supervisor (AdminEmpresa o AdministradorSistema) para re-facturar con tasa histórica de una fecha anterior.");
                        }
                        catch (InvalidOperationException ex)
                        {
                            return BadRequest(ex.Message);
                        }
                    }

                    if (ncOrig.TasaDeCambio > 0m)
                    {
                        venta.TasaDeCambio = ncOrig.TasaDeCambio;
                        venta.TasaDia = ncOrig.TasaDeCambio;
                    }
                }
            }

            // Validación de período contable (mensual/anual): si existe y está cerrado, 400.
            var periodoMensual = await _context.PeriodosContables
                .AsNoTracking()
                .FirstOrDefaultAsync(p => p.EmpresaId == venta.EmpresaId
                    && p.Anio == venta.FechaVenta.Year
                    && p.Mes == venta.FechaVenta.Month);
            if (periodoMensual != null && (periodoMensual.Cerrado || string.Equals(periodoMensual.Estado, "Cerrado", StringComparison.OrdinalIgnoreCase)))
                return BadRequest("El período contable está cerrado.");

            try
            {
                await _access.ValidarPeriodoAbiertoAsync(venta.EmpresaId, venta.FechaVenta);
            }
            catch (InvalidOperationException)
            {
                return BadRequest("El período contable está cerrado.");
            }

            if (venta.Detalles == null || !venta.Detalles.Any())
                return BadRequest("La venta debe contener al menos un detalle.");

            if (!venta.EsCredito && venta.Pagos != null && venta.Pagos.Any())
            {
                var cuentaBancariaIdsPago = venta.Pagos
                    .Where(p => p.CuentaBancariaId.HasValue && p.CuentaBancariaId.Value > 0)
                    .Select(p => p.CuentaBancariaId!.Value)
                    .Distinct()
                    .ToList();
                if (cuentaBancariaIdsPago.Count > 0)
                {
                    var cuentasValidasBanco = await _context.CuentasBancarias
                        .AsNoTracking()
                        .Where(b => b.EmpresaId == venta.EmpresaId && cuentaBancariaIdsPago.Contains(b.Id))
                        .Select(b => b.Id)
                        .ToListAsync();
                    if (cuentasValidasBanco.Count != cuentaBancariaIdsPago.Count)
                        return BadRequest("Una o más cuentas bancarias seleccionadas en los pagos no pertenecen a esta empresa.");
                }

                foreach (var pago in venta.Pagos)
                {
                    var metodoNorm = (pago.MetodoPago ?? "").Trim().ToUpperInvariant();
                    if (metodoNorm == "TRANSFERENCIA")
                    {
                        if (!pago.CuentaBancariaId.HasValue || pago.CuentaBancariaId.Value <= 0)
                            return BadRequest("Cada pago por Transferencia requiere seleccionar el Banco Destino.");
                        if (string.IsNullOrWhiteSpace(pago.Referencia))
                            return BadRequest("Cada pago por Transferencia requiere ingresar el N° de Referencia.");
                    }
                }
            }

            var esMaquinaFiscalPost = string.Equals(venta.FormatoEmision?.Trim(), "MAQUINA_FISCAL", StringComparison.OrdinalIgnoreCase);
            if (!esMaquinaFiscalPost && !string.IsNullOrWhiteSpace(venta.NumeroControl))
            {
                var controlNorm = venta.NumeroControl.Trim();
                venta.NumeroControl = controlNorm;
                var controlDuplicado = await _context.Ventas
                    .AsNoTracking()
                    .AnyAsync(v => v.EmpresaId == venta.EmpresaId && v.NumeroControl == controlNorm);
                if (controlDuplicado)
                    return BadRequest($"El N° de control {controlNorm} ya fue utilizado en esta empresa.");
            }

            // Validación previa para honorarios por cuenta de terceros (Art. 10 LIVA)
            if (venta.Detalles.Any(d => d.EsCuentaDeTerceros))
            {
                var cuentaGenericaMedicos = await _context.ConceptosOperacionales
                    .AsNoTracking()
                    .Where(c => c.EmpresaId == venta.EmpresaId
                        && c.TipoOperacion == "SISTEMA"
                        && c.NombreConcepto == "HONORARIOS_MEDICOS_POR_PAGAR")
                    .Select(c => c.CuentaContable)
                    .FirstOrDefaultAsync();
                if (string.IsNullOrWhiteSpace(cuentaGenericaMedicos))
                    cuentaGenericaMedicos = "2.1.1.1.08";

                var medicosIds = venta.Detalles
                    .Where(d => d.EsCuentaDeTerceros && d.MedicoId.HasValue)
                    .Select(d => d.MedicoId!.Value)
                    .Distinct()
                    .ToList();

                var medicosEmpresa = await _context.Medicos
                    .AsNoTracking()
                    .Where(m => m.EmpresaId == venta.EmpresaId && medicosIds.Contains(m.Id))
                    .ToDictionaryAsync(m => m.Id);

                var cuentasPasivoEmpresa = await _context.CuentasContables
                    .AsNoTracking()
                    .Where(c => c.EmpresaId == venta.EmpresaId && c.Activa && c.EsMovimiento)
                    .Select(c => c.CodigoCuenta)
                    .ToListAsync();
                var setCuentasValidas = new HashSet<string>(cuentasPasivoEmpresa, StringComparer.OrdinalIgnoreCase);

                foreach (var detalle in venta.Detalles.Where(d => d.EsCuentaDeTerceros))
                {
                    if (!detalle.MedicoId.HasValue || detalle.MedicoId.Value <= 0)
                        return BadRequest("Toda línea de honorario por cuenta de terceros debe especificar un médico válido.");

                    if (!medicosEmpresa.TryGetValue(detalle.MedicoId.Value, out var medico))
                        return BadRequest($"El médico (ID {detalle.MedicoId.Value}) no existe o no pertenece a esta empresa.");

                    var cuentaPasivo = !string.IsNullOrWhiteSpace(medico.CuentaContablePasivo)
                        ? medico.CuentaContablePasivo.Trim()
                        : cuentaGenericaMedicos.Trim();

                    if (string.IsNullOrWhiteSpace(cuentaPasivo) || !setCuentasValidas.Contains(cuentaPasivo))
                        return BadRequest($"El médico {medico.NombreCompleto} no tiene una cuenta contable de pasivo válida ({cuentaPasivo}) en el plan de cuentas de la empresa.");
                }
            }

            // La moneda fiscal Bs. se calcula desde el precio unitario convertido
            // y redondeado, respetando la alícuota real de cada línea (0%, 8%, 16%, 31%).
            foreach (var detalle in venta.Detalles)
            {
                detalle.PrecioUnitarioMonedaExt = Math.Round(
                    detalle.PrecioUnitarioMonedaBase * venta.TasaDeCambio, 2, MidpointRounding.AwayFromZero);
                detalle.SubtotalLineaMonedaExt = Math.Round(
                    detalle.PrecioUnitarioMonedaExt * detalle.Cantidad, 2, MidpointRounding.AwayFromZero);
                detalle.IvaLineaMonedaExt = detalle.TasaIVA > 0m
                    ? Math.Round(detalle.SubtotalLineaMonedaExt * (detalle.TasaIVA / 100m), 2, MidpointRounding.AwayFromZero)
                    : 0m;
                detalle.TotalLineaMonedaExt = Math.Round(
                    detalle.SubtotalLineaMonedaExt + detalle.IvaLineaMonedaExt, 2, MidpointRounding.AwayFromZero);
            }

            venta.SubtotalMonedaExt = Math.Round(
                venta.Detalles.Sum(d => d.SubtotalLineaMonedaExt),
                2, MidpointRounding.AwayFromZero);
            venta.IvaMonedaExt = Math.Round(
                venta.Detalles
                    .Where(d => d.TasaIVA > 0m)
                    .GroupBy(d => Math.Round(d.TasaIVA, 2))
                    .Sum(g => Math.Round(g.Sum(d => d.SubtotalLineaMonedaExt) * (g.Key / 100m), 2, MidpointRounding.AwayFromZero)),
                2, MidpointRounding.AwayFromZero);
            venta.TotalMonedaExt = Math.Round(venta.SubtotalMonedaExt + venta.IvaMonedaExt, 2, MidpointRounding.AwayFromZero);

            venta.ValidarPreciosPos = true;
            var rolEfectivo = await _access.ObtenerRolEfectivoAsync(User, venta.EmpresaId);
            venta.UsuarioEsSupervisorPos =
                string.Equals(rolEfectivo, "AdminEmpresa", StringComparison.OrdinalIgnoreCase)
                || string.Equals(rolEfectivo, "Administrador", StringComparison.OrdinalIgnoreCase)
                || string.Equals(rolEfectivo, "AdministradorSistema", StringComparison.OrdinalIgnoreCase)
                || string.Equals(rolEfectivo, "SuperAdmin", StringComparison.OrdinalIgnoreCase);

            try
            {
                var nuevaVenta = await _ventaService.RegistrarVentaAsync(venta, await ObtenerUsuarioIdAsync());
                return Ok(nuevaVenta);
            }
            catch (InvalidOperationException ex)
            {
                return BadRequest(ex.Message);
            }
        }

        [HttpPost("prevalidar-fiscal")]
        public async Task<IActionResult> PrevalidarVentaFiscal([FromBody] Venta venta)
        {
            if (venta == null || venta.EmpresaId <= 0)
                return BadRequest(new { message = "EmpresaId es obligatorio." });

            await _access.ValidarAccesoYRolAsync(User, venta.EmpresaId, "AdminEmpresa", "Contador", "FacturacionCaja");

            try
            {
                var resultado = await _ventaService.PrevalidarVentaFiscalAsync(
                    venta,
                    await ObtenerUsuarioIdAsync(),
                    ObtenerUsuarioAutenticado());
                return Ok(resultado);
            }
            catch (InvalidOperationException ex)
            {
                return BadRequest(new { message = ex.Message });
            }
        }

        [HttpPost("registrar-anulada-fiscal")]
        public async Task<IActionResult> RegistrarAnuladaFiscal([FromBody] RegistrarAnuladaMaquinaFiscalDto dto)
        {
            if (dto == null || dto.EmpresaId <= 0)
                return BadRequest(new { message = "EmpresaId es obligatorio." });

            await _access.ValidarAccesoYRolAsync(User, dto.EmpresaId, "AdminEmpresa", "Contador", "FacturacionCaja");

            try
            {
                var creada = await _ventaService.RegistrarAnuladaMaquinaFiscalAsync(
                    dto,
                    await ObtenerUsuarioIdAsync(),
                    ObtenerUsuarioAutenticado());
                return Ok(creada);
            }
            catch (InvalidOperationException ex)
            {
                return BadRequest(new { message = ex.Message });
            }
        }

        [HttpGet("{id}/pdf-digital")]
        public async Task<IActionResult> DescargarPdfDigital(int id, [FromQuery] int empresaId, CancellationToken ct)
        {
            if (empresaId <= 0)
                return BadRequest(new { message = "empresaId es obligatorio." });

            await _access.ValidarAccesoYRolAsync(User, empresaId,
                "AdminEmpresa", "Contador", "Auditor", "FacturacionCaja");

            if (_imprentaService == null)
                return StatusCode(500, new { message = "Servicio de Imprenta Digital no disponible." });

            try
            {
                var res = await _imprentaService.DescargarPdfOficialAsync(id, empresaId, ct);
                if (!res.Exitoso || res.PdfBytes == null || res.PdfBytes.Length == 0)
                    return BadRequest(new { message = res.Mensaje ?? "No se pudo descargar el PDF oficial de TFHKA.", codigoRespuestaApi = res.CodigoRespuestaApi });

                return File(res.PdfBytes, "application/pdf", res.FileName ?? $"Documento_{id}.pdf");
            }
            catch (InvalidOperationException ex)
            {
                return BadRequest(new { message = ex.Message });
            }
        }

        [HttpGet("{id}/documento-clinico")]
        public async Task<ActionResult<DocumentoClinicoDto>> GetDocumentoClinico(
            int id,
            [FromQuery] int empresaId,
            [FromQuery] bool forzarResumen = false)
        {
            if (empresaId <= 0)
                return BadRequest(new { message = "empresaId es obligatorio y debe ser mayor que cero." });

            await _access.ValidarAccesoYRolAsync(User, empresaId,
                "AdminEmpresa", "Contador", "Auditor", "FacturacionCaja", "AlmacenCompras");

            var venta = await _context.Ventas
                .AsNoTracking()
                .Include(v => v.Cliente)
                .Include(v => v.Detalles)
                .Include(v => v.Pagos)
                .Include(v => v.FacturaOrigen)
                .Include(v => v.NotaRevertida)
                .FirstOrDefaultAsync(v => v.VentaId == id && v.EmpresaId == empresaId);

            if (venta == null)
                return NotFound(new { message = "Factura no encontrada en esta empresa." });

            var medicoIds = venta.Detalles
                .Where(d => d.MedicoId.HasValue && d.MedicoId.Value > 0)
                .Select(d => d.MedicoId!.Value)
                .ToList();
            if (venta.MedicoTratanteId.HasValue && venta.MedicoTratanteId.Value > 0)
                medicoIds.Add(venta.MedicoTratanteId.Value);

            var medicosMap = medicoIds.Count > 0
                ? await _context.Medicos
                    .AsNoTracking()
                    .Where(m => m.EmpresaId == empresaId && medicoIds.Contains(m.Id))
                    .ToDictionaryAsync(m => m.Id)
                : new Dictionary<int, Medico>();

            var codigosProd = venta.Detalles
                .Where(d => !string.IsNullOrWhiteSpace(d.CodigoProd))
                .Select(d => d.CodigoProd.Trim())
                .Distinct()
                .ToList();

            var productosList = codigosProd.Count > 0
                ? await _context.Productos
                    .AsNoTracking()
                    .Include(p => p.Categoria)
                    .Where(p => p.EmpresaId == empresaId && codigosProd.Contains(p.CodigoProd))
                    .ToListAsync()
                : new List<Producto>();

            var productosMap = productosList
                .GroupBy(p => p.CodigoProd.Trim(), StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

            var categoriasMap = await _context.Categorias
                .AsNoTracking()
                .Where(c => c.EmpresaId == empresaId)
                .ToDictionaryAsync(c => c.IdCategoria);

            var bancosIds = venta.Pagos
                .Where(p => p.CuentaBancariaId.HasValue && p.CuentaBancariaId.Value > 0)
                .Select(p => p.CuentaBancariaId!.Value)
                .Distinct()
                .ToList();

            var bancosMap = bancosIds.Count > 0
                ? await _context.CuentasBancarias
                    .AsNoTracking()
                    .Where(b => b.EmpresaId == empresaId && bancosIds.Contains(b.Id))
                    .ToDictionaryAsync(b => b.Id, b => b.Banco)
                : new Dictionary<int, string>();

            var anticipos = await _context.VentasAnticiposAplicados
                .AsNoTracking()
                .Where(a => a.EmpresaId == empresaId && a.VentaId == venta.VentaId)
                .OrderBy(a => a.Id)
                .Select(a => new DocumentoClinicoAnticipoDto
                {
                    AnticipoPacienteId = a.AnticipoPacienteId,
                    MontoUSD = a.MontoAplicadoUSD,
                    MontoVES = a.MontoAplicadoVES
                })
                .ToListAsync();

            var medicoTratanteNombre = venta.MedicoTratanteId.HasValue
                && medicosMap.TryGetValue(venta.MedicoTratanteId.Value, out var medTrat)
                ? medTrat.NombreCompleto
                : null;

            string? snapshotJson = venta.SnapshotFiscalJson;
            if (string.IsNullOrWhiteSpace(snapshotJson) && (venta.EmisionResumidaClinica || forzarResumen))
            {
                var snapshotReconstruido = await _ventaService.ConstruirSnapshotFiscalClinicoAsync(
                    venta, productosMap, categoriasMap, medicosMap);
                snapshotJson = System.Text.Json.JsonSerializer.Serialize(snapshotReconstruido);
            }

            var dto = new DocumentoClinicoDto
            {
                VentaId = venta.VentaId,
                EmpresaId = venta.EmpresaId,
                TipoDocumento = string.IsNullOrWhiteSpace(venta.TipoDocumento) ? "FAC" : venta.TipoDocumento,
                EstadoFiscal = string.IsNullOrWhiteSpace(venta.EstadoFiscal)
                    ? (venta.IsAnulada ? "ANULADA_FISICA" : "EMITIDA")
                    : venta.EstadoFiscal,
                FacturaOrigenId = venta.FacturaOrigenId,
                NotaRevertidaId = venta.NotaRevertidaId,
                NotaRevertidaNumero = venta.NotaRevertida?.NumeroFactura,
                TipoAjuste = venta.TipoAjuste,
                MotivoAjuste = venta.MotivoAjuste,
                EsDiferencialCambiario = venta.EsDiferencialCambiario,
                FacturaAfectada = venta.FacturaOrigen != null ? new FacturaAfectadaResumenDto
                {
                    VentaId = venta.FacturaOrigen.VentaId,
                    NumeroFactura = venta.FacturaOrigen.NumeroFactura,
                    NumeroControl = venta.FacturaOrigen.NumeroControl,
                    FechaVenta = venta.FacturaOrigen.FechaVenta,
                    TotalMonedaBase = venta.FacturaOrigen.TotalMonedaBase,
                    TotalMonedaExt = venta.FacturaOrigen.TotalMonedaExt,
                    TasaDeCambio = venta.FacturaOrigen.TasaDeCambio
                } : null,
                NumeroFactura = venta.NumeroFactura,
                NumeroControl = venta.NumeroControl,
                FormatoEmision = string.IsNullOrWhiteSpace(venta.FormatoEmision) ? "FORMA_LIBRE" : venta.FormatoEmision,
                EstadoTimbradoDigital = venta.EstadoTimbradoDigital,
                MensajeTimbradoDigital = await _context.DocumentosDigitalesLogs
                    .AsNoTracking()
                    .Where(l => l.VentaId == venta.VentaId && l.EmpresaId == venta.EmpresaId)
                    .OrderByDescending(l => l.Id)
                    .Select(l => l.MensajeRespuesta)
                    .FirstOrDefaultAsync(),
                EstadoCorreoDigital = await _context.DocumentosDigitalesLogs
                    .AsNoTracking()
                    .Where(l => l.VentaId == venta.VentaId && l.EmpresaId == venta.EmpresaId)
                    .OrderByDescending(l => l.Id)
                    .Select(l => l.EstadoCorreo)
                    .FirstOrDefaultAsync(),
                FechaVenta = venta.FechaVenta,
                TasaDeCambio = venta.TasaDeCambio,
                IsAnulada = venta.IsAnulada,
                ObservacionAnulacion = venta.ObservacionAnulacion,
                EmisionResumidaClinica = venta.EmisionResumidaClinica || forzarResumen,
                SnapshotFiscalJson = snapshotJson,
                SubtotalMonedaBase = venta.SubtotalMonedaBase,
                IvaMonedaBase = venta.IvaMonedaBase,
                TotalMonedaBase = venta.TotalMonedaBase,
                SubtotalMonedaExt = venta.SubtotalMonedaExt,
                IvaMonedaExt = venta.IvaMonedaExt,
                TotalMonedaExt = venta.TotalMonedaExt,
                AplicaIgtf = venta.AplicaIgtf,
                BaseIgtfMonedaBase = venta.BaseIgtfMonedaBase,
                BaseIgtfMonedaExt = venta.BaseIgtfMonedaExt,
                PorcentajeIgtf = venta.PorcentajeIgtf,
                MontoIgtfMonedaBase = venta.MontoIgtfMonedaBase,
                MontoIgtfMonedaExt = venta.MontoIgtfMonedaExt,
                TotalAPagarMonedaBase = venta.TotalAPagarMonedaBase > 0m ? venta.TotalAPagarMonedaBase : venta.TotalMonedaBase,
                TotalAPagarMonedaExt = venta.TotalAPagarMonedaExt > 0m ? venta.TotalAPagarMonedaExt : venta.TotalMonedaExt,
                EsCredito = venta.EsCredito,
                EsVentaMixta = venta.EsVentaMixta,
                EsVentaCashea = venta.EsVentaCashea,
                FinanciadorTipo = venta.FinanciadorTipo,
                NumeroOrdenCashea = venta.NumeroOrdenCashea,
                MontoFinanciadoCasheaUSD = venta.MontoFinanciadoCasheaUSD,
                PacienteId = venta.PacienteId,
                Paciente = venta.Paciente,
                CedulaHistoria = venta.CedulaHistoria,
                MedicoTratanteId = venta.MedicoTratanteId,
                MedicoTratanteNombre = medicoTratanteNombre,
                NumeroCartaAval = venta.NumeroCartaAval,
                Cliente = venta.Cliente != null ? new DocumentoClinicoClienteDto
                {
                    Id = venta.Cliente.Id,
                    Nombre = venta.Cliente.Nombre,
                    Rif = venta.Cliente.Rif,
                    Direccion = venta.Cliente.Direccion,
                    Telefono = venta.Cliente.Telefono
                } : null,
                Pagos = venta.Pagos.Select(p => new DocumentoClinicoPagoDto
                {
                    MetodoPago = p.MetodoPago,
                    MontoMonedaBase = p.MontoMonedaBase,
                    MontoMonedaExt = p.MontoMonedaExt,
                    TasaDeCambio = p.TasaDeCambio,
                    CuentaBancariaId = p.CuentaBancariaId,
                    BancoNombre = p.CuentaBancariaId.HasValue && bancosMap.TryGetValue(p.CuentaBancariaId.Value, out var bNom) ? bNom : null,
                    Referencia = p.Referencia
                }).ToList(),
                AplicacionesAnticipo = anticipos,
                Detalles = venta.Detalles
                    .OrderBy(d => d.IdDetalle)
                    .Select(d =>
                    {
                        var codigoLimpio = (d.CodigoProd ?? string.Empty).Trim();
                        var prod = !string.IsNullOrWhiteSpace(codigoLimpio) && productosMap.TryGetValue(codigoLimpio, out var pFound)
                            ? pFound
                            : null;
                        Categoria? catProd = prod?.Categoria;
                        if (catProd == null && prod != null && categoriasMap.TryGetValue(prod.IdCategoria, out var catFound))
                            catProd = catFound;

                        var med = d.MedicoId.HasValue && medicosMap.TryGetValue(d.MedicoId.Value, out var m) ? m : null;
                        var esTerceros = d.EsCuentaDeTerceros
                            || string.Equals(d.NaturalezaItem, "HONORARIO", StringComparison.OrdinalIgnoreCase)
                            || string.Equals(prod?.NaturalezaItem, "HONORARIO", StringComparison.OrdinalIgnoreCase);

                        var heredaDescartable = (catProd?.EsInsumoDescartable ?? false)
                            || string.Equals(catProd?.ModoImpresionFiscal, "INTEGRADO_A_SERVICIO", StringComparison.OrdinalIgnoreCase);

                        var (catDef, descDef) = esTerceros
                            ? ("HONORARIOS_TERCEROS", false)
                            : ClasificacionFiscalClinicaHelper.Resolver(
                                d.CategoriaFiscalClinica ?? prod?.CategoriaFiscalClinica,
                                d.EsInsumoDescartable || (prod?.EsInsumoDescartable ?? false) || heredaDescartable,
                                d.NaturalezaItem ?? prod?.NaturalezaItem,
                                d.TasaIVA,
                                esTerceros || !string.Equals(d.NaturalezaItem ?? prod?.NaturalezaItem, "PRODUCTO", StringComparison.OrdinalIgnoreCase));

                        var snapLimpio = (d.DescripcionSnapshot ?? string.Empty).Trim();
                        var fiscalLimpio = (d.DescripcionFiscal ?? string.Empty).Trim();
                        var prodDescLimpia = (prod?.Descripcion ?? string.Empty).Trim();
                        string descReal;
                        if (!string.IsNullOrWhiteSpace(snapLimpio) && !string.Equals(snapLimpio, codigoLimpio, StringComparison.OrdinalIgnoreCase))
                            descReal = snapLimpio;
                        else if (!string.IsNullOrWhiteSpace(prodDescLimpia))
                            descReal = prodDescLimpia;
                        else if (!string.IsNullOrWhiteSpace(fiscalLimpio) && !string.Equals(fiscalLimpio, codigoLimpio, StringComparison.OrdinalIgnoreCase))
                            descReal = fiscalLimpio;
                        else
                            descReal = !string.IsNullOrWhiteSpace(codigoLimpio) ? codigoLimpio : "Ítem";

                        var modoImp = esTerceros
                            ? "DETALLADO"
                            : (string.IsNullOrWhiteSpace(catProd?.ModoImpresionFiscal) ? "AGRUPADO_CATEGORIA" : catProd!.ModoImpresionFiscal);
                        Categoria? catPadre = catProd?.CategoriaPadreFiscalId.HasValue == true
                            && categoriasMap.TryGetValue(catProd.CategoriaPadreFiscalId.Value, out var cp)
                            ? cp
                            : null;

                        return new DocumentoClinicoDetalleDto
                        {
                            IdDetalle = d.IdDetalle,
                            CodigoProd = d.CodigoProd,
                            IdProductoUnidad = d.IdProductoUnidad,
                            Descripcion = descReal,
                            DescripcionSnapshot = descReal,
                            NombreUnidad = d.NombreUnidad,
                            Cantidad = d.Cantidad,
                            TasaIVA = d.TasaIVA,
                            PrecioUnitarioMonedaBase = d.PrecioUnitarioMonedaBase,
                            SubtotalLineaMonedaBase = d.SubtotalLineaMonedaBase,
                            TotalLineaMonedaBase = d.TotalLineaMonedaBase,
                            PrecioUnitarioMonedaExt = d.PrecioUnitarioMonedaExt,
                            SubtotalLineaMonedaExt = d.SubtotalLineaMonedaExt,
                            IvaLineaMonedaExt = d.IvaLineaMonedaExt,
                            TotalLineaMonedaExt = d.TotalLineaMonedaExt,
                            NaturalezaItem = d.NaturalezaItem,
                            CategoriaFiscalClinica = catDef,
                            CategoriaId = catProd?.IdCategoria ?? prod?.IdCategoria,
                            CategoriaNombre = catProd?.Nombre,
                            ModoImpresionFiscal = modoImp,
                            EtiquetaFiscalResumen = catProd?.EtiquetaFiscalResumen,
                            CategoriaPadreFiscalId = catProd?.CategoriaPadreFiscalId,
                            CategoriaPadreNombre = catPadre?.Nombre,
                            CategoriaPadreEtiqueta = catPadre?.EtiquetaFiscalResumen,
                            EsInsumoDescartable = descDef,
                            EsCuentaDeTerceros = esTerceros,
                            MedicoId = d.MedicoId,
                            MedicoNombre = d.MedicoNombre ?? med?.NombreCompleto,
                            MedicoRif = d.MedicoRif ?? med?.Rif,
                            MedicoEspecialidad = med?.Especialidad,
                            DetalleOrigenId = d.DetalleOrigenId
                        };
                    })
                    .ToList()
            };

            return Ok(dto);
        }

        [HttpGet("{id}/saldos-ajuste")]
        public async Task<ActionResult<SaldoAjusteFacturaDto>> GetSaldosAjusteFactura(
            int id,
            [FromQuery] int empresaId)
        {
            if (empresaId <= 0)
                return BadRequest(new { message = "empresaId es obligatorio." });
            await _access.ValidarAccesoYRolAsync(User, empresaId,
                "AdminEmpresa", "Contador", "Auditor", "FacturacionCaja");

            try
            {
                var saldos = await _ventaService.ObtenerSaldosAjusteFacturaAsync(id, empresaId, ObtenerUsuarioAutenticado());
                return Ok(saldos);
            }
            catch (InvalidOperationException ex)
            {
                return BadRequest(new { message = ex.Message });
            }
        }

        [HttpPost("notas-ajuste")]
        public async Task<IActionResult> EmitirNotaAjuste([FromBody] CrearNotaAjusteVentaDto dto)
        {
            if (dto == null || dto.EmpresaId <= 0 || dto.FacturaOrigenId <= 0)
                return BadRequest(new { message = "EmpresaId y FacturaOrigenId son obligatorios." });

            await _access.ValidarAccesoYRolAsync(User, dto.EmpresaId,
                "AdminEmpresa", "Contador", "FacturacionCaja");
            await _access.ValidarPeriodoAbiertoAsync(dto.EmpresaId, DateHelper.GetVenezuelaTime());

            try
            {
                string? supervisor = null;
                var esNc = string.Equals(dto.TipoDocumento, "NC", StringComparison.OrdinalIgnoreCase);
                if (esNc)
                {
                    var saldos = await _ventaService.ObtenerSaldosAjusteFacturaAsync(dto.FacturaOrigenId, dto.EmpresaId);
                    var requiereSupervisor = saldos.TieneLoteCasheaCerrado;
                    if (!requiereSupervisor && saldos.TieneHonorariosLiquidados)
                    {
                        var esTotal = string.Equals(dto.TipoAjuste, "ANULACION_TOTAL", StringComparison.OrdinalIgnoreCase);
                        var idsTocados = dto.Lineas?.Where(l => l.DetalleOrigenId.HasValue).Select(l => l.DetalleOrigenId!.Value).ToHashSet()
                            ?? new HashSet<int>();
                        requiereSupervisor = saldos.Detalles.Any(d =>
                            d.EsCuentaDeTerceros
                            && d.EstaLiquidadoMedico
                            && (esTotal || idsTocados.Contains(d.IdDetalle)));
                    }

                    if (requiereSupervisor || !string.IsNullOrWhiteSpace(dto.ClaveSupervisor))
                    {
                        supervisor = await SupervisorAuthHelper.ValidarAutorizacionSupervisorAsync(
                            _context,
                            _access,
                            dto.EmpresaId,
                            User,
                            dto.ClaveSupervisor,
                            dto.UsernameSupervisor,
                            "Se requiere autorización de supervisor (AdminEmpresa o AdministradorSistema) para emitir una NC sobre honorarios ya liquidados o un Lote Cashea cerrado.");
                    }
                }

                var creada = await _ventaService.EmitirNotaAjusteAsync(
                    dto,
                    await ObtenerUsuarioIdAsync(),
                    ObtenerUsuarioAutenticado(),
                    supervisor);
                return Ok(creada);
            }
            catch (InvalidOperationException ex)
            {
                return BadRequest(new { message = ex.Message });
            }
            catch (Exception ex)
            {
                return StatusCode(500, new { message = ex.InnerException?.Message ?? ex.Message });
            }
        }

        [HttpPost("anular/{id}")]
        public async Task<IActionResult> AnularVenta(int id, [FromBody] AnularVentaFisicaDto? dto = null)
        {
            var venta = await _context.Ventas.FindAsync(id);
            if (venta == null) return NotFound(new { message = "La venta no existe." });

            await _access.ValidarAccesoYRolAsync(User, venta.EmpresaId, "AdminEmpresa", "Contador", "FacturacionCaja");
            await _access.ValidarPeriodoAbiertoAsync(venta.EmpresaId, venta.FechaVenta);

            var esTicketNoFiscal = !venta.EsDocumentoFiscal
                || string.Equals(venta.FormatoEmision, "TICKET_NO_FISCAL", StringComparison.OrdinalIgnoreCase)
                || string.Equals(venta.EstadoFiscal, "NO_FISCAL", StringComparison.OrdinalIgnoreCase);

            if (!esTicketNoFiscal && (dto == null || !dto.ConfirmacionDocumentoNoEntregado))
            {
                return BadRequest(new
                {
                    message = "La anulación física sin Nota de Crédito solo procede si confirma que la factura no salió de la clínica y conserva el original y todas sus copias físicas."
                });
            }

            try
            {
                string? supervisor = null;
                if (esTicketNoFiscal)
                {
                    supervisor = ObtenerUsuarioAutenticado();
                    await _ventaService.AnularVentaAsync(
                        id,
                        await ObtenerUsuarioIdAsync(),
                        false,
                        supervisor,
                        string.IsNullOrWhiteSpace(dto?.Motivo) ? "Anulación de Ticket No Fiscal" : dto!.Motivo);
                    return Ok(new { message = "Ticket No Fiscal anulado, inventario devuelto y caja/asiento revertidos con éxito." });
                }

                supervisor = await SupervisorAuthHelper.ValidarAutorizacionSupervisorAsync(
                    _context,
                    _access,
                    venta.EmpresaId,
                    User,
                    dto!.ClaveSupervisor,
                    dto.UsernameSupervisor,
                    "Se requiere autorización de supervisor (AdminEmpresa o AdministradorSistema) para anular físicamente una factura sin Nota de Crédito.");

                await _ventaService.AnularVentaAsync(
                    id,
                    await ObtenerUsuarioIdAsync(),
                    dto.ConfirmacionDocumentoNoEntregado,
                    supervisor,
                    dto.Motivo);
                var msgAnul = string.Equals(venta.FormatoEmision, "DIGITAL", StringComparison.OrdinalIgnoreCase)
                    ? $"Factura digital anulada ante TFHKA (autorizado por {supervisor}), stock devuelto y comprobante revertido con éxito."
                    : $"Factura anulada físicamente (autorizado por {supervisor}), stock devuelto y comprobante revertido con éxito.";
                return Ok(new { message = msgAnul });
            }
            catch (Exception ex)
            {
                return BadRequest(new { message = ex.Message });
            }
        }

        // --- LIBRO DE VENTAS FISCAL (SENIAT) ---

        /// <summary>
        /// Actualiza los campos fiscales del documento: tipo de transacción
        /// SENIAT (01-Registro, 02-Complemento, 03-Anulación) y N° Control.
        /// </summary>
        [HttpPut("{id}/fiscal")]
        public async Task<ActionResult<Venta>> ActualizarFiscalVenta(int id, [FromBody] ActualizarDocumentoFiscalDto dto)
        {
            var venta = await _context.Ventas.FirstOrDefaultAsync(v => v.VentaId == id);
            if (venta == null) return NotFound(new { message = "La venta no existe." });
            await _access.ValidarAccesoYRolAsync(User, venta.EmpresaId, "AdminEmpresa", "Contador");

            var tiposValidos = new[] { "01", "02", "03" };
            if (dto is null || string.IsNullOrWhiteSpace(dto.TipoTransaccion) || !tiposValidos.Contains(dto.TipoTransaccion))
                return BadRequest(new { message = "Tipo de transacción inválido. Use 01 (Registro), 02 (Complemento) o 03 (Anulación)." });

            var numeroControl = dto.NumeroControl?.Trim();
            if (venta.IsAnulada && string.IsNullOrWhiteSpace(numeroControl))
                return BadRequest(new { message = "El N° de Control es obligatorio para una Forma Libre anulada." });

            if (!string.IsNullOrWhiteSpace(numeroControl) && await _context.Ventas
                .AsNoTracking()
                .AnyAsync(v => v.EmpresaId == venta.EmpresaId
                    && v.VentaId != venta.VentaId
                    && v.NumeroControl != null
                    && v.NumeroControl.Trim() == numeroControl))
            {
                return BadRequest(new { message = $"El N° de control {numeroControl} ya fue utilizado en esta empresa." });
            }

            var numeroFacturaNuevo = dto.NumeroFactura?.Trim();
            if (!string.IsNullOrWhiteSpace(numeroFacturaNuevo)
                && !string.Equals(numeroFacturaNuevo, venta.NumeroFactura?.Trim(), StringComparison.Ordinal))
            {
                var esDocumentoFiscal = string.Equals(venta.Origen, "Fiscal", StringComparison.OrdinalIgnoreCase);
                if (!esDocumentoFiscal && !await PuedeGestionarNumeroFacturaManualAsync(venta.EmpresaId))
                {
                    return BadRequest(new { message = "Solo documentos del registro fiscal, empresas con perfil CONTABLE o usuarios Contador / AdministradorSistema pueden modificar el N° de Factura." });
                }

                if (!venta.IsAnulada && string.Equals(numeroFacturaNuevo, "S/N", StringComparison.OrdinalIgnoreCase))
                {
                    return BadRequest(new { message = "Las facturas activas no pueden quedar con N° de factura 'S/N'." });
                }

                if (!string.Equals(numeroFacturaNuevo, "S/N", StringComparison.OrdinalIgnoreCase)
                    && await _context.Ventas.AsNoTracking().AnyAsync(v =>
                        v.EmpresaId == venta.EmpresaId
                        && v.VentaId != venta.VentaId
                        && !v.IsAnulada
                        && v.NumeroFactura != null
                        && v.NumeroFactura.Trim().ToUpper() == numeroFacturaNuevo.ToUpper()))
                {
                    return BadRequest(new { message = $"El N° de factura {numeroFacturaNuevo} ya fue utilizado en una venta activa de esta empresa." });
                }

                venta.NumeroFactura = numeroFacturaNuevo;
            }

            using var transaction = await _context.Database.BeginTransactionAsync();
            try
            {
                if (dto.Fecha.HasValue && dto.Fecha.Value.Date != venta.FechaVenta.Date)
                {
                    if (!string.Equals(venta.Origen, "Fiscal", StringComparison.OrdinalIgnoreCase))
                    {
                        return BadRequest(new { message = "La fecha solo puede editarse en documentos declarativos del módulo fiscal; las ventas POS conservan su fecha de emisión." });
                    }

                    var nuevaFecha = dto.Fecha.Value.Date.AddHours(12);
                    await _context.ResolverPeriodoParaEdicionAsync(
                        venta.EmpresaId,
                        null,
                        dto.PeriodoFiscalId,
                        venta.FechaVenta,
                        nuevaFecha,
                        "la venta fiscal");

                    venta.FechaVenta = nuevaFecha;
                    if (venta.AsientoContableId.HasValue)
                    {
                        var usuarioId = await ObtenerUsuarioIdAsync();
                        await _motor.SincronizarFechaAsientoVentaAsync(venta, usuarioId);
                    }
                }

                venta.TipoTransaccion = venta.IsAnulada ? "03" : dto.TipoTransaccion;
                venta.NumeroControl = string.IsNullOrWhiteSpace(numeroControl) ? null : numeroControl;
                await _context.SaveChangesAsync();
                await transaction.CommitAsync();
                return Ok(venta);
            }
            catch (InvalidOperationException ex)
            {
                await transaction.RollbackAsync();
                return BadRequest(new { message = ex.Message });
            }
        }

        // --- INTEGRACIÓN CONTABLE (BE-F4): comprobante automático de la venta ---

        /// <summary>
        /// Genera el comprobante contable de la venta (partida doble) mediante el
        /// motor de asientos automáticos y vincula el asiento a la venta.
        /// Idempotente: si la venta ya tiene comprobante responde 400 con aviso.
        /// </summary>
        [HttpPost("{id}/contabilizar")]
        public async Task<ActionResult<MotorAsientosResponse>> ContabilizarVenta(int id)
        {
            var venta = await _context.Ventas
                .Include(v => v.Detalles)
                .FirstOrDefaultAsync(v => v.VentaId == id);
            if (venta == null) return NotFound(new { message = "La venta no existe." });
            await _access.ValidarAccesoYRolAsync(User, venta.EmpresaId, "AdminEmpresa", "Contador");

            if (venta.IsAnulada)
                return BadRequest(new { message = "No se genera comprobante contable para una Forma Libre anulada." });

            try
            {
                var usuarioId = await ObtenerUsuarioIdAsync();
                var respuesta = await _motor.GenerarAsientoVentaAsync(venta, usuarioId);
                // Generada=false: aviso (cuenta faltante o ya contabilizada), sin error
                return Ok(respuesta);
            }
            catch (InvalidOperationException ex)
            {
                return BadRequest(new { message = ex.Message });
            }
        }

        /// <summary>Extrae el username/identificador del usuario desde los Claims del JWT.</summary>
        private string? ObtenerUsuarioAutenticado()
        {
            return User.FindFirstValue(ClaimTypes.Name)
                ?? User.Identity?.Name
                ?? User.FindFirstValue("unique_name")
                ?? User.FindFirstValue(ClaimTypes.NameIdentifier);
        }

        /// <summary>Id real del usuario autenticado (auditoría y comprobantes).</summary>
        private Task<int> ObtenerUsuarioIdAsync()
        {
            var usuarioId = _access.GetUsuarioId(User)
                ?? throw new ForbiddenAccessException("Token sin usuario válido.");
            return Task.FromResult(usuarioId);
        }

        // --- ARQUEO Y CIERRE DE CAJA ---
    
        [HttpGet("reporte-diario")]
        public async Task<IActionResult> GetReporteDiario([FromQuery] int empresaId)
        {
            if (empresaId <= 0)
                return BadRequest(new { message = "empresaId es obligatorio y debe ser mayor que cero." });
            await _access.ValidarAccesoYRolAsync(User, empresaId,
                "AdminEmpresa", "Contador", "Auditor", "FacturacionCaja");

            var usuarioActual = ObtenerUsuarioAutenticado();
            var reporte = await _ventaService.GetReporteDiarioAsync(null, usuarioActual, empresaId);
            return Ok(reporte);
        }

        /// <summary>
        /// Corte Z (diario): reporte del día calendario (fecha opcional) con
        /// separación de ingresos propios vs. honorarios de terceros (Art. 10 LIVA).
        /// </summary>
        [HttpGet("reporte-z")]
        public async Task<IActionResult> GetReporteZ([FromQuery] DateTime? fecha, [FromQuery] int empresaId)
        {
            if (empresaId <= 0)
                return BadRequest(new { message = "empresaId es obligatorio y debe ser mayor que cero." });
            await _access.ValidarAccesoYRolAsync(User, empresaId,
                "AdminEmpresa", "Contador", "Auditor", "FacturacionCaja");

            var reporte = await _ventaService.GetReporteZAsync(fecha, empresaId);
            return Ok(reporte);
        }

        [HttpPost("consultar-cuadre-caja")]
        public async Task<IActionResult> ConsultarCuadreCaja([FromBody] ArqueoCajaDTO arqueo)
        {
            if (arqueo is null)
                return BadRequest("Debe enviar los montos declarados para el arqueo.");
            if (arqueo.EmpresaId <= 0)
                return BadRequest("empresaId es obligatorio y debe ser mayor que cero.");

            var usuarioActual = ObtenerUsuarioAutenticado();
            if (string.IsNullOrWhiteSpace(usuarioActual))
                return Unauthorized("No se pudo identificar al usuario.");

            await _access.ValidarAccesoYRolAsync(User, arqueo.EmpresaId, "AdminEmpresa", "FacturacionCaja");

            var sesionActiva = await _context.CajaSesiones
                .AsNoTracking()
                .OrderByDescending(s => s.FechaApertura)
                .FirstOrDefaultAsync(s => s.IsAbierta
                    && s.EmpresaId == arqueo.EmpresaId
                    && s.Usuario == usuarioActual);

            List<Venta> ventasTurno = new();
            if (sesionActiva != null)
            {
                var queryVentas = _context.Ventas
                    .AsNoTracking()
                    .Include(v => v.Pagos)
                    .Where(v => v.CajaSesionId == sesionActiva.Id
                        && (v.Origen == null || v.Origen != "Fiscal"));

                ventasTurno = await queryVentas.OrderBy(v => v.VentaId).ToListAsync();
            }

            var ventasFacturasTurno = ventasTurno
                .Where(v => string.IsNullOrWhiteSpace(v.TipoDocumento) || v.TipoDocumento == "FAC")
                .ToList();
            var ventasVigentes = ventasTurno.Where(v => !v.IsAnulada).ToList();
            var ventasContado = ventasVigentes
                .Where(v => !v.EsCredito && (string.IsNullOrWhiteSpace(v.TipoDocumento) || v.TipoDocumento == "FAC"))
                .ToList();
            var ventasCredito = ventasVigentes.Where(v => (v.EsCredito || v.EsVentaMixta || v.EsVentaCashea)
                && (string.IsNullOrWhiteSpace(v.TipoDocumento) || v.TipoDocumento == "FAC")).ToList();

            var anticiposTurno = sesionActiva == null
                ? new List<AnticipoPaciente>()
                : await _context.AnticiposPacientes
                    .AsNoTracking()
                    .Where(a => a.EmpresaId == arqueo.EmpresaId
                        && a.CajaSesionId == sesionActiva.Id
                        && a.Estado != "ANULADO")
                    .ToListAsync();

            var egresosTurno = sesionActiva == null
                ? new List<MovimientoCaja>()
                : await _context.MovimientosCaja
                    .AsNoTracking()
                    .Where(m => m.EmpresaId == arqueo.EmpresaId
                        && m.CajaSesionId == sesionActiva.Id
                        && m.Tipo == "EGRESO"
                        && m.EstadoLiquidacion != "ANULADO")
                    .ToListAsync();

            var pagosContado = ventasContado.SelectMany(v => v.Pagos).ToList();
            decimal sysUSD = pagosContado.Where(p => p.MetodoPago.ToUpper().Contains("EFECTIVO_USD")).Sum(p => p.MontoMonedaBase)
                + anticiposTurno.Where(a => a.MetodoPago == "EFECTIVO_USD").Sum(a => a.MontoUSD)
                - egresosTurno.Where(e => e.MetodoPago.ToUpper().Contains("EFECTIVO_USD")).Sum(e => e.MontoUSD);
            decimal sysVES = pagosContado.Where(p => p.MetodoPago.ToUpper().Contains("EFECTIVO_VES")).Sum(p => p.MontoMonedaExt)
                + anticiposTurno.Where(a => a.MetodoPago == "EFECTIVO_VES").Sum(a => a.MontoVES)
                - egresosTurno.Where(e => e.MetodoPago.ToUpper().Contains("EFECTIVO_VES")).Sum(e => e.MontoVES);
            decimal sysPM = pagosContado.Where(p => p.MetodoPago.ToUpper().Contains("PAGO_MOVIL")).Sum(p => p.MontoMonedaExt)
                + anticiposTurno.Where(a => a.MetodoPago == "PAGO_MOVIL").Sum(a => a.MontoVES)
                - egresosTurno.Where(e => e.MetodoPago.ToUpper().Contains("PAGO_MOVIL")).Sum(e => e.MontoVES);
            decimal sysTransferencia = pagosContado.Where(p => p.MetodoPago.ToUpper().Contains("TRANSFERENCIA")).Sum(p => p.MontoMonedaExt)
                + anticiposTurno.Where(a => a.MetodoPago == "TRANSFERENCIA").Sum(a => a.MontoVES)
                - egresosTurno.Where(e => e.MetodoPago.ToUpper().Contains("TRANSFERENCIA")).Sum(e => e.MontoVES);
            decimal sysBDV = pagosContado.Where(p => p.MetodoPago.ToUpper().Contains("PUNTO_BDV")).Sum(p => p.MontoMonedaExt)
                - egresosTurno.Where(e => e.MetodoPago.ToUpper().Contains("PUNTO_BDV")).Sum(e => e.MontoVES);
            decimal sysBancamiga = pagosContado.Where(p => p.MetodoPago.ToUpper().Contains("PUNTO_BANCAMIGA")).Sum(p => p.MontoMonedaExt)
                - egresosTurno.Where(e => e.MetodoPago.ToUpper().Contains("PUNTO_BANCAMIGA")).Sum(e => e.MontoVES);
            decimal sysMetal = pagosContado.Where(p => p.MetodoPago.ToUpper().Contains("METAL")).Sum(p => p.MontoMonedaBase)
                - egresosTurno.Where(e => e.MetodoPago.ToUpper().Contains("METAL")).Sum(e => e.MontoUSD);
            decimal sysPuntoVenta = pagosContado.Where(p => p.MetodoPago.ToUpper().Contains("PUNTO_VENTA")).Sum(p => p.MontoMonedaExt)
                + anticiposTurno.Where(a => a.MetodoPago == "PUNTO_VENTA").Sum(a => a.MontoVES)
                - egresosTurno.Where(e => e.MetodoPago.ToUpper().Contains("PUNTO_VENTA")).Sum(e => e.MontoVES);
            // Zelle se captura y reconcilia en USD (MontoMonedaBase) + su equivalente histórico en Bs.
            decimal sysZelleUSD = pagosContado.Where(p => p.MetodoPago.ToUpper().Contains("ZELLE")).Sum(p => p.MontoMonedaBase)
                + anticiposTurno.Where(a => a.MetodoPago == "ZELLE").Sum(a => a.MontoUSD)
                - egresosTurno.Where(e => e.MetodoPago.ToUpper().Contains("ZELLE")).Sum(e => e.MontoUSD);
            decimal sysZelleVES = pagosContado.Where(p => p.MetodoPago.ToUpper().Contains("ZELLE")).Sum(p => p.MontoMonedaExt)
                + anticiposTurno.Where(a => a.MetodoPago == "ZELLE").Sum(a => a.MontoVES)
                - egresosTurno.Where(e => e.MetodoPago.ToUpper().Contains("ZELLE")).Sum(e => e.MontoVES);

            // Diferencias individuales (Declarado - Sistema)
            decimal difUSD = arqueo.EfectivoUSDDeclarado - sysUSD;
            decimal difVES = arqueo.EfectivoVESDeclarado - sysVES;
            decimal difPM = arqueo.PagoMovilDeclarado - sysPM;
            decimal difTransferencia = arqueo.TransferenciaDeclarado - sysTransferencia;
            decimal difBDV = arqueo.BDVDeclarado - sysBDV;
            decimal difBancamiga = arqueo.BancamigaDeclarado - sysBancamiga;
            decimal difMetal = arqueo.MetalDeclarado - sysMetal;
            decimal difPuntoVenta = arqueo.PuntoVentaDeclarado - sysPuntoVenta;
            decimal difZelle = arqueo.ZelleDeclarado - sysZelleUSD;

            bool estaCuadrado = Math.Abs(difUSD) < 0.01m &&
                                Math.Abs(difVES) < 0.01m &&
                                Math.Abs(difPM) < 0.01m &&
                                Math.Abs(difTransferencia) < 0.01m &&
                                Math.Abs(difBDV) < 0.01m &&
                                Math.Abs(difBancamiga) < 0.01m &&
                                Math.Abs(difMetal) < 0.01m &&
                                Math.Abs(difPuntoVenta) < 0.01m &&
                                Math.Abs(difZelle) < 0.01m;

            var totalCreditoUSD = Math.Round(
                ventasCredito.Where(v => v.EsCredito).Sum(v => v.TotalMonedaBase)
                + ventasCredito.Where(v => v.EsVentaCashea).Sum(v => v.MontoFinanciadoCasheaUSD)
                + ventasCredito.Where(v => v.EsVentaMixta && !v.EsVentaCashea && !v.EsCredito)
                    .Sum(v => Math.Max(0m, v.TotalMonedaBase - v.MontoInicialPagadoUSD - v.TotalAplicadoAnticiposUSD)), 2);
            var totalCreditoVES = Math.Round(
                ventasCredito.Where(v => v.EsCredito).Sum(v => v.TotalMonedaExt)
                + ventasCredito.Where(v => v.EsVentaCashea).Sum(v => v.MontoFinanciadoCasheaUSD * v.TasaDeCambio)
                + ventasCredito.Where(v => v.EsVentaMixta && !v.EsVentaCashea && !v.EsCredito)
                    .Sum(v => Math.Max(0m, v.TotalMonedaExt - Math.Round(v.MontoInicialPagadoUSD * v.TasaDeCambio, 2) - v.TotalAplicadoAnticiposVES)), 2);

            var anticiposAplicadosUSD = Math.Round(ventasVigentes.Where(v => v.TipoDocumento == "FAC" || string.IsNullOrWhiteSpace(v.TipoDocumento)).Sum(v => v.TotalAplicadoAnticiposUSD), 2);
            var anticiposAplicadosVES = Math.Round(ventasVigentes.Where(v => v.TipoDocumento == "FAC" || string.IsNullOrWhiteSpace(v.TipoDocumento)).Sum(v => v.TotalAplicadoAnticiposVES), 2);

            var controlesUsados = ventasTurno
                .Where(v => !string.IsNullOrWhiteSpace(v.NumeroControl))
                .Select(v => v.NumeroControl!)
                .ToList();

            var gruposCaja = new List<object>();
            if (sesionActiva != null)
            {
                var movsPendientesCaja = await _context.MovimientosCaja
                    .AsNoTracking()
                    .Include(m => m.CuentaBancariaSugerida)
                    .Where(m => m.EmpresaId == arqueo.EmpresaId
                        && m.CajaSesionId == sesionActiva.Id
                        && (m.Tipo == "INGRESO" || m.Tipo == "EGRESO")
                        && (m.EstadoLiquidacion == "PENDIENTE_CIERRE" || m.EstadoLiquidacion == "PENDIENTE_DEPOSITO"))
                    .OrderBy(m => m.Fecha)
                    .ToListAsync();

                gruposCaja = movsPendientesCaja
                    .GroupBy(m => new
                    {
                        m.MetodoPago,
                        m.CuentaBancariaSugeridaId,
                        BancoNombre = m.CuentaBancariaSugerida != null
                            ? $"{m.CuentaBancariaSugerida.Banco} · {m.CuentaBancariaSugerida.NumeroCuenta}"
                            : null,
                        BancoMoneda = m.CuentaBancariaSugerida != null ? m.CuentaBancariaSugerida.Moneda : m.Moneda,
                        m.Moneda
                    })
                    .Select(g => (object)new
                    {
                        metodoPago = g.Key.MetodoPago,
                        cuentaBancariaSugeridaId = g.Key.CuentaBancariaSugeridaId,
                        bancoSugerido = g.Key.BancoNombre,
                        moneda = g.Key.Moneda,
                        cantidad = g.Count(),
                        totalUSD = Math.Round(g.Sum(x => (x.Tipo == "EGRESO" ? -1m : 1m) * x.MontoUSD), 2),
                        totalVES = Math.Round(g.Sum(x => (x.Tipo == "EGRESO" ? -1m : 1m) * x.MontoVES), 2),
                        movimientoCajaIds = g.Select(x => x.Id).ToList(),
                        items = g.Select(x => new
                        {
                            x.Id,
                            x.Tipo,
                            x.Fecha,
                            x.OrigenModulo,
                            x.OrigenId,
                            x.Referencia,
                            x.Concepto,
                            x.MontoUSD,
                            x.MontoVES
                        }).ToList()
                    })
                    .ToList();
            }

            return Ok(new
            {
                Estado = estaCuadrado ? "Cuadrado" : "Descuadrado",
                CajaSesionId = sesionActiva?.Id,
                CuentaCajaSesionId = sesionActiva?.CuentaContableId,
                GruposCaja = gruposCaja,
                DiferenciaUSD = difUSD,
                DiferenciaVES = difVES,
                DiferenciaPM = difPM,
                DiferenciaTransferencia = difTransferencia,
                DiferenciaBDV = difBDV,
                DiferenciaBancamiga = difBancamiga,
                DiferenciaMetal = difMetal,
                DiferenciaPuntoVenta = difPuntoVenta,
                DiferenciaZelle = difZelle,
                Mensaje = sesionActiva == null
                    ? "No hay sesión de caja abierta para este usuario."
                    : (estaCuadrado ? "Caja Cuadrada" : "Existen diferencias en el arqueo"),
                Usuario = usuarioActual,
                EmpresaId = arqueo.EmpresaId,
                Sistema = new
                {
                    EfectivoUSD = sysUSD,
                    EfectivoVES = sysVES,
                    PuntoVenta = sysPuntoVenta,
                    PuntoBDV = sysBDV,
                    PuntoBancamiga = sysBancamiga,
                    PagoMovil = sysPM,
                    Transferencia = sysTransferencia,
                    Zelle = sysZelleUSD,
                    ZelleVES = sysZelleVES,
                    Metal = sysMetal
                },
                Declarado = new
                {
                    EfectivoUSD = arqueo.EfectivoUSDDeclarado,
                    EfectivoVES = arqueo.EfectivoVESDeclarado,
                    PuntoVenta = arqueo.PuntoVentaDeclarado,
                    PuntoBDV = arqueo.BDVDeclarado,
                    PuntoBancamiga = arqueo.BancamigaDeclarado,
                    PagoMovil = arqueo.PagoMovilDeclarado,
                    Transferencia = arqueo.TransferenciaDeclarado,
                    Zelle = arqueo.ZelleDeclarado,
                    Metal = arqueo.MetalDeclarado
                },
                Anticipos = new
                {
                    RecibidosCantidad = anticiposTurno.Count,
                    RecibidosUSD = Math.Round(anticiposTurno.Sum(a => a.MontoUSD), 2),
                    RecibidosVES = Math.Round(anticiposTurno.Sum(a => a.MontoVES), 2),
                    AplicadosUSD = anticiposAplicadosUSD,
                    AplicadosVES = anticiposAplicadosVES
                },
                Credito = new
                {
                    Cantidad = ventasCredito.Count,
                    TotalUSD = totalCreditoUSD,
                    TotalVES = totalCreditoVES
                },
                Correlativos = new
                {
                    PrimeraFactura = ventasFacturasTurno.FirstOrDefault()?.NumeroFactura,
                    UltimaFactura = ventasFacturasTurno.LastOrDefault()?.NumeroFactura,
                    ControlInicial = controlesUsados.FirstOrDefault(),
                    ControlFinal = controlesUsados.LastOrDefault(),
                    CantidadAnuladas = ventasTurno.Count(v => v.IsAnulada),
                    CantidadDocumentos = ventasTurno.Count,
                    CantidadContado = ventasContado.Count,
                    CantidadCredito = ventasCredito.Count
                }
            });
        }

        // --- SESIONES DE CAJA ---

        [HttpPost("abrir-caja")]
        public async Task<IActionResult> AbrirCaja([FromBody] AbrirCajaDto dto)
        {
            string usuarioActual = ObtenerUsuarioAutenticado();
            if (string.IsNullOrEmpty(usuarioActual)) return Unauthorized();

            if (dto is null || dto.EmpresaId <= 0)
                return BadRequest("empresaId es obligatorio y debe ser mayor que cero.");
            await _access.ValidarAccesoYRolAsync(User, dto.EmpresaId, "AdminEmpresa", "FacturacionCaja");

            if (dto.MontoInicialUSD <= 0 && dto.MontoInicialVES <= 0)
                return BadRequest("Debe indicar el fondo inicial de apertura (USD y/o Bs).");

            var existeMismaCaja = await _context.CajaSesiones
                .AnyAsync(c => c.IsAbierta && c.EmpresaId == dto.EmpresaId && c.Usuario == usuarioActual);
                
            if (existeMismaCaja) return BadRequest($"El usuario {usuarioActual} ya tiene una caja abierta.");

            // 2. Opcional: Validar si OTRO usuario tiene la caja abierta (si solo tienes 1 PC)
            // var existeOtraCaja = await _context.CajaSesiones.AnyAsync(c => c.IsAbierta);
            // if (existeOtraCaja) return BadRequest("Hay una caja abierta por otro usuario. Debe cerrarse primero.");

            var nuevaCaja = new CajaSesion
            {
                EmpresaId = dto.EmpresaId,
                FechaApertura = DateTime.Now,
                MontoAperturaUSD = dto.MontoInicialUSD,
                MontoAperturaVES = dto.MontoInicialVES,
                CuentaContableId = dto.CuentaContableId,
                Usuario = usuarioActual,
                IsAbierta = true
            };

            _context.CajaSesiones.Add(nuevaCaja);
            await _context.SaveChangesAsync();
            return Ok(new { message = "Caja abierta exitosamente" });
        }

        [HttpPost("cerrar-caja")]
        public async Task<IActionResult> CerrarCaja([FromBody] ArqueoCajaDTO arqueo)
        {
            if (arqueo is null || arqueo.EmpresaId <= 0)
                return BadRequest("empresaId es obligatorio y debe ser mayor que cero.");
            await _access.ValidarAccesoYRolAsync(User, arqueo.EmpresaId, "AdminEmpresa", "FacturacionCaja");

            string usuarioActual = ObtenerUsuarioAutenticado();

            var caja = await _context.CajaSesiones
                .FirstOrDefaultAsync(c => c.IsAbierta
                    && c.EmpresaId == arqueo.EmpresaId
                    && c.Usuario == usuarioActual);

            if (caja == null) return BadRequest("No hay una caja abierta para cerrar.");

            caja.FechaCierre = DateTime.Now;
            caja.MontoCierreEfectivoUSD = arqueo.EfectivoUSDDeclarado;
            caja.MontoCierrePagoMovilUSD = arqueo.PagoMovilDeclarado;
            caja.ObservacionesCierre = arqueo.Observaciones;
            caja.CuentaContableId = arqueo.CuentaContableId;
            caja.IsAbierta = false;

            // Los movimientos de caja del turno que no fueron liquidados inmediatamente al banco
            // pasan a PENDIENTE_DEPOSITO para aparecer en Bancos -> Caja a Banco.
            var movsPendientesCierre = await _context.MovimientosCaja
                .Where(m => m.CajaSesionId == caja.Id && m.EstadoLiquidacion == "PENDIENTE_CIERRE")
                .ToListAsync();
            foreach (var mc in movsPendientesCierre)
                mc.EstadoLiquidacion = "PENDIENTE_DEPOSITO";

            await _context.SaveChangesAsync();
            var formato = await _context.Empresa
                .AsNoTracking()
                .Where(e => e.Id == caja.EmpresaId)
                .Select(e => e.FormatoEmision)
                .FirstOrDefaultAsync();
            return Ok(new { message = "Caja cerrada exitosamente", formatoEmision = formato, cajaSesionId = caja.Id });
        }

        [HttpGet("sesiones-caja")]
        public async Task<IActionResult> GetSesionesCaja(
            [FromQuery] int empresaId,
            [FromQuery] DateTime? desde = null,
            [FromQuery] DateTime? hasta = null,
            [FromQuery] string? usuario = null,
            [FromQuery] bool soloCerradas = false)
        {
            if (empresaId <= 0)
                return BadRequest(new { message = "empresaId es obligatorio y debe ser mayor que cero." });

            await _access.ValidarAccesoYRolAsync(User, empresaId,
                "AdminEmpresa", "Contador", "Auditor", "FacturacionCaja");

            var usuarioActual = ObtenerUsuarioAutenticado();
            if (string.IsNullOrWhiteSpace(usuarioActual))
                return Unauthorized();

            var rolEfectivo = await _access.ObtenerRolEfectivoAsync(User, empresaId);
            var esSupervisor = EsRolSupervisorCaja(rolEfectivo);
            var filtroUsuario = esSupervisor ? usuario : usuarioActual;

            var sesiones = await _reporteCajaService.ObtenerSesionesCajaAsync(
                empresaId, desde, hasta, filtroUsuario, soloCerradas);
            return Ok(sesiones);
        }

        [HttpGet("reporte-cierre-caja")]
        public async Task<IActionResult> GetReporteCierreCaja(
            [FromQuery] int empresaId,
            [FromQuery] int? cajaSesionId = null,
            [FromQuery] DateTime? desde = null,
            [FromQuery] DateTime? hasta = null,
            [FromQuery] string? usuario = null,
            [FromQuery] string nivel = "RESUMEN",
            [FromQuery] bool incluirNoFiscales = true,
            [FromQuery] bool incluirFiscales = true)
        {
            if (empresaId <= 0)
                return BadRequest(new { message = "empresaId es obligatorio y debe ser mayor que cero." });

            await _access.ValidarAccesoYRolAsync(User, empresaId,
                "AdminEmpresa", "Contador", "Auditor", "FacturacionCaja");

            var usuarioActual = ObtenerUsuarioAutenticado();
            if (string.IsNullOrWhiteSpace(usuarioActual))
                return Unauthorized();

            var rolEfectivo = await _access.ObtenerRolEfectivoAsync(User, empresaId);
            var esSupervisor = EsRolSupervisorCaja(rolEfectivo);

            if (cajaSesionId.HasValue && cajaSesionId.Value > 0)
            {
                var sesion = await _context.CajaSesiones
                    .AsNoTracking()
                    .FirstOrDefaultAsync(c => c.Id == cajaSesionId.Value && c.EmpresaId == empresaId);
                if (sesion == null)
                    return NotFound(new { message = $"Sesión de caja #{cajaSesionId.Value} no encontrada." });

                if (!esSupervisor && !string.Equals(sesion.Usuario, usuarioActual, StringComparison.OrdinalIgnoreCase))
                    throw new ForbiddenAccessException("No tiene permiso para consultar cierres de caja de otro usuario.");
            }
            else if (!esSupervisor)
            {
                if (string.IsNullOrWhiteSpace(usuario)
                    || !string.Equals(usuario.Trim(), usuarioActual, StringComparison.OrdinalIgnoreCase))
                {
                    throw new ForbiddenAccessException("Solo un supervisor puede consultar reportes consolidados o de otros cajeros.");
                }
            }

            var usuarioEfectivo = esSupervisor ? usuario : usuarioActual;
            var reporte = await _reporteCajaService.GenerarReporteCierreAsync(
                empresaId,
                cajaSesionId,
                desde,
                hasta,
                usuarioEfectivo,
                nivel,
                incluirNoFiscales,
                incluirFiscales);

            return Ok(reporte);
        }

        private static bool EsRolSupervisorCaja(string? rolEfectivo)
            => string.Equals(rolEfectivo, "AdminEmpresa", StringComparison.OrdinalIgnoreCase)
                || string.Equals(rolEfectivo, "AdministradorSistema", StringComparison.OrdinalIgnoreCase)
                || string.Equals(rolEfectivo, "SuperAdmin", StringComparison.OrdinalIgnoreCase);

        [HttpGet("estado-caja")]
        public async Task<IActionResult> GetEstadoCaja([FromQuery] int empresaId)
        {
            if (empresaId <= 0)
                return BadRequest(new { message = "empresaId es obligatorio y debe ser mayor que cero." });
            await _access.ValidarAccesoYRolAsync(User, empresaId, "AdminEmpresa", "FacturacionCaja");
            string usuarioActual = ObtenerUsuarioAutenticado();
            if (string.IsNullOrEmpty(usuarioActual)) return Unauthorized();
            var abierta = await _context.CajaSesiones
                .AnyAsync(c => c.IsAbierta && c.EmpresaId == empresaId && c.Usuario == usuarioActual);
            return Ok(abierta);
        }

        // --- MOVIMIENTOS DE CAJA CHICA (ingresos/egresos del turno) ---

        [HttpPost("movimiento-caja")]
        public async Task<IActionResult> RegistrarMovimientoCaja(
            [FromBody] MovimientoCaja movimiento,
            [FromQuery] int empresaId)
        {
            if (empresaId <= 0)
                return BadRequest(new { message = "empresaId es obligatorio y debe ser mayor que cero." });
            await _access.ValidarAccesoYRolAsync(User, empresaId, "AdminEmpresa", "FacturacionCaja");
            string usuarioActual = ObtenerUsuarioAutenticado();
            if (string.IsNullOrEmpty(usuarioActual)) return Unauthorized();

            if (movimiento is null || string.IsNullOrWhiteSpace(movimiento.Tipo))
                return BadRequest("Indique el tipo de movimiento (INGRESO/EGRESO).");

            var caja = await _context.CajaSesiones
                .FirstOrDefaultAsync(c => c.IsAbierta
                    && c.EmpresaId == empresaId
                    && c.Usuario == usuarioActual);

            if (caja == null)
                return BadRequest("No hay una caja abierta para registrar movimientos.");

            movimiento.Id = 0;
            movimiento.EmpresaId = empresaId;
            movimiento.CajaSesionId = caja.Id;
            movimiento.MetodoPago = string.IsNullOrWhiteSpace(movimiento.MetodoPago) ? "CAJA_CHICA" : movimiento.MetodoPago;
            movimiento.Moneda = movimiento.MontoUSD > 0m && movimiento.MontoVES <= 0m ? "USD" : "VES";
            movimiento.OrigenModulo = "CAJA_CHICA";
            movimiento.CuentaContableCajaId = caja.CuentaContableId;
            movimiento.EstadoLiquidacion = "EN_CAJA";
            movimiento.Usuario = usuarioActual;
            movimiento.Fecha = DateTime.Now;

            _context.MovimientosCaja.Add(movimiento);
            await _context.SaveChangesAsync();
            return Ok(movimiento);
        }

        [HttpGet("movimientos-caja")]
        public async Task<IActionResult> GetMovimientosCaja([FromQuery] int empresaId)
        {
            if (empresaId <= 0)
                return BadRequest(new { message = "empresaId es obligatorio y debe ser mayor que cero." });
            await _access.ValidarAccesoYRolAsync(User, empresaId, "AdminEmpresa", "FacturacionCaja");
            string usuarioActual = ObtenerUsuarioAutenticado();
            var caja = await _context.CajaSesiones
                .OrderByDescending(c => c.FechaApertura)
                .FirstOrDefaultAsync(c => c.IsAbierta && c.EmpresaId == empresaId && c.Usuario == usuarioActual);

            if (caja == null) return Ok(new List<MovimientoCaja>());

            var movs = await _context.MovimientosCaja
                .Where(m => m.CajaSesionId == caja.Id && (m.OrigenModulo == null || m.OrigenModulo == "CAJA_CHICA"))
                .OrderBy(m => m.Fecha)
                .ToListAsync();
            return Ok(movs);
        }

        // --- REPORTES ---

        [HttpGet("reporte-productos")]
        public async Task<IActionResult> GetVentasPorProducto([FromQuery] int empresaId)
        {
            if (empresaId <= 0)
                return BadRequest(new { message = "empresaId es obligatorio y debe ser mayor que cero." });
            await _access.ValidarAccesoYRolAsync(User, empresaId,
                "AdminEmpresa", "Contador", "Auditor", "FacturacionCaja");
            string usuarioActual = ObtenerUsuarioAutenticado();
            
            var cajaActiva = await _context.CajaSesiones
                .FirstOrDefaultAsync(c => c.IsAbierta && c.EmpresaId == empresaId && c.Usuario == usuarioActual);

            if (cajaActiva == null) return Ok(new List<object>());

            var reporte = await _context.VentasDetalle
                .Where(d => d.Venta != null
                    && d.Venta.CajaSesionId == cajaActiva.Id
                    && !d.Venta.IsAnulada)
                .GroupBy(d => new { d.CodigoProd, d.NombreUnidad })
                .Select(g => new
                {
                    Codigo = g.Key.CodigoProd,
                    Unidad = g.Key.NombreUnidad,
                    CantidadTotal = g.Sum(d => d.Venta!.TipoDocumento == "NC"
                        ? (d.Venta.TipoAjuste == "DESCUENTO" ? 0m : -d.Cantidad)
                        : d.Cantidad),
                    TotalUSD = g.Sum(d => d.Venta!.TipoDocumento == "NC"
                        ? -d.TotalLineaMonedaBase
                        : d.TotalLineaMonedaBase)
                })
                .OrderByDescending(x => x.TotalUSD)
                .ToListAsync();

            return Ok(reporte);
        }

        [HttpPost("validar-supervisor")]
        public async Task<IActionResult> ValidarSupervisor([FromBody] ValidarSupervisorPosDto dto)
        {
            if (dto == null || dto.EmpresaId <= 0)
                return BadRequest(new { message = "EmpresaId es obligatorio." });

            await _access.ValidarAccesoAsync(User, dto.EmpresaId);

            if (string.IsNullOrWhiteSpace(dto.Username) || string.IsNullOrWhiteSpace(dto.Clave))
                return Unauthorized(new { message = "Credenciales inválidas" });

            var usernameNorm = dto.Username.Trim().ToLowerInvariant();
            var usuario = await _context.Usuarios
                .AsNoTracking()
                .FirstOrDefaultAsync(u => u.Username.ToLower() == usernameNorm && u.Activo);

            bool claveOk = false;
            if (usuario != null && !string.IsNullOrEmpty(usuario.PasswordHash))
            {
                try
                {
                    claveOk = BCrypt.Net.BCrypt.Verify(dto.Clave, usuario.PasswordHash);
                }
                catch
                {
                    claveOk = false;
                }
            }

            if (usuario == null || !claveOk)
                return Unauthorized(new { message = "Credenciales inválidas" });

            var rolGlobal = (usuario.Rol ?? string.Empty).Trim();
            var esAdminGlobal = string.Equals(rolGlobal, "AdministradorSistema", StringComparison.OrdinalIgnoreCase)
                || string.Equals(rolGlobal, "SuperAdmin", StringComparison.OrdinalIgnoreCase);

            var nombreMostrable = string.IsNullOrWhiteSpace(usuario.NombreCompleto)
                ? usuario.Username
                : usuario.NombreCompleto.Trim();

            if (esAdminGlobal)
            {
                return Ok(new
                {
                    autorizado = true,
                    supervisorUsername = usuario.Username,
                    supervisorNombre = nombreMostrable,
                    rol = rolGlobal,
                    autorizacionToken = AutorizacionPrecioPosHelper.GenerarToken(dto.EmpresaId, usuario.Username, _config)
                });
            }

            var ue = await _context.UsuariosEmpresas
                .AsNoTracking()
                .FirstOrDefaultAsync(x => x.UsuarioId == usuario.Id
                    && x.EmpresaId == dto.EmpresaId
                    && x.Activo);

            var rolEmp = (ue?.RolEnEmpresa ?? string.Empty).Trim();
            var esSupervisorEmpresa = ue != null && (
                string.Equals(rolEmp, "AdminEmpresa", StringComparison.OrdinalIgnoreCase)
                || string.Equals(rolEmp, "Administrador", StringComparison.OrdinalIgnoreCase)
                || string.Equals(rolEmp, "AdministradorSistema", StringComparison.OrdinalIgnoreCase)
                || string.Equals(rolEmp, "SuperAdmin", StringComparison.OrdinalIgnoreCase));

            if (!esSupervisorEmpresa)
            {
                return StatusCode(StatusCodes.Status403Forbidden, new
                {
                    message = "El usuario indicado no tiene rol de supervisor en esta empresa"
                });
            }

            return Ok(new
            {
                autorizado = true,
                supervisorUsername = usuario.Username,
                supervisorNombre = nombreMostrable,
                rol = rolEmp,
                autorizacionToken = AutorizacionPrecioPosHelper.GenerarToken(dto.EmpresaId, usuario.Username, _config)
            });
        }

        private async Task<bool> PuedeGestionarNumeroFacturaManualAsync(int empresaId)
        {
            var rolEfectivo = await _access.ObtenerRolEfectivoAsync(User, empresaId);
            if (string.Equals(rolEfectivo, "Contador", StringComparison.OrdinalIgnoreCase)
                || string.Equals(rolEfectivo, "AdministradorSistema", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            return await _context.Empresa
                .AsNoTracking()
                .AnyAsync(e => e.Id == empresaId && e.TipoPerfil == "CONTABLE");
        }
    }

    /// <summary>
    /// DTO de actualización de campos fiscales de un documento (venta o compra):
    /// tipo de transacción SENIAT y N° Control.
    /// </summary>
    public class ActualizarDocumentoFiscalDto
    {
        /// <summary>01-Registro, 02-Complemento, 03-Anulación.</summary>
        public string TipoTransaccion { get; set; } = "01";
        public string? NumeroControl { get; set; }
        /// <summary>N° de factura/documento (editable siempre).</summary>
        public string? NumeroFactura { get; set; }
        /// <summary>Fecha del documento (editable incluso si está contabilizado, sincronizando el asiento si corresponde).</summary>
        public DateTime? Fecha { get; set; }
        /// <summary>Periodo contable de imputación fiscal (opcional).</summary>
        public int? PeriodoFiscalId { get; set; }
        /// <summary>Proveedor (editable solo si aún no está contabilizado).</summary>
        public int? ProveedorId { get; set; }
        /// <summary>Confirma edición cuando coincide N° Factura con otro serial de máquina fiscal.</summary>
        public bool ConfirmarDuplicadoMaquinaDistinta { get; set; }
    }

    public class ValidarSupervisorPosDto
    {
        public int EmpresaId { get; set; }
        public string Username { get; set; } = string.Empty;
        public string Clave { get; set; } = string.Empty;
        public string? Motivo { get; set; }
    }
}