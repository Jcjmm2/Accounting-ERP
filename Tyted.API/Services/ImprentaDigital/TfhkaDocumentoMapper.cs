#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Tyted.API.Helpers;
using Tyted.API.Models;

namespace Tyted.API.Services.ImprentaDigital;

/// <summary>
/// Mapper estricto hacia el schema DocumentoElectronico de TFHKA Venezuela v2.3 (IT-21-01-01):
/// - Totales y DetallesItems siempre en Bolívares (*MonedaExt, 2 decimales con punto).
/// - TotalesOtraMoneda siempre en USD (*MonedaBase, tasa 4 decimales).
/// - Fechas DD/MM/AAAA y HoraEmision 11 chars ("hh:mm:ss am/pm") en hora Venezuela (UTC-4).
/// - Tolerancia de FormasPago (validación 1016: ±10.00 Bs general / ±1.00 divisa).
/// </summary>
public static class TfhkaDocumentoMapper
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    private static string Fmt2(decimal v) => Math.Round(v, 2, MidpointRounding.AwayFromZero).ToString("0.00", Inv);
    private static string Fmt4(decimal v) => Math.Round(v, 4, MidpointRounding.AwayFromZero).ToString("0.0000", Inv);

    private static string Truncar(string? texto, int max)
    {
        if (string.IsNullOrWhiteSpace(texto)) return string.Empty;
        var limpio = texto.Trim();
        return limpio.Length <= max ? limpio : limpio[..max];
    }

    public static string MapearTipoDocumentoCodigo(string? tipoDocumento)
    {
        var t = (tipoDocumento ?? "FAC").Trim().ToUpperInvariant();
        return t switch
        {
            "NC" or "02" => TfhkaTiposDocumento.NotaCredito,
            "ND" or "03" => TfhkaTiposDocumento.NotaDebito,
            "NE" or "04" => TfhkaTiposDocumento.NotaEntregaGuia,
            "RET_IVA" or "05" => TfhkaTiposDocumento.ComprobanteRetencionIva,
            "RET_ISLR" or "06" => TfhkaTiposDocumento.ComprobanteRetencionIslr,
            "ARCV" or "07" => TfhkaTiposDocumento.ComprobanteArcv,
            _ => TfhkaTiposDocumento.Factura
        };
    }

    public static TfhkaDocumentoEnvelope ConstruirEnvelope(
        Venta venta,
        ConfiguracionImprentaDigital config,
        IReadOnlyDictionary<int, string?>? codigoUnecePorProductoUnidad = null,
        IReadOnlyDictionary<int, Medico>? medicosPorId = null)
    {
        ArgumentNullException.ThrowIfNull(venta);
        ArgumentNullException.ThrowIfNull(config);

        var cliente = venta.Cliente
            ?? throw new InvalidOperationException("No se encontró el cliente fiscal de la venta para mapear Comprador TFHKA.");

        if (IdentificacionFiscalHelper.EsClienteEventual(cliente.Rif, cliente.Nombre))
            throw new InvalidOperationException("No se permite emitir documento digital TFHKA a 'CLIENTE EVENTUAL'.");

        if (string.IsNullOrWhiteSpace(cliente.Rif))
            throw new InvalidOperationException("El cliente no posee RIF / Cédula válido para TFHKA.");

        if (string.IsNullOrWhiteSpace(cliente.Direccion))
            throw new InvalidOperationException("La dirección del comprador es obligatoria para TFHKA.");

        var detalles = (venta.Detalles ?? Array.Empty<VentaDetalle>()).ToList();
        if (detalles.Count == 0)
            throw new InvalidOperationException("El documento no contiene renglones para emitir digitalmente.");

        var monedaFiscal = string.IsNullOrWhiteSpace(config.CodigoMonedaFiscal)
            ? "VES"
            : config.CodigoMonedaFiscal.Trim();

        var tipoDocCodigo = MapearTipoDocumentoCodigo(venta.TipoDocumento);
        var esNota = tipoDocCodigo is "02" or "03";

        // Conversión fecha/hora en Venezuela (si la venta proviene de UTC por algún motivo, FechaVenezuelaHelper sirve para fechas operativas; FechaVenta se guarda naive VET)
        var fechaVen = venta.FechaVenta == default ? FechaVenezuelaHelper.AhoraVenezuela() : venta.FechaVenta;
        var fechaEmisionStr = fechaVen.ToString("dd/MM/yyyy", Inv);
        var horaEmisionStr = fechaVen.ToString("hh:mm:ss tt", Inv).ToLowerInvariant(); // exacto 11 chars: "09:45:12 am"

        // --- Evaluación de Terceros Clínicos (Art. 10 LIVA) ---
        var detallesTerceros = detalles.Where(d => d.EsCuentaDeTerceros).ToList();
        var tienePropios = detalles.Any(d => !d.EsCuentaDeTerceros);
        var medicosDistintosIds = detallesTerceros
            .Where(d => d.MedicoId.HasValue && d.MedicoId.Value > 0)
            .Select(d => d.MedicoId!.Value)
            .Distinct()
            .ToList();

        var cienPorCientoUnSoloTercero = detallesTerceros.Count == detalles.Count && medicosDistintosIds.Count == 1;
        var esMixtaConTerceros = detallesTerceros.Count > 0 && !cienPorCientoUnSoloTercero;
        var modoTerceros = string.IsNullOrWhiteSpace(config.ModoTercerosDigital)
            ? "UNIFICADA_INFO_ADICIONAL"
            : config.ModoTercerosDigital.Trim().ToUpperInvariant();

        if (esMixtaConTerceros && modoTerceros == "SEPARAR_POR_TERCERO")
        {
            throw new InvalidOperationException(
                "La configuración de Imprenta Digital tiene activo 'SEPARAR_POR_TERCERO'; esta factura mezcla ingresos propios o varios médicos y debe separarse por beneficiario antes de timbrar.");
        }

        TfhkaTercero? terceroCab = null;
        if (cienPorCientoUnSoloTercero)
        {
            var medId = medicosDistintosIds[0];
            Medico? med = null;
            medicosPorId?.TryGetValue(medId, out med);
            var detRef = detallesTerceros[0];
            var medRif = med?.Rif ?? detRef.MedicoRif;
            var medNom = med?.NombreCompleto ?? detRef.MedicoNombre;
            if (!string.IsNullOrWhiteSpace(medRif) && !string.IsNullOrWhiteSpace(medNom))
            {
                var (tIdMed, numIdMed) = CatalogoTfhkaHelper.FormatearIdCompradorTfhka(
                    medRif, "RIF", config.FormatoIdComprador);
                terceroCab = new TfhkaTercero
                {
                    TipoIdentificacion = tIdMed,
                    NumeroIdentificacion = numIdMed,
                    RazonSocial = Truncar(medNom, 100),
                    Direccion = "VENEZUELA",
                    Pais = "VE",
                    Correo = null,
                    Telefono = null
                };
            }
        }

        // TipoTransaccion TFHKA:
        // "99" cuando el 100% del documento es por cuenta de un tercero;
        // "98" para ND por ajuste IGTF; "02" para NC/ND; "01" estándar.
        var esAjusteIgtf = tipoDocCodigo == TfhkaTiposDocumento.NotaDebito
            && string.Equals(venta.TipoAjuste?.Trim(), "AJUSTE_IGTF", StringComparison.OrdinalIgnoreCase);
        var tipoTransaccion = esAjusteIgtf
            ? "98"
            : (esNota
                ? "02"
                : (cienPorCientoUnSoloTercero && terceroCab != null ? "99" : "01"));

        var transaccionId = !string.IsNullOrWhiteSpace(venta.TransaccionIdDigital)
            ? venta.TransaccionIdDigital.Trim()
            : $"EMP{venta.EmpresaId}-VTA{venta.VentaId}";

        var identificacion = new TfhkaIdentificacionDocumento
        {
            TipoDocumento = tipoDocCodigo,
            NumeroDocumento = Truncar(venta.NumeroFactura, 20),
            TipoTransaccion = tipoTransaccion,
            FechaEmision = fechaEmisionStr,
            HoraEmision = horaEmisionStr,
            FechaVencimiento = venta.FechaVencimiento.HasValue
                ? venta.FechaVencimiento.Value.ToString("dd/MM/yyyy", Inv)
                : null,
            Serie = Truncar(venta.Serie ?? config.Serie ?? string.Empty, 20),
            Sucursal = !string.IsNullOrWhiteSpace(config.Sucursal) ? Truncar(config.Sucursal, 6) : null,
            Moneda = monedaFiscal,
            TipoDeVenta = string.IsNullOrWhiteSpace(config.TipoDeVentaDefecto) ? "Interna" : config.TipoDeVentaDefecto.Trim(),
            TransaccionId = transaccionId
        };

        if (esNota)
        {
            var origen = venta.FacturaOrigen;
            identificacion.SerieFacturaAfectada = Truncar(origen?.Serie ?? config.Serie ?? string.Empty, 20);
            identificacion.NumeroFacturaAfectada = Truncar(origen?.NumeroFactura ?? venta.FacturaOrigenNumero ?? string.Empty, 20);
            identificacion.FechaFacturaAfectada = origen != null
                ? origen.FechaVenta.ToString("dd/MM/yyyy", Inv)
                : fechaEmisionStr;
            identificacion.MontoFacturaAfectada = origen != null
                ? Fmt2(Math.Abs(origen.TotalMonedaExt))
                : Fmt2(Math.Abs(venta.TotalMonedaExt));
            identificacion.ComentarioFacturaAfectada = Truncar(
                string.IsNullOrWhiteSpace(venta.MotivoAjuste) ? "Ajuste fiscal" : venta.MotivoAjuste,
                255);
        }

        // --- Comprador ---
        var (tIdComp, numIdComp) = CatalogoTfhkaHelper.FormatearIdCompradorTfhka(
            cliente.Rif, cliente.TipoIdentificacion, config.FormatoIdComprador);
        var tieneCorreo = !string.IsNullOrWhiteSpace(cliente.Email);
        var comprador = new TfhkaComprador
        {
            TipoIdentificacion = tIdComp,
            NumeroIdentificacion = numIdComp,
            RazonSocial = Truncar(cliente.Nombre, 100),
            Direccion = Truncar(cliente.Direccion, 255),
            Pais = string.IsNullOrWhiteSpace(cliente.Pais) ? "VE" : Truncar(cliente.Pais, 2).ToUpperInvariant(),
            Telefono = !string.IsNullOrWhiteSpace(cliente.Telefono) ? [cliente.Telefono.Trim()] : null,
            Correo = tieneCorreo ? [cliente.Email!.Trim()] : null,
            Notificar = (config.NotificarCorreoAuto && tieneCorreo) ? "Si" : "No"
        };

        // --- DetallesItems (siempre en Bolívares) ---
        var itemsTfhka = new List<TfhkaDetalleItem>(detalles.Count);
        int idxLinea = 1;
        foreach (var d in detalles)
        {
            var esServicio = d.EsCuentaDeTerceros || !string.Equals(d.NaturalezaItem, "PRODUCTO", StringComparison.OrdinalIgnoreCase);
            string? codUneceBd = null;
            if (d.IdProductoUnidad.HasValue && codigoUnecePorProductoUnidad != null)
                codigoUnecePorProductoUnidad.TryGetValue(d.IdProductoUnidad.Value, out codUneceBd);
            if (string.IsNullOrWhiteSpace(codUneceBd))
                codUneceBd = d.ProductoUnidad?.UnidadMedida?.CodigoUnece;

            var codImp = CatalogoTfhkaHelper.MapearCodigoImpuestoIva(d.TasaIVA);
            var desc = Truncar(!string.IsNullOrWhiteSpace(d.DescripcionSnapshot)
                ? d.DescripcionSnapshot
                : (!string.IsNullOrWhiteSpace(d.DescripcionFiscal) ? d.DescripcionFiscal : (d.CodigoProd ?? "Ítem")), 500);

            List<string>? infoItem = null;
            if (esMixtaConTerceros && d.EsCuentaDeTerceros)
            {
                var medNom = d.MedicoNombre ?? "MÉDICO";
                var medRif = d.MedicoRif ?? "S/RIF";
                infoItem = [$"Cuenta de Terceros Art. 10 LIVA: {medNom} ({medRif})"];
            }

            itemsTfhka.Add(new TfhkaDetalleItem
            {
                NumeroLinea = idxLinea.ToString(Inv),
                CodigoPLU = !string.IsNullOrWhiteSpace(d.CodigoProd) ? Truncar(d.CodigoProd, 50) : null,
                IndicadorBienoServicio = esServicio ? "2" : "1",
                Descripcion = desc,
                Cantidad = Fmt2(Math.Abs(d.Cantidad)),
                UnidadMedida = CatalogoTfhkaHelper.ResolverCodigoUnece(codUneceBd, d.NombreUnidad, esServicio),
                PrecioUnitario = Fmt2(Math.Abs(d.PrecioUnitarioMonedaExt)),
                PrecioItem = Fmt2(Math.Abs(d.SubtotalLineaMonedaExt)),
                CodigoImpuesto = codImp,
                TasaIVA = Fmt2(d.TasaIVA),
                ValorIVA = Fmt2(Math.Abs(d.IvaLineaMonedaExt)),
                ValorTotalItem = Fmt2(Math.Abs(d.TotalLineaMonedaExt)),
                InfoAdicionalItem = infoItem
            });
            idxLinea++;
        }

        // --- ImpuestosSubtotal (Bs. y USD) ---
        var impuestosBs = detalles
            .GroupBy(d => new
            {
                Codigo = CatalogoTfhkaHelper.MapearCodigoImpuestoIva(d.TasaIVA),
                Alicuota = Math.Round(d.TasaIVA, 2)
            })
            .OrderBy(g => g.Key.Alicuota)
            .Select(g => new TfhkaImpuestoSubtotal
            {
                CodigoTotalImp = g.Key.Codigo,
                AlicuotaImp = Fmt2(g.Key.Alicuota),
                BaseImponibleImp = Fmt2(Math.Abs(g.Sum(x => x.SubtotalLineaMonedaExt))),
                ValorTotalImp = Fmt2(Math.Abs(g.Sum(x => x.IvaLineaMonedaExt)))
            })
            .ToList();

        var impuestosUsd = detalles
            .GroupBy(d => new
            {
                Codigo = CatalogoTfhkaHelper.MapearCodigoImpuestoIva(d.TasaIVA),
                Alicuota = Math.Round(d.TasaIVA, 2)
            })
            .OrderBy(g => g.Key.Alicuota)
            .Select(g =>
            {
                var baseUsd = Math.Abs(g.Sum(x => x.SubtotalLineaMonedaBase));
                var totUsd = Math.Abs(g.Sum(x => x.TotalLineaMonedaBase));
                var ivaUsd = Math.Max(0m, Math.Round(totUsd - baseUsd, 2, MidpointRounding.AwayFromZero));
                return new TfhkaImpuestoSubtotal
                {
                    CodigoTotalImp = g.Key.Codigo,
                    AlicuotaImp = Fmt2(g.Key.Alicuota),
                    BaseImponibleImp = Fmt2(baseUsd),
                    ValorTotalImp = Fmt2(ivaUsd)
                };
            })
            .ToList();

        var gravadoBs = Math.Abs(detalles.Where(d => d.TasaIVA > 0m).Sum(d => d.SubtotalLineaMonedaExt));
        var exentoBs = Math.Abs(detalles.Where(d => d.TasaIVA <= 0m).Sum(d => d.SubtotalLineaMonedaExt));
        var subtotalBs = Math.Round(venta.SubtotalMonedaExt > 0m ? venta.SubtotalMonedaExt : (gravadoBs + exentoBs), 2, MidpointRounding.AwayFromZero);
        var totalIvaBs = Math.Round(Math.Abs(venta.IvaMonedaExt), 2, MidpointRounding.AwayFromZero);
        var totalConIvaBs = Math.Round(venta.TotalMonedaExt > 0m ? venta.TotalMonedaExt : (subtotalBs + totalIvaBs), 2, MidpointRounding.AwayFromZero);

        var tasaCam = venta.TasaDeCambio > 0m ? venta.TasaDeCambio : 1m;
        var gravadoUsd = venta.EsDiferencialCambiario ? 0m : Math.Abs(detalles.Where(d => d.TasaIVA > 0m).Sum(d => d.SubtotalLineaMonedaBase));
        var exentoUsd = venta.EsDiferencialCambiario ? 0m : Math.Abs(detalles.Where(d => d.TasaIVA <= 0m).Sum(d => d.SubtotalLineaMonedaBase));
        var subtotalUsd = venta.EsDiferencialCambiario ? 0m : Math.Abs(venta.SubtotalMonedaBase);
        var totalIvaUsd = venta.EsDiferencialCambiario ? 0m : Math.Abs(venta.IvaMonedaBase);
        var totalUsd = venta.EsDiferencialCambiario ? 0m : Math.Abs(venta.TotalMonedaBase);

        var aplicaIgtf = venta.AplicaIgtf && venta.MontoIgtfMonedaExt > 0m;
        var pctIgtf = venta.PorcentajeIgtf > 0m ? venta.PorcentajeIgtf : IgtfHelper.AlicuotaIgtf;
        var baseIgtfBs = aplicaIgtf ? Math.Round(Math.Abs(venta.BaseIgtfMonedaExt), 2, MidpointRounding.AwayFromZero) : 0m;
        var montoIgtfBs = aplicaIgtf ? Math.Round(Math.Abs(venta.MontoIgtfMonedaExt), 2, MidpointRounding.AwayFromZero) : 0m;
        var baseIgtfUsd = aplicaIgtf ? Math.Round(Math.Abs(venta.BaseIgtfMonedaBase), 2, MidpointRounding.AwayFromZero) : 0m;
        var montoIgtfUsd = aplicaIgtf ? Math.Round(Math.Abs(venta.MontoIgtfMonedaBase), 2, MidpointRounding.AwayFromZero) : 0m;

        var totalAPagarBs = Math.Round(totalConIvaBs + montoIgtfBs, 2, MidpointRounding.AwayFromZero);
        var totalAPagarUsd = Math.Round(totalUsd + montoIgtfUsd, 2, MidpointRounding.AwayFromZero);

        if (aplicaIgtf)
        {
            impuestosBs.Add(new TfhkaImpuestoSubtotal
            {
                CodigoTotalImp = "IGTF",
                AlicuotaImp = Fmt2(pctIgtf),
                BaseImponibleImp = Fmt2(baseIgtfBs),
                ValorTotalImp = Fmt2(montoIgtfBs)
            });
            impuestosUsd.Add(new TfhkaImpuestoSubtotal
            {
                CodigoTotalImp = "IGTF",
                AlicuotaImp = Fmt2(pctIgtf),
                BaseImponibleImp = Fmt2(baseIgtfUsd),
                ValorTotalImp = Fmt2(montoIgtfUsd)
            });
        }

        // --- FormasPago (Catálogo 11 TFHKA + tolerancia 1016 ±10.00 Bs / ±1.00 divisa) ---
        var formasPago = ConstruirFormasPago(venta, totalAPagarBs, fechaEmisionStr, monedaFiscal, tipoTransaccion, montoIgtfUsd, montoIgtfBs);

        // InfoAdicional del documento (terceros Art. 10 LIVA y/o nota legal IGTF)
        List<TfhkaCampoAdicional>? infoAdicionalDoc = null;
        if (esMixtaConTerceros || aplicaIgtf)
        {
            infoAdicionalDoc = [];
            if (aplicaIgtf)
            {
                infoAdicionalDoc.Add(new TfhkaCampoAdicional
                {
                    Campo = "Informativo",
                    Valor = IgtfHelper.LeyendaLegalIgtf
                });
            }
            if (esMixtaConTerceros)
            {
                var gruposMed = detallesTerceros
                    .GroupBy(d => new { d.MedicoId, Nombre = d.MedicoNombre ?? "MÉDICO", Rif = d.MedicoRif ?? "S/RIF" })
                    .ToList();
                int nMed = 1;
                foreach (var gm in gruposMed)
                {
                    var montoMedBs = Math.Round(gm.Sum(x => x.TotalLineaMonedaExt), 2);
                    infoAdicionalDoc.Add(new TfhkaCampoAdicional
                    {
                        Campo = $"Tercero Art.10 LIVA #{nMed}",
                        Valor = Truncar($"{gm.Key.Nombre} (RIF {gm.Key.Rif}): {Fmt2(montoMedBs)} Bs.", 150)
                    });
                    nMed++;
                }
                if (tienePropios)
                {
                    var propBs = Math.Round(detalles.Where(d => !d.EsCuentaDeTerceros).Sum(x => x.TotalLineaMonedaExt), 2);
                    infoAdicionalDoc.Add(new TfhkaCampoAdicional
                    {
                        Campo = "Ingresos Propios Clínica",
                        Valor = $"{Fmt2(propBs)} Bs."
                    });
                }
            }
        }

        return new TfhkaDocumentoEnvelope
        {
            DocumentoElectronico = new TfhkaDocumentoElectronico
            {
                Encabezado = new TfhkaEncabezado
                {
                    IdentificacionDocumento = identificacion,
                    Comprador = comprador,
                    Tercero = terceroCab,
                    Totales = new TfhkaTotales
                    {
                        NroItems = itemsTfhka.Count.ToString(Inv),
                        MontoGravadoTotal = Fmt2(gravadoBs),
                        MontoExentoTotal = Fmt2(exentoBs),
                        Subtotal = Fmt2(subtotalBs),
                        TotalIVA = Fmt2(totalIvaBs),
                        MontoTotalConIVA = Fmt2(totalConIvaBs),
                        TotalAPagar = Fmt2(totalAPagarBs),
                        MontoEnLetras = MontoEnLetrasHelper.ConvertirBolivares(totalAPagarBs),
                        ImpuestosSubtotal = impuestosBs,
                        FormasPago = formasPago
                    },
                    TotalesOtraMoneda = new TfhkaTotalesOtraMoneda
                    {
                        Moneda = "USD",
                        TipoCambio = Fmt4(tasaCam),
                        MontoGravadoTotal = Fmt2(gravadoUsd),
                        MontoExentoTotal = Fmt2(exentoUsd),
                        Subtotal = Fmt2(subtotalUsd),
                        TotalIVA = Fmt2(totalIvaUsd),
                        MontoTotalConIVA = Fmt2(totalUsd),
                        TotalAPagar = Fmt2(totalAPagarUsd),
                        ImpuestosSubtotal = impuestosUsd
                    }
                },
                DetallesItems = itemsTfhka,
                InfoAdicional = infoAdicionalDoc
            }
        };
    }

    private static List<TfhkaFormaPago> ConstruirFormasPago(
        Venta venta,
        decimal totalAPagarBs,
        string fechaStr,
        string monedaFiscal,
        string tipoTransaccion,
        decimal montoIgtfUsd,
        decimal montoIgtfBs)
    {
        var formas = new List<TfhkaFormaPago>();
        decimal acumuladoBs = 0m;
        var tasaVenta = venta.TasaDeCambio > 0m ? venta.TasaDeCambio : 1m;
        var esAjusteIgtf = tipoTransaccion == "98";

        foreach (var p in venta.Pagos ?? Array.Empty<VentaPago>())
        {
            var cod = CatalogoTfhkaHelper.MapearFormaPagoCatalogo11(p.MetodoPago);
            var esUsd = cod is "09" or "11";
            var montoOrig = esUsd ? Math.Abs(p.MontoMonedaBase) : Math.Abs(p.MontoMonedaExt);
            if (montoOrig <= 0m) continue;

            var tasaPago = esUsd
                ? (p.TasaDeCambio > 1.0001m ? p.TasaDeCambio : tasaVenta)
                : 1m;
            var eqBs = esUsd
                ? (p.MontoMonedaExt > 0m ? Math.Abs(p.MontoMonedaExt) : Math.Round(montoOrig * tasaPago, 2, MidpointRounding.AwayFromZero))
                : montoOrig;
            acumuladoBs = Math.Round(acumuladoBs + eqBs, 2, MidpointRounding.AwayFromZero);

            formas.Add(new TfhkaFormaPago
            {
                Forma = cod,
                Fecha = fechaStr,
                Moneda = esUsd ? "USD" : monedaFiscal,
                TipoCambio = esUsd ? Fmt4(tasaPago) : null,
                Monto = Fmt2(montoOrig),
                TotalIGTF = esAjusteIgtf && esUsd && montoIgtfUsd > 0m ? Fmt2(montoIgtfUsd) : null,
                TotalIGTF_VES = esAjusteIgtf && montoIgtfBs > 0m ? Fmt2(montoIgtfBs) : null
            });
        }

        // Restante financiado (Crédito, Cashea, Anticipo o NC/ND): registrar bajo código "99" para respetar tolerancia 1016 (±10 Bs / ±1 USD)
        var restanteBs = Math.Round(totalAPagarBs - acumuladoBs, 2, MidpointRounding.AwayFromZero);
        if (formas.Count == 0 || restanteBs > 0.01m)
        {
            var montoOtros = Math.Max(0m, restanteBs);
            if (montoOtros > 0m || formas.Count == 0)
            {
                formas.Add(new TfhkaFormaPago
                {
                    Forma = "99",
                    Fecha = fechaStr,
                    Moneda = monedaFiscal,
                    TipoCambio = null,
                    Monto = Fmt2(montoOtros > 0m ? montoOtros : totalAPagarBs),
                    TotalIGTF = esAjusteIgtf && montoIgtfUsd > 0m ? Fmt2(montoIgtfUsd) : null,
                    TotalIGTF_VES = esAjusteIgtf && montoIgtfBs > 0m ? Fmt2(montoIgtfBs) : null
                });
                acumuladoBs = Math.Round(acumuladoBs + (montoOtros > 0m ? montoOtros : totalAPagarBs), 2);
            }
        }

        // Verificación preventiva de tolerancia TFHKA 1016 (±10.00 Bs general / ±1.00 divisa)
        var diffBs = Math.Abs(totalAPagarBs - acumuladoBs);
        if (diffBs > 10.00m)
        {
            throw new InvalidOperationException(
                $"Las formas de pago suman {Fmt2(acumuladoBs)} Bs. y difieren del total {Fmt2(totalAPagarBs)} Bs. en más de 10.00 Bs. (validación TFHKA 1016).");
        }

        return formas;
    }
}
