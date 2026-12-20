import React, { useState, useEffect, useContext } from 'react';
import { ConfigContext } from '../Context/ConfigContext';
import InputIdentificacionFiscal from './Common/InputIdentificacionFiscal';
import {
    formatearDocumentoVisual,
    normalizarMayusculas,
    descomponerDocumento,
    validarDocumentoFiscal
} from '../Utils/identificacionFiscal';

// RIF de persona JURÍDICA (J-/G-) vs persona natural (V-/E-/P-).
const esJuridico = (rif) => /^[JG]/.test(String(rif || '').trim().toUpperCase());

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

const rolBadgeClase = (c) => {
    if (c.esPaciente) return 'bg-emerald-100 text-emerald-700';
    if (esJuridico(c.rif)) return 'bg-sky-100 text-sky-700';
    return 'bg-gray-100 text-gray-500';
};

const Clientes = () => {
    const { API_URL, empresaActiva, user } = useContext(ConfigContext);
    const empresaId = Number(empresaActiva?.id ?? 1);
    const tipoPerfil = empresaActiva?.tipoPerfil || 'CONTABLE';
    const esClinica = tipoPerfil === 'ERP_CLINICA';
    const esSupervisor = ['AdminEmpresa', 'AdministradorSistema'].includes(empresaActiva?.rolEnEmpresa || user?.rol || '') || user?.rol === 'AdministradorSistema';
    const [clientes, setClientes] = useState([]);
    const [busqueda, setBusqueda] = useState('');
    const [_loading, setLoading] = useState(false);
    const [mostrarModal, setMostrarModal] = useState(false);
    const [editandoId, setEditandoId] = useState(null); // Para saber si creamos o editamos

    const [modalHc, setModalHc] = useState(false);
    const [clienteHcSel, setClienteHcSel] = useState(null);
    const [historiasHc, setHistoriasHc] = useState([]);
    const [formHc, setFormHc] = useState({
        nuevaCedula: '', tipoIdentificacion: 'RIF', nuevoNombre: '', historiaClinicaDestinoId: '',
        motivo: '', usernameSupervisor: '', claveSupervisor: ''
    });
    const [modalAuditoria, setModalAuditoria] = useState(false);
    const [auditorias, setAuditorias] = useState([]);

    const [nuevoCliente, setNuevoCliente] = useState({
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
    });
// --- FUNCIÓN PARA HEADERS CON TOKEN ---
    const getAuthHeaders = (incluirJson = true) => {
        const token = localStorage.getItem('token');
        const headers = {
            'Authorization': `Bearer ${token}`
        };
        if (incluirJson) {
            headers['Content-Type'] = 'application/json';
        }
        return headers;
    };

    // 1. CARGA INICIAL Y BÚSQUEDA
    useEffect(() => {
        const delayDebounce = setTimeout(() => {
            listarClientes();
        }, 300);
        return () => clearTimeout(delayDebounce);
    }, [busqueda]);

    const listarClientes = async () => {
        try {
            setLoading(true);
            // Si no hay búsqueda, podrías tener un endpoint GET /api/Clientes o usar la búsqueda vacía si el back lo permite
            const url = busqueda.length > 0 
                ? `${API_URL}/Clientes/buscar/${encodeURIComponent(busqueda)}?empresaId=${empresaId}` 
                : `${API_URL}/Clientes?empresaId=${empresaId}`;
            
            const res = await fetch(url, {
                method: 'GET',
                headers: getAuthHeaders(false) 
            });
            if (res.ok) {
                const data = await res.json();
                setClientes(data);
            } else if (res.status === 401) {
                console.error("No autorizado. Redirigir al login si es necesario.");
            }
        } catch (error) {
            console.error("Error:", error);
        } finally {
            setLoading(false);
        }
    };

    // 2. PREPARAR EDICIÓN
    const abrirEdicion = (cliente) => {
        setEditandoId(cliente.id);
        setNuevoCliente({
            rif: cliente.rif || '',
            tipoIdentificacion: cliente.tipoIdentificacion || 'RIF',
            nombre: cliente.nombre || '',
            telefono: cliente.telefono || '',
            email: cliente.email || '',
            direccion: cliente.direccion || '',
            permitirCredito: cliente.permitirCredito || false,
            esPaciente: cliente.esPaciente || false,
            numeroHistoriaClinica: cliente.numeroHistoriaClinica || '',
            fechaNacimiento: cliente.fechaNacimiento ? cliente.fechaNacimiento.slice(0, 10) : ''
        });
        setMostrarModal(true);
    };

    const cerrarModal = () => {
        setMostrarModal(false);
        setEditandoId(null);
        setNuevoCliente({ rif: '', tipoIdentificacion: 'RIF', nombre: '', telefono: '', email: '', direccion: '', permitirCredito: false, esPaciente: false, numeroHistoriaClinica: '', fechaNacimiento: '' });
    };

    // 3. GUARDAR (CREAR O EDITAR)
    const handleGuardar = async (e) => {
        e.preventDefault();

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

        try {
            const payload = {
                ...nuevoCliente,
                rif: rifEnviar,
                tipoIdentificacion: tipoEnviar,
                nombre: nombreNorm,
                direccion: dirNorm || null,
                id: editandoId || 0,
                empresaId,
                esPaciente: nuevoCliente.esPaciente || false,
                numeroHistoriaClinica: nuevoCliente.numeroHistoriaClinica || null,
                fechaNacimiento: nuevoCliente.fechaNacimiento || null
            };

            const res = await fetch(url, {
                method: metodo,
                headers: getAuthHeaders(true),
                body: JSON.stringify(payload)
            });

            if (res.ok) {
                alert("✅ Operación exitosa");
                cerrarModal();
                listarClientes();
            } else {
                const texto = await res.text();
                let msg = texto;
                try { msg = JSON.parse(texto)?.message || texto; } catch { /* texto plano */ }
                alert("❌ Error del servidor: " + msg);
            }
        } catch (error) {
            console.error("Error de red:", error);
            alert("❌ Error de conexión con el servidor.");
        }
    };
    const eliminarCliente = async (id) => {
    // 1. Confirmación de seguridad
    if (!window.confirm("¿Estás seguro de eliminar este cliente? Esta acción no se puede deshacer.")) return;

    try {
        const res = await fetch(`${API_URL}/Clientes/${id}`, {
            method: 'DELETE',
            headers: getAuthHeaders(false)
        });

        if (res.ok) {
            alert("✅ Cliente eliminado correctamente");
            listarClientes(); // Refresca la lista automáticamente
        } else {
            const errorMsg = await res.text();
            alert("❌ Error al eliminar: " + (errorMsg || "No se pudo completar la acción"));
        }
    } catch (error) {
        console.error("Error de red:", error);
        alert("❌ Error de conexión al intentar eliminar");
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
                alert('❌ ' + (d?.message || 'Error al actualizar/fusionar'));
            }
        } catch { alert('❌ Error de conexión'); }
    };

    const verBitacoraHc = async () => {
        try {
            const res = await fetch(`${API_URL}/HistoriasClinicas/auditoria?empresaId=${empresaId}`, { headers: getAuthHeaders(false) });
            if (res.ok) {
                const d = await res.json();
                setAuditorias(Array.isArray(d) ? d : (d?.$values || []));
                setModalAuditoria(true);
            }
        } catch { alert('❌ Error consultando bitácora'); }
    };

    return (
        <div className="modulo-container">
            <div className="flex justify-between items-center mb-6">
                <div>
                    <h2 className="text-2xl font-bold text-slate-800">Gestión de Clientes</h2>
                    <p className="text-slate-500 text-sm">Administra la base de datos y permisos de crédito</p>
                </div>
                <div className="flex gap-2">
                    {esClinica && (
                        <button
                            onClick={verBitacoraHc}
                            className="bg-slate-700 hover:bg-slate-800 text-white px-4 py-2 rounded-lg font-bold shadow transition-all text-sm"
                        >
                            📜 Auditoría HC
                        </button>
                    )}
                    <button 
                        onClick={() => setMostrarModal(true)}
                        className="bg-blue-600 hover:bg-blue-700 text-white px-6 py-2 rounded-lg font-bold shadow-lg transition-all"
                    >
                        + NUEVO CLIENTE
                    </button>
                </div>
            </div>

            <div className="mb-6">
                <input 
                    type="text"
                    placeholder="Buscar por nombre o RIF..."
                    className="w-full p-3 border rounded-xl shadow-sm focus:ring-2 focus:ring-blue-500 outline-none"
                    value={busqueda}
                    onChange={(e) => setBusqueda(e.target.value)}
                />
            </div>

            <div className="overflow-x-auto bg-white rounded-xl border">
                <table className="w-full text-left border-collapse">
                    <thead>
                        <tr className="bg-slate-50 border-b">
                            <th className="p-4 font-bold text-slate-600">RIF / CI</th>
                            <th className="p-4 font-bold text-slate-600">Nombre / Razón Social</th>
                            <th className="p-4 font-bold text-slate-600">Teléfono / Correo</th>
                            <th className="p-4 font-bold text-slate-600">Crédito</th>
                            {esClinica && <th className="p-4 font-bold text-slate-600">Rol</th>}
                            <th className="p-4 font-bold text-slate-600 text-center">Acciones</th>
                        </tr>
                    </thead>
                    <tbody>
                        {clientes.map(c => (
                            <tr key={c.id} className="border-b hover:bg-slate-50 transition-colors">
                                <td className="p-4 font-mono text-sm">{formatearDocumentoVisual(c.rif, c.tipoIdentificacion) || 'S/RIF'}</td>
                                <td className="p-4 font-bold text-slate-700">{c.nombre}</td>
                                <td className="p-4 text-slate-600 text-xs">
                                    <div>{c.telefono || 'N/A'}</div>
                                    {c.email && <div className="text-blue-600">{c.email}</div>}
                                </td>
                                <td className="p-4 text-center">
                                    <span className={`px-3 py-1 rounded-full text-[10px] font-black ${c.permitirCredito ? 'bg-green-100 text-green-700' : 'bg-gray-100 text-gray-400'}`}>
                                        {c.permitirCredito ? '✅ APTO' : '❌ NO'}
                                    </span>
                                </td>
                                {esClinica && (
                                    <td className="p-4">
                                        <span className={`px-2 py-1 rounded-full text-[10px] font-black ${rolBadgeClase(c)}`}>
                                            {rolDe(c)}
                                        </span>
                                    </td>
                                )}
                                <td className="p-4 text-center">
                                    <div className="flex gap-2 justify-center">
                                        <button 
                                            onClick={() => abrirEdicion(c)}
                                            className="text-blue-600 hover:text-blue-800 font-bold text-xs bg-blue-50 px-3 py-1.5 rounded transition-colors"
                                        >
                                            EDITAR
                                        </button>
                                        {esClinica && !esJuridico(c.rif) && (
                                            <button
                                                onClick={() => abrirGestionHc(c)}
                                                className="text-amber-700 hover:text-amber-900 font-bold text-xs bg-amber-50 px-3 py-1.5 rounded transition-colors"
                                                title="Corregir Cédula o Fusionar Historia Clínica (Supervisor)"
                                            >
                                                🔗 CÉDULA/HC
                                            </button>
                                        )}
                                        <button 
                                            onClick={() => eliminarCliente(c.id)}
                                            className="text-red-600 hover:text-red-800 font-bold text-xs bg-red-50 px-3 py-1.5 rounded transition-colors"
                                        >
                                            ELIMINAR
                                        </button>
                                    </div>
                                </td>
                            </tr>
                        ))}
                    </tbody>
                </table>
            </div>

            {/* MODAL ÚNICO PARA CREAR/EDITAR */}
            {mostrarModal && (
                <div className="fixed inset-0 bg-black/50 backdrop-blur-sm flex items-center justify-center z-[1000] p-4">
                    <div className="bg-white rounded-2xl shadow-2xl w-full max-w-md overflow-hidden">
                        <div className={`${editandoId ? 'bg-orange-500' : 'bg-blue-600'} p-4 text-white`}>
                            <h3 className="text-lg font-bold text-center">
                                {editandoId ? 'MODIFICAR CLIENTE' : 'REGISTRAR NUEVO CLIENTE'}
                            </h3>
                        </div>
                        
                        <form onSubmit={handleGuardar} className="p-6 space-y-4">
                            <div>
                                <InputIdentificacionFiscal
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
                                <label className="text-[10px] font-black text-slate-500 uppercase">Nombre / Razón Social</label>
                                <input required type="text" className="w-full p-2 border rounded-lg uppercase"
                                    value={nuevoCliente.nombre}
                                    onChange={e => setNuevoCliente({...nuevoCliente, nombre: e.target.value.toUpperCase()})}
                                    onBlur={e => setNuevoCliente({...nuevoCliente, nombre: normalizarMayusculas(e.target.value)})}/>
                            </div>

                            <div className="grid grid-cols-2 gap-4">
                                <div>
                                    <label className="text-[10px] font-black text-slate-500 uppercase">Teléfono</label>
                                    <input type="text" className="w-full p-2 border rounded-lg"
                                        value={nuevoCliente.telefono}
                                        onChange={e => setNuevoCliente({...nuevoCliente, telefono: e.target.value})}/>
                                </div>
                                <div className="flex items-end pb-2">
                                    <label className="flex items-center gap-2 cursor-pointer">
                                        <input type="checkbox" className="w-4 h-4"
                                            checked={nuevoCliente.permitirCredito}
                                            onChange={e => setNuevoCliente({...nuevoCliente, permitirCredito: e.target.checked})}/>
                                        <span className="text-sm font-bold text-slate-700">Apto Crédito</span>
                                    </label>
                                </div>
                            </div>

                            <div>
                                <label className="text-[10px] font-black text-slate-500 uppercase">Correo Electrónico (Facturación Digital)</label>
                                <input type="email" className="w-full p-2 border rounded-lg"
                                    placeholder="cliente@correo.com"
                                    value={nuevoCliente.email}
                                    onChange={e => setNuevoCliente({...nuevoCliente, email: e.target.value})}/>
                            </div>

                            <div>
                                <label className="text-[10px] font-black text-slate-500 uppercase">Dirección (máx. 255 caracteres)</label>
                                <textarea maxLength={255} className="w-full p-2 border rounded-lg h-20 uppercase"
                                    value={nuevoCliente.direccion}
                                    onChange={e => setNuevoCliente({...nuevoCliente, direccion: e.target.value.toUpperCase()})}
                                    onBlur={e => setNuevoCliente({...nuevoCliente, direccion: normalizarMayusculas(e.target.value)})}/>
                            </div>

                            {esClinica && (
                                <div className="space-y-4 border-t border-slate-100 pt-3 mt-2">
                                    <label className="flex items-center gap-2 cursor-pointer">
                                        <input type="checkbox" className="w-4 h-4"
                                            checked={nuevoCliente.esPaciente}
                                            onChange={e => setNuevoCliente({...nuevoCliente, esPaciente: e.target.checked})}/>
                                        <span className="text-sm font-bold text-slate-700">Es Paciente (módulo clínico)</span>
                                    </label>

                                    <div>
                                        <label className="text-[10px] font-black text-slate-500 uppercase">N° Historia Clínica</label>
                                        <input type="text" className="w-full p-2 border rounded-lg"
                                            placeholder="Automático al guardar (HC-000001)"
                                            value={nuevoCliente.numeroHistoriaClinica}
                                            onChange={e => setNuevoCliente({...nuevoCliente, numeroHistoriaClinica: e.target.value})}/>
                                    </div>
                                </div>
                            )}

                            <div className="flex gap-3 pt-2">
                                <button type="button" onClick={cerrarModal} 
                                    className="flex-1 py-3 bg-slate-100 text-slate-600 rounded-xl font-bold">CANCELAR</button>
                                <button type="submit" 
                                    className={`flex-1 py-3 text-white rounded-xl font-bold shadow-lg ${editandoId ? 'bg-orange-500' : 'bg-blue-600'}`}>
                                    {editandoId ? 'ACTUALIZAR' : 'GUARDAR'}
                                </button>
                            </div>
                        </form>
                    </div>
                </div>
            )}

            {esClinica && modalHc && clienteHcSel && (
                <div className="fixed inset-0 bg-black/50 backdrop-blur-sm flex items-center justify-center z-[1000] p-4">
                    <div className="bg-white rounded-2xl shadow-2xl w-full max-w-md overflow-hidden">
                        <div className="bg-amber-600 p-4 text-white font-bold text-center">
                            🔗 CORREGIR CÉDULA / FUSIONAR HISTORIA
                        </div>
                        <form onSubmit={guardarCorreccionHc} className="p-5 space-y-3 text-sm">
                            <div className="p-2 bg-slate-50 rounded border text-xs">
                                <b>{clienteHcSel.nombre}</b> · RIF actual: <code>{formatearDocumentoVisual(clienteHcSel.rif, clienteHcSel.tipoIdentificacion) || 'S/R'}</code> · HC: <b>{clienteHcSel.numeroHistoriaClinica || 'S/HC'}</b>
                            </div>
                            <div>
                                <InputIdentificacionFiscal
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
                                <label className="text-[10px] font-black text-slate-500 uppercase">Nombre</label>
                                <input className="w-full p-2 border rounded-lg uppercase" value={formHc.nuevoNombre}
                                    onChange={e => setFormHc({ ...formHc, nuevoNombre: e.target.value.toUpperCase() })}
                                    onBlur={e => setFormHc({ ...formHc, nuevoNombre: normalizarMayusculas(e.target.value) })} />
                            </div>
                            <div>
                                <label className="text-[10px] font-black text-slate-500 uppercase">Fusionar con Historia existente (opc.)</label>
                                <select className="w-full p-2 border rounded-lg text-xs" value={formHc.historiaClinicaDestinoId}
                                    onChange={e => setFormHc({ ...formHc, historiaClinicaDestinoId: e.target.value })}>
                                    <option value="">— Mantener historia actual —</option>
                                    {historiasHc.map(h => (
                                        <option key={h.id} value={h.id}>{h.numeroHistoria} · {h.nombrePaciente} ({h.cedulaPrincipal || 'S/C'})</option>
                                    ))}
                                </select>
                            </div>
                            <input className="w-full p-2 border rounded-lg text-xs" placeholder="Motivo del cambio (auditoría)"
                                value={formHc.motivo} onChange={e => setFormHc({ ...formHc, motivo: e.target.value })} />
                            <div className="bg-amber-50 border border-amber-200 p-2.5 rounded-lg space-y-1.5">
                                <div className="text-xs font-bold text-amber-900">🔐 Clave de Supervisor (AdminEmpresa / AdministradorSistema)</div>
                                <div className="grid grid-cols-2 gap-2">
                                    <input className="p-1.5 border rounded bg-white text-xs" placeholder="Usuario supervisor (opc.)"
                                        value={formHc.usernameSupervisor} onChange={e => setFormHc({ ...formHc, usernameSupervisor: e.target.value })} />
                                    <input type="password" className="p-1.5 border rounded bg-white text-xs"
                                        required={!esSupervisor} placeholder={esSupervisor ? 'Clave (opc. Admin)' : 'Clave supervisor *'}
                                        value={formHc.claveSupervisor} onChange={e => setFormHc({ ...formHc, claveSupervisor: e.target.value })} />
                                </div>
                            </div>
                            <div className="flex gap-2 pt-2">
                                <button type="button" onClick={() => setModalHc(false)} className="flex-1 py-2.5 bg-slate-100 text-slate-600 rounded-xl font-bold">CANCELAR</button>
                                <button type="submit" className="flex-1 py-2.5 bg-amber-600 text-white rounded-xl font-bold shadow">CONFIRMAR</button>
                            </div>
                        </form>
                    </div>
                </div>
            )}

            {esClinica && modalAuditoria && (
                <div className="fixed inset-0 bg-black/50 backdrop-blur-sm flex items-center justify-center z-[1000] p-4">
                    <div className="bg-white rounded-2xl shadow-2xl w-full max-w-3xl max-h-[85vh] overflow-hidden flex flex-col">
                        <div className="bg-slate-800 p-4 text-white font-bold flex justify-between items-center">
                            <span>📜 Bitácora de Historias Clínicas (Antes / Después)</span>
                            <button onClick={() => setModalAuditoria(false)} className="text-slate-300 hover:text-white">✕</button>
                        </div>
                        <div className="p-4 overflow-y-auto">
                            <table className="w-full text-xs text-left border-collapse">
                                <thead>
                                    <tr className="border-b bg-slate-50">
                                        <th className="p-2">Fecha</th>
                                        <th className="p-2">Evento</th>
                                        <th className="p-2">Historia (Antes → Después)</th>
                                        <th className="p-2">Cédula (Antes → Después)</th>
                                        <th className="p-2">Supervisor</th>
                                        <th className="p-2">Motivo / Registros</th>
                                    </tr>
                                </thead>
                                <tbody>
                                    {auditorias.map(a => (
                                        <tr key={a.id} className="border-b">
                                            <td className="p-2">{new Date(a.fecha).toLocaleString('es-VE')}</td>
                                            <td className="p-2 font-bold">{a.tipoEvento}</td>
                                            <td className="p-2">{a.historiaAnterior || '—'} → <b>{a.historiaNueva || '—'}</b></td>
                                            <td className="p-2">{a.cedulaAnterior || '—'} → <b>{a.cedulaNueva || '—'}</b></td>
                                            <td className="p-2">{a.supervisorAutorizador || a.usuarioSolicitante}</td>
                                            <td className="p-2">{a.motivo}{a.registrosReasignados ? ` (${a.registrosReasignados})` : ''}</td>
                                        </tr>
                                    ))}
                                    {auditorias.length === 0 && (
                                        <tr><td colSpan="6" className="text-center p-6 text-slate-400">Sin registros aún.</td></tr>
                                    )}
                                </tbody>
                            </table>
                        </div>
                    </div>
                </div>
            )}
        </div>
    );
};

export default Clientes;