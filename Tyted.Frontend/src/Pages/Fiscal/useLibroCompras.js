import { useState, useContext, useCallback } from 'react';
import { ConfigContext } from '../../Context/ConfigContext';
import { fiscalApi, mensajeErrorApi } from '../../Services/Fiscal/FiscalApi';
import { desgloseGasto } from './reportesLibrosFiscal';
import { desgloseCompra } from './libroComprasHelpers';

// ---------------------------------------------------------------------------
// HOOK DEL LIBRO DE COMPRAS FISCAL: carga bajo demanda del libro combinado
// (facturas + gastos) con sus retenciones de IVA (F2) e ISLR (Decreto 1.808),
// los mapas de retención vigente por documento, los totales del período y la
// lista combinada ordenada para la tabla de consulta/edición.
// El selector global empresa/periodo (ConfigContext) rige el rango consultado.
// ---------------------------------------------------------------------------
export function useLibroCompras() {
  const { empresaActiva, periodoActivo } = useContext(ConfigContext);
  const empresaId = Number(empresaActiva?.id ?? 0);
  const fechaInicio = periodoActivo?.fechaInicio;
  const fechaFin = periodoActivo?.fechaFin;

  const [compras, setCompras] = useState([]);
  const [gastos, setGastos] = useState([]);
  const [retenciones, setRetenciones] = useState([]);
  // Retenciones de ISLR emitidas (Decreto 1.808) del periodo/empresa.
  const [retencionesIslr, setRetencionesIslr] = useState([]);
  const [cargando, setCargando] = useState(false);

  const cargarCompras = useCallback(async () => {
    if (!empresaId || !fechaInicio || !fechaFin) {
      setCompras([]);
      return;
    }
    setCargando(true);
    try {
      const data = await fiscalApi.getCompras({ fechaInicio, fechaFin, empresaId });
      setCompras(Array.isArray(data) ? data : (data?.$values || []));
      // Retenciones de IVA del mismo periodo/empresa (F2); un fallo aquí no
      // debe impedir ver el libro de compras.
      try {
        const rets = await fiscalApi.getRetencionesIva({ fechaInicio, fechaFin, empresaId });
        setRetenciones(Array.isArray(rets) ? rets : (rets?.$values || []));
      } catch (errorRet) {
        console.warn('Error cargando retenciones de IVA:', errorRet);
        setRetenciones([]);
      }
      // Retenciones de ISLR del mismo periodo/empresa (Decreto 1.808).
      try {
        const retsIslr = await fiscalApi.getRetencionesIslr({ fechaInicio, fechaFin, empresaId });
        setRetencionesIslr(Array.isArray(retsIslr) ? retsIslr : (retsIslr?.$values || []));
      } catch (errorIslr) {
        console.warn('Error cargando retenciones de ISLR:', errorIslr);
        setRetencionesIslr([]);
      }
      // Gastos fiscales del mismo periodo/empresa (pestaña Compras y Gastos)
      try {
        const gas = await fiscalApi.getGastos({ fechaInicio, fechaFin, empresaId });
        setGastos(Array.isArray(gas) ? gas : (gas?.$values || []));
      } catch (errorGasto) {
        console.warn('Error cargando gastos:', errorGasto);
        setGastos([]);
      }
    } catch (error) {
      console.error('Error cargando el Libro de Compras:', error);
      alert(`❌ No se pudo cargar el Libro de Compras:\n${mensajeErrorApi(error)}`);
    } finally {
      setCargando(false);
    }
  }, [empresaId, fechaInicio, fechaFin]);

  // Retención vigente por documento (compra o gasto fiscal) y total retenido.
  // Monto en Bolívares (Bs.) congelado por el backend (montoRetenidoBs).
  const retencionesIvaVigentes = retenciones.filter((r) => (r.estado || 'Emitida') === 'Emitida');
  const retencionPorCompra = new Map(retencionesIvaVigentes.filter((r) => r.compraId).map((r) => [Number(r.compraId), r]));
  const retencionPorGasto = new Map(retencionesIvaVigentes.filter((r) => r.gastoId).map((r) => [Number(r.gastoId), r]));
  const totalRetenido = retencionesIvaVigentes.reduce((s, r) => s + Number(r.montoRetenidoBs ?? r.montoRetenido ?? 0), 0);

  // Retención de ISLR VIGENTE por compra y por gasto (una sola por documento).
  // Sólo cuentan las retenciones con Estado = Emitida: las anuladas quedan en
  // el histórico (y en el XML de declaraciones NO entran) y permiten re-emitir.
  const retencionesIslrVigentes = retencionesIslr.filter((r) => (r.estado || 'Emitida') === 'Emitida');
  const retencionIslrPorCompra = new Map(retencionesIslrVigentes.filter((r) => r.compraId).map((r) => [Number(r.compraId), r]));
  const retencionIslrPorGasto = new Map(retencionesIslrVigentes.filter((r) => r.gastoId).map((r) => [Number(r.gastoId), r]));
  // Total de ISLR retenido en el periodo (tarjeta de resumen de consultas; el
  // Libro de Compras —ley del IVA— no muestra columna de ISLR: se reporta en
  // su propia relación, modal «📑 Retenciones ISLR»).
  const totalIslrRetenido = retencionesIslrVigentes.reduce((s, r) => s + Number(r.montoRetenidoBs ?? 0), 0);

  // Resumen COMBINADO del período (líneas 30/33/34 del formato SENIAT):
  // facturas de compra + gastos, cada uno con sus alícuotas.
  const totales = compras.reduce((acc, c) => {
    const d = desgloseCompra(c);
    acc.documentos += 1;
    acc.exento += d.exento;
    acc.base8 += d.base8;
    acc.base16 += d.base16;
    acc.base31 += d.base31;
    acc.iva8 += d.iva8;
    acc.iva16 += d.iva16;
    acc.iva31 += d.iva31;
    acc.iva += d.iva;
    acc.total += d.total;
    if (c.isAnulada) acc.anuladas += 1;
    return acc;
  }, { documentos: 0, exento: 0, base8: 0, base16: 0, base31: 0, iva8: 0, iva16: 0, iva31: 0, iva: 0, total: 0, anuladas: 0 });

  gastos.forEach((g) => {
    const d = desgloseGasto(g);
    totales.documentos += 1;
    totales.exento += d.exento;
    totales.base8 += d.base8;
    totales.base16 += d.base16;
    totales.base31 += d.base31;
    totales.iva8 += d.iva8;
    totales.iva16 += d.iva16;
    totales.iva31 += d.iva31;
    totales.iva += d.iva;
    totales.total += d.total;
    if (g.isAnulada) totales.anuladas += 1;
  });

  // Lista COMBINADA facturas + gastos ordenada por fecha (una sola tabla de
  // consulta/edición en lugar de las antiguas pestañas separadas).
  // Cada fila se normaliza a la forma { esGasto, dato } con los campos que
  // consumen TablaDocumentosCombinados y ModalConsultaEdicionDocFiscal:
  // exento/base8/base16/baseGravada/iva/total (desde desgloseCompra/desgloseGasto),
  // alias de fecha, proveedor normalizado, esCredito, pagada y concepto contable.
  const documentosCombinados = [
    ...compras.map((c) => {
      const d = desgloseCompra(c);
      return {
        esGasto: false,
        dato: {
          ...c,
          esGasto: false,
          fecha: c.fechaCompra,
          fechaCompra: c.fechaCompra,
          fechaGasto: c.fechaCompra,
          proveedorId: c.codigoProv ?? c.proveedor?.codigoProv ?? null,
          proveedorNombre: c.proveedor?.razonsocial || '',
          proveedorRif: c.proveedor?.rif || 'S/RIF',
          proveedor: {
            ...(c.proveedor || {}),
            id: c.proveedor?.codigoProv,
            nombre: c.proveedor?.razonsocial || '',
            razonSocial: c.proveedor?.razonsocial || '',
            rif: c.proveedor?.rif || ''
          },
          exento: d.exento,
          base8: d.base8,
          base16: d.base16,
          base31: d.base31,
          iva8: d.iva8,
          iva16: d.iva16,
          iva31: d.iva31,
          baseGravada: Number(d.base8) + Number(d.base16) + Number(d.base31),
          tasaIVA: d.base31 > 0 ? 31 : (d.base16 > 0 ? 16 : (d.base8 > 0 ? 8 : 0)),
          iva: d.iva,
          total: d.total,
          conceptoContableNombre: c.conceptoOperacional?.nombreConcepto || '',
          esCredito: Boolean(c.esCredito),
          pagada: Boolean(c.asientoPagoId)
        }
      };
    }),
    ...gastos.map((g) => {
      const d = desgloseGasto(g);
      return {
        esGasto: true,
        dato: {
          ...g,
          esGasto: true,
          fecha: g.fecha,
          fechaCompra: g.fecha,
          fechaGasto: g.fecha,
          proveedorId: g.codigoProv ?? g.proveedor?.codigoProv ?? null,
          proveedorNombre: g.proveedor?.razonsocial || '',
          proveedorRif: g.proveedor?.rif || 'S/RIF',
          proveedor: {
            ...(g.proveedor || {}),
            id: g.proveedor?.codigoProv,
            nombre: g.proveedor?.razonsocial || '',
            razonSocial: g.proveedor?.razonsocial || '',
            rif: g.proveedor?.rif || ''
          },
          exento: d.exento,
          base8: d.base8,
          base16: d.base16,
          base31: d.base31,
          iva8: d.iva8,
          iva16: d.iva16,
          iva31: d.iva31,
          baseGravada: Number(d.base8) + Number(d.base16) + Number(d.base31),
          tasaIVA: d.alicuota,
          iva: d.iva,
          total: d.total,
          conceptoContableNombre: g.conceptoOperacional?.nombreConcepto || g.concepto || '',
          esCredito: Boolean(g.esCredito),
          pagada: false
        }
      };
    })
  ].sort((a, b) => new Date(a.dato.fecha || 0) - new Date(b.dato.fecha || 0));

  return {
    empresaId, fechaInicio, fechaFin,
    compras, gastos, retenciones, retencionesIslr, cargando,
    cargarCompras,
    retencionPorCompra, retencionPorGasto, totalRetenido,
    retencionIslrPorCompra, retencionIslrPorGasto, totalIslrRetenido,
    totales, documentosCombinados
  };
}
