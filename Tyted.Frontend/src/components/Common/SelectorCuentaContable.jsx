import { useState, useEffect, useMemo, useRef, useCallback } from 'react';
import { normalizarMayusculas } from '../../Utils/identificacionFiscal';

const normalizarBusqueda = (s) =>
  String(s ?? '')
    .normalize('NFD')
    .replace(/[\u0300-\u036f]/g, '')
    .trim()
    .toLowerCase();

const ordenarPorCodigo = (lista) =>
  [...lista].sort((a, b) =>
    String(a.codigoCuenta || '').localeCompare(String(b.codigoCuenta || ''), undefined, { numeric: true })
  );

const sugerirSiguienteCodigo = (padreCodigo, todas) => {
  const base = String(padreCodigo || '').trim();
  if (!base) return '';
  const prefijo = `${base}.`;
  const hijos = todas.filter((c) => {
    const cod = String(c.codigoCuenta || '').trim();
    if (!cod.startsWith(prefijo)) return false;
    const resto = cod.slice(prefijo.length);
    return /^\d+$/.test(resto);
  });
  if (hijos.length === 0) return `${base}.01`;
  let maxNum = 0;
  let ancho = 2;
  for (const h of hijos) {
    const suf = String(h.codigoCuenta || '').trim().slice(prefijo.length);
    ancho = Math.max(ancho, suf.length);
    const n = Number(suf);
    if (Number.isFinite(n) && n > maxNum) maxNum = n;
  }
  return `${base}.${String(maxNum + 1).padStart(ancho, '0')}`;
};

const coincideFiltroModo = (cuenta, modoFiltro) => {
  const cod = String(cuenta.codigoCuenta || '').trim().toUpperCase();
  const nom = normalizarBusqueda(cuenta.nombreCuenta);
  if (modoFiltro === 'BANCOS_DISPONIBLE') {
    return (
      cod.startsWith('1.1')
      || cod.startsWith('11')
      || nom.includes('banco')
      || nom.includes('caja')
      || nom.includes('divisa')
      || nom.includes('zelle')
      || nom.includes('efectivo')
    );
  }
  if (modoFiltro === 'GASTOS') {
    return cod.startsWith('5') || cod.startsWith('6') || nom.includes('comision') || nom.includes('igtf') || nom.includes('diferencial');
  }
  if (modoFiltro === 'INGRESOS') {
    return cod.startsWith('4') || nom.includes('ingreso');
  }
  return true;
};

/**
 * Selector buscable, jerárquico y en vivo conectado al Plan de Cuentas contables.
 */
export default function SelectorCuentaContable({
  empresaId,
  API_URL,
  getAuthHeaders,
  value = '',
  onChange,
  cuentasIniciales = [],
  onPlanActualizado,
  modoFiltro = 'TODAS',
  cuentasOcupadasMap = null,
  bloquearOcupadas = false,
  permitirCrearSubcuenta = false,
  placeholder = '— Seleccione cuenta contable —',
  required = false,
  compacto = false
}) {
  const [cuentas, setCuentas] = useState(() => ordenarPorCodigo(cuentasIniciales || []));
  const [abierto, setAbierto] = useState(false);
  const [cargando, setCargando] = useState(false);
  const [busqueda, setBusqueda] = useState('');
  const [mostrarTodo, setMostrarTodo] = useState(modoFiltro === 'TODAS');

  // Alta rápida de subcuenta inline
  const [creando, setCreando] = useState(false);
  const [guardandoNueva, setGuardandoNueva] = useState(false);
  const [errorNueva, setErrorNueva] = useState('');
  const [nuevaCuenta, setNuevaCuenta] = useState({
    padreId: '',
    codigoCuenta: '',
    nombreCuenta: '',
    tipoCuenta: 'Activo',
    naturaleza: 'D'
  });

  const contRef = useRef(null);

  useEffect(() => {
    setCuentas(ordenarPorCodigo(cuentasIniciales || []));
  }, [cuentasIniciales, empresaId]);

  useEffect(() => {
    setMostrarTodo(modoFiltro === 'TODAS');
  }, [modoFiltro]);

  useEffect(() => {
    const onDocClick = (e) => {
      if (contRef.current && !contRef.current.contains(e.target)) {
        setAbierto(false);
      }
    };
    document.addEventListener('mousedown', onDocClick);
    return () => document.removeEventListener('mousedown', onDocClick);
  }, []);

  const recargarPlan = useCallback(async () => {
    if (!empresaId || Number(empresaId) <= 0 || !API_URL) return [];
    setCargando(true);
    try {
      const headers = typeof getAuthHeaders === 'function' ? getAuthHeaders(false) : {};
      const res = await fetch(`${API_URL}/contabilidad/cuentas?empresaId=${empresaId}`, { headers });
      if (res.ok) {
        const d = await res.json();
        const raw = Array.isArray(d) ? d : (d?.$values || []);
        const ordenadas = ordenarPorCodigo(raw);
        setCuentas(ordenadas);
        if (typeof onPlanActualizado === 'function') onPlanActualizado(ordenadas);
        return ordenadas;
      }
    } catch (err) {
      console.warn('Error actualizando Plan de Cuentas:', err);
    } finally {
      setCargando(false);
    }
    return cuentas;
  }, [empresaId, API_URL, getAuthHeaders, onPlanActualizado, cuentas]);

  const abrirDesplegable = () => {
    const proximo = !abierto;
    setAbierto(proximo);
    if (proximo) recargarPlan();
  };

  const getBancoOcupante = useCallback((cuentaId) => {
    if (!cuentasOcupadasMap) return null;
    if (cuentasOcupadasMap instanceof Map) return cuentasOcupadasMap.get(Number(cuentaId)) || null;
    return cuentasOcupadasMap[Number(cuentaId)] || cuentasOcupadasMap[String(cuentaId)] || null;
  }, [cuentasOcupadasMap]);

  const cuentaSeleccionada = useMemo(
    () => cuentas.find((c) => Number(c.id) === Number(value)) || null,
    [cuentas, value]
  );

  const cuentasFiltradas = useMemo(() => {
    const term = normalizarBusqueda(busqueda);
    const activas = cuentas.filter((c) => c.activa !== false);

    // 1. Movimientos que cumplen el modoFiltro (salvo mostrarTodo o búsqueda activa)
    const movsCoincidentes = activas.filter((c) => {
      if (!c.esMovimiento) return false;
      const pasaModo = mostrarTodo || modoFiltro === 'TODAS' || Boolean(term) || coincideFiltroModo(c, modoFiltro);
      if (!pasaModo) return false;
      if (!term) return true;
      return normalizarBusqueda(c.codigoCuenta).includes(term) || normalizarBusqueda(c.nombreCuenta).includes(term);
    });

    const codigosMovs = movsCoincidentes.map((m) => String(m.codigoCuenta || '').trim());

    // 2. Conserva encabezados padre relevantes para mostrar la jerarquía sin ruido innecesario
    return activas.filter((c) => {
      if (c.esMovimiento) return movsCoincidentes.some((m) => m.id === c.id);
      const codPadre = String(c.codigoCuenta || '').trim();
      if (!codPadre) return false;
      const tieneHijoVisible = codigosMovs.some((cm) => cm.startsWith(`${codPadre}.`) || cm.startsWith(codPadre));
      if (tieneHijoVisible) return true;
      if (!term && (mostrarTodo || modoFiltro === 'TODAS')) return true;
      return term ? (normalizarBusqueda(c.codigoCuenta).includes(term) || normalizarBusqueda(c.nombreCuenta).includes(term)) : false;
    });
  }, [cuentas, busqueda, mostrarTodo, modoFiltro]);

  const padresAgrupadores = useMemo(
    () => cuentas.filter((c) => c.activa !== false && !c.esMovimiento),
    [cuentas]
  );

  const abrirFormNuevaSubcuenta = () => {
    setErrorNueva('');
    const padreDef = padresAgrupadores.find((c) => String(c.codigoCuenta || '').startsWith('1.1.1'))
      || padresAgrupadores.find((c) => String(c.codigoCuenta || '').startsWith('1.1'))
      || padresAgrupadores[0]
      || null;
    const codSug = padreDef ? sugerirSiguienteCodigo(padreDef.codigoCuenta, cuentas) : '';
    setNuevaCuenta({
      padreId: padreDef ? String(padreDef.id) : '',
      codigoCuenta: codSug,
      nombreCuenta: '',
      tipoCuenta: padreDef?.tipoCuenta || 'Activo',
      naturaleza: padreDef?.naturaleza || 'D'
    });
    setCreando((v) => !v);
  };

  const cambiarPadreNueva = (padreIdStr) => {
    const p = padresAgrupadores.find((x) => Number(x.id) === Number(padreIdStr)) || null;
    const codSug = p ? sugerirSiguienteCodigo(p.codigoCuenta, cuentas) : '';
    setNuevaCuenta((prev) => ({
      ...prev,
      padreId: padreIdStr,
      codigoCuenta: codSug || prev.codigoCuenta,
      tipoCuenta: p?.tipoCuenta || prev.tipoCuenta,
      naturaleza: p?.naturaleza || prev.naturaleza
    }));
  };

  const crearSubcuenta = async () => {
    setErrorNueva('');
    const codigo = String(nuevaCuenta.codigoCuenta || '').trim();
    const nombre = normalizarMayusculas(nuevaCuenta.nombreCuenta);
    if (!codigo || !nombre) {
      setErrorNueva('Indique código y nombre de la cuenta.');
      return;
    }

    setGuardandoNueva(true);
    try {
      const headers = typeof getAuthHeaders === 'function' ? getAuthHeaders(true) : { 'Content-Type': 'application/json' };
      const padreIdNum = nuevaCuenta.padreId ? Number(nuevaCuenta.padreId) : null;
      const padreObj = padresAgrupadores.find((x) => x.id === padreIdNum) || null;
      const nivel = codigo.split('.').filter(Boolean).length || ((padreObj?.nivel || 3) + 1);

      const res = await fetch(`${API_URL}/contabilidad/cuentas`, {
        method: 'POST',
        headers,
        body: JSON.stringify({
          empresaId: Number(empresaId),
          codigoCuenta: codigo,
          nombreCuenta: nombre,
          tipoCuenta: padreObj?.tipoCuenta || nuevaCuenta.tipoCuenta || 'Activo',
          naturaleza: padreObj?.naturaleza || nuevaCuenta.naturaleza || 'D',
          esMovimiento: true,
          activa: true,
          padreCuentaId: padreIdNum,
          nivel
        })
      });
      const d = await res.json().catch(() => null);
      if (!res.ok) {
        setErrorNueva(d?.message || 'No se pudo crear la cuenta en el Plan.');
        return;
      }

      await recargarPlan();
      if (typeof onChange === 'function') onChange(d);
      setCreando(false);
      setAbierto(false);
    } catch {
      setErrorNueva('Error de conexión al crear la cuenta contable.');
    } finally {
      setGuardandoNueva(false);
    }
  };

  return (
    <div ref={contRef} style={{ position: 'relative', width: compacto ? '260px' : '100%', minWidth: compacto ? '210px' : 0 }}>
      {/* Input oculto nativo para mantener validación HTML5 `required` cuando aplica */}
      {required && (
        <input
          tabIndex={-1}
          autoComplete="off"
          required
          value={value ? String(value) : ''}
          onChange={() => {}}
          style={{ position: 'absolute', opacity: 0, width: '1px', height: '1px', pointerEvents: 'none', bottom: 0, left: '50%' }}
        />
      )}

      <div style={{ display: 'flex', gap: '4px', alignItems: 'center' }}>
        <button
          type="button"
          onClick={abrirDesplegable}
          style={{
            flex: 1,
            minWidth: 0,
            textAlign: 'left',
            display: 'flex',
            justifyContent: 'space-between',
            alignItems: 'center',
            gap: '6px',
            background: '#ffffff',
            color: cuentaSeleccionada ? '#0f172a' : '#64748b',
            border: '1px solid #cbd5e1',
            borderRadius: '6px',
            padding: compacto ? '4px 8px' : '8px 10px',
            fontSize: compacto ? '0.76rem' : '0.85rem',
            cursor: 'pointer'
          }}
        >
          <span style={{ overflow: 'hidden', textOverflow: 'ellipsis', whiteSpace: 'nowrap' }}>
            {cuentaSeleccionada
              ? `${cuentaSeleccionada.codigoCuenta} · ${cuentaSeleccionada.nombreCuenta}`
              : placeholder}
          </span>
          <span style={{ fontSize: '0.7rem', color: '#64748b', flexShrink: 0 }}>{abierto ? '▲' : '▼'}</span>
        </button>

        {!required && value && (
          <button
            type="button"
            title="Quitar selección"
            onClick={() => typeof onChange === 'function' && onChange(null)}
            style={{
              background: '#f1f5f9',
              color: '#475569',
              border: '1px solid #cbd5e1',
              borderRadius: '6px',
              padding: compacto ? '4px 7px' : '8px 9px',
              fontSize: '0.75rem',
              cursor: 'pointer',
              flexShrink: 0
            }}
          >
            ✕
          </button>
        )}
      </div>

      {abierto && (
        <div
          style={{
            position: 'absolute',
            left: 0,
            right: compacto ? 'auto' : 0,
            minWidth: compacto ? '340px' : '100%',
            top: '100%',
            marginTop: '4px',
            background: '#ffffff',
            border: '1px solid #94a3b8',
            borderRadius: '8px',
            boxShadow: '0 10px 25px rgba(15, 23, 42, 0.22)',
            zIndex: 1200,
            padding: '8px',
            color: '#0f172a'
          }}
        >
          <div style={{ display: 'flex', gap: '6px', alignItems: 'center', marginBottom: '6px' }}>
            <input
              type="text"
              autoFocus
              value={busqueda}
              onChange={(e) => setBusqueda(e.target.value)}
              placeholder="🔍 Buscar por código o nombre…"
              style={{
                flex: 1,
                minWidth: 0,
                padding: '6px 8px',
                fontSize: '0.8rem',
                border: '1px solid #cbd5e1',
                borderRadius: '6px',
                color: '#0f172a',
                background: '#f8fafc'
              }}
            />
            <button
              type="button"
              onClick={recargarPlan}
              disabled={cargando}
              title="Recargar Plan de Cuentas desde Contabilidad"
              style={{
                padding: '6px 8px',
                fontSize: '0.73rem',
                fontWeight: 'bold',
                background: '#e2e8f0',
                color: '#1e293b',
                border: 'none',
                borderRadius: '6px',
                cursor: 'pointer',
                whiteSpace: 'nowrap'
              }}
            >
              {cargando ? '⏳' : '🔄 Actualizar Plan'}
            </button>
          </div>

          <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', gap: '6px', marginBottom: '6px', flexWrap: 'wrap', fontSize: '0.73rem' }}>
            {modoFiltro !== 'TODAS' ? (
              <label style={{ display: 'inline-flex', alignItems: 'center', gap: '5px', cursor: 'pointer', color: '#334155', fontWeight: 600 }}>
                <input
                  type="checkbox"
                  checked={mostrarTodo}
                  onChange={(e) => setMostrarTodo(e.target.checked)}
                  style={{ width: 'auto' }}
                />
                Mostrar todo el Plan de Cuentas
              </label>
            ) : <span />}

            {permitirCrearSubcuenta && (
              <button
                type="button"
                onClick={abrirFormNuevaSubcuenta}
                style={{
                  background: '#ecfdf5',
                  color: '#047857',
                  border: '1px solid #6ee7b7',
                  borderRadius: '6px',
                  padding: '3px 8px',
                  fontSize: '0.72rem',
                  fontWeight: 'bold',
                  cursor: 'pointer'
                }}
              >
                ➕ Nueva cuenta en Plan
              </button>
            )}
          </div>

          {permitirCrearSubcuenta && creando && (
            <div style={{ background: '#f8fafc', border: '1px solid #93c5fd', borderRadius: '6px', padding: '8px', marginBottom: '8px', display: 'grid', gap: '6px', fontSize: '0.75rem' }}>
              <div style={{ fontWeight: 'bold', color: '#1d4ed8' }}>Crear subcuenta de movimiento en Contabilidad</div>
              <select
                value={nuevaCuenta.padreId}
                onChange={(e) => cambiarPadreNueva(e.target.value)}
                style={{ width: '100%', padding: '5px', fontSize: '0.75rem', border: '1px solid #cbd5e1', borderRadius: '5px' }}
              >
                <option value="">— Sin padre (código manual) —</option>
                {padresAgrupadores.map((p) => (
                  <option key={p.id} value={p.id}>{p.codigoCuenta} · {p.nombreCuenta}</option>
                ))}
              </select>
              <div style={{ display: 'grid', gridTemplateColumns: '115px 1fr', gap: '6px' }}>
                <input
                  type="text"
                  value={nuevaCuenta.codigoCuenta}
                  onChange={(e) => setNuevaCuenta((prev) => ({ ...prev, codigoCuenta: e.target.value.trim() }))}
                  placeholder="1.1.1.1.05"
                  style={{ padding: '5px', fontSize: '0.75rem', fontFamily: 'monospace', border: '1px solid #cbd5e1', borderRadius: '5px' }}
                />
                <input
                  type="text"
                  value={nuevaCuenta.nombreCuenta}
                  onChange={(e) => setNuevaCuenta((prev) => ({ ...prev, nombreCuenta: e.target.value.toUpperCase() }))}
                  onBlur={(e) => setNuevaCuenta((prev) => ({ ...prev, nombreCuenta: normalizarMayusculas(e.target.value) }))}
                  placeholder="BANCO MERCANTIL BS"
                  style={{ padding: '5px', fontSize: '0.75rem', border: '1px solid #cbd5e1', borderRadius: '5px' }}
                />
              </div>
              {errorNueva && <div style={{ color: '#b91c1c', fontWeight: 600 }}>⚠️ {errorNueva}</div>}
              <div style={{ display: 'flex', gap: '6px', justifyContent: 'flex-end' }}>
                <button type="button" onClick={() => setCreando(false)} style={{ padding: '4px 8px', background: '#e2e8f0', border: 'none', borderRadius: '5px', cursor: 'pointer', fontSize: '0.72rem' }}>Cancelar</button>
                <button type="button" onClick={crearSubcuenta} disabled={guardandoNueva} style={{ padding: '4px 10px', background: '#16a34a', color: '#fff', border: 'none', borderRadius: '5px', cursor: 'pointer', fontWeight: 'bold', fontSize: '0.72rem' }}>
                  {guardandoNueva ? 'Creando…' : 'Crear y seleccionar'}
                </button>
              </div>
            </div>
          )}

          <div style={{ maxHeight: '230px', overflowY: 'auto', border: '1px solid #e2e8f0', borderRadius: '6px' }}>
            {cuentasFiltradas.length === 0 ? (
              <div style={{ padding: '14px', textAlign: 'center', fontSize: '0.78rem', color: '#64748b' }}>
                {cargando
                  ? 'Cargando Plan de Cuentas…'
                  : 'Sin cuentas visibles con este filtro. Marque "Mostrar todo el Plan de Cuentas" o cree una subcuenta.'}
              </div>
            ) : cuentasFiltradas.map((c) => {
              const nivel = Math.max(0, String(c.codigoCuenta || '').split('.').filter(Boolean).length - 1);
              const sangria = Math.min(48, nivel * 10);
              const ocupante = getBancoOcupante(c.id);
              const deshabilitada = !c.esMovimiento || (bloquearOcupadas && Boolean(ocupante));
              const seleccionada = Number(value) === Number(c.id);

              if (!c.esMovimiento) {
                return (
                  <div
                    key={c.id}
                    style={{
                      padding: '5px 8px',
                      paddingLeft: `${8 + sangria}px`,
                      fontSize: '0.74rem',
                      fontWeight: 700,
                      color: '#64748b',
                      background: '#f8fafc',
                      borderBottom: '1px solid #f1f5f9',
                      userSelect: 'none'
                    }}
                  >
                    {c.codigoCuenta} · {c.nombreCuenta}
                  </div>
                );
              }

              return (
                <button
                  key={c.id}
                  type="button"
                  disabled={deshabilitada}
                  onClick={() => {
                    if (typeof onChange === 'function') onChange(c);
                    setAbierto(false);
                  }}
                  style={{
                    width: '100%',
                    textAlign: 'left',
                    display: 'flex',
                    justifyContent: 'space-between',
                    alignItems: 'center',
                    gap: '8px',
                    padding: '6px 8px',
                    paddingLeft: `${8 + sangria}px`,
                    fontSize: '0.78rem',
                    border: 'none',
                    borderBottom: '1px solid #f1f5f9',
                    background: seleccionada ? '#dbeafe' : (deshabilitada ? '#f8fafc' : '#ffffff'),
                    color: deshabilitada ? '#94a3b8' : '#0f172a',
                    cursor: deshabilitada ? 'not-allowed' : 'pointer'
                  }}
                >
                  <span style={{ overflow: 'hidden', textOverflow: 'ellipsis', whiteSpace: 'nowrap' }}>
                    <code style={{ fontWeight: 700 }}>{c.codigoCuenta}</code> · {c.nombreCuenta}
                  </span>
                  {ocupante && (
                    <span style={{
                      background: '#fef3c7',
                      color: '#92400e',
                      border: '1px solid #fcd34d',
                      borderRadius: '10px',
                      padding: '1px 6px',
                      fontSize: '0.67rem',
                      fontWeight: 'bold',
                      flexShrink: 0
                    }}>
                      🔗 En uso: {ocupante}
                    </span>
                  )}
                </button>
              );
            })}
          </div>
        </div>
      )}
    </div>
  );
}
