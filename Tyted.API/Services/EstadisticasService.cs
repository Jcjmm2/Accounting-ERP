#nullable enable
using Microsoft.EntityFrameworkCore;
using Tyted.API.Data;
using Tyted.API.Helpers;
using Tyted.API.Models;

namespace Tyted.API.Services
{
    public class EstadisticasService
    {
        private readonly TytedContext _context;

        public EstadisticasService(TytedContext context)
        {
            _context = context;
        }

        public static string ResolverNivelPrecio(string? nivelExplicito, decimal precioUnitarioUsd, ProductosUnidad? unidad)
        {
            if (!string.IsNullOrWhiteSpace(nivelExplicito))
            {
                var n = nivelExplicito.Trim().ToUpperInvariant();
                if (n is "P1" or "1") return "P1";
                if (n is "P2" or "2") return "P2";
                if (n is "P3" or "3") return "P3";
                if (n == "MANUAL") return "MANUAL";
            }

            if (unidad != null && precioUnitarioUsd > 0m)
            {
                if (unidad.PrecioMonedaBase.HasValue && unidad.PrecioMonedaBase.Value > 0m
                    && Math.Abs(precioUnitarioUsd - unidad.PrecioMonedaBase.Value) <= 0.015m)
                    return "P1";

                if (unidad.Precio2MonedaBase.HasValue && unidad.Precio2MonedaBase.Value > 0m
                    && Math.Abs(precioUnitarioUsd - unidad.Precio2MonedaBase.Value) <= 0.015m)
                    return "P2";

                if (unidad.Precio3MonedaBase.HasValue && unidad.Precio3MonedaBase.Value > 0m
                    && Math.Abs(precioUnitarioUsd - unidad.Precio3MonedaBase.Value) <= 0.015m)
                    return "P3";

                if (unidad.PrecioMonedaBase.GetValueOrDefault() > 0m
                    || unidad.Precio2MonedaBase.GetValueOrDefault() > 0m
                    || unidad.Precio3MonedaBase.GetValueOrDefault() > 0m)
                    return "MANUAL";
            }

            return "P1";
        }

        public static string EtiquetaNivelPrecio(string nivel) => nivel switch
        {
            "P1" => "Nivel 1 (P1 · Estándar)",
            "P2" => "Nivel 2 (P2 · Mayor / Aliado)",
            "P3" => "Nivel 3 (P3 · Especial)",
            "MANUAL" => "Precio Manual (Autorizado)",
            _ => nivel
        };

        private static bool EsVentaAnulada(Venta v)
        {
            if (v.IsAnulada) return true;
            var est = (v.EstadoFiscal ?? string.Empty).Trim().ToUpperInvariant();
            return est is "ANULADA_NO_FISCAL" or "ANULADA_FISICA" or "ANULADA_NC";
        }

        private async Task<(string TipoPerfil, DateTime DiaInicio, List<Venta> VentasValidas)> ObtenerVentasValidasDiaAsync(
            int empresaId,
            DateTime? fechaParametro = null)
        {
            var dia = (fechaParametro ?? FechaVenezuelaHelper.AhoraVenezuela()).Date;
            var diaFin = dia.AddDays(1);

            var tipoPerfil = await _context.Empresa
                .AsNoTracking()
                .Where(e => e.Id == empresaId)
                .Select(e => e.TipoPerfil)
                .FirstOrDefaultAsync() ?? "CONTABLE";

            var ventasRaw = await _context.Ventas
                .AsNoTracking()
                .Include(v => v.Cliente)
                .Include(v => v.Pagos)
                .Include(v => v.Detalles)
                    .ThenInclude(d => d.Producto)
                .Include(v => v.Detalles)
                    .ThenInclude(d => d.ProductoUnidad)
                .Where(v => v.EmpresaId == empresaId
                    && v.FechaVenta >= dia
                    && v.FechaVenta < diaFin
                    && (v.Origen == null || v.Origen != "Fiscal"))
                .OrderByDescending(v => v.FechaVenta)
                .ThenByDescending(v => v.VentaId)
                .ToListAsync();

            var anuladasNcIds = ventasRaw
                .Where(v => string.Equals(v.EstadoFiscal, "ANULADA_NC", StringComparison.OrdinalIgnoreCase))
                .Select(v => v.VentaId)
                .ToHashSet();

            var validas = ventasRaw.Where(v =>
            {
                if (EsVentaAnulada(v)) return false;
                if (string.Equals(v.TipoDocumento, "NC", StringComparison.OrdinalIgnoreCase)
                    && v.FacturaOrigenId.HasValue
                    && anuladasNcIds.Contains(v.FacturaOrigenId.Value))
                {
                    return false;
                }
                return true;
            }).ToList();

            return (tipoPerfil, dia, validas);
        }

        public async Task<DashboardGerencialDTO> GetDashboardAsync(int empresaId, DateTime? fechaParametro = null)
        {
            var (tipoPerfil, hoy, ventasHoy) = await ObtenerVentasValidasDiaAsync(empresaId, fechaParametro);
            var finHoy = hoy.AddDays(1);

            // Valor del Inventario
            var valorInventario = await _context.Productos
                .AsNoTracking()
                .Where(p => p.EmpresaId == empresaId
                    && p.StockActual > 0 && p.CostoUnitarioBase > 0 && p.CostoUnitarioBase < 100000)
                .SumAsync(p => p.StockActual * p.CostoUnitarioBase);

            // Histórico de tasas del día
            var tasasDetalle = await _context.TasaDeCambio
                .AsNoTracking()
                .Where(t => (t.EmpresaId == empresaId || t.EmpresaId == null)
                    && t.FechaVigencia >= hoy && t.FechaVigencia < finHoy)
                .OrderBy(t => t.FechaVigencia)
                .Select(t => new HistoricoTasaDTO
                {
                    Hora = t.FechaVigencia,
                    Valor = t.Tasa
                })
                .ToListAsync();

            // Cálculo de Utilidad Bruta (en unidad base real si aplica equivalencia)
            decimal utilidadBruta = 0;
            decimal totalVentasUsd = 0m;
            decimal totalVentasBs = 0m;

            foreach (var v in ventasHoy)
            {
                var signo = string.Equals(v.TipoDocumento, "NC", StringComparison.OrdinalIgnoreCase) ? -1m : 1m;
                var totUsdDoc = v.TotalAPagarMonedaBase > 0m ? v.TotalAPagarMonedaBase : v.TotalMonedaBase;
                var totBsDoc = v.TotalAPagarMonedaExt > 0m ? v.TotalAPagarMonedaExt : v.TotalMonedaExt;
                totalVentasUsd += signo * totUsdDoc;
                totalVentasBs += signo * totBsDoc;

                foreach (var d in v.Detalles)
                {
                    var eq = d.ProductoUnidad?.CantidadEquivalente > 0m ? d.ProductoUnidad.CantidadEquivalente : 1m;
                    decimal costoUnitBase = d.CostoUnitarioMonedaBase > 0m
                        ? d.CostoUnitarioMonedaBase
                        : (d.Producto?.CostoUnitarioBase ?? 0m);
                    decimal costoPresentacion = costoUnitBase * eq;
                    if (costoPresentacion < 100000m)
                    {
                        utilidadBruta += signo * (d.PrecioUnitarioMonedaBase - costoPresentacion) * d.Cantidad;
                    }
                }
            }

            // Top 5 Productos más vendidos
            var topProductos = ventasHoy
                .SelectMany(v => v.Detalles.Select(d => new
                {
                    Signo = string.Equals(v.TipoDocumento, "NC", StringComparison.OrdinalIgnoreCase) ? -1m : 1m,
                    EsDescuento = string.Equals(v.TipoAjuste, "DESCUENTO", StringComparison.OrdinalIgnoreCase),
                    Det = d
                }))
                .GroupBy(x => x.Det.CodigoProd ?? string.Empty)
                .Select(g => new TopProductoDTO
                {
                    Codigo = g.Key,
                    Descripcion = g.FirstOrDefault()?.Det.DescripcionSnapshot
                        ?? g.FirstOrDefault()?.Det.Producto?.Descripcion
                        ?? "Desconocido",
                    Unidad = g.FirstOrDefault()?.Det.NombreUnidad ?? "und.",
                    CantidadTotal = g.Sum(x => x.EsDescuento && x.Signo < 0m ? 0m : x.Signo * x.Det.Cantidad),
                    TotalVendidoUSD = Math.Round(g.Sum(x => x.Signo * x.Det.TotalLineaMonedaBase), 2)
                })
                .OrderByDescending(x => x.CantidadTotal)
                .Take(5)
                .ToList();

            // Alertas de Stock Crítico
            var inventarioBajo = await _context.Productos
                .AsNoTracking()
                .Where(p => p.StockActual <= p.StockMinimo && p.StockMinimo > 0 && p.EmpresaId == empresaId)
                .OrderBy(p => p.StockActual)
                .Take(10)
                .Select(p => new ProductoBajoStockDTO
                {
                    Descripcion = p.Descripcion,
                    StockActual = p.StockActual,
                    StockMinimo = p.StockMinimo
                })
                .ToListAsync();

            var porNivel = CalcularResumenPorNivelPrecio(ventasHoy);

            return new DashboardGerencialDTO
            {
                TipoPerfil = tipoPerfil,
                FechaConsultada = hoy.ToString("yyyy-MM-dd"),
                ValorInventarioCostoUSD = Math.Round(valorInventario, 2),
                UtilidadBrutaDiaUSD = Math.Round(utilidadBruta, 2),
                TotalVentasHoyUSD = Math.Round(totalVentasUsd, 2),
                TotalVentasHoyBs = Math.Round(totalVentasBs, 2),
                CantidadFacturasHoy = ventasHoy.Count,
                VentasPorMetodo = ventasHoy
                    .GroupBy(v => v.MetodoPago ?? (v.TipoDocumento == "NC" ? "NOTA_CREDITO" : "OTROS"))
                    .Select(g => new VentasMetodoPagoDTO
                    {
                        Metodo = g.Key,
                        MontoUSD = Math.Round(g.Sum(v => (string.Equals(v.TipoDocumento, "NC", StringComparison.OrdinalIgnoreCase) ? -1m : 1m) * (v.TotalAPagarMonedaBase > 0m ? v.TotalAPagarMonedaBase : v.TotalMonedaBase)), 2),
                        MontoVES = Math.Round(g.Sum(v => (string.Equals(v.TipoDocumento, "NC", StringComparison.OrdinalIgnoreCase) ? -1m : 1m) * (v.TotalAPagarMonedaExt > 0m ? v.TotalAPagarMonedaExt : v.TotalMonedaExt)), 2)
                    }).ToList(),
                VentasPorNivelPrecio = porNivel.Select(n => new NivelPrecioResumenDto
                {
                    Nivel = n.Nivel,
                    Etiqueta = n.Etiqueta,
                    CantidadLineas = n.CantidadLineas,
                    CantidadFacturas = n.CantidadFacturas,
                    CantidadClientes = n.CantidadClientes,
                    TotalUSD = n.TotalUSD,
                    TotalBs = n.TotalBs,
                    Porcentaje = n.Porcentaje
                }).ToList(),
                CambiosDeTasaDelDia = tasasDetalle.Count,
                DetalleTasasDia = tasasDetalle,
                InventarioBajo = inventarioBajo,
                TopMasVendidos = topProductos
            };
        }

        public async Task<VentasDiaDetalleDto> GetVentasDiaDetalleAsync(
            int empresaId,
            DateTime? fechaParametro = null,
            string? nivelPrecioFiltro = null)
        {
            var (tipoPerfil, dia, ventasValidas) = await ObtenerVentasValidasDiaAsync(empresaId, fechaParametro);

            var nivelFiltroNorm = string.IsNullOrWhiteSpace(nivelPrecioFiltro)
                ? null
                : nivelPrecioFiltro.Trim().ToUpperInvariant();

            var porNivelCompleto = CalcularResumenPorNivelPrecio(ventasValidas);

            var facturasOut = new List<FacturaDiaDetalleDto>();
            var clientesAcum = new Dictionary<int, (string Nombre, string Rif, int Facturas, decimal Usd, decimal Bs, HashSet<string> Niveles)>();

            foreach (var v in ventasValidas)
            {
                var signo = string.Equals(v.TipoDocumento, "NC", StringComparison.OrdinalIgnoreCase) ? -1m : 1m;
                var detallesMapeados = v.Detalles.Select(d =>
                {
                    var niv = ResolverNivelPrecio(d.NivelPrecio, d.PrecioUnitarioMonedaBase, d.ProductoUnidad);
                    var totBsL = d.TotalLineaMonedaExt > 0m
                        ? d.TotalLineaMonedaExt
                        : Math.Round(d.SubtotalLineaMonedaExt + d.IvaLineaMonedaExt, 2);
                    return new FacturaDiaItemDto
                    {
                        CodigoProd = d.CodigoProd ?? string.Empty,
                        Descripcion = !string.IsNullOrWhiteSpace(d.DescripcionSnapshot)
                            ? d.DescripcionSnapshot!
                            : (d.Producto?.Descripcion ?? d.DescripcionFiscal ?? d.CodigoProd ?? "ITEM"),
                        Unidad = string.IsNullOrWhiteSpace(d.NombreUnidad) ? "UNIDAD" : d.NombreUnidad!,
                        Cantidad = signo * d.Cantidad,
                        PrecioUnitarioUSD = Math.Round(d.PrecioUnitarioMonedaBase, 2),
                        TotalUSD = Math.Round(signo * d.TotalLineaMonedaBase, 2),
                        TotalBs = Math.Round(signo * totBsL, 2),
                        NivelPrecio = niv,
                        AutorizadoPorPrecio = d.AutorizadoPorPrecio
                    };
                }).ToList();

                var detallesFiltrados = string.IsNullOrEmpty(nivelFiltroNorm)
                    ? detallesMapeados
                    : detallesMapeados.Where(d => string.Equals(d.NivelPrecio, nivelFiltroNorm, StringComparison.OrdinalIgnoreCase)).ToList();

                if (!string.IsNullOrEmpty(nivelFiltroNorm) && detallesFiltrados.Count == 0)
                    continue;

                var nivelesDoc = detallesFiltrados
                    .Select(d => d.NivelPrecio)
                    .Distinct()
                    .OrderBy(n => n)
                    .ToList();

                decimal totUsdDoc;
                decimal totBsDoc;
                if (!string.IsNullOrEmpty(nivelFiltroNorm))
                {
                    totUsdDoc = Math.Round(detallesFiltrados.Sum(d => d.TotalUSD), 2);
                    totBsDoc = Math.Round(detallesFiltrados.Sum(d => d.TotalBs), 2);
                }
                else
                {
                    totUsdDoc = Math.Round(signo * (v.TotalAPagarMonedaBase > 0m ? v.TotalAPagarMonedaBase : v.TotalMonedaBase), 2);
                    totBsDoc = Math.Round(signo * (v.TotalAPagarMonedaExt > 0m ? v.TotalAPagarMonedaExt : v.TotalMonedaExt), 2);
                }

                var cliId = v.ClienteId;
                var cliNom = v.Cliente?.Nombre ?? "CLIENTE EVENTUAL";
                var cliRif = v.Cliente?.Rif ?? "V000000000";
                var cond = v.EsCredito ? "CREDITO" : (v.EsVentaCashea ? "CASHEA" : (v.EsVentaMixta ? "MIXTO" : "CONTADO"));

                facturasOut.Add(new FacturaDiaDetalleDto
                {
                    VentaId = v.VentaId,
                    FechaVenta = v.FechaVenta,
                    TipoDocumento = string.IsNullOrWhiteSpace(v.TipoDocumento) ? "FAC" : v.TipoDocumento,
                    NumeroFactura = v.NumeroFactura,
                    NumeroControl = v.NumeroControl,
                    EsDocumentoFiscal = v.EsDocumentoFiscal && !string.Equals(v.FormatoEmision, "TICKET_NO_FISCAL", StringComparison.OrdinalIgnoreCase),
                    CondicionPago = cond,
                    Usuario = v.Usuario ?? "—",
                    ClienteId = cliId,
                    ClienteNombre = cliNom,
                    ClienteRif = cliRif,
                    TotalUSD = totUsdDoc,
                    TotalBs = totBsDoc,
                    NivelesUsados = nivelesDoc,
                    Detalles = detallesFiltrados
                });

                if (!clientesAcum.TryGetValue(cliId, out var cCur))
                    cCur = (cliNom, cliRif, 0, 0m, 0m, new HashSet<string>());
                foreach (var n in nivelesDoc) cCur.Niveles.Add(n);
                clientesAcum[cliId] = (cCur.Nombre, cCur.Rif, cCur.Facturas + 1, cCur.Usd + totUsdDoc, cCur.Bs + totBsDoc, cCur.Niveles);
            }

            var resumenClientes = clientesAcum
                .Select(kv => new ClienteDiaResumenDto
                {
                    ClienteId = kv.Key,
                    ClienteNombre = kv.Value.Nombre,
                    ClienteRif = kv.Value.Rif,
                    CantidadFacturas = kv.Value.Facturas,
                    TotalUSD = Math.Round(kv.Value.Usd, 2),
                    TotalBs = Math.Round(kv.Value.Bs, 2),
                    NivelesUsados = kv.Value.Niveles.OrderBy(n => n).ToList()
                })
                .OrderByDescending(c => c.TotalBs)
                .ThenBy(c => c.ClienteNombre)
                .ToList();

            return new VentasDiaDetalleDto
            {
                FechaConsultada = dia.ToString("yyyy-MM-dd"),
                TipoPerfil = tipoPerfil,
                NivelFiltro = nivelFiltroNorm,
                TotalUSD = Math.Round(facturasOut.Sum(f => f.TotalUSD), 2),
                TotalBs = Math.Round(facturasOut.Sum(f => f.TotalBs), 2),
                CantidadFacturas = facturasOut.Count,
                CantidadClientes = resumenClientes.Count,
                ResumenPorCliente = resumenClientes,
                Facturas = facturasOut,
                PorNivelPrecio = porNivelCompleto
            };
        }

        private static List<NivelPrecioDetalleDto> CalcularResumenPorNivelPrecio(List<Venta> ventasValidas)
        {
            var nivelesOrden = new[] { "P1", "P2", "P3", "MANUAL" };
            var grupos = new Dictionary<string, (
                int Lineas,
                HashSet<int> Facturas,
                Dictionary<int, (string Nombre, string Rif, HashSet<int> Facs, decimal Usd, decimal Bs, HashSet<string> Auts)> Clientes,
                decimal Usd,
                decimal Bs)>(StringComparer.OrdinalIgnoreCase);

            foreach (var n in nivelesOrden)
                grupos[n] = (0, new HashSet<int>(), new Dictionary<int, (string, string, HashSet<int>, decimal, decimal, HashSet<string>)>(), 0m, 0m);

            foreach (var v in ventasValidas)
            {
                var signo = string.Equals(v.TipoDocumento, "NC", StringComparison.OrdinalIgnoreCase) ? -1m : 1m;
                var cliId = v.ClienteId;
                var cliNom = v.Cliente?.Nombre ?? "CLIENTE EVENTUAL";
                var cliRif = v.Cliente?.Rif ?? "V000000000";

                foreach (var d in v.Detalles)
                {
                    var niv = ResolverNivelPrecio(d.NivelPrecio, d.PrecioUnitarioMonedaBase, d.ProductoUnidad);
                    if (!grupos.ContainsKey(niv))
                        grupos[niv] = (0, new HashSet<int>(), new Dictionary<int, (string, string, HashSet<int>, decimal, decimal, HashSet<string>)>(), 0m, 0m);

                    var g = grupos[niv];
                    var totUsd = signo * d.TotalLineaMonedaBase;
                    var totBs = signo * (d.TotalLineaMonedaExt > 0m
                        ? d.TotalLineaMonedaExt
                        : Math.Round(d.SubtotalLineaMonedaExt + d.IvaLineaMonedaExt, 2));

                    g.Facturas.Add(v.VentaId);
                    if (!g.Clientes.TryGetValue(cliId, out var cCur))
                        cCur = (cliNom, cliRif, new HashSet<int>(), 0m, 0m, new HashSet<string>(StringComparer.OrdinalIgnoreCase));
                    cCur.Facs.Add(v.VentaId);
                    if (!string.IsNullOrWhiteSpace(d.AutorizadoPorPrecio))
                        cCur.Auts.Add(d.AutorizadoPorPrecio.Trim());
                    g.Clientes[cliId] = (cCur.Nombre, cCur.Rif, cCur.Facs, cCur.Usd + totUsd, cCur.Bs + totBs, cCur.Auts);

                    grupos[niv] = (g.Lineas + 1, g.Facturas, g.Clientes, g.Usd + totUsd, g.Bs + totBs);
                }
            }

            var totalGeneralBs = grupos.Values.Sum(x => Math.Max(0m, x.Bs));

            return nivelesOrden.Select(n =>
            {
                var g = grupos[n];
                var pct = totalGeneralBs > 0m ? Math.Round((Math.Max(0m, g.Bs) / totalGeneralBs) * 100m, 1) : 0m;
                return new NivelPrecioDetalleDto
                {
                    Nivel = n,
                    Etiqueta = EtiquetaNivelPrecio(n),
                    CantidadLineas = g.Lineas,
                    CantidadFacturas = g.Facturas.Count,
                    CantidadClientes = g.Clientes.Count,
                    TotalUSD = Math.Round(g.Usd, 2),
                    TotalBs = Math.Round(g.Bs, 2),
                    Porcentaje = pct,
                    Clientes = g.Clientes.Select(kv => new NivelPrecioClienteDto
                    {
                        ClienteId = kv.Key,
                        ClienteNombre = kv.Value.Nombre,
                        ClienteRif = kv.Value.Rif,
                        CantidadFacturas = kv.Value.Facs.Count,
                        TotalUSD = Math.Round(kv.Value.Usd, 2),
                        TotalBs = Math.Round(kv.Value.Bs, 2),
                        Autorizadores = kv.Value.Auts.OrderBy(a => a).ToList()
                    })
                    .OrderByDescending(c => c.TotalBs)
                    .ToList()
                };
            }).ToList();
        }
    }

    // --- DTOs ---

    public class DashboardGerencialDTO
    {
        public string TipoPerfil { get; set; } = "CONTABLE";
        public string FechaConsultada { get; set; } = string.Empty;
        public decimal ValorInventarioCostoUSD { get; set; }
        public decimal UtilidadBrutaDiaUSD { get; set; }
        public decimal TotalVentasHoyUSD { get; set; }
        public decimal TotalVentasHoyBs { get; set; }
        public int CantidadFacturasHoy { get; set; }
        public List<VentasMetodoPagoDTO> VentasPorMetodo { get; set; } = new();
        public List<NivelPrecioResumenDto> VentasPorNivelPrecio { get; set; } = new();
        public int CambiosDeTasaDelDia { get; set; }
        public List<HistoricoTasaDTO> DetalleTasasDia { get; set; } = new();
        public List<TopProductoDTO> TopMasVendidos { get; set; } = new();
        public List<ProductoBajoStockDTO> InventarioBajo { get; set; } = new();
    }

    public class NivelPrecioResumenDto
    {
        public string Nivel { get; set; } = "P1";
        public string Etiqueta { get; set; } = string.Empty;
        public int CantidadLineas { get; set; }
        public int CantidadFacturas { get; set; }
        public int CantidadClientes { get; set; }
        public decimal TotalUSD { get; set; }
        public decimal TotalBs { get; set; }
        public decimal Porcentaje { get; set; }
    }

    public class VentasDiaDetalleDto
    {
        public string FechaConsultada { get; set; } = string.Empty;
        public string TipoPerfil { get; set; } = "CONTABLE";
        public string? NivelFiltro { get; set; }
        public decimal TotalUSD { get; set; }
        public decimal TotalBs { get; set; }
        public int CantidadFacturas { get; set; }
        public int CantidadClientes { get; set; }
        public List<ClienteDiaResumenDto> ResumenPorCliente { get; set; } = new();
        public List<FacturaDiaDetalleDto> Facturas { get; set; } = new();
        public List<NivelPrecioDetalleDto> PorNivelPrecio { get; set; } = new();
    }

    public class ClienteDiaResumenDto
    {
        public int ClienteId { get; set; }
        public string ClienteNombre { get; set; } = string.Empty;
        public string ClienteRif { get; set; } = string.Empty;
        public int CantidadFacturas { get; set; }
        public decimal TotalUSD { get; set; }
        public decimal TotalBs { get; set; }
        public List<string> NivelesUsados { get; set; } = new();
    }

    public class FacturaDiaDetalleDto
    {
        public int VentaId { get; set; }
        public DateTime FechaVenta { get; set; }
        public string TipoDocumento { get; set; } = "FAC";
        public string NumeroFactura { get; set; } = string.Empty;
        public string? NumeroControl { get; set; }
        public bool EsDocumentoFiscal { get; set; }
        public string CondicionPago { get; set; } = "CONTADO";
        public string Usuario { get; set; } = string.Empty;
        public int ClienteId { get; set; }
        public string ClienteNombre { get; set; } = string.Empty;
        public string ClienteRif { get; set; } = string.Empty;
        public decimal TotalUSD { get; set; }
        public decimal TotalBs { get; set; }
        public List<string> NivelesUsados { get; set; } = new();
        public List<FacturaDiaItemDto> Detalles { get; set; } = new();
    }

    public class FacturaDiaItemDto
    {
        public string CodigoProd { get; set; } = string.Empty;
        public string Descripcion { get; set; } = string.Empty;
        public string Unidad { get; set; } = "UNIDAD";
        public decimal Cantidad { get; set; }
        public decimal PrecioUnitarioUSD { get; set; }
        public decimal TotalUSD { get; set; }
        public decimal TotalBs { get; set; }
        public string NivelPrecio { get; set; } = "P1";
        public string? AutorizadoPorPrecio { get; set; }
    }

    public class NivelPrecioDetalleDto : NivelPrecioResumenDto
    {
        public List<NivelPrecioClienteDto> Clientes { get; set; } = new();
    }

    public class NivelPrecioClienteDto
    {
        public int ClienteId { get; set; }
        public string ClienteNombre { get; set; } = string.Empty;
        public string ClienteRif { get; set; } = string.Empty;
        public int CantidadFacturas { get; set; }
        public decimal TotalUSD { get; set; }
        public decimal TotalBs { get; set; }
        public List<string> Autorizadores { get; set; } = new();
    }

    public class ProductoBajoStockDTO
    {
        public string Descripcion { get; set; } = string.Empty;
        public decimal StockActual { get; set; }
        public decimal StockMinimo { get; set; }
    }

    public class TopProductoDTO
    {
        public string Codigo { get; set; } = string.Empty;
        public string Descripcion { get; set; } = string.Empty;
        public string Unidad { get; set; } = "und.";
        public decimal CantidadTotal { get; set; }
        public decimal TotalVendidoUSD { get; set; }
    }

    public class VentasMetodoPagoDTO
    {
        public string Metodo { get; set; } = string.Empty;
        public decimal MontoUSD { get; set; }
        public decimal MontoVES { get; set; }
    }

    public class HistoricoTasaDTO
    {
        public DateTime Hora { get; set; }
        public decimal Valor { get; set; }
    }
}
