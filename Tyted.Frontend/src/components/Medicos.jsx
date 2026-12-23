import React, { useState, useEffect, useContext } from 'react';
import { ConfigContext } from '../Context/ConfigContext';
import InputIdentificacionFiscal from './Common/InputIdentificacionFiscal';
import {
    formatearDocumentoVisual,
    normalizarMayusculas,
    descomponerDocumento,
    validarDocumentoFiscal
} from '../Utils/identificacionFiscal';

// Maestro de Médicos por empresa (Facturación por Cuenta de Terceros).
// LIVA Art. 10 + Decreto 1.808: cada honorario por cuenta de terceros debe
// asociarse a un MÉDICO BENEFICIARIO (nombre + RIF) con su % de comisión
// clínica y su cuenta de PASIVO (2.1.x.xx). Backend: GET/POST/PUT /api/Medicos
// con aislamiento por empresaId y RIF único por empresa. No hay DELETE físico:
// la baja es lógica mediante el flag `activo`.

const FORM_VACIO = {
    nombreCompleto: '',
    rif: '',
    especialidad: '',
    registroMpps: '',
    porcentajeComisionClinica: '',
    cuentaContablePasivo: '',
    tipoPersonaISLR: 'PNR',
    esExentoIslr: false,
    conceptoIslrSugeridoId: '',
    activo: true
};

const personaPorRif = (rif) => {
    const pref = String(rif || '').trim().toUpperCase()[0];
    return (pref === 'V' || pref === 'E') ? 'PNR' : (pref ? 'PJD' : 'PNR');
};

const buscarConceptoSugeridoPorPersona = (persona, conceptos) => {
    const norm = String(persona || 'PNR').toUpperCase();
    const codigoPreferido = norm === 'PNR' ? 'HON-01'
        : (norm === 'PJD' ? 'HON-03' : (norm === 'PNNR' ? 'HON-02' : 'HON-04'));
    const matchExact = conceptos.find((c) => String(c.codigoInterno || '').toUpperCase() === codigoPreferido);
    if (matchExact) return String(matchExact.id);
    const matchPersona = conceptos.find((c) => String(c.tipoPersona || '').toUpperCase() === norm);
    return matchPersona ? String(matchPersona.id) : '';
};

const Medicos = () => {
    const { API_URL, empresaActiva } = useContext(ConfigContext);
    const empresaId = Number(empresaActiva?.id ?? 0);

    const [medicos, setMedicos] = useState([]);
    const [conceptosIslr, setConceptosIslr] = useState([]);
    const [loading, setLoading] = useState(true);
    const [busqueda, setBusqueda] = useState('');
    const [soloActivos, setSoloActivos] = useState(true);

    const [showModal, setShowModal] = useState(false);
    const [editandoId, setEditandoId] = useState(null);
    const [formData, setFormData] = useState(FORM_VACIO);
    const [guardando, setGuardando] = useState(false);

    const getAuthHeaders = () => ({
        'Content-Type': 'application/json',
        'Authorization': `Bearer ${localStorage.getItem('token')}`
    });

    const cargarMedicos = async () => {
        try {
            setLoading(true);
            const [res, resIslr] = await Promise.all([
                fetch(`${API_URL}/Medicos?empresaId=${empresaId}`, { headers: getAuthHeaders() }),
                fetch(`${API_URL}/conceptos-operacionales?empresaId=${empresaId}&tipo=ISLR`, { headers: getAuthHeaders() }).catch(() => ({ ok: false }))
            ]);
            if (res.ok) {
                const data = await res.json();
                const lista = Array.isArray(data) ? data : (data?.$values || []);
                setMedicos(lista);
            } else if (res.status === 401) {
                console.error('No autorizado para consultar médicos');
            }
            if (resIslr.ok) {
                const dIslr = await resIslr.json();
                const listaI = Array.isArray(dIslr) ? dIslr : (dIslr?.$values || []);
                setConceptosIslr(listaI.filter((c) => c.activo !== false));
            } else {
                setConceptosIslr([]);
            }
        } catch (error) {
            console.error('Error al cargar médicos:', error);
        } finally {
            setLoading(false);
        }
    };

    useEffect(() => {
        if (empresaId <= 0) return;
        cargarMedicos();
        // eslint-disable-next-line react-hooks/exhaustive-deps
    }, [empresaId]);

const abrirNuevo = () => {
        setEditandoId(null);
        setFormData({
            ...FORM_VACIO,
            conceptoIslrSugeridoId: buscarConceptoSugeridoPorPersona('PNR', conceptosIslr)
        });
        setShowModal(true);
    };

    const abrirEdicion = (m) => {
        setEditandoId(m.id);
        const tipoP = m.tipoPersonaISLR || personaPorRif(m.rif);
        setFormData({
            nombreCompleto: m.nombreCompleto || '',
            rif: m.rif || '',
            especialidad: m.especialidad || '',
            registroMpps: m.registroMpps || '',
            porcentajeComisionClinica: m.porcentajeComisionClinica != null ? String(m.porcentajeComisionClinica) : '',
            cuentaContablePasivo: m.cuentaContablePasivo || '',
            tipoPersonaISLR: tipoP,
            esExentoIslr: Boolean(m.esExentoIslr),
            conceptoIslrSugeridoId: m.conceptoIslrSugeridoId ? String(m.conceptoIslrSugeridoId) : '',
            activo: m.activo !== false
        });
        setShowModal(true);
    };

    const cerrarModal = () => {
        setShowModal(false);
        setEditandoId(null);
        setFormData(FORM_VACIO);
    };

    const armarPayload = (rifCanonico) => ({
        empresaId,
        nombreCompleto: normalizarMayusculas(formData.nombreCompleto),
        rif: rifCanonico,
        especialidad: normalizarMayusculas(formData.especialidad),
        registroMpps: formData.registroMpps.trim() || null,
        porcentajeComisionClinica: Number(formData.porcentajeComisionClinica) || 0,
        cuentaContablePasivo: formData.cuentaContablePasivo.trim() || null,
        tipoPersonaISLR: formData.tipoPersonaISLR || personaPorRif(rifCanonico),
        esExentoIslr: Boolean(formData.esExentoIslr),
        conceptoIslrSugeridoId: formData.conceptoIslrSugeridoId ? Number(formData.conceptoIslrSugeridoId) : null,
        activo: formData.activo
    });

    const handleGuardar = async (e) => {
        e.preventDefault();

        const nombre = normalizarMayusculas(formData.nombreCompleto);
        if (!nombre) {
            alert('El nombre completo del médico es obligatorio.');
            return;
        }
        const partes = descomponerDocumento(formData.rif, 'RIF', false);
        const validDoc = validarDocumentoFiscal({ ...partes, tipoIdentificacion: 'RIF', exigirRif: true });
        if (!validDoc.valido) {
            alert('❌ ' + validDoc.error);
            return;
        }

        const payload = armarPayload(validDoc.canonico);
        const url = editandoId ? `${API_URL}/Medicos/${editandoId}` : `${API_URL}/Medicos`;
        const metodo = editandoId ? 'PUT' : 'POST';
        // El PUT reemplaza el registro completo (Id/EmpresaId incluidos).
        const body = editandoId ? { ...payload, id: editandoId } : payload;

        setGuardando(true);
        try {
            const res = await fetch(url, {
                method: metodo,
                headers: getAuthHeaders(),
                body: JSON.stringify(body)
            });
            if (res.ok) {
                cerrarModal();
                await cargarMedicos();
                alert(editandoId ? '✅ Médico actualizado correctamente.' : '✅ Médico registrado correctamente.');
            } else {
                const texto = await res.text().catch(() => '');
                let msg = texto;
                try { msg = JSON.parse(texto)?.message || texto; } catch { /* no es JSON */ }
                alert('❌ ' + msg);
            }
        } catch (error) {
            console.error('Error al guardar médico:', error);
            alert('❌ Error de conexión con el servidor.');
        } finally {
            setGuardando(false);
        }
    };

    // Baja/alta lógica: no hay DELETE físico, se hace PUT con activo invertido.
    const toggleActivo = async (m) => {
        const verbo = m.activo === false ? 'reactivar' : 'desactivar';
        if (!window.confirm(`¿Desea ${verbo} al médico "${m.nombreCompleto}"?`)) return;

        try {
            const res = await fetch(`${API_URL}/Medicos/${m.id}`, {
                method: 'PUT',
                headers: getAuthHeaders(),
                body: JSON.stringify({
                    id: m.id,
                    empresaId,
                    nombreCompleto: m.nombreCompleto || '',
                    rif: m.rif || '',
                    especialidad: m.especialidad || '',
                    registroMpps: m.registroMpps || null,
                    porcentajeComisionClinica: Number(m.porcentajeComisionClinica) || 0,
                    cuentaContablePasivo: m.cuentaContablePasivo || null,
                    tipoPersonaISLR: m.tipoPersonaISLR || personaPorRif(m.rif),
                    esExentoIslr: Boolean(m.esExentoIslr),
                    conceptoIslrSugeridoId: m.conceptoIslrSugeridoId || null,
                    activo: m.activo === false
                })
            });
            if (res.ok) {
                await cargarMedicos();
            } else {
                const texto = await res.text().catch(() => '');
                alert('❌ ' + (texto || 'No se pudo actualizar el estado del médico.'));
            }
        } catch (error) {
            console.error('Error al cambiar estado del médico:', error);
            alert('❌ Error de conexión con el servidor.');
        }
    };

// Filtrado en memoria (nombre, RIF, especialidad, registro MPPS, cuenta pasivo).
    const termino = busqueda.trim().toLowerCase();
    const filtrados = medicos.filter((m) => {
        if (soloActivos && m.activo === false) return false;
        if (!termino) return true;
        const texto = [
            m.nombreCompleto, m.rif, m.especialidad, m.registroMpps, m.cuentaContablePasivo
        ].filter(Boolean).join(' ').toLowerCase();
        return texto.includes(termino);
    });

    const activos = medicos.filter((m) => m.activo !== false).length;
    const inactivos = medicos.length - activos;

    return (
        <div className="modulo-container">
            <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', marginBottom: '16px', flexWrap: 'wrap', gap: '10px' }}>
                <div>
                    <h2 style={{ margin: 0 }}>🩺 Gestión de Médicos</h2>
                    <p style={{ color: '#64748b', fontSize: '0.85rem', margin: '4px 0 0 0' }}>
                        Honorarios por cuenta de terceros (Art. 10 LIVA / Decreto 1.808) · {empresaActiva?.razonSocial || empresaActiva?.nombre || ''}
                    </p>
                </div>
                <button className="btn-primary" onClick={abrirNuevo}>+ Nuevo Médico</button>
            </div>

            <div style={{ display: 'flex', gap: '10px', alignItems: 'center', marginBottom: '16px', flexWrap: 'wrap' }}>
                <input
                    type="text"
                    placeholder="Buscar por nombre, RIF, especialidad o registro MPPS…"
                    value={busqueda}
                    onChange={(e) => setBusqueda(e.target.value)}
                    style={{ flex: 1, minWidth: '240px' }}
                />
                <label style={{ display: 'flex', alignItems: 'center', gap: '6px', fontSize: '0.85rem', color: '#334155', whiteSpace: 'nowrap' }}>
                    <input
                        type="checkbox"
                        checked={soloActivos}
                        onChange={(e) => setSoloActivos(e.target.checked)}
                        style={{ width: 'auto' }}
                    />
                    Solo activos
                </label>
                <span style={{ fontSize: '0.8rem', color: '#64748b', whiteSpace: 'nowrap' }}>
                    {activos} activo(s) · {inactivos} inactivo(s)
                </span>
            </div>

            {loading ? (
                <p style={{ color: '#64748b' }}>Cargando médicos…</p>
            ) : (
                <div style={{ overflowX: 'auto' }}>
                    <table>
                        <thead>
                            <tr>
                                <th>Nombre</th>
                                <th>RIF</th>
                                <th>Perfil ISLR (Dec. 1.808)</th>
                                <th>Especialidad</th>
                                <th>Registro MPPS</th>
                                <th style={{ textAlign: 'right' }}>Comisión %</th>
                                <th>Cuenta Pasivo</th>
                                <th>Estado</th>
                                <th style={{ textAlign: 'center' }}>Acciones</th>
                            </tr>
                        </thead>
                        <tbody>
                            {filtrados.length === 0 ? (
                                <tr><td colSpan={9} style={{ textAlign: 'center', color: '#94a3b8', padding: '24px' }}>Sin médicos registrados.</td></tr>
                            ) : filtrados.map((m) => (
<tr key={m.id}>
                                    <td><strong>{m.nombreCompleto}</strong></td>
                                    <td style={{ fontFamily: 'monospace' }}>{formatearDocumentoVisual(m.rif, 'RIF')}</td>
                                    <td>
                                        <div style={{ display: 'flex', gap: '4px', flexWrap: 'wrap', alignItems: 'center' }}>
                                            <span style={{ background: '#eff6ff', color: '#1d4ed8', padding: '2px 7px', borderRadius: '4px', fontSize: '0.72rem', fontWeight: 700 }}>
                                                {m.tipoPersonaISLR || personaPorRif(m.rif)}
                                            </span>
                                            {m.esExentoIslr && (
                                                <span style={{ background: '#fef3c7', color: '#92400e', padding: '2px 7px', borderRadius: '4px', fontSize: '0.72rem', fontWeight: 700 }}>
                                                    🛡️ Exento ISLR
                                                </span>
                                            )}
                                        </div>
                                        {m.conceptoIslrSugerido && (
                                            <div style={{ fontSize: '0.7rem', color: '#64748b', marginTop: '2px' }}>
                                                {m.conceptoIslrSugerido.codigoInterno || m.conceptoIslrSugerido.codigoSeniat || 'ISLR'} · {m.conceptoIslrSugerido.porcentajeRetencion}%
                                            </div>
                                        )}
                                    </td>
                                    <td>{m.especialidad || '—'}</td>
                                    <td>{m.registroMpps || '—'}</td>
                                    <td style={{ textAlign: 'right' }}>{Number(m.porcentajeComisionClinica || 0).toLocaleString('es-VE', { maximumFractionDigits: 2 })}%</td>
                                    <td style={{ fontFamily: 'monospace' }}>{m.cuentaContablePasivo || '—'}</td>
                                    <td>
                                        <span style={{
                                            padding: '3px 10px',
                                            borderRadius: '20px',
                                            fontSize: '0.7rem',
                                            fontWeight: 700,
                                            background: m.activo === false ? '#fee2e2' : '#dcfce7',
                                            color: m.activo === false ? '#b91c1c' : '#15803d'
                                        }}>
                                            {m.activo === false ? 'INACTIVO' : 'ACTIVO'}
                                        </span>
                                    </td>
                                    <td style={{ textAlign: 'center', whiteSpace: 'nowrap' }}>
                                        <button
                                            onClick={() => abrirEdicion(m)}
                                            style={{ padding: '5px 10px', background: '#3b82f6', color: 'white', border: 'none', borderRadius: '4px', cursor: 'pointer', marginRight: '6px' }}
                                        >
                                            ✏️ Editar
                                        </button>
                                        <button
                                            onClick={() => toggleActivo(m)}
                                            style={{
                                                padding: '5px 10px',
                                                background: m.activo === false ? '#16a34a' : '#64748b',
                                                color: 'white',
                                                border: 'none',
                                                borderRadius: '4px',
                                                cursor: 'pointer'
                                            }}
                                        >
                                            {m.activo === false ? '↺ Activar' : '⏸ Desactivar'}
                                        </button>
                                    </td>
                                </tr>
                            ))}
                        </tbody>
                    </table>
                </div>
            )}

{/* MODAL DE ALTA / EDICIÓN */}
            {showModal && (
                <div className="modal-overlay">
                    <div className="modulo-container" style={{ width: '560px', maxHeight: '92vh', overflowY: 'auto' }}>
                        <h3 style={{ marginTop: 0 }}>{editandoId ? '✏️ Editar Médico' : '➕ Registrar Médico'}</h3>
                        <form onSubmit={handleGuardar}>
                            <div style={{ display: 'grid', gridTemplateColumns: '1fr 1fr', gap: '12px' }}>
                                <div style={{ gridColumn: '1 / -1' }}>
                                    <label style={labelEstilo}>Nombre completo *</label>
                                    <input
                                        type="text"
                                        required
                                        value={formData.nombreCompleto}
                                        onChange={(e) => setFormData({ ...formData, nombreCompleto: e.target.value.toUpperCase() })}
                                        onBlur={(e) => setFormData({ ...formData, nombreCompleto: normalizarMayusculas(e.target.value) })}
                                        placeholder="DRA. / DR. APELLIDO, NOMBRE"
                                    />
                                </div>
                                <div style={{ gridColumn: '1 / -1' }}>
                                    <InputIdentificacionFiscal
                                        label="RIF (Módulo 11 obligatorio) *"
                                        value={formData.rif}
                                        tipoIdentificacion="RIF"
                                        permitirSoloCedula={false}
                                        tema="light"
                                        onChange={(res) => {
                                            const rifNuevo = res.valido ? res.canonico : res.rawCanonicoParcial;
                                            const sugeridoPersona = personaPorRif(rifNuevo || res.prefijo);
                                            setFormData((prev) => {
                                                const nextPersona = !editandoId ? sugeridoPersona : prev.tipoPersonaISLR;
                                                const nextConc = (!editandoId || nextPersona !== prev.tipoPersonaISLR)
                                                    ? buscarConceptoSugeridoPorPersona(nextPersona, conceptosIslr)
                                                    : prev.conceptoIslrSugeridoId;
                                                return {
                                                    ...prev,
                                                    rif: rifNuevo,
                                                    tipoPersonaISLR: nextPersona,
                                                    conceptoIslrSugeridoId: nextConc
                                                };
                                            });
                                        }}
                                    />
                                </div>
                                <div>
                                    <label style={labelEstilo}>Tipo Persona ISLR (Dec. 1.808)</label>
                                    <select
                                        value={formData.tipoPersonaISLR}
                                        onChange={(e) => {
                                            const nextP = e.target.value;
                                            setFormData((prev) => ({
                                                ...prev,
                                                tipoPersonaISLR: nextP,
                                                conceptoIslrSugeridoId: buscarConceptoSugeridoPorPersona(nextP, conceptosIslr) || prev.conceptoIslrSugeridoId
                                            }));
                                        }}
                                    >
                                        <option value="PNR">PNR — Persona Natural Residente (3% - Sustr.)</option>
                                        <option value="PNNR">PNNR — Persona Natural No Residente</option>
                                        <option value="PJD">PJD — Persona Jurídica Domiciliada (5%)</option>
                                        <option value="PJND">PJND — Persona Jurídica No Domiciliada (Tarifa 2)</option>
                                    </select>
                                </div>
                                <div>
                                    <label style={labelEstilo}>Concepto ISLR Sugerido</label>
                                    <select
                                        value={formData.conceptoIslrSugeridoId}
                                        onChange={(e) => setFormData({ ...formData, conceptoIslrSugeridoId: e.target.value })}
                                    >
                                        <option value="">— Seleccionar (según tipo persona) —</option>
                                        {conceptosIslr.map((c) => (
                                            <option key={c.id} value={c.id}>
                                                {c.codigoInterno ? `${c.codigoInterno} · ` : ''}[{c.codigoSeniat || 'S/C'}] {c.nombreConcepto} ({c.tipoPersona} {c.esTarifa2 ? 'Tarifa 2' : `${c.porcentajeRetencion}%`})
                                            </option>
                                        ))}
                                    </select>
                                </div>
                                <div>
                                    <label style={labelEstilo}>Especialidad</label>
                                    <input
                                        type="text"
                                        value={formData.especialidad}
                                        onChange={(e) => setFormData({ ...formData, especialidad: e.target.value.toUpperCase() })}
                                        onBlur={(e) => setFormData({ ...formData, especialidad: normalizarMayusculas(e.target.value) })}
                                        placeholder="CARDIOLOGÍA, PEDIATRÍA…"
                                    />
                                </div>
<div>
                                    <label style={labelEstilo}>Registro MPPS</label>
                                    <input
                                        type="text"
                                        value={formData.registroMpps}
                                        onChange={(e) => setFormData({ ...formData, registroMpps: e.target.value })}
                                        placeholder="N° Ministerio de Salud"
                                    />
                                </div>
                                <div>
                                    <label style={labelEstilo}>% Comisión Clínica</label>
                                    <input
                                        type="number"
                                        step="0.01"
                                        min="0"
                                        value={formData.porcentajeComisionClinica}
                                        onChange={(e) => setFormData({ ...formData, porcentajeComisionClinica: e.target.value })}
                                        placeholder="0"
                                    />
                                </div>
                                <div>
                                    <label style={labelEstilo}>Cuenta Pasivo (2.1.x.xx)</label>
                                    <input
                                        type="text"
                                        value={formData.cuentaContablePasivo}
                                        onChange={(e) => setFormData({ ...formData, cuentaContablePasivo: e.target.value })}
                                        placeholder="2.1.1.1.08"
                                    />
                                </div>
                            </div>

                            <div style={{ display: 'flex', gap: '16px', flexWrap: 'wrap', marginTop: '14px' }}>
                                <label style={{ display: 'flex', alignItems: 'center', gap: '8px', fontSize: '0.9rem', color: '#334155' }}>
                                    <input
                                        type="checkbox"
                                        checked={formData.activo}
                                        onChange={(e) => setFormData({ ...formData, activo: e.target.checked })}
                                        style={{ width: 'auto' }}
                                    />
                                    Médico activo (disponible en facturación)
                                </label>
                                <label style={{ display: 'flex', alignItems: 'center', gap: '8px', fontSize: '0.9rem', color: '#b45309', fontWeight: 600 }}>
                                    <input
                                        type="checkbox"
                                        checked={Boolean(formData.esExentoIslr)}
                                        onChange={(e) => setFormData({ ...formData, esExentoIslr: e.target.checked })}
                                        style={{ width: 'auto' }}
                                    />
                                    🛡️ Exento de retención ISLR
                                </label>
                            </div>

                            <div style={{ marginTop: '20px', display: 'flex', gap: '10px', justifyContent: 'flex-end' }}>
                                <button type="button" onClick={cerrarModal} style={{ padding: '10px 18px', background: '#64748b', color: 'white', border: 'none', borderRadius: '6px', cursor: 'pointer' }}>
                                    Cancelar
                                </button>
                                <button type="submit" disabled={guardando} className="btn-primary" style={{ opacity: guardando ? 0.6 : 1 }}>
                                    {guardando ? 'Guardando…' : (editandoId ? 'Actualizar' : 'Guardar')}
                                </button>
                            </div>
                        </form>
                    </div>
                </div>
            )}
        </div>
    );
};

const labelEstilo = {
    display: 'block',
    fontSize: '0.7rem',
    fontWeight: 700,
    color: '#64748b',
    textTransform: 'uppercase',
    marginBottom: '4px'
};

export default Medicos;