using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Tyted.API.Data;
using Tyted.API.Helpers;
using Tyted.API.Models;
using Tyted.API.Services;

namespace Tyted.API.Controllers
{
    [Route("api/[controller]")]
    [ApiController]
    [Authorize]
    public class BancosController : ControllerBase
    {
        private readonly TytedContext _context;
        private readonly EmpresaAccessService _access;
        private readonly BancosService _bancos;
        private readonly MotorAsientosAutomaticos _motor;

        public BancosController(
            TytedContext context,
            EmpresaAccessService access,
            BancosService bancos,
            MotorAsientosAutomaticos motor)
        {
            _context = context;
            _access = access;
            _bancos = bancos;
            _motor = motor;
        }

        // =====================================================================
        // 1. MAESTRO DE CUENTAS BANCARIAS
        // =====================================================================

        [HttpGet("cuentas")]
        public async Task<IActionResult> GetCuentasBancarias([FromQuery] int empresaId)
        {
            if (empresaId <= 0)
                return BadRequest(new { message = "empresaId es obligatorio." });
            await _access.ValidarAccesoYRolAsync(User, empresaId,
                "AdminEmpresa", "Contador", "Auditor", "FacturacionCaja", "AlmacenCompras");

            var cuentas = await _context.CuentasBancarias
                .AsNoTracking()
                .Include(c => c.CuentaContable)
                .Where(c => c.EmpresaId == empresaId)
                .OrderBy(c => c.Banco)
                .ThenBy(c => c.NumeroCuenta)
                .ToListAsync();

            var resultado = new List<object>();
            foreach (var c in cuentas)
            {
                var (saldoLibros, pendIn, pendOut) = await _bancos.CalcularSaldoCuentaAsync(empresaId, c.Id);
                resultado.Add(new
                {
                    c.Id,
                    c.EmpresaId,
                    c.CuentaContableId,
                    codigoCuenta = c.CuentaContable?.CodigoCuenta ?? string.Empty,
                    nombreCuenta = c.CuentaContable?.NombreCuenta ?? string.Empty,
                    c.Banco,
                    c.NumeroCuenta,
                    c.TipoCuenta,
                    c.Moneda,
                    c.SaldoInicial,
                    c.FechaSaldoInicial,
                    c.Titular,
                    c.Activa,
                    saldoLibros,
                    pendientesIngresos = pendIn,
                    pendientesEgresos = pendOut
                });
            }

            return Ok(resultado);
        }

        [HttpPost("cuentas")]
        public async Task<IActionResult> CrearCuentaBancaria([FromBody] CuentaBancaria dto)
        {
            if (dto == null || dto.EmpresaId <= 0 || dto.CuentaContableId <= 0)
                return BadRequest(new { message = "EmpresaId y CuentaContableId son obligatorios." });
            if (string.IsNullOrWhiteSpace(dto.Banco) || string.IsNullOrWhiteSpace(dto.NumeroCuenta))
                return BadRequest(new { message = "El nombre del banco y número de cuenta son obligatorios." });

            await _access.ValidarAccesoYRolAsync(User, dto.EmpresaId, "AdminEmpresa", "Contador");

            var cuentaContable = await _context.CuentasContables
                .AsNoTracking()
                .FirstOrDefaultAsync(c => c.Id == dto.CuentaContableId && c.EmpresaId == dto.EmpresaId);
            if (cuentaContable == null || !cuentaContable.Activa || !cuentaContable.EsMovimiento)
                return BadRequest(new { message = "La cuenta contable debe existir en la empresa, estar activa y ser de movimiento (no título/agrupadora)." });

            var duplicada = await _context.CuentasBancarias
                .AsNoTracking()
                .FirstOrDefaultAsync(b => b.EmpresaId == dto.EmpresaId
                    && b.CuentaContableId == dto.CuentaContableId
                    && b.Activa);
            if (duplicada != null)
                return Conflict(new { message = $"Esa cuenta contable ya está vinculada al banco activo «{duplicada.Banco}» ({duplicada.NumeroCuenta})." });

            dto.Id = 0;
            dto.Banco = dto.Banco.Trim().ToUpperInvariant();
            dto.NumeroCuenta = dto.NumeroCuenta.Trim();
            dto.Titular = string.IsNullOrWhiteSpace(dto.Titular) ? null : dto.Titular.Trim().ToUpperInvariant();
            dto.Moneda = string.Equals(dto.Moneda, "USD", StringComparison.OrdinalIgnoreCase) ? "USD" : "VES";
            dto.TipoCuenta = string.IsNullOrWhiteSpace(dto.TipoCuenta) ? "CORRIENTE" : dto.TipoCuenta.Trim().ToUpperInvariant();

            _context.CuentasBancarias.Add(dto);
            await _context.SaveChangesAsync();
            return Ok(dto);
        }

        [HttpPut("cuentas/{id}")]
        public async Task<IActionResult> ActualizarCuentaBancaria(int id, [FromBody] CuentaBancaria dto)
        {
            if (dto == null)
                return BadRequest(new { message = "Datos inválidos para actualizar la cuenta bancaria." });

            var existente = await _context.CuentasBancarias.FirstOrDefaultAsync(b => b.Id == id);
            if (existente == null) return NotFound();

            await _access.ValidarAccesoYRolAsync(User, existente.EmpresaId, "AdminEmpresa", "Contador");
            if (dto.EmpresaId > 0 && dto.EmpresaId != existente.EmpresaId)
                return BadRequest(new { message = "No se puede cambiar la empresa de la cuenta bancaria." });

            var nuevaCuentaContableId = dto.CuentaContableId > 0 ? dto.CuentaContableId : existente.CuentaContableId;
            var cuentaContable = await _context.CuentasContables
                .AsNoTracking()
                .FirstOrDefaultAsync(c => c.Id == nuevaCuentaContableId && c.EmpresaId == existente.EmpresaId);
            if (cuentaContable == null || !cuentaContable.Activa || !cuentaContable.EsMovimiento)
                return BadRequest(new { message = "La cuenta contable debe existir en la empresa, estar activa y ser de movimiento (no título/agrupadora)." });

            if (dto.Activa)
            {
                var duplicada = await _context.CuentasBancarias
                    .AsNoTracking()
                    .FirstOrDefaultAsync(b => b.EmpresaId == existente.EmpresaId
                        && b.Id != id
                        && b.CuentaContableId == nuevaCuentaContableId
                        && b.Activa);
                if (duplicada != null)
                    return Conflict(new { message = $"Esa cuenta contable ya está vinculada al banco activo «{duplicada.Banco}» ({duplicada.NumeroCuenta})." });
            }

            existente.CuentaContableId = nuevaCuentaContableId;
            existente.Banco = string.IsNullOrWhiteSpace(dto.Banco) ? existente.Banco : dto.Banco.Trim().ToUpperInvariant();
            existente.NumeroCuenta = string.IsNullOrWhiteSpace(dto.NumeroCuenta) ? existente.NumeroCuenta : dto.NumeroCuenta.Trim();
            existente.TipoCuenta = string.IsNullOrWhiteSpace(dto.TipoCuenta) ? existente.TipoCuenta : dto.TipoCuenta.Trim().ToUpperInvariant();
            existente.Moneda = string.Equals(dto.Moneda, "USD", StringComparison.OrdinalIgnoreCase) ? "USD" : "VES";
            existente.SaldoInicial = dto.SaldoInicial;
            existente.FechaSaldoInicial = dto.FechaSaldoInicial;
            existente.Titular = dto.Titular == null
                ? existente.Titular
                : (string.IsNullOrWhiteSpace(dto.Titular) ? null : dto.Titular.Trim().ToUpperInvariant());
            existente.Activa = dto.Activa;

            await _context.SaveChangesAsync();
            return Ok(new
            {
                existente.Id,
                existente.EmpresaId,
                existente.CuentaContableId,
                codigoCuenta = cuentaContable.CodigoCuenta,
                nombreCuenta = cuentaContable.NombreCuenta,
                existente.Banco,
                existente.NumeroCuenta,
                existente.TipoCuenta,
                existente.Moneda,
                existente.SaldoInicial,
                existente.FechaSaldoInicial,
                existente.Titular,
                existente.Activa
            });
        }

        // =====================================================================
        // 2. LIBRO AUXILIAR DE MOVIMIENTOS Y TRANSFERENCIAS
        // =====================================================================

        [HttpGet("movimientos")]
        public async Task<IActionResult> GetMovimientos(
            [FromQuery] int empresaId,
            [FromQuery] int? cuentaBancariaId,
            [FromQuery] DateTime? desde,
            [FromQuery] DateTime? hasta,
            [FromQuery] string? estado,
            [FromQuery] string? origenModulo)
        {
            if (empresaId <= 0)
                return BadRequest(new { message = "empresaId es obligatorio." });
            await _access.ValidarAccesoYRolAsync(User, empresaId,
                "AdminEmpresa", "Contador", "Auditor");

            var query = _context.MovimientosBancarios
                .AsNoTracking()
                .Include(m => m.CuentaBancaria)
                .Where(m => m.EmpresaId == empresaId);

            if (cuentaBancariaId.HasValue && cuentaBancariaId.Value > 0)
                query = query.Where(m => m.CuentaBancariaId == cuentaBancariaId.Value);
            if (desde.HasValue)
                query = query.Where(m => m.Fecha >= desde.Value.Date);
            if (hasta.HasValue)
                query = query.Where(m => m.Fecha < hasta.Value.Date.AddDays(1));
            if (!string.IsNullOrWhiteSpace(estado))
                query = query.Where(m => m.EstadoConciliacion == estado);
            if (!string.IsNullOrWhiteSpace(origenModulo))
                query = query.Where(m => m.OrigenModulo == origenModulo);

            var movs = await query
                .OrderByDescending(m => m.Fecha)
                .ThenByDescending(m => m.Id)
                .ToListAsync();

            return Ok(movs);
        }

        [HttpPost("movimientos")]
        public async Task<IActionResult> RegistrarMovimientoManual([FromBody] RegistrarMovimientoBancarioDto dto)
        {
            if (dto == null || dto.EmpresaId <= 0 || dto.CuentaBancariaId <= 0 || dto.MontoMonedaCuenta <= 0m)
                return BadRequest(new { message = "Datos del movimiento bancario inválidos." });

            await _access.ValidarAccesoYRolAsync(User, dto.EmpresaId, "AdminEmpresa", "Contador");

            var banco = await _context.CuentasBancarias
                .FirstOrDefaultAsync(b => b.Id == dto.CuentaBancariaId && b.EmpresaId == dto.EmpresaId);
            if (banco == null) return NotFound(new { message = "Cuenta bancaria no encontrada." });

            var tasa = dto.TasaDeCambio > 0m ? dto.TasaDeCambio : 1m;
            var montoBs = string.Equals(banco.Moneda, "USD", StringComparison.OrdinalIgnoreCase)
                ? Math.Round(dto.MontoMonedaCuenta * tasa, 2)
                : Math.Round(dto.MontoMonedaCuenta, 2);

            var esIngreso = string.Equals(dto.Tipo, "INGRESO", StringComparison.OrdinalIgnoreCase);
            var fecha = dto.Fecha == default ? DateHelper.GetVenezuelaTime() : dto.Fecha;
            var usuarioId = _access.GetUsuarioId(User) ?? 1;

            using var transaction = await _context.Database.BeginTransactionAsync();
            try
            {
                int? asientoId = null;
                if (dto.CuentaContableContrapartidaId.HasValue && dto.CuentaContableContrapartidaId.Value > 0)
                {
                    var resp = await _motor.GenerarAsientoMovimientoBancarioAsync(
                        dto.EmpresaId,
                        banco.CuentaContableId,
                        dto.CuentaContableContrapartidaId.Value,
                        esIngreso,
                        montoBs,
                        fecha,
                        dto.Concepto,
                        dto.Referencia,
                        usuarioId);
                    if (!resp.Generada)
                        throw new InvalidOperationException(resp.Advertencia ?? resp.Mensaje);
                    asientoId = resp.AsientoId;
                }

                var mov = new MovimientoBancario
                {
                    EmpresaId = dto.EmpresaId,
                    CuentaBancariaId = banco.Id,
                    AsientoContableId = asientoId,
                    Fecha = fecha,
                    Tipo = esIngreso ? "INGRESO" : "EGRESO",
                    TipoMovimiento = string.IsNullOrWhiteSpace(dto.TipoMovimiento) ? "MANUAL" : dto.TipoMovimiento.Trim().ToUpperInvariant(),
                    Referencia = dto.Referencia,
                    Concepto = dto.Concepto,
                    OrigenModulo = "BANCO",
                    MontoMonedaCuenta = Math.Round(dto.MontoMonedaCuenta, 2),
                    TasaDeCambio = tasa,
                    MontoBs = montoBs,
                    EstadoConciliacion = "PENDIENTE"
                };

                _context.MovimientosBancarios.Add(mov);
                await _context.SaveChangesAsync();
                await transaction.CommitAsync();
                return Ok(mov);
            }
            catch (InvalidOperationException ex)
            {
                await transaction.RollbackAsync();
                return BadRequest(new { message = ex.Message });
            }
            catch (Exception ex)
            {
                await transaction.RollbackAsync();
                return BadRequest(new { message = "Error al registrar movimiento: " + ex.Message });
            }
        }

        [HttpPost("transferencia")]
        public async Task<IActionResult> TransferirEntreCuentas([FromBody] TransferenciaBancariaDto dto)
        {
            if (dto == null || dto.EmpresaId <= 0 || dto.CuentaOrigenId <= 0 || dto.CuentaDestinoId <= 0 || dto.MontoOrigen <= 0m)
                return BadRequest(new { message = "Indique cuentas de origen/destino y monto válido." });
            if (dto.CuentaOrigenId == dto.CuentaDestinoId)
                return BadRequest(new { message = "La cuenta origen y destino no pueden ser iguales." });

            await _access.ValidarAccesoYRolAsync(User, dto.EmpresaId, "AdminEmpresa", "Contador");

            var origen = await _context.CuentasBancarias.FirstOrDefaultAsync(b => b.Id == dto.CuentaOrigenId && b.EmpresaId == dto.EmpresaId);
            var destino = await _context.CuentasBancarias.FirstOrDefaultAsync(b => b.Id == dto.CuentaDestinoId && b.EmpresaId == dto.EmpresaId);
            if (origen == null || destino == null)
                return NotFound(new { message = "Cuenta bancaria origen o destino no encontrada." });

            var tasa = dto.TasaDeCambio > 0m ? dto.TasaDeCambio : 1m;
            var montoBs = string.Equals(origen.Moneda, "USD", StringComparison.OrdinalIgnoreCase)
                ? Math.Round(dto.MontoOrigen * tasa, 2)
                : Math.Round(dto.MontoOrigen, 2);

            var montoDestino = string.Equals(origen.Moneda, destino.Moneda, StringComparison.OrdinalIgnoreCase)
                ? Math.Round(dto.MontoOrigen, 2)
                : (string.Equals(destino.Moneda, "USD", StringComparison.OrdinalIgnoreCase)
                    ? Math.Round(montoBs / tasa, 2)
                    : montoBs);

            var fecha = dto.Fecha == default ? DateHelper.GetVenezuelaTime() : dto.Fecha;
            var usuarioId = _access.GetUsuarioId(User) ?? 1;

            using var transaction = await _context.Database.BeginTransactionAsync();
            try
            {
                var concepto = string.IsNullOrWhiteSpace(dto.Concepto)
                    ? $"Transferencia {origen.Banco} -> {destino.Banco}"
                    : dto.Concepto.Trim();

                var asientoRes = await _motor.GenerarAsientoMovimientoBancarioAsync(
                    dto.EmpresaId,
                    destino.CuentaContableId,
                    origen.CuentaContableId,
                    true,
                    montoBs,
                    fecha,
                    concepto,
                    dto.Referencia,
                    usuarioId);

                if (!asientoRes.Generada)
                    throw new InvalidOperationException(asientoRes.Advertencia ?? asientoRes.Mensaje);

                var movSalida = new MovimientoBancario
                {
                    EmpresaId = dto.EmpresaId,
                    CuentaBancariaId = origen.Id,
                    AsientoContableId = asientoRes.AsientoId,
                    Fecha = fecha,
                    Tipo = "EGRESO",
                    TipoMovimiento = "TRANSFERENCIA",
                    Referencia = dto.Referencia,
                    Concepto = concepto,
                    OrigenModulo = "BANCO",
                    MontoMonedaCuenta = Math.Round(dto.MontoOrigen, 2),
                    TasaDeCambio = tasa,
                    MontoBs = montoBs,
                    EstadoConciliacion = "PENDIENTE"
                };

                var movEntrada = new MovimientoBancario
                {
                    EmpresaId = dto.EmpresaId,
                    CuentaBancariaId = destino.Id,
                    AsientoContableId = asientoRes.AsientoId,
                    Fecha = fecha,
                    Tipo = "INGRESO",
                    TipoMovimiento = "TRANSFERENCIA",
                    Referencia = dto.Referencia,
                    Concepto = concepto,
                    OrigenModulo = "BANCO",
                    MontoMonedaCuenta = montoDestino,
                    TasaDeCambio = tasa,
                    MontoBs = montoBs,
                    EstadoConciliacion = "PENDIENTE"
                };

                _context.MovimientosBancarios.AddRange(movSalida, movEntrada);
                await _context.SaveChangesAsync();
                await transaction.CommitAsync();

                return Ok(new { message = "Transferencia registrada", asientoId = asientoRes.AsientoId, movSalida, movEntrada });
            }
            catch (InvalidOperationException ex)
            {
                await transaction.RollbackAsync();
                return BadRequest(new { message = ex.Message });
            }
        }

        // =====================================================================
        // 3. EXTRACTOS Y CONCILIACIÓN BANCARIA
        // =====================================================================

        [HttpGet("extracto")]
        public async Task<IActionResult> GetExtracto([FromQuery] int empresaId, [FromQuery] int cuentaBancariaId)
        {
            if (empresaId <= 0 || cuentaBancariaId <= 0)
                return BadRequest(new { message = "empresaId y cuentaBancariaId son obligatorios." });
            await _access.ValidarAccesoYRolAsync(User, empresaId, "AdminEmpresa", "Contador", "Auditor");

            var lineas = await _context.ExtractosBancariosLineas
                .AsNoTracking()
                .Where(e => e.EmpresaId == empresaId && e.CuentaBancariaId == cuentaBancariaId)
                .OrderByDescending(e => e.Fecha)
                .ThenByDescending(e => e.Id)
                .ToListAsync();

            return Ok(lineas);
        }

        [HttpPost("extracto/importar")]
        public async Task<IActionResult> ImportarExtracto([FromBody] ImportarExtractoDto dto)
        {
            if (dto == null || dto.EmpresaId <= 0 || dto.CuentaBancariaId <= 0 || dto.Lineas == null || dto.Lineas.Count == 0)
                return BadRequest(new { message = "Debe enviar al menos una línea de extracto bancario." });

            await _access.ValidarAccesoYRolAsync(User, dto.EmpresaId, "AdminEmpresa", "Contador");

            var existeBanco = await _context.CuentasBancarias
                .AnyAsync(b => b.Id == dto.CuentaBancariaId && b.EmpresaId == dto.EmpresaId);
            if (!existeBanco)
                return NotFound(new { message = "Cuenta bancaria no encontrada." });

            var nuevas = dto.Lineas.Select(l => new ExtractoBancarioLinea
            {
                EmpresaId = dto.EmpresaId,
                CuentaBancariaId = dto.CuentaBancariaId,
                Fecha = l.Fecha == default ? DateTime.Today : l.Fecha,
                Referencia = string.IsNullOrWhiteSpace(l.Referencia) ? null : l.Referencia.Trim(),
                Descripcion = string.IsNullOrWhiteSpace(l.Descripcion) ? "Movimiento extracto" : l.Descripcion.Trim(),
                Cargo = Math.Round(Math.Max(0m, l.Cargo), 2),
                Abono = Math.Round(Math.Max(0m, l.Abono), 2),
                SaldoBanco = l.SaldoBanco,
                Estado = "PENDIENTE"
            }).ToList();

            _context.ExtractosBancariosLineas.AddRange(nuevas);
            await _context.SaveChangesAsync();
            return Ok(new { message = $"{nuevas.Count} línea(s) de extracto importadas.", cantidad = nuevas.Count });
        }

        [HttpGet("conciliaciones")]
        public async Task<IActionResult> GetConciliaciones([FromQuery] int empresaId, [FromQuery] int? cuentaBancariaId)
        {
            if (empresaId <= 0)
                return BadRequest(new { message = "empresaId es obligatorio." });
            await _access.ValidarAccesoYRolAsync(User, empresaId, "AdminEmpresa", "Contador", "Auditor");

            var query = _context.ConciliacionesBancarias
                .AsNoTracking()
                .Include(c => c.CuentaBancaria)
                .Include(c => c.Detalles)
                .Where(c => c.EmpresaId == empresaId);

            if (cuentaBancariaId.HasValue && cuentaBancariaId.Value > 0)
                query = query.Where(c => c.CuentaBancariaId == cuentaBancariaId.Value);

            return Ok(await query.OrderByDescending(c => c.FechaCorte).ThenByDescending(c => c.Id).ToListAsync());
        }

        [HttpPost("conciliar/auto")]
        public async Task<IActionResult> EjecutarConciliacionAutomatica([FromBody] EjecutarConciliacionDto dto)
        {
            if (dto == null || dto.EmpresaId <= 0 || dto.CuentaBancariaId <= 0)
                return BadRequest(new { message = "EmpresaId y CuentaBancariaId son obligatorios." });

            await _access.ValidarAccesoYRolAsync(User, dto.EmpresaId, "AdminEmpresa", "Contador");

            var fechaCorte = dto.FechaCorte == default ? DateTime.Today : dto.FechaCorte.Date;
            var conciliacion = await _context.ConciliacionesBancarias
                .Include(c => c.Detalles)
                .FirstOrDefaultAsync(c => c.EmpresaId == dto.EmpresaId
                    && c.CuentaBancariaId == dto.CuentaBancariaId
                    && c.Estado == "Borrador");

            if (conciliacion == null)
            {
                conciliacion = new ConciliacionBancaria
                {
                    EmpresaId = dto.EmpresaId,
                    CuentaBancariaId = dto.CuentaBancariaId,
                    FechaCorte = fechaCorte,
                    SaldoExtractoBanco = dto.SaldoExtractoBanco,
                    Estado = "Borrador",
                    UsuarioId = _access.GetUsuarioId(User) ?? 1,
                    FechaCreacion = DateTime.Now
                };
                _context.ConciliacionesBancarias.Add(conciliacion);
                await _context.SaveChangesAsync();
            }
            else
            {
                conciliacion.FechaCorte = fechaCorte;
                conciliacion.SaldoExtractoBanco = dto.SaldoExtractoBanco;
            }

            var finCorte = fechaCorte.AddDays(1);
            var movsPendientes = await _context.MovimientosBancarios
                .Where(m => m.EmpresaId == dto.EmpresaId
                    && m.CuentaBancariaId == dto.CuentaBancariaId
                    && m.EstadoConciliacion == "PENDIENTE"
                    && m.Fecha < finCorte)
                .OrderBy(m => m.Fecha)
                .ToListAsync();

            var extractoPendientes = await _context.ExtractosBancariosLineas
                .Where(e => e.EmpresaId == dto.EmpresaId
                    && e.CuentaBancariaId == dto.CuentaBancariaId
                    && e.Estado == "PENDIENTE"
                    && e.Fecha < finCorte)
                .OrderBy(e => e.Fecha)
                .ToListAsync();

            int cruces = 0;
            var movsUsados = new HashSet<int>();

            foreach (var linea in extractoPendientes)
            {
                bool esAbono = linea.Abono > 0m;
                decimal montoLinea = esAbono ? linea.Abono : linea.Cargo;
                if (montoLinea <= 0m) continue;
                string tipoEsperado = esAbono ? "INGRESO" : "EGRESO";

                // 1. Coincidencia exacta por tipo + monto + referencia
                MovimientoBancario? match = null;
                if (!string.IsNullOrWhiteSpace(linea.Referencia))
                {
                    var refLinea = linea.Referencia.Trim();
                    match = movsPendientes.FirstOrDefault(m =>
                        !movsUsados.Contains(m.Id)
                        && m.Tipo == tipoEsperado
                        && Math.Abs(m.MontoMonedaCuenta - montoLinea) < 0.01m
                        && !string.IsNullOrWhiteSpace(m.Referencia)
                        && (m.Referencia.Contains(refLinea, StringComparison.OrdinalIgnoreCase)
                            || refLinea.Contains(m.Referencia, StringComparison.OrdinalIgnoreCase)));
                }

                // 2. Coincidencia por tipo + monto + fecha (±3 días) si es única
                if (match == null)
                {
                    var candidatos = movsPendientes.Where(m =>
                        !movsUsados.Contains(m.Id)
                        && m.Tipo == tipoEsperado
                        && Math.Abs(m.MontoMonedaCuenta - montoLinea) < 0.01m
                        && Math.Abs((m.Fecha.Date - linea.Fecha.Date).TotalDays) <= 3).ToList();
                    if (candidatos.Count == 1)
                        match = candidatos[0];
                }

                if (match != null)
                {
                    movsUsados.Add(match.Id);
                    var det = new ConciliacionDetalle
                    {
                        ConciliacionBancariaId = conciliacion.Id,
                        MovimientoBancarioId = match.Id,
                        ExtractoBancarioLineaId = linea.Id,
                        TipoCruce = "AUTOMATICO",
                        MontoConciliado = montoLinea,
                        FechaCruce = DateTime.Now
                    };
                    _context.ConciliacionesDetalles.Add(det);
                    match.EstadoConciliacion = "CONCILIADO";
                    linea.Estado = "CONCILIADO";
                    linea.ConciliacionBancariaId = conciliacion.Id;
                    cruces++;
                }
            }

            await _context.SaveChangesAsync();
            await RecalcularTotalesConciliacionAsync(conciliacion);
            await _context.SaveChangesAsync();

            return Ok(await ArmarResumenConciliacionAsync(conciliacion.Id));
        }

        [HttpPost("conciliar/manual")]
        public async Task<IActionResult> ConciliarManual([FromBody] ConciliarManualDto dto)
        {
            if (dto == null || dto.ConciliacionBancariaId <= 0 || dto.MovimientoBancarioId <= 0 || dto.ExtractoBancarioLineaId <= 0)
                return BadRequest(new { message = "Debe seleccionar un movimiento en libros y una línea del extracto." });

            var conciliacion = await _context.ConciliacionesBancarias.FirstOrDefaultAsync(c => c.Id == dto.ConciliacionBancariaId);
            if (conciliacion == null) return NotFound();
            await _access.ValidarAccesoYRolAsync(User, conciliacion.EmpresaId, "AdminEmpresa", "Contador");
            if (conciliacion.Estado == "Cerrada") return BadRequest(new { message = "La conciliación ya está cerrada." });

            var mov = await _context.MovimientosBancarios.FirstOrDefaultAsync(m => m.Id == dto.MovimientoBancarioId && m.EmpresaId == conciliacion.EmpresaId);
            var ext = await _context.ExtractosBancariosLineas.FirstOrDefaultAsync(e => e.Id == dto.ExtractoBancarioLineaId && e.EmpresaId == conciliacion.EmpresaId);
            if (mov == null || ext == null) return NotFound(new { message = "Movimiento o línea de extracto no encontrados." });

            var montoExt = ext.Abono > 0m ? ext.Abono : ext.Cargo;
            var det = new ConciliacionDetalle
            {
                ConciliacionBancariaId = conciliacion.Id,
                MovimientoBancarioId = mov.Id,
                ExtractoBancarioLineaId = ext.Id,
                TipoCruce = "MANUAL",
                MontoConciliado = montoExt,
                FechaCruce = DateTime.Now
            };
            _context.ConciliacionesDetalles.Add(det);
            mov.EstadoConciliacion = "CONCILIADO";
            ext.Estado = "CONCILIADO";
            ext.ConciliacionBancariaId = conciliacion.Id;

            await _context.SaveChangesAsync();
            await RecalcularTotalesConciliacionAsync(conciliacion);
            await _context.SaveChangesAsync();

            return Ok(await ArmarResumenConciliacionAsync(conciliacion.Id));
        }

        [HttpPost("conciliar/ajuste-extracto")]
        public async Task<IActionResult> CrearAjusteDesdeExtracto([FromBody] AjusteDesdeExtractoDto dto)
        {
            if (dto == null || dto.ConciliacionBancariaId <= 0 || dto.ExtractoBancarioLineaId <= 0 || dto.CuentaContableContrapartidaId <= 0)
                return BadRequest(new { message = "Indique la conciliación, la línea del extracto y la cuenta contable de contrapartida." });

            var conciliacion = await _context.ConciliacionesBancarias
                .Include(c => c.CuentaBancaria)
                .FirstOrDefaultAsync(c => c.Id == dto.ConciliacionBancariaId);
            if (conciliacion == null) return NotFound();
            await _access.ValidarAccesoYRolAsync(User, conciliacion.EmpresaId, "AdminEmpresa", "Contador");
            if (conciliacion.Estado == "Cerrada") return BadRequest(new { message = "La conciliación ya está cerrada." });

            var ext = await _context.ExtractosBancariosLineas.FirstOrDefaultAsync(e =>
                e.Id == dto.ExtractoBancarioLineaId && e.EmpresaId == conciliacion.EmpresaId);
            if (ext == null) return NotFound();
            if (ext.Estado == "CONCILIADO") return BadRequest(new { message = "La línea ya está conciliada." });

            var banco = conciliacion.CuentaBancaria!;
            var esIngreso = ext.Abono > 0m;
            var montoCuenta = esIngreso ? ext.Abono : ext.Cargo;
            var tasa = dto.TasaDeCambio > 0m ? dto.TasaDeCambio : 1m;
            var montoBs = string.Equals(banco.Moneda, "USD", StringComparison.OrdinalIgnoreCase)
                ? Math.Round(montoCuenta * tasa, 2)
                : Math.Round(montoCuenta, 2);

            using var transaction = await _context.Database.BeginTransactionAsync();
            try
            {
                var usuarioId = _access.GetUsuarioId(User) ?? 1;
                var asientoRes = await _motor.GenerarAsientoMovimientoBancarioAsync(
                    conciliacion.EmpresaId,
                    banco.CuentaContableId,
                    dto.CuentaContableContrapartidaId,
                    esIngreso,
                    montoBs,
                    ext.Fecha,
                    $"AJUSTE CONCILIACIÓN: {ext.Descripcion}",
                    ext.Referencia,
                    usuarioId);

                if (!asientoRes.Generada)
                    throw new InvalidOperationException(asientoRes.Advertencia ?? asientoRes.Mensaje);

                var mov = new MovimientoBancario
                {
                    EmpresaId = conciliacion.EmpresaId,
                    CuentaBancariaId = banco.Id,
                    AsientoContableId = asientoRes.AsientoId,
                    Fecha = ext.Fecha,
                    Tipo = esIngreso ? "INGRESO" : "EGRESO",
                    TipoMovimiento = esIngreso ? "NOTA_CREDITO" : "COMISION_BANCARIA",
                    Referencia = ext.Referencia,
                    Concepto = ext.Descripcion,
                    OrigenModulo = "CONCILIACION",
                    MontoMonedaCuenta = montoCuenta,
                    TasaDeCambio = tasa,
                    MontoBs = montoBs,
                    EstadoConciliacion = "CONCILIADO"
                };
                _context.MovimientosBancarios.Add(mov);
                await _context.SaveChangesAsync();

                var det = new ConciliacionDetalle
                {
                    ConciliacionBancariaId = conciliacion.Id,
                    MovimientoBancarioId = mov.Id,
                    ExtractoBancarioLineaId = ext.Id,
                    TipoCruce = "AJUSTE",
                    MontoConciliado = montoCuenta,
                    FechaCruce = DateTime.Now
                };
                _context.ConciliacionesDetalles.Add(det);
                ext.Estado = "CONCILIADO";
                ext.ConciliacionBancariaId = conciliacion.Id;

                await _context.SaveChangesAsync();
                await RecalcularTotalesConciliacionAsync(conciliacion);
                await _context.SaveChangesAsync();
                await transaction.CommitAsync();

                return Ok(await ArmarResumenConciliacionAsync(conciliacion.Id));
            }
            catch (InvalidOperationException ex)
            {
                await transaction.RollbackAsync();
                return BadRequest(new { message = ex.Message });
            }
        }

        [HttpPost("conciliar/{conciliacionId}/cerrar")]
        public async Task<IActionResult> CerrarConciliacion(int conciliacionId, [FromBody] CerrarConciliacionDto? dto)
        {
            var conciliacion = await _context.ConciliacionesBancarias.FirstOrDefaultAsync(c => c.Id == conciliacionId);
            if (conciliacion == null) return NotFound();
            await _access.ValidarAccesoYRolAsync(User, conciliacion.EmpresaId, "AdminEmpresa", "Contador");
            if (conciliacion.Estado == "Cerrada") return BadRequest(new { message = "La conciliación ya está cerrada." });

            await RecalcularTotalesConciliacionAsync(conciliacion);
            conciliacion.Estado = "Cerrada";
            conciliacion.FechaCierre = DateTime.Now;
            if (!string.IsNullOrWhiteSpace(dto?.Observaciones))
                conciliacion.Observaciones = dto.Observaciones;

            await _context.SaveChangesAsync();
            return Ok(await ArmarResumenConciliacionAsync(conciliacion.Id));
        }

        private async Task RecalcularTotalesConciliacionAsync(ConciliacionBancaria conciliacion)
        {
            var (saldoLibros, pendIn, pendOut) = await _bancos.CalcularSaldoCuentaAsync(
                conciliacion.EmpresaId, conciliacion.CuentaBancariaId, conciliacion.FechaCorte);
            conciliacion.SaldoLibros = saldoLibros;
            conciliacion.PartidasTransitoIngresos = pendIn;
            conciliacion.PartidasTransitoEgresos = pendOut;
            // Saldo banco conciliado = SaldoExtracto + Depósitos en tránsito - Pagos/Cheques en tránsito
            var saldoBancoAjustado = conciliacion.SaldoExtractoBanco + pendIn - pendOut;
            conciliacion.Diferencia = Math.Round(saldoBancoAjustado - saldoLibros, 2);
        }

        private async Task<object> ArmarResumenConciliacionAsync(int conciliacionId)
        {
            var c = await _context.ConciliacionesBancarias
                .AsNoTracking()
                .Include(x => x.CuentaBancaria)
                .Include(x => x.Detalles)
                .FirstAsync(x => x.Id == conciliacionId);

            var finCorte = c.FechaCorte.Date.AddDays(1);
            var movsPendientes = await _context.MovimientosBancarios
                .AsNoTracking()
                .Where(m => m.EmpresaId == c.EmpresaId
                    && m.CuentaBancariaId == c.CuentaBancariaId
                    && m.EstadoConciliacion == "PENDIENTE"
                    && m.Fecha < finCorte)
                .OrderBy(m => m.Fecha)
                .ToListAsync();

            var extractoPendientes = await _context.ExtractosBancariosLineas
                .AsNoTracking()
                .Where(e => e.EmpresaId == c.EmpresaId
                    && e.CuentaBancariaId == c.CuentaBancariaId
                    && e.Estado == "PENDIENTE"
                    && e.Fecha < finCorte)
                .OrderBy(e => e.Fecha)
                .ToListAsync();

            return new
            {
                conciliacion = c,
                movsPendientes,
                extractoPendientes
            };
        }

        // =====================================================================
        // 5. PUENTE CAJA -> BANCO (LIQUIDACIÓN AGRUPADA POR MÉTODO / TURNO)
        // =====================================================================

        [HttpGet("caja/pendientes")]
        public async Task<IActionResult> GetCajaPendienteBanco(
            [FromQuery] int empresaId,
            [FromQuery] int? cajaSesionId = null)
        {
            if (empresaId <= 0)
                return BadRequest(new { message = "empresaId es obligatorio." });
            await _access.ValidarAccesoYRolAsync(User, empresaId,
                "AdminEmpresa", "Contador", "Auditor", "FacturacionCaja");

            var query = _context.MovimientosCaja
                .AsNoTracking()
                .Include(m => m.CajaSesion)
                .Include(m => m.CuentaBancariaSugerida)
                .Where(m => m.EmpresaId == empresaId
                    && (m.Tipo == "INGRESO" || m.Tipo == "EGRESO")
                    && (m.EstadoLiquidacion == "PENDIENTE_CIERRE" || m.EstadoLiquidacion == "PENDIENTE_DEPOSITO"));

            if (cajaSesionId.HasValue && cajaSesionId.Value > 0)
                query = query.Where(m => m.CajaSesionId == cajaSesionId.Value);

            var movs = await query
                .OrderBy(m => m.CajaSesionId)
                .ThenBy(m => m.MetodoPago)
                .ThenBy(m => m.Fecha)
                .ToListAsync();

            var grupos = movs
                .GroupBy(m => new
                {
                    m.CajaSesionId,
                    Cajero = m.CajaSesion != null ? m.CajaSesion.Usuario : (m.Usuario ?? "Administración"),
                    FechaTurno = m.CajaSesion != null ? m.CajaSesion.FechaApertura.Date : m.Fecha.Date,
                    SesionAbierta = m.CajaSesion != null && m.CajaSesion.IsAbierta,
                    m.MetodoPago,
                    m.Moneda,
                    m.CuentaBancariaSugeridaId,
                    BancoSugerido = m.CuentaBancariaSugerida != null
                        ? $"{m.CuentaBancariaSugerida.Banco} · {m.CuentaBancariaSugerida.NumeroCuenta} ({m.CuentaBancariaSugerida.Moneda})"
                        : null
                })
                .Select(g => new
                {
                    g.Key.CajaSesionId,
                    g.Key.Cajero,
                    g.Key.FechaTurno,
                    g.Key.SesionAbierta,
                    g.Key.MetodoPago,
                    g.Key.Moneda,
                    g.Key.CuentaBancariaSugeridaId,
                    g.Key.BancoSugerido,
                    SugiereIndividual = g.Key.MetodoPago is "TRANSFERENCIA" or "PAGO_MOVIL" or "ZELLE",
                    Cantidad = g.Count(),
                    TotalUSD = Math.Round(g.Sum(x => (x.Tipo == "EGRESO" ? -1m : 1m) * x.MontoUSD), 2),
                    TotalVES = Math.Round(g.Sum(x => (x.Tipo == "EGRESO" ? -1m : 1m) * x.MontoVES), 2),
                    MovimientoCajaIds = g.Select(x => x.Id).ToList(),
                    Items = g.Select(x => new
                    {
                        x.Id,
                        x.Tipo,
                        x.Fecha,
                        x.MetodoPago,
                        x.Moneda,
                        x.CuentaBancariaSugeridaId,
                        x.OrigenModulo,
                        x.OrigenId,
                        x.Referencia,
                        x.Concepto,
                        x.MontoUSD,
                        x.MontoVES,
                        x.EstadoLiquidacion
                    }).ToList()
                })
                .OrderByDescending(g => g.FechaTurno)
                .ThenBy(g => g.MetodoPago)
                .ToList();

            return Ok(new { grupos, totalMovimientos = movs.Count });
        }

        [HttpPost("liquidar-caja")]
        public async Task<IActionResult> LiquidarCajaABanco([FromBody] LiquidarCajaBancosDto dto)
        {
            if (dto == null || dto.EmpresaId <= 0 || dto.Lotes == null || dto.Lotes.Count == 0)
                return BadRequest(new { message = "Debe especificar al menos un lote o depósito de caja para liquidar." });

            await _access.ValidarAccesoYRolAsync(User, dto.EmpresaId, "AdminEmpresa", "Contador", "FacturacionCaja");

            var usuarioId = _access.GetUsuarioId(User) ?? 1;
            var fechaLiq = dto.Fecha == default ? DateTime.Now : dto.Fecha;
            var tasaRef = dto.TasaDeCambio > 0m ? dto.TasaDeCambio : 1m;
            if (tasaRef <= 1m)
            {
                var tasaBcv = await _context.TasaDeCambio
                    .Where(t => t.MonedaOrigen == "USD" && t.MonedaDestino == "VES"
                        && (t.EmpresaId == dto.EmpresaId || t.EmpresaId == null))
                    .OrderByDescending(t => t.EmpresaId == dto.EmpresaId)
                    .ThenByDescending(t => t.FechaVigencia)
                    .Select(t => t.Tasa)
                    .FirstOrDefaultAsync();
                if (tasaBcv > 0m) tasaRef = tasaBcv;
            }

            using var transaction = await _context.Database.BeginTransactionAsync();
            try
            {
                var resultados = new List<object>();

                foreach (var lote in dto.Lotes)
                {
                    if (lote.MovimientoCajaIds == null || lote.MovimientoCajaIds.Count == 0)
                        return BadRequest(new { message = "Cada lote debe incluir al menos un movimiento de caja." });
                    if (lote.CuentaBancariaDestinoId <= 0)
                        return BadRequest(new { message = "Debe seleccionar la cuenta bancaria destino para cada lote a liquidar." });

                    var banco = await _context.CuentasBancarias
                        .AsNoTracking()
                        .FirstOrDefaultAsync(b => b.Id == lote.CuentaBancariaDestinoId
                            && b.EmpresaId == dto.EmpresaId
                            && b.Activa);
                    if (banco == null)
                        return BadRequest(new { message = $"Cuenta bancaria #{lote.CuentaBancariaDestinoId} no encontrada o inactiva." });

                    var idsLote = lote.MovimientoCajaIds.Distinct().ToList();
                    var movs = await _context.MovimientosCaja
                        .Where(m => m.EmpresaId == dto.EmpresaId && idsLote.Contains(m.Id))
                        .OrderBy(m => m.Id)
                        .ToListAsync();

                    if (movs.Count != idsLote.Count)
                        return BadRequest(new { message = "Uno o más movimientos de caja no pertenecen a la empresa." });
                    if (movs.Any(m => m.EstadoLiquidacion == "LIQUIDADO_BANCO" || m.EstadoLiquidacion == "ANULADO"))
                        return BadRequest(new { message = "Uno o más movimientos de caja ya fueron liquidados o están anulados." });
                    if (movs.Any(m => m.Tipo != "INGRESO" && m.Tipo != "EGRESO"))
                        return BadRequest(new { message = "Tipo de movimiento de caja no válido para liquidación." });

                    var metodoPrincipal = movs.First().MetodoPago;
                    var sesionId = movs.Select(m => m.CajaSesionId).FirstOrDefault(id => id.HasValue);
                    var cuentaCajaOrigenId = movs.Select(m => m.CuentaContableCajaId).FirstOrDefault(id => id.HasValue);

                    var sumUsd = Math.Round(movs.Sum(m => (m.Tipo == "EGRESO" ? -1m : 1m) * m.MontoUSD), 2);
                    var sumVes = Math.Round(movs.Sum(m => (m.Tipo == "EGRESO" ? -1m : 1m) * m.MontoVES), 2);
                    var brutoEnMonedaBanco = string.Equals(banco.Moneda, "USD", StringComparison.OrdinalIgnoreCase)
                        ? (Math.Abs(sumUsd) > 0m ? sumUsd : Math.Round(sumVes / tasaRef, 2))
                        : (Math.Abs(sumVes) > 0m ? sumVes : Math.Round(sumUsd * tasaRef, 2));

                    if (brutoEnMonedaBanco < -0.01m)
                    {
                        return BadRequest(new { message = $"El neto seleccionado en caja ({brutoEnMonedaBanco:0.00} {banco.Moneda}) es negativo y no puede depositarse en banco." });
                    }
                    if (brutoEnMonedaBanco <= 0.01m)
                    {
                        foreach (var mc in movs)
                            mc.EstadoLiquidacion = "LIQUIDADO_BANCO";
                        await _context.SaveChangesAsync();
                        resultados.Add(new
                        {
                            metodoPago = metodoPrincipal,
                            cantidadMovimientos = movs.Count,
                            banco = banco.Banco,
                            montoBanco = 0m,
                            moneda = banco.Moneda,
                            compensadoEnCero = true
                        });
                        continue;
                    }

                    var montoLiquidarMonedaBanco = lote.MontoLiquidarCuenta.HasValue && lote.MontoLiquidarCuenta.Value > 0m
                        ? Math.Round(lote.MontoLiquidarCuenta.Value, 2)
                        : brutoEnMonedaBanco;

                    if (montoLiquidarMonedaBanco > brutoEnMonedaBanco + 0.01m)
                    {
                        return BadRequest(new
                        {
                            message = $"El monto a liquidar ({montoLiquidarMonedaBanco:0.00} {banco.Moneda}) no puede exceder el total de caja seleccionado ({brutoEnMonedaBanco:0.00} {banco.Moneda})."
                        });
                    }

                    // Si el usuario deposita solo una parte del efectivo (deja fondo/saldo en gaveta),
                    // creamos un MovimientoCaja remanente para el saldo no depositado.
                    var sobranteMonedaBanco = Math.Round(brutoEnMonedaBanco - montoLiquidarMonedaBanco, 2);
                    if (sobranteMonedaBanco > 0.01m)
                    {
                        var esUsdBanco = string.Equals(banco.Moneda, "USD", StringComparison.OrdinalIgnoreCase);
                        var sobranteUsd = esUsdBanco ? sobranteMonedaBanco : Math.Round(sobranteMonedaBanco / tasaRef, 2);
                        var sobranteVes = esUsdBanco ? Math.Round(sobranteMonedaBanco * tasaRef, 2) : sobranteMonedaBanco;

                        _context.MovimientosCaja.Add(new MovimientoCaja
                        {
                            EmpresaId = dto.EmpresaId,
                            CajaSesionId = sesionId,
                            Tipo = "INGRESO",
                            MetodoPago = metodoPrincipal,
                            Moneda = movs.First().Moneda,
                            MontoUSD = sobranteUsd,
                            MontoVES = sobranteVes,
                            OrigenModulo = movs.First().OrigenModulo,
                            OrigenId = movs.First().OrigenId,
                            CuentaContableCajaId = cuentaCajaOrigenId,
                            EstadoLiquidacion = "PENDIENTE_DEPOSITO",
                            Concepto = $"Saldo en caja tras depósito parcial ({lote.ReferenciaLote ?? "S/R"})",
                            Fecha = fechaLiq,
                            Usuario = User.Identity?.Name ?? movs.First().Usuario
                        });
                    }

                    var brutoCajaBs = string.Equals(banco.Moneda, "USD", StringComparison.OrdinalIgnoreCase)
                        ? Math.Round(montoLiquidarMonedaBanco * tasaRef, 2)
                        : montoLiquidarMonedaBanco;

                    var comisionBs = Math.Round(Math.Max(0m, lote.ComisionBancariaBs), 2);
                    var retencionIslrPosBs = Math.Round(Math.Max(0m, lote.RetencionIslrPosBs), 2);
                    if ((comisionBs + retencionIslrPosBs) >= brutoCajaBs)
                        return BadRequest(new { message = "La suma de comisión bancaria y retención ISLR POS no puede ser mayor o igual al monto liquidado." });

                    if (lote.LiquidarComoIndividuales && sobranteMonedaBanco > 0.01m)
                        return BadRequest(new { message = "La aprobación 1 a 1 requiere liquidar el monto completo de las transferencias seleccionadas." });

                    var netoBancoBs = Math.Round(brutoCajaBs - comisionBs - retencionIslrPosBs, 2);
                    var netoEnMonedaBanco = string.Equals(banco.Moneda, "USD", StringComparison.OrdinalIgnoreCase)
                        ? Math.Round(netoBancoBs / tasaRef, 2)
                        : netoBancoBs;

                    var tipoMovBanco = metodoPrincipal switch
                    {
                        "PUNTO_VENTA" => "CIERRE_LOTE_POS",
                        "TRANSFERENCIA" => "TRANSFERENCIA_CAJA",
                        "PAGO_MOVIL" => lote.LiquidarComoIndividuales ? "PAGO_MOVIL_INDIVIDUAL" : "CONSOLIDADO_PAGO_MOVIL",
                        "ZELLE" => lote.LiquidarComoIndividuales ? "ZELLE_INDIVIDUAL" : "CONSOLIDADO_ZELLE",
                        _ => "DEPOSITO_CAJA"
                    };

                    var turnoTag = sesionId.HasValue ? $"Turno #{sesionId.Value}" : "Caja";
                    var refTxt = string.IsNullOrWhiteSpace(lote.ReferenciaLote) ? null : lote.ReferenciaLote.Trim();
                    var conceptoDefault = $"{tipoMovBanco.Replace('_', ' ')} ({turnoTag} · {movs.Count} ops){(refTxt != null ? $" Lote/Ref {refTxt}" : string.Empty)}";
                    var conceptoFinal = string.IsNullOrWhiteSpace(lote.Concepto) ? conceptoDefault : lote.Concepto.Trim();

                    var asientoRes = await _motor.GenerarAsientoLiquidacionCajaBancoAsync(
                        dto.EmpresaId,
                        banco,
                        cuentaCajaOrigenId,
                        brutoCajaBs,
                        netoBancoBs,
                        comisionBs,
                        lote.CuentaComisionId,
                        fechaLiq,
                        refTxt,
                        conceptoFinal,
                        usuarioId,
                        retencionIslrPosBs,
                        lote.CuentaIslrPosId);

                    if (!asientoRes.Generada)
                        throw new InvalidOperationException(asientoRes.Advertencia ?? asientoRes.Mensaje);

                    if (lote.LiquidarComoIndividuales)
                    {
                        foreach (var mc in movs)
                        {
                            var brutoMcBs = string.Equals(banco.Moneda, "USD", StringComparison.OrdinalIgnoreCase)
                                ? Math.Round(mc.MontoUSD * tasaRef, 2)
                                : (mc.MontoVES > 0m ? Math.Round(mc.MontoVES, 2) : Math.Round(mc.MontoUSD * tasaRef, 2));
                            var prop = brutoCajaBs > 0m ? brutoMcBs / brutoCajaBs : 0m;
                            var comMc = Math.Round(comisionBs * prop, 2);
                            var islrMc = Math.Round(retencionIslrPosBs * prop, 2);
                            var netoMcBs = Math.Round(brutoMcBs - comMc - islrMc, 2);
                            var netoMcCta = string.Equals(banco.Moneda, "USD", StringComparison.OrdinalIgnoreCase)
                                ? Math.Round(netoMcBs / tasaRef, 2)
                                : netoMcBs;

                            var movInd = await _bancos.RegistrarMovimientoAutomaticoAsync(
                                dto.EmpresaId,
                                banco.Id,
                                banco.CuentaContableId,
                                asientoRes.AsientoId,
                                fechaLiq,
                                "INGRESO",
                                tipoMovBanco,
                                string.IsNullOrWhiteSpace(mc.Referencia) ? refTxt : mc.Referencia.Trim(),
                                mc.Concepto ?? conceptoFinal,
                                mc.OrigenModulo ?? "CAJA",
                                mc.OrigenId ?? mc.Id,
                                netoMcBs,
                                tasaRef,
                                netoMcCta,
                                saveChanges: true);

                            if (movInd != null)
                            {
                                movInd.ComisionBancariaBs = comMc;
                                movInd.RetencionIslrPosBs = islrMc;
                            }

                            mc.EstadoLiquidacion = "LIQUIDADO_BANCO";
                            mc.MovimientoBancarioId = movInd?.Id;
                            mc.AsientoLiquidacionId = asientoRes.AsientoId;

                            resultados.Add(new
                            {
                                metodoPago = mc.MetodoPago,
                                cantidadMovimientos = 1,
                                banco = banco.Banco,
                                movimientoBancarioId = movInd?.Id,
                                referencia = movInd?.Referencia,
                                asientoId = asientoRes.AsientoId,
                                montoBanco = netoMcCta,
                                comisionBancariaBs = comMc,
                                retencionIslrPosBs = islrMc,
                                moneda = banco.Moneda
                            });
                        }
                        await _context.SaveChangesAsync();
                        continue;
                    }

                    var movBanco = await _bancos.RegistrarMovimientoAutomaticoAsync(
                        dto.EmpresaId,
                        banco.Id,
                        banco.CuentaContableId,
                        asientoRes.AsientoId,
                        fechaLiq,
                        "INGRESO",
                        tipoMovBanco,
                        refTxt,
                        conceptoFinal,
                        "CAJA",
                        sesionId ?? movs.First().Id,
                        netoBancoBs,
                        tasaRef,
                        netoEnMonedaBanco,
                        saveChanges: true);

                    if (movBanco != null)
                    {
                        movBanco.ComisionBancariaBs = comisionBs;
                        movBanco.RetencionIslrPosBs = retencionIslrPosBs;
                    }

                    foreach (var mc in movs)
                    {
                        mc.EstadoLiquidacion = "LIQUIDADO_BANCO";
                        mc.MovimientoBancarioId = movBanco?.Id;
                        mc.AsientoLiquidacionId = asientoRes.AsientoId;
                    }

                    await _context.SaveChangesAsync();

                    resultados.Add(new
                    {
                        metodoPago = metodoPrincipal,
                        cantidadMovimientos = movs.Count,
                        banco = banco.Banco,
                        movimientoBancarioId = movBanco?.Id,
                        asientoId = asientoRes.AsientoId,
                        montoBanco = netoEnMonedaBanco,
                        comisionBancariaBs = comisionBs,
                        retencionIslrPosBs = retencionIslrPosBs,
                        moneda = banco.Moneda
                    });
                }

                await transaction.CommitAsync();
                return Ok(new
                {
                    message = $"Se liquidaron {resultados.Count} lote(s) de caja hacia banco correctamente.",
                    resultados
                });
            }
            catch (InvalidOperationException ex)
            {
                await transaction.RollbackAsync();
                return BadRequest(new { message = ex.Message });
            }
        }

        [HttpGet("reporte-caja-diaria")]
        public async Task<IActionResult> GetReporteCajaDiaria(
            [FromQuery] int empresaId,
            [FromQuery] DateTime? fechaInicio = null,
            [FromQuery] DateTime? fechaFin = null)
        {
            if (empresaId <= 0)
                return BadRequest(new { message = "empresaId es obligatorio." });
            await _access.ValidarAccesoYRolAsync(User, empresaId,
                "AdminEmpresa", "Contador", "Auditor", "FacturacionCaja");

            var inicio = (fechaInicio ?? DateHelper.GetVenezuelaTime()).Date;
            var finIncl = (fechaFin ?? inicio).Date;
            if (finIncl < inicio) finIncl = inicio;
            var finExcl = finIncl.AddDays(1);

            var ventas = await _context.Ventas
                .AsNoTracking()
                .Include(v => v.Cliente)
                .Include(v => v.Pagos)
                .Where(v => v.EmpresaId == empresaId
                    && v.FechaVenta >= inicio
                    && v.FechaVenta < finExcl
                    && (v.Origen == null || v.Origen != "Fiscal"))
                .OrderBy(v => v.FechaVenta)
                .ThenBy(v => v.VentaId)
                .ToListAsync();

            var ventasVigentes = ventas.Where(v => !v.IsAnulada).ToList();

            var anticipos = await _context.AnticiposPacientes
                .AsNoTracking()
                .Include(a => a.Paciente)
                .Include(a => a.CuentaBancaria)
                .Where(a => a.EmpresaId == empresaId
                    && a.Estado != "ANULADO"
                    && a.Fecha >= inicio
                    && a.Fecha < finExcl)
                .OrderBy(a => a.Fecha)
                .ThenBy(a => a.Id)
                .ToListAsync();

            var tasaDia = ventasVigentes.OrderByDescending(v => v.FechaVenta).Select(v => v.TasaDeCambio).FirstOrDefault();
            if (tasaDia <= 0m)
                tasaDia = anticipos.OrderByDescending(a => a.Fecha).Select(a => a.TasaDeCambio).FirstOrDefault();
            if (tasaDia <= 0m)
            {
                tasaDia = await _context.TasaDeCambio
                    .AsNoTracking()
                    .Where(t => t.MonedaOrigen == "USD" && t.MonedaDestino == "VES"
                        && (t.EmpresaId == empresaId || t.EmpresaId == null))
                    .OrderByDescending(t => t.EmpresaId == empresaId)
                    .ThenByDescending(t => t.FechaVigencia)
                    .Select(t => t.Tasa)
                    .FirstOrDefaultAsync();
            }

            var cuadroPacientes = new List<object>();
            decimal totalFacturadoBs = 0m;
            decimal totalRecibidoBs = 0m;
            decimal anticiposRecibidosHoyBs = 0m;
            decimal anticiposAplicadosHoyBs = 0m;
            decimal saldoEnviadoACxCBs = 0m;

            foreach (var v in ventasVigentes)
            {
                var tasaV = v.TasaDeCambio > 0m ? v.TasaDeCambio : (tasaDia > 0m ? tasaDia : 1m);
                var pagos = v.Pagos ?? new List<VentaPago>();

                decimal SumExt(params string[] tokens) => Math.Round(
                    pagos.Where(p => tokens.Any(t => p.MetodoPago.ToUpperInvariant().Contains(t)))
                         .Sum(p => p.MontoMonedaExt > 0m ? p.MontoMonedaExt : Math.Round(p.MontoMonedaBase * tasaV, 2)), 2);
                decimal SumUsd(params string[] tokens) => Math.Round(
                    pagos.Where(p => tokens.Any(t => p.MetodoPago.ToUpperInvariant().Contains(t)))
                         .Sum(p => p.MontoMonedaBase), 2);

                var transferencia = SumExt("TRANSFERENCIA");
                var pagoMovil = SumExt("PAGO_MOVIL");
                var efectivoBs = SumExt("EFECTIVO_VES");
                var debitoPos = SumExt("PUNTO_VENTA", "PUNTO_BDV", "PUNTO_BANCAMIGA");
                var cashUsd = SumUsd("EFECTIVO_USD", "METAL");
                var cashEquivBs = SumExt("EFECTIVO_USD", "METAL");
                var zelleUsd = SumUsd("ZELLE");
                var zelleEquivBs = SumExt("ZELLE");
                var anticipoAplicado = Math.Round(v.TotalAplicadoAnticiposVES, 2);

                var esNc = string.Equals(v.TipoDocumento, "NC", StringComparison.OrdinalIgnoreCase);
                var signo = esNc ? -1m : 1m;
                var recibidoHoy = Math.Round(transferencia + pagoMovil + efectivoBs + debitoPos + cashEquivBs + zelleEquivBs, 2);
                var facturadoBs = Math.Round(signo * (v.TotalMonedaExt > 0m
                    ? v.TotalMonedaExt
                    : v.TotalMonedaBase * tasaV), 2);

                var cxcBs = 0m;
                if (!esNc && (v.EsCredito || v.EsVentaMixta || v.EsVentaCashea))
                    cxcBs = Math.Max(0m, Math.Round(facturadoBs - recibidoHoy - anticipoAplicado, 2));

                var difBs = Math.Round(facturadoBs - recibidoHoy, 2);
                var difUsd = tasaV > 0m ? Math.Round(difBs / tasaV, 2) : 0m;

                totalFacturadoBs += facturadoBs;
                totalRecibidoBs += recibidoHoy;
                anticiposAplicadosHoyBs += anticipoAplicado;
                saldoEnviadoACxCBs += cxcBs;

                var obs = new List<string>();
                if (v.EsVentaCashea) obs.Add($"Cashea ({v.NumeroOrdenCashea ?? "Orden"})");
                else if (v.EsVentaMixta) obs.Add($"Mixta ({v.FinanciadorTipo ?? "CxC"})");
                else if (v.EsCredito) obs.Add("Crédito / Carta Aval");
                if (anticipoAplicado > 0m) obs.Add($"Aplica anticipo Bs. {anticipoAplicado:N2}");

                cuadroPacientes.Add(new
                {
                    tipoOperacion = "FACTURA",
                    fecha = v.FechaVenta,
                    departamento = v.Usuario ?? "Caja",
                    paciente = v.Cliente?.Nombre ?? "Cliente",
                    rif = v.Cliente?.Rif ?? "",
                    numeroFactura = v.NumeroFactura,
                    numeroControl = v.NumeroControl,
                    transferencia = Math.Round(transferencia + pagoMovil, 2),
                    transferenciaSolo = transferencia,
                    pagoMovil,
                    efectivoBs,
                    anticipoAplicado,
                    debitoPos,
                    creditoPos = 0m,
                    cashUsd,
                    cashEquivBs,
                    zelleUsd,
                    zelleEquivBs,
                    cxc = cxcBs,
                    recibidoBs = recibidoHoy,
                    facturadoBs,
                    diferenciaBs = difBs,
                    diferenciaUsd = difUsd,
                    tasaBCV = tasaV,
                    observacion = string.Join(" · ", obs)
                });
            }

            foreach (var a in anticipos)
            {
                var montoVes = a.MontoVES > 0m ? Math.Round(a.MontoVES, 2) : Math.Round(a.MontoUSD * a.TasaDeCambio, 2);
                var montoUsd = Math.Round(a.MontoUSD, 2);

                decimal transf = a.MetodoPago == "TRANSFERENCIA" ? montoVes : 0m;
                decimal pm = a.MetodoPago == "PAGO_MOVIL" ? montoVes : 0m;
                decimal efBs = a.MetodoPago == "EFECTIVO_VES" ? montoVes : 0m;
                decimal pos = a.MetodoPago == "PUNTO_VENTA" ? montoVes : 0m;
                decimal cashUsd = a.MetodoPago == "EFECTIVO_USD" ? montoUsd : 0m;
                decimal cashBs = a.MetodoPago == "EFECTIVO_USD" ? montoVes : 0m;
                decimal zelleUsd = a.MetodoPago == "ZELLE" ? montoUsd : 0m;
                decimal zelleBs = a.MetodoPago == "ZELLE" ? montoVes : 0m;

                totalRecibidoBs += montoVes;
                anticiposRecibidosHoyBs += montoVes;

                cuadroPacientes.Add(new
                {
                    tipoOperacion = "ANTICIPO",
                    fecha = a.Fecha,
                    departamento = a.Departamento ?? "ADMISION",
                    paciente = a.Paciente?.Nombre ?? "Paciente",
                    rif = a.Paciente?.Rif ?? "",
                    numeroFactura = $"ANT-{a.Id}",
                    numeroControl = a.Referencia,
                    transferencia = Math.Round(transf + pm, 2),
                    transferenciaSolo = transf,
                    pagoMovil = pm,
                    efectivoBs = efBs,
                    anticipoAplicado = 0m,
                    debitoPos = pos,
                    creditoPos = 0m,
                    cashUsd,
                    cashEquivBs = cashBs,
                    zelleUsd,
                    zelleEquivBs = zelleBs,
                    cxc = 0m,
                    recibidoBs = montoVes,
                    facturadoBs = 0m,
                    diferenciaBs = -montoVes,
                    diferenciaUsd = -montoUsd,
                    tasaBCV = a.TasaDeCambio,
                    observacion = string.IsNullOrWhiteSpace(a.Observacion)
                        ? $"Anticipo {a.Departamento} ({a.Estado})"
                        : $"Anticipo {a.Departamento}: {a.Observacion}"
                });
            }

            // Cuadro 2: Relación Bancaria y Custodia del Día
            var movsCajaDia = await _context.MovimientosCaja
                .AsNoTracking()
                .Include(m => m.CuentaBancariaSugerida)
                .Where(m => m.EmpresaId == empresaId
                    && m.Tipo == "INGRESO"
                    && m.EstadoLiquidacion != "ANULADO"
                    && m.Fecha >= inicio
                    && m.Fecha < finExcl)
                .OrderBy(m => m.Fecha)
                .ThenBy(m => m.Id)
                .ToListAsync();

            var movsBancoIdsDeCaja = movsCajaDia
                .Where(mc => mc.MovimientoBancarioId.HasValue)
                .Select(mc => mc.MovimientoBancarioId!.Value)
                .Distinct()
                .ToList();

            var movsBancoDia = await _context.MovimientosBancarios
                .AsNoTracking()
                .Include(m => m.CuentaBancaria)
                .Where(m => m.EmpresaId == empresaId
                    && m.Tipo == "INGRESO"
                    && m.EstadoConciliacion != "ANULADO"
                    && ((m.Fecha >= inicio && m.Fecha < finExcl)
                        || movsBancoIdsDeCaja.Contains(m.Id)))
                .OrderBy(m => m.Fecha)
                .ThenBy(m => m.Id)
                .ToListAsync();

            var cuadroBancos = new List<object>();

            foreach (var mb in movsBancoDia)
            {
                var esPos = (mb.TipoMovimiento ?? "").Contains("POS", StringComparison.OrdinalIgnoreCase);
                var esTransfPm = (mb.TipoMovimiento ?? "").Contains("TRANSFER", StringComparison.OrdinalIgnoreCase)
                    || (mb.TipoMovimiento ?? "").Contains("PAGO_MOVIL", StringComparison.OrdinalIgnoreCase)
                    || (mb.OrigenModulo is "VENTA" or "ANTICIPO");
                var esZelle = (mb.TipoMovimiento ?? "").Contains("ZELLE", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(mb.CuentaBancaria?.TipoCuenta, "ZELLE", StringComparison.OrdinalIgnoreCase);
                var esCashUsd = !esZelle && string.Equals(mb.CuentaBancaria?.Moneda, "USD", StringComparison.OrdinalIgnoreCase);

                var montoNetoBs = Math.Round(mb.MontoBs, 2);
                cuadroBancos.Add(new
                {
                    origen = "BANCO_LIQUIDADO",
                    fecha = mb.Fecha,
                    referencia = mb.Referencia ?? "S/R",
                    banco = mb.CuentaBancaria != null ? $"{mb.CuentaBancaria.Banco} · {mb.CuentaBancaria.NumeroCuenta}" : "Banco",
                    efectivoBs = (!esPos && !esTransfPm && !esZelle && !esCashUsd) ? montoNetoBs : 0m,
                    cashUsd = (esCashUsd || esZelle) ? Math.Round(mb.MontoMonedaCuenta, 2) : 0m,
                    tarjetasBs = esPos ? Math.Round(montoNetoBs + mb.ComisionBancariaBs + mb.RetencionIslrPosBs, 2) : 0m,
                    transferenciaBs = esTransfPm && !esZelle ? montoNetoBs : 0m,
                    comisionBancariaBs = Math.Round(mb.ComisionBancariaBs, 2),
                    retencionIslrPosBs = Math.Round(mb.RetencionIslrPosBs, 2),
                    totalBs = montoNetoBs,
                    estado = mb.EstadoConciliacion
                });
            }

            var pendientesCaja = movsCajaDia.Where(m => m.EstadoLiquidacion != "LIQUIDADO_BANCO").ToList();
            // Canales bancarios 1 a 1 aún en caja puente
            foreach (var mc in pendientesCaja.Where(m => m.MetodoPago is "TRANSFERENCIA" or "PAGO_MOVIL" or "ZELLE"))
            {
                var esZelle = mc.MetodoPago == "ZELLE";
                cuadroBancos.Add(new
                {
                    origen = "CAJA_PUENTE_1A1",
                    fecha = mc.Fecha,
                    referencia = mc.Referencia ?? "S/R",
                    banco = mc.CuentaBancariaSugerida != null
                        ? $"{mc.CuentaBancariaSugerida.Banco} · {mc.CuentaBancariaSugerida.NumeroCuenta} (Pend. Despacho)"
                        : $"Caja Puente ({mc.MetodoPago})",
                    efectivoBs = 0m,
                    cashUsd = esZelle ? Math.Round(mc.MontoUSD, 2) : 0m,
                    tarjetasBs = 0m,
                    transferenciaBs = !esZelle ? Math.Round(mc.MontoVES, 2) : 0m,
                    comisionBancariaBs = 0m,
                    retencionIslrPosBs = 0m,
                    totalBs = Math.Round(mc.MontoVES, 2),
                    estado = mc.EstadoLiquidacion
                });
            }

            // Canales de gaveta / lote aún en custodia de caja
            foreach (var grp in pendientesCaja
                .Where(m => m.MetodoPago is not ("TRANSFERENCIA" or "PAGO_MOVIL" or "ZELLE"))
                .GroupBy(m => new { Fecha = m.Fecha.Date, m.MetodoPago }))
            {
                var isPos = grp.Key.MetodoPago.Contains("PUNTO");
                var isUsd = grp.Key.MetodoPago.Contains("USD") || grp.Key.MetodoPago.Contains("METAL");
                var isVes = grp.Key.MetodoPago == "EFECTIVO_VES";
                var totalVesGrp = Math.Round(grp.Sum(x => x.MontoVES), 2);
                cuadroBancos.Add(new
                {
                    origen = "CAJA_CUSTODIA",
                    fecha = grp.Key.Fecha,
                    referencia = $"{grp.Count()} ops",
                    banco = $"Custodia Caja · {grp.Key.MetodoPago}",
                    efectivoBs = isVes ? totalVesGrp : 0m,
                    cashUsd = isUsd ? Math.Round(grp.Sum(x => x.MontoUSD), 2) : 0m,
                    tarjetasBs = isPos ? totalVesGrp : 0m,
                    transferenciaBs = 0m,
                    comisionBancariaBs = 0m,
                    retencionIslrPosBs = 0m,
                    totalBs = totalVesGrp,
                    estado = "EN_CUSTODIA"
                });
            }

            var diferenciaConciliacionBs = Math.Round(
                totalFacturadoBs - totalRecibidoBs - saldoEnviadoACxCBs - anticiposAplicadosHoyBs + anticiposRecibidosHoyBs, 2);

            var controles = ventas.Where(v => !string.IsNullOrWhiteSpace(v.NumeroControl)).Select(v => v.NumeroControl!).ToList();
            var facturasSolo = ventas.Where(v => string.IsNullOrWhiteSpace(v.TipoDocumento) || v.TipoDocumento == "FAC").ToList();

            return Ok(new
            {
                resumenEjecutivo = new
                {
                    fechaInicio = inicio,
                    fechaFin = finIncl,
                    tasaDia = Math.Round(tasaDia, 4),
                    totalFacturadoBs = Math.Round(totalFacturadoBs, 2),
                    totalRecibidoBs = Math.Round(totalRecibidoBs, 2),
                    anticiposRecibidosHoyBs = Math.Round(anticiposRecibidosHoyBs, 2),
                    anticiposAplicadosHoyBs = Math.Round(anticiposAplicadosHoyBs, 2),
                    saldoEnviadoACxCBs = Math.Round(saldoEnviadoACxCBs, 2),
                    diferenciaConciliacionBs
                },
                cuadroPacientes,
                cuadroBancos,
                correlativos = new
                {
                    facturaInicial = facturasSolo.FirstOrDefault()?.NumeroFactura,
                    facturaFinal = facturasSolo.LastOrDefault()?.NumeroFactura,
                    controlInicial = controles.FirstOrDefault(),
                    controlFinal = controles.LastOrDefault(),
                    cantidadEmitidas = facturasSolo.Count(v => !v.IsAnulada),
                    cantidadAnuladas = facturasSolo.Count(v => v.IsAnulada)
                }
            });
        }
    }

    public class LiquidarCajaBancosDto
    {
        public int EmpresaId { get; set; }
        public DateTime Fecha { get; set; }
        public decimal TasaDeCambio { get; set; } = 1m;
        public List<LoteLiquidacionCajaDto> Lotes { get; set; } = new();
    }

    public class LoteLiquidacionCajaDto
    {
        public List<int> MovimientoCajaIds { get; set; } = new();
        public int CuentaBancariaDestinoId { get; set; }
        public string? ReferenciaLote { get; set; }
        public decimal? MontoLiquidarCuenta { get; set; }
        public decimal ComisionBancariaBs { get; set; } = 0m;
        public int? CuentaComisionId { get; set; }
        public decimal RetencionIslrPosBs { get; set; } = 0m;
        public int? CuentaIslrPosId { get; set; }
        public bool LiquidarComoIndividuales { get; set; } = false;
        public string? Concepto { get; set; }
    }

    public class RegistrarMovimientoBancarioDto
    {
        public int EmpresaId { get; set; }
        public int CuentaBancariaId { get; set; }
        public int? CuentaContableContrapartidaId { get; set; }
        public DateTime Fecha { get; set; }
        public string Tipo { get; set; } = "EGRESO";
        public string TipoMovimiento { get; set; } = "MANUAL";
        public string? Referencia { get; set; }
        public string Concepto { get; set; } = string.Empty;
        public decimal MontoMonedaCuenta { get; set; }
        public decimal TasaDeCambio { get; set; } = 1m;
    }

    public class TransferenciaBancariaDto
    {
        public int EmpresaId { get; set; }
        public int CuentaOrigenId { get; set; }
        public int CuentaDestinoId { get; set; }
        public DateTime Fecha { get; set; }
        public decimal MontoOrigen { get; set; }
        public decimal TasaDeCambio { get; set; } = 1m;
        public string? Referencia { get; set; }
        public string? Concepto { get; set; }
    }

    public class ImportarExtractoDto
    {
        public int EmpresaId { get; set; }
        public int CuentaBancariaId { get; set; }
        public List<LineaExtractoInput> Lineas { get; set; } = new();
    }

    public class LineaExtractoInput
    {
        public DateTime Fecha { get; set; }
        public string? Referencia { get; set; }
        public string? Descripcion { get; set; }
        public decimal Cargo { get; set; }
        public decimal Abono { get; set; }
        public decimal? SaldoBanco { get; set; }
    }

    public class EjecutarConciliacionDto
    {
        public int EmpresaId { get; set; }
        public int CuentaBancariaId { get; set; }
        public DateTime FechaCorte { get; set; }
        public decimal SaldoExtractoBanco { get; set; }
    }

    public class ConciliarManualDto
    {
        public int ConciliacionBancariaId { get; set; }
        public int MovimientoBancarioId { get; set; }
        public int ExtractoBancarioLineaId { get; set; }
    }

    public class AjusteDesdeExtractoDto
    {
        public int ConciliacionBancariaId { get; set; }
        public int ExtractoBancarioLineaId { get; set; }
        public int CuentaContableContrapartidaId { get; set; }
        public decimal TasaDeCambio { get; set; } = 1m;
    }

    public class CerrarConciliacionDto
    {
        public string? Observaciones { get; set; }
    }
}
