import { useState, useContext, useMemo, useEffect, useRef } from 'react';
import { ConfigContext } from '../../Context/ConfigContext';
import { fiscalApi, mensajeErrorApi } from '../../Services/Fiscal/FiscalApi';
import { guiaCuentasBase } from './libroComprasHelpers';
import { useVerificacionDuplicadoFiscal, normalizarDocTexto } from './useVerificacionDuplicadoFiscal';
import { useTasaBcvPorFecha } from './useTasaBcvPorFecha';
import {
  fechaHoy,
  periodoSeleccionadoParaAlta,
  fechaAjustadaAlPeriodo,
  avisoPeriodoDistinto,
  etiquetaPeriodo,
  esPeriodoCerrado,
  validarEmisionVsImputacion
} from './periodoDocHelper';

// ---------------------------------------------------------------------------
// HOOK DE ALTA DE GASTO FISCAL (entidad propia, sin inventario): líneas con
// distintas alícuotas en Bs. Requiere periodo contable ABIERTO y usa el
// periodo global de trabajo como destino inicial. Soporta el
// modo híbrido ISLR: el concepto GASTO puede marcar «sujeta a ISLR», lo que
// preselecciona la casilla de emisión (siempre desmarcable). La emisión de la
// retención es SIEMPRE explícita por documento, nunca automática.
// ---------------------------------------------------------------------------
const esContribuyenteEspecial = (empresaActiva) =>
  String(empresaActiva?.tipoContribuyente || '').toLowerCase().includes('especial');

const retencionPorDefectoEmpresa = (empresaActiva) =>
  (esContribuyenteEspecial(empresaActiva) ? (Number(empresaActiva?.tasaRetencionIvaDefecto) || 75) : 0);

const formGastoInicial = (periodos = [], periodoActivo = null, empresaActiva = null) => {
  const periodoIni = periodoSeleccionadoParaAlta(periodos, periodoActivo);
  const dVenc = new Date(Date.now() + 15 * 86400000).toISOString().split('T')[0];
  return {
    fecha: fechaAjustadaAlPeriodo(periodoIni, fechaHoy()),
    periodoId: periodoIni?.id ?? '',
    conceptoId: '',
    codigoProv: '',
    // Datos fiscales del documento soporte (Libro de Compras SENIAT):
    // N° de factura/boleta y N° de control son OBLIGATORIOS («S/N» si el
    // documento no tiene control) y el tipo de transacción es elegible.
    numeroFactura: '',
    numeroControl: '',
    tipoTransaccion: '01',
    porcentajeRetencionIva: retencionPorDefectoEmpresa(empresaActiva),
    esCredito: false,
    fechaVencimiento: dVenc,
    lineasGasto: [{ id: `${Date.now()}-${Math.random()}`, descripcion: '', monto: '', tasaIVA: '16' }]
  };
};

const redondear2 = (valor) => Number((Number(valor) || 0).toFixed(2));

export function useAltaGasto({ empresaId, proveedores, cargarCompras, abrirModalIslr }) {
  const { tasa, periodos, periodoActivo, empresaActiva } = useContext(ConfigContext);
  const tipoContribuyenteEmp = empresaActiva?.tipoContribuyente;
  const tasaRetDefectoEmp = empresaActiva?.tasaRetencionIvaDefecto;

  const [guardandoGasto, setGuardandoGasto] = useState(false);
  const enviandoRef = useRef(false);
  const [contabilizarGastoAuto, setContabilizarGastoAuto] = useState(true);
  // Conceptos de operación tipo GASTO (catálogo por empresa, puente con el
  // plan de cuentas): reemplazan la lista estática de categorías.
  const [conceptosGasto, setConceptosGasto] = useState([]);
  useEffect(() => {
    setConceptosGasto([]);
  }, [empresaId]);
  const [formGasto, setFormGasto] = useState(() => formGastoInicial(periodos, periodoActivo, empresaActiva));
  // Modo híbrido ISLR: preselección de la casilla de emisión (desmarcable).
  const [islrEnGasto, setIslrEnGasto] = useState(false);

  const tasaHook = useTasaBcvPorFecha({
    empresaId,
    fechaIso: formGasto.fecha,
    tasaFallback: tasa
  });

  useEffect(() => {
    setFormGasto((prev) => ({
      ...prev,
      porcentajeRetencionIva: esContribuyenteEspecial({ tipoContribuyente: tipoContribuyenteEmp })
        ? (Number(tasaRetDefectoEmp) || 75)
        : 0
    }));
  }, [empresaId, tipoContribuyenteEmp, tasaRetDefectoEmp]);

  const duplicado = useVerificacionDuplicadoFiscal({
    empresaId,
    codigoProv: formGasto.codigoProv,
    numeroFactura: formGasto.numeroFactura,
    numeroControl: formGasto.numeroControl,
    tipoTransaccion: formGasto.tipoTransaccion
  });

  // Catálogo de conceptos GASTO de la empresa activa (siempre actualizado por empresaId).
  const cargarConceptos = async () => {
    if (!empresaId) { setConceptosGasto([]); return; }
    try {
      const data = await fiscalApi.getConceptos({ empresaId, tipo: 'GASTO' });
      setConceptosGasto(Array.isArray(data) ? data : (data?.$values || []));
    } catch (error) {
      console.warn('Error cargando conceptos de gasto:', error);
    }
  };

  // Limpia el modo GASTO al abrirlo, usando el periodo global de trabajo.
  const limpiar = () => {
    setFormGasto(formGastoInicial(periodos, periodoActivo, empresaActiva));
    setIslrEnGasto(false);
    duplicado.limpiarVerificacion();
  };

  // --- PERIODO DE IMPUTACIÓN (Art. 33/35 LIVA, Art. 75 PA 0071) ---
  const periodoDocGasto = periodos.find((p) => Number(p.id) === Number(formGasto.periodoId)) || null;

  // Cambio de FECHA DE EMISIÓN: sólo actualiza la fecha (no reasigna el periodo).
  const cambiarFechaGasto = (fecha) => {
    setFormGasto((prev) => ({ ...prev, fecha }));
  };

  // Cambio del PERIODO DE IMPUTACIÓN: sólo actualiza el periodo (no toca la fecha).
  const cambiarPeriodoGasto = (periodoId) => {
    setFormGasto((prev) => ({ ...prev, periodoId }));
  };

  // Validación / aviso de emisión vs imputación.
  const emisionGasto = validarEmisionVsImputacion({
    fechaEmision: formGasto.fecha,
    periodoImputacion: periodoDocGasto
  });
  const esEmisionAnterior = Boolean(emisionGasto.esAnterior);
  const avisoEmision = esEmisionAnterior
    ? `Documento de fecha anterior al período: se mostrará con su fecha real de emisión en el Libro de Compras y su crédito fiscal y asiento contable se imputarán en «${periodoDocGasto?.nombre || etiquetaPeriodo(periodoDocGasto)}».`
      + (emisionGasto.aviso ? ` ${emisionGasto.aviso}` : '')
    : (emisionGasto.aviso || null);

  const lineasGastoCalc = useMemo(() => formGasto.lineasGasto.map((linea) => {
    const baseBs = redondear2(linea.monto);
    const tasaIVA = Number(linea.tasaIVA) || 0;
    const ivaBs = redondear2(baseBs * tasaIVA / 100);
    return { ...linea, baseBs, tasaIVA, ivaBs, totalLinea: redondear2(baseBs + ivaBs) };
  }), [formGasto.lineasGasto]);

  const totalesGasto = useMemo(() => {
    const porTasa = (tasa) => redondear2(lineasGastoCalc
      .filter((linea) => linea.tasaIVA === tasa)
      .reduce((suma, linea) => suma + linea.baseBs, 0));
    const ivaPorTasa = (tasa) => redondear2(lineasGastoCalc
      .filter((linea) => linea.tasaIVA === tasa)
      .reduce((suma, linea) => suma + linea.ivaBs, 0));
    const exento = porTasa(0);
    const base8 = porTasa(8);
    const iva8 = ivaPorTasa(8);
    const base16 = porTasa(16);
    const iva16 = ivaPorTasa(16);
    const base31 = porTasa(31);
    const iva31 = ivaPorTasa(31);
    const base = redondear2(exento + base8 + base16 + base31);
    const iva = redondear2(iva8 + iva16 + iva31);
    return { exento, base8, iva8, base16, iva16, base31, iva31, base, iva, total: redondear2(base + iva) };
  }, [lineasGastoCalc]);

  const agregarLineaGasto = () => {
    setFormGasto((prev) => {
      const tasaIVA = prev.lineasGasto.length === 1 && Number(prev.lineasGasto[0].tasaIVA) === 16 ? '0' : '16';
      return {
        ...prev,
        lineasGasto: [...prev.lineasGasto, { id: `${Date.now()}-${Math.random()}`, descripcion: '', monto: '', tasaIVA }]
      };
    });
  };

  const modificarLineaGasto = (idx, campo, valor) => {
    setFormGasto((prev) => ({
      ...prev,
      lineasGasto: prev.lineasGasto.map((linea, i) => (i === idx ? { ...linea, [campo]: valor } : linea))
    }));
  };

  const quitarLineaGasto = (idx) => {
    setFormGasto((prev) => prev.lineasGasto.length <= 1
      ? prev
      : { ...prev, lineasGasto: prev.lineasGasto.filter((_, i) => i !== idx) });
  };

  const guardarGasto = async () => {
    if (enviandoRef.current) return false;
    // PERIODO DE IMPUTACIÓN ABIERTO + emisión ≤ cierre del periodo (el backend
    // vuelve a validar ambas reglas al crear el gasto).
    if (!periodoDocGasto) { alert('⚠️ Seleccione el periodo de imputación (Libro / Forma 30).'); return false; }
    if (esPeriodoCerrado(periodoDocGasto)) { alert(`⚠️ El periodo de imputación «${periodoDocGasto.nombre || etiquetaPeriodo(periodoDocGasto)}» está CERRADO.`); return false; }
    const emision = validarEmisionVsImputacion({ fechaEmision: formGasto.fecha, periodoImputacion: periodoDocGasto });
    if (!emision.valida) { alert(`⚠️ ${emision.error}`); return false; }
    if (!formGasto.conceptoId) { alert('⚠️ Seleccione el concepto contable (GASTO).'); return false; }
    const numFactNorm = normalizarDocTexto(formGasto.numeroFactura);
    const numCtrlNorm = normalizarDocTexto(formGasto.numeroControl);
    if (!numFactNorm) { alert('⚠️ Indique el N° de factura/documento del gasto (dato obligatorio del Libro de Compras).'); return false; }
    if (!numCtrlNorm) {
      alert('⚠️ Indique el N° de control del gasto (dato obligatorio del Libro de Compras).\n\nSi el documento no tiene control (p. ej. boleta de pago), escriba «S/N».');
      return false;
    }
    if (!lineasGastoCalc.some((linea) => linea.baseBs > 0)) {
      alert('⚠️ Indique al menos una línea con monto base mayor a cero.');
      return false;
    }
    const hayLineaGravada = lineasGastoCalc.some((linea) => linea.tasaIVA > 0 && linea.baseBs > 0);
    const proveedorSeleccionado = proveedores.find((p) => Number(p.codigoProv) === Number(formGasto.codigoProv));
    if (formGasto.esCredito && !formGasto.codigoProv) {
      alert('⚠️ Los gastos a CRÉDITO requieren seleccionar un proveedor para crear la Cuenta por Pagar.');
      return false;
    }
    if (hayLineaGravada && (!proveedorSeleccionado || !String(proveedorSeleccionado.rif || proveedorSeleccionado.RIF || '').trim())) {
      alert('⚠️ Los gastos con IVA (crédito fiscal) requieren seleccionar un proveedor con RIF.');
      return false;
    }
    // Retención ISLR desde el formulario (modo híbrido): exige sujeto retenido.
    if (islrEnGasto && !formGasto.codigoProv) {
      alert('⚠️ Marcó «Emitir retención ISLR»: seleccione el proveedor (sujeto retenido con RIF) o desmarque la casilla.');
      return false;
    }
    if (duplicado.estadoDuplicado?.existeExacto) {
      alert(duplicado.estadoDuplicado.mensaje);
      return false;
    }
    if (duplicado.estadoDuplicado?.esAlertaMismoNumeroDistintoControl && !duplicado.confirmarMaquinaDistinta) {
      alert(`${duplicado.estadoDuplicado.mensaje}\n\nMarque la casilla de confirmación antes de guardar.`);
      return false;
    }

    // Capturas previas al confirm (el estado se limpia tras guardar).
    const emitirIslrAlFinalizar = islrEnGasto;
    const conceptoGastoId = formGasto.conceptoId;
    const codigoProvGasto = formGasto.codigoProv;

    const tasaDia = tasaHook.tasaNumerica || Number(tasa) || 1;
    const pctRetIva = (esContribuyenteEspecial(empresaActiva) && totalesGasto.iva > 0)
      ? Number(formGasto.porcentajeRetencionIva || 0)
      : 0;
    const tasasActivas = [...new Set(lineasGastoCalc.filter((linea) => linea.baseBs > 0).map((linea) => linea.tasaIVA))];
    const alicuota = tasasActivas.length === 1 ? tasasActivas[0] : 0;
    const descripciones = lineasGastoCalc.map((linea) => linea.descripcion.trim()).filter(Boolean);
    const conceptoObj = conceptosGasto.find((x) => Number(x.id) === Number(conceptoGastoId));
    const conceptoDocumento = (descripciones.join(' / ') || conceptoObj?.nombreMostrar || conceptoObj?.nombreConcepto || 'Gasto fiscal').slice(0, 300);
    const etiquetaIva = `IVA total Bs. ${totalesGasto.iva.toFixed(2)} (alícuotas: ${tasasActivas.join('%, ')}%)`;

    enviandoRef.current = true;
    try {
      const confirmado = window.confirm(
        `Registrar el gasto «${conceptoDocumento}» por Bs. ${totalesGasto.base.toFixed(2)} — ${etiquetaIva}; total Bs. ${totalesGasto.total.toFixed(2)}.\n\n` +
        `Periodo de imputación: ${etiquetaPeriodo(periodoDocGasto)}\n` +
        `Fecha de emisión (documento): ${formGasto.fecha || '—'}\n` +
        'El monto es la BASE sin IVA; el gasto es un documento fiscal propio: NO toca inventario ni compras.' +
        (contabilizarGastoAuto ? ' Se generará su comprobante contable en el periodo de imputación (Debe Gastos + IVA Crédito / Haber Caja o Proveedores).' : '')
      );
      if (!confirmado) return false;

      const momentoEmpresa = String(empresaActiva?.momentoRetencionIslrDefecto || 'ABONO_EN_CUENTA').toUpperCase();
      const conceptoSelActual = conceptosGasto.find((x) => Number(x.id) === Number(conceptoGastoId));
      const concIslrParaAlta = (!proveedorSeleccionado?.esExentoIslr && emitirIslrAlFinalizar && (!formGasto.esCredito || momentoEmpresa === 'ABONO_EN_CUENTA'))
        ? (Number(formGasto.conceptoIslrId || conceptoSelActual?.conceptoIslrSugeridoId || proveedorSeleccionado?.conceptoIslrSugeridoId) || null)
        : null;

      setGuardandoGasto(true);
      const creado = await fiscalApi.crearGasto({
        empresaId,
        periodoFiscalId: formGasto.periodoId ? Number(formGasto.periodoId) : null,
        fecha: `${formGasto.fecha}T12:00:00`,
        concepto: conceptoDocumento,
        // Concepto operacional (puente con el plan de cuentas): su CuentaContable
        // define la cuenta del Debe del comprobante contable.
        conceptoOperacionalId: Number(formGasto.conceptoId),
        codigoProv: formGasto.codigoProv ? Number(formGasto.codigoProv) : null,
        conceptoIslrId: concIslrParaAlta,
        baseIslrBs: concIslrParaAlta ? totalesGasto.base : null,
        // Datos fiscales del documento soporte (columnas N° Factura/N° Control
        // y Tipo de transacción del Libro de Compras SENIAT).
        numeroFactura: numFactNorm,
        numeroControl: numCtrlNorm,
        tipoTransaccion: formGasto.tipoTransaccion,
        confirmarDuplicadoMaquinaDistinta: Boolean(duplicado.confirmarMaquinaDistinta),
        porcentajeRetencionIva: pctRetIva,
        esCredito: Boolean(formGasto.esCredito),
        fechaVencimiento: formGasto.esCredito && formGasto.fechaVencimiento
          ? `${formGasto.fechaVencimiento}T12:00:00`
          : null,
        // Verdad fiscal en Bs. EXACTOS (montoMonedaExt/ivaMonedaExt) + moneda
        // base USD derivada con la tasa para el asiento contable.
        monto: Number((totalesGasto.base / tasaDia).toFixed(2)),
        montoMonedaExt: totalesGasto.base,
        ivaMonedaExt: totalesGasto.iva,
        tasaDeCambio: tasaDia,
        exento: totalesGasto.exento,
        base8: totalesGasto.base8,
        iva8: totalesGasto.iva8,
        base16: totalesGasto.base16,
        iva16: totalesGasto.iva16,
        base31: totalesGasto.base31,
        iva31: totalesGasto.iva31,
        iva: totalesGasto.iva,
        total: totalesGasto.total,
        alicuota,
        detalles: lineasGastoCalc.map((linea) => ({
          conceptoOperacionalId: Number(formGasto.conceptoId),
          descripcion: linea.descripcion.trim(),
          montoBase: linea.baseBs,
          tasaIVA: linea.tasaIVA,
          montoIva: linea.ivaBs,
          totalLinea: linea.totalLinea
        }))
      });

      if (contabilizarGastoAuto && creado?.id) {
        try {
          const r = await fiscalApi.contabilizarGasto(creado.id);
          if (!r.generada) alert(`⚠️ Gasto registrado, pero el comprobante no se generó:\n${r.advertencia || r.mensaje || ''}${guiaCuentasBase(r.advertencia)}`);
        } catch (errorC) {
          alert(`⚠️ Gasto registrado; el comprobante contable falló:\n${mensajeErrorApi(errorC)}`);
        }
      }

      alert(
        '✅ Gasto fiscal registrado.' +
        (creado?.retencionIvaNumero ? `\n🧾 Retención IVA emitida: ${creado.retencionIvaNumero}` : '') +
        (creado?.retencionIslrNumero ? `\n📑 Retención ISLR emitida: ${creado.retencionIslrNumero}` : '') +
        (creado?.advertenciaIslr ? `\n\n${creado.advertenciaIslr}` : '')
      );
      await cargarCompras();

      // Modo híbrido ISLR: si no se emitió aún en el alta (ej. AL_PAGAR o sin concepto sugerido),
      // abre el modal para simulación/confirmación explícita por documento.
      if (emitirIslrAlFinalizar && creado?.id && !creado?.retencionIslrId && !proveedorSeleccionado?.esExentoIslr) {
        const conceptoSel = conceptosGasto.find((x) => Number(x.id) === Number(conceptoGastoId));
        const prov = proveedores.find((p) => Number(p.codigoProv) === Number(codigoProvGasto)) || null;
        await abrirModalIslr({
          gasto: { ...creado, proveedor: prov },
          conceptoId: conceptoSel?.conceptoIslrSugeridoId || prov?.conceptoIslrSugeridoId || ''
        });
      }
      return true;
    } catch (error) {
      console.error('Error creando gasto:', error);
      if (error?.response?.status === 409) {
        await duplicado.verificarDuplicado({ numeroFactura: numFactNorm, numeroControl: numCtrlNorm });
      }
      alert(`❌ No se pudo registrar el gasto:\n${mensajeErrorApi(error)}`);
      return false;
    } finally {
      enviandoRef.current = false;
      setGuardandoGasto(false);
    }
  };

  return {
    formGasto, setFormGasto,
    lineasGastoCalc, totalesGasto,
    agregarLineaGasto, modificarLineaGasto, quitarLineaGasto,
    conceptosGasto, cargarConceptos,
    islrEnGasto, setIslrEnGasto,
    contabilizarGastoAuto, setContabilizarGastoAuto,
    guardandoGasto,
    guardarGasto, limpiar,
    duplicado,
    tasaHook,
    // Periodo de imputación elegido y aviso si difiere del periodo global.
    periodoDocGasto,
    cambiarFechaGasto, cambiarPeriodoGasto,
    avisoEmision, esEmisionAnterior,
    avisoPeriodo: avisoPeriodoDistinto(periodoDocGasto, periodoActivo)
  };
}
