using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Tyted.API.Data;
using Tyted.API.Models;
using Microsoft.AspNetCore.Authorization;
using Tyted.API.Services;

namespace Tyted.API.Controllers
{
    [Route("api/[controller]")]
    [ApiController]
    [Authorize(Roles = "AdministradorSistema,Administrador,Contador,Cajero")] 
    public class VentasController : ControllerBase
    {
        private readonly VentaService _ventaService;
        private readonly TytedContext _context;
        // Motor de asientos automáticos: genera el comprobante contable de la
        // venta (integración administrativo-contable, plan BE-F4).
        private readonly MotorAsientosAutomaticos _motor;
        private readonly EmpresaAccessService _access;

        public VentasController(VentaService ventaService, TytedContext context, MotorAsientosAutomaticos motor, EmpresaAccessService access)
        {
            _ventaService = ventaService;
            _context = context;
            _motor = motor;
            _access = access;
        }
        // --- GESTIÓN DE VENTAS ---

        [HttpGet]
        public async Task<ActionResult<IEnumerable<Venta>>> GetVentas(
            [FromQuery] DateTime? fechaInicio,
            [FromQuery] DateTime? fechaFin,
            [FromQuery] int? empresaId,
            [FromQuery] string? origen)
        {
            // AISLAMIENTO POR EMPRESA
            if (empresaId.HasValue)
                await _access.ValidarAccesoAsync(User, empresaId.Value);

            // Filtros opcionales del Libro de Ventas fiscal: rango del periodo
            // contable activo, aislamiento multiempresa y origen del documento
            // ("POS" para el historial del caja, sin parámetros = todas).
            if (fechaInicio.HasValue || fechaFin.HasValue || empresaId.HasValue || !string.IsNullOrWhiteSpace(origen))
            {
                var ventasFiltradas = await _ventaService.ObtenerFiltradasAsync(fechaInicio, fechaFin, empresaId, origen);
                return Ok(ventasFiltradas);
            }

            var ventas = await _ventaService.ObtenerTodasAsync();
            return Ok(ventas);
        }

        /// <summary>
        /// Alta de venta desde el módulo FISCAL (Origen='Fiscal'): SIN sesión de
        /// caja, SIN descuento de stock y SIN kardex — no afecta el POS ni la
        /// gestión de inventario. Los totales se recalculan en servidor.
        /// </summary>
        [HttpPost("fiscal")]
        public async Task<IActionResult> CrearVentaFiscal([FromBody] Venta venta)
        {
            if (venta is null)
                return BadRequest(new { message = "El cuerpo de la petición no es una venta válida." });

            await _access.ValidarAccesoAsync(User, venta.EmpresaId);

            try
            {
                var creada = await _ventaService.CrearVentaFiscalAsync(venta);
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
            string usuarioActual = User.Identity?.Name;

            if (string.IsNullOrEmpty(usuarioActual)) 
            {
                return Unauthorized("No se pudo identificar al usuario.");
            }
            
            var caja = await _context.CajaSesiones
                .FirstOrDefaultAsync(c => c.IsAbierta && c.Usuario == usuarioActual);

            if (caja == null)
                return BadRequest($"OPERACIÓN DENEGADA: El usuario {usuarioActual} no tiene una sesión de caja abierta. Debe realizar una apertura.");

            venta.Usuario = usuarioActual;

            // AISLAMIENTO POR EMPRESA + periodo abierto (bloqueo de movimientos en periodo cerrado)
            await _access.ValidarAccesoAsync(User, venta.EmpresaId);
            await _access.ValidarPeriodoAbiertoAsync(venta.EmpresaId, venta.FechaVenta);

            // Ahora delegamos el error al Middleware global
            var nuevaVenta = await _ventaService.RegistrarVentaAsync(venta);
            return Ok(nuevaVenta);
        }

        [HttpPost("anular/{id}")]
        public async Task<IActionResult> AnularVenta(int id, [FromHeader(Name = "X-Admin-Key")] string adminKey)
        {
            // En producción, esto debería venir de una configuración en la DB
            const string CLAVE_SEGURIDAD = "admin123";

            if (adminKey != CLAVE_SEGURIDAD)
            {
                return Unauthorized(new { message = "Clave de autorización de administrador inválida." });
            }

            var venta = await _context.Ventas.FindAsync(id);
            if (venta == null) return NotFound(new { message = "La venta no existe." });

            await _access.ValidarAccesoYRolAsync(User, venta.EmpresaId, "AdminEmpresa", "Contador");
            await _access.ValidarPeriodoAbiertoAsync(venta.EmpresaId, venta.FechaVenta);

            try
            {
                await _ventaService.AnularVentaAsync(id);
                return Ok(new { message = "Venta anulada y stock devuelto al inventario con éxito." });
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

            var tiposValidos = new[] { "01", "02", "03" };
            if (dto is null || string.IsNullOrWhiteSpace(dto.TipoTransaccion) || !tiposValidos.Contains(dto.TipoTransaccion))
                return BadRequest(new { message = "Tipo de transacción inválido. Use 01 (Registro), 02 (Complemento) o 03 (Anulación)." });

            venta.TipoTransaccion = dto.TipoTransaccion;
            venta.NumeroControl = dto.NumeroControl;
            await _context.SaveChangesAsync();
            return Ok(venta);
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

        /// <summary>Id real del usuario autenticado (auditoría y comprobantes).</summary>
        private async Task<int> ObtenerUsuarioIdAsync()
        {
            var nombre = User.Identity?.Name;
            if (string.IsNullOrEmpty(nombre)) return 1;
            var usuario = await _context.Usuarios.AsNoTracking().FirstOrDefaultAsync(u => u.Username == nombre);
            return usuario?.Id ?? 1;
        }

        // --- ARQUEO Y CIERRE DE CAJA ---
    
        [HttpGet("reporte-diario")]
        public async Task<IActionResult> GetReporteDiario()
        {
            var reporte = await _ventaService.GetReporteDiarioAsync(null);
                return Ok(reporte);
        }

        /// <summary>
        /// Corte Z (diario): reporte del día calendario (fecha opcional) con
        /// separación de ingresos propios vs. honorarios de terceros (Art. 10 LIVA).
        /// </summary>
        [HttpGet("reporte-z")]
        public async Task<IActionResult> GetReporteZ([FromQuery] DateTime? fecha)
        {
            var reporte = await _ventaService.GetReporteZAsync(fecha);
            return Ok(reporte);
        }

        [HttpPost("consultar-cuadre-caja")]
        public async Task<IActionResult> ConsultarCuadreCaja([FromBody] ArqueoCajaDTO arqueo)
        {
            // Obtenemos lo que el sistema dice que debería haber según las facturas
            var totalesSistema = await _ventaService.GetReporteDiarioAsync(null);

            // Calculamos diferencias individuales
            decimal difUSD = (decimal)arqueo.EfectivoUSDDeclarado - totalesSistema.MontoEfectivoUSD;
            decimal difVES = (decimal)arqueo.EfectivoVESDeclarado - totalesSistema.MontoEfectivoVES;
            decimal difPM = (decimal)arqueo.PagoMovilDeclarado - totalesSistema.MontoPagoMovil;
            decimal difBDV = (decimal)arqueo.BDVDeclarado - totalesSistema.MontoBDV;
            decimal difBancamiga = (decimal)arqueo.BancamigaDeclarado - totalesSistema.MontoBancamiga;
            decimal difMetal = (decimal)arqueo.MetalDeclarado - totalesSistema.MontoMetal;
            decimal difPuntoVenta = (decimal)arqueo.PuntoVentaDeclarado - totalesSistema.MontoPuntoVenta;
            decimal difZelle = (decimal)arqueo.ZelleDeclarado - totalesSistema.MontoZelle;

            // Se considera cuadrado si todos los métodos coinciden (margen 0.01)
            bool estaCuadrado = Math.Abs(difUSD) < 0.01m && 
                                Math.Abs(difVES) < 0.01m && 
                                Math.Abs(difPM) < 0.01m &&
                                Math.Abs(difBDV) < 0.01m &&
                                Math.Abs(difBancamiga) < 0.01m &&
                                Math.Abs(difMetal) < 0.01m &&
                                Math.Abs(difPuntoVenta) < 0.01m &&
                                Math.Abs(difZelle) < 0.01m
                                ;

            return Ok(new {
                Estado = estaCuadrado ? "Cuadrado" : "Descuadrado",
                DiferenciaUSD = difUSD,
                DiferenciaVES = difVES, 
                DiferenciaPM = difPM,
                DiferenciaBDV = difBDV,
                DiferenciaBancamiga = difBancamiga,
                DiferenciaMetal = difMetal,
                DiferenciaPuntoVenta = difPuntoVenta,
                DiferenciaZelle = difZelle,
                Mensaje = estaCuadrado ? "Caja Cuadrada" : "Existen diferencias en el arqueo"
            });
        }

        // --- SESIONES DE CAJA ---

        [HttpPost("abrir-caja")]
        public async Task<IActionResult> AbrirCaja([FromBody] AbrirCajaDto dto)
        {
            string usuarioActual = User.Identity?.Name; // <--- OBTENER DEL TOKEN
            if (string.IsNullOrEmpty(usuarioActual)) return Unauthorized();

            if (dto is null || (dto.MontoInicialUSD <= 0 && dto.MontoInicialVES <= 0))
                return BadRequest("Debe indicar el fondo inicial de apertura (USD y/o Bs).");

            var existeMismaCaja = await _context.CajaSesiones
                .AnyAsync(c => c.IsAbierta && c.Usuario == usuarioActual);
                
            if (existeMismaCaja) return BadRequest($"El usuario {usuarioActual} ya tiene una caja abierta.");

            // 2. Opcional: Validar si OTRO usuario tiene la caja abierta (si solo tienes 1 PC)
            // var existeOtraCaja = await _context.CajaSesiones.AnyAsync(c => c.IsAbierta);
            // if (existeOtraCaja) return BadRequest("Hay una caja abierta por otro usuario. Debe cerrarse primero.");

            var nuevaCaja = new CajaSesion
            {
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
            string usuarioActual = User.Identity?.Name;

            var caja = await _context.CajaSesiones
                .FirstOrDefaultAsync(c => c.IsAbierta && c.Usuario == usuarioActual);

            if (caja == null) return BadRequest("No hay una caja abierta para cerrar.");

            caja.FechaCierre = DateTime.Now;
            caja.MontoCierreEfectivoUSD = arqueo.EfectivoUSDDeclarado;
            caja.MontoCierrePagoMovilUSD = arqueo.PagoMovilDeclarado;
            caja.ObservacionesCierre = arqueo.Observaciones;
            caja.CuentaContableId = arqueo.CuentaContableId;
            caja.IsAbierta = false; 

            await _context.SaveChangesAsync();
            return Ok(new { message = "Caja cerrada exitosamente" });
        }

        [HttpGet("estado-caja")]
        public async Task<IActionResult> GetEstadoCaja()
        {
            string usuarioActual = User.Identity?.Name;
            if (string.IsNullOrEmpty(usuarioActual)) return Ok(false);
            var abierta = await _context.CajaSesiones
                .AnyAsync(c => c.IsAbierta && c.Usuario == usuarioActual);
            return Ok(abierta);
        }

        // --- MOVIMIENTOS DE CAJA CHICA (ingresos/egresos del turno) ---

        [HttpPost("movimiento-caja")]
        public async Task<IActionResult> RegistrarMovimientoCaja([FromBody] MovimientoCaja movimiento)
        {
            string usuarioActual = User.Identity?.Name;
            if (string.IsNullOrEmpty(usuarioActual)) return Unauthorized();

            if (movimiento is null || string.IsNullOrWhiteSpace(movimiento.Tipo))
                return BadRequest("Indique el tipo de movimiento (INGRESO/EGRESO).");

            var caja = await _context.CajaSesiones
                .FirstOrDefaultAsync(c => c.IsAbierta && c.Usuario == usuarioActual);

            if (caja == null)
                return BadRequest("No hay una caja abierta para registrar movimientos.");

            movimiento.Id = 0;
            movimiento.CajaSesionId = caja.Id;
            movimiento.Usuario = usuarioActual;
            movimiento.Fecha = DateTime.Now;

            _context.MovimientosCaja.Add(movimiento);
            await _context.SaveChangesAsync();
            return Ok(movimiento);
        }

        [HttpGet("movimientos-caja")]
        public async Task<IActionResult> GetMovimientosCaja()
        {
            string usuarioActual = User.Identity?.Name;
            var caja = await _context.CajaSesiones
                .OrderByDescending(c => c.FechaApertura)
                .FirstOrDefaultAsync(c => c.IsAbierta && c.Usuario == usuarioActual);

            if (caja == null) return Ok(new List<MovimientoCaja>());

            var movs = await _context.MovimientosCaja
                .Where(m => m.CajaSesionId == caja.Id)
                .OrderBy(m => m.Fecha)
                .ToListAsync();
            return Ok(movs);
        }

        // --- REPORTES ---

        [HttpGet("reporte-productos")]
        public async Task<IActionResult> GetVentasPorProducto()
        {
            string usuarioActual = User.Identity?.Name;
            
            var cajaActiva = await _context.CajaSesiones
                .FirstOrDefaultAsync(c => c.IsAbierta && c.Usuario == usuarioActual);

            if (cajaActiva == null) return Ok(new List<object>());

            var reporte = await _context.VentasDetalle
                .Where(d => d.Venta.FechaVenta >= cajaActiva.FechaApertura && !d.Venta.IsAnulada)
                .GroupBy(d => new { d.CodigoProd, d.NombreUnidad })
                .Select(g => new
                {
                    Codigo = g.Key.CodigoProd,
                    Unidad = g.Key.NombreUnidad,
                    CantidadTotal = g.Sum(d => d.Cantidad),
                    TotalUSD = g.Sum(d => d.TotalLineaMonedaBase)
                })
                .OrderByDescending(x => x.TotalUSD)
                .ToListAsync();

            return Ok(reporte);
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
        /// <summary>Fecha del documento (editable solo si aún no está contabilizado).</summary>
        public DateTime? Fecha { get; set; }
        /// <summary>Proveedor (editable solo si aún no está contabilizado).</summary>
        public int? ProveedorId { get; set; }
    }
}