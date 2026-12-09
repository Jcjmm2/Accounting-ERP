import React, { useState, useEffect, useContext } from 'react';
import { ConfigContext } from '../Context/ConfigContext';

const CuentasPorCobrar = () => {
    const { API_URL, tasa, empresaActiva } = useContext(ConfigContext);
    const empresaId = Number(empresaActiva?.id ?? 1);
    const [cuentas, setCuentas] = useState([]);
    const [filtroCartera, setFiltroCartera] = useState(''); // '' | 'PACIENTE' | 'CASHEA' | 'REINTEGRO_RETENCION'
    const [cuentasCajaBanco, setCuentasCajaBanco] = useState([]);
    const [cuentasBancarias, setCuentasBancarias] = useState([]);
    const [cuentaContableId, setCuentaContableId] = useState('');
    const [cuentaBancariaId, setCuentaBancariaId] = useState('');
    const [referencia, setReferencia] = useState('');
    const [metodoPago, setMetodoPago] = useState('Transferencia');
    const [loading, setLoading] = useState(true);
    
    // Estado para el modal de abono
    const [seleccionada, setSeleccionada] = useState(null);
    const [montoAbono, setMontoAbono] = useState('');

    const getAuthHeaders = (incluirJson = true) => {
        const token = localStorage.getItem("token");
        const headers = {
            'Authorization': `Bearer ${token}`
        };
        if (incluirJson) {
            headers['Content-Type'] = 'application/json';
        }
        return headers;
    };

    useEffect(() => {
        if (empresaId > 0) cargarCuentas();
        // eslint-disable-next-line react-hooks/exhaustive-deps
    }, [empresaId, filtroCartera]);

    const cargarCuentasCajaBanco = async () => {
        try {
            const [resCtas, resBancos] = await Promise.all([
                fetch(`${API_URL}/contabilidad/cuentas?empresaId=${empresaId}`, { headers: getAuthHeaders(false) }),
                fetch(`${API_URL}/Bancos/cuentas?empresaId=${empresaId}`, { headers: getAuthHeaders(false) })
            ]);
            if (resCtas.ok) {
                const data = await resCtas.json();
                const lista = Array.isArray(data) ? data : (data?.$values || []);
                const soloCaja = lista.filter(a => String(a.codigoCuenta || '').startsWith('1.1.1.1'));
                setCuentasCajaBanco(soloCaja.length > 0 ? soloCaja : lista.filter(a => String(a.codigoCuenta || '').startsWith('1.1.1')));
            }
            if (resBancos.ok) {
                const dataB = await resBancos.json();
                const listaB = Array.isArray(dataB) ? dataB : (dataB?.$values || []);
                setCuentasBancarias(listaB.filter(b => b.activa !== false));
            }
        } catch (e) {
            console.error('No se pudieron cargar las cuentas de caja/banco', e);
        }
    };

    useEffect(() => {
        if (seleccionada) {
            cargarCuentasCajaBanco();
            setCuentaBancariaId('');
            setCuentaContableId('');
            setReferencia('');
            setMetodoPago('Transferencia');
        }
        // eslint-disable-next-line react-hooks/exhaustive-deps
    }, [seleccionada]);

const cargarCuentas = async () => {
        try {
            setLoading(true);
            const qsCartera = filtroCartera ? `&tipoCartera=${filtroCartera}` : '';
            const res = await fetch(`${API_URL}/Pagos/cxc/pendientes?empresaId=${empresaId}${qsCartera}`, {
                method: 'GET',
                headers: getAuthHeaders(false) 
            });

            if (res.ok) {
                const data = await res.json();
                setCuentas(data);
            } else if (res.status === 401) {
                console.error("No autorizado. Token inválido o expirado.");
            }
        } catch (error) {
            console.error("Error al cargar cuentas:", error);
        } finally {
            setLoading(false);
        }
    };

    const esMetodoEfectivo = metodoPago.toLowerCase().includes('efectivo');

    const registrarAbono = async (e) => {
        e.preventDefault();
        
        if (!montoAbono || parseFloat(montoAbono) <= 0) return;
        if (!esMetodoEfectivo) {
            if (!cuentaBancariaId) {
                alert('⚠️ Debe seleccionar el Banco Receptor para métodos electrónicos.');
                return;
            }
            if (!referencia.trim()) {
                alert('⚠️ El N° de Referencia bancaria es obligatorio para conciliación.');
                return;
            }
        }

        const abonoDto = {
            idCuenta: seleccionada.id,
            cuentaContableId: esMetodoEfectivo ? (cuentaContableId ? Number(cuentaContableId) : null) : null,
            cuentaBancariaId: esMetodoEfectivo ? null : Number(cuentaBancariaId),
            metodoPago,
            referencia: referencia.trim() || null,
            notas: referencia.trim() ? `Ref: ${referencia.trim()}` : '',
            tasaDeCambio: Number(tasa) > 0 ? Number(tasa) : null,
            montoAbonadoMonedaBase: parseFloat(montoAbono)
        };

        try {
            const res = await fetch(`${API_URL}/Pagos/cxc/abono?empresaId=${empresaId}`, {
                method: 'POST',
                headers: getAuthHeaders(true),
                body: JSON.stringify(abonoDto)
            });

            if (res.ok) {
                alert("Abono registrado con éxito");
                setSeleccionada(null);
                setMontoAbono('');
                cargarCuentas();
            } else {
                const errorMsg = await res.text();
                alert("Error: " + errorMsg);
            }
        } catch {
            alert("Error de conexión");
        }
    };

    return (
        <div className="modulo-container">
            <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', flexWrap: 'wrap', gap: '10px' }}>
                <h2>Cuentas por Cobrar (Clientes y Cashea)</h2>
                <div style={{ display: 'flex', gap: '6px', flexWrap: 'wrap' }}>
                    {[
                        ['', 'Todas'],
                        ['PACIENTE', 'Pacientes / Seguros'],
                        ['CASHEA', '🟣 Cashea por Liquidar'],
                        ['REINTEGRO_RETENCION', '💸 Reintegro Retenciones']
                    ].map(([val, lbl]) => (
                        <button key={val || 'all'} onClick={() => setFiltroCartera(val)} className={filtroCartera === val ? 'btn-primary' : 'btn-secondary'} style={{ padding: '6px 10px', fontSize: '0.8rem' }}>
                            {lbl}
                        </button>
                    ))}
                    <button onClick={cargarCuentas} className="btn-primary" style={{ background: '#64748b' }}>🔄 Actualizar</button>
                </div>
            </div>

            {loading ? <p>Cargando deudas...</p> : (
                <table style={{ marginTop: '20px' }}>
                    <thead>
                        <tr>
                            <th>Deudor / Cartera</th>
                            <th>Factura / Orden</th>
                            <th>Vencimiento</th>
                            <th>Total ($)</th>
                            <th>Saldo Pendiente ($)</th>
                            <th>Saldo en Bs (Tasa: {tasa})</th>
                            <th>Acción</th>
                        </tr>
                    </thead>
                    <tbody>
                        {cuentas.length === 0 ? (
                            <tr><td colSpan="7" style={{ textAlign: 'center' }}>No hay deudas pendientes</td></tr>
                        ) : cuentas.map(c => (
                            <tr key={c.id}>
                                <td>
                                    <strong>{c.cliente?.nombre || 'Deudor'}</strong>
                                    {c.tipoCartera && c.tipoCartera !== 'PACIENTE' && (
                                        <span style={{ marginLeft: '6px', padding: '2px 6px', borderRadius: '4px', fontSize: '0.7rem', fontWeight: 'bold', background: c.tipoCartera === 'CASHEA' ? '#ede9fe' : '#fef3c7', color: c.tipoCartera === 'CASHEA' ? '#6d28d9' : '#92400e' }}>
                                            {c.tipoCartera}
                                        </span>
                                    )}
                                    <br />
                                    <small style={{ color: '#64748b' }}>{c.cliente?.rif}</small>
                                    {c.tipoCartera === 'CASHEA' && c.pacienteNombre && (
                                        <div style={{ fontSize: '0.74rem', color: '#475569' }}>Paciente: {c.pacienteNombre}</div>
                                    )}
                                </td>
                                <td>
                                    {c.numeroFactura ? `Fact. ${c.numeroFactura}` : (c.ventaId ? `#${c.ventaId}` : `Comp. #${c.compraId || c.id}`)}
                                    {c.numeroOrdenCashea && <div style={{ fontSize: '0.74rem', color: '#6d28d9' }}>Orden: {c.numeroOrdenCashea}</div>}
                                    {Number(c.tasaOrigenBCV) > 0 && <div style={{ fontSize: '0.72rem', color: '#64748b' }}>T0 BCV: {Number(c.tasaOrigenBCV).toFixed(4)}</div>}
                                </td>
                                <td>{new Date(c.fechaVencimiento).toLocaleDateString()}</td>
                                <td>${c.totalOriginalUSD.toFixed(2)}</td>
                                <td style={{ color: '#ef4444', fontWeight: 'bold' }}>
                                    ${c.saldoRestanteUSD.toFixed(2)}
                                </td>
                                <td style={{ color: '#2563eb' }}>
                                    {(c.saldoRestanteUSD * tasa).toLocaleString('es-VE')} Bs
                                </td>
                                <td>
                                    <button 
                                        onClick={() => setSeleccionada(c)}
                                        className="btn-primary"
                                        style={{ padding: '5px 10px', fontSize: '0.8rem' }}
                                    >
                                        💸 Abonar
                                    </button>
                                </td>
                            </tr>
                        ))}
                    </tbody>
                </table>
            )}

            {/* Modal de Abono Simple */}
            {seleccionada && (
                <div style={{
                    position: 'fixed', top: 0, left: 0, width: '100%', height: '100%',
                    background: 'rgba(0,0,0,0.5)', display: 'flex', justifyContent: 'center', alignItems: 'center', zIndex: 1000
                }}>
                    <div className="modulo-container" style={{ width: '400px' }}>
                        <h3>Registrar Abono</h3>
                        <p>Cliente: <strong>{seleccionada.cliente?.nombre}</strong></p>
                        <p>Deuda actual: <span style={{ color: '#ef4444' }}>${seleccionada.saldoRestanteUSD.toFixed(2)}</span></p>
                        
                        <form onSubmit={registrarAbono}>
                            <label>Monto a abonar (USD $):</label>
                            <input 
                                type="number" 
                                step="0.01" 
                                autoFocus
                                value={montoAbono}
                                onChange={(e) => setMontoAbono(e.target.value)}
                                placeholder="Ej: 10.50"
                                style={{ marginBottom: '15px' }}
                            />
                            
                            <div style={{ display: 'grid', gridTemplateColumns: '1fr 1fr', gap: '8px', marginBottom: '12px' }}>
                                <div>
                                    <label>Método:</label>
                                    <select
                                        value={metodoPago}
                                        onChange={(e) => {
                                            const m = e.target.value;
                                            setMetodoPago(m);
                                            if (m.toLowerCase().includes('efectivo')) {
                                                setCuentaBancariaId('');
                                                setCuentaContableId('');
                                            }
                                        }}
                                        style={{ width: '100%', padding: '8px', borderRadius: '6px', border: '1px solid #cbd5e1' }}
                                    >
                                        <option value="Transferencia">Transferencia</option>
                                        <option value="Zelle">Zelle</option>
                                        <option value="Pago Móvil">Pago Móvil</option>
                                        <option value="Punto de Venta">Punto de Venta</option>
                                        <option value="Efectivo USD">Efectivo USD</option>
                                        <option value="Efectivo Bs">Efectivo Bs</option>
                                    </select>
                                </div>
                                <div>
                                    <label>{esMetodoEfectivo ? 'Referencia (opcional):' : 'N° Referencia *:'}</label>
                                    <input
                                        type="text"
                                        required={!esMetodoEfectivo}
                                        value={referencia}
                                        onChange={(e) => setReferencia(e.target.value)}
                                        placeholder="Ej: 491028"
                                        style={{ width: '100%', padding: '8px', borderRadius: '6px', border: '1px solid #cbd5e1', boxSizing: 'border-box' }}
                                    />
                                </div>
                            </div>

                            {!esMetodoEfectivo ? (
                                <div style={{ marginBottom: '12px' }}>
                                    <label>Banco Receptor (Conciliación Bancaria) *:</label>
                                    <select
                                        required
                                        value={cuentaBancariaId}
                                        onChange={(e) => {
                                            const bId = e.target.value;
                                            setCuentaBancariaId(bId);
                                            const b = cuentasBancarias.find(x => String(x.id) === String(bId));
                                            setCuentaContableId(b?.cuentaContableId ? String(b.cuentaContableId) : '');
                                        }}
                                        style={{ width: '100%', padding: '8px', borderRadius: '6px', border: '1px solid #cbd5e1' }}
                                    >
                                        <option value=''>— Seleccione banco obligatorio —</option>
                                        {cuentasBancarias.map(b => (
                                            <option key={b.id} value={b.id}>{b.banco} · {b.numeroCuenta} ({b.moneda})</option>
                                        ))}
                                    </select>
                                    {cuentaBancariaId && (() => {
                                        const bSel = cuentasBancarias.find(x => String(x.id) === String(cuentaBancariaId));
                                        return bSel ? (
                                            <small style={{ color: '#0f766e', display: 'block', marginTop: '4px' }}>
                                                Contabilidad vinculada: {bSel.codigoCuenta} · {bSel.nombreCuenta}
                                            </small>
                                        ) : null;
                                    })()}
                                </div>
                            ) : (
                                <div style={{ marginBottom: '12px' }}>
                                    <label>Cuenta de Caja (1.1.1.1.*):</label>
                                    <select
                                        value={cuentaContableId || ''}
                                        onChange={(e) => setCuentaContableId(e.target.value)}
                                        style={{ width: '100%', padding: '8px', borderRadius: '6px', border: '1px solid #cbd5e1' }}
                                    >
                                        <option value=''>Caja predefinida (1.1.1.1.01)</option>
                                        {cuentasCajaBanco.map(a => (
                                            <option key={a.id} value={a.id}>{a.codigoCuenta} {a.nombreCuenta}</option>
                                        ))}
                                    </select>
                                    <small style={{ color: '#2563eb', display: 'block', marginTop: '4px' }}>
                                        Generará un movimiento en Caja pendiente de depósito bancario.
                                    </small>
                                </div>
                            )}

                            <div style={{ display: 'flex', gap: '10px' }}>
                                <button type="submit" className="btn-primary" style={{ flex: 1 }}>Confirmar Pago</button>
                                <button 
                                    type="button" 
                                    onClick={() => setSeleccionada(null)} 
                                    style={{ flex: 1, background: '#cbd5e1', border: 'none', borderRadius: '6px', cursor: 'pointer' }}
                                >
                                    Cancelar
                                </button>
                            </div>
                        </form>
                    </div>
                </div>
            )}
        </div>
    );
};

export default CuentasPorCobrar;