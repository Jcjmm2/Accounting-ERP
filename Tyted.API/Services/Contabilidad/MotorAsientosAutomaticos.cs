using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Tyted.API.Data;
using Tyted.API.Helpers;
using Tyted.API.Models;

namespace Tyted.API.Services;

/// <summary>
/// Mapping de cuentas VEN-NIF para la integración administrativo-contable
/// (generación automática de asientos de ventas y compras, plan BE-F4).
/// Se configura en appsettings.json → sección "Contabilidad:Mapping";
/// los valores por defecto corresponden al plan base del sistema.
/// </summary>
public class MappingContable
{
    public string Caja { get; set; } = "1.1.1.1.01";
    public string CuentasPorCobrar { get; set; } = "1.1.3.01";
    public string IvaDebitoFiscal { get; set; } = "1.1.5.01";
    public string IvaCreditoFiscal { get; set; } = "1.1.5.02";
    public string IngresosVentas { get; set; } = "4.1.1";
    public string Compras { get; set; } = "5.1.1";
    public string Gastos { get; set; } = "5.1.2";
    /// <summary>Activo Inventario para compras de insumo (no servicio): Debe Inventario en el asiento.</summary>
    public string Inventario { get; set; } = "1.1.2.01";
    public string Proveedores { get; set; } = "2.1.1.01";
    /// <summary>Pasivo "ISLR retenido por pagar": cuenta por defecto que se asigna
    /// a los conceptos ISLR al sembrar el catálogo del Decreto 1.808.</summary>
    public string IslrRetenidoPorPagar { get; set; } = "2.1.1.02";
    /// <summary>Pasivo "IVA Retenido por Entregar (SENIAT)": cuenta por defecto
    /// de la retención de IVA (clave SISTEMA IVA_RETENCION).</summary>
    public string IvaRetenidoPorEntregar { get; set; } = "2.1.5.01";
    /// <summary>Activo "IVA Retenido por Clientes / Anticipo IVA Retenido" (1.1.x):
    /// crédito fiscal a favor de la empresa por comprobantes de retención IVA recibidos
    /// (clave SISTEMA IVA_RETENIDO_CLIENTES).</summary>
    public string IvaRetenidoClientes { get; set; } = "1.1.5.03";
    /// <summary>Pasivo "Honorarios Médicos por Pagar" (2.1.x.xx): cuenta por
    /// defecto de los honorarios por cuenta de terceros (Esquema A, Art. 10
    /// LIVA / Art. 4 Reglamento). Cada médico puede sobrescribirla con su
    /// CuentaContablePasivo.</summary>
    public string HonorariosMedicosPorPagar { get; set; } = "2.1.1.1.08";
    /// <summary>Pasivo "Anticipos de Pacientes / Clientes" (2.1.x): recibe depósitos previos a facturar.</summary>
    public string AnticiposPacientes { get; set; } = "2.1.4.01";
    /// <summary>Activo "Anticipo ISLR Retenido POS por Compensar" (1.1.x): retención descontada en lotes de punto de venta.</summary>
    public string RetencionIslrPos { get; set; } = "1.1.4.02";
    /// <summary>Gasto "Comisiones Bancarias" (5.x): comisiones cobradas al liquidar lotes POS o transferencias.</summary>
    public string ComisionesBancarias { get; set; } = "5.1.2";
    public string DevolucionesDescuentosVentas { get; set; } = "4.1.9.01";
    public string DevolucionContadoCaja { get; set; } = "1.1.1.1.01";
    public string ReembolsosPorPagar { get; set; } = "2.1.4.02";
    public string IgtfPorPagar { get; set; } = "2.1.5.02";
    public string DiferencialCambiarioGanancia { get; set; } = "4.2.1.01";
    public string DiferencialCambiarioPerdida { get; set; } = "5.2.1.01";
}

/// <summary>Respuesta del motor de asientos automáticos.</summary>
public class MotorAsientosResponse
{
    public bool Generada { get; set; }
    public int AsientoId { get; set; }
    public string NumeroComprobante { get; set; } = string.Empty;
    public decimal TotalDebe { get; set; }
    public decimal TotalHaber { get; set; }
    public string Mensaje { get; set; } = string.Empty;
    /// <summary>Aviso no bloqueante (p. ej. cuentas faltantes en el plan).</summary>
    public string? Advertencia { get; set; }
}

/// <summary>
/// Motor de asientos automáticos: convierte ventas y compras registradas en
/// comprobantes de diario (partida doble) contra el plan de cuentas de la
/// empresa, reutilizando AsientoContableService (valida periodo abierto,
/// rango de fechas, comprobante consecutivo y auditoría).
/// El periodo se busca por la FECHA de la operación (debe existir un periodo
/// ABIERTO que la contenga). Si el plan no tiene las cuentas del mapping se
/// responde con ADVERTENCIA (Generada=false) sin romper el registro. La
/// idempotencia la da AsientoContableId: nunca se duplica el comprobante.
/// </summary>
public class MotorAsientosAutomaticos
{
    private readonly TytedContext _context;
    private readonly AsientoContableService _asientos;
    private readonly MappingContable _mapping;

    public MotorAsientosAutomaticos(TytedContext context, AsientoContableService asientos, MappingContable mapping)
    {
        _context = context;
        _asientos = asientos;
        _mapping = mapping;
    }

    /// <summary>
    /// Comprobante de la VENTA (criterio BE-TAX-401): Debe Caja (contado) o
    /// Cuentas por Cobrar (crédito) por el TOTAL; Haber Ingresos por Ventas
    /// (base) + IVA Débito Fiscal. Partida doble garantizada.
    /// </summary>
    public async Task<MotorAsientosResponse> GenerarAsientoVentaAsync(Venta venta, int usuarioId = 1)
    {
        if (venta.AsientoContableId.HasValue)
            return new MotorAsientosResponse
            {
                Generada = false,
                AsientoId = venta.AsientoContableId.Value,
                Mensaje = "La venta ya tiene comprobante contable.",
                Advertencia = $"Ya contabilizada (asiento {venta.AsientoContableId.Value}): no se duplica el comprobante."
            };

        if (venta.IsAnulada)
            return new MotorAsientosResponse
            {
                Generada = false,
                Mensaje = "Venta anulada.",
                Advertencia = "Las ventas anuladas no se contabilizan."
            };

        var detalles = venta.Detalles != null && venta.Detalles.Any()
            ? venta.Detalles.ToList()
            : await _context.VentasDetalle.Where(d => d.VentaId == venta.VentaId).ToListAsync();

        // MONEDA DEL COMPROBANTE: BOLÍVARES (moneda legal del libro contable).
        // Se leen los *MonedaExt congelados del documento; el fallback cubre
        // documentos legados sin dualidad fiscal (MonedaBase × tasa).
        var tasaVenta = venta.TasaDeCambio > 0 ? venta.TasaDeCambio : 1m;
        var subtotalExt = venta.SubtotalMonedaExt != 0m
            ? venta.SubtotalMonedaExt
            : detalles.Sum(d => d.SubtotalLineaMonedaExt);
        var subtotal = MontoBs(subtotalExt, venta.SubtotalMonedaBase != 0m
            ? venta.SubtotalMonedaBase
            : detalles.Sum(d => d.SubtotalLineaMonedaBase), tasaVenta);
        var iva = MontoBs(venta.IvaMonedaExt, venta.IvaMonedaBase, tasaVenta);
        var montoIgtf = (venta.AplicaIgtf && venta.MontoIgtfMonedaExt > 0m && subtotal + iva >= 0m)
            ? Math.Round(venta.MontoIgtfMonedaExt, 2, MidpointRounding.AwayFromZero)
            : 0m;
        var total = Math.Round(subtotal + iva + montoIgtf, 2, MidpointRounding.AwayFromZero);

        if (Math.Abs(total) <= 0.005m)
            return new MotorAsientosResponse
            {
                Generada = false,
                Mensaje = "Sin montos que contabilizar.",
                Advertencia = "La venta no tiene montos."
            };

        // Nota de crédito / anulación (monto negativo): se invierten los lados
        // del asiento para conservar la partida doble con montos positivos.
        var esNotaCredito = total < 0m;
        var esNoFiscal = !venta.EsDocumentoFiscal
            || string.Equals(venta.FormatoEmision, "TICKET_NO_FISCAL", StringComparison.OrdinalIgnoreCase)
            || string.Equals(venta.EstadoFiscal, "NO_FISCAL", StringComparison.OrdinalIgnoreCase);

        if (esNoFiscal)
            montoIgtf = 0m;

        var montoTotal = Math.Abs(total);
        // En TICKET_NO_FISCAL nunca acreditamos IVA_DEBITO_FISCAL SENIAT: todo el total cobrado
        // se registra contra la cuenta de ingresos/control interno manteniendo partida doble exacta.
        var montoIva = esNoFiscal ? 0m : Math.Abs(iva);
        var montoBase = esNoFiscal ? montoTotal : Math.Abs(subtotal);
        if (esNotaCredito) montoIgtf = 0m;

        var codigoIngresos = await ResolverCodigoCuentaAsync(venta.EmpresaId, "INGRESOS_VENTAS", _mapping.IngresosVentas);
        var faltantes = new List<string>();

        var esCasheaSinInicial = venta.EsVentaCashea
            && !esNotaCredito
            && venta.MontoInicialCasheaUSD <= 0.005m
            && venta.MontoInicialPagadoUSD <= 0.005m
            && venta.TotalAplicadoAnticiposUSD <= 0.005m;

        // Debe: Caja (contado) o CxC (crédito). En Cashea sin inicial (0%) no se requiere
        // ni se debita ninguna cuenta de Caja/Banco.
        CuentaContable? cuentaDebe = null;
        if (!esCasheaSinInicial)
        {
            if (!venta.EsCredito && venta.CuentaCajaId.HasValue)
            {
                cuentaDebe = await _context.CuentasContables
                    .AsNoTracking()
                    .FirstOrDefaultAsync(c => c.Id == venta.CuentaCajaId.Value && c.EmpresaId == venta.EmpresaId);
                if (cuentaDebe == null || !cuentaDebe.Activa || !cuentaDebe.EsMovimiento)
                {
                    if (cuentaDebe != null)
                        faltantes.Add(cuentaDebe.CodigoCuenta + " - no es una cuenta de movimiento");
                    cuentaDebe = await BuscarCuentaActivaAsync(venta.EmpresaId,
                        await ResolverCodigoCuentaAsync(venta.EmpresaId, "CAJA_PRINCIPAL", _mapping.Caja), faltantes);
                }
            }
            else
            {
                var codigoDebe = venta.EsCredito
                    ? await ResolverCodigoCuentaAsync(venta.EmpresaId, "CXC_CLIENTES", _mapping.CuentasPorCobrar)
                    : await ResolverCodigoCuentaAsync(venta.EmpresaId, "CAJA_PRINCIPAL", _mapping.Caja);
                cuentaDebe = await BuscarCuentaActivaAsync(venta.EmpresaId, codigoDebe, faltantes);
            }
        }
        CuentaContable? cuentaCxcCashea = null;
        if (venta.EsVentaCashea && !esNotaCredito)
        {
            var cfgCashea = await _context.CasheaConfigsEmpresa
                .AsNoTracking()
                .FirstOrDefaultAsync(c => c.EmpresaId == venta.EmpresaId && c.Activa);
            var codigoCashea = cfgCashea?.CuentaCxcCasheaCodigo ?? "1.1.3.02";
            cuentaCxcCashea = await _context.CuentasContables
                .AsNoTracking()
                .FirstOrDefaultAsync(c => c.EmpresaId == venta.EmpresaId && c.CodigoCuenta == codigoCashea && c.Activa && c.EsMovimiento);
            cuentaCxcCashea ??= await BuscarCuentaActivaAsync(venta.EmpresaId,
                await ResolverCodigoCuentaAsync(venta.EmpresaId, "CXC_CLIENTES", _mapping.CuentasPorCobrar), faltantes);
        }

        CuentaContable? cuentaAnticipos = null;
        if ((venta.TotalAplicadoAnticiposVES > 0m || venta.TotalAplicadoAnticiposUSD > 0m) && !esNotaCredito)
        {
            cuentaAnticipos = await BuscarCuentaActivaAsync(venta.EmpresaId,
                await ResolverCodigoCuentaAsync(venta.EmpresaId, "ANTICIPOS_PACIENTES", _mapping.AnticiposPacientes), faltantes);
        }

        CuentaContable? cuentaCxcMixta = null;
        if (venta.EsVentaMixta && !venta.EsVentaCashea && !venta.EsCredito && !esNotaCredito)
        {
            cuentaCxcMixta = await BuscarCuentaActivaAsync(venta.EmpresaId,
                await ResolverCodigoCuentaAsync(venta.EmpresaId, "CXC_CLIENTES", _mapping.CuentasPorCobrar), faltantes);
        }

        var cuentaIngresos = await BuscarCuentaActivaAsync(venta.EmpresaId, codigoIngresos, faltantes);
        var cuentaIva = montoIva > 0m
            ? await BuscarCuentaActivaAsync(venta.EmpresaId,
                await ResolverCodigoCuentaAsync(venta.EmpresaId, "IVA_DEBITO", _mapping.IvaDebitoFiscal), faltantes)
            : null;
        var cuentaIgtf = montoIgtf > 0m
            ? await BuscarCuentaActivaAsync(venta.EmpresaId,
                await ResolverCodigoCuentaAsync(venta.EmpresaId, "IGTF_POR_PAGAR", _mapping.IgtfPorPagar), faltantes)
            : null;
        var deltaDifComp = (!esNotaCredito && Math.Abs(venta.DiferencialCambiarioCompensacionBs) >= 0.01m)
            ? Math.Round(venta.DiferencialCambiarioCompensacionBs, 2, MidpointRounding.AwayFromZero)
            : 0m;
        CuentaContable? cuentaDifComp = null;
        if (deltaDifComp > 0m)
        {
            cuentaDifComp = await BuscarCuentaActivaAsync(venta.EmpresaId,
                await ResolverCodigoCuentaAsync(venta.EmpresaId, "DIFERENCIAL_CAMBIARIO_PERDIDA", _mapping.DiferencialCambiarioPerdida), faltantes);
        }
        else if (deltaDifComp < 0m)
        {
            cuentaDifComp = await BuscarCuentaActivaAsync(venta.EmpresaId,
                await ResolverCodigoCuentaAsync(venta.EmpresaId, "DIFERENCIAL_CAMBIARIO_GANANCIA", _mapping.DiferencialCambiarioGanancia), faltantes);
        }

        // --- LÍNEAS POR CONCEPTO DE INGRESO (módulo fiscal, sin inventario) ---
        // Cuando la venta trae líneas con ConceptoOperacionalId, el Haber de
        // ingresos se divide por la CuentaContable de cada concepto (catálogo
        // por empresa); las líneas sin concepto (POS/producto) conservan la
        // cuenta global de ingresos del mapping.
        var cuentasIngresoResueltas = new List<(CuentaContable Cuenta, decimal Monto)>();
        var idsConceptos = venta.Detalles
            .Where(d => d.ConceptoOperacionalId.HasValue)
            .Select(d => d.ConceptoOperacionalId.Value)
            .Distinct()
            .ToList();
        if (idsConceptos.Count > 0 || venta.Detalles.Any(d => d.EsCuentaDeTerceros))
        {
            var cuentasPorConcepto = await _context.ConceptosOperacionales
                .AsNoTracking()
                .Where(c => idsConceptos.Contains(c.Id)
                    && c.EmpresaId == venta.EmpresaId
                    && c.TipoOperacion == "VENTA")
                .ToDictionaryAsync(c => c.Id, c => c.CuentaContable);

            var acumulado = new Dictionary<string, decimal>(StringComparer.Ordinal);
            foreach (var detalle in venta.Detalles)
            {
                // Fallback: la cuenta global de ingresos YA resuelta (concepto
                // SISTEMA o mapping), nunca el mapping en crudo.
                var codigoCuenta = codigoIngresos;

                // Honorarios por cuenta de terceros (Esquema A, Art. 10 LIVA):
                // se abonan al pasivo del médico (2.1.x.xx), NO a ingresos 4.1.*.
                if (detalle.EsCuentaDeTerceros)
                {
                    codigoCuenta = await ResolverCodigoCuentaAsync(venta.EmpresaId,
                        "HONORARIOS_MEDICOS_POR_PAGAR", _mapping.HonorariosMedicosPorPagar);
                    if (detalle.MedicoId.HasValue)
                    {
                        var medico = await _context.Medicos
                            .AsNoTracking()
                            .FirstOrDefaultAsync(m => m.Id == detalle.MedicoId.Value && m.EmpresaId == venta.EmpresaId);
                        if (medico != null && !string.IsNullOrWhiteSpace(medico.CuentaContablePasivo))
                            codigoCuenta = medico.CuentaContablePasivo.Trim();
                    }
                }
                else if (detalle.ConceptoOperacionalId.HasValue
                    && cuentasPorConcepto.TryGetValue(detalle.ConceptoOperacionalId.Value, out var ctaConcepto)
                    && !string.IsNullOrWhiteSpace(ctaConcepto))
                {
                    codigoCuenta = ctaConcepto;
                }
                // Monto de la línea en BOLÍVARES: SubtotalLineaMonedaExt
                // congelado; fallback PrecioUnitarioMonedaExt × cantidad; para
                // legados sin dualidad, MonedaBase × tasa del documento.
                var baseLinea = Math.Round(Math.Abs(
                    detalle.SubtotalLineaMonedaExt != 0m
                        ? detalle.SubtotalLineaMonedaExt
                        : detalle.PrecioUnitarioMonedaExt != 0m
                            ? detalle.PrecioUnitarioMonedaExt * detalle.Cantidad
                            : detalle.PrecioUnitarioMonedaBase * detalle.Cantidad * tasaVenta), 2);
                acumulado[codigoCuenta] = acumulado.TryGetValue(codigoCuenta, out var acum)
                    ? acum + baseLinea
                    : baseLinea;
            }

            // Ajuste de redondeo: la suma de los grupos debe casar exactamente
            // con la base total del documento (partida doble al centavo).
            var diferencia = montoBase - acumulado.Values.Sum();
            if (acumulado.Count > 0 && Math.Abs(diferencia) >= 0.001m)
                acumulado[acumulado.Keys.First()] += diferencia;

            foreach (var kvp in acumulado)
            {
                var cuenta = cuentaIngresos?.CodigoCuenta == kvp.Key
                    ? cuentaIngresos
                    : await BuscarCuentaActivaAsync(venta.EmpresaId, kvp.Key, faltantes);
                if (cuenta != null)
                    cuentasIngresoResueltas.Add((cuenta, kvp.Value));
            }
        }

        if (faltantes.Count > 0)
        {
            var cuentasInvalidas = faltantes.Where(c => c.Contains("no es una cuenta de movimiento", StringComparison.OrdinalIgnoreCase)).ToList();
            if (cuentasInvalidas.Count > 0)
            {
                return new MotorAsientosResponse
                {
                    Generada = false,
                    Mensaje = "Cuenta contable inválida para la operación.",
                    Advertencia = $"Las siguientes cuentas no pueden usarse en el asiento porque no son cuentas de movimiento: {string.Join(", ", cuentasInvalidas)}. " +
                        "Corrija la cuenta asignada en 🧮 Conceptos y use una cuenta activa de movimiento del plan de cuentas."
                };
            }

            return new MotorAsientosResponse
            {
                Generada = false,
                Mensaje = "Plan de cuentas incompleto.",
                Advertencia = $"No se encontraron activas en el plan de la empresa: {string.Join(", ", faltantes)}. " +
                    "Son cuentas base del asiento (caja/CxC, IVA o ingresos): créelas o reactívelas en Contabilidad → Plan de Cuentas, " +
                    "o bien asígneles una cuenta distinta en 🧮 Conceptos → pestaña ⚙️ SISTEMA y vuelva a intentar."
            };
        }

        var periodo = await BuscarPeriodoAbiertoAsync(venta.EmpresaId, venta.FechaVenta);

        var lineas = new List<AsientoDetalle>();
        if (!esNotaCredito)
        {
            // Desdoblamiento contable al Debe (Anticipos Aplicados + Cashea / CxC Mixta + Caja/Banco)
            var debeAnticipoBs = 0m;
            if (cuentaAnticipos != null && (venta.TotalAplicadoAnticiposVES > 0m || venta.TotalAplicadoAnticiposUSD > 0m))
            {
                var anticipoCalculado = venta.TotalAplicadoAnticiposVES > 0m
                    ? Math.Round(venta.TotalAplicadoAnticiposVES, 2, MidpointRounding.AwayFromZero)
                    : Math.Round(venta.TotalAplicadoAnticiposUSD * tasaVenta, 2, MidpointRounding.AwayFromZero);
                debeAnticipoBs = Math.Min(montoTotal, Math.Max(0m, anticipoCalculado));
                if (debeAnticipoBs > 0m)
                    lineas.Add(new AsientoDetalle { CuentaContableId = cuentaAnticipos.Id, Debe = debeAnticipoBs, Haber = 0m });
            }

            var restanteBs = Math.Round(montoTotal - debeAnticipoBs, 2, MidpointRounding.AwayFromZero);
            if (restanteBs > 0m)
            {
                if (venta.EsVentaCashea && cuentaCxcCashea != null && venta.MontoFinanciadoCasheaUSD > 0m)
                {
                    var debeTramoBBs = esCasheaSinInicial
                        ? restanteBs
                        : Math.Min(restanteBs, Math.Round(venta.MontoFinanciadoCasheaUSD * tasaVenta, 2, MidpointRounding.AwayFromZero));
                    var debeTramoABs = esCasheaSinInicial
                        ? 0m
                        : Math.Round(restanteBs - debeTramoBBs, 2, MidpointRounding.AwayFromZero);
                    if (debeTramoABs > 0m && cuentaDebe != null)
                        lineas.Add(new AsientoDetalle { CuentaContableId = cuentaDebe.Id, Debe = debeTramoABs, Haber = 0m });
                    if (debeTramoBBs > 0m)
                        lineas.Add(new AsientoDetalle { CuentaContableId = cuentaCxcCashea.Id, Debe = debeTramoBBs, Haber = 0m });
                }
                else if (venta.EsVentaMixta && cuentaCxcMixta != null)
                {
                    var inicialBs = Math.Round(Math.Max(0m, venta.MontoInicialPagadoUSD) * tasaVenta, 2, MidpointRounding.AwayFromZero);
                    var debeCajaMixtaBs = Math.Min(restanteBs, inicialBs);
                    var debeCxcMixtaBs = Math.Round(restanteBs - debeCajaMixtaBs, 2, MidpointRounding.AwayFromZero);
                    if (debeCajaMixtaBs > 0m)
                        lineas.Add(new AsientoDetalle { CuentaContableId = cuentaDebe!.Id, Debe = debeCajaMixtaBs, Haber = 0m });
                    if (debeCxcMixtaBs > 0m)
                        lineas.Add(new AsientoDetalle { CuentaContableId = cuentaCxcMixta.Id, Debe = debeCxcMixtaBs, Haber = 0m });
                }
                else
                {
                    lineas.Add(new AsientoDetalle { CuentaContableId = cuentaDebe!.Id, Debe = restanteBs, Haber = 0m });
                }
            }
            if (montoBase > 0m)
            {
                if (cuentasIngresoResueltas.Count == 0)
                {
                    lineas.Add(new AsientoDetalle { CuentaContableId = cuentaIngresos!.Id, Debe = 0m, Haber = montoBase });
                }
                else
                {
                    // Haber por cuenta de concepto (una línea por cuenta)
                    foreach (var (cuentaConcepto, montoConcepto) in cuentasIngresoResueltas)
                    {
                        if (montoConcepto > 0m)
                            lineas.Add(new AsientoDetalle { CuentaContableId = cuentaConcepto.Id, Debe = 0m, Haber = montoConcepto });
                    }
                }
            }
            if (montoIva > 0m)
                lineas.Add(new AsientoDetalle { CuentaContableId = cuentaIva!.Id, Debe = 0m, Haber = montoIva });
            if (montoIgtf > 0m)
                lineas.Add(new AsientoDetalle { CuentaContableId = cuentaIgtf!.Id, Debe = 0m, Haber = montoIgtf });

            // Compensación de diferencial cambiario si re-factura una NC en divisas de otra tasa (tasa hoy != tasa origen)
            if (deltaDifComp != 0m && cuentaDebe != null && cuentaDifComp != null)
            {
                var lineaCaja = lineas.FirstOrDefault(l => l.CuentaContableId == cuentaDebe.Id && l.Debe > 0m);
                if (lineaCaja != null)
                {
                    if (deltaDifComp > 0m)
                    {
                        var ajuste = Math.Min(lineaCaja.Debe, deltaDifComp);
                        if (ajuste > 0m)
                        {
                            lineaCaja.Debe = Math.Round(lineaCaja.Debe - ajuste, 2);
                            if (lineaCaja.Debe <= 0.004m)
                                lineas.Remove(lineaCaja);
                            lineas.Add(new AsientoDetalle
                            {
                                CuentaContableId = cuentaDifComp.Id,
                                Debe = ajuste,
                                Haber = 0m,
                                Referencia = $"Dif. Camb. Re-fact. {venta.NumeroFactura}"
                            });
                        }
                    }
                    else
                    {
                        var absAjuste = Math.Abs(deltaDifComp);
                        lineaCaja.Debe = Math.Round(lineaCaja.Debe + absAjuste, 2);
                        lineas.Add(new AsientoDetalle
                        {
                            CuentaContableId = cuentaDifComp.Id,
                            Debe = 0m,
                            Haber = absAjuste,
                            Referencia = $"Dif. Camb. Re-fact. {venta.NumeroFactura}"
                        });
                    }
                }
            }
        }
        else
        {
            // Nota de crédito / anulación: lados invertidos (partida doble)
            if (montoBase > 0m)
            {
                if (cuentasIngresoResueltas.Count == 0)
                {
                    lineas.Add(new AsientoDetalle { CuentaContableId = cuentaIngresos!.Id, Debe = montoBase, Haber = 0m });
                }
                else
                {
                    foreach (var (cuentaConcepto, montoConcepto) in cuentasIngresoResueltas)
                    {
                        if (montoConcepto > 0m)
                            lineas.Add(new AsientoDetalle { CuentaContableId = cuentaConcepto.Id, Debe = montoConcepto, Haber = 0m });
                    }
                }
            }
            if (montoIva > 0m)
                lineas.Add(new AsientoDetalle { CuentaContableId = cuentaIva!.Id, Debe = montoIva, Haber = 0m });
            lineas.Add(new AsientoDetalle { CuentaContableId = cuentaDebe!.Id, Debe = 0m, Haber = montoTotal });
        }

        var etiquetaVenta = esNotaCredito ? "NOTA DE CRÉDITO/ANULACIÓN VENTA" : "VENTA";
        var concepto = $"{etiquetaVenta} {venta.NumeroFactura} [{venta.TipoTransaccion}] total {montoTotal:0.00} Bs.";
        var asiento = await _asientos.CrearAsientoAsync(new AsientoContable
        {
            EmpresaId = venta.EmpresaId,
            PeriodoContableId = periodo.Id,
            NumeroComprobante = string.Empty,
            FechaComprobante = venta.FechaVenta,
            Concepto = concepto.Length > 500 ? concepto[..500] : concepto,
            TipoComprobante = "Diario",
            OrigenGeneracion = OrigenGeneracionAsiento.MotorFiscal,
            Estado = "Aprobado",
            UsuarioId = usuarioId,
            Detalles = lineas
        });

        // Vínculo venta ↔ comprobante (base de la idempotencia)
        venta.AsientoContableId = asiento.Id;
        await _context.SaveChangesAsync();

        return new MotorAsientosResponse
        {
            Generada = true,
            AsientoId = asiento.Id,
            NumeroComprobante = asiento.NumeroComprobante,
            TotalDebe = asiento.TotalDebe,
            TotalHaber = asiento.TotalHaber,
            Mensaje = esNotaCredito
                ? "Comprobante contable de la nota de crédito/anulación generado."
                : "Comprobante contable de la venta generado."
        };
    }

    /// <summary>
    /// Asiento contable automático para Notas de Crédito (NC) y Notas de Débito (ND)
    /// emitidas conforme a SNAT/2011/0071: separa estrictamente los ingresos/devoluciones
    /// propios de la clínica de los honorarios médicos por cuenta de terceros (2.1.1.1.08),
    /// y distribuye la contrapartida entre rebaja de CxC, Cashea, Anticipo, Reembolso o Devolución a Caja.
    /// </summary>
    public async Task<MotorAsientosResponse> GenerarAsientoNotaAjusteAsync(
        Venta nota,
        Venta facturaOrigen,
        decimal rebajaCxcPacienteBs,
        decimal rebajaCxcCasheaBs,
        decimal anticipoGeneradoBs,
        decimal reembolsoBs,
        int usuarioId = 1,
        int? cuentaContableExcedenteId = null,
        decimal devolucionCajaBs = 0m)
    {
        if (nota.AsientoContableId.HasValue)
            return new MotorAsientosResponse
            {
                Generada = true,
                AsientoId = nota.AsientoContableId.Value,
                Mensaje = "La nota ya tiene comprobante contable."
            };

        var detalles = nota.Detalles != null && nota.Detalles.Any()
            ? nota.Detalles.ToList()
            : await _context.VentasDetalle.Where(d => d.VentaId == nota.VentaId).ToListAsync();

        var totalBs = Math.Round(nota.TotalMonedaExt, 2, MidpointRounding.AwayFromZero);
        if (totalBs <= 0.005m)
            return new MotorAsientosResponse { Generada = false, Mensaje = "La nota no tiene monto en Bolívares para contabilizar." };

        var esNc = string.Equals(nota.TipoDocumento, "NC", StringComparison.OrdinalIgnoreCase);
        var esReversoNc = string.Equals(nota.TipoAjuste, "REVERSO_NC", StringComparison.OrdinalIgnoreCase);
        var ivaBs = Math.Round(nota.IvaMonedaExt, 2, MidpointRounding.AwayFromZero);
        var faltantes = new List<string>();

        var codigoDev = await ResolverCodigoCuentaAsync(nota.EmpresaId, "DEVOLUCIONES_DESCUENTOS_VENTAS", _mapping.DevolucionesDescuentosVentas);
        var codigoIng = await ResolverCodigoCuentaAsync(nota.EmpresaId, "INGRESOS_VENTAS", _mapping.IngresosVentas);
        var codigoHon = await ResolverCodigoCuentaAsync(nota.EmpresaId, "HONORARIOS_MEDICOS_POR_PAGAR", _mapping.HonorariosMedicosPorPagar);
        var codigoDifGan = await ResolverCodigoCuentaAsync(nota.EmpresaId, "DIFERENCIAL_CAMBIARIO_GANANCIA", _mapping.DiferencialCambiarioGanancia);
        var codigoDifPer = await ResolverCodigoCuentaAsync(nota.EmpresaId, "DIFERENCIAL_CAMBIARIO_PERDIDA", _mapping.DiferencialCambiarioPerdida);

        // Agrupar líneas de resultado/pasivo (separación propios vs. terceros)
        var idsConceptos = detalles.Where(d => d.ConceptoOperacionalId.HasValue).Select(d => d.ConceptoOperacionalId!.Value).Distinct().ToList();
        var conceptosMap = idsConceptos.Count > 0
            ? await _context.ConceptosOperacionales.AsNoTracking()
                .Where(c => c.EmpresaId == nota.EmpresaId && idsConceptos.Contains(c.Id))
                .ToDictionaryAsync(c => c.Id, c => c.CuentaContable)
            : new Dictionary<int, string>();

        var medIds = detalles.Where(d => d.EsCuentaDeTerceros && d.MedicoId.HasValue).Select(d => d.MedicoId!.Value).Distinct().ToList();
        var medsMap = medIds.Count > 0
            ? await _context.Medicos.AsNoTracking()
                .Where(m => m.EmpresaId == nota.EmpresaId && medIds.Contains(m.Id))
                .ToDictionaryAsync(m => m.Id, m => m.CuentaContablePasivo)
            : new Dictionary<int, string?>();

        var gruposBase = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase);
        foreach (var det in detalles)
        {
            string codigoCta;
            if (det.EsCuentaDeTerceros)
            {
                codigoCta = codigoHon;
                if (det.MedicoId.HasValue && medsMap.TryGetValue(det.MedicoId.Value, out var ctaMed) && !string.IsNullOrWhiteSpace(ctaMed))
                    codigoCta = ctaMed!.Trim();
            }
            else if (nota.EsDiferencialCambiario)
            {
                codigoCta = esNc ? codigoDifPer : codigoDifGan;
            }
            else if (esNc || esReversoNc)
            {
                codigoCta = codigoDev;
            }
            else
            {
                codigoCta = codigoIng;
                if (det.ConceptoOperacionalId.HasValue && conceptosMap.TryGetValue(det.ConceptoOperacionalId.Value, out var ctaCon) && !string.IsNullOrWhiteSpace(ctaCon))
                    codigoCta = ctaCon.Trim();
            }

            var sub = Math.Round(det.SubtotalLineaMonedaExt, 2, MidpointRounding.AwayFromZero);
            if (sub <= 0m) continue;
            gruposBase[codigoCta] = gruposBase.TryGetValue(codigoCta, out var ac) ? Math.Round(ac + sub, 2) : sub;
        }

        // Cuadre exacto entre base+IVA y totalBs
        var baseEsperada = Math.Round(totalBs - ivaBs, 2, MidpointRounding.AwayFromZero);
        if (gruposBase.Count > 0)
        {
            var difBase = Math.Round(baseEsperada - gruposBase.Values.Sum(), 2);
            if (Math.Abs(difBase) >= 0.01m)
                gruposBase[gruposBase.Keys.First()] = Math.Max(0.01m, Math.Round(gruposBase[gruposBase.Keys.First()] + difBase, 2));
        }

        var cuentasBase = new List<(CuentaContable Cuenta, decimal Monto)>();
        foreach (var kvp in gruposBase.Where(k => k.Value > 0m))
        {
            var cta = await BuscarCuentaActivaAsync(nota.EmpresaId, kvp.Key, faltantes);
            if (cta != null) cuentasBase.Add((cta, kvp.Value));
        }

        CuentaContable? cuentaIva = ivaBs > 0m
            ? await BuscarCuentaActivaAsync(nota.EmpresaId, await ResolverCodigoCuentaAsync(nota.EmpresaId, "IVA_DEBITO", _mapping.IvaDebitoFiscal), faltantes)
            : null;

        var lineas = new List<AsientoDetalle>();

        if (esNc)
        {
            // DEBE: Devoluciones/Descuentos propios + Pasivo Médicos (2.1.1.1.08) + IVA Débito
            foreach (var (cta, m) in cuentasBase)
                lineas.Add(new AsientoDetalle { CuentaContableId = cta.Id, Debe = m, Haber = 0m, Referencia = nota.NumeroFactura });
            if (cuentaIva != null && ivaBs > 0m)
                lineas.Add(new AsientoDetalle { CuentaContableId = cuentaIva.Id, Debe = ivaBs, Haber = 0m, Referencia = nota.NumeroFactura });

            // HABER: Rebaja CxC Paciente + Rebaja CxC Cashea + Anticipo Generado + Reembolso por Pagar + Devolución Caja Contado
            var cxcPacBs = Math.Round(Math.Max(0m, rebajaCxcPacienteBs), 2);
            var cxcCasBs = Math.Round(Math.Max(0m, rebajaCxcCasheaBs), 2);
            var antBs = Math.Round(Math.Max(0m, anticipoGeneradoBs), 2);
            var reemBs = Math.Round(Math.Max(0m, reembolsoBs), 2);
            var devCajaBs = Math.Round(Math.Max(0m, devolucionCajaBs), 2);

            var sumaHaber = Math.Round(cxcPacBs + cxcCasBs + antBs + reemBs + devCajaBs, 2);
            if (Math.Abs(sumaHaber - totalBs) >= 0.01m)
            {
                var dif = Math.Round(totalBs - sumaHaber, 2);
                if (cxcPacBs > 0m) cxcPacBs = Math.Max(0m, cxcPacBs + dif);
                else if (devCajaBs > 0m) devCajaBs = Math.Max(0m, devCajaBs + dif);
                else if (antBs > 0m) antBs = Math.Max(0m, antBs + dif);
                else if (reemBs > 0m) reemBs = Math.Max(0m, reemBs + dif);
                else if (cxcCasBs > 0m) cxcCasBs = Math.Max(0m, cxcCasBs + dif);
                else antBs = totalBs;
            }

            if (cxcPacBs > 0m)
            {
                var ctaCxc = await BuscarCuentaActivaAsync(nota.EmpresaId, await ResolverCodigoCuentaAsync(nota.EmpresaId, "CXC_CLIENTES", _mapping.CuentasPorCobrar), faltantes);
                if (ctaCxc != null) lineas.Add(new AsientoDetalle { CuentaContableId = ctaCxc.Id, Debe = 0m, Haber = cxcPacBs, Referencia = nota.NumeroFactura });
            }
            if (cxcCasBs > 0m)
            {
                var cfgCashea = await _context.CasheaConfigsEmpresa.AsNoTracking().FirstOrDefaultAsync(c => c.EmpresaId == nota.EmpresaId && c.Activa);
                var codCas = cfgCashea?.CuentaCxcCasheaCodigo ?? "1.1.3.02";
                var ctaCas = await _context.CuentasContables.AsNoTracking()
                    .FirstOrDefaultAsync(c => c.EmpresaId == nota.EmpresaId && c.CodigoCuenta == codCas && c.Activa && c.EsMovimiento)
                    ?? await BuscarCuentaActivaAsync(nota.EmpresaId, await ResolverCodigoCuentaAsync(nota.EmpresaId, "CXC_CLIENTES", _mapping.CuentasPorCobrar), faltantes);
                if (ctaCas != null) lineas.Add(new AsientoDetalle { CuentaContableId = ctaCas.Id, Debe = 0m, Haber = cxcCasBs, Referencia = nota.NumeroFactura });
            }
            if (antBs > 0m)
            {
                var ctaAnt = await ResolverCuentaExcedenteNotaAsync(nota.EmpresaId, cuentaContableExcedenteId, "ANTICIPOS_PACIENTES", faltantes);
                if (ctaAnt != null) lineas.Add(new AsientoDetalle { CuentaContableId = ctaAnt.Id, Debe = 0m, Haber = antBs, Referencia = nota.NumeroFactura });
            }
            if (reemBs > 0m)
            {
                var ctaReem = await ResolverCuentaExcedenteNotaAsync(nota.EmpresaId, cuentaContableExcedenteId, "REEMBOLSOS_POR_PAGAR", faltantes);
                if (ctaReem != null) lineas.Add(new AsientoDetalle { CuentaContableId = ctaReem.Id, Debe = 0m, Haber = reemBs, Referencia = nota.NumeroFactura });
            }
            if (devCajaBs > 0m)
            {
                var ctaDevCaja = await ResolverCuentaExcedenteNotaAsync(nota.EmpresaId, cuentaContableExcedenteId, "DEVOLUCION_CONTADO_CAJA", faltantes);
                if (ctaDevCaja != null) lineas.Add(new AsientoDetalle { CuentaContableId = ctaDevCaja.Id, Debe = 0m, Haber = devCajaBs, Referencia = nota.NumeroFactura });
            }
        }
        else
        {
            // ND: DEBE CxC Clientes | HABER Ingresos/Devoluciones + Pasivo Médicos + IVA Débito
            var ctaCxc = await BuscarCuentaActivaAsync(nota.EmpresaId, await ResolverCodigoCuentaAsync(nota.EmpresaId, "CXC_CLIENTES", _mapping.CuentasPorCobrar), faltantes);
            if (ctaCxc != null)
                lineas.Add(new AsientoDetalle { CuentaContableId = ctaCxc.Id, Debe = totalBs, Haber = 0m, Referencia = nota.NumeroFactura });

            foreach (var (cta, m) in cuentasBase)
                lineas.Add(new AsientoDetalle { CuentaContableId = cta.Id, Debe = 0m, Haber = m, Referencia = nota.NumeroFactura });
            if (cuentaIva != null && ivaBs > 0m)
                lineas.Add(new AsientoDetalle { CuentaContableId = cuentaIva.Id, Debe = 0m, Haber = ivaBs, Referencia = nota.NumeroFactura });
        }

        if (faltantes.Count > 0)
            return new MotorAsientosResponse
            {
                Generada = false,
                Mensaje = "Plan de cuentas incompleto para contabilizar la Nota de Ajuste.",
                Advertencia = "Faltan cuentas activas de movimiento: " + string.Join(", ", faltantes.Distinct())
            };

        var periodo = await BuscarPeriodoAbiertoAsync(nota.EmpresaId, nota.FechaVenta);
        var prefijo = esNc ? "NOTA DE CRÉDITO" : "NOTA DE DÉBITO";
        var concepto = $"{prefijo} #{nota.NumeroFactura} s/Fact #{facturaOrigen.NumeroFactura} [{nota.TipoAjuste}] — {nota.MotivoAjuste}";

        var asiento = await _asientos.CrearAsientoAsync(new AsientoContable
        {
            EmpresaId = nota.EmpresaId,
            PeriodoContableId = periodo.Id,
            NumeroComprobante = string.Empty,
            FechaComprobante = nota.FechaVenta,
            Concepto = concepto.Length > 500 ? concepto[..500] : concepto,
            TipoComprobante = "Diario",
            OrigenGeneracion = OrigenGeneracionAsiento.MotorFiscal,
            Estado = "Aprobado",
            UsuarioId = usuarioId,
            Detalles = lineas
        });

        nota.AsientoContableId = asiento.Id;
        await _context.SaveChangesAsync();

        return new MotorAsientosResponse
        {
            Generada = true,
            AsientoId = asiento.Id,
            NumeroComprobante = asiento.NumeroComprobante,
            TotalDebe = asiento.TotalDebe,
            TotalHaber = asiento.TotalHaber,
            Mensaje = $"Comprobante contable de {prefijo} generado."
        };
    }

    /// <summary>
    /// Comprobante del RESUMEN DE VENTAS de la máquina fiscal (cierre Z del
    /// Libro de Ventas SENIAT): UN asiento por resumen. Debe Caja por el TOTAL
    /// | Haber Ingresos (exento + base gravada) + IVA Débito Fiscal. Idempotente
    /// por AsientoContableId: nunca se duplica el comprobante.
    /// </summary>
    public async Task<MotorAsientosResponse> GenerarAsientoResumenVentaAsync(ResumenVentaFiscal resumen, int usuarioId = 1)
    {
        if (resumen.AsientoContableId.HasValue)
            return new MotorAsientosResponse
            {
                Generada = false,
                AsientoId = resumen.AsientoContableId.Value,
                Mensaje = "El resumen de ventas ya tiene comprobante contable.",
                Advertencia = $"Ya contabilizado (asiento {resumen.AsientoContableId.Value}): no se duplica el comprobante."
            };

        if (resumen.IsAnulada)
            return new MotorAsientosResponse
            {
                Generada = false,
                Mensaje = "Resumen de ventas anulado.",
                Advertencia = "Los resúmenes anulados no se contabilizan."
            };

        var montoExento = Math.Abs(resumen.Exento);
        var montoBase = Math.Abs(resumen.BaseGravada);
        var montoIva = Math.Abs(resumen.Iva);
        var montoTotal = Math.Abs(resumen.Total) > 0.005m
            ? Math.Abs(resumen.Total)
            : montoExento + montoBase + montoIva;

        if (montoTotal <= 0.005m)
            return new MotorAsientosResponse
            {
                Generada = false,
                Mensaje = "Sin montos que contabilizar.",
                Advertencia = "El resumen de ventas no tiene montos."
            };

        // Integridad de partida doble: el total debe casar con exento + base + IVA
        if (Math.Abs(montoTotal - (montoExento + montoBase + montoIva)) > 0.005m)
            return new MotorAsientosResponse
            {
                Generada = false,
                Mensaje = "Los montos del resumen no cuadran.",
                Advertencia = "Total ≠ Exento + Base gravada + IVA. Corrija los montos del resumen antes de contabilizar."
            };

        var faltantes = new List<string>();
        var cuentaDebe = await BuscarCuentaActivaAsync(resumen.EmpresaId,
            await ResolverCodigoCuentaAsync(resumen.EmpresaId, "CAJA_PRINCIPAL", _mapping.Caja), faltantes);
        var cuentaIngresos = await BuscarCuentaActivaAsync(resumen.EmpresaId,
            await ResolverCodigoCuentaAsync(resumen.EmpresaId, "INGRESOS_VENTAS", _mapping.IngresosVentas), faltantes);
        var cuentaIva = montoIva > 0m
            ? await BuscarCuentaActivaAsync(resumen.EmpresaId,
                await ResolverCodigoCuentaAsync(resumen.EmpresaId, "IVA_DEBITO", _mapping.IvaDebitoFiscal), faltantes)
            : null;

        if (faltantes.Count > 0)
        {
            var cuentasInvalidas = faltantes.Where(c => c.Contains("no es una cuenta de movimiento", StringComparison.OrdinalIgnoreCase)).ToList();
            if (cuentasInvalidas.Count > 0)
            {
                return new MotorAsientosResponse
                {
                    Generada = false,
                    Mensaje = "Cuenta contable inválida para la operación.",
                    Advertencia = $"Las siguientes cuentas no pueden usarse en el asiento porque no son cuentas de movimiento: {string.Join(", ", cuentasInvalidas)}. " +
                        "Corrija la cuenta asignada en 🧮 Conceptos y use una cuenta activa de movimiento del plan de cuentas."
                };
            }

            return new MotorAsientosResponse
            {
                Generada = false,
                Mensaje = "Plan de cuentas incompleto.",
                Advertencia = $"No se encontraron activas en el plan de la empresa: {string.Join(", ", faltantes)}. " +
                    "Son cuentas base del asiento (caja, IVA o ingresos): créelas o reactívelas en Contabilidad → Plan de Cuentas, " +
                    "o bien asígneles una cuenta distinta en 🧮 Conceptos → pestaña ⚙️ SISTEMA y vuelva a intentar."
            };
        }

        var periodo = await BuscarPeriodoAbiertoAsync(resumen.EmpresaId, resumen.Fecha);

        var montoIngresos = montoExento + montoBase;
        var lineas = new List<AsientoDetalle>
        {
            new() { CuentaContableId = cuentaDebe!.Id, Debe = montoTotal, Haber = 0m }
        };
        if (montoIngresos > 0m)
            lineas.Add(new AsientoDetalle { CuentaContableId = cuentaIngresos!.Id, Debe = 0m, Haber = montoIngresos });
        if (montoIva > 0m)
            lineas.Add(new AsientoDetalle { CuentaContableId = cuentaIva!.Id, Debe = 0m, Haber = montoIva });

        var concepto = $"RESUMEN VENTAS Z{resumen.NumeroZ} [{resumen.TipoTransaccion}] " +
                       $"{resumen.FacturaDesde}-{resumen.FacturaHasta} total {montoTotal:0.00} Bs.";
        var asiento = await _asientos.CrearAsientoAsync(new AsientoContable
        {
            EmpresaId = resumen.EmpresaId,
            PeriodoContableId = periodo.Id,
            NumeroComprobante = string.Empty,
            FechaComprobante = resumen.Fecha,
            Concepto = concepto.Length > 500 ? concepto[..500] : concepto,
            TipoComprobante = "Diario",
            OrigenGeneracion = OrigenGeneracionAsiento.MotorFiscal,
            Estado = "Aprobado",
            UsuarioId = usuarioId,
            Detalles = lineas
        });

        // Vínculo resumen ↔ comprobante (idempotencia)
        resumen.AsientoContableId = asiento.Id;
        await _context.SaveChangesAsync();

        return new MotorAsientosResponse
        {
            Generada = true,
            AsientoId = asiento.Id,
            NumeroComprobante = asiento.NumeroComprobante,
            TotalDebe = montoTotal,
            TotalHaber = montoTotal,
            Mensaje = "Comprobante contable del resumen de ventas generado."
        };
    }

    /// <summary>
    /// Comprobante de la COMPRA (criterio BE-TAX-402): Debe Compras (o Gastos
    /// si es servicio) por la base + IVA Crédito Fiscal (1.1.5.x); Haber
    /// Proveedores (crédito) o Caja (contado) por el TOTAL.
    /// </summary>
    public async Task<MotorAsientosResponse> GenerarAsientoCompraAsync(Compra compra, int usuarioId = 1)
    {
        if (compra.AsientoContableId.HasValue)
            return new MotorAsientosResponse
            {
                Generada = false,
                AsientoId = compra.AsientoContableId.Value,
                Mensaje = "La compra ya tiene comprobante contable.",
                Advertencia = $"Ya contabilizada (asiento {compra.AsientoContableId.Value}): no se duplica el comprobante."
            };

        if (compra.IsAnulada)
            return new MotorAsientosResponse
            {
                Generada = false,
                Mensaje = "Compra anulada.",
                Advertencia = "Las compras anuladas no se contabilizan."
            };

        // MONEDA DEL COMPROBANTE: BOLÍVARES (moneda legal del libro contable).
        // *MonedaExt congelados; fallback legado MonedaBase × tasa (mismo
        // criterio que RetencionIvaService para el IVA de la factura).
        var tasaCompra = compra.TasaDeCambio > 0 ? compra.TasaDeCambio : 1m;
        var subtotal = MontoBs(compra.SubtotalMonedaExt, compra.SubtotalMonedaBase, tasaCompra);
        var iva = MontoBs(compra.IvaMonedaExt, compra.IvaMonedaBase, tasaCompra);
        var total = Math.Round(subtotal + iva, 2, MidpointRounding.AwayFromZero);

        if (Math.Abs(total) <= 0.005m)
            return new MotorAsientosResponse
            {
                Generada = false,
                Mensaje = "Sin montos que contabilizar.",
                Advertencia = "La compra no tiene montos."
            };

        // Nota de crédito / anulación (monto negativo): se invierten los lados
        // del asiento para conservar la partida doble con montos positivos.
        var esNotaCredito = total < 0m;
        var montoTotal = Math.Abs(total);
        var montoBase = Math.Abs(subtotal);
        var montoIva = Math.Abs(iva);

        var retIvaCausacion = compra.PorcentajeRetencionIva > 0m
            ? await _context.RetencionesIvaEmitidas
                .FirstOrDefaultAsync(r => r.CompraId == compra.Id && r.Estado == "Emitida" && !r.AsientoContableId.HasValue)
            : null;
        var montoRetIvaCausacion = retIvaCausacion != null
            ? Math.Min(Math.Abs(retIvaCausacion.MontoRetenidoBs), montoTotal)
            : 0m;

        var retIslrCausacion = await _context.RetencionesIslrEmitidas
            .FirstOrDefaultAsync(r => r.CompraId == compra.Id && r.Estado == "Emitida" && !r.AsientoContableId.HasValue);
        var montoRetIslrCausacion = retIslrCausacion != null
            ? Math.Min(Math.Abs(retIslrCausacion.MontoRetenidoBs), Math.Max(0m, montoTotal - montoRetIvaCausacion))
            : 0m;

        var montoHaberNeto = Math.Max(0m, Math.Round(montoTotal - montoRetIvaCausacion - montoRetIslrCausacion, 2, MidpointRounding.AwayFromZero));

        var codigoDebe = compra.EsGastoServicio
            ? await ResolverCodigoCuentaAsync(compra.EmpresaId, "GASTOS", _mapping.Gastos)
            : await ResolverCodigoCuentaAsync(compra.EmpresaId, "INVENTARIO", _mapping.Inventario);
        var faltantes = new List<string>();
        var cuentaDebe = await BuscarCuentaActivaAsync(compra.EmpresaId, codigoDebe, faltantes);

        CuentaContable? cuentaHaber = null;
        if (!compra.EsCredito && compra.CuentaCajaBancoId.HasValue)
        {
            cuentaHaber = await _context.CuentasContables
                .AsNoTracking()
                .FirstOrDefaultAsync(c => c.Id == compra.CuentaCajaBancoId.Value && c.EmpresaId == compra.EmpresaId);
            if (cuentaHaber != null && (!cuentaHaber.Activa || !cuentaHaber.EsMovimiento))
            {
                faltantes.Add(cuentaHaber.CodigoCuenta + " - no es una cuenta de movimiento");
                cuentaHaber = null;
            }
        }
        if (cuentaHaber == null)
        {
            var codigoHaber = compra.EsCredito
                ? await ResolverCodigoCuentaProveedorAsync(compra.EmpresaId, compra.CodigoProv)
                : await ResolverCodigoCuentaAsync(compra.EmpresaId, "CAJA_PRINCIPAL", _mapping.Caja);
            cuentaHaber = await BuscarCuentaActivaAsync(compra.EmpresaId, codigoHaber, faltantes);
        }
        var cuentaIva = montoIva > 0m
            ? await BuscarCuentaActivaAsync(compra.EmpresaId,
                await ResolverCodigoCuentaAsync(compra.EmpresaId, "IVA_CREDITO", _mapping.IvaCreditoFiscal), faltantes)
            : null;
        var cuentaIvaRet = montoRetIvaCausacion > 0.005m
            ? await BuscarCuentaActivaAsync(compra.EmpresaId,
                await ResolverCodigoCuentaAsync(compra.EmpresaId, "IVA_RETENCION", _mapping.IvaRetenidoPorEntregar), faltantes)
            : null;
        var cuentaIslrRet = montoRetIslrCausacion > 0.005m
            ? await BuscarCuentaActivaAsync(compra.EmpresaId,
                await ResolverCodigoCuentaIslrAsync(compra.EmpresaId), faltantes)
            : null;

        if (faltantes.Count > 0)
        {
            var cuentasInvalidas = faltantes.Where(c => c.Contains("no es una cuenta de movimiento", StringComparison.OrdinalIgnoreCase)).ToList();
            if (cuentasInvalidas.Count > 0)
            {
                return new MotorAsientosResponse
                {
                    Generada = false,
                    Mensaje = "Cuenta contable inválida para la operación.",
                    Advertencia = $"Las siguientes cuentas no pueden usarse en el asiento porque no son cuentas de movimiento: {string.Join(", ", cuentasInvalidas)}. " +
                        "Corrija la cuenta asignada en 🧮 Conceptos y use una cuenta activa de movimiento del plan de cuentas."
                };
            }

            return new MotorAsientosResponse
            {
                Generada = false,
                Mensaje = "Plan de cuentas incompleto.",
                Advertencia = $"No se encontraron activas en el plan de la empresa: {string.Join(", ", faltantes)}. " +
                    "Son cuentas base del asiento (caja/proveedores, IVA crédito o compras): créelas o reactívelas en Contabilidad → Plan de Cuentas, " +
                    "o bien asígneles una cuenta distinta en 🧮 Conceptos → pestaña ⚙️ SISTEMA y vuelva a intentar."
            };
        }

        var (periodo, fechaContable) = await ResolverPeriodoImputacionMotorAsync(
            compra.EmpresaId, compra.PeriodoFiscalId, compra.FechaCompra);

        var lineas = new List<AsientoDetalle>();
        if (!esNotaCredito)
        {
            // Compra normal: Debe Compras/Inventario (base) + IVA Crédito |
            // Haber IVA Retenido por Entregar (si SPE retuvo en causación) + Proveedor/Banco/Caja (neto)
            if (montoBase > 0m)
                lineas.Add(new AsientoDetalle { CuentaContableId = cuentaDebe!.Id, Debe = montoBase, Haber = 0m });
            if (montoIva > 0m)
                lineas.Add(new AsientoDetalle { CuentaContableId = cuentaIva!.Id, Debe = montoIva, Haber = 0m });
            if (montoRetIvaCausacion > 0.005m)
                lineas.Add(new AsientoDetalle { CuentaContableId = cuentaIvaRet!.Id, Debe = 0m, Haber = montoRetIvaCausacion });
            if (montoRetIslrCausacion > 0.005m)
                lineas.Add(new AsientoDetalle { CuentaContableId = cuentaIslrRet!.Id, Debe = 0m, Haber = montoRetIslrCausacion });
            if (montoHaberNeto > 0.005m)
                lineas.Add(new AsientoDetalle { CuentaContableId = cuentaHaber!.Id, Debe = 0m, Haber = montoHaberNeto });
        }
        else
        {
            // Nota de crédito de compra: lados invertidos (partida doble)
            if (montoBase > 0m)
                lineas.Add(new AsientoDetalle { CuentaContableId = cuentaDebe!.Id, Debe = 0m, Haber = montoBase });
            if (montoIva > 0m)
                lineas.Add(new AsientoDetalle { CuentaContableId = cuentaIva!.Id, Debe = 0m, Haber = montoIva });
            if (montoRetIvaCausacion > 0.005m)
                lineas.Add(new AsientoDetalle { CuentaContableId = cuentaIvaRet!.Id, Debe = montoRetIvaCausacion, Haber = 0m });
            if (montoRetIslrCausacion > 0.005m)
                lineas.Add(new AsientoDetalle { CuentaContableId = cuentaIslrRet!.Id, Debe = montoRetIslrCausacion, Haber = 0m });
            if (montoHaberNeto > 0.005m)
                lineas.Add(new AsientoDetalle { CuentaContableId = cuentaHaber!.Id, Debe = montoHaberNeto, Haber = 0m });
        }

        var numero = string.IsNullOrWhiteSpace(compra.NumeroFactura) ? "(s/n)" : compra.NumeroFactura;
        var etiquetaCompra = esNotaCredito ? "NOTA DE CRÉDITO/ANULACIÓN COMPRA" : "COMPRA";
        var concepto = $"{etiquetaCompra} {numero} control {compra.NumeroControl ?? "-"} total {montoTotal:0.00} Bs." +
            (montoRetIvaCausacion > 0.005m ? $" (Ret. IVA {montoRetIvaCausacion:0.00})" : "") +
            (montoRetIslrCausacion > 0.005m ? $" (Ret. ISLR {montoRetIslrCausacion:0.00})" : "") +
            ((montoRetIvaCausacion > 0.005m || montoRetIslrCausacion > 0.005m) ? $" (Neto {montoHaberNeto:0.00})" : "") +
            (compra.PeriodoFiscalId.HasValue ? $" (Emisión: {compra.FechaCompra:dd/MM/yyyy})" : "");
        var asiento = await _asientos.CrearAsientoAsync(new AsientoContable
        {
            EmpresaId = compra.EmpresaId,
            PeriodoContableId = periodo.Id,
            NumeroComprobante = string.Empty,
            FechaComprobante = fechaContable,
            Concepto = concepto.Length > 500 ? concepto[..500] : concepto,
            TipoComprobante = "Diario",
            OrigenGeneracion = OrigenGeneracionAsiento.MotorFiscal,
            Estado = "Aprobado",
            UsuarioId = usuarioId,
            Detalles = lineas
        });

        // Vínculo compra ↔ comprobante (base de la idempotencia)
        compra.AsientoContableId = asiento.Id;
        if (retIvaCausacion != null)
            retIvaCausacion.AsientoContableId = asiento.Id;
        if (retIslrCausacion != null)
            retIslrCausacion.AsientoContableId = asiento.Id;
        await _context.SaveChangesAsync();

        return new MotorAsientosResponse
        {
            Generada = true,
            AsientoId = asiento.Id,
            NumeroComprobante = asiento.NumeroComprobante,
            TotalDebe = montoTotal,
            TotalHaber = montoTotal,
            Mensaje = esNotaCredito
                ? "Comprobante contable de la nota de crédito/anulación de compra generado."
                : "Comprobante contable de la compra generado."
        };
    }

    /// <summary>
    /// Comprobante del GASTO fiscal: Debe Gastos (5.1.2) | Haber Proveedores
    /// (si tiene proveedor) o Caja. Idempotencia por AsientoContableId.
    /// </summary>
    public async Task<MotorAsientosResponse> GenerarAsientoGastoAsync(Gasto gasto, int usuarioId = 1)
    {
        if (gasto.AsientoContableId.HasValue)
            return new MotorAsientosResponse
            {
                Generada = false,
                AsientoId = gasto.AsientoContableId.Value,
                Mensaje = "El gasto ya tiene comprobante contable.",
                Advertencia = $"Ya contabilizado (asiento {gasto.AsientoContableId.Value}): no se duplica el comprobante."
            };

        if (gasto.IsAnulada)
            return new MotorAsientosResponse
            {
                Generada = false,
                Mensaje = "Gasto anulado.",
                Advertencia = "Los gastos anulados no se contabilizan."
            };

        // MONEDA DEL COMPROBANTE: BOLÍVARES. La base del gasto es
        // montoMonedaExt (Bs. congelados por el formulario fiscal); fallback
        // Monto × tasa para documentos legados sin dualidad fiscal.
        var tasaGasto = gasto.TasaDeCambio > 0 ? gasto.TasaDeCambio : 1m;
        var monto = Math.Abs(MontoBs(gasto.MontoMonedaExt, gasto.Monto, tasaGasto));
        if (monto <= 0.005m)
            return new MotorAsientosResponse
            {
                Generada = false,
                Mensaje = "Sin monto que contabilizar.",
                Advertencia = "El gasto no tiene monto."
            };

        var faltantes = new List<string>();

        // Debe: la cuenta del CONCEPTO OPERACIONAL seleccionado (puente con el
        // plan de cuentas de la empresa); si el gasto no trae concepto (datos
        // antiguos) se usa la cuenta global de gastos (SISTEMA o mapping).
        var codigoDebe = await ResolverCodigoCuentaAsync(gasto.EmpresaId, "GASTOS", _mapping.Gastos);
        if (gasto.ConceptoOperacionalId.HasValue)
        {
            var conceptoOp = await _context.ConceptosOperacionales
                .AsNoTracking()
                .FirstOrDefaultAsync(c => c.Id == gasto.ConceptoOperacionalId.Value
                    && c.EmpresaId == gasto.EmpresaId);
            if (conceptoOp != null && !string.IsNullOrWhiteSpace(conceptoOp.CuentaContable))
                codigoDebe = conceptoOp.CuentaContable;
        }

        var cuentaDebe = await BuscarCuentaActivaAsync(gasto.EmpresaId, codigoDebe, faltantes);

        CuentaContable? cuentaHaber = null;
        if (!gasto.EsCredito && gasto.CuentaCajaBancoId.HasValue)
        {
            cuentaHaber = await _context.CuentasContables
                .AsNoTracking()
                .FirstOrDefaultAsync(c => c.Id == gasto.CuentaCajaBancoId.Value && c.EmpresaId == gasto.EmpresaId);
            if (cuentaHaber != null && (!cuentaHaber.Activa || !cuentaHaber.EsMovimiento))
            {
                faltantes.Add(cuentaHaber.CodigoCuenta + " - no es una cuenta de movimiento");
                cuentaHaber = null;
            }
        }
        if (cuentaHaber == null)
        {
            var codigoHaber = gasto.EsCredito
                ? await ResolverCodigoCuentaProveedorAsync(gasto.EmpresaId, gasto.CodigoProv)
                : await ResolverCodigoCuentaAsync(gasto.EmpresaId, "CAJA_PRINCIPAL", _mapping.Caja);
            cuentaHaber = await BuscarCuentaActivaAsync(gasto.EmpresaId, codigoHaber, faltantes);
        }

        // IVA del gasto capturado en Bs. (alícuotas 8/16/31 del formulario
        // fiscal): se debita TAL CUAL como IVA Crédito Fiscal — SIN conversión
        // a otra moneda; el Haber se divide entre IVA retenido (si SPE) y Banco/Caja/Proveedores neto.
        var iva = Math.Abs(gasto.IvaMonedaExt);
        var totalGasto = Math.Round(monto + iva, 2, MidpointRounding.AwayFromZero);
        var retIvaCausacion = gasto.PorcentajeRetencionIva > 0m
            ? await _context.RetencionesIvaEmitidas
                .FirstOrDefaultAsync(r => r.GastoId == gasto.Id && r.Estado == "Emitida" && !r.AsientoContableId.HasValue)
            : null;
        var montoRetIvaCausacion = retIvaCausacion != null
            ? Math.Min(Math.Abs(retIvaCausacion.MontoRetenidoBs), totalGasto)
            : 0m;

        var retIslrCausacion = await _context.RetencionesIslrEmitidas
            .FirstOrDefaultAsync(r => r.GastoId == gasto.Id && r.Estado == "Emitida" && !r.AsientoContableId.HasValue);
        var montoRetIslrCausacion = retIslrCausacion != null
            ? Math.Min(Math.Abs(retIslrCausacion.MontoRetenidoBs), Math.Max(0m, totalGasto - montoRetIvaCausacion))
            : 0m;

        var montoHaberNeto = Math.Max(0m, Math.Round(totalGasto - montoRetIvaCausacion - montoRetIslrCausacion, 2, MidpointRounding.AwayFromZero));

        var cuentaIva = iva > 0m
            ? await BuscarCuentaActivaAsync(gasto.EmpresaId,
                await ResolverCodigoCuentaAsync(gasto.EmpresaId, "IVA_CREDITO", _mapping.IvaCreditoFiscal), faltantes)
            : null;
        var cuentaIvaRet = montoRetIvaCausacion > 0.005m
            ? await BuscarCuentaActivaAsync(gasto.EmpresaId,
                await ResolverCodigoCuentaAsync(gasto.EmpresaId, "IVA_RETENCION", _mapping.IvaRetenidoPorEntregar), faltantes)
            : null;
        var cuentaIslrRet = montoRetIslrCausacion > 0.005m
            ? await BuscarCuentaActivaAsync(gasto.EmpresaId,
                await ResolverCodigoCuentaIslrAsync(gasto.EmpresaId), faltantes)
            : null;

        if (faltantes.Count > 0)
        {
            var cuentasInvalidas = faltantes.Where(c => c.Contains("no es una cuenta de movimiento", StringComparison.OrdinalIgnoreCase)).ToList();
            if (cuentasInvalidas.Count > 0)
            {
                return new MotorAsientosResponse
                {
                    Generada = false,
                    Mensaje = "Cuenta contable inválida para la operación.",
                    Advertencia = $"Las siguientes cuentas no pueden usarse en el asiento porque no son cuentas de movimiento: {string.Join(", ", cuentasInvalidas)}. " +
                        "Corrija la cuenta asignada en 🧮 Conceptos y use una cuenta activa de movimiento del plan de cuentas."
                };
            }

            return new MotorAsientosResponse
            {
                Generada = false,
                Mensaje = "Plan de cuentas incompleto.",
                Advertencia = $"No se encontraron activas en el plan de la empresa: {string.Join(", ", faltantes)}. " +
                    "Son cuentas base del asiento (caja/proveedores o gastos): créelas o reactívelas en Contabilidad → Plan de Cuentas, " +
                    "o bien asígneles una cuenta distinta en 🧮 Conceptos → pestaña ⚙️ SISTEMA y vuelva a intentar."
            };
        }

        var (periodo, fechaContable) = await ResolverPeriodoImputacionMotorAsync(
            gasto.EmpresaId, gasto.PeriodoFiscalId, gasto.Fecha);

        var detalles = new List<AsientoDetalle>
        {
            new() { CuentaContableId = cuentaDebe!.Id, Debe = monto, Haber = 0m }
        };
        if (iva > 0m)
            detalles.Add(new AsientoDetalle { CuentaContableId = cuentaIva!.Id, Debe = iva, Haber = 0m });
        if (montoRetIvaCausacion > 0.005m)
            detalles.Add(new AsientoDetalle { CuentaContableId = cuentaIvaRet!.Id, Debe = 0m, Haber = montoRetIvaCausacion });
        if (montoRetIslrCausacion > 0.005m)
            detalles.Add(new AsientoDetalle { CuentaContableId = cuentaIslrRet!.Id, Debe = 0m, Haber = montoRetIslrCausacion });
        if (montoHaberNeto > 0.005m)
            detalles.Add(new AsientoDetalle { CuentaContableId = cuentaHaber!.Id, Debe = 0m, Haber = montoHaberNeto });

        var concepto = $"GASTO [{gasto.TipoTransaccion}] {gasto.Categoria ?? "S/CAT"} {gasto.Concepto} total {totalGasto:0.00} Bs." +
            (montoRetIvaCausacion > 0.005m ? $" (Ret. IVA {montoRetIvaCausacion:0.00})" : "") +
            (montoRetIslrCausacion > 0.005m ? $" (Ret. ISLR {montoRetIslrCausacion:0.00})" : "") +
            ((montoRetIvaCausacion > 0.005m || montoRetIslrCausacion > 0.005m) ? $" (Neto {montoHaberNeto:0.00})" : "") +
            (gasto.PeriodoFiscalId.HasValue ? $" (Emisión: {gasto.Fecha:dd/MM/yyyy})" : "");
        var asiento = await _asientos.CrearAsientoAsync(new AsientoContable
        {
            EmpresaId = gasto.EmpresaId,
            PeriodoContableId = periodo.Id,
            NumeroComprobante = string.Empty,
            FechaComprobante = fechaContable,
            Concepto = concepto.Length > 500 ? concepto[..500] : concepto,
            TipoComprobante = "Diario",
            OrigenGeneracion = OrigenGeneracionAsiento.MotorFiscal,
            Estado = "Aprobado",
            UsuarioId = usuarioId,
            Detalles = detalles
        });

        // Vínculo gasto ↔ comprobante (idempotencia) + retenciones
        gasto.AsientoContableId = asiento.Id;
        if (retIvaCausacion != null)
            retIvaCausacion.AsientoContableId = asiento.Id;
        if (retIslrCausacion != null)
            retIslrCausacion.AsientoContableId = asiento.Id;
        await _context.SaveChangesAsync();

        return new MotorAsientosResponse
        {
            Generada = true,
            AsientoId = asiento.Id,
            NumeroComprobante = asiento.NumeroComprobante,
            TotalDebe = totalGasto,
            TotalHaber = totalGasto,
            Mensaje = "Comprobante contable del gasto generado."
        };
    }

    /// <summary>
    /// Comprobante de la retención de ISLR emitida (Decreto 1.808): Debe
    /// Proveedores (el retenido se descuenta a la deuda con el proveedor) |
    /// Haber ISLR retenido por pagar (la CuentaContable del concepto ISLR del
    /// catálogo; si no hubiera concepto se usa la clave SISTEMA ISLR_RETENCION
    /// o el mapping global). Idempotencia por AsientoContableId de la retención.
    /// </summary>
    public async Task<MotorAsientosResponse> GenerarAsientoRetencionIslrAsync(RetencionIslrEmitida retencion, int usuarioId = 1)
    {
        if (retencion.AsientoContableId.HasValue)
            return new MotorAsientosResponse
            {
                Generada = false,
                AsientoId = retencion.AsientoContableId.Value,
                Mensaje = "La retención de ISLR ya tiene comprobante contable.",
                Advertencia = $"Ya contabilizada (asiento {retencion.AsientoContableId.Value}): no se duplica el comprobante."
            };

        if (retencion.Estado == "Anulada")
            return new MotorAsientosResponse
            {
                Generada = false,
                Mensaje = "Retención de ISLR anulada.",
                Advertencia = "Las retenciones anuladas no se contabilizan."
            };

        var monto = Math.Abs(retencion.MontoRetenidoBs);
        if (monto <= 0.005m)
            return new MotorAsientosResponse
            {
                Generada = false,
                Mensaje = "Sin montos que contabilizar.",
                Advertencia = "La retención de ISLR no tiene monto retenido."
            };

        var (lineas, faltantes) = await ConstruirLineasRetencionIslrAsync(retencion, monto, reverso: false);
        if (faltantes.Count > 0)
            return new MotorAsientosResponse
            {
                Generada = false,
                Mensaje = "Plan de cuentas incompleto.",
                Advertencia = $"No se encontraron activas en el plan de la empresa: {string.Join(", ", faltantes)}. " +
                    "Son cuentas base del asiento de la retención ISLR (proveedores o ISLR retenido por pagar): " +
                    "créelas o reactívelas en Contabilidad → Plan de Cuentas, o bien asígneles una cuenta distinta " +
                    "en 🧮 Conceptos → pestaña ⚙️ SISTEMA (ISLR_RETENCION) y vuelva a intentar."
            };

        var periodo = await BuscarPeriodoAbiertoAsync(retencion.EmpresaId, retencion.FechaRetencion);

        var origen = string.IsNullOrWhiteSpace(retencion.NumeroFactura) ? "(s/n)" : retencion.NumeroFactura;
        var conceptoTexto = $"RETENCIÓN ISLR {retencion.NumeroComprobante} ({retencion.CodigoConcepto ?? "S/COD"}) " +
                            $"{retencion.PorcentajeRetencion:0.##}% sobre factura {origen} — monto {monto:0.00} Bs.";
        var asiento = await _asientos.CrearAsientoAsync(new AsientoContable
        {
            EmpresaId = retencion.EmpresaId,
            PeriodoContableId = periodo.Id,
            NumeroComprobante = string.Empty,
            FechaComprobante = retencion.FechaRetencion,
            Concepto = conceptoTexto.Length > 500 ? conceptoTexto[..500] : conceptoTexto,
            TipoComprobante = "Diario",
            OrigenGeneracion = OrigenGeneracionAsiento.MotorFiscal,
            Estado = "Aprobado",
            UsuarioId = usuarioId,
            Detalles = lineas
        });

        // Vínculo retención ↔ comprobante (base de la idempotencia)
        retencion.AsientoContableId = asiento.Id;
        await _context.SaveChangesAsync();

        return new MotorAsientosResponse
        {
            Generada = true,
            AsientoId = asiento.Id,
            NumeroComprobante = asiento.NumeroComprobante,
            TotalDebe = monto,
            TotalHaber = monto,
            Mensaje = "Comprobante contable de la retención de ISLR generado."
        };
    }

    /// <summary>
    /// Comprobante de REVERSO de una retención de ISLR anulada: lados invertidos
    /// (Debe ISLR retenido por pagar | Haber Proveedores). Se genera una sola vez
    /// al anular (idempotencia por AsientoReversoId) y deja rastro contable del
    /// desconocimiento del retenido sin borrar el asiento original.
    /// </summary>
    public async Task<MotorAsientosResponse> GenerarAsientoReversoRetencionIslrAsync(RetencionIslrEmitida retencion, int usuarioId = 1)
    {
        if (retencion.AsientoReversoId.HasValue)
            return new MotorAsientosResponse
            {
                Generada = false,
                AsientoId = retencion.AsientoReversoId.Value,
                Mensaje = "La retención de ISLR ya tiene comprobante de reverso.",
                Advertencia = $"Ya reversado (asiento {retencion.AsientoReversoId.Value}): no se duplica el comprobante."
            };

        if (!retencion.AsientoContableId.HasValue)
            return new MotorAsientosResponse
            {
                Generada = false,
                Mensaje = "Sin asiento que reversar.",
                Advertencia = "La retención de ISLR no tenía comprobante contable: no hay nada que reversar."
            };

        var monto = Math.Abs(retencion.MontoRetenidoBs);
        if (monto <= 0.005m)
            return new MotorAsientosResponse
            {
                Generada = false,
                Mensaje = "Sin montos que reversar.",
                Advertencia = "La retención de ISLR no tiene monto retenido."
            };

        var (lineas, faltantes) = await ConstruirLineasRetencionIslrAsync(retencion, monto, reverso: true);
        if (faltantes.Count > 0)
            return new MotorAsientosResponse
            {
                Generada = false,
                Mensaje = "Plan de cuentas incompleto.",
                Advertencia = $"No se encontraron activas en el plan de la empresa: {string.Join(", ", faltantes)}. " +
                    "No se puede generar el reverso sin las cuentas base (proveedores o ISLR retenido por pagar)."
            };

        // REVERSO en el periodo de la RETENCIÓN (fecha ∈ periodo): el reverso
        // nace junto con la retención y afecta al mismo periodo mientras éste
        // siga ABIERTO. Sólo si ese periodo ya fue cerrado se recurre al
        // periodo abierto de HOY (el reverso siempre debe ser posible).
        var periodoReverso = await _context.BuscarPeriodoAbiertoAsync(retencion.EmpresaId, retencion.FechaRetencion);
        var fechaReverso = periodoReverso != null ? retencion.FechaRetencion : DateTime.Now;
        var periodo = await BuscarPeriodoAbiertoAsync(retencion.EmpresaId, fechaReverso);

        var origen = string.IsNullOrWhiteSpace(retencion.NumeroFactura) ? "(s/n)" : retencion.NumeroFactura;
        var conceptoTexto = $"REVERSO RETENCIÓN ISLR {retencion.NumeroComprobante} sobre factura {origen} — monto {monto:0.00} Bs.";
        var asiento = await _asientos.CrearAsientoAsync(new AsientoContable
        {
            EmpresaId = retencion.EmpresaId,
            PeriodoContableId = periodo.Id,
            NumeroComprobante = string.Empty,
            FechaComprobante = fechaReverso,
            Concepto = conceptoTexto.Length > 500 ? conceptoTexto[..500] : conceptoTexto,
            TipoComprobante = "Diario",
            OrigenGeneracion = OrigenGeneracionAsiento.MotorFiscal,
            Estado = "Aprobado",
            UsuarioId = usuarioId,
            Detalles = lineas
        });

        // Vínculo reverso ↔ retención (idempotencia del reverso)
        retencion.AsientoReversoId = asiento.Id;
        await _context.SaveChangesAsync();

        return new MotorAsientosResponse
        {
            Generada = true,
            AsientoId = asiento.Id,
            NumeroComprobante = asiento.NumeroComprobante,
            TotalDebe = monto,
            TotalHaber = monto,
            Mensaje = "Comprobante de reverso de la retención de ISLR generado."
        };
    }

    /// <summary>
    /// Partida doble del retenido ISLR: Debe Proveedores | Haber ISLR retenido
    /// por pagar (cuenta del concepto del catálogo ISLR; fallback clave SISTEMA
    /// ISLR_RETENCION → mapping global). Con `reverso` se invierten los lados.
    /// </summary>
    private async Task<(List<AsientoDetalle> Detalles, List<string> Faltantes)> ConstruirLineasRetencionIslrAsync(
        RetencionIslrEmitida retencion, decimal monto, bool reverso)
    {
        var faltantes = new List<string>();

        // Debe: Proveedores (el importe retenido reduce lo que se le paga).
        int? codigoProv = retencion.Compra?.CodigoProv ?? retencion.Gasto?.CodigoProv;
        if (!codigoProv.HasValue && retencion.CompraId.HasValue)
            codigoProv = await _context.Compras.AsNoTracking().Where(c => c.Id == retencion.CompraId.Value).Select(c => (int?)c.CodigoProv).FirstOrDefaultAsync();
        else if (!codigoProv.HasValue && retencion.GastoId.HasValue)
            codigoProv = await _context.Gastos.AsNoTracking().Where(g => g.Id == retencion.GastoId.Value).Select(g => (int?)g.CodigoProv).FirstOrDefaultAsync();

        var cuentaProveedores = await BuscarCuentaActivaAsync(retencion.EmpresaId,
            await ResolverCodigoCuentaProveedorAsync(retencion.EmpresaId, codigoProv), faltantes);

        // Haber: el pasivo «ISLR retenido por pagar». La CuentaContable del
        // concepto ISLR del catálogo ES ese pasivo (diseño del puente UI↔plan).
        string codigoIslr;
        if (retencion.ConceptoOperacionalId.HasValue)
        {
            var concepto = await _context.ConceptosOperacionales
                .AsNoTracking()
                .FirstOrDefaultAsync(c => c.Id == retencion.ConceptoOperacionalId.Value
                    && c.EmpresaId == retencion.EmpresaId
                    && c.TipoOperacion == "ISLR");
            codigoIslr = !string.IsNullOrWhiteSpace(concepto?.CuentaContable)
                ? concepto!.CuentaContable.Trim()
                : await ResolverCodigoCuentaIslrAsync(retencion.EmpresaId);
        }
        else
        {
            codigoIslr = await ResolverCodigoCuentaIslrAsync(retencion.EmpresaId);
        }
        var cuentaIslr = await BuscarCuentaActivaAsync(retencion.EmpresaId, codigoIslr, faltantes);

        if (cuentaProveedores == null || cuentaIslr == null)
            return (new List<AsientoDetalle>(), faltantes);

        var detalles = reverso
            ? new List<AsientoDetalle>
            {
                new() { CuentaContableId = cuentaIslr.Id, Debe = monto, Haber = 0m },
                new() { CuentaContableId = cuentaProveedores.Id, Debe = 0m, Haber = monto }
            }
            : new List<AsientoDetalle>
            {
                new() { CuentaContableId = cuentaProveedores.Id, Debe = monto, Haber = 0m },
                new() { CuentaContableId = cuentaIslr.Id, Debe = 0m, Haber = monto }
            };

        return (detalles, faltantes);
    }

    /// <summary>
    /// Comprobante de la RETENCIÓN DE IVA en compras de CONTADO (pago ya
    /// realizado): el efectivo salió por el total al registrar la compra
    /// (Haber Caja), por lo que emitir la retención re-clasifica lo retenido
    /// —que nunca salió de la caja— como pasivo hacia el SENIAT:
    /// Debe Caja | Haber «IVA Retenido por Entregar». Idempotencia por
    /// AsientoContableId de la retención.
    /// </summary>
    public async Task<MotorAsientosResponse> GenerarAsientoRetencionIvaContadoAsync(
        Compra compra, RetencionIvaEmitida retencion, int usuarioId = 1)
    {
        if (retencion.AsientoContableId.HasValue)
            return new MotorAsientosResponse
            {
                Generada = false,
                AsientoId = retencion.AsientoContableId.Value,
                Mensaje = "La retención de IVA ya tiene comprobante contable.",
                Advertencia = $"Ya contabilizada (asiento {retencion.AsientoContableId.Value}): no se duplica el comprobante."
            };

        if (retencion.Estado == "Anulada")
            return new MotorAsientosResponse
            {
                Generada = false,
                Mensaje = "Retención de IVA anulada.",
                Advertencia = "Las retenciones anuladas no se contabilizan."
            };

        if (compra.EsCredito)
            return new MotorAsientosResponse
            {
                Generada = false,
                Mensaje = "La factura es a CRÉDITO.",
                Advertencia = "En compras a crédito el asiento de la retención de IVA se genera al registrar el PAGO (💵 Registrar pago)."
            };

        if (!compra.AsientoContableId.HasValue)
            return new MotorAsientosResponse
            {
                Generada = false,
                Mensaje = "La factura aún no tiene comprobante contable.",
                Advertencia = "Contabilice primero la factura (botón 🧾) y luego pulse de nuevo para contabilizar la retención de IVA."
            };

        var monto = Math.Abs(retencion.MontoRetenidoBs);
        if (monto <= 0.005m)
            return new MotorAsientosResponse
            {
                Generada = false,
                Mensaje = "Sin montos que contabilizar.",
                Advertencia = "La retención de IVA no tiene monto retenido."
            };

        var faltantes = new List<string>();
        var cuentaCaja = await BuscarCuentaActivaAsync(compra.EmpresaId,
            await ResolverCodigoCuentaAsync(compra.EmpresaId, "CAJA_PRINCIPAL", _mapping.Caja), faltantes);
        var cuentaIvaRetenido = await BuscarCuentaActivaAsync(compra.EmpresaId,
            await ResolverCodigoCuentaAsync(compra.EmpresaId, "IVA_RETENCION", _mapping.IvaRetenidoPorEntregar), faltantes);

        if (faltantes.Count > 0)
            return new MotorAsientosResponse
            {
                Generada = false,
                Mensaje = "Plan de cuentas incompleto.",
                Advertencia = $"No se encontraron activas en el plan de la empresa: {string.Join(", ", faltantes)}. " +
                    "Son cuentas base del asiento de la retención de IVA (caja o IVA retenido por entregar): " +
                    "créelas o reactívelas en Contabilidad → Plan de Cuentas, o bien asígneles una cuenta distinta " +
                    "en 🧮 Conceptos → pestaña ⚙️ SISTEMA (IVA_RETENCION) y vuelva a intentar."
            };

        var periodo = await BuscarPeriodoAbiertoAsync(compra.EmpresaId, retencion.FechaRetencion);
        var numero = string.IsNullOrWhiteSpace(compra.NumeroFactura) ? "(s/n)" : compra.NumeroFactura;
        var concepto = $"RETENCIÓN IVA {retencion.NumeroComprobante} ({retencion.PorcentajeRetencion}%) sobre factura {numero} — monto {monto:0.00} Bs.";

        var asiento = await _asientos.CrearAsientoAsync(new AsientoContable
        {
            EmpresaId = compra.EmpresaId,
            PeriodoContableId = periodo.Id,
            NumeroComprobante = string.Empty,
            FechaComprobante = retencion.FechaRetencion,
            Concepto = concepto.Length > 500 ? concepto[..500] : concepto,
            TipoComprobante = "Diario",
            OrigenGeneracion = OrigenGeneracionAsiento.MotorFiscal,
            Estado = "Aprobado",
            UsuarioId = usuarioId,
            Detalles = new List<AsientoDetalle>
            {
                new() { CuentaContableId = cuentaCaja!.Id, Debe = monto, Haber = 0m },
                new() { CuentaContableId = cuentaIvaRetenido!.Id, Debe = 0m, Haber = monto }
            }
        });

        // Vínculo retención ↔ comprobante (base de la idempotencia)
        retencion.AsientoContableId = asiento.Id;
        await _context.SaveChangesAsync();

        return new MotorAsientosResponse
        {
            Generada = true,
            AsientoId = asiento.Id,
            NumeroComprobante = asiento.NumeroComprobante,
            TotalDebe = monto,
            TotalHaber = monto,
            Mensaje = "Comprobante contable de la retención de IVA generado (compra de contado)."
        };
    }

    /// <summary>
    /// Comprobante del PAGO de una factura de compra a CRÉDITO (retenciones
    /// «al momento del pago»): Debe Proveedores por la deuda neta (total −
    /// ISLR retenido, que ya se debitó en su propio asiento) | Haber Caja por
    /// el efectivo entregado | Haber «IVA Retenido por Entregar» por lo
    /// retenido al proveedor. Si la factura tiene una retención ISLR vigente
    /// sin contabilizar, se contabiliza PRIMERO (queda debida antes de pagar).
    /// Idempotencia por Compra.AsientoPagoId.
    /// </summary>
    public async Task<MotorAsientosResponse> GenerarAsientoPagoCompraAsync(Compra compra, DateTime fechaPago, int usuarioId = 1)
    {
        if (compra.IsAnulada)
            return new MotorAsientosResponse
            {
                Generada = false,
                Mensaje = "Compra anulada.",
                Advertencia = "Las compras anuladas no se registran como pagadas."
            };

        if (!compra.EsCredito)
            return new MotorAsientosResponse
            {
                Generada = false,
                Mensaje = "La factura es de CONTADO.",
                Advertencia = "No hay pago pendiente: en compras de contado la retención de IVA se contabiliza al emitirla (botón 🧾)."
            };

        if (compra.AsientoPagoId.HasValue)
            return new MotorAsientosResponse
            {
                Generada = false,
                AsientoId = compra.AsientoPagoId.Value,
                Mensaje = "La factura ya tiene su pago contabilizado.",
                Advertencia = $"Ya pagada (asiento {compra.AsientoPagoId.Value}): no se duplica el comprobante de pago."
            };

        if (!compra.AsientoContableId.HasValue)
            return new MotorAsientosResponse
            {
                Generada = false,
                Mensaje = "La factura aún no tiene comprobante contable.",
                Advertencia = "Contabilice primero la factura (botón 🧾) antes de registrar su pago."
            };

        // Retenciones VIGENTES del documento (trackeadas: al final se vincula el
        // asiento de pago a la retención IVA y se guarda el ISLR contabilizado).
        var retencionIva = await _context.RetencionesIvaEmitidas
            .FirstOrDefaultAsync(r => r.CompraId == compra.Id && r.Estado == "Emitida");
        var retencionIslr = await _context.RetencionesIslrEmitidas
            .FirstOrDefaultAsync(r => r.CompraId == compra.Id && r.Estado == "Emitida");

        // Montos del documento en BOLÍVARES (verdad congelada *MonedaExt).
        var tasaCompra = compra.TasaDeCambio > 0 ? compra.TasaDeCambio : 1m;
        var total = MontoBs(compra.TotalMonedaExt, compra.TotalMonedaBase, tasaCompra);
        if (total <= 0.005m)
            return new MotorAsientosResponse
            {
                Generada = false,
                Mensaje = "Sin montos que contabilizar.",
                Advertencia = "La factura no tiene total."
            };

        var islrRetenido = retencionIslr != null ? Math.Abs(retencionIslr.MontoRetenidoBs) : 0m;
        var ivaRetenido = retencionIva != null ? Math.Abs(retencionIva.MontoRetenidoBs) : 0m;
        // Blindaje: lo retenido nunca puede superar la deuda de la factura.
        if (islrRetenido > total) islrRetenido = total;
        if (ivaRetenido > total - islrRetenido) ivaRetenido = total - islrRetenido;
        var efectivo = Math.Round(total - islrRetenido - ivaRetenido, 2);
        var deudaProveedores = Math.Round(total - islrRetenido, 2);

        // La retención ISLR del documento debe estar contabilizada ANTES de
        // pagar (su asiento ya debitó Proveedores por lo retenido); si aún no
        // lo está, se genera aquí (idempotente) y sólo se aborta si falla.
        if (retencionIslr != null && !retencionIslr.AsientoContableId.HasValue)
        {
            var rIslr = await GenerarAsientoRetencionIslrAsync(retencionIslr, usuarioId);
            if (!rIslr.Generada)
                return new MotorAsientosResponse
                {
                    Generada = false,
                    Mensaje = "No se pudo contabilizar la retención de ISLR de la factura (requisito previo del pago).",
                    Advertencia = rIslr.Advertencia ?? rIslr.Mensaje
                };
        }

        var faltantes = new List<string>();
        var cuentaProveedores = await BuscarCuentaActivaAsync(compra.EmpresaId,
            await ResolverCodigoCuentaProveedorAsync(compra.EmpresaId, compra.CodigoProv), faltantes);
        var cuentaCaja = await BuscarCuentaActivaAsync(compra.EmpresaId,
            await ResolverCodigoCuentaAsync(compra.EmpresaId, "CAJA_PRINCIPAL", _mapping.Caja), faltantes);
        var cuentaIvaRetenido = ivaRetenido > 0.005m
            ? await BuscarCuentaActivaAsync(compra.EmpresaId,
                await ResolverCodigoCuentaAsync(compra.EmpresaId, "IVA_RETENCION", _mapping.IvaRetenidoPorEntregar), faltantes)
            : null;

        if (faltantes.Count > 0)
            return new MotorAsientosResponse
            {
                Generada = false,
                Mensaje = "Plan de cuentas incompleto.",
                Advertencia = $"No se encontraron activas en el plan de la empresa: {string.Join(", ", faltantes)}. " +
                    "Son cuentas base del asiento de pago (proveedores, caja o IVA retenido por entregar): " +
                    "créelas o reactívelas en Contabilidad → Plan de Cuentas, o bien asígneles una cuenta distinta " +
                    "en 🧮 Conceptos → pestaña ⚙️ SISTEMA y vuelva a intentar."
            };

        var periodo = await BuscarPeriodoAbiertoAsync(compra.EmpresaId, fechaPago);

        var lineas = new List<AsientoDetalle>();
        if (deudaProveedores > 0.005m)
            lineas.Add(new AsientoDetalle { CuentaContableId = cuentaProveedores!.Id, Debe = deudaProveedores, Haber = 0m });
        if (efectivo > 0.005m)
            lineas.Add(new AsientoDetalle { CuentaContableId = cuentaCaja!.Id, Debe = 0m, Haber = efectivo });
        if (ivaRetenido > 0.005m)
            lineas.Add(new AsientoDetalle { CuentaContableId = cuentaIvaRetenido!.Id, Debe = 0m, Haber = ivaRetenido });

        if (lineas.Count == 0 || Math.Abs(lineas.Sum(l => l.Debe) - lineas.Sum(l => l.Haber)) > 0.005m)
            return new MotorAsientosResponse
            {
                Generada = false,
                Mensaje = "Los montos del pago no cuadran.",
                Advertencia = "Total − ISLR − IVA retenido no forma partida doble válida. Verifique las retenciones emitidas de la factura."
            };

        var numero = string.IsNullOrWhiteSpace(compra.NumeroFactura) ? "(s/n)" : compra.NumeroFactura;
        var concepto = $"PAGO COMPRA {numero} — efectivo {efectivo:0.00}" +
            (ivaRetenido > 0 ? $" + IVA retenido {ivaRetenido:0.00}" : string.Empty) +
            (islrRetenido > 0 ? $" + ISLR retenido {islrRetenido:0.00}" : string.Empty) +
            $" (total {total:0.00} Bs.)";

        var asiento = await _asientos.CrearAsientoAsync(new AsientoContable
        {
            EmpresaId = compra.EmpresaId,
            PeriodoContableId = periodo.Id,
            NumeroComprobante = string.Empty,
            FechaComprobante = fechaPago,
            Concepto = concepto.Length > 500 ? concepto[..500] : concepto,
            TipoComprobante = "Diario",
            OrigenGeneracion = OrigenGeneracionAsiento.MotorFiscal,
            Estado = "Aprobado",
            UsuarioId = usuarioId,
            Detalles = lineas
        });

        // Vínculos: pago de la compra (idempotencia) y retención IVA contabilizada.
        compra.AsientoPagoId = asiento.Id;
        compra.FechaPago = fechaPago;
        if (retencionIva != null)
            retencionIva.AsientoContableId = asiento.Id;
        await _context.SaveChangesAsync();

        return new MotorAsientosResponse
        {
            Generada = true,
            AsientoId = asiento.Id,
            NumeroComprobante = asiento.NumeroComprobante,
            TotalDebe = deudaProveedores,
            TotalHaber = deudaProveedores,
            Mensaje = $"Comprobante de pago de la factura {numero} generado (efectivo {efectivo:0.00} + IVA retenido {ivaRetenido:0.00} Bs.)."
        };
    }

    /// <summary>
    /// Monto del comprobante en BOLÍVARES (moneda legal del libro contable,
    /// exigida por la normativa venezolana): lee el valor congelado en
    /// *MonedaExt; si el documento es legado sin dualidad fiscal, lo deriva de
    /// la moneda base × tasa del documento (redondeo comercial a 2 decimales).
    /// </summary>
    /// <summary>
    /// Comprobante del ABONO a una cuenta por cobrar: SOLO asiento financiero
    /// Debe Banco/Caja | Haber CXC_CLIENTES. No toca cuentas de ingreso ni el
    /// Libro de Ventas (el ingreso ya quedo al contabilizar la venta).
    /// </summary>
    public async Task<MotorAsientosResponse> GenerarAsientoAbonoCxcAsync(
        CuentaPorCobrar cuenta, decimal montoBs, int? cuentaBancoCajaId, DateTime fecha, int usuarioId = 1)
    {
        montoBs = Math.Abs(montoBs);
        if (montoBs <= 0.005m)
            return new MotorAsientosResponse { Generada = false, Mensaje = "Sin monto que contabilizar." };

        var faltantes = new List<string>();

        var codigoCxc = await ResolverCodigoCuentaAsync(cuenta.EmpresaId, "CXC_CLIENTES", _mapping.CuentasPorCobrar);
        var cuentaCxc = await BuscarCuentaActivaAsync(cuenta.EmpresaId, codigoCxc, faltantes);

        CuentaContable? cuentaDebe = null;
        if (cuentaBancoCajaId.HasValue)
        {
            cuentaDebe = await _context.CuentasContables
                .AsNoTracking()
                .FirstOrDefaultAsync(c => c.Id == cuentaBancoCajaId.Value && c.EmpresaId == cuenta.EmpresaId);
            if (cuentaDebe != null && (!cuentaDebe.Activa || !cuentaDebe.EsMovimiento))
            {
                faltantes.Add(cuentaDebe.CodigoCuenta + " - no es una cuenta de movimiento");
                cuentaDebe = null;
            }
        }
        if (cuentaDebe == null)
            cuentaDebe = await BuscarCuentaActivaAsync(cuenta.EmpresaId,
                await ResolverCodigoCuentaAsync(cuenta.EmpresaId, "CAJA_PRINCIPAL", _mapping.Caja), faltantes);

        if (cuentaCxc == null || cuentaDebe == null)
            return new MotorAsientosResponse
            {
                Generada = false,
                Mensaje = "Plan de cuentas incompleto.",
                Advertencia = "No se encontro la cuenta CXC_CLIENTES o la cuenta de caja/banco activa: " + string.Join(", ", faltantes)
            };

        var periodo = await BuscarPeriodoAbiertoAsync(cuenta.EmpresaId, fecha);

        var asiento = await _asientos.CrearAsientoAsync(new AsientoContable
        {
            EmpresaId = cuenta.EmpresaId,
            PeriodoContableId = periodo.Id,
            NumeroComprobante = string.Empty,
            FechaComprobante = fecha,
            Concepto = "ABONO CXC #" + cuenta.Id + " monto " + Math.Round(montoBs, 2).ToString() + " Bs.",
            TipoComprobante = "Diario",
            OrigenGeneracion = OrigenGeneracionAsiento.MotorFiscal,
            Estado = "Aprobado",
            UsuarioId = usuarioId,
            Detalles = new List<AsientoDetalle>
            {
                new() { CuentaContableId = cuentaDebe.Id, Debe = montoBs, Haber = 0m },
                new() { CuentaContableId = cuentaCxc.Id, Debe = 0m, Haber = montoBs }
            }
        });

        return new MotorAsientosResponse
        {
            Generada = true,
            AsientoId = asiento.Id,
            NumeroComprobante = asiento.NumeroComprobante,
            TotalDebe = montoBs,
            TotalHaber = montoBs,
            Mensaje = "Comprobante contable del abono CXC generado."
        };
    }

    /// <summary>
    /// Comprobante compuesto de ABONO a CXC con RETENCIÓN DE IVA recibida de cliente/aseguradora:
    /// Debe Banco/Caja (montoEfectivoBancoBs) + Debe IVA_RETENIDO_CLIENTES (montoRetencionIvaBs) |
    /// Haber CXC_CLIENTES (montoEfectivoBancoBs + montoRetencionIvaBs).
    /// </summary>
    public async Task<MotorAsientosResponse> GenerarAsientoAbonoCxcConRetencionAsync(
        CuentaPorCobrar cuenta,
        decimal montoEfectivoBancoBs,
        decimal montoRetencionIvaBs,
        int? cuentaBancoCajaId,
        DateTime fecha,
        string? numeroComprobanteRetencion,
        int usuarioId = 1)
    {
        montoEfectivoBancoBs = Math.Round(Math.Abs(montoEfectivoBancoBs), 2, MidpointRounding.AwayFromZero);
        montoRetencionIvaBs = Math.Round(Math.Abs(montoRetencionIvaBs), 2, MidpointRounding.AwayFromZero);
        if (montoRetencionIvaBs <= 0.005m)
            return await GenerarAsientoAbonoCxcAsync(cuenta, montoEfectivoBancoBs, cuentaBancoCajaId, fecha, usuarioId);

        var totalHaber = Math.Round(montoEfectivoBancoBs + montoRetencionIvaBs, 2, MidpointRounding.AwayFromZero);
        if (totalHaber <= 0.005m)
            return new MotorAsientosResponse { Generada = false, Mensaje = "Sin monto que contabilizar." };

        var faltantes = new List<string>();
        var codigoCxc = await ResolverCodigoCuentaAsync(cuenta.EmpresaId, "CXC_CLIENTES", _mapping.CuentasPorCobrar);
        var cuentaCxc = await BuscarCuentaActivaAsync(cuenta.EmpresaId, codigoCxc, faltantes);

        var codigoIvaRetClientes = await ResolverCodigoCuentaAsync(cuenta.EmpresaId, "IVA_RETENIDO_CLIENTES", _mapping.IvaRetenidoClientes);
        var cuentaIvaRet = await BuscarCuentaActivaAsync(cuenta.EmpresaId, codigoIvaRetClientes, faltantes);

        CuentaContable? cuentaDebeBanco = null;
        if (montoEfectivoBancoBs > 0.005m)
        {
            if (cuentaBancoCajaId.HasValue)
            {
                cuentaDebeBanco = await _context.CuentasContables
                    .AsNoTracking()
                    .FirstOrDefaultAsync(c => c.Id == cuentaBancoCajaId.Value && c.EmpresaId == cuenta.EmpresaId);
                if (cuentaDebeBanco != null && (!cuentaDebeBanco.Activa || !cuentaDebeBanco.EsMovimiento))
                {
                    faltantes.Add(cuentaDebeBanco.CodigoCuenta + " - no es una cuenta de movimiento");
                    cuentaDebeBanco = null;
                }
            }
            if (cuentaDebeBanco == null)
            {
                cuentaDebeBanco = await BuscarCuentaActivaAsync(cuenta.EmpresaId,
                    await ResolverCodigoCuentaAsync(cuenta.EmpresaId, "CAJA_PRINCIPAL", _mapping.Caja), faltantes);
            }
        }

        if (cuentaCxc == null || cuentaIvaRet == null || (montoEfectivoBancoBs > 0.005m && cuentaDebeBanco == null) || faltantes.Count > 0)
        {
            return new MotorAsientosResponse
            {
                Generada = false,
                Mensaje = "Plan de cuentas incompleto.",
                Advertencia = $"No se encontraron activas en el plan de la empresa: {string.Join(", ", faltantes)}. " +
                    "Verifique CXC_CLIENTES, CAJA_PRINCIPAL y IVA_RETENIDO_CLIENTES en 🧮 Conceptos → pestaña ⚙️ SISTEMA."
            };
        }

        var periodo = await BuscarPeriodoAbiertoAsync(cuenta.EmpresaId, fecha);
        var detalles = new List<AsientoDetalle>();
        if (montoEfectivoBancoBs > 0.005m && cuentaDebeBanco != null)
            detalles.Add(new AsientoDetalle { CuentaContableId = cuentaDebeBanco.Id, Debe = montoEfectivoBancoBs, Haber = 0m });

        detalles.Add(new AsientoDetalle { CuentaContableId = cuentaIvaRet.Id, Debe = montoRetencionIvaBs, Haber = 0m });
        detalles.Add(new AsientoDetalle { CuentaContableId = cuentaCxc.Id, Debe = 0m, Haber = totalHaber });

        var compRef = string.IsNullOrWhiteSpace(numeroComprobanteRetencion) ? "S/N" : numeroComprobanteRetencion.Trim();
        var concepto = $"ABONO CXC #{cuenta.Id} + RET. IVA {compRef} (Efec/Bco {montoEfectivoBancoBs:0.00} + Ret {montoRetencionIvaBs:0.00} Bs.)";
        var asiento = await _asientos.CrearAsientoAsync(new AsientoContable
        {
            EmpresaId = cuenta.EmpresaId,
            PeriodoContableId = periodo.Id,
            NumeroComprobante = string.Empty,
            FechaComprobante = fecha,
            Concepto = concepto.Length > 500 ? concepto[..500] : concepto,
            TipoComprobante = "Diario",
            OrigenGeneracion = OrigenGeneracionAsiento.MotorFiscal,
            Estado = "Aprobado",
            UsuarioId = usuarioId,
            Detalles = detalles
        });

        return new MotorAsientosResponse
        {
            Generada = true,
            AsientoId = asiento.Id,
            NumeroComprobante = asiento.NumeroComprobante,
            TotalDebe = totalHaber,
            TotalHaber = totalHaber,
            Mensaje = "Comprobante contable del abono CXC con retención de IVA generado."
        };
    }

    /// <summary>
    /// Comprobante contable idempotente de una RETENCIÓN DE IVA RECIBIDA DE CLIENTE (perfil CONTABLE):
    /// Debe IVA_RETENIDO_CLIENTES (1.1.x) | Haber CXC_CLIENTES o CAJA_PRINCIPAL.
    /// Fecha del asiento = FechaRecepcion (período donde surte efecto fiscal).
    /// </summary>
    public async Task<MotorAsientosResponse> GenerarAsientoRetencionIvaRecibidaAsync(
        RetencionIvaRecibida retencion, string? contrapartidaClave = null, int usuarioId = 1)
    {
        if (retencion.AsientoContableId.HasValue)
        {
            return new MotorAsientosResponse
            {
                Generada = false,
                AsientoId = retencion.AsientoContableId.Value,
                Mensaje = "La retención ya tiene comprobante contable.",
                Advertencia = $"Ya contabilizada (asiento {retencion.AsientoContableId.Value}): no se duplica el comprobante."
            };
        }

        if (string.Equals(retencion.Estado, "Anulada", StringComparison.OrdinalIgnoreCase))
        {
            return new MotorAsientosResponse
            {
                Generada = false,
                Mensaje = "Retención anulada.",
                Advertencia = "Las retenciones anuladas no se contabilizan."
            };
        }

        var monto = Math.Round(Math.Abs(retencion.MontoTotalRetenidoBs), 2, MidpointRounding.AwayFromZero);
        if (monto <= 0.005m)
        {
            return new MotorAsientosResponse
            {
                Generada = false,
                Mensaje = "Sin montos que contabilizar.",
                Advertencia = "La retención de IVA recibida no tiene monto retenido."
            };
        }

        var faltantes = new List<string>();
        var codigoIvaRet = await ResolverCodigoCuentaAsync(
            retencion.EmpresaId, "IVA_RETENIDO_CLIENTES", _mapping.IvaRetenidoClientes);
        var cuentaIvaRet = await BuscarCuentaActivaAsync(retencion.EmpresaId, codigoIvaRet, faltantes);

        var claveHaber = string.IsNullOrWhiteSpace(contrapartidaClave)
            ? retencion.CuentaContrapartidaClave
            : contrapartidaClave;
        var usaCaja = string.Equals(claveHaber?.Trim(), "CAJA_PRINCIPAL", StringComparison.OrdinalIgnoreCase);

        var codigoHaber = usaCaja
            ? await ResolverCodigoCuentaAsync(retencion.EmpresaId, "CAJA_PRINCIPAL", _mapping.Caja)
            : await ResolverCodigoCuentaAsync(retencion.EmpresaId, "CXC_CLIENTES", _mapping.CuentasPorCobrar);
        var cuentaHaber = await BuscarCuentaActivaAsync(retencion.EmpresaId, codigoHaber, faltantes);

        if (cuentaIvaRet == null || cuentaHaber == null || faltantes.Count > 0)
        {
            return new MotorAsientosResponse
            {
                Generada = false,
                Mensaje = "Plan de cuentas incompleto.",
                Advertencia = $"No se encontraron activas en el plan de la empresa: {string.Join(", ", faltantes)}. " +
                    "Son cuentas base del asiento de retención de IVA recibida (IVA_RETENIDO_CLIENTES y " +
                    (usaCaja ? "CAJA_PRINCIPAL" : "CXC_CLIENTES") +
                    "): créelas o reactívelas en Contabilidad → Plan de Cuentas, o asígnelas en 🧮 Conceptos → pestaña ⚙️ SISTEMA."
            };
        }

        var periodo = await BuscarPeriodoAbiertoAsync(retencion.EmpresaId, retencion.FechaRecepcion);
        var facturasTxt = retencion.Detalles != null && retencion.Detalles.Count > 0
            ? string.Join(", ", retencion.Detalles.Select(d => d.NumeroFacturaAfectada).Distinct())
            : "S/N";
        var conceptoTexto = $"RETENCIÓN IVA RECIBIDA {retencion.NumeroComprobante} sobre Fact(s). {facturasTxt} — monto {monto:0.00} Bs.";

        var asiento = await _asientos.CrearAsientoAsync(new AsientoContable
        {
            EmpresaId = retencion.EmpresaId,
            PeriodoContableId = periodo.Id,
            NumeroComprobante = string.Empty,
            FechaComprobante = retencion.FechaRecepcion,
            Concepto = conceptoTexto.Length > 500 ? conceptoTexto[..500] : conceptoTexto,
            TipoComprobante = "Diario",
            OrigenGeneracion = OrigenGeneracionAsiento.MotorFiscal,
            Estado = "Aprobado",
            UsuarioId = usuarioId,
            Detalles = new List<AsientoDetalle>
            {
                new() { CuentaContableId = cuentaIvaRet.Id, Debe = monto, Haber = 0m },
                new() { CuentaContableId = cuentaHaber.Id, Debe = 0m, Haber = monto }
            }
        });

        retencion.CuentaContrapartidaClave = usaCaja ? "CAJA_PRINCIPAL" : "CXC_CLIENTES";
        retencion.AsientoContableId = asiento.Id;
        await _context.SaveChangesAsync();

        return new MotorAsientosResponse
        {
            Generada = true,
            AsientoId = asiento.Id,
            NumeroComprobante = asiento.NumeroComprobante,
            TotalDebe = monto,
            TotalHaber = monto,
            Mensaje = "Comprobante contable de la retención de IVA recibida generado."
        };
    }

    /// <summary>
    /// Reverso contable al anular una retención de IVA recibida contabilizada.
    /// </summary>
    public async Task<MotorAsientosResponse> GenerarAsientoReversoRetencionIvaRecibidaAsync(
        RetencionIvaRecibida retencion, int usuarioId = 1)
    {
        if (retencion.AsientoReversoId.HasValue)
        {
            return new MotorAsientosResponse
            {
                Generada = false,
                AsientoId = retencion.AsientoReversoId.Value,
                Mensaje = "La retención ya tiene comprobante de reverso."
            };
        }

        if (!retencion.AsientoContableId.HasValue)
        {
            return new MotorAsientosResponse
            {
                Generada = false,
                Mensaje = "Sin asiento que reversar."
            };
        }

        var original = await _context.AsientosContables
            .Include(a => a.Detalles)
            .AsNoTracking()
            .FirstOrDefaultAsync(a => a.Id == retencion.AsientoContableId.Value && a.EmpresaId == retencion.EmpresaId);

        if (original == null || original.Detalles == null || original.Detalles.Count == 0)
        {
            return new MotorAsientosResponse
            {
                Generada = false,
                Mensaje = "No se encontró el asiento original para reversar."
            };
        }

        var periodoRecepcion = await _context.BuscarPeriodoAbiertoAsync(retencion.EmpresaId, retencion.FechaRecepcion);
        var fechaReverso = periodoRecepcion != null ? retencion.FechaRecepcion : DateHelper.GetVenezuelaTime();
        var periodo = await BuscarPeriodoAbiertoAsync(retencion.EmpresaId, fechaReverso);
        var fechaAsiento = ValidacionPeriodoFiscal.FechaDentroDelPeriodo(fechaReverso, periodo);

        var detallesReverso = original.Detalles.Select(d => new AsientoDetalle
        {
            CuentaContableId = d.CuentaContableId,
            Debe = d.Haber,
            Haber = d.Debe
        }).ToList();

        var totalDebe = detallesReverso.Sum(d => d.Debe);
        var totalHaber = detallesReverso.Sum(d => d.Haber);

        var asiento = await _asientos.CrearAsientoAsync(new AsientoContable
        {
            EmpresaId = retencion.EmpresaId,
            PeriodoContableId = periodo.Id,
            NumeroComprobante = string.Empty,
            FechaComprobante = fechaAsiento,
            Concepto = $"REVERSO RETENCIÓN IVA RECIBIDA {retencion.NumeroComprobante} (Comp. {original.NumeroComprobante})",
            TipoComprobante = "Diario",
            OrigenGeneracion = OrigenGeneracionAsiento.MotorFiscal,
            Estado = "Aprobado",
            UsuarioId = usuarioId,
            Detalles = detallesReverso
        });

        retencion.AsientoReversoId = asiento.Id;
        await _context.SaveChangesAsync();

        return new MotorAsientosResponse
        {
            Generada = true,
            AsientoId = asiento.Id,
            NumeroComprobante = asiento.NumeroComprobante,
            TotalDebe = totalDebe,
            TotalHaber = totalHaber,
            Mensaje = "Comprobante de reverso generado."
        };
    }

    /// <summary>
    /// Comprobante de ABONO/PAGO a Cuenta por Pagar (Proveedores):
    /// Debe PROVEEDORES | Haber Banco/Caja.
    /// </summary>
    /// <summary>
    /// Asiento puente Caja -> Banco al liquidar lotes de Punto de Venta, Pago Móvil,
    /// Zelle o depósitos de efectivo: Debe Banco (1.1.1.2.*) [+ Debe Comisión] | Haber Caja (1.1.1.1.01).
    /// </summary>
    public async Task<MotorAsientosResponse> GenerarAsientoLiquidacionCajaBancoAsync(
        int empresaId,
        CuentaBancaria bancoDestino,
        int? cuentaCajaOrigenId,
        decimal montoBrutoCajaBs,
        decimal montoNetoBancoBs,
        decimal comisionBancariaBs,
        int? cuentaComisionId,
        DateTime fecha,
        string? referencia,
        string concepto,
        int usuarioId = 1,
        decimal retencionIslrPosBs = 0m,
        int? cuentaIslrPosId = null)
    {
        montoBrutoCajaBs = Math.Round(Math.Abs(montoBrutoCajaBs), 2, MidpointRounding.AwayFromZero);
        montoNetoBancoBs = Math.Round(Math.Abs(montoNetoBancoBs), 2, MidpointRounding.AwayFromZero);
        comisionBancariaBs = Math.Round(Math.Abs(comisionBancariaBs), 2, MidpointRounding.AwayFromZero);
        retencionIslrPosBs = Math.Round(Math.Abs(retencionIslrPosBs), 2, MidpointRounding.AwayFromZero);

        if (montoBrutoCajaBs <= 0.005m)
            return new MotorAsientosResponse { Generada = false, Mensaje = "Sin monto que contabilizar." };

        var faltantes = new List<string>();
        var cuentaBanco = await _context.CuentasContables
            .AsNoTracking()
            .FirstOrDefaultAsync(c => c.Id == bancoDestino.CuentaContableId && c.EmpresaId == empresaId);
        if (cuentaBanco == null || !cuentaBanco.Activa || !cuentaBanco.EsMovimiento)
            faltantes.Add("Cuenta bancaria vinculada");

        CuentaContable? cuentaCaja = null;
        if (cuentaCajaOrigenId.HasValue && cuentaCajaOrigenId.Value > 0)
        {
            cuentaCaja = await _context.CuentasContables
                .AsNoTracking()
                .FirstOrDefaultAsync(c => c.Id == cuentaCajaOrigenId.Value && c.EmpresaId == empresaId);
            if (cuentaCaja != null && (!cuentaCaja.Activa || !cuentaCaja.EsMovimiento))
                cuentaCaja = null;
        }
        if (cuentaCaja == null)
        {
            cuentaCaja = await BuscarCuentaActivaAsync(empresaId,
                await ResolverCodigoCuentaAsync(empresaId, "CAJA_PRINCIPAL", _mapping.Caja), faltantes);
        }

        CuentaContable? cuentaComision = null;
        if (comisionBancariaBs > 0.005m)
        {
            if (cuentaComisionId.HasValue && cuentaComisionId.Value > 0)
            {
                cuentaComision = await _context.CuentasContables
                    .AsNoTracking()
                    .FirstOrDefaultAsync(c => c.Id == cuentaComisionId.Value && c.EmpresaId == empresaId);
            }
            if (cuentaComision == null || !cuentaComision.Activa || !cuentaComision.EsMovimiento)
            {
                var codigoComision = await ResolverCodigoCuentaAsync(empresaId, "COMISIONES_BANCARIAS", _mapping.ComisionesBancarias);
                cuentaComision = await _context.CuentasContables
                    .AsNoTracking()
                    .FirstOrDefaultAsync(c => c.EmpresaId == empresaId && c.CodigoCuenta == codigoComision && c.Activa && c.EsMovimiento);
            }
            if (cuentaComision == null || !cuentaComision.Activa || !cuentaComision.EsMovimiento)
                cuentaComision = await BuscarCuentaActivaAsync(empresaId, _mapping.Gastos, faltantes);
        }

        CuentaContable? cuentaIslrPos = null;
        if (retencionIslrPosBs > 0.005m)
        {
            if (cuentaIslrPosId.HasValue && cuentaIslrPosId.Value > 0)
            {
                cuentaIslrPos = await _context.CuentasContables
                    .AsNoTracking()
                    .FirstOrDefaultAsync(c => c.Id == cuentaIslrPosId.Value && c.EmpresaId == empresaId);
            }
            if (cuentaIslrPos == null || !cuentaIslrPos.Activa || !cuentaIslrPos.EsMovimiento)
            {
                cuentaIslrPos = await BuscarCuentaActivaAsync(empresaId,
                    await ResolverCodigoCuentaAsync(empresaId, "RETENCION_ISLR_POS", _mapping.RetencionIslrPos), faltantes);
            }
        }

        if (cuentaBanco == null || cuentaCaja == null || faltantes.Count > 0)
        {
            return new MotorAsientosResponse
            {
                Generada = false,
                Mensaje = "Plan de cuentas incompleto.",
                Advertencia = "Faltan cuentas contables para liquidar caja a banco: " + string.Join(", ", faltantes)
            };
        }

        var periodo = await BuscarPeriodoAbiertoAsync(empresaId, fecha);
        var refTxt = referencia ?? string.Empty;

        var totalDebe = montoNetoBancoBs + comisionBancariaBs + retencionIslrPosBs;
        if (Math.Abs(totalDebe - montoBrutoCajaBs) > 0.01m)
        {
            return new MotorAsientosResponse
            {
                Generada = false,
                Mensaje = "El monto neto en banco más la comisión y retención ISLR debe cuadrar con el monto bruto de caja.",
                Advertencia = $"Descuadre Caja→Banco: Neto ({montoNetoBancoBs:0.00}) + Comisión ({comisionBancariaBs:0.00}) + ISLR POS ({retencionIslrPosBs:0.00}) != Caja ({montoBrutoCajaBs:0.00})."
            };
        }

        var detalles = new List<AsientoDetalle>();
        if (montoNetoBancoBs > 0.005m)
            detalles.Add(new AsientoDetalle { CuentaContableId = cuentaBanco.Id, Debe = montoNetoBancoBs, Haber = 0m, Referencia = refTxt });
        if (retencionIslrPosBs > 0.005m && cuentaIslrPos != null)
            detalles.Add(new AsientoDetalle { CuentaContableId = cuentaIslrPos.Id, Debe = retencionIslrPosBs, Haber = 0m, Referencia = refTxt });
        if (comisionBancariaBs > 0.005m && cuentaComision != null)
            detalles.Add(new() { CuentaContableId = cuentaComision.Id, Debe = comisionBancariaBs, Haber = 0m, Referencia = refTxt });

        detalles.Add(new() { CuentaContableId = cuentaCaja.Id, Debe = 0m, Haber = totalDebe, Referencia = refTxt });

        var asiento = await _asientos.CrearAsientoAsync(new AsientoContable
        {
            EmpresaId = empresaId,
            PeriodoContableId = periodo.Id,
            NumeroComprobante = string.Empty,
            FechaComprobante = fecha,
            Concepto = concepto.Length > 500 ? concepto[..500] : concepto,
            TipoComprobante = "Diario",
            OrigenGeneracion = OrigenGeneracionAsiento.MotorFiscal,
            Estado = "Aprobado",
            UsuarioId = usuarioId,
            Detalles = detalles
        });

        return new MotorAsientosResponse
        {
            Generada = true,
            AsientoId = asiento.Id,
            NumeroComprobante = asiento.NumeroComprobante,
            TotalDebe = totalDebe,
            TotalHaber = totalDebe,
            Mensaje = "Asiento Caja → Banco generado correctamente."
        };
    }

    /// <summary>
    /// Contabiliza un anticipo o depósito previo de paciente:
    /// Debe: Banco Destino (si es directo sin caja abierta) o Caja Puente / Principal |
    /// Haber: Anticipos de Pacientes (pasivo congelado a la tasa BCV del depósito).
    /// </summary>
    public async Task<MotorAsientosResponse> GenerarAsientoAnticipoPacienteAsync(
        AnticipoPaciente anticipo,
        int usuarioId = 1,
        int? cuentaCajaEspecificaId = null)
    {
        var tasa = anticipo.TasaDeCambio > 0m ? anticipo.TasaDeCambio : 1m;
        var montoBs = anticipo.MontoVES > 0m
            ? Math.Round(anticipo.MontoVES, 2, MidpointRounding.AwayFromZero)
            : Math.Round(anticipo.MontoUSD * tasa, 2, MidpointRounding.AwayFromZero);

        if (montoBs <= 0.005m)
            return new MotorAsientosResponse { Generada = false, Mensaje = "Anticipo sin monto en Bs para contabilizar." };

        var faltantes = new List<string>();
        CuentaContable? cuentaDebe = null;

        if (!anticipo.CajaSesionId.HasValue && anticipo.CuentaBancariaId.HasValue)
        {
            var banco = await _context.CuentasBancarias
                .AsNoTracking()
                .FirstOrDefaultAsync(b => b.Id == anticipo.CuentaBancariaId.Value && b.EmpresaId == anticipo.EmpresaId);
            if (banco != null)
            {
                cuentaDebe = await _context.CuentasContables
                    .AsNoTracking()
                    .FirstOrDefaultAsync(c => c.Id == banco.CuentaContableId && c.EmpresaId == anticipo.EmpresaId);
            }
        }

        if ((cuentaDebe == null || !cuentaDebe.Activa || !cuentaDebe.EsMovimiento)
            && cuentaCajaEspecificaId.HasValue && cuentaCajaEspecificaId.Value > 0)
        {
            cuentaDebe = await _context.CuentasContables
                .AsNoTracking()
                .FirstOrDefaultAsync(c => c.Id == cuentaCajaEspecificaId.Value && c.EmpresaId == anticipo.EmpresaId);
        }

        if (cuentaDebe == null || !cuentaDebe.Activa || !cuentaDebe.EsMovimiento)
        {
            cuentaDebe = await BuscarCuentaActivaAsync(anticipo.EmpresaId,
                await ResolverCodigoCuentaAsync(anticipo.EmpresaId, "CAJA_PRINCIPAL", _mapping.Caja), faltantes);
        }

        var cuentaHaber = await BuscarCuentaActivaAsync(anticipo.EmpresaId,
            await ResolverCodigoCuentaAsync(anticipo.EmpresaId, "ANTICIPOS_PACIENTES", _mapping.AnticiposPacientes), faltantes);

        if (cuentaDebe == null || cuentaHaber == null || faltantes.Count > 0)
        {
            return new MotorAsientosResponse
            {
                Generada = false,
                Mensaje = "Plan de cuentas incompleto para anticipo de paciente.",
                Advertencia = "Faltan cuentas contables para anticipo: " + string.Join(", ", faltantes)
            };
        }

        var periodo = await BuscarPeriodoAbiertoAsync(anticipo.EmpresaId, anticipo.Fecha);
        var refTxt = string.IsNullOrWhiteSpace(anticipo.Referencia) ? $"ANT-{anticipo.Id}" : anticipo.Referencia.Trim();
        var concepto = $"Anticipo paciente ({anticipo.Departamento}) · {anticipo.MetodoPago} Ref: {refTxt}";

        var asiento = await _asientos.CrearAsientoAsync(new AsientoContable
        {
            EmpresaId = anticipo.EmpresaId,
            PeriodoContableId = periodo.Id,
            NumeroComprobante = string.Empty,
            FechaComprobante = anticipo.Fecha,
            Concepto = concepto.Length > 500 ? concepto[..500] : concepto,
            TipoComprobante = "Diario",
            OrigenGeneracion = OrigenGeneracionAsiento.MotorFiscal,
            Estado = "Aprobado",
            UsuarioId = usuarioId,
            Detalles = new List<AsientoDetalle>
            {
                new() { CuentaContableId = cuentaDebe.Id, Debe = montoBs, Haber = 0m, Referencia = refTxt },
                new() { CuentaContableId = cuentaHaber.Id, Debe = 0m, Haber = montoBs, Referencia = refTxt }
            }
        });

        return new MotorAsientosResponse
        {
            Generada = true,
            AsientoId = asiento.Id,
            NumeroComprobante = asiento.NumeroComprobante,
            TotalDebe = montoBs,
            TotalHaber = montoBs,
            Mensaje = "Asiento de anticipo generado correctamente."
        };
    }

    public async Task<MotorAsientosResponse> GenerarAsientoDevolucionAnticipoAsync(
        AnticipoPaciente anticipo,
        decimal montoAnticipoOrigenBs,
        decimal montoEgresoRealBs,
        int? cuentaBancoContableId,
        int? cuentaCajaEspecificaId,
        string? referencia,
        string? motivo,
        DateTime fecha,
        int usuarioId = 1)
    {
        var anticipoBs = Math.Round(montoAnticipoOrigenBs, 2, MidpointRounding.AwayFromZero);
        var egresoBs = Math.Round(montoEgresoRealBs, 2, MidpointRounding.AwayFromZero);
        if (anticipoBs <= 0.005m || egresoBs <= 0.005m)
            return new MotorAsientosResponse { Generada = false, Mensaje = "El monto a devolver en Bs. debe ser mayor que cero." };

        var faltantes = new List<string>();
        var ctaAnticipos = await BuscarCuentaActivaAsync(anticipo.EmpresaId,
            await ResolverCodigoCuentaAsync(anticipo.EmpresaId, "ANTICIPOS_PACIENTES", _mapping.AnticiposPacientes), faltantes);

        CuentaContable? ctaSalida = null;
        if (cuentaBancoContableId.HasValue && cuentaBancoContableId.Value > 0)
        {
            ctaSalida = await _context.CuentasContables
                .AsNoTracking()
                .FirstOrDefaultAsync(c => c.Id == cuentaBancoContableId.Value && c.EmpresaId == anticipo.EmpresaId);
        }
        if ((ctaSalida == null || !ctaSalida.Activa || !ctaSalida.EsMovimiento)
            && cuentaCajaEspecificaId.HasValue && cuentaCajaEspecificaId.Value > 0)
        {
            ctaSalida = await _context.CuentasContables
                .AsNoTracking()
                .FirstOrDefaultAsync(c => c.Id == cuentaCajaEspecificaId.Value && c.EmpresaId == anticipo.EmpresaId);
        }
        if (ctaSalida == null || !ctaSalida.Activa || !ctaSalida.EsMovimiento)
        {
            ctaSalida = await BuscarCuentaActivaAsync(anticipo.EmpresaId,
                await ResolverCodigoCuentaAsync(anticipo.EmpresaId, "CAJA_PRINCIPAL", _mapping.Caja), faltantes);
        }

        var diffBs = Math.Round(egresoBs - anticipoBs, 2, MidpointRounding.AwayFromZero);
        CuentaContable? ctaDif = null;
        if (diffBs > 0.005m)
        {
            ctaDif = await BuscarCuentaOpcionalFallbackAsync(anticipo.EmpresaId,
                await ResolverCodigoCuentaAsync(anticipo.EmpresaId, "DIFERENCIAL_CAMBIARIO_PERDIDA", _mapping.DiferencialCambiarioPerdida),
                await ResolverCodigoCuentaAsync(anticipo.EmpresaId, "GASTOS", _mapping.Gastos),
                faltantes);
        }
        else if (diffBs < -0.005m)
        {
            ctaDif = await BuscarCuentaOpcionalFallbackAsync(anticipo.EmpresaId,
                await ResolverCodigoCuentaAsync(anticipo.EmpresaId, "DIFERENCIAL_CAMBIARIO_GANANCIA", _mapping.DiferencialCambiarioGanancia),
                await ResolverCodigoCuentaAsync(anticipo.EmpresaId, "INGRESOS_VENTAS", _mapping.IngresosVentas),
                faltantes);
        }

        if (ctaAnticipos == null || ctaSalida == null || faltantes.Count > 0)
        {
            return new MotorAsientosResponse
            {
                Generada = false,
                Mensaje = "Plan de cuentas incompleto para devolución de anticipo.",
                Advertencia = "Cuentas faltantes: " + string.Join(", ", faltantes)
            };
        }

        var refTxt = string.IsNullOrWhiteSpace(referencia) ? $"DEV-ANT-{anticipo.Id}" : referencia.Trim();
        var detalles = new List<AsientoDetalle>
        {
            new() { CuentaContableId = ctaAnticipos.Id, Debe = anticipoBs, Haber = 0m, Referencia = refTxt },
            new() { CuentaContableId = ctaSalida.Id, Debe = 0m, Haber = egresoBs, Referencia = refTxt }
        };
        if (diffBs > 0.005m && ctaDif != null)
            detalles.Add(new AsientoDetalle { CuentaContableId = ctaDif.Id, Debe = diffBs, Haber = 0m, Referencia = refTxt });
        else if (diffBs < -0.005m && ctaDif != null)
            detalles.Add(new AsientoDetalle { CuentaContableId = ctaDif.Id, Debe = 0m, Haber = Math.Abs(diffBs), Referencia = refTxt });

        var periodo = await BuscarPeriodoAbiertoAsync(anticipo.EmpresaId, fecha);
        var concepto = $"Devolución Anticipo #{anticipo.Id} · {(string.IsNullOrWhiteSpace(motivo) ? "Reintegro al cliente" : motivo.Trim())} Ref: {refTxt}";
        var asiento = await _asientos.CrearAsientoAsync(new AsientoContable
        {
            EmpresaId = anticipo.EmpresaId,
            PeriodoContableId = periodo.Id,
            NumeroComprobante = string.Empty,
            FechaComprobante = fecha,
            Concepto = concepto.Length > 500 ? concepto[..500] : concepto,
            TipoComprobante = "Diario",
            OrigenGeneracion = OrigenGeneracionAsiento.MotorFiscal,
            Estado = "Aprobado",
            UsuarioId = usuarioId,
            Detalles = detalles
        });

        var total = detalles.Sum(d => d.Debe);
        return new MotorAsientosResponse
        {
            Generada = true,
            AsientoId = asiento.Id,
            NumeroComprobante = asiento.NumeroComprobante,
            TotalDebe = total,
            TotalHaber = total,
            Mensaje = "Asiento de devolución de anticipo generado."
        };
    }

    /// <summary>
    /// Comprobante compuesto atómico de Liquidación Semanal Cashea (Fases 3 y 4):
    /// registra en una sola operación el depósito neto bancario, factura de comisión
    /// tecnológica + IVA crédito fiscal, descuento factoring Casa de Bolsa, retenciones
    /// ISLR/IVA + CxC reintegro por retenciones no descontadas, baja de CxC Cashea a T0,
    /// diferencial cambiario realizado y ajuste por redondeo al céntimo (0,01 Bs).
    /// </summary>
    public async Task<MotorAsientosResponse> GenerarAsientoLiquidacionCasheaAsync(
        int empresaId,
        CasheaConfigEmpresa config,
        int cuentaBancoContableId,
        decimal montoNetoBancoBs,
        decimal montoComisionBaseBs,
        decimal montoIvaComisionBs,
        decimal montoFactoringBs,
        decimal montoAsumeMedicoBs,
        decimal montoIslrRetenidoBs,
        decimal montoIvaRetenidoBs,
        decimal montoReintegroBs,
        decimal montoCxcHistoricoT0Bs,
        decimal diferencialCxcBs,
        decimal diferencialTercerosBs,
        bool registrarDiferencialTerceros,
        DateTime fecha,
        string referenciaLote,
        string concepto,
        int usuarioId = 1,
        int? cuentaContableExcedenteId = null,
        decimal montoExcedenteClienteBs = 0m,
        string? referenciaExcedente = null)
    {
        var faltantes = new List<string>();
        var cuentaBanco = await _context.CuentasContables
            .AsNoTracking()
            .FirstOrDefaultAsync(c => c.Id == cuentaBancoContableId && c.EmpresaId == empresaId && c.Activa && c.EsMovimiento);
        if (cuentaBanco == null)
            faltantes.Add("Cuenta bancaria destino");

        var ctaCxcCashea = await BuscarCuentaOpcionalFallbackAsync(empresaId, config.CuentaCxcCasheaCodigo,
            await ResolverCodigoCuentaAsync(empresaId, "CXC_CLIENTES", _mapping.CuentasPorCobrar), faltantes);
        var ctaCxcReintegro = montoReintegroBs > 0.005m
            ? await BuscarCuentaOpcionalFallbackAsync(empresaId, config.CuentaCxcReintegroCodigo,
                await ResolverCodigoCuentaAsync(empresaId, "CXC_CLIENTES", _mapping.CuentasPorCobrar), faltantes)
            : null;
        var ctaComision = montoComisionBaseBs > 0.005m
            ? await BuscarCuentaOpcionalFallbackAsync(empresaId, config.CuentaGastoComisionCodigo,
                await ResolverCodigoCuentaAsync(empresaId, "GASTOS", _mapping.Gastos), faltantes)
            : null;
        var ctaFactoring = montoFactoringBs > 0.005m
            ? await BuscarCuentaOpcionalFallbackAsync(empresaId, config.CuentaGastoFactoringCodigo,
                await ResolverCodigoCuentaAsync(empresaId, "GASTOS", _mapping.Gastos), faltantes)
            : null;
        var ctaIvaCredito = montoIvaComisionBs > 0.005m
            ? await BuscarCuentaActivaAsync(empresaId,
                await ResolverCodigoCuentaAsync(empresaId, "IVA_CREDITO", _mapping.IvaCreditoFiscal), faltantes)
            : null;
        var ctaIslr = montoIslrRetenidoBs > 0.005m
            ? await BuscarCuentaActivaAsync(empresaId,
                await ResolverCodigoCuentaAsync(empresaId, "ISLR_RETENCION", _mapping.IslrRetenidoPorPagar), faltantes)
            : null;
        var ctaIvaRet = montoIvaRetenidoBs > 0.005m
            ? await BuscarCuentaActivaAsync(empresaId,
                await ResolverCodigoCuentaAsync(empresaId, "IVA_RETENCION", _mapping.IvaRetenidoPorEntregar), faltantes)
            : null;
        var ctaDifIngreso = (diferencialCxcBs > 0.005m || (registrarDiferencialTerceros && diferencialTercerosBs < -0.005m))
            ? await BuscarCuentaOpcionalFallbackAsync(empresaId, config.CuentaDiferencialIngresoCodigo,
                await ResolverCodigoCuentaAsync(empresaId, "INGRESOS_VENTAS", _mapping.IngresosVentas), faltantes)
            : null;
        var ctaDifGasto = (diferencialCxcBs < -0.005m || (registrarDiferencialTerceros && diferencialTercerosBs > 0.005m))
            ? await BuscarCuentaOpcionalFallbackAsync(empresaId, config.CuentaDiferencialGastoCodigo,
                await ResolverCodigoCuentaAsync(empresaId, "GASTOS", _mapping.Gastos), faltantes)
            : null;
        var ctaHonorarios = (montoAsumeMedicoBs > 0.005m || (registrarDiferencialTerceros && Math.Abs(diferencialTercerosBs) > 0.005m))
            ? await BuscarCuentaActivaAsync(empresaId,
                await ResolverCodigoCuentaAsync(empresaId, "HONORARIOS_MEDICOS_POR_PAGAR", _mapping.HonorariosMedicosPorPagar), faltantes)
            : null;
        CuentaContable? ctaExcedenteLiq = null;
        if (montoExcedenteClienteBs > 0.005m)
        {
            if (cuentaContableExcedenteId.HasValue && cuentaContableExcedenteId.Value > 0)
            {
                ctaExcedenteLiq = await _context.CuentasContables
                    .AsNoTracking()
                    .FirstOrDefaultAsync(c => c.Id == cuentaContableExcedenteId.Value && c.EmpresaId == empresaId && c.Activa && c.EsMovimiento);
            }
            if (ctaExcedenteLiq == null)
                faltantes.Add("Cuenta contable de excedente a favor del cliente/paciente");
        }

        if (faltantes.Count > 0 || cuentaBanco == null || ctaCxcCashea == null)
        {
            return new MotorAsientosResponse
            {
                Generada = false,
                Mensaje = "Plan de cuentas incompleto para liquidación Cashea.",
                Advertencia = "Cuentas faltantes: " + string.Join(", ", faltantes)
            };
        }

        var detalles = new List<AsientoDetalle>();

        if (montoNetoBancoBs > 0.005m)
            detalles.Add(new AsientoDetalle { CuentaContableId = cuentaBanco.Id, Debe = Math.Round(montoNetoBancoBs, 2), Haber = 0m, Referencia = referenciaLote });

        // Gastos operativos Cashea/Factoring descontando la porción asumida por médicos (0% inicial, configurable)
        var totalGastoOperativoBs = Math.Round(montoComisionBaseBs + montoFactoringBs, 2);
        var asumeMedico = Math.Min(Math.Round(montoAsumeMedicoBs, 2), totalGastoOperativoBs);
        var ratioMedico = totalGastoOperativoBs > 0m ? asumeMedico / totalGastoOperativoBs : 0m;
        var comisionClinicaBs = Math.Round(montoComisionBaseBs * (1m - ratioMedico), 2);
        var factoringClinicaBs = Math.Round(montoFactoringBs * (1m - ratioMedico), 2);
        var asumeMedicoEfectivo = Math.Round((montoComisionBaseBs - comisionClinicaBs) + (montoFactoringBs - factoringClinicaBs), 2);

        if (comisionClinicaBs > 0.005m && ctaComision != null)
            detalles.Add(new AsientoDetalle { CuentaContableId = ctaComision.Id, Debe = comisionClinicaBs, Haber = 0m, Referencia = referenciaLote });
        if (factoringClinicaBs > 0.005m && ctaFactoring != null)
            detalles.Add(new AsientoDetalle { CuentaContableId = ctaFactoring.Id, Debe = factoringClinicaBs, Haber = 0m, Referencia = referenciaLote });
        if (asumeMedicoEfectivo > 0.005m && ctaHonorarios != null)
            detalles.Add(new AsientoDetalle { CuentaContableId = ctaHonorarios.Id, Debe = asumeMedicoEfectivo, Haber = 0m, Referencia = referenciaLote });
        if (montoIvaComisionBs > 0.005m && ctaIvaCredito != null)
            detalles.Add(new AsientoDetalle { CuentaContableId = ctaIvaCredito.Id, Debe = Math.Round(montoIvaComisionBs, 2), Haber = 0m, Referencia = referenciaLote });

        // Reintegro de retenciones (cuando Cashea compensó 100% bruto sin rebajar retenciones)
        if (montoReintegroBs > 0.005m && ctaCxcReintegro != null)
            detalles.Add(new AsientoDetalle { CuentaContableId = ctaCxcReintegro.Id, Debe = Math.Round(montoReintegroBs, 2), Haber = 0m, Referencia = referenciaLote });
        if (montoIslrRetenidoBs > 0.005m && ctaIslr != null)
            detalles.Add(new AsientoDetalle { CuentaContableId = ctaIslr.Id, Debe = 0m, Haber = Math.Round(montoIslrRetenidoBs, 2), Referencia = referenciaLote });
        if (montoIvaRetenidoBs > 0.005m && ctaIvaRet != null)
            detalles.Add(new AsientoDetalle { CuentaContableId = ctaIvaRet.Id, Debe = 0m, Haber = Math.Round(montoIvaRetenidoBs, 2), Referencia = referenciaLote });

        // Cancelación de CxC Cashea a su valor histórico T0 + Diferencial Cambiario Realizado
        detalles.Add(new AsientoDetalle { CuentaContableId = ctaCxcCashea.Id, Debe = 0m, Haber = Math.Round(montoCxcHistoricoT0Bs, 2), Referencia = referenciaLote });
        if (diferencialCxcBs > 0.005m && ctaDifIngreso != null)
            detalles.Add(new AsientoDetalle { CuentaContableId = ctaDifIngreso.Id, Debe = 0m, Haber = Math.Round(diferencialCxcBs, 2), Referencia = referenciaLote });
        else if (diferencialCxcBs < -0.005m && ctaDifGasto != null)
            detalles.Add(new AsientoDetalle { CuentaContableId = ctaDifGasto.Id, Debe = Math.Round(Math.Abs(diferencialCxcBs), 2), Haber = 0m, Referencia = referenciaLote });

        if (montoExcedenteClienteBs > 0.005m && ctaExcedenteLiq != null)
        {
            detalles.Add(new AsientoDetalle
            {
                CuentaContableId = ctaExcedenteLiq.Id,
                Debe = 0m,
                Haber = Math.Round(montoExcedenteClienteBs, 2),
                Referencia = string.IsNullOrWhiteSpace(referenciaExcedente) ? referenciaLote : referenciaExcedente
            });
        }

        // Diferencial cambiario en pasivos a terceros (cuando aplica revalorización a T1)
        if (registrarDiferencialTerceros && Math.Abs(diferencialTercerosBs) > 0.005m && ctaHonorarios != null)
        {
            var difAbs = Math.Round(Math.Abs(diferencialTercerosBs), 2);
            if (diferencialTercerosBs > 0m && ctaDifGasto != null)
            {
                detalles.Add(new AsientoDetalle { CuentaContableId = ctaDifGasto.Id, Debe = difAbs, Haber = 0m, Referencia = referenciaLote });
                detalles.Add(new AsientoDetalle { CuentaContableId = ctaHonorarios.Id, Debe = 0m, Haber = difAbs, Referencia = referenciaLote });
            }
            else if (diferencialTercerosBs < 0m && ctaDifIngreso != null)
            {
                detalles.Add(new AsientoDetalle { CuentaContableId = ctaHonorarios.Id, Debe = difAbs, Haber = 0m, Referencia = referenciaLote });
                detalles.Add(new AsientoDetalle { CuentaContableId = ctaDifIngreso.Id, Debe = 0m, Haber = difAbs, Referencia = referenciaLote });
            }
        }

        // Conciliación automática de diferencias por redondeo multi-tasa (ej. Bs. 0,01)
        var sumDebe = detalles.Sum(d => d.Debe);
        var sumHaber = detalles.Sum(d => d.Haber);
        var diffRedondeo = Math.Round(sumDebe - sumHaber, 2);
        if (Math.Abs(diffRedondeo) >= 0.01m)
        {
            if (Math.Abs(diffRedondeo) > 1.00m)
            {
                return new MotorAsientosResponse
                {
                    Generada = false,
                    Mensaje = $"Descuadre de liquidación Cashea excede tolerancia de redondeo ({diffRedondeo:0.00} Bs.)."
                };
            }
            var ctaRedondeo = await BuscarCuentaOpcionalFallbackAsync(empresaId, config.CuentaAjusteRedondeoCodigo,
                await ResolverCodigoCuentaAsync(empresaId, "GASTOS", _mapping.Gastos), faltantes);
            if (ctaRedondeo == null)
                return new MotorAsientosResponse { Generada = false, Mensaje = "No existe cuenta de ajuste por redondeo." };

            if (diffRedondeo > 0m)
                detalles.Add(new AsientoDetalle { CuentaContableId = ctaRedondeo.Id, Debe = 0m, Haber = diffRedondeo, Referencia = "Redondeo" });
            else
                detalles.Add(new AsientoDetalle { CuentaContableId = ctaRedondeo.Id, Debe = Math.Abs(diffRedondeo), Haber = 0m, Referencia = "Redondeo" });
        }

        var periodo = await BuscarPeriodoAbiertoAsync(empresaId, fecha);
        var asiento = await _asientos.CrearAsientoAsync(new AsientoContable
        {
            EmpresaId = empresaId,
            PeriodoContableId = periodo.Id,
            NumeroComprobante = string.Empty,
            FechaComprobante = fecha,
            Concepto = concepto.Length > 500 ? concepto[..500] : concepto,
            TipoComprobante = "Diario",
            OrigenGeneracion = OrigenGeneracionAsiento.MotorFiscal,
            Estado = "Aprobado",
            UsuarioId = usuarioId,
            Detalles = detalles
        });

        var totalFinal = detalles.Sum(d => d.Debe);
        return new MotorAsientosResponse
        {
            Generada = true,
            AsientoId = asiento.Id,
            NumeroComprobante = asiento.NumeroComprobante,
            TotalDebe = totalFinal,
            TotalHaber = totalFinal,
            Mensaje = "Asiento compuesto de liquidación Cashea generado."
        };
    }

    /// <summary>
    /// Momento 1 Cashea (sin factura fiscal y/o sin certificado bursátil):
    /// registra abono bancario, CxC Cashea + diferencial cambiario, y envía
    /// comisiones + IVA + factoring a cuentas transitorias (ANTICIPADO_BRUTO o
    /// DEVENGO_PROVISIONAL) y retenciones al pasivo provisional.
    /// </summary>
    public async Task<MotorAsientosResponse> GenerarAsientoMomento1CasheaAsync(
        int empresaId,
        CasheaConfigEmpresa config,
        int cuentaBancoContableId,
        decimal montoNetoBancoBs,
        decimal montoComisionBaseBs,
        decimal montoIvaExcelBs,
        decimal montoFactoringBs,
        decimal montoProvRetIvaBs,
        decimal montoProvRetIslrBs,
        decimal montoCxcHistoricoT0Bs,
        decimal diferencialCxcBs,
        decimal diferencialTercerosBs,
        bool registrarDiferencialTerceros,
        bool tieneFacturaFiscal,
        bool tieneCertificadoBursatil,
        DateTime fecha,
        string referenciaLote,
        string concepto,
        int usuarioId = 1,
        int? cuentaContableExcedenteId = null,
        decimal montoExcedenteClienteBs = 0m,
        string? referenciaExcedente = null)
    {
        var faltantes = new List<string>();
        var cuentaBanco = await _context.CuentasContables
            .AsNoTracking()
            .FirstOrDefaultAsync(c => c.Id == cuentaBancoContableId && c.EmpresaId == empresaId && c.Activa && c.EsMovimiento);
        if (cuentaBanco == null)
            faltantes.Add("Cuenta bancaria destino");

        var ctaCxcCashea = await BuscarCuentaOpcionalFallbackAsync(empresaId, config.CuentaCxcCasheaCodigo,
            await ResolverCodigoCuentaAsync(empresaId, "CXC_CLIENTES", _mapping.CuentasPorCobrar), faltantes);

        var ctaGastoFallback = await ResolverCodigoCuentaAsync(empresaId, "GASTOS", _mapping.Gastos);
        var ctaIngFallback = await ResolverCodigoCuentaAsync(empresaId, "INGRESOS_VENTAS", _mapping.IngresosVentas);

        var montoAnticipoComisionTotal = Math.Round(montoComisionBaseBs + montoIvaExcelBs, 2);
        var usarDevengo = string.Equals(config.PoliticaMomento1, "DEVENGO_PROVISIONAL", StringComparison.OrdinalIgnoreCase);

        CuentaContable? ctaAnticipoCom = null;
        CuentaContable? ctaGastoCom = null;
        CuentaContable? ctaIvaPorDoc = null;
        CuentaContable? ctaIvaCred = null;
        CuentaContable? ctaIvaExento = null;

        if (montoAnticipoComisionTotal > 0.005m)
        {
            if (!tieneFacturaFiscal && !usarDevengo)
            {
                ctaAnticipoCom = await BuscarCuentaOpcionalFallbackAsync(
                    empresaId, config.CuentaGastoAnticipadoComisionCodigo, ctaGastoFallback, faltantes);
            }
            else if (!tieneFacturaFiscal && usarDevengo)
            {
                ctaGastoCom = await BuscarCuentaOpcionalFallbackAsync(
                    empresaId, config.CuentaGastoComisionCodigo, ctaGastoFallback, faltantes);
                ctaIvaPorDoc = await BuscarCuentaOpcionalFallbackAsync(
                    empresaId, config.CuentaIvaPorDocumentarCodigo,
                    await ResolverCodigoCuentaAsync(empresaId, "IVA_CREDITO", _mapping.IvaCreditoFiscal), faltantes);
            }
            else
            {
                ctaGastoCom = await BuscarCuentaOpcionalFallbackAsync(
                    empresaId, config.CuentaGastoComisionCodigo, ctaGastoFallback, faltantes);
                if (string.Equals(config.DestinoIvaComision, "CREDITO_FISCAL", StringComparison.OrdinalIgnoreCase))
                {
                    ctaIvaCred = await BuscarCuentaActivaAsync(empresaId,
                        await ResolverCodigoCuentaAsync(empresaId, "IVA_CREDITO", _mapping.IvaCreditoFiscal), faltantes);
                }
                else
                {
                    ctaIvaExento = await BuscarCuentaOpcionalFallbackAsync(
                        empresaId, config.CuentaIvaGastoExentoCodigo, ctaGastoFallback, faltantes);
                }
            }
        }

        CuentaContable? ctaFactoring = null;
        if (montoFactoringBs > 0.005m)
        {
            ctaFactoring = tieneCertificadoBursatil
                ? await BuscarCuentaOpcionalFallbackAsync(empresaId, config.CuentaGastoFactoringCodigo, ctaGastoFallback, faltantes)
                : await BuscarCuentaOpcionalFallbackAsync(empresaId, config.CuentaGastoAnticipadoFactoringCodigo, ctaGastoFallback, faltantes);
        }

        var totalProvRetBs = Math.Round(montoProvRetIvaBs + montoProvRetIslrBs, 2);
        var ctaProvRet = totalProvRetBs > 0.005m
            ? await BuscarCuentaOpcionalFallbackAsync(
                empresaId, config.CuentaPasivoProvRetencionesCodigo,
                await ResolverCodigoCuentaAsync(empresaId, "PROVEEDORES", _mapping.Proveedores), faltantes)
            : null;

        var ctaDifIngreso = (diferencialCxcBs > 0.005m || (registrarDiferencialTerceros && diferencialTercerosBs < -0.005m))
            ? await BuscarCuentaOpcionalFallbackAsync(empresaId, config.CuentaDiferencialIngresoCodigo, ctaIngFallback, faltantes)
            : null;
        var ctaDifGasto = (diferencialCxcBs < -0.005m || (registrarDiferencialTerceros && diferencialTercerosBs > 0.005m))
            ? await BuscarCuentaOpcionalFallbackAsync(empresaId, config.CuentaDiferencialGastoCodigo, ctaGastoFallback, faltantes)
            : null;
        var ctaHonorarios = (registrarDiferencialTerceros && Math.Abs(diferencialTercerosBs) > 0.005m)
            ? await BuscarCuentaActivaAsync(empresaId,
                await ResolverCodigoCuentaAsync(empresaId, "HONORARIOS_MEDICOS_POR_PAGAR", _mapping.HonorariosMedicosPorPagar), faltantes)
            : null;
        CuentaContable? ctaExcedenteM1 = null;
        if (montoExcedenteClienteBs > 0.005m)
        {
            if (cuentaContableExcedenteId.HasValue && cuentaContableExcedenteId.Value > 0)
            {
                ctaExcedenteM1 = await _context.CuentasContables
                    .AsNoTracking()
                    .FirstOrDefaultAsync(c => c.Id == cuentaContableExcedenteId.Value && c.EmpresaId == empresaId && c.Activa && c.EsMovimiento);
            }
            if (ctaExcedenteM1 == null)
                faltantes.Add("Cuenta contable de excedente a favor del cliente/paciente");
        }

        if (faltantes.Count > 0 || cuentaBanco == null || ctaCxcCashea == null)
        {
            return new MotorAsientosResponse
            {
                Generada = false,
                Mensaje = "Plan de cuentas incompleto para Momento 1 Cashea.",
                Advertencia = "Cuentas faltantes: " + string.Join(", ", faltantes)
            };
        }

        var detalles = new List<AsientoDetalle>();

        if (montoNetoBancoBs > 0.005m)
            detalles.Add(new AsientoDetalle { CuentaContableId = cuentaBanco.Id, Debe = Math.Round(montoNetoBancoBs, 2), Haber = 0m, Referencia = referenciaLote });

        if (montoAnticipoComisionTotal > 0.005m)
        {
            if (!tieneFacturaFiscal && !usarDevengo && ctaAnticipoCom != null)
            {
                detalles.Add(new AsientoDetalle { CuentaContableId = ctaAnticipoCom.Id, Debe = montoAnticipoComisionTotal, Haber = 0m, Referencia = referenciaLote });
            }
            else if (!tieneFacturaFiscal && usarDevengo)
            {
                if (montoComisionBaseBs > 0.005m && ctaGastoCom != null)
                    detalles.Add(new AsientoDetalle { CuentaContableId = ctaGastoCom.Id, Debe = Math.Round(montoComisionBaseBs, 2), Haber = 0m, Referencia = referenciaLote });
                if (montoIvaExcelBs > 0.005m && ctaIvaPorDoc != null)
                    detalles.Add(new AsientoDetalle { CuentaContableId = ctaIvaPorDoc.Id, Debe = Math.Round(montoIvaExcelBs, 2), Haber = 0m, Referencia = referenciaLote });
            }
            else
            {
                if (montoComisionBaseBs > 0.005m && ctaGastoCom != null)
                    detalles.Add(new AsientoDetalle { CuentaContableId = ctaGastoCom.Id, Debe = Math.Round(montoComisionBaseBs, 2), Haber = 0m, Referencia = referenciaLote });
                var ctaIva = ctaIvaCred ?? ctaIvaExento;
                if (montoIvaExcelBs > 0.005m && ctaIva != null)
                    detalles.Add(new AsientoDetalle { CuentaContableId = ctaIva.Id, Debe = Math.Round(montoIvaExcelBs, 2), Haber = 0m, Referencia = referenciaLote });
            }
        }

        if (montoFactoringBs > 0.005m && ctaFactoring != null)
            detalles.Add(new AsientoDetalle { CuentaContableId = ctaFactoring.Id, Debe = Math.Round(montoFactoringBs, 2), Haber = 0m, Referencia = referenciaLote });

        // HABER: CxC Cashea (T0) + Diferencial Cambiario + Pasivo Provisional Retenciones
        detalles.Add(new AsientoDetalle { CuentaContableId = ctaCxcCashea.Id, Debe = 0m, Haber = Math.Round(montoCxcHistoricoT0Bs, 2), Referencia = referenciaLote });
        if (diferencialCxcBs > 0.005m && ctaDifIngreso != null)
            detalles.Add(new AsientoDetalle { CuentaContableId = ctaDifIngreso.Id, Debe = 0m, Haber = Math.Round(diferencialCxcBs, 2), Referencia = referenciaLote });
        else if (diferencialCxcBs < -0.005m && ctaDifGasto != null)
            detalles.Add(new AsientoDetalle { CuentaContableId = ctaDifGasto.Id, Debe = Math.Round(Math.Abs(diferencialCxcBs), 2), Haber = 0m, Referencia = referenciaLote });

        if (montoExcedenteClienteBs > 0.005m && ctaExcedenteM1 != null)
        {
            detalles.Add(new AsientoDetalle
            {
                CuentaContableId = ctaExcedenteM1.Id,
                Debe = 0m,
                Haber = Math.Round(montoExcedenteClienteBs, 2),
                Referencia = string.IsNullOrWhiteSpace(referenciaExcedente) ? referenciaLote : referenciaExcedente
            });
        }

        if (totalProvRetBs > 0.005m && ctaProvRet != null)
            detalles.Add(new AsientoDetalle { CuentaContableId = ctaProvRet.Id, Debe = 0m, Haber = totalProvRetBs, Referencia = referenciaLote });

        if (registrarDiferencialTerceros && Math.Abs(diferencialTercerosBs) > 0.005m && ctaHonorarios != null)
        {
            var difAbs = Math.Round(Math.Abs(diferencialTercerosBs), 2);
            if (diferencialTercerosBs > 0m && ctaDifGasto != null)
            {
                detalles.Add(new AsientoDetalle { CuentaContableId = ctaDifGasto.Id, Debe = difAbs, Haber = 0m, Referencia = referenciaLote });
                detalles.Add(new AsientoDetalle { CuentaContableId = ctaHonorarios.Id, Debe = 0m, Haber = difAbs, Referencia = referenciaLote });
            }
            else if (diferencialTercerosBs < 0m && ctaDifIngreso != null)
            {
                detalles.Add(new AsientoDetalle { CuentaContableId = ctaHonorarios.Id, Debe = difAbs, Haber = 0m, Referencia = referenciaLote });
                detalles.Add(new AsientoDetalle { CuentaContableId = ctaDifIngreso.Id, Debe = 0m, Haber = difAbs, Referencia = referenciaLote });
            }
        }

        var totalDebePre = Math.Round(detalles.Sum(d => d.Debe), 2);
        var totalHaberPre = Math.Round(detalles.Sum(d => d.Haber), 2);
        var diffRedondeo = Math.Round(totalDebePre - totalHaberPre, 2);
        if (Math.Abs(diffRedondeo) >= 0.01m)
        {
            if (Math.Abs(diffRedondeo) > 1.00m)
            {
                var eqUsd = montoCxcHistoricoT0Bs > 0m && montoNetoBancoBs > 0m
                    ? Math.Round(diffRedondeo / Math.Max(1m, (montoCxcHistoricoT0Bs + diferencialCxcBs) / Math.Max(1m, Math.Round((montoCxcHistoricoT0Bs + diferencialCxcBs) / 940m, 2))), 2)
                    : 0m;
                return new MotorAsientosResponse
                {
                    Generada = false,
                    Mensaje = $"Descuadre Momento 1 Cashea excede tolerancia ({diffRedondeo:0.00} Bs.{(eqUsd != 0m ? $" ~ ${eqUsd:0.00} USD" : "")}). " +
                              $"Debe={totalDebePre:0.00} Bs. [Banco={montoNetoBancoBs:0.00}, Com+IVA={montoAnticipoComisionTotal:0.00}, Factoring={montoFactoringBs:0.00}] vs " +
                              $"Haber={totalHaberPre:0.00} Bs. [CxC T0={montoCxcHistoricoT0Bs:0.00}, DifCxC={diferencialCxcBs:0.00}, ProvRet={totalProvRetBs:0.00}, Excedente={montoExcedenteClienteBs:0.00}]."
                };
            }
            var ctaRedondeo = await BuscarCuentaOpcionalFallbackAsync(empresaId, config.CuentaAjusteRedondeoCodigo, ctaGastoFallback, faltantes);
            if (ctaRedondeo == null)
                return new MotorAsientosResponse { Generada = false, Mensaje = "No existe cuenta de ajuste por redondeo." };

            if (diffRedondeo > 0m)
                detalles.Add(new AsientoDetalle { CuentaContableId = ctaRedondeo.Id, Debe = 0m, Haber = diffRedondeo, Referencia = "Redondeo" });
            else
                detalles.Add(new AsientoDetalle { CuentaContableId = ctaRedondeo.Id, Debe = Math.Abs(diffRedondeo), Haber = 0m, Referencia = "Redondeo" });
        }

        var periodo = await BuscarPeriodoAbiertoAsync(empresaId, fecha);
        var asiento = await _asientos.CrearAsientoAsync(new AsientoContable
        {
            EmpresaId = empresaId,
            PeriodoContableId = periodo.Id,
            NumeroComprobante = string.Empty,
            FechaComprobante = fecha,
            Concepto = concepto.Length > 500 ? concepto[..500] : concepto,
            TipoComprobante = "Diario",
            OrigenGeneracion = OrigenGeneracionAsiento.MotorFiscal,
            Estado = "Aprobado",
            UsuarioId = usuarioId,
            Detalles = detalles
        });

        var totalFinal = detalles.Sum(d => d.Debe);
        return new MotorAsientosResponse
        {
            Generada = true,
            AsientoId = asiento.Id,
            NumeroComprobante = asiento.NumeroComprobante,
            TotalDebe = totalFinal,
            TotalHaber = totalFinal,
            Mensaje = "Asiento Momento 1 Cashea generado."
        };
    }

    /// <summary>
    /// Momento 2 Cashea: cierra el Gasto Pagado por Anticipado (o devengo provisional)
    /// y la Provisión de Retenciones contra la Factura Fiscal definitiva en Bs. y las
    /// retenciones SENIAT 75% IVA / 2% ISLR, registrando diferencias operacionales.
    /// </summary>
    public async Task<MotorAsientosResponse> GenerarAsientoMomento2CasheaAsync(
        int empresaId,
        CasheaConfigEmpresa config,
        string? politicaMomento1Aplicada,
        decimal baseImponibleFacturaBs,
        decimal ivaFacturaBs,
        decimal montoAnticipoComisionBs,
        decimal baseAnticipadaBs,
        decimal ivaAnticipadoBs,
        decimal montoProvRetIvaBs,
        decimal montoProvRetIslrBs,
        decimal retencionIvaSeniatBs,
        decimal retencionIslrSeniatBs,
        List<(string ConceptoCodigo, string Naturaleza, decimal MontoBs)> diferencias,
        DateTime fechaFactura,
        string referenciaFactura,
        string concepto,
        int usuarioId = 1)
    {
        var faltantes = new List<string>();
        var ctaGastoFallback = await ResolverCodigoCuentaAsync(empresaId, "GASTOS", _mapping.Gastos);
        var ctaIngFallback = await ResolverCodigoCuentaAsync(empresaId, "INGRESOS_VENTAS", _mapping.IngresosVentas);

        var ctaGastoComision = await BuscarCuentaOpcionalFallbackAsync(empresaId, config.CuentaGastoComisionCodigo, ctaGastoFallback, faltantes);

        var ctaIva = string.Equals(config.DestinoIvaComision, "CREDITO_FISCAL", StringComparison.OrdinalIgnoreCase)
            ? await BuscarCuentaActivaAsync(empresaId, await ResolverCodigoCuentaAsync(empresaId, "IVA_CREDITO", _mapping.IvaCreditoFiscal), faltantes)
            : await BuscarCuentaOpcionalFallbackAsync(empresaId, config.CuentaIvaGastoExentoCodigo, ctaGastoFallback, faltantes);

        var provTotalBs = Math.Round(montoProvRetIvaBs + montoProvRetIslrBs, 2);
        var ctaProvRet = provTotalBs > 0.005m
            ? await BuscarCuentaOpcionalFallbackAsync(
                empresaId, config.CuentaPasivoProvRetencionesCodigo,
                await ResolverCodigoCuentaAsync(empresaId, "PROVEEDORES", _mapping.Proveedores), faltantes)
            : null;

        var usarDevengo = string.Equals(politicaMomento1Aplicada, "DEVENGO_PROVISIONAL", StringComparison.OrdinalIgnoreCase);
        var ctaAnticipoCom = !usarDevengo && montoAnticipoComisionBs > 0.005m
            ? await BuscarCuentaOpcionalFallbackAsync(empresaId, config.CuentaGastoAnticipadoComisionCodigo, ctaGastoFallback, faltantes)
            : null;
        var ctaIvaPorDoc = usarDevengo && ivaAnticipadoBs > 0.005m
            ? await BuscarCuentaOpcionalFallbackAsync(
                empresaId, config.CuentaIvaPorDocumentarCodigo,
                await ResolverCodigoCuentaAsync(empresaId, "IVA_CREDITO", _mapping.IvaCreditoFiscal), faltantes)
            : null;

        var ctaIvaRet = retencionIvaSeniatBs > 0.005m
            ? await BuscarCuentaActivaAsync(empresaId, await ResolverCodigoCuentaAsync(empresaId, "IVA_RETENCION", _mapping.IvaRetenidoPorEntregar), faltantes)
            : null;
        var ctaIslrRet = retencionIslrSeniatBs > 0.005m
            ? await BuscarCuentaActivaAsync(empresaId, await ResolverCodigoCuentaAsync(empresaId, "ISLR_RETENCION", _mapping.IslrRetenidoPorPagar), faltantes)
            : null;

        if (faltantes.Count > 0 || ctaGastoComision == null || ctaIva == null)
        {
            return new MotorAsientosResponse
            {
                Generada = false,
                Mensaje = "Plan de cuentas incompleto para Momento 2 Cashea.",
                Advertencia = "Cuentas faltantes: " + string.Join(", ", faltantes)
            };
        }

        var detalles = new List<AsientoDetalle>();

        // DEBE: Base Factura + IVA (Crédito o Exento) + Cierre Pasivo Provisional Retenciones
        if (baseImponibleFacturaBs > 0.005m)
            detalles.Add(new AsientoDetalle { CuentaContableId = ctaGastoComision.Id, Debe = Math.Round(baseImponibleFacturaBs, 2), Haber = 0m, Referencia = referenciaFactura });
        if (ivaFacturaBs > 0.005m)
            detalles.Add(new AsientoDetalle { CuentaContableId = ctaIva.Id, Debe = Math.Round(ivaFacturaBs, 2), Haber = 0m, Referencia = referenciaFactura });
        if (provTotalBs > 0.005m && ctaProvRet != null)
            detalles.Add(new AsientoDetalle { CuentaContableId = ctaProvRet.Id, Debe = provTotalBs, Haber = 0m, Referencia = referenciaFactura });

        // HABER: Cierre Anticipo (o Devengo) + Retenciones SENIAT 75% IVA / 2% ISLR
        if (usarDevengo)
        {
            if (baseAnticipadaBs > 0.005m)
                detalles.Add(new AsientoDetalle { CuentaContableId = ctaGastoComision.Id, Debe = 0m, Haber = Math.Round(baseAnticipadaBs, 2), Referencia = referenciaFactura });
            if (ivaAnticipadoBs > 0.005m && ctaIvaPorDoc != null)
                detalles.Add(new AsientoDetalle { CuentaContableId = ctaIvaPorDoc.Id, Debe = 0m, Haber = Math.Round(ivaAnticipadoBs, 2), Referencia = referenciaFactura });
        }
        else if (montoAnticipoComisionBs > 0.005m && ctaAnticipoCom != null)
        {
            detalles.Add(new AsientoDetalle { CuentaContableId = ctaAnticipoCom.Id, Debe = 0m, Haber = Math.Round(montoAnticipoComisionBs, 2), Referencia = referenciaFactura });
        }

        if (retencionIvaSeniatBs > 0.005m && ctaIvaRet != null)
            detalles.Add(new AsientoDetalle { CuentaContableId = ctaIvaRet.Id, Debe = 0m, Haber = Math.Round(retencionIvaSeniatBs, 2), Referencia = referenciaFactura });
        if (retencionIslrSeniatBs > 0.005m && ctaIslrRet != null)
            detalles.Add(new AsientoDetalle { CuentaContableId = ctaIslrRet.Id, Debe = 0m, Haber = Math.Round(retencionIslrSeniatBs, 2), Referencia = referenciaFactura });

        // LÍNEAS DE CONCEPTOS OPERACIONALES (Diferencias)
        foreach (var (codConcepto, nat, montoDif) in diferencias)
        {
            var montoAbs = Math.Round(Math.Abs(montoDif), 2);
            if (montoAbs <= 0.005m) continue;

            var codigoPref = codConcepto switch
            {
                "CASHEA_DIF_RET_IVA" => config.CuentaDifRetIvaCodigo,
                "CASHEA_DIF_RET_ISLR" => config.CuentaDifRetIslrCodigo,
                "CASHEA_DIF_REDONDEO_IVA" => config.CuentaDifRedondeoIvaCodigo,
                "CASHEA_DIF_CAMBIO_FACTURA" => config.CuentaDifCambioFacturaCodigo,
                _ => config.CuentaAjusteRedondeoCodigo
            };

            var conceptoOp = await _context.ConceptosOperacionales
                .AsNoTracking()
                .Where(c => c.EmpresaId == empresaId && c.NombreConcepto == codConcepto)
                .Select(c => c.CuentaContable)
                .FirstOrDefaultAsync();

            var ctaDif = await BuscarCuentaOpcionalFallbackAsync(
                empresaId,
                !string.IsNullOrWhiteSpace(conceptoOp) ? conceptoOp : codigoPref,
                !string.IsNullOrWhiteSpace(config.CuentaAjusteRedondeoCodigo) ? config.CuentaAjusteRedondeoCodigo : (nat == "HABER" ? ctaIngFallback : ctaGastoFallback),
                faltantes);

            if (ctaDif == null)
            {
                return new MotorAsientosResponse
                {
                    Generada = false,
                    Mensaje = $"No se encontró cuenta contable para {codConcepto}."
                };
            }

            detalles.Add(new AsientoDetalle
            {
                CuentaContableId = ctaDif.Id,
                Debe = nat == "DEBE" ? montoAbs : 0m,
                Haber = nat == "HABER" ? montoAbs : 0m,
                Referencia = codConcepto
            });
        }

        var sumD = detalles.Sum(d => d.Debe);
        var sumH = detalles.Sum(d => d.Haber);
        var diffFinal = Math.Round(sumD - sumH, 2);
        if (Math.Abs(diffFinal) >= 0.01m)
        {
            var ctaRed = await BuscarCuentaOpcionalFallbackAsync(empresaId, config.CuentaAjusteRedondeoCodigo, ctaGastoFallback, faltantes);
            if (ctaRed == null)
                return new MotorAsientosResponse { Generada = false, Mensaje = $"Descuadre Momento 2 ({diffFinal:0.00} Bs.)." };

            if (diffFinal > 0m)
                detalles.Add(new AsientoDetalle { CuentaContableId = ctaRed.Id, Debe = 0m, Haber = diffFinal, Referencia = "Redondeo" });
            else
                detalles.Add(new AsientoDetalle { CuentaContableId = ctaRed.Id, Debe = Math.Abs(diffFinal), Haber = 0m, Referencia = "Redondeo" });
        }

        var periodo = await BuscarPeriodoAbiertoAsync(empresaId, fechaFactura);
        var asiento = await _asientos.CrearAsientoAsync(new AsientoContable
        {
            EmpresaId = empresaId,
            PeriodoContableId = periodo.Id,
            NumeroComprobante = string.Empty,
            FechaComprobante = fechaFactura,
            Concepto = concepto.Length > 500 ? concepto[..500] : concepto,
            TipoComprobante = "Diario",
            OrigenGeneracion = OrigenGeneracionAsiento.MotorFiscal,
            Estado = "Aprobado",
            UsuarioId = usuarioId,
            Detalles = detalles
        });

        var totalFinal = detalles.Sum(d => d.Debe);
        return new MotorAsientosResponse
        {
            Generada = true,
            AsientoId = asiento.Id,
            NumeroComprobante = asiento.NumeroComprobante,
            TotalDebe = totalFinal,
            TotalHaber = totalFinal,
            Mensaje = "Asiento Momento 2 (Cierre Fiscal Factura Cashea) generado."
        };
    }

    /// <summary>
    /// Momento 2B Cashea: cierra el Gasto Pagado por Anticipado — Factoring al
    /// recibir el Certificado Bursátil de la Casa de Bolsa.
    /// </summary>
    public async Task<MotorAsientosResponse> GenerarAsientoMomento2BCertificadoAsync(
        int empresaId,
        CasheaConfigEmpresa config,
        decimal montoFactoringBs,
        DateTime fechaCertificado,
        string soporteCasaBolsa,
        string concepto,
        int usuarioId = 1)
    {
        montoFactoringBs = Math.Round(Math.Abs(montoFactoringBs), 2);
        if (montoFactoringBs <= 0.005m)
            return new MotorAsientosResponse { Generada = false, Mensaje = "Sin monto de factoring que cerrar." };

        var faltantes = new List<string>();
        var ctaGastoFallback = await ResolverCodigoCuentaAsync(empresaId, "GASTOS", _mapping.Gastos);
        var ctaGastoFactoring = await BuscarCuentaOpcionalFallbackAsync(empresaId, config.CuentaGastoFactoringCodigo, ctaGastoFallback, faltantes);
        var ctaAnticipoFactoring = await BuscarCuentaOpcionalFallbackAsync(empresaId, config.CuentaGastoAnticipadoFactoringCodigo, ctaGastoFallback, faltantes);

        if (faltantes.Count > 0 || ctaGastoFactoring == null || ctaAnticipoFactoring == null)
        {
            return new MotorAsientosResponse
            {
                Generada = false,
                Mensaje = "Plan de cuentas incompleto para cierre de Certificado Bursátil.",
                Advertencia = "Cuentas faltantes: " + string.Join(", ", faltantes)
            };
        }

        var periodo = await BuscarPeriodoAbiertoAsync(empresaId, fechaCertificado);
        var asiento = await _asientos.CrearAsientoAsync(new AsientoContable
        {
            EmpresaId = empresaId,
            PeriodoContableId = periodo.Id,
            NumeroComprobante = string.Empty,
            FechaComprobante = fechaCertificado,
            Concepto = concepto.Length > 500 ? concepto[..500] : concepto,
            TipoComprobante = "Diario",
            OrigenGeneracion = OrigenGeneracionAsiento.MotorFiscal,
            Estado = "Aprobado",
            UsuarioId = usuarioId,
            Detalles = new List<AsientoDetalle>
            {
                new() { CuentaContableId = ctaGastoFactoring.Id, Debe = montoFactoringBs, Haber = 0m, Referencia = soporteCasaBolsa },
                new() { CuentaContableId = ctaAnticipoFactoring.Id, Debe = 0m, Haber = montoFactoringBs, Referencia = soporteCasaBolsa }
            }
        });

        return new MotorAsientosResponse
        {
            Generada = true,
            AsientoId = asiento.Id,
            NumeroComprobante = asiento.NumeroComprobante,
            TotalDebe = montoFactoringBs,
            TotalHaber = montoFactoringBs,
            Mensaje = "Asiento Momento 2B (Certificado Bursátil Factoring) generado."
        };
    }

    /// <summary>
    /// Revaluación VEN-NIF de cierre mensual para órdenes Cashea abiertas en tránsito.
    /// </summary>
    public async Task<MotorAsientosResponse> GenerarAsientoRevaluacionCasheaAsync(
        int empresaId,
        CasheaConfigEmpresa config,
        decimal diferencialNetoBs,
        DateTime fechaCierre,
        string concepto,
        int usuarioId = 1)
    {
        diferencialNetoBs = Math.Round(diferencialNetoBs, 2, MidpointRounding.AwayFromZero);
        if (Math.Abs(diferencialNetoBs) <= 0.005m)
            return new MotorAsientosResponse { Generada = false, Mensaje = "Sin variación cambiaria que contabilizar." };

        var faltantes = new List<string>();
        var ctaCxcCashea = await BuscarCuentaOpcionalFallbackAsync(empresaId, config.CuentaCxcCasheaCodigo,
            await ResolverCodigoCuentaAsync(empresaId, "CXC_CLIENTES", _mapping.CuentasPorCobrar), faltantes);
        var ctaDif = diferencialNetoBs > 0m
            ? await BuscarCuentaOpcionalFallbackAsync(empresaId, config.CuentaDiferencialIngresoCodigo,
                await ResolverCodigoCuentaAsync(empresaId, "INGRESOS_VENTAS", _mapping.IngresosVentas), faltantes)
            : await BuscarCuentaOpcionalFallbackAsync(empresaId, config.CuentaDiferencialGastoCodigo,
                await ResolverCodigoCuentaAsync(empresaId, "GASTOS", _mapping.Gastos), faltantes);

        if (ctaCxcCashea == null || ctaDif == null)
            return new MotorAsientosResponse { Generada = false, Mensaje = "Plan de cuentas incompleto para revaluación VEN-NIF." };

        var absBs = Math.Abs(diferencialNetoBs);
        var periodo = await BuscarPeriodoAbiertoAsync(empresaId, fechaCierre);
        var asiento = await _asientos.CrearAsientoAsync(new AsientoContable
        {
            EmpresaId = empresaId,
            PeriodoContableId = periodo.Id,
            NumeroComprobante = string.Empty,
            FechaComprobante = fechaCierre,
            Concepto = concepto.Length > 500 ? concepto[..500] : concepto,
            TipoComprobante = "Diario",
            OrigenGeneracion = OrigenGeneracionAsiento.MotorFiscal,
            Estado = "Aprobado",
            UsuarioId = usuarioId,
            Detalles = diferencialNetoBs > 0m
                ? new List<AsientoDetalle>
                {
                    new() { CuentaContableId = ctaCxcCashea.Id, Debe = absBs, Haber = 0m },
                    new() { CuentaContableId = ctaDif.Id, Debe = 0m, Haber = absBs }
                }
                : new List<AsientoDetalle>
                {
                    new() { CuentaContableId = ctaDif.Id, Debe = absBs, Haber = 0m },
                    new() { CuentaContableId = ctaCxcCashea.Id, Debe = 0m, Haber = absBs }
                }
        });

        return new MotorAsientosResponse
        {
            Generada = true,
            AsientoId = asiento.Id,
            NumeroComprobante = asiento.NumeroComprobante,
            TotalDebe = absBs,
            TotalHaber = absBs,
            Mensaje = "Revaluación VEN-NIF de cierre mensual registrada."
        };
    }

    private async Task<CuentaContable?> BuscarCuentaOpcionalFallbackAsync(
        int empresaId,
        string? codigoPreferido,
        string codigoFallback,
        List<string> faltantes)
    {
        if (!string.IsNullOrWhiteSpace(codigoPreferido))
        {
            var exacta = await _context.CuentasContables
                .AsNoTracking()
                .FirstOrDefaultAsync(c => c.EmpresaId == empresaId && c.CodigoCuenta == codigoPreferido.Trim() && c.Activa && c.EsMovimiento);
            if (exacta != null) return exacta;
        }
        return await BuscarCuentaActivaAsync(empresaId, codigoFallback, faltantes);
    }

    public Task<MotorAsientosResponse> GenerarAsientoPagoCxpAsync(
        CuentaPorPagar cxp, decimal montoBs, int? cuentaBancoCajaId, DateTime fecha, int usuarioId = 1, string? referencia = null)
        => GenerarAsientoPagoCxpConRetencionIvaAsync(cxp, montoBs, 0m, cuentaBancoCajaId, fecha, usuarioId, referencia);

    /// <summary>
    /// Asiento unificado de pago a proveedor (Compra o Gasto a crédito):
    /// Debe Proveedores (efectivoBs + ivaRetenidoNoContabilizadoBs) |
    /// Haber Banco/Caja (efectivoBs) + Haber IVA_RETENCION (ivaRetenidoNoContabilizadoBs).
    /// Si la retención de IVA ya fue contabilizada en causación, ivaRetenidoNoContabilizadoBs = 0.
    /// </summary>
    public async Task<MotorAsientosResponse> GenerarAsientoPagoCxpConRetencionIvaAsync(
        CuentaPorPagar cxp, decimal montoEfectivoBancoBs, decimal montoIvaRetenidoNoContabilizadoBs,
        int? cuentaBancoCajaId, DateTime fecha, int usuarioId = 1, string? referencia = null)
    {
        montoEfectivoBancoBs = Math.Max(0m, Math.Round(montoEfectivoBancoBs, 2, MidpointRounding.AwayFromZero));
        montoIvaRetenidoNoContabilizadoBs = Math.Max(0m, Math.Round(montoIvaRetenidoNoContabilizadoBs, 2, MidpointRounding.AwayFromZero));
        var totalDebeProv = Math.Round(montoEfectivoBancoBs + montoIvaRetenidoNoContabilizadoBs, 2, MidpointRounding.AwayFromZero);
        if (totalDebeProv <= 0.005m)
            return new MotorAsientosResponse { Generada = false, Mensaje = "Sin monto que contabilizar." };

        var faltantes = new List<string>();
        var codProvCxp = cxp.Compra?.CodigoProv ?? cxp.Gasto?.CodigoProv;
        var codigoProv = await ResolverCodigoCuentaProveedorAsync(cxp.EmpresaId, codProvCxp);
        var cuentaProv = await BuscarCuentaActivaAsync(cxp.EmpresaId, codigoProv, faltantes);

        CuentaContable? cuentaHaber = null;
        if (montoEfectivoBancoBs > 0.005m)
        {
            if (cuentaBancoCajaId.HasValue)
            {
                cuentaHaber = await _context.CuentasContables
                    .AsNoTracking()
                    .FirstOrDefaultAsync(c => c.Id == cuentaBancoCajaId.Value && c.EmpresaId == cxp.EmpresaId);
                if (cuentaHaber != null && (!cuentaHaber.Activa || !cuentaHaber.EsMovimiento))
                {
                    faltantes.Add(cuentaHaber.CodigoCuenta + " - no es una cuenta de movimiento");
                    cuentaHaber = null;
                }
            }
            if (cuentaHaber == null)
                cuentaHaber = await BuscarCuentaActivaAsync(cxp.EmpresaId,
                    await ResolverCodigoCuentaAsync(cxp.EmpresaId, "CAJA_PRINCIPAL", _mapping.Caja), faltantes);
        }

        var cuentaIvaRet = montoIvaRetenidoNoContabilizadoBs > 0.005m
            ? await BuscarCuentaActivaAsync(cxp.EmpresaId,
                await ResolverCodigoCuentaAsync(cxp.EmpresaId, "IVA_RETENCION", _mapping.IvaRetenidoPorEntregar), faltantes)
            : null;

        if (faltantes.Count > 0 || cuentaProv == null || (montoEfectivoBancoBs > 0.005m && cuentaHaber == null))
            return new MotorAsientosResponse
            {
                Generada = false,
                Mensaje = "Plan de cuentas incompleto.",
                Advertencia = "No se encontró activa la cuenta requerida para el pago CxP: " + string.Join(", ", faltantes)
            };

        var periodo = await BuscarPeriodoAbiertoAsync(cxp.EmpresaId, fecha);
        var refTxt = string.IsNullOrWhiteSpace(referencia) ? string.Empty : $" (Ref. {referencia.Trim()})";
        var retTxt = montoIvaRetenidoNoContabilizadoBs > 0.005m
            ? $" + Ret. IVA {montoIvaRetenidoNoContabilizadoBs:0.00}"
            : string.Empty;

        var detalles = new List<AsientoDetalle>
        {
            new() { CuentaContableId = cuentaProv.Id, Debe = totalDebeProv, Haber = 0m, Referencia = referencia ?? string.Empty }
        };
        if (montoEfectivoBancoBs > 0.005m)
            detalles.Add(new() { CuentaContableId = cuentaHaber!.Id, Debe = 0m, Haber = montoEfectivoBancoBs, Referencia = referencia ?? string.Empty });
        if (montoIvaRetenidoNoContabilizadoBs > 0.005m)
            detalles.Add(new() { CuentaContableId = cuentaIvaRet!.Id, Debe = 0m, Haber = montoIvaRetenidoNoContabilizadoBs, Referencia = referencia ?? string.Empty });

        var asiento = await _asientos.CrearAsientoAsync(new AsientoContable
        {
            EmpresaId = cxp.EmpresaId,
            PeriodoContableId = periodo.Id,
            NumeroComprobante = string.Empty,
            FechaComprobante = fecha,
            Concepto = $"ABONO CXP #{cxp.Id}{refTxt} neto {montoEfectivoBancoBs:0.00}{retTxt} Bs.",
            TipoComprobante = "Diario",
            OrigenGeneracion = OrigenGeneracionAsiento.MotorFiscal,
            Estado = "Aprobado",
            UsuarioId = usuarioId,
            Detalles = detalles
        });

        return new MotorAsientosResponse
        {
            Generada = true,
            AsientoId = asiento.Id,
            NumeroComprobante = asiento.NumeroComprobante,
            TotalDebe = totalDebeProv,
            TotalHaber = totalDebeProv,
            Mensaje = "Comprobante contable del abono CXP generado."
        };
    }

    /// <summary>
    /// Contabiliza una retención de IVA emitida en forma tardía o sobre documento
    /// ya contabilizado (Debe Proveedores/Banco/Caja | Haber IVA_RETENCION).
    /// </summary>
    public async Task<MotorAsientosResponse> GenerarAsientoRetencionIvaCausacionAsync(
        RetencionIvaEmitida retencion, bool esCredito, int? cuentaCajaBancoId, int? periodoFiscalId, int usuarioId = 1)
    {
        if (retencion.AsientoContableId.HasValue)
            return new MotorAsientosResponse
            {
                Generada = false,
                AsientoId = retencion.AsientoContableId.Value,
                Mensaje = "La retención de IVA ya tiene comprobante contable."
            };
        if (retencion.Estado == "Anulada")
            return new MotorAsientosResponse { Generada = false, Mensaje = "La retención de IVA está anulada." };

        var monto = Math.Abs(retencion.MontoRetenidoBs);
        if (monto <= 0.005m)
            return new MotorAsientosResponse { Generada = false, Mensaje = "Monto de retención inválido." };

        var faltantes = new List<string>();
        CuentaContable? cuentaDebe = null;
        if (!esCredito && cuentaCajaBancoId.HasValue)
        {
            cuentaDebe = await _context.CuentasContables
                .AsNoTracking()
                .FirstOrDefaultAsync(c => c.Id == cuentaCajaBancoId.Value && c.EmpresaId == retencion.EmpresaId);
            if (cuentaDebe != null && (!cuentaDebe.Activa || !cuentaDebe.EsMovimiento))
                cuentaDebe = null;
        }
        if (cuentaDebe == null)
        {
            string codigoDebe;
            if (esCredito)
            {
                int? codigoProv = retencion.Compra?.CodigoProv ?? retencion.Gasto?.CodigoProv;
                if (!codigoProv.HasValue && retencion.CompraId.HasValue)
                    codigoProv = await _context.Compras.AsNoTracking().Where(c => c.Id == retencion.CompraId.Value).Select(c => (int?)c.CodigoProv).FirstOrDefaultAsync();
                else if (!codigoProv.HasValue && retencion.GastoId.HasValue)
                    codigoProv = await _context.Gastos.AsNoTracking().Where(g => g.Id == retencion.GastoId.Value).Select(g => (int?)g.CodigoProv).FirstOrDefaultAsync();
                codigoDebe = await ResolverCodigoCuentaProveedorAsync(retencion.EmpresaId, codigoProv);
            }
            else
            {
                codigoDebe = await ResolverCodigoCuentaAsync(retencion.EmpresaId, "CAJA_PRINCIPAL", _mapping.Caja);
            }
            cuentaDebe = await BuscarCuentaActivaAsync(retencion.EmpresaId, codigoDebe, faltantes);
        }

        var cuentaIvaRet = await BuscarCuentaActivaAsync(retencion.EmpresaId,
            await ResolverCodigoCuentaAsync(retencion.EmpresaId, "IVA_RETENCION", _mapping.IvaRetenidoPorEntregar), faltantes);

        if (faltantes.Count > 0 || cuentaDebe == null || cuentaIvaRet == null)
            return new MotorAsientosResponse
            {
                Generada = false,
                Mensaje = "Plan de cuentas incompleto.",
                Advertencia = "Cuentas faltantes o inactivas para retención IVA: " + string.Join(", ", faltantes)
            };

        var (periodo, fechaContable) = await ResolverPeriodoImputacionMotorAsync(
            retencion.EmpresaId, periodoFiscalId, retencion.FechaRetencion);
        var origenDoc = string.IsNullOrWhiteSpace(retencion.NumeroFactura) ? "(s/n)" : retencion.NumeroFactura;

        var asiento = await _asientos.CrearAsientoAsync(new AsientoContable
        {
            EmpresaId = retencion.EmpresaId,
            PeriodoContableId = periodo.Id,
            NumeroComprobante = string.Empty,
            FechaComprobante = fechaContable,
            Concepto = $"RETENCIÓN IVA {retencion.NumeroComprobante} ({retencion.PorcentajeRetencion}%) doc {origenDoc} — {monto:0.00} Bs.",
            TipoComprobante = "Diario",
            OrigenGeneracion = OrigenGeneracionAsiento.MotorFiscal,
            Estado = "Aprobado",
            UsuarioId = usuarioId,
            Detalles = new List<AsientoDetalle>
            {
                new() { CuentaContableId = cuentaDebe.Id, Debe = monto, Haber = 0m },
                new() { CuentaContableId = cuentaIvaRet.Id, Debe = 0m, Haber = monto }
            }
        });

        retencion.AsientoContableId = asiento.Id;
        await _context.SaveChangesAsync();

        return new MotorAsientosResponse
        {
            Generada = true,
            AsientoId = asiento.Id,
            NumeroComprobante = asiento.NumeroComprobante,
            TotalDebe = monto,
            TotalHaber = monto,
            Mensaje = "Comprobante contable de retención de IVA generado."
        };
    }

    /// <summary>
    /// Reversa un comprobante contable existente en su mismo período (exige período abierto;
    /// usado en anulación coordinada de Compras, Gastos y Retenciones de IVA).
    /// </summary>
    public async Task<MotorAsientosResponse> GenerarAsientoReversoEstrictoAsync(
        int empresaId, int asientoOriginalId, DateTime fechaOperacion, string etiquetaConcepto, int usuarioId = 1)
    {
        var original = await _context.AsientosContables
            .Include(a => a.Detalles)
            .AsNoTracking()
            .FirstOrDefaultAsync(a => a.Id == asientoOriginalId && a.EmpresaId == empresaId);
        if (original == null || original.Detalles.Count == 0)
            return new MotorAsientosResponse { Generada = false, Mensaje = "Asiento original no encontrado." };

        var periodoAbierto = await _context.BuscarPeriodoAbiertoAsync(empresaId, original.FechaComprobante);
        if (periodoAbierto == null)
            throw new InvalidOperationException(
                $"No se puede anular: el período contable de la fecha {original.FechaComprobante:dd/MM/yyyy} está CERRADO.");

        var lineas = original.Detalles.Select(d => new AsientoDetalle
        {
            CuentaContableId = d.CuentaContableId,
            Debe = d.Haber,
            Haber = d.Debe,
            Referencia = d.Referencia
        }).ToList();

        var totalDebe = lineas.Sum(l => l.Debe);
        var asiento = await _asientos.CrearAsientoAsync(new AsientoContable
        {
            EmpresaId = empresaId,
            PeriodoContableId = periodoAbierto.Id,
            NumeroComprobante = string.Empty,
            FechaComprobante = fechaOperacion == default ? original.FechaComprobante : original.FechaComprobante,
            Concepto = etiquetaConcepto.Length > 500 ? etiquetaConcepto[..500] : etiquetaConcepto,
            TipoComprobante = "Diario",
            OrigenGeneracion = OrigenGeneracionAsiento.MotorFiscal,
            Estado = "Aprobado",
            UsuarioId = usuarioId,
            Detalles = lineas
        });

        return new MotorAsientosResponse
        {
            Generada = true,
            AsientoId = asiento.Id,
            NumeroComprobante = asiento.NumeroComprobante,
            TotalDebe = totalDebe,
            TotalHaber = totalDebe,
            Mensaje = "Comprobante de reverso generado."
        };
    }

    /// <summary>
    /// Reversión contable automática al anular una venta (invierte Debe ↔ Haber
    /// del asiento original, incluyendo cuentas de ingresos, IVA y pasivos de médicos).
    /// </summary>
    public async Task<MotorAsientosResponse> GenerarAsientoReversionVentaAsync(Venta venta, int usuarioId = 1)
    {
        if (!venta.AsientoContableId.HasValue)
            return new MotorAsientosResponse { Generada = false, Mensaje = "La venta no tenía asiento contable asociado." };

        var original = await _context.AsientosContables
            .Include(a => a.Detalles)
            .FirstOrDefaultAsync(a => a.Id == venta.AsientoContableId.Value && a.EmpresaId == venta.EmpresaId);

        if (original == null || original.Detalles.Count == 0 || string.Equals(original.Estado, "Anulado", StringComparison.OrdinalIgnoreCase))
            return new MotorAsientosResponse { Generada = false, Mensaje = "No hay comprobante original activo que revertir." };

        var yaExisteReverso = await _context.AsientosContables
            .AsNoTracking()
            .AnyAsync(a => a.EmpresaId == venta.EmpresaId
                && a.Estado != "Anulado"
                && a.Concepto.Contains($"REVERSO ANULACIÓN VENTA {venta.NumeroFactura}"));
        if (yaExisteReverso)
            return new MotorAsientosResponse { Generada = false, Mensaje = "La venta ya tiene comprobante de reversión." };

        var fechaReverso = DateHelper.GetVenezuelaTime();
        var periodo = await _context.BuscarPeriodoAbiertoAsync(venta.EmpresaId, fechaReverso)
            ?? await BuscarPeriodoAbiertoAsync(venta.EmpresaId, venta.FechaVenta);
        var fechaAsiento = ValidacionPeriodoFiscal.FechaDentroDelPeriodo(fechaReverso, periodo);

        var detallesReverso = original.Detalles.Select(d => new AsientoDetalle
        {
            CuentaContableId = d.CuentaContableId,
            Debe = d.Haber,
            Haber = d.Debe,
            Referencia = d.Referencia
        }).ToList();

        var concepto = $"REVERSO ANULACIÓN VENTA {venta.NumeroFactura} (Comp. {original.NumeroComprobante})";
        var asiento = await _asientos.CrearAsientoAsync(new AsientoContable
        {
            EmpresaId = venta.EmpresaId,
            PeriodoContableId = periodo.Id,
            NumeroComprobante = string.Empty,
            FechaComprobante = fechaAsiento,
            Concepto = concepto.Length > 500 ? concepto[..500] : concepto,
            TipoComprobante = "Diario",
            OrigenGeneracion = OrigenGeneracionAsiento.MotorFiscal,
            Estado = "Aprobado",
            UsuarioId = usuarioId,
            Detalles = detallesReverso
        });

        return new MotorAsientosResponse
        {
            Generada = true,
            AsientoId = asiento.Id,
            NumeroComprobante = asiento.NumeroComprobante,
            TotalDebe = asiento.TotalDebe,
            TotalHaber = asiento.TotalHaber,
            Mensaje = "Asiento de reversión de venta generado."
        };
    }

    /// <summary>
    /// Asiento al liquidar honorarios de un médico (retiene comisión clínica e ISLR):
    /// Debe Pasivo Médico (Comisión + ISLR) | Haber Ingresos Clínica (Comisión) + Haber ISLR Retenido por Pagar.
    /// Deja en la cuenta pasivo del médico exactamente el neto a pagar.
    /// </summary>
    public async Task<MotorAsientosResponse> GenerarAsientoLiquidacionMedicoAsync(
        LiquidacionMedico liq, Medico medico, int usuarioId = 1)
    {
        var montoComision = Math.Round(liq.MontoComisionClinicaBs, 2);
        var montoIslr = Math.Round(liq.MontoIslrRetenidoBs, 2);
        var totalDescuento = Math.Round(montoComision + montoIslr, 2);
        if (totalDescuento <= 0.005m)
            return new MotorAsientosResponse { Generada = true, Mensaje = "Liquidación sin comisión ni retención ISLR." };

        var faltantes = new List<string>();
        var codigoPasivo = !string.IsNullOrWhiteSpace(medico.CuentaContablePasivo)
            ? medico.CuentaContablePasivo.Trim()
            : await ResolverCodigoCuentaAsync(liq.EmpresaId, "HONORARIOS_MEDICOS_POR_PAGAR", _mapping.HonorariosMedicosPorPagar);

        var cuentaPasivo = await BuscarCuentaActivaAsync(liq.EmpresaId, codigoPasivo, faltantes);
        var cuentaIngreso = montoComision > 0.005m
            ? await BuscarCuentaActivaAsync(liq.EmpresaId,
                await ResolverCodigoCuentaAsync(liq.EmpresaId, "INGRESOS_VENTAS", _mapping.IngresosVentas), faltantes)
            : null;
        var cuentaIslr = montoIslr > 0.005m
            ? await BuscarCuentaActivaAsync(liq.EmpresaId,
                await ResolverCodigoCuentaIslrAsync(liq.EmpresaId), faltantes)
            : null;

        if (faltantes.Count > 0 || cuentaPasivo == null)
            return new MotorAsientosResponse
            {
                Generada = false,
                Mensaje = "Plan de cuentas incompleto para liquidación médica.",
                Advertencia = "Faltan cuentas activas: " + string.Join(", ", faltantes)
            };

        var periodo = await BuscarPeriodoAbiertoAsync(liq.EmpresaId, liq.FechaLiquidacion);
        var lineas = new List<AsientoDetalle>
        {
            new() { CuentaContableId = cuentaPasivo.Id, Debe = totalDescuento, Haber = 0m, Referencia = liq.NumeroLiquidacion }
        };
        if (montoComision > 0.005m && cuentaIngreso != null)
            lineas.Add(new() { CuentaContableId = cuentaIngreso.Id, Debe = 0m, Haber = montoComision, Referencia = liq.NumeroLiquidacion });
        if (montoIslr > 0.005m && cuentaIslr != null)
            lineas.Add(new() { CuentaContableId = cuentaIslr.Id, Debe = 0m, Haber = montoIslr, Referencia = liq.NumeroLiquidacion });

        var concepto = $"LIQUIDACIÓN HONORARIOS {liq.NumeroLiquidacion} — {medico.NombreCompleto} (Comisión {montoComision:0.00} Bs, ISLR {montoIslr:0.00} Bs)";
        var asiento = await _asientos.CrearAsientoAsync(new AsientoContable
        {
            EmpresaId = liq.EmpresaId,
            PeriodoContableId = periodo.Id,
            NumeroComprobante = string.Empty,
            FechaComprobante = liq.FechaLiquidacion,
            Concepto = concepto.Length > 500 ? concepto[..500] : concepto,
            TipoComprobante = "Diario",
            OrigenGeneracion = OrigenGeneracionAsiento.MotorFiscal,
            Estado = "Aprobado",
            UsuarioId = usuarioId,
            Detalles = lineas
        });

        liq.AsientoLiquidacionId = asiento.Id;
        return new MotorAsientosResponse
        {
            Generada = true,
            AsientoId = asiento.Id,
            NumeroComprobante = asiento.NumeroComprobante,
            TotalDebe = totalDescuento,
            TotalHaber = totalDescuento,
            Mensaje = "Asiento de liquidación de honorarios generado."
        };
    }

    /// <summary>
    /// Asiento de pago neto al médico: Debe Pasivo Médico | Haber Banco/Caja.
    /// </summary>
    public async Task<MotorAsientosResponse> GenerarAsientoPagoMedicoAsync(
        LiquidacionMedico liq, Medico medico, DateTime fechaPago, int usuarioId = 1)
    {
        var montoNeto = Math.Round(liq.NetoAPagarMedicoBs, 2);
        if (montoNeto <= 0.005m)
            return new MotorAsientosResponse { Generada = false, Mensaje = "El neto a pagar al médico debe ser mayor a cero." };

        var faltantes = new List<string>();
        var codigoPasivo = !string.IsNullOrWhiteSpace(medico.CuentaContablePasivo)
            ? medico.CuentaContablePasivo.Trim()
            : await ResolverCodigoCuentaAsync(liq.EmpresaId, "HONORARIOS_MEDICOS_POR_PAGAR", _mapping.HonorariosMedicosPorPagar);
        var cuentaPasivo = await BuscarCuentaActivaAsync(liq.EmpresaId, codigoPasivo, faltantes);

        CuentaContable? cuentaBanco = null;
        if (liq.CuentaContableBancoId.HasValue)
        {
            cuentaBanco = await _context.CuentasContables
                .AsNoTracking()
                .FirstOrDefaultAsync(c => c.Id == liq.CuentaContableBancoId.Value && c.EmpresaId == liq.EmpresaId);
            if (cuentaBanco != null && (!cuentaBanco.Activa || !cuentaBanco.EsMovimiento))
            {
                faltantes.Add(cuentaBanco.CodigoCuenta + " - no es una cuenta de movimiento");
                cuentaBanco = null;
            }
        }
        if (cuentaBanco == null)
            cuentaBanco = await BuscarCuentaActivaAsync(liq.EmpresaId,
                await ResolverCodigoCuentaAsync(liq.EmpresaId, "CAJA_PRINCIPAL", _mapping.Caja), faltantes);

        if (faltantes.Count > 0 || cuentaPasivo == null || cuentaBanco == null)
            return new MotorAsientosResponse
            {
                Generada = false,
                Mensaje = "Plan de cuentas incompleto para pago médico.",
                Advertencia = "Faltan cuentas activas: " + string.Join(", ", faltantes)
            };

        var periodo = await BuscarPeriodoAbiertoAsync(liq.EmpresaId, fechaPago);
        var concepto = $"PAGO HONORARIOS {liq.NumeroLiquidacion} — {medico.NombreCompleto} (Ref. {liq.ReferenciaPago ?? "-"})";
        var asiento = await _asientos.CrearAsientoAsync(new AsientoContable
        {
            EmpresaId = liq.EmpresaId,
            PeriodoContableId = periodo.Id,
            NumeroComprobante = string.Empty,
            FechaComprobante = fechaPago,
            Concepto = concepto.Length > 500 ? concepto[..500] : concepto,
            TipoComprobante = "Diario",
            OrigenGeneracion = OrigenGeneracionAsiento.MotorFiscal,
            Estado = "Aprobado",
            UsuarioId = usuarioId,
            Detalles = new List<AsientoDetalle>
            {
                new() { CuentaContableId = cuentaPasivo.Id, Debe = montoNeto, Haber = 0m, Referencia = liq.ReferenciaPago ?? liq.NumeroLiquidacion },
                new() { CuentaContableId = cuentaBanco.Id, Debe = 0m, Haber = montoNeto, Referencia = liq.ReferenciaPago ?? liq.NumeroLiquidacion }
            }
        });

        liq.AsientoPagoId = asiento.Id;
        return new MotorAsientosResponse
        {
            Generada = true,
            AsientoId = asiento.Id,
            NumeroComprobante = asiento.NumeroComprobante,
            TotalDebe = montoNeto,
            TotalHaber = montoNeto,
            Mensaje = "Asiento de pago al médico generado."
        };
    }

    /// <summary>
    /// Asiento contable para movimiento bancario directo (nota de débito/comisión/IGTF o nota de crédito/transferencia).
    /// </summary>
    public async Task<MotorAsientosResponse> GenerarAsientoMovimientoBancarioAsync(
        int empresaId,
        int cuentaContableBancoId,
        int cuentaContableContrapartidaId,
        bool esIngresoBanco,
        decimal montoBs,
        DateTime fecha,
        string concepto,
        string? referencia,
        int usuarioId = 1)
    {
        montoBs = Math.Round(Math.Abs(montoBs), 2);
        if (montoBs <= 0.005m)
            return new MotorAsientosResponse { Generada = false, Mensaje = "El monto debe ser mayor a cero." };

        var periodo = await BuscarPeriodoAbiertoAsync(empresaId, fecha);
        var refTxt = referencia ?? string.Empty;

        var detalles = esIngresoBanco
            ? new List<AsientoDetalle>
            {
                new() { CuentaContableId = cuentaContableBancoId, Debe = montoBs, Haber = 0m, Referencia = refTxt },
                new() { CuentaContableId = cuentaContableContrapartidaId, Debe = 0m, Haber = montoBs, Referencia = refTxt }
            }
            : new List<AsientoDetalle>
            {
                new() { CuentaContableId = cuentaContableContrapartidaId, Debe = montoBs, Haber = 0m, Referencia = refTxt },
                new() { CuentaContableId = cuentaContableBancoId, Debe = 0m, Haber = montoBs, Referencia = refTxt }
            };

        var asiento = await _asientos.CrearAsientoAsync(new AsientoContable
        {
            EmpresaId = empresaId,
            PeriodoContableId = periodo.Id,
            NumeroComprobante = string.Empty,
            FechaComprobante = fecha,
            Concepto = concepto.Length > 500 ? concepto[..500] : concepto,
            TipoComprobante = "Diario",
            OrigenGeneracion = OrigenGeneracionAsiento.MotorFiscal,
            Estado = "Aprobado",
            UsuarioId = usuarioId,
            Detalles = detalles
        });

        return new MotorAsientosResponse
        {
            Generada = true,
            AsientoId = asiento.Id,
            NumeroComprobante = asiento.NumeroComprobante,
            TotalDebe = montoBs,
            TotalHaber = montoBs,
            Mensaje = "Comprobante bancario generado."
        };
    }

    private static decimal MontoBs(decimal montoExt, decimal montoBase, decimal tasa)
        => montoExt != 0m
            ? montoExt
            : Math.Round(montoBase * (tasa > 0 ? tasa : 1m), 2, MidpointRounding.AwayFromZero);

    /// <summary>
    /// Código de cuenta BASE de una operación: consulta primero el catálogo de
    /// conceptos de la empresa con TipoOperacion = "SISTEMA" (clave canónica
    /// tipo IVA_DEBITO, CAJA_PRINCIPAL, CXC_CLIENTES… configurada desde el
    /// panel 🧮 Conceptos). Si la empresa no tiene ese concepto configurado,
    /// se usa el mapping global (appsettings) como valor por defecto, de modo
    /// que ninguna empresa existente deja de contabilizar.
    /// </summary>
    private async Task<CuentaContable?> ResolverCuentaExcedenteNotaAsync(
        int empresaId,
        int? cuentaContableExcedenteId,
        string claveSistema,
        List<string> faltantes)
    {
        if (cuentaContableExcedenteId.HasValue && cuentaContableExcedenteId.Value > 0)
        {
            var ctaManual = await _context.CuentasContables
                .AsNoTracking()
                .FirstOrDefaultAsync(c => c.Id == cuentaContableExcedenteId.Value && c.EmpresaId == empresaId);
            if (ctaManual == null)
            {
                faltantes.Add($"Cuenta manual #{cuentaContableExcedenteId.Value} no existe en la empresa");
                return null;
            }
            if (!ctaManual.Activa)
            {
                faltantes.Add($"{ctaManual.CodigoCuenta} ({ctaManual.NombreCuenta}) - cuenta inactiva");
                return null;
            }
            if (!ctaManual.EsMovimiento)
            {
                faltantes.Add($"{ctaManual.CodigoCuenta} ({ctaManual.NombreCuenta}) - no es una cuenta de movimiento");
                return null;
            }
            return ctaManual;
        }

        var concepto = await _context.ConceptosOperacionales
            .AsNoTracking()
            .FirstOrDefaultAsync(c => c.EmpresaId == empresaId
                && c.TipoOperacion == "SISTEMA"
                && c.NombreConcepto == claveSistema);

        if (concepto == null || (string.IsNullOrWhiteSpace(concepto.CuentaContable) && !concepto.CuentaContableId.HasValue))
        {
            faltantes.Add($"Clave SISTEMA '{claveSistema}' sin cuenta asignada en Conceptos → ⚙️ SISTEMA");
            return null;
        }

        CuentaContable? ctaSis = null;
        if (concepto.CuentaContableId.HasValue)
        {
            ctaSis = await _context.CuentasContables
                .AsNoTracking()
                .FirstOrDefaultAsync(c => c.Id == concepto.CuentaContableId.Value && c.EmpresaId == empresaId);
        }
        if (ctaSis == null && !string.IsNullOrWhiteSpace(concepto.CuentaContable))
        {
            var codNorm = concepto.CuentaContable.Trim();
            ctaSis = await _context.CuentasContables
                .AsNoTracking()
                .FirstOrDefaultAsync(c => c.EmpresaId == empresaId && c.CodigoCuenta == codNorm);
        }

        if (ctaSis == null)
        {
            faltantes.Add($"Concepto SISTEMA '{claveSistema}' apunta a cuenta inexistente ({concepto.CuentaContable})");
            return null;
        }
        if (!ctaSis.Activa || !ctaSis.EsMovimiento)
        {
            faltantes.Add($"Concepto SISTEMA '{claveSistema}' apunta a '{ctaSis.CodigoCuenta} · {ctaSis.NombreCuenta}' (inactiva o no es de movimiento)");
            return null;
        }
        return ctaSis;
    }

    private async Task<string> ResolverCodigoCuentaProveedorAsync(int empresaId, int? codigoProv)
    {
        if (codigoProv.HasValue && codigoProv.Value > 0)
        {
            var prov = await _context.Proveedores
                .AsNoTracking()
                .Where(p => p.EmpresaId == empresaId && p.CodigoProv == codigoProv.Value)
                .Select(p => new { p.CuentaContableCxpId, p.Cuentaasociadaconta })
                .FirstOrDefaultAsync();

            if (prov?.CuentaContableCxpId.HasValue == true)
            {
                var cod = await _context.CuentasContables
                    .AsNoTracking()
                    .Where(c => c.Id == prov.CuentaContableCxpId.Value && c.EmpresaId == empresaId && c.Activa && c.EsMovimiento)
                    .Select(c => c.CodigoCuenta)
                    .FirstOrDefaultAsync();
                if (!string.IsNullOrWhiteSpace(cod))
                    return cod.Trim();
            }
            if (!string.IsNullOrWhiteSpace(prov?.Cuentaasociadaconta))
                return prov.Cuentaasociadaconta.Trim();
        }
        return await ResolverCodigoCuentaAsync(empresaId, "PROVEEDORES", _mapping.Proveedores);
    }

    private async Task<string> ResolverCodigoCuentaIslrAsync(int empresaId)
    {
        var concepto = await _context.ConceptosOperacionales
            .AsNoTracking()
            .Where(c => c.EmpresaId == empresaId
                && c.TipoOperacion == "SISTEMA"
                && (c.NombreConcepto == "ISLR_RETENIDO_POR_ENTERAR"
                    || c.NombreConcepto == "ISLR_RETENCION"
                    || c.NombreConcepto == "ISLR_RETENIDO"))
            .OrderByDescending(c => c.NombreConcepto == "ISLR_RETENIDO_POR_ENTERAR")
            .ThenByDescending(c => c.NombreConcepto == "ISLR_RETENCION")
            .FirstOrDefaultAsync();

        if (concepto != null)
        {
            if (concepto.CuentaContableId.HasValue)
            {
                var cta = await _context.CuentasContables
                    .AsNoTracking()
                    .FirstOrDefaultAsync(c => c.Id == concepto.CuentaContableId.Value && c.EmpresaId == empresaId && c.Activa && c.EsMovimiento);
                if (cta != null) return cta.CodigoCuenta.Trim();
            }
            if (!string.IsNullOrWhiteSpace(concepto.CuentaContable))
                return concepto.CuentaContable.Trim();
        }
        return _mapping.IslrRetenidoPorPagar;
    }

    private async Task<string> ResolverCodigoCuentaAsync(int empresaId, string claveSistema, string codigoMapping)
    {
        var concepto = await _context.ConceptosOperacionales
            .AsNoTracking()
            .FirstOrDefaultAsync(c => c.EmpresaId == empresaId
                && c.TipoOperacion == "SISTEMA"
                && c.NombreConcepto == claveSistema);

        if (concepto?.CuentaContableId.HasValue == true)
        {
            var ctaPorId = await _context.CuentasContables
                .AsNoTracking()
                .Where(c => c.Id == concepto.CuentaContableId.Value && c.EmpresaId == empresaId)
                .Select(c => c.CodigoCuenta)
                .FirstOrDefaultAsync();
            if (!string.IsNullOrWhiteSpace(ctaPorId))
                return ctaPorId.Trim();
        }

        var codigo = concepto?.CuentaContable?.Trim();
        return string.IsNullOrWhiteSpace(codigo) ? codigoMapping : codigo;
    }

    /// <summary>Cuenta válida para asiento: debe existir, estar activa y ser de movimiento.</summary>
    private async Task<CuentaContable?> BuscarCuentaActivaAsync(int empresaId, string codigo, List<string> faltantes)
    {
        var codigoNormalizado = codigo?.Trim();
        if (string.IsNullOrWhiteSpace(codigoNormalizado))
        {
            if (!faltantes.Contains("Cuenta no definida"))
                faltantes.Add("Cuenta no definida");
            return null;
        }

        var cuenta = await _context.CuentasContables
            .AsNoTracking()
            .FirstOrDefaultAsync(c => c.EmpresaId == empresaId
                && c.CodigoCuenta == codigoNormalizado);

        if (cuenta == null)
        {
            if (!faltantes.Contains(codigoNormalizado))
                faltantes.Add(codigoNormalizado);
            return null;
        }

        if (!cuenta.Activa)
        {
            var valor = $"{codigoNormalizado} ({cuenta.NombreCuenta}) - cuenta inactiva";
            if (!faltantes.Contains(valor))
                faltantes.Add(valor);
            return null;
        }

        if (!cuenta.EsMovimiento)
        {
            var valor = $"{codigoNormalizado} ({cuenta.NombreCuenta}) - no es una cuenta de movimiento";
            if (!faltantes.Contains(valor))
                faltantes.Add(valor);
            return null;
        }

        return cuenta;
    }

    /// <summary>
    /// Periodo ABIERTO de la empresa que contiene la fecha de la operación.
    /// Sin periodo no se contabiliza (lanza InvalidOperationException → HTTP 400).
    /// El desempate a igual fecha prefiere el subperiodo MENSUAL sobre el ANUAL
    /// (mismo criterio que el cierre de periodo) vía ValidacionPeriodoFiscal.
    /// </summary>
    private async Task<PeriodoContable> BuscarPeriodoAbiertoAsync(int empresaId, DateTime fecha)
    {
        var periodo = await _context.BuscarPeriodoAbiertoAsync(empresaId, fecha);
        return periodo ?? throw new InvalidOperationException(
            $"No hay un periodo contable ABIERTO de la empresa {empresaId} que contenga la fecha {fecha:dd/MM/yyyy}. Cree o abra el periodo antes de contabilizar.");
    }

    /// <summary>
    /// Periodo de IMPUTACIÓN del asiento (Art. 33/35 LIVA, Art. 75 PA 0071):
    /// usa PeriodoFiscalId si viene informado (selector del formulario); si no
    /// (legado) el periodo abierto que contiene la fecha de EMISIÓN. Devuelve
    /// también la fecha contable dentro de ese periodo (hoy si cae dentro, si no
    /// el primer día del periodo de imputación).
    /// </summary>
    private async Task<(PeriodoContable Periodo, DateTime FechaContable)> ResolverPeriodoImputacionMotorAsync(
        int empresaId, int? periodoFiscalId, DateTime fechaEmision)
    {
        var periodo = await _context.ResolverPeriodoImputacionAsync(empresaId, periodoFiscalId, fechaEmision, "documento");
        var fecha = periodoFiscalId.HasValue
            ? ValidacionPeriodoFiscal.FechaDentroDelPeriodo(DateHelper.GetVenezuelaTime(), periodo)
            : fechaEmision;
        return (periodo, fecha);
    }

    /// <summary>
    /// Sincroniza la fecha y el periodo contable del asiento automático de una COMPRA
    /// cuando el usuario corrige la fecha de emisión o su periodo de imputación, sin
    /// anular el comprobante ni marcarlo como modificado manualmente.
    /// </summary>
    public Task<MotorAsientosResponse> SincronizarFechaAsientoCompraAsync(Compra compra, int usuarioId = 1)
        => SincronizarFechaAsientoDocumentoAsync(
            compra.EmpresaId,
            compra.AsientoContableId,
            compra.PeriodoFiscalId,
            compra.FechaCompra,
            $"COMPRA {compra.NumeroFactura ?? "(s/n)"}",
            usuarioId);

    /// <summary>
    /// Sincroniza la fecha y el periodo contable del asiento automático de un GASTO
    /// fiscal cuando el usuario corrige la fecha o el periodo de imputación.
    /// </summary>
    public Task<MotorAsientosResponse> SincronizarFechaAsientoGastoAsync(Gasto gasto, int usuarioId = 1)
        => SincronizarFechaAsientoDocumentoAsync(
            gasto.EmpresaId,
            gasto.AsientoContableId,
            gasto.PeriodoFiscalId,
            gasto.Fecha,
            $"GASTO {gasto.NumeroFactura ?? gasto.Concepto}",
            usuarioId);

    /// <summary>
    /// Sincroniza la fecha y el periodo contable del asiento automático de una VENTA
    /// declarativa cuando el usuario corrige la fecha de emisión, sin anular el
    /// comprobante ni marcarlo como modificado manualmente.
    /// </summary>
    public Task<MotorAsientosResponse> SincronizarFechaAsientoVentaAsync(Venta venta, int usuarioId = 1)
        => SincronizarFechaAsientoDocumentoAsync(
            venta.EmpresaId,
            venta.AsientoContableId,
            null,
            venta.FechaVenta,
            $"VENTA {venta.NumeroFactura}",
            usuarioId);

    /// <summary>
    /// Sincroniza la fecha y el periodo contable del asiento automático de un RESUMEN Z
    /// de máquina fiscal cuando el usuario corrige la fecha del cierre.
    /// </summary>
    public Task<MotorAsientosResponse> SincronizarFechaAsientoResumenVentaAsync(ResumenVentaFiscal resumen, int usuarioId = 1)
        => SincronizarFechaAsientoDocumentoAsync(
            resumen.EmpresaId,
            resumen.AsientoContableId,
            null,
            resumen.Fecha,
            $"RESUMEN Z {resumen.NumeroZ}",
            usuarioId);

    private async Task<MotorAsientosResponse> SincronizarFechaAsientoDocumentoAsync(
        int empresaId,
        int? asientoContableId,
        int? periodoFiscalId,
        DateTime fechaEmision,
        string origenDescripcion,
        int usuarioId)
    {
        if (!asientoContableId.HasValue)
        {
            return new MotorAsientosResponse
            {
                Generada = false,
                Mensaje = "El documento no posee comprobante contable vinculado."
            };
        }

        var asiento = await _context.AsientosContables
            .FirstOrDefaultAsync(a => a.Id == asientoContableId.Value && a.EmpresaId == empresaId);

        if (asiento == null || string.Equals(asiento.Estado, "Anulado", StringComparison.OrdinalIgnoreCase))
        {
            return new MotorAsientosResponse
            {
                Generada = false,
                Mensaje = "El comprobante contable vinculado no existe o está anulado."
            };
        }

        var periodoActual = await _context.PeriodosContables
            .AsNoTracking()
            .FirstOrDefaultAsync(p => p.Id == asiento.PeriodoContableId && p.EmpresaId == empresaId);

        if (periodoActual != null &&
            (periodoActual.Cerrado || string.Equals(periodoActual.Estado, "Cerrado", StringComparison.OrdinalIgnoreCase)))
        {
            throw new InvalidOperationException(
                $"No se puede sincronizar la fecha porque el periodo contable «{periodoActual.Nombre}» del comprobante {asiento.NumeroComprobante} está CERRADO.");
        }

        var periodoDestino = periodoFiscalId.HasValue
            ? await _context.ResolverPeriodoImputacionAsync(empresaId, periodoFiscalId, fechaEmision, origenDescripcion)
            : await BuscarPeriodoAbiertoAsync(empresaId, fechaEmision);

        if (fechaEmision.Date > periodoDestino.FechaFin.Date)
        {
            throw new InvalidOperationException(
                $"La fecha de emisión {fechaEmision:dd/MM/yyyy} no puede ser posterior al cierre del periodo contable «{periodoDestino.Nombre}».");
        }

        var fechaContable = (fechaEmision.Date >= periodoDestino.FechaInicio.Date && fechaEmision.Date <= periodoDestino.FechaFin.Date)
            ? fechaEmision.Date
            : ValidacionPeriodoFiscal.FechaDentroDelPeriodo(asiento.FechaComprobante, periodoDestino);

        var numeroAnterior = asiento.NumeroComprobante;
        var fechaAnterior = asiento.FechaComprobante;
        var prefijoAnterior = fechaAnterior.ToString("yyMM", CultureInfo.InvariantCulture);
        var prefijoNuevo = fechaContable.ToString("yyMM", CultureInfo.InvariantCulture);

        if (!string.Equals(prefijoAnterior, prefijoNuevo, StringComparison.Ordinal))
            asiento.NumeroComprobante = await _asientos.GenerarNumeroComprobanteAsync(empresaId, fechaContable);

        asiento.PeriodoContableId = periodoDestino.Id;
        asiento.FechaComprobante = fechaContable;

        var tagEmision = $" (Emisión: {fechaEmision:dd/MM/yyyy})";
        var conceptoActual = asiento.Concepto ?? string.Empty;
        if (Regex.IsMatch(conceptoActual, @"\s*\(Emisión:\s*\d{2}/\d{2}/\d{4}\)"))
        {
            conceptoActual = Regex.Replace(conceptoActual, @"\s*\(Emisión:\s*\d{2}/\d{2}/\d{4}\)", tagEmision);
        }
        else if (fechaEmision.Date < periodoDestino.FechaInicio.Date)
        {
            conceptoActual += tagEmision;
        }
        asiento.Concepto = conceptoActual.Length > 500 ? conceptoActual[..500] : conceptoActual;
        asiento.FechaUltimaModificacion = DateTime.Now;

        var usuarioNombre = await _context.Usuarios
            .AsNoTracking()
            .Where(u => u.Id == usuarioId)
            .Select(u => u.Username)
            .FirstOrDefaultAsync() ?? "Sistema";

        var cambioNumero = numeroAnterior != asiento.NumeroComprobante
            ? $" Comprobante renumerado: {numeroAnterior} -> {asiento.NumeroComprobante}."
            : string.Empty;

        _context.AuditoriasContables.Add(new AuditoriaContable
        {
            Fecha = DateTime.Now,
            Usuario = usuarioNombre,
            Accion = "Sincronización de fecha",
            Detalle = $"Fecha actualizada desde {origenDescripcion}: {fechaAnterior:dd/MM/yyyy} -> {asiento.FechaComprobante:dd/MM/yyyy} (Emisión: {fechaEmision:dd/MM/yyyy}).{cambioNumero}",
            AsientoContableId = asiento.Id
        });

        await _context.SaveChangesAsync();

        return new MotorAsientosResponse
        {
            Generada = true,
            AsientoId = asiento.Id,
            NumeroComprobante = asiento.NumeroComprobante,
            TotalDebe = asiento.TotalDebe,
            TotalHaber = asiento.TotalHaber,
            Mensaje = "Fecha del comprobante contable sincronizada correctamente."
        };
    }
}