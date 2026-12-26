#nullable enable
using Microsoft.EntityFrameworkCore;
using Tyted.API.Data;
using Tyted.API.Models;

namespace Tyted.API.Helpers;

/// <summary>
/// Resuelve o crea de forma idempotente y segura ante concurrencia el registro
/// de Cliente Eventual (V000000000 / RIF) para una empresa dada.
/// </summary>
public static class ClienteEventualHelper
{
    public const string RifCanonicoEventual = "V000000000";
    public const string NombreEventualDefecto = "CLIENTE EVENTUAL";
    public const string TipoIdentificacionDefecto = "RIF";

    public static async Task<Cliente> ObtenerOAsegurarClienteEventualAsync(
        TytedContext context,
        int empresaId,
        CancellationToken ct = default)
    {
        if (empresaId <= 0)
            throw new InvalidOperationException("EmpresaId es obligatorio para resolver el cliente eventual.");

        var existente = await BuscarExistenteAsync(context, empresaId, ct);
        if (existente != null)
        {
            if (string.IsNullOrWhiteSpace(existente.Rif))
            {
                var tracked = await context.Clientes.FirstOrDefaultAsync(c => c.Id == existente.Id, ct);
                if (tracked != null && string.IsNullOrWhiteSpace(tracked.Rif))
                {
                    var rifEnUso = await context.Clientes.AsNoTracking()
                        .AnyAsync(c => c.EmpresaId == empresaId && c.Id != tracked.Id && c.Rif == RifCanonicoEventual, ct);
                    if (!rifEnUso)
                    {
                        tracked.Rif = RifCanonicoEventual;
                        if (string.IsNullOrWhiteSpace(tracked.TipoIdentificacion))
                            tracked.TipoIdentificacion = TipoIdentificacionDefecto;
                        await context.SaveChangesAsync(ct);
                        return tracked;
                    }
                }
            }
            return existente;
        }

        var nuevo = new Cliente
        {
            EmpresaId = empresaId,
            Nombre = NombreEventualDefecto,
            Rif = RifCanonicoEventual,
            TipoIdentificacion = TipoIdentificacionDefecto,
            Direccion = "CIUDAD"
        };

        const string savepointName = "sp_cliente_eventual";
        var tx = context.Database.CurrentTransaction;
        var usarSavepoint = tx != null && tx.SupportsSavepoints;

        if (usarSavepoint)
            await tx!.CreateSavepointAsync(savepointName, ct);

        try
        {
            context.Clientes.Add(nuevo);
            await context.SaveChangesAsync(ct);
            if (usarSavepoint)
                await tx!.ReleaseSavepointAsync(savepointName, ct);
            return nuevo;
        }
        catch (DbUpdateException)
        {
            if (usarSavepoint)
                await tx!.RollbackToSavepointAsync(savepointName, ct);

            context.Entry(nuevo).State = EntityState.Detached;

            var concurrente = await BuscarExistenteAsync(context, empresaId, ct);
            if (concurrente != null)
                return concurrente;

            throw;
        }
    }

    private static async Task<Cliente?> BuscarExistenteAsync(
        TytedContext context,
        int empresaId,
        CancellationToken ct)
    {
        var candidatos = await context.Clientes
            .AsNoTracking()
            .Where(c => c.EmpresaId == empresaId
                && ((c.Rif != null && (c.Rif.Contains("00000000")
                        || c.Rif.Replace("-", "").Replace(".", "").Replace(" ", "").ToUpper() == RifCanonicoEventual))
                    || c.Nombre.ToUpper().Contains("EVENTUAL")
                    || c.Nombre.ToUpper().Contains("CONSUMIDOR FINAL")))
            .OrderBy(c => c.Id)
            .ToListAsync(ct);

        if (candidatos.Count == 0)
            return null;

        return candidatos
            .OrderByDescending(c => IdentificacionFiscalHelper.LimpiarParaComparacion(c.Rif) == RifCanonicoEventual)
            .ThenByDescending(c => IdentificacionFiscalHelper.NormalizarTextoMaestro(c.Nombre).Contains("EVENTUAL", StringComparison.Ordinal))
            .ThenByDescending(c => IdentificacionFiscalHelper.NormalizarTextoMaestro(c.Nombre).Contains("CONSUMIDOR FINAL", StringComparison.Ordinal))
            .ThenBy(c => c.Id)
            .First();
    }
}
