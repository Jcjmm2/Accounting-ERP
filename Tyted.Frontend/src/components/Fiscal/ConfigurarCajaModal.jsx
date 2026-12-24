import { useState, useEffect, useCallback } from 'react';
import FiscalAgentClient from '../../Services/Fiscal/FiscalAgentClient';
import {
  obtenerEstacionLocal,
  guardarEstacionLocal,
  desvincularEstacionLocal
} from '../../Services/Fiscal/EstacionLocalStorage';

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
  teal: '#14b8a6'
};

const normalizarRif = (v) => String(v || '').toUpperCase().replace(/[^A-Z0-9]/g, '');

export default function ConfigurarCajaModal({
  abierto,
  onCerrar,
  empresaActiva,
  API_URL,
  onEstacionActualizada
}) {
  const empresaId = Number(empresaActiva?.id ?? 0);
  const token = localStorage.getItem('token') || sessionStorage.getItem('token');
  const authHeaders = useCallback(() => ({
    'Content-Type': 'application/json',
    'Authorization': 'Bearer ' + token
  }), [token]);

  const [estacionLocal, setEstacionLocal] = useState(() => obtenerEstacionLocal(empresaId));
  const [estacionesEmpresa, setEstacionesEmpresa] = useState([]);
  const [cargandoEstaciones, setCargandoEstaciones] = useState(false);

  const [nombreCaja, setNombreCaja] = useState('Caja Principal 1');
  const [urlAgente, setUrlAgente] = useState('http://localhost:5180');
  const [apiKey, setApiKey] = useState('');
  const [puertoCom, setPuertoCom] = useState('COM3');
  const [puertosDisponibles, setPuertosDisponibles] = useState([]);

  const [buscandoCom, setBuscandoCom] = useState(false);
  const [verificandoEstado, setVerificandoEstado] = useState(false);
  const [imprimiendoPrueba, setImprimiendoPrueba] = useState(false);
  const [guardandoEstacion, setGuardandoEstacion] = useState(false);
  const [descargandoZip, setDescargandoZip] = useState(false);

  const [estadoAgente, setEstadoAgente] = useState(null);
  const [mensaje, setMensaje] = useState({ texto: '', tipo: '' });

  const cargarEstaciones = useCallback(async () => {
    if (!empresaId) return;
    setCargandoEstaciones(true);
    try {
      const res = await fetch(`${API_URL}/EstacionesCaja?empresaId=${empresaId}`, { headers: authHeaders() });
      if (res.ok) {
        const d = await res.json();
        setEstacionesEmpresa(Array.isArray(d) ? d : (d?.$values || []));
      }
    } catch {
      setEstacionesEmpresa([]);
    } finally {
      setCargandoEstaciones(false);
    }
  }, [API_URL, authHeaders, empresaId]);

  useEffect(() => {
    if (!abierto || !empresaId) return;
    const local = obtenerEstacionLocal(empresaId);
    setEstacionLocal(local);
    setNombreCaja(local.nombreCaja || 'Caja Principal 1');
    setUrlAgente(local.urlAgente || empresaActiva?.urlAgenteFiscal || 'http://localhost:5180');
    setApiKey(local.apiKey || empresaActiva?.apiKeyAgenteFiscal || '');
    setPuertoCom(local.puertoCom || empresaActiva?.puertoComFiscal || 'COM3');
    setEstadoAgente(null);
    setMensaje({ texto: '', tipo: '' });
    cargarEstaciones();
  }, [abierto, empresaId, empresaActiva?.urlAgenteFiscal, empresaActiva?.apiKeyAgenteFiscal, empresaActiva?.puertoComFiscal, cargarEstaciones]);

  if (!abierto) return null;

  const cfgActual = { urlAgente, apiKey };
  const rifEmpresaNorm = normalizarRif(empresaActiva?.rif || empresaActiva?.RIF);
  const rifMaquinaNorm = normalizarRif(estadoAgente?.s1?.rifNormalizado || estadoAgente?.s1?.rif);
  const rifCoincide = Boolean(estadoAgente?.s1 && rifEmpresaNorm && rifMaquinaNorm && rifEmpresaNorm === rifMaquinaNorm);

  const verificarEstadoYCom = async () => {
    setVerificandoEstado(true);
    setMensaje({ texto: '', tipo: '' });
    try {
      const [est, pts] = await Promise.all([
        FiscalAgentClient.obtenerEstado(cfgActual),
        FiscalAgentClient.listarPuertos(cfgActual).catch(() => ({ puertos: [] }))
      ]);
      setEstadoAgente(est);
      if (Array.isArray(pts?.puertos)) setPuertosDisponibles(pts.puertos);
      if (est?.puertoCom) setPuertoCom(est.puertoCom);
      setMensaje({ texto: '✅ Agente Fiscal conectado y estado verificado.', tipo: 'ok' });
    } catch (e) {
      setEstadoAgente(null);
      setMensaje({ texto: `❌ No se pudo contactar al Agente Fiscal en ${urlAgente}: ${e?.message || ''}`, tipo: 'err' });
    } finally {
      setVerificandoEstado(false);
    }
  };

  const autodetectarHka80 = async () => {
    setBuscandoCom(true);
    setMensaje({ texto: '🔍 Sondeando puertos COM del equipo (1-2 s por puerto)…', tipo: 'info' });
    try {
      const res = await FiscalAgentClient.autodetectarCom(true, cfgActual);
      if (Array.isArray(res?.puertosProbados)) {
        setPuertosDisponibles((prev) => Array.from(new Set([...prev, ...res.puertosProbados])));
      }
      if (res?.encontrado) {
        setPuertoCom(res.puertoCom || 'COM3');
        setMensaje({
          texto: `✅ Impresora HKA80 detectada en ${res.puertoCom} · RIF ${res.rif} · Serial ${res.serial}.`,
          tipo: 'ok'
        });
        await verificarEstadoYCom();
      } else {
        setMensaje({
          texto: res?.message || '⚠️ No se detectó HKA80 en los puertos COM disponibles. Seleccione el puerto manualmente.',
          tipo: 'err'
        });
      }
    } catch (e) {
      setMensaje({ texto: `❌ Error en autodetección COM: ${e?.message || ''}`, tipo: 'err' });
    } finally {
      setBuscandoCom(false);
    }
  };

  const aplicarPuertoManual = async () => {
    if (!puertoCom.trim()) return;
    setVerificandoEstado(true);
    try {
      await FiscalAgentClient.actualizarConfiguracion({ puertoCom: puertoCom.trim().toUpperCase() }, cfgActual);
      await verificarEstadoYCom();
    } catch (e) {
      setMensaje({ texto: `❌ No se pudo aplicar puerto ${puertoCom}: ${e?.message || ''}`, tipo: 'err' });
      setVerificandoEstado(false);
    }
  };

  const imprimirTicketPrueba = async () => {
    setImprimiendoPrueba(true);
    try {
      await FiscalAgentClient.imprimirNoFiscal([
        'TYTED ERP - PRUEBA DE ESTACION',
        `EMPRESA: ${String(empresaActiva?.razonSocial || empresaActiva?.nombre || '').slice(0, 28)}`,
        `CAJA: ${String(nombreCaja || 'CAJA POS').slice(0, 30)}`,
        `PUERTO: ${puertoCom || 'COM3'}`
      ], cfgActual);
      setMensaje({ texto: '🧾 Ticket no fiscal de prueba impreso correctamente.', tipo: 'ok' });
    } catch (e) {
      setMensaje({ texto: `❌ Error imprimiendo ticket de prueba: ${e?.message || ''}`, tipo: 'err' });
    } finally {
      setImprimiendoPrueba(false);
    }
  };

  const destrabarDocumento = async () => {
    setVerificandoEstado(true);
    try {
      await FiscalAgentClient.anularAbierto(cfgActual);
      await verificarEstadoYCom();
    } catch (e) {
      setMensaje({ texto: `❌ Error ejecutando comando 7: ${e?.message || ''}`, tipo: 'err' });
      setVerificandoEstado(false);
    }
  };

  const descargarInstaladorZip = async () => {
    if (!empresaId) return;
    setDescargandoZip(true);
    try {
      const qs = estacionLocal?.estacionId
        ? `empresaId=${empresaId}&estacionId=${estacionLocal.estacionId}`
        : `empresaId=${empresaId}`;
      const res = await fetch(`${API_URL}/EstacionesCaja/descargar-instalador?${qs}`, {
        headers: { 'Authorization': 'Bearer ' + token }
      });
      if (!res.ok) {
        throw new Error(await res.text() || `HTTP ${res.status}`);
      }
      const blob = await res.blob();
      const url = URL.createObjectURL(blob);
      const a = document.createElement('a');
      a.href = url;
      a.download = `TytedFiscalAgent-${rifEmpresaNorm || empresaId}.zip`;
      document.body.appendChild(a);
      a.click();
      a.remove();
      URL.revokeObjectURL(url);
      setMensaje({ texto: '⬇️ Paquete instalador descargado. Descomprima y ejecute Instalar-Caja.bat como administrador.', tipo: 'ok' });
    } catch (e) {
      setMensaje({ texto: `❌ Error descargando instalador: ${e?.message || ''}`, tipo: 'err' });
    } finally {
      setDescargandoZip(false);
    }
  };

  const activarComoCajaFiscal = async () => {
    if (!nombreCaja.trim()) {
      setMensaje({ texto: 'Indique un nombre para identificar esta Caja (ej. Caja Principal 1).', tipo: 'err' });
      return;
    }
    setGuardandoEstacion(true);
    try {
      const dto = {
        empresaId,
        codigoEstacion: estacionLocal?.codigoEstacion || undefined,
        nombre: nombreCaja.trim(),
        tipoEstacion: 'CAJA_FISCAL',
        urlAgenteFiscal: urlAgente.trim() || 'http://localhost:5180',
        apiKeyAgente: apiKey.trim(),
        puertoComDetectado: (estadoAgente?.puertoCom || puertoCom || '').trim().toUpperCase() || null,
        serialMaquinaFiscal: (estadoAgente?.s1?.serial || empresaActiva?.serialMaquinaFiscal || '').trim().toUpperCase() || null,
        activa: true
      };

      const esUpdate = Boolean(estacionLocal?.estacionId);
      const res = await fetch(
        esUpdate ? `${API_URL}/EstacionesCaja/${estacionLocal.estacionId}` : `${API_URL}/EstacionesCaja`,
        {
          method: esUpdate ? 'PUT' : 'POST',
          headers: authHeaders(),
          body: JSON.stringify(dto)
        }
      );
      if (!res.ok) {
        throw new Error(await res.text() || `HTTP ${res.status}`);
      }
      const guardada = await res.json();

      const nuevaLocal = guardarEstacionLocal(empresaId, {
        modoPc: 'CAJA_FISCAL',
        estacionId: guardada.id,
        codigoEstacion: guardada.codigoEstacion,
        nombreCaja: guardada.nombre,
        urlAgente: guardada.urlAgenteFiscal,
        apiKey: guardada.apiKeyAgente || '',
        puertoCom: guardada.puertoComDetectado || puertoCom,
        serialMaquina: guardada.serialMaquinaFiscal || ''
      });
      setEstacionLocal(nuevaLocal);
      setMensaje({ texto: `✅ Esta PC quedó vinculada como "${guardada.nombre}" (${nuevaLocal.puertoCom || 'COM3'}).`, tipo: 'ok' });
      await cargarEstaciones();
      onEstacionActualizada?.(nuevaLocal);
    } catch (e) {
      setMensaje({ texto: `❌ Error guardando estación: ${e?.message || ''}`, tipo: 'err' });
    } finally {
      setGuardandoEstacion(false);
    }
  };

  const cambiarAModoOficina = () => {
    const oficina = desvincularEstacionLocal(empresaId);
    setEstacionLocal(oficina);
    setMensaje({ texto: '💻 Esta PC cambió a Modo Oficina. No intentará conectarse a impresoras locales.', tipo: 'info' });
    onEstacionActualizada?.(oficina);
  };

  const vincularEstacionExistente = (est) => {
    const next = guardarEstacionLocal(empresaId, {
      modoPc: 'CAJA_FISCAL',
      estacionId: est.id,
      codigoEstacion: est.codigoEstacion,
      nombreCaja: est.nombre,
      urlAgente: est.urlAgenteFiscal,
      apiKey: est.apiKeyAgente || '',
      puertoCom: est.puertoComDetectado || 'COM3',
      serialMaquina: est.serialMaquinaFiscal || ''
    });
    setEstacionLocal(next);
    setNombreCaja(est.nombre);
    setUrlAgente(est.urlAgenteFiscal);
    setApiKey(est.apiKeyAgente || '');
    setPuertoCom(est.puertoComDetectado || 'COM3');
    setMensaje({ texto: `✅ Esta PC quedó vinculada a la estación "${est.nombre}".`, tipo: 'ok' });
    onEstacionActualizada?.(next);
  };

  const eliminarEstacion = async (id) => {
    if (!window.confirm('¿Eliminar este registro de estación de la empresa?')) return;
    try {
      const res = await fetch(`${API_URL}/EstacionesCaja/${id}`, { method: 'DELETE', headers: authHeaders() });
      if (res.ok) {
        if (Number(estacionLocal?.estacionId) === Number(id)) {
          cambiarAModoOficina();
        }
        await cargarEstaciones();
      }
    } catch { /* ignore */ }
  };

  return (
    <div style={{ position: 'fixed', inset: 0, background: 'rgba(0,0,0,0.75)', display: 'flex', alignItems: 'center', justifyContent: 'center', zIndex: 250, padding: '12px' }}>
      <div style={{ background: C.panel, border: '1px solid ' + C.border, borderRadius: '12px', padding: '18px 20px', width: '780px', maxWidth: '96vw', maxHeight: '92vh', overflowY: 'auto', color: C.text }}>
        <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', marginBottom: '12px', gap: '10px', flexWrap: 'wrap' }}>
          <div>
            <h3 style={{ margin: 0, color: C.azul, fontSize: '1.08rem' }}>
              🖥️ Asistente de Configuración de Estación de Caja POS
            </h3>
            <small style={{ color: C.mute }}>
              {empresaActiva?.razonSocial || empresaActiva?.nombre} · RIF Empresa: <b>{empresaActiva?.rif || empresaActiva?.RIF || '—'}</b>
            </small>
          </div>
          <span style={{
            padding: '4px 10px',
            borderRadius: '999px',
            fontSize: '0.76rem',
            fontWeight: 'bold',
            background: estacionLocal?.modoPc === 'CAJA_FISCAL' ? 'rgba(16,185,129,0.2)' : 'rgba(96,165,250,0.18)',
            color: estacionLocal?.modoPc === 'CAJA_FISCAL' ? C.verde : C.azul,
            border: '1px solid ' + (estacionLocal?.modoPc === 'CAJA_FISCAL' ? C.verde : C.azul)
          }}>
            {estacionLocal?.modoPc === 'CAJA_FISCAL'
              ? `🟢 Caja Fiscal Vinculada: ${estacionLocal.nombreCaja || 'POS'} (${estacionLocal.puertoCom || 'COM'})`
              : '💻 Modo Oficina (Sin impresora local)'}
          </span>
        </div>

        {mensaje.texto && (
          <div style={{
            marginBottom: '12px',
            padding: '9px 12px',
            borderRadius: '8px',
            fontSize: '0.82rem',
            background: mensaje.tipo === 'err' ? '#450a0a' : (mensaje.tipo === 'ok' ? '#052e16' : '#0f172a'),
            border: '1px solid ' + (mensaje.tipo === 'err' ? C.rojo : (mensaje.tipo === 'ok' ? C.verde : C.azul)),
            color: mensaje.tipo === 'err' ? '#fecaca' : (mensaje.tipo === 'ok' ? '#a7f3d0' : '#bfdbfe')
          }}>
            {mensaje.texto}
          </div>
        )}

        {/* Paso 1 */}
        <div style={{ background: C.panel2, border: '1px solid ' + C.border, borderRadius: '8px', padding: '12px', marginBottom: '10px' }}>
          <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', gap: '10px', flexWrap: 'wrap' }}>
            <div>
              <strong style={{ color: C.azul, fontSize: '0.9rem' }}>Paso 1 · Descargar e Instalar Agente Fiscal en esta PC</strong>
              <div style={{ fontSize: '0.77rem', color: C.mute, marginTop: '3px' }}>
                1. Descargar <code>.zip</code> preconfigurado → 2. Descomprimir → 3. Clic derecho en <b>Instalar-Caja.bat</b> → <i>Ejecutar como administrador</i>.
              </div>
            </div>
            <button
              type="button"
              disabled={descargandoZip}
              onClick={descargarInstaladorZip}
              style={{ background: '#2563eb', color: '#fff', border: 'none', borderRadius: '7px', padding: '8px 14px', cursor: 'pointer', fontWeight: 'bold', fontSize: '0.82rem' }}
            >
              {descargandoZip ? '⏳ Generando ZIP…' : '⬇️ Descargar Instalador de Caja (.zip)'}
            </button>
          </div>
        </div>

        {/* Paso 2 */}
        <div style={{ background: C.panel2, border: '1px solid ' + C.border, borderRadius: '8px', padding: '12px', marginBottom: '10px' }}>
          <strong style={{ color: C.azul, fontSize: '0.9rem', display: 'block', marginBottom: '8px' }}>
            Paso 2 · Conexión y Autodetección de Impresora FISCAT HKA80
          </strong>
          <div style={{ display: 'grid', gridTemplateColumns: 'repeat(auto-fit, minmax(170px, 1fr))', gap: '8px', marginBottom: '8px' }}>
            <div>
              <label style={{ fontSize: '0.72rem', color: C.mute }}>Nombre de esta Caja:</label>
              <input
                value={nombreCaja}
                onChange={(e) => setNombreCaja(e.target.value)}
                placeholder="Caja Principal 1"
                style={{ width: '100%', padding: '7px', borderRadius: '6px', background: '#1e293b', border: '1px solid ' + C.border, color: C.text, fontSize: '0.82rem', boxSizing: 'border-box' }}
              />
            </div>
            <div>
              <label style={{ fontSize: '0.72rem', color: C.mute }}>URL Agente (local o IP red):</label>
              <input
                value={urlAgente}
                onChange={(e) => setUrlAgente(e.target.value)}
                placeholder="http://localhost:5180"
                style={{ width: '100%', padding: '7px', borderRadius: '6px', background: '#1e293b', border: '1px solid ' + C.border, color: C.text, fontSize: '0.82rem', boxSizing: 'border-box' }}
              />
            </div>
            <div>
              <label style={{ fontSize: '0.72rem', color: C.mute }}>X-Fiscal-Key (opcional):</label>
              <input
                type="password"
                value={apiKey}
                onChange={(e) => setApiKey(e.target.value)}
                placeholder="Opcional"
                style={{ width: '100%', padding: '7px', borderRadius: '6px', background: '#1e293b', border: '1px solid ' + C.border, color: C.text, fontSize: '0.82rem', boxSizing: 'border-box' }}
              />
            </div>
          </div>

          <div style={{ display: 'flex', gap: '8px', flexWrap: 'wrap', alignItems: 'center' }}>
            <button
              type="button"
              disabled={buscandoCom}
              onClick={autodetectarHka80}
              style={{ background: C.teal, color: '#0b1220', border: 'none', borderRadius: '7px', padding: '7px 12px', cursor: 'pointer', fontWeight: 'bold', fontSize: '0.8rem' }}
            >
              {buscandoCom ? '⏳ Buscando COM…' : '🔍 Autodetectar Impresora HKA80'}
            </button>
            <button
              type="button"
              disabled={verificandoEstado}
              onClick={verificarEstadoYCom}
              style={{ background: '#334155', color: C.text, border: 'none', borderRadius: '7px', padding: '7px 12px', cursor: 'pointer', fontWeight: 'bold', fontSize: '0.8rem' }}
            >
              {verificandoEstado ? '⏳ Verificando…' : '🔌 Verificar Estado'}
            </button>

            <div style={{ display: 'flex', gap: '4px', alignItems: 'center', marginLeft: 'auto' }}>
              <span style={{ fontSize: '0.76rem', color: C.mute }}>Puerto manual:</span>
              {puertosDisponibles.length > 0 ? (
                <select
                  value={puertoCom}
                  onChange={(e) => setPuertoCom(e.target.value)}
                  style={{ padding: '6px', borderRadius: '6px', background: '#1e293b', border: '1px solid ' + C.border, color: C.text, fontSize: '0.8rem' }}
                >
                  {!puertosDisponibles.includes(puertoCom) && puertoCom && (
                    <option value={puertoCom}>{puertoCom}</option>
                  )}
                  {puertosDisponibles.map((p) => <option key={p} value={p}>{p}</option>)}
                </select>
              ) : (
                <input
                  value={puertoCom}
                  onChange={(e) => setPuertoCom(e.target.value.toUpperCase())}
                  placeholder="COM3"
                  style={{ width: '78px', padding: '6px', borderRadius: '6px', background: '#1e293b', border: '1px solid ' + C.border, color: C.text, fontSize: '0.8rem' }}
                />
              )}
              <button
                type="button"
                onClick={aplicarPuertoManual}
                style={{ background: '#475569', color: C.text, border: 'none', borderRadius: '6px', padding: '6px 10px', cursor: 'pointer', fontSize: '0.76rem' }}
              >
                Aplicar COM
              </button>
            </div>
          </div>
        </div>

        {/* Paso 3 */}
        <div style={{ background: C.panel2, border: '1px solid ' + C.border, borderRadius: '8px', padding: '12px', marginBottom: '10px' }}>
          <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', flexWrap: 'wrap', gap: '8px', marginBottom: '8px' }}>
            <strong style={{ color: C.azul, fontSize: '0.9rem' }}>Paso 3 · Verificación Fiscal y Prueba de Impresión</strong>
            <div style={{ display: 'flex', gap: '6px', flexWrap: 'wrap' }}>
              <button
                type="button"
                disabled={imprimiendoPrueba}
                onClick={imprimirTicketPrueba}
                style={{ background: C.verde, color: '#0b1220', border: 'none', borderRadius: '7px', padding: '7px 12px', cursor: 'pointer', fontWeight: 'bold', fontSize: '0.8rem' }}
              >
                {imprimiendoPrueba ? '⏳ Imprimiendo…' : '🧾 Imprimir Ticket de Prueba (No Fiscal)'}
              </button>
              {estadoAgente?.enq?.documentoAbierto && (
                <button
                  type="button"
                  onClick={destrabarDocumento}
                  style={{ background: C.ambar, color: '#0b1220', border: 'none', borderRadius: '7px', padding: '7px 12px', cursor: 'pointer', fontWeight: 'bold', fontSize: '0.8rem' }}
                >
                  🔓 Destrabar Documento Abierto (7)
                </button>
              )}
            </div>
          </div>

          {estadoAgente ? (
            <div style={{ display: 'grid', gridTemplateColumns: 'repeat(auto-fit, minmax(150px, 1fr))', gap: '8px', fontSize: '0.79rem', background: '#1e293b', padding: '9px', borderRadius: '6px' }}>
              <div>
                <span style={{ color: C.mute }}>RIF Máquina vs Empresa:</span><br />
                <b style={{ color: rifCoincide ? C.verde : C.rojo }}>
                  {estadoAgente.s1?.rif || '—'} {rifCoincide ? '✅ Coincide' : '⚠️ Distinto'}
                </b>
              </div>
              <div>
                <span style={{ color: C.mute }}>Serial / COM:</span><br />
                <b>{estadoAgente.s1?.serial || '—'} · {estadoAgente.puertoCom || puertoCom}</b>
              </div>
              <div>
                <span style={{ color: C.mute }}>Papel / Tapa:</span><br />
                <b style={{ color: (estadoAgente.enq?.sinPapel || estadoAgente.enq?.tapaAbierta) ? C.rojo : C.verde }}>
                  {estadoAgente.enq?.sinPapel ? 'SIN PAPEL' : 'Papel OK'} · {estadoAgente.enq?.tapaAbierta ? 'TAPA ABIERTA' : 'Tapa OK'}
                </b>
              </div>
              <div>
                <span style={{ color: C.mute }}>Últ. Factura / Z:</span><br />
                <b>#{estadoAgente.s1?.ultimaFactura || '—'} · Z#{estadoAgente.s1?.ultimoZ ?? '—'}</b>
              </div>
            </div>
          ) : (
            <div style={{ fontSize: '0.78rem', color: C.mute }}>
              Pulse <b>Autodetectar Impresora HKA80</b> o <b>Verificar Estado</b> para comprobar el RIF, papel, tapa y número de serial.
            </div>
          )}
        </div>

        {/* Paso 4 */}
        <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', flexWrap: 'wrap', gap: '8px', marginBottom: '12px' }}>
          <div style={{ display: 'flex', gap: '8px', flexWrap: 'wrap' }}>
            <button
              type="button"
              disabled={guardandoEstacion}
              onClick={activarComoCajaFiscal}
              style={{ background: '#16a34a', color: '#fff', border: 'none', borderRadius: '7px', padding: '9px 14px', cursor: 'pointer', fontWeight: 'bold', fontSize: '0.84rem' }}
            >
              {guardandoEstacion ? '⏳ Activando…' : '✅ Activar esta PC como Caja Fiscal'}
            </button>
            <button
              type="button"
              onClick={cambiarAModoOficina}
              style={{ background: '#334155', color: C.text, border: '1px solid #475569', borderRadius: '7px', padding: '9px 14px', cursor: 'pointer', fontWeight: 'bold', fontSize: '0.82rem' }}
            >
              🔄 Cambiar esta PC a Modo Oficina (Desvincular)
            </button>
          </div>
          <button
            type="button"
            onClick={onCerrar}
            style={{ background: '#475569', color: '#fff', border: 'none', borderRadius: '7px', padding: '9px 14px', cursor: 'pointer', fontWeight: 'bold', fontSize: '0.82rem' }}
          >
            Cerrar
          </button>
        </div>

        {/* Lista de estaciones de la empresa */}
        <div style={{ borderTop: '1px solid ' + C.border, paddingTop: '10px' }}>
          <strong style={{ fontSize: '0.82rem', color: C.mute, display: 'block', marginBottom: '6px' }}>
            Estaciones registradas en la empresa ({estacionesEmpresa.length})
          </strong>
          {cargandoEstaciones ? (
            <div style={{ fontSize: '0.78rem', color: C.mute }}>Cargando estaciones…</div>
          ) : estacionesEmpresa.length === 0 ? (
            <div style={{ fontSize: '0.78rem', color: C.mute }}>Aún no hay estaciones registradas en el servidor.</div>
          ) : (
            <div style={{ display: 'flex', flexDirection: 'column', gap: '5px' }}>
              {estacionesEmpresa.map((est) => {
                const esEstaPc = Number(estacionLocal?.estacionId) === Number(est.id) && estacionLocal?.modoPc === 'CAJA_FISCAL';
                return (
                  <div key={est.id} style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', gap: '8px', background: C.panel2, border: '1px solid ' + (esEstaPc ? C.verde : C.border), borderRadius: '6px', padding: '7px 10px', fontSize: '0.78rem', flexWrap: 'wrap' }}>
                    <div>
                      <b>{est.nombre}</b> <span style={{ color: C.mute }}>({est.codigoEstacion})</span> · {est.urlAgenteFiscal} · COM: <b>{est.puertoComDetectado || '—'}</b> · Serial: <b>{est.serialMaquinaFiscal || '—'}</b>
                    </div>
                    <div style={{ display: 'flex', gap: '6px' }}>
                      {!esEstaPc && (
                        <button type="button" onClick={() => vincularEstacionExistente(est)} style={{ background: C.azul, color: '#0b1220', border: 'none', borderRadius: '5px', padding: '4px 8px', cursor: 'pointer', fontWeight: 'bold', fontSize: '0.72rem' }}>
                          Vincular aquí
                        </button>
                      )}
                      <button type="button" onClick={() => eliminarEstacion(est.id)} style={{ background: '#7f1d1d', color: '#fecaca', border: 'none', borderRadius: '5px', padding: '4px 8px', cursor: 'pointer', fontSize: '0.72rem' }}>
                        Eliminar
                      </button>
                    </div>
                  </div>
                );
              })}
            </div>
          )}
        </div>
      </div>
    </div>
  );
}
