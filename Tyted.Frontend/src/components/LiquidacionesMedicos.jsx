import React, { useState, useEffect, useContext, useRef } from 'react';
import { ConfigContext } from '../Context/ConfigContext';
import { generarComprobanteISLR } from '../Pages/Fiscal/reportesRetenciones';

const num = (v) => { const n = Number(v); return Number.isFinite(n) ? n : 0; };
const round2 = (v) => Math.round(num(v) * 100) / 100;
const fmt2 = (v) => num(v).toFixed(2);
const fmtBs = (v) => num(v).toLocaleString('es-VE', { minimumFractionDigits: 2, maximumFractionDigits: 2 });

export default function LiquidacionesMedicos() {
    const { API_URL, tasa, empresaActiva } = useContext(ConfigContext);
    const empresaId = Number(empresaActiva?.id ?? 0);

    const [tab, setTab] = useState('pendientes'); // 'pendientes' | 'historial'
    const [pendientes, setPendientes] = useState([]);
    const [ajustesPendientes, setAjustesPendientes] = useState([]);
    const [compensadosAuto, setCompensadosAuto] = useState([]);
    const [verCompensados, setVerCompensados] = useState(false);
    const [resumenMedicos, setResumenMedicos] = useState([]);
    const [liquidaciones, setLiquidaciones] = useState([]);
    const [cuentasBancarias, setCuentasBancarias] = useState([]);
    const [conceptosIslr, setConceptosIslr] = useState([]);
    const [loading, setLoading] = useState(true);

    // Filtros y selección
    const [filtroMedicoId, setFiltroMedicoId] = useState('');
    const [filtroCobro, setFiltroCobro] = useState('TODOS'); // 'TODOS' | 'COBRADOS' | 'PENDIENTE_CXC'
    const [seleccionIds, setSeleccionIds] = useState([]);
    const [ajusteIdsSel, setAjusteIdsSel] = useState([]);

    // Parámetros de liquidación (M1 + Motor ISLR)
    const [pctComision, setPctComision] = useState('');
    const [conceptoIslrId, setConceptoIslrId] = useState('');
    const [numeroFacturaMedico, setNumeroFacturaMedico] = useState('');
    const [numeroControlMedico, setNumeroControlMedico] = useState('');
    const [simulacionIslr, setSimulacionIslr] = useState(null);
    const [simulandoIslr, setSimulandoIslr] = useState(false);
    const simSeqRef = useRef(0);
    const [pagarYa, setPagarYa] = useState(true);
    const [cuentaBancariaId, setCuentaBancariaId] = useState('');
    const [referenciaPago, setReferenciaPago] = useState('');
    const [observaciones, setObservaciones] = useState('');
    const [procesando, setProcesando] = useState(false);

    // Modal pago posterior
    const [pagarModal, setPagarModal] = useState(null);

    const getAuthHeaders = (json = true) => {
        const h = { 'Authorization': `Bearer ${localStorage.getItem('token')}` };
        if (json) h['Content-Type'] = 'application/json';
        return h;
    };

    const cargarTodo = async () => {
        if (empresaId <= 0) {
            setPendientes([]);
            setAjustesPendientes([]);
            setCompensadosAuto([]);
            setResumenMedicos([]);
            setLiquidaciones([]);
            setLoading(false);
            return;
        }
        try {
            setLoading(true);
            const [resPend, resHist, resBancos, resIslr] = await Promise.all([
                fetch(`${API_URL}/LiquidacionesMedicos/pendientes?empresaId=${empresaId}`, { headers: getAuthHeaders(false) }),
                fetch(`${API_URL}/LiquidacionesMedicos?empresaId=${empresaId}`, { headers: getAuthHeaders(false) }),
                fetch(`${API_URL}/Bancos/cuentas?empresaId=${empresaId}`, { headers: getAuthHeaders(false) }).catch(() => ({ ok: false })),
                fetch(`${API_URL}/conceptos-operacionales?empresaId=${empresaId}&tipo=ISLR`, { headers: getAuthHeaders(false) }).catch(() => ({ ok: false }))
            ]);
            if (resPend.ok) {
                const d = await resPend.json();
                setPendientes(d.items || []);
                setAjustesPendientes(d.ajustesPendientes || []);
                setCompensadosAuto(d.compensadosAuto || []);
                setResumenMedicos(d.resumenPorMedico || []);
            }
            if (resHist.ok) {
                const d = await resHist.json();
                setLiquidaciones(Array.isArray(d) ? d : (d?.$values || []));
            }
            if (resBancos.ok) {
                const d = await resBancos.json();
                const lista = Array.isArray(d) ? d : (d?.$values || []);
                setCuentasBancarias(lista.filter(b => b.activa !== false));
            }
            if (resIslr.ok) {
                const d = await resIslr.json();
                const lista = Array.isArray(d) ? d : (d?.$values || []);
                setConceptosIslr(lista.filter(c => c.activo !== false));
            }
        } catch (e) {
            console.error('Error cargando liquidaciones médicas:', e);
        } finally {
            setLoading(false);
        }
    };

    useEffect(() => {
        setSeleccionIds([]);
        setAjusteIdsSel([]);
        setFiltroMedicoId('');
        setCuentaBancariaId('');
        setReferenciaPago('');
        setPagarModal(null);
        cargarTodo();
        // eslint-disable-next-line react-hooks/exhaustive-deps
    }, [empresaId]);

    const filtrados = pendientes.filter((item) => {
        if (filtroMedicoId && String(item.medicoId) !== String(filtroMedicoId)) return false;
        if (filtroCobro === 'COBRADOS' && item.estatusCobro === 'CxC Pendiente') return false;
        if (filtroCobro === 'PENDIENTE_CXC' && item.estatusCobro !== 'CxC Pendiente') return false;
        return true;
    });

    const toggleItem = (item) => {
        setSeleccionIds((prev) => {
            if (prev.includes(item.ventaDetalleId)) {
                return prev.filter(id => id !== item.ventaDetalleId);
            }
            // Fuerza un solo médico por liquidación
            const yaHayOtroMedico = prev.some(id => {
                const it = pendientes.find(p => p.ventaDetalleId === id);
                return it && Number(it.medicoId) !== Number(item.medicoId);
            });
            if (yaHayOtroMedico) {
                alert('Cada liquidación corresponde a un solo médico. Limpiaremos la selección previa para seleccionar este médico.');
                setPctComision(String(item.porcentajeComisionClinica ?? 0));
                return [item.ventaDetalleId];
            }
            if (prev.length === 0) {
                setPctComision(String(item.porcentajeComisionClinica ?? 0));
                if (item.medicoConceptoIslrSugeridoId) {
                    setConceptoIslrId(String(item.medicoConceptoIslrSugeridoId));
                } else {
                    const tp = String(item.medicoTipoPersonaIslr || 'PNR').toUpperCase();
                    const prefCod = tp === 'PNR' ? 'HON-01' : (tp === 'PJD' ? 'HON-03' : (tp === 'PNNR' ? 'HON-02' : 'HON-04'));
                    const match = conceptosIslr.find(c => String(c.codigoInterno || '').toUpperCase() === prefCod)
                        || conceptosIslr.find(c => String(c.tipoPersona || '').toUpperCase() === tp);
                    setConceptoIslrId(match ? String(match.id) : '');
                }
            }
            return [...prev, item.ventaDetalleId];
        });
    };

    const toggleAjuste = (aj) => {
        setAjusteIdsSel((prev) => {
            if (prev.includes(aj.ajusteId)) return prev.filter(id => id !== aj.ajusteId);
            if (medicoSeleccionado && Number(medicoSeleccionado.medicoId) !== Number(aj.medicoId)) {
                alert('Seleccione primero honorarios de este mismo médico para aplicar el ajuste.');
                return prev;
            }
            return [...prev, aj.ajusteId];
        });
    };

    const itemsSeleccionados = pendientes.filter(p => seleccionIds.includes(p.ventaDetalleId));
    const medicoSeleccionado = itemsSeleccionados[0] || null;
    const ajustesAplicablesPreview = medicoSeleccionado
        ? ajustesPendientes.filter((a) =>
            Number(a.medicoId) === Number(medicoSeleccionado.medicoId)
            && ajusteIdsSel.includes(a.ajusteId))
        : [];
    const brutoSelUsd = round2(itemsSeleccionados.reduce((a, i) => a + num(i.montoBrutoUSD), 0) + ajustesAplicablesPreview.reduce((a, x) => a + num(x.montoBrutoUSD), 0));
    const brutoSelBs = round2(itemsSeleccionados.reduce((a, i) => a + num(i.montoBrutoBs), 0) + ajustesAplicablesPreview.reduce((a, x) => a + num(x.montoBrutoBs), 0));
    const pctComVal = pctComision !== '' ? num(pctComision) : num(medicoSeleccionado?.porcentajeComisionClinica);
    const comSelUsd = round2(brutoSelUsd * (pctComVal / 100));
    const comSelBs = round2(brutoSelBs * (pctComVal / 100));
    const netoAntesIslrBs = Math.max(0, round2(brutoSelBs - comSelBs));

    useEffect(() => {
        if (!empresaId || !medicoSeleccionado || netoAntesIslrBs <= 0) {
            setSimulacionIslr(null);
            return;
        }
        if (!conceptoIslrId && !medicoSeleccionado.medicoEsExentoIslr) {
            setSimulacionIslr(null);
            return;
        }
        const seq = ++simSeqRef.current;
        setSimulandoIslr(true);
        fetch(`${API_URL}/retenciones-islr/simular`, {
            method: 'POST',
            headers: getAuthHeaders(true),
            body: JSON.stringify({
                empresaId,
                medicoId: medicoSeleccionado.medicoId,
                rifSujeto: medicoSeleccionado.medicoRif || '',
                conceptoOperacionalId: conceptoIslrId ? Number(conceptoIslrId) : null,
                montoOperacionBs: netoAntesIslrBs,
                tasaBcvOperacion: num(tasa) > 0 ? num(tasa) : 1
            })
        })
            .then(r => (r.ok ? r.json() : null))
            .then(data => {
                if (seq === simSeqRef.current) setSimulacionIslr(data);
            })
            .catch(() => {
                if (seq === simSeqRef.current) setSimulacionIslr(null);
            })
            .finally(() => {
                if (seq === simSeqRef.current) setSimulandoIslr(false);
            });
        // eslint-disable-next-line react-hooks/exhaustive-deps
    }, [empresaId, medicoSeleccionado?.medicoId, netoAntesIslrBs, conceptoIslrId, tasa]);

    const islrEstBs = simulacionIslr ? num(simulacionIslr.montoRetenidoBs) : 0;

    const bancoSeleccionado = cuentasBancarias.find(x => String(x.id) === String(cuentaBancariaId)) || null;

    const crearLiquidacion = async () => {
        if (!medicoSeleccionado || itemsSeleccionados.length === 0) {
            alert('Seleccione al menos un honorario pendiente.');
            return;
        }
        if (pagarYa && !cuentaBancariaId) {
            alert('Seleccione un Banco Emisor para emitir el pago inmediato al médico.');
            return;
        }
        setProcesando(true);
        try {
            const payload = {
                empresaId,
                medicoId: medicoSeleccionado.medicoId,
                ventaDetalleIds: seleccionIds,
                ajusteHonorarioIds: ajusteIdsSel,
                porcentajeComisionClinica: pctComVal,
                porcentajeIslr: simulacionIslr ? num(simulacionIslr.porcentajeAplicado) : 0,
                conceptoIslrId: conceptoIslrId ? Number(conceptoIslrId) : null,
                aplicaSustraendo: simulacionIslr ? num(simulacionIslr.sustraendoBs) > 0 : false,
                numeroFacturaMedico: numeroFacturaMedico.trim() || null,
                numeroControlMedico: numeroControlMedico.trim() || null,
                tasaDeCambio: num(tasa) > 0 ? num(tasa) : 1,
                observaciones: observaciones.trim() || null,
                pagarInmediatamente: pagarYa,
                cuentaBancariaId: pagarYa ? Number(cuentaBancariaId) : null,
                cuentaContableBancoId: null,
                referenciaPago: pagarYa && referenciaPago.trim() ? referenciaPago.trim() : null
            };
            const res = await fetch(`${API_URL}/LiquidacionesMedicos`, {
                method: 'POST',
                headers: getAuthHeaders(true),
                body: JSON.stringify(payload)
            });
            const data = await res.json().catch(() => null);
            if (res.ok) {
                alert(`✅ Liquidación ${data.numeroLiquidacion} procesada (${data.estado}). Neto a pagar: ${fmtBs(data.netoAPagarMedicoBs)} Bs.`);
                setSeleccionIds([]);
                setAjusteIdsSel([]);
                setNumeroFacturaMedico('');
                setNumeroControlMedico('');
                setSimulacionIslr(null);
                if (pagarYa) setCuentaBancariaId('');
                setReferenciaPago('');
                setObservaciones('');
                await cargarTodo();
                setTab('historial');
            } else {
                alert('❌ ' + (data?.message || 'Error al liquidar honorarios'));
            }
        } catch {
            alert('Error de conexión.');
        } finally {
            setProcesando(false);
        }
    };

    const confirmarPagoPosterior = async (e) => {
        e.preventDefault();
        if (!pagarModal) return;
        if (!cuentaBancariaId) {
            alert('Seleccione el Banco Emisor desde el cual se realizó el pago.');
            return;
        }
        setProcesando(true);
        try {
            const res = await fetch(`${API_URL}/LiquidacionesMedicos/${pagarModal.id}/pagar`, {
                method: 'POST',
                headers: getAuthHeaders(true),
                body: JSON.stringify({
                    cuentaBancariaId: Number(cuentaBancariaId),
                    cuentaContableBancoId: null,
                    referenciaPago: referenciaPago.trim() || null,
                    tasaDeCambio: num(tasa) > 0 ? num(tasa) : null
                })
            });
            const data = await res.json().catch(() => null);
            if (res.ok) {
                alert('✅ Pago al médico registrado y contabilizado.');
                setPagarModal(null);
                setCuentaBancariaId('');
                setReferenciaPago('');
                cargarTodo();
            } else {
                alert('❌ ' + (data?.message || 'Error al pagar'));
            }
        } catch {
            alert('Error de conexión.');
        } finally {
            setProcesando(false);
        }
    };

    const anularLiquidacion = async (liq) => {
        if (!window.confirm(`¿Anular la liquidación ${liq.numeroLiquidacion}?`)) return;
        try {
            const res = await fetch(`${API_URL}/LiquidacionesMedicos/${liq.id}/anular`, {
                method: 'POST',
                headers: getAuthHeaders(false)
            });
            const data = await res.json().catch(() => null);
            if (res.ok) {
                alert(data?.message || 'Anulada.');
                cargarTodo();
            } else {
                alert('❌ ' + (data?.message || 'No se pudo anular'));
            }
        } catch {
            alert('Error de conexión.');
        }
    };

    return (
        <div className="modulo-container">
            <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', flexWrap: 'wrap', gap: '10px', marginBottom: '16px' }}>
                <div>
                    <h2 style={{ margin: 0 }}>💼 Honorarios Médicos por Pagar (Art. 10 LIVA)</h2>
                    <small style={{ color: '#64748b' }}>
                        {empresaActiva?.razonSocial || ''} · Retención de comisión clínica e ISLR al liquidar o pagar al médico
                    </small>
                </div>
                <div style={{ display: 'flex', gap: '8px' }}>
                    <button onClick={() => setTab('pendientes')} className={tab === 'pendientes' ? 'btn-primary' : 'btn-secondary'}>
                        ⏳ Pendientes ({pendientes.length})
                    </button>
                    <button onClick={() => setTab('historial')} className={tab === 'historial' ? 'btn-primary' : 'btn-secondary'}>
                        📜 Liquidaciones ({liquidaciones.length})
                    </button>
                </div>
            </div>

            {tab === 'pendientes' ? (
                <>
                    {/* Resumen por médico */}
                    {resumenMedicos.length > 0 && (
                        <div style={{ display: 'grid', gridTemplateColumns: 'repeat(auto-fit, minmax(230px, 1fr))', gap: '12px', marginBottom: '16px' }}>
                            {resumenMedicos.map((r) => (
                                <div
                                    key={r.medicoId}
                                    onClick={() => setFiltroMedicoId(String(r.medicoId) === String(filtroMedicoId) ? '' : String(r.medicoId))}
                                    style={{
                                        padding: '12px', borderRadius: '8px', cursor: 'pointer',
                                        background: String(filtroMedicoId) === String(r.medicoId) ? '#eff6ff' : '#f8fafc',
                                        border: String(filtroMedicoId) === String(r.medicoId) ? '2px solid #2563eb' : '1px solid #cbd5e1'
                                    }}
                                >
                                    <div style={{ fontWeight: 'bold', fontSize: '0.92rem' }}>{r.medicoNombre}</div>
                                    <div style={{ fontSize: '0.75rem', color: '#64748b' }}>{r.medicoRif} · Cta: {r.cuentaContablePasivo}</div>
                                    <div style={{ display: 'flex', justifyContent: 'space-between', marginTop: '8px', fontSize: '0.82rem' }}>
                                        <span style={{ color: '#16a34a', fontWeight: 'bold' }}>Cobrado: ${fmt2(r.disponibleCobradoUSD)}</span>
                                        <span style={{ color: '#d97706', fontWeight: 'bold' }}>CxC Pend.: ${fmt2(r.pendienteCxcUSD)}</span>
                                    </div>
                                </div>
                            ))}
                        </div>
                    )}

                    {/* Filtros */}
                    <div style={{ display: 'flex', gap: '10px', marginBottom: '12px', flexWrap: 'wrap' }}>
                        <select value={filtroMedicoId} onChange={(e) => setFiltroMedicoId(e.target.value)} style={{ padding: '7px 10px', borderRadius: '6px', border: '1px solid #cbd5e1' }}>
                            <option value="">— Todos los médicos —</option>
                            {resumenMedicos.map(m => <option key={m.medicoId} value={m.medicoId}>{m.medicoNombre}</option>)}
                        </select>
                        <select value={filtroCobro} onChange={(e) => setFiltroCobro(e.target.value)} style={{ padding: '7px 10px', borderRadius: '6px', border: '1px solid #cbd5e1' }}>
                            <option value="TODOS">Todos los estatus de cobro</option>
                            <option value="COBRADOS">Solo cobrados (Contado / CxC Cobrada)</option>
                            <option value="PENDIENTE_CXC">Solo CxC Pendiente (Carta Aval)</option>
                        </select>
                    </div>

                    {loading ? <p>Cargando honorarios pendientes...</p> : (
                        <table>
                            <thead>
                                <tr>
                                    <th style={{ width: '36px' }}>Sel.</th>
                                    <th>Fecha / Factura</th>
                                    <th>Médico</th>
                                    <th>Servicio / Paciente</th>
                                    <th>Estatus Cobro</th>
                                    <th style={{ textAlign: 'right' }}>Bruto $</th>
                                    <th style={{ textAlign: 'right' }}>Comisión %</th>
                                    <th style={{ textAlign: 'right' }}>Neto Médico</th>
                                </tr>
                            </thead>
                            <tbody>
                                {filtrados.length === 0 ? (
                                    <tr><td colSpan="8" style={{ textAlign: 'center', padding: '20px', color: '#64748b' }}>No hay honorarios pendientes por liquidar.</td></tr>
                                ) : filtrados.map((i) => {
                                    const sel = seleccionIds.includes(i.ventaDetalleId);
                                    const esPend = i.estatusCobro === 'CxC Pendiente';
                                    return (
                                        <tr key={i.ventaDetalleId} style={{ background: sel ? '#eff6ff' : undefined }}>
                                            <td style={{ textAlign: 'center' }}>
                                                <input type="checkbox" checked={sel} onChange={() => toggleItem(i)} />
                                            </td>
                                            <td>
                                                <strong>{i.numeroFactura}</strong><br />
                                                <small style={{ color: '#64748b' }}>{new Date(i.fechaVenta).toLocaleDateString('es-VE')}</small>
                                            </td>
                                            <td>
                                                <strong>{i.medicoNombre}</strong><br />
                                                <small style={{ color: '#64748b' }}>{i.medicoRif}</small>
                                            </td>
                                            <td>
                                                {i.descripcion}<br />
                                                <small style={{ color: '#64748b' }}>Pac: {i.paciente || i.clienteNombre || '-'}</small>
                                            </td>
                                            <td>
                                                <span style={{
                                                    padding: '2px 8px', borderRadius: '4px', fontSize: '0.76rem', fontWeight: 'bold',
                                                    background: esPend ? '#fef3c7' : '#dcfce7',
                                                    color: esPend ? '#92400e' : '#166534'
                                                }}>
                                                    {i.estatusCobro}
                                                </span>
                                            </td>
                                            <td style={{ textAlign: 'right' }}>
                                                ${fmt2(i.montoBrutoUSD)}<br />
                                                <small style={{ color: '#64748b' }}>{fmtBs(i.montoBrutoBs)} Bs</small>
                                                {num(i.montoAjustadoNcUSD) > 0 && (
                                                    <div style={{ fontSize: '0.72rem', color: '#b45309', marginTop: '2px' }}>
                                                        Orig: ${fmt2(i.montoOriginalUSD)} · NC: -${fmt2(i.montoAjustadoNcUSD)}
                                                    </div>
                                                )}
                                            </td>
                                            <td style={{ textAlign: 'right' }}>{num(i.porcentajeComisionClinica).toFixed(1)}%</td>
                                            <td style={{ textAlign: 'right', fontWeight: 'bold', color: '#0f766e' }}>
                                                ${fmt2(i.netoMedicoUSD)}<br />
                                                <small>{fmtBs(i.netoMedicoBs)} Bs</small>
                                            </td>
                                        </tr>
                                    );
                                })}
                            </tbody>
                        </table>
                    )}

                    {/* Ajustes pendientes por Notas de Crédito / Débito */}
                    {ajustesPendientes.filter(a => !filtroMedicoId || String(a.medicoId) === String(filtroMedicoId)).length > 0 && (
                        <div style={{ marginTop: '14px', padding: '12px', background: '#fffbeb', border: '1px solid #f59e0b', borderRadius: '8px' }}>
                            <strong style={{ color: '#92400e', display: 'block', marginBottom: '8px' }}>
                                🔄 Ajustes de liquidaciones previas y Notas de Débito
                            </strong>
                            <table>
                                <thead>
                                    <tr>
                                        <th style={{ width: '36px' }}>Sel.</th>
                                        <th>Nota / Origen</th>
                                        <th>Médico</th>
                                        <th>Motivo / Origen</th>
                                        <th style={{ textAlign: 'right' }}>Bruto $</th>
                                        <th style={{ textAlign: 'right' }}>Neto Médico</th>
                                    </tr>
                                </thead>
                                <tbody>
                                    {ajustesPendientes
                                        .filter(a => !filtroMedicoId || String(a.medicoId) === String(filtroMedicoId))
                                        .map((a) => {
                                            const selAj = ajusteIdsSel.includes(a.ajusteId);
                                            const esDeb = a.tipoAjuste === 'DEBITO_NC';
                                            return (
                                                <tr key={`aj-${a.ajusteId}`} style={{ background: selAj ? '#fef3c7' : undefined }}>
                                                    <td style={{ textAlign: 'center' }}>
                                                        <input type="checkbox" checked={selAj} onChange={() => toggleAjuste(a)} />
                                                    </td>
                                                    <td>
                                                        <strong>{a.tipoAjuste} #{a.numeroNota}</strong><br />
                                                        <small>Fact. #{a.numeroFacturaOrigen}</small>
                                                    </td>
                                                    <td>{a.medicoNombre}</td>
                                                    <td>
                                                        {a.descripcionServicio}<br />
                                                        <small style={{ color: a.yaEstabaLiquidado ? '#b91c1c' : '#64748b' }}>
                                                            {a.yaEstabaLiquidado ? `Débito de liquidación previa #${a.liquidacionOrigenId}` : a.observacion}
                                                        </small>
                                                    </td>
                                                    <td style={{ textAlign: 'right', color: esDeb ? '#dc2626' : '#16a34a', fontWeight: 'bold' }}>
                                                        ${fmt2(a.montoBrutoUSD)}<br />
                                                        <small>{fmtBs(a.montoBrutoBs)} Bs</small>
                                                    </td>
                                                    <td style={{ textAlign: 'right', color: esDeb ? '#dc2626' : '#0f766e', fontWeight: 'bold' }}>
                                                        ${fmt2(a.netoMedicoUSD)}<br />
                                                        <small>{fmtBs(a.netoMedicoBs)} Bs</small>
                                                    </td>
                                                </tr>
                                            );
                                        })}
                                </tbody>
                            </table>
                        </div>
                    )}

                    {/* Panel de Liquidación y Pago */}
                    {itemsSeleccionados.length > 0 && (
                        <div style={{ marginTop: '18px', padding: '16px', background: '#f8fafc', border: '2px solid #2563eb', borderRadius: '10px' }}>
                            <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', flexWrap: 'wrap', gap: '8px', marginBottom: '12px' }}>
                                <h3 style={{ margin: 0, color: '#1e3a8a' }}>
                                    🧾 Liquidar a {medicoSeleccionado?.medicoNombre} ({itemsSeleccionados.length} ítems)
                                </h3>
                                <div style={{ display: 'flex', gap: '6px', flexWrap: 'wrap' }}>
                                    <span style={{ background: '#dbeafe', color: '#1e40af', padding: '2px 8px', borderRadius: '6px', fontSize: '0.75rem', fontWeight: 'bold' }}>
                                        Sujeto: {medicoSeleccionado?.medicoTipoPersonaIslr || 'PNR'}
                                    </span>
                                    {medicoSeleccionado?.medicoEsExentoIslr && (
                                        <span style={{ background: '#fef3c7', color: '#92400e', padding: '2px 8px', borderRadius: '6px', fontSize: '0.75rem', fontWeight: 'bold' }}>
                                            🛡️ Exento ISLR
                                        </span>
                                    )}
                                    {simulacionIslr?.esTarifa2 && (
                                        <span style={{ background: '#ede9fe', color: '#5b21b6', padding: '2px 8px', borderRadius: '6px', fontSize: '0.75rem', fontWeight: 'bold' }}>
                                            Tarifa N° 2 ({simulacionIslr.tramoTarifa2})
                                        </span>
                                    )}
                                    {simulacionIslr && !simulacionIslr.debeEmitirComprobante && !medicoSeleccionado?.medicoEsExentoIslr && (
                                        <span style={{ background: '#fef3c7', color: '#b45309', padding: '2px 8px', borderRadius: '6px', fontSize: '0.75rem', fontWeight: 'bold' }}>
                                            ⚠️ No supera mínimo exento (sin comprobante)
                                        </span>
                                    )}
                                </div>
                            </div>
                            <div style={{ display: 'grid', gridTemplateColumns: 'repeat(auto-fit, minmax(190px, 1fr))', gap: '12px', marginBottom: '12px' }}>
                                <div>
                                    <label style={{ fontSize: '0.76rem', fontWeight: 'bold' }}>% Comisión Clínica</label>
                                    <input type="number" step="0.01" min="0" max="100" value={pctComision} onChange={(e) => setPctComision(e.target.value)} style={{ width: '100%' }} />
                                </div>
                                <div>
                                    <label style={{ fontSize: '0.76rem', fontWeight: 'bold' }}>Concepto ISLR (Decreto 1.808)</label>
                                    <select
                                        value={conceptoIslrId}
                                        disabled={Boolean(medicoSeleccionado?.medicoEsExentoIslr)}
                                        onChange={(e) => setConceptoIslrId(e.target.value)}
                                        style={{ width: '100%', padding: '8px', borderRadius: '6px', border: '1px solid #cbd5e1' }}
                                    >
                                        <option value="">— Sin retención ISLR —</option>
                                        {conceptosIslr.map(c => (
                                            <option key={c.id} value={c.id}>
                                                {c.codigoInterno ? `${c.codigoInterno} · ` : ''}[{c.codigoSeniat || 'S/C'}] {c.nombreConcepto} ({c.tipoPersona} {c.esTarifa2 ? 'Tarifa 2' : `${c.porcentajeRetencion}%`})
                                            </option>
                                        ))}
                                    </select>
                                </div>
                                <div>
                                    <label style={{ fontSize: '0.76rem', fontWeight: 'bold' }}>N° Factura del Médico (XML)</label>
                                    <input type="text" value={numeroFacturaMedico} onChange={(e) => setNumeroFacturaMedico(e.target.value)} placeholder="Opcional (sino N° Liq.)" style={{ width: '100%' }} />
                                </div>
                                <div>
                                    <label style={{ fontSize: '0.76rem', fontWeight: 'bold' }}>N° Control Factura (XML)</label>
                                    <input type="text" value={numeroControlMedico} onChange={(e) => setNumeroControlMedico(e.target.value)} placeholder="Opcional (sino NA)" style={{ width: '100%' }} />
                                </div>
                                <div style={{ display: 'flex', alignItems: 'center', paddingTop: '18px' }}>
                                    <label style={{ display: 'flex', alignItems: 'center', gap: '6px', fontSize: '0.84rem', fontWeight: 'bold', cursor: 'pointer', color: '#059669' }}>
                                        <input type="checkbox" checked={pagarYa} onChange={(e) => setPagarYa(e.target.checked)} />
                                        Pagar inmediatamente
                                    </label>
                                </div>
                            </div>

                            {pagarYa && (
                                <div style={{ display: 'grid', gridTemplateColumns: 'repeat(auto-fit, minmax(240px, 1fr))', gap: '10px', marginBottom: '12px' }}>
                                    <div>
                                        <label style={{ fontSize: '0.76rem', fontWeight: 'bold' }}>Banco Emisor (Conciliación) *</label>
                                        <select
                                            value={cuentaBancariaId}
                                            onChange={(e) => setCuentaBancariaId(e.target.value)}
                                            required
                                            style={{ width: '100%', padding: '8px', borderRadius: '6px', border: '1px solid #cbd5e1' }}
                                        >
                                            <option value="">— Seleccione banco emisor —</option>
                                            {cuentasBancarias.map(b => <option key={b.id} value={b.id}>{b.banco} · {b.numeroCuenta} ({b.moneda})</option>)}
                                        </select>
                                        {bancoSeleccionado && (
                                            <small style={{ display: 'block', marginTop: '4px', color: '#475569', fontSize: '0.73rem' }}>
                                                Cta. contable vinculada:{' '}
                                                {bancoSeleccionado.codigoCuenta
                                                    ? `${bancoSeleccionado.codigoCuenta} · ${bancoSeleccionado.nombreCuenta || ''}`
                                                    : 'Sin cuenta contable vinculada'}
                                            </small>
                                        )}
                                    </div>
                                    <div>
                                        <label style={{ fontSize: '0.76rem', fontWeight: 'bold' }}>N° Referencia Pago</label>
                                        <input type="text" value={referenciaPago} onChange={(e) => setReferenciaPago(e.target.value)} placeholder="Ref. transferencia / Zelle" style={{ width: '100%' }} />
                                    </div>
                                </div>
                            )}

                            <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', flexWrap: 'wrap', gap: '10px', background: '#fff', padding: '12px', borderRadius: '8px', border: '1px solid #cbd5e1' }}>
                                <div style={{ fontSize: '0.86rem' }}>
                                    Bruto: <strong>${fmt2(brutoSelUsd)} ({fmtBs(brutoSelBs)} Bs)</strong> ·
                                    Comisión Clínica ({pctComVal}%): <strong style={{ color: '#2563eb' }}>-${fmt2(comSelUsd)} (-{fmtBs(comSelBs)} Bs)</strong> ·{' '}
                                    {simulandoIslr ? (
                                        <span style={{ color: '#64748b' }}>⏳ Simulando ISLR...</span>
                                    ) : simulacionIslr ? (
                                        <>
                                            ISLR ({simulacionIslr.porcentajeAplicado}%
                                            {num(simulacionIslr.sustraendoBs) > 0 ? `, Sustr. ${fmtBs(simulacionIslr.sustraendoBs)} Bs` : ''}):{' '}
                                            <strong style={{ color: '#d97706' }}>{fmtBs(islrEstBs)} Bs</strong>
                                            {' · '}Neto a Pagar: <strong style={{ color: '#0f766e' }}>{fmtBs(Math.max(0, round2(netoAntesIslrBs - islrEstBs)))} Bs</strong>
                                        </>
                                    ) : (
                                        <>ISLR: <strong style={{ color: '#64748b' }}>0,00 Bs</strong></>
                                    )}
                                </div>
                                <button onClick={crearLiquidacion} disabled={procesando} className="btn-primary">
                                    {procesando ? 'Procesando...' : (pagarYa ? '💸 Liquidar y Pagar al Médico' : '📋 Emitir Liquidación (Por Pagar)')}
                                </button>
                            </div>
                        </div>
                    )}
                </>
            ) : (
                <>
                    <table>
                        <thead>
                            <tr>
                                <th>N° Liquidación</th>
                                <th>Fecha</th>
                                <th>Médico</th>
                                <th style={{ textAlign: 'right' }}>Bruto ($)</th>
                                <th style={{ textAlign: 'right' }}>Comisión ($)</th>
                                <th style={{ textAlign: 'right' }}>ISLR Ret. (Bs)</th>
                                <th>Comp. ISLR</th>
                                <th style={{ textAlign: 'right' }}>Neto Pagado (Bs)</th>
                                <th>Estado</th>
                                <th>Acciones</th>
                            </tr>
                        </thead>
                        <tbody>
                            {liquidaciones.length === 0 ? (
                                <tr><td colSpan="10" style={{ textAlign: 'center', padding: '20px', color: '#64748b' }}>Sin liquidaciones registradas.</td></tr>
                            ) : liquidaciones.map((l) => (
                                <tr key={l.id}>
                                    <td><strong>{l.numeroLiquidacion}</strong></td>
                                    <td>{new Date(l.fechaLiquidacion).toLocaleDateString('es-VE')}</td>
                                    <td>{l.medico?.nombreCompleto || `Médico #${l.medicoId}`}</td>
                                    <td style={{ textAlign: 'right' }}>${fmt2(l.totalBrutoUSD)}</td>
                                    <td style={{ textAlign: 'right', color: '#2563eb' }}>${fmt2(l.montoComisionClinicaUSD)} ({num(l.porcentajeComisionClinica)}%)</td>
                                    <td style={{ textAlign: 'right', color: '#d97706' }}>{fmtBs(l.montoIslrRetenidoBs)}</td>
                                    <td style={{ fontFamily: 'monospace', fontSize: '0.78rem' }}>
                                        {l.retencionIslr ? (
                                            <span style={{ background: '#eff6ff', color: '#1e40af', padding: '2px 6px', borderRadius: '4px', fontWeight: 700 }}>
                                                {l.retencionIslr.numeroComprobante}
                                            </span>
                                        ) : '—'}
                                    </td>
                                    <td style={{ textAlign: 'right', fontWeight: 'bold', color: '#0f766e' }}>{fmtBs(l.netoAPagarMedicoBs)} Bs</td>
                                    <td>
                                        <span style={{
                                            padding: '2px 8px', borderRadius: '4px', fontSize: '0.76rem', fontWeight: 'bold',
                                            background: l.estado === 'Pagada' ? '#dcfce7' : l.estado === 'Anulada' ? '#fee2e2' : '#fef3c7',
                                            color: l.estado === 'Pagada' ? '#166534' : l.estado === 'Anulada' ? '#991b1b' : '#92400e'
                                        }}>
                                            {l.estado}
                                        </span>
                                    </td>
                                    <td style={{ display: 'flex', gap: '6px', flexWrap: 'wrap' }}>
                                        {l.retencionIslr && (
                                            <button
                                                type="button"
                                                onClick={() => generarComprobanteISLR(
                                                    l.retencionIslr,
                                                    {
                                                        numeroFactura: l.numeroFacturaMedico || l.numeroLiquidacion,
                                                        proveedor: {
                                                            razonsocial: l.medico?.nombreCompleto || '',
                                                            rif: l.medico?.rif || ''
                                                        }
                                                    },
                                                    empresaActiva
                                                )}
                                                className="btn-secondary"
                                                style={{ padding: '4px 8px', fontSize: '0.76rem' }}
                                                title="Descargar comprobante PDF Decreto 1.808"
                                            >
                                                📄 PDF ISLR
                                            </button>
                                        )}
                                        {l.estado === 'Liquidada' && (
                                            <>
                                                <button onClick={() => setPagarModal(l)} className="btn-primary" style={{ padding: '4px 8px', fontSize: '0.78rem' }}>💸 Pagar</button>
                                                <button onClick={() => anularLiquidacion(l)} className="btn-secondary" style={{ padding: '4px 8px', fontSize: '0.78rem', color: '#dc2626' }}>Anular</button>
                                            </>
                                        )}
                                    </td>
                                </tr>
                            ))}
                        </tbody>
                    </table>

                    {compensadosAuto.length > 0 && (
                        <div style={{ marginTop: '16px', padding: '10px 12px', background: '#f8fafc', border: '1px solid #cbd5e1', borderRadius: '8px' }}>
                            <button
                                type="button"
                                onClick={() => setVerCompensados((v) => !v)}
                                style={{ background: 'none', border: 'none', padding: 0, cursor: 'pointer', color: '#334155', fontWeight: 'bold', fontSize: '0.84rem' }}
                            >
                                {verCompensados ? '▼' : '▶'} Ver anulaciones compensadas automáticamente ({compensadosAuto.length})
                            </button>
                            {verCompensados && (
                                <table style={{ marginTop: '10px' }}>
                                    <thead>
                                        <tr>
                                            <th>Fecha</th>
                                            <th>Nota / Factura Origen</th>
                                            <th>Médico</th>
                                            <th>Detalle / Observación</th>
                                            <th style={{ textAlign: 'right' }}>Bruto $</th>
                                            <th style={{ textAlign: 'right' }}>Neto Médico</th>
                                        </tr>
                                    </thead>
                                    <tbody>
                                        {compensadosAuto.map((c) => (
                                            <tr key={`comp-${c.ajusteId}`}>
                                                <td>{new Date(c.fechaRegistro).toLocaleDateString('es-VE')}</td>
                                                <td>
                                                    <strong>NC #{c.numeroNota}</strong><br />
                                                    <small style={{ color: '#64748b' }}>Fact. #{c.numeroFacturaOrigen}</small>
                                                </td>
                                                <td>
                                                    {c.medicoNombre}<br />
                                                    <small style={{ color: '#64748b' }}>{c.medicoRif}</small>
                                                </td>
                                                <td>
                                                    {c.descripcionServicio}<br />
                                                    <small style={{ color: '#64748b' }}>{c.observacion}</small>
                                                </td>
                                                <td style={{ textAlign: 'right', color: '#64748b' }}>
                                                    ${fmt2(c.montoBrutoUSD)}<br />
                                                    <small>{fmtBs(c.montoBrutoBs)} Bs</small>
                                                </td>
                                                <td style={{ textAlign: 'right', color: '#64748b' }}>
                                                    ${fmt2(c.netoMedicoUSD)}<br />
                                                    <small>{fmtBs(c.netoMedicoBs)} Bs</small>
                                                </td>
                                            </tr>
                                        ))}
                                    </tbody>
                                </table>
                            )}
                        </div>
                    )}
                </>
            )}

            {pagarModal && (
                <div className="modal-overlay">
                    <div className="modulo-container" style={{ width: '420px' }}>
                        <h3>💸 Pagar Liquidación {pagarModal.numeroLiquidacion}</h3>
                        <p>Médico: <strong>{pagarModal.medico?.nombreCompleto}</strong></p>
                        <p>Neto a pagar: <strong style={{ color: '#0f766e' }}>{fmtBs(pagarModal.netoAPagarMedicoBs)} Bs.</strong></p>
                        <form onSubmit={confirmarPagoPosterior} style={{ display: 'grid', gap: '10px' }}>
                            <div>
                                <label>Banco Emisor *</label>
                                <select
                                    value={cuentaBancariaId}
                                    onChange={(e) => setCuentaBancariaId(e.target.value)}
                                    required
                                    style={{ width: '100%', padding: '8px', borderRadius: '6px', border: '1px solid #cbd5e1' }}
                                >
                                    <option value="">— Seleccione banco emisor —</option>
                                    {cuentasBancarias.map(b => <option key={b.id} value={b.id}>{b.banco} · {b.numeroCuenta} ({b.moneda})</option>)}
                                </select>
                                {bancoSeleccionado && (
                                    <small style={{ display: 'block', marginTop: '4px', color: '#475569', fontSize: '0.73rem' }}>
                                        Cta. contable vinculada:{' '}
                                        {bancoSeleccionado.codigoCuenta
                                            ? `${bancoSeleccionado.codigoCuenta} · ${bancoSeleccionado.nombreCuenta || ''}`
                                            : 'Sin cuenta contable vinculada'}
                                    </small>
                                )}
                            </div>
                            <div>
                                <label>N° Referencia</label>
                                <input type="text" value={referenciaPago} onChange={(e) => setReferenciaPago(e.target.value)} placeholder="Ref. transferencia / Zelle" style={{ width: '100%' }} />
                            </div>
                            <div style={{ display: 'flex', gap: '10px', marginTop: '8px' }}>
                                <button type="submit" disabled={procesando} className="btn-primary" style={{ flex: 1 }}>Confirmar Pago</button>
                                <button type="button" onClick={() => setPagarModal(null)} className="btn-secondary" style={{ flex: 1 }}>Cancelar</button>
                            </div>
                        </form>
                    </div>
                </div>
            )}
        </div>
    );
}
