import { useState, useEffect } from 'react';
import { num, round4, fmt2, fmtBs, calcularPvpLinea, baseDesdePvpUsd } from '../../Utils/posCore';

export default function ModalAutorizacionPrecio({
  abierto,
  modo, // 'FACTURA_NIVEL' | 'LINEA_PRECIO'
  targetNivelFactura = 2,
  linea = null,
  carritoCount = 0,
  tasaEfectiva = 0,
  esSupervisor = false,
  empresaId,
  API_URL,
  headers,
  onCerrar,
  onConfirmar
}) {
  const [opcionLinea, setOpcionLinea] = useState('P1'); // 'P1' | 'P2' | 'P3' | 'MANUAL'
  const [pvpManualUsd, setPvpManualUsd] = useState('');
  const [username, setUsername] = useState('');
  const [clave, setClave] = useState('');
  const [validando, setValidando] = useState(false);
  const [error, setError] = useState('');

  useEffect(() => {
    if (!abierto) return;
    setError('');
    setUsername('');
    setClave('');
    if (modo === 'LINEA_PRECIO' && linea) {
      const niv = linea.nivelPrecio;
      setOpcionLinea(niv === 'MANUAL' ? 'MANUAL' : `P${niv || 1}`);
      const pvpAct = calcularPvpLinea(linea.precioMonedaBase, linea.porcentajeIva, tasaEfectiva);
      setPvpManualUsd(String(pvpAct.pvpUsd.toFixed(2)));
    }
  }, [abierto, modo, linea, tasaEfectiva]);

  if (!abierto) return null;

  const pctIva = num(linea?.porcentajeIva ?? 0);
  const p1 = num(linea?.precio1 ?? 0);
  const p2 = num(linea?.precio2 ?? 0);
  const p3 = num(linea?.precio3 ?? 0);

  const requiereAutorizacion = modo === 'FACTURA_NIVEL'
    ? !esSupervisor && Number(targetNivelFactura) > 1
    : !esSupervisor && opcionLinea !== 'P1';

  const baseResultante = (() => {
    if (modo !== 'LINEA_PRECIO') return 0;
    if (opcionLinea === 'P1') return p1 > 0 ? p1 : num(linea?.precioMonedaBase);
    if (opcionLinea === 'P2') return p2 > 0 ? p2 : p1;
    if (opcionLinea === 'P3') return p3 > 0 ? p3 : p1;
    return baseDesdePvpUsd(pvpManualUsd, pctIva);
  })();

  const previewLinea = modo === 'LINEA_PRECIO'
    ? calcularPvpLinea(baseResultante, pctIva, tasaEfectiva)
    : null;

  const confirmar = async (e) => {
    e.preventDefault();
    setError('');

    if (modo === 'LINEA_PRECIO' && opcionLinea === 'MANUAL' && !(num(pvpManualUsd) > 0)) {
      setError('Ingrese un PVP c/IVA válido mayor a 0,00.');
      return;
    }

    let supInfo = null;
    if (requiereAutorizacion) {
      if (!username.trim() || !clave) {
        setError('Ingrese usuario y clave del supervisor.');
        return;
      }
      setValidando(true);
      try {
        const motivo = modo === 'FACTURA_NIVEL'
          ? `Cambio factura completa a Nivel P${targetNivelFactura}`
          : `Cambio línea ${linea?.codigoProd || ''} a ${opcionLinea}`;
        const res = await fetch(`${API_URL}/Ventas/validar-supervisor`, {
          method: 'POST',
          headers: headers(),
          body: JSON.stringify({
            empresaId,
            username: username.trim(),
            clave,
            motivo
          })
        });
        const data = await res.json().catch(() => ({}));
        if (!res.ok || !data?.autorizado) {
          setError(data?.message || `Autorización denegada (HTTP ${res.status}).`);
          return;
        }
        supInfo = data;
      } catch {
        setError('Error de conexión al validar credenciales de supervisor.');
        return;
      } finally {
        setValidando(false);
      }
    }

    if (modo === 'FACTURA_NIVEL') {
      onConfirmar({
        nivel: Number(targetNivelFactura),
        supervisorUsername: supInfo?.supervisorUsername || (esSupervisor ? 'Supervisor' : null),
        supervisorNombre: supInfo?.supervisorNombre || null,
        autorizacionToken: supInfo?.autorizacionToken || null
      });
    } else {
      const nuevoNivel = opcionLinea === 'MANUAL' ? 'MANUAL' : Number(opcionLinea.replace('P', ''));
      onConfirmar({
        nivel: nuevoNivel,
        precioBaseUsd: round4(baseResultante),
        supervisorUsername: supInfo?.supervisorUsername || (esSupervisor && nuevoNivel !== 1 ? 'Supervisor' : null),
        autorizacionToken: supInfo?.autorizacionToken || null
      });
    }
  };

  const inputSt = {
    width: '100%', boxSizing: 'border-box', background: '#0f172a', color: '#f8fafc',
    border: '1px solid #475569', borderRadius: '6px', padding: '8px 10px', fontSize: '0.86rem'
  };

  return (
    <div style={{ position: 'fixed', inset: 0, background: 'rgba(2, 6, 23, 0.8)', display: 'flex', alignItems: 'center', justifyContent: 'center', zIndex: 260, padding: '14px' }}>
      <form onSubmit={confirmar} style={{ background: '#1e293b', border: '1px solid #f59e0b', borderRadius: '12px', width: '460px', maxWidth: '96vw', padding: '18px 20px', color: '#e2e8f0', display: 'flex', flexDirection: 'column', gap: '12px' }}>
        <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', borderBottom: '1px solid #334155', paddingBottom: '8px' }}>
          <h3 style={{ margin: 0, color: '#fbbf24', fontSize: '1rem' }}>
            {modo === 'FACTURA_NIVEL'
              ? `🔐 Cambiar Factura a Nivel ${targetNivelFactura} (P${targetNivelFactura})`
              : `🔐 Nivel / Precio — ${linea?.descripcion || ''}`}
          </h3>
          <button type="button" onClick={onCerrar} style={{ background: 'transparent', border: 'none', color: '#94a3b8', fontSize: '1.1rem', cursor: 'pointer' }}>✖</button>
        </div>

        {modo === 'FACTURA_NIVEL' ? (
          <div style={{ background: '#0f172a', border: '1px solid #334155', borderRadius: '8px', padding: '10px', fontSize: '0.82rem', lineHeight: 1.45 }}>
            Aplicará el <b>Nivel {targetNivelFactura} (P{targetNivelFactura})</b> a los <b>{carritoCount}</b> ítem(s) del carrito y a los nuevos productos agregados.
            <div style={{ color: '#94a3b8', fontSize: '0.74rem', marginTop: '4px' }}>
              Si algún producto tiene P{targetNivelFactura} en $0.00, conservará P1 como respaldo seguro.
            </div>
          </div>
        ) : (
          <div style={{ display: 'flex', flexDirection: 'column', gap: '8px' }}>
            <div style={{ display: 'grid', gridTemplateColumns: 'repeat(2, 1fr)', gap: '6px' }}>
              {[
                { id: 'P1', label: `Nivel 1 (P1)`, base: p1, dis: p1 <= 0 },
                { id: 'P2', label: `Nivel 2 (P2)`, base: p2, dis: p2 <= 0 },
                { id: 'P3', label: `Nivel 3 (P3)`, base: p3, dis: p3 <= 0 },
                { id: 'MANUAL', label: '✏️ Precio Manual (PVP)', base: null, dis: false }
              ].map((op) => {
                const pvp = op.base != null ? calcularPvpLinea(op.base, pctIva, tasaEfectiva) : null;
                return (
                  <button
                    key={op.id}
                    type="button"
                    disabled={op.dis}
                    onClick={() => setOpcionLinea(op.id)}
                    style={{
                      padding: '8px', borderRadius: '7px', cursor: op.dis ? 'not-allowed' : 'pointer', textAlign: 'left',
                      border: opcionLinea === op.id ? '2px solid #3b82f6' : '1px solid #475569',
                      background: opcionLinea === op.id ? '#1e3a8a' : '#0f172a',
                      color: op.dis ? '#64748b' : '#f8fafc', opacity: op.dis ? 0.5 : 1, fontSize: '0.78rem'
                    }}
                  >
                    <div style={{ fontWeight: 'bold' }}>{op.label}</div>
                    {pvp ? (
                      <div style={{ fontSize: '0.72rem', color: '#34d399', marginTop: '2px' }}>
                        {op.base > 0 ? `${fmtBs(pvp.pvpBs)} Bs. · $${fmt2(pvp.pvpUsd)}` : 'No configurado ($0.00)'}
                      </div>
                    ) : (
                      <div style={{ fontSize: '0.7rem', color: '#fde68a', marginTop: '2px' }}>PVP c/IVA en USD</div>
                    )}
                  </button>
                );
              })}
            </div>

            {opcionLinea === 'MANUAL' && (
              <div>
                <label style={{ display: 'block', fontSize: '0.76rem', color: '#94a3b8', marginBottom: '4px' }}>
                  Precio Unitario Final c/IVA en USD ($) *
                </label>
                <input
                  type="number"
                  step="0.01"
                  min="0.01"
                  autoFocus
                  value={pvpManualUsd}
                  onChange={(e) => setPvpManualUsd(e.target.value)}
                  style={inputSt}
                />
              </div>
            )}

            {previewLinea && (
              <div style={{ background: '#0f172a', border: '1px solid #334155', borderRadius: '7px', padding: '8px 10px', fontSize: '0.78rem', display: 'flex', justifyContent: 'space-between' }}>
                <span style={{ color: '#94a3b8' }}>Base sin IVA: <b style={{ color: '#e2e8f0' }}>${fmt2(previewLinea.baseUsd)}</b> ({pctIva > 0 ? `IVA ${pctIva}%` : 'Exento'})</span>
                <span style={{ color: '#34d399', fontWeight: 'bold' }}>{fmtBs(previewLinea.pvpBs)} Bs. / ${fmt2(previewLinea.pvpUsd)}</span>
              </div>
            )}
          </div>
        )}

        {requiereAutorizacion && (
          <div style={{ background: '#451a03', border: '1px solid #d97706', borderRadius: '8px', padding: '10px', display: 'flex', flexDirection: 'column', gap: '8px' }}>
            <div style={{ fontSize: '0.76rem', color: '#fde68a', fontWeight: 'bold' }}>
              🔒 Requiere autorización de Supervisor (AdminEmpresa / AdministradorSistema / SuperAdmin)
            </div>
            <div style={{ display: 'grid', gridTemplateColumns: '1fr 1fr', gap: '8px' }}>
              <div>
                <label style={{ display: 'block', fontSize: '0.72rem', color: '#fcd34d', marginBottom: '3px' }}>Usuario Supervisor *</label>
                <input value={username} onChange={(e) => setUsername(e.target.value)} placeholder="Usuario" style={inputSt} required />
              </div>
              <div>
                <label style={{ display: 'block', fontSize: '0.72rem', color: '#fcd34d', marginBottom: '3px' }}>Contraseña *</label>
                <input type="password" value={clave} onChange={(e) => setClave(e.target.value)} placeholder="••••••••" style={inputSt} required />
              </div>
            </div>
          </div>
        )}

        {error && (
          <div style={{ background: '#450a0a', border: '1px solid #ef4444', borderRadius: '6px', padding: '8px 10px', fontSize: '0.78rem', color: '#fecaca' }}>
            ❌ {error}
          </div>
        )}

        <div style={{ display: 'flex', justifyContent: 'flex-end', gap: '8px', marginTop: '4px' }}>
          <button type="button" onClick={onCerrar} style={{ background: '#475569', color: '#fff', border: 'none', borderRadius: '7px', padding: '8px 14px', cursor: 'pointer', fontWeight: 'bold' }}>
            Cancelar
          </button>
          <button type="submit" disabled={validando} style={{ background: '#059669', color: '#fff', border: 'none', borderRadius: '7px', padding: '8px 16px', cursor: 'pointer', fontWeight: 'bold' }}>
            {validando ? '⏳ Validando…' : (requiereAutorizacion ? 'Autorizar y Aplicar' : 'Aplicar Cambio')}
          </button>
        </div>
      </form>
    </div>
  );
}
