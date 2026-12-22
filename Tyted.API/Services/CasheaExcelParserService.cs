using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Xml.Linq;
using ClosedXML.Excel;
using Microsoft.EntityFrameworkCore;
using Tyted.API.Data;
using Tyted.API.Models;
using Tyted.API.Models.DTOs;

namespace Tyted.API.Services
{
    /// <summary>
    /// Lector nativo (.xlsx con ClosedXML) para los reportes oficiales semanales de Cashea
    /// ("Reporte_Factoring Casa de Bolsa_*.xlsx"): parsea Reporte Semanal, Servicios Prestados,
    /// Órdenes_FCB (agrupando por N° de orden para evitar triple conteo de cuotas), Ajustes y
    /// Órdenes Canceladas, validando cuadre con tolerancia de $0,01 y sugiriendo candidatos ERP.
    /// </summary>
    public class CasheaExcelParserService
    {
        private readonly TytedContext _context;

        public CasheaExcelParserService(TytedContext context)
        {
            _context = context;
        }

        private static string Normalizar(string? texto)
        {
            if (string.IsNullOrWhiteSpace(texto)) return string.Empty;
            var formD = texto.Trim().Normalize(NormalizationForm.FormD);
            var sb = new StringBuilder(formD.Length);
            foreach (var ch in formD)
            {
                if (CharUnicodeInfo.GetUnicodeCategory(ch) != UnicodeCategory.NonSpacingMark)
                    sb.Append(ch);
            }
            return Regex.Replace(sb.ToString().ToUpperInvariant(), @"\s+", " ");
        }

        private static bool TryParseDecimal(IXLCell cell, out decimal valor)
        {
            valor = 0m;
            if (cell == null || cell.IsEmpty()) return false;
            if (cell.DataType == XLDataType.Number)
            {
                valor = Convert.ToDecimal(cell.GetDouble(), CultureInfo.InvariantCulture);
                return true;
            }
            var raw = cell.GetFormattedString()?.Trim() ?? string.Empty;
            if (string.IsNullOrWhiteSpace(raw)) return false;

            var negativo = raw.StartsWith("(") && raw.EndsWith(")");
            raw = raw.Replace("$", "").Replace("USD", "", StringComparison.OrdinalIgnoreCase)
                .Replace("%", "").Replace("(", "").Replace(")", "").Trim();
            if (string.IsNullOrWhiteSpace(raw)) return false;

            // Maneja 1,234.56 y 1.234,56 / 2,40
            if (raw.Contains(',') && raw.Contains('.'))
            {
                if (raw.LastIndexOf(',') > raw.LastIndexOf('.'))
                    raw = raw.Replace(".", "").Replace(',', '.');
                else
                    raw = raw.Replace(",", "");
            }
            else if (raw.Contains(','))
            {
                var partes = raw.Split(',');
                raw = partes.Length == 2 && partes[1].Length <= 4
                    ? raw.Replace(',', '.')
                    : raw.Replace(",", "");
            }

            if (decimal.TryParse(raw, NumberStyles.Any, CultureInfo.InvariantCulture, out valor))
            {
                if (negativo) valor = -Math.Abs(valor);
                return true;
            }
            return false;
        }

        private static bool TryParseFecha(IXLCell cell, out DateTime fecha)
        {
            fecha = default;
            if (cell == null || cell.IsEmpty()) return false;
            if (cell.DataType == XLDataType.DateTime)
            {
                fecha = cell.GetDateTime().Date;
                return true;
            }
            if (cell.DataType == XLDataType.Number)
            {
                try
                {
                    fecha = DateTime.FromOADate(cell.GetDouble()).Date;
                    return true;
                }
                catch { }
            }
            var txt = cell.GetFormattedString()?.Trim() ?? string.Empty;
            var formatos = new[] { "dd/MM/yyyy", "d/M/yyyy", "yyyy-MM-dd", "dd-MM-yyyy", "MM/dd/yyyy" };
            return DateTime.TryParseExact(txt, formatos, CultureInfo.InvariantCulture, DateTimeStyles.None, out fecha)
                || DateTime.TryParse(txt, new CultureInfo("es-VE"), DateTimeStyles.None, out fecha);
        }

        private static decimal? ExtraerPrimerDecimalEnFila(IXLRow row, int colInicio = 2)
        {
            var maxCol = Math.Max(colInicio + 8, row.LastCellUsed()?.Address.ColumnNumber ?? colInicio);
            for (int c = colInicio; c <= maxCol; c++)
            {
                if (TryParseDecimal(row.Cell(c), out var val))
                    return val;
            }
            return null;
        }

        private static IXLWorksheet? BuscarHoja(XLWorkbook wb, params string[] patrones)
        {
            foreach (var p in patrones)
            {
                var normP = Normalizar(p);
                var exact = wb.Worksheets.FirstOrDefault(w => Normalizar(w.Name) == normP);
                if (exact != null) return exact;
            }
            foreach (var p in patrones)
            {
                var normP = Normalizar(p);
                var partial = wb.Worksheets.FirstOrDefault(w => Normalizar(w.Name).Contains(normP));
                if (partial != null) return partial;
            }
            return null;
        }

        private static XLWorkbook AbrirWorkbookSeguro(Stream archivoStream)
        {
            using var buffer = new MemoryStream();
            if (archivoStream.CanSeek)
                archivoStream.Position = 0;
            archivoStream.CopyTo(buffer);
            var rawBytes = buffer.ToArray();

            try
            {
                return new XLWorkbook(new MemoryStream(rawBytes, writable: false));
            }
            catch (ArgumentException)
            {
                // Cashea exporta ciertos .xlsx con numFmtId=164 (o IDs de dibujo/estilos) duplicados en xl/styles.xml,
                // lo que provoca "An item with the same key has already been added. Key: 164" en ClosedXML.
                try
                {
                    var sanitizedBytes = SanitizarXlsxDuplicateKeys(rawBytes);
                    return new XLWorkbook(new MemoryStream(sanitizedBytes, writable: false));
                }
                catch
                {
                    return ReconstruirWorkbookDesdeOoxml(rawBytes);
                }
            }
        }

        private static byte[] SanitizarXlsxDuplicateKeys(byte[] rawBytes)
        {
            using var srcMs = new MemoryStream(rawBytes, writable: false);
            using var dstMs = new MemoryStream();
            using (var srcZip = new ZipArchive(srcMs, ZipArchiveMode.Read, leaveOpen: true))
            using (var dstZip = new ZipArchive(dstMs, ZipArchiveMode.Create, leaveOpen: true))
            {
                int nextDrawingId = 10000;
                foreach (var entry in srcZip.Entries)
                {
                    var dstEntry = dstZip.CreateEntry(entry.FullName, CompressionLevel.Fastest);
                    using var es = entry.Open();
                    using var ds = dstEntry.Open();

                    if (string.Equals(entry.FullName, "xl/styles.xml", StringComparison.OrdinalIgnoreCase))
                    {
                        var doc = XDocument.Load(es);
                        var ns = doc.Root?.Name.Namespace ?? XNamespace.None;
                        var numFmts = doc.Root?.Element(ns + "numFmts");
                        if (numFmts != null)
                        {
                            var vistos = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                            var quitar = new List<XElement>();
                            foreach (var nf in numFmts.Elements(ns + "numFmt"))
                            {
                                var idAttr = nf.Attribute("numFmtId")?.Value;
                                if (!string.IsNullOrEmpty(idAttr) && !vistos.Add(idAttr))
                                    quitar.Add(nf);
                            }
                            foreach (var q in quitar) q.Remove();
                            numFmts.SetAttributeValue("count", numFmts.Elements(ns + "numFmt").Count());
                        }
                        doc.Save(ds);
                    }
                    else if (entry.FullName.StartsWith("xl/drawings/", StringComparison.OrdinalIgnoreCase)
                             && entry.FullName.EndsWith(".xml", StringComparison.OrdinalIgnoreCase))
                    {
                        var doc = XDocument.Load(es);
                        var vistosIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                        foreach (var cNvPr in doc.Descendants().Where(x => x.Name.LocalName == "cNvPr"))
                        {
                            var idAttr = cNvPr.Attribute("id");
                            if (idAttr != null && !vistosIds.Add(idAttr.Value))
                                idAttr.Value = (++nextDrawingId).ToString(CultureInfo.InvariantCulture);
                        }
                        doc.Save(ds);
                    }
                    else
                    {
                        es.CopyTo(ds);
                    }
                }
            }
            return dstMs.ToArray();
        }

        private static XLWorkbook ReconstruirWorkbookDesdeOoxml(byte[] rawBytes)
        {
            using var ms = new MemoryStream(rawBytes, writable: false);
            using var zip = new ZipArchive(ms, ZipArchiveMode.Read);

            // 1. Shared strings
            var sharedStrings = new List<string>();
            var sstEntry = zip.GetEntry("xl/sharedStrings.xml");
            if (sstEntry != null)
            {
                using var s = sstEntry.Open();
                var sstDoc = XDocument.Load(s);
                foreach (var si in sstDoc.Descendants().Where(x => x.Name.LocalName == "si"))
                    sharedStrings.Add(string.Concat(si.Descendants().Where(x => x.Name.LocalName == "t").Select(t => t.Value)));
            }

            // 2. Mapear estilos para detectar fechas (numFmtId 14..22 o formatCode con d/m/y)
            var styleIndexIsDate = new List<bool>();
            var stylesEntry = zip.GetEntry("xl/styles.xml");
            if (stylesEntry != null)
            {
                using var s = stylesEntry.Open();
                var stylesDoc = XDocument.Load(s);
                var customDateFmtIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var nf in stylesDoc.Descendants().Where(x => x.Name.LocalName == "numFmt"))
                {
                    var id = nf.Attribute("numFmtId")?.Value;
                    var code = nf.Attribute("formatCode")?.Value ?? string.Empty;
                    if (!string.IsNullOrEmpty(id)
                        && (code.Contains('d', StringComparison.OrdinalIgnoreCase)
                            || code.Contains('y', StringComparison.OrdinalIgnoreCase)))
                    {
                        customDateFmtIds.Add(id);
                    }
                }
                var cellXfs = stylesDoc.Descendants().FirstOrDefault(x => x.Name.LocalName == "cellXfs");
                if (cellXfs != null)
                {
                    foreach (var xf in cellXfs.Elements().Where(x => x.Name.LocalName == "xf"))
                    {
                        var nfId = xf.Attribute("numFmtId")?.Value ?? "0";
                        var esFechaBuiltin = int.TryParse(nfId, out var idInt) && ((idInt >= 14 && idInt <= 22) || (idInt >= 45 && idInt <= 47));
                        styleIndexIsDate.Add(esFechaBuiltin || customDateFmtIds.Contains(nfId));
                    }
                }
            }

            // 3. Relación workbook -> worksheets
            var relMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var relsEntry = zip.GetEntry("xl/_rels/workbook.xml.rels");
            if (relsEntry != null)
            {
                using var s = relsEntry.Open();
                var relsDoc = XDocument.Load(s);
                foreach (var rel in relsDoc.Descendants().Where(x => x.Name.LocalName == "Relationship"))
                {
                    var id = rel.Attribute("Id")?.Value;
                    var target = rel.Attribute("Target")?.Value;
                    if (!string.IsNullOrEmpty(id) && !string.IsNullOrEmpty(target))
                        relMap[id] = target.TrimStart('/');
                }
            }

            var wbEntry = zip.GetEntry("xl/workbook.xml")
                ?? throw new InvalidOperationException("El archivo .xlsx no contiene xl/workbook.xml.");
            using var wbs = wbEntry.Open();
            var wbDoc = XDocument.Load(wbs);
            var sheetDefs = wbDoc.Descendants()
                .Where(x => x.Name.LocalName == "sheet")
                .Select(x => (
                    Name: x.Attribute("name")?.Value ?? "Hoja",
                    RId: x.Attributes().FirstOrDefault(a => a.Name.LocalName == "id")?.Value ?? string.Empty))
                .ToList();

            var wb = new XLWorkbook();
            int idxFallback = 1;
            foreach (var (name, rId) in sheetDefs)
            {
                var target = relMap.TryGetValue(rId, out var tPath)
                    ? (tPath.StartsWith("xl/", StringComparison.OrdinalIgnoreCase) ? tPath : $"xl/{tPath}")
                    : $"xl/worksheets/sheet{idxFallback}.xml";
                idxFallback++;

                var ws = wb.Worksheets.Add(name.Length > 31 ? name[..31] : name);
                var wsEntry = zip.GetEntry(target);
                if (wsEntry == null) continue;

                using var wss = wsEntry.Open();
                var wsDoc = XDocument.Load(wss);
                foreach (var c in wsDoc.Descendants().Where(x => x.Name.LocalName == "c"))
                {
                    var coord = c.Attribute("r")?.Value;
                    if (string.IsNullOrWhiteSpace(coord)) continue;

                    var t = c.Attribute("t")?.Value ?? string.Empty;
                    var styleIdxAttr = c.Attribute("s")?.Value;
                    var isDateStyle = int.TryParse(styleIdxAttr, out var sIdx)
                        && sIdx >= 0 && sIdx < styleIndexIsDate.Count && styleIndexIsDate[sIdx];

                    var vNode = c.Elements().FirstOrDefault(x => x.Name.LocalName == "v");
                    if (t == "inlineStr")
                    {
                        var isTxt = string.Concat(c.Descendants().Where(x => x.Name.LocalName == "t").Select(x => x.Value));
                        ws.Cell(coord).Value = isTxt;
                    }
                    else if (vNode != null)
                    {
                        var raw = vNode.Value;
                        if (t == "s" && int.TryParse(raw, out var ssIdx) && ssIdx >= 0 && ssIdx < sharedStrings.Count)
                        {
                            ws.Cell(coord).Value = sharedStrings[ssIdx];
                        }
                        else if ((t == "str" || t == "e"))
                        {
                            ws.Cell(coord).Value = raw;
                        }
                        else if (t == "b")
                        {
                            ws.Cell(coord).Value = raw == "1" || string.Equals(raw, "true", StringComparison.OrdinalIgnoreCase);
                        }
                        else if (decimal.TryParse(raw, NumberStyles.Any, CultureInfo.InvariantCulture, out var numVal))
                        {
                            if (isDateStyle && numVal > 0m)
                            {
                                try { ws.Cell(coord).Value = DateTime.FromOADate((double)numVal); }
                                catch { ws.Cell(coord).Value = (double)numVal; }
                            }
                            else
                            {
                                ws.Cell(coord).Value = (double)numVal;
                            }
                        }
                        else
                        {
                            ws.Cell(coord).Value = raw;
                        }
                    }
                }
            }

            if (wb.Worksheets.Count == 0)
                throw new InvalidOperationException("El archivo .xlsx no contiene hojas legibles.");
            return wb;
        }

        public async Task<AnalisisExcelCasheaResponseDto> AnalizarExcelAsync(
            Stream archivoStream,
            string nombreArchivo,
            int empresaId,
            int margenDias = 3)
        {
            if (archivoStream == null)
                throw new InvalidOperationException("El archivo Excel es obligatorio.");

            var resultado = new AnalisisExcelCasheaResponseDto
            {
                NombreArchivo = nombreArchivo ?? "Reporte_Cashea.xlsx"
            };

            using var wb = AbrirWorkbookSeguro(archivoStream);

            // -----------------------------------------------------------------
            // 1. HOJA "Reporte Semanal"
            // -----------------------------------------------------------------
            var hojaResumen = BuscarHoja(wb, "Reporte Semanal", "Resumen Semanal")
                ?? wb.Worksheets.FirstOrDefault()
                ?? throw new InvalidOperationException("El libro Excel no contiene hojas.");

            var lastRow = hojaResumen.LastRowUsed()?.RowNumber() ?? 1;
            var lastCol = hojaResumen.LastColumnUsed()?.ColumnNumber() ?? 10;

            for (int r = 1; r <= lastRow; r++)
            {
                var row = hojaResumen.Row(r);
                // Detectar período en cualquier celda de cabecera (ej: "Del 02/11/2026 Hasta 08/11/2026")
                for (int c = 1; c <= lastCol; c++)
                {
                    var rawCell = row.Cell(c).GetFormattedString()?.Trim();
                    if (string.IsNullOrWhiteSpace(rawCell)) continue;
                    var matches = Regex.Matches(rawCell, @"(\d{1,2}/\d{1,2}/\d{4})");
                    if (matches.Count >= 2 && !resultado.FechaInicioPeriodo.HasValue)
                    {
                        if (DateTime.TryParseExact(matches[0].Value, new[] { "d/M/yyyy", "dd/MM/yyyy" }, CultureInfo.InvariantCulture, DateTimeStyles.None, out var fIni)
                            && DateTime.TryParseExact(matches[1].Value, new[] { "d/M/yyyy", "dd/MM/yyyy" }, CultureInfo.InvariantCulture, DateTimeStyles.None, out var fFin))
                        {
                            resultado.FechaInicioPeriodo = fIni.Date;
                            resultado.FechaFinPeriodo = fFin.Date;
                            resultado.TextoPeriodo = rawCell;
                        }
                    }
                }

                // Buscar etiqueta en primeras 3 columnas
                int colEtiqueta = 0;
                string etiqueta = string.Empty;
                for (int c = 1; c <= Math.Min(3, lastCol); c++)
                {
                    var txt = Normalizar(row.Cell(c).GetFormattedString());
                    if (!string.IsNullOrWhiteSpace(txt))
                    {
                        colEtiqueta = c;
                        etiqueta = txt;
                        break;
                    }
                }
                if (string.IsNullOrWhiteSpace(etiqueta)) continue;

                var val = ExtraerPrimerDecimalEnFila(row, colEtiqueta + 1);
                if (!val.HasValue) continue;

                var v = val.Value;
                if (etiqueta.Contains("VENTAS TOTALES"))
                    resultado.VentasTotalesUSD = Math.Round(Math.Abs(v), 2);
                else if (etiqueta.Contains("MONTO PAGADO EN CAJA"))
                    resultado.MontoPagadoCajaUSD = Math.Round(Math.Abs(v), 2);
                else if (etiqueta.Contains("PORCENTAJE FINANCIADO") || etiqueta.Contains("% FINANCIADO"))
                    resultado.PorcentajeFinanciado = v > 0m && v <= 1m ? Math.Round(v * 100m, 2) : Math.Round(Math.Abs(v), 2);
                else if (etiqueta.Contains("DESCUENTO SOBRE MONTO FINANCIADO A DESEMBOLSAR")
                    || etiqueta.Contains("DESCUENTO SOBRE MONTO FINANCIADO")
                    || etiqueta.Contains("DESCUENTO FACTORING"))
                    resultado.DescuentoFactoringUSD = Math.Round(Math.Abs(v), 2);
                else if (etiqueta.Contains("MONTO FINANCIADO A DESEMBOLSAR"))
                    resultado.MontoFinanciadoADesembolsarUSD = Math.Round(Math.Abs(v), 2);
                else if (etiqueta.Contains("MONTO FINANCIADO"))
                    resultado.MontoFinanciadoUSD = Math.Round(Math.Abs(v), 2);
                else if (etiqueta.Contains("SERVICIOS PRESTADOS") && !etiqueta.Contains("TOTAL"))
                    resultado.ServiciosPrestadosUSD = Math.Round(Math.Abs(v), 2);
                else if ((etiqueta.Contains("IVA 16") || etiqueta == "IVA" || etiqueta.Contains("IVA (16%)"))
                    && !etiqueta.Contains("RETENIDO") && !etiqueta.Contains("PAGAR"))
                    resultado.Iva16USD = Math.Round(Math.Abs(v), 2);
                else if (etiqueta.Contains("IVA RETENIDO POR ALIADO") || etiqueta.Contains("IVA RETENIDO"))
                    resultado.IvaRetenidoAliadoUSD = Math.Round(Math.Abs(v), 2);
                else if (etiqueta.Contains("IVA A PAGAR A CASHEA"))
                    resultado.IvaAPagarCasheaInformativoUSD = Math.Round(Math.Abs(v), 2);
                else if (etiqueta.Contains("ISLR RETENIDO POR ALIADO") || etiqueta.Contains("ISLR RETENIDO"))
                    resultado.IslrRetenidoAliadoUSD = Math.Round(Math.Abs(v), 2);
                else if (etiqueta.Contains("TOTAL SERVICIOS TECNOLOGICOS"))
                    resultado.TotalServiciosTecnologicosUSD = Math.Round(Math.Abs(v), 2);
                else if (etiqueta.Contains("COMPRA DE ORDENES"))
                    resultado.CompraOrdenesPeriodoUSD = Math.Round(Math.Abs(v), 2);
                else if (etiqueta.Contains("TOTAL A DESEMBOLSAR DE ORDENES"))
                    resultado.TotalADesembolsarOrdenesUSD = Math.Round(Math.Abs(v), 2);
                else if (etiqueta.Contains("AJUSTES PERIODOS ANTERIORES"))
                    resultado.AjustesPeriodosAnterioresUSD = Math.Round(v, 2);
                else if (etiqueta.Contains("CUPONES"))
                    resultado.CuponesUSD = Math.Round(v, 2);
                else if (etiqueta.Contains("ERRORES BANCARIOS"))
                    resultado.ErroresBancariosUSD = Math.Round(v, 2);
                else if (etiqueta.Contains("TOTAL A PAGAR CASHEA"))
                    resultado.TotalAPagarCasheaNetoUSD = Math.Round(Math.Abs(v), 2);
            }

            if (resultado.MontoFinanciadoUSD <= 0m && resultado.CompraOrdenesPeriodoUSD > 0m)
                resultado.MontoFinanciadoUSD = resultado.CompraOrdenesPeriodoUSD;

            if (resultado.PorcentajeFinanciado <= 0m && resultado.VentasTotalesUSD > 0m && resultado.MontoFinanciadoUSD > 0m)
                resultado.PorcentajeFinanciado = Math.Round((resultado.MontoFinanciadoUSD / resultado.VentasTotalesUSD) * 100m, 2);

            if (resultado.MontoFinanciadoADesembolsarUSD <= 0m && resultado.MontoFinanciadoUSD > 0m)
                resultado.MontoFinanciadoADesembolsarUSD = resultado.MontoFinanciadoUSD;

            resultado.MontoFinanciadoDiferidoUSD = Math.Max(0m, Math.Round(resultado.MontoFinanciadoUSD - resultado.MontoFinanciadoADesembolsarUSD, 2));
            if (resultado.MontoFinanciadoDiferidoUSD > 0.005m)
            {
                resultado.AlertasOperativas.Add(
                    $"Desembolso parcial detectado: de ${resultado.MontoFinanciadoUSD:0.00} financiado total, se desembolsan ${resultado.MontoFinanciadoADesembolsarUSD:0.00} hoy y ${resultado.MontoFinanciadoDiferidoUSD:0.00} (cuotas futuras) permanecerán pendientes en CxC Cashea.");
            }

            // Cuadre obligatorio Servicios Tecnológicos con tolerancia $0,01 (ignora "IVA a pagar a CASHEA")
            var esperadoServicios = Math.Round(
                resultado.ServiciosPrestadosUSD
                + resultado.Iva16USD
                - resultado.IvaRetenidoAliadoUSD
                - resultado.IslrRetenidoAliadoUSD, 2);
            resultado.DiferenciaCuadreServiciosUSD = Math.Round(esperadoServicios - resultado.TotalServiciosTecnologicosUSD, 2);
            resultado.CuadreServiciosTecnologicosOk = Math.Abs(resultado.DiferenciaCuadreServiciosUSD) <= 0.01m;
            resultado.RetencionesYaDescontadasPorCashea = resultado.IvaRetenidoAliadoUSD > 0m || resultado.IslrRetenidoAliadoUSD > 0m;

            // -----------------------------------------------------------------
            // 2. HOJA "Servicios Prestados"
            // -----------------------------------------------------------------
            var hojaServicios = BuscarHoja(wb, "Servicios Prestados", "Servicios");
            decimal? tasaHojaServicios = null;
            if (hojaServicios != null)
            {
                var rMax = hojaServicios.LastRowUsed()?.RowNumber() ?? 1;
                var cMax = hojaServicios.LastColumnUsed()?.ColumnNumber() ?? 1;
                int colTasa = 0;
                for (int r = 1; r <= Math.Min(10, rMax); r++)
                {
                    for (int c = 1; c <= cMax; c++)
                    {
                        var h = Normalizar(hojaServicios.Cell(r, c).GetFormattedString());
                        if (h.Contains("TASA") || h.Contains("% COMISION") || h.Contains("PORCENTAJE COMISION") || h == "%")
                            colTasa = c;
                    }
                    if (colTasa > 0)
                    {
                        for (int rr = r + 1; rr <= rMax; rr++)
                        {
                            if (TryParseDecimal(hojaServicios.Cell(rr, colTasa), out var tv) && tv > 0m)
                            {
                                tasaHojaServicios = tv <= 1m ? Math.Round(tv * 100m, 2) : Math.Round(tv, 2);
                                break;
                            }
                        }
                        break;
                    }
                }
                for (int r = 1; r <= rMax; r++)
                {
                    var filaTxt = string.Join(" ", Enumerable.Range(1, cMax).Select(c => hojaServicios.Cell(r, c).GetFormattedString().Trim()).Where(x => x != ""));
                    var normFila = Normalizar(filaTxt);
                    if (normFila.Contains("DEVOLUCION") || normFila.Contains("INCIDENCIA") || normFila.Contains("REVERSO"))
                        resultado.IncidenciasServiciosPrestados.Add(filaTxt);
                }
            }

            resultado.TasaComisionEfectivaPct = resultado.VentasTotalesUSD > 0m
                ? Math.Round((resultado.ServiciosPrestadosUSD / resultado.VentasTotalesUSD) * 100m, 2)
                : (tasaHojaServicios ?? 0m);
            resultado.TasaFactoringEfectivaPct = resultado.MontoFinanciadoADesembolsarUSD > 0m
                ? Math.Round((resultado.DescuentoFactoringUSD / resultado.MontoFinanciadoADesembolsarUSD) * 100m, 2)
                : 0m;

            // -----------------------------------------------------------------
            // 3. HOJA "Órdenes_FCB" (REGLA CRÍTICA ANTI-TRIPLE CONTEO POR CUOTAS)
            // -----------------------------------------------------------------
            var hojaOrdenes = BuscarHoja(wb, "Órdenes_FCB", "Ordenes_FCB", "Ordenes FCB", "Ordenes");
            if (hojaOrdenes != null)
            {
                var rMax = hojaOrdenes.LastRowUsed()?.RowNumber() ?? 1;
                var cMax = hojaOrdenes.LastColumnUsed()?.ColumnNumber() ?? 1;

                int headerRow = 0;
                int colOrden = 0, colFecha = 0, colCedula = 0, colTotal = 0, colFinanciado = 0;

                for (int r = 1; r <= Math.Min(15, rMax); r++)
                {
                    for (int c = 1; c <= cMax; c++)
                    {
                        var h = Normalizar(hojaOrdenes.Cell(r, c).GetFormattedString());
                        if (string.IsNullOrWhiteSpace(h)) continue;
                        if (h.Contains("NUMERO DE ORDEN") || h.Contains("NRO ORDEN") || h == "ORDEN" || h.Contains("ID ORDEN"))
                            colOrden = c;
                        else if (h.Contains("FECHA"))
                            colFecha = c;
                        else if (h.Contains("CEDULA") || h.Contains("DOCUMENTO") || h.Contains("RIF"))
                            colCedula = c;
                        else if (h.Contains("MONTO TOTAL"))
                            colTotal = c;
                        else if (h.Contains("MONTO FINANCIADO") || h == "FINANCIADO")
                            colFinanciado = c;
                    }
                    if (colOrden > 0 && (colFinanciado > 0 || colTotal > 0))
                    {
                        headerRow = r;
                        break;
                    }
                }

                if (headerRow > 0)
                {
                    var filasCrudas = new List<(string Orden, DateTime? Fecha, string Cedula, decimal Total, decimal Financiado)>();
                    for (int r = headerRow + 1; r <= rMax; r++)
                    {
                        var numOrden = hojaOrdenes.Cell(r, colOrden).GetFormattedString()?.Trim();
                        if (string.IsNullOrWhiteSpace(numOrden)) continue;
                        if (Normalizar(numOrden).Contains("TOTAL")) continue;

                        DateTime? fecha = null;
                        if (colFecha > 0 && TryParseFecha(hojaOrdenes.Cell(r, colFecha), out var fParsed))
                            fecha = fParsed;
                        var cedula = colCedula > 0 ? hojaOrdenes.Cell(r, colCedula).GetFormattedString()?.Trim() ?? string.Empty : string.Empty;
                        decimal total = 0m;
                        if (colTotal > 0) TryParseDecimal(hojaOrdenes.Cell(r, colTotal), out total);
                        decimal fin = 0m;
                        if (colFinanciado > 0) TryParseDecimal(hojaOrdenes.Cell(r, colFinanciado), out fin);

                        filasCrudas.Add((numOrden, fecha, cedula, Math.Round(total, 2), Math.Round(fin, 2)));
                    }

                    resultado.OrdenesAgrupadas = filasCrudas
                        .GroupBy(x => x.Orden, StringComparer.OrdinalIgnoreCase)
                        .Select(g =>
                        {
                            var totalOrden = g.Max(x => x.Total);
                            var financiado = Math.Round(g.Sum(x => x.Financiado), 2);
                            var inicial = Math.Max(0m, Math.Round(totalOrden - financiado, 2));
                            var pctIni = totalOrden > 0m ? Math.Round((inicial / totalOrden) * 100m, 2) : 0m;
                            var pctFin = totalOrden > 0m ? Math.Round((financiado / totalOrden) * 100m, 2) : 0m;
                            var cantCuotas = g.Count();
                            var esParcial = cantCuotas > 3;
                            var desembolsableEst = esParcial
                                ? Math.Round(financiado * (3m / cantCuotas), 2)
                                : financiado;
                            return new OrdenAgrupadaExcelDto
                            {
                                NumeroOrdenCashea = g.Key,
                                FechaCompra = g.Select(x => x.Fecha).FirstOrDefault(f => f.HasValue),
                                CedulaUsuario = g.Select(x => x.Cedula).FirstOrDefault(s => !string.IsNullOrWhiteSpace(s)) ?? string.Empty,
                                CantidadCuotas = cantCuotas,
                                MontoTotalOrdenUSD = totalOrden,
                                MontoInicialUSD = inicial,
                                MontoFinanciadoUSD = financiado,
                                MontoDesembolsableEstimadoUSD = desembolsableEst,
                                EsDesembolsoParcial = esParcial,
                                PorcentajeInicial = pctIni,
                                PorcentajeFinanciado = pctFin
                            };
                        })
                        .ToList();
                }
            }

            // -----------------------------------------------------------------
            // 4. HOJAS "Ajustes" y "Ordenes Canceladas dentro del p"
            // -----------------------------------------------------------------
            var hojaAjustes = BuscarHoja(wb, "Ajustes");
            if (hojaAjustes != null)
            {
                resultado.Ajustes = LeerFilasAjustesOCanceladas(hojaAjustes, "AJUSTE", "Verificar impacto en liquidación semanal");
                if (resultado.Ajustes.Count > 0)
                    resultado.AlertasOperativas.Add($"Se detectaron {resultado.Ajustes.Count} ajuste(s) de períodos anteriores en el Excel.");
            }

            var hojaCanceladas = BuscarHoja(wb, "Ordenes Canceladas dentro del p", "Ordenes Canceladas", "Canceladas");
            if (hojaCanceladas != null)
            {
                resultado.OrdenesCanceladas = LeerFilasAjustesOCanceladas(hojaCanceladas, "CANCELACION", "Proponer reverso administrativo de orden Cashea/CxC");
                if (resultado.OrdenesCanceladas.Count > 0)
                    resultado.AlertasOperativas.Add($"Se detectaron {resultado.OrdenesCanceladas.Count} orden(es) cancelada(s) dentro del período.");
            }

            if (resultado.CuponesUSD != 0m)
                resultado.AlertasOperativas.Add($"Cupones aplicados en el período: ${resultado.CuponesUSD:0.00} USD.");
            if (resultado.ErroresBancariosUSD != 0m)
                resultado.AlertasOperativas.Add($"Errores bancarios reportados: ${resultado.ErroresBancariosUSD:0.00} USD.");
            if (!resultado.CuadreServiciosTecnologicosOk)
                resultado.AlertasOperativas.Add($"Advertencia de cuadre en Servicios Tecnológicos (dif: ${resultado.DiferenciaCuadreServiciosUSD:0.00} USD).");

            // -----------------------------------------------------------------
            // 5. VALIDACIÓN PLAN EFECTIVO VS MAESTRO
            // -----------------------------------------------------------------
            var planesActivos = await _context.PlanesCashea
                .AsNoTracking()
                .Where(p => p.EmpresaId == empresaId && p.Activo)
                .ToListAsync();

            var planMatch = planesActivos.FirstOrDefault(p =>
                Math.Abs(p.PorcentajeComisionTec - resultado.TasaComisionEfectivaPct) <= 0.25m
                && Math.Abs(p.PorcentajeDescuentoFactoring - resultado.TasaFactoringEfectivaPct) <= 0.25m);

            if (planMatch != null)
            {
                resultado.PlanCoincide = true;
                resultado.PlanSugeridoId = planMatch.Id;
                resultado.PlanSugeridoNombre = planMatch.Nombre;
            }
            else
            {
                resultado.PlanCoincide = false;
                resultado.AlertasPlan.Add(
                    $"Las tasas detectadas en el Excel (Comisión {resultado.TasaComisionEfectivaPct:0.##}% · Factoring {resultado.TasaFactoringEfectivaPct:0.##}%) no coinciden exactamente con ningún plan activo del maestro.");
            }

            // -----------------------------------------------------------------
            // 6. MOTOR DE COINCIDENCIAS MULTI-CRITERIO SOBRE TODAS LAS ÓRDENES PENDIENTES
            // -----------------------------------------------------------------
            DateTime? rangoIni = resultado.FechaInicioPeriodo?.AddDays(-Math.Max(0, margenDias));
            DateTime? rangoFinExcl = resultado.FechaFinPeriodo?.AddDays(Math.Max(0, margenDias) + 1);

            var ordenesErp = await _context.OrdenesCashea
                .AsNoTracking()
                .Include(o => o.Venta)
                    .ThenInclude(v => v!.Cliente)
                .Where(o => o.EmpresaId == empresaId
                    && (o.Estado == "PENDIENTE_LIQUIDAR" || o.Estado == "LIQUIDADA_PARCIAL" || o.Estado == "AJUSTADA"))
                .OrderBy(o => o.FechaEmision)
                .ThenBy(o => o.Id)
                .ToListAsync();

            var ventaIdsYaCashea = ordenesErp.Select(o => o.VentaId).ToHashSet();

            var asignadasExcel = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var matchesOrden = new Dictionary<int, (OrdenAgrupadaExcelDto? Excel, int Nivel, string? Motivo)>();

            // Nivel 1 (100): Coincidencia exacta por NumeroOrdenCashea normalizado
            foreach (var o in ordenesErp)
            {
                var ordNorm = NormalizarNumeroOrden(o.NumeroOrdenCashea);
                if (string.IsNullOrEmpty(ordNorm)) continue;

                var sugExacta = resultado.OrdenesAgrupadas.FirstOrDefault(x =>
                    NormalizarNumeroOrden(x.NumeroOrdenCashea) == ordNorm);
                if (sugExacta != null)
                {
                    asignadasExcel.Add(sugExacta.NumeroOrdenCashea);
                    matchesOrden[o.Id] = (sugExacta, 100, "Coincide N° Orden Cashea");
                }
            }

            // Nivel 2 (80): Coincide MontoTotalUSD (±0.05) Y MontoFinanciadoUSD (±0.05) en orden Excel aún no asignada
            foreach (var o in ordenesErp.Where(o => !matchesOrden.ContainsKey(o.Id)))
            {
                var sugNivel2 = resultado.OrdenesAgrupadas
                    .Where(x => !asignadasExcel.Contains(x.NumeroOrdenCashea)
                        && Math.Abs(x.MontoTotalOrdenUSD - o.MontoFacturaUSD) <= 0.05m
                        && (Math.Abs(x.MontoFinanciadoUSD - o.MontoPendienteUSD) <= 0.05m
                            || Math.Abs(x.MontoFinanciadoUSD - o.MontoFinanciadoUSD) <= 0.05m))
                    .OrderBy(x => Math.Abs(x.MontoFinanciadoUSD - o.MontoPendienteUSD))
                    .ThenBy(x => x.FechaCompra.HasValue ? Math.Abs((x.FechaCompra.Value.Date - o.FechaEmision.Date).TotalDays) : 999d)
                    .FirstOrDefault();

                if (sugNivel2 != null)
                {
                    asignadasExcel.Add(sugNivel2.NumeroOrdenCashea);
                    matchesOrden[o.Id] = (sugNivel2, 80, "Coincide Monto Total y Financiado");
                }
            }

            // Nivel 3 (60): Coincide MontoTotalUSD (±1.00) O Cédula numérica del cliente/paciente
            foreach (var o in ordenesErp.Where(o => !matchesOrden.ContainsKey(o.Id)))
            {
                var cedulaOrd = LimpiarCedulaDigitos(o.Venta?.Cliente?.Rif);
                var sugNivel3 = resultado.OrdenesAgrupadas
                    .Where(x => !asignadasExcel.Contains(x.NumeroOrdenCashea)
                        && (Math.Abs(x.MontoTotalOrdenUSD - o.MontoFacturaUSD) <= 1.00m
                            || CedulasCoinciden(cedulaOrd, x.CedulaUsuario)))
                    .OrderByDescending(x => CedulasCoinciden(cedulaOrd, x.CedulaUsuario))
                    .ThenBy(x => Math.Abs(x.MontoTotalOrdenUSD - o.MontoFacturaUSD))
                    .FirstOrDefault();

                if (sugNivel3 != null)
                {
                    asignadasExcel.Add(sugNivel3.NumeroOrdenCashea);
                    matchesOrden[o.Id] = (sugNivel3, 60, "Coincide Monto Total / Cédula");
                }
            }

            var ordenesConDistancia = new List<(VentaSugerenciaErpDto Dto, decimal DistanciaMonto)>();
            foreach (var o in ordenesErp)
            {
                var hasMatch = matchesOrden.TryGetValue(o.Id, out var match);
                var nivel = hasMatch ? match.Nivel : 10;
                var excelOrd = hasMatch ? match.Excel : null;
                var motivo = hasMatch ? match.Motivo : null;
                var dist = excelOrd != null
                    ? Math.Abs(excelOrd.MontoFinanciadoUSD - o.MontoPendienteUSD) + Math.Abs(excelOrd.MontoTotalOrdenUSD - o.MontoFacturaUSD)
                    : 999999m;

                var cedulaLimpia = LimpiarCedulaDigitos(o.Venta?.Cliente?.Rif);
                ordenesConDistancia.Add((new VentaSugerenciaErpDto
                {
                    TipoRegistro = "ORDEN_CASHEA",
                    OrdenCasheaId = o.Id,
                    VentaId = o.VentaId,
                    NumeroFactura = o.NumeroFactura ?? o.Venta?.NumeroFactura ?? $"#{o.VentaId}",
                    NumeroOrdenCashea = o.NumeroOrdenCashea,
                    FechaEmision = o.FechaEmision,
                    ClienteId = o.Venta?.ClienteId,
                    PacienteId = o.Venta?.PacienteId ?? o.Venta?.ClienteId,
                    PacienteNombre = !string.IsNullOrWhiteSpace(o.Venta?.Paciente) ? o.Venta!.Paciente : o.Venta?.Cliente?.Nombre,
                    ClienteNombre = o.Venta?.Cliente?.Nombre ?? "Cliente",
                    ClienteRif = o.Venta?.Cliente?.Rif ?? string.Empty,
                    CedulaCliente = cedulaLimpia,
                    TasaEmisionBCV = o.TasaEmisionBCV,
                    MontoTotalUSD = o.MontoFacturaUSD,
                    MontoInicialUSD = o.MontoInicialUSD,
                    MontoFinanciadoUSD = o.MontoPendienteUSD,
                    NivelCoincidencia = nivel,
                    EsCoincidenciaSugerida = nivel >= 60,
                    CantidadCuotasExcelSugerida = excelOrd?.CantidadCuotas,
                    OrdenExcelSugerida = excelOrd?.NumeroOrdenCashea,
                    MotivoSugerencia = motivo
                }, dist));
            }

            if (rangoIni.HasValue && rangoFinExcl.HasValue)
            {
                var ventasSinOrden = await _context.Ventas
                    .AsNoTracking()
                    .Include(v => v.Cliente)
                    .Where(v => v.EmpresaId == empresaId
                        && !v.IsAnulada
                        && (v.TipoDocumento == "FAC" || string.IsNullOrEmpty(v.TipoDocumento))
                        && v.EstadoFiscal == "EMITIDA"
                        && v.Origen != "Fiscal"
                        && v.FechaVenta >= rangoIni.Value
                        && v.FechaVenta < rangoFinExcl.Value
                        && !ventaIdsYaCashea.Contains(v.VentaId))
                    .OrderBy(v => v.FechaVenta)
                    .Take(50)
                    .ToListAsync();

                foreach (var v in ventasSinOrden)
                {
                    var finVenta = Math.Max(0m, Math.Round(v.TotalMonedaBase - v.MontoInicialPagadoUSD, 2));
                    var cedulaLimpia = LimpiarCedulaDigitos(v.Cliente?.Rif);
                    var sugPorMonto = resultado.OrdenesAgrupadas.FirstOrDefault(x =>
                        !asignadasExcel.Contains(x.NumeroOrdenCashea)
                        && Math.Abs(x.MontoTotalOrdenUSD - v.TotalMonedaBase) <= 0.05m);
                    var nivel = sugPorMonto != null ? 60 : 10;
                    var dist = sugPorMonto != null
                        ? Math.Abs(sugPorMonto.MontoFinanciadoUSD - finVenta) + Math.Abs(sugPorMonto.MontoTotalOrdenUSD - v.TotalMonedaBase)
                        : 999999m;

                    ordenesConDistancia.Add((new VentaSugerenciaErpDto
                    {
                        TipoRegistro = "VENTA_SIN_ORDEN",
                        OrdenCasheaId = null,
                        VentaId = v.VentaId,
                        NumeroFactura = v.NumeroFactura,
                        NumeroOrdenCashea = v.NumeroOrdenCashea,
                        FechaEmision = v.FechaVenta,
                        ClienteId = v.ClienteId,
                        PacienteId = v.PacienteId ?? v.ClienteId,
                        PacienteNombre = !string.IsNullOrWhiteSpace(v.Paciente) ? v.Paciente : v.Cliente?.Nombre,
                        ClienteNombre = v.Cliente?.Nombre ?? "Cliente",
                        ClienteRif = v.Cliente?.Rif ?? string.Empty,
                        CedulaCliente = cedulaLimpia,
                        TasaEmisionBCV = v.TasaDeCambio,
                        MontoTotalUSD = v.TotalMonedaBase,
                        MontoInicialUSD = v.MontoInicialPagadoUSD,
                        MontoFinanciadoUSD = finVenta,
                        NivelCoincidencia = nivel,
                        EsCoincidenciaSugerida = nivel >= 60,
                        CantidadCuotasExcelSugerida = sugPorMonto?.CantidadCuotas,
                        OrdenExcelSugerida = sugPorMonto?.NumeroOrdenCashea,
                        MotivoSugerencia = sugPorMonto != null ? "Coincide Monto Total / Cédula" : null
                    }, dist));
                }
            }

            resultado.CandidatosErp = ordenesConDistancia
                .OrderByDescending(x => x.Dto.NivelCoincidencia)
                .ThenBy(x => x.DistanciaMonto)
                .ThenBy(x => x.Dto.FechaEmision)
                .ThenBy(x => x.Dto.VentaId)
                .Select(x => x.Dto)
                .ToList();

            return resultado;
        }

        private static string NormalizarNumeroOrden(string? raw)
            => string.IsNullOrWhiteSpace(raw) ? string.Empty : raw.Trim().ToUpperInvariant();

        private static string LimpiarCedulaDigitos(string? raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
            return new string(raw.Where(char.IsDigit).ToArray());
        }

        private static bool CedulasCoinciden(string digitosErp, string? rawExcel)
        {
            var a = digitosErp.TrimStart('0');
            var b = LimpiarCedulaDigitos(rawExcel).TrimStart('0');
            if (string.IsNullOrEmpty(a) || string.IsNullOrEmpty(b) || a.Length < 5 || b.Length < 5)
                return false;
            if (a == b) return true;
            // En RIF venezolano V-XXXXXXXX-DV vs CI XXXXXXXX el ERP puede incluir el dígito verificador al final
            if (a.Length == b.Length + 1 && a.StartsWith(b, StringComparison.Ordinal)) return true;
            if (b.Length == a.Length + 1 && b.StartsWith(a, StringComparison.Ordinal)) return true;
            return false;
        }

        private static List<AjusteCancelacionExcelDto> LeerFilasAjustesOCanceladas(
            IXLWorksheet hoja, string tipo, string accion)
        {
            var lista = new List<AjusteCancelacionExcelDto>();
            var rMax = hoja.LastRowUsed()?.RowNumber() ?? 0;
            var cMax = hoja.LastColumnUsed()?.ColumnNumber() ?? 0;
            if (rMax <= 1 || cMax == 0) return lista;

            int headerRow = 0;
            int colOrden = 0, colFecha = 0, colMonto = 0, colDesc = 0;
            for (int r = 1; r <= Math.Min(10, rMax); r++)
            {
                for (int c = 1; c <= cMax; c++)
                {
                    var h = Normalizar(hoja.Cell(r, c).GetFormattedString());
                    if (string.IsNullOrWhiteSpace(h)) continue;
                    if (h.Contains("ORDEN")) colOrden = c;
                    else if (h.Contains("FECHA")) colFecha = c;
                    else if (h.Contains("MONTO") || h.Contains("FINANCIADO") || h.Contains("IMPORTE")) colMonto = c;
                    else if (h.Contains("MOTIVO") || h.Contains("DESCRIPCION") || h.Contains("OBSERVACION")) colDesc = c;
                }
                if (colOrden > 0 || colMonto > 0)
                {
                    headerRow = r;
                    break;
                }
            }

            if (headerRow == 0) return lista;
            for (int r = headerRow + 1; r <= rMax; r++)
            {
                var ord = colOrden > 0 ? hoja.Cell(r, colOrden).GetFormattedString()?.Trim() ?? string.Empty : string.Empty;
                decimal monto = 0m;
                if (colMonto > 0) TryParseDecimal(hoja.Cell(r, colMonto), out monto);
                DateTime? fecha = null;
                if (colFecha > 0 && TryParseFecha(hoja.Cell(r, colFecha), out var fp)) fecha = fp;
                var desc = colDesc > 0 ? hoja.Cell(r, colDesc).GetFormattedString()?.Trim() ?? string.Empty : string.Empty;

                if (string.IsNullOrWhiteSpace(ord) && monto == 0m && string.IsNullOrWhiteSpace(desc))
                    continue;
                if (Normalizar(ord).Contains("TOTAL")) continue;

                lista.Add(new AjusteCancelacionExcelDto
                {
                    Tipo = tipo,
                    NumeroOrdenCashea = ord,
                    Fecha = fecha,
                    MontoUSD = Math.Round(monto, 2),
                    Descripcion = desc,
                    AccionSugerida = accion
                });
            }
            return lista;
        }
    }
}
