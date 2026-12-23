import { useState, useEffect, useRef, useContext } from 'react';
import { ConfigContext } from '../../Context/ConfigContext';

const getAuthHeaders = (json = true) => {
  const token = localStorage.getItem('token') || sessionStorage.getItem('token');
  const h = { Authorization: `Bearer ${token}` };
  if (json) h['Content-Type'] = 'application/json';
  return h;
};

export const fmtFechaCortaBcv = (iso) => {
  if (!iso || !/^\d{4}-\d{2}-\d{2}/.test(String(iso))) return '—';
  const [y, m, d] = String(iso).slice(0, 10).split('-');
  return `${d}/${m}/${y}`;
};

export function useTasaBcvPorFecha({ empresaId, fechaIso, tasaFallback = 1 }) {
  const { API_URL } = useContext(ConfigContext);
  const [tasaBcv, setTasaBcv] = useState(() => (Number(tasaFallback) > 0 ? Number(tasaFallback).toFixed(4) : ''));
  const [infoTasaBcv, setInfoTasaBcv] = useState(null);
  const [cargandoTasa, setCargandoTasa] = useState(false);
  const [importandoBcv, setImportandoBcv] = useState(false);
  const [avisoImportBcv, setAvisoImportBcv] = useState('');
  const seqRef = useRef(0);

  const consultar = async (fecha) => {
    if (!fecha || !empresaId) return null;
    try {
      const params = new URLSearchParams({ fecha, empresaId: String(empresaId) });
      const res = await fetch(`${API_URL}/TasaDeCambio/por-fecha?${params.toString()}`, {
        headers: getAuthHeaders(false)
      });
      const d = await res.json().catch(() => null);
      if (!res.ok) {
        return {
          encontrada: false,
          esFechaExacta: false,
          fechaConsultada: fecha,
          valorTasa: 0,
          mensaje: d?.message || 'No se pudo consultar la tasa BCV.'
        };
      }
      return d;
    } catch {
      return {
        encontrada: false,
        esFechaExacta: false,
        fechaConsultada: fecha,
        valorTasa: 0,
        mensaje: 'Error de conexión consultando tasa BCV.'
      };
    }
  };

  const sincronizar = async (fecha) => {
    if (!fecha || !empresaId) return null;
    const seq = ++seqRef.current;
    setCargandoTasa(true);
    setAvisoImportBcv('');
    const d = await consultar(fecha);
    if (seq !== seqRef.current) return null;
    setCargandoTasa(false);
    setInfoTasaBcv(d);
    if (d?.encontrada && Number(d.valorTasa) > 0) {
      setTasaBcv(Number(d.valorTasa).toFixed(4));
    }
    return d;
  };

  const importarBcv = async () => {
    if (!fechaIso || !empresaId) return;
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
      const refreshed = await sincronizar(fechaIso);
      if ((data?.guardadas ?? 0) === 0 && !refreshed?.esFechaExacta) {
        setAvisoImportBcv('El histórico BCV no publicó tasa nueva para esta fecha (posible fin de semana o feriado).');
      }
    } catch {
      setAvisoImportBcv('❌ Error de conexión al importar tasa BCV.');
    } finally {
      setImportandoBcv(false);
    }
  };

  useEffect(() => {
    if (!empresaId || !fechaIso) return;
    sincronizar(fechaIso);
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [empresaId, fechaIso]);

  const tasaNumerica = Number(tasaBcv) > 0 ? Number(tasaBcv) : (Number(tasaFallback) > 0 ? Number(tasaFallback) : 1);

  return {
    tasaBcv,
    setTasaBcv,
    tasaNumerica,
    infoTasaBcv,
    cargandoTasa,
    importandoBcv,
    avisoImportBcv,
    importarBcv
  };
}
