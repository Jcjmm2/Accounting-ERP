import React, { useState, useEffect, useContext } from 'react';
import { ConfigContext } from '../Context/ConfigContext';

const num = (v) => { const n = Number(v); return Number.isFinite(n) ? n : 0; };
const fmt2 = (v) => num(v).toFixed(2);
const fmtBs = (v) => num(v).toLocaleString('es-VE', { minimumFractionDigits: 2, maximumFractionDigits: 2 });

export default function CuentasPorPagar() {
    const { API_URL, tasa, empresaActiva } = useContext(ConfigContext);
    const empresaId = Number(empresaActiva?.id ?? 1);

    const [cuentas, setCuentas] = useState([]);
    const [incluirPagadas, setIncluirPagadas] = useState(false);
    const [cuentasCajaBanco, setCuentasCajaBanco] = useState([]);
    const [cuentasBancarias, setCuentasBancarias] = useState([]);
    const [loading, setLoading] = useState(true);

    // Modal pago
    const [seleccionada, setSeleccionada] = useState(null);
    const [montoPago, setMontoPago] = useState('');
    const [cuentaBancariaId, setCuentaBancariaId] = useState('');
    const [cuentaContableId, setCuentaContableId] = useState('');
    const [metodoPago, setMetodoPago] = useState('Transferencia');
    const [referencia, setReferencia] = useState('');
    const [notas, setNotas] = useState('');
    const [procesando, setProcesando] = useState(false);

    // Historial abonos
    const [historialCuenta, setHistorialCuenta] = useState(null);
    const [abonos, setAbonos] = useState([]);

    const getAuthHeaders = (json = true) => {
        const h = { 'Authorization': `Bearer ${localStorage.getItem('token')}` };
        if (json) h['Content-Type'] = 'application/json';
        return h;
    };

    const cargarCuentas = async () => {
        try {
            setLoading(true);
            const res = await fetch(`${API_URL}/Pagos/cxp/pendientes?empresaId=${empresaId}&incluirPagadas=${incluirPagadas}`, {
                headers: getAuthHeaders(false)
            });
            if (res.ok) {
                const data = await res.json();
                setCuentas(Array.isArray(data) ? data : (data?.$values || []));
            }
        } catch (e) {
            console.error('Error cargando CxP:', e);
        } finally {
            setLoading(false);
        }
    };

    const cargarBancos = async () => {
        try {
            const [resCtas, resBancos] = await Promise.all([
                fetch(`${API_URL}/contabilidad/cuentas?empresaId=${empresaId}`, { headers: getAuthHeaders(false) }),
                fetch(`${API_URL}/Bancos/cuentas?empresaId=${empresaId}`, { headers: getAuthHeaders(false) }).catch(() => ({ ok: false }))
            ]);
            if (resCtas.ok) {
                const data = await resCtas.json();
                const lista = Array.isArray(data) ? data : (data?.$values || []);
                const soloCaja = lista.filter(c => String(c.codigoCuenta || '').startsWith('1.1.1.1'));
                setCuentasCajaBanco(soloCaja.length > 0 ? soloCaja : lista.filter(c => String(c.codigoCuenta || '').startsWith('1.1.1')));
            }
            if (resBancos.ok) {
                const dataB = await resBancos.json();
                const listaB = Array.isArray(dataB) ? dataB : (dataB?.$values || []);
                setCuentasBancarias(listaB.filter(b => b.activa !== false));
            }
        } catch (e) {
            console.error('Error cargando bancos:', e);
        }
    };

    useEffect(() => {
        if (empresaId > 0) {
            cargarCuentas();
        }
        // eslint-disable-next-line react-hooks/exhaustive-deps
    }, [empresaId, incluirPagadas]);

    const abrirPago = (c) => {
        setSeleccionada(c);
        setMontoPago(String(c.saldoRestanteUSD || ''));
        setCuentaBancariaId('');
        setCuentaContableId('');
        setMetodoPago('Transferencia');
        setReferencia('');
        setNotas('');
        cargarBancos();
    };

    const verHistorial = async (c) => {
        setHistorialCuenta(c);
        try {
            const res = await fetch(`${API_URL}/Pagos/cxp/abonos/${c.id}?empresaId=${empresaId}`, { headers: getAuthHeaders(false) });
            if (res.ok) {
                const data = await res.json();
                setAbonos(Array.isArray(data) ? data : (data?.$values || []));
            }
        } catch {
            setAbonos([]);
        }
    };

    const esMetodoEfectivo = metodoPago.toLowerCase().includes('efectivo');

    const registrarPago = async (e) => {
        e.preventDefault();
        if (num(montoPago) <= 0) { alert('Indique un monto válido.'); return; }
        if (!esMetodoEfectivo) {
            if (!cuentaBancariaId) { alert('⚠️ Debe seleccionar el Banco Emisor para métodos electrónicos.'); return; }
            if (!referencia.trim()) { alert('⚠️ El N° de Referencia bancaria es obligatorio para conciliación.'); return; }
        }
        setProcesando(true);
        try {
            const dto = {
                idCuenta: seleccionada.id,
                montoAbonadoMonedaBase: num(montoPago),
                metodoPago,
                referencia: referencia.trim() || null,
                notas: notas.trim() || `Pago Fact. ${seleccionada.numeroFactura}`,
                cuentaContableId: esMetodoEfectivo ? (cuentaContableId ? Number(cuentaContableId) : null) : null,
                cuentaBancariaId: esMetodoEfectivo ? null : Number(cuentaBancariaId),
                tasaDeCambio: num(tasa) > 0 ? num(tasa) : null
            };
            const res = await fetch(`${API_URL}/Pagos/cxp/abono?empresaId=${empresaId}`, {
                method: 'POST',
                headers: getAuthHeaders(true),
                body: JSON.stringify(dto)
            });
            const data = await res.json().catch(() => null);
            if (res.ok) {
                alert('✅ Pago a proveedor registrado y contabilizado.');
                setSeleccionada(null);
                cargarCuentas();
            } else {
                alert('❌ ' + (data?.message || 'Error al registrar pago'));
            }
        } catch {
            alert('Error de conexión.');
        } finally {
            setProcesando(false);
        }
    };

    const totalPendienteUSD = cuentas.filter(c => c.estado === 'Pendiente').reduce((a, c) => a + num(c.saldoRestanteUSD), 0);

    return (
        <div className="modulo-container">
            <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', flexWrap: 'wrap', gap: '10px', marginBottom: '16px' }}>
                <div>
                    <h2 style={{ margin: 0 }}>💳 Cuentas por Pagar (Proveedores)</h2>
                    <small style={{ color: '#64748b' }}>
                        {empresaActiva?.razonSocial || ''} · Total por pagar: <strong style={{ color: '#dc2626' }}>${fmt2(totalPendienteUSD)} USD</strong> ({fmtBs(totalPendienteUSD * num(tasa))} Bs.)
                    </small>
                </div>
                <div style={{ display: 'flex', gap: '10px', alignItems: 'center' }}>
                    <label style={{ fontSize: '0.85rem', display: 'flex', alignItems: 'center', gap: '6px', cursor: 'pointer' }}>
                        <input type="checkbox" checked={incluirPagadas} onChange={(e) => setIncluirPagadas(e.target.checked)} />
                        Mostrar pagadas
                    </label>
                    <button onClick={cargarCuentas} className="btn-primary" style={{ background: '#475569' }}>🔄 Actualizar</button>
                </div>
            </div>

            {loading ? <p>Cargando cuentas por pagar...</p> : (
                <table>
                    <thead>
                        <tr>
                            <th>Proveedor</th>
                            <th>Factura / Control</th>
                            <th>Vencimiento</th>
                            <th style={{ textAlign: 'right' }}>Total ($)</th>
                            <th style={{ textAlign: 'right' }}>Saldo ($)</th>
                            <th style={{ textAlign: 'right' }}>Equiv. Bs</th>
                            <th>Estado</th>
                            <th>Acciones</th>
                        </tr>
                    </thead>
                    <tbody>
                        {cuentas.length === 0 ? (
                            <tr><td colSpan="8" style={{ textAlign: 'center', padding: '20px', color: '#64748b' }}>No hay cuentas por pagar pendientes.</td></tr>
                        ) : cuentas.map((c) => {
                            const vencida = c.estado === 'Pendiente' && new Date(c.fechaVencimiento) < new Date();
                            return (
                                <tr key={c.id}>
                                    <td>
                                        <strong>{c.proveedor?.razonsocial || 'Proveedor'}</strong><br />
                                        <small style={{ color: '#64748b' }}>{c.proveedor?.rif || ''}</small>
                                    </td>
                                    <td>
                                        {c.numeroFactura || `#${c.compraId}`}<br />
                                        <small style={{ color: '#64748b' }}>Ctrl: {c.numeroControl || 'N/A'}</small>
                                    </td>
                                    <td style={{ color: vencida ? '#dc2626' : undefined, fontWeight: vencida ? 'bold' : undefined }}>
                                        {new Date(c.fechaVencimiento).toLocaleDateString('es-VE')}
                                    </td>
                                    <td style={{ textAlign: 'right' }}>${fmt2(c.totalOriginalUSD)}</td>
                                    <td style={{ textAlign: 'right', fontWeight: 'bold', color: c.saldoRestanteUSD > 0 ? '#dc2626' : '#16a34a' }}>
                                        ${fmt2(c.saldoRestanteUSD)}
                                    </td>
                                    <td style={{ textAlign: 'right', color: '#2563eb' }}>
                                        {fmtBs(num(c.saldoRestanteUSD) * num(tasa))} Bs
                                    </td>
                                    <td>
                                        <span style={{
                                            padding: '2px 8px', borderRadius: '4px', fontSize: '0.78rem', fontWeight: 'bold',
                                            background: c.estado === 'Pagada' ? '#dcfce7' : '#fef3c7',
                                            color: c.estado === 'Pagada' ? '#166534' : '#92400e'
                                        }}>
                                            {c.estado}
                                        </span>
                                    </td>
                                    <td style={{ display: 'flex', gap: '6px' }}>
                                        {c.estado === 'Pendiente' && (
                                            <button onClick={() => abrirPago(c)} className="btn-primary" style={{ padding: '4px 10px', fontSize: '0.8rem' }}>
                                                💸 Pagar
                                            </button>
                                        )}
                                        <button onClick={() => verHistorial(c)} className="btn-secondary" style={{ padding: '4px 8px', fontSize: '0.8rem' }}>
                                            📜
                                        </button>
                                    </td>
                                </tr>
                            );
                        })}
                    </tbody>
                </table>
            )}

            {seleccionada && (
                <div className="modal-overlay">
                    <div className="modulo-container" style={{ width: '440px' }}>
                        <h3>💸 Registrar Pago a Proveedor</h3>
                        <p style={{ margin: '4px 0' }}><strong>{seleccionada.proveedor?.razonsocial}</strong> · Fact. {seleccionada.numeroFactura}</p>
                        <p style={{ margin: '4px 0 12px 0' }}>Saldo pendiente: <strong style={{ color: '#dc2626' }}>${fmt2(seleccionada.saldoRestanteUSD)} USD</strong></p>

                        <form onSubmit={registrarPago} style={{ display: 'grid', gap: '10px' }}>
                            <div>
                                <label>Monto a Pagar (USD $)</label>
                                <input type="number" step="0.01" min="0.01" max={seleccionada.saldoRestanteUSD} value={montoPago} onChange={(e) => setMontoPago(e.target.value)} required style={{ width: '100%' }} />
                                <small style={{ color: '#2563eb' }}>Equivalente BCV: {fmtBs(num(montoPago) * num(tasa))} Bs.</small>
                            </div>

                            <div style={{ display: 'grid', gridTemplateColumns: '1fr 1fr', gap: '8px' }}>
                                <div>
                                    <label>Método de Pago</label>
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
                                        <option value="Efectivo USD">Efectivo USD</option>
                                        <option value="Efectivo Bs">Efectivo Bs</option>
                                    </select>
                                </div>
                                <div>
                                    <label>{esMetodoEfectivo ? 'N° Referencia (opcional)' : 'N° Referencia *'}</label>
                                    <input type="text" required={!esMetodoEfectivo} value={referencia} onChange={(e) => setReferencia(e.target.value)} placeholder="Ej: 883920" style={{ width: '100%' }} />
                                </div>
                            </div>

                            {!esMetodoEfectivo ? (
                                <div>
                                    <label>Banco Emisor (Conciliación Bancaria) *</label>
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
                                        <option value="">— Seleccione banco obligatorio —</option>
                                        {cuentasBancarias.map(b => <option key={b.id} value={b.id}>{b.banco} · {b.numeroCuenta} ({b.moneda})</option>)}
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
                                <div>
                                    <label>Cuenta de Caja (1.1.1.1.*)</label>
                                    <select value={cuentaContableId} onChange={(e) => setCuentaContableId(e.target.value)} style={{ width: '100%', padding: '8px', borderRadius: '6px', border: '1px solid #cbd5e1' }}>
                                        <option value="">Caja predefinida (1.1.1.1.01)</option>
                                        {cuentasCajaBanco.map(c => <option key={c.id} value={c.id}>{c.codigoCuenta} · {c.nombreCuenta}</option>)}
                                    </select>
                                    <small style={{ color: '#2563eb', display: 'block', marginTop: '4px' }}>
                                        Registrará un egreso trazable en Caja.
                                    </small>
                                </div>
                            )}

                            <div>
                                <label>Observaciones</label>
                                <input type="text" value={notas} onChange={(e) => setNotas(e.target.value)} placeholder="Notas del pago" style={{ width: '100%' }} />
                            </div>

                            <div style={{ display: 'flex', gap: '10px', marginTop: '8px' }}>
                                <button type="submit" disabled={procesando} className="btn-primary" style={{ flex: 1 }}>
                                    {procesando ? 'Procesando...' : 'Confirmar Pago'}
                                </button>
                                <button type="button" onClick={() => setSeleccionada(null)} className="btn-secondary" style={{ flex: 1 }}>Cancelar</button>
                            </div>
                        </form>
                    </div>
                </div>
            )}

            {historialCuenta && (
                <div className="modal-overlay">
                    <div className="modulo-container" style={{ width: '560px' }}>
                        <h3>📜 Historial de Pagos — Fact. {historialCuenta.numeroFactura}</h3>
                        <table>
                            <thead>
                                <tr>
                                    <th>Fecha</th>
                                    <th>Método</th>
                                    <th>Ref.</th>
                                    <th style={{ textAlign: 'right' }}>USD</th>
                                    <th style={{ textAlign: 'right' }}>Bs.</th>
                                </tr>
                            </thead>
                            <tbody>
                                {abonos.length === 0 ? (
                                    <tr><td colSpan="5" style={{ textAlign: 'center', padding: '14px' }}>Sin pagos registrados aún.</td></tr>
                                ) : abonos.map(a => (
                                    <tr key={a.id}>
                                        <td>{new Date(a.fechaAbono).toLocaleDateString('es-VE')}</td>
                                        <td>{a.metodoPago}</td>
                                        <td>{a.referencia || '—'}</td>
                                        <td style={{ textAlign: 'right' }}>${fmt2(a.montoAbonadoMonedaBase)}</td>
                                        <td style={{ textAlign: 'right' }}>{fmtBs(a.montoAbonadoBs)}</td>
                                    </tr>
                                ))}
                            </tbody>
                        </table>
                        <button onClick={() => setHistorialCuenta(null)} className="btn-secondary" style={{ marginTop: '12px', width: '100%' }}>Cerrar</button>
                    </div>
                </div>
            )}
        </div>
    );
}
