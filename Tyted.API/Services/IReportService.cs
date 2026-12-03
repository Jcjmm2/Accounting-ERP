using Microsoft.EntityFrameworkCore;
using Tyted.API.Data;

namespace Tyted.API.Services
{
    public interface IReportService
    {
        Task<byte[]> GenerarExcelMargenesAsync(int empresaId);
        Task<byte[]> GenerarPdfCierreCajaAsync(DateTime fecha, int empresaId);
        Task<byte[]> GenerarExcelInventarioValoradoAsync(int empresaId);
    }
}