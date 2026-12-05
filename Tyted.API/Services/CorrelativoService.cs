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

        public async Task<string> GenerarSiguienteNumeroVenta(int empresaId)
        {
            var numerosFactura = await _context.Ventas
                .Where(v => v.EmpresaId == empresaId)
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