import React, { useState, useContext } from 'react';
import { ConfigContext } from '../Context/ConfigContext';

const ModalCliente = ({ isOpen, onClose, onSelectCliente, API_URL: apiProp }) => {
    const { API_URL: apiCtx, empresaActiva, user } = useContext(ConfigContext) || {};
    const API_URL = apiProp || apiCtx || '';
    const empresaId = Number(empresaActiva?.id ?? 0);
    const esClinica = String(empresaActiva?.tipoPerfil || '').toUpperCase() === 'ERP_CLINICA';
    const rolActual = empresaActiva?.rolEnEmpresa || user?.rol || '';
    const esSupervisor = rolActual === 'AdminEmpresa' || rolActual === 'AdministradorSistema' || user?.rol === 'AdministradorSistema';

    const [tab, setTab] = useState('buscar'); // 'buscar' | 'nuevo' | 'vincular'
    const [busqueda, setBusqueda] = useState('');
    const [resultados, setResultados] = useState([]);
    const [nuevoCliente, setNuevoCliente] = useState({
        rif: '', nombre: '', telefono: '', email: '', direccion: '', permitirCredito: false,
        esPaciente: false, historiaClinicaId: ''
    });

    // Búsqueda de historia existente para vincular/fusionar (solo ERP_CLINICA)
    const [busqHc, setBusqHc] = useState('');
    const [historiasRes, setHistoriasRes] = useState([]);
    const [clienteOrigen, setClienteOrigen] = useState(null);
    const [formFusion, setFormFusion] = useState({
        nuevaCedula: '',
        nuevoNombre: '',
        historiaClinicaDestinoId: '',
        motivo: '',
        usernameSupervisor: '',
        claveSupervisor: ''
    });
    const [procesando, setProcesando] = useState(false);

    const getAuthHeaders = () => ({
        'Content-Type': 'application/json',
        'Authorization': `Bearer ${localStorage.getItem('token') || sessionStorage.getItem('token') || ''}`
    });

    if (!isOpen) return null;

    const buscarCliente = async (valor) => {
        setBusqueda(valor);
        if (valor.trim().length < 2 || !empresaId) {
            if (!valor.trim()) setResultados([]);
            return;
        }
        try {
            const res = await fetch(`${API_URL}/Clientes/buscar/${encodeURIComponent(valor.trim())}?empresaId=${empresaId}`, {
                method: 'GET',
                headers: getAuthHeaders()
            });
            if (res.ok) {
                const data = await res.json();
                setResultados(Array.isArray(data) ? data : (data?.$values || []));
            }
        } catch (error) { console.error('Error al buscar cliente:', error); }
    };

    const buscarHistorias = async (valor) => {
        setBusqHc(valor);
        if (!esClinica || !empresaId) return;
        try {
            const res = await fetch(`${API_URL}/HistoriasClinicas/buscar?empresaId=${empresaId}&termino=${encodeURIComponent(valor.trim())}`, {
                headers: getAuthHeaders()
            });
            if (res.ok) {
                const data = await res.json();
                setHistoriasRes(Array.isArray(data) ? data : (data?.$values || []));
            }
        } catch (error) { console.error('Error buscando historias clínicas:', error); }
    };

    const guardarNuevo = async (e) => {
        e.preventDefault();
        if (!empresaId) { alert('No hay empresa activa seleccionada.'); return; }
        const rifNorm = (nuevoCliente.rif || '').trim().toUpperCase();
        const esNatural = /^[VEP]/.test(rifNorm);
        const esPac = esClinica ? (nuevoCliente.esPaciente || esNatural) : false;

        setProcesando(true);
        try {
            const payload = {
                empresaId,
                rif: rifNorm || null,
                nombre: (nuevoCliente.nombre || '').trim().toUpperCase(),
                telefono: nuevoCliente.telefono || null,
                email: (nuevoCliente.email || '').trim() || null,
                direccion: nuevoCliente.direccion || null,
                permitirCredito: Boolean(nuevoCliente.permitirCredito),
                esPaciente: esPac,
                historiaClinicaId: (esClinica && nuevoCliente.historiaClinicaId) ? Number(nuevoCliente.historiaClinicaId) : null
            };
            const res = await fetch(`${API_URL}/Clientes`, {
                method: 'POST',
                headers: getAuthHeaders(),
                body: JSON.stringify(payload)
            });
            if (res.ok) {
                const creado = await res.json();
                onSelectCliente(creado);
                onClose();
            } else {
                const txt = await res.text();
                alert(txt || 'Error al crear cliente (el RIF podría estar duplicado)');
            }
        } catch (error) {
            console.error(error);
            alert('Error de conexión al crear cliente.');
        } finally {
            setProcesando(false);
        }
    };

    const abrirCorreccionDesdeCliente = (c) => {
        setClienteOrigen(c);
        setFormFusion({
            nuevaCedula: c.rif || '',
            nuevoNombre: c.nombre || '',
            historiaClinicaDestinoId: c.historiaClinicaId ? String(c.historiaClinicaId) : '',
            motivo: '',
            usernameSupervisor: '',
            claveSupervisor: ''
        });
        setTab('vincular');
        buscarHistorias('');
    };

    const ejecutarCorreccionOFusion = async (e) => {
        e.preventDefault();
        if (!clienteOrigen) { alert('Primero busque y seleccione el paciente/cliente a corregir.'); return; }
        if (!esSupervisor && !formFusion.claveSupervisor.trim()) {
            alert('Debe ingresar la clave de supervisor (AdminEmpresa o AdministradorSistema) para autorizar este cambio.');
            return;
        }
        setProcesando(true);
        try {
            const res = await fetch(`${API_URL}/HistoriasClinicas/corregir-o-fusionar`, {
                method: 'POST',
                headers: getAuthHeaders(),
                body: JSON.stringify({
                    empresaId,
                    clienteOrigenId: clienteOrigen.id,
                    nuevaCedula: formFusion.nuevaCedula.trim() || null,
                    nuevoNombre: formFusion.nuevoNombre.trim() || null,
                    historiaClinicaDestinoId: formFusion.historiaClinicaDestinoId ? Number(formFusion.historiaClinicaDestinoId) : null,
                    motivo: formFusion.motivo.trim() || null,
                    usernameSupervisor: formFusion.usernameSupervisor.trim() || null,
                    claveSupervisor: formFusion.claveSupervisor || null
                })
            });
            const data = await res.json().catch(() => null);
            if (!res.ok) {
                alert('❌ ' + (data?.message || 'No se pudo corregir/vincular la historia clínica.'));
                return;
            }
            alert('✅ ' + (data?.message || 'Registro actualizado correctamente.'));
            if (data?.titular) onSelectCliente(data.titular);
            onClose();
        } catch {
            alert('Error de conexión.');
        } finally {
            setProcesando(false);
        }
    };

    return (
        <div className="fixed inset-0 bg-black bg-opacity-50 flex items-center justify-center z-50 p-4">
            <div className="bg-white rounded-2xl w-full max-w-lg overflow-hidden shadow-2xl">
                {/* Tabs */}
                <div className="flex border-b text-xs sm:text-sm">
                    <button
                        className={`flex-1 p-3 font-bold ${tab === 'buscar' ? 'border-b-4 border-blue-600 text-blue-600' : 'bg-gray-50'}`}
                        onClick={() => setTab('buscar')}
                    >
                        BUSCAR
                    </button>
                    <button
                        className={`flex-1 p-3 font-bold ${tab === 'nuevo' ? 'border-b-4 border-blue-600 text-blue-600' : 'bg-gray-50'}`}
                        onClick={() => setTab('nuevo')}
                    >
                        + NUEVO
                    </button>
                    {esClinica && (
                        <button
                            className={`flex-1 p-3 font-bold ${tab === 'vincular' ? 'border-b-4 border-emerald-600 text-emerald-700' : 'bg-gray-50'}`}
                            onClick={() => { setTab('vincular'); buscarHistorias(''); }}
                        >
                            🔗 CÉDULA / HC
                        </button>
                    )}
                </div>

                <div className="p-5 max-h-[75vh] overflow-y-auto">
                    {tab === 'buscar' && (
                        <div className="space-y-4">
                            <input
                                type="text"
                                placeholder={esClinica ? 'Escribe Cédula/RIF, Nombre o N° Historia (HC-)...' : 'Escribe RIF o Nombre...'}
                                className="w-full p-3 border rounded-xl outline-none focus:ring-2 focus:ring-blue-400"
                                value={busqueda}
                                onChange={(e) => buscarCliente(e.target.value)}
                                autoFocus
                            />
                            <div className="max-h-64 overflow-y-auto space-y-2">
                                {resultados.map(c => (
                                    <div key={c.id} className="flex items-center gap-2 border rounded-lg p-2 hover:bg-blue-50 transition">
                                        <button
                                            type="button"
                                            onClick={() => { onSelectCliente(c); onClose(); }}
                                            className="flex-1 text-left"
                                        >
                                            <div className="font-bold flex items-center gap-2">
                                                <span>{c.nombre}</span>
                                                {esClinica && c.numeroHistoriaClinica && (
                                                    <span className="text-[11px] bg-emerald-100 text-emerald-700 px-2 py-0.5 rounded-full">
                                                        {c.numeroHistoriaClinica}
                                                    </span>
                                                )}
                                            </div>
                                            <div className="text-xs text-gray-500">{c.rif || 'Sin Cédula/RIF'}</div>
                                        </button>
                                        {esClinica && (
                                            <button
                                                type="button"
                                                onClick={() => abrirCorreccionDesdeCliente(c)}
                                                className="text-xs bg-amber-100 text-amber-800 px-2 py-1 rounded font-semibold hover:bg-amber-200"
                                                title="Corregir cédula o fusionar con Historia existente"
                                            >
                                                ✏️ HC
                                            </button>
                                        )}
                                    </div>
                                ))}
                            </div>
                        </div>
                    )}

                    {tab === 'nuevo' && (
                        <form onSubmit={guardarNuevo} className="space-y-3">
                            <input
                                placeholder={esClinica ? 'Cédula / RIF (Ej: V-12345678-0)' : 'RIF (Ej: V12345678)'}
                                required={!esClinica}
                                className="w-full p-2 border rounded-lg uppercase"
                                value={nuevoCliente.rif}
                                onChange={e => {
                                    const val = e.target.value.toUpperCase();
                                    const esNat = /^[VEP]/.test(val);
                                    setNuevoCliente({
                                        ...nuevoCliente,
                                        rif: val,
                                        esPaciente: esClinica ? (esNat || nuevoCliente.esPaciente) : false
                                    });
                                }}
                            />
                            <input
                                required
                                placeholder="Nombre o Razón Social"
                                className="w-full p-2 border rounded-lg uppercase"
                                value={nuevoCliente.nombre}
                                onChange={e => setNuevoCliente({ ...nuevoCliente, nombre: e.target.value.toUpperCase() })}
                            />
                            <input
                                type="tel"
                                placeholder="Teléfono"
                                className="w-full p-2 border rounded-lg"
                                value={nuevoCliente.telefono}
                                onChange={e => setNuevoCliente({ ...nuevoCliente, telefono: e.target.value })}
                            />
                            <input
                                type="email"
                                placeholder="Correo electrónico (para envío de Factura Digital)"
                                className="w-full p-2 border rounded-lg"
                                value={nuevoCliente.email}
                                onChange={e => setNuevoCliente({ ...nuevoCliente, email: e.target.value })}
                            />
                            <textarea
                                maxLength={255}
                                placeholder="Dirección fiscal (máx. 255 caracteres)"
                                className="w-full p-2 border rounded-lg"
                                value={nuevoCliente.direccion}
                                onChange={e => setNuevoCliente({ ...nuevoCliente, direccion: e.target.value })}
                            />

                            {esClinica && (
                                <div className="bg-emerald-50 border border-emerald-200 rounded-lg p-3 space-y-2 text-xs">
                                    <label className="flex items-center gap-2 font-bold text-emerald-900 cursor-pointer">
                                        <input
                                            type="checkbox"
                                            checked={nuevoCliente.esPaciente || /^[VEP]/.test(nuevoCliente.rif)}
                                            onChange={e => setNuevoCliente({ ...nuevoCliente, esPaciente: e.target.checked })}
                                        />
                                        <span>Es Paciente — Asignar Historia Clínica automática (HC-000001)</span>
                                    </label>
                                    <div>
                                        <label className="block text-[11px] text-emerald-800 mb-1">
                                            Opcional: Vincular esta cédula a una Historia ya existente en BD:
                                        </label>
                                        <div className="flex gap-1 mb-1">
                                            <input
                                                value={busqHc}
                                                onChange={(e) => buscarHistorias(e.target.value)}
                                                placeholder="Buscar historia previa por HC-, nombre o cédula..."
                                                className="flex-1 p-1.5 border rounded bg-white"
                                            />
                                        </div>
                                        {historiasRes.length > 0 && (
                                            <select
                                                value={nuevoCliente.historiaClinicaId}
                                                onChange={e => setNuevoCliente({ ...nuevoCliente, historiaClinicaId: e.target.value })}
                                                className="w-full p-1.5 border rounded bg-white"
                                            >
                                                <option value="">— Generar nueva Historia automática —</option>
                                                {historiasRes.map(h => (
                                                    <option key={h.id} value={h.id}>
                                                        {h.numeroHistoria} · {h.nombrePaciente} ({h.cedulaPrincipal || 'S/C'})
                                                    </option>
                                                ))}
                                            </select>
                                        )}
                                    </div>
                                </div>
                            )}

                            <button type="submit" disabled={procesando} className="w-full bg-blue-600 text-white py-3 rounded-xl font-bold shadow-lg">
                                {procesando ? 'GUARDANDO...' : 'GUARDAR Y SELECCIONAR'}
                            </button>
                        </form>
                    )}

                    {esClinica && tab === 'vincular' && (
                        <form onSubmit={ejecutarCorreccionOFusion} className="space-y-3 text-sm">
                            {!clienteOrigen ? (
                                <div className="p-3 bg-amber-50 border border-amber-200 rounded-lg text-xs text-amber-800">
                                    Busque primero el paciente mal tipeado en la pestaña <b>BUSCAR</b> y presione <b>✏️ HC</b>.
                                </div>
                            ) : (
                                <>
                                    <div className="p-2.5 bg-slate-50 border rounded-lg text-xs">
                                        <div><b>Ficha seleccionada:</b> {clienteOrigen.nombre}</div>
                                        <div className="text-slate-500">
                                            Cédula actual: <code>{clienteOrigen.rif || 'Sin RIF'}</code> · Historia: <b>{clienteOrigen.numeroHistoriaClinica || 'Sin HC'}</b>
                                        </div>
                                    </div>

                                    <div>
                                        <label className="text-xs font-bold text-slate-600 block">Cédula corregida / definitiva</label>
                                        <input
                                            value={formFusion.nuevaCedula}
                                            onChange={e => setFormFusion({ ...formFusion, nuevaCedula: e.target.value.toUpperCase() })}
                                            placeholder="V-00000000-0"
                                            className="w-full p-2 border rounded-lg uppercase"
                                        />
                                    </div>

                                    <div>
                                        <label className="text-xs font-bold text-slate-600 block">Nombre del paciente (opcional)</label>
                                        <input
                                            value={formFusion.nuevoNombre}
                                            onChange={e => setFormFusion({ ...formFusion, nuevoNombre: e.target.value.toUpperCase() })}
                                            className="w-full p-2 border rounded-lg uppercase"
                                        />
                                    </div>

                                    <div className="bg-emerald-50 border border-emerald-200 rounded-lg p-2.5 space-y-1.5">
                                        <label className="text-xs font-bold text-emerald-900 block">
                                            Vincular / Fusionar con Historia Clínica existente (opcional)
                                        </label>
                                        <input
                                            value={busqHc}
                                            onChange={e => buscarHistorias(e.target.value)}
                                            placeholder="Filtrar historias (HC-, cédula, nombre)..."
                                            className="w-full p-1.5 border rounded bg-white text-xs"
                                        />
                                        <select
                                            value={formFusion.historiaClinicaDestinoId}
                                            onChange={e => setFormFusion({ ...formFusion, historiaClinicaDestinoId: e.target.value })}
                                            className="w-full p-1.5 border rounded bg-white text-xs"
                                        >
                                            <option value="">— Mantener historia actual ({clienteOrigen.numeroHistoriaClinica || 'asignar automática'}) —</option>
                                            {historiasRes.map(h => (
                                                <option key={h.id} value={h.id}>
                                                    {h.numeroHistoria} · {h.nombrePaciente} ({h.cedulaPrincipal || 'S/C'})
                                                </option>
                                            ))}
                                        </select>
                                        <p className="text-[11px] text-emerald-700 m-0">
                                            Si selecciona una historia de otro registro duplicado, el sistema fusionará facturas, anticipos y CxC conservando auditoría antes/después.
                                        </p>
                                    </div>

                                    <input
                                        value={formFusion.motivo}
                                        onChange={e => setFormFusion({ ...formFusion, motivo: e.target.value })}
                                        placeholder="Motivo de corrección/fusión (para auditoría)"
                                        className="w-full p-2 border rounded-lg text-xs"
                                    />

                                    <div className="bg-amber-50 border border-amber-300 rounded-lg p-2.5 space-y-2">
                                        <div className="text-xs font-bold text-amber-900">
                                            🔐 Autorización de Supervisor (AdminEmpresa / AdministradorSistema)
                                        </div>
                                        {esSupervisor ? (
                                            <div className="text-[11px] text-amber-800">
                                                Sesión de supervisor activa ({user?.username}). Puede confirmar directamente o ingresar su clave para doble verificación.
                                            </div>
                                        ) : null}
                                        <div className="grid grid-cols-2 gap-2">
                                            <input
                                                value={formFusion.usernameSupervisor}
                                                onChange={e => setFormFusion({ ...formFusion, usernameSupervisor: e.target.value })}
                                                placeholder="Usuario supervisor (opc.)"
                                                className="p-1.5 border rounded bg-white text-xs"
                                            />
                                            <input
                                                type="password"
                                                required={!esSupervisor}
                                                value={formFusion.claveSupervisor}
                                                onChange={e => setFormFusion({ ...formFusion, claveSupervisor: e.target.value })}
                                                placeholder={esSupervisor ? 'Clave (opcional para Admin)' : 'Clave supervisor *'}
                                                className="p-1.5 border rounded bg-white text-xs"
                                            />
                                        </div>
                                    </div>

                                    <button type="submit" disabled={procesando} className="w-full bg-emerald-600 text-white py-2.5 rounded-xl font-bold shadow">
                                        {procesando ? 'PROCESANDO...' : '💾 APLICAR CAMBIO Y AUDITORÍA'}
                                    </button>
                                </>
                            )}
                        </form>
                    )}
                </div>
                <button onClick={onClose} className="w-full p-3 text-gray-400 hover:text-gray-600 text-sm border-t">CANCELAR</button>
            </div>
        </div>
    );
};

export default ModalCliente;
