using Microsoft.EntityFrameworkCore;
using Tyted.API.Data;

namespace Tyted.API.Services
{
    public class CorrelativoService
    {
        private readonly TytedContext _context;

        public CorrelativoService(TytedContext context)
        {
            _context = context;
        }

        public Task<string> GenerarSiguienteNumeroVenta(int empresaId, string? origen = null)
            => GenerarSiguienteNumeroDocumento(empresaId, "FAC", origen);

        public async Task<string> GenerarSiguienteNumeroNoFiscal(int empresaId)
        {
            var numeros = await _context.Ventas
                .AsNoTracking()
                .Where(v => v.EmpresaId == empresaId
                    && (!v.EsDocumentoFiscal
                        || v.FormatoEmision == "TICKET_NO_FISCAL"
                        || v.NumeroFactura.StartsWith("NF-")))
                .Select(v => v.NumeroFactura)
                .ToListAsync();

            var ultimo = numeros
                .Select(n =>
                {
                    if (string.IsNullOrWhiteSpace(n)) return 0;
                    var s = n.Trim();
                    if (s.StartsWith("NF-", StringComparison.OrdinalIgnoreCase))
                        s = s[3..];
                    return int.TryParse(s, out var val) ? val : 0;
                })
                .DefaultIfEmpty(0)
                .Max();

            return $"NF-{(ultimo + 1):D8}";
        }

        public async Task<string> GenerarSiguienteNumeroDocumento(
            int empresaId,
            string tipoDocumento = "FAC",
            string? origen = null)
        {
            var tipoNorm = string.IsNullOrWhiteSpace(tipoDocumento)
                ? "FAC"
                : tipoDocumento.Trim().ToUpperInvariant();

            var query = _context.Ventas
                .Where(v => v.EmpresaId == empresaId
                    && v.EsDocumentoFiscal
                    && v.FormatoEmision != "TICKET_NO_FISCAL"
                    && (v.TipoDocumento == tipoNorm
                        || (tipoNorm == "FAC" && (v.TipoDocumento == null || v.TipoDocumento == ""))));

            if (!string.IsNullOrWhiteSpace(origen))
                query = query.Where(v => v.Origen == origen);

            var numerosFactura = await query
                .Select(v => v.NumeroFactura)
                .ToListAsync();

            var ultimoNumero = numerosFactura
                .Select(numero => int.TryParse(numero, out var valor) ? valor : 0)
                .DefaultIfEmpty(0)
                .Max();
            var siguienteNumero = ultimoNumero + 1;

            // Retornamos el número formateado con 6 ceros a la izquierda
            return siguienteNumero.ToString("D6"); // Resultado: "000001"
        }
    }
}
