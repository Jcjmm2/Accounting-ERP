import { useState, useEffect, useContext, useCallback, useRef } from 'react';
import { ConfigContext } from '../../Context/ConfigContext';

const REGEX_4_DECIMALES = /^\d+([.,]\d{4})$/;

const parsearNumero4D = (texto) => {
  const limpio = String(texto ?? '').trim();
  if (!REGEX_4_DECIMALES.test(limpio)) return null;
  const n = Number(limpio.replace(',', '.'));
  return Number.isFinite(n) && n > 0 ? n : null;
};

/**
 * Control obligatorio diario de Tasa BCV para empresas ERP_CLINICA:
 * - No se consulta ni renderiza en empresas CONTABLE.
 * - Escalera de contingencia en 3 niveles:
 *   1) BCV automática -> 2) Manual obligatoria 4 decimales -> 3) Última tasa BD.
 */
export default function ModalConfirmarTasaDia() {
  const { API_URL, user, empresaActiva, setTasa, contextoCargado } = useContext(ConfigContext);

  const empresaId = Number(empresaActiva?.id ?? 0);
  const aplicaControlTasa = ['ERP_CLINICA', 'ERP_COMERCIAL'].includes(String(empresaActiva?.tipoPerfil || '').toUpperCase());

  const [estadoDia, setEstadoDia] = useState(null);
  const [modalAbierto, setModalAbierto] = useState(false);
  const [valorInput, setValorInput] = useState('');
  const [reconsultando, setReconsultando] = useState(false);
  const [guardando, setGuardando] = useState(false);
  const [confirmoVariacion, setConfirmoVariacion] = useState(false);
  const [confirmoContingencia, setConfirmoContingencia] = useState(false);
  const [errorMsg, setErrorMsg] = useState('');

  const inputManualRef = useRef(null);

  const getHeaders = useCallback(() => ({
    'Content-Type': 'application/json',
    'Authorization': `Bearer ${localStorage.getItem('token')}`
  }), []);

  const consultarEstadoDia = useCallback(async ({ abrirSiContingencia = false } = {}) => {
    if (!contextoCargado || !user?.username || !aplicaControlTasa || empresaId <= 0 || !localStorage.getItem('token')) {
      setEstadoDia(null);
      setModalAbierto(false);
      return;
    }

    try {
      const res = await fetch(`${API_URL}/TasaDeCambio/estado-dia?empresaId=${empresaId}`, {
        headers: getHeaders()
      });
      if (!res.ok) return;
      const data = await res.json();
      setEstadoDia(data);
      setErrorMsg('');
      setConfirmoVariacion(false);
      setConfirmoContingencia(false);

      if (data?.aplicaControlDiario && data?.requiereConfirmacion) {
        if (data.bcvDisponible && Number(data.tasaSugeridaBcv) > 0) {
          setValorInput(Number(data.tasaSugeridaBcv).toFixed(4));
        } else {
          setValorInput('');
        }
        setModalAbierto(true);
      } else if (abrirSiContingencia && data?.aplicaControlDiario && data?.enContingencia) {
        // Reconsulta fresca del BCV al pulsar "Actualizar Tasa BCV" desde el cintillo
        setReconsultando(true);
        try {
          const rBcv = await fetch(`${API_URL}/TasaDeCambio/bcv-vigente`, { headers: getHeaders() });
          if (rBcv.ok) {
            const bcv = await rBcv.json();
            const val = Number(bcv?.valor ?? 0);
            setEstadoDia((prev) => ({
              ...prev,
              bcvDisponible: val > 0,
              tasaSugeridaBcv: val > 0 ? val : null,
              fechaValorBcv: bcv?.fechaValor || null,
              fuenteBcv: bcv?.fuente || 'N/A',
              detalleErrorBcv: bcv?.detalleError || null,
              tasaUltimaBd: prev?.tasaActiva || prev?.tasaUltimaBd || null
            }));
            setValorInput(val > 0 ? val.toFixed(4) : '');
          }
        } finally {
          setReconsultando(false);
        }
        setModalAbierto(true);
      } else {
        setModalAbierto(false);
        if (Number(data?.tasaActiva) > 0) {
          setTasa(Number(data.tasaActiva));
          localStorage.setItem('tyted_tasa_activa', String(data.tasaActiva));
        }
      }
    } catch (err) {
      console.warn('Error consultando estado diario de tasa BCV:', err);
    }
  }, [API_URL, contextoCargado, user?.username, aplicaControlTasa, empresaId, getHeaders, setTasa]);

  useEffect(() => {
    consultarEstadoDia();
  }, [consultarEstadoDia]);

  useEffect(() => {
    const onActualizada = () => { consultarEstadoDia(); };
    window.addEventListener('tyted-tasa-dia-actualizada', onActualizada);
    return () => window.removeEventListener('tyted-tasa-dia-actualizada', onActualizada);
  }, [consultarEstadoDia]);

  useEffect(() => {
    if (modalAbierto && estadoDia && !estadoDia.bcvDisponible) {
      setTimeout(() => inputManualRef.current?.focus(), 80);
    }
  }, [modalAbierto, estadoDia]);

  // No renderiza ni consulta fuera de ERP_CLINICA / ERP_COMERCIAL
  if (!contextoCargado || !user?.username || !aplicaControlTasa || empresaId <= 0) {
    return null;
  }

  const reconsultarBcv = async () => {
    setReconsultando(true);
    setErrorMsg('');
    try {
      const res = await fetch(`${API_URL}/TasaDeCambio/bcv-vigente`, { headers: getHeaders() });
      const data = await res.json().catch(() => null);
      const val = Number(data?.valor ?? 0);
      if (res.ok && val > 0) {
        setEstadoDia((prev) => ({
          ...prev,
          bcvDisponible: true,
          tasaSugeridaBcv: val,
          fechaValorBcv: data?.fechaValor || null,
          fuenteBcv: data?.fuente || 'BCV',
          detalleErrorBcv: null
        }));
        setValorInput(val.toFixed(4));
        setConfirmoVariacion(false);
        setConfirmoContingencia(false);
      } else {
        setEstadoDia((prev) => ({
          ...prev,
          bcvDisponible: false,
          tasaSugeridaBcv: null,
          detalleErrorBcv: data?.detalleError || 'Portal BCV sin respuesta válida.'
        }));
        setErrorMsg(`El portal del BCV aún no responde (${data?.detalleError || 'sin conexión'}).`);
      }
    } catch {
      setErrorMsg('No se pudo conectar con el servidor para reconsultar el BCV.');
    } finally {
      setReconsultando(false);
    }
  };

  const tasaUltimaBd = Number(estadoDia?.tasaUltimaBd ?? estadoDia?.tasaActiva ?? 0);
  const bcvDisponible = Boolean(estadoDia?.bcvDisponible && Number(estadoDia?.tasaSugeridaBcv) > 0);
  const sugeridaStr = bcvDisponible ? Number(estadoDia.tasaSugeridaBcv).toFixed(4) : '';
  const valorNormalizado = String(valorInput ?? '').trim().replace(',', '.');
  const valorNum = parsearNumero4D(valorInput);
  const esModoAutomatico = bcvDisponible && valorNormalizado === sugeridaStr;
  const difiereMas15Pct = Boolean(
    valorNum && tasaUltimaBd > 0 && Math.abs(valorNum - tasaUltimaBd) / tasaUltimaBd > 0.15
  );
  const variacionPct = (valorNum && tasaUltimaBd > 0)
    ? (((valorNum - tasaUltimaBd) / tasaUltimaBd) * 100).toFixed(2)
    : null;

  const mostrarNivel3Contingencia = Boolean(
    !bcvDisponible
    && String(valorInput ?? '').trim() === ''
    && tasaUltimaBd > 0
    && !estadoDia?.enContingencia
  );

  const enviarConfirmacion = async (modo) => {
    setErrorMsg('');

    let valorEnviar = null;
    if (modo === 'BCV_AUTO' || modo === 'MANUAL_4D') {
      const parsed = parsearNumero4D(valorInput);
      if (!parsed) {
        setErrorMsg('Debe ingresar la tasa oficial BCV con exactamente 4 decimales (ejemplo: 52.1450).');
        return;
      }
      if (difiereMas15Pct && !confirmoVariacion) {
        setErrorMsg('La tasa ingresada varía más de ±15 % respecto a la última tasa en BD. Marque la confirmación anti-dedazo.');
        return;
      }
      valorEnviar = parsed;
    } else if (modo === 'CONTINGENCIA_ULTIMA_BD') {
      if (!confirmoContingencia) {
        setErrorMsg('Debe marcar la casilla de confirmación de contingencia para continuar con la última tasa de la BD.');
        return;
      }
    }

    setGuardando(true);
    try {
      const res = await fetch(`${API_URL}/TasaDeCambio/confirmar-tasa-dia`, {
        method: 'POST',
        headers: getHeaders(),
        body: JSON.stringify({
          empresaId,
          modo,
          valorTasa: valorEnviar,
          fechaValorBcv: estadoDia?.fechaValorBcv || null
        })
      });
      const d = await res.json().catch(() => null);
      if (!res.ok) {
        setErrorMsg(d?.message || 'No se pudo confirmar la tasa diaria.');
        return;
      }

      const tasaFinal = Number(d?.valorTasaConfirmada ?? valorEnviar ?? tasaUltimaBd);
      if (tasaFinal > 0) {
        setTasa(tasaFinal);
        localStorage.setItem('tyted_tasa_activa', String(tasaFinal));
      }

      if (d?.yaConfirmadaPorOtro) {
        alert(`ℹ️ La tasa del día ya fue grabada por ${d.usuarioResponsable}: Bs. ${tasaFinal.toFixed(4)}`);
      }

      setEstadoDia((prev) => ({
        ...prev,
        requiereConfirmacion: false,
        confirmadaHoy: !d?.enContingencia,
        enContingencia: Boolean(d?.enContingencia),
        tasaActiva: tasaFinal,
        usuarioResponsable: d?.usuarioResponsable || user.username,
        origenConfirmacion: d?.origenConfirmacion || modo
      }));
      setModalAbierto(false);
    } catch {
      setErrorMsg('Error de conexión al confirmar la tasa del día.');
    } finally {
      setGuardando(false);
    }
  };

  return (
    <>
      {/* Cintillo discreto superior cuando la clínica está trabajando en contingencia */}
      {estadoDia?.enContingencia && !modalAbierto && (
        <div
          style={{
            background: '#fef3c7',
            borderBottom: '1px solid #f59e0b',
            color: '#92400e',
            padding: '8px 14px',
            marginBottom: '12px',
            borderRadius: '8px',
            display: 'flex',
            justifyContent: 'space-between',
            alignItems: 'center',
            gap: '10px',
            flexWrap: 'wrap',
            fontSize: '0.82rem'
          }}
        >
          <span>
            ⚠️ <b>Tasa BCV en contingencia</b> (última BD: <b>Bs. {Number(estadoDia.tasaActiva || 0).toFixed(4)}</b>) — Confirmada por <b>{estadoDia.usuarioResponsable}</b>
          </span>
          <button
            type="button"
            onClick={() => consultarEstadoDia({ abrirSiContingencia: true })}
            style={{
              background: '#d97706',
              color: '#fff',
              border: 'none',
              borderRadius: '6px',
              padding: '5px 11px',
              fontWeight: 'bold',
              fontSize: '0.78rem',
              cursor: 'pointer'
            }}
          >
            🔄 Actualizar Tasa BCV
          </button>
        </div>
      )}

      {/* Modal bloqueante obligatorio */}
      {modalAbierto && estadoDia && (
        <div
          style={{
            position: 'fixed',
            inset: 0,
            background: 'rgba(15, 23, 42, 0.80)',
            backdropFilter: 'blur(3px)',
            display: 'flex',
            alignItems: 'center',
            justifyContent: 'center',
            zIndex: 3000,
            padding: '16px'
          }}
        >
          <div
            style={{
              background: '#ffffff',
              color: '#0f172a',
              borderRadius: '14px',
              width: '100%',
              maxWidth: '540px',
              boxShadow: '0 20px 50px rgba(0, 0, 0, 0.35)',
              borderTop: '6px solid #2563eb',
              padding: '22px',
              maxHeight: '92vh',
              overflowY: 'auto'
            }}
          >
            <h2 style={{ margin: '0 0 6px 0', fontSize: '1.15rem', color: '#1e3a8a' }}>
              💱 Confirmación de Tasa BCV del Día — {estadoDia.fechaTrabajo}
            </h2>
            <p style={{ margin: '0 0 14px 0', fontSize: '0.82rem', color: '#475569', lineHeight: 1.45 }}>
              {estadoDia.enContingencia
                ? <>La clínica opera actualmente en contingencia. Actualice a la tasa oficial BCV para completar el cierre diario.</>
                : <>Usted es el primer usuario en abrir el ERP hoy (<b>{user.username}</b>). Confirme la tasa oficial BCV antes de iniciar operaciones.</>}
            </p>

            {/* Tarjeta comparativa: Última BD vs Propuesta BCV */}
            <div style={{ display: 'grid', gridTemplateColumns: '1fr 1fr', gap: '10px', marginBottom: '14px' }}>
              <div style={{ background: '#f8fafc', border: '1px solid #cbd5e1', borderRadius: '8px', padding: '10px' }}>
                <div style={{ fontSize: '0.7rem', fontWeight: 700, color: '#64748b', textTransform: 'uppercase' }}>
                  Última tasa en BD
                </div>
                <div style={{ fontSize: '1.15rem', fontWeight: 800, fontFamily: 'monospace', color: '#0f172a', marginTop: '3px' }}>
                  {tasaUltimaBd > 0 ? `Bs. ${tasaUltimaBd.toFixed(4)}` : 'Sin registro previo'}
                </div>
                {estadoDia.fechaUltimaBd && (
                  <div style={{ fontSize: '0.7rem', color: '#64748b', marginTop: '2px' }}>
                    {new Date(estadoDia.fechaUltimaBd).toLocaleDateString('es-VE')} · {estadoDia.usuarioUltimaBd || 'Sistema'}
                  </div>
                )}
              </div>

              <div style={{
                background: bcvDisponible ? '#f0fdf4' : '#fef2f2',
                border: `1px solid ${bcvDisponible ? '#86efac' : '#fca5a5'}`,
                borderRadius: '8px',
                padding: '10px'
              }}>
                <div style={{ fontSize: '0.7rem', fontWeight: 700, color: bcvDisponible ? '#15803d' : '#b91c1c', textTransform: 'uppercase' }}>
                  Propuesta BCV
                </div>
                <div style={{ fontSize: '1.15rem', fontWeight: 800, fontFamily: 'monospace', color: bcvDisponible ? '#166534' : '#991b1b', marginTop: '3px' }}>
                  {bcvDisponible ? `Bs. ${sugeridaStr}` : 'No disponible'}
                </div>
                <div style={{ fontSize: '0.7rem', color: bcvDisponible ? '#15803d' : '#b91c1c', marginTop: '2px' }}>
                  {bcvDisponible
                    ? `Fecha Valor: ${estadoDia.fechaValorBcv || 'N/D'} · ${estadoDia.fuenteBcv}`
                    : 'Portal bcv.org.ve sin respuesta'}
                </div>
              </div>
            </div>

            {/* Aviso Fecha Valor distinta a hoy */}
            {estadoDia.alertaFechaValor && (
              <div style={{ background: '#fffbeb', border: '1px solid #f59e0b', color: '#92400e', borderRadius: '8px', padding: '8px 10px', fontSize: '0.76rem', marginBottom: '12px', lineHeight: 1.4 }}>
                📅 {estadoDia.alertaFechaValor}
              </div>
            )}

            {/* Aviso Nivel 2 cuando falla BCV */}
            {!bcvDisponible && (
              <div style={{ background: '#fef2f2', border: '1px solid #ef4444', color: '#991b1b', borderRadius: '8px', padding: '9px 11px', fontSize: '0.78rem', marginBottom: '12px', lineHeight: 1.4 }}>
                ❌ No se pudo obtener la tasa desde <code>bcv.org.ve</code>. Ingrese manualmente la tasa oficial BCV con <b>4 decimales</b>.
                {estadoDia.detalleErrorBcv && (
                  <div style={{ fontSize: '0.7rem', marginTop: '3px', opacity: 0.85 }}>{estadoDia.detalleErrorBcv}</div>
                )}
              </div>
            )}

            {/* Campo numérico estricto a 4 decimales */}
            <div style={{ marginBottom: '12px' }}>
              <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', marginBottom: '4px' }}>
                <label style={{ fontSize: '0.75rem', fontWeight: 700, color: '#334155' }}>
                  Tasa BCV a confirmar (4 decimales obligatorios, ej. 52.1450)
                </label>
                <button
                  type="button"
                  onClick={reconsultarBcv}
                  disabled={reconsultando || guardando}
                  style={{
                    background: '#eff6ff',
                    color: '#1d4ed8',
                    border: '1px solid #93c5fd',
                    borderRadius: '6px',
                    padding: '3px 9px',
                    fontSize: '0.73rem',
                    fontWeight: 'bold',
                    cursor: 'pointer'
                  }}
                >
                  {reconsultando ? 'Consultando…' : '🔄 Reconsultar BCV'}
                </button>
              </div>
              <input
                ref={inputManualRef}
                type="text"
                inputMode="decimal"
                value={valorInput}
                onChange={(e) => {
                  setValorInput(e.target.value.replace(/[^0-9.,]/g, ''));
                  setConfirmoVariacion(false);
                  setErrorMsg('');
                }}
                placeholder="0.0000"
                style={{
                  width: '100%',
                  boxSizing: 'border-box',
                  padding: '10px 12px',
                  fontSize: '1.35rem',
                  fontWeight: 'bold',
                  fontFamily: 'monospace',
                  borderRadius: '8px',
                  border: `2px solid ${valorInput && !valorNum ? '#ef4444' : '#94a3b8'}`,
                  color: '#0f172a',
                  background: '#ffffff'
                }}
              />
              {valorInput && !valorNum && (
                <div style={{ color: '#b91c1c', fontSize: '0.73rem', marginTop: '4px', fontWeight: 600 }}>
                  ⚠️ Escriba exactamente 4 decimales después del punto o coma (ej. {tasaUltimaBd > 0 ? tasaUltimaBd.toFixed(4) : '52.0000'}).
                </div>
              )}
            </div>

            {/* Candado anti-dedazo (> ±15% vs última BD) */}
            {difiereMas15Pct && (
              <div style={{ background: '#fef2f2', border: '1px solid #dc2626', color: '#991b1b', borderRadius: '8px', padding: '9px 11px', fontSize: '0.78rem', marginBottom: '12px' }}>
                <div style={{ fontWeight: 'bold', marginBottom: '5px' }}>
                  🚨 Alerta Anti-Dedazo: La tasa digitada ({valorNum?.toFixed(4)}) varía un {variacionPct}% respecto a la última tasa registrada (Bs. {tasaUltimaBd.toFixed(4)}).
                </div>
                <label style={{ display: 'flex', alignItems: 'center', gap: '7px', cursor: 'pointer', fontWeight: 'bold' }}>
                  <input
                    type="checkbox"
                    checked={confirmoVariacion}
                    onChange={(e) => setConfirmoVariacion(e.target.checked)}
                    style={{ width: 'auto' }}
                  />
                  Verifiqué el monto y confirmo grabar esta variación superior al 15%
                </label>
              </div>
            )}

            {errorMsg && (
              <div style={{ background: '#fef2f2', border: '1px solid #ef4444', color: '#991b1b', borderRadius: '7px', padding: '8px 10px', fontSize: '0.78rem', marginBottom: '12px', fontWeight: 600 }}>
                ⚠️ {errorMsg}
              </div>
            )}

            {/* Botones Nivel 1 y Nivel 2 */}
            <div style={{ display: 'flex', gap: '8px', flexDirection: 'column' }}>
              {esModoAutomatico ? (
                <button
                  type="button"
                  disabled={guardando || reconsultando || (difiereMas15Pct && !confirmoVariacion)}
                  onClick={() => enviarConfirmacion('BCV_AUTO')}
                  style={{
                    width: '100%',
                    padding: '12px',
                    borderRadius: '8px',
                    border: 'none',
                    background: '#16a34a',
                    color: '#ffffff',
                    fontWeight: 'bold',
                    fontSize: '0.92rem',
                    cursor: guardando ? 'wait' : 'pointer',
                    opacity: (guardando || (difiereMas15Pct && !confirmoVariacion)) ? 0.6 : 1
                  }}
                >
                  {guardando ? '⏳ Confirmando…' : '✅ Confirmar y Grabar Tasa BCV del Día'}
                </button>
              ) : (
                <button
                  type="button"
                  disabled={guardando || reconsultando || !valorNum || (difiereMas15Pct && !confirmoVariacion)}
                  onClick={() => enviarConfirmacion('MANUAL_4D')}
                  style={{
                    width: '100%',
                    padding: '12px',
                    borderRadius: '8px',
                    border: 'none',
                    background: '#2563eb',
                    color: '#ffffff',
                    fontWeight: 'bold',
                    fontSize: '0.92rem',
                    cursor: (!valorNum || guardando) ? 'not-allowed' : 'pointer',
                    opacity: (!valorNum || guardando || (difiereMas15Pct && !confirmoVariacion)) ? 0.55 : 1
                  }}
                >
                  {guardando ? '⏳ Grabando…' : '✍️ Grabar Tasa Manual (4 Decimales)'}
                </button>
              )}

              {/* Nivel 3 (Último recurso): SOLO visible si !bcvDisponible Y el input manual está vacío */}
              {mostrarNivel3Contingencia && (
                <div style={{ marginTop: '6px', background: '#fffbeb', border: '1px solid #f59e0b', borderRadius: '8px', padding: '10px', display: 'grid', gap: '8px' }}>
                  <label style={{ display: 'flex', alignItems: 'flex-start', gap: '7px', fontSize: '0.76rem', color: '#78350f', cursor: 'pointer', lineHeight: 1.35 }}>
                    <input
                      type="checkbox"
                      checked={confirmoContingencia}
                      onChange={(e) => setConfirmoContingencia(e.target.checked)}
                      style={{ marginTop: '2px', width: 'auto' }}
                    />
                    <span>
                      Confirmo que el portal del BCV no respondió y no dispongo de la tasa oficial en este momento; continuar temporalmente con la última tasa en BD (<b>Bs. {tasaUltimaBd.toFixed(4)}</b>).
                    </span>
                  </label>
                  <button
                    type="button"
                    disabled={!confirmoContingencia || guardando}
                    onClick={() => enviarConfirmacion('CONTINGENCIA_ULTIMA_BD')}
                    style={{
                      width: '100%',
                      padding: '10px',
                      borderRadius: '7px',
                      border: 'none',
                      background: '#d97706',
                      color: '#ffffff',
                      fontWeight: 'bold',
                      fontSize: '0.84rem',
                      cursor: (!confirmoContingencia || guardando) ? 'not-allowed' : 'pointer',
                      opacity: (!confirmoContingencia || guardando) ? 0.5 : 1
                    }}
                  >
                    ⚠️ Continuar en Contingencia con Última Tasa BD
                  </button>
                </div>
              )}
            </div>
          </div>
        </div>
      )}
    </>
  );
}
