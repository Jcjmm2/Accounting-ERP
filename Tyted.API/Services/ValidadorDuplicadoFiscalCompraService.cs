#nullable enable
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Tyted.API.Data;

namespace Tyted.API.Services;

/// <summary>
/// Excepción tipada para colisiones de facturas duplicadas (HTTP 409 Conflict).
/// </summary>
public class DuplicadoFiscalException : InvalidOperationException
{
    public bool EsAlertaMismoNumeroDistintoControl { get; }
    public ResultadoVerificacionDuplicadoFiscal? Detalle { get; }

    public DuplicadoFiscalException(
        string message,
        bool esAlertaMismoNumeroDistintoControl = false,
        ResultadoVerificacionDuplicadoFiscal? detalle = null)
        : base(message)
    {
        EsAlertaMismoNumeroDistintoControl = esAlertaMismoNumeroDistintoControl;
        Detalle = detalle;
    }
}

public class ResultadoVerificacionDuplicadoFiscal
{
    public bool ExisteExacto { get; set; }
    public bool EsAlertaMismoNumeroDistintoControl { get; set; }
    public string? Origen { get; set; }
    public int? Id { get; set; }
    public DateTime? Fecha { get; set; }
    public decimal? TotalBs { get; set; }
    public string? NumeroFactura { get; set; }
    public string? NumeroControl { get; set; }
    public string? Mensaje { get; set; }
}

/// <summary>
/// Validador cruzado de facturas duplicadas en el Libro de Compras (Compras + Gastos)
/// para todos los periodos de la misma empresa, respetando seriales de máquina fiscal.
/// </summary>
public class ValidadorDuplicadoFiscalCompraService
{
    private static readonly Regex FormaLibreControlRegex = new(@"^\d{2}-\d+$", RegexOptions.Compiled);
    private readonly TytedContext _context;

    public ValidadorDuplicadoFiscalCompraService(TytedContext context)
    {
        _context = context;
    }

    public static string NormalizarDocumento(string? valor)
        => string.IsNullOrWhiteSpace(valor) ? string.Empty : valor.Trim().ToUpperInvariant();

    public static string? NormalizarDocumentoNullable(string? valor)
        => string.IsNullOrWhiteSpace(valor) ? null : valor.Trim().ToUpperInvariant();

    public static string NormalizarTipoTransaccion(string? tipo)
    {
        var t = string.IsNullOrWhiteSpace(tipo) ? "01" : tipo.Trim().ToUpperInvariant();
        return t is "01" or "02" or "03" ? t : "01";
    }

    public static string NormalizarRif(string? rif)
    {
        if (string.IsNullOrWhiteSpace(rif)) return string.Empty;
        return new string(rif.Where(c => !char.IsWhiteSpace(c) && c != '-' && c != '.').ToArray())
            .ToUpperInvariant();
    }

    public static bool EsControlFormaLibre(string? numeroControlNormalizado)
        => !string.IsNullOrEmpty(numeroControlNormalizado)
           && FormaLibreControlRegex.IsMatch(numeroControlNormalizado);

    public async Task<ResultadoVerificacionDuplicadoFiscal> VerificarAsync(
        int empresaId,
        int? codigoProv,
        string? numeroFactura,
        string? numeroControl,
        string? tipoTransaccion,
        int? excluirId = null,
        string? excluirOrigen = null)
    {
        var vacio = new ResultadoVerificacionDuplicadoFiscal();
        if (empresaId <= 0 || !codigoProv.HasValue || codigoProv.Value <= 0)
            return vacio;

        var numFactNorm = NormalizarDocumento(numeroFactura);
        var numCtrlNorm = NormalizarDocumento(numeroControl);
        var tipoNorm = NormalizarTipoTransaccion(tipoTransaccion);

        if (string.IsNullOrEmpty(numFactNorm) && !EsControlFormaLibre(numCtrlNorm))
            return vacio;

        var proveedoresEmpresa = await _context.Proveedores
            .AsNoTracking()
            .Where(p => p.EmpresaId == empresaId)
            .Select(p => new { p.CodigoProv, p.Razonsocial, p.RIF })
            .ToListAsync();

        var provActual = proveedoresEmpresa.FirstOrDefault(p => p.CodigoProv == codigoProv.Value);
        if (provActual is null)
            return vacio;

        var rifNorm = NormalizarRif(provActual.RIF);
        var codigosEquivalentes = new HashSet<int> { codigoProv.Value };
        if (!string.IsNullOrEmpty(rifNorm))
        {
            foreach (var p in proveedoresEmpresa)
            {
                if (NormalizarRif(p.RIF) == rifNorm)
                    codigosEquivalentes.Add(p.CodigoProv);
            }
        }

        var razonSocial = string.IsNullOrWhiteSpace(provActual.Razonsocial)
            ? $"Proveedor #{provActual.CodigoProv}"
            : provActual.Razonsocial.Trim();
        var rifDisplay = string.IsNullOrWhiteSpace(provActual.RIF)
            ? "S/RIF"
            : provActual.RIF.Trim().ToUpperInvariant();

        bool excluirCompra = excluirId.HasValue
            && string.Equals(excluirOrigen, "COMPRA", StringComparison.OrdinalIgnoreCase);
        bool excluirGasto = excluirId.HasValue
            && string.Equals(excluirOrigen, "GASTO", StringComparison.OrdinalIgnoreCase);

        var comprasRaw = await _context.Compras
            .AsNoTracking()
            .Where(c => c.EmpresaId == empresaId
                && !c.IsAnulada
                && c.CodigoProv.HasValue
                && codigosEquivalentes.Contains(c.CodigoProv.Value)
                && (!excluirCompra || c.Id != excluirId!.Value))
            .Select(c => new
            {
                Origen = "Compra",
                c.Id,
                Fecha = c.FechaCompra,
                TotalBs = c.TotalMonedaExt,
                c.NumeroFactura,
                c.NumeroControl,
                c.TipoTransaccion
            })
            .ToListAsync();

        var gastosRaw = await _context.Gastos
            .AsNoTracking()
            .Where(g => g.EmpresaId == empresaId
                && !g.IsAnulada
                && g.CodigoProv.HasValue
                && codigosEquivalentes.Contains(g.CodigoProv.Value)
                && (!excluirGasto || g.Id != excluirId!.Value))
            .Select(g => new
            {
                Origen = "Gasto",
                g.Id,
                g.Fecha,
                TotalBs = g.TotalMonedaExt,
                g.NumeroFactura,
                g.NumeroControl,
                g.TipoTransaccion
            })
            .ToListAsync();

        var candidatos = comprasRaw.Concat(gastosRaw)
            .Select(x => new
            {
                x.Origen,
                x.Id,
                x.Fecha,
                x.TotalBs,
                NumeroFactura = NormalizarDocumento(x.NumeroFactura),
                NumeroControl = NormalizarDocumento(x.NumeroControl),
                TipoTransaccion = NormalizarTipoTransaccion(x.TipoTransaccion)
            })
            .ToList();

        // 1. Bloqueo duro: duplicado exacto (mismo proveedor, tipo, factura y control — o ambos controles vacíos)
        if (!string.IsNullOrEmpty(numFactNorm))
        {
            var exacto = candidatos.FirstOrDefault(c =>
                c.TipoTransaccion == tipoNorm
                && c.NumeroFactura == numFactNorm
                && c.NumeroControl == numCtrlNorm);

            if (exacto is not null)
            {
                var ctrlTexto = string.IsNullOrEmpty(exacto.NumeroControl) ? "S/N" : exacto.NumeroControl;
                return new ResultadoVerificacionDuplicadoFiscal
                {
                    ExisteExacto = true,
                    Origen = exacto.Origen,
                    Id = exacto.Id,
                    Fecha = exacto.Fecha,
                    TotalBs = exacto.TotalBs,
                    NumeroFactura = exacto.NumeroFactura,
                    NumeroControl = ctrlTexto,
                    Mensaje = FormatearMensajeDuplicado(razonSocial, rifDisplay, exacto.NumeroFactura, ctrlTexto, exacto.Origen, exacto.Fecha, exacto.TotalBs, exacto.Id)
                };
            }
        }

        // 2. Bloqueo duro: N° Control preimpreso Forma Libre (XX-NNNNNN) repetido para el mismo proveedor
        if (EsControlFormaLibre(numCtrlNorm))
        {
            var controlRepetido = candidatos.FirstOrDefault(c => c.NumeroControl == numCtrlNorm);
            if (controlRepetido is not null)
            {
                var factTexto = string.IsNullOrEmpty(controlRepetido.NumeroFactura) ? "S/N" : controlRepetido.NumeroFactura;
                return new ResultadoVerificacionDuplicadoFiscal
                {
                    ExisteExacto = true,
                    Origen = controlRepetido.Origen,
                    Id = controlRepetido.Id,
                    Fecha = controlRepetido.Fecha,
                    TotalBs = controlRepetido.TotalBs,
                    NumeroFactura = factTexto,
                    NumeroControl = controlRepetido.NumeroControl,
                    Mensaje = FormatearMensajeDuplicado(razonSocial, rifDisplay, factTexto, controlRepetido.NumeroControl, controlRepetido.Origen, controlRepetido.Fecha, controlRepetido.TotalBs, controlRepetido.Id)
                };
            }
        }

        // 3. Advertencia controlable: mismo N° Factura con distinto serial no-Forma-Libre (ej. distinta caja/máquina fiscal)
        if (!string.IsNullOrEmpty(numFactNorm))
        {
            var otraMaquina = candidatos.FirstOrDefault(c =>
                c.TipoTransaccion == tipoNorm
                && c.NumeroFactura == numFactNorm
                && c.NumeroControl != numCtrlNorm);

            if (otraMaquina is not null)
            {
                var ctrlTexto = string.IsNullOrEmpty(otraMaquina.NumeroControl) ? "S/N" : otraMaquina.NumeroControl;
                return new ResultadoVerificacionDuplicadoFiscal
                {
                    ExisteExacto = false,
                    EsAlertaMismoNumeroDistintoControl = true,
                    Origen = otraMaquina.Origen,
                    Id = otraMaquina.Id,
                    Fecha = otraMaquina.Fecha,
                    TotalBs = otraMaquina.TotalBs,
                    NumeroFactura = otraMaquina.NumeroFactura,
                    NumeroControl = ctrlTexto,
                    Mensaje = $"⚠️ Posible duplicado en máquina distinta: El proveedor {razonSocial} ({rifDisplay}) ya tiene registrada la factura N° {otraMaquina.NumeroFactura} con otro N° Control ({ctrlTexto}) en {otraMaquina.Origen} el {otraMaquina.Fecha:dd/MM/yyyy} por Bs. {otraMaquina.TotalBs:N2} (ID #{otraMaquina.Id}). Confirme si corresponde a otra caja o serial fiscal distinto."
                };
            }
        }

        return vacio;
    }

    public async Task ValidarYArrojarSiDuplicadoAsync(
        int empresaId,
        int? codigoProv,
        string? numeroFactura,
        string? numeroControl,
        string? tipoTransaccion,
        bool confirmarDuplicadoMaquinaDistinta = false,
        int? excluirId = null,
        string? excluirOrigen = null)
    {
        var resultado = await VerificarAsync(
            empresaId,
            codigoProv,
            numeroFactura,
            numeroControl,
            tipoTransaccion,
            excluirId,
            excluirOrigen);

        if (resultado.ExisteExacto)
            throw new DuplicadoFiscalException(resultado.Mensaje!, false, resultado);

        if (resultado.EsAlertaMismoNumeroDistintoControl && !confirmarDuplicadoMaquinaDistinta)
            throw new DuplicadoFiscalException(resultado.Mensaje!, true, resultado);
    }

    public static bool EsViolacionIndiceUnicoPostgres(Exception ex)
    {
        for (var cur = ex; cur != null; cur = cur.InnerException)
        {
            if (cur.GetType().Name == "PostgresException")
            {
                var sqlState = cur.GetType().GetProperty("SqlState")?.GetValue(cur)?.ToString();
                if (sqlState == "23505") return true;
            }
            if (cur.Message.Contains("23505", StringComparison.OrdinalIgnoreCase)
                || cur.Message.Contains("IX_Compras_Unico_Factura_Fiscal", StringComparison.OrdinalIgnoreCase)
                || cur.Message.Contains("IX_Gastos_Unico_Factura_Fiscal", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }
        return false;
    }

    private static string FormatearMensajeDuplicado(
        string razonSocial,
        string rif,
        string numeroFactura,
        string numeroControl,
        string origen,
        DateTime fecha,
        decimal totalBs,
        int id)
        => $"⛔ Factura duplicada: El proveedor {razonSocial} ({rif}) ya tiene registrada la factura N° {numeroFactura} (Control: {numeroControl}) en {origen} con fecha {fecha:dd/MM/yyyy} por Bs. {totalBs:N2} (ID #{id}).";
}
