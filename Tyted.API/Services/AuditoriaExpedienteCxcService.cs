using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Tyted.API.Data;
using Tyted.API.Models;
using Tyted.API.Models.DTOs;

#nullable enable

namespace Tyted.API.Services
{
    /// <summary>
    /// Servicio de auditoría cronológica de expedientes clínicos (ERP_CLINICA) y
    /// estado de cuenta comercial (ERP_COMERCIAL): enlaza nacimiento de Historia Clínica,
    /// cambios/fusiones de cédula, anticipos, facturas (distinguiendo Paciente vs Pagador),
    /// notas de crédito/débito, pagos en caja, CxC, abonos, retenciones de IVA y Cashea.
    /// </summary>
    public class AuditoriaExpedienteCxcService
    {
        private readonly TytedContext _context;
        private readonly EmpresaAccessService _access;

        public AuditoriaExpedienteCxcService(TytedContext context, EmpresaAccessService access)
        {
            _context = context;
            _access = access;
        }

        private async Task<Empresa> ValidarEmpresaPermitidaAsync(int empresaId)
        {
            var empresa = await _context.Empresa
                .AsNoTracking()
                .FirstOrDefaultAsync(e => e.Id == empresaId)
                ?? throw new InvalidOperationException("La empresa indicada no existe.");

            var perfil = (empresa.TipoPerfil ?? string.Empty).Trim().ToUpperInvariant();
            if (perfil != "ERP_CLINICA" && perfil != "ERP_COMERCIAL")
                throw new InvalidOperationException("La auditoría de expedientes y cobranzas solo aplica para empresas ERP_CLINICA y ERP_COMERCIAL.");

            return empresa;
        }

        public async Task<List<AuditoriaBusquedaResultadoDto>> BuscarObjetivosAsync(
            int empresaId,
            string? modo,
            string? termino)
        {
            var empresa = await ValidarEmpresaPermitidaAsync(empresaId);
            var perfil = (empresa.TipoPerfil ?? string.Empty).Trim().ToUpperInvariant();
            var modoNorm = string.Equals(modo?.Trim(), "PAGADOR", StringComparison.OrdinalIgnoreCase)
                ? "PAGADOR"
                : (perfil == "ERP_CLINICA" ? "HISTORIA" : "PAGADOR");

            if (modoNorm == "HISTORIA" && perfil != "ERP_CLINICA")
                modoNorm = "PAGADOR";

            var term = (termino ?? string.Empty).Trim().ToUpperInvariant();

            if (modoNorm == "HISTORIA")
            {
                var qHc = _context.HistoriasClinicas
                    .AsNoTracking()
                    .Where(h => h.EmpresaId == empresaId);

                if (!string.IsNullOrEmpty(term))
                {
                    var termLimpio = term.Replace("-", "").Replace(" ", "");
                    qHc = qHc.Where(h =>
                        h.NumeroHistoria.ToUpper().Contains(term)
                        || (h.CedulaPrincipal != null && (h.CedulaPrincipal.ToUpper().Contains(term) || h.CedulaPrincipal.ToUpper().Replace("-", "").Contains(termLimpio)))
                        || h.NombrePaciente.ToUpper().Contains(term));
                }

                var historias = await qHc
                    .OrderByDescending(h => h.Activa)
                    .ThenByDescending(h => h.CorrelativoNumerico)
                    .ThenByDescending(h => h.Id)
                    .Take(25)
                    .ToListAsync();

                var hcIds = historias.Select(h => h.Id).ToList();
                var clientesTitulares = hcIds.Count > 0
                    ? await _context.Clientes
                        .AsNoTracking()
                        .Where(c => c.EmpresaId == empresaId && c.HistoriaClinicaId.HasValue && hcIds.Contains(c.HistoriaClinicaId.Value))
                        .ToListAsync()
                    : new List<Cliente>();

                var titularPorHc = clientesTitulares
                    .GroupBy(c => c.HistoriaClinicaId!.Value)
                    .ToDictionary(g => g.Key, g => g.First());

                var clienteIds = clientesTitulares.Select(c => c.Id).Distinct().ToList();
                var hcsTexto = historias.Select(h => h.NumeroHistoria).Distinct().ToList();

                var ventasHc = (clienteIds.Count > 0 || hcsTexto.Count > 0)
                    ? await _context.Ventas
                        .AsNoTracking()
                        .Where(v => v.EmpresaId == empresaId
                            && v.TipoDocumento == "FAC"
                            && !v.IsAnulada
                            && ((v.PacienteId.HasValue && clienteIds.Contains(v.PacienteId.Value))
                                || clienteIds.Contains(v.ClienteId)
                                || (v.CedulaHistoria != null && hcsTexto.Contains(v.CedulaHistoria))))
                        .Select(v => new { v.VentaId, v.PacienteId, v.ClienteId, v.CedulaHistoria })
                        .ToListAsync()
                    : new();

                var ventaIds = ventasHc.Select(v => v.VentaId).Distinct().ToList();
                var saldoPorVenta = ventaIds.Count > 0
                    ? await _context.CuentasPorCobrar
                        .AsNoTracking()
                        .Where(c => c.EmpresaId == empresaId
                            && c.VentaId.HasValue
                            && ventaIds.Contains(c.VentaId.Value)
                            && c.Estado != "Pagada"
                            && c.Estado != "Anulada")
                        .GroupBy(c => c.VentaId!.Value)
                        .Select(g => new { VentaId = g.Key, Saldo = g.Sum(x => x.SaldoPendienteUSD) })
                        .ToDictionaryAsync(x => x.VentaId, x => x.Saldo)
                    : new Dictionary<int, decimal>();

                return historias.Select(h =>
                {
                    titularPorHc.TryGetValue(h.Id, out var cli);
                    var ventasDeEstaHc = ventasHc.Where(v =>
                        (cli != null && (v.PacienteId == cli.Id || v.ClienteId == cli.Id))
                        || string.Equals(v.CedulaHistoria, h.NumeroHistoria, StringComparison.OrdinalIgnoreCase))
                        .Select(v => v.VentaId)
                        .Distinct()
                        .ToList();
                    var saldo = ventasDeEstaHc.Sum(vid => saldoPorVenta.TryGetValue(vid, out var s) ? s : 0m);

                    return new AuditoriaBusquedaResultadoDto
                    {
                        Modo = "HISTORIA",
                        HistoriaClinicaId = h.Id,
                        NumeroHistoria = h.NumeroHistoria,
                        ClienteId = cli?.Id,
                        Nombre = cli?.Nombre ?? h.NombrePaciente,
                        RifCedula = cli?.Rif ?? h.CedulaPrincipal,
                        TipoIdentificacion = cli?.TipoIdentificacion,
                        EsPaciente = true,
                        Activa = h.Activa,
                        FechaCreacion = h.FechaCreacion,
                        CantidadFacturas = ventasDeEstaHc.Count,
                        SaldoPendienteUSD = Math.Round(saldo, 2)
                    };
                }).ToList();
            }
            else
            {
                var qCli = _context.Clientes
                    .AsNoTracking()
                    .Where(c => c.EmpresaId == empresaId);

                if (!string.IsNullOrEmpty(term))
                {
                    var termLimpio = term.Replace("-", "").Replace(" ", "");
                    qCli = qCli.Where(c =>
                        c.Nombre.ToUpper().Contains(term)
                        || (c.Rif != null && (c.Rif.ToUpper().Contains(term) || c.Rif.ToUpper().Replace("-", "").Contains(termLimpio)))
                        || (c.NumeroHistoriaClinica != null && c.NumeroHistoriaClinica.ToUpper().Contains(term)));
                }

                var clientes = await qCli
                    .OrderBy(c => c.Nombre)
                    .Take(25)
                    .ToListAsync();

                var cliIds = clientes.Select(c => c.Id).ToList();
                var ventasPagador = cliIds.Count > 0
                    ? await _context.Ventas
                        .AsNoTracking()
                        .Where(v => v.EmpresaId == empresaId && v.TipoDocumento == "FAC" && !v.IsAnulada && cliIds.Contains(v.ClienteId))
                        .GroupBy(v => v.ClienteId)
                        .Select(g => new { ClienteId = g.Key, Cant = g.Count() })
                        .ToDictionaryAsync(x => x.ClienteId, x => x.Cant)
                    : new Dictionary<int, int>();

                var cxcPagador = cliIds.Count > 0
                    ? await _context.CuentasPorCobrar
                        .AsNoTracking()
                        .Include(c => c.Venta)
                        .Where(c => c.EmpresaId == empresaId
                            && c.Estado != "Pagada"
                            && c.Estado != "Anulada"
                            && ((c.ClienteDeudorId.HasValue && cliIds.Contains(c.ClienteDeudorId.Value))
                                || (c.Venta != null && cliIds.Contains(c.Venta.ClienteId))))
                        .Select(c => new
                        {
                            DeudorId = c.ClienteDeudorId ?? (c.Venta != null ? c.Venta.ClienteId : 0),
                            c.SaldoPendienteUSD
                        })
                        .ToListAsync()
                    : new();

                return clientes.Select(c => new AuditoriaBusquedaResultadoDto
                {
                    Modo = "PAGADOR",
                    HistoriaClinicaId = c.HistoriaClinicaId,
                    NumeroHistoria = c.NumeroHistoriaClinica,
                    ClienteId = c.Id,
                    Nombre = c.Nombre,
                    RifCedula = c.Rif,
                    TipoIdentificacion = c.TipoIdentificacion,
                    EsPaciente = c.EsPaciente,
                    Activa = true,
                    CantidadFacturas = ventasPagador.TryGetValue(c.Id, out var cant) ? cant : 0,
                    SaldoPendienteUSD = Math.Round(cxcPagador.Where(x => x.DeudorId == c.Id).Sum(x => x.SaldoPendienteUSD), 2)
                }).ToList();
            }
        }

        public async Task<AuditoriaExpedienteResponseDto> ObtenerDetalleAuditoriaAsync(
            int empresaId,
            string? modo,
            int? historiaClinicaId,
            int? clienteId)
        {
            var empresa = await ValidarEmpresaPermitidaAsync(empresaId);
            var perfil = (empresa.TipoPerfil ?? string.Empty).Trim().ToUpperInvariant();
            var modoNorm = string.Equals(modo?.Trim(), "PAGADOR", StringComparison.OrdinalIgnoreCase)
                ? "PAGADOR"
                : (perfil == "ERP_CLINICA" ? "HISTORIA" : "PAGADOR");

            if (modoNorm == "HISTORIA" && perfil != "ERP_CLINICA")
                modoNorm = "PAGADOR";

            HistoriaClinica? historia = null;
            Cliente? clienteObjetivo = null;
            var titularIds = new List<int>();

            if (modoNorm == "HISTORIA")
            {
                if (historiaClinicaId.HasValue && historiaClinicaId.Value > 0)
                {
                    historia = await _context.HistoriasClinicas
                        .AsNoTracking()
                        .FirstOrDefaultAsync(h => h.Id == historiaClinicaId.Value && h.EmpresaId == empresaId);
                }
                else if (clienteId.HasValue && clienteId.Value > 0)
                {
                    var cliTmp = await _context.Clientes
                        .AsNoTracking()
                        .FirstOrDefaultAsync(c => c.Id == clienteId.Value && c.EmpresaId == empresaId);
                    if (cliTmp?.HistoriaClinicaId != null)
                    {
                        historia = await _context.HistoriasClinicas
                            .AsNoTracking()
                            .FirstOrDefaultAsync(h => h.Id == cliTmp.HistoriaClinicaId.Value && h.EmpresaId == empresaId);
                    }
                    clienteObjetivo = cliTmp;
                }

                if (historia == null)
                    throw new InvalidOperationException("No se encontró la Historia Clínica solicitada para esta empresa.");

                var titulares = await _context.Clientes
                    .AsNoTracking()
                    .Where(c => c.EmpresaId == empresaId
                        && (c.HistoriaClinicaId == historia.Id
                            || (c.NumeroHistoriaClinica != null && c.NumeroHistoriaClinica == historia.NumeroHistoria)))
                    .ToListAsync();

                clienteObjetivo = titulares.FirstOrDefault() ?? clienteObjetivo;
                titularIds = titulares.Select(t => t.Id).Distinct().ToList();
                if (clienteObjetivo != null && !titularIds.Contains(clienteObjetivo.Id))
                    titularIds.Add(clienteObjetivo.Id);
            }
            else
            {
                if (!clienteId.HasValue || clienteId.Value <= 0)
                    throw new InvalidOperationException("Debe indicar el cliente/pagador a auditar.");

                clienteObjetivo = await _context.Clientes
                    .AsNoTracking()
                    .FirstOrDefaultAsync(c => c.Id == clienteId.Value && c.EmpresaId == empresaId)
                    ?? throw new InvalidOperationException("El cliente/pagador seleccionado no existe en esta empresa.");

                if (clienteObjetivo.HistoriaClinicaId.HasValue && perfil == "ERP_CLINICA")
                {
                    historia = await _context.HistoriasClinicas
                        .AsNoTracking()
                        .FirstOrDefaultAsync(h => h.Id == clienteObjetivo.HistoriaClinicaId.Value && h.EmpresaId == empresaId);
                }
                titularIds.Add(clienteObjetivo.Id);
            }

            // 1. Historial de identidad (HistoriaClinicaAuditoria)
            var eventosIdentidad = new List<HistoriaClinicaAuditoria>();
            if (historia != null)
            {
                eventosIdentidad = await _context.HistoriasClinicasAuditoria
                    .AsNoTracking()
                    .Where(a => a.EmpresaId == empresaId
                        && (a.HistoriaClinicaId == historia.Id
                            || a.HistoriaAnterior == historia.NumeroHistoria
                            || a.HistoriaNueva == historia.NumeroHistoria))
                    .OrderBy(a => a.Fecha)
                    .ThenBy(a => a.Id)
                    .ToListAsync();
            }

            // 2. Anticipos del expediente
            var anticiposRaw = titularIds.Count > 0
                ? await _context.AnticiposPacientes
                    .AsNoTracking()
                    .Include(a => a.CuentaBancaria)
                    .Where(a => a.EmpresaId == empresaId && titularIds.Contains(a.PacienteId))
                    .OrderBy(a => a.Fecha)
                    .ThenBy(a => a.Id)
                    .ToListAsync()
                : new List<AnticipoPaciente>();

            var anticipoIds = anticiposRaw.Select(a => a.Id).ToList();

            // 3. Ventas (Facturas, NC, ND) asociadas
            List<Venta> ventasDirectas;
            if (modoNorm == "HISTORIA")
            {
                var hcNum = historia!.NumeroHistoria;
                ventasDirectas = await _context.Ventas
                    .AsNoTracking()
                    .Include(v => v.Cliente)
                    .Include(v => v.Pagos)
                    .Where(v => v.EmpresaId == empresaId
                        && ((v.PacienteId.HasValue && titularIds.Contains(v.PacienteId.Value))
                            || titularIds.Contains(v.ClienteId)
                            || (v.CedulaHistoria != null && v.CedulaHistoria == hcNum)))
                    .OrderBy(v => v.FechaVenta)
                    .ThenBy(v => v.VentaId)
                    .ToListAsync();
            }
            else
            {
                var cxcComoDeudorVentaIds = await _context.CuentasPorCobrar
                    .AsNoTracking()
                    .Where(c => c.EmpresaId == empresaId && c.ClienteDeudorId == clienteObjetivo!.Id && c.VentaId.HasValue)
                    .Select(c => c.VentaId!.Value)
                    .Distinct()
                    .ToListAsync();

                ventasDirectas = await _context.Ventas
                    .AsNoTracking()
                    .Include(v => v.Cliente)
                    .Include(v => v.Pagos)
                    .Where(v => v.EmpresaId == empresaId
                        && (v.ClienteId == clienteObjetivo!.Id || cxcComoDeudorVentaIds.Contains(v.VentaId)))
                    .OrderBy(v => v.FechaVenta)
                    .ThenBy(v => v.VentaId)
                    .ToListAsync();
            }

            var ventasIdsBase = ventasDirectas.Select(v => v.VentaId).ToList();
            var notasRelacionadas = ventasIdsBase.Count > 0
                ? await _context.Ventas
                    .AsNoTracking()
                    .Include(v => v.Cliente)
                    .Include(v => v.Pagos)
                    .Where(v => v.EmpresaId == empresaId
                        && v.FacturaOrigenId.HasValue
                        && ventasIdsBase.Contains(v.FacturaOrigenId.Value)
                        && !ventasIdsBase.Contains(v.VentaId))
                    .ToListAsync()
                : new List<Venta>();

            var todasVentas = ventasDirectas
                .Concat(notasRelacionadas)
                .OrderBy(v => v.FechaVenta)
                .ThenBy(v => v.VentaId)
                .ToList();

            var todasVentaIds = todasVentas.Select(v => v.VentaId).Distinct().ToList();

            // 4. Aplicaciones de anticipos
            var aplicacionesAnticipo = (todasVentaIds.Count > 0 || anticipoIds.Count > 0)
                ? await _context.VentasAnticiposAplicados
                    .AsNoTracking()
                    .Include(ap => ap.AnticipoPaciente)
                    .Include(ap => ap.Venta)
                    .Where(ap => ap.EmpresaId == empresaId
                        && (todasVentaIds.Contains(ap.VentaId) || anticipoIds.Contains(ap.AnticipoPacienteId)))
                    .OrderBy(ap => ap.FechaAplicacion)
                    .ToListAsync()
                : new List<VentaAnticipoAplicado>();

            // 5. Cuentas por cobrar y Abonos
            var cxcs = (todasVentaIds.Count > 0 || modoNorm == "PAGADOR" || titularIds.Count > 0)
                ? await _context.CuentasPorCobrar
                    .AsNoTracking()
                    .Where(c => c.EmpresaId == empresaId
                        && ((c.VentaId.HasValue && todasVentaIds.Contains(c.VentaId.Value))
                            || (!c.VentaId.HasValue && c.ClienteDeudorId.HasValue && titularIds.Contains(c.ClienteDeudorId.Value))))
                    .OrderBy(c => c.FechaEmision)
                    .ThenBy(c => c.Id)
                    .ToListAsync()
                : new List<CuentaPorCobrar>();

            var cxcIds = cxcs.Select(c => c.Id).ToList();
            var abonosRaw = cxcIds.Count > 0
                ? await _context.AbonosCXC
                    .AsNoTracking()
                    .Where(a => cxcIds.Contains(a.CuentaPorCobrarId))
                    .OrderBy(a => a.FechaAbono)
                    .ThenBy(a => a.Id)
                    .ToListAsync()
                : new List<AbonoCXC>();

            var abonoIds = abonosRaw.Select(a => a.Id).ToList();

            // 6. Retenciones de IVA recibidas (vinculadas a AbonoCxcId o VentaId)
            var retencionesRaw = (abonoIds.Count > 0 || todasVentaIds.Count > 0)
                ? await _context.RetencionesIvaRecibidas
                    .AsNoTracking()
                    .Include(r => r.Detalles)
                    .Where(r => r.EmpresaId == empresaId
                        && r.Estado == "Vigente"
                        && ((r.AbonoCxcId.HasValue && abonoIds.Contains(r.AbonoCxcId.Value))
                            || r.Detalles.Any(d => d.VentaId.HasValue && todasVentaIds.Contains(d.VentaId.Value))))
                    .ToListAsync()
                : new List<RetencionIvaRecibida>();

            var retPorAbono = retencionesRaw
                .Where(r => r.AbonoCxcId.HasValue)
                .GroupBy(r => r.AbonoCxcId!.Value)
                .ToDictionary(g => g.Key, g => g.First());

            // 7. Cashea órdenes y liquidaciones por lote
            var ordenesCashea = todasVentaIds.Count > 0
                ? await _context.OrdenesCashea
                    .AsNoTracking()
                    .Where(o => o.EmpresaId == empresaId && todasVentaIds.Contains(o.VentaId))
                    .ToListAsync()
                : new List<OrdenCashea>();

            var ordenCasheaIds = ordenesCashea.Select(o => o.Id).ToList();
            var lotesDetalleCashea = ordenCasheaIds.Count > 0
                ? await _context.LotesCasheaDetalles
                    .AsNoTracking()
                    .Include(d => d.Lote)
                    .Where(d => d.OrdenCasheaId.HasValue && ordenCasheaIds.Contains(d.OrdenCasheaId.Value)
                        && d.Lote != null && d.Lote.EmpresaId == empresaId && d.Lote.Estado != "ANULADO")
                    .OrderBy(d => d.Lote!.FechaLiquidacion)
                    .ToListAsync()
                : new List<LoteCasheaDetalle>();

            // 8. Catálogos auxiliares (Bancos, Clientes referenciados como Paciente/Deudor, Tasa BCV actual)
            var bancosMap = await _context.CuentasBancarias
                .AsNoTracking()
                .Where(b => b.EmpresaId == empresaId)
                .ToDictionaryAsync(b => b.Id, b => $"{b.Banco} · {b.NumeroCuenta}");

            var extraClienteIds = new HashSet<int>();
            foreach (var v in todasVentas)
            {
                if (v.PacienteId.HasValue) extraClienteIds.Add(v.PacienteId.Value);
                extraClienteIds.Add(v.ClienteId);
            }
            foreach (var c in cxcs)
            {
                if (c.ClienteDeudorId.HasValue) extraClienteIds.Add(c.ClienteDeudorId.Value);
            }

            var clientesMap = extraClienteIds.Count > 0
                ? await _context.Clientes
                    .AsNoTracking()
                    .Where(c => c.EmpresaId == empresaId && extraClienteIds.Contains(c.Id))
                    .ToDictionaryAsync(c => c.Id)
                : new Dictionary<int, Cliente>();

            var tasaActual = await _context.TasaDeCambio
                .AsNoTracking()
                .Where(t => t.MonedaOrigen == "USD" && t.MonedaDestino == "VES" && (t.EmpresaId == empresaId || t.EmpresaId == null))
                .OrderByDescending(t => t.EmpresaId == empresaId)
                .ThenByDescending(t => t.FechaVigencia)
                .Select(t => t.Tasa)
                .FirstOrDefaultAsync();
            if (tasaActual <= 0m) tasaActual = 1m;

            // --- Armado de DTOs ---
            var respuesta = new AuditoriaExpedienteResponseDto
            {
                Modo = modoNorm,
                TipoPerfilEmpresa = perfil,
                EmpresaNombre = empresa.RazonSocial,
                EmpresaRif = empresa.RIF,
                Cabecera = new AuditoriaExpedienteCabeceraDto
                {
                    HistoriaClinicaId = historia?.Id,
                    NumeroHistoria = historia?.NumeroHistoria ?? clienteObjetivo?.NumeroHistoriaClinica,
                    FechaNacimientoHistoria = historia?.FechaCreacion,
                    HistoriaActiva = historia?.Activa ?? true,
                    ClienteId = clienteObjetivo?.Id,
                    Nombre = historia != null && modoNorm == "HISTORIA"
                        ? (clienteObjetivo?.Nombre ?? historia.NombrePaciente)
                        : (clienteObjetivo?.Nombre ?? string.Empty),
                    RifCedula = historia != null && modoNorm == "HISTORIA"
                        ? (clienteObjetivo?.Rif ?? historia.CedulaPrincipal)
                        : clienteObjetivo?.Rif,
                    TipoIdentificacion = clienteObjetivo?.TipoIdentificacion,
                    Telefono = clienteObjetivo?.Telefono ?? historia?.Telefono,
                    Email = clienteObjetivo?.Email,
                    Direccion = clienteObjetivo?.Direccion,
                    EsPaciente = clienteObjetivo?.EsPaciente ?? (historia != null)
                }
            };

            respuesta.HistorialIdentidad = eventosIdentidad.Select(a => new AuditoriaIdentidadEventoDto
            {
                Id = a.Id,
                Fecha = a.Fecha,
                TipoEvento = a.TipoEvento,
                HistoriaAnterior = a.HistoriaAnterior,
                HistoriaNueva = a.HistoriaNueva,
                CedulaAnterior = a.CedulaAnterior,
                CedulaNueva = a.CedulaNueva,
                NombreAnterior = a.NombreAnterior,
                NombreNuevo = a.NombreNuevo,
                RegistrosReasignados = a.RegistrosReasignados,
                Motivo = a.Motivo,
                UsuarioSolicitante = a.UsuarioSolicitante,
                SupervisorAutorizador = a.SupervisorAutorizador
            }).ToList();

            respuesta.Anticipos = anticiposRaw.Select(a => new AuditoriaAnticipoDto
            {
                Id = a.Id,
                Fecha = a.Fecha,
                Departamento = a.Departamento,
                MetodoPago = a.MetodoPago,
                BancoNombre = a.CuentaBancaria != null ? $"{a.CuentaBancaria.Banco} · {a.CuentaBancaria.NumeroCuenta}" : null,
                Referencia = a.Referencia,
                MontoUSD = Math.Round(a.MontoUSD, 2),
                MontoVES = Math.Round(a.MontoVES, 2),
                TasaDeCambio = a.TasaDeCambio,
                SaldoDisponibleUSD = Math.Round(a.SaldoDisponibleUSD, 2),
                Estado = a.Estado,
                Usuario = a.Usuario,
                Observacion = a.Observacion,
                LoteCasheaOrigenId = a.LoteCasheaOrigenId,
                Aplicaciones = aplicacionesAnticipo
                    .Where(ap => ap.AnticipoPacienteId == a.Id)
                    .Select(ap => new AuditoriaAnticipoAplicacionDto
                    {
                        VentaId = ap.VentaId,
                        NumeroFactura = ap.Venta?.NumeroFactura ?? $"#{ap.VentaId}",
                        FechaAplicacion = ap.FechaAplicacion,
                        MontoAplicadoUSD = Math.Round(ap.MontoAplicadoUSD, 2),
                        MontoAplicadoVES = Math.Round(ap.MontoAplicadoVES, 2)
                    }).ToList()
            }).ToList();

            var facturasPrincipales = todasVentas
                .Where(v => string.Equals(v.TipoDocumento, "FAC", StringComparison.OrdinalIgnoreCase))
                .ToList();
            var notasPorOrigen = todasVentas
                .Where(v => !string.Equals(v.TipoDocumento, "FAC", StringComparison.OrdinalIgnoreCase) && v.FacturaOrigenId.HasValue)
                .GroupBy(v => v.FacturaOrigenId!.Value)
                .ToDictionary(g => g.Key, g => g.ToList());

            var ordenPorVenta = ordenesCashea
                .GroupBy(o => o.VentaId)
                .ToDictionary(g => g.Key, g => g.First());

            var timeline = new List<AuditoriaTimelineEventoDto>();

            // Evento de nacimiento de HC en línea de tiempo
            if (historia != null)
            {
                var creacionAudit = eventosIdentidad.FirstOrDefault(e => e.TipoEvento == "CREACION");
                timeline.Add(new AuditoriaTimelineEventoDto
                {
                    Fecha = historia.FechaCreacion,
                    TipoEvento = "NACIMIENTO_HC",
                    Titulo = $"Nacimiento de Historia Clínica {historia.NumeroHistoria}",
                    Descripcion = $"Expediente creado para {historia.NombrePaciente}" + (!string.IsNullOrWhiteSpace(historia.CedulaPrincipal) ? $" ({historia.CedulaPrincipal})" : ""),
                    Referencia = historia.NumeroHistoria,
                    PacienteNombre = historia.NombrePaciente,
                    Usuario = creacionAudit?.UsuarioSolicitante ?? "Sistema",
                    Estado = historia.Activa ? "ACTIVA" : "FUSIONADA"
                });
            }

            foreach (var ev in eventosIdentidad.Where(e => e.TipoEvento != "CREACION"))
            {
                timeline.Add(new AuditoriaTimelineEventoDto
                {
                    Fecha = ev.Fecha,
                    TipoEvento = "AUDITORIA_HC",
                    Titulo = $"Identidad HC: {ev.TipoEvento}",
                    Descripcion = $"HC: {ev.HistoriaAnterior ?? "—"} → {ev.HistoriaNueva ?? "—"} | Doc: {ev.CedulaAnterior ?? "—"} → {ev.CedulaNueva ?? "—"}" + (!string.IsNullOrWhiteSpace(ev.Motivo) ? $" | {ev.Motivo}" : ""),
                    Referencia = ev.HistoriaNueva ?? ev.HistoriaAnterior,
                    PacienteNombre = ev.NombreNuevo ?? ev.NombreAnterior,
                    Usuario = ev.UsuarioSolicitante,
                    Supervisor = ev.SupervisorAutorizador,
                    Estado = ev.TipoEvento
                });
            }

            foreach (var ant in respuesta.Anticipos)
            {
                timeline.Add(new AuditoriaTimelineEventoDto
                {
                    Fecha = ant.Fecha,
                    TipoEvento = "ANTICIPO_RECIBIDO",
                    Titulo = $"Anticipo recibido ({ant.MetodoPago})",
                    Descripcion = $"{(ant.Departamento != null ? ant.Departamento + " · " : "")}{ant.BancoNombre ?? "Caja"} {(ant.Observacion ?? "")}".Trim(),
                    Referencia = ant.Referencia ?? $"ANT-{ant.Id}",
                    PacienteNombre = respuesta.Cabecera.Nombre,
                    PagadorNombre = respuesta.Cabecera.Nombre,
                    MontoUSD = ant.MontoUSD,
                    MontoBs = ant.MontoVES,
                    TasaDeCambio = ant.TasaDeCambio,
                    Usuario = ant.Usuario,
                    Estado = ant.Estado
                });
            }

            decimal sumFactUSD = 0m, sumFactBs = 0m, sumNdUSD = 0m, sumNcUSD = 0m;
            decimal sumPagadoCajaUSD = 0m, sumAbonoCashUSD = 0m, sumRetIvaUSD = 0m, sumRetIvaBs = 0m;
            decimal sumLiqCasheaUSD = 0m, sumSaldoPendCxcUSD = 0m;
            int cantFac = 0, cantNc = 0, cantNd = 0, cantAnuladasFisicas = 0, cantAbonos = 0;

            var contraparteMap = new Dictionary<string, AuditoriaContraparteResumenDto>();

            foreach (var v in facturasPrincipales)
            {
                clientesMap.TryGetValue(v.ClienteId, out var pagadorCli);
                pagadorCli ??= v.Cliente;
                Cliente? pacienteCli = null;
                if (v.PacienteId.HasValue) clientesMap.TryGetValue(v.PacienteId.Value, out pacienteCli);

                var pagadorNombre = pagadorCli?.Nombre ?? "Cliente";
                var pagadorRif = pagadorCli?.Rif;
                var pacienteNombre = pacienteCli?.Nombre ?? v.Paciente ?? pagadorNombre;
                var pacienteCed = pacienteCli?.Rif;
                var hcNum = pacienteCli?.NumeroHistoriaClinica ?? v.CedulaHistoria ?? historia?.NumeroHistoria;
                var esMismoPagador = !v.PacienteId.HasValue || v.PacienteId.Value == v.ClienteId;

                var totalUsd = v.TotalAPagarMonedaBase > 0m ? v.TotalAPagarMonedaBase : v.TotalMonedaBase;
                var totalBs = v.TotalAPagarMonedaExt > 0m ? v.TotalAPagarMonedaExt : v.TotalMonedaExt;

                var pagosCajaDto = (v.Pagos ?? new List<VentaPago>()).Select(p => new AuditoriaPagoCajaDto
                {
                    Id = p.Id,
                    MetodoPago = p.MetodoPago,
                    MontoUSD = Math.Round(p.MontoMonedaBase, 2),
                    MontoBs = Math.Round(p.MontoMonedaExt, 2),
                    TasaDeCambio = p.TasaDeCambio,
                    BancoNombre = p.CuentaBancariaId.HasValue && bancosMap.TryGetValue(p.CuentaBancariaId.Value, out var bn) ? bn : null,
                    Referencia = p.Referencia
                }).ToList();

                var appsFactura = aplicacionesAnticipo
                    .Where(ap => ap.VentaId == v.VentaId)
                    .Select(ap => new AuditoriaAnticipoAplicacionFacturaDto
                    {
                        AnticipoId = ap.AnticipoPacienteId,
                        FechaAnticipo = ap.AnticipoPaciente?.Fecha ?? ap.FechaAplicacion,
                        MetodoPago = ap.AnticipoPaciente?.MetodoPago ?? "ANTICIPO",
                        Referencia = ap.AnticipoPaciente?.Referencia,
                        MontoAplicadoUSD = Math.Round(ap.MontoAplicadoUSD, 2),
                        MontoAplicadoBs = Math.Round(ap.MontoAplicadoVES, 2)
                    }).ToList();

                var cxcsFactura = cxcs.Where(c => c.VentaId == v.VentaId).ToList();
                var cxcsDto = new List<AuditoriaCxcDto>();
                decimal abonadoCxcEstaFactura = 0m;
                decimal saldoPendEstaFactura = 0m;

                foreach (var c in cxcsFactura)
                {
                    Cliente? deudorCli = null;
                    if (c.ClienteDeudorId.HasValue) clientesMap.TryGetValue(c.ClienteDeudorId.Value, out deudorCli);
                    deudorCli ??= pagadorCli;

                    var abonosDeEstaCxc = abonosRaw.Where(a => a.CuentaPorCobrarId == c.Id).ToList();
                    var abonosDto = new List<AuditoriaAbonoCxcDto>();

                    foreach (var ab in abonosDeEstaCxc)
                    {
                        retPorAbono.TryGetValue(ab.Id, out var ret);
                        decimal? tasaUsada = ab.TasaDeCambio ?? (c.TasaOrigenBCV > 0m ? c.TasaOrigenBCV : null);
                        decimal? retBs = ret?.MontoTotalRetenidoBs;
                        decimal? retUsd = null;
                        if (retBs.HasValue && retBs.Value > 0m)
                        {
                            var tasaDiv = (tasaUsada.HasValue && tasaUsada.Value > 0m) ? tasaUsada.Value : tasaActual;
                            retUsd = Math.Round(retBs.Value / tasaDiv, 2, MidpointRounding.AwayFromZero);
                        }

                        var efectivoUsd = Math.Max(0m, Math.Round(ab.MontoAbonadoMonedaBase - (retUsd ?? 0m), 2, MidpointRounding.AwayFromZero));
                        var montoBsAbono = ab.MontoAbonadoBs ?? (tasaUsada.HasValue ? Math.Round(ab.MontoAbonadoMonedaBase * tasaUsada.Value, 2) : null);
                        var bancoNom = ab.CuentaBancariaId.HasValue && bancosMap.TryGetValue(ab.CuentaBancariaId.Value, out var bNom) ? bNom : null;

                        var abDto = new AuditoriaAbonoCxcDto
                        {
                            Id = ab.Id,
                            FechaAbono = ab.FechaAbono,
                            MontoTotalAplicadoUSD = Math.Round(ab.MontoAbonadoMonedaBase, 2),
                            MontoEfectivoBancoUSD = efectivoUsd,
                            TasaDeCambio = ab.TasaDeCambio,
                            MontoAbonadoBs = montoBsAbono,
                            MetodoPago = ab.MetodoPago,
                            BancoNombre = bancoNom,
                            Referencia = ab.Referencia,
                            Usuario = ab.Usuario ?? ret?.Usuario,
                            AsientoContableId = ab.AsientoContableId ?? ret?.AsientoContableId,
                            Notas = ab.Notas,
                            TieneRetencionIva = ret != null,
                            NumeroComprobanteRetencion = ret?.NumeroComprobante,
                            FechaComprobanteRetencion = ret?.FechaComprobante,
                            MontoRetencionIvaBs = retBs,
                            MontoRetencionIvaUSD = retUsd
                        };
                        abonosDto.Add(abDto);

                        cantAbonos++;
                        abonadoCxcEstaFactura += abDto.MontoTotalAplicadoUSD;
                        if (!v.IsAnulada)
                        {
                            sumAbonoCashUSD += efectivoUsd;
                            if (retUsd.HasValue) sumRetIvaUSD += retUsd.Value;
                            if (retBs.HasValue) sumRetIvaBs += retBs.Value;
                        }

                        timeline.Add(new AuditoriaTimelineEventoDto
                        {
                            Fecha = ab.FechaAbono,
                            TipoEvento = "ABONO_CXC",
                            Titulo = $"Abono CxC Fact. {v.NumeroFactura} ({ab.MetodoPago})",
                            Descripcion = $"{(bancoNom ?? "Caja")} · Deudor: {deudorCli?.Nombre ?? pagadorNombre}" + (ret != null ? $" · Ret. IVA {ret.NumeroComprobante} ({ret.MontoTotalRetenidoBs:N2} Bs.)" : ""),
                            Referencia = ab.Referencia ?? ret?.NumeroComprobante,
                            PacienteNombre = pacienteNombre,
                            PagadorNombre = deudorCli?.Nombre ?? pagadorNombre,
                            MontoUSD = abDto.MontoTotalAplicadoUSD,
                            MontoBs = montoBsAbono,
                            TasaDeCambio = ab.TasaDeCambio,
                            Usuario = abDto.Usuario,
                            Estado = c.Estado
                        });
                    }

                    if (!string.Equals(c.Estado, "Anulada", StringComparison.OrdinalIgnoreCase)
                        && !string.Equals(c.Estado, "Pagada", StringComparison.OrdinalIgnoreCase)
                        && c.SaldoPendienteUSD > 0.005m)
                    {
                        saldoPendEstaFactura += c.SaldoPendienteUSD;
                    }

                    cxcsDto.Add(new AuditoriaCxcDto
                    {
                        Id = c.Id,
                        TipoCartera = c.TipoCartera,
                        ClienteDeudorId = c.ClienteDeudorId,
                        DeudorNombre = deudorCli?.Nombre ?? pagadorNombre,
                        DeudorRif = deudorCli?.Rif ?? pagadorRif,
                        MontoTotalUSD = Math.Round(c.MontoTotalUSD, 2),
                        SaldoPendienteUSD = Math.Round(c.SaldoPendienteUSD, 2),
                        Estado = c.Estado,
                        TasaOrigenBCV = c.TasaOrigenBCV,
                        FechaEmision = c.FechaEmision,
                        FechaVencimiento = c.FechaVencimiento,
                        Abonos = abonosDto
                    });
                }

                AuditoriaCasheaOrdenDto? casheaDto = null;
                decimal liquidadoCasheaEstaFactura = 0m;
                if (ordenPorVenta.TryGetValue(v.VentaId, out var ord))
                {
                    var liqs = lotesDetalleCashea
                        .Where(d => d.OrdenCasheaId == ord.Id)
                        .Select(d => new AuditoriaCasheaLoteDto
                        {
                            LoteId = d.LoteLiquidacionCasheaId,
                            NumeroLote = d.Lote?.NumeroLote ?? $"LOTE-{d.LoteLiquidacionCasheaId}",
                            FechaLiquidacion = d.Lote?.FechaLiquidacion ?? ord.FechaLiquidacion ?? v.FechaVenta,
                            TasaLiquidacionBCV = d.Lote?.TasaLiquidacionBCV ?? 0m,
                            ReferenciaBancaria = d.Lote?.ReferenciaBancaria,
                            MontoFinanciadoLiquidadoUSD = Math.Round(d.MontoFinanciadoUSD, 2),
                            MontoNetoUSD = Math.Round(d.MontoNetoUSD, 2),
                            EstadoLote = d.Lote?.Estado ?? "",
                            Notas = d.Notas
                        }).ToList();

                    liquidadoCasheaEstaFactura = Math.Max(0m, Math.Round(ord.MontoFinanciadoUSD - ord.MontoPendienteUSD, 2));
                    casheaDto = new AuditoriaCasheaOrdenDto
                    {
                        OrdenCasheaId = ord.Id,
                        NumeroOrdenCashea = ord.NumeroOrdenCashea,
                        MontoFinanciadoUSD = Math.Round(ord.MontoFinanciadoUSD, 2),
                        MontoPendienteUSD = Math.Round(ord.MontoPendienteUSD, 2),
                        Estado = ord.Estado,
                        FechaLiquidacion = ord.FechaLiquidacion,
                        Liquidaciones = liqs
                    };

                    foreach (var liq in liqs)
                    {
                        timeline.Add(new AuditoriaTimelineEventoDto
                        {
                            Fecha = liq.FechaLiquidacion,
                            TipoEvento = "LIQUIDACION_CASHEA",
                            Titulo = $"Liquidación Cashea {ord.NumeroOrdenCashea} (Lote {liq.NumeroLote})",
                            Descripcion = $"Fact. {v.NumeroFactura} · Liquidado ${liq.MontoFinanciadoLiquidadoUSD:N2} (Neto ${liq.MontoNetoUSD:N2})",
                            Referencia = liq.ReferenciaBancaria ?? liq.NumeroLote,
                            PacienteNombre = pacienteNombre,
                            PagadorNombre = "Grupo Cashea VE, C.A.",
                            MontoUSD = liq.MontoFinanciadoLiquidadoUSD,
                            TasaDeCambio = liq.TasaLiquidacionBCV,
                            Estado = liq.EstadoLote
                        });
                    }
                }

                var notasDto = notasPorOrigen.TryGetValue(v.VentaId, out var notasList)
                    ? notasList.Select(n =>
                    {
                        var nUsd = n.TotalAPagarMonedaBase > 0m ? n.TotalAPagarMonedaBase : n.TotalMonedaBase;
                        var nBs = n.TotalAPagarMonedaExt > 0m ? n.TotalAPagarMonedaExt : n.TotalMonedaExt;
                        if (!n.IsAnulada)
                        {
                            if (string.Equals(n.TipoDocumento, "NC", StringComparison.OrdinalIgnoreCase))
                            {
                                cantNc++;
                                sumNcUSD += nUsd;
                            }
                            else if (string.Equals(n.TipoDocumento, "ND", StringComparison.OrdinalIgnoreCase))
                            {
                                cantNd++;
                                sumNdUSD += nUsd;
                            }
                        }

                        timeline.Add(new AuditoriaTimelineEventoDto
                        {
                            Fecha = n.FechaVenta,
                            TipoEvento = string.Equals(n.TipoDocumento, "NC", StringComparison.OrdinalIgnoreCase) ? "NOTA_CREDITO" : "NOTA_DEBITO",
                            Titulo = $"{n.TipoDocumento} #{n.NumeroFactura} sobre Fact. {v.NumeroFactura}",
                            Descripcion = $"{n.TipoAjuste ?? "Ajuste"} · {n.MotivoAjuste ?? ""}".Trim(),
                            Referencia = n.NumeroControl ?? n.NumeroFactura,
                            PacienteNombre = pacienteNombre,
                            PagadorNombre = pagadorNombre,
                            MontoUSD = nUsd,
                            MontoBs = nBs,
                            TasaDeCambio = n.TasaDeCambio,
                            Usuario = n.Usuario,
                            Estado = n.EstadoFiscal
                        });

                        return new AuditoriaNotaAjusteDto
                        {
                            VentaId = n.VentaId,
                            TipoDocumento = n.TipoDocumento,
                            NumeroFactura = n.NumeroFactura,
                            NumeroControl = n.NumeroControl,
                            FechaVenta = n.FechaVenta,
                            TipoAjuste = n.TipoAjuste,
                            MotivoAjuste = n.MotivoAjuste,
                            TotalUSD = Math.Round(nUsd, 2),
                            TotalBs = Math.Round(nBs, 2),
                            TasaDeCambio = n.TasaDeCambio,
                            RebajaCxcUSD = Math.Round(n.RebajaCxcUSD, 2),
                            DestinoExcedenteNC = n.DestinoExcedenteNC,
                            Usuario = n.Usuario,
                            IsAnulada = n.IsAnulada
                        };
                    }).ToList()
                    : new List<AuditoriaNotaAjusteDto>();

                var totalAnticipoFact = Math.Round(appsFactura.Sum(x => x.MontoAplicadoUSD), 2);
                var totalCajaFact = Math.Round(pagosCajaDto.Sum(x => x.MontoUSD), 2);
                var condicion = v.IsAnulada
                    ? (v.EstadoFiscal == "ANULADA_FISICA" ? "Anulada Física" : "Anulada")
                    : v.EsVentaCashea
                        ? "Cashea"
                        : (v.EsCredito || cxcsDto.Any())
                            ? (v.EsVentaMixta || totalCajaFact > 0m || totalAnticipoFact > 0m ? "Mixto / CxC" : "Crédito CxC")
                            : "Contado";

                if (v.IsAnulada || string.Equals(v.EstadoFiscal, "ANULADA_FISICA", StringComparison.OrdinalIgnoreCase))
                {
                    cantAnuladasFisicas++;
                }
                else
                {
                    cantFac++;
                    sumFactUSD += totalUsd;
                    sumFactBs += totalBs;
                    sumPagadoCajaUSD += totalCajaFact;
                    sumLiqCasheaUSD += liquidadoCasheaEstaFactura;
                    sumSaldoPendCxcUSD += saldoPendEstaFactura;
                }

                // Resumen de contraparte (en modo HISTORIA resume pagadores; en modo PAGADOR resume pacientes)
                if (!v.IsAnulada)
                {
                    var keyCp = modoNorm == "HISTORIA"
                        ? $"PAG_{v.ClienteId}"
                        : $"PAC_{v.PacienteId?.ToString() ?? hcNum ?? pacienteNombre}";
                    if (!contraparteMap.TryGetValue(keyCp, out var cp))
                    {
                        cp = new AuditoriaContraparteResumenDto
                        {
                            Rol = modoNorm == "HISTORIA" ? "PAGADOR" : "PACIENTE",
                            ClienteId = modoNorm == "HISTORIA" ? v.ClienteId : v.PacienteId,
                            HistoriaClinicaId = modoNorm == "PAGADOR" ? pacienteCli?.HistoriaClinicaId : null,
                            NumeroHistoria = hcNum,
                            Nombre = modoNorm == "HISTORIA" ? pagadorNombre : pacienteNombre,
                            RifCedula = modoNorm == "HISTORIA" ? pagadorRif : pacienteCed
                        };
                        contraparteMap[keyCp] = cp;
                    }
                    cp.CantidadFacturas++;
                    cp.TotalFacturadoUSD += totalUsd;
                    cp.TotalCobradoUSD += totalAnticipoFact + totalCajaFact + abonadoCxcEstaFactura + liquidadoCasheaEstaFactura;
                    cp.SaldoPendienteUSD += saldoPendEstaFactura;
                }

                timeline.Add(new AuditoriaTimelineEventoDto
                {
                    Fecha = v.FechaVenta,
                    TipoEvento = v.IsAnulada ? "FACTURA_ANULADA" : "FACTURA_EMITIDA",
                    Titulo = $"Factura #{v.NumeroFactura} ({condicion})",
                    Descripcion = (esMismoPagador
                        ? $"Pagador = Paciente: {pagadorNombre}"
                        : $"Paciente: {pacienteNombre} ({hcNum ?? "S/HC"}) · Pagador: {pagadorNombre} ({pagadorRif ?? "S/R"})")
                        + (totalCajaFact > 0m ? $" · Caja: ${totalCajaFact:N2}" : "")
                        + (totalAnticipoFact > 0m ? $" · Anticipo: ${totalAnticipoFact:N2}" : "")
                        + (saldoPendEstaFactura > 0m ? $" · CxC Pendiente: ${saldoPendEstaFactura:N2}" : ""),
                    Referencia = v.NumeroControl ?? v.NumeroFactura,
                    PacienteNombre = pacienteNombre,
                    PagadorNombre = pagadorNombre,
                    MontoUSD = Math.Round(totalUsd, 2),
                    MontoBs = Math.Round(totalBs, 2),
                    TasaDeCambio = v.TasaDeCambio,
                    Usuario = v.Usuario,
                    Estado = v.EstadoFiscal
                });

                respuesta.Facturas.Add(new AuditoriaFacturaDto
                {
                    VentaId = v.VentaId,
                    TipoDocumento = v.TipoDocumento,
                    NumeroFactura = v.NumeroFactura,
                    NumeroControl = v.NumeroControl,
                    FechaVenta = v.FechaVenta,
                    EstadoFiscal = v.EstadoFiscal,
                    IsAnulada = v.IsAnulada,
                    Origen = v.Origen,
                    FormatoEmision = v.FormatoEmision,
                    EstadoTimbradoDigital = v.EstadoTimbradoDigital,
                    TasaDeCambio = v.TasaDeCambio,
                    SubtotalUSD = Math.Round(v.SubtotalMonedaBase, 2),
                    IvaUSD = Math.Round(v.IvaMonedaBase, 2),
                    IgtfUSD = Math.Round(v.MontoIgtfMonedaBase, 2),
                    TotalUSD = Math.Round(totalUsd, 2),
                    TotalBs = Math.Round(totalBs, 2),
                    Usuario = v.Usuario,
                    AsientoContableId = v.AsientoContableId,
                    CondicionResumen = condicion,
                    PacienteId = v.PacienteId,
                    PacienteNombre = pacienteNombre,
                    PacienteCedula = pacienteCed,
                    NumeroHistoriaClinica = hcNum,
                    PagadorId = v.ClienteId,
                    PagadorNombre = pagadorNombre,
                    PagadorRif = pagadorRif,
                    EsMismoPagador = esMismoPagador,
                    NumeroCartaAval = v.NumeroCartaAval,
                    TotalAnticipoAplicadoUSD = totalAnticipoFact,
                    TotalPagadoCajaUSD = totalCajaFact,
                    TotalAbonadoCxcUSD = Math.Round(abonadoCxcEstaFactura, 2),
                    TotalLiquidadoCasheaUSD = liquidadoCasheaEstaFactura,
                    SaldoPendienteCxCUSD = Math.Round(saldoPendEstaFactura, 2),
                    PagosCaja = pagosCajaDto,
                    AnticiposAplicados = appsFactura,
                    CuentasPorCobrar = cxcsDto,
                    Cashea = casheaDto,
                    NotasAjuste = notasDto
                });
            }

            var ventasFactIdsSet = facturasPrincipales.Select(f => f.VentaId).ToHashSet();
            foreach (var c in cxcs.Where(x => !x.VentaId.HasValue || !ventasFactIdsSet.Contains(x.VentaId.Value)))
            {
                if (!string.Equals(c.Estado, "Anulada", StringComparison.OrdinalIgnoreCase)
                    && !string.Equals(c.Estado, "Pagada", StringComparison.OrdinalIgnoreCase)
                    && c.SaldoPendienteUSD > 0.005m)
                {
                    sumSaldoPendCxcUSD += c.SaldoPendienteUSD;
                }
            }

            var anticiposActivos = anticiposRaw.Where(a => a.Estado != "ANULADO").ToList();
            var totAntRec = anticiposActivos.Sum(a => a.MontoUSD);
            var totAntDisp = anticiposActivos
                .Where(a => a.Estado == "DISPONIBLE" || a.Estado == "APLICADO_PARCIAL")
                .Sum(a => a.SaldoDisponibleUSD);
            var totAntApl = aplicacionesAnticipo
                .Where(ap => todasVentaIds.Contains(ap.VentaId))
                .Sum(ap => ap.MontoAplicadoUSD);

            respuesta.Resumen = new AuditoriaResumenFinancieroDto
            {
                TotalAnticiposRecibidosUSD = Math.Round(totAntRec, 2),
                TotalAnticiposAplicadosUSD = Math.Round(totAntApl, 2),
                SaldoAnticiposDisponiblesUSD = Math.Round(totAntDisp, 2),
                TotalFacturadoUSD = Math.Round(sumFactUSD, 2),
                TotalFacturadoBs = Math.Round(sumFactBs, 2),
                TotalNotasDebitoUSD = Math.Round(sumNdUSD, 2),
                TotalNotasCreditoUSD = Math.Round(sumNcUSD, 2),
                NetoFacturadoUSD = Math.Round(sumFactUSD + sumNdUSD - sumNcUSD, 2),
                TotalPagadoCajaAlEmitirUSD = Math.Round(sumPagadoCajaUSD, 2),
                TotalAbonadoCxcCashUSD = Math.Round(sumAbonoCashUSD, 2),
                TotalRetencionesIvaUSD = Math.Round(sumRetIvaUSD, 2),
                TotalRetencionesIvaBs = Math.Round(sumRetIvaBs, 2),
                TotalLiquidadoCasheaUSD = Math.Round(sumLiqCasheaUSD, 2),
                SaldoPendienteCxcUSD = Math.Round(sumSaldoPendCxcUSD, 2),
                SaldoPendienteCxcBsEstimado = Math.Round(sumSaldoPendCxcUSD * tasaActual, 2),
                TasaActualReferencia = tasaActual,
                CantidadFacturas = cantFac,
                CantidadNotasCredito = cantNc,
                CantidadNotasDebito = cantNd,
                CantidadAnuladasFisicas = cantAnuladasFisicas,
                CantidadAbonos = cantAbonos
            };

            respuesta.ResumenContrapartes = contraparteMap.Values
                .Select(cp => new AuditoriaContraparteResumenDto
                {
                    Rol = cp.Rol,
                    ClienteId = cp.ClienteId,
                    HistoriaClinicaId = cp.HistoriaClinicaId,
                    NumeroHistoria = cp.NumeroHistoria,
                    Nombre = cp.Nombre,
                    RifCedula = cp.RifCedula,
                    CantidadFacturas = cp.CantidadFacturas,
                    TotalFacturadoUSD = Math.Round(cp.TotalFacturadoUSD, 2),
                    TotalCobradoUSD = Math.Round(cp.TotalCobradoUSD, 2),
                    SaldoPendienteUSD = Math.Round(cp.SaldoPendienteUSD, 2)
                })
                .OrderByDescending(x => x.TotalFacturadoUSD)
                .ToList();

            respuesta.LineaTiempo = timeline
                .OrderBy(t => t.Fecha)
                .ToList();

            return respuesta;
        }
    }
}
