#nullable enable
using Tyted.API.Data;
using Tyted.API.Helpers;
using Tyted.API.Models;
using Microsoft.EntityFrameworkCore;

namespace Tyted.API.Services
{
    public class ConfigService
    {
        private readonly TytedContext _context;
        public ConfigService(TytedContext context) => _context = context;

        public async Task<bool> EsStockNegativoPermitidoAsync()
        {
            var config = await _context.EmpresaConfigs
                .FirstOrDefaultAsync(c => c.EmpresaId == null && c.Clave == "PermitirStockNegativo");

            return config?.Valor?.ToLower() == "true";
        }

        public const string ClaveUnidadTributaria = "UnidadTributariaVigente";

        /// <summary>
        /// Devuelve el valor de la Unidad Tributaria vigente en una fecha de operación
        /// específica consultando el histórico ValoresUnidadTributaria. Si no hay registro
        /// histórico previo, usa el valor actual o CatalogoIslr.UnidadTributariaDefault.
        /// </summary>
        public async Task<(decimal Valor, string? Gaceta, DateTime? FechaVigenciaDesde)> GetUnidadTributariaPorFechaAsync(DateTime fechaOperacion)
        {
            var hoyVen = FechaVenezuelaHelper.HoyVenezuela().ToDateTime(TimeOnly.MinValue);
            var fechaCorte = (fechaOperacion == default ? hoyVen : fechaOperacion).Date;

            var registro = await _context.ValoresUnidadTributaria
                .AsNoTracking()
                .Where(v => v.Activo && v.FechaVigenciaDesde <= fechaCorte)
                .OrderByDescending(v => v.FechaVigenciaDesde)
                .ThenByDescending(v => v.Id)
                .FirstOrDefaultAsync();

            if (registro != null && registro.Valor > 0m)
                return (registro.Valor, registro.GacetaOficial, registro.FechaVigenciaDesde);

            var (actual, gaceta) = await GetUnidadTributariaVigenteAsync();
            return (actual, gaceta, null);
        }

        /// <summary>UT vigente actual (Bs.) y referencia de Gaceta.</summary>
        public async Task<(decimal Valor, string? Gaceta)> GetUnidadTributariaVigenteAsync()
        {
            var ultimoHistorico = await _context.ValoresUnidadTributaria
                .AsNoTracking()
                .Where(v => v.Activo)
                .OrderByDescending(v => v.FechaVigenciaDesde)
                .ThenByDescending(v => v.Id)
                .FirstOrDefaultAsync();

            if (ultimoHistorico != null && ultimoHistorico.Valor > 0m)
                return (ultimoHistorico.Valor, ultimoHistorico.GacetaOficial);

            var config = await _context.EmpresaConfigs
                .AsNoTracking()
                .FirstOrDefaultAsync(c => c.EmpresaId == null && c.Clave == ClaveUnidadTributaria);

            if (config is null || !decimal.TryParse(config.Valor, out var valor) || valor <= 0)
                return (CatalogoIslr.UnidadTributariaDefault, config?.Descripcion);

            return (valor, config.Descripcion);
        }

        /// <summary>Historial completo de Unidades Tributarias ordenadas de más reciente a más antigua.</summary>
        public async Task<List<ValorUnidadTributaria>> GetHistorialUnidadTributariaAsync()
        {
            return await _context.ValoresUnidadTributaria
                .AsNoTracking()
                .OrderByDescending(v => v.FechaVigenciaDesde)
                .ThenByDescending(v => v.Id)
                .ToListAsync();
        }

        /// <summary>
        /// Registra o actualiza una entrada en la tabla histórica ValoresUnidadTributaria y
        /// sincroniza EmpresaConfigs["UnidadTributariaVigente"] con el valor más reciente.
        /// </summary>
        public async Task<EmpresaConfig> SetUnidadTributariaVigenteAsync(
            decimal valor,
            string? gaceta,
            DateTime? fechaVigenciaDesde = null)
        {
            if (valor <= 0m)
                throw new InvalidOperationException("La Unidad Tributaria vigente debe ser mayor a cero.");

            var hoyVen = FechaVenezuelaHelper.HoyVenezuela().ToDateTime(TimeOnly.MinValue);
            var fechaVig = (fechaVigenciaDesde ?? hoyVen).Date;
            var gacetaLimpia = string.IsNullOrWhiteSpace(gaceta)
                ? "Unidad Tributaria vigente"
                : (gaceta.Trim().Length > 255 ? gaceta.Trim()[..255] : gaceta.Trim());

            var existenteMismaFecha = await _context.ValoresUnidadTributaria
                .FirstOrDefaultAsync(v => v.FechaVigenciaDesde == fechaVig);

            if (existenteMismaFecha == null)
            {
                _context.ValoresUnidadTributaria.Add(new ValorUnidadTributaria
                {
                    Valor = valor,
                    FechaVigenciaDesde = fechaVig,
                    GacetaOficial = gacetaLimpia,
                    Activo = true,
                    FechaRegistro = DateTime.UtcNow
                });
            }
            else
            {
                existenteMismaFecha.Valor = valor;
                existenteMismaFecha.GacetaOficial = gacetaLimpia;
                existenteMismaFecha.Activo = true;
            }

            await _context.SaveChangesAsync();

            var (vigenteActual, gacetaActual) = await GetUnidadTributariaVigenteAsync();
            var config = await _context.EmpresaConfigs
                .FirstOrDefaultAsync(c => c.EmpresaId == null && c.Clave == ClaveUnidadTributaria);

            if (config is null)
            {
                config = new EmpresaConfig
                {
                    Clave = ClaveUnidadTributaria,
                    Valor = vigenteActual.ToString("0.####"),
                    Descripcion = gacetaActual ?? gacetaLimpia
                };
                _context.EmpresaConfigs.Add(config);
            }
            else
            {
                config.Valor = vigenteActual.ToString("0.####");
                if (!string.IsNullOrWhiteSpace(gacetaActual))
                    config.Descripcion = gacetaActual;
            }

            await _context.SaveChangesAsync();
            return config;
        }

        /// <summary>
        /// Recalcula el sustraendo (Bs.) y FactorSustraendoUt de TODOS los conceptos ISLR con
        /// sustraendo (PNR) contra la UT vigente. Las retenciones YA emitidas no se tocan.
        /// </summary>
        public async Task<int> RecalcularSustraendosIslrAsync(decimal unidadTributaria)
        {
            var conceptos = await _context.ConceptosOperacionales
                .Where(c => c.TipoOperacion == "ISLR"
                    && c.AplicaSustraendo
                    && c.TipoPersona == "PNR"
                    && c.PorcentajeRetencion > 0)
                .ToListAsync();

            foreach (var concepto in conceptos)
            {
                var pct = concepto.PorcentajeRetencion!.Value;
                concepto.MontoSustraendoBs = CatalogoIslr.CalcularSustraendo(pct, unidadTributaria);
                concepto.FactorSustraendoUt = CatalogoIslr.ObtenerFactorSustraendoUt(pct, true, concepto.TipoPersona);
            }

            if (conceptos.Count > 0)
                await _context.SaveChangesAsync();

            return conceptos.Count;
        }
    }
}
