using System.Security.Claims;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Tyted.API.Data;
using Tyted.API.Helpers;
using Tyted.API.Models;

#nullable enable

namespace Tyted.API.Services
{
    public class HistoriaClinicaService
    {
        private readonly TytedContext _context;
        private readonly EmpresaAccessService _access;

        private static readonly Regex RegexHcNumerico = new(@"HC-(\d+)", RegexOptions.IgnoreCase | RegexOptions.Compiled);

        public HistoriaClinicaService(TytedContext context, EmpresaAccessService access)
        {
            _context = context;
            _access = access;
        }

        public static bool EsPersonaNatural(string? rif)
        {
            if (string.IsNullOrWhiteSpace(rif)) return false;
            var norm = rif.Trim().ToUpperInvariant();
            return norm.StartsWith('V') || norm.StartsWith('E') || norm.StartsWith('P');
        }

        public static bool EsClienteEventual(string? rif, string? nombre)
            => IdentificacionFiscalHelper.EsClienteEventual(rif, nombre);

        public async Task<bool> EsEmpresaClinicaAsync(int empresaId)
        {
            return await _context.Empresa
                .AsNoTracking()
                .AnyAsync(e => e.Id == empresaId && e.TipoPerfil == "ERP_CLINICA");
        }

        /// <summary>
        /// Valida que la operación crítica esté ejecutada o autorizada con credenciales
        /// de un AdminEmpresa o AdministradorSistema vigente.
        /// </summary>
        public async Task<string> ValidarAutorizacionSupervisorAsync(
            int empresaId,
            ClaimsPrincipal? userActual,
            string? claveSupervisor,
            string? usernameSupervisor = null)
        {
            var rolActual = await _access.ObtenerRolEfectivoAsync(userActual, empresaId);
            var usuarioActualName = userActual?.FindFirstValue(ClaimTypes.Name)
                ?? userActual?.FindFirstValue("unique_name")
                ?? "Usuario";

            if ((string.Equals(rolActual, "AdministradorSistema", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(rolActual, "AdminEmpresa", StringComparison.OrdinalIgnoreCase))
                && string.IsNullOrWhiteSpace(claveSupervisor))
            {
                return usuarioActualName;
            }

            if (string.IsNullOrWhiteSpace(claveSupervisor))
                throw new InvalidOperationException("Se requiere clave de supervisor (AdminEmpresa o AdministradorSistema) para modificar cédula o fusionar historia clínica.");

            if (!string.IsNullOrWhiteSpace(usernameSupervisor))
            {
                var usr = await _context.Usuarios
                    .AsNoTracking()
                    .FirstOrDefaultAsync(u => u.Username == usernameSupervisor.Trim() && u.Activo);
                if (usr == null || string.IsNullOrEmpty(usr.PasswordHash) || !BCrypt.Net.BCrypt.Verify(claveSupervisor, usr.PasswordHash))
                    throw new InvalidOperationException("Credenciales de supervisor inválidas.");

                var esAdminGlobal = string.Equals(usr.Rol, "AdministradorSistema", StringComparison.OrdinalIgnoreCase);
                var esAdminEmpresa = await _context.UsuariosEmpresas
                    .AsNoTracking()
                    .AnyAsync(ue => ue.UsuarioId == usr.Id
                        && ue.EmpresaId == empresaId
                        && ue.Activo
                        && (ue.RolEnEmpresa == "AdminEmpresa" || ue.RolEnEmpresa == "Administrador" || ue.RolEnEmpresa == "AdministradorSistema"));

                if (!esAdminGlobal && !esAdminEmpresa)
                    throw new InvalidOperationException($"El usuario '{usr.Username}' no posee rol de supervisor (AdminEmpresa / AdministradorSistema) en esta empresa.");

                return usr.Username;
            }

            // Si no se especificó username, busca entre los supervisores activos de la empresa (o AdminSistema)
            var idsSupervisoresEmpresa = await _context.UsuariosEmpresas
                .AsNoTracking()
                .Where(ue => ue.EmpresaId == empresaId
                    && ue.Activo
                    && (ue.RolEnEmpresa == "AdminEmpresa" || ue.RolEnEmpresa == "Administrador" || ue.RolEnEmpresa == "AdministradorSistema"))
                .Select(ue => ue.UsuarioId)
                .ToListAsync();

            var candidatos = await _context.Usuarios
                .AsNoTracking()
                .Where(u => u.Activo && (u.Rol == "AdministradorSistema" || idsSupervisoresEmpresa.Contains(u.Id)))
                .ToListAsync();

            var autorizador = candidatos.FirstOrDefault(u =>
                !string.IsNullOrEmpty(u.PasswordHash) && BCrypt.Net.BCrypt.Verify(claveSupervisor, u.PasswordHash));

            if (autorizador == null)
                throw new InvalidOperationException("Clave de supervisor inválida o el usuario no pertenece a AdminEmpresa / AdministradorSistema.");

            return autorizador.Username;
        }

        /// <summary>
        /// En empresas ERP_CLINICA, cuando se registra un paciente (o persona natural no eventual),
        /// asigna automáticamente su Historia Clínica correlativa (HC-000001) y la amarra a su cédula.
        /// </summary>
        public async Task<HistoriaClinica?> AsignarHistoriaAlCrearClienteAsync(
            Cliente cliente,
            string usuarioSolicitante)
        {
            if (cliente.EmpresaId <= 0 || !await EsEmpresaClinicaAsync(cliente.EmpresaId))
                return null;

            if (EsClienteEventual(cliente.Rif, cliente.Nombre))
                return null;

            var debeTenerHistoria = cliente.EsPaciente
                || EsPersonaNatural(cliente.Rif)
                || cliente.HistoriaClinicaId.HasValue
                || !string.IsNullOrWhiteSpace(cliente.NumeroHistoriaClinica);

            if (!debeTenerHistoria)
                return null;

            cliente.EsPaciente = true;

            if (cliente.HistoriaClinicaId.HasValue && cliente.HistoriaClinicaId.Value > 0)
            {
                var existente = await _context.HistoriasClinicas
                    .FirstOrDefaultAsync(h => h.Id == cliente.HistoriaClinicaId.Value && h.EmpresaId == cliente.EmpresaId && h.Activa);
                if (existente == null)
                    throw new InvalidOperationException("La Historia Clínica seleccionada para vincular no existe o está inactiva.");

                cliente.NumeroHistoriaClinica = existente.NumeroHistoria;
                if (string.IsNullOrWhiteSpace(existente.CedulaPrincipal) && !string.IsNullOrWhiteSpace(cliente.Rif))
                    existente.CedulaPrincipal = cliente.Rif;

                _context.HistoriasClinicasAuditoria.Add(new HistoriaClinicaAuditoria
                {
                    EmpresaId = cliente.EmpresaId,
                    HistoriaClinicaId = existente.Id,
                    TipoEvento = "VINCULACION",
                    HistoriaNueva = existente.NumeroHistoria,
                    CedulaAnterior = existente.CedulaPrincipal,
                    CedulaNueva = cliente.Rif,
                    NombreNuevo = cliente.Nombre,
                    ClienteDestinoId = cliente.Id,
                    UsuarioSolicitante = usuarioSolicitante,
                    Motivo = "Vinculación al crear ficha de paciente",
                    Fecha = DateTime.UtcNow
                });
                return existente;
            }

            if (!string.IsNullOrWhiteSpace(cliente.NumeroHistoriaClinica))
            {
                var hcNorm = cliente.NumeroHistoriaClinica.Trim().ToUpperInvariant();
                var hcExistente = await _context.HistoriasClinicas
                    .FirstOrDefaultAsync(h => h.EmpresaId == cliente.EmpresaId && h.NumeroHistoria == hcNorm);
                if (hcExistente != null)
                {
                    cliente.HistoriaClinicaId = hcExistente.Id;
                    cliente.NumeroHistoriaClinica = hcExistente.NumeroHistoria;
                    return hcExistente;
                }

                var corrManual = ExtraerCorrelativo(hcNorm);
                var nuevaManual = new HistoriaClinica
                {
                    EmpresaId = cliente.EmpresaId,
                    NumeroHistoria = hcNorm,
                    CorrelativoNumerico = corrManual,
                    CedulaPrincipal = cliente.Rif,
                    NombrePaciente = cliente.Nombre,
                    FechaNacimiento = cliente.FechaNacimiento,
                    Telefono = cliente.Telefono,
                    Activa = true,
                    FechaCreacion = DateTime.UtcNow
                };
                _context.HistoriasClinicas.Add(nuevaManual);
                await _context.SaveChangesAsync();

                cliente.HistoriaClinicaId = nuevaManual.Id;
                cliente.NumeroHistoriaClinica = nuevaManual.NumeroHistoria;
                _context.HistoriasClinicasAuditoria.Add(new HistoriaClinicaAuditoria
                {
                    EmpresaId = cliente.EmpresaId,
                    HistoriaClinicaId = nuevaManual.Id,
                    TipoEvento = "CREACION",
                    HistoriaNueva = nuevaManual.NumeroHistoria,
                    CedulaNueva = cliente.Rif,
                    NombreNuevo = cliente.Nombre,
                    ClienteDestinoId = cliente.Id,
                    UsuarioSolicitante = usuarioSolicitante,
                    Fecha = DateTime.UtcNow
                });
                return nuevaManual;
            }

            var (numero, correlativo) = await GenerarSiguienteNumeroHistoriaAsync(cliente.EmpresaId);
            var nueva = new HistoriaClinica
            {
                EmpresaId = cliente.EmpresaId,
                NumeroHistoria = numero,
                CorrelativoNumerico = correlativo,
                CedulaPrincipal = cliente.Rif,
                NombrePaciente = cliente.Nombre,
                FechaNacimiento = cliente.FechaNacimiento,
                Telefono = cliente.Telefono,
                Activa = true,
                FechaCreacion = DateTime.UtcNow
            };
            _context.HistoriasClinicas.Add(nueva);
            await _context.SaveChangesAsync();

            cliente.HistoriaClinicaId = nueva.Id;
            cliente.NumeroHistoriaClinica = nueva.NumeroHistoria;

            _context.HistoriasClinicasAuditoria.Add(new HistoriaClinicaAuditoria
            {
                EmpresaId = cliente.EmpresaId,
                HistoriaClinicaId = nueva.Id,
                TipoEvento = "CREACION",
                HistoriaNueva = nueva.NumeroHistoria,
                CedulaNueva = cliente.Rif,
                NombreNuevo = cliente.Nombre,
                ClienteDestinoId = cliente.Id,
                UsuarioSolicitante = usuarioSolicitante,
                Fecha = DateTime.UtcNow
            });

            return nueva;
        }

        public async Task<(string NumeroHistoria, int Correlativo)> GenerarSiguienteNumeroHistoriaAsync(int empresaId)
        {
            var maxTabla = await _context.HistoriasClinicas
                .AsNoTracking()
                .Where(h => h.EmpresaId == empresaId)
                .Select(h => (int?)h.CorrelativoNumerico)
                .MaxAsync() ?? 0;

            var hcsClientes = await _context.Clientes
                .AsNoTracking()
                .Where(c => c.EmpresaId == empresaId && c.NumeroHistoriaClinica != null)
                .Select(c => c.NumeroHistoriaClinica!)
                .ToListAsync();

            var maxClientes = hcsClientes.Select(ExtraerCorrelativo).DefaultIfEmpty(0).Max();
            var siguiente = Math.Max(maxTabla, maxClientes) + 1;
            return ($"HC-{siguiente:D6}", siguiente);
        }

        /// <summary>
        /// Corrige una cédula mal tipeada o fusiona un cliente duplicado hacia una Historia Clínica
        /// existente en BD, transfiriendo ventas, anticipos, CxC y pedidos y dejando bitácora completa.
        /// </summary>
        public async Task<(Cliente Titular, HistoriaClinica Historia, HistoriaClinicaAuditoria Auditoria)> CorregirOFusionarAsync(
            int empresaId,
            int clienteOrigenId,
            string? nuevaCedula,
            string? nuevoNombre,
            int? historiaClinicaDestinoId,
            string? motivo,
            string usuarioSolicitante,
            string supervisorAutorizador,
            string? tipoIdentificacion = null)
        {
            if (!await EsEmpresaClinicaAsync(empresaId))
                throw new InvalidOperationException("La gestión de Historias Clínicas solo está disponible para empresas con perfil ERP_CLINICA.");

            var clienteOrigen = await _context.Clientes
                .FirstOrDefaultAsync(c => c.Id == clienteOrigenId && c.EmpresaId == empresaId)
                ?? throw new InvalidOperationException("El paciente/cliente origen no existe en esta empresa.");

            string? cedulaNorm = null;
            string? tipoDocNorm = null;
            if (!string.IsNullOrWhiteSpace(nuevaCedula))
            {
                var limpio = IdentificacionFiscalHelper.LimpiarParaComparacion(nuevaCedula);
                var exigirRif = limpio.Length > 0 && limpio[0] is 'J' or 'G' or 'C';
                var tipoUso = !string.IsNullOrWhiteSpace(tipoIdentificacion)
                    ? tipoIdentificacion
                    : (string.IsNullOrWhiteSpace(clienteOrigen.TipoIdentificacion) ? "RIF" : clienteOrigen.TipoIdentificacion);
                var resDoc = IdentificacionFiscalHelper.ValidarYNormalizarDocumento(
                    nuevaCedula,
                    tipoUso,
                    exigirRif: exigirRif,
                    permitirClienteEventual: false);
                if (!resDoc.EsValido)
                    throw new InvalidOperationException(resDoc.Error ?? "Documento inválido.");
                cedulaNorm = resDoc.Canonico;
                tipoDocNorm = resDoc.TipoIdentificacion;
            }
            var nombreNorm = IdentificacionFiscalHelper.NormalizarTextoMaestroNullable(nuevoNombre);

            // Caso A: Fusión / Vinculación contra una Historia Clínica existente distinta
            if (historiaClinicaDestinoId.HasValue && historiaClinicaDestinoId.Value > 0
                && historiaClinicaDestinoId.Value != clienteOrigen.HistoriaClinicaId)
            {
                var hcDestino = await _context.HistoriasClinicas
                    .FirstOrDefaultAsync(h => h.Id == historiaClinicaDestinoId.Value && h.EmpresaId == empresaId && h.Activa)
                    ?? throw new InvalidOperationException("La Historia Clínica destino no existe o no está activa.");

                var clienteDestino = await _context.Clientes
                    .FirstOrDefaultAsync(c => c.EmpresaId == empresaId
                        && c.Id != clienteOrigen.Id
                        && (c.HistoriaClinicaId == hcDestino.Id || c.NumeroHistoriaClinica == hcDestino.NumeroHistoria));

                if (cedulaNorm != null)
                {
                    var candidatos = await _context.Clientes
                        .AsNoTracking()
                        .Where(c => c.EmpresaId == empresaId
                            && c.Rif != null
                            && c.Id != clienteOrigen.Id
                            && (clienteDestino == null || c.Id != clienteDestino.Id))
                        .Select(c => new { c.Nombre, c.Rif, c.NumeroHistoriaClinica })
                        .ToListAsync();
                    var conflictoOtro = candidatos.FirstOrDefault(c =>
                        IdentificacionFiscalHelper.LimpiarParaComparacion(c.Rif) == cedulaNorm);
                    if (conflictoOtro != null)
                        throw new DuplicadoFiscalException($"La cédula {IdentificacionFiscalHelper.FormatearDocumentoVisual(cedulaNorm, tipoDocNorm)} ya pertenece a otro paciente ({conflictoOtro.Nombre} · {conflictoOtro.NumeroHistoriaClinica ?? "S/HC"}).");
                }

                if (clienteDestino != null)
                {
                    var cedulaAntes = clienteOrigen.Rif;
                    var hcAntes = clienteOrigen.NumeroHistoriaClinica;
                    var nombreAntes = clienteOrigen.Nombre;

                    // Transferir TODAS las relaciones hacia el titular de la Historia Clínica
                    var ventasCliente = await _context.Ventas.Where(v => v.EmpresaId == empresaId && v.ClienteId == clienteOrigen.Id).ToListAsync();
                    foreach (var v in ventasCliente) v.ClienteId = clienteDestino.Id;

                    var ventasPaciente = await _context.Ventas.Where(v => v.EmpresaId == empresaId && v.PacienteId == clienteOrigen.Id).ToListAsync();
                    foreach (var v in ventasPaciente) v.PacienteId = clienteDestino.Id;

                    var cxcs = await _context.CuentasPorCobrar.Where(c => c.EmpresaId == empresaId && c.ClienteDeudorId == clienteOrigen.Id).ToListAsync();
                    foreach (var c in cxcs) c.ClienteDeudorId = clienteDestino.Id;

                    var anticipos = await _context.AnticiposPacientes.Where(a => a.EmpresaId == empresaId && a.PacienteId == clienteOrigen.Id).ToListAsync();
                    foreach (var a in anticipos) a.PacienteId = clienteDestino.Id;

                    var pedidosCli = await _context.Pedidos.Where(p => p.EmpresaId == empresaId && p.ClienteId == clienteOrigen.Id).ToListAsync();
                    foreach (var p in pedidosCli) p.ClienteId = clienteDestino.Id;

                    var pedidosBen = await _context.Pedidos.Where(p => p.EmpresaId == empresaId && p.BeneficiarioId == clienteOrigen.Id).ToListAsync();
                    foreach (var p in pedidosBen) p.BeneficiarioId = clienteDestino.Id;

                    // Cerrar historia previa si era exclusiva del duplicado
                    if (clienteOrigen.HistoriaClinicaId.HasValue)
                    {
                        var hcOrigen = await _context.HistoriasClinicas
                            .FirstOrDefaultAsync(h => h.Id == clienteOrigen.HistoriaClinicaId.Value && h.EmpresaId == empresaId);
                        if (hcOrigen != null && hcOrigen.Id != hcDestino.Id)
                        {
                            var otrosUsando = await _context.Clientes.AnyAsync(c => c.HistoriaClinicaId == hcOrigen.Id && c.Id != clienteOrigen.Id);
                            if (!otrosUsando)
                            {
                                hcOrigen.Activa = false;
                                hcOrigen.FechaActualizacion = DateTime.UtcNow;
                            }
                        }
                    }

                    clienteDestino.HistoriaClinicaId = hcDestino.Id;
                    clienteDestino.NumeroHistoriaClinica = hcDestino.NumeroHistoria;
                    clienteDestino.EsPaciente = true;

                    // Removemos el duplicado antes de asignar la nueva cédula para evitar colisión de índice único
                    _context.Clientes.Remove(clienteOrigen);
                    await _context.SaveChangesAsync();

                    if (cedulaNorm != null)
                    {
                        clienteDestino.Rif = cedulaNorm;
                        clienteDestino.TipoIdentificacion = tipoDocNorm ?? clienteDestino.TipoIdentificacion;
                        hcDestino.CedulaPrincipal = cedulaNorm;
                    }
                    if (nombreNorm != null)
                    {
                        clienteDestino.Nombre = nombreNorm;
                        hcDestino.NombrePaciente = nombreNorm;
                    }
                    hcDestino.FechaActualizacion = DateTime.UtcNow;

                    var resumenReasig = $"Ventas(Cli:{ventasCliente.Count},Pac:{ventasPaciente.Count}), CxC:{cxcs.Count}, Anticipos:{anticipos.Count}, Pedidos:{pedidosCli.Count + pedidosBen.Count}";
                    var auditFusion = new HistoriaClinicaAuditoria
                    {
                        EmpresaId = empresaId,
                        HistoriaClinicaId = hcDestino.Id,
                        TipoEvento = "FUSION_PACIENTE",
                        HistoriaAnterior = hcAntes ?? hcDestino.NumeroHistoria,
                        HistoriaNueva = hcDestino.NumeroHistoria,
                        CedulaAnterior = cedulaAntes,
                        CedulaNueva = clienteDestino.Rif,
                        NombreAnterior = nombreAntes,
                        NombreNuevo = clienteDestino.Nombre,
                        ClienteOrigenId = clienteOrigenId,
                        ClienteDestinoId = clienteDestino.Id,
                        RegistrosReasignados = resumenReasig,
                        Motivo = string.IsNullOrWhiteSpace(motivo) ? "Fusión de ficha duplicada / cédula corregida" : motivo.Trim(),
                        UsuarioSolicitante = usuarioSolicitante,
                        SupervisorAutorizador = supervisorAutorizador,
                        Fecha = DateTime.UtcNow
                    };
                    _context.HistoriasClinicasAuditoria.Add(auditFusion);
                    await _context.SaveChangesAsync();

                    return (clienteDestino, hcDestino, auditFusion);
                }

                // La historia destino no tenía cliente asociado: vincular este cliente a dicha historia
                var prevHc = clienteOrigen.NumeroHistoriaClinica;
                var prevCed = clienteOrigen.Rif;
                var prevNom = clienteOrigen.Nombre;

                clienteOrigen.HistoriaClinicaId = hcDestino.Id;
                clienteOrigen.NumeroHistoriaClinica = hcDestino.NumeroHistoria;
                clienteOrigen.EsPaciente = true;
                if (cedulaNorm != null)
                {
                    clienteOrigen.Rif = cedulaNorm;
                    clienteOrigen.TipoIdentificacion = tipoDocNorm ?? clienteOrigen.TipoIdentificacion;
                    hcDestino.CedulaPrincipal = cedulaNorm;
                }
                if (nombreNorm != null)
                {
                    clienteOrigen.Nombre = nombreNorm;
                    hcDestino.NombrePaciente = nombreNorm;
                }
                hcDestino.FechaActualizacion = DateTime.UtcNow;

                var auditVinc = new HistoriaClinicaAuditoria
                {
                    EmpresaId = empresaId,
                    HistoriaClinicaId = hcDestino.Id,
                    TipoEvento = "VINCULACION",
                    HistoriaAnterior = prevHc,
                    HistoriaNueva = hcDestino.NumeroHistoria,
                    CedulaAnterior = prevCed,
                    CedulaNueva = clienteOrigen.Rif,
                    NombreAnterior = prevNom,
                    NombreNuevo = clienteOrigen.Nombre,
                    ClienteOrigenId = clienteOrigen.Id,
                    ClienteDestinoId = clienteOrigen.Id,
                    Motivo = string.IsNullOrWhiteSpace(motivo) ? "Vinculación a historia clínica existente" : motivo.Trim(),
                    UsuarioSolicitante = usuarioSolicitante,
                    SupervisorAutorizador = supervisorAutorizador,
                    Fecha = DateTime.UtcNow
                };
                _context.HistoriasClinicasAuditoria.Add(auditVinc);
                await _context.SaveChangesAsync();

                return (clienteOrigen, hcDestino, auditVinc);
            }

            // Caso B: Corrección directa de cédula / nombre sobre el mismo expediente
            if (cedulaNorm == null && nombreNorm == null)
                throw new InvalidOperationException("Indique la nueva cédula/RIF o seleccione una historia clínica para vincular.");

            if (cedulaNorm != null && !string.Equals(cedulaNorm, IdentificacionFiscalHelper.LimpiarParaComparacion(clienteOrigen.Rif), StringComparison.OrdinalIgnoreCase))
            {
                var candidatos = await _context.Clientes
                    .AsNoTracking()
                    .Where(c => c.EmpresaId == empresaId && c.Rif != null && c.Id != clienteOrigen.Id)
                    .Select(c => new { c.Nombre, c.Rif, c.NumeroHistoriaClinica })
                    .ToListAsync();
                var colision = candidatos.FirstOrDefault(c =>
                    IdentificacionFiscalHelper.LimpiarParaComparacion(c.Rif) == cedulaNorm);
                if (colision != null)
                {
                    throw new DuplicadoFiscalException(
                        $"La cédula {IdentificacionFiscalHelper.FormatearDocumentoVisual(cedulaNorm, tipoDocNorm)} ya está registrada para '{colision.Nombre}' ({colision.NumeroHistoriaClinica ?? "Sin HC"}). " +
                        "Use la opción de Fusionar / Vincular Historia para unificar ambos registros.");
                }
            }

            HistoriaClinica? hcActual = null;
            if (clienteOrigen.HistoriaClinicaId.HasValue)
            {
                hcActual = await _context.HistoriasClinicas
                    .FirstOrDefaultAsync(h => h.Id == clienteOrigen.HistoriaClinicaId.Value && h.EmpresaId == empresaId);
            }
            if (hcActual == null)
            {
                hcActual = await AsignarHistoriaAlCrearClienteAsync(clienteOrigen, usuarioSolicitante);
            }
            if (hcActual == null)
            {
                var (numHc, corr) = await GenerarSiguienteNumeroHistoriaAsync(empresaId);
                hcActual = new HistoriaClinica
                {
                    EmpresaId = empresaId,
                    NumeroHistoria = numHc,
                    CorrelativoNumerico = corr,
                    CedulaPrincipal = cedulaNorm ?? clienteOrigen.Rif,
                    NombrePaciente = nombreNorm ?? clienteOrigen.Nombre,
                    Activa = true,
                    FechaCreacion = DateTime.UtcNow
                };
                _context.HistoriasClinicas.Add(hcActual);
                await _context.SaveChangesAsync();
                clienteOrigen.HistoriaClinicaId = hcActual.Id;
                clienteOrigen.NumeroHistoriaClinica = hcActual.NumeroHistoria;
                clienteOrigen.EsPaciente = true;
            }

            var cedulaAnterior = clienteOrigen.Rif;
            var nombreAnterior = clienteOrigen.Nombre;
            if (cedulaNorm != null)
            {
                clienteOrigen.Rif = cedulaNorm;
                clienteOrigen.TipoIdentificacion = tipoDocNorm ?? clienteOrigen.TipoIdentificacion;
                hcActual.CedulaPrincipal = cedulaNorm;
            }
            if (nombreNorm != null)
            {
                clienteOrigen.Nombre = nombreNorm;
                hcActual.NombrePaciente = nombreNorm;
            }
            hcActual.FechaActualizacion = DateTime.UtcNow;

            var auditCorr = new HistoriaClinicaAuditoria
            {
                EmpresaId = empresaId,
                HistoriaClinicaId = hcActual.Id,
                TipoEvento = "CORRECCION_CEDULA",
                HistoriaAnterior = hcActual.NumeroHistoria,
                HistoriaNueva = hcActual.NumeroHistoria,
                CedulaAnterior = cedulaAnterior,
                CedulaNueva = clienteOrigen.Rif,
                NombreAnterior = nombreAnterior,
                NombreNuevo = clienteOrigen.Nombre,
                ClienteOrigenId = clienteOrigen.Id,
                ClienteDestinoId = clienteOrigen.Id,
                Motivo = string.IsNullOrWhiteSpace(motivo) ? "Corrección de cédula con autorización de supervisor" : motivo.Trim(),
                UsuarioSolicitante = usuarioSolicitante,
                SupervisorAutorizador = supervisorAutorizador,
                Fecha = DateTime.UtcNow
            };
            _context.HistoriasClinicasAuditoria.Add(auditCorr);
            await _context.SaveChangesAsync();

            return (clienteOrigen, hcActual, auditCorr);
        }

        private static int ExtraerCorrelativo(string numero)
        {
            if (string.IsNullOrWhiteSpace(numero)) return 0;
            var m = RegexHcNumerico.Match(numero);
            if (m.Success && int.TryParse(m.Groups[1].Value, out var n)) return n;
            return int.TryParse(numero.Trim(), out var soloNum) ? soloNum : 0;
        }
    }
}
