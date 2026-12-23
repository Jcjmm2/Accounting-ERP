import React, { useState, useEffect, useContext, useMemo, useRef } from 'react';
import jsPDF from 'jspdf';
import autoTable from 'jspdf-autotable';
import * as XLSX from 'xlsx';
import { ConfigContext } from '../Context/ConfigContext';
import { imprimirHtmlEnIframe } from '../Utils/impresionClinica';
import { descargarComprobanteRetencionIvaPdf, imprimirComprobanteRetencionIva } from '../Utils/comprobanteRetencionIva';

const num = (v) => { const n = Number(v); return Number.isFinite(n) ? n : 0; };
const round2 = (v) => Math.round(num(v) * 100) / 100;
const round4 = (v) => Math.round(num(v) * 10000) / 10000;
const fmt2 = (v) => num(v).toLocaleString('en-US', { minimumFractionDigits: 2, maximumFractionDigits: 2 });
const fmtBs = (v) => num(v).toLocaleString('es-VE', { minimumFractionDigits: 2, maximumFractionDigits: 2 });
const fmt4 = (v) => num(v).toLocaleString('es-VE', { minimumFractionDigits: 4, maximumFractionDigits: 4 });
const fmtFechaDDMMYYYY = (iso) => {
    if (!iso || !/^\d{4}-\d{2}-\d{2}/.test(String(iso))) return '—';
    const [y, m, d] = String(iso).slice(0, 10).split('-');
    return `${d}/${m}/${y}`;
};
const escHtml = (str) => String(str ?? '')
    .replace(/&/g, '&amp;')
    .replace(/</g, '&lt;')
    .replace(/>/g, '&gt;')
    .replace(/"/g, '&quot;');

export default function CuentasPorPagar() {
    const { API_URL, tasa, empresaActiva } = useContext(ConfigContext);
    const empresaId = Number(empresaActiva?.id ?? 1);
    const esContribuyenteEspecial = String(empresaActiva?.tipoContribuyente || '').toLowerCase().includes('especial');
    const hoyISO = new Date().toISOString().split('T')[0];

    const [cuentas, setCuentas] = useState([]);
    const [estadoFiltro, setEstadoFiltro] = useState('PENDIENTES'); // 'PENDIENTES' | 'PAGADAS' | 'TODAS'
    const [busqueda, setBusqueda] = useState('');
    const [cuentasCajaBanco, setCuentasCajaBanco] = useState([]);
    const [cuentasBancarias, setCuentasBancarias] = useState([]);
    const [loading, setLoading] = useState(true);

    // Modal pago (preferencia Bs. + fecha acoplada a BCV)
    const [seleccionada, setSeleccionada] = useState(null);
    const [monedaPago, setMonedaPago] = useState('VES'); // 'VES' | 'USD'
    const [montoPago, setMontoPago] = useState('');
    const [montoEditadoManual, setMontoEditadoManual] = useState(false);
    const [fechaPago, setFechaPago] = useState(hoyISO);
    const [tasaPago, setTasaPago] = useState(() => (num(tasa) > 0 ? round4(tasa).toFixed(4) : ''));
    const [infoTasaBcv, setInfoTasaBcv] = useState(null);
    const [cargandoTasaBcv, setCargandoTasaBcv] = useState(false);
    const [importandoBcv, setImportandoBcv] = useState(false);
    const [avisoImportBcv, setAvisoImportBcv] = useState('');
    const tasaReqSeqRef = useRef(0);

    const [cuentaBancariaId, setCuentaBancariaId] = useState('');
    const [cuentaContableId, setCuentaContableId] = useState('');
    const [metodoPago, setMetodoPago] = useState('Transferencia');
    const [referencia, setReferencia] = useState('');
    const [notas, setNotas] = useState('');
    const [procesando, setProcesando] = useState(false);

    // Retenciones al pagar (IVA tardío para SPE si 0% + ISLR universal para toda empresa)
    const [emitirRetIvaPct, setEmitirRetIvaPct] = useState(0);
    const [aplicarIslrEnPago, setAplicarIslrEnPago] = useState(false);
    const [conceptosIslr, setConceptosIslr] = useState([]);
    const [islrConceptoId, setIslrConceptoId] = useState('');
    const [islrBaseBs, setIslrBaseBs] = useState('');
    const [simulacionIslr, setSimulacionIslr] = useState(null);
    const [simulandoIslr, setSimulandoIslr] = useState(false);
    const simIslrSeqRef = useRef(0);

    // Historial abonos
    const [historialCuenta, setHistorialCuenta] = useState(null);
    const [abonos, setAbonos] = useState([]);
    const [cargandoHistorial, setCargandoHistorial] = useState(false);

    const getAuthHeaders = (json = true) => {
        const h = { 'Authorization': `Bearer ${localStorage.getItem('token')}` };
        if (json) h['Content-Type'] = 'application/json';
        return h;
    };

    const cargarCuentas = async () => {
        try {
            setLoading(true);
            const res = await fetch(`${API_URL}/Pagos/cxp/pendientes?empresaId=${empresaId}&estadoFiltro=${estadoFiltro}`, {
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
    }, [empresaId, estadoFiltro]);

    const consultarTasaBcvPorFecha = async (fechaIso) => {
        if (!fechaIso || empresaId <= 0) return null;
        try {
            const params = new URLSearchParams({ fecha: fechaIso, empresaId: String(empresaId) });
            const res = await fetch(`${API_URL}/TasaDeCambio/por-fecha?${params.toString()}`, {
                headers: getAuthHeaders(false)
            });
            const d = await res.json().catch(() => null);
            if (!res.ok) {
                return {
                    encontrada: false,
                    esFechaExacta: false,
                    fechaConsultada: fechaIso,
                    valorTasa: 0,
                    mensaje: d?.message || 'No se pudo consultar la tasa BCV.'
                };
            }
            return d;
        } catch {
            return {
                encontrada: false,
                esFechaExacta: false,
                fechaConsultada: fechaIso,
                valorTasa: 0,
                mensaje: 'Error de conexión consultando tasa BCV.'
            };
        }
    };

    const sincronizarTasaPagoPorFecha = async (fechaIso, saldoUsdRef = null, forzarActualizarMonto = false) => {
        if (!fechaIso || empresaId <= 0) return null;
        const seq = ++tasaReqSeqRef.current;
        setCargandoTasaBcv(true);
        setAvisoImportBcv('');
        const res = await consultarTasaBcvPorFecha(fechaIso);
        if (seq !== tasaReqSeqRef.current) return null;
        setCargandoTasaBcv(false);
        setInfoTasaBcv(res);
        if (res?.encontrada && num(res.valorTasa) > 0) {
            const nuevaTasaStr = num(res.valorTasa).toFixed(4);
            setTasaPago(nuevaTasaStr);
            if (forzarActualizarMonto && saldoUsdRef != null && monedaPago === 'VES') {
                setMontoPago(round2(num(saldoUsdRef) * num(res.valorTasa)).toFixed(2));
            }
        }
        return res;
    };

    const importarBcvDeFechaPago = async (fechaIso) => {
        if (!fechaIso || empresaId <= 0) return;
        setImportandoBcv(true);
        setAvisoImportBcv('');
        try {
            const params = new URLSearchParams({
                desde: fechaIso,
                hasta: fechaIso,
                empresaId: String(empresaId)
            });
            const res = await fetch(`${API_URL}/TasaDeCambio/importar-historico-bcv?${params.toString()}`, {
                method: 'POST',
                headers: getAuthHeaders(true),
                body: JSON.stringify({ desde: fechaIso, hasta: fechaIso })
            });
            const data = await res.json().catch(() => null);
            if (!res.ok) {
                setAvisoImportBcv('❌ ' + (data?.message || 'No se pudo importar la tasa BCV.'));
                return;
            }
            const refreshed = await sincronizarTasaPagoPorFecha(
                fechaIso,
                seleccionada?.saldoRestanteUSD,
                !montoEditadoManual && monedaPago === 'VES'
            );
            if ((data?.guardadas ?? 0) === 0 && !refreshed?.esFechaExacta) {
                setAvisoImportBcv('El histórico BCV no publicó tasa nueva para esa fecha (posible feriado o fin de semana).');
            }
        } catch {
            setAvisoImportBcv('❌ Error de conexión al importar tasa BCV.');
        } finally {
            setImportandoBcv(false);
        }
    };

    const tasaActivaModal = num(tasaPago) > 0 ? num(tasaPago) : (num(tasa) > 0 ? num(tasa) : 1);
    const tasaTabla = num(tasa) > 0 ? num(tasa) : 1;

    const ivaDocBsModal = num(seleccionada?.ivaBs);
    const retIvaNuevaBs = (!seleccionada?.retencionIva && esContribuyenteEspecial && ivaDocBsModal > 0 && num(emitirRetIvaPct) > 0)
        ? round2(ivaDocBsModal * (num(emitirRetIvaPct) / 100))
        : 0;
    const tasaDocModal = num(seleccionada?.tasaCompra) > 0 ? num(seleccionada.tasaCompra) : tasaActivaModal;
    const retIvaNuevaUsd = retIvaNuevaBs > 0 && tasaDocModal > 0 ? round2(retIvaNuevaBs / tasaDocModal) : 0;

    const conceptoIslrSel = conceptosIslr.find(x => String(x.id) === String(islrConceptoId));
    const baseIslrNum = num(islrBaseBs);

    useEffect(() => {
        if (!seleccionada || seleccionada.retencionIslr || !aplicarIslrEnPago || !islrConceptoId || baseIslrNum <= 0 || seleccionada.proveedor?.esExentoIslr) {
            setSimulacionIslr(null);
            return;
        }
        const seq = ++simIslrSeqRef.current;
        setSimulandoIslr(true);
        fetch(`${API_URL}/retenciones-islr/simular`, {
            method: 'POST',
            headers: getAuthHeaders(true),
            body: JSON.stringify({
                empresaId,
                fechaOperacion: fechaPago ? `${fechaPago}T12:00:00` : null,
                compraId: seleccionada.compraId || null,
                gastoId: seleccionada.gastoId || null,
                codigoProv: seleccionada.proveedor?.codigoProv || null,
                conceptoOperacionalId: Number(islrConceptoId),
                montoOperacionBs: baseIslrNum,
                tasaBcvOperacion: tasaActivaModal
            })
        })
            .then(r => (r.ok ? r.json() : null))
            .then(d => {
                if (seq === simIslrSeqRef.current) setSimulacionIslr(d);
            })
            .catch(() => {
                if (seq === simIslrSeqRef.current) setSimulacionIslr(null);
            })
            .finally(() => {
                if (seq === simIslrSeqRef.current) setSimulandoIslr(false);
            });
        // eslint-disable-next-line react-hooks/exhaustive-deps
    }, [seleccionada?.id, aplicarIslrEnPago, islrConceptoId, baseIslrNum, fechaPago, tasaActivaModal]);

    const pctIslrNueva = simulacionIslr ? num(simulacionIslr.porcentajeAplicado) : ((aplicarIslrEnPago && conceptoIslrSel) ? num(conceptoIslrSel.porcentajeRetencion) : 0);
    const retIslrNuevaBs = (!seleccionada?.retencionIslr && aplicarIslrEnPago && simulacionIslr?.debeEmitirComprobante)
        ? num(simulacionIslr.montoRetenidoBs)
        : 0;
    const retIslrNuevaUsd = retIslrNuevaBs > 0 && tasaActivaModal > 0 ? round2(retIslrNuevaBs / tasaActivaModal) : 0;
    const saldoNetoCalculadoUsd = Math.max(0, round2(num(seleccionada?.saldoRestanteUSD) - retIvaNuevaUsd - retIslrNuevaUsd));

    useEffect(() => {
        if (!seleccionada || !fechaPago) return;
        sincronizarTasaPagoPorFecha(
            fechaPago,
            saldoNetoCalculadoUsd,
            !montoEditadoManual
        );
        // eslint-disable-next-line react-hooks/exhaustive-deps
    }, [fechaPago, seleccionada?.id]);

    useEffect(() => {
        if (!seleccionada || montoEditadoManual) return;
        if (monedaPago === 'VES') {
            setMontoPago(round2(saldoNetoCalculadoUsd * tasaActivaModal).toFixed(2));
        } else {
            setMontoPago(round2(saldoNetoCalculadoUsd).toFixed(2));
        }
        // eslint-disable-next-line react-hooks/exhaustive-deps
    }, [saldoNetoCalculadoUsd, tasaActivaModal, monedaPago]);

    const abrirPago = async (c) => {
        setHistorialCuenta(null);
        setSeleccionada(c);
        setMonedaPago('VES');
        const tasaInit = num(tasaPago) > 0 ? num(tasaPago) : tasaTabla;
        setMontoPago(round2(num(c.saldoRestanteUSD) * tasaInit).toFixed(2));
        setMontoEditadoManual(false);
        setFechaPago(hoyISO);
        setCuentaBancariaId('');
        setCuentaContableId('');
        setMetodoPago('Transferencia');
        setReferencia('');
        setNotas('');
        setAvisoImportBcv('');
        setEmitirRetIvaPct(0);
        setAplicarIslrEnPago(false);
        setIslrConceptoId(c.proveedor?.conceptoIslrSugeridoId ? String(c.proveedor.conceptoIslrSugeridoId) : '');
        setIslrBaseBs(num(c.baseImponibleBs) > 0 ? round2(num(c.baseImponibleBs)).toFixed(2) : '');
        cargarBancos();
        if (!c.retencionIslr) {
            try {
                const resIslr = await fetch(`${API_URL}/conceptos-operacionales?empresaId=${empresaId}&tipo=ISLR`, { headers: getAuthHeaders(false) });
                if (resIslr.ok) {
                    const dataI = await resIslr.json();
                    setConceptosIslr(Array.isArray(dataI) ? dataI : (dataI?.$values || []));
                }
            } catch {
                setConceptosIslr([]);
            }
        }
    };

    const verHistorial = async (c) => {
        setSeleccionada(null);
        setHistorialCuenta(c);
        setCargandoHistorial(true);
        try {
            const res = await fetch(`${API_URL}/Pagos/cxp/abonos/${c.id}?empresaId=${empresaId}`, { headers: getAuthHeaders(false) });
            if (res.ok) {
                const data = await res.json();
                setAbonos(Array.isArray(data) ? data : (data?.$values || []));
            } else {
                setAbonos([]);
            }
        } catch {
            setAbonos([]);
        } finally {
            setCargandoHistorial(false);
        }
    };

    const cambiarMonedaPago = (nuevaMoneda) => {
        if (nuevaMoneda === monedaPago) return;
        const val = num(montoPago);
        if (val > 0) {
            const convertido = nuevaMoneda === 'VES'
                ? round2(val * tasaActivaModal)
                : round2(val / tasaActivaModal);
            setMontoPago(convertido.toFixed(2));
        }
        setMonedaPago(nuevaMoneda);
    };

    const handleBancoSeleccionado = (bId) => {
        setCuentaBancariaId(bId);
        const b = cuentasBancarias.find(x => String(x.id) === String(bId));
        setCuentaContableId(b?.cuentaContableId ? String(b.cuentaContableId) : '');
        if (b) {
            const monedaBanco = String(b.moneda || 'VES').toUpperCase() === 'USD' ? 'USD' : 'VES';
            cambiarMonedaPago(monedaBanco);
        } else {
            cambiarMonedaPago('VES');
        }
    };

    const handleMetodoChange = (m) => {
        setMetodoPago(m);
        const mLow = m.toLowerCase();
        if (mLow.includes('efectivo')) {
            setCuentaBancariaId('');
            setCuentaContableId('');
            if (mLow.includes('usd')) cambiarMonedaPago('USD');
            else if (mLow.includes('bs') || mLow.includes('ves')) cambiarMonedaPago('VES');
        } else if (m === 'Zelle') {
            cambiarMonedaPago('USD');
        } else if (m === 'Pago Móvil') {
            cambiarMonedaPago('VES');
        }
    };

    const aplicarSaldoTotal = () => {
        if (!seleccionada) return;
        setMontoEditadoManual(false);
        if (monedaPago === 'VES') {
            setMontoPago(round2(saldoNetoCalculadoUsd * tasaActivaModal).toFixed(2));
        } else {
            setMontoPago(round2(saldoNetoCalculadoUsd).toFixed(2));
        }
    };

    const esMetodoEfectivo = metodoPago.toLowerCase().includes('efectivo');
    const montoIngresadoNum = num(montoPago);
    const pagoEquivUsd = monedaPago === 'VES'
        ? round2(montoIngresadoNum / tasaActivaModal)
        : round2(montoIngresadoNum);
    const pagoEquivBs = monedaPago === 'VES'
        ? round2(montoIngresadoNum)
        : round2(montoIngresadoNum * tasaActivaModal);

    const registrarPago = async (e) => {
        e.preventDefault();
        const hayRetencionEnPago = retIvaNuevaBs > 0 || retIslrNuevaBs > 0;
        if (montoIngresadoNum <= 0 && !(hayRetencionEnPago && saldoNetoCalculadoUsd <= 0.005)) {
            alert('Indique un monto válido mayor a 0.');
            return;
        }
        if (tasaActivaModal <= 0) { alert('La tasa BCV debe ser mayor a 0.'); return; }
        if (montoIngresadoNum > 0 && !esMetodoEfectivo) {
            if (!cuentaBancariaId) { alert('⚠️ Debe seleccionar el Banco Emisor para métodos electrónicos.'); return; }
            if (!referencia.trim()) { alert('⚠️ El N° de Referencia bancaria es obligatorio para conciliación.'); return; }
        }
        if (!seleccionada?.retencionIslr && aplicarIslrEnPago && (!islrConceptoId || baseIslrNum <= 0)) {
            alert('⚠️ Seleccione el concepto de ISLR e indique una base imponible en Bs. mayor a cero.');
            return;
        }
        setProcesando(true);
        try {
            const dto = {
                idCuenta: seleccionada.id,
                monedaPago: monedaPago,
                montoAbonadoBs: pagoEquivBs,
                montoAbonadoMonedaBase: pagoEquivUsd,
                fechaPago: `${fechaPago}T12:00:00`,
                metodoPago: montoIngresadoNum > 0 ? metodoPago : 'Retención Fiscal',
                referencia: referencia.trim() || null,
                notas: notas.trim() || `Pago Fact. ${seleccionada.numeroFactura}`,
                cuentaContableId: (montoIngresadoNum > 0 && esMetodoEfectivo) ? (cuentaContableId ? Number(cuentaContableId) : null) : null,
                cuentaBancariaId: (montoIngresadoNum > 0 && !esMetodoEfectivo) ? Number(cuentaBancariaId) : null,
                tasaDeCambio: round4(tasaActivaModal),
                emitirRetencionIvaPorcentaje: (num(emitirRetIvaPct) > 0 && !seleccionada?.retencionIva) ? num(emitirRetIvaPct) : null,
                emitirRetencionIslrConceptoId: (aplicarIslrEnPago && islrConceptoId && !seleccionada?.retencionIslr) ? Number(islrConceptoId) : null,
                emitirRetencionIslrBaseBs: (aplicarIslrEnPago && baseIslrNum > 0 && !seleccionada?.retencionIslr) ? baseIslrNum : null,
                emitirRetencionIslrPorcentaje: (aplicarIslrEnPago && pctIslrNueva > 0 && !seleccionada?.retencionIslr) ? pctIslrNueva : null
            };
            const res = await fetch(`${API_URL}/Pagos/cxp/abono?empresaId=${empresaId}`, {
                method: 'POST',
                headers: getAuthHeaders(true),
                body: JSON.stringify(dto)
            });
            const data = await res.json().catch(() => null);
            if (res.ok) {
                alert(
                    `✅ Pago registrado: ${fmtBs(data?.montoPagadoBs ?? pagoEquivBs)} Bs. (equiv. $${fmt2(data?.montoPagadoUSD ?? pagoEquivUsd)} USD)` +
                    (data?.retencionIvaNumero ? `\n🧾 Retención IVA emitida: ${data.retencionIvaNumero}` : '') +
                    (data?.retencionIslrNumero ? `\n📑 Retención ISLR emitida: ${data.retencionIslrNumero}` : '')
                );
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

    const cuentasFiltradas = useMemo(() => {
        const q = busqueda.trim().toUpperCase();
        if (!q) return cuentas;
        return cuentas.filter((c) => [
            c.proveedor?.razonsocial,
            c.proveedor?.rif,
            c.numeroFactura,
            c.numeroControl
        ].some(val => String(val || '').toUpperCase().includes(q)));
    }, [cuentas, busqueda]);

    const resumenTabla = useMemo(() => {
        return cuentasFiltradas.reduce((acc, c) => {
            const origUsd = num(c.totalOriginalUSD);
            const saldoUsd = num(c.saldoRestanteUSD);
            const abonadoUsd = num(c.totalAbonadoUSD ?? Math.max(0, origUsd - saldoUsd));
            const origBs = num(c.totalOriginalBs) > 0 ? num(c.totalOriginalBs) : round2(origUsd * tasaTabla);
            const saldoBs = round2(saldoUsd * tasaTabla);
            const abonadoBs = num(c.totalAbonadoBs) > 0 ? num(c.totalAbonadoBs) : round2(abonadoUsd * tasaTabla);
            const vencida = c.estado === 'Pendiente' && new Date(c.fechaVencimiento) < new Date();
            acc.cantidad += 1;
            if (vencida) acc.vencidas += 1;
            acc.totalOriginalUSD += origUsd;
            acc.totalOriginalBs += origBs;
            acc.saldoPendienteUSD += saldoUsd;
            acc.saldoPendienteBs += saldoBs;
            acc.totalAbonadoUSD += abonadoUsd;
            acc.totalAbonadoBs += abonadoBs;
            return acc;
        }, {
            cantidad: 0, vencidas: 0,
            totalOriginalUSD: 0, totalOriginalBs: 0,
            saldoPendienteUSD: 0, saldoPendienteBs: 0,
            totalAbonadoUSD: 0, totalAbonadoBs: 0
        });
    }, [cuentasFiltradas, tasaTabla]);

    const tituloReporte = estadoFiltro === 'PAGADAS'
        ? 'REPORTE DE CUENTAS POR PAGAR PAGADAS (PROVEEDORES)'
        : estadoFiltro === 'TODAS'
            ? 'REPORTE GENERAL DE CUENTAS POR PAGAR (PENDIENTES Y PAGADAS)'
            : 'REPORTE DE CUENTAS POR PAGAR PENDIENTES (PROVEEDORES)';

    const exportarExcel = () => {
        if (!cuentasFiltradas.length) { alert('No hay cuentas en el filtro actual para exportar.'); return; }
        const filas = cuentasFiltradas.map((c) => {
            const origUsd = num(c.totalOriginalUSD);
            const saldoUsd = num(c.saldoRestanteUSD);
            const origBs = num(c.totalOriginalBs) > 0 ? num(c.totalOriginalBs) : round2(origUsd * tasaTabla);
            const saldoBs = round2(saldoUsd * tasaTabla);
            const abonadoUsd = num(c.totalAbonadoUSD ?? Math.max(0, origUsd - saldoUsd));
            const abonadoBs = num(c.totalAbonadoBs) > 0 ? num(c.totalAbonadoBs) : round2(abonadoUsd * tasaTabla);
            return {
                Proveedor: c.proveedor?.razonsocial || 'Proveedor',
                RIF: c.proveedor?.rif || '',
                Factura: c.numeroFactura || `#${c.compraId || c.id}`,
                Control: c.numeroControl || '',
                FechaCompra: c.fechaCompra ? new Date(c.fechaCompra).toLocaleDateString('es-VE') : '',
                Vencimiento: c.fechaVencimiento ? new Date(c.fechaVencimiento).toLocaleDateString('es-VE') : '',
                Estado: c.estado,
                TotalBs: Number(origBs.toFixed(2)),
                TotalUSD: Number(origUsd.toFixed(2)),
                AbonadoBs: Number(abonadoBs.toFixed(2)),
                AbonadoUSD: Number(abonadoUsd.toFixed(2)),
                SaldoBs: Number(saldoBs.toFixed(2)),
                SaldoUSD: Number(saldoUsd.toFixed(2)),
                CantidadPagos: Number(c.cantidadAbonos || 0)
            };
        });
        const resumen = [
            { Concepto: 'Empresa', Valor: empresaActiva?.razonSocial || empresaActiva?.nombre || '' },
            { Concepto: 'RIF', Valor: empresaActiva?.rif || '' },
            { Concepto: 'Reporte', Valor: tituloReporte },
            { Concepto: 'Tasa BCV Referencia', Valor: tasaTabla },
            { Concepto: 'Cuentas', Valor: resumenTabla.cantidad },
            { Concepto: 'Total Facturado (Bs.)', Valor: round2(resumenTabla.totalOriginalBs) },
            { Concepto: 'Total Facturado ($)', Valor: round2(resumenTabla.totalOriginalUSD) },
            { Concepto: 'Total Abonado (Bs.)', Valor: round2(resumenTabla.totalAbonadoBs) },
            { Concepto: 'Total Abonado ($)', Valor: round2(resumenTabla.totalAbonadoUSD) },
            { Concepto: 'Saldo por Pagar (Bs.)', Valor: round2(resumenTabla.saldoPendienteBs) },
            { Concepto: 'Saldo por Pagar ($)', Valor: round2(resumenTabla.saldoPendienteUSD) }
        ];
        const wb = XLSX.utils.book_new();
        XLSX.utils.book_append_sheet(wb, XLSX.utils.json_to_sheet(filas), 'Cuentas_Por_Pagar');
        XLSX.utils.book_append_sheet(wb, XLSX.utils.json_to_sheet(resumen), 'Resumen');
        XLSX.writeFile(wb, `CxP_${estadoFiltro}_${hoyISO}.xlsx`);
    };

    const exportarPdf = () => {
        if (!cuentasFiltradas.length) { alert('No hay cuentas en el filtro actual para exportar.'); return; }
        const doc = new jsPDF({ orientation: 'landscape', unit: 'pt', format: 'letter' });
        doc.setFontSize(13);
        doc.setFont('helvetica', 'bold');
        doc.text(`${empresaActiva?.razonSocial || empresaActiva?.nombre || 'Empresa'} (${empresaActiva?.rif || ''})`, 36, 34);
        doc.setFontSize(10.5);
        doc.text(tituloReporte, 36, 52);
        doc.setFontSize(8.5);
        doc.setFont('helvetica', 'normal');
        doc.text(`Emitido: ${new Date().toLocaleString('es-VE')}  |  Tasa Ref: ${fmt4(tasaTabla)} Bs./$  |  Cuentas: ${resumenTabla.cantidad}`, 36, 67);

        autoTable(doc, {
            startY: 78,
            head: [['Proveedor / RIF', 'Factura / Ctrl', 'Vencimiento', 'Estado', 'Total (Bs.)', 'Total ($)', 'Abonado (Bs.)', 'Saldo (Bs.)', 'Saldo ($)']],
            body: cuentasFiltradas.map((c) => {
                const origUsd = num(c.totalOriginalUSD);
                const saldoUsd = num(c.saldoRestanteUSD);
                const origBs = num(c.totalOriginalBs) > 0 ? num(c.totalOriginalBs) : round2(origUsd * tasaTabla);
                const saldoBs = round2(saldoUsd * tasaTabla);
                const abonadoUsd = num(c.totalAbonadoUSD ?? Math.max(0, origUsd - saldoUsd));
                const abonadoBs = num(c.totalAbonadoBs) > 0 ? num(c.totalAbonadoBs) : round2(abonadoUsd * tasaTabla);
                return [
                    `${c.proveedor?.razonsocial || 'Proveedor'}\n${c.proveedor?.rif || ''}`,
                    `${c.numeroFactura || `#${c.compraId || c.id}`}\nCtrl: ${c.numeroControl || 'N/A'}`,
                    new Date(c.fechaVencimiento).toLocaleDateString('es-VE'),
                    c.estado,
                    `${fmtBs(origBs)} Bs.`,
                    `$${fmt2(origUsd)}`,
                    `${fmtBs(abonadoBs)} Bs.`,
                    `${fmtBs(saldoBs)} Bs.`,
                    `$${fmt2(saldoUsd)}`
                ];
            }),
            foot: [[
                'TOTALES', '', '', `${resumenTabla.cantidad} reg.`,
                `${fmtBs(resumenTabla.totalOriginalBs)} Bs.`,
                `$${fmt2(resumenTabla.totalOriginalUSD)}`,
                `${fmtBs(resumenTabla.totalAbonadoBs)} Bs.`,
                `${fmtBs(resumenTabla.saldoPendienteBs)} Bs.`,
                `$${fmt2(resumenTabla.saldoPendienteUSD)}`
            ]],
            styles: { fontSize: 7.5, cellPadding: 3 },
            headStyles: { fillColor: [30, 41, 59] },
            footStyles: { fillColor: [241, 245, 249], textColor: [15, 23, 42], fontStyle: 'bold' }
        });
        doc.save(`CxP_${estadoFiltro}_${hoyISO}.pdf`);
    };

    const imprimirReporte = () => {
        if (!cuentasFiltradas.length) { alert('No hay cuentas en el filtro actual para imprimir.'); return; }
        const rowsHtml = cuentasFiltradas.map((c) => {
            const origUsd = num(c.totalOriginalUSD);
            const saldoUsd = num(c.saldoRestanteUSD);
            const origBs = num(c.totalOriginalBs) > 0 ? num(c.totalOriginalBs) : round2(origUsd * tasaTabla);
            const saldoBs = round2(saldoUsd * tasaTabla);
            const abonadoUsd = num(c.totalAbonadoUSD ?? Math.max(0, origUsd - saldoUsd));
            const abonadoBs = num(c.totalAbonadoBs) > 0 ? num(c.totalAbonadoBs) : round2(abonadoUsd * tasaTabla);
            return `<tr>
                <td><b>${escHtml(c.proveedor?.razonsocial || 'Proveedor')}</b><br><small>${escHtml(c.proveedor?.rif || '')}</small></td>
                <td>${escHtml(c.numeroFactura || `#${c.compraId || c.id}`)}<br><small>Ctrl: ${escHtml(c.numeroControl || 'N/A')}</small></td>
                <td>${new Date(c.fechaVencimiento).toLocaleDateString('es-VE')}</td>
                <td>${escHtml(c.estado)}</td>
                <td style="text-align:right">${fmtBs(origBs)} Bs.<br><small>$${fmt2(origUsd)}</small></td>
                <td style="text-align:right;color:#15803d">${fmtBs(abonadoBs)} Bs.<br><small>$${fmt2(abonadoUsd)}</small></td>
                <td style="text-align:right;font-weight:bold;color:${saldoUsd > 0.005 ? '#b91c1c' : '#15803d'}">${fmtBs(saldoBs)} Bs.<br><small>$${fmt2(saldoUsd)}</small></td>
            </tr>`;
        }).join('');

        const html = `<!DOCTYPE html><html><head><meta charset="utf-8"><title>${escHtml(tituloReporte)}</title>
        <style>
            @page { size: letter landscape; margin: 10mm; }
            body { font-family: Arial, sans-serif; font-size: 10.5px; color: #0f172a; margin: 0; }
            .hdr { border-bottom: 2px solid #1e293b; padding-bottom: 6px; margin-bottom: 10px; }
            table { width: 100%; border-collapse: collapse; }
            th, td { border: 1px solid #cbd5e1; padding: 5px 6px; vertical-align: top; }
            th { background: #1e293b; color: #fff; text-align: left; }
            tfoot td { background: #f1f5f9; font-weight: bold; }
        </style></head><body>
            <div class="hdr">
                <div style="font-weight:bold;">${escHtml(empresaActiva?.razonSocial || empresaActiva?.nombre || '')} · RIF: ${escHtml(empresaActiva?.rif || '')}</div>
                <h2 style="margin:4px 0;">${escHtml(tituloReporte)}</h2>
                <div>Impreso: ${new Date().toLocaleString('es-VE')} · Tasa Ref: ${fmt4(tasaTabla)} Bs./$ · Cuentas: ${resumenTabla.cantidad}</div>
            </div>
            <table>
                <thead><tr><th>Proveedor</th><th>Documento</th><th>Vencimiento</th><th>Estado</th><th style="text-align:right">Total (Bs. / $)</th><th style="text-align:right">Abonado (Bs. / $)</th><th style="text-align:right">Saldo (Bs. / $)</th></tr></thead>
                <tbody>${rowsHtml}</tbody>
                <tfoot><tr>
                    <td colspan="4">TOTALES (${resumenTabla.cantidad} cuentas)</td>
                    <td style="text-align:right">${fmtBs(resumenTabla.totalOriginalBs)} Bs. ($${fmt2(resumenTabla.totalOriginalUSD)})</td>
                    <td style="text-align:right">${fmtBs(resumenTabla.totalAbonadoBs)} Bs. ($${fmt2(resumenTabla.totalAbonadoUSD)})</td>
                    <td style="text-align:right">${fmtBs(resumenTabla.saldoPendienteBs)} Bs. ($${fmt2(resumenTabla.saldoPendienteUSD)})</td>
                </tr></tfoot>
            </table>
        </body></html>`;
        imprimirHtmlEnIframe(html);
    };

    const imprimirHistorialPagos = () => {
        if (!historialCuenta) return;
        const rowsHtml = (abonos || []).map((a) => `<tr>
            <td>${new Date(a.fechaAbono).toLocaleDateString('es-VE')}</td>
            <td>${escHtml(a.metodoPago)}${a.bancoNombre ? ` · ${escHtml(a.bancoNombre)}` : ''}</td>
            <td>${escHtml(a.referencia || '—')}</td>
            <td style="text-align:right;font-weight:bold">${fmtBs(a.montoAbonadoBs)} Bs.</td>
            <td style="text-align:right">$${fmt2(a.montoAbonadoMonedaBase)}</td>
            <td style="text-align:right">${num(a.tasaDeCambio) > 0 ? fmt4(a.tasaDeCambio) : '—'}</td>
            <td>${a.asientoContableId ? `#${a.asientoContableId}` : '—'}</td>
        </tr>`).join('');
        const html = `<!DOCTYPE html><html><head><meta charset="utf-8"><title>Pagos Fact. ${escHtml(historialCuenta.numeroFactura)}</title>
        <style>
            @page { size: letter portrait; margin: 12mm; }
            body { font-family: Arial, sans-serif; font-size: 11px; color: #0f172a; }
            table { width: 100%; border-collapse: collapse; margin-top: 10px; }
            th, td { border: 1px solid #cbd5e1; padding: 5px 6px; }
            th { background: #1e293b; color: #fff; text-align: left; }
        </style></head><body>
            <h3>HISTORIAL DE PAGOS A PROVEEDOR — FACT. ${escHtml(historialCuenta.numeroFactura || `#${historialCuenta.id}`)}</h3>
            <div><b>Proveedor:</b> ${escHtml(historialCuenta.proveedor?.razonsocial || '')} (${escHtml(historialCuenta.proveedor?.rif || '')})</div>
            <div><b>Saldo pendiente:</b> ${fmtBs(num(historialCuenta.saldoRestanteUSD) * tasaTabla)} Bs. ($${fmt2(historialCuenta.saldoRestanteUSD)} USD) · <b>Impreso:</b> ${new Date().toLocaleString('es-VE')}</div>
            <table>
                <thead><tr><th>Fecha</th><th>Método / Banco</th><th>Referencia</th><th style="text-align:right">Monto (Bs.)</th><th style="text-align:right">Equiv. ($)</th><th style="text-align:right">Tasa BCV</th><th>Asiento</th></tr></thead>
                <tbody>${rowsHtml || '<tr><td colspan="7" style="text-align:center">Sin pagos registrados.</td></tr>'}</tbody>
            </table>
        </body></html>`;
        imprimirHtmlEnIframe(html);
    };

    return (
        <div className="modulo-container">
            {/* Encabezado */}
            <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', flexWrap: 'wrap', gap: '10px', marginBottom: '14px' }}>
                <div>
                    <h2 style={{ margin: 0 }}>💳 Cuentas por Pagar (Proveedores)</h2>
                    <small style={{ color: '#64748b' }}>
                        {empresaActiva?.razonSocial || empresaActiva?.nombre || ''} · Tasa BCV ref.: <strong>{fmt4(tasaTabla)} Bs./$</strong>
                    </small>
                </div>
                <div style={{ display: 'flex', gap: '6px', flexWrap: 'wrap' }}>
                    {[
                        ['PENDIENTES', '⏳ Pendientes'],
                        ['PAGADAS', '✅ Pagadas'],
                        ['TODAS', '📋 Todas']
                    ].map(([val, lbl]) => (
                        <button
                            key={val}
                            type="button"
                            onClick={() => setEstadoFiltro(val)}
                            className={estadoFiltro === val ? 'btn-primary' : 'btn-secondary'}
                            style={{ padding: '6px 12px', fontSize: '0.82rem' }}
                        >
                            {lbl}
                        </button>
                    ))}
                    <button onClick={cargarCuentas} className="btn-primary" style={{ background: '#475569', padding: '6px 12px', fontSize: '0.82rem' }}>🔄 Actualizar</button>
                </div>
            </div>

            {/* Tarjetas KPI con preferencia en Bolívares */}
            <div style={{ display: 'grid', gridTemplateColumns: 'repeat(auto-fit, minmax(200px, 1fr))', gap: '10px', marginBottom: '14px' }}>
                <div style={{ background: '#fef2f2', border: '1px solid #fecaca', borderRadius: '10px', padding: '12px 14px' }}>
                    <div style={{ fontSize: '0.76rem', color: '#991b1b', fontWeight: 700 }}>SALDO PENDIENTE POR PAGAR</div>
                    <div style={{ fontSize: '1.25rem', fontWeight: 800, color: '#b91c1c', marginTop: '2px' }}>
                        {fmtBs(resumenTabla.saldoPendienteBs)} Bs.
                    </div>
                    <div style={{ fontSize: '0.8rem', color: '#475569' }}>
                        Equiv.: <strong>${fmt2(resumenTabla.saldoPendienteUSD)} USD</strong>
                    </div>
                </div>
                <div style={{ background: '#f0fdf4', border: '1px solid #bbf7d0', borderRadius: '10px', padding: '12px 14px' }}>
                    <div style={{ fontSize: '0.76rem', color: '#166534', fontWeight: 700 }}>TOTAL ABONADO / PAGADO</div>
                    <div style={{ fontSize: '1.25rem', fontWeight: 800, color: '#15803d', marginTop: '2px' }}>
                        {fmtBs(resumenTabla.totalAbonadoBs)} Bs.
                    </div>
                    <div style={{ fontSize: '0.8rem', color: '#475569' }}>
                        Equiv.: <strong>${fmt2(resumenTabla.totalAbonadoUSD)} USD</strong>
                    </div>
                </div>
                <div style={{ background: '#f8fafc', border: '1px solid #cbd5e1', borderRadius: '10px', padding: '12px 14px' }}>
                    <div style={{ fontSize: '0.76rem', color: '#475569', fontWeight: 700 }}>FACTURAS EN CONSULTA</div>
                    <div style={{ fontSize: '1.25rem', fontWeight: 800, color: '#0f172a', marginTop: '2px' }}>
                        {resumenTabla.cantidad} {resumenTabla.cantidad === 1 ? 'documento' : 'documentos'}
                    </div>
                    <div style={{ fontSize: '0.8rem', color: resumenTabla.vencidas > 0 ? '#dc2626' : '#16a34a', fontWeight: 600 }}>
                        {resumenTabla.vencidas > 0 ? `⚠️ ${resumenTabla.vencidas} vencida(s)` : '✓ Al día por vencimiento'}
                    </div>
                </div>
            </div>

            {/* Buscador + Botones de Reporte (Imprimir / PDF / Excel) */}
            <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', flexWrap: 'wrap', gap: '10px', padding: '10px 12px', background: '#f8fafc', border: '1px solid #cbd5e1', borderRadius: '8px', marginBottom: '12px' }}>
                <input
                    type="text"
                    value={busqueda}
                    onChange={(e) => setBusqueda(e.target.value)}
                    placeholder="🔍 Buscar por Proveedor, RIF, N° Factura o N° Control..."
                    style={{ flex: '1 1 260px', maxWidth: '420px', padding: '7px 11px', borderRadius: '6px', border: '1px solid #94a3b8' }}
                />
                <div style={{ display: 'flex', gap: '6px', flexWrap: 'wrap' }}>
                    <button type="button" onClick={imprimirReporte} style={{ background: '#334155', color: '#fff', border: 'none', borderRadius: '6px', padding: '7px 12px', fontSize: '0.8rem', fontWeight: 700, cursor: 'pointer' }}>
                        🖨️ Imprimir
                    </button>
                    <button type="button" onClick={exportarPdf} style={{ background: '#dc2626', color: '#fff', border: 'none', borderRadius: '6px', padding: '7px 12px', fontSize: '0.8rem', fontWeight: 700, cursor: 'pointer' }}>
                        📄 PDF
                    </button>
                    <button type="button" onClick={exportarExcel} style={{ background: '#16a34a', color: '#fff', border: 'none', borderRadius: '6px', padding: '7px 12px', fontSize: '0.8rem', fontWeight: 700, cursor: 'pointer' }}>
                        📊 Excel
                    </button>
                </div>
            </div>

            {loading ? <p>Cargando cuentas por pagar...</p> : (
                <div style={{ overflowX: 'auto' }}>
                    <table>
                        <thead>
                            <tr>
                                <th>Proveedor</th>
                                <th>Factura / Control</th>
                                <th>Vencimiento</th>
                                <th style={{ textAlign: 'right' }}>Total (Bs. / $)</th>
                                <th style={{ textAlign: 'right' }}>Saldo por Pagar (Bs.)</th>
                                <th style={{ textAlign: 'right' }}>Equiv. ($)</th>
                                <th>Estado</th>
                                <th>Acciones</th>
                            </tr>
                        </thead>
                        <tbody>
                            {cuentasFiltradas.length === 0 ? (
                                <tr><td colSpan="8" style={{ textAlign: 'center', padding: '20px', color: '#64748b' }}>No hay cuentas por pagar para este filtro.</td></tr>
                            ) : cuentasFiltradas.map((c) => {
                                const vencida = c.estado === 'Pendiente' && new Date(c.fechaVencimiento) < new Date();
                                const origBs = num(c.totalOriginalBs) > 0 ? num(c.totalOriginalBs) : round2(num(c.totalOriginalUSD) * tasaTabla);
                                const saldoBs = round2(num(c.saldoRestanteUSD) * tasaTabla);
                                return (
                                    <tr key={c.id}>
                                        <td>
                                            <strong>{c.proveedor?.razonsocial || 'Proveedor'}</strong><br />
                                            <small style={{ color: '#64748b', fontFamily: 'monospace' }}>{c.proveedor?.rif || ''}</small>
                                        </td>
                                        <td>
                                            <span style={{
                                                fontSize: '0.68rem', fontWeight: 700, padding: '1px 6px', borderRadius: '4px', marginRight: '5px',
                                                background: c.origenDocumento === 'GASTO' ? '#fef3c7' : '#dcfce7',
                                                color: c.origenDocumento === 'GASTO' ? '#92400e' : '#166534'
                                            }}>
                                                {c.origenDocumento === 'GASTO' ? 'GASTO' : 'FACTURA'}
                                            </span>
                                            <strong>{c.numeroFactura || `#${c.compraId || c.gastoId}`}</strong><br />
                                            <small style={{ color: '#64748b', fontFamily: 'monospace' }}>Ctrl: {c.numeroControl || 'N/A'}</small>
                                            {c.retencionIva && (
                                                <div style={{ marginTop: '3px', display: 'flex', alignItems: 'center', gap: '4px', flexWrap: 'wrap' }}>
                                                    <span style={{ background: '#fdf2f8', color: '#be185d', border: '1px solid #fbcfe8', borderRadius: '4px', padding: '1px 5px', fontSize: '0.7rem', fontWeight: 700 }}>
                                                        Ret. IVA {c.retencionIva.porcentajeRetencion}% ({fmtBs(c.retencionIva.montoRetenidoBs)} Bs.)
                                                    </span>
                                                    <button type="button" onClick={() => descargarComprobanteRetencionIvaPdf(c.retencionIva, empresaActiva, { proveedor: c.proveedor, fechaCompra: c.fechaCompra, numeroFactura: c.numeroFactura, numeroControl: c.numeroControl })} title="Descargar PDF Ret. IVA" style={{ background: '#be185d', color: '#fff', border: 'none', borderRadius: '4px', padding: '1px 5px', fontSize: '0.68rem', cursor: 'pointer', fontWeight: 700 }}>📄</button>
                                                    <button type="button" onClick={() => imprimirComprobanteRetencionIva(c.retencionIva, empresaActiva, { proveedor: c.proveedor, fechaCompra: c.fechaCompra, numeroFactura: c.numeroFactura, numeroControl: c.numeroControl })} title="Imprimir Ret. IVA" style={{ background: '#334155', color: '#fff', border: 'none', borderRadius: '4px', padding: '1px 5px', fontSize: '0.68rem', cursor: 'pointer' }}>🖨️</button>
                                                </div>
                                            )}
                                            {c.retencionIslr && (
                                                <div style={{ marginTop: '2px' }}>
                                                    <span style={{ background: '#eff6ff', color: '#1d4ed8', border: '1px solid #bfdbfe', borderRadius: '4px', padding: '1px 5px', fontSize: '0.7rem', fontWeight: 700 }}>
                                                        Ret. ISLR {c.retencionIslr.numeroComprobante} ({fmtBs(c.retencionIslr.montoRetenidoBs)} Bs.)
                                                    </span>
                                                </div>
                                            )}
                                        </td>
                                        <td style={{ color: vencida ? '#dc2626' : undefined, fontWeight: vencida ? 'bold' : undefined }}>
                                            {new Date(c.fechaVencimiento).toLocaleDateString('es-VE')}
                                            {vencida && <div style={{ fontSize: '0.7rem', color: '#dc2626' }}>Vencida</div>}
                                        </td>
                                        <td style={{ textAlign: 'right' }}>
                                            <span style={{ fontWeight: 600 }}>{fmtBs(origBs)} Bs.</span>
                                            <div style={{ fontSize: '0.75rem', color: '#64748b' }}>${fmt2(c.totalOriginalUSD)} USD</div>
                                        </td>
                                        <td style={{ textAlign: 'right', fontWeight: 'bold', color: c.saldoRestanteUSD > 0.005 ? '#dc2626' : '#16a34a' }}>
                                            {fmtBs(saldoBs)} Bs.
                                            {num(c.totalAbonadoBs) > 0.005 && (
                                                <div style={{ fontSize: '0.72rem', color: '#15803d', fontWeight: 600 }}>Abonado: {fmtBs(c.totalAbonadoBs)} Bs.</div>
                                            )}
                                        </td>
                                        <td style={{ textAlign: 'right', color: '#0f766e', fontWeight: 600 }}>
                                            ${fmt2(c.saldoRestanteUSD)}
                                        </td>
                                        <td>
                                            <span style={{
                                                padding: '2px 8px', borderRadius: '4px', fontSize: '0.76rem', fontWeight: 'bold',
                                                background: c.estado === 'Pagada' ? '#dcfce7' : '#fef3c7',
                                                color: c.estado === 'Pagada' ? '#166534' : '#92400e'
                                            }}>
                                                {c.estado}
                                            </span>
                                        </td>
                                        <td style={{ whiteSpace: 'nowrap' }}>
                                            <div style={{ display: 'flex', gap: '6px' }}>
                                                {c.saldoRestanteUSD > 0.005 && (
                                                    <button onClick={() => abrirPago(c)} className="btn-primary" style={{ padding: '5px 10px', fontSize: '0.78rem' }}>
                                                        💸 Pagar
                                                    </button>
                                                )}
                                                <button onClick={() => verHistorial(c)} className="btn-secondary" style={{ padding: '5px 8px', fontSize: '0.78rem' }} title="Ver historial de pagos">
                                                    📜 ({c.cantidadAbonos || 0})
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

            {/* Modal Registrar Pago a Proveedor (Preferencia Bs. + Tasa BCV por Fecha) */}
            {seleccionada && (
                <div className="modal-overlay" style={{ padding: '16px', zIndex: 1000 }}>
                    <div className="modulo-container" style={{ width: '540px', maxWidth: '96vw', maxHeight: '92vh', overflowY: 'auto', padding: 0, borderRadius: '14px' }}>
                        <div style={{ background: '#0f172a', color: '#fff', padding: '14px 18px', display: 'flex', justifyContent: 'space-between', alignItems: 'center', gap: '8px', flexWrap: 'wrap' }}>
                            <h3 style={{ margin: 0, fontSize: '1.02rem' }}>💸 Registrar Pago a Proveedor</h3>
                            <div style={{ display: 'flex', gap: '6px', alignItems: 'center' }}>
                                <button
                                    type="button"
                                    onClick={() => verHistorial(seleccionada)}
                                    style={{ background: '#334155', color: '#e2e8f0', border: '1px solid #475569', borderRadius: '6px', padding: '4px 9px', fontSize: '0.75rem', fontWeight: 700, cursor: 'pointer' }}
                                >
                                    📜 Ver Pagos ({seleccionada.cantidadAbonos || 0})
                                </button>
                                <button type="button" onClick={() => setSeleccionada(null)} style={{ background: 'transparent', border: 'none', color: '#cbd5e1', fontSize: '1.1rem', cursor: 'pointer', fontWeight: 700 }}>✕</button>
                            </div>
                        </div>

                        <div style={{ padding: '16px 18px' }}>
                            <div style={{ background: '#f8fafc', border: '1px solid #cbd5e1', borderRadius: '8px', padding: '10px 12px', marginBottom: '12px' }}>
                                <div style={{ fontWeight: 700, color: '#0f172a' }}>{seleccionada.proveedor?.razonsocial} · {seleccionada.origenDocumento === 'GASTO' ? 'Gasto' : 'Fact.'} {seleccionada.numeroFactura}</div>
                                <div style={{ fontSize: '0.84rem', marginTop: '4px', display: 'flex', justifyContent: 'space-between', flexWrap: 'wrap', gap: '6px' }}>
                                    <span>Saldo neto pendiente en Bs.: <strong style={{ color: '#dc2626', fontSize: '0.96rem' }}>{fmtBs(saldoNetoCalculadoUsd * tasaActivaModal)} Bs.</strong></span>
                                    <span style={{ color: '#0f766e' }}>Equiv.: <strong>${fmt2(saldoNetoCalculadoUsd)} USD</strong></span>
                                </div>
                            </div>

                            {/* Estado de Retenciones IVA (SPE) & ISLR (Universal) */}
                            <div style={{ display: 'grid', gap: '8px', marginBottom: '12px' }}>
                                {seleccionada.retencionIva ? (
                                    <div style={{ background: '#fdf2f8', border: '1px solid #f472b6', borderRadius: '8px', padding: '8px 10px', fontSize: '0.78rem', color: '#831843', display: 'flex', justifyContent: 'space-between', alignItems: 'center', flexWrap: 'wrap', gap: '6px' }}>
                                        <div>
                                            🔒 <strong>Retención IVA ya emitida ({seleccionada.retencionIva.porcentajeRetencion}%):</strong> Nº {seleccionada.retencionIva.numeroComprobante} · <strong>{fmtBs(seleccionada.retencionIva.montoRetenidoBs)} Bs.</strong> (no retener dos veces)
                                        </div>
                                        <div style={{ display: 'flex', gap: '4px' }}>
                                            <button type="button" onClick={() => descargarComprobanteRetencionIvaPdf(seleccionada.retencionIva, empresaActiva, { proveedor: seleccionada.proveedor, fechaCompra: seleccionada.fechaCompra, numeroFactura: seleccionada.numeroFactura, numeroControl: seleccionada.numeroControl })} style={{ background: '#be185d', color: '#fff', border: 'none', borderRadius: '4px', padding: '3px 7px', fontSize: '0.72rem', fontWeight: 700, cursor: 'pointer' }}>📄 PDF</button>
                                            <button type="button" onClick={() => imprimirComprobanteRetencionIva(seleccionada.retencionIva, empresaActiva, { proveedor: seleccionada.proveedor, fechaCompra: seleccionada.fechaCompra, numeroFactura: seleccionada.numeroFactura, numeroControl: seleccionada.numeroControl })} style={{ background: '#334155', color: '#fff', border: 'none', borderRadius: '4px', padding: '3px 7px', fontSize: '0.72rem', fontWeight: 700, cursor: 'pointer' }}>🖨️</button>
                                        </div>
                                    </div>
                                ) : esContribuyenteEspecial && ivaDocBsModal > 0 ? (
                                    <div style={{ background: '#fff1f2', border: '1px solid #fda4af', borderRadius: '8px', padding: '8px 10px', fontSize: '0.78rem' }}>
                                        <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', gap: '8px', flexWrap: 'wrap' }}>
                                            <label style={{ fontWeight: 700, color: '#9f1239' }}>Aplicar Retención IVA (IVA Doc: {fmtBs(ivaDocBsModal)} Bs.):</label>
                                            <select value={emitirRetIvaPct} onChange={(e) => { setMontoEditadoManual(false); setEmitirRetIvaPct(Number(e.target.value)); }} style={{ padding: '4px 8px', borderRadius: '5px', border: '1px solid #fb7185', fontWeight: 700 }}>
                                                <option value={0}>0% — No retener ahora</option>
                                                <option value={75}>75% — Emitir y descontar</option>
                                                <option value={100}>100% — Emitir y descontar</option>
                                            </select>
                                        </div>
                                        {retIvaNuevaBs > 0 && (
                                            <div style={{ marginTop: '4px', color: '#9f1239', fontWeight: 700 }}>
                                                Descuento Ret. IVA: -{fmtBs(retIvaNuevaBs)} Bs. (-${fmt2(retIvaNuevaUsd)} USD)
                                            </div>
                                        )}
                                    </div>
                                ) : null}

                                {seleccionada.retencionIslr ? (
                                    <div style={{ background: '#eff6ff', border: '1px solid #60a5fa', borderRadius: '8px', padding: '8px 10px', fontSize: '0.78rem', color: '#1e3a8a' }}>
                                        🔒 <strong>Retención ISLR emitida:</strong> Nº {seleccionada.retencionIslr.numeroComprobante} (Cód. {seleccionada.retencionIslr.codigoConcepto || '—'} · {num(seleccionada.retencionIslr.porcentajeRetencion)}%) = <strong>{fmtBs(seleccionada.retencionIslr.montoRetenidoBs)} Bs.</strong> (no retener dos veces)
                                    </div>
                                ) : seleccionada.proveedor?.esExentoIslr ? (
                                    <div style={{ background: '#fef3c7', border: '1px solid #f59e0b', borderRadius: '8px', padding: '8px 10px', fontSize: '0.78rem', color: '#92400e' }}>
                                        🛡️ <strong>Proveedor Exento de ISLR:</strong> no corresponde practicar retención de Impuesto sobre la Renta.
                                    </div>
                                ) : (
                                    <div style={{ background: '#f8fafc', border: '1px solid #cbd5e1', borderRadius: '8px', padding: '8px 10px', fontSize: '0.78rem' }}>
                                        <label style={{ display: 'flex', alignItems: 'center', gap: '6px', cursor: 'pointer', fontWeight: 700, color: '#1e40af' }}>
                                            <input type="checkbox" checked={aplicarIslrEnPago} onChange={(e) => { setMontoEditadoManual(false); setAplicarIslrEnPago(e.target.checked); }} />
                                            📑 Aplicar Retención de ISLR en este pago (hecho generador = fecha y tasa BCV de pago)
                                        </label>
                                        {aplicarIslrEnPago && (
                                            <div style={{ display: 'grid', gap: '6px', marginTop: '8px' }}>
                                                <select value={islrConceptoId} onChange={(e) => { setMontoEditadoManual(false); setIslrConceptoId(e.target.value); }} style={{ padding: '5px 8px', borderRadius: '5px', border: '1px solid #93c5fd', fontSize: '0.78rem' }}>
                                                    <option value="">Seleccione concepto ISLR…</option>
                                                    {conceptosIslr.map(ci => {
                                                        const esSugerido = String(seleccionada.proveedor?.conceptoIslrSugeridoId || '') === String(ci.id);
                                                        return (
                                                            <option key={ci.id} value={ci.id}>
                                                                {esSugerido ? '⭐ ' : ''}{ci.codigoInterno ? `${ci.codigoInterno} · ` : ''}[{ci.codigoSeniat || 'S/C'}] {ci.nombreConcepto} ({ci.esTarifa2 ? 'Tarifa 2' : `${ci.porcentajeRetencion}%`}{ci.aplicaSustraendo ? ` · Sustr. ${fmtBs(ci.montoSustraendoBs)}` : ''})
                                                            </option>
                                                        );
                                                    })}
                                                </select>
                                                <div style={{ display: 'grid', gridTemplateColumns: '1fr 1fr', gap: '8px', alignItems: 'center' }}>
                                                    <div>
                                                        <label style={{ fontSize: '0.72rem', fontWeight: 700, color: '#475569' }}>Base imponible (Bs.):</label>
                                                        <input type="number" step="0.01" min="0.01" value={islrBaseBs} onChange={(e) => { setMontoEditadoManual(false); setIslrBaseBs(e.target.value); }} style={{ width: '100%', padding: '5px', borderRadius: '5px', border: '1px solid #93c5fd', boxSizing: 'border-box' }} />
                                                    </div>
                                                    <div style={{ color: '#1e3a8a', fontWeight: 700, paddingTop: '12px' }}>
                                                        {simulandoIslr ? '⏳ Simulando…' : (
                                                            <>ISLR a retener: -{fmtBs(retIslrNuevaBs)} Bs. (-${fmt2(retIslrNuevaUsd)})</>
                                                        )}
                                                    </div>
                                                </div>
                                                {simulacionIslr && (
                                                    <div style={{ fontSize: '0.72rem', color: simulacionIslr.debeEmitirComprobante ? '#1e3a8a' : '#b45309', background: '#eff6ff', padding: '5px 8px', borderRadius: '5px' }}>
                                                        Base gravable: {fmtBs(simulacionIslr.baseGravableBs)} Bs. ({simulacionIslr.porcentajeBaseImponible}%) ·{' '}
                                                        {simulacionIslr.esTarifa2 ? `Tarifa 2 (${simulacionIslr.tramoTarifa2})` : `${simulacionIslr.porcentajeAplicado}%`} ·{' '}
                                                        Sustr.: {fmtBs(simulacionIslr.sustraendoBs)} Bs.
                                                        {!simulacionIslr.debeEmitirComprobante && ` · ⚠️ ${simulacionIslr.motivo || 'Bajo mínimo exento'}`}
                                                    </div>
                                                )}
                                            </div>
                                        )}
                                    </div>
                                )}
                            </div>

                            <form onSubmit={registrarPago} style={{ display: 'grid', gap: '12px' }}>
                                {/* Fecha de Pago + Tasa BCV acoplada */}
                                <div style={{ background: '#eff6ff', border: '1px solid #bfdbfe', borderRadius: '8px', padding: '10px' }}>
                                    <div style={{ display: 'grid', gridTemplateColumns: '1fr 1fr', gap: '8px' }}>
                                        <div>
                                            <label style={{ fontSize: '0.76rem', fontWeight: 700, color: '#1e3a8a', display: 'block', marginBottom: '4px' }}>Fecha de Pago *</label>
                                            <input
                                                type="date"
                                                value={fechaPago}
                                                max={hoyISO}
                                                onChange={(e) => setFechaPago(e.target.value)}
                                                required
                                                style={{ width: '100%', padding: '7px', borderRadius: '6px', border: '1px solid #93c5fd', boxSizing: 'border-box' }}
                                            />
                                        </div>
                                        <div>
                                            <label style={{ fontSize: '0.76rem', fontWeight: 700, color: '#1e3a8a', display: 'block', marginBottom: '4px' }}>
                                                Tasa BCV ({fmtFechaDDMMYYYY(fechaPago)})
                                            </label>
                                            <input
                                                type="number"
                                                step="0.0001"
                                                min="0.0001"
                                                value={tasaPago}
                                                onChange={(e) => setTasaPago(e.target.value)}
                                                required
                                                style={{ width: '100%', padding: '7px', borderRadius: '6px', border: '2px solid #2563eb', fontWeight: 700, boxSizing: 'border-box' }}
                                            />
                                        </div>
                                    </div>
                                    <div style={{ marginTop: '6px', fontSize: '0.75rem' }}>
                                        {cargandoTasaBcv ? (
                                            <span style={{ color: '#475569', fontWeight: 600 }}>⏳ Consultando BCV del {fmtFechaDDMMYYYY(fechaPago)}…</span>
                                        ) : infoTasaBcv?.encontrada && infoTasaBcv?.esFechaExacta ? (
                                            <div style={{ background: '#dcfce7', color: '#166534', padding: '4px 8px', borderRadius: '5px', fontWeight: 700 }}>
                                                ✅ BCV oficial del {fmtFechaDDMMYYYY(fechaPago)}: {fmt4(infoTasaBcv.valorTasa)} Bs./$
                                            </div>
                                        ) : infoTasaBcv?.encontrada && !infoTasaBcv?.esFechaExacta ? (
                                            <div style={{ background: '#fef3c7', color: '#92400e', padding: '5px 8px', borderRadius: '5px' }}>
                                                <div style={{ fontWeight: 700 }}>
                                                    ⚠️ Usando BCV previa ({fmtFechaDDMMYYYY(infoTasaBcv.fechaTasaAplicada)}: {fmt4(infoTasaBcv.valorTasa)} Bs./$)
                                                </div>
                                                <button type="button" disabled={importandoBcv} onClick={() => importarBcvDeFechaPago(fechaPago)} style={{ marginTop: '4px', padding: '3px 8px', fontSize: '0.72rem', fontWeight: 700, background: '#d97706', color: '#fff', border: 'none', borderRadius: '4px', cursor: 'pointer' }}>
                                                    {importandoBcv ? '⏳ Importando...' : '📥 Importar BCV de esta fecha'}
                                                </button>
                                            </div>
                                        ) : infoTasaBcv ? (
                                            <div style={{ background: '#fee2e2', color: '#991b1b', padding: '5px 8px', borderRadius: '5px' }}>
                                                <div style={{ fontWeight: 700 }}>❌ Sin tasa BCV para {fmtFechaDDMMYYYY(fechaPago)}</div>
                                                <button type="button" disabled={importandoBcv} onClick={() => importarBcvDeFechaPago(fechaPago)} style={{ marginTop: '4px', padding: '3px 8px', fontSize: '0.72rem', fontWeight: 700, background: '#dc2626', color: '#fff', border: 'none', borderRadius: '4px', cursor: 'pointer' }}>
                                                    {importandoBcv ? '⏳ Importando...' : '📥 Importar BCV de esta fecha'}
                                                </button>
                                            </div>
                                        ) : null}
                                        {avisoImportBcv && <div style={{ marginTop: '4px', color: '#334155', fontWeight: 600 }}>{avisoImportBcv}</div>}
                                    </div>
                                </div>

                                {/* Selector de Moneda de Pago (preferencia Bs.) */}
                                <div>
                                    <label style={{ fontSize: '0.78rem', fontWeight: 700, display: 'block', marginBottom: '4px' }}>Moneda del Pago</label>
                                    <div style={{ display: 'flex', gap: '8px' }}>
                                        {[
                                            { id: 'VES', lbl: '🇻🇪 Bolívares (Bs.)' },
                                            { id: 'USD', lbl: '🇺🇸 Dólares (USD)' }
                                        ].map(m => (
                                            <button
                                                key={m.id}
                                                type="button"
                                                onClick={() => cambiarMonedaPago(m.id)}
                                                style={{
                                                    flex: 1, padding: '8px', borderRadius: '6px', cursor: 'pointer', fontWeight: 700, fontSize: '0.82rem',
                                                    border: monedaPago === m.id ? '2px solid #2563eb' : '1px solid #cbd5e1',
                                                    background: monedaPago === m.id ? '#2563eb' : '#fff',
                                                    color: monedaPago === m.id ? '#fff' : '#334155'
                                                }}
                                            >
                                                {m.lbl}
                                            </button>
                                        ))}
                                    </div>
                                </div>

                                {/* Monto a Pagar + Equivalente en Contramoneda */}
                                <div>
                                    <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', marginBottom: '4px' }}>
                                        <label style={{ fontWeight: 700, fontSize: '0.82rem' }}>
                                            {monedaPago === 'VES' ? 'Monto a Pagar (Bs.) *' : 'Monto a Pagar (USD $) *'}
                                        </label>
                                        <button type="button" onClick={aplicarSaldoTotal} style={{ background: '#e0f2fe', color: '#0369a1', border: '1px solid #7dd3fc', borderRadius: '4px', padding: '2px 8px', fontSize: '0.74rem', fontWeight: 700, cursor: 'pointer' }}>
                                            Saldo Total
                                        </button>
                                    </div>
                                    <input
                                        type="number"
                                        step="0.01"
                                        min="0"
                                        value={montoPago}
                                        onChange={(e) => { setMontoEditadoManual(true); setMontoPago(e.target.value); }}
                                        required={!(retIvaNuevaBs > 0 || retIslrNuevaBs > 0)}
                                        style={{ width: '100%', padding: '9px', fontWeight: 800, fontSize: '1.02rem', border: '2px solid #2563eb', borderRadius: '6px', boxSizing: 'border-box' }}
                                    />
                                    <div style={{ marginTop: '6px', padding: '7px 10px', background: '#f0fdf4', border: '1px solid #bbf7d0', borderRadius: '6px', fontSize: '0.82rem', display: 'flex', justifyContent: 'space-between', flexWrap: 'wrap', gap: '6px' }}>
                                        {monedaPago === 'VES' ? (
                                            <>
                                                <span>💵 Representa en divisas: <strong style={{ color: '#15803d' }}>${fmt2(pagoEquivUsd)} USD</strong></span>
                                                <span style={{ color: '#475569' }}>@ {fmt4(tasaActivaModal)} Bs./$</span>
                                            </>
                                        ) : (
                                            <>
                                                <span>🇻🇪 Representa en Bolívares: <strong style={{ color: '#15803d' }}>{fmtBs(pagoEquivBs)} Bs.</strong></span>
                                                <span style={{ color: '#475569' }}>@ {fmt4(tasaActivaModal)} Bs./$</span>
                                            </>
                                        )}
                                    </div>
                                </div>

                                <div style={{ display: 'grid', gridTemplateColumns: '1fr 1fr', gap: '8px' }}>
                                    <div>
                                        <label style={{ fontSize: '0.8rem', fontWeight: 700 }}>Método de Pago</label>
                                        <select
                                            value={metodoPago}
                                            onChange={(e) => handleMetodoChange(e.target.value)}
                                            style={{ width: '100%', padding: '8px', borderRadius: '6px', border: '1px solid #cbd5e1' }}
                                        >
                                            <option value="Transferencia">Transferencia</option>
                                            <option value="Pago Móvil">Pago Móvil</option>
                                            <option value="Zelle">Zelle</option>
                                            <option value="Efectivo Bs">Efectivo Bs</option>
                                            <option value="Efectivo USD">Efectivo USD</option>
                                        </select>
                                    </div>
                                    <div>
                                        <label style={{ fontSize: '0.8rem', fontWeight: 700 }}>{esMetodoEfectivo ? 'N° Referencia (opcional)' : 'N° Referencia *'}</label>
                                        <input type="text" required={!esMetodoEfectivo} value={referencia} onChange={(e) => setReferencia(e.target.value)} placeholder="Ej: 883920" style={{ width: '100%', padding: '8px', borderRadius: '6px', border: '1px solid #cbd5e1', boxSizing: 'border-box' }} />
                                    </div>
                                </div>

                                {!esMetodoEfectivo ? (
                                    <div>
                                        <label style={{ fontSize: '0.8rem', fontWeight: 700 }}>Banco Emisor (Conciliación Bancaria) *</label>
                                        <select
                                            required
                                            value={cuentaBancariaId}
                                            onChange={(e) => handleBancoSeleccionado(e.target.value)}
                                            style={{ width: '100%', padding: '8px', borderRadius: '6px', border: '1px solid #cbd5e1' }}
                                        >
                                            <option value="">— Seleccione banco obligatorio —</option>
                                            {cuentasBancarias.map(b => <option key={b.id} value={b.id}>{b.banco} · {b.numeroCuenta} ({b.moneda})</option>)}
                                        </select>
                                        {cuentaBancariaId && (() => {
                                            const bSel = cuentasBancarias.find(x => String(x.id) === String(cuentaBancariaId));
                                            return bSel ? (
                                                <small style={{ color: '#0f766e', display: 'block', marginTop: '4px' }}>
                                                    Contabilidad vinculada: {bSel.codigoCuenta} · {bSel.nombreCuenta} ({bSel.moneda})
                                                </small>
                                            ) : null;
                                        })()}
                                    </div>
                                ) : (
                                    <div>
                                        <label style={{ fontSize: '0.8rem', fontWeight: 700 }}>Cuenta de Caja (1.1.1.1.*)</label>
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
                                    <label style={{ fontSize: '0.8rem', fontWeight: 700 }}>Observaciones</label>
                                    <input type="text" value={notas} onChange={(e) => setNotas(e.target.value)} placeholder="Notas del pago" style={{ width: '100%', padding: '8px', borderRadius: '6px', border: '1px solid #cbd5e1', boxSizing: 'border-box' }} />
                                </div>

                                <div style={{ display: 'flex', gap: '10px', marginTop: '4px' }}>
                                    <button type="submit" disabled={procesando} className="btn-primary" style={{ flex: 1 }}>
                                        {procesando ? 'Procesando...' : `Confirmar Pago (${monedaPago === 'VES' ? `${fmtBs(pagoEquivBs)} Bs.` : `$${fmt2(pagoEquivUsd)} USD`})`}
                                    </button>
                                    <button type="button" onClick={() => setSeleccionada(null)} className="btn-secondary" style={{ flex: 1 }}>Cancelar</button>
                                </div>
                            </form>
                        </div>
                    </div>
                </div>
            )}

            {/* Modal Historial de Pagos */}
            {historialCuenta && (
                <div className="modal-overlay" style={{ padding: '16px', zIndex: 1000 }}>
                    <div className="modulo-container" style={{ width: '740px', maxWidth: '96vw', maxHeight: '88vh', overflowY: 'auto', padding: 0, borderRadius: '14px' }}>
                        <div style={{ background: '#0f172a', color: '#fff', padding: '14px 18px', display: 'flex', justifyContent: 'space-between', alignItems: 'center', gap: '8px', flexWrap: 'wrap' }}>
                            <h3 style={{ margin: 0, fontSize: '1.02rem' }}>📜 Historial de Pagos — Fact. {historialCuenta.numeroFactura}</h3>
                            <div style={{ display: 'flex', gap: '6px', alignItems: 'center' }}>
                                {historialCuenta.saldoRestanteUSD > 0.005 && (
                                    <button type="button" onClick={() => abrirPago(historialCuenta)} className="btn-primary" style={{ padding: '5px 10px', fontSize: '0.76rem' }}>
                                        💸 Registrar Pago
                                    </button>
                                )}
                                <button type="button" onClick={imprimirHistorialPagos} style={{ background: '#334155', color: '#fff', border: 'none', borderRadius: '6px', padding: '5px 9px', fontSize: '0.76rem', fontWeight: 700, cursor: 'pointer' }}>
                                    🖨️ Imprimir
                                </button>
                                <button type="button" onClick={() => setHistorialCuenta(null)} style={{ background: 'transparent', border: 'none', color: '#cbd5e1', fontSize: '1.1rem', cursor: 'pointer', fontWeight: 700 }}>✕</button>
                            </div>
                        </div>

                        <div style={{ padding: '16px' }}>
                            <p style={{ margin: '0 0 10px 0', fontSize: '0.85rem', color: '#475569' }}>
                                Proveedor: <b>{historialCuenta.proveedor?.razonsocial}</b> · Saldo: <b style={{ color: historialCuenta.saldoRestanteUSD > 0.005 ? '#dc2626' : '#16a34a' }}>{fmtBs(num(historialCuenta.saldoRestanteUSD) * tasaTabla)} Bs.</b> (${fmt2(historialCuenta.saldoRestanteUSD)} USD)
                            </p>
                            {cargandoHistorial ? <p>Cargando historial...</p> : (
                                <table style={{ marginTop: 0, fontSize: '0.83rem' }}>
                                    <thead>
                                        <tr>
                                            <th>Fecha</th>
                                            <th>Método / Banco</th>
                                            <th>Referencia</th>
                                            <th style={{ textAlign: 'right' }}>Monto (Bs.)</th>
                                            <th style={{ textAlign: 'right' }}>Equiv. ($)</th>
                                            <th style={{ textAlign: 'right' }}>Tasa BCV</th>
                                            <th>Asiento</th>
                                        </tr>
                                    </thead>
                                    <tbody>
                                        {abonos.length === 0 ? (
                                            <tr><td colSpan="7" style={{ textAlign: 'center', padding: '16px' }}>Sin pagos registrados aún.</td></tr>
                                        ) : abonos.map(a => (
                                            <tr key={a.id}>
                                                <td>{new Date(a.fechaAbono).toLocaleDateString('es-VE')}</td>
                                                <td>{a.metodoPago}{a.bancoNombre ? ` · ${a.bancoNombre}` : ''}</td>
                                                <td style={{ fontFamily: 'monospace' }}>{a.referencia || '—'}</td>
                                                <td style={{ textAlign: 'right', fontWeight: 700 }}>{fmtBs(a.montoAbonadoBs)} Bs.</td>
                                                <td style={{ textAlign: 'right', color: '#0f766e' }}>${fmt2(a.montoAbonadoMonedaBase)}</td>
                                                <td style={{ textAlign: 'right' }}>{num(a.tasaDeCambio) > 0 ? fmt4(a.tasaDeCambio) : '—'}</td>
                                                <td>{a.asientoContableId ? `#${a.asientoContableId}` : '—'}</td>
                                            </tr>
                                        ))}
                                    </tbody>
                                </table>
                            )}
                        </div>
                    </div>
                </div>
            )}
        </div>
    );
}
