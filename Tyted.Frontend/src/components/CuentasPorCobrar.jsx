import React, { useState, useEffect, useContext, useCallback, useMemo } from 'react';
import jsPDF from 'jspdf';
import autoTable from 'jspdf-autotable';
import * as XLSX from 'xlsx';
import { ConfigContext } from '../Context/ConfigContext';
import ModalNotasYAnulacion from './Clinica/ModalNotasYAnulacion';
import AuditoriaExpedienteCxc from './Clinica/AuditoriaExpedienteCxc';
import { imprimirHtmlEnIframe } from '../Utils/impresionClinica';
import {
    badgeEstadoDigital,
    abrirPdfDigitalOficial,
    reintentarTimbradoDigital,
    enviarCorreoDigital,
    rastrearCorreoDigital
} from '../Utils/posCore';

const escHtml = (str) => String(str ?? '')
    .replace(/&/g, '&amp;')
    .replace(/</g, '&lt;')
    .replace(/>/g, '&gt;')
    .replace(/"/g, '&quot;');

const fmtUsd = (n) => `$${Number(n || 0).toLocaleString('en-US', { minimumFractionDigits: 2, maximumFractionDigits: 2 })}`;
const fmtBs = (n) => `${Number(n || 0).toLocaleString('es-VE', { minimumFractionDigits: 2, maximumFractionDigits: 2 })} Bs.`;

const CuentasPorCobrar = () => {
    const { API_URL, tasa, empresaActiva, user } = useContext(ConfigContext);
    const empresaId = Number(empresaActiva?.id ?? 1);
    const tipoPerfil = String(empresaActiva?.tipoPerfil || 'CONTABLE').toUpperCase();
    const esClinica = tipoPerfil === 'ERP_CLINICA';
    const esOperativo = tipoPerfil === 'ERP_CLINICA' || tipoPerfil === 'ERP_COMERCIAL';
    const esSupervisor = ['AdminEmpresa', 'AdministradorSistema'].includes(empresaActiva?.rolEnEmpresa || user?.rol || '') || user?.rol === 'AdministradorSistema';
    const [vistaTab, setVistaTab] = useState('cartera'); // 'cartera' | 'auditoria'
    const [estadoFiltro, setEstadoFiltro] = useState('PENDIENTES'); // 'PENDIENTES' | 'PAGADAS' | 'TODAS'
    const [auditoriaTarget, setAuditoriaTarget] = useState(null);
    const [modalAbonos, setModalAbonos] = useState(null);
    const [notaCxcModal, setNotaCxcModal] = useState(null);
    const [cuentas, setCuentas] = useState([]);
    const [filtroCartera, setFiltroCartera] = useState(''); // '' | 'PACIENTE' | 'CASHEA' | 'REINTEGRO_RETENCION'
    const [busquedaCartera, setBusquedaCartera] = useState('');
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
    const [aplicaRetencionIva, setAplicaRetencionIva] = useState(false);
    const [numComprobanteRet, setNumComprobanteRet] = useState('');
    const [fechaCompRet, setFechaCompRet] = useState(() => new Date().toISOString().slice(0, 10));
    const [fechaRecepRet, setFechaRecepRet] = useState(() => new Date().toISOString().slice(0, 10));
    const [porcentajeRetIva, setPorcentajeRetIva] = useState(75);
    const [montoRetIvaBs, setMontoRetIvaBs] = useState('');

    const getAuthHeaders = useCallback((incluirJson = true) => {
        const token = localStorage.getItem("token");
        const headers = {
            'Authorization': `Bearer ${token}`
        };
        if (incluirJson) {
            headers['Content-Type'] = 'application/json';
        }
        return headers;
    }, []);

    useEffect(() => {
        if (!esOperativo && vistaTab !== 'cartera') setVistaTab('cartera');
    }, [esOperativo, vistaTab]);

    useEffect(() => {
        if (empresaId > 0) cargarCuentas();
        // eslint-disable-next-line react-hooks/exhaustive-deps
    }, [empresaId, filtroCartera, estadoFiltro]);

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
            setAplicaRetencionIva(false);
            setNumComprobanteRet('');
            const hoy = new Date().toISOString().slice(0, 10);
            setFechaCompRet(hoy);
            setFechaRecepRet(hoy);
            setPorcentajeRetIva(75);
            const ivaDisp = Math.max(0, Number(seleccionada.ivaMonedaExt || 0) - Number(seleccionada.yaRetenidoIvaBs || 0));
            const retDefaultBs = Math.round(ivaDisp * 0.75 * 100) / 100;
            setMontoRetIvaBs(retDefaultBs > 0 ? retDefaultBs.toFixed(2) : '');
            setMontoAbono(seleccionada.saldoRestanteUSD ? Number(seleccionada.saldoRestanteUSD).toFixed(2) : '');
        }
        // eslint-disable-next-line react-hooks/exhaustive-deps
    }, [seleccionada]);

const cargarCuentas = async () => {
        try {
            setLoading(true);
            const qsCartera = filtroCartera ? `&tipoCartera=${filtroCartera}` : '';
            const qsEstado = esOperativo ? `&estadoFiltro=${estadoFiltro}` : '';
            const res = await fetch(`${API_URL}/Pagos/cxc/pendientes?empresaId=${empresaId}${qsCartera}${qsEstado}`, {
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

    const tasaActual = Number(tasa) > 0 ? Number(tasa) : (Number(seleccionada?.tasaOrigenBCV) > 0 ? Number(seleccionada.tasaOrigenBCV) : 1);
    const retencionBsNum = aplicaRetencionIva ? Math.max(0, parseFloat(montoRetIvaBs || '0') || 0) : 0;
    const retencionUsdEquiv = aplicaRetencionIva && retencionBsNum > 0
        ? Math.round((retencionBsNum / tasaActual) * 100) / 100
        : 0;
    const abonoCashNum = Math.max(0, parseFloat(montoAbono || '0') || 0);

    const toggleRetencionIva = (activar) => {
        setAplicaRetencionIva(activar);
        if (!seleccionada) return;
        const saldo = Number(seleccionada.saldoRestanteUSD || 0);
        if (activar) {
            const ivaDisp = Math.max(0, Number(seleccionada.ivaMonedaExt || 0) - Number(seleccionada.yaRetenidoIvaBs || 0));
            const bsSugerido = Math.round(ivaDisp * (porcentajeRetIva / 100) * 100) / 100;
            if (bsSugerido > 0) {
                setMontoRetIvaBs(bsSugerido.toFixed(2));
                const usdSug = Math.round((bsSugerido / tasaActual) * 100) / 100;
                const neto = Math.max(0, Math.round((saldo - usdSug) * 100) / 100);
                setMontoAbono(neto.toFixed(2));
            }
        } else {
            setMontoAbono(saldo > 0 ? saldo.toFixed(2) : '');
        }
    };

    const cambiarPorcentajeRet = (nuevoPct) => {
        setPorcentajeRetIva(nuevoPct);
        if (!seleccionada) return;
        const ivaDisp = Math.max(0, Number(seleccionada.ivaMonedaExt || 0) - Number(seleccionada.yaRetenidoIvaBs || 0));
        const bsSugerido = Math.round(ivaDisp * (nuevoPct / 100) * 100) / 100;
        if (bsSugerido > 0) {
            setMontoRetIvaBs(bsSugerido.toFixed(2));
            const usdSug = Math.round((bsSugerido / tasaActual) * 100) / 100;
            const neto = Math.max(0, Math.round((Number(seleccionada.saldoRestanteUSD || 0) - usdSug) * 100) / 100);
            setMontoAbono(neto.toFixed(2));
        }
    };

    const registrarAbono = async (e) => {
        e.preventDefault();
        
        if (!aplicaRetencionIva && abonoCashNum <= 0) {
            alert('⚠️ Indique el monto a abonar en USD.');
            return;
        }
        if (aplicaRetencionIva) {
            if (!/^\d{14}$/.test(numComprobanteRet.trim())) {
                alert('⚠️ El N° de Comprobante de Retención debe tener 14 dígitos (formato AAAAMMSSSSSSSS).');
                return;
            }
            if (!fechaCompRet || !fechaRecepRet) {
                alert('⚠️ Indique Fecha de Comprobante y Fecha de Recepción.');
                return;
            }
            if (retencionBsNum <= 0) {
                alert('⚠️ El monto retenido de IVA (Bs.) debe ser mayor que cero.');
                return;
            }
        }
        if (abonoCashNum > 0 && !esMetodoEfectivo) {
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
            cuentaContableId: (abonoCashNum > 0 && esMetodoEfectivo) ? (cuentaContableId ? Number(cuentaContableId) : null) : null,
            cuentaBancariaId: (abonoCashNum > 0 && !esMetodoEfectivo) ? Number(cuentaBancariaId) : null,
            metodoPago: abonoCashNum > 0 ? metodoPago : 'Retención IVA',
            referencia: referencia.trim() || null,
            notas: referencia.trim() ? `Ref: ${referencia.trim()}` : '',
            tasaDeCambio: tasaActual,
            montoAbonadoMonedaBase: abonoCashNum,
            tieneRetencionIva: aplicaRetencionIva,
            numeroComprobanteRetencion: aplicaRetencionIva ? numComprobanteRet.trim() : null,
            fechaComprobanteRetencion: aplicaRetencionIva ? `${fechaCompRet}T12:00:00` : null,
            fechaRecepcionRetencion: aplicaRetencionIva ? `${fechaRecepRet}T12:00:00` : null,
            porcentajeRetencionIva: aplicaRetencionIva ? Number(porcentajeRetIva) : null,
            montoRetencionIvaBs: aplicaRetencionIva ? retencionBsNum : null,
            montoRetencionIvaUSD: aplicaRetencionIva ? retencionUsdEquiv : null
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

    const abrirHistorialAbonos = async (c) => {
        setModalAbonos({ cuenta: c, abonos: [], cargando: true });
        try {
            const res = await fetch(`${API_URL}/Pagos/cxc/abonos/${c.id}?empresaId=${empresaId}`, {
                headers: getAuthHeaders(false)
            });
            if (res.ok) {
                const data = await res.json();
                setModalAbonos({ cuenta: c, abonos: Array.isArray(data) ? data : (data?.$values || []), cargando: false });
            } else {
                setModalAbonos({ cuenta: c, abonos: [], cargando: false });
            }
        } catch {
            setModalAbonos({ cuenta: c, abonos: [], cargando: false });
        }
    };

    const abrirAuditoriaDesdeFila = (c) => {
        setSeleccionada(null);
        setModalAbonos(null);
        if (esClinica && c.historiaClinicaId) {
            setAuditoriaTarget({
                modo: 'HISTORIA',
                historiaClinicaId: c.historiaClinicaId,
                clienteId: c.pacienteId || c.clienteDeudorId || c.cliente?.id || null
            });
        } else {
            setAuditoriaTarget({
                modo: 'PAGADOR',
                historiaClinicaId: null,
                clienteId: c.clienteDeudorId || c.cliente?.id || null
            });
        }
        setVistaTab('auditoria');
    };

    const cuentasFiltradas = useMemo(() => {
        const q = busquedaCartera.trim().toUpperCase();
        if (!q) return cuentas;
        return cuentas.filter((c) => {
            const campos = [
                c.cliente?.nombre,
                c.cliente?.rif,
                c.pacienteNombre,
                c.numeroHistoriaClinica,
                c.numeroFactura,
                c.numeroControl,
                c.numeroOrdenCashea
            ];
            return campos.some((val) => String(val || '').toUpperCase().includes(q));
        });
    }, [cuentas, busquedaCartera]);

    const totalesCartera = useMemo(() => {
        const tasaNum = Number(tasa) > 0 ? Number(tasa) : 1;
        return cuentasFiltradas.reduce((acc, c) => {
            const orig = Number(c.totalOriginalUSD || 0);
            const saldo = Number(c.saldoRestanteUSD || 0);
            const abonado = Number(c.totalAbonadoUSD ?? Math.max(0, orig - saldo));
            acc.cantidad += 1;
            acc.totalOriginalUSD += orig;
            acc.totalAbonadoUSD += abonado;
            acc.saldoPendienteUSD += saldo;
            acc.saldoPendienteBs += saldo * tasaNum;
            return acc;
        }, { cantidad: 0, totalOriginalUSD: 0, totalAbonadoUSD: 0, saldoPendienteUSD: 0, saldoPendienteBs: 0 });
    }, [cuentasFiltradas, tasa]);

    const tituloReporteCartera = useMemo(() => {
        const prefijo = estadoFiltro === 'PAGADAS'
            ? 'REPORTE DE CUENTAS POR COBRAR COBRADAS (PAGADAS)'
            : estadoFiltro === 'TODAS'
                ? 'REPORTE GENERAL DE CUENTAS POR COBRAR (PENDIENTES Y COBRADAS)'
                : 'REPORTE DE CUENTAS POR COBRAR PENDIENTES';
        return filtroCartera ? `${prefijo} — CARTERA: ${filtroCartera}` : prefijo;
    }, [estadoFiltro, filtroCartera]);

    const exportarCarteraExcel = () => {
        if (!cuentasFiltradas.length) {
            alert('No hay cuentas en el filtro actual para exportar.');
            return;
        }
        const tasaNum = Number(tasa) > 0 ? Number(tasa) : 1;
        const filas = cuentasFiltradas.map((c) => {
            const orig = Number(c.totalOriginalUSD || 0);
            const saldo = Number(c.saldoRestanteUSD || 0);
            const abonado = Number(c.totalAbonadoUSD ?? Math.max(0, orig - saldo));
            return {
                DeudorPagador: c.cliente?.nombre || 'Deudor',
                RifCedula: c.cliente?.rif || '',
                Cartera: c.tipoCartera || 'PACIENTE',
                Paciente: c.pacienteNombre || '',
                HistoriaClinica: c.numeroHistoriaClinica || '',
                Factura: c.numeroFactura || (c.ventaId ? `#${c.ventaId}` : ''),
                Control: c.numeroControl || '',
                OrdenCashea: c.numeroOrdenCashea || '',
                FechaEmision: c.fechaEmision ? new Date(c.fechaEmision).toLocaleDateString('es-VE') : '',
                Vencimiento: c.fechaVencimiento ? new Date(c.fechaVencimiento).toLocaleDateString('es-VE') : '',
                Estado: c.estado || (saldo <= 0.005 ? 'Pagada' : 'Pendiente'),
                TotalOriginalUSD: Number(orig.toFixed(2)),
                TotalAbonadoUSD: Number(abonado.toFixed(2)),
                SaldoPendienteUSD: Number(saldo.toFixed(2)),
                SaldoPendienteBs: Number((saldo * tasaNum).toFixed(2)),
                CantidadAbonos: Number(c.cantidadAbonos || 0)
            };
        });
        const resumen = [
            { Concepto: 'Empresa', Valor: empresaActiva?.razonSocial || empresaActiva?.nombre || '' },
            { Concepto: 'RIF', Valor: empresaActiva?.rif || '' },
            { Concepto: 'Reporte', Valor: tituloReporteCartera },
            { Concepto: 'Tasa BCV Referencia', Valor: tasaNum },
            { Concepto: 'Cantidad de Cuentas', Valor: totalesCartera.cantidad },
            { Concepto: 'Total Original ($)', Valor: Number(totalesCartera.totalOriginalUSD.toFixed(2)) },
            { Concepto: 'Total Abonado ($)', Valor: Number(totalesCartera.totalAbonadoUSD.toFixed(2)) },
            { Concepto: 'Saldo Pendiente ($)', Valor: Number(totalesCartera.saldoPendienteUSD.toFixed(2)) },
            { Concepto: 'Saldo Pendiente (Bs.)', Valor: Number(totalesCartera.saldoPendienteBs.toFixed(2)) }
        ];
        const wb = XLSX.utils.book_new();
        XLSX.utils.book_append_sheet(wb, XLSX.utils.json_to_sheet(filas), 'Cuentas_Por_Cobrar');
        XLSX.utils.book_append_sheet(wb, XLSX.utils.json_to_sheet(resumen), 'Resumen');
        const hoy = new Date().toISOString().slice(0, 10);
        XLSX.writeFile(wb, `CxC_${estadoFiltro}_${hoy}.xlsx`);
    };

    const exportarCarteraPdf = () => {
        if (!cuentasFiltradas.length) {
            alert('No hay cuentas en el filtro actual para exportar.');
            return;
        }
        const tasaNum = Number(tasa) > 0 ? Number(tasa) : 1;
        const doc = new jsPDF({ orientation: 'landscape', unit: 'pt', format: 'letter' });
        doc.setFontSize(13);
        doc.setFont('helvetica', 'bold');
        doc.text(`${empresaActiva?.razonSocial || empresaActiva?.nombre || 'Empresa'} (${empresaActiva?.rif || ''})`, 36, 34);
        doc.setFontSize(10.5);
        doc.text(tituloReporteCartera, 36, 52);
        doc.setFontSize(8.5);
        doc.setFont('helvetica', 'normal');
        doc.text(`Emitido: ${new Date().toLocaleString('es-VE')}  |  Tasa Ref: ${tasaNum.toFixed(4)} Bs./$  |  Cuentas: ${totalesCartera.cantidad}`, 36, 67);

        autoTable(doc, {
            startY: 78,
            head: [['Deudor / Pagador', 'Paciente / HC', 'Factura / Ctrl', 'Vencimiento', 'Estado', 'Total ($)', 'Abonado ($)', 'Pendiente ($)', 'Pendiente (Bs.)']],
            body: cuentasFiltradas.map((c) => {
                const orig = Number(c.totalOriginalUSD || 0);
                const saldo = Number(c.saldoRestanteUSD || 0);
                const abonado = Number(c.totalAbonadoUSD ?? Math.max(0, orig - saldo));
                return [
                    `${c.cliente?.nombre || 'Deudor'}\n${c.cliente?.rif || ''} (${c.tipoCartera || 'PACIENTE'})`,
                    `${c.pacienteNombre || '—'}${c.numeroHistoriaClinica ? `\n${c.numeroHistoriaClinica}` : ''}`,
                    `${c.numeroFactura ? `Fact. ${c.numeroFactura}` : `#${c.ventaId || c.id}`}${c.numeroControl ? `\nCtrl: ${c.numeroControl}` : ''}`,
                    c.fechaVencimiento ? new Date(c.fechaVencimiento).toLocaleDateString('es-VE') : '—',
                    c.estado || (saldo <= 0.005 ? 'Pagada' : 'Pendiente'),
                    fmtUsd(orig),
                    fmtUsd(abonado),
                    fmtUsd(saldo),
                    fmtBs(saldo * tasaNum)
                ];
            }),
            foot: [[
                'TOTALES', '', '', '', `${totalesCartera.cantidad} reg.`,
                fmtUsd(totalesCartera.totalOriginalUSD),
                fmtUsd(totalesCartera.totalAbonadoUSD),
                fmtUsd(totalesCartera.saldoPendienteUSD),
                fmtBs(totalesCartera.saldoPendienteBs)
            ]],
            styles: { fontSize: 7.5, cellPadding: 3 },
            headStyles: { fillColor: [30, 41, 59] },
            footStyles: { fillColor: [241, 245, 249], textColor: [15, 23, 42], fontStyle: 'bold' }
        });

        const hoy = new Date().toISOString().slice(0, 10);
        doc.save(`CxC_${estadoFiltro}_${hoy}.pdf`);
    };

    const imprimirCarteraHtml = () => {
        if (!cuentasFiltradas.length) {
            alert('No hay cuentas en el filtro actual para imprimir.');
            return;
        }
        const tasaNum = Number(tasa) > 0 ? Number(tasa) : 1;
        const rowsHtml = cuentasFiltradas.map((c) => {
            const orig = Number(c.totalOriginalUSD || 0);
            const saldo = Number(c.saldoRestanteUSD || 0);
            const abonado = Number(c.totalAbonadoUSD ?? Math.max(0, orig - saldo));
            const estadoTxt = c.estado || (saldo <= 0.005 ? 'Pagada' : 'Pendiente');
            return `<tr>
                <td><b>${escHtml(c.cliente?.nombre || 'Deudor')}</b><br><small>${escHtml(c.cliente?.rif || '')} · ${escHtml(c.tipoCartera || 'PACIENTE')}</small></td>
                <td>${escHtml(c.pacienteNombre || '—')}${c.numeroHistoriaClinica ? `<br><small>${escHtml(c.numeroHistoriaClinica)}</small>` : ''}</td>
                <td>${escHtml(c.numeroFactura ? `Fact. ${c.numeroFactura}` : `#${c.ventaId || c.id}`)}${c.numeroControl ? `<br><small>Ctrl: ${escHtml(c.numeroControl)}</small>` : ''}</td>
                <td>${c.fechaVencimiento ? new Date(c.fechaVencimiento).toLocaleDateString('es-VE') : '—'}</td>
                <td>${escHtml(estadoTxt)}</td>
                <td style="text-align:right">${fmtUsd(orig)}</td>
                <td style="text-align:right;color:#15803d">${fmtUsd(abonado)}</td>
                <td style="text-align:right;font-weight:bold;color:${saldo > 0.005 ? '#b91c1c' : '#15803d'}">${fmtUsd(saldo)}</td>
                <td style="text-align:right">${fmtBs(saldo * tasaNum)}</td>
            </tr>`;
        }).join('');

        const html = `<!DOCTYPE html><html><head><meta charset="utf-8"><title>${escHtml(tituloReporteCartera)}</title>
        <style>
            @page { size: letter landscape; margin: 10mm; }
            body { font-family: Arial, sans-serif; font-size: 10.5px; color: #0f172a; margin: 0; }
            .hdr { border-bottom: 2px solid #1e293b; padding-bottom: 6px; margin-bottom: 10px; }
            table { width: 100%; border-collapse: collapse; }
            th, td { border: 1px solid #cbd5e1; padding: 4px 6px; vertical-align: top; }
            th { background: #1e293b; color: #fff; text-align: left; }
            tfoot td { background: #f1f5f9; font-weight: bold; }
        </style></head><body>
            <div class="hdr">
                <div style="font-weight:bold;">${escHtml(empresaActiva?.razonSocial || empresaActiva?.nombre || '')} · RIF: ${escHtml(empresaActiva?.rif || '')}</div>
                <h2 style="margin:4px 0;">${escHtml(tituloReporteCartera)}</h2>
                <div>Impreso: ${new Date().toLocaleString('es-VE')} · Tasa Ref: ${tasaNum.toFixed(4)} Bs./$ · Total Registros: ${totalesCartera.cantidad}</div>
            </div>
            <table>
                <thead><tr><th>Deudor / Pagador</th><th>Paciente / HC</th><th>Documento</th><th>Vencimiento</th><th>Estado</th><th style="text-align:right">Total ($)</th><th style="text-align:right">Abonado ($)</th><th style="text-align:right">Pendiente ($)</th><th style="text-align:right">Pendiente (Bs.)</th></tr></thead>
                <tbody>${rowsHtml}</tbody>
                <tfoot><tr>
                    <td colspan="5">TOTALES (${totalesCartera.cantidad} cuentas)</td>
                    <td style="text-align:right">${fmtUsd(totalesCartera.totalOriginalUSD)}</td>
                    <td style="text-align:right">${fmtUsd(totalesCartera.totalAbonadoUSD)}</td>
                    <td style="text-align:right">${fmtUsd(totalesCartera.saldoPendienteUSD)}</td>
                    <td style="text-align:right">${fmtBs(totalesCartera.saldoPendienteBs)}</td>
                </tr></tfoot>
            </table>
        </body></html>`;
        imprimirHtmlEnIframe(html);
    };

    const imprimirAbonosModal = () => {
        if (!modalAbonos) return;
        const c = modalAbonos.cuenta;
        const rowsHtml = (modalAbonos.abonos || []).map((a) => `<tr>
            <td>${new Date(a.fechaAbono).toLocaleString('es-VE')}</td>
            <td>${escHtml(a.metodoPago)}${a.bancoNombre ? ` · ${escHtml(a.bancoNombre)}` : ''}</td>
            <td>${escHtml(a.referencia || '—')}</td>
            <td style="text-align:right;font-weight:bold">${fmtUsd(a.montoAbonadoMonedaBase)}</td>
            <td style="text-align:right">${fmtBs(a.montoAbonadoBs)}</td>
            <td>${a.tieneRetencionIva ? `${escHtml(a.numeroComprobanteRetencion)} (${fmtBs(a.montoRetencionIvaBs)})` : '—'}</td>
            <td>${escHtml(a.usuario || '—')}${a.asientoContableId ? ` · Asiento #${a.asientoContableId}` : ''}</td>
        </tr>`).join('');

        const html = `<!DOCTYPE html><html><head><meta charset="utf-8"><title>Abonos Fact. ${escHtml(c.numeroFactura || c.id)}</title>
        <style>
            @page { size: letter portrait; margin: 12mm; }
            body { font-family: Arial, sans-serif; font-size: 11px; color: #0f172a; }
            table { width: 100%; border-collapse: collapse; margin-top: 10px; }
            th, td { border: 1px solid #cbd5e1; padding: 5px 6px; }
            th { background: #1e293b; color: #fff; text-align: left; }
        </style></head><body>
            <h3>HISTORIAL DE ABONOS — FACTURA ${escHtml(c.numeroFactura || `#${c.id}`)}</h3>
            <div><b>Empresa:</b> ${escHtml(empresaActiva?.razonSocial || empresaActiva?.nombre || '')} · <b>Pagador:</b> ${escHtml(c.cliente?.nombre || '')} (${escHtml(c.cliente?.rif || '')})</div>
            <div><b>Total Factura/CxC:</b> ${fmtUsd(c.totalOriginalUSD)} · <b>Saldo Pendiente:</b> ${fmtUsd(c.saldoRestanteUSD)} · <b>Impreso:</b> ${new Date().toLocaleString('es-VE')}</div>
            <table>
                <thead><tr><th>Fecha</th><th>Método / Banco</th><th>Referencia</th><th style="text-align:right">Monto ($)</th><th style="text-align:right">Monto (Bs.)</th><th>Ret. IVA</th><th>Usuario / Asiento</th></tr></thead>
                <tbody>${rowsHtml || '<tr><td colspan="7" style="text-align:center">Sin abonos registrados.</td></tr>'}</tbody>
            </table>
        </body></html>`;
        imprimirHtmlEnIframe(html);
    };

    return (
        <div className="modulo-container">
            <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', flexWrap: 'wrap', gap: '10px' }}>
                <h2>Cuentas por Cobrar (Clientes y Cashea)</h2>
                {esOperativo && (
                    <div style={{ display: 'flex', gap: '6px', flexWrap: 'wrap' }}>
                        <button
                            type="button"
                            onClick={() => setVistaTab('cartera')}
                            className={vistaTab === 'cartera' ? 'btn-primary' : 'btn-secondary'}
                            style={{ padding: '7px 12px', fontSize: '0.84rem' }}
                        >
                            📋 Cartera CxC
                        </button>
                        <button
                            type="button"
                            onClick={() => { setAuditoriaTarget(null); setVistaTab('auditoria'); }}
                            className={vistaTab === 'auditoria' ? 'btn-primary' : 'btn-secondary'}
                            style={{ padding: '7px 12px', fontSize: '0.84rem', background: vistaTab === 'auditoria' ? '#0f766e' : undefined }}
                        >
                            🔍 {esClinica ? 'Auditoría Historia Clínica / Pagador' : 'Auditoría Cliente / Estado de Cuenta'}
                        </button>
                    </div>
                )}
            </div>

            {esOperativo && vistaTab === 'auditoria' ? (
                <AuditoriaExpedienteCxc
                    empresaId={empresaId}
                    API_URL={API_URL}
                    getAuthHeaders={getAuthHeaders}
                    tipoPerfil={tipoPerfil}
                    modoInicial={auditoriaTarget?.modo || null}
                    historiaClinicaIdInicial={auditoriaTarget?.historiaClinicaId || null}
                    clienteIdInicial={auditoriaTarget?.clienteId || null}
                />
            ) : (
            <>
            <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', flexWrap: 'wrap', gap: '10px', marginTop: '10px' }}>
                {esOperativo ? (
                    <div style={{ display: 'flex', gap: '6px', flexWrap: 'wrap' }}>
                        {[
                            ['PENDIENTES', '⏳ Pendientes'],
                            ['PAGADAS', '✅ Cobradas / Pagadas'],
                            ['TODAS', '📋 Todas']
                        ].map(([val, lbl]) => (
                            <button key={val} onClick={() => setEstadoFiltro(val)} className={estadoFiltro === val ? 'btn-primary' : 'btn-secondary'} style={{ padding: '5px 10px', fontSize: '0.78rem' }}>
                                {lbl}
                            </button>
                        ))}
                    </div>
                ) : <div />}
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

            {/* Buscador rápido + Resumen + Botones Imprimir / PDF / Excel */}
            <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', flexWrap: 'wrap', gap: '10px', marginTop: '12px', padding: '10px 12px', background: '#f8fafc', border: '1px solid #cbd5e1', borderRadius: '8px' }}>
                <div style={{ display: 'flex', alignItems: 'center', gap: '8px', flexWrap: 'wrap', flex: 1 }}>
                    <input
                        type="text"
                        value={busquedaCartera}
                        onChange={(e) => setBusquedaCartera(e.target.value)}
                        placeholder="Filtrar por Pagador, Paciente, HC, Factura o Control..."
                        style={{ padding: '6px 10px', borderRadius: '6px', border: '1px solid #94a3b8', minWidth: '220px', flex: '1 1 220px', maxWidth: '340px' }}
                    />
                    <span style={{ fontSize: '0.8rem', color: '#334155' }}>
                        <b>{totalesCartera.cantidad}</b> ctas · Total: <b>{fmtUsd(totalesCartera.totalOriginalUSD)}</b> · Abonado: <b style={{ color: '#15803d' }}>{fmtUsd(totalesCartera.totalAbonadoUSD)}</b> · Pendiente: <b style={{ color: totalesCartera.saldoPendienteUSD > 0.005 ? '#dc2626' : '#15803d' }}>{fmtUsd(totalesCartera.saldoPendienteUSD)}</b>
                    </span>
                </div>
                <div style={{ display: 'flex', gap: '6px', flexWrap: 'wrap' }}>
                    <button type="button" onClick={imprimirCarteraHtml} style={{ background: '#334155', color: '#fff', border: 'none', borderRadius: '6px', padding: '6px 11px', fontSize: '0.8rem', fontWeight: 700, cursor: 'pointer' }}>
                        🖨️ Imprimir
                    </button>
                    <button type="button" onClick={exportarCarteraPdf} style={{ background: '#dc2626', color: '#fff', border: 'none', borderRadius: '6px', padding: '6px 11px', fontSize: '0.8rem', fontWeight: 700, cursor: 'pointer' }}>
                        📄 PDF
                    </button>
                    <button type="button" onClick={exportarCarteraExcel} style={{ background: '#16a34a', color: '#fff', border: 'none', borderRadius: '6px', padding: '6px 11px', fontSize: '0.8rem', fontWeight: 700, cursor: 'pointer' }}>
                        📊 Excel
                    </button>
                </div>
            </div>

            {loading ? <p>Cargando deudas...</p> : (
                <table style={{ marginTop: '14px' }}>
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
                        {cuentasFiltradas.length === 0 ? (
                            <tr><td colSpan="7" style={{ textAlign: 'center' }}>No hay cuentas para este filtro</td></tr>
                        ) : cuentasFiltradas.map(c => (
                            <tr key={c.id}>
                                <td>
                                    <strong>{c.cliente?.nombre || 'Deudor'}</strong>
                                    {c.tipoCartera && c.tipoCartera !== 'PACIENTE' && (
                                        <span style={{ marginLeft: '6px', padding: '2px 6px', borderRadius: '4px', fontSize: '0.7rem', fontWeight: 'bold', background: c.tipoCartera === 'CASHEA' ? '#ede9fe' : '#fef3c7', color: c.tipoCartera === 'CASHEA' ? '#6d28d9' : '#92400e' }}>
                                            {c.tipoCartera}
                                        </span>
                                    )}
                                    {c.estado === 'Pagada' && (
                                        <span style={{ marginLeft: '6px', padding: '2px 6px', borderRadius: '4px', fontSize: '0.7rem', fontWeight: 'bold', background: '#dcfce7', color: '#166534' }}>
                                            PAGADA
                                        </span>
                                    )}
                                    <br />
                                    <small style={{ color: '#64748b' }}>{c.cliente?.rif}</small>
                                    {c.pacienteNombre && (c.tipoCartera === 'CASHEA' || c.numeroHistoriaClinica || c.pacienteNombre !== c.cliente?.nombre) && (
                                        <div style={{ fontSize: '0.74rem', color: '#0f766e', fontWeight: 600 }}>
                                            Paciente: {c.pacienteNombre} {c.numeroHistoriaClinica ? `(${c.numeroHistoriaClinica})` : ''}
                                        </div>
                                    )}
                                </td>
                                <td>
                                    {c.numeroFactura ? `Fact. ${c.numeroFactura}` : (c.ventaId ? `#${c.ventaId}` : `Comp. #${c.compraId || c.id}`)}
                                    {c.formatoEmision === 'DIGITAL' && (() => {
                                        const b = badgeEstadoDigital(c.estadoTimbradoDigital || 'PENDIENTE');
                                        return (
                                            <span style={{ marginLeft: '5px', background: b.bg, color: b.color, padding: '1px 5px', borderRadius: '4px', fontSize: '0.66rem', fontWeight: 'bold' }}>
                                                {b.texto}
                                            </span>
                                        );
                                    })()}
                                    {c.numeroControl && <div style={{ fontSize: '0.72rem', color: '#475569', fontFamily: 'monospace' }}>Ctrl: {c.numeroControl}</div>}
                                    {c.numeroOrdenCashea && <div style={{ fontSize: '0.74rem', color: '#6d28d9' }}>Orden: {c.numeroOrdenCashea}</div>}
                                    {Number(c.tasaOrigenBCV) > 0 && <div style={{ fontSize: '0.72rem', color: '#64748b' }}>T0 BCV: {Number(c.tasaOrigenBCV).toFixed(4)}</div>}
                                </td>
                                <td>{new Date(c.fechaVencimiento).toLocaleDateString()}</td>
                                <td>
                                    ${c.totalOriginalUSD.toFixed(2)}
                                    {Number(c.totalAbonadoUSD) > 0.005 && (
                                        <div style={{ fontSize: '0.72rem', color: '#15803d' }}>Abonado: ${Number(c.totalAbonadoUSD).toFixed(2)}</div>
                                    )}
                                </td>
                                <td style={{ color: c.saldoRestanteUSD > 0.005 ? '#ef4444' : '#16a34a', fontWeight: 'bold' }}>
                                    ${c.saldoRestanteUSD.toFixed(2)}
                                </td>
                                <td style={{ color: '#2563eb' }}>
                                    {(c.saldoRestanteUSD * tasa).toLocaleString('es-VE')} Bs
                                </td>
                                <td style={{ whiteSpace: 'nowrap' }}>
                                    {c.saldoRestanteUSD > 0.005 && (
                                        <button 
                                            onClick={() => setSeleccionada(c)}
                                            className="btn-primary"
                                            style={{ padding: '5px 10px', fontSize: '0.8rem', marginRight: '4px' }}
                                        >
                                            💸 Abonar
                                        </button>
                                    )}
                                    {esOperativo && (
                                        <>
                                            <button
                                                type="button"
                                                onClick={() => abrirHistorialAbonos(c)}
                                                style={{ background: '#f1f5f9', color: '#0f172a', border: '1px solid #cbd5e1', borderRadius: '6px', padding: '5px 8px', fontSize: '0.76rem', cursor: 'pointer', marginRight: '4px', fontWeight: 700 }}
                                                title="Ver historial de abonos recibidos"
                                            >
                                                📜 Abonos ({c.cantidadAbonos || 0})
                                            </button>
                                            <button
                                                type="button"
                                                onClick={() => abrirAuditoriaDesdeFila(c)}
                                                style={{ background: '#ecfeff', color: '#0f766e', border: '1px solid #99f6e4', borderRadius: '6px', padding: '5px 8px', fontSize: '0.76rem', cursor: 'pointer', marginRight: '4px', fontWeight: 700 }}
                                                title="Abrir auditoría completa de esta historia / pagador"
                                            >
                                                🔍 Auditar
                                            </button>
                                        </>
                                    )}
                                    {c.ventaId && (
                                        <>
                                            <button
                                                type="button"
                                                onClick={() => setNotaCxcModal({
                                                    modo: 'NC',
                                                    venta: { ventaId: c.ventaId, numeroFactura: c.numeroFactura || `#${c.ventaId}`, tasaDeCambio: c.tasaOrigenBCV || tasa }
                                                })}
                                                style={{ background: '#fef3c7', color: '#92400e', border: '1px solid #f59e0b', borderRadius: '6px', padding: '5px 8px', fontSize: '0.78rem', cursor: 'pointer', marginRight: '4px', fontWeight: 'bold' }}
                                                title="Emitir Nota de Crédito sobre esta factura"
                                            >
                                                ➖ NC
                                            </button>
                                            <button
                                                type="button"
                                                onClick={() => setNotaCxcModal({
                                                    modo: 'ND',
                                                    venta: { ventaId: c.ventaId, numeroFactura: c.numeroFactura || `#${c.ventaId}`, tasaDeCambio: c.tasaOrigenBCV || tasa }
                                                })}
                                                style={{ background: '#ede9fe', color: '#5b21b6', border: '1px solid #8b5cf6', borderRadius: '6px', padding: '5px 8px', fontSize: '0.78rem', cursor: 'pointer', fontWeight: 'bold', marginRight: '4px' }}
                                                title="Emitir Nota de Débito sobre esta factura"
                                            >
                                                ➕ ND
                                            </button>
                                            {c.formatoEmision === 'DIGITAL' && (
                                                String(c.estadoTimbradoDigital || '').toUpperCase() === 'TIMBRADO' ? (
                                                    <>
                                                        <button type="button" onClick={() => abrirPdfDigitalOficial({ API_URL, headers: () => getAuthHeaders(true), empresaId, ventaId: c.ventaId }).catch((e) => alert(e.message))} style={{ background: '#dbeafe', color: '#1e3a8a', border: '1px solid #60a5fa', borderRadius: '6px', padding: '5px 7px', fontSize: '0.76rem', cursor: 'pointer', marginRight: '3px', fontWeight: 'bold' }} title="Descargar PDF oficial TFHKA">📄 PDF</button>
                                                        <button type="button" onClick={() => enviarCorreoDigital({ API_URL, headers: () => getAuthHeaders(true), empresaId, ventaId: c.ventaId, correoDefecto: c.clienteEmail || c.cliente?.email || '' }).then((r) => r && alert(`📧 ${r.mensaje}`)).catch((e) => alert(e.message))} style={{ background: '#e0f2fe', color: '#0369a1', border: '1px solid #38bdf8', borderRadius: '6px', padding: '5px 7px', fontSize: '0.76rem', cursor: 'pointer', marginRight: '3px' }} title="Enviar por correo TFHKA">📧</button>
                                                        <button type="button" onClick={() => rastrearCorreoDigital({ API_URL, headers: () => getAuthHeaders(true), empresaId, ventaId: c.ventaId }).then((r) => alert(`🔎 ${r.estadoCorreo}: ${r.mensaje || ''}`)).catch((e) => alert(e.message))} style={{ background: '#f1f5f9', color: '#334155', border: '1px solid #94a3b8', borderRadius: '6px', padding: '5px 7px', fontSize: '0.76rem', cursor: 'pointer' }} title="Rastrear correo">🔎</button>
                                                    </>
                                                ) : (
                                                    <button type="button" onClick={async () => { const r = await reintentarTimbradoDigital({ API_URL, headers: () => getAuthHeaders(true), empresaId, ventaId: c.ventaId }); alert(r.ok ? `Estado: ${r.estadoTimbrado} · Ctrl: ${r.numeroControl || '—'}` : r.message); await cargarCuentas(); }} style={{ background: '#fef3c7', color: '#92400e', border: '1px solid #f59e0b', borderRadius: '6px', padding: '5px 7px', fontSize: '0.76rem', cursor: 'pointer', fontWeight: 'bold' }} title="Reintentar timbrado digital TFHKA">🔄 Timbrar</button>
                                                )
                                            )}
                                        </>
                                    )}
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
                    <div className="modulo-container" style={{ width: '520px', maxWidth: '95vw', maxHeight: '92vh', overflowY: 'auto' }}>
                        <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', gap: '8px', flexWrap: 'wrap', marginBottom: '8px' }}>
                            <h3 style={{ margin: 0 }}>Registrar Abono / Cobranza</h3>
                            <div style={{ display: 'flex', gap: '6px', flexWrap: 'wrap', alignItems: 'center' }}>
                                {esOperativo && (
                                    <>
                                        <button
                                            type="button"
                                            onClick={() => {
                                                const target = seleccionada;
                                                setSeleccionada(null);
                                                abrirHistorialAbonos(target);
                                            }}
                                            style={{ background: '#f1f5f9', color: '#0f172a', border: '1px solid #cbd5e1', borderRadius: '6px', padding: '4px 8px', fontSize: '0.75rem', fontWeight: 700, cursor: 'pointer' }}
                                            title="Cambiar al historial de abonos de esta factura"
                                        >
                                            📜 Ver Abonos ({seleccionada.cantidadAbonos || 0})
                                        </button>
                                        <button
                                            type="button"
                                            onClick={() => abrirAuditoriaDesdeFila(seleccionada)}
                                            style={{ background: '#ecfeff', color: '#0f766e', border: '1px solid #99f6e4', borderRadius: '6px', padding: '4px 8px', fontSize: '0.75rem', fontWeight: 700, cursor: 'pointer' }}
                                            title="Cambiar a auditoría completa"
                                        >
                                            🔍 Auditar
                                        </button>
                                    </>
                                )}
                                <button type="button" onClick={() => setSeleccionada(null)} style={{ background: 'transparent', border: 'none', fontSize: '1.1rem', cursor: 'pointer', fontWeight: 700 }}>✕</button>
                            </div>
                        </div>
                        <p style={{ margin: '4px 0' }}>Cliente: <strong>{seleccionada.cliente?.nombre}</strong></p>
                        <p>
                            Deuda actual: <strong style={{ color: '#ef4444' }}>${seleccionada.saldoRestanteUSD.toFixed(2)}</strong>
                            {Number(seleccionada.ivaMonedaExt) > 0 && (
                                <span style={{ marginLeft: '10px', fontSize: '0.82rem', color: '#475569' }}>
                                    (IVA Factura: {Number(seleccionada.ivaMonedaExt).toLocaleString('es-VE', { minimumFractionDigits: 2 })} Bs.)
                                </span>
                            )}
                        </p>
                        
                        <form onSubmit={registrarAbono}>
                            <label>Monto neto a cobrar en Banco/Caja (USD $):</label>
                            <input 
                                type="number" 
                                step="0.01" 
                                min="0"
                                autoFocus
                                value={montoAbono}
                                onChange={(e) => setMontoAbono(e.target.value)}
                                placeholder="Ej: 10.50"
                                style={{ marginBottom: '12px' }}
                            />

                            {/* Bloque activable de Retención de IVA recibida del cliente/aseguradora */}
                            <div style={{ background: '#f8fafc', border: '1px solid #cbd5e1', borderRadius: '8px', padding: '10px', marginBottom: '12px' }}>
                                <label style={{ display: 'flex', alignItems: 'center', gap: '8px', cursor: 'pointer', fontWeight: 'bold', fontSize: '0.85rem', color: '#0f172a' }}>
                                    <input
                                        type="checkbox"
                                        checked={aplicaRetencionIva}
                                        onChange={(e) => toggleRetencionIva(e.target.checked)}
                                    />
                                    <span>🧾 Registrar Retención de IVA del cliente/aseguradora</span>
                                </label>

                                {aplicaRetencionIva && (
                                    <div style={{ marginTop: '10px', display: 'grid', gap: '8px' }}>
                                        <div style={{ display: 'grid', gridTemplateColumns: '2fr 1fr', gap: '8px' }}>
                                            <div>
                                                <label style={{ fontSize: '0.78rem' }}>N° Comprobante (14 díg.) *:</label>
                                                <input
                                                    type="text"
                                                    value={numComprobanteRet}
                                                    onChange={(e) => setNumComprobanteRet(e.target.value.replace(/\D/g, '').slice(0, 14))}
                                                    placeholder="20261200000001"
                                                    maxLength={14}
                                                    style={{ width: '100%', padding: '6px', borderRadius: '6px', border: '1px solid #94a3b8', fontFamily: 'monospace', boxSizing: 'border-box' }}
                                                />
                                            </div>
                                            <div>
                                                <label style={{ fontSize: '0.78rem' }}>% Retención:</label>
                                                <select
                                                    value={porcentajeRetIva}
                                                    onChange={(e) => cambiarPorcentajeRet(Number(e.target.value))}
                                                    style={{ width: '100%', padding: '6px', borderRadius: '6px', border: '1px solid #94a3b8' }}
                                                >
                                                    <option value={75}>75%</option>
                                                    <option value={100}>100%</option>
                                                </select>
                                            </div>
                                        </div>
                                        <div style={{ display: 'grid', gridTemplateColumns: '1fr 1fr', gap: '8px' }}>
                                            <div>
                                                <label style={{ fontSize: '0.78rem' }}>Fecha Comprobante *:</label>
                                                <input
                                                    type="date"
                                                    value={fechaCompRet}
                                                    onChange={(e) => setFechaCompRet(e.target.value)}
                                                    style={{ width: '100%', padding: '6px', borderRadius: '6px', border: '1px solid #94a3b8', boxSizing: 'border-box' }}
                                                />
                                            </div>
                                            <div>
                                                <label style={{ fontSize: '0.78rem' }}>Fecha Recepción *:</label>
                                                <input
                                                    type="date"
                                                    value={fechaRecepRet}
                                                    onChange={(e) => setFechaRecepRet(e.target.value)}
                                                    style={{ width: '100%', padding: '6px', borderRadius: '6px', border: '1px solid #94a3b8', boxSizing: 'border-box' }}
                                                />
                                            </div>
                                        </div>
                                        <div>
                                            <label style={{ fontSize: '0.78rem' }}>Monto IVA Retenido (Bs.) *:</label>
                                            <input
                                                type="number"
                                                step="0.01"
                                                min="0.01"
                                                value={montoRetIvaBs}
                                                onChange={(e) => setMontoRetIvaBs(e.target.value)}
                                                style={{ width: '100%', padding: '6px', borderRadius: '6px', border: '1px solid #0284c7', fontWeight: 'bold', boxSizing: 'border-box' }}
                                            />
                                            <small style={{ color: '#0369a1', display: 'block', marginTop: '4px' }}>
                                                Equiv. retención: <b>${retencionUsdEquiv.toFixed(2)} USD</b> (tasa {tasaActual.toFixed(4)}) ·
                                                Total rebajado de CxC: <b>${(abonoCashNum + retencionUsdEquiv).toFixed(2)} USD</b>
                                            </small>
                                        </div>
                                    </div>
                                )}
                            </div>
                            
                            {abonoCashNum > 0 && (
                            <>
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
                            </>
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

            {modalAbonos && (
                <div style={{
                    position: 'fixed', top: 0, left: 0, width: '100%', height: '100%',
                    background: 'rgba(0,0,0,0.5)', display: 'flex', justifyContent: 'center', alignItems: 'center', zIndex: 1000
                }}>
                    <div className="modulo-container" style={{ width: '800px', maxWidth: '96vw', maxHeight: '88vh', overflowY: 'auto' }}>
                        <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', gap: '8px', flexWrap: 'wrap', marginBottom: '10px' }}>
                            <h3 style={{ margin: 0 }}>
                                📜 Historial de Abonos — Fact. {modalAbonos.cuenta.numeroFactura || `#${modalAbonos.cuenta.id}`}
                            </h3>
                            <div style={{ display: 'flex', gap: '6px', flexWrap: 'wrap', alignItems: 'center' }}>
                                {modalAbonos.cuenta.saldoRestanteUSD > 0.005 && (
                                    <button
                                        type="button"
                                        onClick={() => {
                                            const c = modalAbonos.cuenta;
                                            setModalAbonos(null);
                                            setSeleccionada(c);
                                        }}
                                        className="btn-primary"
                                        style={{ padding: '5px 10px', fontSize: '0.76rem' }}
                                    >
                                        💸 Registrar Abono
                                    </button>
                                )}
                                {esOperativo && (
                                    <button
                                        type="button"
                                        onClick={() => abrirAuditoriaDesdeFila(modalAbonos.cuenta)}
                                        style={{ background: '#ecfeff', color: '#0f766e', border: '1px solid #99f6e4', borderRadius: '6px', padding: '5px 9px', fontSize: '0.76rem', fontWeight: 700, cursor: 'pointer' }}
                                    >
                                        🔍 Ver Auditoría
                                    </button>
                                )}
                                <button
                                    type="button"
                                    onClick={imprimirAbonosModal}
                                    style={{ background: '#334155', color: '#fff', border: 'none', borderRadius: '6px', padding: '5px 9px', fontSize: '0.76rem', fontWeight: 700, cursor: 'pointer' }}
                                >
                                    🖨️ Imprimir
                                </button>
                                <button type="button" onClick={() => setModalAbonos(null)} style={{ background: 'transparent', border: 'none', fontSize: '1.1rem', cursor: 'pointer', fontWeight: 700 }}>✕</button>
                            </div>
                        </div>
                        <p style={{ fontSize: '0.85rem', color: '#475569', marginTop: 0 }}>
                            Pagador: <b>{modalAbonos.cuenta.cliente?.nombre}</b> · Total: <b>${modalAbonos.cuenta.totalOriginalUSD.toFixed(2)}</b> · Saldo: <b>${modalAbonos.cuenta.saldoRestanteUSD.toFixed(2)}</b>
                        </p>
                        {modalAbonos.cargando ? <p>Cargando abonos...</p> : (
                            <table style={{ marginTop: 0, fontSize: '0.82rem' }}>
                                <thead>
                                    <tr>
                                        <th>Fecha</th>
                                        <th>Método / Banco</th>
                                        <th>Referencia</th>
                                        <th style={{ textAlign: 'right' }}>Monto ($)</th>
                                        <th style={{ textAlign: 'right' }}>Monto (Bs.)</th>
                                        <th>Retención IVA</th>
                                        <th>Usuario / Asiento</th>
                                    </tr>
                                </thead>
                                <tbody>
                                    {modalAbonos.abonos.length === 0 ? (
                                        <tr><td colSpan={7} style={{ textAlign: 'center', padding: '18px' }}>Sin abonos registrados en esta CxC.</td></tr>
                                    ) : modalAbonos.abonos.map((a) => (
                                        <tr key={a.id}>
                                            <td>{new Date(a.fechaAbono).toLocaleString('es-VE')}</td>
                                            <td>{a.metodoPago}{a.bancoNombre ? ` · ${a.bancoNombre}` : ''}</td>
                                            <td style={{ fontFamily: 'monospace' }}>{a.referencia || '—'}</td>
                                            <td style={{ textAlign: 'right', fontWeight: 700 }}>${Number(a.montoAbonadoMonedaBase || 0).toFixed(2)}</td>
                                            <td style={{ textAlign: 'right' }}>{Number(a.montoAbonadoBs || 0).toLocaleString('es-VE', { minimumFractionDigits: 2 })} Bs.</td>
                                            <td>{a.tieneRetencionIva ? `${a.numeroComprobanteRetencion} (${Number(a.montoRetencionIvaBs || 0).toFixed(2)} Bs.)` : '—'}</td>
                                            <td>{a.usuario || '—'}{a.asientoContableId ? ` · Asiento #${a.asientoContableId}` : ''}</td>
                                        </tr>
                                    ))}
                                </tbody>
                            </table>
                        )}
                    </div>
                </div>
            )}

            {notaCxcModal && (
                <ModalNotasYAnulacion
                    abierto={Boolean(notaCxcModal)}
                    modo={notaCxcModal.modo}
                    venta={notaCxcModal.venta}
                    empresaId={empresaId}
                    API_URL={API_URL}
                    headers={() => getAuthHeaders(true)}
                    modoEmision={empresaActiva?.formatoEmision || 'FORMA_LIBRE'}
                    numeroControlInicial=""
                    tasaActualBcv={tasa}
                    esSupervisor={esSupervisor}
                    onClose={() => setNotaCxcModal(null)}
                    onCompletado={async () => {
                        setNotaCxcModal(null);
                        await cargarCuentas();
                    }}
                />
            )}
            </>
            )}
        </div>
    );
};

export default CuentasPorCobrar;