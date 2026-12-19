import React, { useState, useEffect, useContext } from 'react';
import jsPDF from 'jspdf';
import autoTable from 'jspdf-autotable';
import * as XLSX from 'xlsx';
import { ConfigContext } from '../Context/ConfigContext';
import SelectorCuentaContable from './Common/SelectorCuentaContable';

const num = (v) => { const n = Number(v); return Number.isFinite(n) ? n : 0; };
const fmt2 = (v) => num(v).toLocaleString('es-VE', { minimumFractionDigits: 2, maximumFractionDigits: 2 });

const FORM_BANCO_VACIO = {
    banco: '', numeroCuenta: '', tipoCuenta: 'CORRIENTE', moneda: 'VES',
    cuentaContableId: '', saldoInicial: 0, titular: '', activa: true
};

export default function Bancos() {
    const { API_URL, tasa, empresaActiva } = useContext(ConfigContext);
    const empresaId = Number(empresaActiva?.id ?? 0);

    const [tab, setTab] = useState('cuentas'); // 'cuentas' | 'movimientos' | 'conciliacion'
    const [cuentasBancarias, setCuentasBancarias] = useState([]);
    const [planCuentas, setPlanCuentas] = useState([]);
    const [movimientos, setMovimientos] = useState([]);
    const [loading, setLoading] = useState(true);

    // Nueva / Editar cuenta bancaria
    const [showModalBanco, setShowModalBanco] = useState(false);
    const [editandoBancoId, setEditandoBancoId] = useState(null);
    const [formBanco, setFormBanco] = useState(FORM_BANCO_VACIO);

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

    // Reporte Diario de Caja y Bancos (Reemplazo Excel)
    const hoyISO = new Date().toISOString().split('T')[0];
    const [repFechaInicio, setRepFechaInicio] = useState(hoyISO);
    const [repFechaFin, setRepFechaFin] = useState(hoyISO);
    const [reporteDiario, setReporteDiario] = useState(null);
    const [cargandoReporte, setCargandoReporte] = useState(false);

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
                        comisionBancariaBs: '',
                        retencionIslrPosBs: '',
                        liquidarComoIndividuales: Boolean(g.sugiereIndividual)
                    };
                });
                setCajaForms(init);
            }
        } catch (e) {
            console.error('Error cargando caja pendiente:', e);
        }
    };

    const liquidarGrupoCaja = async (g, key, itemUnico = null) => {
        const f = cajaForms[key] || {};
        const bancoDestino = itemUnico?.cuentaBancariaSugeridaId || f.cuentaBancariaDestinoId;
        if (!bancoDestino) { alert('Seleccione la cuenta bancaria destino.'); return; }
        const esUsd = g.moneda === 'USD' || g.metodoPago === 'EFECTIVO_USD' || g.metodoPago === 'ZELLE';
        const montoItem = itemUnico ? (esUsd ? num(itemUnico.montoUSD) : num(itemUnico.montoVES)) : num(f.montoLiquidarCuenta);
        if (montoItem <= 0) { alert('Indique un monto válido a liquidar.'); return; }
        try {
            const res = await fetch(`${API_URL}/Bancos/liquidar-caja`, {
                method: 'POST',
                headers: getAuthHeaders(true),
                body: JSON.stringify({
                    empresaId,
                    fecha: new Date().toISOString(),
                    tasaDeCambio: num(tasa) || 1,
                    lotes: [{
                        movimientoCajaIds: itemUnico
                            ? [itemUnico.id]
                            : (g.movimientoCajaIds?.$values || g.movimientoCajaIds || []),
                        cuentaBancariaDestinoId: Number(bancoDestino),
                        referenciaLote: itemUnico
                            ? (itemUnico.referencia || null)
                            : (f.referenciaLote?.trim() || null),
                        montoLiquidarCuenta: montoItem,
                        comisionBancariaBs: itemUnico ? 0 : num(f.comisionBancariaBs),
                        retencionIslrPosBs: itemUnico ? 0 : num(f.retencionIslrPosBs),
                        liquidarComoIndividuales: itemUnico ? false : Boolean(f.liquidarComoIndividuales)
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

    const cargarReporteDiario = async (fIni = repFechaInicio, fFin = repFechaFin) => {
        if (empresaId <= 0) return;
        setCargandoReporte(true);
        try {
            const qs = `empresaId=${empresaId}&fechaInicio=${encodeURIComponent(fIni)}&fechaFin=${encodeURIComponent(fFin)}`;
            const res = await fetch(`${API_URL}/Bancos/reporte-caja-diaria?${qs}`, { headers: getAuthHeaders(false) });
            if (res.ok) {
                const d = await res.json();
                setReporteDiario(d);
            } else {
                const txt = await res.text();
                alert('Error al cargar reporte: ' + txt);
            }
        } catch {
            alert('Error de conexión al cargar reporte diario.');
        } finally {
            setCargandoReporte(false);
        }
    };

    const exportarReporteExcel = () => {
        if (!reporteDiario) return;
        const wb = XLSX.utils.book_new();
        const r = reporteDiario.resumenEjecutivo || {};
        const corr = reporteDiario.correlativos || {};
        const resumenRows = [
            { Concepto: 'Empresa', Valor: empresaActiva?.razonSocial || '' },
            { Concepto: 'Desde', Valor: repFechaInicio },
            { Concepto: 'Hasta', Valor: repFechaFin },
            { Concepto: 'Tasa BCV Referencia', Valor: num(r.tasaDia) },
            { Concepto: 'Total Facturado (Bs.)', Valor: num(r.totalFacturadoBs) },
            { Concepto: 'Total Recibido en Caja/Bancos (Bs.)', Valor: num(r.totalRecibidoBs) },
            { Concepto: 'Saldos Enviados a CxC / Cashea (Bs.)', Valor: num(r.saldoEnviadoACxCBs) },
            { Concepto: 'Anticipos Recibidos Hoy (Bs.)', Valor: num(r.anticiposRecibidosHoyBs) },
            { Concepto: 'Anticipos Aplicados Hoy (Bs.)', Valor: num(r.anticiposAplicadosHoyBs) },
            { Concepto: 'Diferencia Neta Conciliación (Bs.)', Valor: num(r.diferenciaConciliacionBs) },
            { Concepto: 'Rango Facturas', Valor: `${corr.facturaInicial || '—'} a ${corr.facturaFinal || '—'}` },
            { Concepto: 'Rango Control', Valor: `${corr.controlInicial || '—'} a ${corr.controlFinal || '—'}` },
            { Concepto: 'Emitidas / Anuladas', Valor: `${num(corr.cantidadEmitidas)} / ${num(corr.cantidadAnuladas)}` }
        ];
        XLSX.utils.book_append_sheet(wb, XLSX.utils.json_to_sheet(resumenRows), 'Resumen_Conciliacion');

        const pacRows = (reporteDiario.cuadroPacientes || []).map(x => ({
            Tipo: x.tipoOperacion,
            Depto: x.departamento,
            Paciente_Cliente: x.paciente,
            Documento: x.numeroFactura,
            Transferencia_PM_Bs: num(x.transferencia),
            Efectivo_Bs: num(x.efectivoBs),
            Anticipo_Aplicado_Bs: num(x.anticipoAplicado),
            POS_Bs: num(x.debitoPos),
            Cash_USD: num(x.cashUsd),
            Cash_Equiv_Bs: num(x.cashEquivBs),
            Zelle_USD: num(x.zelleUsd),
            CxC_Bs: num(x.cxc),
            Total_Recibido_Bs: num(x.recibidoBs),
            Total_Facturado_Bs: num(x.facturadoBs),
            Diferencia_Bs: num(x.diferenciaBs),
            Diferencia_USD: num(x.diferenciaUsd),
            Observacion: x.observacion
        }));
        XLSX.utils.book_append_sheet(wb, XLSX.utils.json_to_sheet(pacRows), 'Operaciones_Pacientes');

        const bcoRows = (reporteDiario.cuadroBancos || []).map(x => ({
            Fecha: x.fecha ? new Date(x.fecha).toLocaleDateString('es-VE') : '',
            Referencia: x.referencia,
            Banco_Custodia: x.banco,
            Efectivo_Bs: num(x.efectivoBs),
            Cash_USD: num(x.cashUsd),
            Tarjetas_POS_Bs: num(x.tarjetasBs),
            Transferencias_PM_Bs: num(x.transferenciaBs),
            Comision_Bancaria_Bs: num(x.comisionBancariaBs),
            Retencion_ISLR_POS_Bs: num(x.retencionIslrPosBs),
            Total_Neto_Bs: num(x.totalBs),
            Estado: x.estado
        }));
        XLSX.utils.book_append_sheet(wb, XLSX.utils.json_to_sheet(bcoRows), 'Relacion_Bancaria');

        XLSX.writeFile(wb, `Reporte_Caja_Diaria_${repFechaInicio}_${repFechaFin}.xlsx`);
    };

    const exportarReportePDF = () => {
        if (!reporteDiario) return;
        const doc = new jsPDF({ orientation: 'landscape', unit: 'pt', format: 'letter' });
        const r = reporteDiario.resumenEjecutivo || {};
        const corr = reporteDiario.correlativos || {};

        doc.setFontSize(13);
        doc.text(`Reporte Diario de Caja y Bancos — ${empresaActiva?.razonSocial || ''}`, 36, 34);
        doc.setFontSize(9);
        doc.text(`Período: ${repFechaInicio} al ${repFechaFin}  |  Tasa Ref: ${fmt2(r.tasaDia)} Bs/$  |  Facturas: ${corr.facturaInicial || '—'} → ${corr.facturaFinal || '—'} (Anuladas: ${num(corr.cantidadAnuladas)})`, 36, 50);

        autoTable(doc, {
            startY: 62,
            head: [['Facturado Bs.', 'Recibido Bs.', 'CxC / Cashea Bs.', 'Ant. Recibidos Bs.', 'Ant. Aplicados Bs.', 'Dif. Conciliación']],
            body: [[
                fmt2(r.totalFacturadoBs),
                fmt2(r.totalRecibidoBs),
                fmt2(r.saldoEnviadoACxCBs),
                fmt2(r.anticiposRecibidosHoyBs),
                fmt2(r.anticiposAplicadosHoyBs),
                fmt2(r.diferenciaConciliacionBs)
            ]],
            styles: { fontSize: 8 }
        });

        autoTable(doc, {
            startY: doc.lastAutoTable.finalY + 14,
            head: [['Doc.', 'Paciente / Cliente', 'Transf/PM', 'Efec. Bs', 'Ant. Apl.', 'POS Bs', 'Cash $', 'Zelle $', 'CxC Bs', 'Recibido Bs', 'Facturado Bs', 'Dif. Bs']],
            body: (reporteDiario.cuadroPacientes || []).map(x => [
                x.numeroFactura,
                x.paciente,
                fmt2(x.transferencia),
                fmt2(x.efectivoBs),
                fmt2(x.anticipoAplicado),
                fmt2(x.debitoPos),
                fmt2(x.cashUsd),
                fmt2(x.zelleUsd),
                fmt2(x.cxc),
                fmt2(x.recibidoBs),
                fmt2(x.facturadoBs),
                fmt2(x.diferenciaBs)
            ]),
            styles: { fontSize: 7 }
        });

        autoTable(doc, {
            startY: doc.lastAutoTable.finalY + 14,
            head: [['Fecha', 'Referencia', 'Banco / Caja Custodia', 'Efectivo Bs', 'Cash $', 'POS Bruto', 'Transf/PM', 'Comis. Banc.', 'Ret. ISLR POS', 'Total Neto Bs', 'Estado']],
            body: (reporteDiario.cuadroBancos || []).map(x => [
                x.fecha ? new Date(x.fecha).toLocaleDateString('es-VE') : '',
                x.referencia,
                x.banco,
                fmt2(x.efectivoBs),
                fmt2(x.cashUsd),
                fmt2(x.tarjetasBs),
                fmt2(x.transferenciaBs),
                fmt2(x.comisionBancariaBs),
                fmt2(x.retencionIslrPosBs),
                fmt2(x.totalBs),
                x.estado
            ]),
            styles: { fontSize: 7 }
        });

        doc.save(`Reporte_Caja_Diaria_${repFechaInicio}_${repFechaFin}.pdf`);
    };

    useEffect(() => {
        setCuentasBancarias([]);
        setPlanCuentas([]);
        setMovimientos([]);
        setCajaPendientes([]);
        setResumenConc(null);
        setAjusteCuentaId('');
        setFiltroBancoId('');
        setConcBancoId('');
        setReporteDiario(null);
        if (empresaId <= 0) {
            setLoading(false);
            return;
        }
        cargarBase();
        cargarMovimientos('', '');
        cargarCajaPendiente();
        // eslint-disable-next-line react-hooks/exhaustive-deps
    }, [empresaId]);

    const cuentasOcupadasBancoMap = cuentasBancarias.reduce((acc, b) => {
        if (b.activa !== false && Number(b.id) !== Number(editandoBancoId) && b.cuentaContableId) {
            acc[Number(b.cuentaContableId)] = b.banco;
        }
        return acc;
    }, {});

    const abrirNuevoBanco = () => {
        setEditandoBancoId(null);
        setFormBanco(FORM_BANCO_VACIO);
        setShowModalBanco(true);
    };

    const abrirEditarBanco = (b) => {
        setEditandoBancoId(b.id);
        setFormBanco({
            banco: b.banco || '',
            numeroCuenta: b.numeroCuenta || '',
            tipoCuenta: b.tipoCuenta || 'CORRIENTE',
            moneda: b.moneda || 'VES',
            cuentaContableId: b.cuentaContableId ? String(b.cuentaContableId) : '',
            saldoInicial: b.saldoInicial ?? 0,
            titular: b.titular || '',
            activa: b.activa !== false
        });
        setShowModalBanco(true);
    };

    const guardarBanco = async (e) => {
        e.preventDefault();
        if (!formBanco.cuentaContableId) {
            alert('❌ Debe seleccionar la cuenta contable vinculada del Plan de Cuentas.');
            return;
        }
        try {
            const esEdicion = Boolean(editandoBancoId);
            const url = esEdicion
                ? `${API_URL}/Bancos/cuentas/${editandoBancoId}`
                : `${API_URL}/Bancos/cuentas`;
            const res = await fetch(url, {
                method: esEdicion ? 'PUT' : 'POST',
                headers: getAuthHeaders(true),
                body: JSON.stringify({
                    ...formBanco,
                    id: editandoBancoId || 0,
                    empresaId,
                    banco: String(formBanco.banco || '').trim().toUpperCase(),
                    titular: String(formBanco.titular || '').trim().toUpperCase() || null,
                    cuentaContableId: Number(formBanco.cuentaContableId),
                    saldoInicial: num(formBanco.saldoInicial),
                    activa: formBanco.activa !== false
                })
            });
            const d = await res.json().catch(() => null);
            if (res.ok) {
                alert(esEdicion ? '✅ Cuenta bancaria actualizada.' : '✅ Cuenta bancaria registrada.');
                setShowModalBanco(false);
                setEditandoBancoId(null);
                setFormBanco(FORM_BANCO_VACIO);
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
                    <button onClick={() => { setTab('reporteCaja'); cargarReporteDiario(); }} className={tab === 'reporteCaja' ? 'btn-primary' : 'btn-secondary'}>📋 Reporte Caja Diaria</button>
                    <button onClick={() => { setTab('movimientos'); cargarMovimientos(); }} className={tab === 'movimientos' ? 'btn-primary' : 'btn-secondary'}>📒 Movimientos</button>
                    <button onClick={() => setTab('conciliacion')} className={tab === 'conciliacion' ? 'btn-primary' : 'btn-secondary'}>⚖️ Conciliación Bancaria</button>
                </div>
            </div>

            {tab === 'cuentas' && (
                <>
                    <div style={{ marginBottom: '14px', display: 'flex', justifyContent: 'flex-end', gap: '10px' }}>
                        <button onClick={() => setShowModalTransf(true)} className="btn-secondary">🔁 Transferencia entre Cuentas</button>
                        <button onClick={abrirNuevoBanco} className="btn-primary">+ Nueva Cuenta Bancaria</button>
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
                                    <th style={{ textAlign: 'center' }}>Acciones</th>
                                </tr>
                            </thead>
                            <tbody>
                                {cuentasBancarias.length === 0 ? (
                                    <tr><td colSpan="8" style={{ textAlign: 'center', padding: '20px', color: '#64748b' }}>No hay cuentas bancarias registradas para esta empresa.</td></tr>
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
                                        <td style={{ textAlign: 'center' }}>
                                            <button type="button" onClick={() => abrirEditarBanco(b)} className="btn-secondary" style={{ padding: '4px 8px', fontSize: '0.78rem' }}>
                                                ✏️ Editar
                                            </button>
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
                                    {g.metodoPago === 'PUNTO_VENTA' && (
                                        <div>
                                            <label style={{ fontSize: '0.74rem', fontWeight: 'bold' }}>Ret. ISLR POS (Bs.)</label>
                                            <input
                                                type="number" step="0.01" min="0"
                                                value={f.retencionIslrPosBs || ''}
                                                onChange={(e) => setCajaForms(prev => ({ ...prev, [key]: { ...prev[key], retencionIslrPosBs: e.target.value } }))}
                                                placeholder="0.00"
                                                style={{ width: '100%' }}
                                            />
                                        </div>
                                    )}
                                    <button onClick={() => liquidarGrupoCaja(g, key)} className="btn-primary">
                                        {f.liquidarComoIndividuales && g.cantidad > 1 ? '🏦 Aprobar 1 a 1 a Banco' : '🏦 Pasar a Banco'}
                                    </button>
                                </div>
                                <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', flexWrap: 'wrap', gap: '8px', fontSize: '0.78rem' }}>
                                    {g.sugiereIndividual ? (
                                        <label style={{ display: 'flex', alignItems: 'center', gap: '6px', cursor: 'pointer', color: '#0369a1' }}>
                                            <input
                                                type="checkbox"
                                                checked={Boolean(f.liquidarComoIndividuales)}
                                                onChange={(e) => setCajaForms(prev => ({ ...prev, [key]: { ...prev[key], liquidarComoIndividuales: e.target.checked } }))}
                                            />
                                            <span>Aprobar 1 a 1 (genera MovimientoBancario individual por referencia para CSV)</span>
                                        </label>
                                    ) : <span />}
                                    <span style={{ color: '#0f766e', fontWeight: 'bold' }}>
                                        Neto acreditado al banco: {fmt2(Math.max(0, num(f.montoLiquidarCuenta) - (esUsd ? 0 : (num(f.comisionBancariaBs) + num(f.retencionIslrPosBs)))))} {esUsd ? 'USD' : 'Bs.'}
                                    </span>
                                </div>
                                {g.sugiereIndividual && Array.isArray(g.items) && g.items.length > 0 && (
                                    <div style={{ borderTop: '1px solid #e2e8f0', paddingTop: '6px' }}>
                                        <table style={{ width: '100%', fontSize: '0.76rem' }}>
                                            <thead>
                                                <tr style={{ color: '#64748b' }}>
                                                    <th>Referencia</th>
                                                    <th>Concepto</th>
                                                    <th style={{ textAlign: 'right' }}>Monto</th>
                                                    <th style={{ textAlign: 'right' }}>Acción 1 a 1</th>
                                                </tr>
                                            </thead>
                                            <tbody>
                                                {g.items.map(it => (
                                                    <tr key={it.id}>
                                                        <td><code>{it.referencia || 'S/R'}</code></td>
                                                        <td>{it.concepto}</td>
                                                        <td style={{ textAlign: 'right', fontWeight: 'bold' }}>
                                                            {esUsd ? `$${fmt2(it.montoUSD)} USD` : `${fmt2(it.montoVES)} Bs.`}
                                                        </td>
                                                        <td style={{ textAlign: 'right' }}>
                                                            <button
                                                                type="button"
                                                                onClick={() => liquidarGrupoCaja(g, key, it)}
                                                                className="btn-secondary"
                                                                style={{ padding: '2px 8px', fontSize: '0.72rem' }}
                                                            >
                                                                ✓ Aprobar Ref
                                                            </button>
                                                        </td>
                                                    </tr>
                                                ))}
                                            </tbody>
                                        </table>
                                    </div>
                                )}
                            </div>
                        );
                    })}
                </div>
            )}

            {tab === 'reporteCaja' && (
                <div style={{ display: 'grid', gap: '14px' }}>
                    <div style={{ display: 'flex', gap: '10px', flexWrap: 'wrap', alignItems: 'end', background: '#f8fafc', padding: '12px', borderRadius: '8px', border: '1px solid #cbd5e1' }}>
                        <div>
                            <label style={{ fontSize: '0.75rem', fontWeight: 'bold', display: 'block' }}>Desde</label>
                            <input type="date" value={repFechaInicio} onChange={(e) => setRepFechaInicio(e.target.value)} />
                        </div>
                        <div>
                            <label style={{ fontSize: '0.75rem', fontWeight: 'bold', display: 'block' }}>Hasta</label>
                            <input type="date" value={repFechaFin} onChange={(e) => setRepFechaFin(e.target.value)} />
                        </div>
                        <button onClick={() => cargarReporteDiario()} disabled={cargandoReporte} className="btn-primary">
                            {cargandoReporte ? 'Cargando...' : '🔍 Consultar'}
                        </button>
                        <button onClick={exportarReporteExcel} disabled={!reporteDiario} className="btn-secondary">
                            📊 Exportar Excel (.xlsx)
                        </button>
                        <button onClick={exportarReportePDF} disabled={!reporteDiario} className="btn-secondary">
                            📄 Exportar PDF
                        </button>
                    </div>

                    {reporteDiario && (
                        <>
                            {/* Cuadro 3: Resumen Ejecutivo y Conciliación Algebraica */}
                            <div style={{ background: '#f8fafc', border: '1px solid #cbd5e1', borderRadius: '8px', padding: '12px', display: 'grid', gap: '10px' }}>
                                <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', flexWrap: 'wrap', gap: '8px' }}>
                                    <strong>⚖️ Conciliación Facturado vs. Recibido y Correlativos (Tasa Ref: {fmt2(reporteDiario.resumenEjecutivo?.tasaDia)} Bs/$)</strong>
                                    <span style={{
                                        padding: '4px 10px', borderRadius: '999px', fontWeight: 'bold', fontSize: '0.8rem',
                                        background: Math.abs(num(reporteDiario.resumenEjecutivo?.diferenciaConciliacionBs)) <= 0.01 ? '#dcfce7' : '#fee2e2',
                                        color: Math.abs(num(reporteDiario.resumenEjecutivo?.diferenciaConciliacionBs)) <= 0.01 ? '#166534' : '#991b1b'
                                    }}>
                                        Diferencia Conciliación: {fmt2(reporteDiario.resumenEjecutivo?.diferenciaConciliacionBs)} Bs.
                                    </span>
                                </div>
                                <div style={{ display: 'grid', gridTemplateColumns: 'repeat(auto-fit, minmax(170px, 1fr))', gap: '8px' }}>
                                    <div><small style={{ color: '#64748b' }}>Total Facturado (Bs.)</small><div style={{ fontWeight: 'bold', fontSize: '1rem' }}>{fmt2(reporteDiario.resumenEjecutivo?.totalFacturadoBs)}</div></div>
                                    <div><small style={{ color: '#64748b' }}>Total Recibido (Bs.)</small><div style={{ fontWeight: 'bold', fontSize: '1rem', color: '#0f766e' }}>{fmt2(reporteDiario.resumenEjecutivo?.totalRecibidoBs)}</div></div>
                                    <div><small style={{ color: '#64748b' }}>Saldos CxC / Cashea (Bs.)</small><div style={{ fontWeight: 'bold', color: '#b45309' }}>{fmt2(reporteDiario.resumenEjecutivo?.saldoEnviadoACxCBs)}</div></div>
                                    <div><small style={{ color: '#64748b' }}>Anticipos Recibidos Hoy (Bs.)</small><div style={{ fontWeight: 'bold', color: '#0369a1' }}>{fmt2(reporteDiario.resumenEjecutivo?.anticiposRecibidosHoyBs)}</div></div>
                                    <div><small style={{ color: '#64748b' }}>Anticipos Aplicados Hoy (Bs.)</small><div style={{ fontWeight: 'bold', color: '#7c3aed' }}>{fmt2(reporteDiario.resumenEjecutivo?.anticiposAplicadosHoyBs)}</div></div>
                                </div>
                                <div style={{ fontSize: '0.8rem', color: '#475569', borderTop: '1px solid #e2e8f0', paddingTop: '6px' }}>
                                    <strong>Correlativos:</strong> Facturas {reporteDiario.correlativos?.facturaInicial || '—'} → {reporteDiario.correlativos?.facturaFinal || '—'} | Control {reporteDiario.correlativos?.controlInicial || '—'} → {reporteDiario.correlativos?.controlFinal || '—'} | Emitidas: <b>{num(reporteDiario.correlativos?.cantidadEmitidas)}</b> | Anuladas: <b>{num(reporteDiario.correlativos?.cantidadAnuladas)}</b>
                                </div>
                            </div>

                            {/* Cuadro 1: Operaciones por Paciente / Cliente */}
                            <div>
                                <h4 style={{ margin: '4px 0 8px' }}>Cuadro 1 — Operaciones por Paciente / Cliente ({(reporteDiario.cuadroPacientes || []).length})</h4>
                                <div style={{ overflowX: 'auto' }}>
                                    <table style={{ fontSize: '0.78rem' }}>
                                        <thead>
                                            <tr>
                                                <th>Doc.</th>
                                                <th>Depto</th>
                                                <th>Paciente / Cliente</th>
                                                <th style={{ textAlign: 'right' }}>Transf./PM</th>
                                                <th style={{ textAlign: 'right' }}>Efec. Bs</th>
                                                <th style={{ textAlign: 'right' }}>Ant. Apl.</th>
                                                <th style={{ textAlign: 'right' }}>POS Bs</th>
                                                <th style={{ textAlign: 'right' }}>Cash $</th>
                                                <th style={{ textAlign: 'right' }}>Zelle $</th>
                                                <th style={{ textAlign: 'right' }}>CxC Bs</th>
                                                <th style={{ textAlign: 'right' }}>Recibido Bs</th>
                                                <th style={{ textAlign: 'right' }}>Facturado Bs</th>
                                                <th style={{ textAlign: 'right' }}>Dif. Bs</th>
                                                <th>Observación</th>
                                            </tr>
                                        </thead>
                                        <tbody>
                                            {(reporteDiario.cuadroPacientes || []).length === 0 ? (
                                                <tr><td colSpan="14" style={{ textAlign: 'center', padding: '16px', color: '#64748b' }}>Sin operaciones en el rango seleccionado.</td></tr>
                                            ) : (reporteDiario.cuadroPacientes || []).map((x, idx) => (
                                                <tr key={idx}>
                                                    <td><strong>{x.numeroFactura}</strong></td>
                                                    <td>{x.departamento}</td>
                                                    <td>{x.paciente}</td>
                                                    <td style={{ textAlign: 'right' }}>{fmt2(x.transferencia)}</td>
                                                    <td style={{ textAlign: 'right' }}>{fmt2(x.efectivoBs)}</td>
                                                    <td style={{ textAlign: 'right', color: '#7c3aed' }}>{fmt2(x.anticipoAplicado)}</td>
                                                    <td style={{ textAlign: 'right' }}>{fmt2(x.debitoPos)}</td>
                                                    <td style={{ textAlign: 'right' }}>${fmt2(x.cashUsd)}</td>
                                                    <td style={{ textAlign: 'right' }}>${fmt2(x.zelleUsd)}</td>
                                                    <td style={{ textAlign: 'right', color: '#b45309' }}>{fmt2(x.cxc)}</td>
                                                    <td style={{ textAlign: 'right', fontWeight: 'bold', color: '#0f766e' }}>{fmt2(x.recibidoBs)}</td>
                                                    <td style={{ textAlign: 'right', fontWeight: 'bold' }}>{fmt2(x.facturadoBs)}</td>
                                                    <td style={{ textAlign: 'right', color: num(x.diferenciaBs) !== 0 ? '#b45309' : '#16a34a' }}>{fmt2(x.diferenciaBs)}</td>
                                                    <td><small>{x.observacion}</small></td>
                                                </tr>
                                            ))}
                                        </tbody>
                                    </table>
                                </div>
                            </div>

                            {/* Cuadro 2: Relación Bancaria y Custodia del Día */}
                            <div>
                                <h4 style={{ margin: '4px 0 8px' }}>Cuadro 2 — Relación Bancaria y Custodia del Día ({(reporteDiario.cuadroBancos || []).length})</h4>
                                <div style={{ overflowX: 'auto' }}>
                                    <table style={{ fontSize: '0.78rem' }}>
                                        <thead>
                                            <tr>
                                                <th>Fecha</th>
                                                <th>Referencia</th>
                                                <th>Banco / Caja Custodia</th>
                                                <th style={{ textAlign: 'right' }}>Efectivo Bs</th>
                                                <th style={{ textAlign: 'right' }}>Cash $</th>
                                                <th style={{ textAlign: 'right' }}>Lotes POS</th>
                                                <th style={{ textAlign: 'right' }}>Transf./PM</th>
                                                <th style={{ textAlign: 'right' }}>Comis. Banc.</th>
                                                <th style={{ textAlign: 'right' }}>Ret. ISLR POS</th>
                                                <th style={{ textAlign: 'right' }}>Total Neto Bs</th>
                                                <th>Estado</th>
                                            </tr>
                                        </thead>
                                        <tbody>
                                            {(reporteDiario.cuadroBancos || []).length === 0 ? (
                                                <tr><td colSpan="11" style={{ textAlign: 'center', padding: '16px', color: '#64748b' }}>Sin movimientos bancarios o de custodia en el rango.</td></tr>
                                            ) : (reporteDiario.cuadroBancos || []).map((x, idx) => (
                                                <tr key={idx}>
                                                    <td>{x.fecha ? new Date(x.fecha).toLocaleDateString('es-VE') : ''}</td>
                                                    <td><code>{x.referencia}</code></td>
                                                    <td>{x.banco}</td>
                                                    <td style={{ textAlign: 'right' }}>{fmt2(x.efectivoBs)}</td>
                                                    <td style={{ textAlign: 'right' }}>${fmt2(x.cashUsd)}</td>
                                                    <td style={{ textAlign: 'right' }}>{fmt2(x.tarjetasBs)}</td>
                                                    <td style={{ textAlign: 'right' }}>{fmt2(x.transferenciaBs)}</td>
                                                    <td style={{ textAlign: 'right', color: '#dc2626' }}>{fmt2(x.comisionBancariaBs)}</td>
                                                    <td style={{ textAlign: 'right', color: '#0369a1' }}>{fmt2(x.retencionIslrPosBs)}</td>
                                                    <td style={{ textAlign: 'right', fontWeight: 'bold', color: '#0f766e' }}>{fmt2(x.totalBs)}</td>
                                                    <td><small>{x.estado}</small></td>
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
                                        <SelectorCuentaContable
                                            empresaId={empresaId}
                                            API_URL={API_URL}
                                            getAuthHeaders={getAuthHeaders}
                                            value={ajusteCuentaId}
                                            cuentasIniciales={planCuentas}
                                            onPlanActualizado={setPlanCuentas}
                                            modoFiltro="GASTOS"
                                            compacto={true}
                                            placeholder="Cuenta p/ ajuste (Comisión/IGTF)"
                                            onChange={(cta) => setAjusteCuentaId(cta ? String(cta.id) : '')}
                                        />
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
                    <div className="modulo-container" style={{ width: '480px', maxWidth: '95vw' }}>
                        <h3>{editandoBancoId ? '✏️ Editar Cuenta Bancaria' : '🏦 Nueva Cuenta Bancaria'}</h3>
                        <form onSubmit={guardarBanco} style={{ display: 'grid', gap: '10px' }}>
                            <div><label>Banco *</label><input required value={formBanco.banco} onChange={e => setFormBanco({ ...formBanco, banco: e.target.value.toUpperCase() })} placeholder="Ej: BANESCO / BOFA ZELLE" style={{ width: '100%' }} /></div>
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
                                <label>Cuenta Contable Vinculada (Plan de Cuentas) *</label>
                                <SelectorCuentaContable
                                    empresaId={empresaId}
                                    API_URL={API_URL}
                                    getAuthHeaders={getAuthHeaders}
                                    value={formBanco.cuentaContableId}
                                    cuentasIniciales={planCuentas}
                                    onPlanActualizado={setPlanCuentas}
                                    modoFiltro="BANCOS_DISPONIBLE"
                                    cuentasOcupadasMap={cuentasOcupadasBancoMap}
                                    bloquearOcupadas={true}
                                    permitirCrearSubcuenta={true}
                                    required={true}
                                    placeholder="— Buscar o crear cuenta contable —"
                                    onChange={(cta) => setFormBanco((prev) => ({
                                        ...prev,
                                        cuentaContableId: cta ? String(cta.id) : '',
                                        banco: (!prev.banco?.trim() && cta?.nombreCuenta) ? cta.nombreCuenta.toUpperCase() : prev.banco
                                    }))}
                                />
                            </div>
                            <div><label>Saldo Inicial (Conciliado)</label><input type="number" step="0.01" value={formBanco.saldoInicial} onChange={e => setFormBanco({ ...formBanco, saldoInicial: e.target.value })} style={{ width: '100%' }} /></div>
                            <div><label>Titular</label><input value={formBanco.titular} onChange={e => setFormBanco({ ...formBanco, titular: e.target.value.toUpperCase() })} style={{ width: '100%' }} /></div>
                            <div style={{ display: 'flex', gap: '10px' }}>
                                <button type="submit" className="btn-primary" style={{ flex: 1 }}>{editandoBancoId ? 'Actualizar' : 'Guardar'}</button>
                                <button type="button" onClick={() => { setShowModalBanco(false); setEditandoBancoId(null); }} className="btn-secondary" style={{ flex: 1 }}>Cancelar</button>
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
                                <SelectorCuentaContable
                                    empresaId={empresaId}
                                    API_URL={API_URL}
                                    getAuthHeaders={getAuthHeaders}
                                    value={formMov.cuentaContableContrapartidaId}
                                    cuentasIniciales={planCuentas}
                                    onPlanActualizado={setPlanCuentas}
                                    modoFiltro={formMov.tipo === 'EGRESO' ? 'GASTOS' : 'TODAS'}
                                    placeholder="— Solo auxiliar bancario (sin asiento) —"
                                    onChange={(cta) => setFormMov((prev) => ({
                                        ...prev,
                                        cuentaContableContrapartidaId: cta ? String(cta.id) : ''
                                    }))}
                                />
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
