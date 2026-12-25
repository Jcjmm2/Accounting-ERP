using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Tyted.API.Data;
using Tyted.API.Models;
using Tyted.API.Models.DTOs;

namespace Tyted.API.Services
{
    /// <summary>
    /// Servicio unificado del Libro de Ventas SENIAT (Providencia SNAT/2015/0049):
    /// separa estrictamente las filas de documentos de venta / resúmenes Z (con columnas
    /// de retención en blanco/0.00) de las filas de comprobantes de retención de IVA
    /// recibidos (filtrados por FechaRecepcion), ordena cronológicamente y desglosa
    /// retenciones del período actual vs. períodos anteriores para Forma 30.
    /// </summary>
    public class LibroVentasService
    {
        private readonly TytedContext _context;

        public LibroVentasService(TytedContext context)
        {
            _context = context;
        }

        private static bool EsContribuyente(string? rif)
        {
            var r = (rif ?? string.Empty).Trim().ToUpperInvariant();
            return r.StartsWith('J') || r.StartsWith('G');
        }

        public async Task<LibroVentasResponseDto> GenerarLibroVentasAsync(
            int empresaId, DateTime fechaInicio, DateTime fechaFin)
        {
            var inicio = fechaInicio.Date;
            var finExclusivo = fechaFin.Date.AddDays(1);

            var ventas = await _context.Ventas
                .AsNoTracking()
                .Include(v => v.Cliente)
                .Include(v => v.Detalles)
                .Include(v => v.FacturaOrigen)
                .Where(v => v.EmpresaId == empresaId
                    && v.EsDocumentoFiscal
                    && v.EstadoFiscal != "NO_FISCAL"
                    && v.EstadoFiscal != "ANULADA_NO_FISCAL"
                    && v.FormatoEmision != "TICKET_NO_FISCAL"
                    && v.FechaVenta >= inicio
                    && v.FechaVenta < finExclusivo)
                .ToListAsync();

            var resumenes = await _context.ResumenesVentasFiscales
                .AsNoTracking()
                .Include(r => r.Detalles)
                .Where(r => r.EmpresaId == empresaId
                    && r.Fecha >= inicio
                    && r.Fecha < finExclusivo)
                .ToListAsync();

            // Retenciones recibidas: filtradas ESTRICTAMENTE por FechaRecepcion dentro del período
            // (NO por FechaVenta de la factura original, permitiendo retenciones de períodos anteriores).
            var retencionesDetalles = await _context.RetencionesIvaRecibidasDetalles
                .AsNoTracking()
                .Include(d => d.Retencion)
                    .ThenInclude(r => r!.Cliente)
                .Include(d => d.Venta)
                .Where(d => d.Retencion != null
                    && d.Retencion.EmpresaId == empresaId
                    && d.Retencion.Estado == "Vigente"
                    && d.Retencion.FechaRecepcion >= inicio
                    && d.Retencion.FechaRecepcion < finExclusivo)
                .ToListAsync();

            var filas = new List<LibroVentasRowDto>();
            var resumen = new LibroVentasResumenDto();

            // 1. Filas de Ventas (Facturas / ND / NC / Formas Libres Anuladas)
            foreach (var v in ventas)
            {
                if (v.IsAnulada) resumen.CantidadAnuladas++;

                var tipoComercial = string.IsNullOrWhiteSpace(v.TipoDocumento)
                    ? "FAC"
                    : v.TipoDocumento.Trim().ToUpperInvariant();
                var esNc = tipoComercial == "NC";
                var esNd = tipoComercial == "ND";
                var signo = (!v.IsAnulada && esNc) ? -1m : 1m;

                var lineas = v.Detalles ?? new List<VentaDetalle>();
                var lineasPropias = lineas.Where(l => !l.EsCuentaDeTerceros).ToList();
                var lineasTerceros = lineas.Where(l => l.EsCuentaDeTerceros).ToList();
                var baseTerceros = v.IsAnulada ? 0m : Math.Round(signo * lineasTerceros.Sum(l => l.SubtotalLineaMonedaExt), 2);
                var hayTerceros = lineasPropias.Count != lineas.Count;

                var basePropia = v.IsAnulada ? 0m : (hayTerceros
                    ? lineasPropias.Sum(l => l.SubtotalLineaMonedaExt)
                    : (v.SubtotalMonedaExt != 0m ? v.SubtotalMonedaExt : lineasPropias.Sum(l => l.SubtotalLineaMonedaExt)));
                var iva = v.IsAnulada ? 0m : Math.Round(signo * v.IvaMonedaExt, 2);
                var total = v.IsAnulada ? 0m : Math.Round(signo * (v.TotalMonedaExt != 0m ? v.TotalMonedaExt : basePropia + Math.Abs(v.IvaMonedaExt)), 2);
                var exento = v.IsAnulada ? 0m : Math.Round(signo * lineasPropias
                    .Where(l => l.TasaIVA == 0m)
                    .Sum(l => l.SubtotalLineaMonedaExt), 2);
                var baseGravada = v.IsAnulada
                    ? 0m
                    : (esNc ? -Math.Max(basePropia - Math.Abs(exento), 0m) : Math.Max(basePropia - exento, 0m));

                decimal b16 = 0m, i16 = 0m, b8 = 0m, i8 = 0m, b31 = 0m, i31 = 0m;
                if (!v.IsAnulada && lineasPropias.Count > 0)
                {
                    foreach (var l in lineasPropias)
                    {
                        if (l.TasaIVA == 8m) { b8 += signo * l.SubtotalLineaMonedaExt; i8 += signo * l.IvaLineaMonedaExt; }
                        else if (l.TasaIVA == 31m) { b31 += signo * l.SubtotalLineaMonedaExt; i31 += signo * l.IvaLineaMonedaExt; }
                        else if (l.TasaIVA > 0m) { b16 += signo * l.SubtotalLineaMonedaExt; i16 += signo * l.IvaLineaMonedaExt; }
                    }
                }
                else if (!v.IsAnulada)
                {
                    b16 += baseGravada;
                    i16 += iva;
                }

                var tasas = lineasPropias.Where(l => l.TasaIVA > 0m).Select(l => l.TasaIVA).Distinct().OrderBy(t => t).ToList();
                var etiquetaTasa = tasas.Count == 0
                    ? (Math.Abs(baseGravada) > 0m ? "16%" : string.Empty)
                    : (tasas.Count == 1 ? $"{tasas[0]:0.##}%" : string.Join("/", tasas.Select(t => $"{t:0.##}")) + "%");

                var rif = (v.Cliente?.Rif ?? string.Empty).Trim().ToUpperInvariant();
                var esContrib = EsContribuyente(rif);
                var tipoTransSeniat = v.IsAnulada
                    ? "03"
                    : ((esNc || esNd) ? "02" : (string.IsNullOrWhiteSpace(v.TipoTransaccion) ? "01" : v.TipoTransaccion));
                var numDocNormal = !string.IsNullOrWhiteSpace(v.NumeroFactura) ? v.NumeroFactura : (v.IsAnulada ? "S/N" : "—");
                var numFacturaAfectada = (esNc || esNd) ? (v.FacturaOrigen?.NumeroFactura ?? string.Empty) : string.Empty;
                var baseIgtf = v.IsAnulada ? 0m : Math.Round(signo * v.BaseIgtfMonedaExt, 2);
                var montoIgtf = v.IsAnulada ? 0m : Math.Round(signo * v.MontoIgtfMonedaExt, 2);

                filas.Add(new LibroVentasRowDto
                {
                    OrigenTipo = "VENTA",
                    VentaId = v.VentaId,
                    Fecha = v.FechaVenta,
                    Rif = string.IsNullOrWhiteSpace(rif) ? "S/RIF" : rif,
                    RazonSocial = $"{v.Cliente?.Nombre ?? "—"}{(v.IsAnulada ? " (ANULADA)" : string.Empty)}",
                    EsContribuyente = esContrib,
                    IsAnulada = v.IsAnulada,
                    NumeroFactura = (esNc || esNd) ? string.Empty : numDocNormal,
                    NumeroNotaCredito = esNc ? numDocNormal : string.Empty,
                    NumeroNotaDebito = esNd ? numDocNormal : string.Empty,
                    NumeroControl = !string.IsNullOrWhiteSpace(v.SerialMaquinaFiscal) ? string.Empty : (v.NumeroControl ?? string.Empty),
                    SerialMaquinaFiscal = v.SerialMaquinaFiscal ?? string.Empty,
                    NumeroZ = v.NumeroReporteZ ?? string.Empty,
                    TipoDocumento = tipoTransSeniat,
                    // Regla estricta: en filas de documentos las columnas de retención siempre van vacías/0.00
                    NumeroFacturaAfectada = numFacturaAfectada,
                    NumeroComprobanteRetencion = string.Empty,
                    FechaComprobanteRetencion = null,
                    TotalVentasConIva = Math.Round(total, 2),
                    VentasExentas = Math.Round(exento, 2),
                    BaseImponibleContribuyente = esContrib ? Math.Round(baseGravada, 2) : 0m,
                    DebitoFiscalContribuyente = esContrib ? Math.Round(iva, 2) : 0m,
                    BaseImponibleNoContribuyente = esContrib ? 0m : Math.Round(baseGravada, 2),
                    DebitoFiscalNoContribuyente = esContrib ? 0m : Math.Round(iva, 2),
                    BaseImponible16 = Math.Round(b16, 2),
                    DebitoFiscal16 = Math.Round(i16, 2),
                    BaseImponible8 = Math.Round(b8, 2),
                    DebitoFiscal8 = Math.Round(i8, 2),
                    BaseImponible31 = Math.Round(b31, 2),
                    DebitoFiscal31 = Math.Round(i31, 2),
                    EtiquetaTasa = etiquetaTasa,
                    VentasCuentaTerceros = baseTerceros,
                    IvaRetenido = 0m,
                    BaseIgtf = baseIgtf,
                    MontoIgtf = montoIgtf,
                    EsPeriodoAnterior = false,
                    AsientoContableId = v.AsientoContableId
                });

                resumen.TotalVentasConIva += Math.Round(total, 2);
                resumen.TotalVentasExentas += Math.Round(exento, 2);
                resumen.VentasCuentaTerceros += baseTerceros;
                resumen.BaseIgtf += baseIgtf;
                resumen.MontoIgtf += montoIgtf;
                if (esContrib)
                {
                    resumen.TotalBaseImponibleContribuyente += Math.Round(baseGravada, 2);
                    resumen.TotalDebitoFiscalContribuyente += Math.Round(iva, 2);
                }
                else
                {
                    resumen.TotalBaseImponibleNoContribuyente += Math.Round(baseGravada, 2);
                    resumen.TotalDebitoFiscalNoContribuyente += Math.Round(iva, 2);
                }
                resumen.BaseImponible16 += Math.Round(b16, 2);
                resumen.DebitoFiscal16 += Math.Round(i16, 2);
                resumen.BaseImponible8 += Math.Round(b8, 2);
                resumen.DebitoFiscal8 += Math.Round(i8, 2);
                resumen.BaseImponible31 += Math.Round(b31, 2);
                resumen.DebitoFiscal31 += Math.Round(i31, 2);
            }

            // 2. Filas de Resúmenes Z (Máquina Fiscal)
            foreach (var r in resumenes)
            {
                if (r.IsAnulada) resumen.CantidadAnuladas++;
                var lineasZ = r.Detalles ?? new List<ResumenVentaFiscalDetalle>();
                var total = r.IsAnulada ? 0m : r.Total;
                var exento = r.IsAnulada ? 0m : r.Exento;
                var baseG = r.IsAnulada ? 0m : r.BaseGravada;
                var iva = r.IsAnulada ? 0m : r.Iva;

                decimal b16 = 0m, i16 = 0m, b8 = 0m, i8 = 0m, b31 = 0m, i31 = 0m;
                if (!r.IsAnulada && lineasZ.Count > 0)
                {
                    foreach (var l in lineasZ)
                    {
                        if (l.TasaIVA == 8m) { b8 += l.BaseBs; i8 += l.IvaBs; }
                        else if (l.TasaIVA == 31m) { b31 += l.BaseBs; i31 += l.IvaBs; }
                        else { b16 += l.BaseBs; i16 += l.IvaBs; }
                    }
                }
                else if (!r.IsAnulada)
                {
                    b16 += baseG;
                    i16 += iva;
                }

                var tasasZ = lineasZ.Where(l => l.TasaIVA > 0m).Select(l => l.TasaIVA).Distinct().OrderBy(t => t).ToList();
                var etiquetaZ = tasasZ.Count == 0
                    ? "16%"
                    : (tasasZ.Count == 1 ? $"{tasasZ[0]:0.##}%" : string.Join("/", tasasZ.Select(t => $"{t:0.##}")) + "%");

                filas.Add(new LibroVentasRowDto
                {
                    OrigenTipo = "RESUMEN",
                    ResumenId = r.Id,
                    Fecha = r.Fecha,
                    Rif = "S/RIF",
                    RazonSocial = "Resumen Diario de Ventas",
                    EsContribuyente = false,
                    IsAnulada = r.IsAnulada,
                    NumeroFactura = string.Empty,
                    NumeroControl = r.NumeroControlMaquina,
                    NumeroZ = r.NumeroZ,
                    FacturaDesde = r.FacturaDesde,
                    FacturaHasta = r.FacturaHasta,
                    TipoDocumento = string.IsNullOrWhiteSpace(r.TipoTransaccion) ? "01" : r.TipoTransaccion,
                    NumeroFacturaAfectada = string.Empty,
                    NumeroComprobanteRetencion = string.Empty,
                    FechaComprobanteRetencion = null,
                    TotalVentasConIva = Math.Round(total, 2),
                    VentasExentas = Math.Round(exento, 2),
                    BaseImponibleContribuyente = 0m,
                    DebitoFiscalContribuyente = 0m,
                    BaseImponibleNoContribuyente = Math.Round(baseG, 2),
                    DebitoFiscalNoContribuyente = Math.Round(iva, 2),
                    BaseImponible16 = Math.Round(b16, 2),
                    DebitoFiscal16 = Math.Round(i16, 2),
                    BaseImponible8 = Math.Round(b8, 2),
                    DebitoFiscal8 = Math.Round(i8, 2),
                    BaseImponible31 = Math.Round(b31, 2),
                    DebitoFiscal31 = Math.Round(i31, 2),
                    EtiquetaTasa = etiquetaZ,
                    IvaRetenido = 0m,
                    EsPeriodoAnterior = false,
                    AsientoContableId = r.AsientoContableId
                });

                resumen.TotalVentasConIva += Math.Round(total, 2);
                resumen.TotalVentasExentas += Math.Round(exento, 2);
                resumen.TotalBaseImponibleNoContribuyente += Math.Round(baseG, 2);
                resumen.TotalDebitoFiscalNoContribuyente += Math.Round(iva, 2);
                resumen.BaseImponible16 += Math.Round(b16, 2);
                resumen.DebitoFiscal16 += Math.Round(i16, 2);
                resumen.BaseImponible8 += Math.Round(b8, 2);
                resumen.DebitoFiscal8 += Math.Round(i8, 2);
                resumen.BaseImponible31 += Math.Round(b31, 2);
                resumen.DebitoFiscal31 += Math.Round(i31, 2);
            }

            // 3. Filas de Comprobantes de Retención Recibidos (1 fila por factura afectada)
            foreach (var d in retencionesDetalles)
            {
                var r = d.Retencion!;
                var rif = (r.Cliente?.Rif ?? string.Empty).Trim().ToUpperInvariant();
                var esContrib = EsContribuyente(rif);
                var fechaFactura = d.Venta?.FechaVenta ?? d.FechaFacturaAfectada;
                var esPeriodoAnterior = fechaFactura.Year < inicio.Year
                    || (fechaFactura.Year == inicio.Year && fechaFactura.Month < inicio.Month);
                var retenido = Math.Round(d.IvaRetenidoBs, 2);

                filas.Add(new LibroVentasRowDto
                {
                    OrigenTipo = "RETENCION",
                    RetencionId = r.Id,
                    RetencionDetalleId = d.Id,
                    VentaId = d.VentaId,
                    Fecha = r.FechaRecepcion.Date,
                    Rif = string.IsNullOrWhiteSpace(rif) ? "S/RIF" : rif,
                    RazonSocial = r.Cliente?.Nombre ?? "—",
                    EsContribuyente = esContrib,
                    IsAnulada = false,
                    NumeroFactura = string.Empty,
                    NumeroControl = string.Empty,
                    // Conforme a indicación: Tipo = "01" (al igual que una factura de venta)
                    TipoDocumento = string.IsNullOrWhiteSpace(r.TipoTransaccion) ? "01" : r.TipoTransaccion,
                    NumeroFacturaAfectada = d.NumeroFacturaAfectada,
                    NumeroComprobanteRetencion = r.NumeroComprobante,
                    FechaComprobanteRetencion = r.FechaComprobante,
                    TotalVentasConIva = 0m,
                    VentasExentas = 0m,
                    BaseImponibleContribuyente = 0m,
                    DebitoFiscalContribuyente = 0m,
                    BaseImponibleNoContribuyente = 0m,
                    DebitoFiscalNoContribuyente = 0m,
                    IvaRetenido = retenido,
                    EsPeriodoAnterior = esPeriodoAnterior,
                    AsientoContableId = r.AsientoContableId
                });

                if (esPeriodoAnterior)
                    resumen.IvaRetenidoPeriodosAnteriores += retenido;
                else
                    resumen.IvaRetenidoPeriodoActual += retenido;
            }

            resumen.TotalBaseDeterminacion = resumen.TotalVentasExentas
                + resumen.BaseImponible16 + resumen.BaseImponible8 + resumen.BaseImponible31;
            resumen.TotalDebitoFiscalPeriodo = resumen.DebitoFiscal16 + resumen.DebitoFiscal8 + resumen.DebitoFiscal31;
            resumen.TotalRetencionesIvaPeriodo = resumen.IvaRetenidoPeriodoActual + resumen.IvaRetenidoPeriodosAnteriores;

            // Orden cronológico unificado:
            // 1) Fecha del movimiento ASC
            // 2) Documentos emitidos (VENTA/RESUMEN) antes que RETENCION en el mismo día
            // 3) Secuencia ascendente de control/factura o N° comprobante + factura afectada
            var ordenadas = filas
                .OrderBy(f => f.Fecha.Date)
                .ThenBy(f => f.OrigenTipo == "RETENCION" ? 1 : 0)
                .ThenBy(f => f.OrigenTipo == "RETENCION" ? f.NumeroComprobanteRetencion : f.NumeroControl, StringComparer.OrdinalIgnoreCase)
                .ThenBy(f => f.OrigenTipo == "RETENCION" ? f.NumeroFacturaAfectada : f.NumeroFactura, StringComparer.OrdinalIgnoreCase)
                .ThenBy(f => f.FacturaDesde, StringComparer.OrdinalIgnoreCase)
                .ThenBy(f => f.VentaId ?? f.ResumenId ?? f.RetencionDetalleId ?? 0)
                .ToList();

            return new LibroVentasResponseDto
            {
                EmpresaId = empresaId,
                FechaInicio = inicio,
                FechaFin = fechaFin.Date,
                Filas = ordenadas,
                Resumen = resumen
            };
        }
    }
}
