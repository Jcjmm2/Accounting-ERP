import { useState, useEffect, useContext, useCallback, useRef } from 'react';
import { ConfigContext } from '../../Context/ConfigContext';

const C = {
  bg: '#0b1220',
  panel: '#1e293b',
  panel2: '#0f172a',
  border: '#334155',
  text: '#e2e8f0',
  mute: '#94a3b8',
  azul: '#60a5fa',
  verde: '#34d399',
  ambar: '#fbbf24',
  rojo: '#f87171',
  morado: '#a78bfa'
};

const fmtFechaVen = (v) => {
  if (!v) return '—';
  const d = new Date(v);
  if (Number.isNaN(d.getTime())) return String(v);
  return d.toLocaleString('es-VE', {
    timeZone: 'America/Caracas',
    day: '2-digit',
    month: '2-digit',
    year: 'numeric',
    hour: '2-digit',
    minute: '2-digit'
  });
};

const fmtTamano = (bytes) => {
  const b = Number(bytes) || 0;
  if (b <= 0) return '0 B';
  if (b < 1024) return `${b} B`;
  const kb = b / 1024;
  if (kb < 1024) return `${kb.toFixed(1)} KB`;
  const mb = kb / 1024;
  if (mb < 1024) return `${mb.toFixed(2)} MB`;
  return `${(mb / 1024).toFixed(2)} GB`;
};

const fmtHoras = (h) => {
  if (h === null || h === undefined || Number.isNaN(Number(h))) return 'Sin registro';
  const val = Number(h);
  if (val < 1) return 'hace menos de 1 h';
  return `hace ${val.toFixed(1)} h`;
};

export default function RespaldosBd() {
  const { API_URL, user } = useContext(ConfigContext);
  const [resumen, setResumen] = useState(null);
  const [cargando, setCargando] = useState(false);
  const [disparando, setDisparando] = useState(false);
  const [error, setError] = useState('');
  const [aviso, setAviso] = useState('');
  const [tab, setTab] = useState('R2'); // 'R2' | 'LOCAL'

  // Modal confirmación contraseña para descarga
  const [modalDescarga, setModalDescarga] = useState(null); // { origen: 'R2' | 'LOCAL', archivo }
  const [claveDescarga, setClaveDescarga] = useState('');
  const [descargando, setDescargando] = useState(false);
  const [errorDescarga, setErrorDescarga] = useState('');

  const pollRef = useRef(null);

  const authHeaders = useCallback(() => {
    const token = localStorage.getItem('token') || sessionStorage.getItem('token') || '';
    return {
      'Content-Type': 'application/json',
      ...(token ? { Authorization: `Bearer ${token}` } : {})
    };
  }, []);

  const cargarResumen = useCallback(async () => {
    if (!API_URL) return;
    setCargando(true);
    setError('');
    try {
      const res = await fetch(`${API_URL}/Sistema/respaldos`, { headers: authHeaders() });
      const body = await res.json().catch(() => null);
      if (!res.ok) {
        throw new Error(body?.message || `Error HTTP ${res.status}`);
      }
      setResumen(body);
    } catch (e) {
      setError(e?.message || 'No se pudo consultar el panel de respaldos.');
    } finally {
      setCargando(false);
    }
  }, [API_URL, authHeaders]);

  const consultarEstadoLigero = useCallback(async () => {
    if (!API_URL) return null;
    try {
      const res = await fetch(`${API_URL}/Sistema/respaldos/estado`, { headers: authHeaders() });
      if (!res.ok) return null;
      return await res.json();
    } catch {
      return null;
    }
  }, [API_URL, authHeaders]);

  useEffect(() => {
    cargarResumen();
    return () => {
      if (pollRef.current) clearInterval(pollRef.current);
    };
  }, [cargarResumen]);

  const estadoProceso = resumen?.proceso?.estado || 'IDLE';
  const enEjecucion = estadoProceso === 'RUNNING' || estadoProceso === 'SOLICITADO';

  useEffect(() => {
    if (pollRef.current) {
      clearInterval(pollRef.current);
      pollRef.current = null;
    }
    if (!enEjecucion) return undefined;

    pollRef.current = setInterval(async () => {
      const est = await consultarEstadoLigero();
      if (!est) return;
      setResumen((prev) => (prev ? { ...prev, proceso: est } : prev));
      if (est.estado === 'IDLE') {
        clearInterval(pollRef.current);
        pollRef.current = null;
        await cargarResumen();
      }
    }, 4000);

    return () => {
      if (pollRef.current) {
        clearInterval(pollRef.current);
        pollRef.current = null;
      }
    };
  }, [enEjecucion, consultarEstadoLigero, cargarResumen]);

  const dispararRespaldoManual = async () => {
    if (!API_URL || disparando || enEjecucion) return;
    setDisparando(true);
    setError('');
    setAviso('');
    try {
      const res = await fetch(`${API_URL}/Sistema/respaldos/ejecutar`, {
        method: 'POST',
        headers: authHeaders()
      });
      const body = await res.json().catch(() => null);
      if (!res.ok) {
        throw new Error(body?.message || `HTTP ${res.status}`);
      }
      setAviso(body?.message || 'Respaldo manual solicitado.');
      await cargarResumen();
    } catch (e) {
      setError(e?.message || 'No se pudo solicitar el respaldo manual.');
    } finally {
      setDisparando(false);
    }
  };

  const abrirModalDescarga = (origen, archivo) => {
    setModalDescarga({ origen, archivo });
    setClaveDescarga('');
    setErrorDescarga('');
  };

  const confirmarDescarga = async (e) => {
    e.preventDefault();
    if (!modalDescarga || !API_URL) return;
    if (!claveDescarga.trim()) {
      setErrorDescarga('Ingrese su contraseña de AdministradorSistema.');
      return;
    }
    setDescargando(true);
    setErrorDescarga('');
    try {
      const endpoint = modalDescarga.origen === 'R2'
        ? `${API_URL}/Sistema/respaldos/descargar-r2`
        : `${API_URL}/Sistema/respaldos/descargar-local`;

      const res = await fetch(endpoint, {
        method: 'POST',
        headers: authHeaders(),
        body: JSON.stringify({
          archivo: modalDescarga.archivo,
          clave: claveDescarga
        })
      });

      if (!res.ok) {
        const body = await res.json().catch(() => null);
        throw new Error(body?.message || `HTTP ${res.status}`);
      }

      if (modalDescarga.origen === 'R2') {
        const data = await res.json();
        const a = document.createElement('a');
        a.href = data.url;
        a.download = data.archivo || modalDescarga.archivo;
        a.target = '_blank';
        a.rel = 'noopener noreferrer';
        document.body.appendChild(a);
        a.click();
        a.remove();
        setAviso(`URL prefirmada generada para ${modalDescarga.archivo} (válida por ${data.expiraEnSegundos || 180} s).`);
      } else {
        const blob = await res.blob();
        const blobUrl = URL.createObjectURL(blob);
        const a = document.createElement('a');
        a.href = blobUrl;
        a.download = modalDescarga.archivo;
        document.body.appendChild(a);
        a.click();
        a.remove();
        setTimeout(() => URL.revokeObjectURL(blobUrl), 2500);
        setAviso(`Descarga iniciada: ${modalDescarga.archivo}.`);
      }

      setModalDescarga(null);
      setClaveDescarga('');
    } catch (err) {
      setErrorDescarga(err?.message || 'Error autorizando la descarga.');
    } finally {
      setDescargando(false);
    }
  };

  const r2Lista = Array.isArray(resumen?.respaldosR2)
    ? resumen.respaldosR2
    : (resumen?.respaldosR2?.$values || []);
  const localLista = Array.isArray(resumen?.respaldosLocales)
    ? resumen.respaldosLocales
    : (resumen?.respaldosLocales?.$values || []);

  const ultimoR2 = r2Lista[0] || null;
  const proc = resumen?.proceso || {};
  const alerta = Boolean(resumen?.alertaDesactualizado ?? proc?.alertaDesactualizado);

  const saludBadge = enEjecucion
    ? { label: '⏳ RESPALDO EN CURSO...', color: C.ambar, sub: `Origen: ${proc.origen || 'MANUAL'} · ${proc.solicitadoPor || user?.username || ''}` }
    : alerta
      ? { label: '🔴 ALERTA (> 36h sin respaldo)', color: C.rojo, sub: fmtHoras(resumen?.horasDesdeUltimoRespaldo) }
      : { label: '🟢 AL DÍA', color: C.verde, sub: fmtHoras(resumen?.horasDesdeUltimoRespaldo) };

  const btnStyle = (bg, fg = '#0b1220', disabled = false) => ({
    background: disabled ? '#334155' : bg,
    color: disabled ? '#94a3b8' : fg,
    border: 'none',
    borderRadius: '8px',
    padding: '8px 14px',
    fontWeight: 'bold',
    fontSize: '0.84rem',
    cursor: disabled ? 'not-allowed' : 'pointer',
    display: 'inline-flex',
    alignItems: 'center',
    gap: '6px'
  });

  const listaActiva = tab === 'R2' ? r2Lista : localLista;

  return (
    <div style={{ padding: '20px', color: C.text, maxWidth: '1240px', margin: '0 auto' }}>
      {/* Encabezado */}
      <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', flexWrap: 'wrap', gap: '12px', marginBottom: '16px' }}>
        <div>
          <h2 style={{ margin: 0, color: C.azul, fontSize: '1.35rem' }}>💾 Respaldos de Base de Datos (PostgreSQL)</h2>
          <div style={{ fontSize: '0.82rem', color: C.mute, marginTop: '2px' }}>
            Control exclusivo de AdministradorSistema · Dumps <code style={{ color: C.text }}>pg_dump 18</code> y almacenamiento off-site en Cloudflare R2
          </div>
        </div>
        <div style={{ display: 'flex', gap: '8px', flexWrap: 'wrap' }}>
          <button
            type="button"
            disabled={disparando || enEjecucion || !resumen?.volumenLocalDisponible}
            onClick={dispararRespaldoManual}
            style={btnStyle(C.verde, '#0b1220', disparando || enEjecucion || !resumen?.volumenLocalDisponible)}
            title={!resumen?.volumenLocalDisponible ? 'Volumen /backups no montado en este entorno' : 'Disparar dump y subida a R2 ahora'}
          >
            {disparando ? '⏳ Solicitando…' : enEjecucion ? '⏳ Respaldo en curso…' : '💾 Generar Respaldo Ahora'}
          </button>
          <button
            type="button"
            disabled={cargando}
            onClick={cargarResumen}
            style={btnStyle(C.azul, '#0b1220', cargando)}
          >
            {cargando ? '⏳' : '🔄 Actualizar'}
          </button>
        </div>
      </div>

      {/* Nota informativa de seguridad */}
      <div style={{
        background: 'rgba(59, 130, 246, 0.1)',
        border: '1px solid rgba(96, 165, 250, 0.35)',
        borderRadius: '8px',
        padding: '10px 14px',
        marginBottom: '14px',
        fontSize: '0.82rem',
        color: '#bfdbfe'
      }}>
        🛡️ <b>Política de integridad:</b> Por seguridad multiempresa, las <b>restauraciones y eliminaciones</b> no están habilitadas desde la web y se ejecutan únicamente por Coolify / pgAdmin / SSH.
      </div>

      {/* Avisos de entorno */}
      {resumen && !resumen.r2Configurado && (
        <div style={{
          background: 'rgba(245, 158, 11, 0.12)',
          border: '1px solid rgba(245, 158, 11, 0.4)',
          borderRadius: '8px',
          padding: '10px 14px',
          marginBottom: '12px',
          fontSize: '0.82rem',
          color: '#fde68a'
        }}>
          ⚠️ Cloudflare R2 no está configurado en el servicio API (variables <code style={{ color: '#fff' }}>S3_ENDPOINT / S3_BUCKET / S3_ACCESS_KEY_ID / S3_SECRET_ACCESS_KEY</code>). Solo se muestran respaldos locales si el volumen está montado.
        </div>
      )}

      {resumen && !resumen.volumenLocalDisponible && (
        <div style={{
          background: 'rgba(148, 163, 184, 0.12)',
          border: '1px solid rgba(148, 163, 184, 0.35)',
          borderRadius: '8px',
          padding: '10px 14px',
          marginBottom: '12px',
          fontSize: '0.82rem',
          color: C.mute
        }}>
          ℹ️ El volumen compartido <code style={{ color: C.text }}>/backups</code> no está montado en este entorno (normal en desarrollo local sin Docker). No se pueden disparar dumps manuales desde aquí.
        </div>
      )}

      {resumen?.errorR2 && (
        <div style={{
          background: 'rgba(239, 68, 68, 0.15)',
          border: '1px solid rgba(239, 68, 68, 0.45)',
          borderRadius: '8px',
          padding: '10px 14px',
          marginBottom: '12px',
          fontSize: '0.82rem',
          color: '#fecaca'
        }}>
          ⚠️ {resumen.errorR2}
        </div>
      )}

      {proc.ultimoResultado === 'ERROR' && proc.ultimoMensajeError && (
        <div style={{
          background: 'rgba(239, 68, 68, 0.15)',
          border: '1px solid rgba(239, 68, 68, 0.45)',
          borderRadius: '8px',
          padding: '10px 14px',
          marginBottom: '12px',
          fontSize: '0.82rem',
          color: '#fecaca'
        }}>
          ❌ Último ciclo con error: {proc.ultimoMensajeError}
        </div>
      )}

      {aviso && (
        <div style={{
          background: 'rgba(16, 185, 129, 0.15)',
          border: '1px solid rgba(16, 185, 129, 0.4)',
          borderRadius: '8px',
          padding: '10px 14px',
          marginBottom: '12px',
          fontSize: '0.82rem',
          color: '#a7f3d0'
        }}>
          ✅ {aviso}
        </div>
      )}

      {error && (
        <div style={{
          background: 'rgba(239, 68, 68, 0.15)',
          border: '1px solid rgba(239, 68, 68, 0.45)',
          borderRadius: '8px',
          padding: '10px 14px',
          marginBottom: '12px',
          fontSize: '0.82rem',
          color: '#fecaca'
        }}>
          ⚠️ {error}
        </div>
      )}

      {/* KPIs */}
      <div style={{ display: 'grid', gridTemplateColumns: 'repeat(auto-fit, minmax(230px, 1fr))', gap: '12px', marginBottom: '18px' }}>
        <div style={{ background: C.panel, border: '1px solid ' + C.border, borderRadius: '10px', padding: '14px' }}>
          <div style={{ fontSize: '0.75rem', color: C.mute, marginBottom: '4px' }}>Salud del respaldo</div>
          <div style={{ fontSize: '1.05rem', fontWeight: 'bold', color: saludBadge.color }}>{saludBadge.label}</div>
          <div style={{ fontSize: '0.78rem', color: C.mute, marginTop: '4px' }}>{saludBadge.sub}</div>
        </div>

        <div style={{ background: C.panel, border: '1px solid ' + C.border, borderRadius: '10px', padding: '14px' }}>
          <div style={{ fontSize: '0.75rem', color: C.mute, marginBottom: '4px' }}>Último respaldo en R2</div>
          <div style={{ fontSize: '1.02rem', fontWeight: 'bold', color: C.text }}>
            {ultimoR2 ? fmtFechaVen(ultimoR2.fechaUtc) : 'Sin respaldos en R2'}
          </div>
          <div style={{ fontSize: '0.78rem', color: C.mute, marginTop: '4px' }}>
            {ultimoR2 ? `${fmtTamano(ultimoR2.tamanoBytes)} · Origen: ${proc.origen || 'AUTOMATICO'}` : (proc.ultimoArchivo ? `Local: ${proc.ultimoArchivo}` : '—')}
          </div>
        </div>

        <div style={{ background: C.panel, border: '1px solid ' + C.border, borderRadius: '10px', padding: '14px' }}>
          <div style={{ fontSize: '0.75rem', color: C.mute, marginBottom: '4px' }}>Almacenamiento R2</div>
          <div style={{ fontSize: '1.02rem', fontWeight: 'bold', color: C.azul }}>
            {resumen?.totalEnR2 ?? 0} archivo(s) · {fmtTamano(resumen?.tamanoTotalR2Bytes ?? 0)}
          </div>
          <div style={{ fontSize: '0.78rem', color: C.mute, marginTop: '4px' }}>
            Retención: Local {resumen?.retencionLocalDias ?? 7}d · R2 {resumen?.retencionR2Dias ?? 30}d
          </div>
        </div>

        <div style={{ background: C.panel, border: '1px solid ' + C.border, borderRadius: '10px', padding: '14px' }}>
          <div style={{ fontSize: '0.75rem', color: C.mute, marginBottom: '4px' }}>Próximo respaldo automático</div>
          <div style={{ fontSize: '1.02rem', fontWeight: 'bold', color: C.morado }}>
            {fmtFechaVen(proc.proximoProgramadoUtc)}
          </div>
          <div style={{ fontSize: '0.78rem', color: C.mute, marginTop: '4px' }}>
            Estado IPC: <b style={{ color: C.text }}>{estadoProceso}</b> {proc.ultimoResultado ? `· Último: ${proc.ultimoResultado}` : ''}
          </div>
        </div>
      </div>

      {/* Pestañas */}
      <div style={{ display: 'flex', gap: '8px', marginBottom: '12px', flexWrap: 'wrap' }}>
        <button
          type="button"
          onClick={() => setTab('R2')}
          style={btnStyle(tab === 'R2' ? C.azul : C.panel2, tab === 'R2' ? '#0b1220' : C.mute)}
        >
          ☁️ Cloudflare R2 (Off-site) ({r2Lista.length})
        </button>
        <button
          type="button"
          onClick={() => setTab('LOCAL')}
          style={btnStyle(tab === 'LOCAL' ? C.azul : C.panel2, tab === 'LOCAL' ? '#0b1220' : C.mute)}
        >
          💽 Volumen Local ({localLista.length})
        </button>
      </div>

      {/* Tabla de archivos */}
      <div style={{ background: C.panel, border: '1px solid ' + C.border, borderRadius: '10px', padding: '14px' }}>
        {cargando && !resumen ? (
          <div style={{ padding: '24px', textAlign: 'center', color: C.mute }}>⏳ Cargando respaldos…</div>
        ) : listaActiva.length === 0 ? (
          <div style={{ padding: '24px', textAlign: 'center', color: C.mute }}>
            {tab === 'R2'
              ? (resumen?.r2Configurado ? 'No hay respaldos registrados en Cloudflare R2.' : 'Cloudflare R2 no está configurado.')
              : (resumen?.volumenLocalDisponible ? 'No hay respaldos en el volumen local.' : 'Volumen local /backups no montado.')}
          </div>
        ) : (
          <div style={{ overflowX: 'auto' }}>
            <table style={{ width: '100%', borderCollapse: 'collapse', fontSize: '0.84rem' }}>
              <thead>
                <tr style={{ borderBottom: '1px solid ' + C.border, color: C.mute, textAlign: 'left' }}>
                  <th style={{ padding: '8px' }}>Archivo</th>
                  <th style={{ padding: '8px' }}>Fecha (VE)</th>
                  <th style={{ padding: '8px', textAlign: 'right' }}>Tamaño</th>
                  <th style={{ padding: '8px', textAlign: 'right' }}>Acción</th>
                </tr>
              </thead>
              <tbody>
                {listaActiva.map((item) => (
                  <tr key={`${tab}-${item.archivo}`} style={{ borderBottom: '1px solid rgba(51,65,85,0.45)' }}>
                    <td style={{ padding: '8px', fontWeight: '600', fontFamily: 'monospace' }}>{item.archivo}</td>
                    <td style={{ padding: '8px' }}>{fmtFechaVen(item.fechaUtc)}</td>
                    <td style={{ padding: '8px', textAlign: 'right', color: C.verde }}>{fmtTamano(item.tamanoBytes)}</td>
                    <td style={{ padding: '8px', textAlign: 'right' }}>
                      <button
                        type="button"
                        onClick={() => abrirModalDescarga(tab, item.archivo)}
                        style={{
                          background: 'rgba(96, 165, 250, 0.16)',
                          color: C.azul,
                          border: '1px solid rgba(96, 165, 250, 0.45)',
                          borderRadius: '6px',
                          padding: '5px 10px',
                          fontSize: '0.78rem',
                          fontWeight: 'bold',
                          cursor: 'pointer'
                        }}
                      >
                        ⬇️ Descargar
                      </button>
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        )}
      </div>

      {/* Modal confirmar contraseña para descarga */}
      {modalDescarga && (
        <div style={{ position: 'fixed', inset: 0, background: 'rgba(0,0,0,0.72)', display: 'flex', alignItems: 'center', justifyContent: 'center', zIndex: 1300, padding: '14px' }}>
          <form
            onSubmit={confirmarDescarga}
            style={{ background: C.panel, border: '1px solid ' + C.border, borderRadius: '12px', padding: '18px 20px', width: '440px', maxWidth: '95vw', color: C.text }}
          >
            <h3 style={{ margin: '0 0 6px 0', color: C.azul, fontSize: '1.04rem' }}>🔐 Confirmar Descarga de Respaldo</h3>
            <div style={{ fontSize: '0.8rem', color: C.mute, marginBottom: '12px' }}>
              Archivo: <b style={{ color: C.text }}>{modalDescarga.archivo}</b> ({modalDescarga.origen === 'R2' ? 'Cloudflare R2' : 'Volumen Local'})
            </div>

            <label style={{ display: 'block', fontSize: '0.78rem', color: C.mute, marginBottom: '4px' }}>
              Contraseña de AdministradorSistema ({user?.username})
            </label>
            <input
              type="password"
              autoFocus
              value={claveDescarga}
              onChange={(e) => setClaveDescarga(e.target.value)}
              placeholder="Ingrese su contraseña..."
              style={{
                width: '100%',
                boxSizing: 'border-box',
                background: C.panel2,
                color: C.text,
                border: '1px solid ' + C.border,
                borderRadius: '6px',
                padding: '8px 10px',
                fontSize: '0.88rem',
                marginBottom: '10px'
              }}
            />

            {errorDescarga && (
              <div style={{ background: 'rgba(239,68,68,0.18)', border: '1px solid rgba(239,68,68,0.5)', color: '#fecaca', padding: '7px 10px', borderRadius: '6px', fontSize: '0.78rem', marginBottom: '10px' }}>
                ⚠️ {errorDescarga}
              </div>
            )}

            <div style={{ display: 'flex', justifyContent: 'flex-end', gap: '8px', marginTop: '6px' }}>
              <button
                type="button"
                disabled={descargando}
                onClick={() => setModalDescarga(null)}
                style={btnStyle('#475569', '#fff', descargando)}
              >
                Cancelar
              </button>
              <button
                type="submit"
                disabled={descargando}
                style={btnStyle(C.verde, '#0b1220', descargando)}
              >
                {descargando ? '⏳ Verificando…' : '⬇️ Autorizar y Descargar'}
              </button>
            </div>
          </form>
        </div>
      )}
    </div>
  );
}
