import { useState, useEffect, useContext, useCallback } from 'react';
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
  rojo: '#f87171'
};

const MENSAJE_DEFECTO = 'El sistema se actualizará en 5 minutos. Por favor finalice su venta actual.';

const fmtFechaHora = (v) => {
  if (!v) return '—';
  const d = new Date(v);
  if (Number.isNaN(d.getTime())) return String(v);
  return d.toLocaleString('es-VE', {
    day: '2-digit',
    month: '2-digit',
    hour: '2-digit',
    minute: '2-digit'
  });
};

export default function MonitorDeployModal({ abierto, onCerrar, onActualizarResumen, onAbrirRespaldos }) {
  const { API_URL, avisoMantenimiento, setAvisoMantenimiento, user } = useContext(ConfigContext);
  const [ventanaMinutos, setVentanaMinutos] = useState(5);
  const [cargando, setCargando] = useState(false);
  const [guardandoAviso, setGuardandoAviso] = useState(false);
  const [error, setError] = useState('');
  const [datos, setDatos] = useState(null);
  const [mensajeInput, setMensajeInput] = useState(() => avisoMantenimiento?.mensaje || MENSAJE_DEFECTO);
  const [estadoRespaldo, setEstadoRespaldo] = useState(null);
  const [disparandoRespaldo, setDisparandoRespaldo] = useState(false);
  const [msgRespaldo, setMsgRespaldo] = useState('');

  const esAdminSistema = String(user?.rol || '').trim().toLowerCase() === 'administradorsistema';

  const cargarEstadoRespaldo = useCallback(async () => {
    if (!esAdminSistema) return;
    const token = localStorage.getItem('token') || sessionStorage.getItem('token') || '';
    if (!API_URL || !token) return;
    try {
      const res = await fetch(`${API_URL}/Sistema/respaldos/estado`, {
        headers: {
          'Content-Type': 'application/json',
          'Authorization': `Bearer ${token}`
        }
      });
      if (res.ok) {
        setEstadoRespaldo(await res.json());
      }
    } catch {
      /* silencioso si el módulo o volumen no está disponible */
    }
  }, [API_URL, esAdminSistema]);

  const cargarEstado = useCallback(async (ventana = ventanaMinutos) => {
    const token = localStorage.getItem('token') || sessionStorage.getItem('token') || '';
    if (!API_URL || !token) return;
    setCargando(true);
    setError('');
    try {
      const res = await fetch(`${API_URL}/Sistema/usuarios-activos?ventanaMinutos=${ventana}`, {
        headers: {
          'Content-Type': 'application/json',
          'Authorization': `Bearer ${token}`
        }
      });
      if (!res.ok) {
        const body = await res.json().catch(() => null);
        throw new Error(body?.message || `HTTP ${res.status}`);
      }
      const json = await res.json();
      setDatos(json);
      if (json?.mantenimiento) {
        setAvisoMantenimiento({
          activo: Boolean(json.mantenimiento.activo),
          mensaje: json.mantenimiento.mensaje || '',
          activadoPor: json.mantenimiento.activadoPor || null,
          activadoUtc: json.mantenimiento.activadoUtc || null
        });
        if (json.mantenimiento.mensaje) {
          setMensajeInput(json.mantenimiento.mensaje);
        }
      }
      if (onActualizarResumen) {
        onActualizarResumen(Number(json?.totalOtrosActivos ?? 0));
      }
    } catch (e) {
      setError(e?.message || 'No se pudo consultar el monitor de usuarios.');
    } finally {
      setCargando(false);
    }
  }, [API_URL, ventanaMinutos, setAvisoMantenimiento, onActualizarResumen]);

  useEffect(() => {
    if (!abierto) return;
    cargarEstado(ventanaMinutos);
    cargarEstadoRespaldo();
  }, [abierto, ventanaMinutos, cargarEstado, cargarEstadoRespaldo]);

  useEffect(() => {
    if (!abierto || !esAdminSistema) return undefined;
    const est = estadoRespaldo?.estado;
    if (est !== 'RUNNING' && est !== 'SOLICITADO') return undefined;
    const id = setInterval(() => { cargarEstadoRespaldo(); }, 4000);
    return () => clearInterval(id);
  }, [abierto, esAdminSistema, estadoRespaldo?.estado, cargarEstadoRespaldo]);

  if (!abierto) return null;

  const sesiones = Array.isArray(datos?.sesiones) ? datos.sesiones : (datos?.sesiones?.$values || []);
  const cajasAbiertas = Array.isArray(datos?.cajasAbiertas) ? datos.cajasAbiertas : (datos?.cajasAbiertas?.$values || []);
  const totalOtros = Number(datos?.totalOtrosActivos ?? 0);
  const avisoActivo = Boolean(datos?.mantenimiento?.activo ?? avisoMantenimiento?.activo);

  const semaforo = totalOtros > 0
    ? {
        color: C.rojo,
        bg: 'rgba(239, 68, 68, 0.14)',
        border: '1px solid rgba(239, 68, 68, 0.45)',
        titulo: '🔴 USUARIOS ACTIVOS — ESPERAR ANTES DE REINICIAR',
        detalle: `Hay ${totalOtros} usuario(s) distinto(s) al administrador actual con actividad en los últimos ${datos?.ventanaMinutos || ventanaMinutos} min.`
      }
    : cajasAbiertas.length > 0
      ? {
          color: C.ambar,
          bg: 'rgba(245, 158, 11, 0.14)',
          border: '1px solid rgba(245, 158, 11, 0.45)',
          titulo: '🟡 PRECAUCIÓN — SIN TRÁFICO RECIENTE, PERO HAY CAJA(S) ABIERTA(S)',
          detalle: 'No hay tráfico reciente, pero existen turnos abiertos (considere posibles ventas en curso < 60 s o impresión local HKA80).'
        }
      : {
          color: C.verde,
          bg: 'rgba(16, 185, 129, 0.14)',
          border: '1px solid rgba(16, 185, 129, 0.45)',
          titulo: '🟢 SEGURO PARA DEPLOY',
          detalle: `0 otros usuarios activos en los últimos ${datos?.ventanaMinutos || ventanaMinutos} min y sin cajas abiertas.`
        };

  const dispararRespaldoPreDeploy = async () => {
    const token = localStorage.getItem('token') || sessionStorage.getItem('token') || '';
    if (!API_URL || !token || disparandoRespaldo) return;
    if (!window.confirm('¿Desea generar un respaldo manual de la base de datos PostgreSQL antes de desplegar?')) {
      return;
    }
    setDisparandoRespaldo(true);
    setMsgRespaldo('');
    try {
      const res = await fetch(`${API_URL}/Sistema/respaldos/ejecutar`, {
        method: 'POST',
        headers: {
          'Content-Type': 'application/json',
          'Authorization': `Bearer ${token}`
        }
      });
      const body = await res.json().catch(() => null);
      if (!res.ok) {
        throw new Error(body?.message || `HTTP ${res.status}`);
      }
      setMsgRespaldo(body?.message || 'Respaldo manual solicitado.');
      await cargarEstadoRespaldo();
    } catch (e) {
      setMsgRespaldo(`⚠️ ${e?.message || 'No se pudo solicitar el respaldo.'}`);
    } finally {
      setDisparandoRespaldo(false);
    }
  };

  const toggleMantenimiento = async (activar) => {
    const token = localStorage.getItem('token') || sessionStorage.getItem('token') || '';
    if (!API_URL || !token) return;
    setGuardandoAviso(true);
    setError('');
    try {
      const res = await fetch(`${API_URL}/Sistema/aviso-mantenimiento`, {
        method: 'POST',
        headers: {
          'Content-Type': 'application/json',
          'Authorization': `Bearer ${token}`
        },
        body: JSON.stringify({
          activo: Boolean(activar),
          mensaje: mensajeInput.trim() || MENSAJE_DEFECTO
        })
      });
      if (!res.ok) {
        const body = await res.json().catch(() => null);
        throw new Error(body?.message || `HTTP ${res.status}`);
      }
      const json = await res.json();
      if (json?.mantenimiento) {
        setAvisoMantenimiento({
          activo: Boolean(json.mantenimiento.activo),
          mensaje: json.mantenimiento.mensaje || '',
          activadoPor: json.mantenimiento.activadoPor || null,
          activadoUtc: json.mantenimiento.activadoUtc || null
        });
      }
      await cargarEstado(ventanaMinutos);
    } catch (e) {
      setError(e?.message || 'No se pudo actualizar el aviso de mantenimiento.');
    } finally {
      setGuardandoAviso(false);
    }
  };

  return (
    <div style={{ position: 'fixed', inset: 0, background: 'rgba(0,0,0,0.72)', display: 'flex', alignItems: 'center', justifyContent: 'center', zIndex: 1200, padding: '14px' }}>
      <div style={{ background: C.panel, border: '1px solid ' + C.border, borderRadius: '12px', padding: '18px 20px', width: '920px', maxWidth: '96vw', maxHeight: '90vh', overflowY: 'auto', color: C.text }}>
        {/* Cabecera */}
        <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', gap: '10px', flexWrap: 'wrap', marginBottom: '12px' }}>
          <div>
            <h3 style={{ margin: 0, color: C.azul, fontSize: '1.08rem' }}>🛰️ Monitor de Usuarios Conectados y Semáforo Pre-Deploy</h3>
            <div style={{ fontSize: '0.76rem', color: C.mute }}>Seguimiento en memoria sin BD · Última venta registrada: {datos?.minutosDesdeUltimaVenta != null ? `hace ${datos.minutosDesdeUltimaVenta} min` : 'Sin ventas registradas'}</div>
          </div>
          <div style={{ display: 'flex', alignItems: 'center', gap: '8px' }}>
            <label style={{ fontSize: '0.76rem', color: C.mute }}>
              Ventana:{' '}
              <select
                value={ventanaMinutos}
                onChange={(e) => setVentanaMinutos(Number(e.target.value))}
                style={{ background: C.panel2, color: C.text, border: '1px solid ' + C.border, borderRadius: '6px', padding: '5px 8px', fontSize: '0.78rem' }}
              >
                <option value={5}>5 min</option>
                <option value={10}>10 min</option>
                <option value={15}>15 min</option>
              </select>
            </label>
            <button
              type="button"
              disabled={cargando}
              onClick={() => cargarEstado(ventanaMinutos)}
              style={{ background: C.azul, color: '#0b1220', border: 'none', borderRadius: '6px', padding: '6px 12px', fontWeight: 'bold', fontSize: '0.78rem', cursor: 'pointer' }}
            >
              {cargando ? '⏳' : '🔄 Refrescar'}
            </button>
            <button
              type="button"
              onClick={onCerrar}
              style={{ background: '#475569', color: '#fff', border: 'none', borderRadius: '6px', padding: '6px 12px', fontWeight: 'bold', fontSize: '0.78rem', cursor: 'pointer' }}
            >
              Cerrar
            </button>
          </div>
        </div>

        {error && (
          <div style={{ background: 'rgba(239,68,68,0.18)', border: '1px solid rgba(239,68,68,0.5)', color: '#fecaca', padding: '8px 12px', borderRadius: '8px', marginBottom: '12px', fontSize: '0.82rem' }}>
            ⚠️ {error}
          </div>
        )}

        {/* Semáforo Pre-Deploy */}
        {datos && (
          <div style={{ background: semaforo.bg, border: semaforo.border, borderRadius: '10px', padding: '12px 14px', marginBottom: '14px' }}>
            <div style={{ fontWeight: 'bold', fontSize: '0.94rem', color: semaforo.color }}>{semaforo.titulo}</div>
            <div style={{ fontSize: '0.8rem', color: C.text, marginTop: '3px' }}>{semaforo.detalle}</div>
          </div>
        )}

        {/* Pill compacto de respaldo pre-deploy (solo AdministradorSistema) */}
        {esAdminSistema && (
          <div style={{
            background: C.panel2,
            border: `1px solid ${
              estadoRespaldo?.ultimoResultado === 'ERROR' || estadoRespaldo?.alertaDesactualizado
                ? 'rgba(239, 68, 68, 0.45)'
                : (estadoRespaldo?.horasDesdeUltimoRespaldo != null && estadoRespaldo.horasDesdeUltimoRespaldo > 24)
                  ? 'rgba(245, 158, 11, 0.45)'
                  : C.border
            }`,
            borderRadius: '10px',
            padding: '10px 14px',
            marginBottom: '14px',
            display: 'flex',
            justifyContent: 'space-between',
            alignItems: 'center',
            flexWrap: 'wrap',
            gap: '10px'
          }}>
            <div style={{ fontSize: '0.8rem' }}>
              <div style={{ fontWeight: 'bold', color: C.text }}>
                {estadoRespaldo?.estado === 'RUNNING' || estadoRespaldo?.estado === 'SOLICITADO'
                  ? '⏳ Respaldo BD en curso...'
                  : estadoRespaldo?.ultimoResultado === 'ERROR'
                    ? '🔴 Último respaldo con error'
                    : estadoRespaldo?.horasDesdeUltimoRespaldo != null
                      ? `${estadoRespaldo.horasDesdeUltimoRespaldo > 24 ? '🟡' : '💾'} Último respaldo: hace ${Number(estadoRespaldo.horasDesdeUltimoRespaldo).toFixed(1)} h`
                      : '💾 Sin información de respaldo reciente'}
              </div>
              {msgRespaldo && (
                <div style={{ fontSize: '0.74rem', color: C.mute, marginTop: '2px' }}>{msgRespaldo}</div>
              )}
            </div>
            <div style={{ display: 'flex', gap: '8px', flexWrap: 'wrap' }}>
              <button
                type="button"
                disabled={disparandoRespaldo || estadoRespaldo?.estado === 'RUNNING' || estadoRespaldo?.estado === 'SOLICITADO' || estadoRespaldo?.volumenLocalDisponible === false}
                onClick={dispararRespaldoPreDeploy}
                style={{
                  background: (disparandoRespaldo || estadoRespaldo?.estado === 'RUNNING' || estadoRespaldo?.estado === 'SOLICITADO' || estadoRespaldo?.volumenLocalDisponible === false) ? '#334155' : C.verde,
                  color: (disparandoRespaldo || estadoRespaldo?.estado === 'RUNNING' || estadoRespaldo?.estado === 'SOLICITADO' || estadoRespaldo?.volumenLocalDisponible === false) ? '#94a3b8' : '#0b1220',
                  border: 'none',
                  borderRadius: '6px',
                  padding: '6px 11px',
                  fontWeight: 'bold',
                  fontSize: '0.76rem',
                  cursor: 'pointer'
                }}
              >
                {disparandoRespaldo ? '⏳ Solicitando…' : '💾 Respaldar BD antes de deploy'}
              </button>
              {onAbrirRespaldos && (
                <button
                  type="button"
                  onClick={onAbrirRespaldos}
                  style={{
                    background: 'rgba(96, 165, 250, 0.16)',
                    color: C.azul,
                    border: '1px solid rgba(96, 165, 250, 0.45)',
                    borderRadius: '6px',
                    padding: '6px 11px',
                    fontWeight: 'bold',
                    fontSize: '0.76rem',
                    cursor: 'pointer'
                  }}
                >
                  🗄️ Abrir Respaldos BD
                </button>
              )}
            </div>
          </div>
        )}

        {/* Tabla de sesiones activas */}
        <div style={{ background: C.panel2, border: '1px solid ' + C.border, borderRadius: '10px', padding: '12px', marginBottom: '14px' }}>
          <div style={{ fontWeight: 'bold', fontSize: '0.85rem', color: C.azul, marginBottom: '8px' }}>
            👥 Sesiones activas en los últimos {datos?.ventanaMinutos || ventanaMinutos} min ({sesiones.length})
          </div>
          {sesiones.length === 0 ? (
            <div style={{ fontSize: '0.8rem', color: C.mute }}>No hay sesiones activas registradas en la ventana seleccionada.</div>
          ) : (
            <div style={{ overflowX: 'auto' }}>
              <table style={{ width: '100%', borderCollapse: 'collapse', fontSize: '0.78rem' }}>
                <thead>
                  <tr style={{ borderBottom: '1px solid ' + C.border, color: C.mute, textAlign: 'left' }}>
                    <th style={{ padding: '6px' }}>Usuario</th>
                    <th style={{ padding: '6px' }}>Rol</th>
                    <th style={{ padding: '6px' }}>Empresa</th>
                    <th style={{ padding: '6px' }}>Pantalla</th>
                    <th style={{ padding: '6px' }}>Última ruta</th>
                    <th style={{ padding: '6px' }}>IP</th>
                    <th style={{ padding: '6px', textAlign: 'right' }}>Actividad</th>
                  </tr>
                </thead>
                <tbody>
                  {sesiones.map((s) => (
                    <tr key={`${s.userId}-${s.username}`} style={{ borderBottom: '1px solid rgba(51,65,85,0.45)' }}>
                      <td style={{ padding: '6px', fontWeight: 'bold' }}>
                        {s.username || s.userId}{' '}
                        {s.esUsuarioActual && <span style={{ color: C.azul, fontSize: '0.7rem' }}>(tú)</span>}
                      </td>
                      <td style={{ padding: '6px' }}>{s.rol || '—'}</td>
                      <td style={{ padding: '6px' }}>{s.empresaNombre || (s.empresaId ? `Empresa #${s.empresaId}` : '—')}</td>
                      <td style={{ padding: '6px', color: C.verde }}>{s.moduloActual || '—'}</td>
                      <td style={{ padding: '6px', color: C.mute }}>{s.ultimaRutaApi || '—'}</td>
                      <td style={{ padding: '6px', color: C.mute }}>{s.ip || '—'}</td>
                      <td style={{ padding: '6px', textAlign: 'right', whiteSpace: 'nowrap' }}>Hace {s.segundosInactivo}s</td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
          )}
        </div>

        {/* Cajas Abiertas */}
        <div style={{ background: C.panel2, border: '1px solid ' + C.border, borderRadius: '10px', padding: '12px', marginBottom: '14px' }}>
          <div style={{ fontWeight: 'bold', fontSize: '0.85rem', color: C.ambar, marginBottom: '8px' }}>
            🧾 Cajas Abiertas en BD ({cajasAbiertas.length})
          </div>
          {cajasAbiertas.length === 0 ? (
            <div style={{ fontSize: '0.8rem', color: C.verde }}>✅ No hay turnos de caja abiertos en ninguna empresa.</div>
          ) : (
            <div style={{ display: 'grid', gap: '6px' }}>
              {cajasAbiertas.map((c) => (
                <div key={c.id} style={{ display: 'flex', justifyContent: 'space-between', flexWrap: 'wrap', gap: '8px', padding: '6px 10px', background: 'rgba(245,158,11,0.08)', border: '1px solid rgba(245,158,11,0.3)', borderRadius: '6px', fontSize: '0.78rem' }}>
                  <span><b>{c.empresaNombre}</b> · Cajero: <b>{c.usuario}</b></span>
                  <span style={{ color: C.mute }}>Apertura: {fmtFechaHora(c.fechaApertura)} ({c.minutosAbierta} min abierta)</span>
                </div>
              ))}
            </div>
          )}
        </div>

        {/* Aviso de Mantenimiento */}
        <div style={{ background: C.panel2, border: '1px solid ' + C.border, borderRadius: '10px', padding: '12px' }}>
          <div style={{ fontWeight: 'bold', fontSize: '0.85rem', color: C.text, marginBottom: '8px' }}>
            📢 Aviso de Mantenimiento Global {avisoActivo && <span style={{ color: C.ambar }}>(ACTIVO)</span>}
          </div>
          <div style={{ display: 'flex', gap: '8px', flexWrap: 'wrap' }}>
            <input
              type="text"
              value={mensajeInput}
              onChange={(e) => setMensajeInput(e.target.value)}
              placeholder={MENSAJE_DEFECTO}
              style={{ flex: 1, minWidth: '260px', background: C.panel, color: C.text, border: '1px solid ' + C.border, borderRadius: '6px', padding: '7px 10px', fontSize: '0.82rem' }}
            />
            {avisoActivo ? (
              <button
                type="button"
                disabled={guardandoAviso}
                onClick={() => toggleMantenimiento(false)}
                style={{ background: '#475569', color: '#fff', border: 'none', borderRadius: '6px', padding: '7px 14px', fontWeight: 'bold', fontSize: '0.8rem', cursor: 'pointer' }}
              >
                {guardandoAviso ? '⏳' : 'Desactivar Aviso'}
              </button>
            ) : (
              <button
                type="button"
                disabled={guardandoAviso}
                onClick={() => toggleMantenimiento(true)}
                style={{ background: C.ambar, color: '#0b1220', border: 'none', borderRadius: '6px', padding: '7px 14px', fontWeight: 'bold', fontSize: '0.8rem', cursor: 'pointer' }}
              >
                {guardandoAviso ? '⏳' : 'Activar Aviso'}
              </button>
            )}
          </div>
        </div>
      </div>
    </div>
  );
}
