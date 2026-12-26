import React, { useState, useEffect, useContext } from 'react';
import { ConfigContext, normalizarRol, esRolSupervisor } from '../Context/ConfigContext';
import InputIdentificacionFiscal from './Common/InputIdentificacionFiscal';
import AuditoriaExpedienteCxc from './Clinica/AuditoriaExpedienteCxc';
import {
    formatearDocumentoVisual,
    normalizarMayusculas,
    descomponerDocumento,
    validarDocumentoFiscal
} from '../Utils/identificacionFiscal';

// RIF de persona JURÍDICA (J-/G-) vs persona natural (V-/E-/P-).
const esJuridico = (rif) => /^[JG]/.test(String(rif || '').trim().toUpperCase());
const esClienteEventual = (rif) => String(rif || '').replace(/[\s.-]/g, '').toUpperCase() === 'V000000000';

const fmtHc = (hc) => {
    if (!hc) return '';
    return String(hc).toUpperCase().startsWith('HC-') ? hc : `HC-${hc}`;
};

// Rol unificado Cliente–Paciente (solo se muestra en empresas ERP_CLINICA).
const rolDe = (c) => {
    if (c.esPaciente) return c.numeroHistoriaClinica ? `Paciente ${fmtHc(c.numeroHistoriaClinica)}` : 'Paciente';
    if (esJuridico(c.rif)) return 'Jurídico / Aseguradora';
    return 'Comercial';
};

const badgeRolEstilo = (c) => {
    if (c.esPaciente) return { background: '#d1fae5', color: '#047857' };
    if (esJuridico(c.rif)) return { background: '#e0f2fe', color: '#0369a1' };
    return { background: '#f1f5f9', color: '#475569' };
};

const CLIENTE_VACIO = {
    rif: '',
    tipoIdentificacion: 'RIF',
    nombre: '',
    telefono: '',
    email: '',
    direccion: '',
    permitirCredito: false,
    esPaciente: false,
    numeroHistoriaClinica: '',
    fechaNacimiento: ''
};

const extraerMensajeError = async (res, fallback) => {
    if (res.status === 403) return 'No tiene permisos suficientes para ejecutar esta acción.';
    const texto = await res.text().catch(() => '');
    if (!texto) return fallback;
    try {
        const parsed = JSON.parse(texto);
        return parsed?.message || texto;
    } catch {
        return texto;
    }
};

const Clientes = () => {
    const { API_URL, empresaActiva, rolEnEmpresaActiva, user } = useContext(ConfigContext);
    const empresaId = Number(empresaActiva?.id ?? 0);
    const tipoPerfil = empresaActiva?.tipoPerfil || 'CONTABLE';
    const esClinica = String(tipoPerfil).toUpperCase() === 'ERP_CLINICA';
    const esOperativo = ['ERP_CLINICA', 'ERP_COMERCIAL'].includes(String(tipoPerfil).toUpperCase());

    const rolActual = normalizarRol(rolEnEmpresaActiva || empresaActiva?.rolEnEmpresa || user?.rol);
    const esSupervisor = esRolSupervisor(rolActual, user?.rol);
    const puedeCrearEditar = ['AdminEmpresa', 'AdministradorSistema', 'Contador', 'FacturacionCaja'].includes(rolActual) || esSupervisor;
    const puedeEliminar = ['AdminEmpresa', 'AdministradorSistema', 'Contador'].includes(rolActual) || esSupervisor;
    const puedeCorregirHc = esClinica && (['AdminEmpresa', 'AdministradorSistema', 'FacturacionCaja'].includes(rolActual) || esSupervisor);

    const [clientes, setClientes] = useState([]);
    const [busqueda, setBusqueda] = useState('');
    const [loading, setLoading] = useState(false);
    const [guardando, setGuardando] = useState(false);
    const [mostrarModal, setMostrarModal] = useState(false);
    const [editandoId, setEditandoId] = useState(null);

    const [modalHc, setModalHc] = useState(false);
    const [clienteHcSel, setClienteHcSel] = useState(null);
    const [historiasHc, setHistoriasHc] = useState([]);
    const [formHc, setFormHc] = useState({
        nuevaCedula: '', tipoIdentificacion: 'RIF', nuevoNombre: '', historiaClinicaDestinoId: '',
        motivo: '', usernameSupervisor: '', claveSupervisor: ''
    });
    const [modalAuditoria, setModalAuditoria] = useState(false);
    const [auditorias, setAuditorias] = useState([]);
    const [auditoriaFinancieraTarget, setAuditoriaFinancieraTarget] = useState(null);

    const [nuevoCliente, setNuevoCliente] = useState({ ...CLIENTE_VACIO });

    const getAuthHeaders = (incluirJson = true) => {
        const token = localStorage.getItem('token') || sessionStorage.getItem('token') || '';
        const headers = { 'Authorization': `Bearer ${token}` };
        if (incluirJson) headers['Content-Type'] = 'application/json';
        return headers;
    };

    const listarClientes = async () => {
        if (empresaId <= 0) {
            setClientes([]);
            setLoading(false);
            return;
        }
        try {
            setLoading(true);
            const term = busqueda.trim();
            const url = term.length > 0
                ? `${API_URL}/Clientes/buscar/${encodeURIComponent(term)}?empresaId=${empresaId}`
                : `${API_URL}/Clientes?empresaId=${empresaId}`;

            const res = await fetch(url, {
                method: 'GET',
                headers: getAuthHeaders(false)
            });
            if (res.ok) {
                const data = await res.json();
                setClientes(Array.isArray(data) ? data : (data?.$values || []));
            } else if (res.status === 401) {
                console.error('No autorizado. Redirigir al login si es necesario.');
            }
        } catch (error) {
            console.error('Error cargando clientes:', error);
        } finally {
            setLoading(false);
        }
    };

    useEffect(() => {
        setMostrarModal(false);
        setEditandoId(null);
        setModalHc(false);
        setModalAuditoria(false);
    }, [empresaId]);

    useEffect(() => {
        const delayDebounce = setTimeout(() => {
            listarClientes();
        }, 300);
        return () => clearTimeout(delayDebounce);
        // eslint-disable-next-line react-hooks/exhaustive-deps
    }, [busqueda, empresaId]);

    const abrirNuevo = () => {
        setEditandoId(null);
        setNuevoCliente({ ...CLIENTE_VACIO });
        setMostrarModal(true);
    };

    const abrirEdicion = (cliente) => {
        setEditandoId(cliente.id);
        setNuevoCliente({
            rif: cliente.rif || '',
            tipoIdentificacion: cliente.tipoIdentificacion || 'RIF',
            nombre: cliente.nombre || '',
            telefono: cliente.telefono || '',
            email: cliente.email || '',
            direccion: cliente.direccion || '',
            permitirCredito: Boolean(cliente.permitirCredito),
            esPaciente: Boolean(cliente.esPaciente),
            numeroHistoriaClinica: cliente.numeroHistoriaClinica || '',
            fechaNacimiento: cliente.fechaNacimiento ? String(cliente.fechaNacimiento).slice(0, 10) : ''
        });
        setMostrarModal(true);
    };

    const cerrarModal = () => {
        setMostrarModal(false);
        setEditandoId(null);
        setNuevoCliente({ ...CLIENTE_VACIO });
    };

    const handleGuardar = async (e) => {
        e.preventDefault();
        if (empresaId <= 0) {
            alert('❌ No hay una empresa activa seleccionada.');
            return;
        }

        const nombreNorm = normalizarMayusculas(nuevoCliente.nombre);
        const dirNorm = normalizarMayusculas(nuevoCliente.direccion);
        if (!nombreNorm) {
            alert('❌ El nombre o razón social es obligatorio.');
            return;
        }

        const partesDoc = descomponerDocumento(nuevoCliente.rif, nuevoCliente.tipoIdentificacion, true);
        let rifEnviar = null;
        let tipoEnviar = nuevoCliente.tipoIdentificacion || 'RIF';

        if (partesDoc.numero) {
            const validDoc = validarDocumentoFiscal({
                ...partesDoc,
                exigirRif: false,
                permitirClienteEventual: true
            });
            if (!validDoc.valido) {
                alert('❌ ' + validDoc.error);
                return;
            }
            rifEnviar = validDoc.canonico;
            tipoEnviar = validDoc.tipoIdentificacion;
        } else if (!nuevoCliente.numeroHistoriaClinica?.trim()) {
            alert('❌ Indique el RIF / Cédula o el N° de Historia Clínica.');
            return;
        }

        const metodo = editandoId ? 'PUT' : 'POST';
        const url = editandoId ? `${API_URL}/Clientes/${editandoId}` : `${API_URL}/Clientes`;

        setGuardando(true);
        try {
            const payload = {
                ...nuevoCliente,
                rif: rifEnviar,
                tipoIdentificacion: tipoEnviar,
                nombre: nombreNorm,
                direccion: dirNorm || null,
                telefono: nuevoCliente.telefono?.trim() || null,
                email: nuevoCliente.email?.trim() || null,
                id: editandoId || 0,
                empresaId,
                esPaciente: Boolean(nuevoCliente.esPaciente),
                numeroHistoriaClinica: nuevoCliente.numeroHistoriaClinica?.trim() || null,
                fechaNacimiento: nuevoCliente.fechaNacimiento || null
            };

            const res = await fetch(url, {
                method: metodo,
                headers: getAuthHeaders(true),
                body: JSON.stringify(payload)
            });

            if (res.ok) {
                alert(editandoId ? '✅ Cliente actualizado correctamente.' : '✅ Cliente creado correctamente.');
                cerrarModal();
                listarClientes();
            } else {
                const msg = await extraerMensajeError(res, 'No se pudo guardar el cliente.');
                alert('❌ ' + msg);
            }
        } catch (error) {
            console.error('Error de red:', error);
            alert('❌ Error de conexión con el servidor.');
        } finally {
            setGuardando(false);
        }
    };

    const eliminarCliente = async (id) => {
        if (!window.confirm('¿Estás seguro de eliminar este cliente? Esta acción no se puede deshacer.')) return;

        try {
            const res = await fetch(`${API_URL}/Clientes/${id}`, {
                method: 'DELETE',
                headers: getAuthHeaders(false)
            });

            if (res.ok) {
                alert('✅ Cliente eliminado correctamente.');
                listarClientes();
            } else {
                const msg = await extraerMensajeError(res, 'No se pudo completar la acción.');
                alert('❌ Error al eliminar: ' + msg);
            }
        } catch (error) {
            console.error('Error de red:', error);
            alert('❌ Error de conexión al intentar eliminar.');
        }
    };

    const abrirGestionHc = async (c) => {
        setClienteHcSel(c);
        setFormHc({
            nuevaCedula: c.rif || '',
            tipoIdentificacion: c.tipoIdentificacion || 'RIF',
            nuevoNombre: c.nombre || '',
            historiaClinicaDestinoId: c.historiaClinicaId ? String(c.historiaClinicaId) : '',
            motivo: '',
            usernameSupervisor: '',
            claveSupervisor: ''
        });
        setModalHc(true);
        try {
            const res = await fetch(`${API_URL}/HistoriasClinicas/buscar?empresaId=${empresaId}`, { headers: getAuthHeaders(false) });
            if (res.ok) {
                const d = await res.json();
                setHistoriasHc(Array.isArray(d) ? d : (d?.$values || []));
            }
        } catch { /* ignorar */ }
    };

    const guardarCorreccionHc = async (e) => {
        e.preventDefault();
        if (!clienteHcSel) return;
        if (!esSupervisor && !formHc.claveSupervisor.trim()) {
            alert('Ingrese la clave de supervisor (AdminEmpresa / AdministradorSistema) para autorizar este cambio.');
            return;
        }
        try {
            const res = await fetch(`${API_URL}/HistoriasClinicas/corregir-o-fusionar`, {
                method: 'POST',
                headers: getAuthHeaders(true),
                body: JSON.stringify({
                    empresaId,
                    clienteOrigenId: clienteHcSel.id,
                    nuevaCedula: formHc.nuevaCedula.trim() || null,
                    tipoIdentificacion: formHc.tipoIdentificacion || 'RIF',
                    nuevoNombre: normalizarMayusculas(formHc.nuevoNombre) || null,
                    historiaClinicaDestinoId: formHc.historiaClinicaDestinoId ? Number(formHc.historiaClinicaDestinoId) : null,
                    motivo: formHc.motivo.trim() || null,
                    usernameSupervisor: formHc.usernameSupervisor.trim() || null,
                    claveSupervisor: formHc.claveSupervisor || null
                })
            });
            const d = await res.json().catch(() => null);
            if (res.ok) {
                alert('✅ ' + (d?.message || 'Historia clínica actualizada.'));
                setModalHc(false);
                listarClientes();
            } else {
                alert('❌ ' + (d?.message || 'Error al actualizar/fusionar.'));
            }
        } catch {
            alert('❌ Error de conexión.');
        }
    };

    const verBitacoraHc = async () => {
        if (empresaId <= 0) return;
        try {
            const res = await fetch(`${API_URL}/HistoriasClinicas/auditoria?empresaId=${empresaId}`, { headers: getAuthHeaders(false) });
            if (res.ok) {
                const d = await res.json();
                setAuditorias(Array.isArray(d) ? d : (d?.$values || []));
                setModalAuditoria(true);
            } else {
                const msg = await extraerMensajeError(res, 'No se pudo consultar la bitácora.');
                alert('❌ ' + msg);
            }
        } catch {
            alert('❌ Error consultando bitácora.');
        }
    };

    const labelEstilo = {
        display: 'block',
        fontSize: '0.72rem',
        fontWeight: 700,
        color: '#64748b',
        textTransform: 'uppercase',
        marginBottom: '4px'
    };

    return (
        <div className="modulo-container">
            <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', flexWrap: 'wrap', gap: '12px', marginBottom: '18px' }}>
                <div>
                    <h2 style={{ margin: 0, fontSize: '1.45rem', color: '#0f172a' }}>Gestión de Clientes</h2>
                    <p style={{ margin: '4px 0 0', color: '#64748b', fontSize: '0.88rem' }}>
                        Administra la base de datos{esClinica ? ' de clientes/pacientes' : ''} y permisos de crédito
                    </p>
                </div>
                <div style={{ display: 'flex', gap: '8px', flexWrap: 'wrap' }}>
                    {esClinica && (
                        <button
                            type="button"
                            onClick={verBitacoraHc}
                            style={{
                                background: '#334155',
                                color: '#fff',
                                border: 'none',
                                padding: '10px 16px',
                                borderRadius: '8px',
                                fontWeight: 700,
                                fontSize: '0.85rem',
                                cursor: 'pointer'
                            }}
                        >
                            📜 Auditoría HC
                        </button>
                    )}
                    {puedeCrearEditar && (
                        <button
                            type="button"
                            onClick={abrirNuevo}
                            className="btn-primary"
                            style={{ padding: '10px 18px', borderRadius: '8px', fontWeight: 700 }}
                        >
                            + NUEVO CLIENTE
                        </button>
                    )}
                </div>
            </div>

            <div style={{ marginBottom: '16px' }}>
                <input
                    type="text"
                    placeholder={esClinica ? 'Buscar por nombre, RIF/CI o N° Historia Clínica...' : 'Buscar por nombre o RIF...'}
                    value={busqueda}
                    onChange={(e) => setBusqueda(e.target.value)}
                />
            </div>

            <div style={{ overflowX: 'auto', background: '#fff', border: '1px solid #e2e8f0', borderRadius: '10px' }}>
                <table style={{ marginTop: 0 }}>
                    <thead>
                        <tr>
                            <th>RIF / CI</th>
                            <th>Nombre / Razón Social</th>
                            <th>Teléfono / Correo</th>
                            <th style={{ textAlign: 'center' }}>Crédito</th>
                            {esClinica && <th>Rol</th>}
                            <th style={{ textAlign: 'center' }}>Acciones</th>
                        </tr>
                    </thead>
                    <tbody>
                        {loading ? (
                            <tr>
                                <td colSpan={esClinica ? 6 : 5} style={{ textAlign: 'center', padding: '24px', color: '#64748b' }}>
                                    Cargando clientes...
                                </td>
                            </tr>
                        ) : clientes.length === 0 ? (
                            <tr>
                                <td colSpan={esClinica ? 6 : 5} style={{ textAlign: 'center', padding: '24px', color: '#94a3b8' }}>
                                    No se encontraron clientes registrados.
                                </td>
                            </tr>
                        ) : clientes.map(c => (
                            <tr key={c.id}>
                                <td style={{ fontFamily: 'monospace', fontSize: '0.85rem' }}>
                                    {formatearDocumentoVisual(c.rif, c.tipoIdentificacion) || 'S/RIF'}
                                </td>
                                <td style={{ fontWeight: 700, color: '#334155' }}>{c.nombre}</td>
                                <td style={{ fontSize: '0.8rem', color: '#475569' }}>
                                    <div>{c.telefono || 'N/A'}</div>
                                    {c.email && <div style={{ color: '#2563eb' }}>{c.email}</div>}
                                </td>
                                <td style={{ textAlign: 'center' }}>
                                    <span style={{
                                        display: 'inline-block',
                                        padding: '3px 10px',
                                        borderRadius: '999px',
                                        fontSize: '0.7rem',
                                        fontWeight: 800,
                                        background: c.permitirCredito ? '#dcfce7' : '#f1f5f9',
                                        color: c.permitirCredito ? '#15803d' : '#64748b'
                                    }}>
                                        {c.permitirCredito ? '✅ APTO' : '❌ NO'}
                                    </span>
                                </td>
                                {esClinica && (
                                    <td>
                                        <span style={{
                                            display: 'inline-block',
                                            padding: '3px 9px',
                                            borderRadius: '999px',
                                            fontSize: '0.72rem',
                                            fontWeight: 700,
                                            ...badgeRolEstilo(c)
                                        }}>
                                            {rolDe(c)}
                                        </span>
                                    </td>
                                )}
                                <td style={{ textAlign: 'center' }}>
                                    <div style={{ display: 'flex', gap: '6px', justifyContent: 'center', flexWrap: 'wrap' }}>
                                        {puedeCrearEditar && (
                                            <button
                                                type="button"
                                                onClick={() => abrirEdicion(c)}
                                                style={{
                                                    color: '#1d4ed8',
                                                    background: '#eff6ff',
                                                    border: '1px solid #bfdbfe',
                                                    padding: '5px 10px',
                                                    borderRadius: '6px',
                                                    fontWeight: 700,
                                                    fontSize: '0.75rem',
                                                    cursor: 'pointer'
                                                }}
                                            >
                                                EDITAR
                                            </button>
                                        )}
                                        {esOperativo && (
                                            <button
                                                type="button"
                                                onClick={() => setAuditoriaFinancieraTarget({
                                                    modo: (esClinica && c.historiaClinicaId) ? 'HISTORIA' : 'PAGADOR',
                                                    historiaClinicaId: c.historiaClinicaId || null,
                                                    clienteId: c.id,
                                                    nombre: c.nombre
                                                })}
                                                style={{
                                                    color: '#0f766e',
                                                    background: '#ecfeff',
                                                    border: '1px solid #99f6e4',
                                                    padding: '5px 10px',
                                                    borderRadius: '6px',
                                                    fontWeight: 700,
                                                    fontSize: '0.75rem',
                                                    cursor: 'pointer'
                                                }}
                                                title="Auditar historia clínica, facturas y abonos"
                                            >
                                                📊 AUDITORÍA
                                            </button>
                                        )}
                                        {puedeCorregirHc && !esJuridico(c.rif) && !esClienteEventual(c.rif) && (
                                            <button
                                                type="button"
                                                onClick={() => abrirGestionHc(c)}
                                                style={{
                                                    color: '#b45309',
                                                    background: '#fffbeb',
                                                    border: '1px solid #fde68a',
                                                    padding: '5px 10px',
                                                    borderRadius: '6px',
                                                    fontWeight: 700,
                                                    fontSize: '0.75rem',
                                                    cursor: 'pointer'
                                                }}
                                                title="Corregir Cédula o Fusionar Historia Clínica (Supervisor)"
                                            >
                                                🔗 CÉDULA/HC
                                            </button>
                                        )}
                                        {puedeEliminar && (
                                            <button
                                                type="button"
                                                onClick={() => eliminarCliente(c.id)}
                                                style={{
                                                    color: '#dc2626',
                                                    background: '#fef2f2',
                                                    border: '1px solid #fecaca',
                                                    padding: '5px 10px',
                                                    borderRadius: '6px',
                                                    fontWeight: 700,
                                                    fontSize: '0.75rem',
                                                    cursor: 'pointer'
                                                }}
                                            >
                                                ELIMINAR
                                            </button>
                                        )}
                                    </div>
                                </td>
                            </tr>
                        ))}
                    </tbody>
                </table>
            </div>

            {/* MODAL ÚNICO PARA CREAR / EDITAR */}
            {mostrarModal && (
                <div className="modal-overlay" style={{ padding: '16px', zIndex: 1000 }}>
                    <div
                        className="modulo-container"
                        style={{
                            width: '480px',
                            maxWidth: '96vw',
                            maxHeight: '92vh',
                            overflowY: 'auto',
                            padding: 0,
                            borderRadius: '14px',
                            boxShadow: '0 20px 45px rgba(15, 23, 42, 0.3)'
                        }}
                    >
                        <div style={{
                            background: editandoId ? '#f97316' : '#2563eb',
                            padding: '14px 18px',
                            color: '#fff',
                            display: 'flex',
                            justifyContent: 'space-between',
                            alignItems: 'center'
                        }}>
                            <h3 style={{ margin: 0, fontSize: '1.05rem', fontWeight: 700 }}>
                                {editandoId ? 'MODIFICAR CLIENTE' : 'REGISTRAR NUEVO CLIENTE'}
                            </h3>
                            <button
                                type="button"
                                onClick={cerrarModal}
                                style={{ background: 'transparent', border: 'none', color: '#fff', fontSize: '1.1rem', cursor: 'pointer', fontWeight: 700 }}
                                title="Cerrar"
                            >
                                ✕
                            </button>
                        </div>

                        <form onSubmit={handleGuardar} style={{ padding: '18px', display: 'grid', gap: '12px' }}>
                            <div>
                                <InputIdentificacionFiscal
                                    key={editandoId ?? 'nuevo'}
                                    label="RIF / Cédula (CI)"
                                    value={nuevoCliente.rif}
                                    tipoIdentificacion={nuevoCliente.tipoIdentificacion}
                                    permitirSoloCedula={true}
                                    permitirClienteEventual={true}
                                    tema="light"
                                    onChange={(res) => setNuevoCliente((prev) => ({
                                        ...prev,
                                        rif: res.valido ? res.canonico : res.rawCanonicoParcial,
                                        tipoIdentificacion: res.tipoIdentificacion
                                    }))}
                                />
                            </div>

                            <div>
                                <label style={labelEstilo}>Nombre / Razón Social *</label>
                                <input
                                    required
                                    type="text"
                                    style={{ textTransform: 'uppercase' }}
                                    value={nuevoCliente.nombre}
                                    onChange={e => setNuevoCliente({ ...nuevoCliente, nombre: e.target.value.toUpperCase() })}
                                    onBlur={e => setNuevoCliente({ ...nuevoCliente, nombre: normalizarMayusculas(e.target.value) })}
                                />
                            </div>

                            <div style={{ display: 'grid', gridTemplateColumns: '1fr 1fr', gap: '12px', alignItems: 'end' }}>
                                <div>
                                    <label style={labelEstilo}>Teléfono</label>
                                    <input
                                        type="text"
                                        value={nuevoCliente.telefono}
                                        onChange={e => setNuevoCliente({ ...nuevoCliente, telefono: e.target.value })}
                                    />
                                </div>
                                <div style={{ paddingBottom: '8px' }}>
                                    <label style={{ display: 'flex', alignItems: 'center', gap: '8px', cursor: 'pointer' }}>
                                        <input
                                            type="checkbox"
                                            style={{ width: '16px', height: '16px' }}
                                            checked={nuevoCliente.permitirCredito}
                                            onChange={e => setNuevoCliente({ ...nuevoCliente, permitirCredito: e.target.checked })}
                                        />
                                        <span style={{ fontSize: '0.88rem', fontWeight: 700, color: '#334155' }}>Apto Crédito</span>
                                    </label>
                                </div>
                            </div>

                            <div>
                                <label style={labelEstilo}>Correo Electrónico (Facturación Digital)</label>
                                <input
                                    type="email"
                                    placeholder="cliente@correo.com"
                                    value={nuevoCliente.email}
                                    onChange={e => setNuevoCliente({ ...nuevoCliente, email: e.target.value })}
                                />
                            </div>

                            <div>
                                <label style={labelEstilo}>Dirección (máx. 255 caracteres)</label>
                                <textarea
                                    maxLength={255}
                                    style={{ minHeight: '72px', textTransform: 'uppercase' }}
                                    value={nuevoCliente.direccion}
                                    onChange={e => setNuevoCliente({ ...nuevoCliente, direccion: e.target.value.toUpperCase() })}
                                    onBlur={e => setNuevoCliente({ ...nuevoCliente, direccion: normalizarMayusculas(e.target.value) })}
                                />
                            </div>

                            {esClinica && (
                                <div style={{ display: 'grid', gap: '10px', borderTop: '1px solid #e2e8f0', paddingTop: '12px' }}>
                                    <label style={{ display: 'flex', alignItems: 'center', gap: '8px', cursor: 'pointer' }}>
                                        <input
                                            type="checkbox"
                                            style={{ width: '16px', height: '16px' }}
                                            checked={nuevoCliente.esPaciente}
                                            onChange={e => setNuevoCliente({ ...nuevoCliente, esPaciente: e.target.checked })}
                                        />
                                        <span style={{ fontSize: '0.88rem', fontWeight: 700, color: '#334155' }}>Es Paciente (módulo clínico)</span>
                                    </label>

                                    <div>
                                        <label style={labelEstilo}>N° Historia Clínica</label>
                                        <input
                                            type="text"
                                            placeholder="Automático al guardar (HC-000001)"
                                            value={nuevoCliente.numeroHistoriaClinica}
                                            onChange={e => setNuevoCliente({ ...nuevoCliente, numeroHistoriaClinica: e.target.value })}
                                        />
                                    </div>
                                </div>
                            )}

                            <div style={{ display: 'flex', gap: '10px', paddingTop: '6px' }}>
                                <button
                                    type="button"
                                    onClick={cerrarModal}
                                    style={{
                                        flex: 1,
                                        padding: '11px',
                                        background: '#f1f5f9',
                                        color: '#475569',
                                        border: '1px solid #cbd5e1',
                                        borderRadius: '8px',
                                        fontWeight: 700,
                                        cursor: 'pointer'
                                    }}
                                >
                                    CANCELAR
                                </button>
                                <button
                                    type="submit"
                                    disabled={guardando}
                                    style={{
                                        flex: 1,
                                        padding: '11px',
                                        background: editandoId ? '#f97316' : '#2563eb',
                                        color: '#fff',
                                        border: 'none',
                                        borderRadius: '8px',
                                        fontWeight: 700,
                                        cursor: 'pointer'
                                    }}
                                >
                                    {guardando ? 'GUARDANDO...' : (editandoId ? 'ACTUALIZAR' : 'GUARDAR')}
                                </button>
                            </div>
                        </form>
                    </div>
                </div>
            )}

            {/* MODAL CORREGIR CÉDULA / FUSIONAR HISTORIA */}
            {esClinica && modalHc && clienteHcSel && (
                <div className="modal-overlay" style={{ padding: '16px', zIndex: 1000 }}>
                    <div
                        className="modulo-container"
                        style={{
                            width: '480px',
                            maxWidth: '96vw',
                            maxHeight: '92vh',
                            overflowY: 'auto',
                            padding: 0,
                            borderRadius: '14px',
                            boxShadow: '0 20px 45px rgba(15, 23, 42, 0.3)'
                        }}
                    >
                        <div style={{ background: '#d97706', padding: '14px 18px', color: '#fff', display: 'flex', justifyContent: 'space-between', alignItems: 'center' }}>
                            <strong style={{ fontSize: '0.98rem' }}>🔗 CORREGIR CÉDULA / FUSIONAR HISTORIA</strong>
                            <button
                                type="button"
                                onClick={() => setModalHc(false)}
                                style={{ background: 'transparent', border: 'none', color: '#fff', fontSize: '1.1rem', cursor: 'pointer', fontWeight: 700 }}
                            >
                                ✕
                            </button>
                        </div>

                        <form onSubmit={guardarCorreccionHc} style={{ padding: '18px', display: 'grid', gap: '12px', fontSize: '0.88rem' }}>
                            <div style={{ padding: '8px 10px', background: '#f8fafc', border: '1px solid #e2e8f0', borderRadius: '6px', fontSize: '0.8rem' }}>
                                <b>{clienteHcSel.nombre}</b> · RIF actual: <code>{formatearDocumentoVisual(clienteHcSel.rif, clienteHcSel.tipoIdentificacion) || 'S/R'}</code> · HC: <b>{clienteHcSel.numeroHistoriaClinica || 'S/HC'}</b>
                            </div>

                            <div>
                                <InputIdentificacionFiscal
                                    key={`hc-${clienteHcSel.id}`}
                                    label="Nueva Cédula / RIF"
                                    value={formHc.nuevaCedula}
                                    tipoIdentificacion={formHc.tipoIdentificacion}
                                    permitirSoloCedula={true}
                                    tema="light"
                                    onChange={(res) => setFormHc((prev) => ({
                                        ...prev,
                                        nuevaCedula: res.valido ? res.canonico : res.rawCanonicoParcial,
                                        tipoIdentificacion: res.tipoIdentificacion
                                    }))}
                                />
                            </div>

                            <div>
                                <label style={labelEstilo}>Nombre</label>
                                <input
                                    type="text"
                                    style={{ textTransform: 'uppercase' }}
                                    value={formHc.nuevoNombre}
                                    onChange={e => setFormHc({ ...formHc, nuevoNombre: e.target.value.toUpperCase() })}
                                    onBlur={e => setFormHc({ ...formHc, nuevoNombre: normalizarMayusculas(e.target.value) })}
                                />
                            </div>

                            <div>
                                <label style={labelEstilo}>Fusionar con Historia existente (opc.)</label>
                                <select
                                    value={formHc.historiaClinicaDestinoId}
                                    onChange={e => setFormHc({ ...formHc, historiaClinicaDestinoId: e.target.value })}
                                >
                                    <option value="">— Mantener historia actual —</option>
                                    {historiasHc.map(h => (
                                        <option key={h.id} value={h.id}>{h.numeroHistoria} · {h.nombrePaciente} ({h.cedulaPrincipal || 'S/C'})</option>
                                    ))}
                                </select>
                            </div>

                            <div>
                                <label style={labelEstilo}>Motivo del cambio (auditoría)</label>
                                <input
                                    type="text"
                                    placeholder="Motivo de corrección o fusión"
                                    value={formHc.motivo}
                                    onChange={e => setFormHc({ ...formHc, motivo: e.target.value })}
                                />
                            </div>

                            <div style={{ background: '#fffbeb', border: '1px solid #fde68a', padding: '10px', borderRadius: '8px', display: 'grid', gap: '8px' }}>
                                <div style={{ fontSize: '0.78rem', fontWeight: 700, color: '#92400e' }}>
                                    🔐 Clave de Supervisor (AdminEmpresa / AdministradorSistema)
                                </div>
                                <div style={{ display: 'grid', gridTemplateColumns: '1fr 1fr', gap: '8px' }}>
                                    <input
                                        type="text"
                                        placeholder="Usuario supervisor (opc.)"
                                        value={formHc.usernameSupervisor}
                                        onChange={e => setFormHc({ ...formHc, usernameSupervisor: e.target.value })}
                                    />
                                    <input
                                        type="password"
                                        required={!esSupervisor}
                                        placeholder={esSupervisor ? 'Clave (opc. Admin)' : 'Clave supervisor *'}
                                        value={formHc.claveSupervisor}
                                        onChange={e => setFormHc({ ...formHc, claveSupervisor: e.target.value })}
                                        style={{ padding: '10px', border: '1px solid #e2e8f0', borderRadius: '6px', width: '100%', boxSizing: 'border-box' }}
                                    />
                                </div>
                            </div>

                            <div style={{ display: 'flex', gap: '10px', paddingTop: '4px' }}>
                                <button
                                    type="button"
                                    onClick={() => setModalHc(false)}
                                    style={{
                                        flex: 1,
                                        padding: '10px',
                                        background: '#f1f5f9',
                                        color: '#475569',
                                        border: '1px solid #cbd5e1',
                                        borderRadius: '8px',
                                        fontWeight: 700,
                                        cursor: 'pointer'
                                    }}
                                >
                                    CANCELAR
                                </button>
                                <button
                                    type="submit"
                                    style={{
                                        flex: 1,
                                        padding: '10px',
                                        background: '#d97706',
                                        color: '#fff',
                                        border: 'none',
                                        borderRadius: '8px',
                                        fontWeight: 700,
                                        cursor: 'pointer'
                                    }}
                                >
                                    CONFIRMAR
                                </button>
                            </div>
                        </form>
                    </div>
                </div>
            )}

            {/* MODAL AUDITORÍA HISTORIAS CLÍNICAS */}
            {esClinica && modalAuditoria && (
                <div className="modal-overlay" style={{ padding: '16px', zIndex: 1000 }}>
                    <div
                        className="modulo-container"
                        style={{
                            width: '860px',
                            maxWidth: '96vw',
                            maxHeight: '88vh',
                            display: 'flex',
                            flexDirection: 'column',
                            padding: 0,
                            borderRadius: '14px',
                            overflow: 'hidden',
                            boxShadow: '0 20px 45px rgba(15, 23, 42, 0.3)'
                        }}
                    >
                        <div style={{ background: '#1e293b', padding: '14px 18px', color: '#fff', fontWeight: 700, display: 'flex', justifyContent: 'space-between', alignItems: 'center' }}>
                            <span>📜 Bitácora de Historias Clínicas (Antes / Después)</span>
                            <button
                                type="button"
                                onClick={() => setModalAuditoria(false)}
                                style={{ background: 'transparent', border: 'none', color: '#cbd5e1', fontSize: '1.1rem', cursor: 'pointer', fontWeight: 700 }}
                            >
                                ✕
                            </button>
                        </div>
                        <div style={{ padding: '16px', overflowY: 'auto' }}>
                            <table style={{ marginTop: 0 }}>
                                <thead>
                                    <tr>
                                        <th>Fecha</th>
                                        <th>Evento</th>
                                        <th>Historia (Antes → Después)</th>
                                        <th>Cédula (Antes → Después)</th>
                                        <th>Supervisor</th>
                                        <th>Motivo / Registros</th>
                                    </tr>
                                </thead>
                                <tbody>
                                    {auditorias.map(a => (
                                        <tr key={a.id}>
                                            <td style={{ fontSize: '0.78rem' }}>{new Date(a.fecha).toLocaleString('es-VE')}</td>
                                            <td style={{ fontWeight: 700, fontSize: '0.78rem' }}>{a.tipoEvento}</td>
                                            <td style={{ fontSize: '0.8rem' }}>{a.historiaAnterior || '—'} → <b>{a.historiaNueva || '—'}</b></td>
                                            <td style={{ fontSize: '0.8rem' }}>{a.cedulaAnterior || '—'} → <b>{a.cedulaNueva || '—'}</b></td>
                                            <td style={{ fontSize: '0.8rem' }}>{a.supervisorAutorizador || a.usuarioSolicitante}</td>
                                            <td style={{ fontSize: '0.8rem' }}>{a.motivo}{a.registrosReasignados ? ` (${a.registrosReasignados})` : ''}</td>
                                        </tr>
                                    ))}
                                    {auditorias.length === 0 && (
                                        <tr><td colSpan={6} style={{ textAlign: 'center', padding: '24px', color: '#94a3b8' }}>Sin registros aún.</td></tr>
                                    )}
                                </tbody>
                            </table>
                        </div>
                    </div>
                </div>
            )}

            {/* MODAL AUDITORÍA FINANCIERA HISTORIA CLÍNICA / PAGADOR */}
            {esOperativo && auditoriaFinancieraTarget && (
                <div className="modal-overlay" style={{ padding: '16px', zIndex: 1000 }}>
                    <div
                        className="modulo-container"
                        style={{
                            width: '1120px',
                            maxWidth: '97vw',
                            maxHeight: '92vh',
                            display: 'flex',
                            flexDirection: 'column',
                            padding: 0,
                            borderRadius: '14px',
                            overflow: 'hidden',
                            boxShadow: '0 20px 45px rgba(15, 23, 42, 0.3)'
                        }}
                    >
                        <div style={{ background: '#0f172a', padding: '14px 18px', color: '#fff', fontWeight: 700, display: 'flex', justifyContent: 'space-between', alignItems: 'center' }}>
                            <span>📊 Auditoría de {esClinica ? 'Historia Clínica / Pagador' : 'Cliente / Pagador'} — {auditoriaFinancieraTarget.nombre}</span>
                            <button
                                type="button"
                                onClick={() => setAuditoriaFinancieraTarget(null)}
                                style={{ background: 'transparent', border: 'none', color: '#cbd5e1', fontSize: '1.1rem', cursor: 'pointer', fontWeight: 700 }}
                            >
                                ✕
                            </button>
                        </div>
                        <div style={{ padding: '16px', overflowY: 'auto' }}>
                            <AuditoriaExpedienteCxc
                                empresaId={empresaId}
                                API_URL={API_URL}
                                getAuthHeaders={getAuthHeaders}
                                tipoPerfil={tipoPerfil}
                                modoInicial={auditoriaFinancieraTarget.modo}
                                historiaClinicaIdInicial={auditoriaFinancieraTarget.historiaClinicaId}
                                clienteIdInicial={auditoriaFinancieraTarget.clienteId}
                            />
                        </div>
                    </div>
                </div>
            )}
        </div>
    );
};

export default Clientes;
