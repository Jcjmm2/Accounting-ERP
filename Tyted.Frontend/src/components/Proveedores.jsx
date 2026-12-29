import React, { useState, useEffect, useContext } from 'react';
import { ConfigContext } from '../Context/ConfigContext';
import ModalProveedor from './Common/ModalProveedor';
import { formatearDocumentoVisual } from '../Utils/identificacionFiscal';

const evaluarCumplimiento = (p) => {
    const faltantes = [];
    if (!String(p?.direccion || '').trim()) faltantes.push('Sin Dirección');
    if (!String(p?.personaISLR || '').trim()) faltantes.push('Sin Persona ISLR');
    if (!String(p?.email || '').trim()) faltantes.push('Sin Email');
    return faltantes;
};

const Proveedores = () => {
    const { API_URL, empresaActiva } = useContext(ConfigContext);
    const empresaId = Number(empresaActiva?.id ?? 1);
    const esEmpresaEspecial = String(empresaActiva?.tipoContribuyente || '').toLowerCase().includes('especial');
    const tasaRetencionEmpresa = Number(empresaActiva?.tasaRetencionIvaDefecto) || 75;
    const getAuthHeaders = (json = true) => {
        const token = localStorage.getItem('token') || sessionStorage.getItem('token');
        const h = { Authorization: `Bearer ${token}` };
        if (json) h['Content-Type'] = 'application/json';
        return h;
    };
    const [proveedores, setProveedores] = useState([]);
    const [loading, setLoading] = useState(true);
    const [busqueda, setBusqueda] = useState('');
    const [filtroEstado, setFiltroEstado] = useState('ACTIVOS'); // 'ACTIVOS' | 'INACTIVOS' | 'TODOS'

    // Estados para el modal compartido (Crear/Editar)
    const [showModal, setShowModal] = useState(false);
    const [proveedorEdit, setProveedorEdit] = useState(null);

    useEffect(() => {
        if (empresaId > 0) cargarProveedores(busqueda, filtroEstado);
        // eslint-disable-next-line react-hooks/exhaustive-deps
    }, [empresaId, filtroEstado]);

    const cargarProveedores = async (termino = busqueda, estado = filtroEstado) => {
        try {
            setLoading(true);
            const incluirInactivos = estado !== 'ACTIVOS';
            const q = String(termino || '').trim();
            const params = new URLSearchParams({
                empresaId: String(empresaId),
                incluirInactivos: String(incluirInactivos)
            });
            const url = q
                ? `${API_URL}/Proveedores/Buscar?q=${encodeURIComponent(q)}&${params.toString()}`
                : `${API_URL}/Proveedores?${params.toString()}`;

            const res = await fetch(url, { headers: getAuthHeaders(false) });
            if (res.ok) {
                const raw = await res.json();
                const lista = Array.isArray(raw) ? raw : (raw?.$values || []);
                setProveedores(
                    estado === 'INACTIVOS' ? lista.filter((p) => p.activo === false) : lista
                );
            }
        } catch (error) {
            console.error('Error al cargar proveedores:', error);
        } finally {
            setLoading(false);
        }
    };

    const abrirNuevo = () => {
        setProveedorEdit(null);
        setShowModal(true);
    };

    const abrirEditar = (p) => {
        setProveedorEdit({
            ...p,
            direccion: p.direccion ?? '',
            contacto: p.contacto ?? '',
            telefono: p.telefono ?? '',
            email: p.email ?? ''
        });
        setShowModal(true);
    };

    const cambiarEstado = async (p) => {
        const proximo = p.activo === false;
        const msg = proximo
            ? `¿Reactivar al proveedor ${p.razonsocial}?`
            : `¿Inactivar al proveedor ${p.razonsocial}? Se conservará su historial fiscal intacto.`;
        if (!window.confirm(msg)) return;
        try {
            const res = await fetch(`${API_URL}/Proveedores/${p.codigoProv}/estado`, {
                method: 'PATCH',
                headers: getAuthHeaders(true),
                body: JSON.stringify({ activo: proximo })
            });
            const data = await res.json().catch(() => null);
            if (res.ok) {
                cargarProveedores();
            } else {
                alert('❌ ' + (data?.message || 'No se pudo cambiar el estado.'));
            }
        } catch {
            alert('Error de conexión.');
        }
    };

    const eliminarSeguro = async (p) => {
        if (!window.confirm(`¿Eliminar o inactivar al proveedor ${p.razonsocial}?\n(Si tiene facturas, gastos o retenciones, el ERP lo inactivará de forma segura).`)) return;
        try {
            const res = await fetch(`${API_URL}/Proveedores/${p.codigoProv}`, {
                method: 'DELETE',
                headers: getAuthHeaders(false)
            });
            const data = await res.json().catch(() => null);
            if (res.ok) {
                alert(data?.message || 'Operación completada.');
                cargarProveedores();
            } else {
                alert('❌ ' + (data?.message || 'No se pudo eliminar el proveedor.'));
            }
        } catch {
            alert('Error de conexión.');
        }
    };

    return (
        <div className="modulo-container">
            <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', flexWrap: 'wrap', gap: '10px', marginBottom: '16px' }}>
                <div>
                    <h2 style={{ margin: 0 }}>🤝 Gestión de Proveedores</h2>
                    <small style={{ color: '#64748b' }}>Maestro tributario SENIAT (RIF Módulo 11, Persona ISLR, Retención IVA y Cuenta CxP)</small>
                </div>
                <button className="btn-primary" onClick={abrirNuevo}>
                    + Nuevo Proveedor
                </button>
            </div>

            <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', flexWrap: 'wrap', gap: '10px', marginBottom: '16px' }}>
                <input
                    type="text"
                    placeholder="🔍 Buscar por RIF (con o sin guiones) o Razón Social..."
                    value={busqueda}
                    onChange={(e) => {
                        setBusqueda(e.target.value);
                        cargarProveedores(e.target.value, filtroEstado);
                    }}
                    className="search-input"
                    style={{ flex: '1 1 300px', maxWidth: '460px' }}
                />
                <div style={{ display: 'flex', gap: '6px' }}>
                    {[
                        { id: 'ACTIVOS', lbl: '✅ Activos' },
                        { id: 'INACTIVOS', lbl: '⏸️ Inactivos' },
                        { id: 'TODOS', lbl: '📄 Todos' }
                    ].map((op) => (
                        <button
                            key={op.id}
                            type="button"
                            onClick={() => setFiltroEstado(op.id)}
                            className={filtroEstado === op.id ? 'btn-primary' : 'btn-secondary'}
                            style={{ padding: '7px 12px', fontSize: '0.8rem' }}
                        >
                            {op.lbl}
                        </button>
                    ))}
                </div>
            </div>

            {loading ? <p>Cargando proveedores...</p> : (
                <div style={{ overflowX: 'auto' }}>
                    <table>
                        <thead>
                            <tr>
                                <th>RIF</th>
                                <th>Razón Social / Dirección Fiscal</th>
                                <th>Perfil Tributario (IVA / ISLR)</th>
                                <th>Contacto / Email</th>
                                <th>Semáforo Fiscal SENIAT</th>
                                <th>Acciones</th>
                            </tr>
                        </thead>
                        <tbody>
                            {proveedores.length === 0 ? (
                                <tr><td colSpan="6" style={{ textAlign: 'center', padding: '20px', color: '#64748b' }}>No hay proveedores para mostrar.</td></tr>
                            ) : proveedores.map(p => {
                                const faltantes = evaluarCumplimiento(p);
                                const pctHabitual = p.porcentajeRetencionIvaHabitual;
                                return (
                                    <tr key={p.codigoProv} style={{ opacity: p.activo === false ? 0.6 : 1 }}>
                                        <td style={{ fontFamily: 'monospace', whiteSpace: 'nowrap', fontWeight: 700 }}>
                                            {formatearDocumentoVisual(p.rif, 'RIF')}
                                            {p.activo === false && (
                                                <div style={{ fontSize: '0.68rem', color: '#dc2626', fontWeight: 700 }}>INACTIVO</div>
                                            )}
                                        </td>
                                        <td>
                                            <strong>{p.razonsocial}</strong>
                                            <div style={{ fontSize: '0.76rem', color: p.direccion ? '#475569' : '#dc2626', marginTop: '2px' }}>
                                                {p.direccion || '⚠️ Sin Dirección Fiscal'}
                                            </div>
                                        </td>
                                        <td style={{ fontSize: '0.8rem' }}>
                                            <div style={{ display: 'flex', gap: '4px', flexWrap: 'wrap' }}>
                                                <span style={{ background: '#eff6ff', color: '#1d4ed8', padding: '1px 6px', borderRadius: '4px', fontWeight: 700 }}>
                                                    {p.personaISLR || '—'}
                                                </span>
                                                <span style={{ background: '#f1f5f9', color: '#334155', padding: '1px 6px', borderRadius: '4px', fontWeight: 600 }}>
                                                    IVA: {p.condicionIva || 'Ordinario'}
                                                </span>
                                                {esEmpresaEspecial && (
                                                    <span style={{ background: '#fdf2f8', color: '#be185d', padding: '1px 6px', borderRadius: '4px', fontWeight: 700 }}>
                                                        Ret. IVA: {pctHabitual === null || pctHabitual === undefined ? `Regla (${tasaRetencionEmpresa}%)` : `${pctHabitual}%`}
                                                    </span>
                                                )}
                                                {p.esExentoIslr && (
                                                    <span style={{ background: '#fef3c7', color: '#92400e', padding: '1px 6px', borderRadius: '4px', fontWeight: 700 }}>
                                                        🛡️ Exento ISLR
                                                    </span>
                                                )}
                                                {p.esRadioemisora && (
                                                    <span style={{ background: '#e0f2fe', color: '#0369a1', padding: '1px 6px', borderRadius: '4px', fontWeight: 700 }}>
                                                        📻 Radioemisora 3%
                                                    </span>
                                                )}
                                            </div>
                                            <div style={{ fontSize: '0.72rem', color: '#64748b', marginTop: '3px' }}>
                                                Crédito: {p.diasCredito ?? 15} días
                                                {p.conceptoIslrSugerido && ` · ISLR Cód. ${p.conceptoIslrSugerido.codigoSeniat}`}
                                            </div>
                                        </td>
                                        <td style={{ fontSize: '0.8rem' }}>
                                            <div>{p.email || <span style={{ color: '#b45309' }}>Sin email</span>}</div>
                                            <small style={{ color: '#64748b' }}>{p.telefono || 'N/A'}{p.contacto ? ` · ${p.contacto}` : ''}</small>
                                        </td>
                                        <td>
                                            {faltantes.length === 0 ? (
                                                <span style={{ background: '#dcfce7', color: '#166534', padding: '3px 8px', borderRadius: '6px', fontSize: '0.74rem', fontWeight: 700, whiteSpace: 'nowrap' }}>
                                                    ✅ Completo
                                                </span>
                                            ) : (
                                                <div style={{ display: 'flex', gap: '4px', flexWrap: 'wrap' }}>
                                                    {faltantes.map((f) => (
                                                        <span key={f} style={{ background: '#fef3c7', color: '#92400e', padding: '2px 6px', borderRadius: '5px', fontSize: '0.7rem', fontWeight: 700 }}>
                                                            ⚠️ {f}
                                                        </span>
                                                    ))}
                                                </div>
                                            )}
                                        </td>
                                        <td style={{ whiteSpace: 'nowrap' }}>
                                            <div style={{ display: 'flex', gap: '5px' }}>
                                                <button onClick={() => abrirEditar(p)} className="btn-secondary" style={{ padding: '4px 8px', fontSize: '0.78rem' }}>
                                                    ✏️ Editar
                                                </button>
                                                <button onClick={() => cambiarEstado(p)} className="btn-secondary" style={{ padding: '4px 8px', fontSize: '0.78rem' }} title={p.activo === false ? 'Reactivar' : 'Inactivar'}>
                                                    {p.activo === false ? '▶️' : '⏸️'}
                                                </button>
                                                <button onClick={() => eliminarSeguro(p)} style={{ background: '#fee2e2', color: '#991b1b', border: 'none', borderRadius: '5px', padding: '4px 8px', fontSize: '0.78rem', cursor: 'pointer', fontWeight: 700 }} title="Eliminar / Inactivar seguro">
                                                    🗑️
                                                </button>
                                            </div>
                                        </td>
                                    </tr>
                                );
                            })}
                        </tbody>
                    </table>
                </div>
            )}

            <ModalProveedor
                abierto={showModal}
                proveedor={proveedorEdit}
                empresaId={empresaId}
                tema="light"
                onCerrar={() => setShowModal(false)}
                onGuardado={() => {
                    setShowModal(false);
                    cargarProveedores(busqueda, filtroEstado);
                }}
            />
        </div>
    );
};

export default Proveedores;