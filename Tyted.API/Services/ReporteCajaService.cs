#nullable enable
using Microsoft.EntityFrameworkCore;
using Tyted.API.Data;
using Tyted.API.Helpers;
using Tyted.API.Models;

namespace Tyted.API.Services;

public sealed class SesionCajaResumenDto
{
    public int Id { get; set; }
    public string Usuario { get; set; } = string.Empty;
    public DateTime FechaApertura { get; set; }
    public DateTime? FechaCierre { get; set; }
    public bool IsAbierta { get; set; }
    public decimal MontoInicialUSD { get; set; }
    public decimal MontoInicialBs { get; set; }
    public int CantidadDocumentos { get; set; }
    public decimal TotalFacturadoUSD { get; set; }
    public decimal TotalFacturadoBs { get; set; }
    public int TotalAnulados { get; set; }
}

public sealed class ReporteCierreCajaDto
{
    public int EmpresaId { get; set; }
    public string EmpresaNombre { get; set; } = string.Empty;
    public string EmpresaRif { get; set; } = string.Empty;
    public string Nivel { get; set; } = "RESUMEN";
    public int? CajaSesionId { get; set; }
    public string? UsuarioFiltro { get; set; }
    public List<string> UsuariosIncluidos { get; set; } = new();
    public DateTime? FechaDesde { get; set; }
    public DateTime? FechaHasta { get; set; }
    public bool IncluirFiscales { get; set; }
    public bool IncluirNoFiscales { get; set; }
    public ResumenFacturadoCajaDto ResumenFacturado { get; set; } = new();
    public List<MetodoPagoResumenCajaDto> MetodosPago { get; set; } = new();
    public List<ProductoVendidoCajaDto>? ProductosVendidos { get; set; }
    public List<DocumentoCajaReporteDto>? Documentos { get; set; }
    public ArqueoSesionCajaDto? Arqueo { get; set; }
}

public sealed class ResumenFacturadoCajaDto
{
    public int CantidadValidas { get; set; }
    public int CantidadFiscales { get; set; }
    public int CantidadNoFiscales { get; set; }
    public int CantidadAnuladas { get; set; }
    public int CantidadNC { get; set; }
    public decimal SubtotalBs { get; set; }
    public decimal SubtotalUSD { get; set; }
    public decimal IvaBs { get; set; }
    public decimal IvaUSD { get; set; }
    public decimal IgtfBs { get; set; }
    public decimal IgtfUSD { get; set; }
    public decimal TotalFacturadoBs { get; set; }
    public decimal TotalFacturadoUSD { get; set; }
    public decimal TotalCreditoFinanciadoBs { get; set; }
    public decimal TotalCreditoFinanciadoUSD { get; set; }
    public decimal TotalAnticiposAplicadosUSD { get; set; }
    public decimal TotalAnticiposAplicadosBs { get; set; }
    public decimal TotalVueltoBs { get; set; }
    public decimal TotalVueltoUSD { get; set; }
}

public sealed class MetodoPagoResumenCajaDto
{
    public string Codigo { get; set; } = string.Empty;
    public string Moneda { get; set; } = "VES";
    public int CantidadOperaciones { get; set; }
    public decimal MontoOriginal { get; set; }
    public decimal MontoBs { get; set; }
    public decimal MontoUSD { get; set; }
}

public sealed class ProductoVendidoCajaDto
{
    public string CodigoProd { get; set; } = string.Empty;
    public string Descripcion { get; set; } = string.Empty;
    public string Categoria { get; set; } = "GENERAL";
    public string Unidad { get; set; } = "UNIDAD";
    public decimal PorcentajeIva { get; set; }
    public decimal CantidadTotal { get; set; }
    public decimal PrecioPromedioUSD { get; set; }
    public decimal SubtotalBs { get; set; }
    public decimal IvaBs { get; set; }
    public decimal TotalBs { get; set; }
    public decimal TotalUSD { get; set; }
    public bool EsNoFiscal { get; set; }
}

public sealed class DocumentoCajaReporteDto
{
    public int VentaId { get; set; }
    public DateTime FechaVenta { get; set; }
    public string TipoDocumento { get; set; } = "FAC";
    public string NumeroFactura { get; set; } = string.Empty;
    public string? NumeroControl { get; set; }
    public bool EsDocumentoFiscal { get; set; }
    public string EstadoFiscal { get; set; } = "EMITIDA";
    public bool IsAnulada { get; set; }
    public string Usuario { get; set; } = string.Empty;
    public string ClienteNombre { get; set; } = string.Empty;
    public string ClienteRif { get; set; } = string.Empty;
    public string CondicionPago { get; set; } = "CONTADO";
    public string? MetodoPago { get; set; }
    public bool EsCredito { get; set; }
    public bool EsVentaMixta { get; set; }
    public bool EsVentaCashea { get; set; }
    public decimal AnticiposUSD { get; set; }
    public string Referencias { get; set; } = string.Empty;
    public string MetodosPagoTexto { get; set; } = string.Empty;
    public decimal TotalBs { get; set; }
    public decimal TotalUSD { get; set; }
    public decimal IgtfBs { get; set; }
    public decimal IgtfUSD { get; set; }
    public List<PagoDocumentoCajaDto> Pagos { get; set; } = new();
    public List<DetalleDocumentoCajaDto>? Detalles { get; set; }
}

public sealed class PagoDocumentoCajaDto
{
    public string CodigoMetodo { get; set; } = string.Empty;
    public string MetodoPago { get; set; } = string.Empty;
    public string Moneda { get; set; } = "VES";
    public decimal MontoOriginal { get; set; }
    public decimal Monto { get; set; }
    public decimal MontoBs { get; set; }
    public decimal MontoUSD { get; set; }
    public string? Banco { get; set; }
    public string? Referencia { get; set; }
}

public sealed class DetalleDocumentoCajaDto
{
    public string CodigoProd { get; set; } = string.Empty;
    public string Descripcion { get; set; } = string.Empty;
    public string Unidad { get; set; } = "UNIDAD";
    public decimal Cantidad { get; set; }
    public decimal PrecioUnitarioUSD { get; set; }
    public decimal PorcentajeIva { get; set; }
    public decimal TotalBs { get; set; }
    public decimal TotalUSD { get; set; }
}

public sealed class ArqueoSesionCajaDto
{
    public int CajaSesionId { get; set; }
    public string Usuario { get; set; } = string.Empty;
    public DateTime FechaApertura { get; set; }
    public DateTime? FechaCierre { get; set; }
    public bool IsAbierta { get; set; }
    public decimal MontoInicialUSD { get; set; }
    public decimal MontoInicialBs { get; set; }
    public decimal? MontoCierreEfectivoUSD { get; set; }
    public decimal? MontoCierrePagoMovilUSD { get; set; }
    public decimal DiferenciaEfectivoUSD { get; set; }
    public string? ObservacionesCierre { get; set; }
    public List<MovimientoManualCajaDto> MovimientosManuales { get; set; } = new();
}

public sealed class MovimientoManualCajaDto
{
    public int Id { get; set; }
    public DateTime Fecha { get; set; }
    public string Tipo { get; set; } = string.Empty;
    public string MetodoPago { get; set; } = string.Empty;
    public string Moneda { get; set; } = "USD";
    public decimal MontoUSD { get; set; }
    public decimal MontoVES { get; set; }
    public string Concepto { get; set; } = string.Empty;
}

/// <summary>
/// Consultas históricas de solo lectura (AsNoTracking) para listar turnos de
/// CajaSesiones y construir reportes multi-nivel y reimpresiones de cierres.
/// </summary>
public class ReporteCajaService
{
    private readonly TytedContext _context;

    public ReporteCajaService(TytedContext context)
    {
        _context = context;
    }

    public async Task<List<SesionCajaResumenDto>> ObtenerSesionesCajaAsync(
        int empresaId,
        DateTime? desde,
        DateTime? hasta,
        string? usuarioFiltro,
        bool soloCerradas)
    {
        var query = _context.CajaSesiones
            .AsNoTracking()
            .Where(c => c.EmpresaId == empresaId);

        if (desde.HasValue)
        {
            var dInicio = desde.Value.Date;
            query = query.Where(c => c.FechaApertura >= dInicio);
        }

        if (hasta.HasValue)
        {
            var dFinExcl = hasta.Value.Date.AddDays(1);
            query = query.Where(c => c.FechaApertura < dFinExcl);
        }

        if (!string.IsNullOrWhiteSpace(usuarioFiltro))
        {
            var uNorm = usuarioFiltro.Trim().ToLowerInvariant();
            query = query.Where(c => c.Usuario.ToLower() == uNorm);
        }

        if (soloCerradas)
            query = query.Where(c => !c.IsAbierta);

        var sesiones = await query
            .OrderByDescending(c => c.FechaApertura)
            .ThenByDescending(c => c.Id)
            .Take(100)
            .ToListAsync();

        if (sesiones.Count == 0)
            return new List<SesionCajaResumenDto>();

        var sesionIds = sesiones.Select(s => s.Id).ToList();
        var ventas = await _context.Ventas
            .AsNoTracking()
            .Where(v => v.EmpresaId == empresaId
                && v.CajaSesionId.HasValue
                && sesionIds.Contains(v.CajaSesionId.Value)
                && (v.Origen == null || v.Origen != "Fiscal"))
            .Select(v => new
            {
                v.VentaId,
                CajaSesionId = v.CajaSesionId!.Value,
                v.TipoDocumento,
                v.IsAnulada,
                v.EstadoFiscal,
                v.TotalMonedaBase,
                v.TotalMonedaExt,
                v.TotalAPagarMonedaBase,
                v.TotalAPagarMonedaExt,
                v.FacturaOrigenId
            })
            .ToListAsync();

        var porSesion = ventas.GroupBy(v => v.CajaSesionId).ToDictionary(g => g.Key, g => g.ToList());
        var resultado = new List<SesionCajaResumenDto>(sesiones.Count);

        foreach (var s in sesiones)
        {
            porSesion.TryGetValue(s.Id, out var docs);
            docs ??= new();

            var anuladasIds = docs
                .Where(d => string.Equals(d.EstadoFiscal, "ANULADA_NC", StringComparison.OrdinalIgnoreCase))
                .Select(d => d.VentaId)
                .ToHashSet();

            var anulados = docs.Count(d => EsVentaAnulada(d.IsAnulada, d.EstadoFiscal));
            decimal totalUsd = 0m;
            decimal totalBs = 0m;

            foreach (var d in docs)
            {
                if (EsVentaAnulada(d.IsAnulada, d.EstadoFiscal)) continue;
                var esNc = string.Equals(d.TipoDocumento, "NC", StringComparison.OrdinalIgnoreCase);
                if (esNc && d.FacturaOrigenId.HasValue && anuladasIds.Contains(d.FacturaOrigenId.Value))
                    continue;

                var signo = esNc ? -1m : 1m;
                var totU = d.TotalAPagarMonedaBase > 0m ? d.TotalAPagarMonedaBase : d.TotalMonedaBase;
                var totB = d.TotalAPagarMonedaExt > 0m ? d.TotalAPagarMonedaExt : d.TotalMonedaExt;
                totalUsd += signo * totU;
                totalBs += signo * totB;
            }

            resultado.Add(new SesionCajaResumenDto
            {
                Id = s.Id,
                Usuario = s.Usuario,
                FechaApertura = s.FechaApertura,
                FechaCierre = s.FechaCierre,
                IsAbierta = s.IsAbierta,
                MontoInicialUSD = Math.Round(s.MontoAperturaUSD, 2),
                MontoInicialBs = Math.Round(s.MontoAperturaVES, 2),
                CantidadDocumentos = docs.Count,
                TotalFacturadoUSD = Math.Round(totalUsd, 2),
                TotalFacturadoBs = Math.Round(totalBs, 2),
                TotalAnulados = anulados
            });
        }

        return resultado;
    }

    public async Task<ReporteCierreCajaDto> GenerarReporteCierreAsync(
        int empresaId,
        int? cajaSesionId,
        DateTime? desde,
        DateTime? hasta,
        string? usuarioFiltro,
        string nivel = "RESUMEN",
        bool incluirNoFiscales = true,
        bool incluirFiscales = true)
    {
        var nivelNorm = NormalizarNivel(nivel);
        var empresa = await _context.Empresa
            .AsNoTracking()
            .FirstOrDefaultAsync(e => e.Id == empresaId);

        CajaSesion? sesionPuntual = null;
        if (cajaSesionId.HasValue && cajaSesionId.Value > 0)
        {
            sesionPuntual = await _context.CajaSesiones
                .AsNoTracking()
                .FirstOrDefaultAsync(c => c.Id == cajaSesionId.Value && c.EmpresaId == empresaId)
                ?? throw new InvalidOperationException($"No se encontró la sesión de caja #{cajaSesionId.Value} en esta empresa.");
        }

        var queryVentas = _context.Ventas
            .AsNoTracking()
            .Include(v => v.Cliente)
            .Include(v => v.Pagos)
            .Include(v => v.Detalles)
            .Where(v => v.EmpresaId == empresaId && (v.Origen == null || v.Origen != "Fiscal"));

        DateTime? fechaDesdeOut = null;
        DateTime? fechaHastaOut = null;

        if (sesionPuntual != null)
        {
            queryVentas = queryVentas.Where(v => v.CajaSesionId == sesionPuntual.Id);
            fechaDesdeOut = sesionPuntual.FechaApertura;
            fechaHastaOut = sesionPuntual.FechaCierre;
        }
        else
        {
            var dIni = (desde ?? FechaVenezuelaHelper.AhoraVenezuela()).Date;
            var dFin = (hasta ?? desde ?? FechaVenezuelaHelper.AhoraVenezuela()).Date;
            if (dFin < dIni) (dIni, dFin) = (dFin, dIni);
            var dFinExcl = dFin.AddDays(1);

            queryVentas = queryVentas.Where(v => v.FechaVenta >= dIni && v.FechaVenta < dFinExcl);
            if (!string.IsNullOrWhiteSpace(usuarioFiltro))
            {
                var uNorm = usuarioFiltro.Trim().ToLowerInvariant();
                queryVentas = queryVentas.Where(v => v.Usuario != null && v.Usuario.ToLower() == uNorm);
            }

            fechaDesdeOut = dIni;
            fechaHastaOut = dFin;
        }

        var ventasRaw = await queryVentas
            .OrderBy(v => v.FechaVenta)
            .ThenBy(v => v.VentaId)
            .ToListAsync();

        var ventas = ventasRaw.Where(v =>
        {
            var noFiscal = EsDocumentoNoFiscal(v);
            if (noFiscal && !incluirNoFiscales) return false;
            if (!noFiscal && !incluirFiscales) return false;
            return true;
        }).ToList();

        // Mapas auxiliares de Bancos y Productos/Categorías
        var bancosMap = await _context.CuentasBancarias
            .AsNoTracking()
            .Where(b => b.EmpresaId == empresaId)
            .ToDictionaryAsync(b => b.Id, b => $"{b.Banco} · {b.NumeroCuenta}");

        Dictionary<string, (string Descripcion, string Categoria)> productosMap = new(StringComparer.OrdinalIgnoreCase);
        if (nivelNorm is "PRODUCTOS" or "COMPLETO")
        {
            var catsMap = await _context.Categorias
                .AsNoTracking()
                .Where(c => c.EmpresaId == empresaId)
                .ToDictionaryAsync(c => c.IdCategoria, c => c.Nombre);

            var prods = await _context.Productos
                .AsNoTracking()
                .Where(p => p.EmpresaId == empresaId)
                .Select(p => new { p.CodigoProd, p.Descripcion, p.IdCategoria })
                .ToListAsync();

            foreach (var p in prods)
            {
                var catNombre = catsMap.TryGetValue(p.IdCategoria, out var nom) && !string.IsNullOrWhiteSpace(nom)
                    ? nom
                    : "GENERAL";
                productosMap[p.CodigoProd] = (p.Descripcion, catNombre);
            }
        }

        var anuladasNcIds = ventas
            .Where(v => string.Equals(v.EstadoFiscal, "ANULADA_NC", StringComparison.OrdinalIgnoreCase))
            .Select(v => v.VentaId)
            .ToHashSet();

        var resumen = new ResumenFacturadoCajaDto();
        var pagosAcum = new Dictionary<string, (string Moneda, int Ops, decimal Orig, decimal Bs, decimal Usd)>(StringComparer.OrdinalIgnoreCase);
        var prodAcum = new Dictionary<(string Codigo, string Unidad, decimal Iva), (string Desc, string Cat, decimal Cant, decimal SubUsd, decimal SubBs, decimal IvaBs, decimal TotBs, decimal TotUsd, bool TodoNoFiscal)>();
        var docsOut = (nivelNorm is "DOCUMENTOS" or "COMPLETO") ? new List<DocumentoCajaReporteDto>() : null;

        foreach (var v in ventas)
        {
            var anulada = EsVentaAnulada(v.IsAnulada, v.EstadoFiscal);
            var noFiscal = EsDocumentoNoFiscal(v);
            var esNc = string.Equals(v.TipoDocumento, "NC", StringComparison.OrdinalIgnoreCase);
            var esNd = string.Equals(v.TipoDocumento, "ND", StringComparison.OrdinalIgnoreCase);

            if (anulada)
            {
                resumen.CantidadAnuladas++;
            }
            else if (esNc)
            {
                resumen.CantidadNC++;
            }
            else
            {
                resumen.CantidadValidas++;
                if (noFiscal) resumen.CantidadNoFiscales++;
                else resumen.CantidadFiscales++;
            }

            var totalAPagarUsdDoc = v.TotalAPagarMonedaBase > 0m ? v.TotalAPagarMonedaBase : v.TotalMonedaBase;
            var totalAPagarBsDoc = v.TotalAPagarMonedaExt > 0m ? v.TotalAPagarMonedaExt : v.TotalMonedaExt;
            var tasaDoc = v.TasaDeCambio > 0m ? v.TasaDeCambio : 1m;

            var ncPareadaConAnulada = esNc && v.FacturaOrigenId.HasValue && anuladasNcIds.Contains(v.FacturaOrigenId.Value);

            if (!anulada && !ncPareadaConAnulada)
            {
                var signo = esNc ? -1m : 1m;

                resumen.SubtotalUSD += signo * v.SubtotalMonedaBase;
                resumen.SubtotalBs += signo * v.SubtotalMonedaExt;
                resumen.IvaUSD += signo * v.IvaMonedaBase;
                resumen.IvaBs += signo * v.IvaMonedaExt;
                resumen.IgtfUSD += signo * v.MontoIgtfMonedaBase;
                resumen.IgtfBs += signo * v.MontoIgtfMonedaExt;
                resumen.TotalFacturadoUSD += signo * totalAPagarUsdDoc;
                resumen.TotalFacturadoBs += signo * totalAPagarBsDoc;

                if (!esNc)
                {
                    var anticipoUsd = Math.Round(v.TotalAplicadoAnticiposUSD, 2);
                    var anticipoBs = v.TotalAplicadoAnticiposVES > 0m
                        ? Math.Round(v.TotalAplicadoAnticiposVES, 2)
                        : Math.Round(anticipoUsd * tasaDoc, 2);

                    resumen.TotalAnticiposAplicadosUSD += anticipoUsd;
                    resumen.TotalAnticiposAplicadosBs += anticipoBs;

                    var pagosLista = v.Pagos?.ToList() ?? new List<VentaPago>();
                    var brutoPagosUsd = pagosLista.Sum(p => p.MontoMonedaBase > 0m ? p.MontoMonedaBase : Math.Round(p.MontoMonedaExt / tasaDoc, 2));
                    var brutoPagosBs = pagosLista.Sum(p => p.MontoMonedaExt > 0m ? p.MontoMonedaExt : Math.Round(p.MontoMonedaBase * tasaDoc, 2));

                    decimal creditoUsd = 0m;
                    decimal creditoBs = 0m;

                    if (v.EsCredito)
                    {
                        creditoUsd = Math.Max(0m, Math.Round(totalAPagarUsdDoc - anticipoUsd, 2));
                        creditoBs = Math.Max(0m, Math.Round(totalAPagarBsDoc - anticipoBs, 2));
                    }
                    else if (v.EsVentaCashea)
                    {
                        creditoUsd = Math.Max(0m, Math.Round(v.MontoFinanciadoCasheaUSD > 0m ? v.MontoFinanciadoCasheaUSD : (totalAPagarUsdDoc - anticipoUsd - brutoPagosUsd), 2));
                        creditoBs = Math.Round(creditoUsd * tasaDoc, 2);
                    }
                    else if (v.EsVentaMixta)
                    {
                        creditoUsd = Math.Max(0m, Math.Round(totalAPagarUsdDoc - anticipoUsd - brutoPagosUsd, 2));
                        creditoBs = Math.Max(0m, Math.Round(totalAPagarBsDoc - anticipoBs - brutoPagosBs, 2));
                    }

                    resumen.TotalCreditoFinanciadoUSD += creditoUsd;
                    resumen.TotalCreditoFinanciadoBs += creditoBs;

                    var objetivoCobroUsd = Math.Max(0m, Math.Round(totalAPagarUsdDoc - anticipoUsd - creditoUsd, 2));
                    var objetivoCobroBs = Math.Max(0m, Math.Round(totalAPagarBsDoc - anticipoBs - creditoBs, 2));

                    // Si no tiene filas en VentaPagos pero es contado con método en cabecera, creamos pago sintético
                    if (pagosLista.Count == 0 && objetivoCobroUsd > 0.005m)
                    {
                        var codFallback = string.IsNullOrWhiteSpace(v.MetodoPago) ? "EFECTIVO_USD" : v.MetodoPago.Trim().ToUpperInvariant();
                        pagosLista.Add(new VentaPago
                        {
                            MetodoPago = codFallback,
                            MontoMonedaBase = objetivoCobroUsd,
                            MontoMonedaExt = objetivoCobroBs,
                            TasaDeCambio = EsMetodoUsd(codFallback) ? 1m : tasaDoc
                        });
                        brutoPagosUsd = objetivoCobroUsd;
                        brutoPagosBs = objetivoCobroBs;
                    }

                    var excesoUsd = brutoPagosUsd > objetivoCobroUsd + 0.01m ? Math.Round(brutoPagosUsd - objetivoCobroUsd, 2) : 0m;
                    var excesoBs = brutoPagosBs > objetivoCobroBs + 0.05m ? Math.Round(brutoPagosBs - objetivoCobroBs, 2) : 0m;

                    if (excesoUsd > 0m || excesoBs > 0m)
                    {
                        resumen.TotalVueltoUSD += excesoUsd;
                        resumen.TotalVueltoBs += excesoBs;
                    }

                    // Neteamos vuelto si VentaPagos vino con recibido bruto para no sobrecontar efectivo cobrado
                    var pagosNetos = CalcularPagosNetosVenta(pagosLista, tasaDoc, excesoUsd, excesoBs);
                    foreach (var pn in pagosNetos)
                    {
                        if (!pagosAcum.TryGetValue(pn.Metodo, out var cur))
                            cur = (pn.Moneda, 0, 0m, 0m, 0m);

                        var origSum = pn.Moneda == "USD" ? pn.Usd : pn.Bs;
                        pagosAcum[pn.Metodo] = (
                            pn.Moneda,
                            cur.Ops + 1,
                            cur.Orig + origSum,
                            cur.Bs + pn.Bs,
                            cur.Usd + pn.Usd
                        );
                    }
                }
                else
                {
                    // NC fuera de par con devolución en caja (pagos negativos si aplica)
                    foreach (var p in v.Pagos ?? Array.Empty<VentaPago>())
                    {
                        var cod = NormalizarMetodo(p.MetodoPago);
                        var mon = EsMetodoUsd(cod) ? "USD" : "VES";
                        var mUsd = p.MontoMonedaBase > 0m ? p.MontoMonedaBase : Math.Round(p.MontoMonedaExt / tasaDoc, 2);
                        var mBs = p.MontoMonedaExt > 0m ? p.MontoMonedaExt : Math.Round(mUsd * tasaDoc, 2);
                        if (!pagosAcum.TryGetValue(cod, out var cur))
                            cur = (mon, 0, 0m, 0m, 0m);
                        var orig = mon == "USD" ? mUsd : mBs;
                        pagosAcum[cod] = (mon, cur.Ops + 1, cur.Orig - orig, cur.Bs - mBs, cur.Usd - mUsd);
                    }
                }

                // Productos vendidos (PRODUCTOS / COMPLETO)
                if ((nivelNorm is "PRODUCTOS" or "COMPLETO") && v.Detalles != null)
                {
                    var esDescuentoNc = esNc && string.Equals(v.TipoAjuste, "DESCUENTO", StringComparison.OrdinalIgnoreCase);
                    foreach (var d in v.Detalles)
                    {
                        var unidad = string.IsNullOrWhiteSpace(d.NombreUnidad) ? "UNIDAD" : d.NombreUnidad.Trim().ToUpperInvariant();
                        var ivaPct = Math.Round(d.TasaIVA, 2);
                        var key = (d.CodigoProd ?? string.Empty, unidad, ivaPct);

                        productosMap.TryGetValue(d.CodigoProd ?? string.Empty, out var metaProd);
                        var desc = !string.IsNullOrWhiteSpace(d.DescripcionSnapshot)
                            ? d.DescripcionSnapshot!
                            : (!string.IsNullOrWhiteSpace(metaProd.Descripcion) ? metaProd.Descripcion : (d.CodigoProd ?? "ITEM"));
                        var cat = !string.IsNullOrWhiteSpace(metaProd.Categoria) ? metaProd.Categoria : "GENERAL";

                        var cant = esDescuentoNc ? 0m : signo * d.Cantidad;
                        var subBs = signo * d.SubtotalLineaMonedaExt;
                        var ivaBsL = signo * d.IvaLineaMonedaExt;
                        var totBsL = signo * (d.TotalLineaMonedaExt > 0m ? d.TotalLineaMonedaExt : Math.Round(d.SubtotalLineaMonedaExt + d.IvaLineaMonedaExt, 2));
                        var totUsdL = signo * d.TotalLineaMonedaBase;
                        var subUsdL = signo * d.SubtotalLineaMonedaBase;

                        if (!prodAcum.TryGetValue(key, out var pCur))
                            pCur = (desc, cat, 0m, 0m, 0m, 0m, 0m, 0m, noFiscal);

                        prodAcum[key] = (
                            pCur.Desc,
                            pCur.Cat,
                            pCur.Cant + cant,
                            pCur.SubUsd + subUsdL,
                            pCur.SubBs + subBs,
                            pCur.IvaBs + ivaBsL,
                            pCur.TotBs + totBsL,
                            pCur.TotUsd + totUsdL,
                            pCur.TodoNoFiscal && noFiscal
                        );
                    }
                }
            }

            if (docsOut != null)
            {
                var pagosDoc = (v.Pagos ?? Array.Empty<VentaPago>()).Select(p =>
                {
                    var cod = NormalizarMetodo(p.MetodoPago);
                    var mon = EsMetodoUsd(cod) ? "USD" : "VES";
                    var mUsd = p.MontoMonedaBase > 0m ? p.MontoMonedaBase : Math.Round(p.MontoMonedaExt / tasaDoc, 2);
                    var mBs = p.MontoMonedaExt > 0m ? p.MontoMonedaExt : Math.Round(mUsd * tasaDoc, 2);
                    var mOrig = Math.Round(mon == "USD" ? mUsd : mBs, 2);
                    return new PagoDocumentoCajaDto
                    {
                        CodigoMetodo = cod,
                        MetodoPago = cod,
                        Moneda = mon,
                        MontoOriginal = mOrig,
                        Monto = mOrig,
                        MontoBs = Math.Round(mBs, 2),
                        MontoUSD = Math.Round(mUsd, 2),
                        Banco = p.CuentaBancariaId.HasValue && bancosMap.TryGetValue(p.CuentaBancariaId.Value, out var bNom) ? bNom : null,
                        Referencia = string.IsNullOrWhiteSpace(p.Referencia) ? null : p.Referencia.Trim()
                    };
                }).ToList();

                var cond = v.EsCredito ? "CREDITO" : (v.EsVentaCashea ? "CASHEA" : (v.EsVentaMixta ? "MIXTO" : "CONTADO"));
                var anticiposDocUsd = Math.Round(v.TotalAplicadoAnticiposUSD, 2);
                var metodoCabecera = string.IsNullOrWhiteSpace(v.MetodoPago)
                    ? null
                    : v.MetodoPago.Trim().ToUpperInvariant();
                var tipoDocNorm = string.IsNullOrWhiteSpace(v.TipoDocumento) ? (esNd ? "ND" : "FAC") : v.TipoDocumento;
                var refsConcat = string.Join(", ",
                    pagosDoc
                        .Where(p => !string.IsNullOrWhiteSpace(p.Referencia))
                        .Select(p => p.Referencia!.Trim())
                        .Distinct(StringComparer.OrdinalIgnoreCase));
                var metodosTexto = FormatearMetodoPagoDocumento(
                    pagosDoc,
                    anticiposDocUsd,
                    v.EsCredito,
                    v.EsVentaMixta,
                    v.EsVentaCashea,
                    cond,
                    metodoCabecera,
                    tipoDocNorm);

                var docDto = new DocumentoCajaReporteDto
                {
                    VentaId = v.VentaId,
                    FechaVenta = v.FechaVenta,
                    TipoDocumento = tipoDocNorm,
                    NumeroFactura = v.NumeroFactura,
                    NumeroControl = v.NumeroControl,
                    EsDocumentoFiscal = !noFiscal,
                    EstadoFiscal = v.EstadoFiscal,
                    IsAnulada = anulada,
                    Usuario = v.Usuario ?? "—",
                    ClienteNombre = v.Cliente?.Nombre ?? "CLIENTE EVENTUAL",
                    ClienteRif = v.Cliente?.Rif ?? "V000000000",
                    CondicionPago = cond,
                    MetodoPago = metodoCabecera,
                    EsCredito = v.EsCredito,
                    EsVentaMixta = v.EsVentaMixta,
                    EsVentaCashea = v.EsVentaCashea,
                    AnticiposUSD = anticiposDocUsd,
                    Referencias = refsConcat,
                    MetodosPagoTexto = metodosTexto,
                    TotalBs = Math.Round(totalAPagarBsDoc, 2),
                    TotalUSD = Math.Round(totalAPagarUsdDoc, 2),
                    IgtfBs = Math.Round(v.MontoIgtfMonedaExt, 2),
                    IgtfUSD = Math.Round(v.MontoIgtfMonedaBase, 2),
                    Pagos = pagosDoc
                };

                if (nivelNorm == "COMPLETO" && v.Detalles != null)
                {
                    docDto.Detalles = v.Detalles.Select(d => new DetalleDocumentoCajaDto
                    {
                        CodigoProd = d.CodigoProd,
                        Descripcion = !string.IsNullOrWhiteSpace(d.DescripcionSnapshot) ? d.DescripcionSnapshot! : d.CodigoProd,
                        Unidad = string.IsNullOrWhiteSpace(d.NombreUnidad) ? "UNIDAD" : d.NombreUnidad,
                        Cantidad = d.Cantidad,
                        PrecioUnitarioUSD = Math.Round(d.PrecioUnitarioMonedaBase, 2),
                        PorcentajeIva = Math.Round(d.TasaIVA, 2),
                        TotalBs = Math.Round(d.TotalLineaMonedaExt > 0m ? d.TotalLineaMonedaExt : (d.SubtotalLineaMonedaExt + d.IvaLineaMonedaExt), 2),
                        TotalUSD = Math.Round(d.TotalLineaMonedaBase, 2)
                    }).ToList();
                }

                docsOut.Add(docDto);
            }
        }

        // Redondear resumen final
        resumen.SubtotalUSD = Math.Round(resumen.SubtotalUSD, 2);
        resumen.SubtotalBs = Math.Round(resumen.SubtotalBs, 2);
        resumen.IvaUSD = Math.Round(resumen.IvaUSD, 2);
        resumen.IvaBs = Math.Round(resumen.IvaBs, 2);
        resumen.IgtfUSD = Math.Round(resumen.IgtfUSD, 2);
        resumen.IgtfBs = Math.Round(resumen.IgtfBs, 2);
        resumen.TotalFacturadoUSD = Math.Round(resumen.TotalFacturadoUSD, 2);
        resumen.TotalFacturadoBs = Math.Round(resumen.TotalFacturadoBs, 2);
        resumen.TotalCreditoFinanciadoUSD = Math.Round(resumen.TotalCreditoFinanciadoUSD, 2);
        resumen.TotalCreditoFinanciadoBs = Math.Round(resumen.TotalCreditoFinanciadoBs, 2);
        resumen.TotalAnticiposAplicadosUSD = Math.Round(resumen.TotalAnticiposAplicadosUSD, 2);
        resumen.TotalAnticiposAplicadosBs = Math.Round(resumen.TotalAnticiposAplicadosBs, 2);
        resumen.TotalVueltoUSD = Math.Round(resumen.TotalVueltoUSD, 2);
        resumen.TotalVueltoBs = Math.Round(resumen.TotalVueltoBs, 2);

        var metodosOut = pagosAcum
            .Select(kv => new MetodoPagoResumenCajaDto
            {
                Codigo = kv.Key,
                Moneda = kv.Value.Moneda,
                CantidadOperaciones = kv.Value.Ops,
                MontoOriginal = Math.Round(kv.Value.Orig, 2),
                MontoBs = Math.Round(kv.Value.Bs, 2),
                MontoUSD = Math.Round(kv.Value.Usd, 2)
            })
            .OrderByDescending(m => m.MontoBs)
            .ToList();

        List<ProductoVendidoCajaDto>? prodsOut = null;
        if (nivelNorm is "PRODUCTOS" or "COMPLETO")
        {
            prodsOut = prodAcum
                .Select(kv => new ProductoVendidoCajaDto
                {
                    CodigoProd = kv.Key.Codigo,
                    Descripcion = kv.Value.Desc,
                    Categoria = kv.Value.Cat,
                    Unidad = kv.Key.Unidad,
                    PorcentajeIva = kv.Key.Iva,
                    CantidadTotal = Math.Round(kv.Value.Cant, 2),
                    PrecioPromedioUSD = kv.Value.Cant > 0m ? Math.Round(kv.Value.SubUsd / kv.Value.Cant, 2) : 0m,
                    SubtotalBs = Math.Round(kv.Value.SubBs, 2),
                    IvaBs = Math.Round(kv.Value.IvaBs, 2),
                    TotalBs = Math.Round(kv.Value.TotBs, 2),
                    TotalUSD = Math.Round(kv.Value.TotUsd, 2),
                    EsNoFiscal = kv.Value.TodoNoFiscal
                })
                .OrderByDescending(p => p.TotalBs)
                .ToList();
        }

        ArqueoSesionCajaDto? arqueoOut = null;
        if (sesionPuntual != null)
        {
            var movsManuales = await _context.MovimientosCaja
                .AsNoTracking()
                .Where(m => m.EmpresaId == empresaId
                    && m.CajaSesionId == sesionPuntual.Id
                    && (m.OrigenModulo == null || m.OrigenModulo == "CAJA_CHICA")
                    && m.EstadoLiquidacion != "ANULADO")
                .OrderBy(m => m.Fecha)
                .Select(m => new MovimientoManualCajaDto
                {
                    Id = m.Id,
                    Fecha = m.Fecha,
                    Tipo = m.Tipo,
                    MetodoPago = m.MetodoPago,
                    Moneda = m.Moneda,
                    MontoUSD = Math.Round(m.MontoUSD, 2),
                    MontoVES = Math.Round(m.MontoVES, 2),
                    Concepto = m.Concepto
                })
                .ToListAsync();

            var sysEfecUsd = metodosOut.FirstOrDefault(m => m.Codigo == "EFECTIVO_USD")?.MontoUSD ?? 0m;
            var difEfec = sesionPuntual.MontoCierreEfectivoUSD.HasValue
                ? Math.Round(sesionPuntual.MontoCierreEfectivoUSD.Value - sysEfecUsd, 2)
                : 0m;

            arqueoOut = new ArqueoSesionCajaDto
            {
                CajaSesionId = sesionPuntual.Id,
                Usuario = sesionPuntual.Usuario,
                FechaApertura = sesionPuntual.FechaApertura,
                FechaCierre = sesionPuntual.FechaCierre,
                IsAbierta = sesionPuntual.IsAbierta,
                MontoInicialUSD = Math.Round(sesionPuntual.MontoAperturaUSD, 2),
                MontoInicialBs = Math.Round(sesionPuntual.MontoAperturaVES, 2),
                MontoCierreEfectivoUSD = sesionPuntual.MontoCierreEfectivoUSD,
                MontoCierrePagoMovilUSD = sesionPuntual.MontoCierrePagoMovilUSD,
                DiferenciaEfectivoUSD = difEfec,
                ObservacionesCierre = sesionPuntual.ObservacionesCierre,
                MovimientosManuales = movsManuales
            };
        }

        var usuariosIncluidos = sesionPuntual != null
            ? new List<string> { sesionPuntual.Usuario }
            : ventas
                .Where(v => !string.IsNullOrWhiteSpace(v.Usuario))
                .Select(v => v.Usuario!)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(u => u)
                .ToList();

        return new ReporteCierreCajaDto
        {
            EmpresaId = empresaId,
            EmpresaNombre = empresa?.RazonSocial ?? $"Empresa #{empresaId}",
            EmpresaRif = empresa?.RIF ?? string.Empty,
            Nivel = nivelNorm,
            CajaSesionId = sesionPuntual?.Id,
            UsuarioFiltro = sesionPuntual?.Usuario ?? (string.IsNullOrWhiteSpace(usuarioFiltro) ? null : usuarioFiltro.Trim()),
            UsuariosIncluidos = usuariosIncluidos,
            FechaDesde = fechaDesdeOut,
            FechaHasta = fechaHastaOut,
            IncluirFiscales = incluirFiscales,
            IncluirNoFiscales = incluirNoFiscales,
            ResumenFacturado = resumen,
            MetodosPago = metodosOut,
            ProductosVendidos = prodsOut,
            Documentos = docsOut,
            Arqueo = arqueoOut
        };
    }

    private static string NormalizarNivel(string? nivel)
    {
        var n = (nivel ?? "RESUMEN").Trim().ToUpperInvariant();
        return n is "RESUMEN" or "PRODUCTOS" or "DOCUMENTOS" or "COMPLETO" ? n : "RESUMEN";
    }

    private static bool EsVentaAnulada(bool isAnulada, string? estadoFiscal)
    {
        if (isAnulada) return true;
        var est = (estadoFiscal ?? string.Empty).Trim().ToUpperInvariant();
        return est is "ANULADA_NO_FISCAL" or "ANULADA_FISICA" or "ANULADA_NC";
    }

    private static bool EsDocumentoNoFiscal(Venta v)
    {
        if (!v.EsDocumentoFiscal) return true;
        if (string.Equals(v.FormatoEmision, "TICKET_NO_FISCAL", StringComparison.OrdinalIgnoreCase)) return true;
        var est = (v.EstadoFiscal ?? string.Empty).Trim().ToUpperInvariant();
        return est is "NO_FISCAL" or "ANULADA_NO_FISCAL";
    }

    private static string NormalizarMetodo(string? metodo)
    {
        var m = (metodo ?? "EFECTIVO_USD").Trim().ToUpperInvariant();
        if (m == "EFECTIVO_BS") return "EFECTIVO_VES";
        if (m == "TRANSFERENCIA_VES") return "TRANSFERENCIA";
        if (m == "PUNTO") return "PUNTO_VENTA";
        return m;
    }

    private static string EtiquetaMetodo(string? codigo)
    {
        var cod = NormalizarMetodo(codigo);
        return cod switch
        {
            "EFECTIVO_USD" => "Efectivo USD ($)",
            "EFECTIVO_VES" => "Efectivo Bs.",
            "TRANSFERENCIA" => "Transferencia Bancaria (Bs.)",
            "PAGO_MOVIL" => "Pago Móvil (Bs.)",
            "PUNTO_VENTA" => "Punto de Venta (Bs.)",
            "ZELLE" => "Zelle (USD $)",
            "BIOPAGO" => "Biopago BDV (Bs.)",
            "TARJETA_DEBITO" => "Tarjeta de Débito (Bs.)",
            "TARJETA_CREDITO" => "Tarjeta de Crédito (Bs.)",
            "CREDITO" => "Crédito",
            "MIXTO" => "Mixto",
            "CASHEA" or "CASHEA_MIXTO" => "Cashea",
            "ANTICIPO" => "Anticipo",
            "NOTA_CREDITO" => "Nota de Crédito",
            _ => string.IsNullOrWhiteSpace(codigo) ? "Pago" : codigo.Trim()
        };
    }

    private static string FormatearNumeroEs(decimal val)
        => val.ToString("#,##0.00", System.Globalization.CultureInfo.GetCultureInfo("de-DE"));

    private static string FormatearMetodoPagoDocumento(
        List<PagoDocumentoCajaDto> pagos,
        decimal anticiposUsd,
        bool esCredito,
        bool esVentaMixta,
        bool esVentaCashea,
        string condicionPago,
        string? metodoCabecera,
        string tipoDocumento)
    {
        var tieneAnticipo = anticiposUsd > 0.004m;
        var esCred = esCredito || string.Equals(condicionPago, "CREDITO", StringComparison.OrdinalIgnoreCase);
        var esCas = esVentaCashea || string.Equals(condicionPago, "CASHEA", StringComparison.OrdinalIgnoreCase);
        var esMix = esVentaMixta || string.Equals(condicionPago, "MIXTO", StringComparison.OrdinalIgnoreCase);
        var tieneFinanciamiento = esCred || esCas || esMix;

        if (pagos.Count == 1 && !tieneFinanciamiento && !tieneAnticipo)
            return EtiquetaMetodo(pagos[0].CodigoMetodo);

        if (pagos.Count == 0)
        {
            if (esCas)
                return tieneAnticipo ? $"Anticipo (${FormatearNumeroEs(anticiposUsd)}) + Cashea" : "Cashea";

            if (esCred)
                return tieneAnticipo ? $"Anticipo (${FormatearNumeroEs(anticiposUsd)}) + Crédito" : "Crédito";

            if (tieneAnticipo)
                return esMix ? $"Anticipo (${FormatearNumeroEs(anticiposUsd)}) + Crédito" : "Anticipo";

            if (esMix)
            {
                if (!string.IsNullOrWhiteSpace(metodoCabecera) && metodoCabecera != "MIXTO")
                    return EtiquetaMetodo(metodoCabecera);
                return "Mixto";
            }

            if (string.Equals(tipoDocumento, "NC", StringComparison.OrdinalIgnoreCase)
                && (string.IsNullOrWhiteSpace(metodoCabecera) || metodoCabecera == "NOTA_CREDITO"))
                return "Nota de Crédito";

            if (!string.IsNullOrWhiteSpace(metodoCabecera))
                return EtiquetaMetodo(metodoCabecera);

            return "Contado";
        }

        var partes = new List<string>();
        if (tieneAnticipo)
            partes.Add($"Anticipo (${FormatearNumeroEs(anticiposUsd)})");

        foreach (var p in pagos)
        {
            var etiqueta = EtiquetaMetodo(p.CodigoMetodo);
            var montoTxt = string.Equals(p.Moneda, "USD", StringComparison.OrdinalIgnoreCase)
                ? $"${FormatearNumeroEs(p.MontoOriginal)}"
                : $"Bs. {FormatearNumeroEs(p.MontoOriginal)}";
            partes.Add($"{etiqueta} ({montoTxt})");
        }

        if (esCas)
            partes.Add("Cashea");
        else if (esCred || esMix)
            partes.Add("Crédito");

        return string.Join(" + ", partes);
    }

    private static bool EsMetodoUsd(string metodo)
        => metodo is "EFECTIVO_USD" or "ZELLE" or "METAL" || metodo.Contains("USD", StringComparison.Ordinal);

    private static List<(string Metodo, string Moneda, decimal Usd, decimal Bs)> CalcularPagosNetosVenta(
        List<VentaPago> pagos,
        decimal tasaDoc,
        decimal excesoUsd,
        decimal excesoBs)
    {
        var items = pagos.Select(p =>
        {
            var cod = NormalizarMetodo(p.MetodoPago);
            var mon = EsMetodoUsd(cod) ? "USD" : "VES";
            var usd = p.MontoMonedaBase > 0m ? p.MontoMonedaBase : Math.Round(p.MontoMonedaExt / tasaDoc, 2);
            var bs = p.MontoMonedaExt > 0m ? p.MontoMonedaExt : Math.Round(usd * tasaDoc, 2);
            return (Metodo: cod, Moneda: mon, Usd: usd, Bs: bs);
        }).ToList();

        if (excesoUsd <= 0m && excesoBs <= 0m)
            return items;

        var remUsd = excesoUsd;
        var remBs = excesoBs;

        // Prioriza descontar vuelto del efectivo
        var indices = Enumerable.Range(0, items.Count)
            .OrderByDescending(i => items[i].Metodo.StartsWith("EFECTIVO", StringComparison.Ordinal))
            .ToList();

        foreach (var i in indices)
        {
            if (remUsd <= 0.005m && remBs <= 0.01m) break;
            var cur = items[i];
            var descUsd = Math.Min(cur.Usd, remUsd);
            var descBs = Math.Min(cur.Bs, remBs);
            items[i] = (cur.Metodo, cur.Moneda, Math.Round(cur.Usd - descUsd, 2), Math.Round(cur.Bs - descBs, 2));
            remUsd = Math.Round(remUsd - descUsd, 2);
            remBs = Math.Round(remBs - descBs, 2);
        }

        return items.Where(x => x.Usd > 0.001m || x.Bs > 0.001m).ToList();
    }
}
