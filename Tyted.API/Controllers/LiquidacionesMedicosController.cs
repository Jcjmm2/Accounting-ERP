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
    public class LiquidacionesMedicosController : ControllerBase
    {
        private readonly TytedContext _context;
        private readonly EmpresaAccessService _access;
        private readonly MotorAsientosAutomaticos _motor;
        private readonly BancosService _bancos;
        private readonly ConfigService _config;
        private readonly IMotorCalculoIslrService _motorIslr;
        private readonly RetencionIslrService _retencionIslr;

        public LiquidacionesMedicosController(
            TytedContext context,
            EmpresaAccessService access,
            MotorAsientosAutomaticos motor,
            BancosService bancos,
            IMotorCalculoIslrService? motorIslr = null,
            RetencionIslrService? retencionIslr = null,
            ConfigService? config = null)
        {
            _context = context;
            _access = access;
            _motor = motor;
            _bancos = bancos;
            _config = config ?? new ConfigService(context);
            _motorIslr = motorIslr ?? new MotorCalculoIslrService(context, _config);
            _retencionIslr = retencionIslr ?? new RetencionIslrService(context, motor, _config, _motorIslr);
        }

        [HttpGet("pendientes")]
        public async Task<IActionResult> GetHonorariosPendientes(
            [FromQuery] int empresaId,
            [FromQuery] int? medicoId)
        {
            if (empresaId <= 0)
                return BadRequest(new { message = "empresaId es obligatorio." });
            await _access.ValidarAccesoYRolAsync(User, empresaId,
                "AdminEmpresa", "Contador", "Auditor", "FacturacionCaja");

            var liquidadosIds = await _context.LiquidacionesMedicosDetalles
                .AsNoTracking()
                .Include(d => d.LiquidacionMedico)
                .Where(d => d.LiquidacionMedico != null
                    && d.LiquidacionMedico.EmpresaId == empresaId
                    && d.LiquidacionMedico.Estado != "Anulada")
                .Select(d => d.VentaDetalleId)
                .ToListAsync();

            var query = _context.VentasDetalle
                .AsNoTracking()
                .Include(d => d.Venta)
                    .ThenInclude(v => v!.Cliente)
                .Include(d => d.Producto)
                .Where(d => d.EsCuentaDeTerceros
                    && d.MedicoId.HasValue
                    && d.Venta != null
                    && d.Venta.EmpresaId == empresaId
                    && !d.Venta.IsAnulada
                    && (d.Venta.TipoDocumento == "FAC"
                        || (d.Venta.TipoDocumento == "ND" && d.Venta.TipoAjuste != "REVERSO_NC")
                        || string.IsNullOrEmpty(d.Venta.TipoDocumento))
                    && d.Venta.EstadoFiscal != "ANULADA_NC"
                    && !liquidadosIds.Contains(d.IdDetalle));

            if (medicoId.HasValue && medicoId.Value > 0)
                query = query.Where(d => d.MedicoId == medicoId.Value);

            var detalles = await query
                .OrderBy(d => d.Venta!.FechaVenta)
                .ThenBy(d => d.IdDetalle)
                .ToListAsync();

            var medicosDict = await _context.Medicos
                .AsNoTracking()
                .Where(m => m.EmpresaId == empresaId)
                .ToDictionaryAsync(m => m.Id);

            var ventaIds = detalles.Select(d => d.VentaId).Distinct().ToList();
            var cxcList = await _context.CuentasPorCobrar
                .AsNoTracking()
                .Where(c => c.EmpresaId == empresaId && c.VentaId.HasValue && ventaIds.Contains(c.VentaId.Value))
                .ToListAsync();
            var cxcDict = cxcList
                .GroupBy(c => c.VentaId!.Value)
                .ToDictionary(g => g.Key, g => g.OrderBy(c => c.TipoCartera == "CASHEA" ? 0 : 1).First());
            var ordenesCasheaDict = await _context.OrdenesCashea
                .AsNoTracking()
                .Where(o => o.EmpresaId == empresaId && ventaIds.Contains(o.VentaId))
                .ToDictionaryAsync(o => o.VentaId);

            var detIds = detalles.Select(d => d.IdDetalle).ToList();
            var ajustesNeteoPendiente = detIds.Count > 0
                ? await _context.AjustesHonorariosMedicos
                    .AsNoTracking()
                    .Where(a => a.EmpresaId == empresaId
                        && !a.YaEstabaLiquidado
                        && a.TipoAjuste == "DEBITO_NC"
                        && a.DetalleFacturaOrigenId.HasValue
                        && detIds.Contains(a.DetalleFacturaOrigenId.Value)
                        && (a.Estado == "APLICADO_EN_PENDIENTE" || a.Estado == "COMPENSADO_AUTO" || a.Estado == "PENDIENTE"))
                    .ToListAsync()
                : new List<AjusteHonorarioMedico>();

            var items = detalles.Select(d =>
            {
                var v = d.Venta!;
                medicosDict.TryGetValue(d.MedicoId!.Value, out var med);

                string estatusCobro = "Contado";
                var tieneCxc = cxcDict.TryGetValue(v.VentaId, out var cxc);
                if (v.EsVentaCashea || string.Equals(v.FinanciadorTipo, "CASHEA", StringComparison.OrdinalIgnoreCase))
                {
                    if (ordenesCasheaDict.TryGetValue(v.VentaId, out var ord))
                        estatusCobro = string.Equals(ord.Estado, "LIQUIDADA", StringComparison.OrdinalIgnoreCase)
                            ? "Cashea Liquidada"
                            : "Cashea Pendiente";
                    else if (tieneCxc && cxc!.SaldoPendienteUSD <= 0.005m)
                        estatusCobro = "Cashea Liquidada";
                    else
                        estatusCobro = "Cashea Pendiente";
                }
                else if (v.EsCredito || v.EsVentaMixta || tieneCxc)
                {
                    if (tieneCxc)
                        estatusCobro = (string.Equals(cxc!.Estado, "Pagada", StringComparison.OrdinalIgnoreCase) || cxc.SaldoPendienteUSD <= 0.005m)
                            ? "CxC Cobrada"
                            : "CxC Pendiente";
                    else
                        estatusCobro = "CxC Pendiente";
                }

                var pctComision = d.PorcentajeComisionClinica > 0m
                    ? d.PorcentajeComisionClinica
                    : (med?.PorcentajeComisionClinica ?? 0m);

                var rawBrutoUsd = d.SubtotalLineaMonedaBase > 0m ? d.SubtotalLineaMonedaBase : d.TotalLineaMonedaBase;
                var rawBrutoBs = d.SubtotalLineaMonedaExt > 0m ? d.SubtotalLineaMonedaExt : d.TotalLineaMonedaExt;
                var brutoOrigUsd = Math.Round(rawBrutoUsd, 2);
                var brutoOrigBs = rawBrutoBs > 0m
                    ? Math.Round(rawBrutoBs, 2)
                    : Math.Round(brutoOrigUsd * (v.TasaDeCambio > 0m ? v.TasaDeCambio : 1m), 2);

                var ncsDetalle = ajustesNeteoPendiente.Where(a => a.DetalleFacturaOrigenId == d.IdDetalle).ToList();
                var montoAjustadoNcUsd = Math.Round(ncsDetalle.Sum(a => a.MontoBrutoUSD), 2);
                var montoAjustadoNcBs = Math.Round(ncsDetalle.Sum(a => a.MontoBrutoBs), 2);
                var notasCreditoAplicadas = ncsDetalle
                    .Select(a => a.NumeroNota)
                    .Where(n => !string.IsNullOrWhiteSpace(n))
                    .Distinct()
                    .ToList();

                var brutoUsd = Math.Round(brutoOrigUsd - montoAjustadoNcUsd, 2);
                var brutoBs = Math.Max(0m, Math.Round(brutoOrigBs - montoAjustadoNcBs, 2));

                if (brutoUsd <= 0.005m)
                    return null;

                var comUsd = Math.Round(brutoUsd * (pctComision / 100m), 2);
                var comBs = Math.Round(brutoBs * (pctComision / 100m), 2);

                return new
                {
                    ventaDetalleId = d.IdDetalle,
                    ventaId = v.VentaId,
                    numeroFactura = v.NumeroFactura,
                    numeroControl = v.NumeroControl,
                    fechaVenta = v.FechaVenta,
                    paciente = v.Paciente,
                    clienteNombre = v.Cliente?.Nombre ?? string.Empty,
                    esCredito = v.EsCredito,
                    estatusCobro,
                    medicoId = d.MedicoId.Value,
                    medicoNombre = med?.NombreCompleto ?? d.MedicoNombre ?? "Médico",
                    medicoRif = med?.Rif ?? d.MedicoRif ?? string.Empty,
                    medicoTipoPersonaIslr = med?.TipoPersonaISLR ?? "PNR",
                    medicoEsExentoIslr = med?.EsExentoIslr ?? false,
                    medicoConceptoIslrSugeridoId = med?.ConceptoIslrSugeridoId,
                    cuentaContablePasivo = !string.IsNullOrWhiteSpace(med?.CuentaContablePasivo) ? med!.CuentaContablePasivo : "2.1.1.1.08",
                    descripcion = d.Producto?.Descripcion ?? d.DescripcionFiscal ?? d.CodigoProd ?? "Honorario",
                    porcentajeComisionClinica = pctComision,
                    montoOriginalUSD = brutoOrigUsd,
                    montoOriginalBs = brutoOrigBs,
                    montoAjustadoNcUSD = montoAjustadoNcUsd,
                    montoAjustadoNcBs = montoAjustadoNcBs,
                    notasCreditoAplicadas,
                    montoBrutoUSD = brutoUsd,
                    montoBrutoBs = brutoBs,
                    montoComisionUSD = comUsd,
                    montoComisionBs = comBs,
                    netoMedicoUSD = Math.Round(brutoUsd - comUsd, 2),
                    netoMedicoBs = Math.Round(brutoBs - comBs, 2)
                };
            }).Where(x => x != null).Select(x => x!).ToList();

            var ajustesPendientesDb = await _context.AjustesHonorariosMedicos
                .AsNoTracking()
                .Include(a => a.Medico)
                .Where(a => a.EmpresaId == empresaId
                    && a.Estado == "PENDIENTE"
                    && ((a.TipoAjuste == "DEBITO_NC" && a.YaEstabaLiquidado)
                        || a.TipoAjuste == "CREDITO_ND")
                    && (!medicoId.HasValue || medicoId.Value <= 0 || a.MedicoId == medicoId.Value))
                .OrderBy(a => a.FechaRegistro)
                .ThenBy(a => a.Id)
                .ToListAsync();

            var compensadosAutoDb = await _context.AjustesHonorariosMedicos
                .AsNoTracking()
                .Include(a => a.Medico)
                .Where(a => a.EmpresaId == empresaId
                    && a.Estado == "COMPENSADO_AUTO"
                    && (!medicoId.HasValue || medicoId.Value <= 0 || a.MedicoId == medicoId.Value))
                .OrderByDescending(a => a.FechaRegistro)
                .ThenByDescending(a => a.Id)
                .Take(100)
                .ToListAsync();

            var compensadosAuto = compensadosAutoDb.Select(a => new
            {
                ajusteId = a.Id,
                medicoId = a.MedicoId,
                medicoNombre = a.Medico?.NombreCompleto ?? "Médico",
                medicoRif = a.Medico?.Rif ?? string.Empty,
                tipoAjuste = a.TipoAjuste,
                numeroNota = a.NumeroNota,
                numeroFacturaOrigen = a.NumeroFacturaOrigen,
                descripcionServicio = a.DescripcionServicio,
                fechaRegistro = a.FechaRegistro,
                montoBrutoUSD = Math.Round(a.MontoBrutoUSD, 2),
                montoBrutoBs = Math.Round(a.MontoBrutoBs, 2),
                netoMedicoUSD = Math.Round(a.NetoMedicoUSD, 2),
                netoMedicoBs = Math.Round(a.NetoMedicoBs, 2),
                observacion = a.Observacion
            }).ToList();

            var ajustesPendientes = ajustesPendientesDb.Select(a =>
            {
                var signo = string.Equals(a.TipoAjuste, "DEBITO_NC", StringComparison.OrdinalIgnoreCase) ? -1m : 1m;
                return new
                {
                    ajusteId = a.Id,
                    medicoId = a.MedicoId,
                    medicoNombre = a.Medico?.NombreCompleto ?? "Médico",
                    medicoRif = a.Medico?.Rif ?? string.Empty,
                    tipoAjuste = a.TipoAjuste,
                    yaEstabaLiquidado = a.YaEstabaLiquidado,
                    liquidacionOrigenId = a.LiquidacionOrigenId,
                    numeroNota = a.NumeroNota,
                    numeroFacturaOrigen = a.NumeroFacturaOrigen,
                    detalleFacturaOrigenId = a.DetalleFacturaOrigenId,
                    descripcionServicio = a.DescripcionServicio,
                    fechaRegistro = a.FechaRegistro,
                    montoBrutoUSD = Math.Round(signo * a.MontoBrutoUSD, 2),
                    montoBrutoBs = Math.Round(signo * a.MontoBrutoBs, 2),
                    porcentajeComisionClinica = a.PorcentajeComisionClinica,
                    netoMedicoUSD = Math.Round(signo * a.NetoMedicoUSD, 2),
                    netoMedicoBs = Math.Round(signo * a.NetoMedicoBs, 2),
                    observacion = a.Observacion
                };
            }).ToList();

            var resumenPorMedico = items
                .GroupBy(i => new { i.medicoId, i.medicoNombre, i.medicoRif, i.medicoTipoPersonaIslr, i.medicoEsExentoIslr, i.medicoConceptoIslrSugeridoId, i.cuentaContablePasivo })
                .Select(g =>
                {
                    var ajMed = ajustesPendientes.Where(a => a.medicoId == g.Key.medicoId).ToList();
                    var ajBrutoUsd = ajMed.Sum(a => a.montoBrutoUSD);
                    var ajBrutoBs = ajMed.Sum(a => a.montoBrutoBs);
                    var ajNetoUsd = ajMed.Sum(a => a.netoMedicoUSD);
                    return new
                    {
                        g.Key.medicoId,
                        g.Key.medicoNombre,
                        g.Key.medicoRif,
                        g.Key.medicoTipoPersonaIslr,
                        g.Key.medicoEsExentoIslr,
                        g.Key.medicoConceptoIslrSugeridoId,
                        g.Key.cuentaContablePasivo,
                        cantidadItems = g.Count(),
                        cantidadAjustes = ajMed.Count,
                        totalBrutoUSD = Math.Round(g.Sum(x => x.montoBrutoUSD) + ajBrutoUsd, 2),
                        totalBrutoBs = Math.Round(g.Sum(x => x.montoBrutoBs) + ajBrutoBs, 2),
                        disponibleCobradoUSD = Math.Round(g.Where(x => x.estatusCobro != "CxC Pendiente").Sum(x => x.netoMedicoUSD) + ajNetoUsd, 2),
                        pendienteCxcUSD = Math.Round(g.Where(x => x.estatusCobro == "CxC Pendiente").Sum(x => x.netoMedicoUSD), 2)
                    };
                })
                .OrderByDescending(x => x.totalBrutoUSD)
                .ToList();

            return Ok(new { items, ajustesPendientes, resumenPorMedico, compensadosAuto });
        }

        [HttpGet]
        public async Task<IActionResult> GetLiquidaciones([FromQuery] int empresaId, [FromQuery] int? medicoId)
        {
            if (empresaId <= 0)
                return BadRequest(new { message = "empresaId es obligatorio." });
            await _access.ValidarAccesoYRolAsync(User, empresaId,
                "AdminEmpresa", "Contador", "Auditor", "FacturacionCaja");

            var query = _context.LiquidacionesMedicos
                .AsNoTracking()
                .Include(l => l.Medico)
                .Include(l => l.Detalles)
                .Where(l => l.EmpresaId == empresaId);

            if (medicoId.HasValue && medicoId.Value > 0)
                query = query.Where(l => l.MedicoId == medicoId.Value);

            var lista = await query
                .OrderByDescending(l => l.FechaLiquidacion)
                .ThenByDescending(l => l.Id)
                .ToListAsync();

            var liqIds = lista.Select(l => l.Id).ToList();
            var retenciones = liqIds.Count > 0
                ? await _context.RetencionesIslrEmitidas
                    .AsNoTracking()
                    .Where(r => r.EmpresaId == empresaId && r.LiquidacionMedicoId.HasValue && liqIds.Contains(r.LiquidacionMedicoId.Value) && r.Estado == "Emitida")
                    .ToDictionaryAsync(r => r.LiquidacionMedicoId!.Value)
                : new Dictionary<int, RetencionIslrEmitida>();

            return Ok(lista.Select(l =>
            {
                retenciones.TryGetValue(l.Id, out var ret);
                return new
                {
                    l.Id,
                    l.EmpresaId,
                    l.NumeroLiquidacion,
                    l.MedicoId,
                    l.Medico,
                    l.FechaLiquidacion,
                    l.Estado,
                    l.TotalBrutoUSD,
                    l.PorcentajeComisionClinica,
                    l.MontoComisionClinicaUSD,
                    l.NetoMedicoUSD,
                    l.TasaDeCambio,
                    l.TotalBrutoBs,
                    l.MontoComisionClinicaBs,
                    l.PorcentajeIslr,
                    l.MontoSustraendoBs,
                    l.MontoIslrRetenidoBs,
                    l.NetoAPagarMedicoBs,
                    l.CuentaBancariaId,
                    l.CuentaContableBancoId,
                    l.ReferenciaPago,
                    l.NumeroFacturaMedico,
                    l.NumeroControlMedico,
                    l.FechaPago,
                    l.AsientoLiquidacionId,
                    l.AsientoPagoId,
                    l.Observaciones,
                    l.UsuarioId,
                    l.Detalles,
                    retencionIslr = ret == null ? null : new
                    {
                        ret.Id,
                        ret.NumeroComprobante,
                        ret.CodigoConcepto,
                        ret.PorcentajeRetencion,
                        ret.BaseImponibleBs,
                        ret.SustraendoBs,
                        ret.MontoRetenidoBs,
                        ret.FechaRetencion,
                        ret.EstadoDeclaracion
                    }
                };
            }));
        }

        [HttpPost]
        public async Task<IActionResult> CrearLiquidacion([FromBody] CrearLiquidacionMedicoDto dto)
        {
            if (dto == null || dto.EmpresaId <= 0 || dto.MedicoId <= 0)
                return BadRequest(new { message = "EmpresaId y MedicoId son obligatorios." });
            if (dto.VentaDetalleIds == null || dto.VentaDetalleIds.Count == 0)
                return BadRequest(new { message = "Seleccione al menos un honorario pendiente para liquidar." });

            await _access.ValidarAccesoYRolAsync(User, dto.EmpresaId, "AdminEmpresa", "Contador");

            var medico = await _context.Medicos
                .FirstOrDefaultAsync(m => m.Id == dto.MedicoId && m.EmpresaId == dto.EmpresaId);
            if (medico == null)
                return NotFound(new { message = "Médico no encontrado en esta empresa." });

            using var transaction = await _context.Database.BeginTransactionAsync();
            try
            {
                var ids = dto.VentaDetalleIds.Distinct().ToList();
                var yaLiquidados = await _context.LiquidacionesMedicosDetalles
                    .Include(d => d.LiquidacionMedico)
                    .Where(d => ids.Contains(d.VentaDetalleId)
                        && d.LiquidacionMedico != null
                        && d.LiquidacionMedico.Estado != "Anulada")
                    .Select(d => d.VentaDetalleId)
                    .ToListAsync();

                if (yaLiquidados.Count > 0)
                    return BadRequest(new { message = $"Algunos honorarios ya fueron liquidados (IDs: {string.Join(", ", yaLiquidados)})." });

                var detallesVenta = await _context.VentasDetalle
                    .Include(d => d.Venta)
                    .Include(d => d.Producto)
                    .Where(d => ids.Contains(d.IdDetalle)
                        && d.EsCuentaDeTerceros
                        && d.MedicoId == dto.MedicoId
                        && d.Venta != null
                        && d.Venta.EmpresaId == dto.EmpresaId
                        && !d.Venta.IsAnulada
                        && (d.Venta.TipoDocumento == "FAC"
                            || (d.Venta.TipoDocumento == "ND" && d.Venta.TipoAjuste != "REVERSO_NC")
                            || string.IsNullOrEmpty(d.Venta.TipoDocumento))
                        && d.Venta.EstadoFiscal != "ANULADA_NC")
                    .ToListAsync();

                if (detallesVenta.Count != ids.Count)
                    return BadRequest(new { message = "Uno o más detalles seleccionados no corresponden a honorarios válidos de este médico." });

                var fechaLiq = dto.FechaLiquidacion ?? DateHelper.GetVenezuelaTime();
                var pctComision = dto.PorcentajeComisionClinica ?? medico.PorcentajeComisionClinica;
                if (pctComision < 0m || pctComision > 100m)
                    return BadRequest(new { message = "El porcentaje de comisión clínica debe estar entre 0 y 100." });

                var tasaActual = dto.TasaDeCambio.HasValue && dto.TasaDeCambio.Value > 0m
                    ? dto.TasaDeCambio.Value
                    : await _context.TasaDeCambio
                        .Where(t => t.MonedaOrigen == "USD" && t.MonedaDestino == "VES"
                            && (t.EmpresaId == dto.EmpresaId || t.EmpresaId == null))
                        .OrderByDescending(t => t.EmpresaId == dto.EmpresaId)
                        .ThenByDescending(t => t.FechaVigencia)
                        .Select(t => t.Tasa)
                        .FirstOrDefaultAsync();
                if (tasaActual <= 0m) tasaActual = 1m;

                // Unidad Tributaria vigente para sustraendo ISLR (Decreto 1.808)
                var utStr = await _context.EmpresaConfigs
                    .AsNoTracking()
                    .Where(c => c.Clave == "UnidadTributariaVigente" && (c.EmpresaId == dto.EmpresaId || c.EmpresaId == null))
                    .OrderByDescending(c => c.EmpresaId == dto.EmpresaId)
                    .Select(c => c.Valor)
                    .FirstOrDefaultAsync();
                var utVigente = decimal.TryParse(utStr, out var utParsed) && utParsed > 0m
                    ? utParsed
                    : CatalogoIslr.UnidadTributariaDefault;

                var ajusteIdsExplicitos = dto.AjusteHonorarioIds?.Distinct().ToList() ?? new List<int>();
                if (ajusteIdsExplicitos.Count > 0)
                {
                    var invalidosExplicitos = await _context.AjustesHonorariosMedicos
                        .AsNoTracking()
                        .Where(a => a.EmpresaId == dto.EmpresaId
                            && ajusteIdsExplicitos.Contains(a.Id)
                            && (a.Estado != "PENDIENTE" || (a.TipoAjuste == "DEBITO_NC" && !a.YaEstabaLiquidado)))
                        .Select(a => a.NumeroNota)
                        .ToListAsync();
                    if (invalidosExplicitos.Count > 0)
                        return BadRequest(new { message = $"No se puede aplicar manualmente un débito por Nota de Crédito de un honorario no liquidado o ya compensado ({string.Join(", ", invalidosExplicitos)})." });
                }

                var ajustesParcialesPendientes = await _context.AjustesHonorariosMedicos
                    .Where(a => a.EmpresaId == dto.EmpresaId
                        && a.MedicoId == dto.MedicoId
                        && !a.YaEstabaLiquidado
                        && a.TipoAjuste == "DEBITO_NC"
                        && a.DetalleFacturaOrigenId.HasValue
                        && ids.Contains(a.DetalleFacturaOrigenId.Value)
                        && (a.Estado == "APLICADO_EN_PENDIENTE" || a.Estado == "PENDIENTE"))
                    .ToListAsync();

                var detallesLiq = new List<LiquidacionMedicoDetalle>();
                decimal totBrutoUsd = 0m, totBrutoBs = 0m, totComUsd = 0m, totComBs = 0m;

                foreach (var vd in detallesVenta)
                {
                    var v = vd.Venta!;
                    var rawBrutoUsd = vd.SubtotalLineaMonedaBase > 0m ? vd.SubtotalLineaMonedaBase : vd.TotalLineaMonedaBase;
                    var rawBrutoBs = vd.SubtotalLineaMonedaExt > 0m ? vd.SubtotalLineaMonedaExt : vd.TotalLineaMonedaExt;
                    var brutoOrigUsd = Math.Round(rawBrutoUsd, 2);
                    var brutoOrigBs = rawBrutoBs > 0m
                        ? Math.Round(rawBrutoBs, 2)
                        : Math.Round(brutoOrigUsd * tasaActual, 2);

                    var parcDet = ajustesParcialesPendientes.Where(a => a.DetalleFacturaOrigenId == vd.IdDetalle).ToList();
                    var rebUsd = Math.Round(parcDet.Sum(a => a.MontoBrutoUSD), 2);
                    var rebBs = Math.Round(parcDet.Sum(a => a.MontoBrutoBs), 2);
                    var brutoUsd = Math.Round(brutoOrigUsd - rebUsd, 2);
                    var brutoBs = Math.Max(0m, Math.Round(brutoOrigBs - rebBs, 2));
                    if (brutoUsd <= 0.005m)
                        throw new InvalidOperationException($"El honorario de la factura #{v.NumeroFactura} ya fue anulado al 100% por Nota de Crédito.");

                    var comUsd = Math.Round(brutoUsd * (pctComision / 100m), 2);
                    var comBs = Math.Round(brutoBs * (pctComision / 100m), 2);
                    var netoUsd = Math.Round(brutoUsd - comUsd, 2);
                    var netoBs = Math.Round(brutoBs - comBs, 2);

                    totBrutoUsd += brutoUsd;
                    totBrutoBs += brutoBs;
                    totComUsd += comUsd;
                    totComBs += comBs;

                    detallesLiq.Add(new LiquidacionMedicoDetalle
                    {
                        VentaDetalleId = vd.IdDetalle,
                        VentaId = v.VentaId,
                        NumeroFactura = v.NumeroFactura,
                        FechaVenta = v.FechaVenta,
                        DescripcionServicio = vd.Producto?.Descripcion ?? vd.DescripcionFiscal ?? vd.CodigoProd ?? "Honorario",
                        MontoBrutoUSD = brutoUsd,
                        MontoBrutoBs = brutoBs,
                        PorcentajeComisionClinica = pctComision,
                        MontoComisionUSD = comUsd,
                        MontoComisionBs = comBs,
                        NetoMedicoUSD = netoUsd,
                        NetoMedicoBs = netoBs
                    });
                }

                // Incluir únicamente ajustes pendientes de liquidaciones previas (YaEstabaLiquidado == true) o CREDITO_ND seleccionados
                var ajustesAAplicar = ajusteIdsExplicitos.Count > 0
                    ? await _context.AjustesHonorariosMedicos
                        .Where(a => a.EmpresaId == dto.EmpresaId
                            && a.MedicoId == dto.MedicoId
                            && a.Estado == "PENDIENTE"
                            && ((a.TipoAjuste == "DEBITO_NC" && a.YaEstabaLiquidado) || a.TipoAjuste == "CREDITO_ND")
                            && ajusteIdsExplicitos.Contains(a.Id))
                        .ToListAsync()
                    : new List<AjusteHonorarioMedico>();

                foreach (var aj in ajustesAAplicar)
                {
                    var signoAj = string.Equals(aj.TipoAjuste, "DEBITO_NC", StringComparison.OrdinalIgnoreCase) ? -1m : 1m;
                    var ajBrutoUsd = Math.Round(signoAj * aj.MontoBrutoUSD, 2);
                    var ajBrutoBs = Math.Round(signoAj * aj.MontoBrutoBs, 2);
                    var ajComUsd = Math.Round(ajBrutoUsd * (pctComision / 100m), 2);
                    var ajComBs = Math.Round(ajBrutoBs * (pctComision / 100m), 2);

                    totBrutoUsd += ajBrutoUsd;
                    totBrutoBs += ajBrutoBs;
                    totComUsd += ajComUsd;
                    totComBs += ajComBs;
                }

                if (totBrutoBs < -0.005m)
                    throw new InvalidOperationException("El saldo neto a liquidar no puede ser negativo después de descontar las Notas de Crédito. Seleccione más honorarios pendientes para compensar el débito.");

                totBrutoUsd = Math.Max(0m, Math.Round(totBrutoUsd, 2));
                totBrutoBs = Math.Max(0m, Math.Round(totBrutoBs, 2));
                totComUsd = Math.Max(0m, Math.Round(totComUsd, 2));
                totComBs = Math.Max(0m, Math.Round(totComBs, 2));

                var netoMedicoUsd = Math.Max(0m, Math.Round(totBrutoUsd - totComUsd, 2));
                var netoMedicoAntesIslrBs = Math.Max(0m, Math.Round(totBrutoBs - totComBs, 2));

                var conceptoIslrIdEfectivo = dto.ConceptoIslrId.HasValue && dto.ConceptoIslrId.Value > 0
                    ? dto.ConceptoIslrId
                    : medico.ConceptoIslrSugeridoId;

                var calcIslr = await _motorIslr.SimularCalculoAsync(new SolicitudCalculoIslr
                {
                    EmpresaId = dto.EmpresaId,
                    FechaOperacion = fechaLiq,
                    MedicoId = medico.Id,
                    RifSujeto = medico.Rif,
                    ConceptoOperacionalId = conceptoIslrIdEfectivo,
                    MontoOperacionBs = netoMedicoAntesIslrBs,
                    TasaBcvOperacion = tasaActual,
                    PorcentajeRetencionManual = conceptoIslrIdEfectivo == null ? Math.Max(0m, dto.PorcentajeIslr) : null,
                    AplicarSustraendoManual = dto.AplicaSustraendo,
                    TipoPersonaManual = medico.TipoPersonaISLR
                });

                var pctIslr = calcIslr.DebeEmitirComprobante ? calcIslr.PorcentajeAplicado : 0m;
                var sustraendoBs = calcIslr.DebeEmitirComprobante ? calcIslr.SustraendoBs : 0m;
                var islrRetenidoBs = calcIslr.DebeEmitirComprobante ? calcIslr.MontoRetenidoBs : 0m;
                var netoAPagarBs = Math.Max(0m, Math.Round(netoMedicoAntesIslrBs - islrRetenidoBs, 2));

                var countEmp = await _context.LiquidacionesMedicos.CountAsync(l => l.EmpresaId == dto.EmpresaId);
                var numeroLiq = $"LIQ-{DateTime.Now:yyyyMM}-{(countEmp + 1):D4}";
                var usuarioId = _access.GetUsuarioId(User) ?? 1;

                var facturaMedico = string.IsNullOrWhiteSpace(dto.NumeroFacturaMedico)
                    ? null
                    : dto.NumeroFacturaMedico.Trim();
                var controlMedico = string.IsNullOrWhiteSpace(dto.NumeroControlMedico)
                    ? null
                    : dto.NumeroControlMedico.Trim();

                var liq = new LiquidacionMedico
                {
                    EmpresaId = dto.EmpresaId,
                    NumeroLiquidacion = numeroLiq,
                    MedicoId = dto.MedicoId,
                    FechaLiquidacion = fechaLiq,
                    Estado = "Liquidada",
                    TotalBrutoUSD = Math.Round(totBrutoUsd, 2),
                    PorcentajeComisionClinica = pctComision,
                    MontoComisionClinicaUSD = Math.Round(totComUsd, 2),
                    NetoMedicoUSD = netoMedicoUsd,
                    TasaDeCambio = tasaActual,
                    TotalBrutoBs = Math.Round(totBrutoBs, 2),
                    MontoComisionClinicaBs = Math.Round(totComBs, 2),
                    PorcentajeIslr = pctIslr,
                    MontoSustraendoBs = sustraendoBs,
                    MontoIslrRetenidoBs = islrRetenidoBs,
                    NetoAPagarMedicoBs = netoAPagarBs,
                    NumeroFacturaMedico = facturaMedico,
                    NumeroControlMedico = controlMedico,
                    Observaciones = dto.Observaciones,
                    UsuarioId = usuarioId,
                    Detalles = detallesLiq
                };

                _context.LiquidacionesMedicos.Add(liq);
                await _context.SaveChangesAsync();

                if (calcIslr.DebeEmitirComprobante && islrRetenidoBs > 0m)
                {
                    await _retencionIslr.EmitirConResultadoAsync(
                        empresaId: dto.EmpresaId,
                        baseImponible: netoMedicoAntesIslrBs,
                        porcentaje: pctIslr,
                        tasaDeCambio: tasaActual,
                        conceptoOperacionalId: calcIslr.ConceptoAplicadoId ?? conceptoIslrIdEfectivo,
                        proveedorRif: medico.Rif,
                        proveedorNombre: medico.NombreCompleto,
                        numeroFactura: facturaMedico ?? liq.NumeroLiquidacion,
                        numeroControl: controlMedico ?? "NA",
                        liquidacionMedicoId: liq.Id,
                        fechaOperacion: fechaLiq,
                        generarAsientoContable: false, // Ya se contabiliza en GenerarAsientoLiquidacionMedicoAsync
                        usuarioId: usuarioId);
                }

                foreach (var aj in ajustesAAplicar.Concat(ajustesParcialesPendientes))
                {
                    aj.Estado = "APLICADO";
                    aj.LiquidacionAplicadaId = liq.Id;
                }

                var resAsientoLiq = await _motor.GenerarAsientoLiquidacionMedicoAsync(liq, medico, usuarioId);
                if (!resAsientoLiq.Generada)
                    throw new InvalidOperationException(resAsientoLiq.Advertencia ?? resAsientoLiq.Mensaje);

                if (dto.PagarInmediatamente && netoAPagarBs > 0.005m)
                {
                    await ProcesarPagoInternoAsync(liq, medico, dto.CuentaBancariaId, dto.CuentaContableBancoId, dto.ReferenciaPago, fechaLiq, tasaActual, usuarioId);
                }
                else if (netoAPagarBs <= 0.005m)
                {
                    liq.Estado = "Pagada";
                    liq.FechaPago = fechaLiq;
                }

                await _context.SaveChangesAsync();
                await transaction.CommitAsync();

                return Ok(liq);
            }
            catch (InvalidOperationException ex)
            {
                await transaction.RollbackAsync();
                return BadRequest(new { message = ex.Message });
            }
            catch (Exception ex)
            {
                await transaction.RollbackAsync();
                return BadRequest(new { message = "Error al liquidar honorarios: " + ex.Message });
            }
        }

        [HttpPost("{id}/pagar")]
        public async Task<IActionResult> PagarLiquidacion(int id, [FromBody] PagarLiquidacionMedicoDto dto)
        {
            var liq = await _context.LiquidacionesMedicos
                .Include(l => l.Medico)
                .FirstOrDefaultAsync(l => l.Id == id);
            if (liq == null) return NotFound(new { message = "Liquidación no encontrada." });

            await _access.ValidarAccesoYRolAsync(User, liq.EmpresaId, "AdminEmpresa", "Contador");
            if (liq.Estado == "Pagada") return BadRequest(new { message = "Esta liquidación ya fue pagada." });
            if (liq.Estado == "Anulada") return BadRequest(new { message = "No se puede pagar una liquidación anulada." });

            using var transaction = await _context.Database.BeginTransactionAsync();
            try
            {
                var usuarioId = _access.GetUsuarioId(User) ?? 1;
                var fechaPago = dto?.FechaPago ?? DateHelper.GetVenezuelaTime();
                var tasa = dto?.TasaDeCambio > 0m ? dto.TasaDeCambio.Value : liq.TasaDeCambio;

                await ProcesarPagoInternoAsync(
                    liq,
                    liq.Medico!,
                    dto?.CuentaBancariaId,
                    dto?.CuentaContableBancoId,
                    dto?.ReferenciaPago,
                    fechaPago,
                    tasa,
                    usuarioId);

                await _context.SaveChangesAsync();
                await transaction.CommitAsync();
                return Ok(liq);
            }
            catch (InvalidOperationException ex)
            {
                await transaction.RollbackAsync();
                return BadRequest(new { message = ex.Message });
            }
            catch (Exception ex)
            {
                await transaction.RollbackAsync();
                return BadRequest(new { message = "Error al pagar liquidación: " + ex.Message });
            }
        }

        [HttpPost("{id}/anular")]
        public async Task<IActionResult> AnularLiquidacion(int id)
        {
            var liq = await _context.LiquidacionesMedicos.FirstOrDefaultAsync(l => l.Id == id);
            if (liq == null) return NotFound(new { message = "Liquidación no encontrada." });

            await _access.ValidarAccesoYRolAsync(User, liq.EmpresaId, "AdminEmpresa", "Contador");
            if (liq.Estado == "Anulada") return BadRequest(new { message = "Ya estaba anulada." });
            if (liq.Estado == "Pagada") return BadRequest(new { message = "No se puede anular una liquidación ya pagada." });

            var retVinculada = await _context.RetencionesIslrEmitidas
                .FirstOrDefaultAsync(r => r.EmpresaId == liq.EmpresaId && r.LiquidacionMedicoId == liq.Id && r.Estado == "Emitida");
            if (retVinculada != null && string.Equals(retVinculada.EstadoDeclaracion, "DECLARADA", StringComparison.OrdinalIgnoreCase))
            {
                return BadRequest(new { message = "No se puede anular: su retención ISLR ya fue declarada/enterada al SENIAT." });
            }

            if (retVinculada != null)
            {
                var usuarioId = _access.GetUsuarioId(User) ?? 1;
                // Evita duplicar reverso contable si el asiento principal lo revierte el flujo médico o no tiene asiento propio
                await _retencionIslr.AnularAsync(retVinculada, $"Anulación liquidación {liq.NumeroLiquidacion}", usuarioId);
            }

            liq.Estado = "Anulada";
            var ajustesAplicados = await _context.AjustesHonorariosMedicos
                .Where(a => a.EmpresaId == liq.EmpresaId && a.LiquidacionAplicadaId == liq.Id && a.Estado == "APLICADO")
                .ToListAsync();
            foreach (var aj in ajustesAplicados)
            {
                aj.Estado = (aj.TipoAjuste == "DEBITO_NC" && !aj.YaEstabaLiquidado)
                    ? "APLICADO_EN_PENDIENTE"
                    : "PENDIENTE";
                aj.LiquidacionAplicadaId = null;
            }
            await _context.SaveChangesAsync();
            return Ok(new { message = "Liquidación anulada; los honorarios quedaron nuevamente disponibles." });
        }

        private async Task ProcesarPagoInternoAsync(
            LiquidacionMedico liq,
            Medico medico,
            int? cuentaBancariaId,
            int? cuentaContableBancoId,
            string? referenciaPago,
            DateTime fechaPago,
            decimal tasa,
            int usuarioId)
        {
            if (cuentaBancariaId.HasValue && cuentaBancariaId.Value > 0)
            {
                var bancoCtaContableId = await _context.CuentasBancarias
                    .AsNoTracking()
                    .Where(b => b.Id == cuentaBancariaId.Value && b.EmpresaId == liq.EmpresaId)
                    .Select(b => (int?)b.CuentaContableId)
                    .FirstOrDefaultAsync();

                if (!bancoCtaContableId.HasValue || bancoCtaContableId.Value <= 0)
                    throw new InvalidOperationException("El banco emisor seleccionado no existe o no tiene una cuenta contable vinculada.");

                // Cuando se paga desde un banco emisor, siempre se acredita su cuenta contable vinculada.
                cuentaContableBancoId = bancoCtaContableId.Value;
            }

            liq.CuentaBancariaId = cuentaBancariaId;
            liq.CuentaContableBancoId = cuentaContableBancoId;
            liq.ReferenciaPago = referenciaPago;
            liq.FechaPago = fechaPago;
            liq.Estado = "Pagada";

            var resPago = await _motor.GenerarAsientoPagoMedicoAsync(liq, medico, fechaPago, usuarioId);
            if (!resPago.Generada)
                throw new InvalidOperationException(resPago.Advertencia ?? resPago.Mensaje);

            await _bancos.RegistrarMovimientoAutomaticoAsync(
                liq.EmpresaId,
                cuentaBancariaId,
                cuentaContableBancoId,
                resPago.AsientoId,
                fechaPago,
                "EGRESO",
                "PAGO_MEDICO",
                referenciaPago ?? liq.NumeroLiquidacion,
                $"Pago Honorarios {liq.NumeroLiquidacion} — {medico.NombreCompleto}",
                "MEDICO",
                liq.Id,
                liq.NetoAPagarMedicoBs,
                tasa,
                null,
                saveChanges: false);
        }
    }

    public class CrearLiquidacionMedicoDto
    {
        public int EmpresaId { get; set; }
        public int MedicoId { get; set; }
        public List<int> VentaDetalleIds { get; set; } = new();
        public List<int>? AjusteHonorarioIds { get; set; }
        public decimal? PorcentajeComisionClinica { get; set; }
        public decimal PorcentajeIslr { get; set; }
        public int? ConceptoIslrId { get; set; }
        public bool AplicaSustraendo { get; set; } = true;
        public decimal? TasaDeCambio { get; set; }
        public DateTime? FechaLiquidacion { get; set; }
        public string? NumeroFacturaMedico { get; set; }
        public string? NumeroControlMedico { get; set; }
        public string? Observaciones { get; set; }
        public bool PagarInmediatamente { get; set; } = false;
        public int? CuentaBancariaId { get; set; }
        public int? CuentaContableBancoId { get; set; }
        public string? ReferenciaPago { get; set; }
    }

    public class PagarLiquidacionMedicoDto
    {
        public int? CuentaBancariaId { get; set; }
        public int? CuentaContableBancoId { get; set; }
        public string? ReferenciaPago { get; set; }
        public DateTime? FechaPago { get; set; }
        public decimal? TasaDeCambio { get; set; }
    }
}
