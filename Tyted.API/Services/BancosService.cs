using Microsoft.EntityFrameworkCore;
using Tyted.API.Data;
using Tyted.API.Models;

namespace Tyted.API.Services;

/// <summary>
/// Servicio de gestión bancaria y conciliación bancaria.
/// Registra movimientos auxiliares en cuentas bancarias (VES o USD/Zelle)
/// vinculadas a cuentas contables 1.1.1.*, y gestiona extractos y cruces.
/// </summary>
public class BancosService
{
    private readonly TytedContext _context;

    public BancosService(TytedContext context)
    {
        _context = context;
    }

    /// <summary>
    /// Registra un movimiento en el libro auxiliar del banco si existe una
    /// CuentaBancaria activa asociada a `cuentaBancariaId` o a `cuentaContableId`.
    /// Cuando no hay cuenta bancaria vinculada (p. ej. caja física), no hace nada.
    /// </summary>
    public async Task<MovimientoBancario?> RegistrarMovimientoAutomaticoAsync(
        int empresaId,
        int? cuentaBancariaId,
        int? cuentaContableId,
        int? asientoContableId,
        DateTime fecha,
        string tipo,
        string tipoMovimiento,
        string? referencia,
        string concepto,
        string origenModulo,
        int? origenId,
        decimal montoBs,
        decimal tasaDeCambio,
        decimal? montoEnMonedaNativa = null,
        bool saveChanges = false)
    {
        if (empresaId <= 0 || montoBs <= 0.005m) return null;

        CuentaBancaria? banco = null;
        if (cuentaBancariaId.HasValue && cuentaBancariaId.Value > 0)
        {
            banco = await _context.CuentasBancarias
                .AsNoTracking()
                .FirstOrDefaultAsync(b => b.Id == cuentaBancariaId.Value
                    && b.EmpresaId == empresaId
                    && b.Activa);
        }

        if (banco == null && cuentaContableId.HasValue && cuentaContableId.Value > 0)
        {
            banco = await _context.CuentasBancarias
                .AsNoTracking()
                .FirstOrDefaultAsync(b => b.CuentaContableId == cuentaContableId.Value
                    && b.EmpresaId == empresaId
                    && b.Activa);
        }

        if (banco == null) return null;

        var tasa = tasaDeCambio > 0m ? tasaDeCambio : 1m;
        decimal montoCuenta;
        if (montoEnMonedaNativa.HasValue && montoEnMonedaNativa.Value > 0m)
        {
            montoCuenta = Math.Round(montoEnMonedaNativa.Value, 2, MidpointRounding.AwayFromZero);
        }
        else if (string.Equals(banco.Moneda, "USD", StringComparison.OrdinalIgnoreCase))
        {
            montoCuenta = Math.Round(montoBs / tasa, 2, MidpointRounding.AwayFromZero);
        }
        else
        {
            montoCuenta = Math.Round(montoBs, 2, MidpointRounding.AwayFromZero);
        }

        var mov = new MovimientoBancario
        {
            EmpresaId = empresaId,
            CuentaBancariaId = banco.Id,
            AsientoContableId = asientoContableId,
            Fecha = fecha,
            Tipo = tipo,
            TipoMovimiento = tipoMovimiento,
            Referencia = string.IsNullOrWhiteSpace(referencia) ? null : referencia.Trim(),
            Concepto = concepto.Length > 300 ? concepto[..300] : concepto,
            OrigenModulo = origenModulo,
            OrigenId = origenId,
            MontoMonedaCuenta = montoCuenta,
            TasaDeCambio = tasa,
            MontoBs = Math.Round(montoBs, 2, MidpointRounding.AwayFromZero),
            EstadoConciliacion = "PENDIENTE"
        };

        _context.MovimientosBancarios.Add(mov);
        if (saveChanges)
            await _context.SaveChangesAsync();

        return mov;
    }

    /// <summary>
    /// Calcula el saldo actual en libros auxiliares de una cuenta bancaria
    /// (SaldoInicial + ingresos - egresos no anulados) hasta una fecha dada.
    /// </summary>
    public async Task<(decimal SaldoLibros, decimal PendientesIngresos, decimal PendientesEgresos)> CalcularSaldoCuentaAsync(
        int empresaId,
        int cuentaBancariaId,
        DateTime? fechaHasta = null)
    {
        var banco = await _context.CuentasBancarias
            .AsNoTracking()
            .FirstOrDefaultAsync(b => b.Id == cuentaBancariaId && b.EmpresaId == empresaId)
            ?? throw new InvalidOperationException("La cuenta bancaria no existe en esta empresa.");

        var query = _context.MovimientosBancarios
            .AsNoTracking()
            .Where(m => m.EmpresaId == empresaId
                && m.CuentaBancariaId == cuentaBancariaId
                && m.EstadoConciliacion != "ANULADO");

        if (fechaHasta.HasValue)
        {
            var fin = fechaHasta.Value.Date.AddDays(1);
            query = query.Where(m => m.Fecha < fin);
        }

        var movs = await query.ToListAsync();
        var ingresos = movs.Where(m => m.Tipo == "INGRESO").Sum(m => m.MontoMonedaCuenta);
        var egresos = movs.Where(m => m.Tipo == "EGRESO").Sum(m => m.MontoMonedaCuenta);

        var pendientesIn = movs
            .Where(m => m.Tipo == "INGRESO" && m.EstadoConciliacion == "PENDIENTE")
            .Sum(m => m.MontoMonedaCuenta);
        var pendientesOut = movs
            .Where(m => m.Tipo == "EGRESO" && m.EstadoConciliacion == "PENDIENTE")
            .Sum(m => m.MontoMonedaCuenta);

        return (
            Math.Round(banco.SaldoInicial + ingresos - egresos, 2),
            Math.Round(pendientesIn, 2),
            Math.Round(pendientesOut, 2)
        );
    }
}
