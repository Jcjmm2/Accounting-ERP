import { useState, useRef, useCallback, useEffect } from 'react';
import { fiscalApi } from '../../Services/Fiscal/FiscalApi';

export const normalizarDocTexto = (valor) => String(valor || '').trim().toUpperCase();

/**
 * Hook reutilizable para verificar en vivo si un documento (Compra o Gasto)
 * colisiona con otro registro activo de la misma empresa y proveedor.
 */
export function useVerificacionDuplicadoFiscal({
  empresaId,
  codigoProv,
  numeroFactura,
  numeroControl,
  tipoTransaccion,
  excluirId = null,
  excluirOrigen = null,
  habilitado = true
}) {
  const [verificando, setVerificando] = useState(false);
  const [estadoDuplicado, setEstadoDuplicado] = useState(null);
  const [confirmarMaquinaDistinta, setConfirmarMaquinaDistinta] = useState(false);
  const seqRef = useRef(0);

  const limpiarVerificacion = useCallback(() => {
    seqRef.current += 1;
    setEstadoDuplicado(null);
    setConfirmarMaquinaDistinta(false);
    setVerificando(false);
  }, []);

  const verificar = useCallback(async (override = {}) => {
    if (!habilitado || !empresaId) {
      limpiarVerificacion();
      return null;
    }

    const prov = Number(override.codigoProv ?? codigoProv) || 0;
    const fact = normalizarDocTexto(override.numeroFactura ?? numeroFactura);
    const ctrl = normalizarDocTexto(override.numeroControl ?? numeroControl);
    const tipo = override.tipoTransaccion ?? tipoTransaccion ?? '01';

    if (!prov || (!fact && !/^\d{2}-\d+$/.test(ctrl))) {
      setEstadoDuplicado(null);
      setConfirmarMaquinaDistinta(false);
      return null;
    }

    const seq = ++seqRef.current;
    setVerificando(true);
    try {
      const res = await fiscalApi.verificarDuplicadoCompraGasto({
        empresaId,
        codigoProv: prov,
        numeroFactura: fact,
        numeroControl: ctrl,
        tipoTransaccion: tipo,
        excluirId,
        excluirOrigen
      });
      if (seq !== seqRef.current) return null;
      setEstadoDuplicado(res || null);
      if (!res?.esAlertaMismoNumeroDistintoControl) {
        setConfirmarMaquinaDistinta(false);
      }
      return res;
    } catch {
      if (seq === seqRef.current) setEstadoDuplicado(null);
      return null;
    } finally {
      if (seq === seqRef.current) setVerificando(false);
    }
  }, [habilitado, empresaId, codigoProv, numeroFactura, numeroControl, tipoTransaccion, excluirId, excluirOrigen, limpiarVerificacion]);

  // Al cambiar proveedor o tipo de transacción (cuando ya hay factura/control) o deshabilitarse, re-evalúa.
  useEffect(() => {
    if (!habilitado) {
      limpiarVerificacion();
      return;
    }
    const fact = normalizarDocTexto(numeroFactura);
    const ctrl = normalizarDocTexto(numeroControl);
    if (Number(codigoProv) > 0 && (fact || /^\d{2}-\d+$/.test(ctrl))) {
      const timer = setTimeout(() => { verificar(); }, 180);
      return () => clearTimeout(timer);
    }
    setEstadoDuplicado(null);
    setConfirmarMaquinaDistinta(false);
    return undefined;
  }, [habilitado, empresaId, codigoProv, tipoTransaccion, excluirId, excluirOrigen]);

  const bloqueadoPorDuplicado = Boolean(estadoDuplicado?.existeExacto)
    || (Boolean(estadoDuplicado?.esAlertaMismoNumeroDistintoControl) && !confirmarMaquinaDistinta);

  return {
    verificandoDuplicado: verificando,
    estadoDuplicado,
    confirmarMaquinaDistinta,
    setConfirmarMaquinaDistinta,
    bloqueadoPorDuplicado,
    verificarDuplicado: verificar,
    limpiarVerificacion
  };
}
