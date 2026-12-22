import React, { useState, useEffect, useCallback } from 'react';
import jsPDF from 'jspdf';
import autoTable from 'jspdf-autotable';
import * as XLSX from 'xlsx';
import { imprimirHtmlEnIframe } from '../../Utils/impresionClinica';

const fmtUsd = (n) => `$${Number(n || 0).toLocaleString('en-US', { minimumFractionDigits: 2, maximumFractionDigits: 2 })}`;
const fmtBs = (n) => `${Number(n || 0).toLocaleString('es-VE', { minimumFractionDigits: 2, maximumFractionDigits: 2 })} Bs.`;
const fmtFecha = (f) => {
    if (!f) return '—';
    const d = new Date(f);
    if (Number.isNaN(d.getTime())) return '—';
    return d.toLocaleDateString('es-VE', { day: '2-digit', month: '2-digit', year: 'numeric' });
};
const fmtFechaHora = (f) => {
    if (!f) return '—';
    const d = new Date(f);
    if (Number.isNaN(d.getTime())) return '—';
    return d.toLocaleString('es-VE', {
        day: '2-digit', month: '2-digit', year: 'numeric',
        hour: '2-digit', minute: '2-digit'
    });
};

const escHtml = (str) => String(str ?? '')
    .replace(/&/g, '&amp;')
    .replace(/</g, '&lt;')
    .replace(/>/g, '&gt;')
    .replace(/"/g, '&quot;');

const badgeTipoEvento = (tipo) => {
    switch (tipo) {
        case 'NACIMIENTO_HC': return { bg: '#d1fae5', color: '#065f46', icon: '🩺' };
        case 'AUDITORIA_HC': return { bg: '#fef3c7', color: '#92400e', icon: '🔗' };
        case 'ANTICIPO_RECIBIDO': return { bg: '#e0f2fe', color: '#075985', icon: '💰' };
        case 'FACTURA_EMITIDA': return { bg: '#ede9fe', color: '#5b21b6', icon: '🧾' };
        case 'FACTURA_ANULADA': return { bg: '#fee2e2', color: '#991b1b', icon: '🚫' };
        case 'ABONO_CXC': return { bg: '#dcfce7', color: '#166534', icon: '💸' };
        case 'LIQUIDACION_CASHEA': return { bg: '#f3e8ff', color: '#6b21a8', icon: '🟣' };
        case 'NOTA_CREDITO': return { bg: '#ffedd5', color: '#9a3412', icon: '➖' };
        case 'NOTA_DEBITO': return { bg: '#dbeafe', color: '#1e40af', icon: '➕' };
        default: return { bg: '#f1f5f9', color: '#334155', icon: '•' };
    }
};

const AuditoriaExpedienteCxc = ({
    empresaId,
    API_URL,
    getAuthHeaders,
    tipoPerfil = 'ERP_CLINICA',
    modoInicial = null,
    historiaClinicaIdInicial = null,
    clienteIdInicial = null
}) => {
    const esClinica = String(tipoPerfil || '').toUpperCase() === 'ERP_CLINICA';
    const [modo, setModo] = useState(() => {
        if (!esClinica) return 'PAGADOR';
        if (modoInicial === 'PAGADOR' || modoInicial === 'HISTORIA') return modoInicial;
        if (clienteIdInicial && !historiaClinicaIdInicial) return 'PAGADOR';
        return 'HISTORIA';
    });

    const [termino, setTermino] = useState('');
    const [resultados, setResultados] = useState([]);
    const [buscando, setBuscando] = useState(false);

    const [detalle, setDetalle] = useState(null);
    const [cargandoDetalle, setCargandoDetalle] = useState(false);
    const [errorDetalle, setErrorDetalle] = useState('');
    const [mostrandoBuscador, setMostrandoBuscador] = useState(!(historiaClinicaIdInicial || clienteIdInicial));
    const [subTab, setSubTab] = useState('timeline'); // timeline | facturas | contrapartes | anticipos
    const [expandidas, setExpandidas] = useState({});

    const buscarObjetivos = useCallback(async (modoActual, term) => {
        if (!empresaId || empresaId <= 0) return;
        setBuscando(true);
        try {
            const url = `${API_URL}/HistoriasClinicas/auditoria-financiera/buscar?empresaId=${empresaId}&modo=${encodeURIComponent(modoActual)}&termino=${encodeURIComponent(term || '')}`;
            const res = await fetch(url, { headers: getAuthHeaders(false) });
            if (res.ok) {
                const data = await res.json();
                setResultados(Array.isArray(data) ? data : (data?.$values || []));
            }
        } catch (err) {
            console.error('Error buscando objetivos de auditoría:', err);
        } finally {
            setBuscando(false);
        }
    }, [API_URL, empresaId, getAuthHeaders]);

    const cargarDetalle = useCallback(async (modoTarget, hcId, cliId) => {
        if (!empresaId || empresaId <= 0) return;
        setCargandoDetalle(true);
        setErrorDetalle('');
        try {
            const qs = new URLSearchParams({
                empresaId: String(empresaId),
                modo: modoTarget
            });
            if (hcId) qs.set('historiaClinicaId', String(hcId));
            if (cliId) qs.set('clienteId', String(cliId));

            const res = await fetch(`${API_URL}/HistoriasClinicas/auditoria-financiera/detalle?${qs.toString()}`, {
                headers: getAuthHeaders(false)
            });
            if (!res.ok) {
                const errTxt = await res.text();
                let msg = errTxt;
                try { msg = JSON.parse(errTxt)?.message || errTxt; } catch { /* noop */ }
                setErrorDetalle(msg || 'No se pudo cargar la auditoría.');
                setDetalle(null);
                return;
            }
            const data = await res.json();
            setDetalle(data);
            setMostrandoBuscador(false);
            setExpandidas({});
        } catch {
            setErrorDetalle('Error de conexión al consultar la auditoría.');
        } finally {
            setCargandoDetalle(false);
        }
    }, [API_URL, empresaId, getAuthHeaders]);

    useEffect(() => {
        if (!esClinica && modo !== 'PAGADOR') setModo('PAGADOR');
    }, [esClinica, modo]);

    useEffect(() => {
        buscarObjetivos(modo, termino);
        // eslint-disable-next-line react-hooks/exhaustive-deps
    }, [empresaId, modo]);

    useEffect(() => {
        if (historiaClinicaIdInicial || clienteIdInicial) {
            const m = !esClinica
                ? 'PAGADOR'
                : (modoInicial || (historiaClinicaIdInicial ? 'HISTORIA' : 'PAGADOR'));
            setModo(m);
            cargarDetalle(m, historiaClinicaIdInicial, clienteIdInicial);
        }
        // eslint-disable-next-line react-hooks/exhaustive-deps
    }, [historiaClinicaIdInicial, clienteIdInicial, modoInicial]);

    const toggleExpandida = (ventaId) => {
        setExpandidas((prev) => ({ ...prev, [ventaId]: !prev[ventaId] }));
    };

    const exportarExcel = () => {
        if (!detalle) return;
        const wb = XLSX.utils.book_new();
        const cab = detalle.cabecera || {};
        const res = detalle.resumen || {};

        const hojaResumen = [
            { Campo: 'Empresa', Valor: `${detalle.empresaNombre} (${detalle.empresaRif})` },
            { Campo: 'Modo Auditoría', Valor: detalle.modo === 'HISTORIA' ? 'Por Historia Clínica / Paciente' : 'Por Pagador / Cliente' },
            { Campo: 'Historia Clínica', Valor: cab.numeroHistoria || 'N/A' },
            { Campo: 'Fecha Nacimiento HC', Valor: cab.fechaNacimientoHistoria ? fmtFechaHora(cab.fechaNacimientoHistoria) : 'N/A' },
            { Campo: 'Titular / Cliente', Valor: cab.nombre || '' },
            { Campo: 'Cédula / RIF', Valor: cab.rifCedula || '' },
            { Campo: 'Anticipos Recibidos ($)', Valor: Number(res.totalAnticiposRecibidosUSD || 0) },
            { Campo: 'Anticipos Aplicados ($)', Valor: Number(res.totalAnticiposAplicadosUSD || 0) },
            { Campo: 'Saldo Anticipos Disponibles ($)', Valor: Number(res.saldoAnticiposDisponiblesUSD || 0) },
            { Campo: 'Total Facturado FAC ($)', Valor: Number(res.totalFacturadoUSD || 0) },
            { Campo: 'Total Facturado FAC (Bs.)', Valor: Number(res.totalFacturadoBs || 0) },
            { Campo: 'Total Notas Débito ($)', Valor: Number(res.totalNotasDebitoUSD || 0) },
            { Campo: 'Total Notas Crédito ($)', Valor: Number(res.totalNotasCreditoUSD || 0) },
            { Campo: 'Neto Facturado ($)', Valor: Number(res.netoFacturadoUSD || 0) },
            { Campo: 'Pagado en Caja al Emitir ($)', Valor: Number(res.totalPagadoCajaAlEmitirUSD || 0) },
            { Campo: 'Abonos CxC Efectivo/Banco ($)', Valor: Number(res.totalAbonadoCxcCashUSD || 0) },
            { Campo: 'Retenciones IVA Recibidas ($ eq.)', Valor: Number(res.totalRetencionesIvaUSD || 0) },
            { Campo: 'Retenciones IVA Recibidas (Bs.)', Valor: Number(res.totalRetencionesIvaBs || 0) },
            { Campo: 'Liquidado vía Cashea ($)', Valor: Number(res.totalLiquidadoCasheaUSD || 0) },
            { Campo: 'Saldo Pendiente CxC ($)', Valor: Number(res.saldoPendienteCxcUSD || 0) },
            { Campo: 'Saldo Pendiente CxC Est. (Bs.)', Valor: Number(res.saldoPendienteCxcBsEstimado || 0) }
        ];
        XLSX.utils.book_append_sheet(wb, XLSX.utils.json_to_sheet(hojaResumen), 'Resumen');

        const hojaTimeline = (detalle.lineaTiempo || []).map((t) => ({
            Fecha: fmtFechaHora(t.fecha),
            Evento: t.tipoEvento,
            Titulo: t.titulo,
            Descripcion: t.descripcion,
            Paciente: t.pacienteNombre || '',
            Pagador: t.pagadorNombre || '',
            Referencia: t.referencia || '',
            MontoUSD: t.montoUSD ?? '',
            MontoBs: t.montoBs ?? '',
            TasaBCV: t.tasaDeCambio ?? '',
            Usuario: t.usuario || '',
            Supervisor: t.supervisor || '',
            Estado: t.estado || ''
        }));
        XLSX.utils.book_append_sheet(wb, XLSX.utils.json_to_sheet(hojaTimeline), 'Linea_Tiempo');

        const filasFact = [];
        for (const f of detalle.facturas || []) {
            filasFact.push({
                TipoRegistro: 'FACTURA',
                Documento: f.numeroFactura,
                Control: f.numeroControl || '',
                Fecha: fmtFechaHora(f.fechaVenta),
                EstadoFiscal: f.estadoFiscal,
                Condicion: f.condicionResumen,
                HistoriaClinica: f.numeroHistoriaClinica || '',
                Paciente: f.pacienteNombre || '',
                Pagador: f.pagadorNombre || '',
                PagadorRIF: f.pagadorRif || '',
                CartaAval: f.numeroCartaAval || '',
                TotalUSD: f.totalUSD,
                TotalBs: f.totalBs,
                TasaBCV: f.tasaDeCambio,
                AnticipoUSD: f.totalAnticipoAplicadoUSD,
                CajaEmisionUSD: f.totalPagadoCajaUSD,
                AbonosCxcUSD: f.totalAbonadoCxcUSD,
                LiquidadoCasheaUSD: f.totalLiquidadoCasheaUSD,
                SaldoPendienteCxCUSD: f.saldoPendienteCxCUSD,
                Usuario: f.usuario || ''
            });
            for (const cxc of f.cuentasPorCobrar || []) {
                for (const ab of cxc.abonos || []) {
                    filasFact.push({
                        TipoRegistro: 'ABONO_CXC',
                        Documento: `Fact. ${f.numeroFactura} / CxC #${cxc.id}`,
                        Control: ab.referencia || ab.numeroComprobanteRetencion || '',
                        Fecha: fmtFechaHora(ab.fechaAbono),
                        EstadoFiscal: cxc.estado,
                        Condicion: `${ab.metodoPago}${ab.bancoNombre ? ' · ' + ab.bancoNombre : ''}`,
                        HistoriaClinica: f.numeroHistoriaClinica || '',
                        Paciente: f.pacienteNombre || '',
                        Pagador: cxc.deudorNombre || f.pagadorNombre,
                        PagadorRIF: cxc.deudorRif || '',
                        CartaAval: '',
                        TotalUSD: ab.montoTotalAplicadoUSD,
                        TotalBs: ab.montoAbonadoBs ?? '',
                        TasaBCV: ab.tasaDeCambio ?? '',
                        AnticipoUSD: '',
                        CajaEmisionUSD: '',
                        AbonosCxcUSD: ab.montoTotalAplicadoUSD,
                        LiquidadoCasheaUSD: '',
                        SaldoPendienteCxCUSD: '',
                        Usuario: ab.usuario || ''
                    });
                }
            }
            for (const n of f.notasAjuste || []) {
                filasFact.push({
                    TipoRegistro: n.tipoDocumento,
                    Documento: `${n.tipoDocumento} ${n.numeroFactura} (orig. ${f.numeroFactura})`,
                    Control: n.numeroControl || '',
                    Fecha: fmtFechaHora(n.fechaVenta),
                    EstadoFiscal: n.isAnulada ? 'Anulada' : 'Vigente',
                    Condicion: n.tipoAjuste || '',
                    HistoriaClinica: f.numeroHistoriaClinica || '',
                    Paciente: f.pacienteNombre || '',
                    Pagador: f.pagadorNombre || '',
                    PagadorRIF: f.pagadorRif || '',
                    CartaAval: '',
                    TotalUSD: n.totalUSD,
                    TotalBs: n.totalBs,
                    TasaBCV: n.tasaDeCambio,
                    AnticipoUSD: '',
                    CajaEmisionUSD: '',
                    AbonosCxcUSD: '',
                    LiquidadoCasheaUSD: '',
                    SaldoPendienteCxCUSD: '',
                    Usuario: n.usuario || ''
                });
            }
        }
        XLSX.utils.book_append_sheet(wb, XLSX.utils.json_to_sheet(filasFact), 'Facturas_y_Abonos');

        const hojaAnt = (detalle.anticipos || []).map((a) => ({
            Id: a.id,
            Fecha: fmtFechaHora(a.fecha),
            Departamento: a.departamento || '',
            Metodo: a.metodoPago,
            Banco: a.bancoNombre || 'Caja',
            Referencia: a.referencia || '',
            MontoUSD: a.montoUSD,
            MontoVES: a.montoVES,
            TasaBCV: a.tasaDeCambio,
            SaldoDisponibleUSD: a.saldoDisponibleUSD,
            Estado: a.estado,
            Usuario: a.usuario || ''
        }));
        XLSX.utils.book_append_sheet(wb, XLSX.utils.json_to_sheet(hojaAnt), 'Anticipos');

        if ((detalle.historialIdentidad || []).length > 0) {
            const hojaId = detalle.historialIdentidad.map((e) => ({
                Fecha: fmtFechaHora(e.fecha),
                Evento: e.tipoEvento,
                HistoriaAntes: e.historiaAnterior || '',
                HistoriaDespues: e.historiaNueva || '',
                CedulaAntes: e.cedulaAnterior || '',
                CedulaDespues: e.cedulaNueva || '',
                Motivo: e.motivo || '',
                Solicitante: e.usuarioSolicitante || '',
                Supervisor: e.supervisorAutorizador || '',
                RegistrosReasignados: e.registrosReasignados || ''
            }));
            XLSX.utils.book_append_sheet(wb, XLSX.utils.json_to_sheet(hojaId), 'Historial_Identidad');
        }

        const slug = (cab.numeroHistoria || cab.nombre || 'Expediente').replace(/[^a-zA-Z0-9_-]/g, '_');
        XLSX.writeFile(wb, `Auditoria_${slug}.xlsx`);
    };

    const exportarPdf = () => {
        if (!detalle) return;
        const doc = new jsPDF({ orientation: 'landscape', unit: 'pt', format: 'letter' });
        const cab = detalle.cabecera || {};
        const res = detalle.resumen || {};

        doc.setFontSize(13);
        doc.setFont('helvetica', 'bold');
        doc.text(`${detalle.empresaNombre} (${detalle.empresaRif})`, 36, 36);
        doc.setFontSize(11);
        doc.text(
            detalle.modo === 'HISTORIA'
                ? `AUDITORÍA DE HISTORIA CLÍNICA: ${cab.numeroHistoria || 'S/HC'} — ${cab.nombre || ''}`
                : `AUDITORÍA DE CUENTA PAGADOR / CLIENTE: ${cab.nombre || ''}`,
            36, 54
        );
        doc.setFontSize(9);
        doc.setFont('helvetica', 'normal');
        doc.text(
            `Cédula/RIF: ${cab.rifCedula || 'S/R'}  |  Nacimiento HC: ${cab.fechaNacimientoHistoria ? fmtFechaHora(cab.fechaNacimientoHistoria) : 'N/A'}  |  Emitido: ${fmtFechaHora(new Date())}`,
            36, 70
        );

        autoTable(doc, {
            startY: 82,
            head: [[
                'Facturado ($)', 'Notas Créd. ($)', 'Notas Déb. ($)', 'Anticipos Rec. ($)',
                'Caja Emisión ($)', 'Abonos CxC ($)', 'Ret. IVA ($ eq.)', 'Cashea Liq. ($)', 'Saldo Pend. ($)'
            ]],
            body: [[
                fmtUsd(res.totalFacturadoUSD),
                fmtUsd(res.totalNotasCreditoUSD),
                fmtUsd(res.totalNotasDebitoUSD),
                fmtUsd(res.totalAnticiposRecibidosUSD),
                fmtUsd(res.totalPagadoCajaAlEmitirUSD),
                fmtUsd(res.totalAbonadoCxcCashUSD),
                fmtUsd(res.totalRetencionesIvaUSD),
                fmtUsd(res.totalLiquidadoCasheaUSD),
                fmtUsd(res.saldoPendienteCxcUSD)
            ]],
            styles: { fontSize: 8 },
            headStyles: { fillColor: [30, 41, 59] }
        });

        autoTable(doc, {
            startY: (doc.lastAutoTable?.finalY || 120) + 14,
            head: [['Fecha', 'Evento / Documento', 'Paciente', 'Pagador', 'Referencia', 'Monto ($)', 'Monto (Bs.)', 'Usuario / Sup.', 'Estado']],
            body: (detalle.lineaTiempo || []).map((t) => [
                fmtFechaHora(t.fecha),
                `${t.titulo}\n${t.descripcion || ''}`,
                t.pacienteNombre || '—',
                t.pagadorNombre || '—',
                t.referencia || '—',
                t.montoUSD != null ? fmtUsd(t.montoUSD) : '—',
                t.montoBs != null ? fmtBs(t.montoBs) : '—',
                [t.usuario, t.supervisor ? `Sup: ${t.supervisor}` : ''].filter(Boolean).join(' / ') || '—',
                t.estado || '—'
            ]),
            styles: { fontSize: 7.5, cellPadding: 3 },
            headStyles: { fillColor: [37, 99, 235] }
        });

        const slug = (cab.numeroHistoria || cab.nombre || 'Expediente').replace(/[^a-zA-Z0-9_-]/g, '_');
        doc.save(`Auditoria_${slug}.pdf`);
    };

    const imprimirReporte = () => {
        if (!detalle) return;
        const cab = detalle.cabecera || {};
        const res = detalle.resumen || {};

        const filasFactHtml = (detalle.facturas || []).map((f) => {
            const subEventos = [];
            for (const ap of f.anticiposAplicados || []) {
                subEventos.push(`<li><b>Anticipo #${ap.anticipoId}</b> (${fmtFecha(ap.fechaAnticipo)} · ${escHtml(ap.metodoPago)}${ap.referencia ? ' Ref: ' + escHtml(ap.referencia) : ''}): <b>${fmtUsd(ap.montoAplicadoUSD)}</b> (${fmtBs(ap.montoAplicadoBs)})</li>`);
            }
            for (const p of f.pagosCaja || []) {
                subEventos.push(`<li><b>Caja al emitir</b> (${escHtml(p.metodoPago)}${p.bancoNombre ? ' · ' + escHtml(p.bancoNombre) : ''}${p.referencia ? ' · Ref: ' + escHtml(p.referencia) : ''}): <b>${fmtUsd(p.montoUSD)}</b> (${fmtBs(p.montoBs)})</li>`);
            }
            for (const cxc of f.cuentasPorCobrar || []) {
                subEventos.push(`<li><b>CxC #${cxc.id}</b> [${escHtml(cxc.tipoCartera)}] Deudor: ${escHtml(cxc.deudorNombre)} · Orig: ${fmtUsd(cxc.montoTotalUSD)} · Pend: <b>${fmtUsd(cxc.saldoPendienteUSD)}</b> (${escHtml(cxc.estado)})</li>`);
                for (const ab of cxc.abonos || []) {
                    subEventos.push(`<li style="margin-left:14px;">↳ <b>Abono ${fmtFechaHora(ab.fechaAbono)}</b> · ${escHtml(ab.metodoPago)}${ab.bancoNombre ? ' · ' + escHtml(ab.bancoNombre) : ''}${ab.referencia ? ' · Ref: ' + escHtml(ab.referencia) : ''} · <b>${fmtUsd(ab.montoTotalAplicadoUSD)}</b>${ab.montoAbonadoBs ? ` (${fmtBs(ab.montoAbonadoBs)})` : ''}${ab.tieneRetencionIva ? ` · Ret. IVA ${escHtml(ab.numeroComprobanteRetencion)} (${fmtBs(ab.montoRetencionIvaBs)})` : ''}${ab.usuario ? ` · Cajero: ${escHtml(ab.usuario)}` : ''}</li>`);
                }
            }
            if (f.cashea) {
                subEventos.push(`<li><b>Cashea Orden ${escHtml(f.cashea.numeroOrdenCashea)}</b>: Financiado ${fmtUsd(f.cashea.montoFinanciadoUSD)} · Pendiente ${fmtUsd(f.cashea.montoPendienteUSD)} (${escHtml(f.cashea.estado)})</li>`);
                for (const lq of f.cashea.liquidaciones || []) {
                    subEventos.push(`<li style="margin-left:14px;">↳ Lote ${escHtml(lq.numeroLote)} (${fmtFecha(lq.fechaLiquidacion)}): ${fmtUsd(lq.montoFinanciadoLiquidadoUSD)} · Ref: ${escHtml(lq.referenciaBancaria || '—')}</li>`);
                }
            }
            for (const n of f.notasAjuste || []) {
                subEventos.push(`<li><b>${escHtml(n.tipoDocumento)} #${escHtml(n.numeroFactura)}</b> (${fmtFechaHora(n.fechaVenta)} · ${escHtml(n.tipoAjuste || '')}): ${fmtUsd(n.totalUSD)} (${fmtBs(n.totalBs)}) — ${escHtml(n.motivoAjuste || '')}</li>`);
            }
            return `
              <tr>
                <td><b>${escHtml(f.numeroFactura)}</b><br><small>Ctrl: ${escHtml(f.numeroControl || '—')}</small><br><small>${fmtFechaHora(f.fechaVenta)}</small></td>
                <td>${escHtml(f.pacienteNombre || '—')}<br><small>${escHtml(f.numeroHistoriaClinica || '')}</small></td>
                <td>${escHtml(f.pagadorNombre)}<br><small>${escHtml(f.pagadorRif || 'S/R')}</small></td>
                <td>${escHtml(f.condicionResumen)}<br><small>${escHtml(f.estadoFiscal)}</small></td>
                <td style="text-align:right"><b>${fmtUsd(f.totalUSD)}</b><br><small>${fmtBs(f.totalBs)}</small></td>
                <td style="text-align:right; color:${f.saldoPendienteCxCUSD > 0.005 ? '#b91c1c' : '#15803d'}"><b>${fmtUsd(f.saldoPendienteCxCUSD)}</b></td>
              </tr>
              <tr>
                <td colspan="6" style="background:#f8fafc; font-size:10.5px; padding:6px 10px;">
                  <ul style="margin:0; padding-left:16px;">${subEventos.length ? subEventos.join('') : '<li>Sin movimientos adicionales registrados.</li>'}</ul>
                </td>
              </tr>`;
        }).join('');

        const timelineHtml = (detalle.lineaTiempo || []).map((t) => `
            <tr>
              <td>${fmtFechaHora(t.fecha)}</td>
              <td><b>${escHtml(t.titulo)}</b><br><small>${escHtml(t.descripcion)}</small></td>
              <td>${escHtml(t.pacienteNombre || '—')}</td>
              <td>${escHtml(t.pagadorNombre || '—')}</td>
              <td>${escHtml(t.referencia || '—')}</td>
              <td style="text-align:right">${t.montoUSD != null ? fmtUsd(t.montoUSD) : '—'}</td>
              <td style="text-align:right">${t.montoBs != null ? fmtBs(t.montoBs) : '—'}</td>
              <td>${escHtml([t.usuario, t.supervisor ? `Sup: ${t.supervisor}` : ''].filter(Boolean).join(' / ') || '—')}</td>
            </tr>
        `).join('');

        const html = `<!DOCTYPE html><html><head><meta charset="utf-8"><title>Auditoría ${escHtml(cab.numeroHistoria || cab.nombre)}</title>
        <style>
            @page { size: letter portrait; margin: 12mm; }
            body { font-family: Arial, sans-serif; color: #0f172a; font-size: 11px; margin: 0; }
            h2, h3 { margin: 0 0 6px 0; }
            .hdr { border-bottom: 2px solid #1e293b; padding-bottom: 8px; margin-bottom: 10px; }
            .kpis { display: grid; grid-template-columns: repeat(4, 1fr); gap: 6px; margin-bottom: 12px; }
            .kpi { border: 1px solid #cbd5e1; border-radius: 5px; padding: 6px 8px; background: #f8fafc; }
            .kpi small { color: #475569; display: block; font-size: 9.5px; }
            .kpi b { font-size: 12px; }
            table { width: 100%; border-collapse: collapse; margin-bottom: 12px; font-size: 10.5px; }
            th, td { border: 1px solid #cbd5e1; padding: 5px 6px; vertical-align: top; }
            th { background: #1e293b; color: #fff; text-align: left; }
        </style></head><body>
            <div class="hdr">
                <div style="font-size:12px;font-weight:bold;">${escHtml(detalle.empresaNombre)} · RIF: ${escHtml(detalle.empresaRif)}</div>
                <h2>${detalle.modo === 'HISTORIA' ? 'AUDITORÍA INTEGRAL DE HISTORIA CLÍNICA' : 'AUDITORÍA DE CUENTA PAGADOR / CLIENTE'}</h2>
                <div>
                    ${cab.numeroHistoria ? `<b>Historia:</b> ${escHtml(cab.numeroHistoria)} · ` : ''}
                    ${cab.fechaNacimientoHistoria ? `<b>Nacimiento HC:</b> ${fmtFechaHora(cab.fechaNacimientoHistoria)} · ` : ''}
                    <b>Titular:</b> ${escHtml(cab.nombre)} · <b>Cédula/RIF:</b> ${escHtml(cab.rifCedula || 'S/R')}
                    · <b>Impreso:</b> ${fmtFechaHora(new Date())}
                </div>
            </div>
            <div class="kpis">
                <div class="kpi"><small>Facturado Bruto / Neto</small><b>${fmtUsd(res.totalFacturadoUSD)} / ${fmtUsd(res.netoFacturadoUSD)}</b></div>
                <div class="kpi"><small>Anticipos Rec. / Disp.</small><b>${fmtUsd(res.totalAnticiposRecibidosUSD)} / ${fmtUsd(res.saldoAnticiposDisponiblesUSD)}</b></div>
                <div class="kpi"><small>Cobrado (Caja + CxC + Ret + Cashea)</small><b>${fmtUsd(Number(res.totalPagadoCajaAlEmitirUSD || 0) + Number(res.totalAbonadoCxcCashUSD || 0) + Number(res.totalRetencionesIvaUSD || 0) + Number(res.totalLiquidadoCasheaUSD || 0))}</b></div>
                <div class="kpi"><small>Saldo Pendiente CxC</small><b style="color:${res.saldoPendienteCxcUSD > 0.005 ? '#b91c1c' : '#15803d'}">${fmtUsd(res.saldoPendienteCxcUSD)} (${fmtBs(res.saldoPendienteCxcBsEstimado)})</b></div>
            </div>
            <h3>1. Facturas y Trazabilidad de Cobros / Abonos / Notas</h3>
            <table>
                <thead><tr><th>Factura</th><th>Paciente</th><th>Pagador</th><th>Condición</th><th>Total</th><th>Pendiente</th></tr></thead>
                <tbody>${filasFactHtml || '<tr><td colspan="6" style="text-align:center">Sin facturas registradas.</td></tr>'}</tbody>
            </table>
            <h3>2. Línea de Tiempo Cronológica</h3>
            <table>
                <thead><tr><th>Fecha</th><th>Evento</th><th>Paciente</th><th>Pagador</th><th>Ref.</th><th>USD</th><th>Bs.</th><th>Usuario</th></tr></thead>
                <tbody>${timelineHtml || '<tr><td colspan="8" style="text-align:center">Sin eventos.</td></tr>'}</tbody>
            </table>
        </body></html>`;

        imprimirHtmlEnIframe(html);
    };

    return (
        <div style={{ marginTop: '12px' }}>
            {/* Barra superior: selector Paciente/Historia vs Pagador + Buscador (se oculta al abrir un expediente para no dividir la pantalla) */}
            {(mostrandoBuscador || (!detalle && !cargandoDetalle)) && (
            <div style={{ background: '#f8fafc', border: '1px solid #cbd5e1', borderRadius: '10px', padding: '14px', marginBottom: '14px' }}>
                <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', flexWrap: 'wrap', gap: '10px', marginBottom: '10px' }}>
                    <div style={{ display: 'flex', gap: '6px', flexWrap: 'wrap' }}>
                        {esClinica && (
                            <button
                                type="button"
                                onClick={() => { setModo('HISTORIA'); setDetalle(null); }}
                                className={modo === 'HISTORIA' ? 'btn-primary' : 'btn-secondary'}
                                style={{ padding: '7px 12px', fontSize: '0.84rem' }}
                            >
                                🩺 Por Historia Clínica / Paciente
                            </button>
                        )}
                        <button
                            type="button"
                            onClick={() => { setModo('PAGADOR'); setDetalle(null); }}
                            className={modo === 'PAGADOR' ? 'btn-primary' : 'btn-secondary'}
                            style={{ padding: '7px 12px', fontSize: '0.84rem' }}
                        >
                            🧾 {esClinica ? 'Por Pagador / Aseguradora / Tercero' : 'Por Cliente / Pagador'}
                        </button>
                    </div>
                    <div style={{ display: 'flex', alignItems: 'center', gap: '8px', flexWrap: 'wrap' }}>
                        <small style={{ color: '#475569' }}>
                            {modo === 'HISTORIA'
                                ? 'Audita desde el nacimiento de la Historia Clínica (HC) hasta sus facturas, abonos, anticipos y pagadores.'
                                : 'Audita todas las facturas, abonos, retenciones y saldos donde este cliente actuó como pagador.'}
                        </small>
                        {detalle && (
                            <button
                                type="button"
                                onClick={() => setMostrandoBuscador(false)}
                                className="btn-secondary"
                                style={{ padding: '5px 10px', fontSize: '0.78rem', fontWeight: 700 }}
                            >
                                ⬅ Volver al expediente abierto
                            </button>
                        )}
                    </div>
                </div>

                <form
                    onSubmit={(e) => { e.preventDefault(); buscarObjetivos(modo, termino); }}
                    style={{ display: 'flex', gap: '8px', flexWrap: 'wrap' }}
                >
                    <input
                        type="text"
                        value={termino}
                        onChange={(e) => setTermino(e.target.value)}
                        placeholder={modo === 'HISTORIA'
                            ? 'Buscar por N° Historia (HC-000001), Cédula o Nombre del paciente...'
                            : 'Buscar por RIF/Cédula o Razón Social del pagador/cliente...'}
                        style={{ flex: 1, minWidth: '250px', padding: '8px 12px', borderRadius: '6px', border: '1px solid #94a3b8' }}
                    />
                    <button type="submit" className="btn-primary" disabled={buscando} style={{ padding: '8px 16px' }}>
                        {buscando ? 'Buscando...' : '🔍 Buscar'}
                    </button>
                </form>

                {/* Resultados de búsqueda */}
                {resultados.length > 0 && (
                    <div style={{ marginTop: '10px', maxHeight: '210px', overflow: 'auto', border: '1px solid #e2e8f0', borderRadius: '8px', background: '#fff' }}>
                        <table style={{ width: '100%', minWidth: '640px', marginTop: 0, fontSize: '0.81rem' }}>
                            <thead>
                                <tr>
                                    {modo === 'HISTORIA' && <th style={{ whiteSpace: 'nowrap' }}>Historia</th>}
                                    <th>{modo === 'HISTORIA' ? 'Paciente' : 'Cliente / Pagador'}</th>
                                    <th style={{ whiteSpace: 'nowrap' }}>Cédula / RIF</th>
                                    {modo === 'HISTORIA' && <th style={{ whiteSpace: 'nowrap' }}>Nacimiento HC</th>}
                                    <th style={{ textAlign: 'right', whiteSpace: 'nowrap' }}>Facturas</th>
                                    <th style={{ textAlign: 'right', whiteSpace: 'nowrap' }}>Saldo Pend.</th>
                                    <th></th>
                                </tr>
                            </thead>
                            <tbody>
                                {resultados.map((r, idx) => (
                                    <tr key={`${r.historiaClinicaId || 0}-${r.clienteId || 0}-${idx}`}>
                                        {modo === 'HISTORIA' && (
                                            <td style={{ whiteSpace: 'nowrap' }}>
                                                <span style={{ fontWeight: 700, fontFamily: 'monospace', color: '#0f766e' }}>
                                                    {r.numeroHistoria}
                                                </span>
                                                {!r.activa && (
                                                    <span style={{ marginLeft: '5px', fontSize: '0.7rem', background: '#fef3c7', color: '#92400e', padding: '1px 5px', borderRadius: '4px' }}>
                                                        FUSIONADA
                                                    </span>
                                                )}
                                            </td>
                                        )}
                                        <td>
                                            <b>{r.nombre}</b>
                                            {modo === 'PAGADOR' && r.numeroHistoria && (
                                                <span style={{ marginLeft: '6px', fontSize: '0.72rem', background: '#d1fae5', color: '#065f46', padding: '1px 6px', borderRadius: '4px' }}>
                                                    {r.numeroHistoria}
                                                </span>
                                            )}
                                        </td>
                                        <td style={{ fontFamily: 'monospace', whiteSpace: 'nowrap' }}>{r.rifCedula || 'S/R'}</td>
                                        {modo === 'HISTORIA' && <td style={{ whiteSpace: 'nowrap' }}>{fmtFecha(r.fechaCreacion)}</td>}
                                        <td style={{ textAlign: 'right' }}>{r.cantidadFacturas}</td>
                                        <td style={{ textAlign: 'right', fontWeight: 700, color: r.saldoPendienteUSD > 0.005 ? '#dc2626' : '#16a34a' }}>
                                            {fmtUsd(r.saldoPendienteUSD)}
                                        </td>
                                        <td style={{ textAlign: 'right' }}>
                                            <button
                                                type="button"
                                                onClick={() => cargarDetalle(modo, r.historiaClinicaId, r.clienteId)}
                                                className="btn-primary"
                                                style={{ padding: '4px 10px', fontSize: '0.78rem' }}
                                            >
                                                📊 Auditar
                                            </button>
                                        </td>
                                    </tr>
                                ))}
                            </tbody>
                        </table>
                    </div>
                )}
            </div>
            )}

            {cargandoDetalle && <p style={{ textAlign: 'center', color: '#475569' }}>Cargando trazabilidad completa del expediente...</p>}
            {errorDetalle && (
                <div style={{ background: '#fee2e2', color: '#991b1b', padding: '10px 14px', borderRadius: '8px', marginBottom: '12px', fontWeight: 600 }}>
                    ⚠️ {errorDetalle}
                </div>
            )}

            {detalle && !cargandoDetalle && !mostrandoBuscador && (
                <div>
                    {/* Cabecera del expediente + Botones de Intercambio / Impresión / PDF / Excel */}
                    <div style={{ background: '#0f172a', color: '#f8fafc', borderRadius: '10px', padding: '14px 16px', marginBottom: '12px' }}>
                        <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'flex-start', flexWrap: 'wrap', gap: '12px' }}>
                            <div>
                                <div style={{ fontSize: '0.76rem', color: '#94a3b8', textTransform: 'uppercase', letterSpacing: '0.04em' }}>
                                    {detalle.modo === 'HISTORIA' ? 'Expediente de Historia Clínica' : 'Auditoría de Pagador / Cliente Fiscal'}
                                </div>
                                <h3 style={{ margin: '4px 0', color: '#fff', display: 'flex', alignItems: 'center', gap: '8px', flexWrap: 'wrap' }}>
                                    {detalle.cabecera.numeroHistoria && (
                                        <span style={{ background: '#0d9488', color: '#fff', padding: '2px 8px', borderRadius: '6px', fontSize: '0.9rem', fontFamily: 'monospace' }}>
                                            {detalle.cabecera.numeroHistoria}
                                        </span>
                                    )}
                                    <span>{detalle.cabecera.nombre}</span>
                                </h3>
                                <div style={{ fontSize: '0.83rem', color: '#cbd5e1', display: 'flex', gap: '14px', flexWrap: 'wrap' }}>
                                    <span>🪪 Doc: <b>{detalle.cabecera.rifCedula || 'S/R'}</b></span>
                                    {detalle.cabecera.fechaNacimientoHistoria && (
                                        <span>📅 Nacimiento HC: <b>{fmtFechaHora(detalle.cabecera.fechaNacimientoHistoria)}</b></span>
                                    )}
                                    {detalle.cabecera.telefono && <span>📞 {detalle.cabecera.telefono}</span>}
                                    {detalle.cabecera.email && <span>✉️ {detalle.cabecera.email}</span>}
                                </div>
                            </div>

                            <div style={{ display: 'flex', gap: '6px', flexWrap: 'wrap' }}>
                                <button
                                    type="button"
                                    onClick={() => setMostrandoBuscador(true)}
                                    style={{ background: '#1e293b', color: '#e2e8f0', border: '1px solid #475569', borderRadius: '6px', padding: '7px 10px', fontSize: '0.8rem', fontWeight: 700, cursor: 'pointer' }}
                                >
                                    🔁 Cambiar Expediente
                                </button>
                                {esClinica && detalle.modo === 'PAGADOR' && detalle.cabecera.historiaClinicaId && (
                                    <button
                                        type="button"
                                        onClick={() => {
                                            setModo('HISTORIA');
                                            cargarDetalle('HISTORIA', detalle.cabecera.historiaClinicaId, detalle.cabecera.clienteId);
                                        }}
                                        style={{ background: '#0d9488', color: '#fff', border: 'none', borderRadius: '6px', padding: '7px 10px', fontSize: '0.8rem', fontWeight: 700, cursor: 'pointer' }}
                                    >
                                        🩺 Ver como Historia ({detalle.cabecera.numeroHistoria})
                                    </button>
                                )}
                                {esClinica && detalle.modo === 'HISTORIA' && detalle.cabecera.clienteId && (
                                    <button
                                        type="button"
                                        onClick={() => {
                                            setModo('PAGADOR');
                                            cargarDetalle('PAGADOR', null, detalle.cabecera.clienteId);
                                        }}
                                        style={{ background: '#2563eb', color: '#fff', border: 'none', borderRadius: '6px', padding: '7px 10px', fontSize: '0.8rem', fontWeight: 700, cursor: 'pointer' }}
                                    >
                                        🧾 Ver como Pagador
                                    </button>
                                )}
                                <button
                                    type="button"
                                    onClick={imprimirReporte}
                                    style={{ background: '#334155', color: '#fff', border: '1px solid #475569', borderRadius: '6px', padding: '7px 12px', fontSize: '0.8rem', fontWeight: 700, cursor: 'pointer' }}
                                >
                                    🖨️ Imprimir
                                </button>
                                <button
                                    type="button"
                                    onClick={exportarPdf}
                                    style={{ background: '#dc2626', color: '#fff', border: 'none', borderRadius: '6px', padding: '7px 12px', fontSize: '0.8rem', fontWeight: 700, cursor: 'pointer' }}
                                >
                                    📄 PDF
                                </button>
                                <button
                                    type="button"
                                    onClick={exportarExcel}
                                    style={{ background: '#16a34a', color: '#fff', border: 'none', borderRadius: '6px', padding: '7px 12px', fontSize: '0.8rem', fontWeight: 700, cursor: 'pointer' }}
                                >
                                    📊 Excel
                                </button>
                            </div>
                        </div>
                    </div>

                    {/* KPIs financieros */}
                    <div style={{ display: 'grid', gridTemplateColumns: 'repeat(auto-fit, minmax(175px, 1fr))', gap: '8px', marginBottom: '14px' }}>
                        <div style={{ background: '#fff', border: '1px solid #cbd5e1', borderRadius: '8px', padding: '10px' }}>
                            <div style={{ fontSize: '0.75rem', color: '#64748b' }}>Facturado ({detalle.resumen.cantidadFacturas} FAC)</div>
                            <div style={{ fontSize: '1.05rem', fontWeight: 800, color: '#0f172a' }}>{fmtUsd(detalle.resumen.totalFacturadoUSD)}</div>
                            <div style={{ fontSize: '0.75rem', color: '#475569' }}>Neto c/ NC-ND: <b>{fmtUsd(detalle.resumen.netoFacturadoUSD)}</b></div>
                        </div>
                        <div style={{ background: '#fff', border: '1px solid #cbd5e1', borderRadius: '8px', padding: '10px' }}>
                            <div style={{ fontSize: '0.75rem', color: '#64748b' }}>Anticipos Recibidos</div>
                            <div style={{ fontSize: '1.05rem', fontWeight: 800, color: '#0369a1' }}>{fmtUsd(detalle.resumen.totalAnticiposRecibidosUSD)}</div>
                            <div style={{ fontSize: '0.75rem', color: '#475569' }}>Disp: <b>{fmtUsd(detalle.resumen.saldoAnticiposDisponiblesUSD)}</b> · Apl: {fmtUsd(detalle.resumen.totalAnticiposAplicadosUSD)}</div>
                        </div>
                        <div style={{ background: '#fff', border: '1px solid #cbd5e1', borderRadius: '8px', padding: '10px' }}>
                            <div style={{ fontSize: '0.75rem', color: '#64748b' }}>Cobrado en Caja + CxC ({detalle.resumen.cantidadAbonos} abonos)</div>
                            <div style={{ fontSize: '1.05rem', fontWeight: 800, color: '#15803d' }}>
                                {fmtUsd(Number(detalle.resumen.totalPagadoCajaAlEmitirUSD || 0) + Number(detalle.resumen.totalAbonadoCxcCashUSD || 0))}
                            </div>
                            <div style={{ fontSize: '0.75rem', color: '#475569' }}>
                                Caja: {fmtUsd(detalle.resumen.totalPagadoCajaAlEmitirUSD)} · Abonos: {fmtUsd(detalle.resumen.totalAbonadoCxcCashUSD)}
                            </div>
                        </div>
                        <div style={{ background: '#fff', border: '1px solid #cbd5e1', borderRadius: '8px', padding: '10px' }}>
                            <div style={{ fontSize: '0.75rem', color: '#64748b' }}>Retenciones IVA / Cashea</div>
                            <div style={{ fontSize: '1.05rem', fontWeight: 800, color: '#6d28d9' }}>
                                {fmtUsd(Number(detalle.resumen.totalRetencionesIvaUSD || 0) + Number(detalle.resumen.totalLiquidadoCasheaUSD || 0))}
                            </div>
                            <div style={{ fontSize: '0.75rem', color: '#475569' }}>
                                Ret: {fmtBs(detalle.resumen.totalRetencionesIvaBs)} · Cashea: {fmtUsd(detalle.resumen.totalLiquidadoCasheaUSD)}
                            </div>
                        </div>
                        <div style={{ background: detalle.resumen.saldoPendienteCxcUSD > 0.005 ? '#fef2f2' : '#f0fdf4', border: `1px solid ${detalle.resumen.saldoPendienteCxcUSD > 0.005 ? '#fca5a5' : '#86efac'}`, borderRadius: '8px', padding: '10px' }}>
                            <div style={{ fontSize: '0.75rem', color: '#64748b' }}>Saldo Pendiente CxC</div>
                            <div style={{ fontSize: '1.1rem', fontWeight: 800, color: detalle.resumen.saldoPendienteCxcUSD > 0.005 ? '#b91c1c' : '#15803d' }}>
                                {fmtUsd(detalle.resumen.saldoPendienteCxcUSD)}
                            </div>
                            <div style={{ fontSize: '0.75rem', color: '#475569' }}>
                                Ref: {fmtBs(detalle.resumen.saldoPendienteCxcBsEstimado)}
                            </div>
                        </div>
                    </div>

                    {/* Sub-tabs de la auditoría */}
                    <div style={{ display: 'flex', gap: '6px', flexWrap: 'wrap', marginBottom: '12px' }}>
                        {[
                            ['timeline', `⏱️ Línea de Tiempo (${(detalle.lineaTiempo || []).length})`],
                            ['facturas', `🧾 Facturas y Abonos (${(detalle.facturas || []).length})`],
                            ['contrapartes', detalle.modo === 'HISTORIA'
                                ? `🤝 Pagadores Involucrados (${(detalle.ResumenContrapartes || detalle.resumenContrapartes || []).length})`
                                : `🩺 Pacientes Cubiertos (${(detalle.ResumenContrapartes || detalle.resumenContrapartes || []).length})`],
                            ['anticipos', `💰 Anticipos (${(detalle.anticipos || []).length}) & Identidad (${(detalle.historialIdentidad || []).length})`]
                        ].map(([k, lbl]) => (
                            <button
                                key={k}
                                type="button"
                                onClick={() => setSubTab(k)}
                                className={subTab === k ? 'btn-primary' : 'btn-secondary'}
                                style={{ padding: '6px 12px', fontSize: '0.82rem' }}
                            >
                                {lbl}
                            </button>
                        ))}
                    </div>

                    {/* SUBTAB 1: LÍNEA DE TIEMPO CRONOLÓGICA */}
                    {subTab === 'timeline' && (
                        <div style={{ overflowX: 'auto' }}>
                            <table style={{ marginTop: 0, fontSize: '0.83rem' }}>
                                <thead>
                                    <tr>
                                        <th>Fecha y Hora</th>
                                        <th>Evento / Operación</th>
                                        <th>Paciente</th>
                                        <th>Pagador</th>
                                        <th>Ref. / Control</th>
                                        <th style={{ textAlign: 'right' }}>Monto ($)</th>
                                        <th style={{ textAlign: 'right' }}>Monto (Bs.)</th>
                                        <th>Usuario / Sup.</th>
                                    </tr>
                                </thead>
                                <tbody>
                                    {(detalle.lineaTiempo || []).length === 0 ? (
                                        <tr><td colSpan={8} style={{ textAlign: 'center', padding: '18px' }}>Sin movimientos cronológicos registrados.</td></tr>
                                    ) : (detalle.lineaTiempo || []).map((t, i) => {
                                        const b = badgeTipoEvento(t.tipoEvento);
                                        return (
                                            <tr key={i}>
                                                <td style={{ whiteSpace: 'nowrap', fontSize: '0.78rem' }}>{fmtFechaHora(t.fecha)}</td>
                                                <td>
                                                    <span style={{ background: b.bg, color: b.color, padding: '2px 7px', borderRadius: '5px', fontWeight: 700, fontSize: '0.76rem', display: 'inline-block', marginBottom: '3px' }}>
                                                        {b.icon} {t.titulo}
                                                    </span>
                                                    <div style={{ color: '#475569', fontSize: '0.78rem' }}>{t.descripcion}</div>
                                                </td>
                                                <td style={{ fontSize: '0.78rem' }}>{t.pacienteNombre || '—'}</td>
                                                <td style={{ fontSize: '0.78rem' }}>{t.pagadorNombre || '—'}</td>
                                                <td style={{ fontFamily: 'monospace', fontSize: '0.78rem' }}>{t.referencia || '—'}</td>
                                                <td style={{ textAlign: 'right', fontWeight: 700 }}>{t.montoUSD != null ? fmtUsd(t.montoUSD) : '—'}</td>
                                                <td style={{ textAlign: 'right', color: '#2563eb' }}>{t.montoBs != null ? fmtBs(t.montoBs) : '—'}</td>
                                                <td style={{ fontSize: '0.76rem' }}>
                                                    {t.usuario || '—'}
                                                    {t.supervisor && <div style={{ color: '#b45309' }}>Sup: {t.supervisor}</div>}
                                                </td>
                                            </tr>
                                        );
                                    })}
                                </tbody>
                            </table>
                        </div>
                    )}

                    {/* SUBTAB 2: FACTURAS Y TRAZABILIDAD DE COBROS */}
                    {subTab === 'facturas' && (
                        <div style={{ display: 'grid', gap: '10px' }}>
                            {(detalle.facturas || []).length === 0 ? (
                                <p style={{ textAlign: 'center', color: '#64748b' }}>No hay facturas asociadas.</p>
                            ) : (detalle.facturas || []).map((f) => {
                                const abierta = expandidas[f.ventaId] !== false;
                                return (
                                    <div key={f.ventaId} style={{ border: '1px solid #cbd5e1', borderRadius: '8px', overflow: 'hidden', background: '#fff' }}>
                                        <div
                                            onClick={() => toggleExpandida(f.ventaId)}
                                            style={{ background: f.isAnulada ? '#fef2f2' : '#f1f5f9', padding: '10px 14px', display: 'flex', justifyContent: 'space-between', alignItems: 'center', flexWrap: 'wrap', gap: '8px', cursor: 'pointer' }}
                                        >
                                            <div>
                                                <span style={{ fontWeight: 800, fontSize: '0.95rem' }}>
                                                    {abierta ? '▾' : '▸'} Factura #{f.numeroFactura}
                                                </span>
                                                {f.numeroControl && <span style={{ marginLeft: '8px', fontFamily: 'monospace', fontSize: '0.8rem', color: '#475569' }}>Ctrl: {f.numeroControl}</span>}
                                                <span style={{ marginLeft: '8px', fontSize: '0.75rem', padding: '2px 7px', borderRadius: '5px', fontWeight: 700, background: f.isAnulada ? '#fecaca' : '#dbeafe', color: f.isAnulada ? '#991b1b' : '#1e40af' }}>
                                                    {f.condicionResumen} · {f.estadoFiscal}
                                                </span>
                                                <div style={{ fontSize: '0.79rem', color: '#475569', marginTop: '3px' }}>
                                                    📅 {fmtFechaHora(f.fechaVenta)} · Tasa: {Number(f.tasaDeCambio || 0).toFixed(4)} Bs./$
                                                    {f.usuario ? ` · Usuario: ${f.usuario}` : ''}
                                                    {f.numeroCartaAval ? ` · Carta Aval: ${f.numeroCartaAval}` : ''}
                                                </div>
                                                <div style={{ fontSize: '0.8rem', marginTop: '2px' }}>
                                                    <b>Paciente:</b> {f.pacienteNombre} {f.numeroHistoriaClinica ? `(${f.numeroHistoriaClinica})` : ''}
                                                    {' · '}
                                                    <b>Pagador:</b> {f.pagadorNombre} ({f.pagadorRif || 'S/R'})
                                                    {!f.esMismoPagador && (
                                                        <span style={{ marginLeft: '6px', background: '#fef3c7', color: '#92400e', padding: '1px 6px', borderRadius: '4px', fontSize: '0.72rem', fontWeight: 700 }}>
                                                            PAGADOR TERCERO
                                                        </span>
                                                    )}
                                                </div>
                                            </div>
                                            <div style={{ textAlign: 'right' }}>
                                                <div style={{ fontWeight: 800, fontSize: '1rem' }}>{fmtUsd(f.totalUSD)}</div>
                                                <div style={{ fontSize: '0.78rem', color: '#2563eb' }}>{fmtBs(f.totalBs)}</div>
                                                <div style={{ fontSize: '0.78rem', fontWeight: 700, color: f.saldoPendienteCxCUSD > 0.005 ? '#dc2626' : '#16a34a' }}>
                                                    Pendiente CxC: {fmtUsd(f.saldoPendienteCxCUSD)}
                                                </div>
                                            </div>
                                        </div>

                                        {abierta && (
                                            <div style={{ padding: '10px 14px', display: 'grid', gap: '8px', fontSize: '0.82rem' }}>
                                                {(f.anticiposAplicados || []).length > 0 && (
                                                    <div>
                                                        <b>💰 Anticipos aplicados:</b>
                                                        <ul style={{ margin: '4px 0 0 18px' }}>
                                                            {f.anticiposAplicados.map((ap, i) => (
                                                                <li key={i}>
                                                                    Anticipo #{ap.anticipoId} ({fmtFecha(ap.fechaAnticipo)} · {ap.metodoPago}{ap.referencia ? ` · Ref: ${ap.referencia}` : ''}): <b>{fmtUsd(ap.montoAplicadoUSD)}</b> ({fmtBs(ap.montoAplicadoBs)})
                                                                </li>
                                                            ))}
                                                        </ul>
                                                    </div>
                                                )}

                                                {(f.pagosCaja || []).length > 0 && (
                                                    <div>
                                                        <b>💵 Pagos recibidos en Caja al emitir:</b>
                                                        <ul style={{ margin: '4px 0 0 18px' }}>
                                                            {f.pagosCaja.map((p) => (
                                                                <li key={p.id}>
                                                                    {p.metodoPago}{p.bancoNombre ? ` · ${p.bancoNombre}` : ''}{p.referencia ? ` · Ref: ${p.referencia}` : ''}: <b>{fmtUsd(p.montoUSD)}</b> ({fmtBs(p.montoBs)} · Tasa {Number(p.tasaDeCambio || 0).toFixed(4)})
                                                                </li>
                                                            ))}
                                                        </ul>
                                                    </div>
                                                )}

                                                {(f.cuentasPorCobrar || []).map((cxc) => (
                                                    <div key={cxc.id} style={{ background: '#f8fafc', border: '1px solid #e2e8f0', borderRadius: '6px', padding: '8px' }}>
                                                        <div style={{ display: 'flex', justifyContent: 'space-between', flexWrap: 'wrap' }}>
                                                            <span>
                                                                <b>📋 CxC #{cxc.id}</b> ({cxc.tipoCartera}) · Deudor: <b>{cxc.deudorNombre}</b> ({cxc.deudorRif || 'S/R'}) · Estado: <b>{cxc.estado}</b>
                                                            </span>
                                                            <span>
                                                                Original: <b>{fmtUsd(cxc.montoTotalUSD)}</b> · Saldo: <b style={{ color: cxc.saldoPendienteUSD > 0.005 ? '#dc2626' : '#16a34a' }}>{fmtUsd(cxc.saldoPendienteUSD)}</b>
                                                            </span>
                                                        </div>
                                                        {(cxc.abonos || []).length > 0 ? (
                                                            <table style={{ marginTop: '6px', fontSize: '0.78rem', background: '#fff' }}>
                                                                <thead>
                                                                    <tr>
                                                                        <th>Fecha Abono</th>
                                                                        <th>Método / Banco</th>
                                                                        <th>Referencia</th>
                                                                        <th style={{ textAlign: 'right' }}>Total Abono ($)</th>
                                                                        <th style={{ textAlign: 'right' }}>Equiv. Bs.</th>
                                                                        <th>Retención IVA</th>
                                                                        <th>Usuario / Asiento</th>
                                                                    </tr>
                                                                </thead>
                                                                <tbody>
                                                                    {cxc.abonos.map((ab) => (
                                                                        <tr key={ab.id}>
                                                                            <td>{fmtFechaHora(ab.fechaAbono)}</td>
                                                                            <td>{ab.metodoPago}{ab.bancoNombre ? ` · ${ab.bancoNombre}` : ''}</td>
                                                                            <td style={{ fontFamily: 'monospace' }}>{ab.referencia || '—'}</td>
                                                                            <td style={{ textAlign: 'right', fontWeight: 700 }}>{fmtUsd(ab.montoTotalAplicadoUSD)}</td>
                                                                            <td style={{ textAlign: 'right' }}>{ab.montoAbonadoBs != null ? fmtBs(ab.montoAbonadoBs) : '—'}</td>
                                                                            <td>
                                                                                {ab.tieneRetencionIva
                                                                                    ? `${ab.numeroComprobanteRetencion} (${fmtBs(ab.montoRetencionIvaBs)})`
                                                                                    : '—'}
                                                                            </td>
                                                                            <td>
                                                                                {ab.usuario || '—'}
                                                                                {ab.asientoContableId ? ` · Asiento #${ab.asientoContableId}` : ''}
                                                                            </td>
                                                                        </tr>
                                                                    ))}
                                                                </tbody>
                                                            </table>
                                                        ) : (
                                                            <div style={{ color: '#64748b', marginTop: '4px', fontSize: '0.78rem' }}>Sin abonos directos registrados en CxC.</div>
                                                        )}
                                                    </div>
                                                ))}

                                                {f.cashea && (
                                                    <div style={{ background: '#faf5ff', border: '1px solid #d8b4fe', borderRadius: '6px', padding: '8px' }}>
                                                        <b>🟣 Cesión Cashea · Orden {f.cashea.numeroOrdenCashea}:</b> Financiado {fmtUsd(f.cashea.montoFinanciadoUSD)} · Pendiente {fmtUsd(f.cashea.montoPendienteUSD)} · Estado: <b>{f.cashea.estado}</b>
                                                        {(f.cashea.liquidaciones || []).length > 0 && (
                                                            <ul style={{ margin: '4px 0 0 18px' }}>
                                                                {f.cashea.liquidaciones.map((lq, i) => (
                                                                    <li key={i}>
                                                                        Lote <b>{lq.numeroLote}</b> ({fmtFecha(lq.fechaLiquidacion)}) · Liquidado: <b>{fmtUsd(lq.montoFinanciadoLiquidadoUSD)}</b> (Neto {fmtUsd(lq.montoNetoUSD)}) · Ref: {lq.referenciaBancaria || '—'}
                                                                    </li>
                                                                ))}
                                                            </ul>
                                                        )}
                                                    </div>
                                                )}

                                                {(f.notasAjuste || []).length > 0 && (
                                                    <div style={{ background: '#fff7ed', border: '1px solid #fdba74', borderRadius: '6px', padding: '8px' }}>
                                                        <b>📑 Notas de Crédito / Débito vinculadas:</b>
                                                        <ul style={{ margin: '4px 0 0 18px' }}>
                                                            {f.notasAjuste.map((n) => (
                                                                <li key={n.ventaId}>
                                                                    <b>{n.tipoDocumento} #{n.numeroFactura}</b> ({fmtFechaHora(n.fechaVenta)} · {n.tipoAjuste || 'Ajuste'}): <b>{fmtUsd(n.totalUSD)}</b> ({fmtBs(n.totalBs)}) — {n.motivoAjuste || 'Sin motivo'}
                                                                    {n.rebajaCxcUSD > 0 ? ` · Rebaja CxC: ${fmtUsd(n.rebajaCxcUSD)}` : ''}
                                                                    {n.destinoExcedenteNC ? ` · Excedente: ${n.destinoExcedenteNC}` : ''}
                                                                </li>
                                                            ))}
                                                        </ul>
                                                    </div>
                                                )}
                                            </div>
                                        )}
                                    </div>
                                );
                            })}
                        </div>
                    )}

                    {/* SUBTAB 3: PAGADORES / PACIENTES INVOLUCRADOS */}
                    {subTab === 'contrapartes' && (
                        <table style={{ marginTop: 0, fontSize: '0.84rem' }}>
                            <thead>
                                <tr>
                                    <th>{detalle.modo === 'HISTORIA' ? 'Pagador / Aseguradora / Familiar' : 'Paciente / Historia Clínica'}</th>
                                    <th>Cédula / RIF</th>
                                    {detalle.modo === 'PAGADOR' && <th>Historia</th>}
                                    <th style={{ textAlign: 'right' }}>Facturas</th>
                                    <th style={{ textAlign: 'right' }}>Facturado ($)</th>
                                    <th style={{ textAlign: 'right' }}>Cobrado/Abonado ($)</th>
                                    <th style={{ textAlign: 'right' }}>Pendiente ($)</th>
                                    <th></th>
                                </tr>
                            </thead>
                            <tbody>
                                {(detalle.resumenContrapartes || []).length === 0 ? (
                                    <tr><td colSpan={detalle.modo === 'PAGADOR' ? 8 : 7} style={{ textAlign: 'center', padding: '18px' }}>Sin contrapartes registradas.</td></tr>
                                ) : (detalle.resumenContrapartes || []).map((cp, i) => (
                                    <tr key={i}>
                                        <td><b>{cp.nombre}</b></td>
                                        <td style={{ fontFamily: 'monospace' }}>{cp.rifCedula || 'S/R'}</td>
                                        {detalle.modo === 'PAGADOR' && <td style={{ fontFamily: 'monospace' }}>{cp.numeroHistoria || 'S/HC'}</td>}
                                        <td style={{ textAlign: 'right' }}>{cp.cantidadFacturas}</td>
                                        <td style={{ textAlign: 'right' }}>{fmtUsd(cp.totalFacturadoUSD)}</td>
                                        <td style={{ textAlign: 'right', color: '#15803d', fontWeight: 700 }}>{fmtUsd(cp.totalCobradoUSD)}</td>
                                        <td style={{ textAlign: 'right', color: cp.saldoPendienteUSD > 0.005 ? '#dc2626' : '#16a34a', fontWeight: 700 }}>{fmtUsd(cp.saldoPendienteUSD)}</td>
                                        <td style={{ textAlign: 'right' }}>
                                            {cp.clienteId && (
                                                <button
                                                    type="button"
                                                    onClick={() => {
                                                        const nextModo = (detalle.modo === 'HISTORIA' || !cp.historiaClinicaId) ? 'PAGADOR' : 'HISTORIA';
                                                        setModo(nextModo);
                                                        cargarDetalle(nextModo, cp.historiaClinicaId, cp.clienteId);
                                                    }}
                                                    className="btn-secondary"
                                                    style={{ padding: '4px 8px', fontSize: '0.76rem' }}
                                                >
                                                    🔍 Auditar
                                                </button>
                                            )}
                                        </td>
                                    </tr>
                                ))}
                            </tbody>
                        </table>
                    )}

                    {/* SUBTAB 4: ANTICIPOS E IDENTIDAD HC */}
                    {subTab === 'anticipos' && (
                        <div style={{ display: 'grid', gap: '16px' }}>
                            <div>
                                <h4 style={{ margin: '0 0 8px 0' }}>💰 Anticipos / Depósitos Previos</h4>
                                <table style={{ marginTop: 0, fontSize: '0.82rem' }}>
                                    <thead>
                                        <tr>
                                            <th>Fecha</th>
                                            <th>Dpto. / Método</th>
                                            <th>Banco / Ref.</th>
                                            <th style={{ textAlign: 'right' }}>Monto ($)</th>
                                            <th style={{ textAlign: 'right' }}>Monto (Bs.)</th>
                                            <th style={{ textAlign: 'right' }}>Disponible ($)</th>
                                            <th>Estado</th>
                                            <th>Aplicado en Facturas</th>
                                        </tr>
                                    </thead>
                                    <tbody>
                                        {(detalle.anticipos || []).length === 0 ? (
                                            <tr><td colSpan={8} style={{ textAlign: 'center', padding: '16px' }}>Sin anticipos registrados.</td></tr>
                                        ) : (detalle.anticipos || []).map((a) => (
                                            <tr key={a.id}>
                                                <td>{fmtFechaHora(a.fecha)}</td>
                                                <td>{a.departamento || '—'} · {a.metodoPago}</td>
                                                <td>{a.bancoNombre || 'Caja'} {a.referencia ? `· ${a.referencia}` : ''}</td>
                                                <td style={{ textAlign: 'right', fontWeight: 700 }}>{fmtUsd(a.montoUSD)}</td>
                                                <td style={{ textAlign: 'right' }}>{fmtBs(a.montoVES)}</td>
                                                <td style={{ textAlign: 'right', fontWeight: 700 }}>{fmtUsd(a.saldoDisponibleUSD)}</td>
                                                <td>{a.estado}</td>
                                                <td>
                                                    {(a.aplicaciones || []).length > 0
                                                        ? a.aplicaciones.map((ap, i) => (
                                                            <div key={i}>Fact. {ap.numeroFactura}: {fmtUsd(ap.montoAplicadoUSD)}</div>
                                                        ))
                                                        : '—'}
                                                </td>
                                            </tr>
                                        ))}
                                    </tbody>
                                </table>
                            </div>

                            {esClinica && (
                                <div>
                                    <h4 style={{ margin: '0 0 8px 0' }}>📜 Bitácora de Identidad de Historia Clínica (Creación / Corrección / Fusiones)</h4>
                                    <table style={{ marginTop: 0, fontSize: '0.82rem' }}>
                                        <thead>
                                            <tr>
                                                <th>Fecha</th>
                                                <th>Evento</th>
                                                <th>Historia (Antes → Después)</th>
                                                <th>Cédula (Antes → Después)</th>
                                                <th>Solicitante / Supervisor</th>
                                                <th>Motivo / Reasignación</th>
                                            </tr>
                                        </thead>
                                        <tbody>
                                            {(detalle.historialIdentidad || []).length === 0 ? (
                                                <tr><td colSpan={6} style={{ textAlign: 'center', padding: '16px' }}>Sin eventos de identidad registrados.</td></tr>
                                            ) : (detalle.historialIdentidad || []).map((ev) => (
                                                <tr key={ev.id}>
                                                    <td>{fmtFechaHora(ev.fecha)}</td>
                                                    <td><b>{ev.tipoEvento}</b></td>
                                                    <td>{ev.historiaAnterior || '—'} → <b>{ev.historiaNueva || '—'}</b></td>
                                                    <td>{ev.cedulaAnterior || '—'} → <b>{ev.cedulaNueva || '—'}</b></td>
                                                    <td>{ev.usuarioSolicitante}{ev.supervisorAutorizador ? ` (Sup: ${ev.supervisorAutorizador})` : ''}</td>
                                                    <td>{ev.motivo || '—'}{ev.registrosReasignados ? ` · ${ev.registrosReasignados}` : ''}</td>
                                                </tr>
                                            ))}
                                        </tbody>
                                    </table>
                                </div>
                            )}
                        </div>
                    )}
                </div>
            )}
        </div>
    );
};

export default AuditoriaExpedienteCxc;
