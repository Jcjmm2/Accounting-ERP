using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using Tyted.API.Helpers;
using Tyted.API.Models;

namespace Tyted.API.Services;

/// <summary>
/// Generador de ARCHIVOS SENIAT (Fase 5):
///  - TXT de Retenciones de IVA por quincena (Forma 99035): 16 columnas A-P
///    separadas por TABULADOR, según la especificación técnica del Portal
///    Fiscal ("Cómo realizar un Archivo TXT de Retención de IVA").
///  - XML de Retenciones de ISLR mensual: Manual Técnico SENIAT v2.3
///    (N° 60.40.40.039), esquema 4.1 "Declaración de Salarios y Otras
///    Retenciones": raíz &lt;RelacionRetencionesISLR RifAgente Periodo&gt; y
///    &lt;DetalleRetencion&gt; con orden de secuencia fijo.
/// Todo el cálculo usa decimal (nunca double) con culture EXPLÍCITA: las
/// cifras fiscales no dependen de la configuración regional del servidor.
/// </summary>
public static class DeclaracionesSeniatService
{
    /// <summary>RIF SENIAT: letra (V,E,J,P,G) + 9 dígitos (t_Rif del XSD).</summary>
    private const string PatronRif = "^[VEJPG][0-9]{9}$";

    /// <summary>Código de concepto de retención: 3 dígitos (t_Codigo del XSD).</summary>
    private const string PatronCodigo = "^[0-9]{3}$";

    /// <summary>
    /// Montos del TXT: 2 decimales con SEPARADOR DECIMAL COMA y sin separador
    /// de miles (p. ej. 15000,63), como los produce el modelo oficial de Excel
    /// en español al "Guardar como texto (Delimitado por tabulaciones)".
    /// Constante centralizada: si la especificación vigente del Portal Fiscal
    /// exigiera otra variante, se ajusta aquí y los tests la reflejan.
    /// </summary>
    private static readonly CultureInfo CulturaMontoTxt = new("es-VE");

    /// <summary>
    /// Cortes de la quincena (art. 14 Providencia SNAT/2025/000054): 1-15 y
    /// 16-fin de mes.
    /// </summary>
    public static (DateTime fechaInicio, DateTime fechaFin) RangoQuincena(int anio, int mes, int quincena)
    {
        if (quincena == 1)
            return (new DateTime(anio, mes, 1), new DateTime(anio, mes, 15, 23, 59, 59));

        return (new DateTime(anio, mes, 16),
                new DateTime(anio, mes, DateTime.DaysInMonth(anio, mes), 23, 59, 59));
    }

    // -------------------------------------------------------------------------
    // TXT DE RETENCIONES DE IVA (QUINCENAL — FORMA 99035)
    // Columnas: A RIF agente | B Periodo | C Fecha factura | D Tipo operación |
    // E Tipo doc | F RIF proveedor | G N° documento | H N° control |
    // I Monto total | J Base imponible | K IVA retenido | L Doc afectado |
    // M N° comprobante | N Monto exento | O Alícuota | P N° expediente
    // -------------------------------------------------------------------------
    public static (byte[] contenido, string nombreArchivo) GenerarTxtIva(
        Empresa empresa, IEnumerable<RetencionIvaEmitida> retenciones, int anio, int mes, int quincena)
    {
        var rifAgente = NormalizarRif(empresa?.RIF);
        if (!Regex.IsMatch(rifAgente, PatronRif))
            throw new InvalidOperationException(
                $"El RIF de la empresa («{empresa?.RIF}») no tiene el formato SENIAT (letra V/E/J/P/G + 9 dígitos).");

        var periodo = FormatoPeriodo(anio, mes);
        var errores = new List<string>();
        var lineas = new List<string>();

        foreach (var r in retenciones ?? Enumerable.Empty<RetencionIvaEmitida>())
        {
            var rifProveedor = NormalizarRif(r.ProveedorRif);
            if (!Regex.IsMatch(rifProveedor, PatronRif))
                errores.Add($"Comprobante {r.NumeroComprobante}: RIF del proveedor inválido («{r.ProveedorRif}»).");

            // C: fecha de la factura origen (compra o gasto); sin vínculo se usa la de emisión.
            var fechaFactura = (r.Compra?.FechaCompra ?? r.Gasto?.Fecha ?? r.FechaRetencion)
                .ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);

            // E: 01 Factura, 02 Nota de Débito, 03 Nota de Crédito.
            var tipoDocumento = (r.Compra?.TipoTransaccion ?? r.Gasto?.TipoTransaccion ?? "01").Trim();
            if (tipoDocumento is not ("01" or "02" or "03")) tipoDocumento = "01";

            var numeroFactura = IdentificacionFiscalHelper.SanitizarParaSeniat(string.IsNullOrWhiteSpace(r.NumeroFactura) ? "0" : r.NumeroFactura);
            var numeroControl = IdentificacionFiscalHelper.SanitizarParaSeniat(r.NumeroControl);
            var montoExento = Math.Max(0m, r.MontoFacturaBs - r.BaseImponibleBs - r.IvaCalculadoBs);

            lineas.Add(string.Join("\t",
                rifAgente,                               // A: RIF del Agente de Retención
                periodo,                                 // B: Periodo Impositivo (AAAAMM)
                fechaFactura,                            // C: Fecha de Factura
                "C",                                     // D: Tipo de Operación (C = compras)
                tipoDocumento,                           // E: Tipo de documento
                rifProveedor,                            // F: RIF del Proveedor
                numeroFactura,                           // G: Número de Documento
                numeroControl,                           // H: Número de Control
                FormatearMontoTxt(r.MontoFacturaBs),     // I: Monto total del documento
                FormatearMontoTxt(r.BaseImponibleBs),    // J: Base Imponible
                FormatearMontoTxt(r.MontoRetenidoBs),    // K: Monto del IVA Retenido
                "0",                                     // L: Documento afectado (sin datos en el modelo)
                r.NumeroComprobante,                     // M: Número de Comprobante de Retención
                FormatearMontoTxt(montoExento),          // N: Monto Exento del IVA
                FormatearDecimal(r.PorcentajeRetencion), // O: Alícuota (75 | 100)
                string.Empty));                          // P: N° de Expediente (sin datos en el modelo)
        }

        if (errores.Count > 0)
            throw new InvalidOperationException("El TXT de IVA no puede generarse:\n- " + UnirErrores(errores));

        // PAGO CERO (art. 15 Providencia 0054): se declara aunque no haya habido
        // retenciones; en ese caso el archivo lleva UNA única línea con el RIF
        // del agente, el periodo (AAAAMM) y "0" en el resto de las 14 columnas:
        //   J300750949<TAB>202609<TAB>0<TAB>0… (16 columnas A-P).
        if (lineas.Count == 0)
            lineas.Add($"{rifAgente}\t{periodo}\t{string.Join("\t", Enumerable.Repeat("0", 14))}");

        var contenido = string.Join("\r\n", lineas) + "\r\n";

        var bytes = Encoding.GetEncoding("ISO-8859-1").GetBytes(contenido);
        return (bytes, $"RetIVA_{rifAgente}_{periodo}_Q{quincena}.txt");
    }

    // -------------------------------------------------------------------------
    // XML DE RETENCIONES DE ISLR (MENSUAL) — Manual Técnico SENIAT v2.3, 4.1
    // -------------------------------------------------------------------------
    public static ResultadoValidacionXmlIslr ValidarXmlIslr(
        Empresa? empresa,
        IEnumerable<RetencionIslrEmitida> retenciones,
        int anio,
        int mes,
        bool periodoCerradoEnConfig = false)
    {
        var periodo = FormatoPeriodo(anio, mes);
        var errores = new List<ErrorValidacionXmlIslr>();
        var advertencias = new List<string>();

        var rifAgente = NormalizarRif(empresa?.RIF ?? string.Empty);
        if (!Regex.IsMatch(rifAgente, PatronRif))
        {
            errores.Add(new ErrorValidacionXmlIslr
            {
                NumeroComprobante = "EMPRESA",
                Origen = "EMPRESA",
                Campo = "RifAgente",
                Mensaje = $"El RIF de la empresa («{empresa?.RIF}») no tiene el formato SENIAT (letra V/E/J/P/G + 9 dígitos)."
            });
        }

        var activas = (retenciones ?? Enumerable.Empty<RetencionIslrEmitida>())
            .Where(r => string.Equals(r.Estado, "Emitida", StringComparison.OrdinalIgnoreCase) && r.MontoRetenidoBs > 0m)
            .ToList();

        int cntCompras = 0, cntGastos = 0, cntMedicos = 0;

        foreach (var r in activas)
        {
            var origen = r.LiquidacionMedicoId.HasValue
                ? "MEDICO"
                : (r.GastoId.HasValue ? "GASTO" : "COMPRA");
            var docId = r.LiquidacionMedicoId ?? r.GastoId ?? r.CompraId;

            if (origen == "MEDICO") cntMedicos++;
            else if (origen == "GASTO") cntGastos++;
            else cntCompras++;

            if (r.FechaRetencion.Year != anio || r.FechaRetencion.Month != mes)
            {
                errores.Add(new ErrorValidacionXmlIslr
                {
                    RetencionId = r.Id,
                    NumeroComprobante = r.NumeroComprobante,
                    Origen = origen,
                    DocumentoId = docId,
                    Campo = "FechaOperacion",
                    Mensaje = $"Comprobante {r.NumeroComprobante}: la fecha de operación ({r.FechaRetencion:dd/MM/yyyy}) está fuera del período {periodo}."
                });
            }

            var (rifRetenido, rawFactura, rawControl, codigoConcepto, controlInvalidado, motivoControl) =
                ResolverDatosParaXml(r);

            if (!Regex.IsMatch(rifRetenido, PatronRif))
            {
                errores.Add(new ErrorValidacionXmlIslr
                {
                    RetencionId = r.Id,
                    NumeroComprobante = r.NumeroComprobante,
                    Origen = origen,
                    DocumentoId = docId,
                    Campo = "RifRetenido",
                    Mensaje = $"Comprobante {r.NumeroComprobante}: RIF del sujeto retenido inválido o vacío («{rifRetenido}»)."
                });
            }

            if (string.IsNullOrWhiteSpace(rawFactura))
            {
                errores.Add(new ErrorValidacionXmlIslr
                {
                    RetencionId = r.Id,
                    NumeroComprobante = r.NumeroComprobante,
                    Origen = origen,
                    DocumentoId = docId,
                    Campo = "NumeroFactura",
                    Mensaje = $"Comprobante {r.NumeroComprobante}: N° de factura/documento vacío."
                });
            }

            if (controlInvalidado)
            {
                errores.Add(new ErrorValidacionXmlIslr
                {
                    RetencionId = r.Id,
                    NumeroComprobante = r.NumeroComprobante,
                    Origen = origen,
                    DocumentoId = docId,
                    Campo = "NumeroControl",
                    Mensaje = motivoControl ?? $"Comprobante {r.NumeroComprobante}: N° de control inválido."
                });
            }

            if (!Regex.IsMatch(codigoConcepto, PatronCodigo))
            {
                errores.Add(new ErrorValidacionXmlIslr
                {
                    RetencionId = r.Id,
                    NumeroComprobante = r.NumeroComprobante,
                    Origen = origen,
                    DocumentoId = docId,
                    Campo = "CodigoConcepto",
                    Mensaje = $"Comprobante {r.NumeroComprobante}: código de concepto SENIAT ausente o inválido («{codigoConcepto}»). Se requieren 3 dígitos numéricos."
                });
            }

            if (r.BaseImponibleBs <= 0m)
            {
                errores.Add(new ErrorValidacionXmlIslr
                {
                    RetencionId = r.Id,
                    NumeroComprobante = r.NumeroComprobante,
                    Origen = origen,
                    DocumentoId = docId,
                    Campo = "MontoOperacion",
                    Mensaje = $"Comprobante {r.NumeroComprobante}: el monto de operación debe ser mayor a cero ({r.BaseImponibleBs:0.00})."
                });
            }

            var porcentaje = Math.Round(r.PorcentajeRetencion, 2);
            if (porcentaje <= 0m || porcentaje > 100m)
            {
                errores.Add(new ErrorValidacionXmlIslr
                {
                    RetencionId = r.Id,
                    NumeroComprobante = r.NumeroComprobante,
                    Origen = origen,
                    DocumentoId = docId,
                    Campo = "PorcentajeRetencion",
                    Mensaje = $"Comprobante {r.NumeroComprobante}: porcentaje de retención inválido ({r.PorcentajeRetencion:0.##}%). Debe ser > 0 y <= 100."
                });
            }
        }

        if (activas.Count == 0)
            advertencias.Add("No existen retenciones de ISLR vigentes (Estado = Emitida y Monto > 0) en el período seleccionado.");

        string estadoPeriodo;
        if (activas.Count == 0)
            estadoPeriodo = periodoCerradoEnConfig ? "DECLARADA" : "SIN_MOVIMIENTO";
        else if (activas.All(x => string.Equals(x.EstadoDeclaracion, "DECLARADA", StringComparison.OrdinalIgnoreCase)))
            estadoPeriodo = "DECLARADA";
        else if (activas.Any(x => string.Equals(x.EstadoDeclaracion, "DECLARADA", StringComparison.OrdinalIgnoreCase)))
            estadoPeriodo = "PARCIAL";
        else
            estadoPeriodo = "PENDIENTE";

        return new ResultadoValidacionXmlIslr
        {
            Valido = errores.Count == 0,
            Periodo = periodo,
            TotalRegistros = activas.Count,
            TotalBaseBs = Math.Round(activas.Sum(r => r.BaseImponibleBs), 2, MidpointRounding.AwayFromZero),
            TotalRetenidoBs = Math.Round(activas.Sum(r => r.MontoRetenidoBs), 2, MidpointRounding.AwayFromZero),
            EstadoPeriodo = estadoPeriodo,
            Errores = errores,
            Advertencias = advertencias,
            ResumenOrigenes = new ResumenOrigenesXml
            {
                Compras = cntCompras,
                Gastos = cntGastos,
                Medicos = cntMedicos
            }
        };
    }

    public static (byte[] contenido, string nombreArchivo) GenerarXmlIslr(
        Empresa empresa, IEnumerable<RetencionIslrEmitida> retenciones, int anio, int mes)
    {
        var activas = (retenciones ?? Enumerable.Empty<RetencionIslrEmitida>())
            .Where(r => string.Equals(r.Estado, "Emitida", StringComparison.OrdinalIgnoreCase) && r.MontoRetenidoBs > 0m)
            .ToList();

        if (activas.Count == 0)
        {
            var rifCheck = NormalizarRif(empresa?.RIF ?? string.Empty);
            if (!Regex.IsMatch(rifCheck, PatronRif))
                throw new InvalidOperationException(
                    $"El RIF de la empresa («{empresa?.RIF}») no tiene el formato SENIAT (letra V/E/J/P/G + 9 dígitos).");

            throw new InvalidOperationException(
                "No hay retenciones de ISLR emitidas en el periodo seleccionado: no hay archivo XML que generar.");
        }

        var validacion = ValidarXmlIslr(empresa, activas, anio, mes);
        if (!validacion.Valido)
        {
            throw new InvalidOperationException(
                "El XML de ISLR no puede generarse:\n" + UnirErrores(validacion.Errores.Select(e => e.Mensaje).ToList()));
        }

        var rifAgente = NormalizarRif(empresa?.RIF ?? string.Empty);
        var incluirFechaOperacion = empresa?.IncluirFechaOperacionXml == true;
        var detalles = new List<XElement>();

        foreach (var r in activas)
        {
            var (rifRetenido, rawFactura, rawControl, codigo, _, _) = ResolverDatosParaXml(r);

            var factura = SanitizarAlfanumerico(IdentificacionFiscalHelper.SanitizarParaSeniat(rawFactura));
            if (factura.Length == 0) factura = "0";
            else if (factura.Length > 10) factura = factura[^10..];

            string control;
            if (string.Equals(rawControl?.Trim(), "NA", StringComparison.OrdinalIgnoreCase) || string.IsNullOrWhiteSpace(rawControl))
                control = "NA";
            else
            {
                control = SanitizarAlfanumerico(IdentificacionFiscalHelper.SanitizarParaSeniat(rawControl));
                if (control.Length == 0) control = "NA";
                else if (control.Length > 8) control = control[^8..];
            }

            var porcentaje = Math.Round(r.PorcentajeRetencion, 2);
            var porcentajeTexto = r.EsTarifa2 ? FormatearMontoXml(porcentaje) : FormatearDecimal(porcentaje);

            var detalle = new XElement("DetalleRetencion",
                new XElement("RifRetenido", rifRetenido),
                new XElement("NumeroFactura", factura),
                new XElement("NumeroControl", control),
                new XElement("CodigoConcepto", codigo),
                new XElement("MontoOperacion", FormatearMontoXml(r.BaseImponibleBs)),
                new XElement("PorcentajeRetencion", porcentajeTexto));

            if (incluirFechaOperacion)
                detalle.Add(new XElement("FechaOperacion", r.FechaRetencion.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture)));

            detalles.Add(detalle);
        }

        var periodo = FormatoPeriodo(anio, mes);
        var documento = new XDocument(
            new XDeclaration("1.0", "utf-8", null),
            new XElement("RelacionRetencionesISLR",
                new XAttribute("RifAgente", rifAgente),
                new XAttribute("Periodo", periodo),
                detalles));

        using var memoria = new MemoryStream();
        using (var escritor = XmlWriter.Create(memoria, new XmlWriterSettings
        {
            Encoding = new UTF8Encoding(false), // UTF-8 SIN BOM
            Indent = true
        }))
        {
            documento.Save(escritor);
        }

        return (memoria.ToArray(), $"RetISLR_{rifAgente}_{periodo}.xml");
    }

    private static (string RifRetenido, string Factura, string Control, string CodigoConcepto, bool ControlInvalidado, string? MotivoControl)
        ResolverDatosParaXml(RetencionIslrEmitida r)
    {
        string rawRif;
        string rawFactura;
        string? rawControl;

        if (r.LiquidacionMedicoId.HasValue)
        {
            rawRif = !string.IsNullOrWhiteSpace(r.LiquidacionMedico?.Medico?.Rif)
                ? r.LiquidacionMedico.Medico.Rif
                : r.ProveedorRif;
            rawFactura = !string.IsNullOrWhiteSpace(r.LiquidacionMedico?.NumeroFacturaMedico)
                ? r.LiquidacionMedico.NumeroFacturaMedico!
                : (!string.IsNullOrWhiteSpace(r.NumeroFactura)
                    ? r.NumeroFactura
                    : (r.LiquidacionMedico?.NumeroLiquidacion ?? string.Empty));
            rawControl = !string.IsNullOrWhiteSpace(r.LiquidacionMedico?.NumeroControlMedico)
                ? r.LiquidacionMedico.NumeroControlMedico
                : (!string.IsNullOrWhiteSpace(r.NumeroControl) ? r.NumeroControl : "NA");
        }
        else if (r.CompraId.HasValue)
        {
            rawRif = !string.IsNullOrWhiteSpace(r.Compra?.Proveedor?.RIF)
                ? r.Compra.Proveedor.RIF
                : r.ProveedorRif;
            rawFactura = !string.IsNullOrWhiteSpace(r.NumeroFactura)
                ? r.NumeroFactura
                : (r.Compra?.NumeroFactura ?? string.Empty);
            rawControl = !string.IsNullOrWhiteSpace(r.NumeroControl)
                ? r.NumeroControl
                : r.Compra?.NumeroControl;
        }
        else if (r.GastoId.HasValue)
        {
            rawRif = !string.IsNullOrWhiteSpace(r.Gasto?.Proveedor?.RIF)
                ? r.Gasto.Proveedor.RIF
                : r.ProveedorRif;
            rawFactura = !string.IsNullOrWhiteSpace(r.NumeroFactura)
                ? r.NumeroFactura
                : (r.Gasto?.NumeroFactura ?? string.Empty);
            rawControl = !string.IsNullOrWhiteSpace(r.NumeroControl)
                ? r.NumeroControl
                : r.Gasto?.NumeroControl;
        }
        else
        {
            rawRif = r.ProveedorRif;
            rawFactura = r.NumeroFactura;
            rawControl = r.NumeroControl;
        }

        var rifLimpio = NormalizarRif(rawRif ?? string.Empty);
        var codigo = (!string.IsNullOrWhiteSpace(r.CodigoConcepto)
            ? r.CodigoConcepto
            : r.ConceptoOperacional?.CodigoSeniat ?? string.Empty).Trim();

        bool permiteControlNA = r.LiquidacionMedicoId.HasValue || (r.ConceptoOperacional?.PermiteControlNA ?? false);
        bool controlInvalidado = false;
        string? motivoControl = null;
        var controlTrim = (rawControl ?? string.Empty).Trim();

        if (!r.LiquidacionMedicoId.HasValue)
        {
            if (string.IsNullOrWhiteSpace(controlTrim))
            {
                if (permiteControlNA)
                {
                    controlTrim = "NA";
                }
                else
                {
                    controlInvalidado = true;
                    motivoControl = $"Comprobante {r.NumeroComprobante}: N° de control vacío y el concepto no tiene PermiteControlNA.";
                }
            }
            else if (string.Equals(controlTrim, "NA", StringComparison.OrdinalIgnoreCase)
                     && r.ConceptoOperacional != null
                     && !r.ConceptoOperacional.PermiteControlNA)
            {
                controlInvalidado = true;
                motivoControl = $"Comprobante {r.NumeroComprobante}: N° de control «NA» no permitido para el concepto {codigo} (PermiteControlNA = false).";
            }
        }
        else if (string.IsNullOrWhiteSpace(controlTrim))
        {
            controlTrim = "NA";
        }

        return (rifLimpio, (rawFactura ?? string.Empty).Trim(), controlTrim, codigo, controlInvalidado, motivoControl);
    }

    // -------------------------------------------------------------------------
    // AUXILIARES
    // -------------------------------------------------------------------------
    public static string NormalizarRif(string? rif)
    {
        var limpio = new string((rif ?? string.Empty).Trim().ToUpperInvariant().Where(char.IsLetterOrDigit).ToArray());
        return limpio;
    }

    private static string SanitizarAlfanumerico(string valor)
    {
        return new string((valor ?? string.Empty).Trim().Where(char.IsLetterOrDigit).ToArray());
    }

    private static string FormatoPeriodo(int anio, int mes)
    {
        return anio.ToString("0000", CultureInfo.InvariantCulture) + mes.ToString("00", CultureInfo.InvariantCulture);
    }

    /// <summary>Montos del TXT: "0.00" con coma decimal (p. ej. 15000,63).</summary>
    private static string FormatearMontoTxt(decimal valor)
    {
        return valor.ToString("0.00", CulturaMontoTxt);
    }

    /// <summary>Montos del XML: PUNTO decimal, 2 decimales (p. ej. 15000.63).</summary>
    private static string FormatearMontoXml(decimal valor)
    {
        return valor.ToString("0.00", CultureInfo.InvariantCulture);
    }

    /// <summary>Decimales sin ceros sobrantes: 20 → "20", 4.95 → "4.95".</summary>
    private static string FormatearDecimal(decimal valor)
    {
        return valor.ToString("0.##", CultureInfo.InvariantCulture);
    }

    private static string UnirErrores(List<string> errores)
    {
        var muestra = string.Join("\n- ", errores.Take(10));
        return errores.Count > 10
            ? $"- {muestra}\n… y {errores.Count - 10} más."
            : $"- {muestra}";
    }
}

public class ErrorValidacionXmlIslr
{
    public int RetencionId { get; set; }
    public string NumeroComprobante { get; set; } = string.Empty;
    public string Origen { get; set; } = string.Empty;
    public int? DocumentoId { get; set; }
    public string Campo { get; set; } = string.Empty;
    public string Mensaje { get; set; } = string.Empty;
}

public class ResumenOrigenesXml
{
    public int Compras { get; set; }
    public int Gastos { get; set; }
    public int Medicos { get; set; }
}

public class ResultadoValidacionXmlIslr
{
    public bool Valido { get; set; }
    public string Periodo { get; set; } = string.Empty;
    public int TotalRegistros { get; set; }
    public decimal TotalBaseBs { get; set; }
    public decimal TotalRetenidoBs { get; set; }
    public string EstadoPeriodo { get; set; } = "PENDIENTE";
    public DateTime? FechaDeclaracion { get; set; }
    public string? NumeroPlanillaPago { get; set; }
    public List<ErrorValidacionXmlIslr> Errores { get; set; } = new();
    public List<string> Advertencias { get; set; } = new();
    public ResumenOrigenesXml ResumenOrigenes { get; set; } = new();
}


