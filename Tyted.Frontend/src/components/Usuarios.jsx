import React, { useState, useEffect, useContext } from 'react';
import { ConfigContext } from '../Context/ConfigContext';

// Catálogo de roles (canónicos + legacy). Los legacy se conservan por
// compatibilidad con usuarios ya existentes; los nuevos corresponden a la
// operación de la clínica. El backend NO restringe esta lista (sólo valida la
// anti-escalación del rol AdministradorSistema).
const ROLES_DISPONIBLES = [
    { value: 'AdministradorSistema', label: 'Admin. Sistema (Control Total)' },
    { value: 'Contador', label: 'Contador (externo/interno)' },
    { value: 'AdminEmpresa', label: 'Admin. Empresa (operación de la clínica)' },
    { value: 'FacturacionCaja', label: 'Facturación / Caja' },
    { value: 'AlmacenCompras', label: 'Almacén / Compras' },
    { value: 'Auditor', label: 'Auditor / Comisario' },
    { value: 'Cajero', label: 'Cajero (legacy - Sólo Ventas)' },
    { value: 'Analista', label: 'Analista (legacy - Consultas)' },
    { value: 'Comprador', label: 'Comprador (legacy)' },
    { value: 'Administrador', label: 'Administrador (legacy)' }
];

const Usuarios = () => {
    const { API_URL } = useContext(ConfigContext);
    const [usuarios, setUsuarios] = useState([]);
    const [empresas, setEmpresas] = useState([]);
    // Id de la EMPRESA MODELO (ajuste global EmpresaModeloId): se preselecciona
    // en el formulario de nuevos usuarios como permitida y predeterminada.
    const [empresaModeloId, setEmpresaModeloId] = useState(null);
    const [loading, setLoading] = useState(true);
    const [showModal, setShowModal] = useState(false);

    const [isEditing, setIsEditing] = useState(false);
    const [currentId, setCurrentId] = useState(null);

    const [formData, setFormData] = useState({
        username: '',
        password: '',
        rol: 'Contador',
        nombreCompleto: '',
        activo: true,
        // Array de { empresaId, rolEnEmpresa, activo } (RBAC por empresa, nivel 2).
        empresasPermitidas: [],
        empresaPredeterminadaId: ''
    });

    const getAuthHeaders = () => {
        const token = localStorage.getItem('token');
        return {
            'Content-Type': 'application/json',
            'Authorization': `Bearer ${token}`
        };
    };

    useEffect(() => {
        cargarUsuarios();
        cargarEmpresas();
    }, []);

    // Carga el ajuste global EmpresaModeloId (empresa plantilla del sistema)
    useEffect(() => {
        const cargarEmpresaModelo = async () => {
            try {
                const res = await fetch(`${API_URL}/Empresa/ajustes`, { headers: getAuthHeaders() });
                if (res.ok) {
                    const lista = await res.json();
                    const ajuste = (Array.isArray(lista) ? lista : []).find(a => a.clave === 'EmpresaModeloId');
                    const id = Number(ajuste?.valor);
                    if (Number.isFinite(id) && id > 0) setEmpresaModeloId(id);
                }
            } catch (error) {
                console.error('Error cargando la empresa modelo:', error);
            }
        };
        cargarEmpresaModelo();
    // eslint-disable-next-line react-hooks/exhaustive-deps
    }, []);

    const cargarEmpresas = async () => {
        try {
            const res = await fetch(`${API_URL}/Empresa/todas`, { headers: getAuthHeaders() });
            if (res.ok) {
                const data = await res.json();
                setEmpresas(Array.isArray(data) ? data : (data?.$values || []));
            }
        } catch (error) {
            console.error('Error cargando empresas:', error);
        }
    };

    const cargarUsuarios = async () => {
        try {
            setLoading(true);
            const res = await fetch(`${API_URL}/Usuarios`, { headers: getAuthHeaders() });

            if (res.ok) {
                const data = await res.json();
                setUsuarios(Array.isArray(data) ? data : (data?.$values || []));
            } else {
                console.error('Error cargando usuarios:', res.status);
            }
        } catch (error) {
            console.error('Error al cargar usuarios:', error);
        } finally {
            setLoading(false);
        }
    };

    const handleGuardar = async (e) => {
        e.preventDefault();

        if (formData.empresasPermitidas.length === 0) {
            return alert('Debes asignarle al menos una empresa al usuario.');
        }
        if (!formData.empresaPredeterminadaId) {
            return alert('Debes seleccionar una empresa predeterminada.');
        }

        try {
            let url = `${API_URL}/Usuarios/Registrar`;
            let method = 'POST';

            if (isEditing) {
                url = `${API_URL}/Usuarios/${currentId}`;
                method = 'PUT';
            }

            const objetoUsuario = {
                username: formData.username,
                password: formData.password,
                rol: formData.rol,
                nombreCompleto: formData.nombreCompleto,
                activo: formData.activo,
                empresasPermitidas: formData.empresasPermitidas,
                empresaPredeterminadaId: Number(formData.empresaPredeterminadaId)
            };

            const res = await fetch(url, {
                method: method,
                headers: getAuthHeaders(),
                body: JSON.stringify(objetoUsuario)
            });

            if (res.ok) {
                alert(isEditing ? 'Usuario actualizado' : 'Usuario registrado exitosamente');
                setShowModal(false);
                resetForm();
                cargarUsuarios();
            } else {
                const errorText = await res.text();
                alert('Error: ' + errorText);
            }
        } catch (error) {
            console.error('Error en la operación:', error);
        }
    };

    const handleEditarClick = (usuario) => {
        setIsEditing(true);
        setCurrentId(usuario.id);
        setFormData({
            username: usuario.username,
            password: '',
            rol: usuario.rol,
            nombreCompleto: usuario.nombreCompleto,
            activo: usuario.activo,
            empresasPermitidas: (usuario.empresasPermitidas || []).map(a => ({
                empresaId: Number(a.empresaId),
                rolEnEmpresa: a.rolEnEmpresa || '',
                activo: a.activo !== false
            })),
            empresaPredeterminadaId: usuario.empresaPredeterminadaId || ''
        });
        setShowModal(true);
    };

    const handleEliminar = async (id) => {
        if (!window.confirm('¿Estás seguro de eliminar este usuario?')) return;
        try {
            const res = await fetch(`${API_URL}/Usuarios/${id}`, { method: 'DELETE', headers: getAuthHeaders() });
            if (res.ok) {
                alert('Usuario eliminado');
                cargarUsuarios();
            }
        } catch (error) {
            console.error(error);
        }
    };

    // Empresa modelo resuelta para preselección: ajuste EmpresaModeloId →
    // empresa con el RIF de la plantilla → primera de la lista.
    const resolverEmpresaModelo = () => {
        if (empresaModeloId && empresas.some(e => Number(e.id) === Number(empresaModeloId))) {
            return Number(empresaModeloId);
        }
        const tyted = empresas.find(e => (e.rif || '').trim() === 'J-12345678-9');
        if (tyted) return Number(tyted.id);
        return empresas.length > 0 ? Number(empresas[0].id) : null;
    };

    const resetForm = () => {
        // PRESELECCIÓN DE LA EMPRESA MODELO: el usuario nuevo nace con la
        // empresa plantilla marcada y como predeterminada (editable antes de guardar).
        const modelo = resolverEmpresaModelo();
        setFormData({
            username: '', password: '', rol: 'Contador', nombreCompleto: '', activo: true,
            empresasPermitidas: modelo !== null
                ? [{ empresaId: Number(modelo), rolEnEmpresa: 'Contador', activo: true }]
                : [],
            empresaPredeterminadaId: modelo !== null ? modelo : ''
        });
        setIsEditing(false);
        setCurrentId(null);
    };

    const handleCheckboxEmpresa = (empresaId) => {
        const id = Number(empresaId);
        setFormData(prev => {
            const yaAsignada = prev.empresasPermitidas.some(a => Number(a.empresaId) === id);

            let permitidas;
            if (yaAsignada) {
                permitidas = prev.empresasPermitidas.filter(a => Number(a.empresaId) !== id);
            } else {
                permitidas = [...prev.empresasPermitidas, { empresaId: id, rolEnEmpresa: prev.rol, activo: true }];
            }

            let predeterminada = prev.empresaPredeterminadaId;
            const idsPermitidas = permitidas.map(a => Number(a.empresaId));
            if (!idsPermitidas.includes(Number(predeterminada))) {
                predeterminada = permitidas.length > 0 ? permitidas[0].empresaId : '';
            }
            if (permitidas.length === 1) {
                predeterminada = permitidas[0].empresaId;
            }

            return { ...prev, empresasPermitidas: permitidas, empresaPredeterminadaId: predeterminada };
        });
    };

    // Actualiza el ROL que el usuario ejerce dentro de una empresa concreta.
    const actualizarRolEnEmpresa = (empresaId, rol) => {
        const id = Number(empresaId);
        setFormData(prev => ({
            ...prev,
            empresasPermitidas: prev.empresasPermitidas.map(a =>
                Number(a.empresaId) === id ? { ...a, rolEnEmpresa: rol } : a
            )
        }));
    };

    // Activa/revoca el acceso a una empresa concreta (sin borrar la asignación).
    const actualizarActivoEmpresa = (empresaId, activo) => {
        const id = Number(empresaId);
        setFormData(prev => ({
            ...prev,
            empresasPermitidas: prev.empresasPermitidas.map(a =>
                Number(a.empresaId) === id ? { ...a, activo } : a
            )
        }));
    };

    return (
        <div className="modulo-container">
            <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', marginBottom: '20px' }}>
                <h2>Gestión de Usuarios y Accesos</h2>
                <button className="btn-primary" onClick={() => { resetForm(); setShowModal(true); }}>
                    + Nuevo Usuario
                </button>
            </div>

            {loading ? <p>Cargando personal...</p> : (
                <table className="tabla-usuarios">
                    <thead>
                        <tr>
                            <th>Usuario</th>
                            <th>Nombre Completo</th>
                            <th>Rol / Permisos</th>
                            <th>Empresas</th>
                            <th>Estado</th>
                            <th>Acciones</th>
                        </tr>
                    </thead>
                    <tbody>
                        {usuarios.map(u => (
                            <tr key={u.id}>
                                <td><strong>{u.username}</strong></td>
                                <td>{u.nombreCompleto}</td>
                                <td>
                                    <span className={`badge ${u.rol === 'AdministradorSistema' ? 'badge-primary' : 'badge-secondary'}`}>
                                        {u.rol}
                                    </span>
                                </td>
                                <td>{(u.empresasPermitidas || []).length}</td>
                                <td>{u.activo ? 'Activo' : 'Inactivo'}</td>
                                <td>
                                    <button className="btn-sm btn-warning" onClick={() => handleEditarClick(u)} style={{ marginRight: '5px' }}>Editar</button>
                                    <button className="btn-sm btn-danger" onClick={() => handleEliminar(u.id)}>Eliminar</button>
                                </td>
                            </tr>
                        ))}
                    </tbody>
                </table>
            )}

            {showModal && (
                <div className="modal-overlay" style={{ display: 'flex', zIndex: 1000, position: 'fixed', top: 0, left: 0, right: 0, bottom: 0, background: 'rgba(0,0,0,0.5)', justifyContent: 'center', alignItems: 'center' }}>
                    <div className="modulo-container" style={{ width: '600px', maxHeight: '90vh', overflowY: 'auto', background: '#fff', padding: '20px', borderRadius: '8px' }}>
                        <h3>{isEditing ? 'Editar Usuario' : 'Registrar Nuevo Usuario'}</h3>
                        <form onSubmit={handleGuardar}>

                            <h4 style={{ borderBottom: '1px solid #eee', paddingBottom: '5px', marginTop: '15px' }}>1. Datos del Usuario</h4>
                            <div style={{ display: 'grid', gridTemplateColumns: '1fr 1fr', gap: '10px' }}>
                                <div className="form-group">
                                    <label>Nombre Real:</label>
                                    <input type="text" required value={formData.nombreCompleto} onChange={e => setFormData({ ...formData, nombreCompleto: e.target.value })} placeholder="Ej. Juan Perez" className="search-input" />
                                </div>
                                <div className="form-group">
                                    <label>Nombre de Usuario (Login):</label>
                                    <input type="text" required disabled={isEditing} value={formData.username} onChange={e => setFormData({ ...formData, username: e.target.value })} placeholder="jperez" className="search-input" />
                                </div>
                                <div className="form-group">
                                    <label>Contraseña {isEditing && <small>(Opcional)</small>}:</label>
                                    <input type="password" required={!isEditing} value={formData.password} onChange={e => setFormData({ ...formData, password: e.target.value })} placeholder={isEditing ? "Dejar en blanco para mantener" : ""} className="search-input" />
                                </div>
                                <div className="form-group">
                                    <label>Rol de Sistema:</label>
                                    <select value={formData.rol} onChange={e => setFormData({ ...formData, rol: e.target.value })} className="search-input">
                                        {ROLES_DISPONIBLES.map(r => (
                                            <option key={r.value} value={r.value}>{r.label}</option>
                                        ))}
                                    </select>
                                </div>
                            </div>

                            <h4 style={{ borderBottom: '1px solid #eee', paddingBottom: '5px', marginTop: '20px', color: '#2563eb' }}>
                                2. Acceso Multi-Empresa (Rol y estado por empresa)
                            </h4>

                            <div className="form-group" style={{ background: '#f8fafc', padding: '10px', borderRadius: '6px', border: '1px solid #e2e8f0' }}>
                                <label style={{ fontWeight: 'bold', marginBottom: '8px', display: 'block' }}>Empresas permitidas — asigne rol y estado en cada una:</label>
                                <div style={{ display: 'flex', flexDirection: 'column', gap: '6px', maxHeight: '240px', overflowY: 'auto' }}>
                                    {empresas.map(emp => {
                                        const asignada = formData.empresasPermitidas.find(a => Number(a.empresaId) === Number(emp.id));
                                        const esModelo = Number(emp.id) === Number(empresaModeloId);
                                        return (
                                            <div key={emp.id} style={{ border: '1px solid #e2e8f0', borderRadius: '6px', padding: '6px 8px', background: asignada ? '#eff6ff' : '#fff' }}>
                                                <label style={{ display: 'flex', alignItems: 'center', gap: '8px', fontSize: '0.85rem', cursor: 'pointer', fontWeight: '600' }}>
                                                    <input
                                                        type="checkbox"
                                                        checked={Boolean(asignada)}
                                                        onChange={() => handleCheckboxEmpresa(emp.id)}
                                                    />
                                                    <span>{emp.razonSocial || emp.nombre}</span>
                                                    {emp.tipoPerfil ? (
                                                        <small style={{ color: '#2563eb', fontSize: '0.68rem', fontWeight: 'bold' }}>{emp.tipoPerfil}</small>
                                                    ) : null}
                                                    {esModelo ? (
                                                        <small style={{ color: '#b45309', fontWeight: 'bold', fontSize: '0.7rem' }}>(modelo)</small>
                                                    ) : null}
                                                </label>
                                                {asignada && (
                                                    <div style={{ display: 'flex', gap: '10px', marginTop: '6px', alignItems: 'center', flexWrap: 'wrap' }}>
                                                        <div style={{ display: 'flex', flexDirection: 'column', flex: 1, minWidth: '170px' }}>
                                                            <small style={{ color: '#64748b' }}>Rol en esta empresa:</small>
                                                            <select
                                                                value={asignada.rolEnEmpresa || formData.rol || ''}
                                                                onChange={e => actualizarRolEnEmpresa(emp.id, e.target.value)}
                                                                className="search-input"
                                                                style={{ padding: '4px' }}
                                                            >
                                                                <option value="">(hereda rol global: {formData.rol})</option>
                                                                {ROLES_DISPONIBLES.map(r => (
                                                                    <option key={r.value} value={r.value}>{r.label}</option>
                                                                ))}
                                                            </select>
                                                        </div>
                                                        <label style={{ display: 'flex', alignItems: 'center', gap: '6px', fontSize: '0.8rem', cursor: 'pointer', whiteSpace: 'nowrap' }}>
                                                            <input
                                                                type="checkbox"
                                                                checked={asignada.activo !== false}
                                                                onChange={e => actualizarActivoEmpresa(emp.id, e.target.checked)}
                                                            />
                                                            Activo
                                                        </label>
                                                    </div>
                                                )}
                                            </div>
                                        );
                                    })}
                                </div>
                            </div>

                            <div className="form-group" style={{ marginTop: '10px' }}>
                                <label style={{ fontWeight: 'bold', color: '#b45309' }}>Empresa Predeterminada (Por Defecto):</label>
                                <select
                                    required
                                    value={formData.empresaPredeterminadaId}
                                    onChange={e => setFormData({ ...formData, empresaPredeterminadaId: e.target.value })}
                                    className="search-input"
                                    disabled={formData.empresasPermitidas.length === 0}
                                    style={{ border: '1px solid #b45309' }}
                                >
                                    <option value="">Seleccione la empresa principal...</option>
                                    {empresas.filter(emp => formData.empresasPermitidas.some(a => Number(a.empresaId) === Number(emp.id))).map(emp => (
                                        <option key={emp.id} value={emp.id}>
                                            {emp.razonSocial || emp.nombre}
                                        </option>
                                    ))}
                                </select>
                                <small style={{ color: '#64748b' }}>Esta empresa se cargará automáticamente al iniciar sesión.</small>
                            </div>

                            {isEditing && (
                                <div className="form-group" style={{ marginTop: '15px' }}>
                                    <label style={{ display: 'flex', alignItems: 'center', gap: '8px', fontWeight: 'bold' }}>
                                        <input type="checkbox" checked={formData.activo} onChange={e => setFormData({ ...formData, activo: e.target.checked })} />
                                        Usuario Activo en el Sistema
                                    </label>
                                </div>
                            )}

                            <div style={{ marginTop: '25px', display: 'flex', gap: '10px' }}>
                                <button type="button" onClick={() => setShowModal(false)} className="btn-secondary" style={{ flex: 1, padding: '10px' }}>Cancelar</button>
                                <button type="submit" className="btn-primary" style={{ flex: 2, padding: '10px' }}>
                                    {isEditing ? 'Guardar Cambios' : 'Registrar Usuario'}
                                </button>
                            </div>
                        </form>
                    </div>
                </div>
            )}
        </div>
    );
};

export default Usuarios;
