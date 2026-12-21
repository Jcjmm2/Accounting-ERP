using System.Security.Claims;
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
    public class AnticiposController : ControllerBase
    {
        private static readonly HashSet<string> MetodosBancariosDirectos = new(StringComparer.OrdinalIgnoreCase)
        {
            "TRANSFERENCIA", "PAGO_MOVIL", "ZELLE"
        };

        private static readonly HashSet<string> MetodosPermitidos = new(StringComparer.OrdinalIgnoreCase)
        {
            "EFECTIVO_USD", "EFECTIVO_VES", "TRANSFERENCIA", "PAGO_MOVIL", "ZELLE", "PUNTO_VENTA"
        };

        private readonly TytedContext _context;
        private readonly EmpresaAccessService _access;
        private readonly BancosService _bancos;
        private readonly MotorAsientosAutomaticos _motor;

        public AnticiposController(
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

        [HttpGet]
        public async Task<IActionResult> Listar(
            [FromQuery] int empresaId,
            [FromQuery] int? pacienteId = null,
            [FromQuery] string? estado = null,
            [FromQuery] DateTime? desde = null,
            [FromQuery] DateTime? hasta = null)
        {
            if (empresaId <= 0)
                return BadRequest(new { message = "empresaId es obligatorio." });
            await _access.ValidarAccesoYRolAsync(User, empresaId,
                "AdminEmpresa", "Contador", "Auditor", "FacturacionCaja");

            var query = _context.AnticiposPacientes
                .AsNoTracking()
                .Include(a => a.Paciente)
                .Include(a => a.CuentaBancaria)
                .Where(a => a.EmpresaId == empresaId);

            if (pacienteId.HasValue && pacienteId.Value > 0)
                query = query.Where(a => a.PacienteId == pacienteId.Value);
            if (!string.IsNullOrWhiteSpace(estado))
                query = query.Where(a => a.Estado == estado.Trim().ToUpperInvariant());
            if (desde.HasValue)
                query = query.Where(a => a.Fecha >= desde.Value.Date);
            if (hasta.HasValue)
                query = query.Where(a => a.Fecha < hasta.Value.Date.AddDays(1));

            var lista = await query
                .OrderByDescending(a => a.Fecha)
                .ThenByDescending(a => a.Id)
                .Select(a => new
                {
                    a.Id,
                    a.EmpresaId,
                    a.Fecha,
                    a.PacienteId,
                    PacienteNombre = a.Paciente != null ? a.Paciente.Nombre : "",
                    PacienteRif = a.Paciente != null ? a.Paciente.Rif : "",
                    a.CajaSesionId,
                    a.Usuario,
                    a.Departamento,
                    a.MetodoPago,
                    a.CuentaBancariaId,
                    BancoNombre = a.CuentaBancaria != null ? $"{a.CuentaBancaria.Banco} · {a.CuentaBancaria.NumeroCuenta}" : null,
                    a.Referencia,
                    a.MontoUSD,
                    a.MontoVES,
                    a.TasaDeCambio,
                    a.SaldoDisponibleUSD,
                    a.SaldoDisponibleVES,
                    a.Estado,
                    a.Observacion,
                    a.AsientoContableId,
                    a.LoteCasheaOrigenId
                })
                .ToListAsync();

            return Ok(lista);
        }

        [HttpGet("disponibles")]
        public async Task<IActionResult> ObtenerDisponibles(
            [FromQuery] int empresaId,
            [FromQuery] int? pacienteId = null,
            [FromQuery] int? clienteId = null)
        {
            if (empresaId <= 0)
                return BadRequest(new { message = "empresaId es obligatorio." });
            await _access.ValidarAccesoYRolAsync(User, empresaId,
                "AdminEmpresa", "Contador", "Auditor", "FacturacionCaja");

            var query = _context.AnticiposPacientes
                .AsNoTracking()
                .Include(a => a.Paciente)
                .Include(a => a.CuentaBancaria)
                .Where(a => a.EmpresaId == empresaId
                    && a.SaldoDisponibleUSD > 0.005m
                    && a.Estado != "ANULADO"
                    && a.Estado != "APLICADO_TOTAL"
                    && a.Estado != "DEVUELTO");

            var targetId = (pacienteId.HasValue && pacienteId.Value > 0) ? pacienteId : clienteId;
            if (targetId.HasValue && targetId.Value > 0)
                query = query.Where(a => a.PacienteId == targetId.Value);

            var disponibles = await query
                .OrderBy(a => a.Fecha)
                .ThenBy(a => a.Id)
                .Select(a => new
                {
                    a.Id,
                    a.Fecha,
                    a.PacienteId,
                    PacienteNombre = a.Paciente != null ? a.Paciente.Nombre : "",
                    PacienteRif = a.Paciente != null ? a.Paciente.Rif : "",
                    a.Departamento,
                    a.MetodoPago,
                    a.CuentaBancariaId,
                    BancoNombre = a.CuentaBancaria != null ? $"{a.CuentaBancaria.Banco} · {a.CuentaBancaria.NumeroCuenta}" : null,
                    a.Referencia,
                    a.MontoUSD,
                    a.MontoVES,
                    a.TasaDeCambio,
                    a.SaldoDisponibleUSD,
                    a.SaldoDisponibleVES,
                    a.Estado,
                    a.Observacion,
                    a.LoteCasheaOrigenId
                })
                .ToListAsync();

            return Ok(disponibles);
        }

        [HttpPost]
        public async Task<IActionResult> Crear([FromBody] CrearAnticipoPacienteDto dto)
        {
            if (dto is null || dto.EmpresaId <= 0)
                return BadRequest(new { message = "empresaId es obligatorio." });
            await _access.ValidarAccesoYRolAsync(User, dto.EmpresaId, "AdminEmpresa", "FacturacionCaja");

            if (dto.PacienteId <= 0)
                return BadRequest(new { message = "Debe seleccionar el paciente beneficiario del anticipo." });

            var paciente = await _context.Clientes
                .AsNoTracking()
                .FirstOrDefaultAsync(c => c.Id == dto.PacienteId && c.EmpresaId == dto.EmpresaId);
            if (paciente == null)
                return BadRequest(new { message = "El paciente seleccionado no existe en esta empresa." });

            var metodo = (dto.MetodoPago ?? "").Trim().ToUpperInvariant();
            if (!MetodosPermitidos.Contains(metodo))
                return BadRequest(new { message = $"Método de pago '{dto.MetodoPago}' no válido para anticipo." });

            var requiereBanco = MetodosBancariosDirectos.Contains(metodo);
            if (requiereBanco)
            {
                if (!dto.CuentaBancariaId.HasValue || dto.CuentaBancariaId.Value <= 0)
                    return BadRequest(new { message = $"El método {metodo} exige seleccionar Banco Destino." });
                if (string.IsNullOrWhiteSpace(dto.Referencia))
                    return BadRequest(new { message = $"El método {metodo} exige N° de Referencia." });
            }

            CuentaBancaria? bancoDestino = null;
            if (dto.CuentaBancariaId.HasValue && dto.CuentaBancariaId.Value > 0)
            {
                bancoDestino = await _context.CuentasBancarias
                    .AsNoTracking()
                    .FirstOrDefaultAsync(b => b.Id == dto.CuentaBancariaId.Value && b.EmpresaId == dto.EmpresaId);
                if (bancoDestino == null)
                    return BadRequest(new { message = "La cuenta bancaria seleccionada no pertenece a esta empresa." });
            }

            var tasa = dto.TasaDeCambio;
            if (tasa <= 0m)
            {
                tasa = await _context.TasaDeCambio
                    .AsNoTracking()
                    .Where(t => t.MonedaOrigen == "USD" && t.MonedaDestino == "VES"
                        && (t.EmpresaId == dto.EmpresaId || t.EmpresaId == null))
                    .OrderByDescending(t => t.EmpresaId == dto.EmpresaId)
                    .ThenByDescending(t => t.FechaVigencia)
                    .Select(t => t.Tasa)
                    .FirstOrDefaultAsync();
            }
            if (tasa <= 0m)
                return BadRequest(new { message = "La tasa de cambio BCV debe ser mayor que cero." });

            var montoUsd = Math.Round(dto.MontoUSD, 2, MidpointRounding.AwayFromZero);
            var montoVes = Math.Round(dto.MontoVES, 2, MidpointRounding.AwayFromZero);
            if (montoUsd <= 0m && montoVes > 0m)
                montoUsd = Math.Round(montoVes / tasa, 2, MidpointRounding.AwayFromZero);
            if (montoVes <= 0m && montoUsd > 0m)
                montoVes = Math.Round(montoUsd * tasa, 2, MidpointRounding.AwayFromZero);

            if (montoUsd <= 0m || montoVes <= 0m)
                return BadRequest(new { message = "El monto del anticipo debe ser mayor que cero." });

            var fecha = dto.Fecha == default ? DateHelper.GetVenezuelaTime() : dto.Fecha;
            try
            {
                await _access.ValidarPeriodoAbiertoAsync(dto.EmpresaId, fecha);
            }
            catch (InvalidOperationException ex)
            {
                return BadRequest(new { message = ex.Message });
            }

            var usuarioActual = ObtenerUsuarioAutenticado();
            var usuarioId = await ObtenerUsuarioIdAsync();
            var sesionActiva = await _context.CajaSesiones
                .AsNoTracking()
                .OrderByDescending(s => s.FechaApertura)
                .FirstOrDefaultAsync(s => s.IsAbierta && s.EmpresaId == dto.EmpresaId && s.Usuario == usuarioActual);

            if (sesionActiva == null && !requiereBanco)
            {
                return BadRequest(new
                {
                    message = $"No hay sesión de caja abierta para {usuarioActual}. Abra caja para recibir anticipos en efectivo o POS."
                });
            }

            using var tx = await _context.Database.BeginTransactionAsync();
            try
            {
                var depto = string.IsNullOrWhiteSpace(dto.Departamento)
                    ? "ADMISION"
                    : dto.Departamento.Trim().ToUpperInvariant();
                var refNorm = string.IsNullOrWhiteSpace(dto.Referencia) ? null : dto.Referencia.Trim();

                var anticipo = new AnticipoPaciente
                {
                    EmpresaId = dto.EmpresaId,
                    Fecha = fecha,
                    PacienteId = paciente.Id,
                    CajaSesionId = sesionActiva?.Id,
                    Usuario = usuarioActual,
                    Departamento = depto,
                    MetodoPago = metodo,
                    CuentaBancariaId = dto.CuentaBancariaId,
                    Referencia = refNorm,
                    MontoUSD = montoUsd,
                    MontoVES = montoVes,
                    TasaDeCambio = tasa,
                    SaldoDisponibleUSD = montoUsd,
                    SaldoDisponibleVES = montoVes,
                    Estado = "DISPONIBLE",
                    Observacion = string.IsNullOrWhiteSpace(dto.Observacion) ? null : dto.Observacion.Trim()
                };

                _context.AnticiposPacientes.Add(anticipo);
                await _context.SaveChangesAsync();

                var resAsiento = await _motor.GenerarAsientoAnticipoPacienteAsync(
                    anticipo, usuarioId, sesionActiva?.CuentaContableId);
                if (!resAsiento.Generada)
                {
                    await tx.RollbackAsync();
                    return BadRequest(new { message = resAsiento.Advertencia ?? resAsiento.Mensaje });
                }

                anticipo.AsientoContableId = resAsiento.AsientoId;

                if (sesionActiva != null)
                {
                    var esUsd = metodo is "EFECTIVO_USD" or "ZELLE";
                    _context.MovimientosCaja.Add(new MovimientoCaja
                    {
                        EmpresaId = dto.EmpresaId,
                        CajaSesionId = sesionActiva.Id,
                        Tipo = "INGRESO",
                        MetodoPago = metodo,
                        Moneda = esUsd ? "USD" : "VES",
                        MontoUSD = montoUsd,
                        MontoVES = montoVes,
                        Referencia = refNorm,
                        OrigenModulo = "ANTICIPO",
                        OrigenId = anticipo.Id,
                        CuentaContableCajaId = sesionActiva.CuentaContableId,
                        CuentaBancariaSugeridaId = dto.CuentaBancariaId,
                        EstadoLiquidacion = "PENDIENTE_CIERRE",
                        Concepto = $"Anticipo {paciente.Nombre} ({depto})",
                        Fecha = fecha,
                        Usuario = usuarioActual
                    });
                }
                else if (bancoDestino != null)
                {
                    var montoCuenta = string.Equals(bancoDestino.Moneda, "USD", StringComparison.OrdinalIgnoreCase)
                        ? montoUsd
                        : montoVes;
                    await _bancos.RegistrarMovimientoAutomaticoAsync(
                        dto.EmpresaId,
                        bancoDestino.Id,
                        null,
                        anticipo.AsientoContableId,
                        fecha,
                        "INGRESO",
                        "ANTICIPO_PACIENTE",
                        refNorm ?? $"ANT-{anticipo.Id}",
                        $"Anticipo {paciente.Nombre} ({depto})",
                        "ANTICIPO",
                        anticipo.Id,
                        montoCuenta,
                        tasa,
                        null,
                        saveChanges: false);
                }

                await _context.SaveChangesAsync();
                await tx.CommitAsync();

                return Ok(new
                {
                    anticipo.Id,
                    anticipo.EmpresaId,
                    anticipo.Fecha,
                    anticipo.PacienteId,
                    PacienteNombre = paciente.Nombre,
                    anticipo.Departamento,
                    anticipo.MetodoPago,
                    anticipo.CuentaBancariaId,
                    BancoNombre = bancoDestino != null ? $"{bancoDestino.Banco} · {bancoDestino.NumeroCuenta}" : null,
                    anticipo.Referencia,
                    anticipo.MontoUSD,
                    anticipo.MontoVES,
                    anticipo.TasaDeCambio,
                    anticipo.SaldoDisponibleUSD,
                    anticipo.SaldoDisponibleVES,
                    anticipo.Estado,
                    anticipo.AsientoContableId
                });
            }
            catch (InvalidOperationException ex)
            {
                await tx.RollbackAsync();
                return BadRequest(new { message = ex.Message });
            }
            catch (Exception ex)
            {
                await tx.RollbackAsync();
                return BadRequest(new { message = $"Error al registrar anticipo: {ex.Message}" });
            }
        }

        [HttpPost("{id:int}/anular")]
        public async Task<IActionResult> Anular(int id, [FromQuery] int empresaId)
        {
            if (empresaId <= 0)
                return BadRequest(new { message = "empresaId es obligatorio." });
            await _access.ValidarAccesoYRolAsync(User, empresaId, "AdminEmpresa", "FacturacionCaja");

            var anticipo = await _context.AnticiposPacientes
                .FirstOrDefaultAsync(a => a.Id == id && a.EmpresaId == empresaId);
            if (anticipo == null)
                return NotFound(new { message = "Anticipo no encontrado." });
            if (anticipo.Estado == "ANULADO")
                return BadRequest(new { message = "El anticipo ya está anulado." });

            var aplicado = await _context.VentasAnticiposAplicados
                .AsNoTracking()
                .AnyAsync(va => va.AnticipoPacienteId == anticipo.Id && va.EmpresaId == empresaId);
            if (aplicado || anticipo.SaldoDisponibleUSD < anticipo.MontoUSD - 0.01m)
                return BadRequest(new { message = "No se puede anular un anticipo que ya fue aplicado a una factura. Anule primero la factura." });

            var movsCaja = await _context.MovimientosCaja
                .Where(m => m.EmpresaId == empresaId && m.OrigenModulo == "ANTICIPO" && m.OrigenId == anticipo.Id && m.EstadoLiquidacion != "ANULADO")
                .ToListAsync();
            if (movsCaja.Any(m => m.EstadoLiquidacion == "LIQUIDADO_BANCO"))
                return BadRequest(new { message = "No se puede anular el anticipo porque su cobro ya fue liquidado en banco." });

            using var tx = await _context.Database.BeginTransactionAsync();
            try
            {
                foreach (var mc in movsCaja)
                    mc.EstadoLiquidacion = "ANULADO";

                var movsBancos = await _context.MovimientosBancarios
                    .Where(mb => mb.EmpresaId == empresaId && mb.OrigenModulo == "ANTICIPO" && mb.OrigenId == anticipo.Id && mb.EstadoConciliacion == "PENDIENTE")
                    .ToListAsync();
                foreach (var mb in movsBancos)
                    mb.EstadoConciliacion = "ANULADO";

                if (anticipo.AsientoContableId.HasValue)
                {
                    var asientoOrig = await _context.AsientosContables
                        .Include(a => a.Detalles)
                        .AsNoTracking()
                        .FirstOrDefaultAsync(a => a.Id == anticipo.AsientoContableId.Value && a.EmpresaId == empresaId);
                    if (asientoOrig != null && asientoOrig.Detalles.Count > 0)
                    {
                        var usuarioId = await ObtenerUsuarioIdAsync();
                        var rev = new AsientoContable
                        {
                            EmpresaId = empresaId,
                            PeriodoContableId = asientoOrig.PeriodoContableId,
                            NumeroComprobante = string.Empty,
                            FechaComprobante = DateHelper.GetVenezuelaTime(),
                            Concepto = $"Reversión Anticipo #{anticipo.Id} ({asientoOrig.NumeroComprobante})",
                            TipoComprobante = "Diario",
                            OrigenGeneracion = OrigenGeneracionAsiento.MotorFiscal,
                            Estado = "Aprobado",
                            UsuarioId = usuarioId,
                            Detalles = asientoOrig.Detalles.Select(d => new AsientoDetalle
                            {
                                CuentaContableId = d.CuentaContableId,
                                Debe = d.Haber,
                                Haber = d.Debe,
                                Referencia = d.Referencia
                            }).ToList()
                        };
                        var countExist = await _context.AsientosContables.CountAsync(a => a.EmpresaId == empresaId && a.PeriodoContableId == asientoOrig.PeriodoContableId);
                        rev.NumeroComprobante = $"REV-ANT-{countExist + 1:0000}";
                        _context.AsientosContables.Add(rev);
                    }
                }

                anticipo.Estado = "ANULADO";
                anticipo.SaldoDisponibleUSD = 0m;
                anticipo.SaldoDisponibleVES = 0m;

                await _context.SaveChangesAsync();
                await tx.CommitAsync();
                return Ok(new { message = "Anticipo anulado correctamente." });
            }
            catch (Exception ex)
            {
                await tx.RollbackAsync();
                return BadRequest(new { message = $"Error al anular anticipo: {ex.Message}" });
            }
        }

        [HttpPost("{id:int}/devolver")]
        public async Task<IActionResult> Devolver(int id, [FromBody] DevolverAnticipoDto dto)
        {
            if (dto == null || dto.EmpresaId <= 0)
                return BadRequest(new { message = "empresaId es obligatorio." });
            await _access.ValidarAccesoYRolAsync(User, dto.EmpresaId, "AdminEmpresa", "Contador", "FacturacionCaja");

            var anticipo = await _context.AnticiposPacientes
                .Include(a => a.Paciente)
                .FirstOrDefaultAsync(a => a.Id == id && a.EmpresaId == dto.EmpresaId);
            if (anticipo == null)
                return NotFound(new { message = "Anticipo no encontrado." });
            if (anticipo.Estado == "ANULADO" || anticipo.Estado == "DEVUELTO")
                return BadRequest(new { message = $"El anticipo ya se encuentra en estado '{anticipo.Estado}'." });
            if (anticipo.SaldoDisponibleUSD <= 0.005m)
                return BadRequest(new { message = "El anticipo no tiene saldo disponible para devolver." });
            if (dto.MontoUSD <= 0m || dto.MontoUSD > anticipo.SaldoDisponibleUSD + 0.005m)
                return BadRequest(new { message = $"Monto inválido. Debe ser mayor a 0 y no exceder el saldo disponible (${anticipo.SaldoDisponibleUSD:0.00} USD)." });

            var montoDevolverUsd = Math.Min(Math.Round(dto.MontoUSD, 2, MidpointRounding.AwayFromZero), Math.Round(anticipo.SaldoDisponibleUSD, 2, MidpointRounding.AwayFromZero));
            var tasaDev = dto.TasaDeCambio > 0m ? dto.TasaDeCambio : anticipo.TasaDeCambio;
            if (tasaDev <= 0m)
                return BadRequest(new { message = "La tasa de cambio para la devolución debe ser mayor que cero." });

            var fechaDev = DateHelper.GetVenezuelaTime();
            try
            {
                await _access.ValidarPeriodoAbiertoAsync(dto.EmpresaId, fechaDev);
            }
            catch (InvalidOperationException ex)
            {
                return BadRequest(new { message = ex.Message });
            }

            CuentaBancaria? bancoSalida = null;
            if (dto.CuentaBancariaId.HasValue && dto.CuentaBancariaId.Value > 0)
            {
                bancoSalida = await _context.CuentasBancarias
                    .AsNoTracking()
                    .FirstOrDefaultAsync(b => b.Id == dto.CuentaBancariaId.Value && b.EmpresaId == dto.EmpresaId && b.Activa);
                if (bancoSalida == null)
                    return BadRequest(new { message = "La cuenta bancaria seleccionada no existe o está inactiva." });
            }

            var usuarioActual = ObtenerUsuarioAutenticado();
            CajaSesion? sesionAbierta = null;
            if (bancoSalida == null && !dto.CuentaContableCajaBancoId.HasValue)
            {
                sesionAbierta = await _context.CajaSesiones
                    .AsNoTracking()
                    .OrderByDescending(s => s.FechaApertura)
                    .FirstOrDefaultAsync(s => s.IsAbierta && s.EmpresaId == dto.EmpresaId && s.Usuario == usuarioActual);
                if (sesionAbierta == null)
                {
                    return BadRequest(new { message = "Indique una cuenta bancaria o cuenta contable de caja/banco, o abra una sesión de caja." });
                }
            }

            var esDevolucionTotal = montoDevolverUsd >= Math.Round(anticipo.SaldoDisponibleUSD, 2, MidpointRounding.AwayFromZero) - 0.005m;
            var tasaOrigen = anticipo.TasaDeCambio > 0m ? anticipo.TasaDeCambio : tasaDev;
            var montoAnticipoOrigenBs = esDevolucionTotal
                ? Math.Round(anticipo.SaldoDisponibleVES, 2, MidpointRounding.AwayFromZero)
                : Math.Round(montoDevolverUsd * tasaOrigen, 2, MidpointRounding.AwayFromZero);
            if (montoAnticipoOrigenBs <= 0.005m)
                montoAnticipoOrigenBs = Math.Round(montoDevolverUsd * tasaOrigen, 2, MidpointRounding.AwayFromZero);

            var montoEgresoRealBs = Math.Round(montoDevolverUsd * tasaDev, 2, MidpointRounding.AwayFromZero);
            var usuarioId = await ObtenerUsuarioIdAsync();
            var refNorm = string.IsNullOrWhiteSpace(dto.Referencia) ? $"DEV-ANT-{anticipo.Id}" : dto.Referencia.Trim();

            using var tx = await _context.Database.BeginTransactionAsync();
            try
            {
                var resAsiento = await _motor.GenerarAsientoDevolucionAnticipoAsync(
                    anticipo,
                    montoAnticipoOrigenBs,
                    montoEgresoRealBs,
                    bancoSalida?.CuentaContableId ?? dto.CuentaContableCajaBancoId,
                    sesionAbierta?.CuentaContableId,
                    refNorm,
                    dto.Motivo,
                    fechaDev,
                    usuarioId);

                if (!resAsiento.Generada)
                {
                    await tx.RollbackAsync();
                    return BadRequest(new { message = resAsiento.Advertencia ?? resAsiento.Mensaje });
                }

                if (bancoSalida != null)
                {
                    var montoCuenta = string.Equals(bancoSalida.Moneda, "USD", StringComparison.OrdinalIgnoreCase)
                        ? montoDevolverUsd : montoEgresoRealBs;
                    await _bancos.RegistrarMovimientoAutomaticoAsync(
                        dto.EmpresaId,
                        bancoSalida.Id,
                        bancoSalida.CuentaContableId,
                        resAsiento.AsientoId,
                        fechaDev,
                        "EGRESO",
                        "DEVOLUCION_ANTICIPO",
                        refNorm,
                        $"Devolución Anticipo #{anticipo.Id} ({anticipo.Paciente?.Nombre ?? "Paciente"})",
                        "ANTICIPO",
                        anticipo.Id,
                        montoEgresoRealBs,
                        tasaDev,
                        montoCuenta,
                        saveChanges: false);
                }
                else if (sesionAbierta != null)
                {
                    _context.MovimientosCaja.Add(new MovimientoCaja
                    {
                        EmpresaId = dto.EmpresaId,
                        CajaSesionId = sesionAbierta.Id,
                        Tipo = "EGRESO",
                        MetodoPago = "EFECTIVO_USD",
                        Moneda = "USD",
                        MontoUSD = montoDevolverUsd,
                        MontoVES = montoEgresoRealBs,
                        Referencia = refNorm,
                        OrigenModulo = "ANTICIPO",
                        OrigenId = anticipo.Id,
                        CuentaContableCajaId = sesionAbierta.CuentaContableId,
                        EstadoLiquidacion = "PENDIENTE_CIERRE",
                        Concepto = $"Devolución Anticipo #{anticipo.Id} ({anticipo.Paciente?.Nombre ?? "Paciente"})",
                        Fecha = fechaDev,
                        Usuario = usuarioActual
                    });
                }

                anticipo.SaldoDisponibleUSD = Math.Round(Math.Max(0m, anticipo.SaldoDisponibleUSD - montoDevolverUsd), 2, MidpointRounding.AwayFromZero);
                anticipo.SaldoDisponibleVES = Math.Round(Math.Max(0m, anticipo.SaldoDisponibleVES - montoAnticipoOrigenBs), 2, MidpointRounding.AwayFromZero);
                if (anticipo.SaldoDisponibleUSD <= 0.005m)
                {
                    anticipo.SaldoDisponibleUSD = 0m;
                    anticipo.SaldoDisponibleVES = 0m;
                    anticipo.Estado = "DEVUELTO";
                }
                else
                {
                    anticipo.Estado = "APLICADO_PARCIAL";
                }

                if (!string.IsNullOrWhiteSpace(dto.Motivo))
                {
                    var notaDev = $"[Devolución ${montoDevolverUsd:0.00}: {dto.Motivo.Trim()}]";
                    var obsCombinada = string.IsNullOrWhiteSpace(anticipo.Observacion)
                        ? notaDev
                        : $"{anticipo.Observacion} | {notaDev}";
                    anticipo.Observacion = obsCombinada.Length > 300 ? obsCombinada[..300] : obsCombinada;
                }

                await _context.SaveChangesAsync();
                await tx.CommitAsync();

                return Ok(new
                {
                    anticipo.Id,
                    anticipo.Estado,
                    anticipo.SaldoDisponibleUSD,
                    anticipo.SaldoDisponibleVES,
                    montoDevueltoUSD = montoDevolverUsd,
                    montoDevueltoBs = montoEgresoRealBs,
                    diferencialCambiarioBs = Math.Round(montoEgresoRealBs - montoAnticipoOrigenBs, 2),
                    asientoId = resAsiento.AsientoId
                });
            }
            catch (Exception ex)
            {
                await tx.RollbackAsync();
                return BadRequest(new { message = $"Error al devolver anticipo: {ex.Message}" });
            }
        }

        private string ObtenerUsuarioAutenticado()
        {
            return User.FindFirstValue(ClaimTypes.Name)
                ?? User.FindFirstValue("unique_name")
                ?? User.FindFirstValue("username")
                ?? User.FindFirstValue(ClaimTypes.NameIdentifier)
                ?? string.Empty;
        }

        private Task<int> ObtenerUsuarioIdAsync()
        {
            return Task.FromResult(_access.GetUsuarioId(User) ?? 1);
        }
    }

    public class CrearAnticipoPacienteDto
    {
        public int EmpresaId { get; set; }
        public int PacienteId { get; set; }
        public DateTime Fecha { get; set; }
        public string? Departamento { get; set; }
        public string MetodoPago { get; set; } = "EFECTIVO_USD";
        public int? CuentaBancariaId { get; set; }
        public string? Referencia { get; set; }
        public decimal MontoUSD { get; set; }
        public decimal MontoVES { get; set; }
        public decimal TasaDeCambio { get; set; }
        public string? Observacion { get; set; }
    }

    public class DevolverAnticipoDto
    {
        public int EmpresaId { get; set; }
        public decimal MontoUSD { get; set; }
        public decimal TasaDeCambio { get; set; }
        public int? CuentaBancariaId { get; set; }
        public int? CuentaContableCajaBancoId { get; set; }
        public string? Referencia { get; set; }
        public string? Motivo { get; set; }
    }
}
