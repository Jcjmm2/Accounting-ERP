import { useState, useEffect, useRef } from 'react';
import { obtenerYImprimirDocumentoClinico } from '../../Utils/impresionClinica';
import { formatearDocumentoVisual } from '../../Utils/identificacionFiscal';
import SelectorCuentaContable from '../Common/SelectorCuentaContable';
import FiscalAgentClient, { cfgAgenteDesdeEmpresa } from '../../Services/Fiscal/FiscalAgentClient';

const num = (v) => { const n = Number(v); return Number.isFinite(n) ? n : 0; };
const fmt2 = (v) => num(v).toFixed(2);
const fmtBs = (v) => new Intl.NumberFormat('de-DE', { minimumFractionDigits: 2, maximumFractionDigits: 2 }).format(num(v));

const C = {
  panel: '#1e293b', panel2: '#0f172a', border: '#334155',
  text: '#e2e8f0', mute: '#94a3b8', dim: '#64748b',
  azul: '#60a5fa', verde: '#34d399', ambar: '#fbbf24', rojo: '#f87171', morado: '#a78bfa'
};

const inputSt = {
  background: C.panel2, color: C.text, border: '1px solid ' + C.border,
  borderRadius: '6px', padding: '7px 10px', fontSize: '0.82rem', outline: 'none',
  boxSizing: 'border-box', width: '100%'
};

export default function ModalNotasYAnulacion({
  abierto,
  modo, // 'NC' | 'ND' | 'ANULAR_FISICA'
  venta,
  empresaId,
  API_URL,
  headers,
  modoEmision,
  empresaActiva = null,
  numeroControlInicial,
  tasaActualBcv,
  esSupervisor,
  productos = [],
  medicos = [],
  onClose,
  onCompletado
}) {
  const ventaId = venta?.id ?? venta?.ventaId;

  // --- Estado común ---
  const [cargando, setCargando] = useState(false);
  const [enviando, setEnviando] = useState(false);
  const [saldos, setSaldos] = useState(null);
  const [motivo, setMotivo] = useState('');
  const [numeroControl, setNumeroControl] = useState(numeroControlInicial || '');
  const [controlAlineado, setControlAlineado] = useState(false);

  // --- Estado NC / ND ---
  const [tipoAjuste, setTipoAjuste] = useState(modo === 'ND' ? 'CARGO_ADICIONAL' : 'ANULACION_TOTAL');
  const [seleccionesNc, setSeleccionesNc] = useState({}); // { [idDetalle]: { checked, cantidad, modoDesc, valorDesc } }
  const [notaRevertidaId, setNotaRevertidaId] = useState('');
  const [tasaNd, setTasaNd] = useState(num(tasaActualBcv) > 0 ? String(tasaActualBcv) : '');
  const [usdBaseDiferencial, setUsdBaseDiferencial] = useState('');
  const [lineasNd, setLineasNd] = useState([]); // { codigoProd, idProductoUnidad, descripcion, cantidad, precioUnitarioUSD, medicoId, esTerceros }
  const [busqProdNd, setBusqProdNd] = useState('');

  // --- Estado Anulación Física / Supervisor NC ---
  const [confirmRetencion, setConfirmRetencion] = useState(false);
  const [usernameSupervisor, setUsernameSupervisor] = useState('');
  const [claveSupervisor, setClaveSupervisor] = useState('');
  const [destinoExcedenteNC, setDestinoExcedenteNC] = useState('ANTICIPO');
  const [cuentaContableExcedenteId, setCuentaContableExcedenteId] = useState('');
  const [mostrarSelectorCuentaExcedente, setMostrarSelectorCuentaExcedente] = useState(false);
  const [usarTasaHistoricaOrigen, setUsarTasaHistoricaOrigen] = useState(true);
  const [metodoPagoDevolucion, setMetodoPagoDevolucion] = useState('EFECTIVO_USD');
  const [ncDevolucionEmitida, setNcDevolucionEmitida] = useState(null);

  const headersRef = useRef(headers);
  headersRef.current = headers;
  const onCloseRef = useRef(onClose);
  onCloseRef.current = onClose;

  useEffect(() => {
    if (!abierto || !ventaId || !empresaId) return;
    setMotivo('');
    setNumeroControl(numeroControlInicial || '');
    setControlAlineado(false);
    setConfirmRetencion(false);
    setUsernameSupervisor('');
    setClaveSupervisor('');
    setLineasNd([]);
    setBusqProdNd('');
    setDestinoExcedenteNC('ANTICIPO');
    setCuentaContableExcedenteId('');
    setMostrarSelectorCuentaExcedente(false);
    setUsarTasaHistoricaOrigen(true);
    setMetodoPagoDevolucion('EFECTIVO_USD');
    setNcDevolucionEmitida(null);
    setTasaNd(num(tasaActualBcv) > 0 ? String(tasaActualBcv) : String(num(venta?.tasaDeCambio) || ''));

    if (modo === 'ANULAR_FISICA') {
      setSaldos(null);
      return;
    }

    let activo = true;
    async function cargarSaldos() {
      setCargando(true);
      try {
        const res = await fetch(`${API_URL}/Ventas/${ventaId}/saldos-ajuste?empresaId=${empresaId}`, {
          headers: headersRef.current()
        });
        if (!res.ok) {
          const txt = await res.text();
          throw new Error(txt || `HTTP ${res.status}`);
        }
        const data = await res.json();
        if (!activo) return;
        setSaldos(data);
        const usdSugDif = num(data.saldoDisponibleUSD) > 0.005 ? num(data.saldoDisponibleUSD) : num(venta?.totalMonedaBase);
        setUsdBaseDiferencial(usdSugDif > 0 ? String(usdSugDif.toFixed(2)) : '');
        const metOrig = data.metodosPagoOriginales?.[0]?.metodoPago;
        if (metOrig) setMetodoPagoDevolucion(metOrig);

        const estadoF = String(data.estadoFiscal || 'EMITIDA').toUpperCase();
        if (modo === 'ND') {
          const revDisp = (data.notasPrevias || []).filter((n) => n.tipoDocumento === 'NC' && !n.fueRevertida);
          if (estadoF === 'ANULADA_NC' || revDisp.length > 0) {
            setTipoAjuste(estadoF === 'ANULADA_NC' ? 'REVERSO_NC' : 'CARGO_ADICIONAL');
            if (revDisp.length > 0) setNotaRevertidaId(String(revDisp[0].ventaId));
          } else {
            setTipoAjuste('CARGO_ADICIONAL');
          }
          setUsarTasaHistoricaOrigen(true);
          if (num(data.tasaDeCambio) > 0) setTasaNd(String(num(data.tasaDeCambio)));
        } else {
          setTipoAjuste('ANULACION_TOTAL');
        }

        const initSel = {};
        for (const d of (data.detalles || [])) {
          initSel[d.idDetalle] = {
            checked: false,
            cantidad: String(d.cantidadDisponible ?? 0),
            reingresa: true,
            modoDesc: 'PORC',
            valorDesc: '10'
          };
        }
        setSeleccionesNc(initSel);
      } catch (e) {
        alert(`Error al consultar saldos de la factura: ${e?.message || 'Error de conexión'}`);
        onCloseRef.current();
      } finally {
        if (activo) setCargando(false);
      }
    }
    cargarSaldos();
    return () => { activo = false; };
  }, [abierto, modo, ventaId, empresaId, API_URL, numeroControlInicial, tasaActualBcv, venta?.tasaDeCambio, venta?.totalMonedaBase]);

  if (!abierto || !venta) return null;

  const esNoFiscalVenta = venta?.esDocumentoFiscal === false
    || String(venta?.formatoEmision || modoEmision || '').toUpperCase() === 'TICKET_NO_FISCAL'
    || ['NO_FISCAL', 'ANULADA_NO_FISCAL'].includes(String(venta?.estadoFiscal || '').toUpperCase());
  const esDigitalVenta = !esNoFiscalVenta && String(venta?.formatoEmision || modoEmision || '').toUpperCase() === 'DIGITAL';
  const esMaquinaFiscalNota = !esNoFiscalVenta && String(venta?.formatoEmision || modoEmision || '').toUpperCase() === 'MAQUINA_FISCAL';
  const esFormaLibre = !esNoFiscalVenta && !esDigitalVenta && !esMaquinaFiscalNota && modoEmision === 'FORMA_LIBRE';
  const esControlValido = !esFormaLibre || /^\d{2}-\d{6,8}$/.test(String(numeroControl || '').trim());
  const notasNcRevertibles = (saldos?.notasPrevias || []).filter((n) => n.tipoDocumento === 'NC' && !n.fueRevertida);

  const tocaHonorarioLiquidado = Boolean(
    modo === 'NC' && saldos && (
      (tipoAjuste === 'ANULACION_TOTAL' && saldos.detalles?.some((d) => d.esCuentaDeTerceros && d.estaLiquidadoMedico))
      || ((tipoAjuste === 'ANULACION_PARCIAL' || tipoAjuste === 'DESCUENTO') && saldos.detalles?.some((d) => d.esCuentaDeTerceros && d.estaLiquidadoMedico && seleccionesNc[d.idDetalle]?.checked))
    )
  );
  const requiereSupervisorNc = Boolean(modo === 'NC' && (saldos?.tieneLoteCasheaCerrado || tocaHonorarioLiquidado));
  const tieneExcedenteSobreCxc = Boolean(
    modo === 'NC' && saldos && (saldos.tieneLoteCasheaCerrado || num(saldos.saldoDisponibleUSD) > num(saldos.saldoPendienteCxCUSD) + 0.01)
  );
  const cuentasSisList = saldos?.cuentasSistemaExcedente || [];
  const ctaAnticipoSis = cuentasSisList.find((c) => c.claveSistema === 'ANTICIPOS_PACIENTES') || null;
  const ctaReembolsoSis = cuentasSisList.find((c) => c.claveSistema === 'REEMBOLSOS_POR_PAGAR') || null;
  const ctaDevCajaSis = cuentasSisList.find((c) => c.claveSistema === 'DEVOLUCION_CONTADO_CAJA') || null;
  const ctaDestinoActual = destinoExcedenteNC === 'REEMBOLSO'
    ? ctaReembolsoSis
    : (destinoExcedenteNC === 'DEVOLUCION_CAJA_CONTADO' ? ctaDevCajaSis : ctaAnticipoSis);
  const claveRequeridaDestino = destinoExcedenteNC === 'REEMBOLSO'
    ? 'REEMBOLSOS_POR_PAGAR'
    : (destinoExcedenteNC === 'DEVOLUCION_CAJA_CONTADO' ? 'DEVOLUCION_CONTADO_CAJA' : 'ANTICIPOS_PACIENTES');
  const faltaCajaParaDevolucion = Boolean(tieneExcedenteSobreCxc && destinoExcedenteNC === 'DEVOLUCION_CAJA_CONTADO' && !saldos?.cajaAbierta);
  const etiquetaCuentaSistema = (ctaSis) => (
    ctaSis?.valida
      ? `${ctaSis.codigoCuenta} · ${ctaSis.nombreCuenta}`
      : '⚠️ Sin cuenta configurada en Conceptos SISTEMA'
  );

  const agregarProductoNd = (prod) => {
    setLineasNd((prev) => [
      ...prev,
      {
        codigoProd: prod.codigoProd,
        idProductoUnidad: prod.idProductoUnidad,
        descripcion: prod.descripcion,
        cantidad: '1',
        precioUnitarioUSD: String(num(prod.precioMonedaBase || 0)),
        medicoId: '',
        esTerceros: String(prod.naturalezaItem || '').toUpperCase() === 'HONORARIO'
      }
    ]);
    setBusqProdNd('');
  };

  const ejecutarAnulacionFisica = async (e) => {
    e.preventDefault();
    if (!motivo.trim()) { alert('Debe indicar el motivo de la anulación.'); return; }
    if (!esNoFiscalVenta && !confirmRetencion) {
      alert('Debe confirmar explícitamente que la factura NO salió de la clínica y que retuvo el original y todas las copias físicas.');
      return;
    }
    if (!esNoFiscalVenta && !esSupervisor && !claveSupervisor.trim()) {
      alert('Se requiere clave de supervisor (AdminEmpresa o AdministradorSistema) para anular físicamente una factura.');
      return;
    }

    setEnviando(true);
    try {
      const res = await fetch(`${API_URL}/Ventas/anular/${ventaId}`, {
        method: 'POST',
        headers: headers(),
        body: JSON.stringify({
          empresaId,
          motivo: motivo.trim(),
          confirmacionDocumentoNoEntregado: esNoFiscalVenta ? false : true,
          usernameSupervisor: esNoFiscalVenta ? null : (usernameSupervisor.trim() || null),
          claveSupervisor: esNoFiscalVenta ? null : (claveSupervisor || null)
        })
      });
      const data = await res.json().catch(() => ({}));
      if (!res.ok) {
        alert(data?.message || `No se pudo anular físicamente (HTTP ${res.status}).`);
        return;
      }
      alert(`✅ ${data?.message || 'Factura anulada físicamente.'}`);
      await onCompletado({ tipo: 'ANULAR_FISICA', controlUsado: null });
    } catch {
      alert('Error de conexión al ejecutar la anulación física.');
    } finally {
      setEnviando(false);
    }
  };

  const ejecutarNotaAjuste = async (e) => {
    e.preventDefault();
    if (!motivo.trim()) { alert('El motivo del ajuste fiscal es obligatorio.'); return; }
    if (esFormaLibre && !esControlValido) {
      alert('Ingrese un N° de Control de Forma Libre válido (ej. 00-000123).');
      return;
    }
    if (esFormaLibre && !controlAlineado) {
      alert('Confirme que el N° de Control preimpreso está alineado en una sola hoja para esta emisión.');
      return;
    }

    let lineasPayload = [];
    if (modo === 'NC' && tipoAjuste === 'ANULACION_PARCIAL') {
      lineasPayload = (saldos?.detalles || [])
        .filter((d) => seleccionesNc[d.idDetalle]?.checked)
        .map((d) => ({
          detalleOrigenId: d.idDetalle,
          cantidad: num(seleccionesNc[d.idDetalle]?.cantidad),
          reingresaInventario: d.controlaInventario ? Boolean(seleccionesNc[d.idDetalle]?.reingresa) : true
        }));
      if (lineasPayload.length === 0) { alert('Seleccione al menos un ítem de la factura para anular parcialmente.'); return; }
      if (lineasPayload.some((l) => l.cantidad <= 0)) { alert('Todas las cantidades seleccionadas deben ser mayores que 0.'); return; }
    } else if (modo === 'NC' && tipoAjuste === 'DESCUENTO') {
      lineasPayload = (saldos?.detalles || [])
        .filter((d) => seleccionesNc[d.idDetalle]?.checked)
        .map((d) => {
          const s = seleccionesNc[d.idDetalle];
          const val = num(s?.valorDesc);
          return s?.modoDesc === 'PORC'
            ? { detalleOrigenId: d.idDetalle, cantidad: 1, porcentajeDescuento: val }
            : { detalleOrigenId: d.idDetalle, cantidad: 1, montoAjusteUSD: val };
        });
      if (lineasPayload.length === 0) { alert('Seleccione al menos un renglón para aplicar el descuento.'); return; }
    } else if (modo === 'ND' && tipoAjuste === 'REVERSO_NC') {
      if (!notaRevertidaId) { alert('Seleccione la Nota de Crédito a revertir.'); return; }
    } else if (modo === 'ND' && tipoAjuste === 'DIFERENCIAL_CAMBIARIO') {
      const tasaOrig = num(saldos?.tasaDeCambio);
      const usdDif = num(usdBaseDiferencial);
      const tasaPg = num(tasaNd);
      if (usdDif <= 0) { alert('Indique el monto base en USD cobrado sobre el cual se calcula el diferencial.'); return; }
      if (tasaPg <= tasaOrig) { alert(`La tasa de pago (${tasaPg.toFixed(4)}) debe ser mayor a la tasa de emisión (${tasaOrig.toFixed(4)}).`); return; }
    } else if (modo === 'ND' && tipoAjuste === 'CARGO_ADICIONAL') {
      if (lineasNd.length === 0) { alert('Agregue al menos un ítem/cargo para la Nota de Débito.'); return; }
      for (const l of lineasNd) {
        if (num(l.cantidad) <= 0 || num(l.precioUnitarioUSD) <= 0) {
          alert(`Cantidad y precio deben ser mayores que 0 para '${l.descripcion}'.`);
          return;
        }
        if (l.esTerceros && !l.medicoId) {
          alert(`El honorario '${l.descripcion}' requiere seleccionar el médico beneficiario.`);
          return;
        }
      }
      lineasPayload = lineasNd.map((l) => ({
        codigoProd: l.codigoProd,
        idProductoUnidad: Number(l.idProductoUnidad),
        descripcion: l.descripcion,
        cantidad: num(l.cantidad),
        precioUnitarioUSD: num(l.precioUnitarioUSD),
        medicoId: l.medicoId ? Number(l.medicoId) : null
      }));
    }

    setEnviando(true);
    try {
      if (requiereSupervisorNc && !esSupervisor && !claveSupervisor.trim()) {
        alert('Se requiere clave de supervisor porque esta NC afecta honorarios ya liquidados o un Lote Cashea cerrado.');
        return;
      }
      if (faltaCajaParaDevolucion) {
        alert('Debe abrir su turno en Control de Caja antes de emitir una NC con Devolución a Caja.');
        return;
      }
      if (tieneExcedenteSobreCxc && !ctaDestinoActual?.valida && !cuentaContableExcedenteId) {
        alert(`No hay una cuenta contable válida asignada para '${claveRequeridaDestino}' en Conceptos → ⚙️ SISTEMA. Asígnela en Conceptos o selecciónela manualmente desde el Plan de Cuentas.`);
        return;
      }

      const payload = {
        empresaId,
        facturaOrigenId: ventaId,
        notaRevertidaId: (modo === 'ND' && tipoAjuste === 'REVERSO_NC') ? Number(notaRevertidaId) : null,
        tipoDocumento: modo,
        tipoAjuste,
        motivoAjuste: motivo.trim(),
        numeroControl: esFormaLibre ? String(numeroControl || '').trim() : null,
        formatoEmision: esMaquinaFiscalNota ? 'MAQUINA_FISCAL' : modoEmision,
        tasaDeCambio: (modo === 'ND' && (tipoAjuste === 'CARGO_ADICIONAL' || tipoAjuste === 'DIFERENCIAL_CAMBIARIO')) ? num(tasaNd) : null,
        usarTasaHistoricaOrigen: (modo === 'ND' && tipoAjuste === 'CARGO_ADICIONAL') ? Boolean(usarTasaHistoricaOrigen) : null,
        esDiferencialCambiario: modo === 'ND' && tipoAjuste === 'DIFERENCIAL_CAMBIARIO',
        usdBaseDiferencial: (modo === 'ND' && tipoAjuste === 'DIFERENCIAL_CAMBIARIO') ? num(usdBaseDiferencial) : null,
        tasaPagoDiferencial: (modo === 'ND' && tipoAjuste === 'DIFERENCIAL_CAMBIARIO') ? num(tasaNd) : null,
        destinoExcedenteNC: tieneExcedenteSobreCxc ? destinoExcedenteNC : null,
        cuentaContableExcedenteId: tieneExcedenteSobreCxc && cuentaContableExcedenteId ? Number(cuentaContableExcedenteId) : null,
        metodoPagoDevolucion: (tieneExcedenteSobreCxc && destinoExcedenteNC === 'DEVOLUCION_CAJA_CONTADO') ? metodoPagoDevolucion : null,
        usernameSupervisor: requiereSupervisorNc && usernameSupervisor.trim() ? usernameSupervisor.trim() : null,
        claveSupervisor: requiereSupervisorNc && claveSupervisor ? claveSupervisor : null,
        lineas: lineasPayload
      };

      if (esMaquinaFiscalNota) {
        const tasaNota = num(tasaNd) > 0 ? num(tasaNd) : (num(saldos?.tasaDeCambio) > 0 ? num(saldos?.tasaDeCambio) : 1);
        const itemsMaq = [];
        if (modo === 'NC' && tipoAjuste === 'ANULACION_TOTAL') {
          for (const d of (saldos?.detalles || [])) {
            const cant = num(d.cantidadDisponible);
            const subBs = num(d.subtotalDisponibleBs);
            if (cant > 0 && subBs > 0) {
              itemsMaq.push({
                descripcion: d.descripcion || 'ITEM',
                cantidad: cant,
                precioUnitarioBs: Math.round((subBs / cant) * 100) / 100,
                alicuotaIva: num(d.tasaIVA),
                precioIncluyeIva: false
              });
            }
          }
        } else if (modo === 'NC') {
          for (const l of lineasPayload) {
            const dOrig = (saldos?.detalles || []).find((x) => x.idDetalle === l.detalleOrigenId);
            if (!dOrig) continue;
            const cant = num(l.cantidad) > 0 ? num(l.cantidad) : 1;
            let pBs = Math.round(num(dOrig.precioUnitarioBs) * 100) / 100;
            if (l.porcentajeDescuento) pBs = Math.round(num(dOrig.subtotalDisponibleBs) * (num(l.porcentajeDescuento) / 100) * 100) / 100;
            else if (l.montoAjusteUSD) pBs = Math.round(num(l.montoAjusteUSD) * num(saldos?.tasaDeCambio || tasaNota) * 100) / 100;
            itemsMaq.push({
              descripcion: dOrig.descripcion || 'AJUSTE NC',
              cantidad: cant,
              precioUnitarioBs: pBs,
              alicuotaIva: num(dOrig.tasaIVA),
              precioIncluyeIva: false
            });
          }
        } else if (modo === 'ND' && tipoAjuste === 'CARGO_ADICIONAL') {
          for (const l of lineasNd) {
            itemsMaq.push({
              descripcion: l.descripcion || 'CARGO ND',
              cantidad: num(l.cantidad) || 1,
              precioUnitarioBs: Math.round(num(l.precioUnitarioUSD) * tasaNota * 100) / 100,
              alicuotaIva: 16,
              precioIncluyeIva: false
            });
          }
        } else {
          itemsMaq.push({
            descripcion: motivo.trim() || `${modo} FISCAL`,
            cantidad: 1,
            precioUnitarioBs: Math.round(num(saldos?.saldoDisponibleBs || 1) * 100) / 100,
            alicuotaIva: 0,
            precioIncluyeIva: false
          });
        }

        const payloadAgenteNota = {
          rifEmpresaEsperado: String(empresaActiva?.rif || '').replace(/[^A-Z0-9]/gi, '').toUpperCase(),
          facturaAfectada: String(saldos?.numeroFactura || venta?.numeroFactura || ''),
          fechaFacturaAfectada: String(saldos?.fechaVenta || venta?.fechaVenta || '').slice(0, 10),
          serialFacturaAfectada: saldos?.serialMaquinaFiscal || empresaActiva?.serialMaquinaFiscal || null,
          clienteRif: saldos?.clienteRif || venta?.cliente?.rif || 'V000000000',
          clienteNombre: saldos?.clienteNombre || venta?.cliente?.nombre || 'CLIENTE',
          items: itemsMaq
        };

        const cfgAgente = cfgAgenteDesdeEmpresa(empresaActiva);
        const resMaq = modo === 'NC'
          ? await FiscalAgentClient.imprimirNotaCredito(payloadAgenteNota, cfgAgente)
          : await FiscalAgentClient.imprimirNotaDebito(payloadAgenteNota, cfgAgente);

        payload.numeroFacturaFiscal = resMaq.numeroDocumentoFiscal;
        payload.serialMaquinaFiscal = resMaq.serialMaquina || payloadAgenteNota.serialFacturaAfectada;
        payload.numeroReporteZ = resMaq.numeroReporteZ != null ? String(resMaq.numeroReporteZ) : null;
      }

      const res = await fetch(`${API_URL}/Ventas/notas-ajuste`, {
        method: 'POST',
        headers: headers(),
        body: JSON.stringify(payload)
      });
      const data = await res.json().catch(() => ({}));
      if (!res.ok) {
        alert(data?.message || `Error al emitir ${modo} (HTTP ${res.status}).`);
        return;
      }

      const nuevaNotaId = data?.id ?? data?.ventaId;
      const esDigitalNota = String(data?.formatoEmision || modoEmision || '').toUpperCase() === 'DIGITAL';
      if (esMaquinaFiscalNota) {
        alert(`✅ ${modo === 'NC' ? 'Nota de Crédito' : 'Nota de Débito'} N° ${data.numeroFactura} impresa en HKA80 y guardada en Tyted.`);
      } else if (esDigitalNota) {
        const estDig = String(data?.estadoTimbradoDigital || 'PENDIENTE').toUpperCase();
        if (estDig === 'TIMBRADO' && nuevaNotaId) {
          try {
            await obtenerYImprimirDocumentoClinico({ API_URL, headers, empresaId, ventaId: nuevaNotaId, tipo: 'factura' });
          } catch {
            alert(`${modo} #${data.numeroFactura} timbrada (Control ${data.numeroControl || '—'}), pero no se pudo abrir el PDF oficial. Puede descargarlo desde el historial.`);
          }
          alert(`✅ ${modo === 'NC' ? 'Nota de Crédito' : 'Nota de Débito'} N° ${data.numeroFactura} timbrada ante TFHKA (Control: ${data.numeroControl || '—'}).`);
        } else {
          alert(`⚠️ ${modo === 'NC' ? 'Nota de Crédito' : 'Nota de Débito'} N° ${data.numeroFactura} guardada localmente, pero el timbrado digital quedó en estado ${estDig}: ${data?.mensajeTimbradoDigital || 'Reintente desde el Historial POS.'}`);
        }
      } else {
        if (nuevaNotaId) {
          try {
            await obtenerYImprimirDocumentoClinico({ API_URL, headers, empresaId, ventaId: nuevaNotaId, tipo: 'factura' });
          } catch {
            alert(`${modo} #${data.numeroFactura} emitida, pero hubo un error al abrir la impresión automática. Puede reimprimirla desde el historial.`);
          }
        }
        alert(`✅ ${modo === 'NC' ? 'Nota de Crédito' : 'Nota de Débito'} N° ${data.numeroFactura} emitida correctamente.`);
      }
      const ctrlUsado = esFormaLibre ? String(numeroControl || '').trim() : null;
      if (modo === 'NC' && tieneExcedenteSobreCxc && destinoExcedenteNC === 'DEVOLUCION_CAJA_CONTADO') {
        setNcDevolucionEmitida({
          nuevaNota: data,
          saldos,
          metodoPagoDevolucion,
          controlUsado: ctrlUsado
        });
        return;
      }
      await onCompletado({ tipo: modo, nuevaNota: data, controlUsado: ctrlUsado });
    } catch {
      alert('Error de conexión al emitir el documento de ajuste.');
    } finally {
      setEnviando(false);
    }
  };

  return (
    <div style={{ position: 'fixed', inset: 0, background: 'rgba(0,0,0,0.78)', zIndex: 1050, display: 'flex', alignItems: 'center', justifyContent: 'center', padding: '14px' }}>
      <div style={{ background: C.panel, border: '1px solid ' + C.border, borderRadius: '10px', padding: '18px', width: '920px', maxWidth: '100%', maxHeight: '92vh', overflowY: 'auto', color: C.text }}>
        <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', borderBottom: '1px solid ' + C.border, paddingBottom: '10px', marginBottom: '12px' }}>
          <h3 style={{ margin: 0, color: modo === 'ANULAR_FISICA' ? C.rojo : (modo === 'NC' ? C.ambar : C.azul) }}>
            {modo === 'ANULAR_FISICA'
              ? (esNoFiscalVenta
                ? `🚫 Anular Ticket No Fiscal — #${venta.numeroFactura}`
                : (esDigitalVenta
                  ? `🚫 Anulación Directa Digital (TFHKA) — Factura #${venta.numeroFactura}`
                  : `🚫 Anulación Física (Sin NC) — Factura #${venta.numeroFactura}`))
              : modo === 'NC'
                ? `➖ Emitir Nota de Crédito (NC) sobre Factura #${venta.numeroFactura}`
                : `➕ Emitir Nota de Débito (ND) sobre Factura #${venta.numeroFactura}`}
          </h3>
          <button type="button" onClick={onClose} style={{ background: 'transparent', border: 'none', color: C.mute, fontSize: '1.1rem', cursor: 'pointer' }}>✖</button>
        </div>

        {esNoFiscalVenta && modo !== 'ANULAR_FISICA' ? (
          <div style={{ display: 'flex', flexDirection: 'column', gap: '12px' }}>
            <div style={{ background: '#451a03', border: '1px solid #d97706', borderRadius: '8px', padding: '12px', fontSize: '0.84rem', color: '#fde68a' }}>
              Los tickets no fiscales se anulan directamente; no requieren Nota de Crédito o Débito fiscal SENIAT.
            </div>
            <div style={{ display: 'flex', justifyContent: 'flex-end' }}>
              <button type="button" onClick={onClose} style={{ background: C.panel2, color: C.text, border: '1px solid ' + C.border, borderRadius: '6px', padding: '8px 16px', cursor: 'pointer' }}>Cerrar</button>
            </div>
          </div>
        ) : modo === 'ANULAR_FISICA' ? (
          <form onSubmit={ejecutarAnulacionFisica} style={{ display: 'flex', flexDirection: 'column', gap: '12px' }}>
            <div style={{ background: esNoFiscalVenta ? '#451a03' : '#2d1215', border: '1px solid ' + (esNoFiscalVenta ? '#d97706' : '#991b1b'), borderRadius: '8px', padding: '10px', fontSize: '0.8rem', lineHeight: 1.45 }}>
              {esNoFiscalVenta ? (
                <><b>Anulación directa de Ticket No Fiscal (Control Interno):</b> Devuelve el stock al Kardex, anula los movimientos de caja/CxC y genera el asiento de reversión sin emitir Nota de Crédito SENIAT ni exigir clave de supervisor.</>
              ) : esDigitalVenta ? (
                <><b>Anulación en Línea (TFHKA /api/Anular):</b> La anulación directa del documento digital se transmitirá en línea a la Imprenta Digital. Si TFHKA rechaza la operación (por ejemplo, fuera de la ventana permitida), el ERP abortará la anulación y deberá emitir obligatoriamente una <b>Nota de Crédito (02)</b>.</>
              ) : (
                <><b>Regla Legal (Art. 22 SNAT/2011/0071):</b> La anulación directa sin Nota de Crédito solo es válida si la factura física nunca salió de la clínica (daño de papel o error de impresión en el acto) y el período contable está abierto. Si el documento ya fue entregado al paciente o seguro, cancele aquí y emita una <b>Nota de Crédito</b>.</>
              )}
            </div>
            <div>
              <label style={{ fontSize: '0.76rem', color: C.mute, display: 'block', marginBottom: '4px' }}>
                {esNoFiscalVenta ? 'Motivo de anulación *' : (esDigitalVenta ? 'Motivo de anulación digital *' : 'Motivo de anulación física *')}
              </label>
              <input value={motivo} onChange={(e) => setMotivo(e.target.value)} placeholder={esNoFiscalVenta ? 'Ej. Error en selección de productos / devolución interna' : (esDigitalVenta ? 'Ej. Error de emisión detectado antes de cierre' : 'Ej. Daño físico de hoja preimpresa / atasco de impresora')} style={inputSt} required />
            </div>
            {!esNoFiscalVenta && (
              <label style={{ display: 'flex', gap: '8px', alignItems: 'flex-start', background: C.panel2, padding: '10px', borderRadius: '6px', border: '1px solid ' + C.border, cursor: 'pointer', fontSize: '0.8rem' }}>
                <input type="checkbox" checked={confirmRetencion} onChange={(e) => setConfirmRetencion(e.target.checked)} style={{ marginTop: '2px' }} />
                {esDigitalVenta ? (
                  <span>Confirmo transmitir la anulación directa ante la <b>Imprenta Digital (TFHKA)</b> y reconozco que si el documento supera el plazo permitido deberá emitirse una <b>Nota de Crédito (02)</b>.</span>
                ) : (
                  <span>Confirmo explícitamente que esta factura <b>NO salió de la clínica</b> (no fue entregada al paciente ni al seguro) y que retengo el <b>original y todas las copias físicas</b> para archivo fiscal.</span>
                )}
              </label>
            )}
            {!esNoFiscalVenta && !esSupervisor && (
              <div style={{ display: 'grid', gridTemplateColumns: '1fr 1fr', gap: '10px', background: '#1e1b4b', border: '1px solid #4338ca', borderRadius: '8px', padding: '10px' }}>
                <div>
                  <label style={{ fontSize: '0.74rem', color: '#c7d2fe', display: 'block', marginBottom: '3px' }}>Usuario Supervisor (opcional)</label>
                  <input value={usernameSupervisor} onChange={(e) => setUsernameSupervisor(e.target.value)} placeholder="AdminEmpresa / Admin" style={inputSt} />
                </div>
                <div>
                  <label style={{ fontSize: '0.74rem', color: '#c7d2fe', display: 'block', marginBottom: '3px' }}>Clave de Supervisor *</label>
                  <input type="password" value={claveSupervisor} onChange={(e) => setClaveSupervisor(e.target.value)} placeholder="Clave AdminEmpresa" style={inputSt} required />
                </div>
              </div>
            )}
            <div style={{ display: 'flex', gap: '10px', justifyContent: 'flex-end', marginTop: '6px' }}>
              <button type="button" onClick={onClose} style={{ background: C.panel2, color: C.mute, border: '1px solid ' + C.border, borderRadius: '6px', padding: '8px 16px', cursor: 'pointer' }}>Cancelar</button>
              <button type="submit" disabled={enviando} style={{ background: C.rojo, color: '#0b1220', fontWeight: 'bold', border: 'none', borderRadius: '6px', padding: '8px 18px', cursor: 'pointer' }}>
                {enviando ? '⏳ Anulando…' : (esNoFiscalVenta ? 'Confirmar Anulación No Fiscal' : (esDigitalVenta ? 'Anular en Imprenta Digital' : 'Confirmar Anulación Física'))}
              </button>
            </div>
          </form>
        ) : cargando ? (
          <div style={{ padding: '28px', textAlign: 'center', color: C.mute }}>⏳ Cargando saldos acreditables de la factura…</div>
        ) : ncDevolucionEmitida ? (
          <div style={{ display: 'flex', flexDirection: 'column', gap: '12px', padding: '8px 0' }}>
            <div style={{ background: '#052e16', border: '1px solid #16a34a', borderRadius: '8px', padding: '14px', fontSize: '0.84rem', lineHeight: 1.5 }}>
              <div style={{ fontWeight: 'bold', color: C.verde, fontSize: '0.96rem', marginBottom: '4px' }}>
                ✅ Nota de Crédito N° {ncDevolucionEmitida.nuevaNota?.numeroFactura} emitida con Devolución a Caja
              </div>
              <div>
                Se registró un <b>EGRESO</b> en tu turno de Caja abierto por <b>${fmt2(ncDevolucionEmitida.nuevaNota?.totalMonedaBase)} USD ({fmtBs(ncDevolucionEmitida.nuevaNota?.totalMonedaExt)} Bs.)</b> mediante <b>{ncDevolucionEmitida.metodoPagoDevolucion}</b> (Tasa histórica {num(ncDevolucionEmitida.saldos?.tasaDeCambio).toFixed(4)} Bs./$).
              </div>
            </div>
            <div style={{ display: 'flex', gap: '10px', justifyContent: 'flex-end' }}>
              <button
                type="button"
                onClick={() => onCompletado({ tipo: 'NC', nuevaNota: ncDevolucionEmitida.nuevaNota, controlUsado: ncDevolucionEmitida.controlUsado })}
                style={{ background: C.panel2, color: C.mute, border: '1px solid ' + C.border, borderRadius: '6px', padding: '9px 14px', cursor: 'pointer' }}
              >
                Cerrar (Solo emitir NC)
              </button>
              <button
                type="button"
                onClick={() => onCompletado({
                  tipo: 'REFACTURAR_NC',
                  nuevaNota: ncDevolucionEmitida.nuevaNota,
                  saldos: ncDevolucionEmitida.saldos,
                  metodoPagoDevolucion: ncDevolucionEmitida.metodoPagoDevolucion,
                  controlUsado: ncDevolucionEmitida.controlUsado
                })}
                style={{ background: C.verde, color: '#0b1220', fontWeight: 'bold', border: 'none', borderRadius: '6px', padding: '9px 18px', cursor: 'pointer' }}
              >
                🔁 Re-facturar ahora usando saldo en Caja (NC #{ncDevolucionEmitida.nuevaNota?.numeroFactura})
              </button>
            </div>
          </div>
        ) : saldos && (
          <form onSubmit={ejecutarNotaAjuste} style={{ display: 'flex', flexDirection: 'column', gap: '12px' }}>
            {/* Herencia fiscal inmutable */}
            <div style={{ display: 'grid', gridTemplateColumns: 'repeat(4, 1fr)', gap: '8px', background: C.panel2, border: '1px solid ' + C.border, borderRadius: '8px', padding: '10px', fontSize: '0.76rem' }}>
              <div><span style={{ color: C.mute }}>Cliente (Inmutable):</span><br /><b>{saldos.clienteNombre}</b><br /><span style={{ color: C.dim }}>{saldos.clienteRif ? formatearDocumentoVisual(saldos.clienteRif, saldos.clienteTipoIdentificacion) : 'S/RIF'}</span></div>
              <div><span style={{ color: C.mute }}>Factura Origen:</span><br /><b>#{saldos.numeroFactura}</b> · Ctrl: {saldos.numeroControl || 'DIGITAL'}<br /><span style={{ color: C.dim }}>Estado: {saldos.estadoFiscal}</span></div>
              <div><span style={{ color: C.mute }}>Tasa BCV Origen:</span><br /><b>{num(saldos.tasaDeCambio).toFixed(4)} Bs./$</b><br /><span style={{ color: C.verde }}>{(modo === 'NC' || tipoAjuste === 'REVERSO_NC') ? '🔒 Bloqueada a origen' : 'Editable para ND adicional'}</span></div>
              <div><span style={{ color: C.mute }}>Saldo Disponible Ajuste:</span><br /><b style={{ color: C.ambar }}>${fmt2(saldos.saldoDisponibleUSD)}</b><br /><span style={{ color: C.dim }}>{fmtBs(saldos.saldoDisponibleBs)} Bs.</span></div>
            </div>

            {/* Selector de escenario */}
            <div style={{ display: 'grid', gridTemplateColumns: modo === 'ND' && (tipoAjuste === 'CARGO_ADICIONAL' || tipoAjuste === 'DIFERENCIAL_CAMBIARIO') ? '1fr 1fr' : '1fr', gap: '10px' }}>
              <div>
                <label style={{ fontSize: '0.74rem', color: C.mute, display: 'block', marginBottom: '4px' }}>Escenario del Ajuste</label>
                <select
                  value={tipoAjuste}
                  onChange={(e) => {
                    const nextTipo = e.target.value;
                    setTipoAjuste(nextTipo);
                    if (nextTipo === 'DIFERENCIAL_CAMBIARIO') {
                      setTasaNd(num(tasaActualBcv) > 0 ? String(tasaActualBcv) : String(num(saldos.tasaDeCambio)));
                    } else if (nextTipo === 'CARGO_ADICIONAL') {
                      const tDef = usarTasaHistoricaOrigen ? num(saldos.tasaDeCambio) : num(tasaActualBcv || saldos.tasaDeCambio);
                      setTasaNd(tDef > 0 ? String(tDef) : '');
                    }
                  }}
                  style={inputSt}
                >
                  {modo === 'NC' ? (
                    <>
                      <option value="ANULACION_TOTAL">NC — Anulación Total del saldo disponible (100%)</option>
                      <option value="ANULACION_PARCIAL">NC — Anulación Parcial (ítems y cantidades específicas)</option>
                      <option value="DESCUENTO">NC — Descuento o Rebaja Posterior (por % o monto)</option>
                    </>
                  ) : (
                    <>
                      {saldos.estadoFiscal !== 'ANULADA_NC' && <option value="CARGO_ADICIONAL">ND — Cargo Adicional / Ítem Omitido</option>}
                      {saldos.estadoFiscal !== 'ANULADA_NC' && <option value="DIFERENCIAL_CAMBIARIO">ND — Diferencial Cambiario BCV (Solo Bs. / Ref. $ 0,00)</option>}
                      {notasNcRevertibles.length > 0 && <option value="REVERSO_NC">ND — Reverso de Nota de Crédito emitida por error</option>}
                    </>
                  )}
                </select>
              </div>
              {modo === 'ND' && (tipoAjuste === 'CARGO_ADICIONAL' || tipoAjuste === 'DIFERENCIAL_CAMBIARIO') && (
                <div>
                  <label style={{ fontSize: '0.74rem', color: C.mute, display: 'block', marginBottom: '4px' }}>
                    {tipoAjuste === 'DIFERENCIAL_CAMBIARIO' ? 'Tasa BCV de Pago / Liquidación (Bs./USD)' : 'Política de Tasa BCV en ND (Bs./USD)'}
                  </label>
                  {tipoAjuste === 'CARGO_ADICIONAL' && (
                    <div style={{ display: 'grid', gridTemplateColumns: '1fr 1fr', gap: '6px', marginBottom: '6px' }}>
                      <button
                        type="button"
                        onClick={() => {
                          setUsarTasaHistoricaOrigen(true);
                          setTasaNd(String(num(saldos.tasaDeCambio)));
                        }}
                        style={{
                          ...inputSt,
                          cursor: 'pointer',
                          fontSize: '0.71rem',
                          fontWeight: 'bold',
                          textAlign: 'left',
                          background: usarTasaHistoricaOrigen ? '#172554' : C.panel2,
                          border: '1px solid ' + (usarTasaHistoricaOrigen ? C.azul : C.border),
                          color: usarTasaHistoricaOrigen ? '#93c5fd' : C.mute
                        }}
                      >
                        🔒 Tasa Histórica Origen ({num(saldos.tasaDeCambio).toFixed(4)})
                      </button>
                      <button
                        type="button"
                        onClick={() => {
                          setUsarTasaHistoricaOrigen(false);
                          setTasaNd(String(num(tasaActualBcv) > 0 ? num(tasaActualBcv) : num(saldos.tasaDeCambio)));
                        }}
                        style={{
                          ...inputSt,
                          cursor: 'pointer',
                          fontSize: '0.71rem',
                          fontWeight: 'bold',
                          textAlign: 'left',
                          background: !usarTasaHistoricaOrigen ? '#052e16' : C.panel2,
                          border: '1px solid ' + (!usarTasaHistoricaOrigen ? C.verde : C.border),
                          color: !usarTasaHistoricaOrigen ? C.verde : C.mute
                        }}
                      >
                        📅 Tasa BCV Vigente ({num(tasaActualBcv || saldos.tasaDeCambio).toFixed(4)})
                      </button>
                    </div>
                  )}
                  <input
                    type="number"
                    step="0.0001"
                    value={tasaNd}
                    readOnly={tipoAjuste === 'CARGO_ADICIONAL' && usarTasaHistoricaOrigen}
                    onChange={(e) => setTasaNd(e.target.value)}
                    style={{ ...inputSt, opacity: (tipoAjuste === 'CARGO_ADICIONAL' && usarTasaHistoricaOrigen) ? 0.8 : 1 }}
                    required
                  />
                </div>
              )}
            </div>

            {/* Contenido según escenario */}
            {modo === 'NC' && tipoAjuste === 'ANULACION_TOTAL' && (
              <div style={{ background: '#0c1f17', border: '1px solid #065f46', borderRadius: '8px', padding: '10px', fontSize: '0.79rem' }}>
                Se emitirá una <b>Nota de Crédito Total</b> por el saldo completo disponible: <b>$ {fmt2(saldos.saldoDisponibleUSD)} ({fmtBs(saldos.saldoDisponibleBs)} Bs.)</b>. La factura origen pasará a estado <b>ANULADA_NC</b>.
                {saldos.emisionResumidaClinica && <div style={{ color: C.verde, marginTop: '4px' }}>✅ Factura resumida detectada: la NC se imprimirá resumida espejo en 1 hoja Forma Libre + Anexo No Fiscal NC.</div>}
              </div>
            )}

            {modo === 'NC' && (tipoAjuste === 'ANULACION_PARCIAL' || tipoAjuste === 'DESCUENTO') && (
              <div style={{ border: '1px solid ' + C.border, borderRadius: '8px', overflowX: 'auto' }}>
                <table style={{ width: '100%', borderCollapse: 'collapse', fontSize: '0.76rem' }}>
                  <thead>
                    <tr style={{ background: C.panel2, color: C.mute }}>
                      <th style={{ padding: '6px' }}>Sel.</th>
                      <th style={{ padding: '6px', textAlign: 'left' }}>Descripción (Hereda IVA / Tercero)</th>
                      <th style={{ padding: '6px', textAlign: 'right' }}>Disp. Cant</th>
                      <th style={{ padding: '6px', textAlign: 'right' }}>Disp. USD</th>
                      <th style={{ padding: '6px', width: '190px' }}>{tipoAjuste === 'ANULACION_PARCIAL' ? 'Cant. a Acreditar' : 'Descuento (% o $)'}</th>
                    </tr>
                  </thead>
                  <tbody>
                    {(saldos.detalles || []).map((d) => {
                      const s = seleccionesNc[d.idDetalle] || {};
                      const sinSaldo = num(d.subtotalDisponibleUSD) <= 0.005;
                      return (
                        <tr key={d.idDetalle} style={{ borderTop: '1px solid ' + C.border, opacity: sinSaldo ? 0.45 : 1 }}>
                          <td style={{ padding: '6px', textAlign: 'center' }}>
                            <input
                              type="checkbox"
                              disabled={sinSaldo}
                              checked={Boolean(s.checked)}
                              onChange={(e) => setSeleccionesNc({ ...seleccionesNc, [d.idDetalle]: { ...s, checked: e.target.checked } })}
                            />
                          </td>
                          <td style={{ padding: '6px' }}>
                            <b>{d.descripcion}</b>
                            <span style={{ display: 'block', fontSize: '0.68rem', color: C.mute }}>
                              IVA: {num(d.tasaIVA)}% {d.esCuentaDeTerceros ? `· Tercero: ${d.medicoNombre || ''} (${d.medicoRif || ''})` : ''}
                            </span>
                          </td>
                          <td style={{ padding: '6px', textAlign: 'right' }}>{num(d.cantidadDisponible)}</td>
                          <td style={{ padding: '6px', textAlign: 'right', fontWeight: 'bold' }}>${fmt2(d.subtotalDisponibleUSD)}</td>
                          <td style={{ padding: '6px' }}>
                            {tipoAjuste === 'ANULACION_PARCIAL' ? (
                              <div>
                                <input
                                  type="number"
                                  step="0.01"
                                  min="0.01"
                                  max={d.cantidadDisponible}
                                  disabled={!s.checked}
                                  value={s.cantidad ?? ''}
                                  onChange={(e) => setSeleccionesNc({ ...seleccionesNc, [d.idDetalle]: { ...s, cantidad: e.target.value } })}
                                  style={{ ...inputSt, padding: '4px 6px' }}
                                />
                                {d.controlaInventario && (
                                  <label style={{ display: 'flex', alignItems: 'center', gap: '4px', fontSize: '0.67rem', color: C.verde, marginTop: '3px', cursor: 'pointer' }}>
                                    <input
                                      type="checkbox"
                                      disabled={!s.checked}
                                      checked={s.reingresa !== false}
                                      onChange={(e) => setSeleccionesNc({ ...seleccionesNc, [d.idDetalle]: { ...s, reingresa: e.target.checked } })}
                                    />
                                    Reingresar al inventario
                                  </label>
                                )}
                              </div>
                            ) : (
                              <div style={{ display: 'flex', gap: '4px' }}>
                                <select
                                  disabled={!s.checked}
                                  value={s.modoDesc || 'PORC'}
                                  onChange={(e) => setSeleccionesNc({ ...seleccionesNc, [d.idDetalle]: { ...s, modoDesc: e.target.value } })}
                                  style={{ ...inputSt, width: '64px', padding: '4px' }}
                                >
                                  <option value="PORC">%</option>
                                  <option value="USD">$</option>
                                </select>
                                <input
                                  type="number"
                                  step="0.01"
                                  min="0.01"
                                  disabled={!s.checked}
                                  value={s.valorDesc ?? ''}
                                  onChange={(e) => setSeleccionesNc({ ...seleccionesNc, [d.idDetalle]: { ...s, valorDesc: e.target.value } })}
                                  style={{ ...inputSt, padding: '4px 6px' }}
                                />
                              </div>
                            )}
                          </td>
                        </tr>
                      );
                    })}
                  </tbody>
                </table>
              </div>
            )}

            {modo === 'ND' && tipoAjuste === 'DIFERENCIAL_CAMBIARIO' && (
              <div style={{ background: '#0f1b2d', border: '1px solid #1d4ed8', borderRadius: '8px', padding: '10px', display: 'grid', gridTemplateColumns: '1fr 2fr', gap: '10px', alignItems: 'center' }}>
                <div>
                  <label style={{ fontSize: '0.74rem', color: C.mute, display: 'block', marginBottom: '4px' }}>Monto Base USD Cobrado</label>
                  <input type="number" step="0.01" min="0.01" value={usdBaseDiferencial} onChange={(e) => setUsdBaseDiferencial(e.target.value)} style={inputSt} required />
                </div>
                <div style={{ fontSize: '0.78rem', lineHeight: 1.45 }}>
                  <div>
                    <b>Diferencial BCV estimado (solo Bs., Ref. $ 0,00):</b>{' '}
                    <b style={{ color: C.verde }}>
                      {fmtBs(Math.max(0, num(usdBaseDiferencial) * (num(tasaNd) - num(saldos.tasaDeCambio))))} Bs.
                    </b>
                  </div>
                  <div style={{ color: C.mute, fontSize: '0.73rem' }}>
                    Prorratea automáticamente según proporción Exento / Gravado 16% / Honorarios Art. 10 LIVA de la factura #{saldos.numeroFactura} sin inflar la CxC nominal en USD.
                  </div>
                </div>
              </div>
            )}

            {modo === 'ND' && tipoAjuste === 'REVERSO_NC' && (
              <div>
                <label style={{ fontSize: '0.74rem', color: C.mute, display: 'block', marginBottom: '4px' }}>Nota de Crédito a Revertir *</label>
                {notasNcRevertibles.length === 0 ? (
                  <div style={{ color: C.rojo, fontSize: '0.78rem' }}>No hay Notas de Crédito pendientes de reverso en esta factura.</div>
                ) : (
                  <select value={notaRevertidaId} onChange={(e) => setNotaRevertidaId(e.target.value)} style={inputSt} required>
                    {notasNcRevertibles.map((n) => (
                      <option key={n.ventaId} value={n.ventaId}>
                        NC #{n.numeroFactura} ({n.tipoAjuste}) — ${fmt2(n.totalMonedaBase)} / {fmtBs(n.totalMonedaExt)} Bs. — {n.motivoAjuste}
                      </option>
                    ))}
                  </select>
                )}
              </div>
            )}

            {modo === 'ND' && tipoAjuste === 'CARGO_ADICIONAL' && (
              <div style={{ border: '1px solid ' + C.border, borderRadius: '8px', padding: '10px' }}>
                <input
                  value={busqProdNd}
                  onChange={(e) => setBusqProdNd(e.target.value)}
                  placeholder="Buscar servicio / medicina del catálogo para añadir a la ND…"
                  style={{ ...inputSt, marginBottom: '6px' }}
                />
                {busqProdNd.trim() && (
                  <div style={{ maxHeight: '130px', overflowY: 'auto', border: '1px solid ' + C.border, borderRadius: '6px', marginBottom: '8px', background: C.panel2 }}>
                    {productos
                      .filter((p) => `${p.codigoProd} ${p.descripcion}`.toLowerCase().includes(busqProdNd.toLowerCase()))
                      .slice(0, 12)
                      .map((p) => (
                        <div
                          key={`${p.codigoProd}-${p.idProductoUnidad}`}
                          onClick={() => agregarProductoNd(p)}
                          style={{ padding: '6px 9px', cursor: 'pointer', borderBottom: '1px solid ' + C.border, display: 'flex', justifyContent: 'space-between', fontSize: '0.76rem' }}
                        >
                          <span><b>{p.descripcion}</b> ({p.nombreUnidad})</span>
                          <span style={{ color: C.verde }}>${fmt2(p.precioMonedaBase)}</span>
                        </div>
                      ))}
                  </div>
                )}
                {lineasNd.length > 0 && (
                  <table style={{ width: '100%', borderCollapse: 'collapse', fontSize: '0.75rem' }}>
                    <thead>
                      <tr style={{ color: C.mute, textAlign: 'left' }}>
                        <th style={{ padding: '4px' }}>Concepto</th>
                        <th style={{ padding: '4px', width: '75px' }}>Cant.</th>
                        <th style={{ padding: '4px', width: '95px' }}>P.Unit ($)</th>
                        <th style={{ padding: '4px', width: '170px' }}>Médico (si honorario)</th>
                        <th style={{ padding: '4px', width: '32px' }}></th>
                      </tr>
                    </thead>
                    <tbody>
                      {lineasNd.map((l, idx) => (
                        <tr key={idx} style={{ borderTop: '1px solid ' + C.border }}>
                          <td style={{ padding: '4px' }}>{l.descripcion}</td>
                          <td style={{ padding: '4px' }}>
                            <input type="number" step="0.01" min="0.01" value={l.cantidad} onChange={(e) => setLineasNd(lineasNd.map((x, i) => i === idx ? { ...x, cantidad: e.target.value } : x))} style={{ ...inputSt, padding: '4px' }} />
                          </td>
                          <td style={{ padding: '4px' }}>
                            <input type="number" step="0.01" min="0.01" value={l.precioUnitarioUSD} onChange={(e) => setLineasNd(lineasNd.map((x, i) => i === idx ? { ...x, precioUnitarioUSD: e.target.value } : x))} style={{ ...inputSt, padding: '4px' }} />
                          </td>
                          <td style={{ padding: '4px' }}>
                            {l.esTerceros ? (
                              <select value={l.medicoId} onChange={(e) => setLineasNd(lineasNd.map((x, i) => i === idx ? { ...x, medicoId: e.target.value } : x))} style={{ ...inputSt, padding: '4px' }}>
                                <option value="">Seleccione médico…</option>
                                {medicos.map((m) => <option key={m.id} value={m.id}>{m.nombreCompleto}</option>)}
                              </select>
                            ) : <span style={{ color: C.dim }}>N/A</span>}
                          </td>
                          <td style={{ padding: '4px' }}>
                            <button type="button" onClick={() => setLineasNd(lineasNd.filter((_, i) => i !== idx))} style={{ background: 'transparent', border: 'none', color: C.rojo, cursor: 'pointer' }}>✖</button>
                          </td>
                        </tr>
                      ))}
                    </tbody>
                  </table>
                )}
              </div>
            )}

            {tieneExcedenteSobreCxc && (
              <div style={{ background: '#172554', border: '1px solid #1d4ed8', borderRadius: '8px', padding: '10px', fontSize: '0.78rem' }}>
                <div style={{ fontWeight: 'bold', color: '#93c5fd', marginBottom: '6px' }}>
                  {saldos.tieneLoteCasheaCerrado
                    ? '🔒 Lote Cashea cerrado/liquidado: no se rebajará la CxC Cashea; el ajuste se canaliza directamente al paciente.'
                    : `💰 Excedente sobre factura cobrada (CxC pendiente $${fmt2(saldos.saldoPendienteCxCUSD)}): seleccione destino del saldo a favor:`}
                </div>
                <select value={destinoExcedenteNC} onChange={(e) => setDestinoExcedenteNC(e.target.value)} style={inputSt}>
                  <option value="ANTICIPO">Generar Anticipo / Saldo a Favor — {etiquetaCuentaSistema(ctaAnticipoSis)}</option>
                  <option value="REEMBOLSO">Registrar Reembolso por Pagar — {etiquetaCuentaSistema(ctaReembolsoSis)}</option>
                  <option value="DEVOLUCION_CAJA_CONTADO">Devolución a Caja (Venta de Contado — Re-facturar) — {etiquetaCuentaSistema(ctaDevCajaSis)}</option>
                </select>

                {destinoExcedenteNC === 'DEVOLUCION_CAJA_CONTADO' && (
                  <div style={{ marginTop: '8px', display: 'grid', gap: '6px' }}>
                    {!saldos?.cajaAbierta && (
                      <div style={{ padding: '8px', borderRadius: '6px', background: '#450a0a', border: '1px solid #ef4444', color: '#fecaca', fontSize: '0.74rem', fontWeight: 'bold' }}>
                        🚫 Su turno de caja está cerrado. Abra primero su turno en Control de Caja para registrar el egreso de devolución a caja.
                      </div>
                    )}
                    <div>
                      <label style={{ fontSize: '0.72rem', color: '#93c5fd', display: 'block', marginBottom: '3px' }}>
                        Método espejo de compensación en Caja (EGRESO):
                      </label>
                      <select value={metodoPagoDevolucion} onChange={(e) => setMetodoPagoDevolucion(e.target.value)} style={inputSt}>
                        {(saldos?.metodosPagoOriginales || []).map((mp, idx) => (
                          <option key={`${mp.metodoPago}-${idx}`} value={mp.metodoPago}>
                            Original: {mp.metodoPago} ({mp.moneda === 'USD' ? `$${fmt2(mp.montoUSD)}` : `${fmtBs(mp.montoVES)} Bs.`})
                          </option>
                        ))}
                        {['EFECTIVO_USD', 'EFECTIVO_VES', 'TRANSFERENCIA', 'PAGO_MOVIL', 'PUNTO_VENTA', 'ZELLE']
                          .filter((m) => !(saldos?.metodosPagoOriginales || []).some((x) => x.metodoPago === m))
                          .map((m) => <option key={m} value={m}>{m}</option>)}
                      </select>
                    </div>
                  </div>
                )}

                {!ctaDestinoActual?.valida && !cuentaContableExcedenteId && (
                  <div style={{ marginTop: '7px', padding: '7px 9px', borderRadius: '6px', background: '#451a03', border: '1px solid #f59e0b', color: '#fde68a', fontSize: '0.74rem' }}>
                    ⚠️ La clave <b>{claveRequeridaDestino}</b> no tiene una cuenta activa y de movimiento configurada en <b>Conceptos → ⚙️ SISTEMA</b>. Configúrela allí o seleccione una cuenta manualmente abajo.
                  </div>
                )}

                <div style={{ marginTop: '8px' }}>
                  <button
                    type="button"
                    onClick={() => {
                      const next = !mostrarSelectorCuentaExcedente;
                      setMostrarSelectorCuentaExcedente(next);
                      if (!next) setCuentaContableExcedenteId('');
                    }}
                    style={{ background: 'transparent', border: 'none', color: '#93c5fd', cursor: 'pointer', padding: 0, fontSize: '0.75rem', textDecoration: 'underline' }}
                  >
                    {mostrarSelectorCuentaExcedente
                      ? '↩️ Usar cuenta predeterminada de Conceptos SISTEMA'
                      : '⚙️ Cambiar cuenta contable (Plan de Cuentas)'}
                  </button>
                  {mostrarSelectorCuentaExcedente && (
                    <div style={{ marginTop: '6px' }}>
                      <SelectorCuentaContable
                        empresaId={empresaId}
                        API_URL={API_URL}
                        getAuthHeaders={() => headersRef.current()}
                        value={cuentaContableExcedenteId}
                        onChange={(cta) => setCuentaContableExcedenteId(cta ? String(cta.id) : '')}
                        modoFiltro="TODAS"
                        placeholder="— Seleccione cuenta contable del Plan de Cuentas —"
                      />
                    </div>
                  )}
                </div>
              </div>
            )}

            {requiereSupervisorNc && !esSupervisor && (
              <div style={{ display: 'grid', gridTemplateColumns: '1fr 1fr', gap: '10px', background: '#1e1b4b', border: '1px solid #4338ca', borderRadius: '8px', padding: '10px' }}>
                <div style={{ gridColumn: '1 / -1', fontSize: '0.75rem', color: '#c7d2fe' }}>
                  ⚠️ Autorización de supervisor obligatoria ({saldos?.tieneLoteCasheaCerrado ? 'Lote Cashea liquidado' : 'Honorario médico ya liquidado en cierre previo — generará débito en próxima liquidación'}).
                </div>
                <div>
                  <label style={{ fontSize: '0.74rem', color: '#c7d2fe', display: 'block', marginBottom: '3px' }}>Usuario Supervisor (opcional)</label>
                  <input value={usernameSupervisor} onChange={(e) => setUsernameSupervisor(e.target.value)} placeholder="AdminEmpresa / Admin" style={inputSt} />
                </div>
                <div>
                  <label style={{ fontSize: '0.74rem', color: '#c7d2fe', display: 'block', marginBottom: '3px' }}>Clave de Supervisor *</label>
                  <input type="password" value={claveSupervisor} onChange={(e) => setClaveSupervisor(e.target.value)} placeholder="Clave AdminEmpresa" style={inputSt} required />
                </div>
              </div>
            )}

            {/* Motivo y Control Forma Libre */}
            <div style={{ display: 'grid', gridTemplateColumns: esFormaLibre ? '2fr 1fr' : '1fr', gap: '10px' }}>
              <div>
                <label style={{ fontSize: '0.74rem', color: C.mute, display: 'block', marginBottom: '4px' }}>Motivo del ajuste fiscal (impreso en el documento) *</label>
                <input value={motivo} onChange={(e) => setMotivo(e.target.value)} placeholder="Ej. Anulación parcial por devolución de material / Error de emisión" style={inputSt} required />
              </div>
              {esFormaLibre && (
                <div>
                  <label style={{ fontSize: '0.74rem', color: C.mute, display: 'block', marginBottom: '4px' }}>N° Control Forma Libre (1 hoja) *</label>
                  <input value={numeroControl} onChange={(e) => setNumeroControl(e.target.value)} placeholder="00-000123" style={{ ...inputSt, fontFamily: 'monospace' }} required />
                </div>
              )}
            </div>

            {esFormaLibre && (
              <label style={{ display: 'flex', gap: '8px', alignItems: 'center', fontSize: '0.78rem', background: C.panel2, padding: '8px 10px', borderRadius: '6px', border: '1px solid ' + C.border, cursor: 'pointer' }}>
                <input type="checkbox" checked={controlAlineado} onChange={(e) => setControlAlineado(e.target.checked)} />
                <span>Confirmo que la hoja física de Forma Libre con N° Control <b>{numeroControl || '—'}</b> está alineada (1 hoja) y se avanzará el talonario en +1 al emitir.</span>
              </label>
            )}

            <div style={{ display: 'flex', gap: '10px', justifyContent: 'flex-end', marginTop: '4px' }}>
              <button type="button" onClick={onClose} style={{ background: C.panel2, color: C.mute, border: '1px solid ' + C.border, borderRadius: '6px', padding: '8px 16px', cursor: 'pointer' }}>Cancelar</button>
              <button
                type="submit"
                disabled={enviando || faltaCajaParaDevolucion || (modo === 'ND' && tipoAjuste === 'REVERSO_NC' && notasNcRevertibles.length === 0)}
                style={{ background: modo === 'NC' ? C.ambar : C.azul, color: '#0b1220', fontWeight: 'bold', border: 'none', borderRadius: '6px', padding: '8px 18px', cursor: (enviando || faltaCajaParaDevolucion) ? 'not-allowed' : 'pointer', opacity: faltaCajaParaDevolucion ? 0.5 : 1 }}
              >
                {enviando ? '⏳ Emitiendo…' : (modo === 'NC' ? 'Emitir Nota de Crédito' : 'Emitir Nota de Débito')}
              </button>
            </div>
          </form>
        )}
      </div>
    </div>
  );
}
