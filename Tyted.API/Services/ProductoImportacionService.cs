#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Tyted.API.Data;
using Tyted.API.Helpers;
using Tyted.API.Models;

namespace Tyted.API.Services
{
    public class ImportarProductosCsvOpciones
    {
        public int EmpresaId { get; set; }
        public string CsvTexto { get; set; } = string.Empty;
        public bool DryRun { get; set; } = true;
        public string Modo { get; set; } = "UPSERT"; // UPSERT | SOLO_NUEVOS
        public bool AutoCrearCategorias { get; set; } = true;
        public bool AutoCrearUnidades { get; set; } = true;
        public int? ConceptoVentaDefectoId { get; set; }
        public string? PrefijoCodigo { get; set; }
        public bool PreciosIncluyenIva { get; set; } = false;
    }

    public class ImportarProductoErrorDto
    {
        public int Fila { get; set; }
        public string CodigoProd { get; set; } = string.Empty;
        public string Campo { get; set; } = string.Empty;
        public string Mensaje { get; set; } = string.Empty;
        public Dictionary<string, string>? FilaOriginal { get; set; }
    }

    public class ImportarProductoAdvertenciaDto
    {
        public int Fila { get; set; }
        public string CodigoProd { get; set; } = string.Empty;
        public string Mensaje { get; set; } = string.Empty;
    }

    public class ImportarProductosResultadoDto
    {
        public bool DryRun { get; set; }
        public bool Valido { get; set; }
        public int TotalFilas { get; set; }
        public int TotalProductos { get; set; }
        public int Nuevos { get; set; }
        public int Actualizados { get; set; }
        public int Omitidos { get; set; }
        public string SeparadorDetectado { get; set; } = ";";
        public List<string> Encabezados { get; set; } = new();
        public List<string> CategoriasACrear { get; set; } = new();
        public List<string> UnidadesACrear { get; set; } = new();
        public List<ImportarProductoErrorDto> Errores { get; set; } = new();
        public List<ImportarProductoAdvertenciaDto> Advertencias { get; set; } = new();
    }

    public static class ProductoImportacionService
    {
        private static readonly Regex NotacionCientificaRegex = new(@"[eE][+-]?\d+", RegexOptions.Compiled);

        private sealed class FilaParseada
        {
            public int NumeroFila { get; set; }
            public Dictionary<string, string> Raw { get; set; } = new(StringComparer.OrdinalIgnoreCase);
            public string CodigoProd { get; set; } = string.Empty;
            public string Descripcion { get; set; } = string.Empty;
            public string? DescripcionCorta { get; set; }
            public string? CodigoBarras { get; set; }
            public string CategoriaNombre { get; set; } = string.Empty;
            public decimal PorcentajeIva { get; set; }
            public int IdTasaIva { get; set; }
            public string NaturalezaItem { get; set; } = "PRODUCTO";
            public string ConceptoTexto { get; set; } = string.Empty;
            public int? ConceptoOperacionalId { get; set; }
            public decimal CostoBaseUsd { get; set; }
            public decimal StockMinimo { get; set; }
            public bool PermiteDesglose { get; set; }
            public bool? SujetoRetencionIslr { get; set; }
            public bool ManejaImpuestoLicor { get; set; }
            public decimal ImpuestoLicorPorcentaje { get; set; }
            public decimal? CapacidadLitros { get; set; }
            public string? UnidadCapacidad { get; set; }
            public decimal? GradosAlcohol { get; set; }
            public string? OrigenEspecie { get; set; }

            // Presentación
            public string UnidadNombre { get; set; } = string.Empty;
            public decimal Equivalencia { get; set; } = 1m;
            public string? CodigoBarrasUnidad { get; set; }
            public decimal Precio1Usd { get; set; }
            public decimal? Precio2Usd { get; set; }
            public decimal? Precio3Usd { get; set; }
        }

        public static async Task<ImportarProductosResultadoDto> ProcesarAsync(
            TytedContext context,
            ImportarProductosCsvOpciones opts)
        {
            var resultado = new ImportarProductosResultadoDto { DryRun = opts.DryRun };
            if (string.IsNullOrWhiteSpace(opts.CsvTexto))
            {
                resultado.Errores.Add(new ImportarProductoErrorDto
                {
                    Fila = 1,
                    Campo = "Archivo",
                    Mensaje = "El archivo CSV/TSV está vacío."
                });
                return resultado;
            }

            var modo = string.Equals(opts.Modo?.Trim(), "SOLO_NUEVOS", StringComparison.OrdinalIgnoreCase)
                ? "SOLO_NUEVOS"
                : "UPSERT";
            var prefijo = string.IsNullOrWhiteSpace(opts.PrefijoCodigo)
                ? string.Empty
                : opts.PrefijoCodigo.Trim().ToUpperInvariant();

            var (sep, headers, rows) = ParsearTablaCsv(opts.CsvTexto);
            resultado.SeparadorDetectado = sep == '\t' ? "TAB" : sep.ToString();
            resultado.Encabezados = headers;
            resultado.TotalFilas = rows.Count;

            if (headers.Count == 0 || rows.Count == 0)
            {
                resultado.Errores.Add(new ImportarProductoErrorDto
                {
                    Fila = 1,
                    Campo = "Archivo",
                    Mensaje = "El archivo debe contener una fila de encabezados y al menos una fila de datos."
                });
                return resultado;
            }

            // Cargar catálogos en memoria para validar todo en bloque sin múltiples round-trips
            var tasas = await context.TasasIVA.AsNoTracking().ToListAsync();
            var categoriasEmpresa = await context.Categorias
                .Where(c => c.EmpresaId == opts.EmpresaId)
                .ToListAsync();
            var unidadesGlobales = await context.UnidadesMedida.ToListAsync();
            var conceptosEmpresa = await context.ConceptosOperacionales
                .AsNoTracking()
                .Where(c => c.EmpresaId == opts.EmpresaId && c.TipoOperacion == "VENTA")
                .ToListAsync();

            var productosExistentesEmpresa = await context.Productos
                .Include(p => p.UnidadesDeVenta)
                .Where(p => p.EmpresaId == opts.EmpresaId)
                .ToListAsync();
            var mapaProdEmpresa = productosExistentesEmpresa
                .ToDictionary(p => p.CodigoProd.Trim().ToUpperInvariant(), p => p, StringComparer.OrdinalIgnoreCase);

            var codigosOtrasEmpresas = new HashSet<string>(
                await context.Productos.AsNoTracking()
                    .Where(p => p.EmpresaId != opts.EmpresaId)
                    .Select(p => p.CodigoProd)
                    .ToListAsync(),
                StringComparer.OrdinalIgnoreCase);

            // Barras existentes en la empresa (para advertencias de duplicidad)
            var barrasExistentes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var p in productosExistentesEmpresa)
            {
                if (!string.IsNullOrWhiteSpace(p.CodigoBarras))
                    barrasExistentes.TryAdd(p.CodigoBarras.Trim(), p.CodigoProd);
                foreach (var u in p.UnidadesDeVenta)
                {
                    if (!string.IsNullOrWhiteSpace(u.CodigoBarras))
                        barrasExistentes.TryAdd(u.CodigoBarras.Trim(), p.CodigoProd);
                }
            }

            ConceptoOperacional? conceptoDefecto = null;
            if (opts.ConceptoVentaDefectoId.HasValue && opts.ConceptoVentaDefectoId.Value > 0)
            {
                conceptoDefecto = conceptosEmpresa.FirstOrDefault(c => c.Id == opts.ConceptoVentaDefectoId.Value);
            }
            conceptoDefecto ??= conceptosEmpresa.FirstOrDefault(c => !EsCuentaPasivo(c.CuentaContable));

            var barrasEnArchivo = new Dictionary<string, (int Fila, string CodigoProd)>(StringComparer.OrdinalIgnoreCase);
            var filasValidas = new List<FilaParseada>();
            var categoriasNuevas = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var unidadesNuevas = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var (numFila, rawCols) in rows)
            {
                var fp = new FilaParseada { NumeroFila = numFila };
                for (int i = 0; i < headers.Count; i++)
                {
                    fp.Raw[headers[i]] = i < rawCols.Count ? rawCols[i].Trim() : string.Empty;
                }

                string GetCol(params string[] aliases) => BuscarValorColumna(fp.Raw, aliases);

                var codRaw = GetCol("CodigoProd", "Codigo", "SKU", "CodProd", "CodigoProducto");
                if (EsNotacionCientifica(codRaw))
                {
                    resultado.Errores.Add(CrearError(numFila, codRaw, "CodigoProd", "Código corrompido por Excel en notación científica.", fp.Raw));
                    continue;
                }

                var codNorm = codRaw.Trim().ToUpperInvariant();
                if (!string.IsNullOrEmpty(codNorm) && !string.IsNullOrEmpty(prefijo) && !codNorm.StartsWith(prefijo, StringComparison.OrdinalIgnoreCase))
                    codNorm = prefijo + codNorm;
                fp.CodigoProd = codNorm;

                if (string.IsNullOrWhiteSpace(fp.CodigoProd))
                    resultado.Errores.Add(CrearError(numFila, "", "CodigoProd", "CodigoProd es obligatorio.", fp.Raw));
                else if (fp.CodigoProd.Length > 100)
                    resultado.Errores.Add(CrearError(numFila, fp.CodigoProd, "CodigoProd", "CodigoProd no puede exceder 100 caracteres.", fp.Raw));
                else if (codigosOtrasEmpresas.Contains(fp.CodigoProd))
                    resultado.Errores.Add(CrearError(numFila, fp.CodigoProd, "CodigoProd", "Código ocupado por otra empresa (use un prefijo).", fp.Raw));

                fp.Descripcion = GetCol("Descripcion", "DescripcionComercial", "Nombre", "Producto");
                if (string.IsNullOrWhiteSpace(fp.Descripcion))
                    resultado.Errores.Add(CrearError(numFila, fp.CodigoProd, "Descripcion", "Descripcion es obligatoria.", fp.Raw));
                else if (fp.Descripcion.Length > 510)
                    resultado.Errores.Add(CrearError(numFila, fp.CodigoProd, "Descripcion", "Descripcion no puede exceder 510 caracteres.", fp.Raw));

                var descCortaRaw = GetCol("DescripcionCorta", "NombreCorto", "TicketDescripcion");
                if (!string.IsNullOrWhiteSpace(descCortaRaw))
                {
                    if (descCortaRaw.Length > 36)
                        resultado.Errores.Add(CrearError(numFila, fp.CodigoProd, "DescripcionCorta", "DescripcionCorta no puede exceder 36 caracteres.", fp.Raw));
                    else
                        fp.DescripcionCorta = descCortaRaw;
                }
                else if (fp.Descripcion.Length > 36)
                {
                    resultado.Advertencias.Add(new ImportarProductoAdvertenciaDto
                    {
                        Fila = numFila,
                        CodigoProd = fp.CodigoProd,
                        Mensaje = $"Descripción de {fp.Descripcion.Length} chars (se truncará a 36 chars en ticket térmico al no definir DescripcionCorta)."
                    });
                }

                // Códigos de barras
                var cbMaster = GetCol("CodigoBarras", "Barras", "EAN");
                if (!string.IsNullOrWhiteSpace(cbMaster))
                {
                    if (EsNotacionCientifica(cbMaster))
                        resultado.Errores.Add(CrearError(numFila, fp.CodigoProd, "CodigoBarras", "Código corrompido por Excel en notación científica.", fp.Raw));
                    else
                        fp.CodigoBarras = cbMaster.Trim();
                }

                var cbUnidad = GetCol("CodigoBarrasUnidad", "CodigoBarrasPresentacion", "BarrasUnidad");
                if (!string.IsNullOrWhiteSpace(cbUnidad))
                {
                    if (EsNotacionCientifica(cbUnidad))
                        resultado.Errores.Add(CrearError(numFila, fp.CodigoProd, "CodigoBarrasUnidad", "Código corrompido por Excel en notación científica.", fp.Raw));
                    else
                        fp.CodigoBarrasUnidad = cbUnidad.Trim();
                }

                // Advertencias por barras duplicadas
                var barraChequear = fp.CodigoBarrasUnidad ?? fp.CodigoBarras;
                if (!string.IsNullOrWhiteSpace(barraChequear))
                {
                    if (barrasEnArchivo.TryGetValue(barraChequear, out var prevB) && !string.Equals(prevB.CodigoProd, fp.CodigoProd, StringComparison.OrdinalIgnoreCase))
                    {
                        resultado.Advertencias.Add(new ImportarProductoAdvertenciaDto
                        {
                            Fila = numFila,
                            CodigoProd = fp.CodigoProd,
                            Mensaje = $"Código de barras '{barraChequear}' duplicado en el archivo (también en fila {prevB.Fila}, código {prevB.CodigoProd})."
                        });
                    }
                    else
                    {
                        barrasEnArchivo.TryAdd(barraChequear, (numFila, fp.CodigoProd));
                    }

                    if (barrasExistentes.TryGetValue(barraChequear, out var prodExistenteBarra)
                        && !string.Equals(prodExistenteBarra, fp.CodigoProd, StringComparison.OrdinalIgnoreCase))
                    {
                        resultado.Advertencias.Add(new ImportarProductoAdvertenciaDto
                        {
                            Fila = numFila,
                            CodigoProd = fp.CodigoProd,
                            Mensaje = $"Código de barras '{barraChequear}' ya está asignado a '{prodExistenteBarra}' en esta empresa."
                        });
                    }
                }

                // Categoría
                fp.CategoriaNombre = GetCol("Categoria", "NombreCategoria").ToUpperInvariant();
                if (string.IsNullOrWhiteSpace(fp.CategoriaNombre))
                {
                    resultado.Errores.Add(CrearError(numFila, fp.CodigoProd, "Categoria", "Categoria es obligatoria.", fp.Raw));
                }
                else
                {
                    var catExist = categoriasEmpresa.Any(c => string.Equals(c.Nombre?.Trim(), fp.CategoriaNombre, StringComparison.OrdinalIgnoreCase));
                    if (!catExist)
                    {
                        if (!opts.AutoCrearCategorias)
                            resultado.Errores.Add(CrearError(numFila, fp.CodigoProd, "Categoria", $"La categoría '{fp.CategoriaNombre}' no existe en la empresa.", fp.Raw));
                        else
                            categoriasNuevas.Add(fp.CategoriaNombre);
                    }
                }

                // Tasa IVA
                var ivaRaw = GetCol("PorcentajeIVA", "TasaIVA", "IVA");
                if (string.IsNullOrWhiteSpace(ivaRaw))
                {
                    resultado.Errores.Add(CrearError(numFila, fp.CodigoProd, "PorcentajeIVA", "PorcentajeIVA es obligatorio (0, 8, 16 o 31).", fp.Raw));
                }
                else if (!TryParseDecimalFlexible(ivaRaw.Replace("%", ""), out var pctIva))
                {
                    resultado.Errores.Add(CrearError(numFila, fp.CodigoProd, "PorcentajeIVA", $"PorcentajeIVA inválido: '{ivaRaw}'.", fp.Raw));
                }
                else
                {
                    var tasaMatch = tasas.FirstOrDefault(t => Math.Abs(t.Porcentaje - pctIva) < 0.01m);
                    if (tasaMatch == null)
                        resultado.Errores.Add(CrearError(numFila, fp.CodigoProd, "PorcentajeIVA", $"La tasa IVA {pctIva}% no existe en TasasIVA.", fp.Raw));
                    else
                    {
                        fp.PorcentajeIva = tasaMatch.Porcentaje;
                        fp.IdTasaIva = tasaMatch.IdTasaIVA;
                    }
                }

                // Naturaleza
                var natRaw = GetCol("NaturalezaItem", "Naturaleza", "TipoArt");
                var natNorm = NormalizarNaturaleza(string.IsNullOrWhiteSpace(natRaw) ? "PRODUCTO" : natRaw);
                if (natNorm == null)
                    resultado.Errores.Add(CrearError(numFila, fp.CodigoProd, "NaturalezaItem", $"NaturalezaItem inválida: '{natRaw}'.", fp.Raw));
                else
                    fp.NaturalezaItem = natNorm;

                // Concepto Venta
                fp.ConceptoTexto = GetCol("ConceptoVenta", "ConceptoContable", "Concepto", "CuentaVenta");
                ConceptoOperacional? conceptoResuelto = null;
                if (!string.IsNullOrWhiteSpace(fp.ConceptoTexto))
                {
                    conceptoResuelto = conceptosEmpresa.FirstOrDefault(c =>
                        string.Equals(c.CuentaContable?.Trim(), fp.ConceptoTexto.Trim(), StringComparison.OrdinalIgnoreCase)
                        || string.Equals(c.NombreConcepto?.Trim(), fp.ConceptoTexto.Trim(), StringComparison.OrdinalIgnoreCase));
                    if (conceptoResuelto == null)
                    {
                        resultado.Errores.Add(CrearError(numFila, fp.CodigoProd, "ConceptoVenta", $"No se encontró concepto de venta '{fp.ConceptoTexto}' en la empresa.", fp.Raw));
                    }
                }
                else
                {
                    conceptoResuelto = fp.NaturalezaItem == "HONORARIO"
                        ? conceptosEmpresa.FirstOrDefault(c => EsCuentaPasivo(c.CuentaContable))
                        : conceptoDefecto;
                    if (conceptoResuelto == null)
                    {
                        resultado.Errores.Add(CrearError(numFila, fp.CodigoProd, "ConceptoVenta", "No hay concepto operacional de VENTA configurado para asignar por defecto.", fp.Raw));
                    }
                }

                if (conceptoResuelto != null && fp.NaturalezaItem != null)
                {
                    var esPasivo = EsCuentaPasivo(conceptoResuelto.CuentaContable);
                    if (fp.NaturalezaItem == "HONORARIO" && !esPasivo)
                        resultado.Errores.Add(CrearError(numFila, fp.CodigoProd, "ConceptoVenta", $"HONORARIO requiere cuenta de pasivo (2.1.*); '{conceptoResuelto.CuentaContable}' no es válida.", fp.Raw));
                    else if (fp.NaturalezaItem != "HONORARIO" && esPasivo)
                        resultado.Errores.Add(CrearError(numFila, fp.CodigoProd, "ConceptoVenta", $"La naturaleza '{fp.NaturalezaItem}' no puede usar cuenta de pasivo ({conceptoResuelto.CuentaContable}); use cuenta de ingresos 4.1.*.", fp.Raw));
                    else
                        fp.ConceptoOperacionalId = conceptoResuelto.Id;
                }

                // Numéricos y booleanos maestros
                var costoRaw = GetCol("CostoBaseUSD", "CostoUnitarioBase", "CostoUSD", "Costo");
                if (!string.IsNullOrWhiteSpace(costoRaw))
                {
                    if (!TryParseDecimalFlexible(costoRaw, out var cUsd) || cUsd < 0m)
                        resultado.Errores.Add(CrearError(numFila, fp.CodigoProd, "CostoBaseUSD", $"CostoBaseUSD inválido o negativo: '{costoRaw}'.", fp.Raw));
                    else
                        fp.CostoBaseUsd = Math.Round(cUsd, 4);
                }

                var stockMinRaw = GetCol("StockMinimo");
                if (!string.IsNullOrWhiteSpace(stockMinRaw))
                {
                    if (!TryParseDecimalFlexible(stockMinRaw, out var sMin) || sMin < 0m)
                        resultado.Errores.Add(CrearError(numFila, fp.CodigoProd, "StockMinimo", $"StockMinimo inválido o negativo: '{stockMinRaw}'.", fp.Raw));
                    else
                        fp.StockMinimo = Math.Round(sMin, 4);
                }

                var desgRaw = GetCol("PermiteDesglose");
                if (!string.IsNullOrWhiteSpace(desgRaw))
                    fp.PermiteDesglose = ParseBoolFlexible(desgRaw);

                var islrRaw = GetCol("SujetoRetencionIslr", "AplicaIslr");
                if (!string.IsNullOrWhiteSpace(islrRaw) && !string.Equals(islrRaw, "AUTO", StringComparison.OrdinalIgnoreCase))
                    fp.SujetoRetencionIslr = ParseBoolFlexible(islrRaw);

                var licorRaw = GetCol("ManejaImpuestoLicor", "EsLicor");
                if (!string.IsNullOrWhiteSpace(licorRaw))
                    fp.ManejaImpuestoLicor = ParseBoolFlexible(licorRaw);

                var pctLicorRaw = GetCol("ImpuestoLicorPorcentaje", "PorcentajeLicor");
                if (!string.IsNullOrWhiteSpace(pctLicorRaw) && TryParseDecimalFlexible(pctLicorRaw, out var pctLic) && pctLic >= 0m)
                    fp.ImpuestoLicorPorcentaje = Math.Round(pctLic, 4);

                var capRaw = GetCol("CapacidadLitros", "Capacidad");
                if (!string.IsNullOrWhiteSpace(capRaw))
                {
                    if (!TryParseDecimalFlexible(capRaw, out var cap) || cap < 0m)
                        resultado.Errores.Add(CrearError(numFila, fp.CodigoProd, "CapacidadLitros", $"CapacidadLitros inválida: '{capRaw}'.", fp.Raw));
                    else
                        fp.CapacidadLitros = Math.Round(cap, 4);
                }

                var uCapRaw = GetCol("UnidadCapacidad");
                if (!string.IsNullOrWhiteSpace(uCapRaw))
                {
                    var uCapNorm = uCapRaw.Trim().ToUpperInvariant();
                    fp.UnidadCapacidad = uCapNorm.Length > 10 ? uCapNorm[..10] : uCapNorm;
                }

                var gradRaw = GetCol("GradosAlcohol", "GradoAlcohol", "GL");
                if (!string.IsNullOrWhiteSpace(gradRaw))
                {
                    if (!TryParseDecimalFlexible(gradRaw, out var grad) || grad < 0m || grad > 100m)
                        resultado.Errores.Add(CrearError(numFila, fp.CodigoProd, "GradosAlcohol", $"GradosAlcohol inválido (0-100): '{gradRaw}'.", fp.Raw));
                    else
                        fp.GradosAlcohol = Math.Round(grad, 2);
                }

                var origenRaw = GetCol("OrigenEspecie", "OrigenLicor", "Origen");
                if (!string.IsNullOrWhiteSpace(origenRaw))
                {
                    var origNorm = origenRaw.Trim().ToUpperInvariant();
                    if (origNorm is not ("NACIONAL" or "IMPORTADO"))
                        resultado.Errores.Add(CrearError(numFila, fp.CodigoProd, "OrigenEspecie", $"OrigenEspecie debe ser NACIONAL o IMPORTADO (recibido '{origenRaw}').", fp.Raw));
                    else
                        fp.OrigenEspecie = origNorm;
                }

                // Presentación (Unidad, Equivalencia, Precios)
                fp.UnidadNombre = GetCol("Unidad", "NombreUnidad", "Presentacion").ToUpperInvariant();
                if (string.IsNullOrWhiteSpace(fp.UnidadNombre))
                {
                    resultado.Errores.Add(CrearError(numFila, fp.CodigoProd, "Unidad", "Unidad es obligatoria.", fp.Raw));
                }
                else
                {
                    var uniExist = unidadesGlobales.Any(u => string.Equals(u.NombreUnidad?.Trim(), fp.UnidadNombre, StringComparison.OrdinalIgnoreCase));
                    if (!uniExist)
                    {
                        if (!opts.AutoCrearUnidades)
                            resultado.Errores.Add(CrearError(numFila, fp.CodigoProd, "Unidad", $"La unidad '{fp.UnidadNombre}' no existe en UnidadesMedida.", fp.Raw));
                        else
                            unidadesNuevas.Add(fp.UnidadNombre);
                    }
                }

                var eqRaw = GetCol("Equivalencia", "CantidadEquivalente");
                if (string.IsNullOrWhiteSpace(eqRaw))
                {
                    fp.Equivalencia = 1m;
                }
                else if (!TryParseDecimalFlexible(eqRaw, out var eqVal) || eqVal <= 0m)
                {
                    resultado.Errores.Add(CrearError(numFila, fp.CodigoProd, "Equivalencia", $"Equivalencia debe ser mayor a 0 (recibido '{eqRaw}').", fp.Raw));
                }
                else
                {
                    fp.Equivalencia = Math.Round(eqVal, 4);
                }

                var p1Raw = GetCol("Precio1USD", "Precio1", "PrecioUSD", "Precio");
                if (!string.IsNullOrWhiteSpace(p1Raw))
                {
                    if (!TryParseDecimalFlexible(p1Raw, out var p1) || p1 < 0m)
                        resultado.Errores.Add(CrearError(numFila, fp.CodigoProd, "Precio1USD", $"Precio1USD inválido o negativo: '{p1Raw}'.", fp.Raw));
                    else
                        fp.Precio1Usd = DesglosarIvaSiAplica(p1, fp.PorcentajeIva, opts.PreciosIncluyenIva);
                }

                var p2Raw = GetCol("Precio2USD", "Precio2");
                if (!string.IsNullOrWhiteSpace(p2Raw))
                {
                    if (!TryParseDecimalFlexible(p2Raw, out var p2) || p2 < 0m)
                        resultado.Errores.Add(CrearError(numFila, fp.CodigoProd, "Precio2USD", $"Precio2USD inválido o negativo: '{p2Raw}'.", fp.Raw));
                    else
                        fp.Precio2Usd = DesglosarIvaSiAplica(p2, fp.PorcentajeIva, opts.PreciosIncluyenIva);
                }

                var p3Raw = GetCol("Precio3USD", "Precio3");
                if (!string.IsNullOrWhiteSpace(p3Raw))
                {
                    if (!TryParseDecimalFlexible(p3Raw, out var p3) || p3 < 0m)
                        resultado.Errores.Add(CrearError(numFila, fp.CodigoProd, "Precio3USD", $"Precio3USD inválido o negativo: '{p3Raw}'.", fp.Raw));
                    else
                        fp.Precio3Usd = DesglosarIvaSiAplica(p3, fp.PorcentajeIva, opts.PreciosIncluyenIva);
                }

                if (fp.Precio1Usd == 0m)
                {
                    resultado.Advertencias.Add(new ImportarProductoAdvertenciaDto
                    {
                        Fila = numFila,
                        CodigoProd = fp.CodigoProd,
                        Mensaje = $"Presentación '{fp.UnidadNombre}' tiene Precio1USD = 0.00."
                    });
                }
                if (fp.CostoBaseUsd > 0m && fp.Precio1Usd > fp.CostoBaseUsd * 2m)
                {
                    resultado.Advertencias.Add(new ImportarProductoAdvertenciaDto
                    {
                        Fila = numFila,
                        CodigoProd = fp.CodigoProd,
                        Mensaje = $"Precio1USD (${fp.Precio1Usd:0.00}) supera el doble del CostoBaseUSD (${fp.CostoBaseUsd:0.0000}); verifique si corresponde a precio por caja."
                    });
                }

                filasValidas.Add(fp);
            }

            resultado.CategoriasACrear = categoriasNuevas.OrderBy(x => x).ToList();
            resultado.UnidadesACrear = unidadesNuevas.OrderBy(x => x).ToList();

            var grupos = filasValidas
                .Where(f => !string.IsNullOrWhiteSpace(f.CodigoProd))
                .GroupBy(f => f.CodigoProd, StringComparer.OrdinalIgnoreCase)
                .ToList();

            resultado.TotalProductos = grupos.Count;

            foreach (var g in grupos)
            {
                if (mapaProdEmpresa.ContainsKey(g.Key))
                {
                    if (modo == "SOLO_NUEVOS") resultado.Omitidos++;
                    else resultado.Actualizados++;
                }
                else
                {
                    resultado.Nuevos++;
                }
            }

            resultado.Valido = resultado.Errores.Count == 0;
            if (!resultado.Valido || opts.DryRun)
                return resultado;

            // Persistencia transaccional Todo-o-Nada
            var tasaVigente = await context.TasaDeCambio
                .Where(t => t.MonedaOrigen == "USD" && t.MonedaDestino == "VES"
                    && (t.EmpresaId == opts.EmpresaId || t.EmpresaId == null))
                .OrderByDescending(t => t.EmpresaId == opts.EmpresaId)
                .ThenByDescending(t => t.FechaVigencia)
                .Select(t => (decimal?)t.Tasa)
                .FirstOrDefaultAsync() ?? 1.0m;

            using var tx = await context.Database.BeginTransactionAsync();
            try
            {
                // 1. Crear categorías faltantes
                foreach (var nombreCat in resultado.CategoriasACrear)
                {
                    var nuevaCat = new Categoria
                    {
                        EmpresaId = opts.EmpresaId,
                        Nombre = nombreCat,
                        PorcentajeMargen = 0m,
                        ModoImpresionFiscal = "AGRUPADO_CATEGORIA"
                    };
                    context.Categorias.Add(nuevaCat);
                    categoriasEmpresa.Add(nuevaCat);
                }

                // 2. Crear unidades faltantes
                foreach (var nombreUni in resultado.UnidadesACrear)
                {
                    var nuevaUni = new UnidadMedida
                    {
                        NombreUnidad = nombreUni,
                        CodigoUnece = CatalogoTfhkaHelper.ResolverCodigoUnece(null, nombreUni, false)
                    };
                    context.UnidadesMedida.Add(nuevaUni);
                    unidadesGlobales.Add(nuevaUni);
                }

                await context.SaveChangesAsync();

                // 3. Resolver proveedor por defecto para productos nuevos
                var codigoProv = await context.Proveedores
                    .Where(p => p.EmpresaId == opts.EmpresaId)
                    .Select(p => p.CodigoProv)
                    .FirstOrDefaultAsync();
                if (codigoProv <= 0)
                {
                    var provGenerico = new Proveedor
                    {
                        EmpresaId = opts.EmpresaId,
                        Razonsocial = "PROVEEDOR GENERAL / SERVICIOS",
                        RIF = $"J-GEN-{opts.EmpresaId:D6}"
                    };
                    context.Proveedores.Add(provGenerico);
                    await context.SaveChangesAsync();
                    codigoProv = provGenerico.CodigoProv;
                }

                foreach (var grupo in grupos)
                {
                    var cab = grupo.First();
                    var catObj = categoriasEmpresa.First(c => string.Equals(c.Nombre?.Trim(), cab.CategoriaNombre, StringComparison.OrdinalIgnoreCase));
                    var (catFiscal, esDesc) = ClasificacionFiscalClinicaHelper.Resolver(
                        null,
                        null,
                        cab.NaturalezaItem,
                        cab.PorcentajeIva,
                        cab.NaturalezaItem != "PRODUCTO");

                    if (mapaProdEmpresa.TryGetValue(grupo.Key, out var existente))
                    {
                        if (modo == "SOLO_NUEVOS")
                            continue;

                        // Preservar StockActual intacto en UPSERT
                        existente.Descripcion = cab.Descripcion;
                        existente.DescripcionCorta = cab.DescripcionCorta;
                        existente.CodigoBarras = cab.CodigoBarras;
                        existente.IdCategoria = catObj.IdCategoria;
                        existente.IdTasaIVA = cab.IdTasaIva;
                        existente.NaturalezaItem = cab.NaturalezaItem;
                        existente.TipoArt = cab.NaturalezaItem == "PRODUCTO" ? "Bien" : "Servicio";
                        existente.ControlaInventario = cab.NaturalezaItem == "PRODUCTO";
                        existente.EsServicio = cab.NaturalezaItem != "PRODUCTO";
                        existente.ConceptoOperacionalId = cab.ConceptoOperacionalId;
                        existente.CostoUnitarioBase = cab.CostoBaseUsd;
                        existente.StockMinimo = cab.StockMinimo;
                        existente.PermiteDesglose = cab.PermiteDesglose;
                        existente.SujetoRetencionIslr = cab.SujetoRetencionIslr;
                        existente.ManejaImpuestoLicor = cab.ManejaImpuestoLicor;
                        existente.ImpuestoLicorPorcentaje = cab.ImpuestoLicorPorcentaje;
                        existente.CapacidadLitros = cab.CapacidadLitros;
                        existente.UnidadCapacidad = cab.UnidadCapacidad;
                        existente.GradosAlcohol = cab.GradosAlcohol;
                        existente.OrigenEspecie = cab.OrigenEspecie;
                        existente.CategoriaFiscalClinica = catFiscal;
                        existente.EsInsumoDescartable = esDesc;

                        foreach (var pres in grupo)
                        {
                            var uniObj = unidadesGlobales.First(u => string.Equals(u.NombreUnidad?.Trim(), pres.UnidadNombre, StringComparison.OrdinalIgnoreCase));
                            var puExist = existente.UnidadesDeVenta.FirstOrDefault(u =>
                                string.Equals(u.NombreUnidad?.Trim(), pres.UnidadNombre, StringComparison.OrdinalIgnoreCase)
                                || (u.IdUnidad == uniObj.IdUnidad && Math.Abs(u.CantidadEquivalente - pres.Equivalencia) < 0.0001m));

                            var p1 = Math.Round(pres.Precio1Usd, 4, MidpointRounding.AwayFromZero);
                            var p2 = pres.Precio2Usd.HasValue ? Math.Round(pres.Precio2Usd.Value, 4, MidpointRounding.AwayFromZero) : (decimal?)null;
                            var p3 = pres.Precio3Usd.HasValue ? Math.Round(pres.Precio3Usd.Value, 4, MidpointRounding.AwayFromZero) : (decimal?)null;
                            var costoExt = Math.Round(cab.CostoBaseUsd * tasaVigente, 4);

                            if (puExist != null)
                            {
                                puExist.IdUnidad = uniObj.IdUnidad;
                                puExist.NombreUnidad = pres.UnidadNombre;
                                puExist.CantidadEquivalente = pres.Equivalencia;
                                puExist.CodigoBarras = pres.CodigoBarrasUnidad;
                                puExist.CostoUnitarioMonedaBase = cab.CostoBaseUsd;
                                puExist.CostoUnitarioMonedaExt = costoExt;
                                puExist.PrecioMonedaBase = p1;
                                puExist.Precio2MonedaBase = p2;
                                puExist.Precio3MonedaBase = p3;
                                puExist.PrecioMonedaExt = Math.Round(p1 * tasaVigente, 2);
                                puExist.Precio2MonedaExt = Math.Round((p2 ?? 0m) * tasaVigente, 2);
                                puExist.Precio3MonedaExt = Math.Round((p3 ?? 0m) * tasaVigente, 2);
                            }
                            else
                            {
                                context.ProductosUnidad.Add(ConstruirProductoUnidad(
                                    existente,
                                    uniObj.IdUnidad,
                                    pres,
                                    cab.CostoBaseUsd,
                                    costoExt,
                                    tasaVigente));
                            }
                        }
                    }
                    else
                    {
                        var nuevo = new Producto
                        {
                            CodigoProd = grupo.Key,
                            EmpresaId = opts.EmpresaId,
                            CodigoProv = codigoProv,
                            Descripcion = cab.Descripcion,
                            DescripcionCorta = cab.DescripcionCorta,
                            CodigoBarras = cab.CodigoBarras,
                            IdCategoria = catObj.IdCategoria,
                            IdTasaIVA = cab.IdTasaIva,
                            NaturalezaItem = cab.NaturalezaItem,
                            TipoArt = cab.NaturalezaItem == "PRODUCTO" ? "Bien" : "Servicio",
                            ControlaInventario = cab.NaturalezaItem == "PRODUCTO",
                            EsServicio = cab.NaturalezaItem != "PRODUCTO",
                            ConceptoOperacionalId = cab.ConceptoOperacionalId,
                            CostoUnitarioBase = cab.CostoBaseUsd,
                            StockActual = 0m,
                            StockMinimo = cab.StockMinimo,
                            PermiteDesglose = cab.PermiteDesglose,
                            SujetoRetencionIslr = cab.SujetoRetencionIslr,
                            ManejaImpuestoLicor = cab.ManejaImpuestoLicor,
                            ImpuestoLicorPorcentaje = cab.ImpuestoLicorPorcentaje,
                            CapacidadLitros = cab.CapacidadLitros,
                            UnidadCapacidad = cab.UnidadCapacidad,
                            GradosAlcohol = cab.GradosAlcohol,
                            OrigenEspecie = cab.OrigenEspecie,
                            CategoriaFiscalClinica = catFiscal,
                            EsInsumoDescartable = esDesc
                        };
                        context.Productos.Add(nuevo);

                        var costoExt = Math.Round(cab.CostoBaseUsd * tasaVigente, 4);
                        foreach (var pres in grupo)
                        {
                            var uniObj = unidadesGlobales.First(u => string.Equals(u.NombreUnidad?.Trim(), pres.UnidadNombre, StringComparison.OrdinalIgnoreCase));
                            context.ProductosUnidad.Add(ConstruirProductoUnidad(
                                nuevo,
                                uniObj.IdUnidad,
                                pres,
                                cab.CostoBaseUsd,
                                costoExt,
                                tasaVigente));
                        }
                    }
                }

                await context.SaveChangesAsync();
                await tx.CommitAsync();
                return resultado;
            }
            catch
            {
                await tx.RollbackAsync();
                throw;
            }
        }

        private static ProductosUnidad ConstruirProductoUnidad(
            Producto producto,
            int idUnidad,
            FilaParseada pres,
            decimal costoBaseUsd,
            decimal costoExt,
            decimal tasaVigente)
        {
            var p1 = Math.Round(pres.Precio1Usd, 4, MidpointRounding.AwayFromZero);
            var p2 = pres.Precio2Usd.HasValue ? Math.Round(pres.Precio2Usd.Value, 4, MidpointRounding.AwayFromZero) : (decimal?)null;
            var p3 = pres.Precio3Usd.HasValue ? Math.Round(pres.Precio3Usd.Value, 4, MidpointRounding.AwayFromZero) : (decimal?)null;

            return new ProductosUnidad
            {
                CodigoProd = producto.CodigoProd,
                Producto = producto,
                IdUnidad = idUnidad,
                NombreUnidad = pres.UnidadNombre,
                CantidadEquivalente = pres.Equivalencia,
                CodigoBarras = pres.CodigoBarrasUnidad,
                CostoUnitarioMonedaBase = costoBaseUsd,
                CostoUnitarioMonedaExt = costoExt,
                PrecioMonedaBase = p1,
                Precio2MonedaBase = p2,
                Precio3MonedaBase = p3,
                PrecioMonedaExt = Math.Round(p1 * tasaVigente, 2),
                Precio2MonedaExt = Math.Round((p2 ?? 0m) * tasaVigente, 2),
                Precio3MonedaExt = Math.Round((p3 ?? 0m) * tasaVigente, 2)
            };
        }

        private static decimal DesglosarIvaSiAplica(decimal precio, decimal pctIva, bool preciosIncluyenIva)
        {
            var baseVal = preciosIncluyenIva && pctIva > 0m
                ? precio / (1m + pctIva / 100m)
                : precio;
            return Math.Round(baseVal, 4, MidpointRounding.AwayFromZero);
        }

        private static ImportarProductoErrorDto CrearError(
            int fila,
            string codigoProd,
            string campo,
            string mensaje,
            Dictionary<string, string> raw)
            => new()
            {
                Fila = fila,
                CodigoProd = codigoProd,
                Campo = campo,
                Mensaje = mensaje,
                FilaOriginal = raw
            };

        private static bool EsCuentaPasivo(string? cta)
        {
            var s = (cta ?? string.Empty).Trim();
            return s.StartsWith("2.1", StringComparison.OrdinalIgnoreCase)
                || s.StartsWith("21", StringComparison.OrdinalIgnoreCase);
        }

        private static string? NormalizarNaturaleza(string? raw)
        {
            var n = (raw ?? "PRODUCTO").Trim().ToUpperInvariant();
            if (n == "BIEN") n = "PRODUCTO";
            return n is "PRODUCTO" or "SERVICIO" or "HONORARIO" or "HOSPEDAJE" or "COMIDA" ? n : null;
        }

        private static bool EsNotacionCientifica(string? val)
        {
            if (string.IsNullOrWhiteSpace(val)) return false;
            var s = val.Trim();
            return s.Contains("E+", StringComparison.OrdinalIgnoreCase)
                && NotacionCientificaRegex.IsMatch(s);
        }

        private static bool TryParseDecimalFlexible(string? raw, out decimal valor)
        {
            valor = 0m;
            if (string.IsNullOrWhiteSpace(raw)) return false;

            var s = raw.Trim().Replace("$", "").Replace(" ", "");
            int idxComa = s.LastIndexOf(',');
            int idxPunto = s.LastIndexOf('.');

            if (idxComa >= 0 && idxPunto >= 0)
            {
                if (idxComa > idxPunto)
                    s = s.Replace(".", "").Replace(',', '.');
                else
                    s = s.Replace(",", "");
            }
            else if (idxComa >= 0)
            {
                s = s.Replace(',', '.');
            }

            return decimal.TryParse(s, NumberStyles.Number, CultureInfo.InvariantCulture, out valor);
        }

        private static bool ParseBoolFlexible(string? raw)
        {
            var s = (raw ?? string.Empty).Trim().ToUpperInvariant();
            return s is "TRUE" or "1" or "SI" or "SÍ" or "S" or "YES" or "Y" or "VERDADERO";
        }

        private static string NormalizarClaveEncabezado(string s)
        {
            var formD = s.Trim().Normalize(NormalizationForm.FormD);
            var sb = new StringBuilder(formD.Length);
            foreach (var ch in formD)
            {
                if (CharUnicodeInfo.GetUnicodeCategory(ch) == UnicodeCategory.NonSpacingMark) continue;
                if (char.IsLetterOrDigit(ch)) sb.Append(char.ToLowerInvariant(ch));
            }
            return sb.ToString();
        }

        private static string BuscarValorColumna(Dictionary<string, string> raw, params string[] aliases)
        {
            foreach (var alias in aliases)
            {
                var normAlias = NormalizarClaveEncabezado(alias);
                foreach (var kv in raw)
                {
                    if (NormalizarClaveEncabezado(kv.Key) == normAlias)
                        return kv.Value?.Trim() ?? string.Empty;
                }
            }
            return string.Empty;
        }

        private static (char Sep, List<string> Headers, List<(int NumFila, List<string> Cols)> Rows) ParsearTablaCsv(string texto)
        {
            var limpio = texto.TrimStart('\uFEFF');
            var firstLineEnd = limpio.IndexOfAny(['\r', '\n']);
            var headerLine = firstLineEnd >= 0 ? limpio[..firstLineEnd] : limpio;

            char sep = DetectarSeparador(headerLine);
            var registros = ParsearRegistrosRfc4180(limpio, sep);
            if (registros.Count == 0)
                return (sep, new List<string>(), new List<(int, List<string>)>());

            var headers = registros[0].Cols.Select(h => h.Trim()).ToList();
            var dataRows = new List<(int, List<string>)>();
            for (int i = 1; i < registros.Count; i++)
            {
                if (registros[i].Cols.All(string.IsNullOrWhiteSpace))
                    continue;
                dataRows.Add((registros[i].NumFila, registros[i].Cols));
            }

            return (sep, headers, dataRows);
        }

        private static char DetectarSeparador(string headerLine)
        {
            int tabs = 0, semis = 0, commas = 0;
            bool enComillas = false;
            foreach (char c in headerLine)
            {
                if (c == '"') { enComillas = !enComillas; continue; }
                if (enComillas) continue;
                if (c == '\t') tabs++;
                else if (c == ';') semis++;
                else if (c == ',') commas++;
            }

            if (tabs >= semis && tabs >= commas && tabs > 0) return '\t';
            if (semis >= commas && semis > 0) return ';';
            if (commas > 0) return ',';
            return ';';
        }

        private static List<(int NumFila, List<string> Cols)> ParsearRegistrosRfc4180(string texto, char sep)
        {
            var resultado = new List<(int, List<string>)>();
            var filaActual = new List<string>();
            var campoActual = new StringBuilder();
            bool enComillas = false;
            int numeroLineaInicio = 1;
            int lineaActual = 1;

            for (int i = 0; i < texto.Length; i++)
            {
                char c = texto[i];
                if (enComillas)
                {
                    if (c == '"')
                    {
                        if (i + 1 < texto.Length && texto[i + 1] == '"')
                        {
                            campoActual.Append('"');
                            i++;
                        }
                        else
                        {
                            enComillas = false;
                        }
                    }
                    else
                    {
                        if (c == '\n') lineaActual++;
                        campoActual.Append(c);
                    }
                }
                else
                {
                    if (c == '"' && campoActual.Length == 0)
                    {
                        enComillas = true;
                    }
                    else if (c == sep)
                    {
                        filaActual.Add(campoActual.ToString());
                        campoActual.Clear();
                    }
                    else if (c == '\r' || c == '\n')
                    {
                        if (c == '\r' && i + 1 < texto.Length && texto[i + 1] == '\n')
                            i++;
                        filaActual.Add(campoActual.ToString());
                        campoActual.Clear();
                        resultado.Add((numeroLineaInicio, filaActual));
                        filaActual = new List<string>();
                        lineaActual++;
                        numeroLineaInicio = lineaActual;
                    }
                    else
                    {
                        campoActual.Append(c);
                    }
                }
            }

            if (campoActual.Length > 0 || filaActual.Count > 0)
            {
                filaActual.Add(campoActual.ToString());
                resultado.Add((numeroLineaInicio, filaActual));
            }

            return resultado;
        }
    }
}
