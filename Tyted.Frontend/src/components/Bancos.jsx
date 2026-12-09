import React, { useState, useEffect, useContext } from 'react';
import { ConfigContext } from '../Context/ConfigContext';

const num = (v) => { const n = Number(v); return Number.isFinite(n) ? n : 0; };
const fmt2 = (v) => num(v).toLocaleString('es-VE', { minimumFractionDigits: 2, maximumFractionDigits: 2 });

export default function Bancos() {
    const { API_URL, tasa, empresaActiva } = useContext(ConfigContext);
    const empresaId = Number(empresaActiva?.id ?? 1);

    const [tab, setTab] = useState('cuentas'); // 'cuentas' | 'movimientos' | 'conciliacion'
    const [cuentasBancarias, setCuentasBancarias] = useState([]);
    const [planCuentas, setPlanCuentas] = useState([]);
    const [movimientos, setMovimientos] = useState([]);
    const [loading, setLoading] = useState(true);

    // Nueva cuenta bancaria
    const [showModalBanco, setShowModalBanco] = useState(false);
    const [formBanco, setFormBanco] = useState({
        banco: '', numeroCuenta: '', tipoCuenta: 'CORRIENTE', moneda: 'VES',
        cuentaContableId: '', saldoInicial: 0, titular: ''
    });

    // Movimientos & Transferencias
    const [filtroBancoId, setFiltroBancoId] = useState('');
    const [filtroOrigen, setFiltroOrigen] = useState('');
    const [cajaPendientes, setCajaPendientes] = useState([]);
    const [cajaForms, setCajaForms] = useState({});
    const [showModalMov, setShowModalMov] = useState(false);
    const [formMov, setFormMov] = useState({
        cuentaBancariaId: '', tipo: 'EGRESO', tipoMovimiento: 'COMISION_BANCARIA',
        montoMonedaCuenta: '', tasaDeCambio: num(tasa) || 1, referencia: '', concepto: '',
        cuentaContableContrapartidaId: ''
    });
    const [showModalTransf, setShowModalTransf] = useState(false);
    const [formTransf, setFormTransf] = useState({
        cuentaOrigenId: '', cuentaDestinoId: '', montoOrigen: '', tasaDeCambio: num(tasa) || 1,
        referencia: '', concepto: ''
    });

    // Conciliación bancaria
    const [concBancoId, setConcBancoId] = useState('');
    const [fechaCorte, setFechaCorte] = useState(new Date().toISOString().split('T')[0]);
    const [saldoExtracto, setSaldoExtracto] = useState('');
    const [csvTexto, setCsvTexto] = useState('');
    const [resumenConc, setResumenConc] = useState(null);
    const [selMovId, setSelMovId] = useState(null);
    const [selExtId, setSelExtId] = useState(null);
    const [ajusteCuentaId, setAjusteCuentaId] = useState('');

    const getAuthHeaders = (json = true) => {
        const h = { 'Authorization': `Bearer ${localStorage.getItem('token')}` };
        if (json) h['Content-Type'] = 'application/json';
        return h;
    };

    const cargarBase = async () => {
        if (empresaId <= 0) return;
        try {
            setLoading(true);
            const [resB, resC] = await Promise.all([
                fetch(`${API_URL}/Bancos/cuentas?empresaId=${empresaId}`, { headers: getAuthHeaders(false) }),
                fetch(`${API_URL}/contabilidad/cuentas?empresaId=${empresaId}`, { headers: getAuthHeaders(false) })
            ]);
            if (resB.ok) {
                const d = await resB.json();
                setCuentasBancarias(Array.isArray(d) ? d : (d?.$values || []));
            }
            if (resC.ok) {
                const d = await resC.json();
                setPlanCuentas(Array.isArray(d) ? d : (d?.$values || []));
            }
        } catch (e) {
            console.error('Error cargando bancos:', e);
        } finally {
            setLoading(false);
        }
    };

    const cargarMovimientos = async (bancoId = filtroBancoId, origen = filtroOrigen) => {
        if (empresaId <= 0) return;
        try {
            const qsBanco = bancoId ? `&cuentaBancariaId=${bancoId}` : '';
            const qsOrigen = origen ? `&origenModulo=${origen}` : '';
            const res = await fetch(`${API_URL}/Bancos/movimientos?empresaId=${empresaId}${qsBanco}${qsOrigen}`, { headers: getAuthHeaders(false) });
            if (res.ok) {
                const d = await res.json();
                setMovimientos(Array.isArray(d) ? d : (d?.$values || []));
            }
        } catch (e) {
            console.error('Error cargando movimientos:', e);
        }
    };

    const cargarCajaPendiente = async () => {
        if (empresaId <= 0) return;
        try {
            const res = await fetch(`${API_URL}/Bancos/caja/pendientes?empresaId=${empresaId}`, { headers: getAuthHeaders(false) });
            if (res.ok) {
                const d = await res.json();
                const grupos = Array.isArray(d?.grupos) ? d.grupos : (d?.grupos?.$values || []);
                setCajaPendientes(grupos);
                const init = {};
                grupos.forEach((g, idx) => {
                    const key = `${g.cajaSesionId || 0}-${g.metodoPago}-${g.cuentaBancariaSugeridaId || 0}-${idx}`;
                    const esUsd = g.moneda === 'USD' || g.metodoPago === 'EFECTIVO_USD' || g.metodoPago === 'ZELLE';
                    init[key] = {
                        cuentaBancariaDestinoId: g.cuentaBancariaSugeridaId ? String(g.cuentaBancariaSugeridaId) : '',
                        referenciaLote: '',
                        montoLiquidarCuenta: String(esUsd ? num(g.totalUSD) : num(g.totalVES)),
                        comisionBancariaBs: ''
                    };
                });
                setCajaForms(init);
            }
        } catch (e) {
            console.error('Error cargando caja pendiente:', e);
        }
    };

    const liquidarGrupoCaja = async (g, key) => {
        const f = cajaForms[key] || {};
        if (!f.cuentaBancariaDestinoId) { alert('Seleccione la cuenta bancaria destino.'); return; }
        if (num(f.montoLiquidarCuenta) <= 0) { alert('Indique un monto válido a liquidar.'); return; }
        try {
            const res = await fetch(`${API_URL}/Bancos/liquidar-caja`, {
                method: 'POST',
                headers: getAuthHeaders(true),
                body: JSON.stringify({
                    empresaId,
                    fecha: new Date().toISOString(),
                    tasaDeCambio: num(tasa) || 1,
                    lotes: [{
                        movimientoCajaIds: g.movimientoCajaIds?.$values || g.movimientoCajaIds || [],
                        cuentaBancariaDestinoId: Number(f.cuentaBancariaDestinoId),
                        referenciaLote: f.referenciaLote?.trim() || null,
                        montoLiquidarCuenta: num(f.montoLiquidarCuenta),
                        comisionBancariaBs: num(f.comisionBancariaBs)
                    }]
                })
            });
            const d = await res.json().catch(() => null);
            if (res.ok) {
                alert('✅ ' + (d?.message || 'Liquidado a banco correctamente.'));
                cargarBase();
                cargarMovimientos();
                cargarCajaPendiente();
            } else {
                alert('❌ ' + (d?.message || 'Error al liquidar grupo de caja'));
            }
        } catch { alert('Error de conexión.'); }
    };

    useEffect(() => {
        cargarBase();
        cargarMovimientos('', '');
        cargarCajaPendiente();
        setResumenConc(null);
        // eslint-disable-next-line react-hooks/exhaustive-deps
    }, [empresaId]);

    const cuentas111 = planCuentas.filter(c => c.esMovimiento && c.activa !== false && String(c.codigoCuenta || '').startsWith('1.1.1'));
    const cuentasMovimiento = planCuentas.filter(c => c.esMovimiento && c.activa !== false);

    const guardarBanco = async (e) => {
        e.preventDefault();
        try {
            const res = await fetch(`${API_URL}/Bancos/cuentas`, {
                method: 'POST',
                headers: getAuthHeaders(true),
                body: JSON.stringify({
                    ...formBanco,
                    empresaId,
                    cuentaContableId: Number(formBanco.cuentaContableId),
                    saldoInicial: num(formBanco.saldoInicial)
                })
            });
            const d = await res.json().catch(() => null);
            if (res.ok) {
                alert('✅ Cuenta bancaria registrada.');
                setShowModalBanco(false);
                setFormBanco({ banco: '', numeroCuenta: '', tipoCuenta: 'CORRIENTE', moneda: 'VES', cuentaContableId: '', saldoInicial: 0, titular: '' });
                cargarBase();
            } else {
                alert('❌ ' + (d?.message || 'Error al guardar banco'));
            }
        } catch { alert('Error de conexión.'); }
    };

    const guardarMovimiento = async (e) => {
        e.preventDefault();
        try {
            const res = await fetch(`${API_URL}/Bancos/movimientos`, {
                method: 'POST',
                headers: getAuthHeaders(true),
                body: JSON.stringify({
                    ...formMov,
                    empresaId,
                    cuentaBancariaId: Number(formMov.cuentaBancariaId),
                    cuentaContableContrapartidaId: formMov.cuentaContableContrapartidaId ? Number(formMov.cuentaContableContrapartidaId) : null,
                    montoMonedaCuenta: num(formMov.montoMonedaCuenta),
                    tasaDeCambio: num(formMov.tasaDeCambio) || num(tasa) || 1
                })
            });
            const d = await res.json().catch(() => null);
            if (res.ok) {
                alert('✅ Movimiento bancario registrado.');
                setShowModalMov(false);
                cargarBase();
                cargarMovimientos();
            } else {
                alert('❌ ' + (d?.message || 'Error al registrar movimiento'));
            }
        } catch { alert('Error de conexión.'); }
    };

    const guardarTransferencia = async (e) => {
        e.preventDefault();
        try {
            const res = await fetch(`${API_URL}/Bancos/transferencia`, {
                method: 'POST',
                headers: getAuthHeaders(true),
                body: JSON.stringify({
                    ...formTransf,
                    empresaId,
                    cuentaOrigenId: Number(formTransf.cuentaOrigenId),
                    cuentaDestinoId: Number(formTransf.cuentaDestinoId),
                    montoOrigen: num(formTransf.montoOrigen),
                    tasaDeCambio: num(formTransf.tasaDeCambio) || num(tasa) || 1
                })
            });
            const d = await res.json().catch(() => null);
            if (res.ok) {
                alert('✅ Transferencia entre cuentas contabilizada.');
                setShowModalTransf(false);
                cargarBase();
                cargarMovimientos();
            } else {
                alert('❌ ' + (d?.message || 'Error al transferir'));
            }
        } catch { alert('Error de conexión.'); }
    };

    const importarCsvExtracto = async () => {
        if (!concBancoId) { alert('Seleccione la cuenta bancaria.'); return; }
        const filas = csvTexto.split(/\r?\n/).map(l => l.trim()).filter(Boolean);
        if (filas.length === 0) { alert('Pegue líneas del extracto o cargue un archivo CSV.'); return; }

        const lineas = [];
        for (const f of filas) {
            const cols = f.split(/[;,\t]/).map(c => c.trim());
            if (cols.length < 4) continue;
            // Formato esperado: Fecha(YYYY-MM-DD), Referencia, Descripcion, Cargo, Abono
            if (isNaN(Date.parse(cols[0]))) continue; // salta encabezados
            lineas.push({
                fecha: new Date(cols[0] + 'T12:00:00').toISOString(),
                referencia: cols[1] || null,
                descripcion: cols[2] || 'Extracto',
                cargo: num(cols[3]),
                abono: num(cols[4])
            });
        }
        if (lineas.length === 0) {
            alert('No se detectaron filas válidas. Formato: YYYY-MM-DD,Referencia,Descripcion,Cargo,Abono');
            return;
        }
        try {
            const res = await fetch(`${API_URL}/Bancos/extracto/importar`, {
                method: 'POST',
                headers: getAuthHeaders(true),
                body: JSON.stringify({ empresaId, cuentaBancariaId: Number(concBancoId), lineas })
            });
            const d = await res.json().catch(() => null);
            if (res.ok) {
                alert('✅ ' + d.message);
                setCsvTexto('');
                ejecutarConciliacionAuto();
            } else {
                alert('❌ ' + (d?.message || 'Error importando extracto'));
            }
        } catch { alert('Error de conexión.'); }
    };

    const cargarArchivoCsv = (e) => {
        const file = e.target.files?.[0];
        if (!file) return;
        const reader = new FileReader();
        reader.onload = (ev) => setCsvTexto(String(ev.target?.result || ''));
        reader.readAsText(file);
    };

    const ejecutarConciliacionAuto = async () => {
        if (!concBancoId) { alert('Seleccione la cuenta bancaria a conciliar.'); return; }
        try {
            const res = await fetch(`${API_URL}/Bancos/conciliar/auto`, {
                method: 'POST',
                headers: getAuthHeaders(true),
                body: JSON.stringify({
                    empresaId,
                    cuentaBancariaId: Number(concBancoId),
                    fechaCorte: new Date(fechaCorte + 'T12:00:00').toISOString(),
                    saldoExtractoBanco: num(saldoExtracto)
                })
            });
            const d = await res.json().catch(() => null);
            if (res.ok) {
                setResumenConc(d);
                setSelMovId(null);
                setSelExtId(null);
                cargarBase();
            } else {
                alert('❌ ' + (d?.message || 'Error conciliando'));
            }
        } catch { alert('Error de conexión.'); }
    };

    const emparejarManual = async () => {
        if (!resumenConc?.conciliacion?.id || !selMovId || !selExtId) {
            alert('Seleccione un movimiento en libros y una línea del extracto.');
            return;
        }
        try {
            const res = await fetch(`${API_URL}/Bancos/conciliar/manual`, {
                method: 'POST',
                headers: getAuthHeaders(true),
                body: JSON.stringify({
                    conciliacionBancariaId: resumenConc.conciliacion.id,
                    movimientoBancarioId: selMovId,
                    extractoBancarioLineaId: selExtId
                })
            });
            const d = await res.json().catch(() => null);
            if (res.ok) {
                setResumenConc(d);
                setSelMovId(null);
                setSelExtId(null);
            } else {
                alert('❌ ' + (d?.message || 'Error en cruce manual'));
            }
        } catch { alert('Error de conexión.'); }
    };

    const contabilizarAjusteExtracto = async (lineaId) => {
        if (!ajusteCuentaId) { alert('Seleccione la cuenta de gasto/ingreso contrapartida (ej. Comisiones Bancarias / IGTF).'); return; }
        try {
            const res = await fetch(`${API_URL}/Bancos/conciliar/ajuste-extracto`, {
                method: 'POST',
                headers: getAuthHeaders(true),
                body: JSON.stringify({
                    conciliacionBancariaId: resumenConc.conciliacion.id,
                    extractoBancarioLineaId: lineaId,
                    cuentaContableContrapartidaId: Number(ajusteCuentaId),
                    tasaDeCambio: num(tasa) || 1
                })
            });
            const d = await res.json().catch(() => null);
            if (res.ok) {
                alert('✅ Ajuste contable generado y línea conciliada.');
                setResumenConc(d);
                cargarBase();
            } else {
                alert('❌ ' + (d?.message || 'Error contabilizando ajuste'));
            }
        } catch { alert('Error de conexión.'); }
    };

    const cerrarConciliacion = async () => {
        if (!resumenConc?.conciliacion?.id) return;
        if (!window.confirm('¿Cerrar definitivamente esta conciliación bancaria?')) return;
        try {
            const res = await fetch(`${API_URL}/Bancos/conciliar/${resumenConc.conciliacion.id}/cerrar`, {
                method: 'POST',
                headers: getAuthHeaders(true),
                body: JSON.stringify({ observaciones: 'Conciliación cerrada' })
            });
            const d = await res.json().catch(() => null);
            if (res.ok) {
                alert('✅ Conciliación bancaria cerrada.');
                setResumenConc(d);
            } else {
                alert('❌ ' + (d?.message || 'Error al cerrar'));
            }
        } catch { alert('Error de conexión.'); }
    };

    return (
        <div className="modulo-container">
            <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', flexWrap: 'wrap', gap: '10px', marginBottom: '16px' }}>
                <div>
                    <h2 style={{ margin: 0 }}>🏦 Bancos y Conciliación Bancaria</h2>
                    <small style={{ color: '#64748b' }}>
                        {empresaActiva?.razonSocial || ''} · Cuentas bancarias multimoneda (VES / USD-Zelle), libro auxiliar y conciliación
                    </small>
                </div>
                <div style={{ display: 'flex', gap: '8px', flexWrap: 'wrap' }}>
                    <button onClick={() => setTab('cuentas')} className={tab === 'cuentas' ? 'btn-primary' : 'btn-secondary'}>🏦 Cuentas ({cuentasBancarias.length})</button>
                    <button onClick={() => { setTab('caja'); cargarCajaPendiente(); }} className={tab === 'caja' ? 'btn-primary' : 'btn-secondary'}>💵 Caja → Banco ({cajaPendientes.length})</button>
                    <button onClick={() => { setTab('movimientos'); cargarMovimientos(); }} className={tab === 'movimientos' ? 'btn-primary' : 'btn-secondary'}>📒 Movimientos</button>
                    <button onClick={() => setTab('conciliacion')} className={tab === 'conciliacion' ? 'btn-primary' : 'btn-secondary'}>⚖️ Conciliación Bancaria</button>
                </div>
            </div>

            {tab === 'cuentas' && (
                <>
                    <div style={{ marginBottom: '14px', display: 'flex', justifyContent: 'flex-end', gap: '10px' }}>
                        <button onClick={() => setShowModalTransf(true)} className="btn-secondary">🔁 Transferencia entre Cuentas</button>
                        <button onClick={() => setShowModalBanco(true)} className="btn-primary">+ Nueva Cuenta Bancaria</button>
                    </div>
                    {loading ? <p>Cargando cuentas...</p> : (
                        <table>
                            <thead>
                                <tr>
                                    <th>Banco</th>
                                    <th>N° Cuenta</th>
                                    <th>Tipo / Moneda</th>
                                    <th>Cuenta Contable</th>
                                    <th style={{ textAlign: 'right' }}>Saldo Inicial</th>
                                    <th style={{ textAlign: 'right' }}>Saldo Libros</th>
                                    <th style={{ textAlign: 'right' }}>En Tránsito (+/-)</th>
                                </tr>
                            </thead>
                            <tbody>
                                {cuentasBancarias.length === 0 ? (
                                    <tr><td colSpan="7" style={{ textAlign: 'center', padding: '20px', color: '#64748b' }}>No hay cuentas bancarias registradas para esta empresa.</td></tr>
                                ) : cuentasBancarias.map(b => (
                                    <tr key={b.id}>
                                        <td><strong>{b.banco}</strong><br /><small style={{ color: '#64748b' }}>{b.titular || ''}</small></td>
                                        <td><code>{b.numeroCuenta}</code></td>
                                        <td>{b.tipoCuenta} · <strong>{b.moneda}</strong></td>
                                        <td>{b.codigoCuenta} · {b.nombreCuenta}</td>
                                        <td style={{ textAlign: 'right' }}>{fmt2(b.saldoInicial)} {b.moneda}</td>
                                        <td style={{ textAlign: 'right', fontWeight: 'bold', color: '#0f766e' }}>{fmt2(b.saldoLibros)} {b.moneda}</td>
                                        <td style={{ textAlign: 'right', fontSize: '0.82rem' }}>
                                            <span style={{ color: '#16a34a' }}>+{fmt2(b.pendientesIngresos)}</span> / <span style={{ color: '#dc2626' }}>-{fmt2(b.pendientesEgresos)}</span>
                                        </td>
                                    </tr>
                                ))}
                            </tbody>
                        </table>
                    )}
                </>
            )}

            {tab === 'caja' && (
                <div style={{ display: 'grid', gap: '12px' }}>
                    <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', flexWrap: 'wrap', gap: '8px' }}>
                        <small style={{ color: '#475569' }}>
                            Cobros de facturación y CxC en Caja pendientes por pasar/depositar a cuentas bancarias (agrupados por turno y método).
                        </small>
                        <button onClick={cargarCajaPendiente} className="btn-secondary">🔄 Actualizar</button>
                    </div>
                    {cajaPendientes.length === 0 ? (
                        <div style={{ padding: '24px', textAlign: 'center', background: '#f8fafc', borderRadius: '8px', border: '1px dashed #cbd5e1', color: '#64748b' }}>
                            No hay lotes ni efectivo en caja pendientes de liquidar a banco.
                        </div>
                    ) : cajaPendientes.map((g, idx) => {
                        const key = `${g.cajaSesionId || 0}-${g.metodoPago}-${g.cuentaBancariaSugeridaId || 0}-${idx}`;
                        const f = cajaForms[key] || {};
                        const esUsd = g.moneda === 'USD' || g.metodoPago === 'EFECTIVO_USD' || g.metodoPago === 'ZELLE';
                        return (
                            <div key={key} style={{ background: '#f8fafc', border: '1px solid #cbd5e1', borderRadius: '8px', padding: '12px', display: 'grid', gap: '8px' }}>
                                <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', flexWrap: 'wrap', gap: '8px' }}>
                                    <div>
                                        <strong>{g.metodoPago}</strong> · {g.cajaSesionId ? `Turno #${g.cajaSesionId}` : 'Caja Admin'} ({g.cajero} · {new Date(g.fechaTurno).toLocaleDateString('es-VE')})
                                        {g.sesionAbierta && <span style={{ marginLeft: '6px', fontSize: '0.72rem', color: '#d97706', fontWeight: 'bold' }}>[Turno abierto]</span>}
                                        <div style={{ fontSize: '0.78rem', color: '#64748b' }}>
                                            {g.cantidad} operación(es){g.bancoSugerido ? ` · Sugerido: ${g.bancoSugerido}` : ' · Destino abierto a criterio del usuario'}
                                        </div>
                                    </div>
                                    <div style={{ textAlign: 'right' }}>
                                        <div style={{ fontWeight: 'bold', fontSize: '1rem', color: '#0f766e' }}>
                                            {esUsd ? `$${fmt2(g.totalUSD)} USD` : `${fmt2(g.totalVES)} Bs.`}
                                        </div>
                                        <small style={{ color: '#64748b' }}>{esUsd ? `≈ ${fmt2(g.totalVES)} Bs.` : `≈ $${fmt2(g.totalUSD)} USD`}</small>
                                    </div>
                                </div>
                                <div style={{ display: 'grid', gridTemplateColumns: 'repeat(auto-fit, minmax(160px, 1fr))', gap: '8px', alignItems: 'end' }}>
                                    <div>
                                        <label style={{ fontSize: '0.74rem', fontWeight: 'bold' }}>Banco Destino *</label>
                                        <select
                                            value={f.cuentaBancariaDestinoId || ''}
                                            onChange={(e) => setCajaForms(prev => ({ ...prev, [key]: { ...prev[key], cuentaBancariaDestinoId: e.target.value } }))}
                                            style={{ width: '100%', padding: '7px', borderRadius: '6px', border: '1px solid #cbd5e1' }}
                                        >
                                            <option value="">— Seleccione cuenta bancaria —</option>
                                            {cuentasBancarias.map(b => <option key={b.id} value={b.id}>{b.banco} · {b.numeroCuenta} ({b.moneda})</option>)}
                                        </select>
                                    </div>
                                    <div>
                                        <label style={{ fontSize: '0.74rem', fontWeight: 'bold' }}>N° Lote / Planilla</label>
                                        <input
                                            value={f.referenciaLote || ''}
                                            onChange={(e) => setCajaForms(prev => ({ ...prev, [key]: { ...prev[key], referenciaLote: e.target.value } }))}
                                            placeholder="Ej: Lote 045 / Dep. 9921"
                                            style={{ width: '100%' }}
                                        />
                                    </div>
                                    <div>
                                        <label style={{ fontSize: '0.74rem', fontWeight: 'bold' }}>Monto a Depositar</label>
                                        <input
                                            type="number" step="0.01" min="0.01"
                                            value={f.montoLiquidarCuenta || ''}
                                            onChange={(e) => setCajaForms(prev => ({ ...prev, [key]: { ...prev[key], montoLiquidarCuenta: e.target.value } }))}
                                            style={{ width: '100%' }}
                                        />
                                    </div>
                                    <div>
                                        <label style={{ fontSize: '0.74rem', fontWeight: 'bold' }}>Comisión Banco Bs.</label>
                                        <input
                                            type="number" step="0.01" min="0"
                                            value={f.comisionBancariaBs || ''}
                                            onChange={(e) => setCajaForms(prev => ({ ...prev, [key]: { ...prev[key], comisionBancariaBs: e.target.value } }))}
                                            placeholder="0.00"
                                            style={{ width: '100%' }}
                                        />
                                    </div>
                                    <button onClick={() => liquidarGrupoCaja(g, key)} className="btn-primary">
                                        🏦 Pasar a Banco
                                    </button>
                                </div>
                            </div>
                        );
                    })}
                </div>
            )}

            {tab === 'movimientos' && (
                <>
                    <div style={{ display: 'flex', justifyContent: 'space-between', marginBottom: '12px', gap: '10px', flexWrap: 'wrap' }}>
                        <div style={{ display: 'flex', gap: '8px', flexWrap: 'wrap' }}>
                            <select
                                value={filtroBancoId}
                                onChange={(e) => { setFiltroBancoId(e.target.value); cargarMovimientos(e.target.value, filtroOrigen); }}
                                style={{ padding: '8px', borderRadius: '6px', border: '1px solid #cbd5e1', minWidth: '220px' }}
                            >
                                <option value="">— Todas las cuentas bancarias —</option>
                                {cuentasBancarias.map(b => <option key={b.id} value={b.id}>{b.banco} · {b.numeroCuenta} ({b.moneda})</option>)}
                            </select>
                            <select
                                value={filtroOrigen}
                                onChange={(e) => { setFiltroOrigen(e.target.value); cargarMovimientos(filtroBancoId, e.target.value); }}
                                style={{ padding: '8px', borderRadius: '6px', border: '1px solid #cbd5e1' }}
                            >
                                <option value="">— Todos los orígenes —</option>
                                <option value="CAJA">CAJA (Cierres / Depósitos)</option>
                                <option value="CXC">CXC (Cobranzas)</option>
                                <option value="CXP">CXP (Proveedores)</option>
                                <option value="COMPRA">COMPRA (Contado)</option>
                                <option value="MEDICO">MEDICO (Honorarios)</option>
                                <option value="BANCO">BANCO (Manual / Transf.)</option>
                                <option value="CONCILIACION">CONCILIACION (Ajustes)</option>
                            </select>
                        </div>
                        <div style={{ display: 'flex', gap: '8px' }}>
                            <button onClick={() => setShowModalTransf(true)} className="btn-secondary">🔁 Transferir</button>
                            <button onClick={() => setShowModalMov(true)} className="btn-primary">+ Movimiento / Comisión / IGTF</button>
                        </div>
                    </div>
                    <table>
                        <thead>
                            <tr>
                                <th>Fecha</th>
                                <th>Banco</th>
                                <th>Origen</th>
                                <th>Tipo</th>
                                <th>Ref.</th>
                                <th>Concepto</th>
                                <th style={{ textAlign: 'right' }}>Monto Cuenta</th>
                                <th style={{ textAlign: 'right' }}>Equiv. Bs.</th>
                                <th>Conciliación</th>
                            </tr>
                        </thead>
                        <tbody>
                            {movimientos.length === 0 ? (
                                <tr><td colSpan="9" style={{ textAlign: 'center', padding: '20px', color: '#64748b' }}>Sin movimientos bancarios.</td></tr>
                            ) : movimientos.map(m => (
                                <tr key={m.id}>
                                    <td>{new Date(m.fecha).toLocaleDateString('es-VE')}</td>
                                    <td>{m.cuentaBancaria?.banco} ({m.cuentaBancaria?.moneda})</td>
                                    <td><code>{m.origenModulo ? `${m.origenModulo}${m.origenId ? ` #${m.origenId}` : ''}` : 'MANUAL'}</code></td>
                                    <td style={{ color: m.tipo === 'INGRESO' ? '#16a34a' : '#dc2626', fontWeight: 'bold' }}>{m.tipo} · {m.tipoMovimiento}</td>
                                    <td><code>{m.referencia || '—'}</code></td>
                                    <td>{m.concepto}</td>
                                    <td style={{ textAlign: 'right', fontWeight: 'bold' }}>{fmt2(m.montoMonedaCuenta)} {m.cuentaBancaria?.moneda}</td>
                                    <td style={{ textAlign: 'right' }}>{fmt2(m.montoBs)} Bs</td>
                                    <td>
                                        <span style={{
                                            padding: '2px 7px', borderRadius: '4px', fontSize: '0.75rem', fontWeight: 'bold',
                                            background: m.estadoConciliacion === 'CONCILIADO' ? '#dcfce7' : m.estadoConciliacion === 'ANULADO' ? '#fee2e2' : '#fef3c7',
                                            color: m.estadoConciliacion === 'CONCILIADO' ? '#166534' : m.estadoConciliacion === 'ANULADO' ? '#991b1b' : '#92400e'
                                        }}>
                                            {m.estadoConciliacion}
                                        </span>
                                    </td>
                                </tr>
                            ))}
                        </tbody>
                    </table>
                </>
            )}

            {tab === 'conciliacion' && (
                <div style={{ display: 'grid', gap: '16px' }}>
                    <div style={{ background: '#f8fafc', padding: '14px', borderRadius: '8px', border: '1px solid #cbd5e1', display: 'grid', gridTemplateColumns: 'repeat(auto-fit, minmax(200px, 1fr))', gap: '10px', alignItems: 'end' }}>
                        <div>
                            <label style={{ fontSize: '0.76rem', fontWeight: 'bold' }}>Cuenta Bancaria</label>
                            <select value={concBancoId} onChange={(e) => setConcBancoId(e.target.value)} style={{ width: '100%', padding: '8px', borderRadius: '6px', border: '1px solid #cbd5e1' }}>
                                <option value="">— Seleccione banco —</option>
                                {cuentasBancarias.map(b => <option key={b.id} value={b.id}>{b.banco} · {b.numeroCuenta} ({b.moneda})</option>)}
                            </select>
                        </div>
                        <div>
                            <label style={{ fontSize: '0.76rem', fontWeight: 'bold' }}>Fecha de Corte</label>
                            <input type="date" value={fechaCorte} onChange={(e) => setFechaCorte(e.target.value)} style={{ width: '100%' }} />
                        </div>
                        <div>
                            <label style={{ fontSize: '0.76rem', fontWeight: 'bold' }}>Saldo Final s/ Extracto Bancario</label>
                            <input type="number" step="0.01" value={saldoExtracto} onChange={(e) => setSaldoExtracto(e.target.value)} placeholder="0.00" style={{ width: '100%' }} />
                        </div>
                        <button onClick={ejecutarConciliacionAuto} className="btn-primary">⚡ Conciliar Automáticamente</button>
                    </div>

                    <div style={{ background: '#fff', padding: '14px', borderRadius: '8px', border: '1px solid #cbd5e1' }}>
                        <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', marginBottom: '8px', flexWrap: 'wrap', gap: '8px' }}>
                            <strong>📥 Importar Estado de Cuenta (CSV: YYYY-MM-DD,Referencia,Descripción,Cargo,Abono)</strong>
                            <input type="file" accept=".csv,.txt" onChange={cargarArchivoCsv} />
                        </div>
                        <textarea
                            value={csvTexto}
                            onChange={(e) => setCsvTexto(e.target.value)}
                            placeholder="2026-12-05,491028,Transferencia paciente,0,1500.00&#10;2026-12-06,COM-01,Comisión mantenimiento,25.00,0"
                            style={{ width: '100%', minHeight: '70px', padding: '8px', borderRadius: '6px', border: '1px solid #cbd5e1', fontFamily: 'monospace', fontSize: '0.82rem', boxSizing: 'border-box' }}
                        />
                        <button onClick={importarCsvExtracto} className="btn-secondary" style={{ marginTop: '8px' }}>📤 Cargar Extracto al Banco</button>
                    </div>

                    {resumenConc && (
                        <>
                            <div style={{ display: 'grid', gridTemplateColumns: 'repeat(auto-fit, minmax(160px, 1fr))', gap: '10px', background: '#eff6ff', padding: '12px', borderRadius: '8px', border: '1px solid #93c5fd' }}>
                                <div><small>Saldo Extracto</small><div style={{ fontWeight: 'bold' }}>{fmt2(resumenConc.conciliacion.saldoExtractoBanco)}</div></div>
                                <div><small>+ Ingresos Tránsito</small><div style={{ fontWeight: 'bold', color: '#16a34a' }}>+{fmt2(resumenConc.conciliacion.partidasTransitoIngresos)}</div></div>
                                <div><small>- Egresos Tránsito</small><div style={{ fontWeight: 'bold', color: '#dc2626' }}>-{fmt2(resumenConc.conciliacion.partidasTransitoEgresos)}</div></div>
                                <div><small>Saldo Libros</small><div style={{ fontWeight: 'bold' }}>{fmt2(resumenConc.conciliacion.saldoLibros)}</div></div>
                                <div>
                                    <small>Diferencia</small>
                                    <div style={{ fontWeight: 'bold', color: Math.abs(num(resumenConc.conciliacion.diferencia)) < 0.01 ? '#16a34a' : '#dc2626' }}>
                                        {fmt2(resumenConc.conciliacion.diferencia)}
                                    </div>
                                </div>
                                <div style={{ display: 'flex', alignItems: 'center', justifyContent: 'flex-end' }}>
                                    {resumenConc.conciliacion.estado !== 'Cerrada' ? (
                                        <button onClick={cerrarConciliacion} className="btn-primary" style={{ background: '#059669' }}>🔒 Cerrar Conciliación</button>
                                    ) : (
                                        <strong style={{ color: '#166534' }}>✅ CERRADA</strong>
                                    )}
                                </div>
                            </div>

                            <div style={{ display: 'grid', gridTemplateColumns: '1fr 1fr', gap: '16px' }}>
                                <div style={{ border: '1px solid #cbd5e1', borderRadius: '8px', padding: '10px' }}>
                                    <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', marginBottom: '8px' }}>
                                        <strong>📒 Pendientes en Libros ({resumenConc.movsPendientes.length})</strong>
                                        {selMovId && selExtId && (
                                            <button onClick={emparejarManual} className="btn-primary" style={{ padding: '4px 10px', fontSize: '0.78rem' }}>🔗 Emparejar Selección</button>
                                        )}
                                    </div>
                                    <table style={{ fontSize: '0.82rem' }}>
                                        <thead><tr><th></th><th>Fecha</th><th>Ref.</th><th>Concepto</th><th style={{ textAlign: 'right' }}>Monto</th></tr></thead>
                                        <tbody>
                                            {resumenConc.movsPendientes.map(m => (
                                                <tr key={m.id} style={{ background: selMovId === m.id ? '#fef3c7' : undefined }}>
                                                    <td><input type="radio" name="selMov" checked={selMovId === m.id} onChange={() => setSelMovId(m.id)} /></td>
                                                    <td>{new Date(m.fecha).toLocaleDateString('es-VE')}</td>
                                                    <td>{m.referencia || '—'}</td>
                                                    <td>{m.concepto}</td>
                                                    <td style={{ textAlign: 'right', color: m.tipo === 'INGRESO' ? '#16a34a' : '#dc2626', fontWeight: 'bold' }}>
                                                        {m.tipo === 'INGRESO' ? '+' : '-'}{fmt2(m.montoMonedaCuenta)}
                                                    </td>
                                                </tr>
                                            ))}
                                        </tbody>
                                    </table>
                                </div>

                                <div style={{ border: '1px solid #cbd5e1', borderRadius: '8px', padding: '10px' }}>
                                    <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', marginBottom: '8px', gap: '6px', flexWrap: 'wrap' }}>
                                        <strong>📄 Pendientes en Extracto ({resumenConc.extractoPendientes.length})</strong>
                                        <select value={ajusteCuentaId} onChange={(e) => setAjusteCuentaId(e.target.value)} style={{ padding: '4px', fontSize: '0.76rem', maxWidth: '210px' }}>
                                            <option value="">Cuenta p/ ajuste (Comisión/IGTF)</option>
                                            {cuentasMovimiento.map(c => <option key={c.id} value={c.id}>{c.codigoCuenta} {c.nombreCuenta}</option>)}
                                        </select>
                                    </div>
                                    <table style={{ fontSize: '0.82rem' }}>
                                        <thead><tr><th></th><th>Fecha</th><th>Ref.</th><th>Descripción</th><th style={{ textAlign: 'right' }}>Monto</th><th></th></tr></thead>
                                        <tbody>
                                            {resumenConc.extractoPendientes.map(e => (
                                                <tr key={e.id} style={{ background: selExtId === e.id ? '#fef3c7' : undefined }}>
                                                    <td><input type="radio" name="selExt" checked={selExtId === e.id} onChange={() => setSelExtId(e.id)} /></td>
                                                    <td>{new Date(e.fecha).toLocaleDateString('es-VE')}</td>
                                                    <td>{e.referencia || '—'}</td>
                                                    <td>{e.descripcion}</td>
                                                    <td style={{ textAlign: 'right', color: e.abono > 0 ? '#16a34a' : '#dc2626', fontWeight: 'bold' }}>
                                                        {e.abono > 0 ? `+${fmt2(e.abono)}` : `-${fmt2(e.cargo)}`}
                                                    </td>
                                                    <td>
                                                        <button onClick={() => contabilizarAjusteExtracto(e.id)} className="btn-secondary" style={{ padding: '2px 6px', fontSize: '0.72rem' }} title="Contabilizar y conciliar">
                                                            ⚡ Ajuste
                                                        </button>
                                                    </td>
                                                </tr>
                                            ))}
                                        </tbody>
                                    </table>
                                </div>
                            </div>
                        </>
                    )}
                </div>
            )}

            {showModalBanco && (
                <div className="modal-overlay">
                    <div className="modulo-container" style={{ width: '440px' }}>
                        <h3>🏦 Nueva Cuenta Bancaria</h3>
                        <form onSubmit={guardarBanco} style={{ display: 'grid', gap: '10px' }}>
                            <div><label>Banco *</label><input required value={formBanco.banco} onChange={e => setFormBanco({ ...formBanco, banco: e.target.value })} placeholder="Ej: Banesco / BofA Zelle" style={{ width: '100%' }} /></div>
                            <div><label>N° Cuenta *</label><input required value={formBanco.numeroCuenta} onChange={e => setFormBanco({ ...formBanco, numeroCuenta: e.target.value })} placeholder="0134-..." style={{ width: '100%' }} /></div>
                            <div style={{ display: 'grid', gridTemplateColumns: '1fr 1fr', gap: '8px' }}>
                                <div>
                                    <label>Tipo</label>
                                    <select value={formBanco.tipoCuenta} onChange={e => setFormBanco({ ...formBanco, tipoCuenta: e.target.value })} style={{ width: '100%', padding: '8px' }}>
                                        <option value="CORRIENTE">Corriente</option>
                                        <option value="PUNTO_VENTA">Punto de Venta (POS)</option>
                                        <option value="AHORRO">Ahorro</option>
                                        <option value="DIVISAS_CUSTODIA">Custodia Divisas</option>
                                        <option value="ZELLE">Zelle</option>
                                    </select>
                                </div>
                                <div>
                                    <label>Moneda</label>
                                    <select value={formBanco.moneda} onChange={e => setFormBanco({ ...formBanco, moneda: e.target.value })} style={{ width: '100%', padding: '8px' }}>
                                        <option value="VES">VES (Bs.)</option>
                                        <option value="USD">USD ($)</option>
                                    </select>
                                </div>
                            </div>
                            <div>
                                <label>Cuenta Contable Vinculada (1.1.1.*) *</label>
                                <select required value={formBanco.cuentaContableId} onChange={e => setFormBanco({ ...formBanco, cuentaContableId: e.target.value })} style={{ width: '100%', padding: '8px' }}>
                                    <option value="">— Seleccione cuenta 1.1.1.* —</option>
                                    {cuentas111.map(c => <option key={c.id} value={c.id}>{c.codigoCuenta} · {c.nombreCuenta}</option>)}
                                </select>
                            </div>
                            <div><label>Saldo Inicial (Conciliado)</label><input type="number" step="0.01" value={formBanco.saldoInicial} onChange={e => setFormBanco({ ...formBanco, saldoInicial: e.target.value })} style={{ width: '100%' }} /></div>
                            <div><label>Titular</label><input value={formBanco.titular} onChange={e => setFormBanco({ ...formBanco, titular: e.target.value })} style={{ width: '100%' }} /></div>
                            <div style={{ display: 'flex', gap: '10px' }}>
                                <button type="submit" className="btn-primary" style={{ flex: 1 }}>Guardar</button>
                                <button type="button" onClick={() => setShowModalBanco(false)} className="btn-secondary" style={{ flex: 1 }}>Cancelar</button>
                            </div>
                        </form>
                    </div>
                </div>
            )}

            {showModalMov && (
                <div className="modal-overlay">
                    <div className="modulo-container" style={{ width: '440px' }}>
                        <h3>📒 Registrar Movimiento Bancario</h3>
                        <form onSubmit={guardarMovimiento} style={{ display: 'grid', gap: '10px' }}>
                            <div>
                                <label>Cuenta Bancaria *</label>
                                <select required value={formMov.cuentaBancariaId} onChange={e => setFormMov({ ...formMov, cuentaBancariaId: e.target.value })} style={{ width: '100%', padding: '8px' }}>
                                    <option value="">— Seleccione —</option>
                                    {cuentasBancarias.map(b => <option key={b.id} value={b.id}>{b.banco} · {b.numeroCuenta} ({b.moneda})</option>)}
                                </select>
                            </div>
                            <div style={{ display: 'grid', gridTemplateColumns: '1fr 1fr', gap: '8px' }}>
                                <div>
                                    <label>Tipo</label>
                                    <select value={formMov.tipo} onChange={e => setFormMov({ ...formMov, tipo: e.target.value })} style={{ width: '100%', padding: '8px' }}>
                                        <option value="EGRESO">Egreso (Débito)</option>
                                        <option value="INGRESO">Ingreso (Crédito)</option>
                                    </select>
                                </div>
                                <div>
                                    <label>Categoría</label>
                                    <select value={formMov.tipoMovimiento} onChange={e => setFormMov({ ...formMov, tipoMovimiento: e.target.value })} style={{ width: '100%', padding: '8px' }}>
                                        <option value="COMISION_BANCARIA">Comisión Bancaria</option>
                                        <option value="IGTF">IGTF</option>
                                        <option value="DEPOSITO">Depósito</option>
                                        <option value="NOTA_DEBITO">Nota Débito</option>
                                        <option value="NOTA_CREDITO">Nota Crédito</option>
                                        <option value="MANUAL">Manual</option>
                                    </select>
                                </div>
                            </div>
                            <div style={{ display: 'grid', gridTemplateColumns: '1fr 1fr', gap: '8px' }}>
                                <div><label>Monto *</label><input required type="number" step="0.01" min="0.01" value={formMov.montoMonedaCuenta} onChange={e => setFormMov({ ...formMov, montoMonedaCuenta: e.target.value })} style={{ width: '100%' }} /></div>
                                <div><label>Referencia</label><input value={formMov.referencia} onChange={e => setFormMov({ ...formMov, referencia: e.target.value })} style={{ width: '100%' }} /></div>
                            </div>
                            <div>
                                <label>Contrapartida Contable (opcional para generar asiento)</label>
                                <select value={formMov.cuentaContableContrapartidaId} onChange={e => setFormMov({ ...formMov, cuentaContableContrapartidaId: e.target.value })} style={{ width: '100%', padding: '8px' }}>
                                    <option value="">— Solo auxiliar bancario (sin asiento) —</option>
                                    {cuentasMovimiento.map(c => <option key={c.id} value={c.id}>{c.codigoCuenta} · {c.nombreCuenta}</option>)}
                                </select>
                            </div>
                            <div><label>Concepto *</label><input required value={formMov.concepto} onChange={e => setFormMov({ ...formMov, concepto: e.target.value })} style={{ width: '100%' }} /></div>
                            <div style={{ display: 'flex', gap: '10px' }}>
                                <button type="submit" className="btn-primary" style={{ flex: 1 }}>Guardar</button>
                                <button type="button" onClick={() => setShowModalMov(false)} className="btn-secondary" style={{ flex: 1 }}>Cancelar</button>
                            </div>
                        </form>
                    </div>
                </div>
            )}

            {showModalTransf && (
                <div className="modal-overlay">
                    <div className="modulo-container" style={{ width: '440px' }}>
                        <h3>🔁 Transferencia entre Cuentas</h3>
                        <form onSubmit={guardarTransferencia} style={{ display: 'grid', gap: '10px' }}>
                            <div>
                                <label>Cuenta Origen *</label>
                                <select required value={formTransf.cuentaOrigenId} onChange={e => setFormTransf({ ...formTransf, cuentaOrigenId: e.target.value })} style={{ width: '100%', padding: '8px' }}>
                                    <option value="">— Seleccione origen —</option>
                                    {cuentasBancarias.map(b => <option key={b.id} value={b.id}>{b.banco} ({b.moneda}) · Saldo: {fmt2(b.saldoLibros)}</option>)}
                                </select>
                            </div>
                            <div>
                                <label>Cuenta Destino *</label>
                                <select required value={formTransf.cuentaDestinoId} onChange={e => setFormTransf({ ...formTransf, cuentaDestinoId: e.target.value })} style={{ width: '100%', padding: '8px' }}>
                                    <option value="">— Seleccione destino —</option>
                                    {cuentasBancarias.map(b => <option key={b.id} value={b.id}>{b.banco} ({b.moneda})</option>)}
                                </select>
                            </div>
                            <div style={{ display: 'grid', gridTemplateColumns: '1fr 1fr', gap: '8px' }}>
                                <div><label>Monto Origen *</label><input required type="number" step="0.01" min="0.01" value={formTransf.montoOrigen} onChange={e => setFormTransf({ ...formTransf, montoOrigen: e.target.value })} style={{ width: '100%' }} /></div>
                                <div><label>Tasa BCV (si dif. moneda)</label><input type="number" step="0.01" value={formTransf.tasaDeCambio} onChange={e => setFormTransf({ ...formTransf, tasaDeCambio: e.target.value })} style={{ width: '100%' }} /></div>
                            </div>
                            <div><label>Referencia</label><input value={formTransf.referencia} onChange={e => setFormTransf({ ...formTransf, referencia: e.target.value })} style={{ width: '100%' }} /></div>
                            <div><label>Concepto</label><input value={formTransf.concepto} onChange={e => setFormTransf({ ...formTransf, concepto: e.target.value })} placeholder="Ej: Fondeo de caja / traslado" style={{ width: '100%' }} /></div>
                            <div style={{ display: 'flex', gap: '10px' }}>
                                <button type="submit" className="btn-primary" style={{ flex: 1 }}>Transferir</button>
                                <button type="button" onClick={() => setShowModalTransf(false)} className="btn-secondary" style={{ flex: 1 }}>Cancelar</button>
                            </div>
                        </form>
                    </div>
                </div>
            )}
        </div>
    );
}
