import { useState, useMemo, useEffect } from 'react';
import {
  DEFAULT_CONFIG_REPORTE_PRODUCTOS,
  normalizarConfigReporte,
  construirFilasReporteProductos,
  construirColumnasReporte,
  resumirFilasReporte,
  fmtVe,
  imprimirReporteProductos,
  descargarPdfReporteProductos,
  exportarCsvReporteProductos
} from '../../Utils/reporteProductosPrint';

const claveStorage = (empresaId) => `tyted_reporte_productos_cfg_${empresaId || 0}`;

const cargarCfgGuardada = (empresaId, puedeEditar) => {
  try {
    const raw = localStorage.getItem(claveStorage(empresaId));
    if (!raw) {
      return normalizarConfigReporte({
        ...DEFAULT_CONFIG_REPORTE_PRODUCTOS,
        incluirCostos: Boolean(puedeEditar),
        incluirMargen: Boolean(puedeEditar)
      }, puedeEditar);
    }
    return normalizarConfigReporte(JSON.parse(raw), puedeEditar);
  } catch {
    return normalizarConfigReporte(DEFAULT_CONFIG_REPORTE_PRODUCTOS, puedeEditar);
  }
};

export default function ModalReporteProductos({
  abierto,
  onCerrar,
  empresaId,
  empresaActiva,
  tasaBcv = 0,
  puedeEditar = false,
  productosTodos = [],
  productosFiltrados = [],
  categorias = [],
  codigosSeleccionados = []
}) {
  const [config, setConfig] = useState(() => cargarCfgGuardada(empresaId, puedeEditar));
  const [tasaTemp, setTasaTemp] = useState(() => (Number(tasaBcv) > 0 ? String(Number(tasaBcv).toFixed(4)) : '1.0000'));
  const [msgEstado, setMsgEstado] = useState('');

  useEffect(() => {
    setConfig(cargarCfgGuardada(empresaId, puedeEditar));
  }, [empresaId, puedeEditar]);

  useEffect(() => {
    try {
      const limpia = normalizarConfigReporte(config, puedeEditar);
      localStorage.setItem(claveStorage(empresaId), JSON.stringify(limpia));
    } catch { /* noop */ }
  }, [empresaId, config, puedeEditar]);

  useEffect(() => {
    if (!abierto) return;
    const id = setTimeout(() => {
      setTasaTemp(Number(tasaBcv) > 0 ? String(Number(tasaBcv).toFixed(4)) : '1.0000');
      setMsgEstado('');
    }, 0);
    return () => clearTimeout(id);
  }, [abierto, tasaBcv]);

  const setCodigosMarcados = useMemo(
    () => new Set(codigosSeleccionados || []),
    [codigosSeleccionados]
  );

  const productosBaseAlcance = useMemo(() => {
    if (config.alcance === 'TODOS') return productosTodos;
    if (config.alcance === 'SELECCIONADOS') {
      return productosTodos.filter((p) => setCodigosMarcados.has(p.codigoProd));
    }
    return productosFiltrados;
  }, [config.alcance, productosTodos, productosFiltrados, setCodigosMarcados]);

  const tasaEfectiva = Math.max(0, Number(tasaTemp) || 0);

  const configEfectiva = useMemo(
    () => normalizarConfigReporte({ ...config, tasaCambio: tasaEfectiva }, puedeEditar),
    [config, tasaEfectiva, puedeEditar]
  );

  const filas = useMemo(
    () => construirFilasReporteProductos(productosBaseAlcance, configEfectiva),
    [productosBaseAlcance, configEfectiva]
  );

  const columnas = useMemo(
    () => construirColumnasReporte(configEfectiva),
    [configEfectiva]
  );

  const resumen = useMemo(
    () => resumirFilasReporte(filas, configEfectiva),
    [filas, configEfectiva]
  );

  if (!abierto) return null;

  const aplicarPresetGerencial = () => {
    if (!puedeEditar) return;
    setConfig((prev) => normalizarConfigReporte({
      ...prev,
      incluirCodigoBarras: true,
      incluirCostos: true,
      incluirMargen: true,
      incluirP1: true,
      incluirP2: true,
      incluirP3: true,
      incluirBs: true,
      modoBs: 'SOLO_P1',
      orientacion: 'LANDSCAPE'
    }, puedeEditar));
  };

  const aplicarPresetListaPrecios = () => {
    setConfig((prev) => {
      const variasListas = Boolean(prev.incluirP1 && (prev.incluirP2 || prev.incluirP3));
      return normalizarConfigReporte({
        ...prev,
        incluirCostos: false,
        incluirMargen: false,
        mostrarConIva: true,
        incluirP1: true,
        incluirBs: true,
        orientacion: variasListas ? 'LANDSCAPE' : 'PORTRAIT'
      }, puedeEditar);
    });
  };

  const manejarSalida = (fn, mensajeOk) => {
    try {
      setMsgEstado('');
      const total = fn();
      setMsgEstado(`✅ ${mensajeOk(total)}`);
    } catch (e) {
      setMsgEstado(`❌ ${e?.message || 'Error al generar el reporte.'}`);
    }
  };

  const formatearCeldaPreview = (fila, key) => {
    if (key === 'porcentajeIva') return `${Number(fila.porcentajeIva || 0)}%`;
    if (key === 'stockActual') return fmtVe(fila.stockActual, Number.isInteger(fila.stockActual) ? 0 : 2);
    if (key === 'costoBaseUsd') return fila.costoBaseUsd != null ? `$ ${fmtVe(fila.costoBaseUsd, 4)}` : '—';
    if (key === 'p1Usd' || key === 'p2Usd' || key === 'p3Usd') return `$ ${fmtVe(fila[key], 2)}`;
    if (key === 'p1Bs' || key === 'p2Bs' || key === 'p3Bs') return fmtVe(fila[key], 2);
    if (key === 'margenP1Pct') return fila.margenP1Pct != null ? `${fmtVe(fila.margenP1Pct, 2)}%` : '—';
    return String(fila[key] ?? '—');
  };

  const panelCard = { background: '#0f172a', border: '1px solid #334155', borderRadius: '9px', padding: '12px', marginBottom: '10px' };
  const inputSt = { background: '#1e293b', color: '#f8fafc', border: '1px solid #475569', borderRadius: '6px', padding: '6px 9px', fontSize: '0.8rem', width: '100%', boxSizing: 'border-box' };
  const lblSt = { display: 'block', fontSize: '0.72rem', fontWeight: 'bold', color: '#94a3b8', marginBottom: '4px' };

  const previewFilas = filas.slice(0, 60);

  return (
    <div style={{ position: 'fixed', inset: 0, background: 'rgba(0,0,0,0.8)', display: 'flex', justifyContent: 'center', alignItems: 'center', zIndex: 1150, padding: '14px' }}>
      <div style={{ background: '#1e293b', border: '1px solid #334155', borderRadius: '12px', width: '100%', maxWidth: '1240px', maxHeight: '94vh', display: 'flex', flexDirection: 'column', color: '#e2e8f0', overflow: 'hidden' }}>
        {/* Header */}
        <div style={{ padding: '14px 20px', borderBottom: '1px solid #334155', display: 'flex', justifyContent: 'space-between', alignItems: 'center', flexWrap: 'wrap', gap: '10px' }}>
          <div>
            <h3 style={{ margin: 0, color: '#38bdf8' }}>
              📑 {puedeEditar ? 'Reporte de Catálogo: Códigos, Costos, Precios y Márgenes' : 'Lista de Precios del Catálogo'}
            </h3>
            <small style={{ color: '#94a3b8' }}>
              Configure alcance, columnas, modalidad c/IVA o Base y exporte a impresión directa, PDF o CSV.
            </small>
          </div>
          <div style={{ display: 'flex', gap: '8px', alignItems: 'center', flexWrap: 'wrap' }}>
            {puedeEditar && (
              <button type="button" onClick={aplicarPresetGerencial} style={{ background: '#7c3aed', color: '#fff', border: 'none', borderRadius: '7px', padding: '7px 11px', cursor: 'pointer', fontSize: '0.78rem', fontWeight: 'bold' }}>
                📊 Gerencial (Costos + Precios + Margen)
              </button>
            )}
            <button type="button" onClick={aplicarPresetListaPrecios} style={{ background: '#0284c7', color: '#fff', border: 'none', borderRadius: '7px', padding: '7px 11px', cursor: 'pointer', fontSize: '0.78rem', fontWeight: 'bold' }}>
              📋 Lista de Precios (Sin Costos)
            </button>
            <button type="button" onClick={onCerrar} style={{ background: '#334155', color: '#fff', border: 'none', borderRadius: '6px', padding: '6px 11px', cursor: 'pointer', fontWeight: 'bold' }}>✕</button>
          </div>
        </div>

        {/* Body */}
        <div style={{ display: 'grid', gridTemplateColumns: 'minmax(320px, 0.95fr) minmax(480px, 1.5fr)', gap: '14px', padding: '14px 20px', overflowY: 'auto', flex: 1 }}>
          {/* PANEL IZQUIERDO: Configuración */}
          <div>
            <div style={panelCard}>
              <div style={{ fontWeight: 'bold', color: '#93c5fd', fontSize: '0.82rem', marginBottom: '8px' }}>1. Alcance y Filtros</div>
              <div style={{ display: 'flex', flexDirection: 'column', gap: '5px', fontSize: '0.8rem', marginBottom: '8px' }}>
                <label style={{ display: 'flex', alignItems: 'center', gap: '6px', cursor: 'pointer' }}>
                  <input type="radio" name="alcanceRep" checked={config.alcance === 'FILTRADOS'} onChange={() => setConfig({ ...config, alcance: 'FILTRADOS' })} />
                  Catálogo filtrado actual ({productosFiltrados.length})
                </label>
                <label style={{ display: 'flex', alignItems: 'center', gap: '6px', cursor: 'pointer' }}>
                  <input type="radio" name="alcanceRep" checked={config.alcance === 'TODOS'} onChange={() => setConfig({ ...config, alcance: 'TODOS' })} />
                  Todo el catálogo ({productosTodos.length})
                </label>
                <label style={{ display: 'flex', alignItems: 'center', gap: '6px', cursor: codigosSeleccionados.length > 0 ? 'pointer' : 'not-allowed', opacity: codigosSeleccionados.length > 0 ? 1 : 0.5 }}>
                  <input
                    type="radio"
                    name="alcanceRep"
                    disabled={codigosSeleccionados.length === 0}
                    checked={config.alcance === 'SELECCIONADOS'}
                    onChange={() => setConfig({ ...config, alcance: 'SELECCIONADOS' })}
                  />
                  Solo marcados con checkbox ({codigosSeleccionados.length})
                </label>
              </div>

              <div style={{ display: 'grid', gridTemplateColumns: '1fr 1fr', gap: '8px', marginBottom: '8px' }}>
                <div>
                  <label style={lblSt}>Categoría</label>
                  <select value={config.categoriaFiltroId} onChange={(e) => setConfig({ ...config, categoriaFiltroId: e.target.value })} style={inputSt}>
                    <option value="">Todas</option>
                    {categorias.map((c) => (
                      <option key={c.idCategoria} value={c.idCategoria}>{c.nombre || c.nombreCategoria}</option>
                    ))}
                  </select>
                </div>
                <div>
                  <label style={lblSt}>Presentaciones</label>
                  <select value={config.alcancePresentaciones} onChange={(e) => setConfig({ ...config, alcancePresentaciones: e.target.value })} style={inputSt}>
                    <option value="PRINCIPAL">Solo Principal</option>
                    <option value="TODAS">Todas las presentaciones</option>
                  </select>
                </div>
              </div>

              <label style={{ display: 'flex', alignItems: 'center', gap: '6px', fontSize: '0.78rem', cursor: 'pointer' }}>
                <input type="checkbox" checked={config.soloConStock} onChange={(e) => setConfig({ ...config, soloConStock: e.target.checked })} />
                Solo productos con stock &gt; 0
              </label>
            </div>

            <div style={panelCard}>
              <div style={{ fontWeight: 'bold', color: '#93c5fd', fontSize: '0.82rem', marginBottom: '8px' }}>2. Precios, Tasa BCV y Columnas</div>
              <div style={{ display: 'grid', gridTemplateColumns: '1.3fr 0.9fr', gap: '8px', marginBottom: '8px' }}>
                <div>
                  <label style={lblSt}>Modalidad de Precios</label>
                  <select value={config.mostrarConIva ? 'CON_IVA' : 'SIN_IVA'} onChange={(e) => setConfig({ ...config, mostrarConIva: e.target.value === 'CON_IVA' })} style={inputSt}>
                    <option value="CON_IVA">Precios Finales (c/IVA incluido)</option>
                    <option value="SIN_IVA">Base Imponible (sin IVA)</option>
                  </select>
                </div>
                <div>
                  <label style={lblSt}>Tasa BCV (Bs./$)</label>
                  <input type="number" step="0.0001" min="0" value={tasaTemp} onChange={(e) => setTasaTemp(e.target.value)} style={inputSt} />
                </div>
              </div>

              <div style={{ display: 'grid', gridTemplateColumns: '1fr 1fr', gap: '6px', fontSize: '0.77rem', marginBottom: '8px' }}>
                <label style={{ display: 'flex', alignItems: 'center', gap: '5px', cursor: 'pointer' }}>
                  <input type="checkbox" checked={config.incluirCodigoBarras} onChange={(e) => setConfig({ ...config, incluirCodigoBarras: e.target.checked })} />
                  Cód. Barras
                </label>
                <label style={{ display: 'flex', alignItems: 'center', gap: '5px', cursor: 'pointer' }}>
                  <input type="checkbox" checked={config.incluirIvaCol} onChange={(e) => setConfig({ ...config, incluirIvaCol: e.target.checked })} />
                  IVA %
                </label>
                <label style={{ display: 'flex', alignItems: 'center', gap: '5px', cursor: 'pointer' }}>
                  <input type="checkbox" checked={config.incluirStock} onChange={(e) => setConfig({ ...config, incluirStock: e.target.checked })} />
                  Stock
                </label>
                <label style={{ display: 'flex', alignItems: 'center', gap: '5px', cursor: 'pointer' }}>
                  <input type="checkbox" checked={config.agruparPorCategoria} onChange={(e) => setConfig({ ...config, agruparPorCategoria: e.target.checked })} />
                  Agrupar por categoría
                </label>
                {puedeEditar && (
                  <>
                    <label style={{ display: 'flex', alignItems: 'center', gap: '5px', cursor: 'pointer', color: '#fde68a' }}>
                      <input type="checkbox" checked={config.incluirCostos} onChange={(e) => setConfig({ ...config, incluirCostos: e.target.checked })} />
                      Costo USD
                    </label>
                    <label style={{ display: 'flex', alignItems: 'center', gap: '5px', cursor: 'pointer', color: '#fde68a' }}>
                      <input type="checkbox" checked={config.incluirMargen} onChange={(e) => setConfig({ ...config, incluirMargen: e.target.checked })} />
                      Margen %
                    </label>
                  </>
                )}
                <label style={{ display: 'flex', alignItems: 'center', gap: '5px', cursor: 'pointer' }}>
                  <input type="checkbox" checked={config.incluirP1} onChange={(e) => setConfig({ ...config, incluirP1: e.target.checked })} />
                  Precio 1 (P1)
                </label>
                <label style={{ display: 'flex', alignItems: 'center', gap: '5px', cursor: 'pointer' }}>
                  <input type="checkbox" checked={config.incluirP2} onChange={(e) => setConfig({ ...config, incluirP2: e.target.checked })} />
                  Precio 2 (P2)
                </label>
                <label style={{ display: 'flex', alignItems: 'center', gap: '5px', cursor: 'pointer' }}>
                  <input type="checkbox" checked={config.incluirP3} onChange={(e) => setConfig({ ...config, incluirP3: e.target.checked })} />
                  Precio 3 (P3)
                </label>
                <label style={{ display: 'flex', alignItems: 'center', gap: '5px', cursor: 'pointer' }}>
                  <input type="checkbox" checked={config.incluirBs} onChange={(e) => setConfig({ ...config, incluirBs: e.target.checked })} />
                  Equiv. en Bs.
                </label>
              </div>

              {config.incluirBs && (
                <div style={{ marginBottom: '8px' }}>
                  <label style={lblSt}>Columnas en Bolívares (Bs.)</label>
                  <select value={config.modoBs} onChange={(e) => setConfig({ ...config, modoBs: e.target.value })} style={inputSt}>
                    <option value="SOLO_P1">Solo Bs. del Precio 1 (P1)</option>
                    <option value="TODAS_LISTAS">Bs. en todas las listas activas</option>
                  </select>
                </div>
              )}

              <div style={{ display: 'grid', gridTemplateColumns: '1.1fr 0.9fr', gap: '8px' }}>
                <div>
                  <label style={lblSt}>Ordenar por</label>
                  <select value={config.ordenarPor} onChange={(e) => setConfig({ ...config, ordenarPor: e.target.value })} style={inputSt}>
                    <option value="CATEGORIA_DESC">Categoría → Descripción</option>
                    <option value="CODIGO">Código</option>
                    <option value="DESCRIPCION">Descripción A–Z</option>
                  </select>
                </div>
                <div>
                  <label style={lblSt}>Hoja / Orientación</label>
                  <select value={config.orientacion} onChange={(e) => setConfig({ ...config, orientacion: e.target.value })} style={inputSt}>
                    <option value="LANDSCAPE">Carta Horizontal</option>
                    <option value="PORTRAIT">Carta Vertical</option>
                  </select>
                </div>
              </div>
            </div>
          </div>

          {/* PANEL DERECHO: Tarjetas resumen y Vista Previa */}
          <div style={{ display: 'flex', flexDirection: 'column', minHeight: 0 }}>
            <div style={{ display: 'grid', gridTemplateColumns: puedeEditar ? 'repeat(3, 1fr)' : 'repeat(2, 1fr)', gap: '8px', marginBottom: '10px' }}>
              <div style={{ background: '#0f172a', border: '1px solid #334155', borderRadius: '8px', padding: '10px 12px' }}>
                <div style={{ fontSize: '0.7rem', color: '#94a3b8' }}>Ítems en reporte</div>
                <div style={{ fontSize: '1.15rem', fontWeight: 'bold', color: '#38bdf8' }}>
                  {resumen.totalFilas} <span style={{ fontSize: '0.74rem', color: '#94a3b8', fontWeight: 'normal' }}>({resumen.totalCategorias} cat.)</span>
                </div>
              </div>
              {puedeEditar ? (
                <>
                  <div style={{ background: '#0f172a', border: `1px solid ${resumen.totalSinPrecio > 0 ? '#f59e0b' : '#334155'}`, borderRadius: '8px', padding: '10px 12px' }}>
                    <div style={{ fontSize: '0.7rem', color: '#94a3b8' }}>Sin precio ($0)</div>
                    <div style={{ fontSize: '1.15rem', fontWeight: 'bold', color: resumen.totalSinPrecio > 0 ? '#fbbf24' : '#34d399' }}>
                      {resumen.totalSinPrecio}
                    </div>
                  </div>
                  <div style={{ background: '#0f172a', border: `1px solid ${resumen.totalBajoCosto > 0 ? '#ef4444' : '#334155'}`, borderRadius: '8px', padding: '10px 12px' }}>
                    <div style={{ fontSize: '0.7rem', color: '#94a3b8' }}>Bajo costo (P1 &lt; Costo)</div>
                    <div style={{ fontSize: '1.15rem', fontWeight: 'bold', color: resumen.totalBajoCosto > 0 ? '#f87171' : '#34d399' }}>
                      {resumen.totalBajoCosto}
                    </div>
                  </div>
                </>
              ) : (
                <div style={{ background: '#0f172a', border: '1px solid #334155', borderRadius: '8px', padding: '10px 12px' }}>
                  <div style={{ fontSize: '0.7rem', color: '#94a3b8' }}>Modalidad</div>
                  <div style={{ fontSize: '0.9rem', fontWeight: 'bold', color: '#34d399', marginTop: '3px' }}>
                    {config.mostrarConIva ? 'PVP Final c/IVA' : 'Base sin IVA'}
                  </div>
                </div>
              )}
            </div>

            <div style={{ ...panelCard, flex: 1, display: 'flex', flexDirection: 'column', marginBottom: 0, minHeight: '280px' }}>
              <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', marginBottom: '8px' }}>
                <b style={{ fontSize: '0.82rem', color: '#34d399' }}>👁️ Vista Previa Tabular ({previewFilas.length}{filas.length > 60 ? ` de ${filas.length}` : ''})</b>
                <span style={{ fontSize: '0.72rem', color: '#94a3b8' }}>
                  {config.mostrarConIva ? 'Precios c/IVA' : 'Base sin IVA'} · Tasa {fmtVe(tasaEfectiva, 4)}
                </span>
              </div>

              <div style={{ overflow: 'auto', flex: 1, maxHeight: '420px', border: '1px solid #334155', borderRadius: '7px', background: '#1e293b' }}>
                <table style={{ width: '100%', borderCollapse: 'collapse', fontSize: '0.74rem' }}>
                  <thead style={{ position: 'sticky', top: 0, background: '#0f172a', zIndex: 2 }}>
                    <tr>
                      {columnas.map((c) => (
                        <th key={c.key} style={{ padding: '6px 7px', textAlign: c.align, color: '#93c5fd', borderBottom: '1px solid #334155', whiteSpace: 'nowrap' }}>
                          {c.label}
                        </th>
                      ))}
                    </tr>
                  </thead>
                  <tbody>
                    {previewFilas.length === 0 ? (
                      <tr>
                        <td colSpan={columnas.length} style={{ padding: '26px', textAlign: 'center', color: '#94a3b8' }}>
                          No hay productos que coincidan con el alcance y filtros elegidos.
                        </td>
                      </tr>
                    ) : previewFilas.map((f, idx) => {
                      const prevCat = idx > 0 ? previewFilas[idx - 1].categoria : null;
                      const mostrarCabCat = config.agruparPorCategoria && f.categoria !== prevCat;
                      const rowBg = configEfectiva.incluirCostos && puedeEditar
                        ? (f.esBajoCosto ? 'rgba(220, 38, 38, 0.16)' : (f.esSinPrecio ? 'rgba(245, 158, 11, 0.12)' : 'transparent'))
                        : 'transparent';
                      return (
                        <tr key={`${f.codigoProd}-${f.unidad}-${idx}`} style={{ borderBottom: '1px solid #334155', background: rowBg }}>
                          {columnas.map((c) => (
                            <td
                              key={c.key}
                              style={{
                                padding: '5px 7px',
                                textAlign: c.align,
                                whiteSpace: c.key === 'descripcion' ? 'normal' : 'nowrap',
                                fontWeight: c.key === 'p1Usd' || c.key === 'p1Bs' ? 'bold' : 'normal',
                                color: c.key === 'margenP1Pct' && f.esBajoCosto ? '#f87171' : '#e2e8f0'
                              }}
                              title={mostrarCabCat ? `Categoría: ${f.categoria}` : undefined}
                            >
                              {c.key === 'descripcion' && mostrarCabCat && (
                                <div style={{ fontSize: '0.66rem', color: '#60a5fa', fontWeight: 'bold' }}>[{f.categoria}]</div>
                              )}
                              {formatearCeldaPreview(f, c.key)}
                            </td>
                          ))}
                        </tr>
                      );
                    })}
                  </tbody>
                </table>
              </div>
            </div>
          </div>
        </div>

        {/* Footer */}
        <div style={{ padding: '12px 20px', borderTop: '1px solid #334155', display: 'flex', justifyContent: 'space-between', alignItems: 'center', flexWrap: 'wrap', gap: '10px', background: '#0f172a' }}>
          <div style={{ fontSize: '0.8rem', color: msgEstado.startsWith('❌') ? '#f87171' : '#fde68a' }}>
            {msgEstado || (filas.length > 0 ? `Listo para emitir ${filas.length} línea(s) en ${config.orientacion === 'LANDSCAPE' ? 'Carta Horizontal' : 'Carta Vertical'}.` : 'Sin filas para exportar.')}
          </div>
          <div style={{ display: 'flex', gap: '8px', flexWrap: 'wrap' }}>
            <button type="button" onClick={onCerrar} style={{ background: '#475569', color: '#fff', border: 'none', borderRadius: '8px', padding: '9px 14px', cursor: 'pointer', fontWeight: 'bold' }}>
              Cerrar
            </button>
            <button
              type="button"
              disabled={filas.length === 0}
              onClick={() => manejarSalida(() => exportarCsvReporteProductos(filas, configEfectiva, { empresaId }), (n) => `CSV exportado con ${n} fila(s).`)}
              style={{ background: '#0284c7', color: '#fff', border: 'none', borderRadius: '8px', padding: '9px 14px', cursor: filas.length > 0 ? 'pointer' : 'not-allowed', fontWeight: 'bold', opacity: filas.length > 0 ? 1 : 0.5 }}
            >
              📊 Exportar CSV del Reporte
            </button>
            <button
              type="button"
              disabled={filas.length === 0}
              onClick={() => manejarSalida(() => descargarPdfReporteProductos(filas, configEfectiva, { empresa: empresaActiva, empresaId }), (n) => `PDF descargado con ${n} fila(s).`)}
              style={{ background: '#7c3aed', color: '#fff', border: 'none', borderRadius: '8px', padding: '9px 14px', cursor: filas.length > 0 ? 'pointer' : 'not-allowed', fontWeight: 'bold', opacity: filas.length > 0 ? 1 : 0.5 }}
            >
              📄 Descargar PDF
            </button>
            <button
              type="button"
              disabled={filas.length === 0}
              onClick={() => manejarSalida(() => imprimirReporteProductos(filas, configEfectiva, { empresa: empresaActiva }), (n) => `Reporte enviado a impresión (${n} fila(s)).`)}
              style={{ background: '#059669', color: '#fff', border: 'none', borderRadius: '8px', padding: '9px 16px', cursor: filas.length > 0 ? 'pointer' : 'not-allowed', fontWeight: 'bold', opacity: filas.length > 0 ? 1 : 0.5 }}
            >
              🖨️ Imprimir Reporte
            </button>
          </div>
        </div>
      </div>
    </div>
  );
}
