import React, { useState, useEffect, useContext, useRef, useMemo } from 'react';
import { ConfigContext } from '../Context/ConfigContext';
import SelectorCuentaContable from './Common/SelectorCuentaContable';

const num = (v) => { const n = Number(v); return Number.isFinite(n) ? n : 0; };
const fmt2 = (v) => num(v).toFixed(2);
const fmtBs = (v) => num(v).toLocaleString('es-VE', { minimumFractionDigits: 2, maximumFractionDigits: 2 });
const round2 = (v) => Math.round((num(v)) * 100) / 100;
const fmtFechaCorta = (iso) => {
    if (!iso || typeof iso !== 'string') return '';
    const [y, m, d] = iso.slice(0, 10).split('-');
    return (y && m && d) ? `${d}/${m}/${y}` : iso;
};

const ESTADO_BADGE = {
    BORRADOR_EXCEL: { bg: '#f1f5f9', color: '#475569', label: '📝 Borrador Excel' },
    CONCILIADO_USUARIO: { bg: '#e0f2fe', color: '#0369a1', label: '🔗 Conciliado Usuario' },
    LIQUIDADO_PENDIENTE_FISCAL: { bg: '#fef3c7', color: '#b45309', label: '⏳ Liquidado · Pendiente Fiscal' },
    CERRADO_FISCAL: { bg: '#dcfce7', color: '#15803d', label: '✅ Cerrado Fiscal' },
    LIQUIDADO: { bg: '#dcfce7', color: '#15803d', label: '✅ Liquidado' }
};

export default function Cashea() {
    const { API_URL, tasa, empresaActiva, user } = useContext(ConfigContext);
    const empresaId = Number(empresaActiva?.id ?? 0);
    const esSupervisor = ['AdminEmpresa', 'AdministradorSistema'].includes(empresaActiva?.rolEnEmpresa || user?.rol || '')
        || user?.rol === 'AdministradorSistema';

    const [tab, setTab] = useState('lotes'); // 'lotes' | 'ordenes' | 'planes' | 'rentabilidad'
    const [config, setConfig] = useState(null);
    const [planes, setPlanes] = useState([]);
    const [ordenes, setOrdenes] = useState([]);
    const [lotes, setLotes] = useState([]);
    const [bancos, setBancos] = useState([]);
    const [rentabilidad, setRentabilidad] = useState(null);
    const [loading, setLoading] = useState(true);

    // Analizador Excel (.xlsx) y Conciliación Espejo Manual
    const [archivoExcel, setArchivoExcel] = useState(null);
    const [margenDias, setMargenDias] = useState(3);
    const [analizandoExcel, setAnalizandoExcel] = useState(false);
    const [analisisExcel, setAnalisisExcel] = useState(null);
    const [selOrdenIds, setSelOrdenIds] = useState([]);
    // Ventas sin OrdenCashea seleccionadas manualmente: { [ventaId]: numeroOrdenManual }
    const [ventasManualesSel, setVentasManualesSel] = useState({});
    const [loteBorradorId, setLoteBorradorId] = useState(null);
    const [preview, setPreview] = useState(null);

    const [formLote, setFormLote] = useState({
        numeroLote: '',
        fechaLiquidacion: new Date().toISOString().split('T')[0],
        tasaLiquidacionBCV: String(num(tasa) || ''),
        cuentaBancariaId: '',
        referenciaBancaria: ''
    });

    // Estado de consulta automática de Tasa BCV por fecha (Momento 1 y Momento 2)
    const [cargandoTasaM1, setCargandoTasaM1] = useState(false);
    const [infoTasaM1, setInfoTasaM1] = useState(null);
    const [importandoBcvM1, setImportandoBcvM1] = useState(false);
    const [avisoImportM1, setAvisoImportM1] = useState('');
    const reqSeqM1Ref = useRef(0);

    const [cargandoTasaM2, setCargandoTasaM2] = useState(false);
    const [infoTasaM2, setInfoTasaM2] = useState(null);
    const [importandoBcvM2, setImportandoBcvM2] = useState(false);
    const [avisoImportM2, setAvisoImportM2] = useState('');
    const reqSeqM2Ref = useRef(0);

    // Resolución de Cobro en Exceso / Saldo a Favor del Cliente
    const [usarExcedenteComoSaldoAFavor, setUsarExcedenteComoSaldoAFavor] = useState(false);
    const [mostrarOtrasOrdenes, setMostrarOtrasOrdenes] = useState(false);
    const [busquedaCandidatos, setBusquedaCandidatos] = useState('');
    const [vinculosExcelPorOrden, setVinculosExcelPorOrden] = useState({});
    const tablaErpRef = useRef(null);

    const [destinoExcedente, setDestinoExcedente] = useState('ANTICIPO_PACIENTE');
    const [cuentaContableExcedenteId, setCuentaContableExcedenteId] = useState('');
    const [mostrarSelectorCtaExc, setMostrarSelectorCtaExc] = useState(false);
    const [motivoExcedente, setMotivoExcedente] = useState('');
    const [usernameSupExc, setUsernameSupExc] = useState('');
    const [claveSupExc, setClaveSupExc] = useState('');
    const [ventaExcedenteSelId, setVentaExcedenteSelId] = useState('');
    const [modoDistMulti, setModoDistMulti] = useState(false);
    const [distMultiMontos, setDistMultiMontos] = useState({});

    // Modales Momento 2 (Factura Fiscal) y Momento 2B (Certificado Bursátil)
    const [modalFactura, setModalFactura] = useState(null);
    const [formFacturaM2, setFormFacturaM2] = useState({
        numeroFacturaCashea: '',
        numeroControlCashea: 'SNAT/2024/000102',
        fechaFacturaCashea: new Date().toISOString().split('T')[0],
        tasaFacturaCasheaBCV: String(num(tasa) || ''),
        baseImponibleFacturaBs: '',
        ivaFacturaBs: '',
        retencionIvaSeniatBs: '',
        retencionIslrSeniatBs: ''
    });
    const [conflictoUmbral, setConflictoUmbral] = useState(null);
    const [guardandoM2, setGuardandoM2] = useState(false);

    const [modalCertificado, setModalCertificado] = useState(null);
    const [formCertM2B, setFormCertM2B] = useState({
        soporteCasaBolsa: '',
        fechaCertificadoBursatil: new Date().toISOString().split('T')[0]
    });

    // Revaluación VEN-NIF cierre de mes
    const [fechaCierreMes, setFechaCierreMes] = useState(new Date().toISOString().split('T')[0]);
    const [tasaCierreMes, setTasaCierreMes] = useState(String(num(tasa) || ''));

    // Nuevo plan Cashea
    const [nuevoPlan, setNuevoPlan] = useState({
        nombre: '', porcentajeInicial: 40, porcentajeFinanciado: 60,
        porcentajeComisionTec: 5, comisionSobreVentaTotal: true, aplicaIvaComision: true,
        porcentajeDescuentoFactoring: 4,
        porcentajeAsumeClinica: 100, porcentajeAsumeMedico: 0, modoProrrateo: 'FIJO'
    });

    const getAuthHeaders = (json = true) => {
        const h = { 'Authorization': `Bearer ${localStorage.getItem('token')}` };
        if (json) h['Content-Type'] = 'application/json';
        return h;
    };

    const consultarTasaBcvPorFecha = async (fechaIso) => {
        if (!fechaIso || empresaId <= 0) return null;
        try {
            const params = new URLSearchParams({
                fecha: fechaIso,
                empresaId: String(empresaId)
            });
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
                    mensaje: d?.message || 'No se pudo consultar la tasa BCV para esta fecha.'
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

    const sincronizarTasaDepositoPorFecha = async (fechaIso) => {
        if (!fechaIso || empresaId <= 0) return null;
        const seq = ++reqSeqM1Ref.current;
        setCargandoTasaM1(true);
        setAvisoImportM1('');
        const res = await consultarTasaBcvPorFecha(fechaIso);
        if (seq !== reqSeqM1Ref.current) return null;
        setCargandoTasaM1(false);
        setInfoTasaM1(res);
        if (res?.encontrada && num(res.valorTasa) > 0) {
            setFormLote(prev => ({ ...prev, tasaLiquidacionBCV: num(res.valorTasa).toFixed(4) }));
        }
        return res;
    };

    const importarBcvDeFecha = async (fechaIso, destino = 'M1', loteRef = null) => {
        if (!fechaIso || empresaId <= 0) return;
        if (destino === 'M1') {
            setImportandoBcvM1(true);
            setAvisoImportM1('');
        } else {
            setImportandoBcvM2(true);
            setAvisoImportM2('');
        }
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
                const msg = data?.message || 'No se pudo importar la tasa histórica del BCV.';
                if (destino === 'M1') setAvisoImportM1('❌ ' + msg);
                else setAvisoImportM2('❌ ' + msg);
                return;
            }
            const refreshed = destino === 'M1'
                ? await sincronizarTasaDepositoPorFecha(fechaIso)
                : await sincronizarTasaFacturaM2(fechaIso, loteRef);
            if ((data?.guardadas ?? 0) === 0 && !refreshed?.esFechaExacta) {
                const info = 'El histórico BCV no publicó tasa nueva para esa fecha (posible fin de semana o feriado).';
                if (destino === 'M1') setAvisoImportM1(info);
                else setAvisoImportM2(info);
            }
        } catch {
            const msg = 'Error de conexión al importar tasa BCV.';
            if (destino === 'M1') setAvisoImportM1('❌ ' + msg);
            else setAvisoImportM2('❌ ' + msg);
        } finally {
            if (destino === 'M1') setImportandoBcvM1(false);
            else setImportandoBcvM2(false);
        }
    };

    const cargarTodo = async () => {
        if (empresaId <= 0) {
            setLoading(false);
            return;
        }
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
        setVentasManualesSel({});
        setAnalisisExcel(null);
        setPreview(null);
        setLoteBorradorId(null);
        if (empresaId > 0) {
            sincronizarTasaDepositoPorFecha(formLote.fechaLiquidacion);
        } else {
            setInfoTasaM1(null);
        }
        // eslint-disable-next-line react-hooks/exhaustive-deps
    }, [empresaId]);

    const ordenesPendientes = ordenes.filter(o => o.estado === 'PENDIENTE_LIQUIDAR');

    const toggleOrden = (id) => {
        setSelOrdenIds(prev => prev.includes(id) ? prev.filter(x => x !== id) : [...prev, id]);
    };

    const toggleVentaManual = (ventaId, ordenSugerida = '') => {
        setVentasManualesSel(prev => {
            const next = { ...prev };
            if (Object.prototype.hasOwnProperty.call(next, ventaId)) {
                delete next[ventaId];
            } else {
                next[ventaId] = ordenSugerida || '';
            }
            return next;
        });
    };

    const analizarArchivoExcel = async () => {
        if (!archivoExcel) {
            alert('Seleccione un archivo .xlsx oficial de Cashea.');
            return;
        }
        setAnalizandoExcel(true);
        try {
            const fd = new FormData();
            fd.append('archivo', archivoExcel);
            fd.append('empresaId', String(empresaId));
            fd.append('margenDias', String(margenDias));

            const res = await fetch(`${API_URL}/Cashea/lotes/analizar-excel`, {
                method: 'POST',
                headers: getAuthHeaders(false),
                body: fd
            });
            const d = await res.json().catch(() => null);
            if (!res.ok) {
                alert('❌ ' + (d?.message || 'Error analizando el archivo Excel de Cashea.'));
                return;
            }
            setAnalisisExcel(d);
            setLoteBorradorId(null);
            // Respetamos control manual del usuario: no forzamos selección automática
            setSelOrdenIds([]);
            setVentasManualesSel({});
            setUsarExcedenteComoSaldoAFavor(false);
            setBusquedaCandidatos('');
            const cands = Array.isArray(d?.candidatosErp) ? d.candidatosErp : [];
            const excelCnt = Array.isArray(d?.ordenesAgrupadas) ? d.ordenesAgrupadas.length : 0;
            const sugeridasCnt = cands.filter(c => num(c.nivelCoincidencia) >= 60).length;
            setMostrarOtrasOrdenes(excelCnt > 0 ? sugeridasCnt < excelCnt : true);
            const initVinc = {};
            for (const c of cands) {
                if (c.ordenExcelSugerida) {
                    const key = c.ordenCasheaId ? `ORD_${c.ordenCasheaId}` : `VTA_${c.ventaId}`;
                    initVinc[key] = c.ordenExcelSugerida;
                }
            }
            setVinculosExcelPorOrden(initVinc);
        } catch (err) {
            alert('❌ Error analizando Excel: ' + (err?.message || err));
        } finally {
            setAnalizandoExcel(false);
        }
    };

    const guardarBorrador = async () => {
        if (!analisisExcel) return;
        const candidatos = analisisExcel.candidatosErp || [];
        const ventasVinculadas = [
            ...selOrdenIds.map(id => {
                const c = candidatos.find(x => x.ordenCasheaId === id) || ordenesPendientes.find(x => x.id === id);
                return { ventaId: c?.ventaId || 0, ordenCasheaId: id, numeroOrdenCashea: c?.numeroOrdenCashea || null };
            }),
            ...Object.entries(ventasManualesSel).map(([vId, numOrd]) => ({
                ventaId: Number(vId), ordenCasheaId: null, numeroOrdenCashea: numOrd || null
            }))
        ];
        const estado = ventasVinculadas.length > 0 ? 'CONCILIADO_USUARIO' : 'BORRADOR_EXCEL';
        const res = await fetch(`${API_URL}/Cashea/lotes/borrador`, {
            method: 'POST',
            headers: getAuthHeaders(true),
            body: JSON.stringify({
                empresaId,
                loteId: loteBorradorId,
                numeroLote: formLote.numeroLote.trim() || null,
                fechaInicioPeriodo: analisisExcel.fechaInicioPeriodo || null,
                fechaFinPeriodo: analisisExcel.fechaFinPeriodo || null,
                estado,
                montoBrutoFinanciadoUSD: num(analisisExcel.montoFinanciadoUSD),
                montoComisionTecUSD: num(analisisExcel.serviciosPrestadosUSD),
                montoIvaComisionUSD: num(analisisExcel.iva16USD),
                montoDescuentoFactoringUSD: num(analisisExcel.descuentoFactoringUSD),
                montoNetoBancarioUSD: num(analisisExcel.totalAPagarCasheaNetoUSD),
                montoAjustesCancelacionesUSD: num(analisisExcel.ajustesPeriodosAnterioresUSD),
                montoCuponesUSD: num(analisisExcel.cuponesUSD),
                montoErroresBancariosUSD: num(analisisExcel.erroresBancariosUSD),
                ventasVinculadas
            })
        });
        const d = await res.json().catch(() => null);
        if (res.ok) {
            setLoteBorradorId(d.id);
            alert(`✅ Borrador ${d.numeroLote} guardado (${d.estado}).`);
            cargarTodo();
        } else {
            alert('❌ ' + (d?.message || 'Error guardando borrador'));
        }
    };

    const previsualizarSeleccion = async () => {
        const t1 = num(formLote.tasaLiquidacionBCV) || num(tasa);
        if (!(t1 > 0)) { alert('Indique la tasa BCV de liquidación (T1).'); return; }

        const lineas = ordenesPendientes
            .filter(o => selOrdenIds.includes(o.id))
            .map(o => ({ numeroOrdenCashea: o.numeroOrdenCashea, numeroFactura: o.numeroFactura, tipoLinea: 'ORDEN' }));

        if (lineas.length === 0) { alert('Seleccione al menos una orden pendiente del ERP.'); return; }

        const res = await fetch(`${API_URL}/Cashea/lotes/importar`, {
            method: 'POST',
            headers: getAuthHeaders(true),
            body: JSON.stringify({ empresaId, tasaLiquidacionBCV: t1, lineas })
        });
        const d = await res.json().catch(() => null);
        if (res.ok) setPreview(d);
        else alert('❌ ' + (d?.message || 'Error previsualizando lote'));
    };

    const candidatosLista = analisisExcel?.candidatosErp || ordenesPendientes.map(o => ({
        tipoRegistro: 'ORDEN_CASHEA',
        ordenCasheaId: o.id,
        ventaId: o.ventaId,
        numeroFactura: o.numeroFactura || `#${o.ventaId}`,
        numeroOrdenCashea: o.numeroOrdenCashea,
        fechaEmision: o.fechaEmision,
        clienteId: o.venta?.clienteId || null,
        pacienteId: o.venta?.pacienteId || o.venta?.clienteId || null,
        pacienteNombre: o.venta?.paciente || o.venta?.cliente?.nombre || 'Cliente',
        clienteNombre: o.venta?.cliente?.nombre || 'Cliente',
        cedulaCliente: String(o.venta?.cliente?.rif || '').replace(/\D+/g, ''),
        tasaEmisionBCV: o.tasaEmisionBCV,
        montoTotalUSD: o.montoFacturaUSD,
        montoInicialUSD: o.montoInicialUSD,
        montoFinanciadoUSD: o.montoPendienteUSD,
        nivelCoincidencia: 10,
        esCoincidenciaSugerida: false
    }));

    const claveCandidato = (c) => (c.ordenCasheaId ? `ORD_${c.ordenCasheaId}` : `VTA_${c.ventaId}`);

    const candidatosSeleccionados = candidatosLista.filter(c =>
        c.ordenCasheaId ? selOrdenIds.includes(c.ordenCasheaId) : (ventasManualesSel[c.ventaId] !== undefined)
    );

    const totalFinanciadoErpSel = round2(
        candidatosSeleccionados.reduce((acc, c) => acc + num(c.montoFinanciadoUSD), 0)
    );

    const netoUsdLote = analisisExcel
        ? num(analisisExcel.totalAPagarCasheaNetoUSD)
        : num(preview?.resumen?.netoBancarioUSD);
    const t1Num = num(formLote.tasaLiquidacionBCV) || num(tasa);
    const netoBsCalculado = round2(netoUsdLote * t1Num);

    const tieneExcelValido = Boolean(analisisExcel && num(analisisExcel.montoFinanciadoUSD) > 0);
    const compensacionDescontoRetencionesAuto = tieneExcelValido
        ? Boolean(analisisExcel.retencionesYaDescontadasPorCashea)
        : Boolean(config?.aplicaRetencionIva);

    const capitalADesembolsarExcel = tieneExcelValido
        ? (num(analisisExcel.montoFinanciadoADesembolsarUSD) > 0
            ? num(analisisExcel.montoFinanciadoADesembolsarUSD)
            : num(analisisExcel.montoFinanciadoUSD))
        : 0;
    const excedenteClienteUSD = (tieneExcelValido && totalFinanciadoErpSel > 0)
        ? round2(capitalADesembolsarExcel - totalFinanciadoErpSel)
        : 0;
    const hayExcedenteCliente = excedenteClienteUSD > 0.05;
    const excedenteClienteBs = round2(excedenteClienteUSD * t1Num);

    const cantidadOrdenesExcel = tieneExcelValido ? (analisisExcel.ordenesAgrupadas?.length || 0) : 0;
    const faltanOrdenesPorConciliar = tieneExcelValido && cantidadOrdenesExcel > 0 && candidatosSeleccionados.length < cantidadOrdenesExcel;
    const puedeUsarExcedenteExcepcional = hayExcedenteCliente && !faltanOrdenesPorConciliar;

    const candidatosSugeridos = candidatosLista.filter(c => num(c.nivelCoincidencia) >= 60);
    const otrasOrdenesErp = candidatosLista.filter(c => num(c.nivelCoincidencia) < 60);

    const filtrarPorBusqueda = (c) => {
        const q = busquedaCandidatos.trim().toLowerCase();
        if (!q) return true;
        const txt = `${c.numeroFactura || ''} ${c.numeroOrdenCashea || ''} ${c.clienteNombre || ''} ${c.pacienteNombre || ''} ${c.cedulaCliente || ''} ${fmt2(c.montoTotalUSD)} ${fmt2(c.montoFinanciadoUSD)}`.toLowerCase();
        return txt.includes(q);
    };

    const seleccionarCoincidenciasExactasYMonto = () => {
        const usadasExcel = new Set();
        const nextOrd = [];
        const nextVinc = { ...vinculosExcelPorOrden };
        const ordenadas = [...candidatosLista].sort((a, b) => num(b.nivelCoincidencia) - num(a.nivelCoincidencia));
        for (const c of ordenadas) {
            const nivel = num(c.nivelCoincidencia);
            if ((nivel === 100 || nivel === 80) && c.ordenCasheaId) {
                const ordEx = String(c.ordenExcelSugerida || c.numeroOrdenCashea || '').trim().toUpperCase();
                if (ordEx && usadasExcel.has(ordEx)) continue;
                if (ordEx) usadasExcel.add(ordEx);
                nextOrd.push(c.ordenCasheaId);
                if (c.ordenExcelSugerida) nextVinc[claveCandidato(c)] = c.ordenExcelSugerida;
            }
        }
        setSelOrdenIds(nextOrd);
        setVinculosExcelPorOrden(nextVinc);
    };

    const cuentasExcedenteCliente = useMemo(
        () => (Array.isArray(config?.cuentasExcedenteCliente) ? config.cuentasExcedenteCliente : []),
        [config]
    );
    const ctaAnticipoSistema = cuentasExcedenteCliente.find(c => c.claveSistema === 'ANTICIPOS_PACIENTES') || null;
    const ctaReembolsoSistema = cuentasExcedenteCliente.find(c => c.claveSistema === 'REEMBOLSOS_POR_PAGAR') || null;
    const ctaSistemaActiva = destinoExcedente === 'REEMBOLSO_POR_PAGAR' ? ctaReembolsoSistema : ctaAnticipoSistema;

    useEffect(() => {
        setUsarExcedenteComoSaldoAFavor(false);
        if (candidatosSeleccionados.length === 1) {
            setVentaExcedenteSelId(String(candidatosSeleccionados[0].ventaId));
            setModoDistMulti(false);
        } else if (candidatosSeleccionados.length > 1) {
            const sigueEnSel = candidatosSeleccionados.some(c => String(c.ventaId) === String(ventaExcedenteSelId));
            if (!sigueEnSel) {
                setVentaExcedenteSelId(String(candidatosSeleccionados[0].ventaId));
            }
        } else {
            setVentaExcedenteSelId('');
        }
        // eslint-disable-next-line react-hooks/exhaustive-deps
    }, [selOrdenIds, ventasManualesSel, analisisExcel]);

    const construirDistribucionExcedente = () => {
        if (!hayExcedenteCliente || candidatosSeleccionados.length === 0) return [];
        if (candidatosSeleccionados.length === 1) {
            const c0 = candidatosSeleccionados[0];
            return [{
                ventaId: Number(c0.ventaId),
                ordenCasheaId: c0.ordenCasheaId ? Number(c0.ordenCasheaId) : null,
                clienteId: c0.clienteId ? Number(c0.clienteId) : null,
                pacienteId: (c0.pacienteId || c0.clienteId) ? Number(c0.pacienteId || c0.clienteId) : null,
                montoUSD: excedenteClienteUSD
            }];
        }
        if (!modoDistMulti) {
            const cSel = candidatosSeleccionados.find(c => String(c.ventaId) === String(ventaExcedenteSelId))
                || candidatosSeleccionados[0];
            return [{
                ventaId: Number(cSel.ventaId),
                ordenCasheaId: cSel.ordenCasheaId ? Number(cSel.ordenCasheaId) : null,
                clienteId: cSel.clienteId ? Number(cSel.clienteId) : null,
                pacienteId: (cSel.pacienteId || cSel.clienteId) ? Number(cSel.pacienteId || cSel.clienteId) : null,
                montoUSD: excedenteClienteUSD
            }];
        }
        return candidatosSeleccionados
            .map(c => ({
                ventaId: Number(c.ventaId),
                ordenCasheaId: c.ordenCasheaId ? Number(c.ordenCasheaId) : null,
                clienteId: c.clienteId ? Number(c.clienteId) : null,
                pacienteId: (c.pacienteId || c.clienteId) ? Number(c.pacienteId || c.clienteId) : null,
                montoUSD: round2(num(distMultiMontos[c.ventaId]))
            }))
            .filter(d => d.montoUSD > 0.005);
    };

    const liquidarLote = async (e) => {
        e.preventDefault();
        const totalManuales = Object.keys(ventasManualesSel).length;
        if (selOrdenIds.length === 0 && totalManuales === 0) {
            alert('Seleccione manualmente al menos una venta u orden Cashea del ERP para conciliar este lote.');
            return;
        }
        if (!formLote.cuentaBancariaId) {
            alert('Seleccione la cuenta bancaria receptora del depósito neto.');
            return;
        }
        if (!(t1Num > 0)) {
            alert('Indique la tasa BCV de liquidación (T1).');
            return;
        }

        if (faltanOrdenesPorConciliar && hayExcedenteCliente) {
            alert(`Faltan ${cantidadOrdenesExcel - candidatosSeleccionados.length} de ${cantidadOrdenesExcel} orden(es) del Excel por conciliar. Vincule todas las órdenes correspondientes primero.`);
            return;
        }
        if (puedeUsarExcedenteExcepcional && !usarExcedenteComoSaldoAFavor) {
            alert('Revise si falta otra orden del ERP o marque explícitamente la confirmación excepcional de Saldo a Favor / Anticipo del Cliente.');
            return;
        }

        let excedentePayload = null;
        let beneficiarioAlertTexto = '';
        if (puedeUsarExcedenteExcepcional && usarExcedenteComoSaldoAFavor) {
            if (!motivoExcedente.trim()) {
                alert('Indique el motivo obligatorio del cobro en exceso / saldo a favor del cliente.');
                return;
            }
            if (!cuentaContableExcedenteId && (!ctaSistemaActiva || !ctaSistemaActiva.valida)) {
                alert('La clave SISTEMA seleccionada no tiene una cuenta contable válida configurada. Seleccione una cuenta manualmente desde el Plan de Cuentas.');
                return;
            }
            const dist = construirDistribucionExcedente();
            const sumaDist = round2(dist.reduce((acc, d) => acc + num(d.montoUSD), 0));
            if (dist.length === 0 || Math.abs(sumaDist - excedenteClienteUSD) > 0.01) {
                alert(`La distribución por factura ($${fmt2(sumaDist)} USD) debe coincidir exactamente con el excedente ($${fmt2(excedenteClienteUSD)} USD).`);
                return;
            }
            if (!esSupervisor && !claveSupExc.trim()) {
                alert('Se requiere clave de supervisor (AdminEmpresa / AdministradorSistema) para autorizar el cobro en exceso.');
                return;
            }
            excedentePayload = {
                destinoExcedente,
                cuentaContableExcedenteId: cuentaContableExcedenteId ? Number(cuentaContableExcedenteId) : null,
                motivo: motivoExcedente.trim(),
                usernameSupervisor: usernameSupExc.trim() || null,
                claveSupervisor: claveSupExc || null,
                distribucion: dist
            };
            const benNombres = dist.map(d => {
                const c = candidatosSeleccionados.find(x => Number(x.ventaId) === d.ventaId);
                return c?.pacienteNombre || c?.clienteNombre || '';
            }).filter(Boolean);
            beneficiarioAlertTexto = [...new Set(benNombres)].join(', ');
        }

        const ventasVinculadas = Object.entries(ventasManualesSel).map(([vId, ord]) => ({
            ventaId: Number(vId),
            ordenCasheaId: null,
            numeroOrdenCashea: ord?.trim() || null
        }));

        const aDesembolsarExcel = tieneExcelValido
            ? (num(analisisExcel.montoFinanciadoADesembolsarUSD) > 0
                ? num(analisisExcel.montoFinanciadoADesembolsarUSD)
                : num(analisisExcel.montoFinanciadoUSD))
            : null;
        const lineasOrdenes = tieneExcelValido && Array.isArray(analisisExcel.ordenesAgrupadas)
            ? selOrdenIds.map(oId => {
                const c = candidatosLista.find(x => x.ordenCasheaId === oId);
                const ordVinculada = String(
                    vinculosExcelPorOrden[`ORD_${oId}`]
                    || c?.ordenExcelSugerida
                    || c?.numeroOrdenCashea
                    || ''
                ).trim();
                const ordExcel = ordVinculada
                    ? analisisExcel.ordenesAgrupadas.find(ox => String(ox.numeroOrdenCashea).trim().toUpperCase() === ordVinculada.toUpperCase())
                    : null;
                return ordExcel
                    ? { ordenCasheaId: oId, numeroOrdenExcelVinculada: ordExcel.numeroOrdenCashea, cantidadCuotas: ordExcel.cantidadCuotas }
                    : null;
            }).filter(Boolean)
            : [];

        const payload = {
            empresaId,
            loteBorradorId,
            numeroLote: formLote.numeroLote.trim() || null,
            fechaInicioPeriodo: analisisExcel?.fechaInicioPeriodo || null,
            fechaFinPeriodo: analisisExcel?.fechaFinPeriodo || null,
            fechaLiquidacion: new Date(formLote.fechaLiquidacion + 'T12:00:00').toISOString(),
            tasaLiquidacionBCV: t1Num,
            cuentaBancariaId: Number(formLote.cuentaBancariaId),
            referenciaBancaria: formLote.referenciaBancaria.trim() || null,
            tieneFacturaFiscal: false,
            tieneCertificadoBursatil: false,
            numeroFacturaCashea: null,
            numeroControlCashea: null,
            soporteCasaBolsa: null,
            montoNetoBancarioBs: netoUsdLote > 0 ? netoBsCalculado : null,
            montoBrutoFinanciadoExcelUSD: tieneExcelValido ? num(analisisExcel.montoFinanciadoUSD) : null,
            montoFinanciadoADesembolsarExcelUSD: aDesembolsarExcel,
            montoComisionTecExcelUSD: tieneExcelValido && num(analisisExcel.serviciosPrestadosUSD) > 0 ? num(analisisExcel.serviciosPrestadosUSD) : null,
            montoIvaExcelUSD: tieneExcelValido && (num(analisisExcel.iva16USD) > 0 || num(analisisExcel.serviciosPrestadosUSD) > 0) ? num(analisisExcel.iva16USD) : null,
            montoRetIvaExcelUSD: tieneExcelValido && num(analisisExcel.ivaRetenidoAliadoUSD) > 0 ? num(analisisExcel.ivaRetenidoAliadoUSD) : null,
            montoRetIslrExcelUSD: tieneExcelValido && num(analisisExcel.islrRetenidoAliadoUSD) > 0 ? num(analisisExcel.islrRetenidoAliadoUSD) : null,
            montoFactoringExcelUSD: tieneExcelValido && num(analisisExcel.descuentoFactoringUSD) > 0 ? num(analisisExcel.descuentoFactoringUSD) : null,
            montoNetoBancarioExcelUSD: tieneExcelValido && num(analisisExcel.totalAPagarCasheaNetoUSD) > 0 ? num(analisisExcel.totalAPagarCasheaNetoUSD) : null,
            montoAjustesCancelacionesUSD: tieneExcelValido ? num(analisisExcel.ajustesPeriodosAnterioresUSD) : null,
            montoCuponesUSD: tieneExcelValido ? num(analisisExcel.cuponesUSD) : null,
            montoErroresBancariosUSD: tieneExcelValido ? num(analisisExcel.erroresBancariosUSD) : null,
            compensacionDescontoRetenciones: compensacionDescontoRetencionesAuto,
            registrarDiferencialTerceros: Boolean(config?.registrarDiferencialTerceros),
            cantidadOrdenesExcel: cantidadOrdenesExcel > 0 ? cantidadOrdenesExcel : null,
            excedenteCliente: (puedeUsarExcedenteExcepcional && usarExcedenteComoSaldoAFavor) ? excedentePayload : null,
            ordenIds: selOrdenIds,
            lineas: lineasOrdenes.length > 0 ? lineasOrdenes : null,
            ventasVinculadas
        };

        const res = await fetch(`${API_URL}/Cashea/lotes/liquidar`, {
            method: 'POST',
            headers: getAuthHeaders(true),
            body: JSON.stringify(payload)
        });
        const d = await res.json().catch(() => null);
        if (res.ok) {
            const extraExc = d?.tieneIncidenciaExcedente
                ? `\nSaldo a favor de $${fmt2(d.montoExcedenteClienteUSD)} USD (${fmtBs(d.montoExcedenteClienteBs)} Bs.) registrado como ${d.destinoExcedenteCliente === 'ANTICIPO_PACIENTE' ? 'Anticipo disponible' : 'Reembolso por Pagar'}${beneficiarioAlertTexto ? ` para ${beneficiarioAlertTexto}` : ''}.`
                : '';
            alert(`✅ Lote ${d.numeroLote} procesado en estado ${d.estado} (Asiento #${d.asientoCompuestoId}).${extraExc}`);
            setSelOrdenIds([]);
            setVentasManualesSel({});
            setAnalisisExcel(null);
            setArchivoExcel(null);
            setPreview(null);
            setLoteBorradorId(null);
            setMotivoExcedente('');
            setUsernameSupExc('');
            setClaveSupExc('');
            setCuentaContableExcedenteId('');
            setMostrarSelectorCtaExc(false);
            setModoDistMulti(false);
            setDistMultiMontos({});
            cargarTodo();
        } else {
            alert('❌ ' + (d?.message || 'Error liquidando lote Cashea'));
        }
    };

    const recalcularFacturaPorTasa = (nuevaTasa, loteObj = modalFactura) => {
        if (!loteObj) return;
        const t2 = num(nuevaTasa);
        const base = round2(num(loteObj.montoComisionTecUSD) * t2);
        const iva = round2(base * 0.16);
        const retIva = round2(iva * (num(config?.porcentajeRetencionIva || 75) / 100));
        const retIslr = round2(base * (num(config?.porcentajeIslrComision || 2) / 100));
        setFormFacturaM2(prev => ({
            ...prev,
            tasaFacturaCasheaBCV: nuevaTasa,
            baseImponibleFacturaBs: String(base),
            ivaFacturaBs: String(iva),
            retencionIvaSeniatBs: String(retIva),
            retencionIslrSeniatBs: String(retIslr)
        }));
    };

    const sincronizarTasaFacturaM2 = async (fechaIso, loteObj = modalFactura) => {
        if (!fechaIso || empresaId <= 0 || !loteObj) return null;
        const seq = ++reqSeqM2Ref.current;
        setCargandoTasaM2(true);
        setAvisoImportM2('');
        const res = await consultarTasaBcvPorFecha(fechaIso);
        if (seq !== reqSeqM2Ref.current) return null;
        setCargandoTasaM2(false);
        setInfoTasaM2(res);
        if (res?.encontrada && num(res.valorTasa) > 0) {
            recalcularFacturaPorTasa(num(res.valorTasa).toFixed(4), loteObj);
        }
        return res;
    };

    const abrirModalFacturaFiscal = (lote) => {
        const tDefault = num(lote.tasaLiquidacionBCV) || num(tasa) || 1;
        const baseDefault = round2(num(lote.montoComisionTecUSD) * tDefault);
        const ivaDefault = round2(baseDefault * 0.16);
        const retIvaDefault = config?.aplicaRetencionIva ? round2(ivaDefault * (num(config.porcentajeRetencionIva || 75) / 100)) : round2(ivaDefault * 0.75);
        const retIslrDefault = round2(baseDefault * (num(config?.porcentajeIslrComision || 2) / 100));
        const fechaHoyIso = new Date().toISOString().split('T')[0];
        setConflictoUmbral(null);
        setInfoTasaM2(null);
        setAvisoImportM2('');
        setModalFactura(lote);
        setFormFacturaM2({
            numeroFacturaCashea: lote.numeroFacturaCashea || '',
            numeroControlCashea: lote.numeroControlCashea || 'SNAT/2024/000102',
            fechaFacturaCashea: fechaHoyIso,
            tasaFacturaCasheaBCV: tDefault.toFixed(4),
            baseImponibleFacturaBs: String(baseDefault),
            ivaFacturaBs: String(ivaDefault),
            retencionIvaSeniatBs: String(retIvaDefault),
            retencionIslrSeniatBs: String(retIslrDefault)
        });
        sincronizarTasaFacturaM2(fechaHoyIso, lote);
    };

    const recalcularRetencionesFactura = (baseStr, ivaStr) => {
        const base = num(baseStr);
        const iva = num(ivaStr);
        setFormFacturaM2(prev => ({
            ...prev,
            baseImponibleFacturaBs: baseStr,
            ivaFacturaBs: ivaStr,
            retencionIvaSeniatBs: String(round2(iva * 0.75)),
            retencionIslrSeniatBs: String(round2(base * 0.02))
        }));
    };

    const enviarCierreFacturaFiscal = async (confirmarSuperaUmbral = false) => {
        if (!modalFactura) return;
        setGuardandoM2(true);
        try {
            const res = await fetch(`${API_URL}/Cashea/lotes/${modalFactura.id}/cerrar-factura-fiscal`, {
                method: 'POST',
                headers: getAuthHeaders(true),
                body: JSON.stringify({
                    empresaId,
                    numeroFacturaCashea: formFacturaM2.numeroFacturaCashea.trim(),
                    numeroControlCashea: formFacturaM2.numeroControlCashea.trim(),
                    fechaFacturaCashea: new Date(formFacturaM2.fechaFacturaCashea + 'T12:00:00').toISOString(),
                    tasaFacturaCasheaBCV: num(formFacturaM2.tasaFacturaCasheaBCV),
                    baseImponibleFacturaBs: num(formFacturaM2.baseImponibleFacturaBs),
                    ivaFacturaBs: num(formFacturaM2.ivaFacturaBs),
                    retencionIvaSeniatBs: num(formFacturaM2.retencionIvaSeniatBs),
                    retencionIslrSeniatBs: num(formFacturaM2.retencionIslrSeniatBs),
                    confirmarDiferenciaSuperiorUmbral: confirmarSuperaUmbral
                })
            });
            const d = await res.json().catch(() => null);
            if (res.status === 409 && d?.requiereConfirmacionContador) {
                setConflictoUmbral(d);
                return;
            }
            if (res.ok) {
                alert(`✅ Factura Fiscal Cashea registrada (Asiento #${d.asientoCierreFiscalId}). Estado: ${d.estado}`);
                setModalFactura(null);
                setConflictoUmbral(null);
                cargarTodo();
            } else {
                alert('❌ ' + (d?.message || 'Error cerrando factura fiscal'));
            }
        } finally {
            setGuardandoM2(false);
        }
    };

    const enviarCierreCertificado = async (e) => {
        e.preventDefault();
        if (!modalCertificado) return;
        const res = await fetch(`${API_URL}/Cashea/lotes/${modalCertificado.id}/cerrar-factoring`, {
            method: 'POST',
            headers: getAuthHeaders(true),
            body: JSON.stringify({
                empresaId,
                soporteCasaBolsa: formCertM2B.soporteCasaBolsa.trim(),
                fechaCertificadoBursatil: new Date(formCertM2B.fechaCertificadoBursatil + 'T12:00:00').toISOString()
            })
        });
        const d = await res.json().catch(() => null);
        if (res.ok) {
            alert(`✅ Certificado Bursátil registrado (Estado: ${d.estado}).`);
            setModalCertificado(null);
            cargarTodo();
        } else {
            alert('❌ ' + (d?.message || 'Error cerrando certificado bursátil'));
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
                    <h2 style={{ margin: 0 }}>🟣 Cashea — Flujo Desacoplado en 3 Momentos &amp; Factoring</h2>
                    <small style={{ color: '#64748b' }}>
                        {empresaActiva?.razonSocial || ''} · Lector Nativo .xlsx, Liquidación Bancaria, Cierre Fiscal Tardío y Revaluación VEN-NIF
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
                            {/* 1. CARGADOR DE EXCEL NATIVO .XLSX */}
                            <div style={{ background: '#f8fafc', border: '1px solid #cbd5e1', borderRadius: '8px', padding: '14px', display: 'grid', gap: '10px' }}>
                                <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', flexWrap: 'wrap', gap: '10px' }}>
                                    <strong>1. Analizador de Reporte Semanal Cashea (.xlsx oficial)</strong>
                                    <div style={{ display: 'flex', gap: '8px', alignItems: 'center', flexWrap: 'wrap' }}>
                                        <label style={{ fontSize: '0.82rem' }}>Margen búsqueda ERP (± días):</label>
                                        <input type="number" min="0" max="30" value={margenDias} onChange={e => setMargenDias(num(e.target.value))} style={{ width: '64px', padding: '5px' }} />
                                        <input type="file" accept=".xlsx" onChange={e => setArchivoExcel(e.target.files?.[0] || null)} />
                                        <button type="button" onClick={analizarArchivoExcel} disabled={analizandoExcel} className="btn-primary">
                                            {analizandoExcel ? '⏳ Analizando...' : '📊 Analizar Excel Cashea'}
                                        </button>
                                        {!analisisExcel && (
                                            <button type="button" onClick={previsualizarSeleccion} className="btn-secondary">⚡ Previsualizar Manual</button>
                                        )}
                                    </div>
                                </div>

                                {/* FICHA DIAGNÓSTICA DEL EXCEL */}
                                {analisisExcel && (
                                    <div style={{ background: '#ffffff', border: '1px solid #a78bfa', borderRadius: '8px', padding: '12px', display: 'grid', gap: '10px' }}>
                                        <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', flexWrap: 'wrap', gap: '8px' }}>
                                            <div>
                                                <strong style={{ color: '#6d28d9' }}>📄 {analisisExcel.nombreArchivo}</strong>
                                                {analisisExcel.textoPeriodo && <span style={{ marginLeft: '10px', fontSize: '0.84rem', color: '#475569' }}>({analisisExcel.textoPeriodo})</span>}
                                            </div>
                                            <div style={{ display: 'flex', gap: '8px', alignItems: 'center' }}>
                                                <span style={{ padding: '3px 9px', borderRadius: '999px', fontSize: '0.78rem', fontWeight: 'bold', background: analisisExcel.planCoincide ? '#dcfce7' : '#fef3c7', color: analisisExcel.planCoincide ? '#15803d' : '#b45309' }}>
                                                    {analisisExcel.planCoincide ? `🟢 Plan OK (${analisisExcel.planSugeridoNombre})` : `🟡 Com. ${analisisExcel.tasaComisionEfectivaPct}% · Fact. ${analisisExcel.tasaFactoringEfectivaPct}%`}
                                                </span>
                                                <span style={{ padding: '3px 9px', borderRadius: '999px', fontSize: '0.78rem', fontWeight: 'bold', background: analisisExcel.cuadreServiciosTecnologicosOk ? '#dcfce7' : '#fee2e2', color: analisisExcel.cuadreServiciosTecnologicosOk ? '#15803d' : '#b91c1c' }}>
                                                    {analisisExcel.cuadreServiciosTecnologicosOk ? '✅ Cuadre Servicios OK' : `⚠️ Dif. Cuadre $${fmt2(analisisExcel.diferenciaCuadreServiciosUSD)}`}
                                                </span>
                                            </div>
                                        </div>

                                        <div style={{ display: 'grid', gridTemplateColumns: 'repeat(auto-fit, minmax(145px, 1fr))', gap: '8px', background: '#f5f3ff', padding: '10px', borderRadius: '6px' }}>
                                            <div><small>Ventas Totales</small><div style={{ fontWeight: 'bold' }}>${fmt2(analisisExcel.ventasTotalesUSD)}</div></div>
                                            <div><small>Financiado Total ({analisisExcel.porcentajeFinanciado}%)</small><div style={{ fontWeight: 'bold' }}>${fmt2(analisisExcel.montoFinanciadoUSD)}</div></div>
                                            <div>
                                                <small>A Desembolsar Hoy</small>
                                                <div style={{ fontWeight: 'bold', color: '#6d28d9' }}>${fmt2(analisisExcel.montoFinanciadoADesembolsarUSD || analisisExcel.montoFinanciadoUSD)}</div>
                                            </div>
                                            <div><small>Comisión + IVA</small><div style={{ fontWeight: 'bold' }}>${fmt2(num(analisisExcel.serviciosPrestadosUSD) + num(analisisExcel.iva16USD))}</div></div>
                                            <div><small>Ret. IVA + ISLR (Excel)</small><div style={{ fontWeight: 'bold', color: '#b45309' }}>-${fmt2(num(analisisExcel.ivaRetenidoAliadoUSD) + num(analisisExcel.islrRetenidoAliadoUSD))}</div></div>
                                            <div><small>Factoring Casa Bolsa</small><div style={{ fontWeight: 'bold' }}>-${fmt2(analisisExcel.descuentoFactoringUSD)}</div></div>
                                            <div><small>Neto a Banco Cashea</small><div style={{ fontWeight: 'bold', color: '#0f766e', fontSize: '1.05rem' }}>${fmt2(analisisExcel.totalAPagarCasheaNetoUSD)}</div></div>
                                        </div>

                                        {num(analisisExcel.montoFinanciadoADesembolsarUSD) > 0 && num(analisisExcel.montoFinanciadoADesembolsarUSD) < num(analisisExcel.montoFinanciadoUSD) - 0.01 && (
                                            <div style={{ background: '#fef3c7', border: '1px solid #f59e0b', borderRadius: '6px', padding: '7px 10px', fontSize: '0.82rem', color: '#92400e', fontWeight: 'bold' }}>
                                                ⏳ Diferido a próximos lotes: ${fmt2(num(analisisExcel.montoFinanciadoDiferidoUSD) || (num(analisisExcel.montoFinanciadoUSD) - num(analisisExcel.montoFinanciadoADesembolsarUSD)))} USD (permanece en CxC Cashea hasta desembolso de cuotas futuras)
                                            </div>
                                        )}

                                        {(analisisExcel.alertasOperativas?.length > 0 || analisisExcel.alertasPlan?.length > 0) && (
                                            <div style={{ background: '#fffbeb', border: '1px solid #fcd34d', borderRadius: '6px', padding: '8px 12px', fontSize: '0.82rem', color: '#92400e' }}>
                                                {[...(analisisExcel.alertasPlan || []), ...(analisisExcel.alertasOperativas || [])].map((al, i) => (
                                                    <div key={i}>• {al}</div>
                                                ))}
                                            </div>
                                        )}
                                    </div>
                                )}

                                {/* VISTA ESPEJO DE 2 COLUMNAS (CONTROL MANUAL DEL USUARIO) */}
                                <div style={{ display: 'grid', gridTemplateColumns: analisisExcel ? '1fr 1.25fr' : '1fr', gap: '12px' }}>
                                    {analisisExcel && (
                                        <div style={{ background: '#fff', border: '1px solid #cbd5e1', borderRadius: '8px', padding: '10px' }}>
                                            <strong style={{ display: 'block', marginBottom: '6px', fontSize: '0.88rem' }}>
                                                Órdenes Agrupadas del Excel ({analisisExcel.ordenesAgrupadas?.length || 0})
                                            </strong>
                                            <table>
                                                <thead>
                                                    <tr><th>Orden</th><th>Fecha</th><th>Cuotas</th><th style={{ textAlign: 'right' }}>Total $</th><th style={{ textAlign: 'right' }}>Financiado $</th></tr>
                                                </thead>
                                                <tbody>
                                                    {(analisisExcel.ordenesAgrupadas || []).map(ox => (
                                                        <tr key={ox.numeroOrdenCashea}>
                                                            <td><code>{ox.numeroOrdenCashea}</code><div style={{ fontSize: '0.72rem', color: '#64748b' }}>{ox.cedulaUsuario}</div></td>
                                                            <td>{ox.fechaCompra ? new Date(ox.fechaCompra).toLocaleDateString('es-VE') : '—'}</td>
                                                            <td>
                                                                {ox.cantidadCuotas} ({ox.porcentajeFinanciado}%)
                                                                {ox.cantidadCuotas > 3 && (
                                                                    <div style={{ fontSize: '0.7rem', color: '#b45309', fontWeight: 'bold' }}>
                                                                        ⏳ Parcial (~${fmt2(ox.montoDesembolsableEstimadoUSD)} hoy)
                                                                    </div>
                                                                )}
                                                            </td>
                                                            <td style={{ textAlign: 'right' }}>${fmt2(ox.montoTotalOrdenUSD)}</td>
                                                            <td style={{ textAlign: 'right', fontWeight: 'bold', color: '#6d28d9' }}>${fmt2(ox.montoFinanciadoUSD)}</td>
                                                        </tr>
                                                    ))}
                                                </tbody>
                                            </table>
                                        </div>
                                    )}

                                    <div ref={tablaErpRef} style={{ background: '#fff', border: '1px solid #cbd5e1', borderRadius: '8px', padding: '10px', display: 'grid', gap: '8px' }}>
                                        <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', flexWrap: 'wrap', gap: '6px' }}>
                                            <strong style={{ fontSize: '0.88rem' }}>
                                                Ventas / Órdenes del ERP ({candidatosLista.length}) — Selección Manual
                                            </strong>
                                            <div style={{ display: 'flex', gap: '6px', flexWrap: 'wrap' }}>
                                                {analisisExcel && candidatosSugeridos.length > 0 && (
                                                    <button
                                                        type="button"
                                                        onClick={seleccionarCoincidenciasExactasYMonto}
                                                        className="btn-secondary"
                                                        style={{ padding: '4px 9px', fontSize: '0.75rem', background: '#e0f2fe', color: '#0369a1', borderColor: '#7dd3fc' }}
                                                    >
                                                        ⚡ Seleccionar coincidencias exactas/monto
                                                    </button>
                                                )}
                                                {otrasOrdenesErp.length > 0 && (
                                                    <button
                                                        type="button"
                                                        onClick={() => setMostrarOtrasOrdenes(v => !v)}
                                                        className="btn-secondary"
                                                        style={{ padding: '4px 9px', fontSize: '0.75rem' }}
                                                    >
                                                        👁️ Mostrar todas las órdenes pendientes del ERP ({otrasOrdenesErp.length}) {mostrarOtrasOrdenes ? '▲' : '▼'}
                                                    </button>
                                                )}
                                                {analisisExcel && (
                                                    <button type="button" onClick={guardarBorrador} className="btn-secondary" style={{ padding: '4px 10px', fontSize: '0.76rem' }}>
                                                        💾 Guardar Borrador
                                                    </button>
                                                )}
                                            </div>
                                        </div>

                                        <input
                                            type="text"
                                            value={busquedaCandidatos}
                                            onChange={e => setBusquedaCandidatos(e.target.value)}
                                            placeholder="Buscar rápido por N° Factura, N° Orden, Cliente, Cédula o Monto..."
                                            style={{ padding: '6px 10px', fontSize: '0.8rem' }}
                                        />

                                        <table>
                                            <thead>
                                                <tr>
                                                    <th></th>
                                                    <th>Orden / Factura</th>
                                                    <th>Emisión</th>
                                                    <th style={{ textAlign: 'right' }}>T0 BCV</th>
                                                    <th style={{ textAlign: 'right' }}>Total $</th>
                                                    <th style={{ textAlign: 'right' }}>Financ. $</th>
                                                </tr>
                                            </thead>
                                            <tbody>
                                                {(() => {
                                                    const q = busquedaCandidatos.trim();
                                                    const listaMostrar = q
                                                        ? candidatosLista.filter(filtrarPorBusqueda)
                                                        : (mostrarOtrasOrdenes || candidatosSugeridos.length === 0 ? candidatosLista : candidatosSugeridos);

                                                    if (listaMostrar.length === 0) {
                                                        return <tr><td colSpan="6" style={{ textAlign: 'center', padding: '14px', color: '#64748b' }}>No hay órdenes pendientes que coincidan con el filtro.</td></tr>;
                                                    }

                                                    const renderFilaCandidato = (c) => {
                                                        const esOrden = Boolean(c.ordenCasheaId);
                                                        const cKey = claveCandidato(c);
                                                        const marcado = esOrden ? selOrdenIds.includes(c.ordenCasheaId) : (ventasManualesSel[c.ventaId] !== undefined);
                                                        const nivel = num(c.nivelCoincidencia);
                                                        const badgeNivel = nivel >= 100
                                                            ? { bg: '#dcfce7', color: '#15803d', txt: '✅ N° Orden' }
                                                            : nivel >= 80
                                                                ? { bg: '#dbeafe', color: '#1d4ed8', txt: '🎯 Total + Financiado' }
                                                                : nivel >= 60
                                                                    ? { bg: '#e0f2fe', color: '#0369a1', txt: '💡 Total / Cédula' }
                                                                    : null;
                                                        const ordenExcelAct = vinculosExcelPorOrden[cKey] ?? c.ordenExcelSugerida ?? '';
                                                        return (
                                                            <tr key={`${c.tipoRegistro}-${c.ventaId}-${c.ordenCasheaId || 0}`} style={{ background: marcado ? '#f5f3ff' : 'transparent' }}>
                                                                <td>
                                                                    <input
                                                                        type="checkbox"
                                                                        checked={marcado}
                                                                        onChange={() => esOrden ? toggleOrden(c.ordenCasheaId) : toggleVentaManual(c.ventaId, ordenExcelAct || '')}
                                                                    />
                                                                </td>
                                                                <td>
                                                                    <div>
                                                                        <code>{c.numeroOrdenCashea || 'SIN ORDEN'}</code> · Fact. {c.numeroFactura}
                                                                    </div>
                                                                    <div style={{ fontSize: '0.72rem', color: '#475569' }}>
                                                                        {c.clienteNombre}
                                                                        {c.cedulaCliente ? ` · CI/RIF: ${c.cedulaCliente}` : ''}
                                                                    </div>
                                                                    {badgeNivel && (
                                                                        <div style={{ marginTop: '3px', display: 'flex', gap: '4px', alignItems: 'center', flexWrap: 'wrap' }}>
                                                                            <span style={{ padding: '1px 6px', borderRadius: '999px', fontSize: '0.68rem', fontWeight: 'bold', background: badgeNivel.bg, color: badgeNivel.color }}>
                                                                                {badgeNivel.txt}
                                                                            </span>
                                                                            {c.ordenExcelSugerida && (
                                                                                <small style={{ color: '#475569', fontSize: '0.69rem' }}>
                                                                                    Excel: <code>{c.ordenExcelSugerida}</code>
                                                                                    {num(c.cantidadCuotasExcelSugerida) > 3 ? ` (${c.cantidadCuotasExcelSugerida} cuotas)` : ''}
                                                                                </small>
                                                                            )}
                                                                        </div>
                                                                    )}
                                                                    {marcado && analisisExcel?.ordenesAgrupadas?.length > 0 && (
                                                                        <div style={{ marginTop: '4px' }}>
                                                                            <select
                                                                                value={ordenExcelAct}
                                                                                onChange={e => {
                                                                                    const val = e.target.value;
                                                                                    setVinculosExcelPorOrden(prev => ({ ...prev, [cKey]: val }));
                                                                                    if (!esOrden) {
                                                                                        setVentasManualesSel(prev => ({ ...prev, [c.ventaId]: val }));
                                                                                    }
                                                                                }}
                                                                                style={{ padding: '3px 6px', fontSize: '0.72rem', maxWidth: '250px' }}
                                                                            >
                                                                                <option value="">— Vincular orden Excel (opc.) —</option>
                                                                                {analisisExcel.ordenesAgrupadas.map(ox => (
                                                                                    <option key={ox.numeroOrdenCashea} value={ox.numeroOrdenCashea}>
                                                                                        Excel {ox.numeroOrdenCashea} · {ox.cantidadCuotas} cuotas (${fmt2(ox.montoTotalOrdenUSD)} / Fin. ${fmt2(ox.montoFinanciadoUSD)})
                                                                                    </option>
                                                                                ))}
                                                                            </select>
                                                                        </div>
                                                                    )}
                                                                </td>
                                                                <td>{new Date(c.fechaEmision).toLocaleDateString('es-VE')}</td>
                                                                <td style={{ textAlign: 'right' }}>{num(c.tasaEmisionBCV).toFixed(4)}</td>
                                                                <td style={{ textAlign: 'right' }}>${fmt2(c.montoTotalUSD)}</td>
                                                                <td style={{ textAlign: 'right', fontWeight: 'bold', color: '#6d28d9' }}>${fmt2(c.montoFinanciadoUSD)}</td>
                                                            </tr>
                                                        );
                                                    };

                                                    if (q) {
                                                        return listaMostrar.map(renderFilaCandidato);
                                                    }

                                                    return (
                                                        <>
                                                            {candidatosSugeridos.length > 0 && (
                                                                <tr>
                                                                    <td colSpan="6" style={{ background: '#f0f9ff', color: '#0369a1', fontWeight: 'bold', fontSize: '0.74rem', padding: '5px 8px' }}>
                                                                        Coincidencias sugeridas ({candidatosSugeridos.length})
                                                                    </td>
                                                                </tr>
                                                            )}
                                                            {candidatosSugeridos.map(renderFilaCandidato)}
                                                            {(mostrarOtrasOrdenes || candidatosSugeridos.length === 0) && otrasOrdenesErp.length > 0 && (
                                                                <>
                                                                    <tr>
                                                                        <td colSpan="6" style={{ background: '#f8fafc', color: '#475569', fontWeight: 'bold', fontSize: '0.74rem', padding: '5px 8px' }}>
                                                                            Otras órdenes pendientes del ERP ({otrasOrdenesErp.length})
                                                                        </td>
                                                                    </tr>
                                                                    {otrasOrdenesErp.map(renderFilaCandidato)}
                                                                </>
                                                            )}
                                                        </>
                                                    );
                                                })()}
                                            </tbody>
                                        </table>

                                        <div style={{ marginTop: '8px', padding: '8px', background: '#f8fafc', borderRadius: '6px', display: 'flex', justifyContent: 'space-between', fontSize: '0.84rem', flexWrap: 'wrap', gap: '8px' }}>
                                            <span>Seleccionado ERP: <strong>${fmt2(totalFinanciadoErpSel)} USD</strong></span>
                                            {analisisExcel && (
                                                <span>
                                                    Financiado Total Excel: <strong>${fmt2(analisisExcel.montoFinanciadoUSD)} USD</strong> · Diferencia:{' '}
                                                    <strong style={{ color: Math.abs(totalFinanciadoErpSel - num(analisisExcel.montoFinanciadoUSD)) <= 0.05 ? '#15803d' : '#b91c1c' }}>
                                                        ${fmt2(totalFinanciadoErpSel - num(analisisExcel.montoFinanciadoUSD))} USD
                                                    </strong>
                                                    {' · '}A liquidar hoy:{' '}
                                                    <strong style={{ color: '#6d28d9' }}>${fmt2(analisisExcel.montoFinanciadoADesembolsarUSD || analisisExcel.montoFinanciadoUSD)} USD</strong>
                                                </span>
                                            )}
                                        </div>
                                    </div>
                                </div>
                            </div>

                            {preview?.resumen && !analisisExcel && (
                                <div style={{ background: '#f5f3ff', border: '1px solid #a78bfa', borderRadius: '8px', padding: '12px', display: 'grid', gridTemplateColumns: 'repeat(auto-fit, minmax(150px, 1fr))', gap: '8px' }}>
                                    <div><small>Financiado Bruto</small><div style={{ fontWeight: 'bold' }}>${fmt2(preview.resumen.brutoFinanciadoUSD)}</div></div>
                                    <div><small>Comisión + IVA</small><div style={{ fontWeight: 'bold' }}>${fmt2(num(preview.resumen.comisionTecUSD) + num(preview.resumen.ivaComisionUSD))}</div></div>
                                    <div><small>Factoring</small><div style={{ fontWeight: 'bold' }}>${fmt2(preview.resumen.descuentoFactoringUSD)}</div></div>
                                    <div><small>Neto Banco</small><div style={{ fontWeight: 'bold', color: '#0f766e' }}>${fmt2(preview.resumen.netoBancarioUSD)} ({fmtBs(preview.resumen.netoBancarioBs)} Bs)</div></div>
                                    <div><small>Dif. CxC Cashea</small><div style={{ fontWeight: 'bold', color: '#16a34a' }}>{fmtBs(preview.resumen.diferencialCxcBs)} Bs</div></div>
                                </div>
                            )}

                            {/* 2. MOMENTO 1 — REGISTRO DEL DEPÓSITO BANCARIO */}
                            <form onSubmit={liquidarLote} style={{ background: '#fff', border: '1px solid #cbd5e1', borderRadius: '8px', padding: '14px', display: 'grid', gap: '12px' }}>
                                <strong>2. Momento 1 — Registro del Depósito Bancario</strong>

                                {/* BLOQUE A: TESORERÍA OBLIGATORIA */}
                                <div style={{ background: '#f8fafc', border: '1px solid #e2e8f0', borderRadius: '6px', padding: '12px', display: 'grid', gap: '10px' }}>
                                    <span style={{ fontWeight: 'bold', fontSize: '0.84rem', color: '#0f172a' }}>Bloque A · Tesorería (Obligatorio)</span>

                                    {/* Sub-contenedor visual unificado: Fecha del Depósito + Tasa BCV (T1) */}
                                    <div style={{ background: '#eef2ff', border: '1.5px solid #818cf8', borderRadius: '8px', padding: '10px', display: 'grid', gap: '8px' }}>
                                        <div style={{ display: 'grid', gridTemplateColumns: 'repeat(auto-fit, minmax(210px, 1fr))', gap: '10px' }}>
                                            <div>
                                                <label style={{ fontWeight: 'bold', color: '#312e81' }}>Fecha del Depósito *</label>
                                                <input
                                                    type="date"
                                                    required
                                                    value={formLote.fechaLiquidacion}
                                                    onChange={e => {
                                                        const nuevaFecha = e.target.value;
                                                        setFormLote(prev => ({ ...prev, fechaLiquidacion: nuevaFecha }));
                                                        if (nuevaFecha) sincronizarTasaDepositoPorFecha(nuevaFecha);
                                                    }}
                                                    style={{ width: '100%' }}
                                                />
                                            </div>
                                            <div>
                                                <label style={{ fontWeight: 'bold', color: '#312e81' }}>Tasa BCV del Depósito (T1) *</label>
                                                <input
                                                    type="number"
                                                    step="0.0001"
                                                    required
                                                    value={formLote.tasaLiquidacionBCV}
                                                    onChange={e => setFormLote({ ...formLote, tasaLiquidacionBCV: e.target.value })}
                                                    style={{ width: '100%' }}
                                                />
                                            </div>
                                        </div>

                                        <div style={{ display: 'flex', alignItems: 'center', gap: '8px', flexWrap: 'wrap', fontSize: '0.8rem' }}>
                                            {cargandoTasaM1 ? (
                                                <span style={{ color: '#4338ca', fontWeight: 'bold' }}>⏳ Buscando tasa BCV…</span>
                                            ) : infoTasaM1 ? (
                                                infoTasaM1.encontrada && infoTasaM1.esFechaExacta ? (
                                                    <span style={{ padding: '3px 9px', borderRadius: '999px', background: '#dcfce7', color: '#15803d', fontWeight: 'bold' }}>
                                                        ✅ BCV oficial del {fmtFechaCorta(infoTasaM1.fechaTasaAplicada)}: {num(infoTasaM1.valorTasa).toFixed(4)} Bs./$
                                                    </span>
                                                ) : infoTasaM1.encontrada ? (
                                                    <>
                                                        <span style={{ padding: '3px 9px', borderRadius: '999px', background: '#fef3c7', color: '#92400e', fontWeight: 'bold' }}>
                                                            ⚠️ Sin tasa exacta para {fmtFechaCorta(infoTasaM1.fechaConsultada)}; usando última BCV previa ({fmtFechaCorta(infoTasaM1.fechaTasaAplicada)}: {num(infoTasaM1.valorTasa).toFixed(4)} Bs./$)
                                                        </span>
                                                        <button
                                                            type="button"
                                                            disabled={importandoBcvM1}
                                                            onClick={() => importarBcvDeFecha(formLote.fechaLiquidacion, 'M1')}
                                                            className="btn-secondary"
                                                            style={{ padding: '3px 10px', fontSize: '0.76rem' }}
                                                        >
                                                            {importandoBcvM1 ? '⏳ Importando…' : '📥 Importar BCV de esta fecha'}
                                                        </button>
                                                    </>
                                                ) : (
                                                    <>
                                                        <span style={{ padding: '3px 9px', borderRadius: '999px', background: '#fee2e2', color: '#b91c1c', fontWeight: 'bold' }}>
                                                            ❌ Sin tasa BCV en BD para {fmtFechaCorta(formLote.fechaLiquidacion)}. Ingrese la tasa manual (4 decimales) o importe del BCV.
                                                        </span>
                                                        <button
                                                            type="button"
                                                            disabled={importandoBcvM1}
                                                            onClick={() => importarBcvDeFecha(formLote.fechaLiquidacion, 'M1')}
                                                            className="btn-secondary"
                                                            style={{ padding: '3px 10px', fontSize: '0.76rem' }}
                                                        >
                                                            {importandoBcvM1 ? '⏳ Importando…' : '📥 Importar BCV de esta fecha'}
                                                        </button>
                                                    </>
                                                )
                                            ) : null}
                                            {avisoImportM1 && <span style={{ color: '#92400e' }}>{avisoImportM1}</span>}
                                        </div>
                                    </div>

                                    <div style={{ display: 'grid', gridTemplateColumns: 'repeat(auto-fit, minmax(185px, 1fr))', gap: '8px' }}>
                                        <div><label>N° Lote Semanal</label><input value={formLote.numeroLote} onChange={e => setFormLote({ ...formLote, numeroLote: e.target.value })} placeholder="Auto si vacío" style={{ width: '100%' }} /></div>
                                        <div>
                                            <label>Banco Receptor *</label>
                                            <select required value={formLote.cuentaBancariaId} onChange={e => setFormLote({ ...formLote, cuentaBancariaId: e.target.value })} style={{ width: '100%', padding: '8px' }}>
                                                <option value="">— Seleccione banco —</option>
                                                {bancos.map(b => <option key={b.id} value={b.id}>{b.banco} · {b.numeroCuenta} ({b.moneda})</option>)}
                                            </select>
                                        </div>
                                        <div><label>Ref. Depósito Bancario *</label><input required value={formLote.referenciaBancaria} onChange={e => setFormLote({ ...formLote, referenciaBancaria: e.target.value })} placeholder="N° transferencia" style={{ width: '100%' }} /></div>
                                        <div>
                                            <label>Validación Abono Banco (Neto × T1)</label>
                                            <div style={{ padding: '7px', background: '#ecfdf5', border: '1px solid #6ee7b7', borderRadius: '6px', fontWeight: 'bold', color: '#065f46' }}>
                                                ${fmt2(netoUsdLote)} × {t1Num.toFixed(4)} = {fmtBs(netoBsCalculado)} Bs
                                            </div>
                                        </div>
                                    </div>

                                    <div style={{ display: 'flex', justifyContent: 'space-between', flexWrap: 'wrap', gap: '8px', fontSize: '0.78rem', color: '#475569' }}>
                                        <span>
                                            Retenciones descontadas en Excel:{' '}
                                            <strong>{compensacionDescontoRetencionesAuto ? 'Sí' : 'No'}</strong>
                                            {tieneExcelValido ? ' (detectado en reporte .xlsx)' : ' (según maestro Cashea)'}
                                        </span>
                                        <span>
                                            Factura fiscal y certificado bursátil se cargan luego desde la tabla de lotes (Momento 2 / 2B).
                                        </span>
                                    </div>
                                </div>

                                {faltanOrdenesPorConciliar && (
                                    <div style={{ background: '#eff6ff', border: '1.5px solid #60a5fa', borderRadius: '8px', padding: '12px', color: '#1e3a8a', fontSize: '0.84rem' }}>
                                        <strong>
                                            🔍 Faltan {cantidadOrdenesExcel - candidatosSeleccionados.length} de {cantidadOrdenesExcel} orden(es) del Excel por conciliar
                                            (${fmt2(totalFinanciadoErpSel)} seleccionado vs ${fmt2(analisisExcel.montoFinanciadoUSD)} financiado en Excel).
                                        </strong>
                                        <div style={{ marginTop: '4px' }}>
                                            Revise las coincidencias por monto o active <em>&quot;Mostrar todas las órdenes pendientes&quot;</em> en la tabla superior.
                                        </div>
                                    </div>
                                )}

                                {puedeUsarExcedenteExcepcional && (
                                    <div style={{ background: '#fffbeb', border: '1.5px solid #f59e0b', borderRadius: '8px', padding: '12px', display: 'grid', gap: '10px' }}>
                                        <div>
                                            <strong style={{ color: '#b45309', fontSize: '0.94rem' }}>
                                                ⚠️ Todas las órdenes del Excel ya están seleccionadas, pero Cashea desembolsa +${fmt2(excedenteClienteUSD)} USD adicionales ({fmtBs(excedenteClienteBs)} Bs. @ {t1Num.toFixed(4)}).
                                            </strong>
                                        </div>
                                        <div style={{ display: 'flex', gap: '10px', flexWrap: 'wrap', alignItems: 'center' }}>
                                            <button
                                                type="button"
                                                onClick={() => {
                                                    setMostrarOtrasOrdenes(true);
                                                    tablaErpRef.current?.scrollIntoView({ behavior: 'smooth', block: 'center' });
                                                }}
                                                className="btn-secondary"
                                                style={{ fontSize: '0.8rem', padding: '6px 12px' }}
                                            >
                                                🔍 Ver todas las órdenes del ERP
                                            </button>
                                            <label style={{ display: 'flex', alignItems: 'center', gap: '8px', cursor: 'pointer', fontSize: '0.84rem', fontWeight: 'bold', color: '#92400e', background: '#fef3c7', padding: '6px 10px', borderRadius: '6px', border: '1px solid #f59e0b' }}>
                                                <input
                                                    type="checkbox"
                                                    checked={usarExcedenteComoSaldoAFavor}
                                                    onChange={e => setUsarExcedenteComoSaldoAFavor(e.target.checked)}
                                                />
                                                <span>⚠️ Confirmar cobro en exceso y registrar ${fmt2(excedenteClienteUSD)} USD como Saldo a Favor / Anticipo del Cliente</span>
                                            </label>
                                        </div>

                                        {usarExcedenteComoSaldoAFavor && (
                                            <div style={{ display: 'grid', gap: '10px', borderTop: '1px dashed #f59e0b', paddingTop: '10px' }}>
                                                <p style={{ margin: 0, fontSize: '0.8rem', color: '#78350f' }}>
                                                    Cashea desembolsa más que la CxC seleccionada en el ERP (ej. inicial cobrada de más en caja). Registre el saldo a favor del paciente/pagador para devolverlo o aplicarlo en otra factura.
                                                </p>

                                                {/* Beneficiario / Factura afectada */}
                                                <div style={{ background: '#fff', border: '1px solid #fde68a', borderRadius: '6px', padding: '8px', display: 'grid', gap: '6px' }}>
                                                    <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', flexWrap: 'wrap', gap: '8px' }}>
                                                        <label style={{ fontWeight: 'bold', fontSize: '0.8rem', color: '#78350f' }}>Beneficiario / Factura afectada *</label>
                                                        {candidatosSeleccionados.length > 1 && (
                                                            <button
                                                                type="button"
                                                                onClick={() => setModoDistMulti(m => !m)}
                                                                className="btn-secondary"
                                                                style={{ padding: '2px 8px', fontSize: '0.74rem' }}
                                                            >
                                                                {modoDistMulti ? 'Asignar a una sola factura' : 'Distribuir entre varias facturas'}
                                                            </button>
                                                        )}
                                                    </div>
                                                    {candidatosSeleccionados.length === 1 ? (
                                                        <div style={{ fontSize: '0.84rem', fontWeight: 'bold', color: '#0f172a' }}>
                                                            Fact. {candidatosSeleccionados[0].numeroFactura} · {candidatosSeleccionados[0].pacienteNombre || candidatosSeleccionados[0].clienteNombre} · ${fmt2(excedenteClienteUSD)} USD
                                                        </div>
                                                    ) : !modoDistMulti ? (
                                                        <select
                                                            value={ventaExcedenteSelId}
                                                            onChange={e => setVentaExcedenteSelId(e.target.value)}
                                                            style={{ width: '100%', padding: '7px' }}
                                                        >
                                                            {candidatosSeleccionados.map(c => (
                                                                <option key={c.ventaId} value={c.ventaId}>
                                                                    Fact. {c.numeroFactura} · {c.pacienteNombre || c.clienteNombre} · ${fmt2(excedenteClienteUSD)} USD
                                                                </option>
                                                            ))}
                                                        </select>
                                                    ) : (
                                                        <div style={{ display: 'grid', gap: '6px' }}>
                                                            {candidatosSeleccionados.map(c => (
                                                                <div key={c.ventaId} style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', gap: '8px', fontSize: '0.8rem' }}>
                                                                    <span>Fact. {c.numeroFactura} · {c.pacienteNombre || c.clienteNombre}</span>
                                                                    <input
                                                                        type="number"
                                                                        step="0.01"
                                                                        min="0"
                                                                        placeholder="0.00"
                                                                        value={distMultiMontos[c.ventaId] ?? ''}
                                                                        onChange={e => setDistMultiMontos(prev => ({ ...prev, [c.ventaId]: e.target.value }))}
                                                                        style={{ width: '110px', padding: '4px 6px' }}
                                                                    />
                                                                </div>
                                                            ))}
                                                        </div>
                                                    )}
                                                </div>

                                                {/* Destino del Saldo a Favor (leído desde cuentasExcedenteCliente SISTEMA) */}
                                                <div style={{ display: 'grid', gap: '6px' }}>
                                                    <label style={{ fontWeight: 'bold', fontSize: '0.8rem', color: '#78350f' }}>Destino del Saldo a Favor *</label>
                                                    <select
                                                        value={destinoExcedente}
                                                        onChange={e => setDestinoExcedente(e.target.value)}
                                                        style={{ width: '100%', padding: '8px' }}
                                                    >
                                                        <option value="ANTICIPO_PACIENTE">
                                                            Generar Anticipo / Saldo a Favor del Paciente
                                                            {ctaAnticipoSistema?.codigoCuenta ? ` — ${ctaAnticipoSistema.codigoCuenta} · ${ctaAnticipoSistema.nombreCuenta || ''}` : ''}
                                                        </option>
                                                        <option value="REEMBOLSO_POR_PAGAR">
                                                            Registrar Reembolso por Pagar
                                                            {ctaReembolsoSistema?.codigoCuenta ? ` — ${ctaReembolsoSistema.codigoCuenta} · ${ctaReembolsoSistema.nombreCuenta || ''}` : ''}
                                                        </option>
                                                    </select>

                                                    {!cuentaContableExcedenteId && (!ctaSistemaActiva || !ctaSistemaActiva.valida) && (
                                                        <div style={{ background: '#fee2e2', border: '1px solid #ef4444', borderRadius: '6px', padding: '7px 10px', color: '#b91c1c', fontSize: '0.78rem', fontWeight: 'bold' }}>
                                                            ❌ La clave SISTEMA ({destinoExcedente === 'REEMBOLSO_POR_PAGAR' ? 'REEMBOLSOS_POR_PAGAR' : 'ANTICIPOS_PACIENTES'}) no tiene una cuenta activa y de movimiento configurada en Conceptos Operacionales. Configúrela o elija una manualmente abajo.
                                                        </div>
                                                    )}

                                                    <div>
                                                        <button
                                                            type="button"
                                                            onClick={() => setMostrarSelectorCtaExc(v => !v)}
                                                            style={{ background: 'none', border: 'none', padding: 0, color: '#1d4ed8', textDecoration: 'underline', cursor: 'pointer', fontSize: '0.78rem' }}
                                                        >
                                                            ⚙️ Cambiar cuenta contable (Plan de Cuentas)
                                                        </button>
                                                    </div>

                                                    {mostrarSelectorCtaExc && (
                                                        <SelectorCuentaContable
                                                            empresaId={empresaId}
                                                            API_URL={API_URL}
                                                            getAuthHeaders={() => getAuthHeaders(false)}
                                                            value={cuentaContableExcedenteId}
                                                            onChange={(cta) => setCuentaContableExcedenteId(cta ? String(cta.id) : '')}
                                                            modoFiltro="TODAS"
                                                            placeholder="— Usar cuenta SISTEMA por defecto —"
                                                            compacto
                                                        />
                                                    )}
                                                </div>

                                                <div>
                                                    <label style={{ fontWeight: 'bold', fontSize: '0.8rem', color: '#78350f' }}>Motivo del cobro en exceso *</label>
                                                    <input
                                                        type="text"
                                                        required={puedeUsarExcedenteExcepcional && usarExcedenteComoSaldoAFavor}
                                                        value={motivoExcedente}
                                                        onChange={e => setMotivoExcedente(e.target.value)}
                                                        placeholder="Error en cobro de cuota inicial en caja — devolución / anticipo al paciente"
                                                        style={{ width: '100%' }}
                                                    />
                                                </div>

                                                {!esSupervisor && (
                                                    <div style={{ display: 'grid', gridTemplateColumns: '1fr 1fr', gap: '8px', background: '#fef2f2', border: '1px solid #fecaca', borderRadius: '6px', padding: '8px' }}>
                                                        <div>
                                                            <label style={{ fontSize: '0.76rem', fontWeight: 'bold', color: '#991b1b' }}>Usuario Supervisor (opcional)</label>
                                                            <input
                                                                type="text"
                                                                value={usernameSupExc}
                                                                onChange={e => setUsernameSupExc(e.target.value)}
                                                                placeholder="Ej. admin"
                                                                style={{ width: '100%' }}
                                                            />
                                                        </div>
                                                        <div>
                                                            <label style={{ fontSize: '0.76rem', fontWeight: 'bold', color: '#991b1b' }}>Clave Supervisor *</label>
                                                            <input
                                                                type="password"
                                                                required={!esSupervisor && puedeUsarExcedenteExcepcional && usarExcedenteComoSaldoAFavor}
                                                                value={claveSupExc}
                                                                onChange={e => setClaveSupExc(e.target.value)}
                                                                placeholder="Clave AdminEmpresa / Sist."
                                                                style={{ width: '100%' }}
                                                            />
                                                        </div>
                                                    </div>
                                                )}
                                            </div>
                                        )}
                                    </div>
                                )}

                                <button type="submit" className="btn-primary" style={{ justifySelf: 'start' }}>
                                    ✅ Ejecutar Liquidación Bancaria (Momento 1)
                                </button>
                            </form>

                            {/* 3. TABLA DE LOTES Y CIERRES FISCALES PENDIENTES */}
                            {lotes.length > 0 && (
                                <table>
                                    <thead>
                                        <tr>
                                            <th>Lote</th>
                                            <th>Estado</th>
                                            <th>Fecha</th>
                                            <th>Fact. Cashea / Cert.</th>
                                            <th style={{ textAlign: 'right' }}>T1</th>
                                            <th style={{ textAlign: 'right' }}>Financiado</th>
                                            <th style={{ textAlign: 'right' }}>Neto Banco</th>
                                            <th>Acciones Fiscales</th>
                                        </tr>
                                    </thead>
                                    <tbody>
                                        {lotes.map(l => {
                                            const badge = ESTADO_BADGE[l.estado] || { bg: '#f1f5f9', color: '#334155', label: l.estado };
                                            const esPendienteFiscal = l.estado === 'LIQUIDADO_PENDIENTE_FISCAL';
                                            return (
                                                <tr key={l.id}>
                                                    <td><code>{l.numeroLote}</code></td>
                                                    <td>
                                                        <span style={{ padding: '2px 8px', borderRadius: '999px', fontSize: '0.75rem', fontWeight: 'bold', background: badge.bg, color: badge.color }}>
                                                            {badge.label}
                                                        </span>
                                                        {l.tieneIncidenciaExcedente && (
                                                            <div style={{ marginTop: '4px' }}>
                                                                <span style={{ padding: '2px 7px', borderRadius: '999px', fontSize: '0.72rem', fontWeight: 'bold', background: '#fef3c7', color: '#b45309', border: '1px solid #f59e0b' }}>
                                                                    ⚠️ Excedente ${fmt2(l.montoExcedenteClienteUSD)} → {l.destinoExcedenteCliente === 'ANTICIPO_PACIENTE' ? 'Anticipo' : 'Reembolso'}
                                                                </span>
                                                            </div>
                                                        )}
                                                    </td>
                                                    <td>{new Date(l.fechaLiquidacion).toLocaleDateString('es-VE')}</td>
                                                    <td>
                                                        <div>{l.tieneFacturaFiscal ? `📄 ${l.numeroFacturaCashea}` : '⏳ Fact. pendiente'}</div>
                                                        <small style={{ color: '#64748b' }}>{l.tieneCertificadoBursatil ? `🏛️ ${l.soporteCasaBolsa}` : '⏳ Cert. pendiente'}</small>
                                                    </td>
                                                    <td style={{ textAlign: 'right' }}>{num(l.tasaLiquidacionBCV).toFixed(4)}</td>
                                                    <td style={{ textAlign: 'right' }}>${fmt2(l.montoBrutoFinanciadoUSD)}</td>
                                                    <td style={{ textAlign: 'right', fontWeight: 'bold', color: '#0f766e' }}>${fmt2(l.montoNetoBancarioUSD)} ({fmtBs(l.montoNetoBancarioBs)} Bs)</td>
                                                    <td style={{ display: 'flex', gap: '6px', flexWrap: 'wrap' }}>
                                                        {esPendienteFiscal && !l.tieneFacturaFiscal && (
                                                            <button type="button" onClick={() => abrirModalFacturaFiscal(l)} className="btn-primary" style={{ padding: '4px 8px', fontSize: '0.76rem' }}>
                                                                📄 Registrar Factura Fiscal
                                                            </button>
                                                        )}
                                                        {!l.tieneCertificadoBursatil && (l.estado === 'LIQUIDADO_PENDIENTE_FISCAL' || num(l.montoAnticipoFactoringBs) > 0) && (
                                                            <button
                                                                type="button"
                                                                onClick={() => {
                                                                    setModalCertificado(l);
                                                                    setFormCertM2B({ soporteCasaBolsa: '', fechaCertificadoBursatil: new Date().toISOString().split('T')[0] });
                                                                }}
                                                                className="btn-secondary"
                                                                style={{ padding: '4px 8px', fontSize: '0.76rem' }}
                                                            >
                                                                🏛️ Registrar Cert. Bursátil
                                                            </button>
                                                        )}
                                                    </td>
                                                </tr>
                                            );
                                        })}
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
                                <form onSubmit={guardarConfiguracion} style={{ background: '#f8fafc', border: '1px solid #cbd5e1', borderRadius: '8px', padding: '14px', display: 'grid', gap: '12px' }}>
                                    <strong>Maestro Grupo Cashea VE ({config.rifCashea}) · Políticas 3 Momentos &amp; Cuentas VEN-NIF</strong>
                                    <div style={{ display: 'grid', gridTemplateColumns: 'repeat(auto-fit, minmax(185px, 1fr))', gap: '8px' }}>
                                        <div><label>Casa de Bolsa</label><input value={config.casaBolsaNombre || ''} onChange={e => setConfig({ ...config, casaBolsaNombre: e.target.value })} style={{ width: '100%' }} /></div>
                                        <div><label>RIF Casa Bolsa</label><input value={config.casaBolsaRif || ''} onChange={e => setConfig({ ...config, casaBolsaRif: e.target.value })} style={{ width: '100%' }} /></div>
                                        <div>
                                            <label>Política Momento 1</label>
                                            <select value={config.politicaMomento1 || 'ANTICIPADO_BRUTO'} onChange={e => setConfig({ ...config, politicaMomento1: e.target.value })} style={{ width: '100%', padding: '8px' }}>
                                                <option value="ANTICIPADO_BRUTO">ANTICIPADO_BRUTO (Base+IVA a Anticipado)</option>
                                                <option value="DEVENGO_PROVISIONAL">DEVENGO_PROVISIONAL (Gasto + IVA x Doc.)</option>
                                            </select>
                                        </div>
                                        <div>
                                            <label>Destino IVA Comisión (M2)</label>
                                            <select value={config.destinoIvaComision || 'GASTO_COSTO_EXENTO'} onChange={e => setConfig({ ...config, destinoIvaComision: e.target.value })} style={{ width: '100%', padding: '8px' }}>
                                                <option value="GASTO_COSTO_EXENTO">GASTO_COSTO_EXENTO (Clínica / Exentos)</option>
                                                <option value="CREDITO_FISCAL">CREDITO_FISCAL (Contrib. Ordinario)</option>
                                            </select>
                                        </div>
                                        <div><label>Cta CxC Cashea</label><input value={config.cuentaCxcCasheaCodigo || ''} onChange={e => setConfig({ ...config, cuentaCxcCasheaCodigo: e.target.value })} style={{ width: '100%' }} /></div>
                                        <div><label>Cta CxC Reintegro</label><input value={config.cuentaCxcReintegroCodigo || ''} onChange={e => setConfig({ ...config, cuentaCxcReintegroCodigo: e.target.value })} style={{ width: '100%' }} /></div>
                                        <div><label>Cta Gasto Comisión</label><input value={config.cuentaGastoComisionCodigo || ''} onChange={e => setConfig({ ...config, cuentaGastoComisionCodigo: e.target.value })} style={{ width: '100%' }} /></div>
                                        <div><label>Cta Gasto Factoring</label><input value={config.cuentaGastoFactoringCodigo || ''} onChange={e => setConfig({ ...config, cuentaGastoFactoringCodigo: e.target.value })} style={{ width: '100%' }} /></div>
                                        <div><label>Cta Anticipado Comisión</label><input value={config.cuentaGastoAnticipadoComisionCodigo || ''} onChange={e => setConfig({ ...config, cuentaGastoAnticipadoComisionCodigo: e.target.value })} style={{ width: '100%' }} /></div>
                                        <div><label>Cta Anticipado Factoring</label><input value={config.cuentaGastoAnticipadoFactoringCodigo || ''} onChange={e => setConfig({ ...config, cuentaGastoAnticipadoFactoringCodigo: e.target.value })} style={{ width: '100%' }} /></div>
                                        <div><label>Cta Prov. Retenciones</label><input value={config.cuentaPasivoProvRetencionesCodigo || ''} onChange={e => setConfig({ ...config, cuentaPasivoProvRetencionesCodigo: e.target.value })} style={{ width: '100%' }} /></div>
                                        <div><label>Cta IVA Gasto Exento</label><input value={config.cuentaIvaGastoExentoCodigo || ''} onChange={e => setConfig({ ...config, cuentaIvaGastoExentoCodigo: e.target.value })} style={{ width: '100%' }} /></div>
                                        <div><label>Umbral Dif. (% AND)</label><input type="number" step="0.01" value={config.umbralDifPorcentaje ?? 1} onChange={e => setConfig({ ...config, umbralDifPorcentaje: num(e.target.value) })} style={{ width: '100%' }} /></div>
                                        <div><label>Umbral Dif. ($ USD AND)</label><input type="number" step="0.01" value={config.umbralDifMontoUSD ?? 0.5} onChange={e => setConfig({ ...config, umbralDifMontoUSD: num(e.target.value) })} style={{ width: '100%' }} /></div>
                                        <div><label>Cta Dif. Ret. IVA</label><input value={config.cuentaDifRetIvaCodigo || ''} onChange={e => setConfig({ ...config, cuentaDifRetIvaCodigo: e.target.value })} style={{ width: '100%' }} /></div>
                                        <div><label>Cta Dif. Ret. ISLR</label><input value={config.cuentaDifRetIslrCodigo || ''} onChange={e => setConfig({ ...config, cuentaDifRetIslrCodigo: e.target.value })} style={{ width: '100%' }} /></div>
                                        <div><label>Cta Dif. Redondeo IVA</label><input value={config.cuentaDifRedondeoIvaCodigo || ''} onChange={e => setConfig({ ...config, cuentaDifRedondeoIvaCodigo: e.target.value })} style={{ width: '100%' }} /></div>
                                        <div><label>Cta Dif. Cambio Factura</label><input value={config.cuentaDifCambioFacturaCodigo || ''} onChange={e => setConfig({ ...config, cuentaDifCambioFacturaCodigo: e.target.value })} style={{ width: '100%' }} /></div>
                                        <div><label>% Ret. ISLR</label><input type="number" step="0.01" value={config.porcentajeIslrComision} onChange={e => setConfig({ ...config, porcentajeIslrComision: num(e.target.value) })} style={{ width: '100%' }} /></div>
                                        <div style={{ display: 'flex', alignItems: 'center', gap: '6px' }}>
                                            <input type="checkbox" checked={Boolean(config.aplicaRetencionIva)} onChange={e => setConfig({ ...config, aplicaRetencionIva: e.target.checked })} />
                                            <label>Ret. IVA 75% (SPE)</label>
                                        </div>
                                        <div style={{ display: 'flex', alignItems: 'center', gap: '6px', gridColumn: '1 / -1' }}>
                                            <input
                                                id="chkDifTercerosCashea"
                                                type="checkbox"
                                                checked={Boolean(config.registrarDiferencialTerceros)}
                                                onChange={e => setConfig({ ...config, registrarDiferencialTerceros: e.target.checked })}
                                            />
                                            <label htmlFor="chkDifTercerosCashea">Contabilizar diferencial cambiario en pasivo a médicos (T1 vs T0)</label>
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
                                    <div>
                                        <label>Base Comisión</label>
                                        <select value={nuevoPlan.comisionSobreVentaTotal ? 'VENTA' : 'FINANCIADO'} onChange={e => setNuevoPlan({ ...nuevoPlan, comisionSobreVentaTotal: e.target.value === 'VENTA' })} style={{ width: '100%', padding: '8px' }}>
                                            <option value="VENTA">Sobre Venta Total (Estándar Cashea)</option>
                                            <option value="FINANCIADO">Sobre Financiado Desembolsado</option>
                                        </select>
                                    </div>
                                    <div><label>% Factoring (s/ Desembolsado)</label><input type="number" step="0.01" value={nuevoPlan.porcentajeDescuentoFactoring} onChange={e => setNuevoPlan({ ...nuevoPlan, porcentajeDescuentoFactoring: e.target.value })} style={{ width: '100%' }} /></div>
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
                                            <td>{num(p.porcentajeComisionTec)}% ({p.comisionSobreVentaTotal === false ? 's/ Financiado' : 's/ Venta Total'}) {p.aplicaIvaComision ? '+ IVA' : '(Exento)'}</td>
                                            <td>{num(p.porcentajeDescuentoFactoring)}% (s/ Desembolsado)</td>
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

            {/* MODAL MOMENTO 2: CIERRE FACTURA FISCAL CASHEA */}
            {modalFactura && (
                <div style={{ position: 'fixed', inset: 0, background: 'rgba(0,0,0,0.55)', display: 'flex', justifyContent: 'center', alignItems: 'center', zIndex: 1100, padding: '16px' }}>
                    <div className="modulo-container" style={{ width: '560px', maxWidth: '96vw', maxHeight: '92vh', overflowY: 'auto' }}>
                        <h3>📄 Momento 2 · Registrar Factura Fiscal Cashea ({modalFactura.numeroLote})</h3>
                        <small style={{ color: '#64748b', display: 'block', marginBottom: '10px' }}>
                            Anticipo Comisiones: {fmtBs(modalFactura.montoAnticipoComisionBs)} Bs · Provisión Retenciones: {fmtBs(num(modalFactura.montoPasivoProvRetIvaBs) + num(modalFactura.montoPasivoProvRetIslrBs))} Bs
                        </small>

                        <div style={{ display: 'grid', gridTemplateColumns: '1fr 1fr', gap: '8px' }}>
                            <div><label>N° Factura Cashea *</label><input required value={formFacturaM2.numeroFacturaCashea} onChange={e => setFormFacturaM2({ ...formFacturaM2, numeroFacturaCashea: e.target.value })} style={{ width: '100%' }} /></div>
                            <div><label>N° Control *</label><input required value={formFacturaM2.numeroControlCashea} onChange={e => setFormFacturaM2({ ...formFacturaM2, numeroControlCashea: e.target.value })} style={{ width: '100%' }} /></div>
                            <div style={{ gridColumn: '1 / -1', background: '#eef2ff', border: '1.5px solid #818cf8', borderRadius: '8px', padding: '8px', display: 'grid', gap: '6px' }}>
                                <div style={{ display: 'grid', gridTemplateColumns: '1fr 1fr', gap: '8px' }}>
                                    <div>
                                        <label>Fecha Factura *</label>
                                        <input
                                            type="date"
                                            required
                                            value={formFacturaM2.fechaFacturaCashea}
                                            onChange={e => {
                                                const nf = e.target.value;
                                                setFormFacturaM2(prev => ({ ...prev, fechaFacturaCashea: nf }));
                                                if (nf) sincronizarTasaFacturaM2(nf, modalFactura);
                                            }}
                                            style={{ width: '100%' }}
                                        />
                                    </div>
                                    <div>
                                        <label>Tasa BCV Factura (T2) *</label>
                                        <input
                                            type="number"
                                            step="0.0001"
                                            required
                                            value={formFacturaM2.tasaFacturaCasheaBCV}
                                            onChange={e => recalcularFacturaPorTasa(e.target.value, modalFactura)}
                                            style={{ width: '100%' }}
                                        />
                                    </div>
                                </div>
                                <div style={{ display: 'flex', alignItems: 'center', gap: '8px', flexWrap: 'wrap', fontSize: '0.76rem' }}>
                                    {cargandoTasaM2 ? (
                                        <span style={{ color: '#4338ca', fontWeight: 'bold' }}>⏳ Buscando tasa BCV…</span>
                                    ) : infoTasaM2 ? (
                                        infoTasaM2.encontrada && infoTasaM2.esFechaExacta ? (
                                            <span style={{ padding: '2px 8px', borderRadius: '999px', background: '#dcfce7', color: '#15803d', fontWeight: 'bold' }}>
                                                ✅ BCV oficial del {fmtFechaCorta(infoTasaM2.fechaTasaAplicada)}: {num(infoTasaM2.valorTasa).toFixed(4)} Bs./$
                                            </span>
                                        ) : (
                                            <>
                                                <span style={{ padding: '2px 8px', borderRadius: '999px', background: infoTasaM2.encontrada ? '#fef3c7' : '#fee2e2', color: infoTasaM2.encontrada ? '#92400e' : '#b91c1c', fontWeight: 'bold' }}>
                                                    {infoTasaM2.encontrada
                                                        ? `⚠️ Sin tasa exacta para ${fmtFechaCorta(infoTasaM2.fechaConsultada)}; usando última previa (${fmtFechaCorta(infoTasaM2.fechaTasaAplicada)}: ${num(infoTasaM2.valorTasa).toFixed(4)} Bs./$)`
                                                        : `❌ Sin tasa BCV para ${fmtFechaCorta(formFacturaM2.fechaFacturaCashea)}`}
                                                </span>
                                                <button
                                                    type="button"
                                                    disabled={importandoBcvM2}
                                                    onClick={() => importarBcvDeFecha(formFacturaM2.fechaFacturaCashea, 'M2', modalFactura)}
                                                    className="btn-secondary"
                                                    style={{ padding: '2px 8px', fontSize: '0.72rem' }}
                                                >
                                                    {importandoBcvM2 ? '⏳ Importando…' : '📥 Importar BCV de esta fecha'}
                                                </button>
                                            </>
                                        )
                                    ) : null}
                                    {avisoImportM2 && <span style={{ color: '#92400e' }}>{avisoImportM2}</span>}
                                </div>
                            </div>
                            <div><label>Base Imponible (Bs.) *</label><input type="number" step="0.01" required value={formFacturaM2.baseImponibleFacturaBs} onChange={e => recalcularRetencionesFactura(e.target.value, formFacturaM2.ivaFacturaBs)} style={{ width: '100%' }} /></div>
                            <div><label>IVA 16% SENIAT (Bs.) *</label><input type="number" step="0.01" required value={formFacturaM2.ivaFacturaBs} onChange={e => recalcularRetencionesFactura(formFacturaM2.baseImponibleFacturaBs, e.target.value)} style={{ width: '100%' }} /></div>
                            <div><label>Ret. IVA 75% (Bs.)</label><input type="number" step="0.01" value={formFacturaM2.retencionIvaSeniatBs} onChange={e => setFormFacturaM2({ ...formFacturaM2, retencionIvaSeniatBs: e.target.value })} style={{ width: '100%' }} /></div>
                            <div><label>Ret. ISLR 2% (Bs.)</label><input type="number" step="0.01" value={formFacturaM2.retencionIslrSeniatBs} onChange={e => setFormFacturaM2({ ...formFacturaM2, retencionIslrSeniatBs: e.target.value })} style={{ width: '100%' }} /></div>
                        </div>

                        {conflictoUmbral && (
                            <div style={{ marginTop: '12px', background: '#fef2f2', border: '1px solid #f87171', borderRadius: '8px', padding: '10px', color: '#991b1b', fontSize: '0.84rem' }}>
                                <strong>⚠️ Confirmación Requerida (Supera Umbral Estricto AND)</strong>
                                <p style={{ margin: '6px 0' }}>{conflictoUmbral.mensaje}</p>
                                <ul style={{ margin: '4px 0 8px 18px', padding: 0 }}>
                                    {(conflictoUmbral.desglose || []).map(d => (
                                        <li key={d.conceptoCodigo}><code>{d.conceptoCodigo}</code> ({d.naturaleza}): {fmtBs(d.montoBs)} Bs. (${fmt2(d.equivalenteUSD)})</li>
                                    ))}
                                </ul>
                                <button type="button" onClick={() => enviarCierreFacturaFiscal(true)} disabled={guardandoM2} className="btn-primary" style={{ background: '#dc2626' }}>
                                    ✅ Confirmar y Contabilizar Diferencia Superior al Umbral
                                </button>
                            </div>
                        )}

                        <div style={{ display: 'flex', gap: '10px', marginTop: '14px' }}>
                            <button type="button" onClick={() => enviarCierreFacturaFiscal(false)} disabled={guardandoM2} className="btn-primary" style={{ flex: 1 }}>
                                {guardandoM2 ? '⏳ Procesando...' : '💾 Cerrar Factura Fiscal'}
                            </button>
                            <button type="button" onClick={() => setModalFactura(null)} style={{ flex: 1, background: '#cbd5e1', border: 'none', borderRadius: '6px', cursor: 'pointer' }}>
                                Cancelar
                            </button>
                        </div>
                    </div>
                </div>
            )}

            {/* MODAL MOMENTO 2B: CERTIFICADO BURSÁTIL */}
            {modalCertificado && (
                <div style={{ position: 'fixed', inset: 0, background: 'rgba(0,0,0,0.55)', display: 'flex', justifyContent: 'center', alignItems: 'center', zIndex: 1100, padding: '16px' }}>
                    <form onSubmit={enviarCierreCertificado} className="modulo-container" style={{ width: '420px', maxWidth: '95vw' }}>
                        <h3>🏛️ Momento 2B · Certificado Bursátil ({modalCertificado.numeroLote})</h3>
                        <p>Anticipo Factoring por cerrar: <strong>{fmtBs(modalCertificado.montoAnticipoFactoringBs)} Bs.</strong></p>
                        <div style={{ display: 'grid', gap: '8px' }}>
                            <div><label>N° / Soporte Certificado Bursátil *</label><input required value={formCertM2B.soporteCasaBolsa} onChange={e => setFormCertM2B({ ...formCertM2B, soporteCasaBolsa: e.target.value })} placeholder="CB-2026-001" style={{ width: '100%' }} /></div>
                            <div><label>Fecha Certificado *</label><input type="date" required value={formCertM2B.fechaCertificadoBursatil} onChange={e => setFormCertM2B({ ...formCertM2B, fechaCertificadoBursatil: e.target.value })} style={{ width: '100%' }} /></div>
                        </div>
                        <div style={{ display: 'flex', gap: '10px', marginTop: '14px' }}>
                            <button type="submit" className="btn-primary" style={{ flex: 1 }}>💾 Cerrar Factoring</button>
                            <button type="button" onClick={() => setModalCertificado(null)} style={{ flex: 1, background: '#cbd5e1', border: 'none', borderRadius: '6px', cursor: 'pointer' }}>Cancelar</button>
                        </div>
                    </form>
                </div>
            )}
        </div>
    );
}
