using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Tyted.API.Data;
using Tyted.API.Helpers;
using Tyted.API.Models;
using Tyted.API.Models.DTOs;
using Tyted.API.Services.ImprentaDigital;

namespace Tyted.API.Services
{
    public class RetencionIvaRecibidaService
    {
        private readonly TytedContext _context;
        private readonly MotorAsientosAutomaticos _motor;
        private readonly ImprentaDigitalService? _imprentaService;

        public RetencionIvaRecibidaService(
            TytedContext context,
            MotorAsientosAutomaticos motor,
            ImprentaDigitalService? imprentaService = null)
        {
            _context = context;
            _motor = motor;
            _imprentaService = imprentaService;
        }

        public async Task<RetencionIvaRecibida?> GetPorIdAsync(int id)
            => await _context.RetencionesIvaRecibidas
                .Include(r => r.Cliente)
                .Include(r => r.Detalles)
                .FirstOrDefaultAsync(r => r.Id == id);

        public async Task<List<RetencionIvaRecibida>> GetListAsync(
            int empresaId, DateTime? fechaInicio = null, DateTime? fechaFin = null)
        {
            var query = _context.RetencionesIvaRecibidas
                .AsNoTracking()
                .Include(r => r.Cliente)
                .Include(r => r.Detalles)
                .Where(r => r.EmpresaId == empresaId);

            if (fechaInicio.HasValue)
                query = query.Where(r => r.FechaRecepcion >= fechaInicio.Value.Date);

            if (fechaFin.HasValue)
                query = query.Where(r => r.FechaRecepcion < fechaFin.Value.Date.AddDays(1));

            return await query
                .OrderBy(r => r.FechaRecepcion)
                .ThenBy(r => r.NumeroComprobante)
                .ThenBy(r => r.Id)
                .ToListAsync();
        }

        /// <summary>
        /// Facturas de venta vigentes (no anuladas) de un cliente en la empresa,
        /// incluyendo períodos anteriores, con el monto de IVA ya retenido previamente.
        /// </summary>
        public async Task<List<object>> GetFacturasClienteAsync(int empresaId, int clienteId)
        {
            var ventas = await _context.Ventas
                .AsNoTracking()
                .Where(v => v.EmpresaId == empresaId
                    && v.ClienteId == clienteId
                    && !v.IsAnulada
                    && v.EsDocumentoFiscal
                    && v.EstadoFiscal != "NO_FISCAL"
                    && v.FormatoEmision != "TICKET_NO_FISCAL"
                    && (v.TipoDocumento == "FAC" || string.IsNullOrEmpty(v.TipoDocumento))
                    && v.EstadoFiscal != "ANULADA_NC")
                .OrderByDescending(v => v.FechaVenta)
                .ThenByDescending(v => v.VentaId)
                .Take(200)
                .Select(v => new
                {
                    v.VentaId,
                    v.NumeroFactura,
                    v.NumeroControl,
                    v.FechaVenta,
                    v.SubtotalMonedaExt,
                    v.IvaMonedaExt,
                    v.TotalMonedaExt,
                    v.Origen
                })
                .ToListAsync();

            var ventaIds = ventas.Select(v => v.VentaId).ToList();
            var retenidoPorVenta = ventaIds.Count > 0
                ? await _context.RetencionesIvaRecibidasDetalles
                    .AsNoTracking()
                    .Where(d => d.VentaId.HasValue
                        && ventaIds.Contains(d.VentaId.Value)
                        && d.Retencion != null
                        && d.Retencion.EmpresaId == empresaId
                        && d.Retencion.Estado == "Vigente")
                    .GroupBy(d => d.VentaId!.Value)
                    .Select(g => new { VentaId = g.Key, RetenidoBs = g.Sum(x => x.IvaRetenidoBs) })
                    .ToDictionaryAsync(x => x.VentaId, x => x.RetenidoBs)
                : new Dictionary<int, decimal>();

            return ventas.Select(v =>
            {
                retenidoPorVenta.TryGetValue(v.VentaId, out var yaRetenido);
                return (object)new
                {
                    v.VentaId,
                    v.NumeroFactura,
                    v.NumeroControl,
                    v.FechaVenta,
                    v.SubtotalMonedaExt,
                    v.IvaMonedaExt,
                    v.TotalMonedaExt,
                    v.Origen,
                    YaRetenidoBs = yaRetenido,
                    IvaDisponibleBs = Math.Max(0m, Math.Round(v.IvaMonedaExt - yaRetenido, 2))
                };
            }).ToList();
        }

        public async Task<(RetencionIvaRecibida Retencion, MotorAsientosResponse? Asiento)> CrearAsync(
            CrearRetencionIvaRecibidaDto dto, string? usuarioNombre, int usuarioId = 1)
        {
            if (dto.EmpresaId <= 0)
                throw new InvalidOperationException("EmpresaId es obligatorio.");
            if (dto.ClienteId <= 0)
                throw new InvalidOperationException("Debe seleccionar el cliente (agente de retención).");

            var cliente = await _context.Clientes
                .AsNoTracking()
                .FirstOrDefaultAsync(c => c.Id == dto.ClienteId && c.EmpresaId == dto.EmpresaId);
            if (cliente == null)
                throw new InvalidOperationException("El cliente seleccionado no pertenece a esta empresa.");

            var numComp = (dto.NumeroComprobante ?? string.Empty).Trim();
            if (!Regex.IsMatch(numComp, @"^\d{14}$"))
                throw new InvalidOperationException("El N° de comprobante de retención debe tener exactamente 14 dígitos (formato AAAAMMSSSSSSSS).");

            var duplicado = await _context.RetencionesIvaRecibidas
                .AsNoTracking()
                .AnyAsync(r => r.EmpresaId == dto.EmpresaId
                    && r.NumeroComprobante == numComp
                    && r.Estado == "Vigente");
            if (duplicado)
                throw new InvalidOperationException($"Ya existe un comprobante de retención vigente con el N° {numComp} en esta empresa.");

            if (dto.FechaComprobante == default)
                throw new InvalidOperationException("La fecha del comprobante es obligatoria.");

            var fechaRecepcion = dto.FechaRecepcion == default ? dto.FechaComprobante : dto.FechaRecepcion;
            if (fechaRecepcion.Date < dto.FechaComprobante.Date.AddYears(-5))
                throw new InvalidOperationException("La fecha de recepción no es válida.");

            await _context.ValidarPeriodoAbiertoParaDocumentoAsync(dto.EmpresaId, fechaRecepcion, "la retención de IVA recibida");

            if (dto.Detalles == null || dto.Detalles.Count == 0)
                throw new InvalidOperationException("Debe indicar al menos una factura afectada por la retención.");

            var porcentaje = dto.PorcentajeRetencion > 0 && dto.PorcentajeRetencion <= 100
                ? dto.PorcentajeRetencion
                : 75;

            var detallesEntidad = new List<RetencionIvaRecibidaDetalle>();
            var ventaIds = dto.Detalles.Where(d => d.VentaId.HasValue && d.VentaId.Value > 0)
                .Select(d => d.VentaId!.Value).Distinct().ToList();

            var ventasMap = ventaIds.Count > 0
                ? await _context.Ventas
                    .AsNoTracking()
                    .Where(v => v.EmpresaId == dto.EmpresaId && ventaIds.Contains(v.VentaId))
                    .ToDictionaryAsync(v => v.VentaId)
                : new Dictionary<int, Venta>();

            var yaRetenidoMap = ventaIds.Count > 0
                ? await _context.RetencionesIvaRecibidasDetalles
                    .AsNoTracking()
                    .Where(d => d.VentaId.HasValue
                        && ventaIds.Contains(d.VentaId.Value)
                        && d.Retencion != null
                        && d.Retencion.EmpresaId == dto.EmpresaId
                        && d.Retencion.Estado == "Vigente")
                    .GroupBy(d => d.VentaId!.Value)
                    .Select(g => new { VentaId = g.Key, Retenido = g.Sum(x => x.IvaRetenidoBs) })
                    .ToDictionaryAsync(x => x.VentaId, x => x.Retenido)
                : new Dictionary<int, decimal>();

            foreach (var d in dto.Detalles)
            {
                var retenido = Math.Round(d.IvaRetenidoBs, 2, MidpointRounding.AwayFromZero);
                if (retenido <= 0m)
                    throw new InvalidOperationException("El monto de IVA retenido de cada factura afectada debe ser mayor que cero.");

                string numFactura = (d.NumeroFacturaAfectada ?? string.Empty).Trim();
                DateTime fechaFactura = d.FechaFacturaAfectada;
                decimal baseBs = Math.Round(d.BaseImponibleBs, 2, MidpointRounding.AwayFromZero);
                decimal ivaBs = Math.Round(d.IvaFacturaBs, 2, MidpointRounding.AwayFromZero);

                if (d.VentaId.HasValue && d.VentaId.Value > 0)
                {
                    if (!ventasMap.TryGetValue(d.VentaId.Value, out var venta))
                        throw new InvalidOperationException($"La factura #{d.VentaId.Value} no existe en esta empresa.");
                    if (venta.IsAnulada)
                        throw new InvalidOperationException($"La factura {venta.NumeroFactura} está anulada.");
                    if (venta.ClienteId != dto.ClienteId)
                        throw new InvalidOperationException($"La factura {venta.NumeroFactura} no pertenece al cliente seleccionado.");

                    if (string.IsNullOrWhiteSpace(numFactura))
                        numFactura = venta.NumeroFactura;
                    if (fechaFactura == default)
                        fechaFactura = venta.FechaVenta;
                    if (baseBs <= 0m)
                        baseBs = venta.SubtotalMonedaExt;
                    if (ivaBs <= 0m)
                        ivaBs = venta.IvaMonedaExt;

                    yaRetenidoMap.TryGetValue(venta.VentaId, out var previo);
                    if (venta.IvaMonedaExt > 0m && previo + retenido > venta.IvaMonedaExt + 0.05m)
                        throw new InvalidOperationException(
                            $"El total retenido ({previo + retenido:N2} Bs.) supera el IVA de la factura {venta.NumeroFactura} ({venta.IvaMonedaExt:N2} Bs.).");
                }
                else
                {
                    if (string.IsNullOrWhiteSpace(numFactura))
                        throw new InvalidOperationException("Debe indicar el N° de Factura Afectada.");
                    if (fechaFactura == default)
                        throw new InvalidOperationException($"Debe indicar la fecha de la factura afectada {numFactura}.");
                }

                detallesEntidad.Add(new RetencionIvaRecibidaDetalle
                {
                    VentaId = d.VentaId > 0 ? d.VentaId : null,
                    NumeroFacturaAfectada = numFactura,
                    FechaFacturaAfectada = fechaFactura,
                    BaseImponibleBs = baseBs,
                    IvaFacturaBs = ivaBs,
                    IvaRetenidoBs = retenido
                });
            }

            var tipoTx = string.IsNullOrWhiteSpace(dto.TipoTransaccion) ? "01" : dto.TipoTransaccion.Trim();
            if (tipoTx != "01" && tipoTx != "02" && tipoTx != "03")
                tipoTx = "01";

            var contrapartida = string.Equals(dto.CuentaContrapartidaClave?.Trim(), "CAJA_PRINCIPAL", StringComparison.OrdinalIgnoreCase)
                ? "CAJA_PRINCIPAL"
                : "CXC_CLIENTES";

            var retencion = new RetencionIvaRecibida
            {
                EmpresaId = dto.EmpresaId,
                ClienteId = dto.ClienteId,
                NumeroComprobante = numComp,
                TipoTransaccion = tipoTx,
                FechaComprobante = dto.FechaComprobante.Date,
                FechaRecepcion = fechaRecepcion.Date,
                PorcentajeRetencion = porcentaje,
                MontoTotalRetenidoBs = Math.Round(detallesEntidad.Sum(x => x.IvaRetenidoBs), 2, MidpointRounding.AwayFromZero),
                Estado = "Vigente",
                CuentaContrapartidaClave = contrapartida,
                Observacion = string.IsNullOrWhiteSpace(dto.Observacion) ? null : dto.Observacion.Trim(),
                Usuario = usuarioNombre,
                FechaRegistro = DateHelper.GetVenezuelaTime(),
                Detalles = detallesEntidad
            };

            _context.RetencionesIvaRecibidas.Add(retencion);
            await _context.SaveChangesAsync();

            MotorAsientosResponse? asiento = null;
            if (dto.ContabilizarAuto)
            {
                asiento = await _motor.GenerarAsientoRetencionIvaRecibidaAsync(retencion, contrapartida, usuarioId);
            }

            if (_imprentaService != null)
            {
                await _imprentaService.SincronizarRetencionIvaAsync(retencion.Id, retencion.EmpresaId);
            }

            await _context.Entry(retencion).Reference(r => r.Cliente).LoadAsync();
            return (retencion, asiento);
        }

        public async Task<MotorAsientosResponse> ContabilizarAsync(
            int retencionId, string? contrapartidaClave, int usuarioId = 1)
        {
            var retencion = await _context.RetencionesIvaRecibidas
                .Include(r => r.Detalles)
                .FirstOrDefaultAsync(r => r.Id == retencionId)
                ?? throw new InvalidOperationException("La retención de IVA recibida no existe.");

            return await _motor.GenerarAsientoRetencionIvaRecibidaAsync(retencion, contrapartidaClave, usuarioId);
        }

        public async Task<RetencionIvaRecibida> AnularAsync(int id, string? motivo, int usuarioId = 1)
        {
            var retencion = await _context.RetencionesIvaRecibidas
                .Include(r => r.Detalles)
                .FirstOrDefaultAsync(r => r.Id == id)
                ?? throw new InvalidOperationException("La retención de IVA recibida no existe.");

            if (string.Equals(retencion.Estado, "Anulada", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("La retención de IVA recibida ya fue anulada.");

            if (retencion.AsientoContableId.HasValue && !retencion.AsientoReversoId.HasValue)
            {
                var reverso = await _motor.GenerarAsientoReversoRetencionIvaRecibidaAsync(retencion, usuarioId);
                if (!reverso.Generada && !retencion.AsientoReversoId.HasValue)
                    throw new InvalidOperationException("No se pudo generar el comprobante de reverso contable: " + reverso.Mensaje);
            }

            retencion.Estado = "Anulada";
            retencion.FechaAnulacion = DateHelper.GetVenezuelaTime();
            retencion.MotivoAnulacion = string.IsNullOrWhiteSpace(motivo) ? "Anulación administrativa/fiscal" : motivo.Trim();
            await _context.SaveChangesAsync();

            if (_imprentaService != null)
            {
                await _imprentaService.EliminarRetencionImprentaAsync(retencion.Id, retencion.EmpresaId);
            }

            return retencion;
        }
    }
}
