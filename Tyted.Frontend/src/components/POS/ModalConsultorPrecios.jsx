import { useState, useEffect, useMemo, useRef } from 'react';
import { num, fmt2, fmtBs, calcularPvpLinea } from '../../Utils/posCore';

export default function ModalConsultorPrecios({
  abierto,
  onCerrar,
  opcionesCatalogo = [],
  tasaEfectiva = 0,
  nivelPrecioFactura = 1,
  onAgregarAlCarrito
}) {
  const [busqueda, setBusqueda] = useState('');
  const [seleccionado, setSeleccionado] = useState(null);
  const inputRef = useRef(null);

  useEffect(() => {
    if (!abierto) return undefined;
    const id = setTimeout(() => {
      setBusqueda('');
      setSeleccionado(null);
      inputRef.current?.focus();
    }, 30);
    return () => clearTimeout(id);
  }, [abierto]);

  useEffect(() => {
    if (!abierto) return undefined;
    const onKey = (e) => {
      if (e.key === 'Escape') {
        e.preventDefault();
        onCerrar();
      }
    };
    window.addEventListener('keydown', onKey);
    return () => window.removeEventListener('keydown', onKey);
  }, [abierto, onCerrar]);

  const resultados = useMemo(() => {
    const q = busqueda.trim().toLowerCase();
    if (!q) return opcionesCatalogo.slice(0, 12);
    return opcionesCatalogo.filter((o) =>
      `${o.codigoBarras || ''} ${o.codigoProd || ''} ${o.descripcion || ''} ${o.unidad || ''}`.toLowerCase().includes(q)
    ).slice(0, 20);
  }, [opcionesCatalogo, busqueda]);

  const itemActivo = useMemo(() => {
    if (seleccionado) return seleccionado;
    return resultados[0] || null;
  }, [seleccionado, resultados]);

  const otrasPresentaciones = useMemo(() => {
    if (!itemActivo) return [];
    return opcionesCatalogo.filter(
      (o) => o.codigoProd === itemActivo.codigoProd && o.idProductoUnidad !== itemActivo.idProductoUnidad
    );
  }, [opcionesCatalogo, itemActivo]);

  if (!abierto) return null;

  const manejarEnterEscaneo = (e) => {
    if (e.key !== 'Enter') return;
    e.preventDefault();
    const q = busqueda.trim().toLowerCase();
    if (!q) return;

    const exacto = opcionesCatalogo.find(
      (o) => String(o.codigoBarras || '').trim().toLowerCase() === q
        || String(o.codigoProd || '').trim().toLowerCase() === q
    );
    const elegido = exacto || resultados[0] || null;
    if (elegido) {
      setSeleccionado(elegido);
      inputRef.current?.select();
    }
  };

  const p1Base = itemActivo ? (num(itemActivo.precio1) > 0 ? num(itemActivo.precio1) : num(itemActivo.precioMonedaBase)) : 0;
  const pvp1 = itemActivo ? calcularPvpLinea(p1Base, itemActivo.porcentajeIva, tasaEfectiva) : null;
  const pvp2 = itemActivo && num(itemActivo.precio2) > 0 ? calcularPvpLinea(itemActivo.precio2, itemActivo.porcentajeIva, tasaEfectiva) : null;
  const pvp3 = itemActivo && num(itemActivo.precio3) > 0 ? calcularPvpLinea(itemActivo.precio3, itemActivo.porcentajeIva, tasaEfectiva) : null;

  return (
    <div style={{ position: 'fixed', inset: 0, background: 'rgba(2, 6, 23, 0.82)', display: 'flex', alignItems: 'center', justifyContent: 'center', zIndex: 250, padding: '14px' }}>
      <div style={{ background: '#1e293b', border: '1px solid #3b82f6', borderRadius: '14px', width: '760px', maxWidth: '96vw', maxHeight: '92vh', display: 'flex', flexDirection: 'column', overflow: 'hidden', color: '#e2e8f0' }}>
        {/* Cabecera */}
        <div style={{ padding: '14px 18px', borderBottom: '1px solid #334155', display: 'flex', justifyContent: 'space-between', alignItems: 'center', background: '#0f172a' }}>
          <div>
            <h3 style={{ margin: 0, color: '#60a5fa', fontSize: '1.08rem' }}>🔎 Consultor Rápido de Precios (F4)</h3>
            <small style={{ color: '#94a3b8' }}>Modo solo lectura — aislado de la venta actual. Escanee código de barras o escriba el nombre.</small>
          </div>
          <button type="button" onClick={onCerrar} style={{ background: '#334155', color: '#fff', border: 'none', borderRadius: '6px', padding: '6px 11px', cursor: 'pointer', fontWeight: 'bold' }}>
            ✕ Esc
          </button>
        </div>

        {/* Buscador auto-enfocado */}
        <div style={{ padding: '14px 18px 8px 18px' }}>
          <input
            ref={inputRef}
            value={busqueda}
            onChange={(e) => { setBusqueda(e.target.value); setSeleccionado(null); }}
            onKeyDown={manejarEnterEscaneo}
            placeholder="📷 Escanee código de barras o escriba código / nombre y pulse Enter…"
            style={{
              width: '100%', boxSizing: 'border-box', background: '#0f172a', color: '#f8fafc',
              border: '2px solid #3b82f6', borderRadius: '8px', padding: '11px 14px', fontSize: '0.98rem', outline: 'none'
            }}
          />
        </div>

        {/* Cuerpo */}
        <div style={{ padding: '8px 18px 16px 18px', overflowY: 'auto', display: 'flex', flexDirection: 'column', gap: '12px' }}>
          {!itemActivo ? (
            <div style={{ padding: '32px', textAlign: 'center', color: '#94a3b8', background: '#0f172a', borderRadius: '10px', border: '1px solid #334155' }}>
              No se encontraron productos coincidentes.
            </div>
          ) : (
            <>
              {/* Ficha grande de mostrador */}
              <div style={{ background: '#0f172a', border: '1px solid #334155', borderRadius: '12px', padding: '16px' }}>
                <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'flex-start', gap: '10px', flexWrap: 'wrap' }}>
                  <div>
                    <div style={{ fontSize: '1.22rem', fontWeight: '900', color: '#f8fafc', lineHeight: 1.2 }}>{itemActivo.descripcion}</div>
                    <div style={{ fontSize: '0.82rem', color: '#94a3b8', marginTop: '4px' }}>
                      Código: <b style={{ color: '#e2e8f0' }}>{itemActivo.codigoProd}</b>
                      {itemActivo.categoriaNombre ? ` · ${itemActivo.categoriaNombre}` : ''}
                      {' · '}Presentación: <b style={{ color: '#93c5fd' }}>{itemActivo.unidad}{itemActivo.cantidadEquivalente > 1 ? ` (x${itemActivo.cantidadEquivalente})` : ''}</b>
                      {itemActivo.codigoBarras ? ` · Barras: ${itemActivo.codigoBarras}` : ''}
                    </div>
                  </div>
                  <div style={{ display: 'flex', gap: '6px', alignItems: 'center', flexWrap: 'wrap' }}>
                    <span style={{
                      background: pvp1.pct > 0 ? '#1e3a8a' : '#064e3b',
                      color: pvp1.pct > 0 ? '#bfdbfe' : '#a7f3d0',
                      padding: '3px 9px', borderRadius: '999px', fontSize: '0.75rem', fontWeight: 'bold'
                    }}>
                      {pvp1.pct > 0 ? `IVA ${pvp1.pct}% incl.` : 'Exento'}
                    </span>
                    <span style={{
                      background: '#1e293b', border: '1px solid #475569',
                      color: itemActivo.controlaInventario ? (itemActivo.stockActual > 0 ? '#34d399' : '#f87171') : '#c084fc',
                      padding: '3px 9px', borderRadius: '999px', fontSize: '0.75rem', fontWeight: 'bold'
                    }}>
                      {itemActivo.controlaInventario ? `Stock: ${itemActivo.stockActual}` : 'Servicio'}
                    </span>
                  </div>
                </div>

                {/* Precio Principal Nivel 1 (PVP final c/IVA) */}
                <div style={{
                  marginTop: '14px', background: '#052e16', border: '2px solid #10b981', borderRadius: '10px',
                  padding: '14px 18px', display: 'flex', justifyContent: 'space-between', alignItems: 'center', flexWrap: 'wrap', gap: '12px'
                }}>
                  <div>
                    <div style={{ fontSize: '0.78rem', fontWeight: 'bold', color: '#a7f3d0', textTransform: 'uppercase' }}>
                      Nivel 1 (P1 · Precio Final {pvp1.pct > 0 ? 'c/IVA' : 'Exento'})
                    </div>
                    <div style={{ fontSize: '0.74rem', color: '#6ee7b7', marginTop: '3px' }}>
                      Base ${fmt2(pvp1.baseUsd)} + IVA ${fmt2(pvp1.ivaUsd)} · Tasa BCV {num(tasaEfectiva).toFixed(4)} Bs./$
                    </div>
                  </div>
                  <div style={{ textAlign: 'right' }}>
                    <div style={{ fontSize: '1.9rem', fontWeight: '900', color: '#34d399', lineHeight: 1.05 }}>
                      {fmtBs(pvp1.pvpBs)} Bs.
                    </div>
                    <div style={{ fontSize: '1.1rem', fontWeight: 'bold', color: '#d1fae5', marginTop: '2px' }}>
                      $ {fmt2(pvp1.pvpUsd)} USD
                    </div>
                  </div>
                </div>

                {/* Tarjetas secundarias P2 / P3 si > 0 */}
                {(pvp2 || pvp3) && (
                  <div style={{ display: 'grid', gridTemplateColumns: pvp2 && pvp3 ? '1fr 1fr' : '1fr', gap: '10px', marginTop: '10px' }}>
                    {pvp2 && (
                      <div style={{ background: '#1e293b', border: '1px solid #475569', borderRadius: '8px', padding: '10px 12px', display: 'flex', justifyContent: 'space-between', alignItems: 'center' }}>
                        <div>
                          <div style={{ fontSize: '0.76rem', fontWeight: 'bold', color: '#93c5fd' }}>Nivel 2 (P2 · c/IVA)</div>
                          <div style={{ fontSize: '0.7rem', color: '#94a3b8' }}>Base ${fmt2(pvp2.baseUsd)}</div>
                        </div>
                        <div style={{ textAlign: 'right' }}>
                          <div style={{ fontSize: '1.08rem', fontWeight: '900', color: '#f8fafc' }}>{fmtBs(pvp2.pvpBs)} Bs.</div>
                          <div style={{ fontSize: '0.84rem', fontWeight: 'bold', color: '#60a5fa' }}>$ {fmt2(pvp2.pvpUsd)}</div>
                        </div>
                      </div>
                    )}
                    {pvp3 && (
                      <div style={{ background: '#1e293b', border: '1px solid #475569', borderRadius: '8px', padding: '10px 12px', display: 'flex', justifyContent: 'space-between', alignItems: 'center' }}>
                        <div>
                          <div style={{ fontSize: '0.76rem', fontWeight: 'bold', color: '#c084fc' }}>Nivel 3 (P3 · c/IVA)</div>
                          <div style={{ fontSize: '0.7rem', color: '#94a3b8' }}>Base ${fmt2(pvp3.baseUsd)}</div>
                        </div>
                        <div style={{ textAlign: 'right' }}>
                          <div style={{ fontSize: '1.08rem', fontWeight: '900', color: '#f8fafc' }}>{fmtBs(pvp3.pvpBs)} Bs.</div>
                          <div style={{ fontSize: '0.84rem', fontWeight: 'bold', color: '#c084fc' }}>$ {fmt2(pvp3.pvpUsd)}</div>
                        </div>
                      </div>
                    )}
                  </div>
                )}

                {/* Otras presentaciones del mismo producto */}
                {otrasPresentaciones.length > 0 && (
                  <div style={{ marginTop: '10px', paddingTop: '10px', borderTop: '1px solid #334155' }}>
                    <div style={{ fontSize: '0.75rem', fontWeight: 'bold', color: '#94a3b8', marginBottom: '6px' }}>
                      Otras presentaciones de {itemActivo.codigoProd}:
                    </div>
                    <div style={{ display: 'flex', gap: '8px', flexWrap: 'wrap' }}>
                      {otrasPresentaciones.map((op) => {
                        const b = num(op.precio1) > 0 ? num(op.precio1) : num(op.precioMonedaBase);
                        const p = calcularPvpLinea(b, op.porcentajeIva, tasaEfectiva);
                        return (
                          <button
                            key={op.key}
                            type="button"
                            onClick={() => setSeleccionado(op)}
                            style={{
                              background: '#1e293b', color: '#e2e8f0', border: '1px solid #475569',
                              borderRadius: '7px', padding: '6px 10px', cursor: 'pointer', fontSize: '0.78rem', textAlign: 'left'
                            }}
                          >
                            <b>{op.unidad} (x{op.cantidadEquivalente})</b>: {fmtBs(p.pvpBs)} Bs. · $ {fmt2(p.pvpUsd)}
                          </button>
                        );
                      })}
                    </div>
                  </div>
                )}
              </div>

              {/* Coincidencias si hay varias */}
              {resultados.length > 1 && (
                <div style={{ maxHeight: '150px', overflowY: 'auto', border: '1px solid #334155', borderRadius: '8px', background: '#0f172a' }}>
                  {resultados.slice(0, 10).map((op) => {
                    const b = num(op.precio1) > 0 ? num(op.precio1) : num(op.precioMonedaBase);
                    const p = calcularPvpLinea(b, op.porcentajeIva, tasaEfectiva);
                    const activo = op.key === itemActivo.key;
                    return (
                      <div
                        key={op.key}
                        onClick={() => setSeleccionado(op)}
                        style={{
                          padding: '7px 10px', cursor: 'pointer', display: 'flex', justifyContent: 'space-between', alignItems: 'center',
                          background: activo ? '#1e3a8a' : 'transparent', borderBottom: '1px solid #1e293b', fontSize: '0.8rem'
                        }}
                      >
                        <span><b>[{op.codigoProd}] {op.descripcion}</b> · <span style={{ color: '#94a3b8' }}>{op.unidad}</span></span>
                        <span style={{ whiteSpace: 'nowrap', fontWeight: 'bold', color: '#34d399' }}>
                          {fmtBs(p.pvpBs)} Bs. · $ {fmt2(p.pvpUsd)}
                        </span>
                      </div>
                    );
                  })}
                </div>
              )}
            </>
          )}
        </div>

        {/* Footer */}
        <div style={{ padding: '12px 18px', borderTop: '1px solid #334155', display: 'flex', justifyContent: 'space-between', alignItems: 'center', background: '#0f172a' }}>
          <button type="button" onClick={onCerrar} style={{ background: '#475569', color: '#fff', border: 'none', borderRadius: '8px', padding: '9px 14px', cursor: 'pointer', fontWeight: 'bold' }}>
            Cerrar (Esc)
          </button>
          {itemActivo && onAgregarAlCarrito && (
            <button
              type="button"
              onClick={() => { onAgregarAlCarrito(itemActivo); onCerrar(); }}
              style={{ background: '#059669', color: '#fff', border: 'none', borderRadius: '8px', padding: '9px 18px', cursor: 'pointer', fontWeight: 'bold' }}
            >
              ➕ Agregar a la venta en curso (Nivel {nivelPrecioFactura})
            </button>
          )}
        </div>
      </div>
    </div>
  );
}
