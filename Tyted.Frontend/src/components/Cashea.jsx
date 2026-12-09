import React, { useState, useEffect, useContext } from 'react';
import { ConfigContext } from '../Context/ConfigContext';

const num = (v) => { const n = Number(v); return Number.isFinite(n) ? n : 0; };
const fmt2 = (v) => num(v).toFixed(2);
const fmtBs = (v) => num(v).toLocaleString('es-VE', { minimumFractionDigits: 2, maximumFractionDigits: 2 });

export default function Cashea() {
    const { API_URL, tasa, empresaActiva } = useContext(ConfigContext);
    const empresaId = Number(empresaActiva?.id ?? 1);

    const [tab, setTab] = useState('lotes'); // 'lotes' | 'ordenes' | 'planes' | 'rentabilidad'
    const [config, setConfig] = useState(null);
    const [planes, setPlanes] = useState([]);
    const [ordenes, setOrdenes] = useState([]);
    const [lotes, setLotes] = useState([]);
    const [bancos, setBancos] = useState([]);
    const [rentabilidad, setRentabilidad] = useState(null);
    const [loading, setLoading] = useState(true);

    // Liquidación semanal / Importador
    const [selOrdenIds, setSelOrdenIds] = useState([]);
    const [csvReporte, setCsvReporte] = useState('');
    const [preview, setPreview] = useState(null);
    const [formLote, setFormLote] = useState({
        numeroLote: '',
        fechaLiquidacion: new Date().toISOString().split('T')[0],
        tasaLiquidacionBCV: String(num(tasa) || ''),
        cuentaBancariaId: '',
        referenciaBancaria: '',
        numeroFacturaCashea: '',
        numeroControlCashea: 'SNAT/2024/000102',
        soporteCasaBolsa: '',
        compensacionDescontoRetenciones: false,
        registrarDiferencialTerceros: false
    });

    // Revaluación VEN-NIF cierre de mes
    const [fechaCierreMes, setFechaCierreMes] = useState(new Date().toISOString().split('T')[0]);
    const [tasaCierreMes, setTasaCierreMes] = useState(String(num(tasa) || ''));

    // Nuevo plan Cashea
    const [nuevoPlan, setNuevoPlan] = useState({
        nombre: '', porcentajeInicial: 40, porcentajeFinanciado: 60,
        porcentajeComisionTec: 4, aplicaIvaComision: true, porcentajeDescuentoFactoring: 4,
        porcentajeAsumeClinica: 100, porcentajeAsumeMedico: 0, modoProrrateo: 'FIJO'
    });

    const getAuthHeaders = (json = true) => {
        const h = { 'Authorization': `Bearer ${localStorage.getItem('token')}` };
        if (json) h['Content-Type'] = 'application/json';
        return h;
    };

    const cargarTodo = async () => {
        if (empresaId <= 0) return;
        try {
            setLoading(true);
            const [resCfg, resPl, resOrd, resLot, resBan, resRep] = await Promise.all([
                fetch(`${API_URL}/Cashea/config?empresaId=${empresaId}`, { headers: getAuthHeaders(false) }),
                fetch(`${API_URL}/Cashea/planes?empresaId=${empresaId}`, { headers: getAuthHeaders(false) }),
                fetch(`${API_URL}/Cashea/ordenes?empresaId=${empresaId}`, { headers: getAuthHeaders(false) }),
                fetch(`${API_URL}/Cashea/lotes?empresaId=${empresaId}`, { headers: getAuthHeaders(false) }),
                fetch(`${API_URL}/Bancos/cuentas?empresaId=${empresaId}`, { headers: getAuthHeaders(false) }).catch(() => null),
                fetch(`${API_URL}/Cashea/reportes/rentabilidad?empresaId=${empresaId}`, { headers: getAuthHeaders(false) })
            ]);
            if (resCfg.ok) setConfig(await resCfg.json());
            if (resPl.ok) {
                const d = await resPl.json();
                setPlanes(Array.isArray(d) ? d : (d?.$values || []));
            }
            if (resOrd.ok) {
                const d = await resOrd.json();
                setOrdenes(Array.isArray(d) ? d : (d?.$values || []));
            }
            if (resLot.ok) {
                const d = await resLot.json();
                setLotes(Array.isArray(d) ? d : (d?.$values || []));
            }
            if (resBan?.ok) {
                const d = await resBan.json();
                const lista = Array.isArray(d) ? d : (d?.$values || []);
                setBancos(lista.filter(b => b.activa !== false));
            }
            if (resRep.ok) setRentabilidad(await resRep.json());
        } catch (e) {
            console.error('Error cargando módulo Cashea:', e);
        } finally {
            setLoading(false);
        }
    };

    useEffect(() => {
        cargarTodo();
        setSelOrdenIds([]);
        setPreview(null);
        // eslint-disable-next-line react-hooks/exhaustive-deps
    }, [empresaId]);

    const ordenesPendientes = ordenes.filter(o => o.estado === 'PENDIENTE_LIQUIDAR');

    const toggleOrden = (id) => {
        setSelOrdenIds(prev => prev.includes(id) ? prev.filter(x => x !== id) : [...prev, id]);
    };

    const previsualizarSeleccion = async () => {
        const t1 = num(formLote.tasaLiquidacionBCV) || num(tasa);
        if (!(t1 > 0)) { alert('Indique la tasa BCV de liquidación (T1).'); return; }

        let lineas = [];
        if (csvReporte.trim()) {
            const filas = csvReporte.split(/\r?\n/).map(l => l.trim()).filter(Boolean);
            for (const f of filas) {
                const cols = f.split(/[;,\t]/).map(c => c.trim());
                if (cols.length < 2 || cols[0].toLowerCase().includes('orden')) continue;
                lineas.push({
                    numeroOrdenCashea: cols[0] || null,
                    numeroFactura: cols[1] || null,
                    tipoLinea: cols[2] || 'ORDEN',
                    montoFinanciadoUSD: cols[3] ? num(cols[3]) : null,
                    montoComisionTecUSD: cols[4] ? num(cols[4]) : null,
                    montoIvaComisionUSD: cols[5] ? num(cols[5]) : null,
                    montoDescuentoFactoringUSD: cols[6] ? num(cols[6]) : null,
                    montoNetoUSD: cols[7] ? num(cols[7]) : null
                });
            }
        } else {
            lineas = ordenesPendientes
                .filter(o => selOrdenIds.includes(o.id))
                .map(o => ({ numeroOrdenCashea: o.numeroOrdenCashea, numeroFactura: o.numeroFactura, tipoLinea: 'ORDEN' }));
        }
        if (lineas.length === 0) { alert('Seleccione órdenes pendientes o pegue el reporte CSV semanal.'); return; }

        const res = await fetch(`${API_URL}/Cashea/lotes/importar`, {
            method: 'POST',
            headers: getAuthHeaders(true),
            body: JSON.stringify({ empresaId, tasaLiquidacionBCV: t1, lineas })
        });
        const d = await res.json().catch(() => null);
        if (res.ok) {
            setPreview(d);
            const matchedIds = (d?.filas || []).filter(f => f.encontrada && f.ordenCasheaId).map(f => f.ordenCasheaId);
            if (matchedIds.length > 0) setSelOrdenIds(matchedIds);
        } else {
            alert('❌ ' + (d?.message || 'Error previsualizando lote'));
        }
    };

    const liquidarLote = async (e) => {
        e.preventDefault();
        if (selOrdenIds.length === 0) { alert('Seleccione al menos una orden Cashea.'); return; }
        if (!formLote.cuentaBancariaId) { alert('Seleccione la cuenta bancaria receptora del depósito neto.'); return; }
        if (!formLote.soporteCasaBolsa.trim()) {
            if (!window.confirm('⚠️ No indicó soporte documental de la Casa de Bolsa para el descuento Factoring. ¿Desea continuar?')) return;
        }
        const t1 = num(formLote.tasaLiquidacionBCV) || num(tasa);
        const res = await fetch(`${API_URL}/Cashea/lotes/liquidar`, {
            method: 'POST',
            headers: getAuthHeaders(true),
            body: JSON.stringify({
                empresaId,
                numeroLote: formLote.numeroLote.trim() || null,
                fechaLiquidacion: new Date(formLote.fechaLiquidacion + 'T12:00:00').toISOString(),
                tasaLiquidacionBCV: t1,
                cuentaBancariaId: Number(formLote.cuentaBancariaId),
                referenciaBancaria: formLote.referenciaBancaria.trim() || null,
                numeroFacturaCashea: formLote.numeroFacturaCashea.trim() || null,
                numeroControlCashea: formLote.numeroControlCashea.trim() || null,
                soporteCasaBolsa: formLote.soporteCasaBolsa.trim() || null,
                compensacionDescontoRetenciones: formLote.compensacionDescontoRetenciones,
                registrarDiferencialTerceros: formLote.registrarDiferencialTerceros,
                ordenIds: selOrdenIds
            })
        });
        const d = await res.json().catch(() => null);
        if (res.ok) {
            alert(`✅ Lote ${d.numeroLote} liquidado y contabilizado (Asiento #${d.asientoCompuestoId}).`);
            setSelOrdenIds([]);
            setPreview(null);
            setCsvReporte('');
            cargarTodo();
        } else {
            alert('❌ ' + (d?.message || 'Error liquidando lote Cashea'));
        }
    };

    const ejecutarRevaluacionCierre = async () => {
        const tc = num(tasaCierreMes);
        if (!(tc > 0)) { alert('Indique una tasa BCV de cierre válida.'); return; }
        const res = await fetch(`${API_URL}/Cashea/revaluar-cierre-mes`, {
            method: 'POST',
            headers: getAuthHeaders(true),
            body: JSON.stringify({ empresaId, fechaCierre: new Date(fechaCierreMes + 'T12:00:00').toISOString(), tasaCierreBCV: tc })
        });
        const d = await res.json().catch(() => null);
        if (res.ok) {
            alert(`✅ Revaluación VEN-NIF completada: ${d.revaluadas} órdenes, diferencial neto ${fmtBs(d.diferencialNetoBs)} Bs.`);
            cargarTodo();
        } else {
            alert('❌ ' + (d?.message || 'Error en revaluación VEN-NIF'));
        }
    };

    const guardarConfiguracion = async (e) => {
        e.preventDefault();
        const res = await fetch(`${API_URL}/Cashea/config`, {
            method: 'PUT',
            headers: getAuthHeaders(true),
            body: JSON.stringify({ ...config, empresaId })
        });
        if (res.ok) { alert('✅ Configuración Cashea actualizada.'); cargarTodo(); }
        else alert('❌ Error guardando configuración.');
    };

    const crearPlan = async (e) => {
        e.preventDefault();
        const res = await fetch(`${API_URL}/Cashea/planes`, {
            method: 'POST',
            headers: getAuthHeaders(true),
            body: JSON.stringify({
                ...nuevoPlan,
                empresaId,
                porcentajeInicial: num(nuevoPlan.porcentajeInicial),
                porcentajeFinanciado: num(nuevoPlan.porcentajeFinanciado),
                porcentajeComisionTec: num(nuevoPlan.porcentajeComisionTec),
                porcentajeDescuentoFactoring: num(nuevoPlan.porcentajeDescuentoFactoring),
                porcentajeAsumeClinica: num(nuevoPlan.porcentajeAsumeClinica),
                porcentajeAsumeMedico: num(nuevoPlan.porcentajeAsumeMedico)
            })
        });
        const d = await res.json().catch(() => null);
        if (res.ok) {
            alert('✅ Plan Cashea creado.');
            setNuevoPlan({ ...nuevoPlan, nombre: '' });
            cargarTodo();
        } else {
            alert('❌ ' + (d?.message || 'Error creando plan'));
        }
    };

    return (
        <div className="modulo-container">
            <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', flexWrap: 'wrap', gap: '10px', marginBottom: '16px' }}>
                <div>
                    <h2 style={{ margin: 0 }}>🟣 Cashea — Cesión de Cartera, Factoring y Diferencial BCV</h2>
                    <small style={{ color: '#64748b' }}>
                        {empresaActiva?.razonSocial || ''} · Subrogación Tramo B, Compensación Semanal, Retenciones y Revaluación VEN-NIF
                    </small>
                </div>
                <div style={{ display: 'flex', gap: '6px', flexWrap: 'wrap' }}>
                    <button onClick={() => setTab('lotes')} className={tab === 'lotes' ? 'btn-primary' : 'btn-secondary'}>📦 Liquidación Semanal ({ordenesPendientes.length})</button>
                    <button onClick={() => setTab('ordenes')} className={tab === 'ordenes' ? 'btn-primary' : 'btn-secondary'}>🗓️ Órdenes y Cierre Mes</button>
                    <button onClick={() => setTab('planes')} className={tab === 'planes' ? 'btn-primary' : 'btn-secondary'}>⚙️ Planes y Maestros</button>
                    <button onClick={() => setTab('rentabilidad')} className={tab === 'rentabilidad' ? 'btn-primary' : 'btn-secondary'}>📊 Rentabilidad</button>
                </div>
            </div>

            {loading ? <p>Cargando módulo Cashea...</p> : (
                <>
                    {tab === 'lotes' && (
                        <div style={{ display: 'grid', gap: '16px' }}>
                            <div style={{ background: '#f8fafc', border: '1px solid #cbd5e1', borderRadius: '8px', padding: '12px' }}>
                                <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', marginBottom: '8px', flexWrap: 'wrap', gap: '8px' }}>
                                    <strong>1. Órdenes Cashea Pendientes por Liquidar ({ordenesPendientes.length}) o Importar CSV Semanal</strong>
                                    <button onClick={previsualizarSeleccion} className="btn-secondary">⚡ Previsualizar Cuadre y Diferenciales</button>
                                </div>
                                <textarea
                                    value={csvReporte}
                                    onChange={(e) => setCsvReporte(e.target.value)}
                                    placeholder="Opcional CSV semanal: NumeroOrden,NumeroFactura,Tipo(ORDEN/CANCELACION),FinanciadoUSD,ComisionUSD,IVAUSD,FactoringUSD,NetoUSD"
                                    style={{ width: '100%', minHeight: '55px', padding: '8px', borderRadius: '6px', border: '1px solid #cbd5e1', fontFamily: 'monospace', fontSize: '0.8rem', marginBottom: '10px', boxSizing: 'border-box' }}
                                />
                                <table>
                                    <thead>
                                        <tr>
                                            <th></th>
                                            <th>Orden Cashea</th>
                                            <th>Factura</th>
                                            <th>Emisión</th>
                                            <th style={{ textAlign: 'right' }}>T0 BCV</th>
                                            <th style={{ textAlign: 'right' }}>Total Fact.</th>
                                            <th style={{ textAlign: 'right' }}>Inicial (40%)</th>
                                            <th style={{ textAlign: 'right' }}>Financiado (60%)</th>
                                        </tr>
                                    </thead>
                                    <tbody>
                                        {ordenesPendientes.length === 0 ? (
                                            <tr><td colSpan="8" style={{ textAlign: 'center', padding: '14px', color: '#64748b' }}>No hay órdenes Cashea pendientes de liquidación.</td></tr>
                                        ) : ordenesPendientes.map(o => (
                                            <tr key={o.id}>
                                                <td><input type="checkbox" checked={selOrdenIds.includes(o.id)} onChange={() => toggleOrden(o.id)} /></td>
                                                <td><code>{o.numeroOrdenCashea}</code></td>
                                                <td>{o.numeroFactura || `#${o.ventaId}`}</td>
                                                <td>{new Date(o.fechaEmision).toLocaleDateString('es-VE')}</td>
                                                <td style={{ textAlign: 'right' }}>{num(o.tasaEmisionBCV).toFixed(4)}</td>
                                                <td style={{ textAlign: 'right' }}>${fmt2(o.montoFacturaUSD)}</td>
                                                <td style={{ textAlign: 'right' }}>${fmt2(o.montoInicialUSD)}</td>
                                                <td style={{ textAlign: 'right', fontWeight: 'bold', color: '#6d28d9' }}>${fmt2(o.montoPendienteUSD)}</td>
                                            </tr>
                                        ))}
                                    </tbody>
                                </table>
                            </div>

                            {preview?.resumen && (
                                <div style={{ background: '#f5f3ff', border: '1px solid #a78bfa', borderRadius: '8px', padding: '12px', display: 'grid', gridTemplateColumns: 'repeat(auto-fit, minmax(150px, 1fr))', gap: '8px' }}>
                                    <div><small>Financiado Bruto</small><div style={{ fontWeight: 'bold' }}>${fmt2(preview.resumen.brutoFinanciadoUSD)}</div></div>
                                    <div><small>Comisión + IVA</small><div style={{ fontWeight: 'bold' }}>${fmt2(num(preview.resumen.comisionTecUSD) + num(preview.resumen.ivaComisionUSD))}</div></div>
                                    <div><small>Factoring</small><div style={{ fontWeight: 'bold' }}>${fmt2(preview.resumen.descuentoFactoringUSD)}</div></div>
                                    <div><small>Neto Banco</small><div style={{ fontWeight: 'bold', color: '#0f766e' }}>${fmt2(preview.resumen.netoBancarioUSD)} ({fmtBs(preview.resumen.netoBancarioBs)} Bs)</div></div>
                                    <div><small>Dif. CxC Cashea</small><div style={{ fontWeight: 'bold', color: '#16a34a' }}>{fmtBs(preview.resumen.diferencialCxcBs)} Bs</div></div>
                                    <div><small>Reintegro Ret.</small><div style={{ fontWeight: 'bold', color: '#d97706' }}>{fmtBs(preview.resumen.reintegroRetencionesBs)} Bs</div></div>
                                </div>
                            )}

                            <form onSubmit={liquidarLote} style={{ background: '#fff', border: '1px solid #cbd5e1', borderRadius: '8px', padding: '14px', display: 'grid', gap: '10px' }}>
                                <strong>2. Compensación Multidocumento y Abono Bancario</strong>
                                <div style={{ display: 'grid', gridTemplateColumns: 'repeat(auto-fit, minmax(170px, 1fr))', gap: '8px' }}>
                                    <div><label>N° Lote Semanal</label><input value={formLote.numeroLote} onChange={e => setFormLote({ ...formLote, numeroLote: e.target.value })} placeholder="Auto si vacío" style={{ width: '100%' }} /></div>
                                    <div><label>Fecha Liquidación *</label><input type="date" required value={formLote.fechaLiquidacion} onChange={e => setFormLote({ ...formLote, fechaLiquidacion: e.target.value })} style={{ width: '100%' }} /></div>
                                    <div><label>Tasa BCV Liq. (T1 · 4 dec.) *</label><input type="number" step="0.0001" required value={formLote.tasaLiquidacionBCV} onChange={e => setFormLote({ ...formLote, tasaLiquidacionBCV: e.target.value })} style={{ width: '100%' }} /></div>
                                    <div>
                                        <label>Banco Receptor *</label>
                                        <select required value={formLote.cuentaBancariaId} onChange={e => setFormLote({ ...formLote, cuentaBancariaId: e.target.value })} style={{ width: '100%', padding: '8px' }}>
                                            <option value="">— Seleccione banco —</option>
                                            {bancos.map(b => <option key={b.id} value={b.id}>{b.banco} · {b.numeroCuenta} ({b.moneda})</option>)}
                                        </select>
                                    </div>
                                    <div><label>Ref. Depósito Bancario</label><input value={formLote.referenciaBancaria} onChange={e => setFormLote({ ...formLote, referenciaBancaria: e.target.value })} style={{ width: '100%' }} /></div>
                                    <div><label>N° Factura Digital Cashea</label><input value={formLote.numeroFacturaCashea} onChange={e => setFormLote({ ...formLote, numeroFacturaCashea: e.target.value })} placeholder="FAC-CASHEA-001" style={{ width: '100%' }} /></div>
                                    <div><label>N° Control Digital Cashea</label><input value={formLote.numeroControlCashea} onChange={e => setFormLote({ ...formLote, numeroControlCashea: e.target.value })} style={{ width: '100%' }} /></div>
                                    <div><label>Soporte Casa de Bolsa</label><input value={formLote.soporteCasaBolsa} onChange={e => setFormLote({ ...formLote, soporteCasaBolsa: e.target.value })} placeholder="Certificado Bursátil #" style={{ width: '100%' }} /></div>
                                </div>
                                <div style={{ display: 'flex', gap: '16px', flexWrap: 'wrap', fontSize: '0.84rem' }}>
                                    <label style={{ display: 'flex', alignItems: 'center', gap: '6px' }}>
                                        <input type="checkbox" checked={formLote.compensacionDescontoRetenciones} onChange={e => setFormLote({ ...formLote, compensacionDescontoRetenciones: e.target.checked })} />
                                        Cashea ya descontó las retenciones (desmarcar para crear CxC Reintegro)
                                    </label>
                                    <label style={{ display: 'flex', alignItems: 'center', gap: '6px' }}>
                                        <input type="checkbox" checked={formLote.registrarDiferencialTerceros} onChange={e => setFormLote({ ...formLote, registrarDiferencialTerceros: e.target.checked })} />
                                        Contabilizar diferencial cambiario en pasivo a médicos (T1 vs T0)
                                    </label>
                                </div>
                                <button type="submit" className="btn-primary" style={{ justifySelf: 'start' }}>✅ Liquidar Lote y Generar Asiento Compuesto</button>
                            </form>

                            {lotes.length > 0 && (
                                <table>
                                    <thead>
                                        <tr>
                                            <th>Lote</th>
                                            <th>Fecha</th>
                                            <th>Fact. Cashea</th>
                                            <th style={{ textAlign: 'right' }}>T1</th>
                                            <th style={{ textAlign: 'right' }}>Financiado</th>
                                            <th style={{ textAlign: 'right' }}>Neto Banco</th>
                                            <th style={{ textAlign: 'right' }}>Dif. CxC (Bs)</th>
                                            <th style={{ textAlign: 'right' }}>Reintegro (Bs)</th>
                                        </tr>
                                    </thead>
                                    <tbody>
                                        {lotes.map(l => (
                                            <tr key={l.id}>
                                                <td><code>{l.numeroLote}</code></td>
                                                <td>{new Date(l.fechaLiquidacion).toLocaleDateString('es-VE')}</td>
                                                <td>{l.numeroFacturaCashea} ({l.numeroControlCashea})</td>
                                                <td style={{ textAlign: 'right' }}>{num(l.tasaLiquidacionBCV).toFixed(4)}</td>
                                                <td style={{ textAlign: 'right' }}>${fmt2(l.montoBrutoFinanciadoUSD)}</td>
                                                <td style={{ textAlign: 'right', fontWeight: 'bold', color: '#0f766e' }}>${fmt2(l.montoNetoBancarioUSD)} ({fmtBs(l.montoNetoBancarioBs)} Bs)</td>
                                                <td style={{ textAlign: 'right', color: '#16a34a' }}>{fmtBs(l.diferencialCxcBs)}</td>
                                                <td style={{ textAlign: 'right' }}>{fmtBs(l.montoReintegroRetencionesBs)}</td>
                                            </tr>
                                        ))}
                                    </tbody>
                                </table>
                            )}
                        </div>
                    )}

                    {tab === 'ordenes' && (
                        <div style={{ display: 'grid', gap: '16px' }}>
                            <div style={{ background: '#eff6ff', border: '1px solid #93c5fd', borderRadius: '8px', padding: '12px', display: 'flex', gap: '10px', alignItems: 'end', flexWrap: 'wrap' }}>
                                <div><label>Fecha Cierre Mes (VEN-NIF)</label><input type="date" value={fechaCierreMes} onChange={e => setFechaCierreMes(e.target.value)} /></div>
                                <div><label>Tasa BCV Cierre Mes (4 dec.)</label><input type="number" step="0.0001" value={tasaCierreMes} onChange={e => setTasaCierreMes(e.target.value)} /></div>
                                <button onClick={ejecutarRevaluacionCierre} className="btn-primary">⚖️ Revaluar Órdenes en Tránsito</button>
                            </div>
                            <table>
                                <thead>
                                    <tr>
                                        <th>Orden</th>
                                        <th>Factura</th>
                                        <th>Emisión</th>
                                        <th>T0</th>
                                        <th style={{ textAlign: 'right' }}>Total $</th>
                                        <th style={{ textAlign: 'right' }}>Inicial $</th>
                                        <th style={{ textAlign: 'right' }}>Financiado $</th>
                                        <th style={{ textAlign: 'right' }}>Propios / 3ros</th>
                                        <th>Prorrateo (Clín/Méd)</th>
                                        <th>Estado</th>
                                    </tr>
                                </thead>
                                <tbody>
                                    {ordenes.map(o => (
                                        <tr key={o.id}>
                                            <td><code>{o.numeroOrdenCashea}</code></td>
                                            <td>{o.numeroFactura || `#${o.ventaId}`}</td>
                                            <td>{new Date(o.fechaEmision).toLocaleDateString('es-VE')}</td>
                                            <td>{num(o.tasaEmisionBCV).toFixed(4)}</td>
                                            <td style={{ textAlign: 'right' }}>${fmt2(o.montoFacturaUSD)}</td>
                                            <td style={{ textAlign: 'right' }}>${fmt2(o.montoInicialUSD)}</td>
                                            <td style={{ textAlign: 'right' }}>${fmt2(o.montoFinanciadoUSD)}</td>
                                            <td style={{ textAlign: 'right' }}>${fmt2(o.montoPropiosUSD)} / ${fmt2(o.montoTercerosUSD)}</td>
                                            <td>{num(o.porcentajeAsumeClinica)}% / {num(o.porcentajeAsumeMedico)}%</td>
                                            <td><strong>{o.estado}</strong></td>
                                        </tr>
                                    ))}
                                </tbody>
                            </table>
                        </div>
                    )}

                    {tab === 'planes' && (
                        <div style={{ display: 'grid', gap: '16px' }}>
                            {config && (
                                <form onSubmit={guardarConfiguracion} style={{ background: '#f8fafc', border: '1px solid #cbd5e1', borderRadius: '8px', padding: '14px', display: 'grid', gap: '10px' }}>
                                    <strong>Maestro Grupo Cashea VE ({config.rifCashea}) & Casa de Bolsa / Cuentas VEN-NIF</strong>
                                    <div style={{ display: 'grid', gridTemplateColumns: 'repeat(auto-fit, minmax(170px, 1fr))', gap: '8px' }}>
                                        <div><label>Casa de Bolsa</label><input value={config.casaBolsaNombre || ''} onChange={e => setConfig({ ...config, casaBolsaNombre: e.target.value })} style={{ width: '100%' }} /></div>
                                        <div><label>RIF Casa Bolsa</label><input value={config.casaBolsaRif || ''} onChange={e => setConfig({ ...config, casaBolsaRif: e.target.value })} style={{ width: '100%' }} /></div>
                                        <div><label>Cta CxC Cashea</label><input value={config.cuentaCxcCasheaCodigo} onChange={e => setConfig({ ...config, cuentaCxcCasheaCodigo: e.target.value })} style={{ width: '100%' }} /></div>
                                        <div><label>Cta CxC Reintegro</label><input value={config.cuentaCxcReintegroCodigo} onChange={e => setConfig({ ...config, cuentaCxcReintegroCodigo: e.target.value })} style={{ width: '100%' }} /></div>
                                        <div><label>Cta Gasto Comisión</label><input value={config.cuentaGastoComisionCodigo} onChange={e => setConfig({ ...config, cuentaGastoComisionCodigo: e.target.value })} style={{ width: '100%' }} /></div>
                                        <div><label>Cta Gasto Factoring</label><input value={config.cuentaGastoFactoringCodigo} onChange={e => setConfig({ ...config, cuentaGastoFactoringCodigo: e.target.value })} style={{ width: '100%' }} /></div>
                                        <div><label>% Ret. ISLR</label><input type="number" step="0.01" value={config.porcentajeIslrComision} onChange={e => setConfig({ ...config, porcentajeIslrComision: num(e.target.value) })} style={{ width: '100%' }} /></div>
                                        <div style={{ display: 'flex', alignItems: 'center', gap: '6px' }}>
                                            <input type="checkbox" checked={config.aplicaRetencionIva} onChange={e => setConfig({ ...config, aplicaRetencionIva: e.target.checked })} />
                                            <label>Ret. IVA 75% (SPE)</label>
                                        </div>
                                    </div>
                                    <button type="submit" className="btn-primary" style={{ justifySelf: 'start' }}>💾 Guardar Configuración</button>
                                </form>
                            )}

                            <form onSubmit={crearPlan} style={{ background: '#fff', border: '1px solid #cbd5e1', borderRadius: '8px', padding: '14px', display: 'grid', gap: '10px' }}>
                                <strong>➕ Nuevo Plan Cashea (Porcentajes de Prorrateo Configurables — Actual: 100% Clínica / 0% Médico)</strong>
                                <div style={{ display: 'grid', gridTemplateColumns: 'repeat(auto-fit, minmax(140px, 1fr))', gap: '8px' }}>
                                    <div><label>Nombre *</label><input required value={nuevoPlan.nombre} onChange={e => setNuevoPlan({ ...nuevoPlan, nombre: e.target.value })} placeholder="Ej: Nivel 1 50/50" style={{ width: '100%' }} /></div>
                                    <div><label>% Inicial</label><input type="number" step="0.01" value={nuevoPlan.porcentajeInicial} onChange={e => setNuevoPlan({ ...nuevoPlan, porcentajeInicial: e.target.value, porcentajeFinanciado: 100 - num(e.target.value) })} style={{ width: '100%' }} /></div>
                                    <div><label>% Financiado</label><input type="number" step="0.01" value={nuevoPlan.porcentajeFinanciado} onChange={e => setNuevoPlan({ ...nuevoPlan, porcentajeFinanciado: e.target.value })} style={{ width: '100%' }} /></div>
                                    <div><label>% Comisión Tec.</label><input type="number" step="0.01" value={nuevoPlan.porcentajeComisionTec} onChange={e => setNuevoPlan({ ...nuevoPlan, porcentajeComisionTec: e.target.value })} style={{ width: '100%' }} /></div>
                                    <div><label>% Factoring</label><input type="number" step="0.01" value={nuevoPlan.porcentajeDescuentoFactoring} onChange={e => setNuevoPlan({ ...nuevoPlan, porcentajeDescuentoFactoring: e.target.value })} style={{ width: '100%' }} /></div>
                                    <div><label>% Asume Clínica</label><input type="number" step="0.01" value={nuevoPlan.porcentajeAsumeClinica} onChange={e => setNuevoPlan({ ...nuevoPlan, porcentajeAsumeClinica: e.target.value, porcentajeAsumeMedico: 100 - num(e.target.value) })} style={{ width: '100%' }} /></div>
                                    <div><label>% Asume Médico</label><input type="number" step="0.01" value={nuevoPlan.porcentajeAsumeMedico} onChange={e => setNuevoPlan({ ...nuevoPlan, porcentajeAsumeMedico: e.target.value, porcentajeAsumeClinica: 100 - num(e.target.value) })} style={{ width: '100%' }} /></div>
                                </div>
                                <button type="submit" className="btn-primary" style={{ justifySelf: 'start' }}>+ Crear Plan Cashea</button>
                            </form>

                            <table>
                                <thead>
                                    <tr><th>Plan</th><th>Inicial / Financiado</th><th>Comisión Tec.</th><th>Factoring</th><th>Prorrateo (Clínica / Médico)</th><th>Estado</th></tr>
                                </thead>
                                <tbody>
                                    {planes.map(p => (
                                        <tr key={p.id}>
                                            <td><strong>{p.nombre}</strong></td>
                                            <td>{num(p.porcentajeInicial)}% / {num(p.porcentajeFinanciado)}%</td>
                                            <td>{num(p.porcentajeComisionTec)}% {p.aplicaIvaComision ? '+ IVA' : '(Exento)'}</td>
                                            <td>{num(p.porcentajeDescuentoFactoring)}%</td>
                                            <td>{num(p.porcentajeAsumeClinica)}% / {num(p.porcentajeAsumeMedico)}%</td>
                                            <td>{p.activo ? 'Activo' : 'Inactivo'}</td>
                                        </tr>
                                    ))}
                                </tbody>
                            </table>
                        </div>
                    )}

                    {tab === 'rentabilidad' && rentabilidad && (
                        <div style={{ display: 'grid', gridTemplateColumns: 'repeat(auto-fit, minmax(210px, 1fr))', gap: '12px' }}>
                            <div style={{ background: '#f8fafc', border: '1px solid #cbd5e1', borderRadius: '8px', padding: '14px' }}>
                                <small>Ventas Totales Cashea</small>
                                <div style={{ fontSize: '1.3rem', fontWeight: 'bold' }}>${fmt2(rentabilidad.totalVentasCasheaUSD)} USD</div>
                                <small>{rentabilidad.cantidadOrdenes} órdenes · {rentabilidad.pendientesLiquidar} por liquidar (${fmt2(rentabilidad.saldoPendienteUSD)})</small>
                            </div>
                            <div style={{ background: '#f5f3ff', border: '1px solid #a78bfa', borderRadius: '8px', padding: '14px' }}>
                                <small>Costo Efectivo Cashea (% Venta)</small>
                                <div style={{ fontSize: '1.3rem', fontWeight: 'bold', color: '#6d28d9' }}>{fmt2(rentabilidad.costoEfectivoSobreVentaPct)}%</div>
                                <small>Costo s/ Margen Propio: {fmt2(rentabilidad.costoEfectivoSobreMargenPropioPct)}%</small>
                            </div>
                            <div style={{ background: '#ecfdf5', border: '1px solid #6ee7b7', borderRadius: '8px', padding: '14px' }}>
                                <small>Días Promedio de Liquidación</small>
                                <div style={{ fontSize: '1.3rem', fontWeight: 'bold', color: '#059669' }}>{rentabilidad.diasPromedioLiquidacion} días</div>
                                <small>Dif. Cambiario CxC: {fmtBs(rentabilidad.diferencialCxcAcumuladoBs)} Bs</small>
                            </div>
                            <div style={{ background: '#fffbeb', border: '1px solid #fcd34d', borderRadius: '8px', padding: '14px' }}>
                                <small>Reintegros de Retenciones Pendientes</small>
                                <div style={{ fontSize: '1.3rem', fontWeight: 'bold', color: '#d97706' }}>{fmtBs(rentabilidad.reintegrosPendientesBs)} Bs.</div>
                                <small>ISLR / IVA no descontados por Cashea</small>
                            </div>
                        </div>
                    )}
                </>
            )}
        </div>
    );
}
