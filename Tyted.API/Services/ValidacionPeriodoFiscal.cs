using Microsoft.EntityFrameworkCore;
using Tyted.API.Data;
using Tyted.API.Models;

namespace Tyted.API.Services;

/// <summary>
/// Validación COMPARTIDA de periodo contable para los documentos fiscales
/// (venta, resumen Z, compra, gasto). Regla «fecha ∈ periodo»: el periodo al
/// que afecta un registro lo define su FECHA y sólo puede nacer dentro de un
/// periodo ABIERTO de la empresa (integridad contable para la posterior
/// contabilización y coherencia con los Libros/Reportes, que se filtran por el
/// rango de fechas del periodo).
/// El desempate a igual fecha prefiere el subperiodo MENSUAL sobre el ANUAL
/// (mismo criterio que PeriodoContableService.CerrarPeriodoAsync) de forma
/// determinista (luego por Id), para que el asiento caiga siempre en el
/// periodo que espera el usuario.
/// </summary>
public static class ValidacionPeriodoFiscal
{
    /// <summary>
    /// Periodo ABIERTO de la empresa que contiene la fecha; null si no existe.
    /// A igual fecha se prefiere el subperiodo mensual (desempate determinista).
    /// </summary>
    public static async Task<PeriodoContable?> BuscarPeriodoAbiertoAsync(
        this TytedContext contexto, int empresaId, DateTime fecha)
    {
        var dia = fecha.Date;
        return await contexto.PeriodosContables
            .AsNoTracking()
            .Where(p => p.EmpresaId == empresaId
                && p.FechaInicio.Date <= dia
                && p.FechaFin.Date >= dia
                && !p.Cerrado
                && p.Estado != "Cerrado")
            .OrderBy(p => p.TipoPeriodo == "Mensual" ? 0 : 1)
            .ThenBy(p => p.Id)
            .FirstOrDefaultAsync();
    }

    /// <summary>
    /// Valida que la fecha del documento caiga en un periodo ABIERTO de la
    /// empresa. Lanza InvalidOperationException (→ HTTP 400) con mensaje claro
    /// si no existe tal periodo: sin periodo no se contabilizaría el documento.
    /// </summary>
    public static async Task<PeriodoContable> ValidarPeriodoAbiertoParaDocumentoAsync(
        this TytedContext contexto, int empresaId, DateTime fecha, string documento)
    {
        var periodo = await contexto.BuscarPeriodoAbiertoAsync(empresaId, fecha);
        return periodo ?? throw new InvalidOperationException(
            $"No hay un periodo contable ABIERTO de la empresa {empresaId} que contenga la fecha {fecha:dd/MM/yyyy} del {documento}. " +
            "Cree o abra el periodo contable que va a afectar este registro antes de guardarlo.");
    }

    /// <summary>
    /// Resuelve el periodo de IMPUTACIÓN de un documento fiscal (Art. 33/35 LIVA
    /// y Art. 75 PA 0071): si viene PeriodoFiscalId (selector del formulario) se
    /// valida que exista, pertenezca a la empresa y esté ABIERTO; si no viene
    /// (registro legado), se cae en el periodo abierto que contiene la fecha de
    /// EMISIÓN. La emisión y la imputación son dimensiones independientes: la
    /// emisión imprime la columna «Fecha Documento» y la imputación define el
    /// libro/Forma 30/asiento contable.
    /// </summary>
    public static async Task<PeriodoContable> ResolverPeriodoImputacionAsync(
        this TytedContext contexto, int empresaId, int? periodoFiscalId, DateTime fechaEmision, string documento)
    {
        if (periodoFiscalId.HasValue)
        {
            var periodo = await contexto.PeriodosContables
                .AsNoTracking()
                .FirstOrDefaultAsync(p => p.Id == periodoFiscalId.Value && p.EmpresaId == empresaId);

            if (periodo == null)
                throw new InvalidOperationException(
                    $"El periodo de imputación {periodoFiscalId.Value} no existe o no pertenece a la empresa {empresaId}.");

            if (periodo.Cerrado || String.Equals(periodo.Estado, "Cerrado", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException(
                    $"El periodo de imputación «{periodo.Nombre}» está CERRADO. Elija un periodo ABIERTO (o ábralo en Configuración).");

            return periodo;
        }

        // Fallback legado: periodo abierto que contiene la fecha de emisión.
        return await contexto.ValidarPeriodoAbiertoParaDocumentoAsync(empresaId, fechaEmision, documento);
    }

    /// <summary>
    /// Fecha contable dentro de un periodo: devuelve la propia fecha si cae
    /// dentro del rango; si no, el primer día del periodo (nunca una fecha
    /// fuera del periodo de imputación).</summary>
    public static DateTime FechaDentroDelPeriodo(DateTime fecha, PeriodoContable periodo)
    {
        var dia = fecha.Date;
        return (dia >= periodo.FechaInicio.Date && dia <= periodo.FechaFin.Date)
            ? dia
            : periodo.FechaInicio.Date;
    }

    /// <summary>
    /// Resuelve el periodo destino al editar la fecha o periodo de imputación de un
    /// documento fiscal (compra o gasto), asegurando que ni el periodo actual ni el
    /// periodo destino estén cerrados.
    /// </summary>
    public static async Task<PeriodoContable> ResolverPeriodoParaEdicionAsync(
        this TytedContext contexto,
        int empresaId,
        int? periodoActualId,
        int? periodoSolicitadoId,
        DateTime fechaAnterior,
        DateTime nuevaFecha,
        string documento)
    {
        PeriodoContable? periodoActual = null;
        if (periodoActualId.HasValue)
        {
            periodoActual = await contexto.PeriodosContables
                .AsNoTracking()
                .FirstOrDefaultAsync(p => p.Id == periodoActualId.Value && p.EmpresaId == empresaId);

            if (periodoActual != null &&
                (periodoActual.Cerrado || string.Equals(periodoActual.Estado, "Cerrado", StringComparison.OrdinalIgnoreCase)))
            {
                throw new InvalidOperationException(
                    $"No se puede modificar la fecha del {documento} porque su periodo actual «{periodoActual.Nombre}» está CERRADO.");
            }
        }

        PeriodoContable destino;
        if (periodoSolicitadoId.HasValue)
        {
            destino = await contexto.ResolverPeriodoImputacionAsync(
                empresaId, periodoSolicitadoId.Value, nuevaFecha, documento);
        }
        else if (periodoActual != null)
        {
            var diaNuevo = nuevaFecha.Date;
            var caeEnActual = diaNuevo >= periodoActual.FechaInicio.Date && diaNuevo <= periodoActual.FechaFin.Date;
            var eraDiferidoArt33 = fechaAnterior.Date < periodoActual.FechaInicio.Date && diaNuevo <= periodoActual.FechaFin.Date;
            destino = (caeEnActual || eraDiferidoArt33)
                ? periodoActual
                : await contexto.ValidarPeriodoAbiertoParaDocumentoAsync(empresaId, nuevaFecha, documento);
        }
        else
        {
            destino = await contexto.ValidarPeriodoAbiertoParaDocumentoAsync(empresaId, nuevaFecha, documento);
        }

        if (nuevaFecha.Date > destino.FechaFin.Date)
        {
            throw new InvalidOperationException(
                $"La fecha de emisión {nuevaFecha:dd/MM/yyyy} es posterior al cierre del periodo de imputación «{destino.Nombre}».");
        }

        return destino;
    }
}
