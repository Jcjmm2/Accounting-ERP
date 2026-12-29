import { useState, useMemo, useEffect } from 'react';
import {
  DEFAULT_CONFIG_ETIQUETAS,
  FORMATO_ETIQUETA_OPCIONES,
  calcularPreciosEtiqueta,
  construirPieEtiqueta,
  expandirItemsEtiquetas,
  extraerLista,
  formatearTextoMoneda,
  generarSvgCodigoBarras,
  imprimirEtiquetasProductos,
  descargarPdfEtiquetasProductos
} from '../../Utils/etiquetasProductosPrint';

const normTexto = (s) =>
  String(s || '')
    .normalize('NFD')
    .replace(/[\u0300-\u036f]/g, '')
    .toLowerCase();

const claveStorage = (empresaId) => `tyted_etiquetas_cfg_${empresaId || 0}`;

const cargarCfgGuardada = (empresaId) => {
  try {
    const raw = localStorage.getItem(claveStorage(empresaId));
    if (!raw) return { ...DEFAULT_CONFIG_ETIQUETAS };
    const parsed = JSON.parse(raw);
    return {
      ...DEFAULT_CONFIG_ETIQUETAS,
      ...parsed,
      listasActivas: { ...DEFAULT_CONFIG_ETIQUETAS.listasActivas, ...(parsed?.listasActivas || {}) },
      aliasListas: { ...DEFAULT_CONFIG_ETIQUETAS.aliasListas, ...(parsed?.aliasListas || {}) }
    };
  } catch {
    return { ...DEFAULT_CONFIG_ETIQUETAS };
  }
};

const esRecienAgregado = (fechaAdq, dias = 7) => {
  if (!fechaAdq) return false;
  const f = new Date(fechaAdq);
  if (Number.isNaN(f.getTime())) return false;
  const limite = Date.now() - (dias * 24 * 60 * 60 * 1000);
  return f.getTime() >= limite;
};

export default function ModalEtiquetasProductos({
  abierto,
  onCerrar,
  empresaId,
  empresaActiva,
  tasaBcv = 0,
  productosTodos = [],
  productosFiltrados = [],
  categorias = [],
  codigosIniciales = [],
  onActualizarSeleccion
}) {
  const [config, setConfig] = useState(() => cargarCfgGuardada(empresaId));
  const [tasaTemp, setTasaTemp] = useState(() => (Number(tasaBcv) > 0 ? String(Number(tasaBcv).toFixed(4)) : '1.0000'));
  const [tabAlcance, setTabAlcance] = useState('FILTRADOS'); // 'SELECCIONADOS' | 'MANUAL' | 'RECIENTES' | 'FILTRADOS'
  const [seleccionMap, setSeleccionMap] = useState({}); // { [codigoProd]: true }
  const [copiasMap, setCopiasMap] = useState({}); // { [codigoProd]: number }
  const [modoCopias, setModoCopias] = useState('UNO'); // 'UNO' | 'STOCK'
  const [busqProducto, setBusqProducto] = useState('');
  const [catFiltro, setCatFiltro] = useState('');
  const [msgEstado, setMsgEstado] = useState('');

  useEffect(() => {
    setConfig(cargarCfgGuardada(empresaId));
  }, [empresaId]);

  useEffect(() => {
    try {
      localStorage.setItem(claveStorage(empresaId), JSON.stringify(config));
    } catch { /* noop */ }
  }, [empresaId, config]);

  const codigosIniKey = useMemo(() => (codigosIniciales || []).join('|'), [codigosIniciales]);

  useEffect(() => {
    if (!abierto) return;
    setTasaTemp(Number(tasaBcv) > 0 ? String(Number(tasaBcv).toFixed(4)) : '1.0000');
    setBusqProducto('');
    setCatFiltro('');
    setMsgEstado('');

    const ini = (codigosIniciales || []).filter(Boolean);
    const mapIni = {};
    if (ini.length > 0) {
      ini.forEach((cod) => { mapIni[cod] = true; });
      setSeleccionMap(mapIni);
      setTabAlcance('SELECCIONADOS');
    } else {
      productosFiltrados.forEach((p) => { mapIni[p.codigoProd] = true; });
      setSeleccionMap(mapIni);
      setTabAlcance('FILTRADOS');
    }
  }, [abierto, codigosIniKey]); // eslint-disable-line react-hooks/exhaustive-deps

  const tasaEfectiva = Math.max(0, Number(tasaTemp) || 0);

  const productosRecientes = useMemo(
    () => productosTodos.filter((p) => esRecienAgregado(p.fechaAdquisicion, 7)),
    [productosTodos]
  );

  const productosSeleccionadosList = useMemo(
    () => productosTodos.filter((p) => seleccionMap[p.codigoProd]),
    [productosTodos, seleccionMap]
  );

  const buscandoEnCatalogoDesdeSeleccionados = tabAlcance === 'SELECCIONADOS'
    && (busqProducto.trim() !== '' || catFiltro !== '');

  const listaVisibleTab = useMemo(() => {
    let base = productosTodos;
    if (tabAlcance === 'SELECCIONADOS') {
      base = buscandoEnCatalogoDesdeSeleccionados ? productosTodos : productosSeleccionadosList;
    } else if (tabAlcance === 'RECIENTES') {
      base = productosRecientes;
    } else if (tabAlcance === 'FILTRADOS') {
      base = productosFiltrados;
    }

    const q = normTexto(busqProducto.trim());
    if (!q && !catFiltro) return base;

    return base.filter((p) => {
      const okCat = !catFiltro || String(p.idCategoria) === String(catFiltro);
      if (!okCat) return false;
      if (!q) return true;
      if (normTexto(p.codigoProd).includes(q)) return true;
      if (normTexto(p.descripcion).includes(q)) return true;
      if (normTexto(p.codigoBarras).includes(q)) return true;
      const unidades = extraerLista(p.unidadesDeVenta);
      return unidades.some((u) => normTexto(u?.codigoBarras).includes(q));
    });
  }, [
    tabAlcance,
    buscandoEnCatalogoDesdeSeleccionados,
    productosSeleccionadosList,
    productosRecientes,
    productosFiltrados,
    productosTodos,
    busqProducto,
    catFiltro
  ]);

  const obtenerCopias = (p) => {
    if (copiasMap[p.codigoProd] != null) {
      return Math.max(1, Math.min(500, Math.round(Number(copiasMap[p.codigoProd]) || 1)));
    }
    if (modoCopias === 'STOCK') {
      const st = Math.floor(Number(p.stockActual || 0));
      return st > 0 ? Math.min(500, st) : 1;
    }
    return 1;
  };

  const itemsParaGenerar = useMemo(
    () => productosSeleccionadosList.map((p) => ({ producto: p, copias: obtenerCopias(p) })),
    [productosSeleccionadosList, copiasMap, modoCopias] // eslint-disable-line react-hooks/exhaustive-deps
  );

  const productosSinPrecio = useMemo(() => {
    return productosSeleccionadosList.filter((p) => {
      const unidades = extraerLista(p.unidadesDeVenta);
      const u = unidades[0] || {};
      const calc = calcularPreciosEtiqueta(p, u, config, tasaEfectiva);
      return !calc.tieneAlgunPrecioPositivo;
    });
  }, [productosSeleccionadosList, config, tasaEfectiva]);

  const etiquetasExpandidas = useMemo(
    () => expandirItemsEtiquetas(itemsParaGenerar, config, tasaEfectiva),
    [itemsParaGenerar, config, tasaEfectiva]
  );

  const previewEtiqueta = useMemo(() => {
    if (etiquetasExpandidas.length > 0) return etiquetasExpandidas[0];
    const muestra = productosSeleccionadosList[0] || productosTodos[0];
    if (!muestra) return null;
    const cfgForzado = { ...config, omitirSinPrecio: false, mostrarPreciosEnCero: true };
    const list = expandirItemsEtiquetas([{ producto: muestra, copias: 1 }], cfgForzado, tasaEfectiva);
    return list[0] || null;
  }, [etiquetasExpandidas, productosSeleccionadosList, productosTodos, config, tasaEfectiva]);

  const toggleProducto = (codigoProd) => {
    setSeleccionMap((prev) => {
      const next = { ...prev };
      if (next[codigoProd]) delete next[codigoProd];
      else next[codigoProd] = true;
      onActualizarSeleccion?.(Object.keys(next));
      return next;
    });
  };

  const marcarLista = (lista) => {
    setSeleccionMap((prev) => {
      const next = { ...prev };
      lista.forEach((p) => { next[p.codigoProd] = true; });
      onActualizarSeleccion?.(Object.keys(next));
      return next;
    });
  };

  const desmarcarTodos = () => {
    setSeleccionMap({});
    onActualizarSeleccion?.([]);
  };

  const aplicarModoCopias = (nuevoModo) => {
    setModoCopias(nuevoModo);
    setCopiasMap({});
  };

  const cambiarModoPrecio = (nuevoModo) => {
    setConfig((prev) => ({
      ...prev,
      modoPrecio: nuevoModo,
      formato: nuevoModo === 'UN_PRECIO' && prev.formato === 'CARTA_HABLADORES_2X4'
        ? 'CARTA_ETIQUETAS_3X8'
        : (nuevoModo === 'VARIOS_PRECIOS' && prev.formato === 'CARTA_ETIQUETAS_3X8'
          ? 'CARTA_HABLADORES_2X4'
          : prev.formato)
    }));
  };

  const ejecutarImpresion = () => {
    if (config.modoPrecio === 'VARIOS_PRECIOS' && !config.listasActivas.P1 && !config.listasActivas.P2 && !config.listasActivas.P3) {
      setMsgEstado('Seleccione al menos una lista de precio (P1, P2 o P3).');
      return;
    }
    try {
      setMsgEstado('');
      const total = imprimirEtiquetasProductos(itemsParaGenerar, config, {
        empresa: empresaActiva,
        tasaCambio: tasaEfectiva
      });
      setMsgEstado(`✅ Se enviaron ${total} etiqueta(s) a impresión.`);
    } catch (e) {
      setMsgEstado(`❌ ${e?.message || 'No se pudo generar la impresión.'}`);
    }
  };

  const ejecutarPdf = () => {
    if (config.modoPrecio === 'VARIOS_PRECIOS' && !config.listasActivas.P1 && !config.listasActivas.P2 && !config.listasActivas.P3) {
      setMsgEstado('Seleccione al menos una lista de precio (P1, P2 o P3).');
      return;
    }
    try {
      setMsgEstado('');
      const total = descargarPdfEtiquetasProductos(itemsParaGenerar, config, {
        empresa: empresaActiva,
        tasaCambio: tasaEfectiva
      });
      setMsgEstado(`📄 PDF descargado con ${total} etiqueta(s).`);
    } catch (e) {
      setMsgEstado(`❌ ${e?.message || 'No se pudo exportar el PDF.'}`);
    }
  };

  if (!abierto) return null;

  const panelCard = { background: '#0f172a', border: '1px solid #334155', borderRadius: '9px', padding: '12px', marginBottom: '10px' };
  const inputSt = { background: '#1e293b', color: '#f8fafc', border: '1px solid #475569', borderRadius: '6px', padding: '6px 9px', fontSize: '0.82rem', width: '100%', boxSizing: 'border-box' };
  const lblSt = { display: 'block', fontSize: '0.73rem', fontWeight: 'bold', color: '#94a3b8', marginBottom: '4px' };

  return (
    <div style={{ position: 'fixed', inset: 0, background: 'rgba(0,0,0,0.8)', display: 'flex', justifyContent: 'center', alignItems: 'center', zIndex: 1150, padding: '14px' }}>
      <div style={{ background: '#1e293b', border: '1px solid #334155', borderRadius: '12px', width: '100%', maxWidth: '1160px', maxHeight: '94vh', display: 'flex', flexDirection: 'column', color: '#e2e8f0', overflow: 'hidden' }}>
        {/* Header */}
        <div style={{ padding: '14px 20px', borderBottom: '1px solid #334155', display: 'flex', justifyContent: 'space-between', alignItems: 'center' }}>
          <div>
            <h3 style={{ margin: 0, color: '#38bdf8' }}>🏷️ Generador de Etiquetas y Habladores de Precios</h3>
            <small style={{ color: '#94a3b8' }}>
              Configure 1 o varios precios de la ficha, moneda e IVA y elija los productos y copias a imprimir.
            </small>
          </div>
          <button type="button" onClick={onCerrar} style={{ background: '#334155', color: '#fff', border: 'none', borderRadius: '6px', padding: '6px 11px', cursor: 'pointer', fontWeight: 'bold' }}>✕</button>
        </div>

        {/* Body 2 Paneles */}
        <div style={{ display: 'grid', gridTemplateColumns: 'minmax(340px, 1fr) minmax(420px, 1.25fr)', gap: '14px', padding: '14px 20px', overflowY: 'auto', flex: 1 }}>
          {/* PANEL IZQUIERDO: Config + Live Preview */}
          <div>
            <div style={panelCard}>
              <div style={{ fontWeight: 'bold', color: '#93c5fd', fontSize: '0.84rem', marginBottom: '8px' }}>1. Estrategia de Precios</div>
              <div style={{ display: 'flex', gap: '8px', marginBottom: '10px' }}>
                <button
                  type="button"
                  onClick={() => cambiarModoPrecio('UN_PRECIO')}
                  style={{
                    flex: 1, padding: '7px 10px', borderRadius: '7px', border: 'none', cursor: 'pointer', fontWeight: 'bold', fontSize: '0.8rem',
                    background: config.modoPrecio === 'UN_PRECIO' ? '#2563eb' : '#1e293b', color: '#fff'
                  }}
                >
                  🎯 Solo Un Precio
                </button>
                <button
                  type="button"
                  onClick={() => cambiarModoPrecio('VARIOS_PRECIOS')}
                  style={{
                    flex: 1, padding: '7px 10px', borderRadius: '7px', border: 'none', cursor: 'pointer', fontWeight: 'bold', fontSize: '0.8rem',
                    background: config.modoPrecio === 'VARIOS_PRECIOS' ? '#7c3aed' : '#1e293b', color: '#fff'
                  }}
                >
                  📊 Varios Precios (P1–P3)
                </button>
              </div>

              {config.modoPrecio === 'UN_PRECIO' ? (
                <div style={{ display: 'flex', gap: '12px', fontSize: '0.82rem', background: '#1e293b', padding: '8px 10px', borderRadius: '6px' }}>
                  {['P1', 'P2', 'P3'].map((k) => (
                    <label key={k} style={{ display: 'flex', alignItems: 'center', gap: '5px', cursor: 'pointer' }}>
                      <input
                        type="radio"
                        name="precioUnico"
                        checked={config.precioUnico === k}
                        onChange={() => setConfig({ ...config, precioUnico: k })}
                      />
                      <b>{k === 'P1' ? 'Precio 1' : (k === 'P2' ? 'Precio 2' : 'Precio 3')}</b>
                    </label>
                  ))}
                </div>
              ) : (
                <div style={{ display: 'flex', flexDirection: 'column', gap: '6px', background: '#1e293b', padding: '8px 10px', borderRadius: '6px' }}>
                  {['P1', 'P2', 'P3'].map((k) => (
                    <div key={k} style={{ display: 'grid', gridTemplateColumns: '95px 1fr', gap: '8px', alignItems: 'center' }}>
                      <label style={{ display: 'flex', alignItems: 'center', gap: '6px', fontSize: '0.8rem', cursor: 'pointer' }}>
                        <input
                          type="checkbox"
                          checked={Boolean(config.listasActivas[k])}
                          onChange={(e) => setConfig({
                            ...config,
                            listasActivas: { ...config.listasActivas, [k]: e.target.checked }
                          })}
                        />
                        <b>{k === 'P1' ? 'Precio 1' : (k === 'P2' ? 'Precio 2' : 'Precio 3')}</b>
                      </label>
                      <input
                        type="text"
                        maxLength={16}
                        value={config.aliasListas[k] || ''}
                        onChange={(e) => setConfig({
                          ...config,
                          aliasListas: { ...config.aliasListas, [k]: e.target.value }
                        })}
                        placeholder={`Alias ${k}`}
                        style={{ ...inputSt, padding: '4px 8px', fontSize: '0.78rem' }}
                      />
                    </div>
                  ))}
                </div>
              )}

              <div style={{ display: 'grid', gridTemplateColumns: '1fr 1fr 1fr', gap: '8px', marginTop: '10px' }}>
                <div>
                  <label style={lblSt}>Impuesto (IVA)</label>
                  <select
                    value={config.incluirIva ? 'CON_IVA' : 'SIN_IVA'}
                    onChange={(e) => setConfig({ ...config, incluirIva: e.target.value === 'CON_IVA' })}
                    style={inputSt}
                  >
                    <option value="CON_IVA">Precio Final c/IVA</option>
                    <option value="SIN_IVA">Base sin IVA</option>
                  </select>
                </div>
                <div>
                  <label style={lblSt}>Moneda</label>
                  <select
                    value={config.moneda}
                    onChange={(e) => setConfig({ ...config, moneda: e.target.value })}
                    style={inputSt}
                  >
                    <option value="BS_Y_USD">Bs. + Ref. USD</option>
                    <option value="SOLO_BS">Solo Bolívares (Bs.)</option>
                    <option value="SOLO_REF">Solo Moneda de Referencia (Ref. $)</option>
                    <option value="SOLO_USD">Solo Dólares (USD $)</option>
                  </select>
                </div>
                <div>
                  <label style={lblSt}>Tasa BCV (Bs./$)</label>
                  <input
                    type="number"
                    step="0.0001"
                    min="0"
                    value={tasaTemp}
                    onChange={(e) => setTasaTemp(e.target.value)}
                    style={inputSt}
                  />
                </div>
              </div>

              <div style={{ display: 'grid', gridTemplateColumns: '1fr 1.4fr', gap: '8px', marginTop: '8px' }}>
                <div>
                  <label style={lblSt}>Presentaciones</label>
                  <select
                    value={config.presentaciones}
                    onChange={(e) => setConfig({ ...config, presentaciones: e.target.value })}
                    style={inputSt}
                  >
                    <option value="PRINCIPAL">Solo Principal</option>
                    <option value="TODAS">Todas (Unidad/Caja)</option>
                  </select>
                </div>
                <div>
                  <label style={lblSt}>Formato Papel / Impresora</label>
                  <select
                    value={config.formato}
                    onChange={(e) => setConfig({ ...config, formato: e.target.value })}
                    style={inputSt}
                  >
                    {Object.values(FORMATO_ETIQUETA_OPCIONES).map((opt) => (
                      <option key={opt.key} value={opt.key}>{opt.label}</option>
                    ))}
                  </select>
                </div>
              </div>

              <div style={{ display: 'grid', gridTemplateColumns: '1fr 1fr', gap: '6px', marginTop: '10px', fontSize: '0.76rem' }}>
                <label style={{ display: 'flex', alignItems: 'center', gap: '6px', cursor: 'pointer' }}>
                  <input type="checkbox" checked={config.mostrarEmpresa} onChange={(e) => setConfig({ ...config, mostrarEmpresa: e.target.checked })} />
                  Mostrar Razón Social
                </label>
                <label style={{ display: 'flex', alignItems: 'center', gap: '6px', cursor: 'pointer' }}>
                  <input type="checkbox" checked={config.mostrarCodigoBarras} onChange={(e) => setConfig({ ...config, mostrarCodigoBarras: e.target.checked })} />
                  Código Barras (CODE128)
                </label>
                <label style={{ display: 'flex', alignItems: 'center', gap: '6px', cursor: 'pointer' }}>
                  <input type="checkbox" checked={config.mostrarTasaYFecha} onChange={(e) => setConfig({ ...config, mostrarTasaYFecha: e.target.checked })} />
                  Tasa BCV y fecha al pie
                </label>
                <label style={{ display: 'flex', alignItems: 'center', gap: '6px', cursor: 'pointer' }}>
                  <input type="checkbox" checked={config.mostrarPreciosEnCero} onChange={(e) => setConfig({ ...config, mostrarPreciosEnCero: e.target.checked })} />
                  Mostrar listas en 0,00
                </label>
              </div>
            </div>

            {/* Vista Previa en Vivo */}
            <div style={panelCard}>
              <div style={{ fontWeight: 'bold', color: '#34d399', fontSize: '0.82rem', marginBottom: '8px' }}>
                👁️ Vista Previa en Vivo
              </div>
              {!previewEtiqueta ? (
                <div style={{ textAlign: 'center', color: '#94a3b8', fontSize: '0.8rem', padding: '18px' }}>
                  Marque al menos un producto para previsualizar la etiqueta.
                </div>
              ) : (
                <div style={{
                  background: '#ffffff', color: '#000000', border: '1px dashed #64748b', borderRadius: '6px',
                  padding: config.formato === 'TERMICA_50X25' ? '8px 10px' : '11px 14px',
                  maxWidth: config.formato === 'TERMICA_50X25' ? '260px' : '100%',
                  margin: '0 auto', display: 'flex', flexDirection: 'column', gap: '4px'
                }}>
                  {config.mostrarEmpresa && config.formato !== 'TERMICA_50X25' && (
                    <div style={{ fontSize: '0.68rem', fontWeight: 'bold', color: '#475569', textTransform: 'uppercase' }}>
                      {empresaActiva?.razonSocial || empresaActiva?.nombre || 'MI EMPRESA'}
                    </div>
                  )}
                  <div style={{ fontSize: '0.9rem', fontWeight: '800', lineHeight: 1.2 }}>
                    {previewEtiqueta.tituloPrincipal}
                  </div>
                  <div style={{ fontSize: '0.7rem', color: '#475569' }}>
                    {previewEtiqueta.codigoProd} · {previewEtiqueta.nombreUnidad}
                    {previewEtiqueta.cantidadEquivalente > 1 ? ` x${previewEtiqueta.cantidadEquivalente}` : ''}
                  </div>

                  {previewEtiqueta.precios.length <= 1 ? (
                    (() => {
                      const p = previewEtiqueta.precios[0];
                      if (!p) return <div style={{ color: '#b91c1c', fontSize: '0.8rem', fontWeight: 'bold' }}>Sin precio configurado</div>;
                      const m = formatearTextoMoneda(p, config.moneda);
                      return (
                        <div style={{ textAlign: 'center', margin: '4px 0' }}>
                          {config.modoPrecio === 'VARIOS_PRECIOS' && (
                            <div style={{ fontSize: '0.7rem', fontWeight: 'bold', color: '#475569', textTransform: 'uppercase' }}>{p.alias}</div>
                          )}
                          <div style={{ fontSize: '1.45rem', fontWeight: '900', lineHeight: 1.1 }}>{m.principal}</div>
                          {m.secundario && <div style={{ fontSize: '0.82rem', fontWeight: '700', color: '#1e293b' }}>{m.secundario}</div>}
                        </div>
                      );
                    })()
                  ) : (
                    <table style={{ width: '100%', borderCollapse: 'collapse', fontSize: '0.8rem', margin: '2px 0' }}>
                      <tbody>
                        {previewEtiqueta.precios.map((p) => {
                          const m = formatearTextoMoneda(p, config.moneda);
                          return (
                            <tr key={p.key} style={{ borderBottom: '1px dotted #e2e8f0' }}>
                              <td style={{ fontWeight: 'bold', padding: '2px 0' }}>{p.alias}</td>
                              <td style={{ textAlign: 'right', fontWeight: '900', padding: '2px 4px' }}>{m.principal}</td>
                              {m.secundario && <td style={{ textAlign: 'right', color: '#334155', fontSize: '0.74rem' }}>{m.secundario}</td>}
                            </tr>
                          );
                        })}
                      </tbody>
                    </table>
                  )}

                  {config.mostrarCodigoBarras && previewEtiqueta.valorBarras && (
                    <div
                      style={{ textAlign: 'center', marginTop: '2px' }}
                      dangerouslySetInnerHTML={{
                        __html: generarSvgCodigoBarras(previewEtiqueta.valorBarras, { height: 22, fontSize: 9, width: 1.25 })
                      }}
                    />
                  )}

                  <div style={{ fontSize: '0.66rem', color: '#475569', borderTop: '1px dotted #cbd5e1', paddingTop: '3px' }}>
                    {construirPieEtiqueta(previewEtiqueta.etiquetaFiscal, config, tasaEfectiva, new Date().toLocaleDateString('es-VE'))}
                  </div>
                </div>
              )}
            </div>
          </div>

          {/* PANEL DERECHO: Selección múltiple y copias */}
          <div style={{ display: 'flex', flexDirection: 'column', minHeight: 0 }}>
            <div style={{ ...panelCard, flex: 1, display: 'flex', flexDirection: 'column', marginBottom: 0 }}>
              <div style={{ fontWeight: 'bold', color: '#93c5fd', fontSize: '0.84rem', marginBottom: '8px' }}>
                2. Selección de Productos y Copias
              </div>

              {/* Pestañas de alcance rápido */}
              <div style={{ display: 'flex', gap: '6px', flexWrap: 'wrap', marginBottom: '8px' }}>
                {[
                  { id: 'SELECCIONADOS', label: `✅ Solo Seleccionados (${productosSeleccionadosList.length})` },
                  { id: 'MANUAL', label: '➕ Elegir Manualmente' },
                  { id: 'RECIENTES', label: `✨ Recién Agregados (${productosRecientes.length})` },
                  { id: 'FILTRADOS', label: `📋 Todos los Filtrados (${productosFiltrados.length})` }
                ].map((t) => (
                  <button
                    key={t.id}
                    type="button"
                    onClick={() => setTabAlcance(t.id)}
                    style={{
                      background: tabAlcance === t.id ? '#2563eb' : '#1e293b',
                      color: '#fff', border: '1px solid #334155', borderRadius: '6px',
                      padding: '5px 9px', cursor: 'pointer', fontSize: '0.75rem', fontWeight: 'bold'
                    }}
                  >
                    {t.label}
                  </button>
                ))}
              </div>

              {/* Buscador permanente por nombre, código o código de barras */}
              <div style={{ display: 'grid', gridTemplateColumns: '1.6fr 1fr', gap: '8px', marginBottom: '6px' }}>
                <div style={{ position: 'relative', display: 'flex', alignItems: 'center' }}>
                  <input
                    type="text"
                    value={busqProducto}
                    onChange={(e) => setBusqProducto(e.target.value)}
                    onKeyDown={(e) => {
                      if (e.key === 'Escape' && busqProducto) {
                        e.stopPropagation();
                        setBusqProducto('');
                      }
                    }}
                    placeholder="🔍 Escribir nombre, código o código de barras para buscar y tildar..."
                    style={{ ...inputSt, paddingRight: busqProducto ? '28px' : '9px' }}
                  />
                  {busqProducto && (
                    <button
                      type="button"
                      onClick={() => setBusqProducto('')}
                      title="Limpiar búsqueda (Esc)"
                      style={{
                        position: 'absolute',
                        right: '5px',
                        background: '#334155',
                        color: '#e2e8f0',
                        border: 'none',
                        borderRadius: '4px',
                        width: '20px',
                        height: '20px',
                        lineHeight: '18px',
                        textAlign: 'center',
                        cursor: 'pointer',
                        fontSize: '0.72rem',
                        fontWeight: 'bold',
                        padding: 0
                      }}
                    >
                      ✕
                    </button>
                  )}
                </div>
                <select value={catFiltro} onChange={(e) => setCatFiltro(e.target.value)} style={inputSt}>
                  <option value="">Todas las categorías</option>
                  {categorias.map((c) => (
                    <option key={c.idCategoria} value={c.idCategoria}>{c.nombre || c.nombreCategoria}</option>
                  ))}
                </select>
              </div>

              <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', flexWrap: 'wrap', gap: '6px', marginBottom: '6px', fontSize: '0.73rem', color: '#94a3b8' }}>
                <span>
                  Mostrando <b style={{ color: '#e2e8f0' }}>{listaVisibleTab.length}</b> · Seleccionados: <b style={{ color: '#38bdf8' }}>{productosSeleccionadosList.length}</b>
                </span>
                {buscandoEnCatalogoDesdeSeleccionados && (
                  <span style={{ background: 'rgba(56, 189, 248, 0.14)', color: '#7dd3fc', border: '1px solid rgba(56, 189, 248, 0.35)', borderRadius: '5px', padding: '2px 7px', fontWeight: 600 }}>
                    Mostrando coincidencias del catálogo — Tildados: {productosSeleccionadosList.length}
                  </span>
                )}
              </div>

              {/* Herramientas de lote y copias */}
              <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', flexWrap: 'wrap', gap: '6px', marginBottom: '8px', fontSize: '0.76rem' }}>
                <div style={{ display: 'flex', gap: '6px', flexWrap: 'wrap' }}>
                  <button type="button" onClick={() => marcarLista(listaVisibleTab)} style={{ background: '#059669', color: '#fff', border: 'none', borderRadius: '5px', padding: '4px 8px', cursor: 'pointer', fontWeight: 'bold' }}>
                    ☑ Marcar visibles ({listaVisibleTab.length})
                  </button>
                  {tabAlcance === 'RECIENTES' && productosRecientes.length > 0 && (
                    <button type="button" onClick={() => marcarLista(productosRecientes)} style={{ background: '#7c3aed', color: '#fff', border: 'none', borderRadius: '5px', padding: '4px 8px', cursor: 'pointer', fontWeight: 'bold' }}>
                      ✨ Marcar todos estos
                    </button>
                  )}
                  <button type="button" onClick={desmarcarTodos} style={{ background: '#475569', color: '#fff', border: 'none', borderRadius: '5px', padding: '4px 8px', cursor: 'pointer' }}>
                    ✕ Desmarcar todos
                  </button>
                </div>

                <div style={{ display: 'flex', gap: '4px', alignItems: 'center' }}>
                  <span style={{ color: '#94a3b8' }}>Copias:</span>
                  <button
                    type="button"
                    onClick={() => aplicarModoCopias('UNO')}
                    style={{ background: modoCopias === 'UNO' ? '#0284c7' : '#1e293b', color: '#fff', border: '1px solid #334155', borderRadius: '5px', padding: '3px 8px', cursor: 'pointer' }}
                  >
                    1 por ítem
                  </button>
                  <button
                    type="button"
                    onClick={() => aplicarModoCopias('STOCK')}
                    style={{ background: modoCopias === 'STOCK' ? '#0284c7' : '#1e293b', color: '#fff', border: '1px solid #334155', borderRadius: '5px', padding: '3px 8px', cursor: 'pointer' }}
                  >
                    Igual al stock
                  </button>
                </div>
              </div>

              {productosSinPrecio.length > 0 && (
                <div style={{ background: '#451a03', border: '1px solid #d97706', borderRadius: '6px', padding: '7px 10px', marginBottom: '8px', fontSize: '0.75rem', color: '#fde68a', display: 'flex', justifyContent: 'space-between', alignItems: 'center', gap: '8px', flexWrap: 'wrap' }}>
                  <span>
                    ⚠️ <b>{productosSinPrecio.length}</b> producto(s) elegido(s) tienen <b>$0.00</b> en la(s) lista(s) seleccionada(s).
                  </span>
                  <label style={{ display: 'flex', alignItems: 'center', gap: '5px', cursor: 'pointer', fontWeight: 'bold' }}>
                    <input
                      type="checkbox"
                      checked={config.omitirSinPrecio}
                      onChange={(e) => setConfig({ ...config, omitirSinPrecio: e.target.checked })}
                    />
                    Omitir automáticamente
                  </label>
                </div>
              )}

              {/* Lista interactiva de productos */}
              <div style={{ flex: 1, minHeight: '240px', maxHeight: '360px', overflowY: 'auto', border: '1px solid #334155', borderRadius: '7px', background: '#1e293b' }}>
                <table style={{ width: '100%', borderCollapse: 'collapse', fontSize: '0.77rem' }}>
                  <thead style={{ position: 'sticky', top: 0, background: '#0f172a', zIndex: 2 }}>
                    <tr style={{ color: '#93c5fd', textAlign: 'left', borderBottom: '1px solid #334155' }}>
                      <th style={{ padding: '6px', width: '28px', textAlign: 'center' }}>✓</th>
                      <th style={{ padding: '6px' }}>Producto</th>
                      <th style={{ padding: '6px', textAlign: 'right' }}>P1 / P2 / P3 ($)</th>
                      <th style={{ padding: '6px', textAlign: 'center', width: '74px' }}>Copias</th>
                    </tr>
                  </thead>
                  <tbody>
                    {listaVisibleTab.length === 0 ? (
                      <tr>
                        <td colSpan={4} style={{ padding: '24px', textAlign: 'center', color: '#94a3b8' }}>
                          {tabAlcance === 'RECIENTES'
                            ? 'No hay productos con fecha de adquisición en los últimos 7 días.'
                            : 'No hay productos para mostrar en esta pestaña.'}
                        </td>
                      </tr>
                    ) : listaVisibleTab.map((p) => {
                      const checked = Boolean(seleccionMap[p.codigoProd]);
                      const u = extraerLista(p.unidadesDeVenta)[0] || {};
                      const p1 = Number(u.precioMonedaBase ?? 0);
                      const p2 = Number(u.precio2MonedaBase ?? 0);
                      const p3 = Number(u.precio3MonedaBase ?? 0);
                      const copiasVal = obtenerCopias(p);
                      return (
                        <tr key={p.codigoProd} style={{ borderBottom: '1px solid #334155', background: checked ? 'rgba(37, 99, 235, 0.14)' : 'transparent' }}>
                          <td style={{ padding: '5px 6px', textAlign: 'center' }}>
                            <input type="checkbox" checked={checked} onChange={() => toggleProducto(p.codigoProd)} />
                          </td>
                          <td style={{ padding: '5px 6px', cursor: 'pointer' }} onClick={() => toggleProducto(p.codigoProd)}>
                            <div style={{ fontWeight: 'bold' }}>{p.descripcion}</div>
                            <div style={{ fontSize: '0.69rem', color: '#94a3b8' }}>
                              <code>{p.codigoProd}</code> · Stock: {Number(p.stockActual || 0)}
                            </div>
                          </td>
                          <td style={{ padding: '5px 6px', textAlign: 'right', whiteSpace: 'nowrap', fontSize: '0.73rem' }}>
                            <b style={{ color: '#34d399' }}>${p1.toFixed(2)}</b> / ${p2.toFixed(2)} / ${p3.toFixed(2)}
                          </td>
                          <td style={{ padding: '5px 6px', textAlign: 'center' }}>
                            {checked ? (
                              <input
                                type="number"
                                min="1"
                                max="500"
                                value={copiasVal}
                                onChange={(e) => setCopiasMap((prev) => ({ ...prev, [p.codigoProd]: Math.max(1, parseInt(e.target.value || '1', 10) || 1) }))}
                                style={{ ...inputSt, width: '60px', padding: '3px 5px', textAlign: 'center' }}
                              />
                            ) : (
                              <span style={{ color: '#64748b' }}>—</span>
                            )}
                          </td>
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
          <div style={{ fontSize: '0.82rem' }}>
            Productos elegidos: <b style={{ color: '#38bdf8' }}>{productosSeleccionadosList.length}</b>
            {' · '}
            Total etiquetas a generar: <b style={{ color: '#34d399' }}>{etiquetasExpandidas.length}</b>
            {msgEstado && <span style={{ marginLeft: '12px', color: msgEstado.startsWith('❌') ? '#f87171' : '#fde68a' }}>{msgEstado}</span>}
          </div>
          <div style={{ display: 'flex', gap: '8px' }}>
            <button type="button" onClick={onCerrar} style={{ background: '#475569', color: '#fff', border: 'none', borderRadius: '8px', padding: '9px 14px', cursor: 'pointer', fontWeight: 'bold' }}>
              Cerrar
            </button>
            <button
              type="button"
              disabled={etiquetasExpandidas.length === 0}
              onClick={ejecutarPdf}
              style={{
                background: '#0284c7', color: '#fff', border: 'none', borderRadius: '8px', padding: '9px 16px',
                cursor: etiquetasExpandidas.length > 0 ? 'pointer' : 'not-allowed', fontWeight: 'bold',
                opacity: etiquetasExpandidas.length > 0 ? 1 : 0.5
              }}
            >
              📄 Descargar PDF
            </button>
            <button
              type="button"
              disabled={etiquetasExpandidas.length === 0}
              onClick={ejecutarImpresion}
              style={{
                background: '#059669', color: '#fff', border: 'none', borderRadius: '8px', padding: '9px 18px',
                cursor: etiquetasExpandidas.length > 0 ? 'pointer' : 'not-allowed', fontWeight: 'bold',
                opacity: etiquetasExpandidas.length > 0 ? 1 : 0.5
              }}
            >
              🖨️ Imprimir Etiquetas ({etiquetasExpandidas.length})
            </button>
          </div>
        </div>
      </div>
    </div>
  );
}
