import React, { useState, useEffect, useContext, useCallback, useMemo } from 'react';
import { ConfigContext, normalizarRol } from '../Context/ConfigContext';
import { CATALOGO_UNECE_COMUN, calcularPrecioDesdeCosto, calcularPvpLinea, baseDesdePvpUsd } from '../Utils/posCore';
import ModalImportarProductosCsv from './Productos/ModalImportarProductosCsv';
import ModalEtiquetasProductos from './Productos/ModalEtiquetasProductos';
import ModalReporteProductos from './Productos/ModalReporteProductos';

const ROLES_EDICION = ['adminempresa', 'almacencompras', 'administradorsistema', 'superadmin', 'administrador', 'comprador', 'almacen'];

const NATURALEZAS = [
  { valor: 'PRODUCTO', etiqueta: 'Producto / Farmacia', color: '#0ea5e9' },
  { valor: 'SERVICIO', etiqueta: 'Servicio Médico', color: '#8b5cf6' },
  { valor: 'HONORARIO', etiqueta: 'Honorario Médico', color: '#ec4899' },
  { valor: 'HOSPEDAJE', etiqueta: 'Hospitalización', color: '#14b8a6' },
  { valor: 'COMIDA', etiqueta: 'Alimentación', color: '#f59e0b' }
];

const CATEGORIAS_FISCALES_CLINICA = [
  { valor: 'IMG_LAB', etiqueta: 'Imagenología / Laboratorio (Exento)' },
  { valor: 'ATENCION_CLINICA', etiqueta: 'Atención Clínica / Enfermería / Insumos Inherentes (Exento)' },
  { valor: 'MEDICAMENTOS', etiqueta: 'Medicamentos (Exento)' },
  { valor: 'HOSPEDAJE', etiqueta: 'Hospitalización / Habitación (Exento)' },
  { valor: 'COMIDA', etiqueta: 'Alimentación / Dietas' },
  { valor: 'HONORARIOS_TERCEROS', etiqueta: 'Honorarios Médicos Terceros Art. 10 LIVA (Exento)' },
  { valor: 'GRAVADOS_OTROS', etiqueta: 'Bienes / Servicios Gravados (IVA 16%)' }
];

const sugerirClasificacionFiscal = (naturaleza, idTasaIvaVal, tasasLista = []) => {
  const nat = String(naturaleza || 'PRODUCTO').toUpperCase();
  const tasaObj = tasasLista.find((t) => String(t.idTasaIVA) === String(idTasaIvaVal));
  const pctIva = Number(tasaObj?.porcentaje ?? 0);

  if (nat === 'HONORARIO') return { categoriaFiscalClinica: 'HONORARIOS_TERCEROS', esInsumoDescartable: false };
  if (nat === 'HOSPEDAJE') return { categoriaFiscalClinica: 'HOSPEDAJE', esInsumoDescartable: false };
  if (nat === 'COMIDA') return { categoriaFiscalClinica: 'COMIDA', esInsumoDescartable: false };
  if (pctIva > 0) return { categoriaFiscalClinica: 'GRAVADOS_OTROS', esInsumoDescartable: false };
  if (nat === 'PRODUCTO') return { categoriaFiscalClinica: 'ATENCION_CLINICA', esInsumoDescartable: true };
  return { categoriaFiscalClinica: 'ATENCION_CLINICA', esInsumoDescartable: false };
};

const round2 = (v) => Math.round((Number(v) || 0) * 100) / 100;
const round4 = (v) => Math.round((Number(v) || 0) * 10000) / 10000;

const fmt = (v, dec = 2) => Number(v ?? 0).toLocaleString('es-VE', {
  minimumFractionDigits: dec,
  maximumFractionDigits: dec
});

const cardStyle = {
  background: '#1e293b',
  border: '1px solid #334155',
  borderRadius: '12px',
  padding: '16px 20px',
  marginBottom: '18px'
};

const inputStyle = {
  background: '#0f172a',
  color: '#f8fafc',
  border: '1px solid #475569',
  borderRadius: '8px',
  padding: '8px 10px',
  fontSize: '0.85rem',
  width: '100%',
  boxSizing: 'border-box'
};

const labelStyle = {
  display: 'block',
  fontSize: '0.74rem',
  fontWeight: 'bold',
  color: '#94a3b8',
  marginBottom: '4px'
};

const thStyle = {
  padding: '10px 9px',
  textAlign: 'left',
  fontWeight: 'bold',
  color: '#93c5fd',
  whiteSpace: 'nowrap',
  borderBottom: '1px solid #334155'
};

const tdStyle = {
  padding: '9px',
  borderTop: '1px solid #1f2937',
  verticalAlign: 'middle',
  color: '#e2e8f0'
};

const Productos = () => {
  const { API_URL, tasa, empresaActiva, rolEnEmpresaActiva, user } = useContext(ConfigContext);

  const empresaId = Number(empresaActiva?.id ?? 0);
  const tasaCambio = Number(tasa) || 0;
  const perfilEmpresa = String(empresaActiva?.tipoPerfil || 'CONTABLE').toUpperCase();
  const formatoEmisionEmpresa = String(empresaActiva?.formatoEmision || 'FORMA_LIBRE').toUpperCase();
  const habilitarModuloLicores = perfilEmpresa === 'ERP_COMERCIAL' && Boolean(empresaActiva?.habilitarModuloLicores);
  const mostrarDescripcionCorta = perfilEmpresa === 'ERP_COMERCIAL' || formatoEmisionEmpresa === 'MAQUINA_FISCAL';
  const rolUsuario = normalizarRol(rolEnEmpresaActiva || user?.rol).toLowerCase();
  const puedeEditar = ROLES_EDICION.includes(rolUsuario);

  const getAuthHeaders = useCallback(() => ({
    'Content-Type': 'application/json',
    'Authorization': `Bearer ${localStorage.getItem('token')}`
  }), []);

  const [productos, setProductos] = useState([]);
  const [loading, setLoading] = useState(true);
  const [tasasIva, setTasasIva] = useState([]);
  const [categorias, setCategorias] = useState([]);
  const [unidadesMedida, setUnidadesMedida] = useState([]);
  const [conceptosOperacionales, setConceptosOperacionales] = useState([]);

  // Filtros y vista
  const [vista, setVista] = useState('catalogo'); // 'catalogo' | 'precios'
  const [busqueda, setBusqueda] = useState('');
  const [filtroNaturaleza, setFiltroNaturaleza] = useState('TODAS');
  const [filtroCategoria, setFiltroCategoria] = useState('');

  // Modal CRUD Producto
  const [guardando, setGuardando] = useState(false);
  const [modalAbierto, setModalAbierto] = useState(false);
  const [errorModal, setErrorModal] = useState('');
  const [pvpDrafts, setPvpDrafts] = useState({});
  const [modalCategoriasOpen, setModalCategoriasOpen] = useState(false);
  const [categoriaForm, setCategoriaForm] = useState({
    idCategoria: 0,
    nombreCategoria: '',
    porcentajeMargen: 0,
    modoImpresionFiscal: 'AGRUPADO_CATEGORIA',
    etiquetaFiscalResumen: '',
    categoriaPadreFiscalId: '',
    esInsumoDescartable: false
  });
  const [loadingCategoria, setLoadingCategoria] = useState(false);

  const [modalUnidadesOpen, setModalUnidadesOpen] = useState(false);
  const [unidadForm, setUnidadForm] = useState({ idUnidad: 0, nombreUnidad: '', codigoUnece: 'NIU' });
  const [loadingUnidad, setLoadingUnidad] = useState(false);
  const [modalImportarOpen, setModalImportarOpen] = useState(false);

  // Etiquetas de precios / selección persistente
  const [codigosSeleccionadosEtiquetas, setCodigosSeleccionadosEtiquetas] = useState([]);
  const [modalEtiquetasOpen, setModalEtiquetasOpen] = useState(false);
  const [codigosParaModalEtiquetas, setCodigosParaModalEtiquetas] = useState([]);
  const [ultimoProductoCreado, setUltimoProductoCreado] = useState(null);
  const [modalReporteOpen, setModalReporteOpen] = useState(false);
  const [autoProponerMargenEmpresa, setAutoProponerMargenEmpresa] = useState(false);

  const margenEmp1 = empresaActiva?.margenPrecio1Defecto;
  const margenEmp2 = empresaActiva?.margenPrecio2Defecto;
  const margenEmp3 = empresaActiva?.margenPrecio3Defecto;
  const metodoMargenEmp = empresaActiva?.metodoCalculoMargen || 'SOBRE_COSTO';
  const tieneMargenesEmpresa = margenEmp1 != null || margenEmp2 != null || margenEmp3 != null;

  // Cambio masivo de precios
  const [preciosEditados, setPreciosEditados] = useState({}); // { [idProductoUnidad]: { precio1, precio2, precio3 } }
  const [seleccionMasiva, setSeleccionMasiva] = useState({}); // { [idProductoUnidad]: true }
  const [listasAjuste, setListasAjuste] = useState({ p1: true, p2: true, p3: true });
  const [porcentajeMasivo, setPorcentajeMasivo] = useState('');
  const [guardandoMasivo, setGuardandoMasivo] = useState(false);

  const crearFormVacio = useCallback((tasasDisponibles = tasasIva) => ({
    codigoProd: '',
    descripcion: '',
    idTasaIVA: tasasDisponibles[0]?.idTasaIVA ?? '',
    idCategoria: '',
    idUnidad: '',
    nombreUnidad: '',
    tipoArt: 'Bien',
    costoUnitarioBase: 0,
    stockMinimo: 0,
    codigoBarras: '',
    manejaImpuestoLicor: false,
    impuestoLicorPorcentaje: 0,
    permiteDesglose: false,
    unidades: [],
    isNew: true,
    naturalezaItem: 'PRODUCTO',
    controlaInventario: true,
    conceptoOperacionalId: '',
    costoServicioBase: 0,
    porcentajeMargenDefecto: 0,
    categoriaFiscalClinica: 'ATENCION_CLINICA',
    esInsumoDescartable: true,
    sujetoRetencionIslr: '',
    descripcionCorta: '',
    capacidadLitros: '',
    unidadCapacidad: 'ML',
    gradosAlcohol: '',
    origenEspecie: ''
  }), [tasasIva]);

  const [productoForm, setProductoForm] = useState(() => crearFormVacio([]));

  const extraerLista = (data) => (Array.isArray(data) ? data : (data?.$values || []));

  const cargarProductos = useCallback(async () => {
    if (empresaId <= 0) return;
    try {
      setLoading(true);
      const res = await fetch(`${API_URL}/Productos?empresaId=${empresaId}`, { headers: getAuthHeaders() });
      if (res.ok) {
        setProductos(extraerLista(await res.json()));
      }
    } catch (error) {
      console.error('Error al cargar productos:', error);
    } finally {
      setLoading(false);
    }
  }, [API_URL, empresaId, getAuthHeaders]);

  const cargarUnidadesMedida = useCallback(async () => {
    if (empresaId <= 0) return;
    try {
      const res = await fetch(`${API_URL}/UnidadesMedida?empresaId=${empresaId}`, { headers: getAuthHeaders() });
      if (res.ok) setUnidadesMedida(extraerLista(await res.json()));
    } catch (error) {
      console.error('Error cargando unidades de medida:', error);
    }
  }, [API_URL, empresaId, getAuthHeaders]);

  const cargarCategorias = useCallback(async () => {
    if (empresaId <= 0) return;
    try {
      const res = await fetch(`${API_URL}/Categorias?empresaId=${empresaId}`, { headers: getAuthHeaders() });
      if (res.ok) setCategorias(extraerLista(await res.json()));
    } catch (error) {
      console.error('Error cargando categorías:', error);
    }
  }, [API_URL, empresaId, getAuthHeaders]);

  const cargarTasasIva = useCallback(async () => {
    if (empresaId <= 0) return;
    try {
      let res = await fetch(`${API_URL}/TasasIVA?empresaId=${empresaId}`, { headers: getAuthHeaders() });
      if (!res.ok) {
        res = await fetch(`${API_URL}/Productos/TasasIVA`, { headers: getAuthHeaders() });
      }
      if (res.ok) setTasasIva(extraerLista(await res.json()));
    } catch (error) {
      console.error('Error al cargar tasas de IVA:', error);
    }
  }, [API_URL, empresaId, getAuthHeaders]);

  const cargarConceptosOperacionales = useCallback(async () => {
    if (empresaId <= 0) return;
    try {
      const res = await fetch(`${API_URL}/conceptos-operacionales?empresaId=${empresaId}&tipo=VENTA`, {
        headers: getAuthHeaders()
      });
      if (res.ok) setConceptosOperacionales(extraerLista(await res.json()));
    } catch (error) {
      console.error('Error cargando conceptos operacionales:', error);
    }
  }, [API_URL, empresaId, getAuthHeaders]);

  useEffect(() => {
    if (empresaId <= 0) return;
    setPreciosEditados({});
    setSeleccionMasiva({});
    Promise.all([
      cargarProductos(),
      cargarTasasIva(),
      cargarUnidadesMedida(),
      cargarCategorias(),
      cargarConceptosOperacionales()
    ]);
  }, [empresaId, cargarProductos, cargarTasasIva, cargarUnidadesMedida, cargarCategorias, cargarConceptosOperacionales]);

  const guardarUnidadCatalogo = async () => {
    if (!puedeEditar) return;
    if (!unidadForm.nombreUnidad.trim()) return alert('⚠️ Escriba un nombre para la unidad.');

    try {
      setLoadingUnidad(true);
      const metodo = unidadForm.idUnidad === 0 ? 'POST' : 'PUT';
      const url = unidadForm.idUnidad === 0
        ? `${API_URL}/UnidadesMedida?empresaId=${empresaId}`
        : `${API_URL}/UnidadesMedida/${unidadForm.idUnidad}?empresaId=${empresaId}`;

      const res = await fetch(url, {
        method: metodo,
        headers: getAuthHeaders(),
        body: JSON.stringify({
          idUnidad: unidadForm.idUnidad,
          nombreUnidad: unidadForm.nombreUnidad.trim().toUpperCase(),
          codigoUnece: String(unidadForm.codigoUnece || 'NIU').trim().toUpperCase().slice(0, 5)
        })
      });

      if (res.ok) {
        await cargarUnidadesMedida();
        setUnidadForm({ idUnidad: 0, nombreUnidad: '', codigoUnece: 'NIU' });
        if (unidadForm.idUnidad !== 0) alert('✅ Unidad actualizada.');
      } else {
        const txt = await res.text();
        alert(`❌ Error al guardar unidad: ${txt}`);
      }
    } catch {
      alert('❌ Error de conexión.');
    } finally {
      setLoadingUnidad(false);
    }
  };

  const borrarUnidadCatalogo = async (id) => {
    if (!puedeEditar || !window.confirm('¿Seguro de eliminar esta unidad del sistema?')) return;
    try {
      const res = await fetch(`${API_URL}/UnidadesMedida/${id}?empresaId=${empresaId}`, {
        method: 'DELETE',
        headers: getAuthHeaders()
      });
      if (res.ok) {
        await cargarUnidadesMedida();
      } else {
        alert('⚠️ No se puede eliminar (probablemente esté en uso en algún producto).');
      }
    } catch (e) {
      console.error(e);
    }
  };

  const editarUnidadCatalogo = (u) => {
    setUnidadForm({
      idUnidad: u.idUnidad || u.IdUnidad,
      nombreUnidad: u.nombreUnidad || u.nombre || u.NombreUnidad || '',
      codigoUnece: u.codigoUnece || u.CodigoUnece || 'NIU'
    });
  };

  const guardarCategoriaCatalogo = async () => {
    if (!puedeEditar) return;
    if (!categoriaForm.nombreCategoria.trim()) return alert('⚠️ Escriba un nombre para la categoría.');

    try {
      setLoadingCategoria(true);
      const metodo = categoriaForm.idCategoria === 0 ? 'POST' : 'PUT';
      const url = categoriaForm.idCategoria === 0
        ? `${API_URL}/Categorias`
        : `${API_URL}/Categorias/${categoriaForm.idCategoria}`;

      const res = await fetch(url, {
        method: metodo,
        headers: getAuthHeaders(),
        body: JSON.stringify({
          idCategoria: categoriaForm.idCategoria,
          empresaId,
          nombre: categoriaForm.nombreCategoria.trim().toUpperCase(),
          porcentajeMargen: Number(categoriaForm.porcentajeMargen || 0),
          modoImpresionFiscal: categoriaForm.modoImpresionFiscal || 'AGRUPADO_CATEGORIA',
          etiquetaFiscalResumen: categoriaForm.etiquetaFiscalResumen.trim() || null,
          categoriaPadreFiscalId: categoriaForm.categoriaPadreFiscalId ? Number(categoriaForm.categoriaPadreFiscalId) : null,
          esInsumoDescartable: Boolean(categoriaForm.esInsumoDescartable || categoriaForm.modoImpresionFiscal === 'INTEGRADO_A_SERVICIO')
        })
      });

      if (res.ok) {
        await cargarCategorias();
        setCategoriaForm({
          idCategoria: 0,
          nombreCategoria: '',
          porcentajeMargen: 0,
          modoImpresionFiscal: 'AGRUPADO_CATEGORIA',
          etiquetaFiscalResumen: '',
          categoriaPadreFiscalId: '',
          esInsumoDescartable: false
        });
      } else {
        const txt = await res.text();
        alert(`❌ Error al guardar categoría: ${txt}`);
      }
    } catch {
      alert('❌ Error de conexión.');
    } finally {
      setLoadingCategoria(false);
    }
  };

  const borrarCategoriaCatalogo = async (id) => {
    if (!puedeEditar || !window.confirm('¿Seguro de eliminar esta categoría?')) return;
    try {
      const res = await fetch(`${API_URL}/Categorias/${id}`, { method: 'DELETE', headers: getAuthHeaders() });
      if (res.ok) {
        await cargarCategorias();
      } else {
        alert('⚠️ No se puede eliminar (probablemente esté en uso).');
      }
    } catch (e) {
      console.error(e);
    }
  };

  const editarCategoriaCatalogo = (cat) => {
    setCategoriaForm({
      idCategoria: cat.idCategoria,
      nombreCategoria: cat.nombreCategoria || cat.nombre || '',
      porcentajeMargen: cat.porcentajeMargen ?? 0,
      modoImpresionFiscal: cat.modoImpresionFiscal || 'AGRUPADO_CATEGORIA',
      etiquetaFiscalResumen: cat.etiquetaFiscalResumen || '',
      categoriaPadreFiscalId: cat.categoriaPadreFiscalId ? String(cat.categoriaPadreFiscalId) : '',
      esInsumoDescartable: Boolean(cat.esInsumoDescartable)
    });
  };

  const abrirNuevo = () => {
    if (!puedeEditar) return;
    const form = crearFormVacio(tasasIva);
    const unidadDefault = unidadesMedida[0];
    if (unidadDefault) {
      form.idUnidad = unidadDefault.idUnidad || unidadDefault.IdUnidad;
      form.nombreUnidad = (unidadDefault.nombreUnidad || unidadDefault.nombre || '').toUpperCase();
      form.unidades = [{
        idProductoUnidad: 0,
        idUnidad: form.idUnidad,
        nombreUnidad: form.nombreUnidad,
        CodigoBarras: '',
        cantidadEquivalente: 1,
        precio1: 0,
        precio2: 0,
        precio3: 0
      }];
    }
    setErrorModal('');
    setProductoForm(form);
    setModalAbierto(true);
  };

  const abrirEditar = (p) => {
    const listaUnidades = extraerLista(p.unidadesDeVenta);
    const unidadPrincipal = listaUnidades[0] || {};
    const naturaleza = p.naturalezaItem
      || p.NaturalezaItem
      || (p.esServicio || p.tipoArt === 'Servicio' ? 'SERVICIO' : 'PRODUCTO');

    setErrorModal('');
    setProductoForm({
      codigoProd: p.codigoProd,
      descripcion: p.descripcion || '',
      idTasaIVA: p.idTasaIVA ?? tasasIva[0]?.idTasaIVA ?? '',
      idCategoria: p.idCategoria ?? '',
      idUnidad: unidadPrincipal.idUnidad || unidadPrincipal.IdUnidad || '',
      nombreUnidad: unidadPrincipal.nombreUnidad || unidadPrincipal.NombreUnidad || '',
      tipoArt: naturaleza === 'PRODUCTO' ? 'Bien' : 'Servicio',
      costoUnitarioBase: Number(p.costoUnitarioBase ?? p.CostoUnitarioBase ?? 0),
      stockMinimo: p.stockMinimo ?? 0,
      codigoBarras: p.codigoBarras || '',
      manejaImpuestoLicor: Boolean(p.manejaImpuestoLicor),
      impuestoLicorPorcentaje: p.impuestoLicorPorcentaje || 0,
      permiteDesglose: Boolean(p.permiteDesglose),
      naturalezaItem: naturaleza,
      controlaInventario: p.controlaInventario ?? (naturaleza === 'PRODUCTO'),
      conceptoOperacionalId: p.conceptoOperacionalId ?? p.ConceptoOperacionalId ?? '',
      costoServicioBase: Number(p.costoServicioBase ?? p.CostoServicioBase ?? 0),
      porcentajeMargenDefecto: Number(p.porcentajeMargenDefecto ?? p.PorcentajeMargenDefecto ?? 0),
      categoriaFiscalClinica: p.categoriaFiscalClinica
        || p.CategoriaFiscalClinica
        || sugerirClasificacionFiscal(naturaleza, p.idTasaIVA ?? tasasIva[0]?.idTasaIVA, tasasIva).categoriaFiscalClinica,
      esInsumoDescartable: Boolean(p.esInsumoDescartable ?? p.EsInsumoDescartable),
      sujetoRetencionIslr: (p.sujetoRetencionIslr ?? p.SujetoRetencionIslr) === true
        ? 'true'
        : ((p.sujetoRetencionIslr ?? p.SujetoRetencionIslr) === false ? 'false' : ''),
      descripcionCorta: p.descripcionCorta ?? p.DescripcionCorta ?? '',
      capacidadLitros: p.capacidadLitros ?? p.CapacidadLitros ?? '',
      unidadCapacidad: p.unidadCapacidad ?? p.UnidadCapacidad ?? 'ML',
      gradosAlcohol: p.gradosAlcohol ?? p.GradosAlcohol ?? '',
      origenEspecie: p.origenEspecie ?? p.OrigenEspecie ?? '',
      isNew: false,
      unidades: listaUnidades.map((u) => ({
        idProductoUnidad: u.idProductoUnidad,
        idUnidad: u.idUnidad || u.IdUnidad,
        nombreUnidad: u.nombreUnidad || u.NombreUnidad || '',
        CodigoBarras: u.CodigoBarras || u.codigoBarras || '',
        cantidadEquivalente: u.cantidadEquivalente ?? 1,
        precio1: round4(u.precioMonedaBase ?? u.PrecioMonedaBase ?? 0),
        precio2: round4(u.precio2MonedaBase ?? u.Precio2MonedaBase ?? 0),
        precio3: round4(u.precio3MonedaBase ?? u.Precio3MonedaBase ?? 0)
      }))
    });
    setPvpDrafts({});
    setModalAbierto(true);
  };

  const aplicarMargenesEmpresaAUnidad = (u, costoBaseVal) => {
    const eq = Number(u.cantidadEquivalente || 1);
    const np1 = calcularPrecioDesdeCosto(costoBaseVal, eq, margenEmp1, metodoMargenEmp);
    const np2 = calcularPrecioDesdeCosto(costoBaseVal, eq, margenEmp2, metodoMargenEmp);
    const np3 = calcularPrecioDesdeCosto(costoBaseVal, eq, margenEmp3, metodoMargenEmp);
    return {
      ...u,
      precio1: np1 !== null ? np1 : u.precio1,
      precio2: np2 !== null ? np2 : u.precio2,
      precio3: np3 !== null ? np3 : u.precio3
    };
  };

  const proponerPreciosEmpresaAUnidades = () => {
    const costo = Number(productoForm.costoUnitarioBase || 0);
    if (costo <= 0) {
      alert('⚠️ Indique primero el Costo Base ($) del ítem para proponer precios.');
      return;
    }
    if (!tieneMargenesEmpresa) {
      alert('⚠️ Configure al menos un % de margen en Configuración de Empresa → Márgenes Sugeridos.');
      return;
    }
    setProductoForm((prev) => ({
      ...prev,
      unidades: prev.unidades.map((u) => aplicarMargenesEmpresaAUnidad(u, costo))
    }));
  };

  const agregarUnidadVenta = () => {
    const unidadDefault = unidadesMedida[0] || { idUnidad: '', nombreUnidad: '' };
    const precioSugeridoComida = productoForm.naturalezaItem === 'COMIDA'
      ? round2(Number(productoForm.costoServicioBase || 0) * (1 + Number(productoForm.porcentajeMargenDefecto || 0) / 100))
      : 0;
    let nuevaUnidad = {
      idProductoUnidad: 0,
      idUnidad: unidadDefault.idUnidad || unidadDefault.IdUnidad || '',
      nombreUnidad: (unidadDefault.nombreUnidad || unidadDefault.nombre || '').toUpperCase(),
      CodigoBarras: '',
      cantidadEquivalente: 1,
      precio1: precioSugeridoComida,
      precio2: 0,
      precio3: 0
    };
    if (autoProponerMargenEmpresa && tieneMargenesEmpresa && Number(productoForm.costoUnitarioBase || 0) > 0 && productoForm.naturalezaItem !== 'COMIDA') {
      nuevaUnidad = aplicarMargenesEmpresaAUnidad(nuevaUnidad, Number(productoForm.costoUnitarioBase));
    }
    setProductoForm((prev) => ({
      ...prev,
      unidades: [
        ...prev.unidades,
        nuevaUnidad
      ]
    }));
  };

  const handleUnidadChange = (index, campo, valor) => {
    setProductoForm((prev) => {
      const nuevasUnidades = [...prev.unidades];
      let valorFinal = valor;
      if (campo === 'cantidadEquivalente' || campo.startsWith('precio') || campo === 'idUnidad') {
        valorFinal = valor === '' ? '' : parseFloat(valor);
      }
      nuevasUnidades[index] = { ...nuevasUnidades[index], [campo]: valorFinal };
      return { ...prev, unidades: nuevasUnidades };
    });
  };

  const eliminarUnidadVenta = (index) => {
    if (!window.confirm('¿Eliminar esta presentación del ítem?')) return;
    setProductoForm((prev) => ({
      ...prev,
      unidades: prev.unidades.filter((_, i) => i !== index)
    }));
  };

  const actualizarCostoMargenComida = (campo, valor) => {
    const numVal = valor === '' ? 0 : parseFloat(valor) || 0;
    setProductoForm((prev) => {
      const costo = campo === 'costoServicioBase' ? numVal : Number(prev.costoServicioBase || 0);
      const margen = campo === 'porcentajeMargenDefecto' ? numVal : Number(prev.porcentajeMargenDefecto || 0);
      const precioCalculado = round2(costo * (1 + margen / 100));
      const nuevasUnidades = [...prev.unidades];
      if (nuevasUnidades.length > 0) {
        nuevasUnidades[0] = { ...nuevasUnidades[0], precio1: precioCalculado };
      }
      return { ...prev, [campo]: valor, unidades: nuevasUnidades };
    });
  };

  const aplicarMargenCategoriaAUnidades = () => {
    const cat = categorias.find((c) => Number(c.idCategoria) === Number(productoForm.idCategoria));
    const margen = Number(cat?.porcentajeMargen || 0);
    const costo = Number(productoForm.costoUnitarioBase || 0);
    if (costo <= 0) {
      alert('⚠️ Indique primero el Costo Base ($) del ítem para calcular precios.');
      return;
    }
    setProductoForm((prev) => ({
      ...prev,
      unidades: prev.unidades.map((u) => {
        const equiv = Number(u.cantidadEquivalente || 1);
        const p1 = round2(costo * equiv * (1 + margen / 100));
        return { ...u, precio1: p1 };
      })
    }));
  };

  const extraerMensajeError = (text, status) => {
    if (!text) return `Error HTTP ${status}: el servidor no devolvió detalles.`;
    try {
      const data = JSON.parse(text);
      if (data?.errors && typeof data.errors === 'object') {
        const detalles = Object.entries(data.errors)
          .flatMap(([campo, msgs]) => (Array.isArray(msgs) ? msgs : [msgs]).map((m) => `${campo}: ${m}`))
          .filter(Boolean);
        if (detalles.length > 0) return detalles.join(' | ');
      }
      return data?.message || data?.Message || data?.detail || data?.title || `Error HTTP ${status}: No se pudo guardar.`;
    } catch {
      return text.trim() || `Error HTTP ${status}: No se pudo guardar.`;
    }
  };

  const guardarCambios = async () => {
    if (!puedeEditar) return;
    setErrorModal('');
    const codigo = productoForm.codigoProd.trim().toUpperCase();
    const descripcion = productoForm.descripcion.trim();

    if (!codigo) {
      setErrorModal("El campo 'Código' es obligatorio.");
      return;
    }
    if (codigo.length > 100) {
      setErrorModal("El campo 'Código' no puede superar los 100 caracteres.");
      return;
    }
    if (!descripcion) {
      setErrorModal("El campo 'Descripción Comercial' es obligatorio.");
      return;
    }
    if (descripcion.length > 510) {
      setErrorModal("El campo 'Descripción Comercial' no puede superar los 510 caracteres.");
      return;
    }
    if (!productoForm.idCategoria || String(productoForm.idCategoria) === '0') {
      setErrorModal("Debe seleccionar una 'Categoría' válida.");
      return;
    }
    if (!productoForm.idTasaIVA || String(productoForm.idTasaIVA) === '0') {
      setErrorModal("Debe seleccionar una 'Tasa IVA'.");
      return;
    }
    const tasaSelObj = tasasIva.find((t) => String(t.idTasaIVA) === String(productoForm.idTasaIVA));
    if (Number(tasaSelObj?.porcentaje ?? 0) === 0 && /ADMINISTRATIV/i.test(descripcion)) {
      const okAdminExento = window.confirm(
        `⚠️ Alerta Fiscal (Art. 19 num. 5 LIVA):\n\n` +
        `El ítem "${descripcion}" está configurado como EXENTO (0%), pero los "GASTOS ADMINISTRATIVOS" u otros cargos no asistenciales normalmente deben gravarse al 16% salvo que correspondan a un servicio clínico asistencial específico.\n\n` +
        `¿Confirma guardarlo como EXENTO (0%)? (Pulse Cancelar para cambiar a 16% o renombrar el ítem).`
      );
      if (!okAdminExento) return;
    }
    if (!productoForm.conceptoOperacionalId) {
      setErrorModal("Debe seleccionar un 'Concepto Contable (VENTA)' válido.");
      return;
    }
    if (Number(productoForm.costoUnitarioBase || 0) < 0 || Number(productoForm.stockMinimo || 0) < 0) {
      setErrorModal("El 'Costo Base' y el 'Stock Mínimo' no pueden ser negativos.");
      return;
    }
    if (String(productoForm.descripcionCorta || '').trim().length > 36) {
      setErrorModal("La 'Descripción Corta Ticket' no puede superar 36 caracteres.");
      return;
    }
    if (!productoForm.unidades || productoForm.unidades.length === 0) {
      setErrorModal('Debe agregar al menos una presentación de venta y precio.');
      return;
    }
    const presSinUnidad = productoForm.unidades.findIndex((u) => !u.idUnidad);
    if (presSinUnidad >= 0) {
      setErrorModal(`Seleccione la 'Presentación / Unidad' en la fila #${presSinUnidad + 1}.`);
      return;
    }
    const presEquivInvalida = productoForm.unidades.findIndex((u) => !(parseFloat(u.cantidadEquivalente) > 0));
    if (presEquivInvalida >= 0) {
      setErrorModal(`La equivalencia ('Equiv.') en la fila #${presEquivInvalida + 1} debe ser mayor a 0.`);
      return;
    }

    try {
      setGuardando(true);
      const payload = {
        codigoProd: codigo,
        descripcion,
        tipoArt: productoForm.tipoArt || 'Bien',
        idCategoria: parseInt(productoForm.idCategoria, 10),
        idTasaIVA: parseInt(productoForm.idTasaIVA, 10),
        costoUnitarioBase: parseFloat(productoForm.costoUnitarioBase || 0),
        stockMinimo: parseFloat(productoForm.stockMinimo || 0),
        codigoBarras: productoForm.codigoBarras.trim() || null,
        manejaImpuestoLicor: Boolean(productoForm.manejaImpuestoLicor),
        impuestoLicorPorcentaje: parseFloat(productoForm.impuestoLicorPorcentaje || 0),
        permiteDesglose: Boolean(productoForm.permiteDesglose),
        empresaId,
        naturalezaItem: productoForm.naturalezaItem || 'PRODUCTO',
        controlaInventario: (productoForm.naturalezaItem || 'PRODUCTO') === 'PRODUCTO',
        conceptoOperacionalId: productoForm.conceptoOperacionalId ? parseInt(productoForm.conceptoOperacionalId, 10) : null,
        costoServicioBase: parseFloat(productoForm.costoServicioBase || 0),
        porcentajeMargenDefecto: parseFloat(productoForm.porcentajeMargenDefecto || 0),
        categoriaFiscalClinica: productoForm.categoriaFiscalClinica || 'ATENCION_CLINICA',
        esInsumoDescartable: Boolean(
          productoForm.categoriaFiscalClinica === 'ATENCION_CLINICA'
          && productoForm.naturalezaItem === 'PRODUCTO'
          && productoForm.esInsumoDescartable
        ),
        sujetoRetencionIslr: productoForm.sujetoRetencionIslr === 'true'
          ? true
          : (productoForm.sujetoRetencionIslr === 'false' ? false : null),
        descripcionCorta: String(productoForm.descripcionCorta || '').trim() || null,
        capacidadLitros: habilitarModuloLicores && productoForm.capacidadLitros !== '' ? parseFloat(productoForm.capacidadLitros) : null,
        unidadCapacidad: habilitarModuloLicores && productoForm.unidadCapacidad ? String(productoForm.unidadCapacidad).trim().toUpperCase() : null,
        gradosAlcohol: habilitarModuloLicores && productoForm.gradosAlcohol !== '' ? parseFloat(productoForm.gradosAlcohol) : null,
        origenEspecie: habilitarModuloLicores && productoForm.origenEspecie ? String(productoForm.origenEspecie).trim().toUpperCase() : null,
        unidades: productoForm.unidades.map((u) => ({
          idProductoUnidad: parseInt(u.idProductoUnidad || 0, 10),
          idUnidad: parseInt(u.idUnidad, 10),
          nombreUnidad: (u.nombreUnidad || u.NombreUnidad || '').toUpperCase(),
          cantidadEquivalente: parseFloat(u.cantidadEquivalente || 1) || 1,
          CodigoBarras: String(u.CodigoBarras || '').trim() || null,
          precio1: round2(u.precio1 || 0),
          precio2: round2(u.precio2 || 0),
          precio3: round2(u.precio3 || 0)
        }))
      };

      const url = productoForm.isNew
        ? `${API_URL}/Productos`
        : `${API_URL}/Productos/ActualizarProductoCompleto`;
      const metodo = productoForm.isNew ? 'POST' : 'PUT';

      const res = await fetch(url, {
        method: metodo,
        headers: getAuthHeaders(),
        body: JSON.stringify(payload)
      });

      const text = await res.text();
      setGuardando(false);

      if (res.ok) {
        let okMsg = 'Guardado exitosamente.';
        try { okMsg = (text ? JSON.parse(text)?.message : null) || okMsg; } catch { /* noop */ }
        const eraNuevo = Boolean(productoForm.isNew);
        const codGuardado = payload.codigoProd;
        const descGuardada = payload.descripcion;
        setModalAbierto(false);
        await cargarProductos();
        if (eraNuevo && codGuardado) {
          setCodigosSeleccionadosEtiquetas((prev) => (prev.includes(codGuardado) ? prev : [...prev, codGuardado]));
          setUltimoProductoCreado({ codigoProd: codGuardado, descripcion: descGuardada });
        }
        alert(`✅ ${okMsg}${eraNuevo ? '\n(Pre-marcado para imprimir etiqueta desde el catálogo).' : ''}`);
      } else {
        const msgError = extraerMensajeError(text, res.status);
        setErrorModal(msgError);
      }
    } catch (error) {
      console.error('Error al guardar el producto:', error);
      setGuardando(false);
      setErrorModal('Falló la conexión o el servidor envió una respuesta inválida.');
    }
  };

  const eliminarProducto = async (codigoProd) => {
    if (!puedeEditar) return;
    if (!window.confirm(`¿Eliminar el ítem ${codigoProd}? Esta acción no se puede deshacer.`)) return;

    try {
      setLoading(true);
      const res = await fetch(`${API_URL}/Productos/${encodeURIComponent(codigoProd)}?empresaId=${empresaId}`, {
        method: 'DELETE',
        headers: getAuthHeaders()
      });

      if (res.ok) {
        alert('🗑️ Ítem eliminado correctamente.');
        await cargarProductos();
      } else {
        const data = await res.json();
        alert(`⚠️ ${data.message || 'El ítem tiene movimientos asociados.'}`);
      }
    } catch {
      alert('❌ Error de conexión.');
    } finally {
      setLoading(false);
    }
  };

  // --- FILTROS Y KPIs ---
  const productosFiltrados = useMemo(() => {
    const termino = busqueda.trim().toLowerCase();
    return productos.filter((p) => {
      const nat = String(p.naturalezaItem || (p.esServicio ? 'SERVICIO' : 'PRODUCTO')).toUpperCase();
      const coincideNat = filtroNaturaleza === 'TODAS' || nat === filtroNaturaleza;
      const coincideCat = !filtroCategoria || String(p.idCategoria) === String(filtroCategoria);
      const coincideTexto = !termino
        || String(p.descripcion || '').toLowerCase().includes(termino)
        || String(p.codigoProd || '').toLowerCase().includes(termino)
        || String(p.codigoBarras || '').toLowerCase().includes(termino);
      return coincideNat && coincideCat && coincideTexto;
    });
  }, [productos, busqueda, filtroNaturaleza, filtroCategoria]);

  // Filas planas para el Editor Masivo de Precios (Producto x Presentación)
  const filasPrecios = useMemo(() => {
    const filas = [];
    productosFiltrados.forEach((p) => {
      const unidades = extraerLista(p.unidadesDeVenta);
      const cat = categorias.find((c) => Number(c.idCategoria) === Number(p.idCategoria));
      unidades.forEach((u) => {
        filas.push({
          producto: p,
          unidad: u,
          categoriaNombre: cat?.nombre || p.categoria?.nombre || '—',
          margenCategoria: Number(cat?.porcentajeMargen || 0),
          precio1Orig: round4(u.precioMonedaBase ?? 0),
          precio2Orig: round4(u.precio2MonedaBase ?? 0),
          precio3Orig: round4(u.precio3MonedaBase ?? 0)
        });
      });
    });
    return filas;
  }, [productosFiltrados, categorias]);

  const obtenerPrecioFila = (fila) => {
    const ed = preciosEditados[fila.unidad.idProductoUnidad];
    return {
      precio1: ed ? Number(ed.precio1) : fila.precio1Orig,
      precio2: ed ? Number(ed.precio2) : fila.precio2Orig,
      precio3: ed ? Number(ed.precio3) : fila.precio3Orig
    };
  };

  const cambiarPrecioCelda = (fila, campo, valorRaw) => {
    const valor = valorRaw === '' ? 0 : round4(parseFloat(valorRaw));
    const id = fila.unidad.idProductoUnidad;
    const actual = obtenerPrecioFila(fila);
    setPreciosEditados((prev) => ({
      ...prev,
      [id]: { ...actual, [campo]: valor }
    }));
  };

  const filasDestinoMasivo = () => {
    const idsMarcados = Object.keys(seleccionMasiva).filter((k) => seleccionMasiva[k]);
    return idsMarcados.length > 0
      ? filasPrecios.filter((f) => seleccionMasiva[f.unidad.idProductoUnidad])
      : filasPrecios;
  };

  const validarListasSeleccionadas = () => {
    if (!listasAjuste.p1 && !listasAjuste.p2 && !listasAjuste.p3) {
      alert('⚠️ Seleccione al menos una lista de precios a modificar (Precio 1, Precio 2 o Precio 3).');
      return false;
    }
    return true;
  };

  const aplicarPorcentajeMasivo = () => {
    if (!validarListasSeleccionadas()) return;
    const pct = parseFloat(porcentajeMasivo);
    if (Number.isNaN(pct) || pct === 0) {
      alert('⚠️ Indique un porcentaje válido distinto de 0 (ej. 10 o -5).');
      return;
    }
    const factor = 1 + (pct / 100);
    const destino = filasDestinoMasivo();
    if (destino.length === 0) return;

    setPreciosEditados((prev) => {
      const next = { ...prev };
      destino.forEach((f) => {
        const cur = next[f.unidad.idProductoUnidad] || {
          precio1: f.precio1Orig,
          precio2: f.precio2Orig,
          precio3: f.precio3Orig
        };
        next[f.unidad.idProductoUnidad] = {
          precio1: listasAjuste.p1 ? Math.max(0, round2(cur.precio1 * factor)) : cur.precio1,
          precio2: listasAjuste.p2 ? Math.max(0, round2(cur.precio2 * factor)) : cur.precio2,
          precio3: listasAjuste.p3 ? Math.max(0, round2(cur.precio3 * factor)) : cur.precio3
        };
      });
      return next;
    });
  };

  const recalcularPorMargenMasivo = () => {
    if (!validarListasSeleccionadas()) return;
    const destino = filasDestinoMasivo();
    if (destino.length === 0) return;

    setPreciosEditados((prev) => {
      const next = { ...prev };
      destino.forEach((f) => {
        const p = f.producto;
        const costoBase = String(p.naturalezaItem || '').toUpperCase() === 'COMIDA'
          ? Number(p.costoServicioBase || p.costoUnitarioBase || 0)
          : Number(p.costoUnitarioBase || 0);
        if (costoBase <= 0) return;

        const margen = String(p.naturalezaItem || '').toUpperCase() === 'COMIDA'
          ? Number(p.porcentajeMargenDefecto || f.margenCategoria || 0)
          : f.margenCategoria;
        const equiv = Number(f.unidad.cantidadEquivalente || 1);
        const sugerido = round2(costoBase * equiv * (1 + margen / 100));

        const cur = next[f.unidad.idProductoUnidad] || {
          precio1: f.precio1Orig,
          precio2: f.precio2Orig,
          precio3: f.precio3Orig
        };
        next[f.unidad.idProductoUnidad] = {
          precio1: listasAjuste.p1 ? sugerido : cur.precio1,
          precio2: listasAjuste.p2 ? sugerido : cur.precio2,
          precio3: listasAjuste.p3 ? sugerido : cur.precio3
        };
      });
      return next;
    });
  };

  const recalcularPorMargenesEmpresaMasivo = () => {
    if (!validarListasSeleccionadas()) return;
    if (!tieneMargenesEmpresa) {
      alert('⚠️ Configure los porcentajes de P1 / P2 / P3 en Configuración de Empresa.');
      return;
    }
    const destino = filasDestinoMasivo();
    if (destino.length === 0) return;

    setPreciosEditados((prev) => {
      const next = { ...prev };
      destino.forEach((f) => {
        const p = f.producto;
        const costoBase = String(p.naturalezaItem || '').toUpperCase() === 'COMIDA'
          ? Number(p.costoServicioBase || p.costoUnitarioBase || 0)
          : Number(p.costoUnitarioBase || 0);
        if (costoBase <= 0) return;

        const equiv = Number(f.unidad.cantidadEquivalente || 1);
        const cur = next[f.unidad.idProductoUnidad] || {
          precio1: f.precio1Orig,
          precio2: f.precio2Orig,
          precio3: f.precio3Orig
        };
        const s1 = calcularPrecioDesdeCosto(costoBase, equiv, margenEmp1, metodoMargenEmp);
        const s2 = calcularPrecioDesdeCosto(costoBase, equiv, margenEmp2, metodoMargenEmp);
        const s3 = calcularPrecioDesdeCosto(costoBase, equiv, margenEmp3, metodoMargenEmp);

        next[f.unidad.idProductoUnidad] = {
          precio1: listasAjuste.p1 && s1 !== null ? s1 : cur.precio1,
          precio2: listasAjuste.p2 && s2 !== null ? s2 : cur.precio2,
          precio3: listasAjuste.p3 && s3 !== null ? s3 : cur.precio3
        };
      });
      return next;
    });
  };

  const cambiosPendientes = useMemo(() => {
    return filasPrecios.filter((f) => {
      const ed = preciosEditados[f.unidad.idProductoUnidad];
      if (!ed) return false;
      return round2(ed.precio1) !== f.precio1Orig
        || round2(ed.precio2) !== f.precio2Orig
        || round2(ed.precio3) !== f.precio3Orig;
    });
  }, [filasPrecios, preciosEditados]);

  const guardarPreciosMasivo = async () => {
    if (!puedeEditar || cambiosPendientes.length === 0) return;
    if (!window.confirm(`¿Guardar los nuevos precios para ${cambiosPendientes.length} presentación(es)? Se sincronizará automáticamente su equivalente en Bs.`)) return;

    const payload = cambiosPendientes.map((f) => {
      const ed = preciosEditados[f.unidad.idProductoUnidad];
      return {
        idProductoUnidad: f.unidad.idProductoUnidad,
        precio1: round2(ed.precio1),
        precio2: round2(ed.precio2),
        precio3: round2(ed.precio3)
      };
    });

    try {
      setGuardandoMasivo(true);
      const res = await fetch(`${API_URL}/Productos/ActualizarPreciosMasivo?empresaId=${empresaId}`, {
        method: 'PUT',
        headers: getAuthHeaders(),
        body: JSON.stringify(payload)
      });
      const txt = await res.text();
      let data = {};
      try { data = txt ? JSON.parse(txt) : {}; } catch { data = { message: txt }; }

      if (res.ok) {
        alert(`✅ ${data.message || 'Precios actualizados correctamente.'}`);
        setPreciosEditados({});
        setSeleccionMasiva({});
        await cargarProductos();
      } else {
        alert(`❌ ${data.message || 'No se pudieron actualizar los precios.'}`);
      }
    } catch {
      alert('❌ Error de conexión al actualizar precios.');
    } finally {
      setGuardandoMasivo(false);
    }
  };

  const formatearStock = (p) => {
    const nat = String(p.naturalezaItem || '').toUpperCase();
    if (nat !== 'PRODUCTO' && (p.esServicio || p.tipoArt === 'Servicio')) return 'Servicio';
    const unidad = extraerLista(p.unidadesDeVenta)[0];
    const factor = unidad?.cantidadEquivalente || 1;
    const stockCalculado = Number(p.stockActual || 0) / factor;
    return Number.isInteger(stockCalculado) ? stockCalculado.toString() : stockCalculado.toFixed(2);
  };

  const escaparCsv = (v) => {
    const s = String(v ?? '');
    if (s.includes(';') || s.includes('"') || s.includes('\n') || s.includes('\r')) {
      return `"${s.replace(/"/g, '""')}"`;
    }
    return s;
  };

  const descargarCsvArchivo = (nombre, filasMatriz) => {
    const texto = filasMatriz.map((row) => row.map(escaparCsv).join(';')).join('\r\n');
    const blob = new Blob(['\uFEFF' + texto], { type: 'text/csv;charset=utf-8;' });
    const url = URL.createObjectURL(blob);
    const a = document.createElement('a');
    a.href = url;
    a.download = nombre;
    document.body.appendChild(a);
    a.click();
    a.remove();
    URL.revokeObjectURL(url);
  };

  const columnasCsvPerfil = () => {
    const cols = [
      'CodigoProd', 'Descripcion', ...(mostrarDescripcionCorta ? ['DescripcionCorta'] : []),
      'CodigoBarras', 'Categoria', 'PorcentajeIVA', 'NaturalezaItem', 'ConceptoVenta',
      'CostoBaseUSD', 'StockMinimo', 'PermiteDesglose', 'SujetoRetencionIslr'
    ];
    if (habilitarModuloLicores) {
      cols.push('ManejaImpuestoLicor', 'ImpuestoLicorPorcentaje', 'CapacidadLitros', 'UnidadCapacidad', 'GradosAlcohol', 'OrigenEspecie');
    }
    cols.push('Unidad', 'Equivalencia', 'CodigoBarrasUnidad', 'Precio1USD', 'Precio2USD', 'Precio3USD');
    return cols;
  };

  const descargarPlantillaCsv = () => {
    const cols = columnasCsvPerfil();
    const cuentaDef = conceptosOperacionales.find((c) => {
      const cta = String(c.cuentaContable || '').trim();
      return !cta.startsWith('2.1') && !cta.startsWith('21');
    })?.cuentaContable || '4.1.1.1.01';

    const armarFila = (obj) => cols.map((c) => obj[c] ?? '');
    const ejemplos = perfilEmpresa === 'ERP_CLINICA'
      ? [
          { CodigoProd: 'CLIN-001', Descripcion: 'CONSULTA MEDICA ESPECIALIDAD', CodigoBarras: '', Categoria: 'SERVICIOS CLINICOS', PorcentajeIVA: 0, NaturalezaItem: 'SERVICIO', ConceptoVenta: cuentaDef, CostoBaseUSD: '0.0000', StockMinimo: 0, PermiteDesglose: 'false', SujetoRetencionIslr: 'true', Unidad: 'UNIDAD', Equivalencia: 1, CodigoBarrasUnidad: '', Precio1USD: '40.00', Precio2USD: '0.00', Precio3USD: '0.00' },
          { CodigoProd: 'MED-001', Descripcion: 'ACETAMINOFEN 500MG BLISTER X 10', CodigoBarras: '7590001000011', Categoria: 'MEDICAMENTOS', PorcentajeIVA: 0, NaturalezaItem: 'PRODUCTO', ConceptoVenta: cuentaDef, CostoBaseUSD: '1.2000', StockMinimo: 20, PermiteDesglose: 'true', SujetoRetencionIslr: 'false', Unidad: 'UNIDAD', Equivalencia: 1, CodigoBarrasUnidad: '7590001000011', Precio1USD: '2.00', Precio2USD: '1.85', Precio3USD: '0.00' }
        ]
      : habilitarModuloLicores
        ? [
            { CodigoProd: 'NAV-001', Descripcion: 'WHISKY BUCHANANS 12 ANOS 750ML', DescripcionCorta: 'WHISKY BUCHANANS 12A 750ML', CodigoBarras: '5000267024202', Categoria: 'LICORES', PorcentajeIVA: 16, NaturalezaItem: 'PRODUCTO', ConceptoVenta: cuentaDef, CostoBaseUSD: '24.5000', StockMinimo: 6, PermiteDesglose: 'false', SujetoRetencionIslr: 'false', ManejaImpuestoLicor: 'true', ImpuestoLicorPorcentaje: 0, CapacidadLitros: '0.7500', UnidadCapacidad: 'LTS', GradosAlcohol: '40.00', OrigenEspecie: 'IMPORTADO', Unidad: 'UNIDAD', Equivalencia: 1, CodigoBarrasUnidad: '5000267024202', Precio1USD: '34.00', Precio2USD: '32.50', Precio3USD: '31.00' },
            { CodigoProd: 'NAV-002', Descripcion: 'CERVEZA POLAR PILSEN LATA 355ML', DescripcionCorta: 'CERVEZA POLAR LATA 355ML', CodigoBarras: '7591002100018', Categoria: 'CERVEZAS', PorcentajeIVA: 16, NaturalezaItem: 'PRODUCTO', ConceptoVenta: cuentaDef, CostoBaseUSD: '0.7500', StockMinimo: 48, PermiteDesglose: 'true', SujetoRetencionIslr: 'false', ManejaImpuestoLicor: 'true', ImpuestoLicorPorcentaje: 0, CapacidadLitros: '0.3550', UnidadCapacidad: 'LTS', GradosAlcohol: '4.50', OrigenEspecie: 'NACIONAL', Unidad: 'UNIDAD', Equivalencia: 1, CodigoBarrasUnidad: '7591002100018', Precio1USD: '1.20', Precio2USD: '1.15', Precio3USD: '1.10' },
            { CodigoProd: 'NAV-002', Descripcion: 'CERVEZA POLAR PILSEN LATA 355ML', DescripcionCorta: 'CERVEZA POLAR LATA 355ML', CodigoBarras: '7591002100018', Categoria: 'CERVEZAS', PorcentajeIVA: 16, NaturalezaItem: 'PRODUCTO', ConceptoVenta: cuentaDef, CostoBaseUSD: '0.7500', StockMinimo: 48, PermiteDesglose: 'true', SujetoRetencionIslr: 'false', ManejaImpuestoLicor: 'true', ImpuestoLicorPorcentaje: 0, CapacidadLitros: '0.3550', UnidadCapacidad: 'LTS', GradosAlcohol: '4.50', OrigenEspecie: 'NACIONAL', Unidad: 'CAJA', Equivalencia: 24, CodigoBarrasUnidad: '7591002100025', Precio1USD: '26.40', Precio2USD: '25.20', Precio3USD: '24.00' }
          ]
        : [
            { CodigoProd: 'COM-001', Descripcion: 'PRODUCTO COMERCIAL GRAVADO 16%', DescripcionCorta: 'PROD COMERCIAL GRAVADO', CodigoBarras: '7590002000011', Categoria: 'MERCANCIA GENERAL', PorcentajeIVA: 16, NaturalezaItem: 'PRODUCTO', ConceptoVenta: cuentaDef, CostoBaseUSD: '5.0000', StockMinimo: 10, PermiteDesglose: 'false', SujetoRetencionIslr: 'false', Unidad: 'UNIDAD', Equivalencia: 1, CodigoBarrasUnidad: '7590002000011', Precio1USD: '7.50', Precio2USD: '7.00', Precio3USD: '6.50' },
            { CodigoProd: 'COM-002', Descripcion: 'PRODUCTO COMERCIAL EXENTO 0%', DescripcionCorta: 'PROD COMERCIAL EXENTO', CodigoBarras: '7590002000028', Categoria: 'VIVERES', PorcentajeIVA: 0, NaturalezaItem: 'PRODUCTO', ConceptoVenta: cuentaDef, CostoBaseUSD: '1.0000', StockMinimo: 12, PermiteDesglose: 'false', SujetoRetencionIslr: 'false', Unidad: 'UNIDAD', Equivalencia: 1, CodigoBarrasUnidad: '7590002000028', Precio1USD: '1.40', Precio2USD: '1.30', Precio3USD: '1.25' }
          ];

    descargarCsvArchivo(`plantilla_productos_${perfilEmpresa.toLowerCase()}.csv`, [cols, ...ejemplos.map(armarFila)]);
  };

  const exportarCatalogoCsv = () => {
    const cols = columnasCsvPerfil();
    const filas = [cols];

    productosFiltrados.forEach((p) => {
      const catNombre = categorias.find((c) => Number(c.idCategoria) === Number(p.idCategoria))?.nombre || p.categoria?.nombre || '';
      const pctIva = Number(p.tasaIVA?.porcentaje ?? 0);
      const conceptoObj = conceptosOperacionales.find((c) => Number(c.id) === Number(p.conceptoOperacionalId));
      const conceptoVal = conceptoObj?.cuentaContable || conceptoObj?.nombreConcepto || '';
      const unidades = extraerLista(p.unidadesDeVenta);
      const listaU = unidades.length > 0 ? unidades : [{ nombreUnidad: 'UNIDAD', cantidadEquivalente: 1, precioMonedaBase: 0, precio2MonedaBase: 0, precio3MonedaBase: 0 }];

      listaU.forEach((u) => {
        const map = {
          CodigoProd: p.codigoProd,
          Descripcion: p.descripcion,
          DescripcionCorta: p.descripcionCorta || '',
          CodigoBarras: p.codigoBarras || '',
          Categoria: catNombre,
          PorcentajeIVA: pctIva,
          NaturalezaItem: p.naturalezaItem || 'PRODUCTO',
          ConceptoVenta: conceptoVal,
          CostoBaseUSD: Number(p.costoUnitarioBase ?? 0).toFixed(4),
          StockMinimo: Number(p.stockMinimo ?? 0),
          PermiteDesglose: p.permiteDesglose ? 'true' : 'false',
          SujetoRetencionIslr: p.sujetoRetencionIslr === true ? 'true' : (p.sujetoRetencionIslr === false ? 'false' : ''),
          ManejaImpuestoLicor: p.manejaImpuestoLicor ? 'true' : 'false',
          ImpuestoLicorPorcentaje: Number(p.impuestoLicorPorcentaje ?? 0),
          CapacidadLitros: p.capacidadLitros != null ? Number(p.capacidadLitros).toFixed(4) : '',
          UnidadCapacidad: p.unidadCapacidad || '',
          GradosAlcohol: p.gradosAlcohol != null ? Number(p.gradosAlcohol).toFixed(2) : '',
          OrigenEspecie: p.origenEspecie || '',
          Unidad: u.nombreUnidad || 'UNIDAD',
          Equivalencia: Number(u.cantidadEquivalente ?? 1),
          CodigoBarrasUnidad: u.codigoBarras || u.CodigoBarras || '',
          Precio1USD: Number(u.precioMonedaBase ?? 0).toFixed(4),
          Precio2USD: u.precio2MonedaBase != null ? Number(u.precio2MonedaBase).toFixed(4) : '',
          Precio3USD: u.precio3MonedaBase != null ? Number(u.precio3MonedaBase).toFixed(4) : ''
        };
        filas.push(cols.map((c) => map[c] ?? ''));
      });
    });

    descargarCsvArchivo(`catalogo_productos_${empresaId}.csv`, filas);
  };

  useEffect(() => {
    setCodigosSeleccionadosEtiquetas([]);
    setUltimoProductoCreado(null);
  }, [empresaId]);

  const setCodigosEtiqueta = useMemo(
    () => new Set(codigosSeleccionadosEtiquetas),
    [codigosSeleccionadosEtiquetas]
  );

  if (perfilEmpresa === 'CONTABLE') {
    return (
      <div style={{ padding: '24px', color: '#e2e8f0' }}>
        <div style={{ ...cardStyle, border: '1px solid #f59e0b' }}>
          <h3 style={{ margin: '0 0 6px 0', color: '#fbbf24' }}>📦 Catálogo de Productos, Servicios y Precios</h3>
          <p style={{ margin: 0, color: '#cbd5e1', fontSize: '0.9rem' }}>
            Este módulo de gestión comercial y control financiero pertenece al perfil operativo <b>ERP Clínica</b>. Las empresas <b>CONTABLE</b> registran sus ventas y compras por conceptos contables en los Libros Fiscales.
          </p>
        </div>
      </div>
    );
  }

  const totalProductos = productos.filter((p) => String(p.naturalezaItem || 'PRODUCTO').toUpperCase() === 'PRODUCTO').length;
  const totalServicios = productos.length - totalProductos;
  const totalBajoStock = productos.filter((p) =>
    String(p.naturalezaItem || 'PRODUCTO').toUpperCase() === 'PRODUCTO'
    && Number(p.stockActual || 0) <= Number(p.stockMinimo || 0)
  ).length;

  const esCuentaPasivoHonorario = (cta) => {
    const c = String(cta || '').trim();
    return c.startsWith('2.1') || c.startsWith('21');
  };

  const conceptosFiltradosModal = conceptosOperacionales.filter((c) => {
    const esPasivo = esCuentaPasivoHonorario(c.cuentaContable);
    return productoForm.naturalezaItem === 'HONORARIO' ? esPasivo : !esPasivo;
  });
  const conceptosAMostrar = productoForm.naturalezaItem === 'HONORARIO'
    ? conceptosFiltradosModal
    : (conceptosFiltradosModal.length > 0 ? conceptosFiltradosModal : conceptosOperacionales);

  const todasMarcadas = filasPrecios.length > 0 && filasPrecios.every((f) => seleccionMasiva[f.unidad.idProductoUnidad]);

  const todosVisiblesMarcados = productosFiltrados.length > 0
    && productosFiltrados.every((p) => setCodigosEtiqueta.has(p.codigoProd));

  const toggleSeleccionEtiqueta = (codigoProd) => {
    setCodigosSeleccionadosEtiquetas((prev) => (
      prev.includes(codigoProd) ? prev.filter((c) => c !== codigoProd) : [...prev, codigoProd]
    ));
  };

  const toggleTodosVisiblesEtiquetas = () => {
    const visibles = productosFiltrados.map((p) => p.codigoProd);
    if (todosVisiblesMarcados) {
      const visSet = new Set(visibles);
      setCodigosSeleccionadosEtiquetas((prev) => prev.filter((c) => !visSet.has(c)));
    } else {
      setCodigosSeleccionadosEtiquetas((prev) => Array.from(new Set([...prev, ...visibles])));
    }
  };

  const abrirModalEtiquetas = (codigosOverride = null) => {
    setCodigosParaModalEtiquetas(Array.isArray(codigosOverride) ? codigosOverride : codigosSeleccionadosEtiquetas);
    setModalEtiquetasOpen(true);
  };

  return (
    <div style={{ padding: '24px', color: '#e2e8f0', minHeight: '80vh' }}>
      {/* Cabecera */}
      <div style={{ ...cardStyle, display: 'flex', justifyContent: 'space-between', alignItems: 'center', flexWrap: 'wrap', gap: '12px' }}>
        <div>
          <h2 style={{ margin: '0 0 4px 0', color: '#38bdf8', fontSize: '1.25rem' }}>
            {perfilEmpresa === 'ERP_CLINICA' ? '🏥' : '📦'} Catálogo de Productos, Servicios y Lista de Precios
          </h2>
          <span style={{ color: '#94a3b8', fontSize: '0.84rem' }}>
            🏢 <b style={{ color: '#60a5fa' }}>{empresaActiva?.razonSocial || empresaActiva?.nombre || '—'}</b>
            {' · '}Tasa BCV: <b style={{ color: '#fbbf24' }}>{tasaCambio > 0 ? `${fmt(tasaCambio, 4)} Bs./$` : 'Sin tasa'}</b>
            {!puedeEditar && <b style={{ color: '#fbbf24' }}> · Solo lectura ({rolEnEmpresaActiva || user?.rol})</b>}
          </span>
        </div>

        <div style={{ display: 'flex', gap: '8px', flexWrap: 'wrap' }}>
          <button
            type="button"
            onClick={() => setVista('catalogo')}
            style={{
              background: vista === 'catalogo' ? '#2563eb' : '#334155',
              color: '#fff', border: 'none', borderRadius: '8px', padding: '9px 14px', cursor: 'pointer', fontWeight: 'bold'
            }}
          >
            📋 Catálogo ({productos.length})
          </button>
          {puedeEditar && (
            <button
              type="button"
              onClick={() => setVista('precios')}
              style={{
                background: vista === 'precios' ? '#7c3aed' : '#334155',
                color: '#fff', border: 'none', borderRadius: '8px', padding: '9px 14px', cursor: 'pointer', fontWeight: 'bold'
              }}
            >
              💲 Cambio Masivo de Precios
            </button>
          )}
          <button
            type="button"
            onClick={cargarProductos}
            disabled={loading}
            style={{
              background: '#0f766e', color: '#fff', border: 'none', borderRadius: '8px',
              padding: '9px 14px', cursor: loading ? 'wait' : 'pointer', fontWeight: 'bold'
            }}
          >
            {loading ? '⏳…' : '🔄 Refrescar'}
          </button>
          {codigosSeleccionadosEtiquetas.length > 0 ? (
            <>
              <button
                type="button"
                onClick={() => abrirModalEtiquetas()}
                style={{
                  background: '#7c3aed', color: '#fff', border: 'none', borderRadius: '8px',
                  padding: '9px 14px', cursor: 'pointer', fontWeight: 'bold'
                }}
              >
                🏷️ Imprimir Seleccionados ({codigosSeleccionadosEtiquetas.length})
              </button>
              <button
                type="button"
                onClick={() => setCodigosSeleccionadosEtiquetas([])}
                title="Limpiar selección de etiquetas"
                style={{
                  background: '#334155', color: '#cbd5e1', border: '1px solid #475569', borderRadius: '8px',
                  padding: '9px 11px', cursor: 'pointer', fontSize: '0.82rem'
                }}
              >
                ✕ Limpiar selección
              </button>
            </>
          ) : (
            <button
              type="button"
              onClick={() => abrirModalEtiquetas([])}
              style={{
                background: '#6d28d9', color: '#fff', border: 'none', borderRadius: '8px',
                padding: '9px 14px', cursor: 'pointer', fontWeight: 'bold'
              }}
            >
              🏷️ Etiquetas / Habladores
            </button>
          )}
          <button
            type="button"
            onClick={() => setModalReporteOpen(true)}
            style={{
              background: '#0369a1', color: '#fff', border: 'none', borderRadius: '8px',
              padding: '9px 14px', cursor: 'pointer', fontWeight: 'bold'
            }}
          >
            {puedeEditar ? '📑 Reporte Precios / Costos' : '📑 Lista de Precios'}
          </button>
          {puedeEditar && (
            <>
              <button
                type="button"
                onClick={descargarPlantillaCsv}
                style={{
                  background: '#334155', color: '#e2e8f0', border: '1px solid #475569', borderRadius: '8px',
                  padding: '9px 12px', cursor: 'pointer', fontWeight: 'bold'
                }}
              >
                📄 Plantilla CSV
              </button>
              <button
                type="button"
                onClick={exportarCatalogoCsv}
                style={{
                  background: '#0284c7', color: '#fff', border: 'none', borderRadius: '8px',
                  padding: '9px 12px', cursor: 'pointer', fontWeight: 'bold'
                }}
              >
                ⬇️ Exportar CSV
              </button>
              <button
                type="button"
                onClick={() => setModalImportarOpen(true)}
                style={{
                  background: '#d97706', color: '#fff', border: 'none', borderRadius: '8px',
                  padding: '9px 12px', cursor: 'pointer', fontWeight: 'bold'
                }}
              >
                📥 Importar CSV
              </button>
              <button
                type="button"
                onClick={abrirNuevo}
                style={{
                  background: '#059669', color: '#fff', border: 'none', borderRadius: '8px',
                  padding: '9px 16px', cursor: 'pointer', fontWeight: 'bold'
                }}
              >
                ➕ Nuevo Ítem / Servicio
              </button>
            </>
          )}
        </div>
      </div>

      {/* KPIs */}
      {ultimoProductoCreado && (
        <div style={{
          ...cardStyle, background: '#052e16', border: '1px solid #10b981', padding: '10px 16px',
          display: 'flex', justifyContent: 'space-between', alignItems: 'center', flexWrap: 'wrap', gap: '10px'
        }}>
          <span style={{ fontSize: '0.86rem', color: '#d1fae5' }}>
            ✅ Producto recién creado: <b>[{ultimoProductoCreado.codigoProd}] {ultimoProductoCreado.descripcion}</b>
          </span>
          <div style={{ display: 'flex', gap: '8px' }}>
            <button
              type="button"
              onClick={() => abrirModalEtiquetas([ultimoProductoCreado.codigoProd])}
              style={{ background: '#7c3aed', color: '#fff', border: 'none', borderRadius: '7px', padding: '6px 12px', cursor: 'pointer', fontWeight: 'bold', fontSize: '0.82rem' }}
            >
              🏷️ Imprimir etiqueta de {ultimoProductoCreado.codigoProd}
            </button>
            <button
              type="button"
              onClick={() => setUltimoProductoCreado(null)}
              style={{ background: '#334155', color: '#fff', border: 'none', borderRadius: '7px', padding: '6px 10px', cursor: 'pointer', fontSize: '0.8rem' }}
            >
              ✕
            </button>
          </div>
        </div>
      )}
      <div style={{ display: 'grid', gridTemplateColumns: 'repeat(auto-fit, minmax(170px, 1fr))', gap: '12px', marginBottom: '18px' }}>
        <div style={{ background: '#0f172a', border: '1px solid #334155', borderRadius: '10px', padding: '12px 16px' }}>
          <div style={{ fontSize: '0.72rem', color: '#94a3b8' }}>Total Catálogo</div>
          <div style={{ fontSize: '1.25rem', fontWeight: 'bold', color: '#38bdf8' }}>{productos.length}</div>
        </div>
        <div style={{ background: '#0f172a', border: '1px solid #334155', borderRadius: '10px', padding: '12px 16px' }}>
          <div style={{ fontSize: '0.72rem', color: '#94a3b8' }}>Productos / Farmacia</div>
          <div style={{ fontSize: '1.25rem', fontWeight: 'bold', color: '#34d399' }}>{totalProductos}</div>
        </div>
        <div style={{ background: '#0f172a', border: '1px solid #334155', borderRadius: '10px', padding: '12px 16px' }}>
          <div style={{ fontSize: '0.72rem', color: '#94a3b8' }}>Servicios / Honorarios / Clínica</div>
          <div style={{ fontSize: '1.25rem', fontWeight: 'bold', color: '#c084fc' }}>{totalServicios}</div>
        </div>
        <div style={{ background: '#0f172a', border: `1px solid ${totalBajoStock > 0 ? '#ef4444' : '#334155'}`, borderRadius: '10px', padding: '12px 16px' }}>
          <div style={{ fontSize: '0.72rem', color: '#94a3b8' }}>Stock Crítico</div>
          <div style={{ fontSize: '1.25rem', fontWeight: 'bold', color: totalBajoStock > 0 ? '#f87171' : '#34d399' }}>
            {totalBajoStock}
          </div>
        </div>
      </div>

      {/* Barra de filtros */}
      <div style={{ ...cardStyle, display: 'grid', gridTemplateColumns: '2fr 1fr 1fr', gap: '12px', alignItems: 'center' }}>
        <input
          type="text"
          placeholder="🔍 Buscar por código, descripción o código de barras..."
          value={busqueda}
          onChange={(e) => setBusqueda(e.target.value)}
          style={inputStyle}
        />
        <select value={filtroNaturaleza} onChange={(e) => setFiltroNaturaleza(e.target.value)} style={inputStyle}>
          <option value="TODAS">Todas las naturalezas</option>
          {NATURALEZAS.map((n) => (
            <option key={n.valor} value={n.valor}>{n.etiqueta}</option>
          ))}
        </select>
        <select value={filtroCategoria} onChange={(e) => setFiltroCategoria(e.target.value)} style={inputStyle}>
          <option value="">Todas las categorías</option>
          {categorias.map((c) => (
            <option key={c.idCategoria} value={c.idCategoria}>{c.nombre} ({Number(c.porcentajeMargen || 0)}%)</option>
          ))}
        </select>
      </div>

      {/* VISTA 1: CATÁLOGO GENERAL */}
      {vista === 'catalogo' && (
        <div style={cardStyle}>
          {loading ? (
            <div style={{ textAlign: 'center', padding: '32px', color: '#94a3b8' }}>⏳ Cargando catálogo…</div>
          ) : (
            <div style={{ overflowX: 'auto' }}>
              <table style={{ width: '100%', borderCollapse: 'collapse', fontSize: '0.84rem' }}>
                <thead>
                  <tr style={{ background: '#0f172a' }}>
                    <th style={{ ...thStyle, width: '32px', textAlign: 'center' }}>
                      <input
                        type="checkbox"
                        title="Seleccionar / desmarcar todos los visibles para etiquetas"
                        checked={todosVisiblesMarcados}
                        onChange={toggleTodosVisiblesEtiquetas}
                      />
                    </th>
                    <th style={thStyle}>Código</th>
                    <th style={thStyle}>Descripción / Categoría</th>
                    <th style={thStyle}>Naturaleza</th>
                    <th style={{ ...thStyle, textAlign: 'right' }}>IVA</th>
                    <th style={{ ...thStyle, textAlign: 'right' }}>Stock</th>
                    <th style={{ ...thStyle, textAlign: 'right' }}>Costo ($)</th>
                    <th style={{ ...thStyle, textAlign: 'right' }}>P1 ($)</th>
                    <th style={{ ...thStyle, textAlign: 'right' }}>P2 ($)</th>
                    <th style={{ ...thStyle, textAlign: 'right' }}>P3 ($)</th>
                    <th style={{ ...thStyle, textAlign: 'right' }}>Ref. Bs (P1)</th>
                    <th style={{ ...thStyle, textAlign: 'center' }}>Acciones</th>
                  </tr>
                </thead>
                <tbody>
                  {productosFiltrados.length === 0 ? (
                    <tr>
                      <td colSpan={12} style={{ ...tdStyle, textAlign: 'center', color: '#94a3b8', padding: '26px' }}>
                        No se encontraron ítems coincidentes.
                      </td>
                    </tr>
                  ) : productosFiltrados.map((p) => {
                    const natKey = String(p.naturalezaItem || (p.esServicio ? 'SERVICIO' : 'PRODUCTO')).toUpperCase();
                    const natInfo = NATURALEZAS.find((n) => n.valor === natKey) || NATURALEZAS[0];
                    const unidadPrin = extraerLista(p.unidadesDeVenta)[0] || {};
                    const p1 = Number(unidadPrin.precioMonedaBase ?? 0);
                    const p2 = Number(unidadPrin.precio2MonedaBase ?? 0);
                    const p3 = Number(unidadPrin.precio3MonedaBase ?? 0);
                    const costo = Number(p.costoUnitarioBase ?? 0);
                    const esBajo = natKey === 'PRODUCTO' && Number(p.stockActual || 0) <= Number(p.stockMinimo || 0);

                    return (
                      <tr key={p.codigoProd} style={{ background: setCodigosEtiqueta.has(p.codigoProd) ? 'rgba(124, 58, 237, 0.14)' : 'transparent' }}>
                        <td style={{ ...tdStyle, textAlign: 'center' }}>
                          <input
                            type="checkbox"
                            checked={setCodigosEtiqueta.has(p.codigoProd)}
                            onChange={() => toggleSeleccionEtiqueta(p.codigoProd)}
                            title="Marcar para lote de etiquetas"
                          />
                        </td>
                        <td style={{ ...tdStyle, fontFamily: 'monospace' }}>
                          <code style={{ background: '#0f172a', padding: '2px 6px', borderRadius: '4px' }}>{p.codigoProd}</code>
                        </td>
                        <td style={tdStyle}>
                          <b>{p.descripcion}</b>
                          <span style={{ display: 'block', fontSize: '0.73rem', color: '#94a3b8' }}>
                            {p.categoria?.nombre || 'Sin categoría'}
                            {unidadPrin.nombreUnidad ? ` · ${unidadPrin.nombreUnidad}` : ''}
                          </span>
                        </td>
                        <td style={tdStyle}>
                          <span style={{
                            background: '#0f172a',
                            border: `1px solid ${natInfo.color}`,
                            color: natInfo.color,
                            padding: '2px 8px',
                            borderRadius: '999px',
                            fontSize: '0.72rem',
                            fontWeight: 'bold',
                            whiteSpace: 'nowrap'
                          }}>
                            {natInfo.etiqueta}
                          </span>
                        </td>
                        <td style={{ ...tdStyle, textAlign: 'right', color: '#cbd5e1' }}>
                          {Number(p.tasaIVA?.porcentaje ?? 0)}%
                        </td>
                        <td style={{ ...tdStyle, textAlign: 'right', fontWeight: 'bold', color: esBajo ? '#f87171' : '#f8fafc' }}>
                          {formatearStock(p)}
                        </td>
                        <td style={{ ...tdStyle, textAlign: 'right', color: '#94a3b8' }}>${fmt(costo)}</td>
                        <td style={{ ...tdStyle, textAlign: 'right', fontWeight: 'bold', color: '#34d399' }}>${fmt(p1)}</td>
                        <td style={{ ...tdStyle, textAlign: 'right', color: '#cbd5e1' }}>${fmt(p2)}</td>
                        <td style={{ ...tdStyle, textAlign: 'right', color: '#cbd5e1' }}>${fmt(p3)}</td>
                        <td style={{ ...tdStyle, textAlign: 'right', color: '#60a5fa', fontWeight: 'bold' }}>
                          {tasaCambio > 0 ? fmt(p1 * tasaCambio) : '—'}
                        </td>
                        <td style={{ ...tdStyle, textAlign: 'center', whiteSpace: 'nowrap' }}>
                          <button
                            type="button"
                            onClick={() => abrirModalEtiquetas([p.codigoProd])}
                            title="Imprimir etiqueta de este producto"
                            style={{ padding: '5px 9px', fontSize: '0.78rem', background: '#7c3aed', color: '#fff', border: 'none', borderRadius: '6px', cursor: 'pointer', marginRight: puedeEditar ? '5px' : '0' }}
                          >
                            🏷️
                          </button>
                          {puedeEditar && (
                            <>
                              <button
                                type="button"
                                onClick={() => abrirEditar(p)}
                                style={{ padding: '5px 10px', fontSize: '0.78rem', background: '#4f46e5', color: '#fff', border: 'none', borderRadius: '6px', cursor: 'pointer', marginRight: '5px' }}
                              >
                                ✏️ Gestionar
                              </button>
                              <button
                                type="button"
                                onClick={() => eliminarProducto(p.codigoProd)}
                                title="Eliminar ítem"
                                style={{ padding: '5px 9px', fontSize: '0.78rem', background: '#dc2626', color: '#fff', border: 'none', borderRadius: '6px', cursor: 'pointer' }}
                              >
                                🗑️
                              </button>
                            </>
                          )}
                        </td>
                      </tr>
                    );
                  })}
                </tbody>
              </table>
            </div>
          )}
        </div>
      )}

      {/* VISTA 2: EDITOR Y CAMBIO MASIVO DE PRECIOS */}
      {vista === 'precios' && puedeEditar && (
        <div style={cardStyle}>
          <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', flexWrap: 'wrap', gap: '10px', marginBottom: '14px' }}>
            <div>
              <h3 style={{ margin: 0, color: '#c084fc' }}>💲 Editor Rápido y Cambio Masivo de Precios (USD → Bs.)</h3>
              <span style={{ fontSize: '0.78rem', color: '#94a3b8' }}>
                Precios base en USD con hasta 4 decimales internos; el backend sincroniza su equivalente en Bs. a tasa {fmt(tasaCambio || 1, 4)}.
              </span>
            </div>
            <div style={{ display: 'flex', gap: '8px', alignItems: 'center' }}>
              {cambiosPendientes.length > 0 && (
                <button
                  type="button"
                  onClick={() => setPreciosEditados({})}
                  style={{ background: '#475569', color: '#fff', border: 'none', borderRadius: '8px', padding: '8px 12px', cursor: 'pointer', fontSize: '0.82rem' }}
                >
                  ↩️ Revertir ({cambiosPendientes.length})
                </button>
              )}
              <button
                type="button"
                onClick={guardarPreciosMasivo}
                disabled={guardandoMasivo || cambiosPendientes.length === 0}
                style={{
                  background: cambiosPendientes.length > 0 ? '#059669' : '#334155',
                  color: '#fff', border: 'none', borderRadius: '8px', padding: '9px 16px',
                  cursor: cambiosPendientes.length > 0 && !guardandoMasivo ? 'pointer' : 'not-allowed',
                  fontWeight: 'bold', opacity: cambiosPendientes.length > 0 ? 1 : 0.6
                }}
              >
                {guardandoMasivo ? '⏳ Guardando…' : `💾 Guardar Cambios (${cambiosPendientes.length})`}
              </button>
            </div>
          </div>

          {/* Barra de herramientas masiva */}
          <div style={{
            background: '#0f172a', border: '1px solid #334155', borderRadius: '10px', padding: '12px 14px',
            marginBottom: '14px', display: 'flex', flexWrap: 'wrap', gap: '14px', alignItems: 'center'
          }}>
            <div style={{ display: 'flex', gap: '10px', alignItems: 'center', fontSize: '0.82rem' }}>
              <b style={{ color: '#93c5fd' }}>Listas a ajustar:</b>
              <label style={{ display: 'flex', gap: '4px', alignItems: 'center', cursor: 'pointer' }}>
                <input type="checkbox" checked={listasAjuste.p1} onChange={(e) => setListasAjuste({ ...listasAjuste, p1: e.target.checked })} />
                Precio 1
              </label>
              <label style={{ display: 'flex', gap: '4px', alignItems: 'center', cursor: 'pointer' }}>
                <input type="checkbox" checked={listasAjuste.p2} onChange={(e) => setListasAjuste({ ...listasAjuste, p2: e.target.checked })} />
                Precio 2
              </label>
              <label style={{ display: 'flex', gap: '4px', alignItems: 'center', cursor: 'pointer' }}>
                <input type="checkbox" checked={listasAjuste.p3} onChange={(e) => setListasAjuste({ ...listasAjuste, p3: e.target.checked })} />
                Precio 3
              </label>
              <button
                type="button"
                onClick={() => setListasAjuste({ p1: true, p2: true, p3: true })}
                style={{ background: '#1e293b', color: '#93c5fd', border: '1px solid #334155', borderRadius: '6px', padding: '3px 8px', cursor: 'pointer', fontSize: '0.74rem' }}
              >
                Todas
              </button>
            </div>

            <div style={{ display: 'flex', gap: '6px', alignItems: 'center' }}>
              <input
                type="number"
                step="0.5"
                placeholder="+10 / -5 %"
                value={porcentajeMasivo}
                onChange={(e) => setPorcentajeMasivo(e.target.value)}
                style={{ ...inputStyle, width: '110px', padding: '6px 8px' }}
              />
              <button
                type="button"
                onClick={aplicarPorcentajeMasivo}
                style={{ background: '#2563eb', color: '#fff', border: 'none', borderRadius: '7px', padding: '7px 12px', cursor: 'pointer', fontWeight: 'bold', fontSize: '0.8rem' }}
              >
                📈 Aplicar %
              </button>
            </div>

            <button
              type="button"
              onClick={recalcularPorMargenMasivo}
              title="Calcula Costo × Equivalencia × (1 + % Margen de la Categoría)"
              style={{ background: '#d97706', color: '#fff', border: 'none', borderRadius: '7px', padding: '7px 12px', cursor: 'pointer', fontWeight: 'bold', fontSize: '0.8rem' }}
            >
              📐 Recalcular Costo + Margen Categoría
            </button>
            <button
              type="button"
              onClick={recalcularPorMargenesEmpresaMasivo}
              title="Aplica los porcentajes P1 / P2 / P3 configurados en la empresa"
              style={{ background: '#0284c7', color: '#fff', border: 'none', borderRadius: '7px', padding: '7px 12px', cursor: 'pointer', fontWeight: 'bold', fontSize: '0.8rem' }}
            >
              📐 Recalcular P1/P2/P3 por % Empresa
            </button>

            <span style={{ marginLeft: 'auto', fontSize: '0.76rem', color: '#94a3b8' }}>
              Alcance: <b>{Object.values(seleccionMasiva).filter(Boolean).length || filasPrecios.length}</b> presentación(es)
            </span>
          </div>

          <div style={{ overflowX: 'auto' }}>
            <table style={{ width: '100%', borderCollapse: 'collapse', fontSize: '0.83rem' }}>
              <thead>
                <tr style={{ background: '#0f172a' }}>
                  <th style={thStyle}>
                    <input
                      type="checkbox"
                      checked={todasMarcadas}
                      onChange={(e) => {
                        const next = {};
                        if (e.target.checked) filasPrecios.forEach((f) => { next[f.unidad.idProductoUnidad] = true; });
                        setSeleccionMasiva(next);
                      }}
                    />
                  </th>
                  <th style={thStyle}>Ítem / Presentación</th>
                  <th style={thStyle}>Categoría</th>
                  <th style={{ ...thStyle, textAlign: 'right' }}>Costo ($)</th>
                  <th style={{ ...thStyle, textAlign: 'right' }}>Margen Cat.</th>
                  <th style={{ ...thStyle, textAlign: 'right' }}>Precio 1 ($)</th>
                  <th style={{ ...thStyle, textAlign: 'right' }}>Precio 2 ($)</th>
                  <th style={{ ...thStyle, textAlign: 'right' }}>Precio 3 ($)</th>
                  <th style={{ ...thStyle, textAlign: 'right' }}>Ref. Bs (P1)</th>
                </tr>
              </thead>
              <tbody>
                {filasPrecios.length === 0 ? (
                  <tr>
                    <td colSpan="9" style={{ ...tdStyle, textAlign: 'center', color: '#94a3b8', padding: '24px' }}>
                      No hay presentaciones para mostrar con los filtros actuales.
                    </td>
                  </tr>
                ) : filasPrecios.map((f) => {
                  const idU = f.unidad.idProductoUnidad;
                  const val = obtenerPrecioFila(f);
                  const modificado = val.precio1 !== f.precio1Orig || val.precio2 !== f.precio2Orig || val.precio3 !== f.precio3Orig;
                  const costoEq = Number(f.producto.costoUnitarioBase || 0) * Number(f.unidad.cantidadEquivalente || 1);

                  return (
                    <tr key={idU} style={{ background: modificado ? '#172554' : 'transparent' }}>
                      <td style={tdStyle}>
                        <input
                          type="checkbox"
                          checked={Boolean(seleccionMasiva[idU])}
                          onChange={(e) => setSeleccionMasiva({ ...seleccionMasiva, [idU]: e.target.checked })}
                        />
                      </td>
                      <td style={tdStyle}>
                        <b>{f.producto.descripcion}</b>
                        <span style={{ display: 'block', fontSize: '0.73rem', color: '#94a3b8' }}>
                          <code>{f.producto.codigoProd}</code> · {f.unidad.nombreUnidad} (x{f.unidad.cantidadEquivalente})
                        </span>
                      </td>
                      <td style={tdStyle}>{f.categoriaNombre}</td>
                      <td style={{ ...tdStyle, textAlign: 'right', color: '#94a3b8' }}>${fmt(costoEq)}</td>
                      <td style={{ ...tdStyle, textAlign: 'right', color: '#34d399' }}>{f.margenCategoria.toFixed(1)}%</td>
                      <td style={{ ...tdStyle, textAlign: 'right' }}>
                        <input
                          type="number"
                          step="0.0001"
                          min="0"
                          value={val.precio1}
                          onChange={(e) => cambiarPrecioCelda(f, 'precio1', e.target.value)}
                          style={{ ...inputStyle, width: '92px', textAlign: 'right', padding: '5px 7px', borderColor: val.precio1 !== f.precio1Orig ? '#38bdf8' : '#475569' }}
                        />
                      </td>
                      <td style={{ ...tdStyle, textAlign: 'right' }}>
                        <input
                          type="number"
                          step="0.0001"
                          min="0"
                          value={val.precio2}
                          onChange={(e) => cambiarPrecioCelda(f, 'precio2', e.target.value)}
                          style={{ ...inputStyle, width: '92px', textAlign: 'right', padding: '5px 7px', borderColor: val.precio2 !== f.precio2Orig ? '#38bdf8' : '#475569' }}
                        />
                      </td>
                      <td style={{ ...tdStyle, textAlign: 'right' }}>
                        <input
                          type="number"
                          step="0.0001"
                          min="0"
                          value={val.precio3}
                          onChange={(e) => cambiarPrecioCelda(f, 'precio3', e.target.value)}
                          style={{ ...inputStyle, width: '92px', textAlign: 'right', padding: '5px 7px', borderColor: val.precio3 !== f.precio3Orig ? '#38bdf8' : '#475569' }}
                        />
                      </td>
                      <td style={{ ...tdStyle, textAlign: 'right', color: '#60a5fa', fontWeight: 'bold' }}>
                        {tasaCambio > 0 ? fmt(val.precio1 * tasaCambio) : '—'}
                      </td>
                    </tr>
                  );
                })}
              </tbody>
            </table>
          </div>
        </div>
      )}

      {/* MODAL UNIFICADO DE PRODUCTO / SERVICIO */}
      {modalAbierto && (
        <div style={{
          position: 'fixed', inset: 0, background: 'rgba(0,0,0,0.7)',
          display: 'flex', justifyContent: 'center', alignItems: 'center', zIndex: 1000, padding: '16px'
        }}>
          <div style={{ ...cardStyle, width: '100%', maxWidth: '940px', maxHeight: '92vh', overflowY: 'auto', marginBottom: 0 }}>
            <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', marginBottom: '16px', borderBottom: '1px solid #334155', paddingBottom: '10px' }}>
              <h3 style={{ margin: 0, color: '#38bdf8' }}>
                {productoForm.isNew ? '✨ Nuevo Producto o Servicio' : `📦 Editando: ${productoForm.descripcion}`}
              </h3>
              <button type="button" onClick={() => setModalAbierto(false)} style={{ border: 'none', background: '#334155', color: '#fff', borderRadius: '6px', padding: '4px 10px', cursor: 'pointer' }}>✕</button>
            </div>

            {/* Datos básicos */}
            <div style={{ display: 'grid', gridTemplateColumns: '1fr 2fr 1fr', gap: '12px', marginBottom: '14px' }}>
              <div>
                <label style={labelStyle}>Código *</label>
                <input
                  disabled={!productoForm.isNew}
                  value={productoForm.codigoProd}
                  onChange={(e) => setProductoForm({ ...productoForm, codigoProd: e.target.value.toUpperCase() })}
                  style={inputStyle}
                  placeholder="Ej. MED-001"
                />
              </div>
              <div>
                <label style={labelStyle}>Descripción Comercial *</label>
                <input
                  value={productoForm.descripcion}
                  onChange={(e) => setProductoForm({ ...productoForm, descripcion: e.target.value })}
                  style={inputStyle}
                  placeholder="Nombre completo del producto o servicio clínico..."
                />
                {mostrarDescripcionCorta && (
                  <div style={{ marginTop: '8px' }}>
                    <label style={{ ...labelStyle, color: '#93c5fd' }}>
                      Descripción Corta Ticket (HKA80) · <span style={{ color: (productoForm.descripcionCorta || '').length > 36 ? '#f87171' : '#34d399' }}>{(productoForm.descripcionCorta || '').length}/36</span>
                    </label>
                    <input
                      maxLength={36}
                      value={productoForm.descripcionCorta || ''}
                      onChange={(e) => setProductoForm({ ...productoForm, descripcionCorta: e.target.value })}
                      style={inputStyle}
                      placeholder="Ej. WHISKY BUCHANANS 12A 750ML"
                    />
                  </div>
                )}
              </div>
              <div>
                <label style={labelStyle}>Código de Barras</label>
                <input
                  value={productoForm.codigoBarras}
                  onChange={(e) => setProductoForm({ ...productoForm, codigoBarras: e.target.value })}
                  style={inputStyle}
                  placeholder="Escanee o escriba..."
                />
              </div>
            </div>

            {/* Configuración financiera y clínica */}
            <div style={{
              display: 'grid', gridTemplateColumns: 'repeat(auto-fit, minmax(170px, 1fr))', gap: '12px',
              padding: '14px', background: '#0f172a', borderRadius: '10px', border: '1px solid #334155', marginBottom: '14px'
            }}>
              <div>
                <label style={labelStyle}>Categoría *</label>
                <div style={{ display: 'flex', gap: '6px' }}>
                  <select
                    value={productoForm.idCategoria}
                    onChange={(e) => setProductoForm({ ...productoForm, idCategoria: e.target.value })}
                    style={{ ...inputStyle, flex: 1 }}
                  >
                    <option value="">Seleccione…</option>
                    {categorias.map((cat) => (
                      <option key={cat.idCategoria} value={cat.idCategoria}>
                        {cat.nombre} ({Number(cat.porcentajeMargen || 0)}%)
                      </option>
                    ))}
                  </select>
                  <button
                    type="button"
                    onClick={() => setModalCategoriasOpen(true)}
                    title="Gestionar categorías"
                    style={{ background: '#334155', color: '#fff', border: 'none', borderRadius: '6px', padding: '0 9px', cursor: 'pointer' }}
                  >
                    ⚙️
                  </button>
                </div>
              </div>

              <div>
                <label style={labelStyle}>Tasa IVA *</label>
                <select
                  value={productoForm.idTasaIVA}
                  onChange={(e) => {
                    const nuevaTasaId = e.target.value;
                    setProductoForm((prev) => {
                      const sugerida = sugerirClasificacionFiscal(prev.naturalezaItem, nuevaTasaId, tasasIva);
                      const tasaObj = tasasIva.find((t) => String(t.idTasaIVA) === String(nuevaTasaId));
                      const esGravada = Number(tasaObj?.porcentaje ?? 0) > 0;
                      const catNext = prev.naturalezaItem === 'HONORARIO'
                        ? 'HONORARIOS_TERCEROS'
                        : (esGravada && prev.naturalezaItem !== 'COMIDA' ? 'GRAVADOS_OTROS' : sugerida.categoriaFiscalClinica);
                      return {
                        ...prev,
                        idTasaIVA: nuevaTasaId,
                        categoriaFiscalClinica: catNext,
                        esInsumoDescartable: catNext === 'ATENCION_CLINICA' && prev.naturalezaItem === 'PRODUCTO' ? prev.esInsumoDescartable : false
                      };
                    });
                  }}
                  style={inputStyle}
                >
                  <option value="">Seleccione…</option>
                  {tasasIva.map((t) => (
                    <option key={t.idTasaIVA} value={t.idTasaIVA}>
                      {t.nombre || t.descripcion || `${t.porcentaje}%`} ({t.porcentaje}%)
                    </option>
                  ))}
                </select>
              </div>

              <div>
                <label style={labelStyle}>{perfilEmpresa === 'ERP_CLINICA' ? 'Naturaleza Clínica *' : 'Tipo de Ítem *'}</label>
                <select
                  value={productoForm.naturalezaItem}
                  onChange={(e) => {
                    const naturaleza = e.target.value;
                    setProductoForm((prev) => {
                      let conceptoId = prev.conceptoOperacionalId;
                      if (naturaleza === 'HONORARIO') {
                        const exacto = conceptosOperacionales.find((c) => String(c.cuentaContable || '').trim() === '2.1.1.1.08');
                        const primero21 = exacto || conceptosOperacionales.find((c) => esCuentaPasivoHonorario(c.cuentaContable));
                        conceptoId = primero21 ? String(primero21.id) : '';
                      } else {
                        const actualObj = conceptosOperacionales.find((c) => String(c.id) === String(conceptoId));
                        if (prev.naturalezaItem === 'HONORARIO' || esCuentaPasivoHonorario(actualObj?.cuentaContable)) {
                          conceptoId = '';
                        }
                      }
                      const sugerida = sugerirClasificacionFiscal(naturaleza, prev.idTasaIVA, tasasIva);
                      return {
                        ...prev,
                        naturalezaItem: naturaleza,
                        controlaInventario: naturaleza === 'PRODUCTO',
                        tipoArt: naturaleza === 'PRODUCTO' ? 'Bien' : 'Servicio',
                        conceptoOperacionalId: conceptoId,
                        categoriaFiscalClinica: sugerida.categoriaFiscalClinica,
                        esInsumoDescartable: sugerida.esInsumoDescartable
                      };
                    });
                  }}
                  style={inputStyle}
                >
                  {(perfilEmpresa === 'ERP_CLINICA'
                    ? NATURALEZAS
                    : NATURALEZAS.filter((n) => n.valor === 'PRODUCTO' || n.valor === 'SERVICIO')
                  ).map((n) => (
                    <option key={n.valor} value={n.valor}>
                      {perfilEmpresa !== 'ERP_CLINICA' && n.valor === 'SERVICIO' ? 'Servicio Comercial / Profesional' : (perfilEmpresa !== 'ERP_CLINICA' && n.valor === 'PRODUCTO' ? 'Producto / Mercancía' : n.etiqueta)}
                    </option>
                  ))}
                </select>
              </div>

              {perfilEmpresa === 'ERP_CLINICA' && (
              <div>
                <label style={labelStyle}>Categoría Fiscal Clínica *</label>
                <select
                  value={productoForm.categoriaFiscalClinica || 'ATENCION_CLINICA'}
                  disabled={productoForm.naturalezaItem === 'HONORARIO'}
                  onChange={(e) => {
                    const cat = e.target.value;
                    setProductoForm((prev) => ({
                      ...prev,
                      categoriaFiscalClinica: cat,
                      esInsumoDescartable: cat === 'ATENCION_CLINICA' && prev.naturalezaItem === 'PRODUCTO'
                        ? prev.esInsumoDescartable
                        : false
                    }));
                  }}
                  style={inputStyle}
                >
                  {CATEGORIAS_FISCALES_CLINICA.map((c) => (
                    <option key={c.valor} value={c.valor}>{c.etiqueta}</option>
                  ))}
                </select>
                {productoForm.categoriaFiscalClinica === 'ATENCION_CLINICA' && productoForm.naturalezaItem === 'PRODUCTO' && (
                  <label style={{ display: 'flex', alignItems: 'center', gap: '6px', marginTop: '6px', fontSize: '0.74rem', color: '#fcd34d', cursor: 'pointer' }}>
                    <input
                      type="checkbox"
                      checked={Boolean(productoForm.esInsumoDescartable)}
                      onChange={(e) => setProductoForm({ ...productoForm, esInsumoDescartable: e.target.checked })}
                    />
                    Insumo médico-quirúrgico descartable (accesorio a atención clínica)
                  </label>
                )}
              </div>
              )}

              <div>
                <label style={labelStyle}>Sujeción a Retención ISLR (Decreto 1.808)</label>
                <select
                  value={productoForm.sujetoRetencionIslr ?? ''}
                  onChange={(e) => setProductoForm({ ...productoForm, sujetoRetencionIslr: e.target.value })}
                  style={inputStyle}
                >
                  <option value="">Automático (Sí si es Servicio, No si es Bien/Inventario)</option>
                  <option value="true">Sí — Siempre sujeto a ISLR</option>
                  <option value="false">No — Excluido de ISLR</option>
                </select>
              </div>

              <div>
                <label style={labelStyle}>Concepto Contable (VENTA) *</label>
                <select
                  value={productoForm.conceptoOperacionalId}
                  onChange={(e) => setProductoForm({ ...productoForm, conceptoOperacionalId: e.target.value })}
                  style={inputStyle}
                >
                  <option value="">Seleccione…</option>
                  {conceptosAMostrar.map((c) => (
                    <option key={c.id} value={c.id}>
                      {c.nombreMostrar || c.nombreConcepto || c.nombre} ({c.cuentaContable})
                    </option>
                  ))}
                </select>
                {productoForm.naturalezaItem === 'HONORARIO' && conceptosAMostrar.length === 0 && (
                  <div style={{
                    marginTop: '6px',
                    padding: '6px 8px',
                    background: 'rgba(217, 119, 6, 0.14)',
                    border: '1px solid #d97706',
                    borderRadius: '6px',
                    color: '#fbbf24',
                    fontSize: '0.73rem',
                    lineHeight: '1.35'
                  }}>
                    ⚠️ Falta un concepto tipo <b>VENTA</b> con cuenta <b>2.1.1.1.08</b> (Honorarios Médicos por Pagar). Créelo en 🧮 Conceptos → VENTA.
                  </div>
                )}
              </div>

              <div>
                <label style={labelStyle}>Costo Base ($)</label>
                <input
                  type="number"
                  step="0.01"
                  min="0"
                  value={productoForm.costoUnitarioBase}
                  onChange={(e) => {
                    const val = e.target.value;
                    const numCosto = parseFloat(val) || 0;
                    setProductoForm((prev) => ({
                      ...prev,
                      costoUnitarioBase: val,
                      unidades: (autoProponerMargenEmpresa && tieneMargenesEmpresa && numCosto > 0)
                        ? prev.unidades.map((u) => aplicarMargenesEmpresaAUnidad(u, numCosto))
                        : prev.unidades
                    }));
                  }}
                  style={inputStyle}
                />
              </div>

              <div>
                <label style={labelStyle}>Stock Mínimo</label>
                <input
                  type="number"
                  step="0.01"
                  min="0"
                  value={productoForm.stockMinimo}
                  onChange={(e) => setProductoForm({ ...productoForm, stockMinimo: e.target.value })}
                  disabled={productoForm.naturalezaItem !== 'PRODUCTO'}
                  style={inputStyle}
                />
              </div>
            </div>

            {productoForm.naturalezaItem === 'COMIDA' && (
              <div style={{
                display: 'grid', gridTemplateColumns: '1fr 1fr 1fr', gap: '12px',
                padding: '12px', background: '#2d1e0f', border: '1px solid #d97706', borderRadius: '8px', marginBottom: '14px'
              }}>
                <div>
                  <label style={{ ...labelStyle, color: '#fcd34d' }}>Costo Servicio Tercero ($)</label>
                  <input
                    type="number"
                    step="0.01"
                    min="0"
                    value={productoForm.costoServicioBase}
                    onChange={(e) => actualizarCostoMargenComida('costoServicioBase', e.target.value)}
                    style={inputStyle}
                  />
                </div>
                <div>
                  <label style={{ ...labelStyle, color: '#fcd34d' }}>% Margen Defecto</label>
                  <input
                    type="number"
                    step="0.5"
                    min="0"
                    value={productoForm.porcentajeMargenDefecto}
                    onChange={(e) => actualizarCostoMargenComida('porcentajeMargenDefecto', e.target.value)}
                    style={inputStyle}
                  />
                </div>
                <div>
                  <label style={{ ...labelStyle, color: '#6ee7b7' }}>Precio Sugerido ($)</label>
                  <input
                    type="text"
                    readOnly
                    value={`$${fmt(round2(Number(productoForm.costoServicioBase || 0) * (1 + Number(productoForm.porcentajeMargenDefecto || 0) / 100)))}`}
                    style={{ ...inputStyle, color: '#6ee7b7', fontWeight: 'bold' }}
                  />
                </div>
              </div>
            )}

            {/* Opciones extra */}
            <div style={{ display: 'flex', gap: '20px', alignItems: 'center', flexWrap: 'wrap', marginBottom: '16px', fontSize: '0.84rem' }}>
              <label style={{ display: 'flex', alignItems: 'center', gap: '6px', cursor: 'pointer' }}>
                <input
                  type="checkbox"
                  checked={productoForm.permiteDesglose}
                  onChange={(e) => setProductoForm({ ...productoForm, permiteDesglose: e.target.checked })}
                />
                Permite desglose por unidad menor
              </label>
            </div>

            {habilitarModuloLicores && (
              <div style={{
                padding: '12px',
                background: '#1c1917',
                border: '1px solid #d97706',
                borderRadius: '10px',
                marginBottom: '16px'
              }}>
                <div style={{ fontSize: '0.82rem', fontWeight: 'bold', color: '#fbbf24', marginBottom: '10px' }}>
                  🍾 Especies Alcohólicas / Módulo Especializado de Licores
                </div>
                <div style={{ display: 'grid', gridTemplateColumns: 'repeat(auto-fit, minmax(140px, 1fr))', gap: '10px', alignItems: 'end' }}>
                  <div>
                    <label style={labelStyle}>Capacidad (Volumen)</label>
                    <input
                      type="number"
                      step="0.0001"
                      min="0"
                      value={productoForm.capacidadLitros}
                      onChange={(e) => setProductoForm({ ...productoForm, capacidadLitros: e.target.value })}
                      placeholder="Ej. 0.7500"
                      style={inputStyle}
                    />
                  </div>
                  <div>
                    <label style={labelStyle}>Unidad Cap.</label>
                    <select
                      value={productoForm.unidadCapacidad || 'ML'}
                      onChange={(e) => setProductoForm({ ...productoForm, unidadCapacidad: e.target.value })}
                      style={inputStyle}
                    >
                      <option value="LTS">LTS</option>
                      <option value="ML">ML</option>
                      <option value="GRS">GRS</option>
                    </select>
                  </div>
                  <div>
                    <label style={labelStyle}>Grados Alcohol (°GL)</label>
                    <input
                      type="number"
                      step="0.01"
                      min="0"
                      max="100"
                      value={productoForm.gradosAlcohol}
                      onChange={(e) => setProductoForm({ ...productoForm, gradosAlcohol: e.target.value })}
                      placeholder="Ej. 40.00"
                      style={inputStyle}
                    />
                  </div>
                  <div>
                    <label style={labelStyle}>Origen Especie</label>
                    <select
                      value={productoForm.origenEspecie || ''}
                      onChange={(e) => setProductoForm({ ...productoForm, origenEspecie: e.target.value })}
                      style={inputStyle}
                    >
                      <option value="">— No especificado —</option>
                      <option value="NACIONAL">NACIONAL</option>
                      <option value="IMPORTADO">IMPORTADO</option>
                    </select>
                  </div>
                  <div style={{ display: 'flex', flexDirection: 'column', gap: '4px' }}>
                    <label style={{ display: 'flex', alignItems: 'center', gap: '6px', cursor: 'pointer', fontSize: '0.8rem', color: '#fde68a' }}>
                      <input
                        type="checkbox"
                        checked={Boolean(productoForm.manejaImpuestoLicor)}
                        onChange={(e) => setProductoForm({ ...productoForm, manejaImpuestoLicor: e.target.checked })}
                      />
                      Impuesto especial / licor
                    </label>
                    {productoForm.manejaImpuestoLicor && (
                      <input
                        type="number"
                        step="0.01"
                        min="0"
                        value={productoForm.impuestoLicorPorcentaje}
                        onChange={(e) => setProductoForm({ ...productoForm, impuestoLicorPorcentaje: parseFloat(e.target.value) || 0 })}
                        placeholder="% Imp."
                        style={inputStyle}
                      />
                    )}
                  </div>
                </div>
              </div>
            )}

            {/* Presentaciones y Precios */}
            <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', flexWrap: 'wrap', gap: '8px', marginBottom: '10px' }}>
              <div>
                <h4 style={{ margin: 0, color: '#34d399' }}>💰 Presentaciones de Venta y Precios Base ($)</h4>
                <div style={{ fontSize: '0.72rem', color: '#94a3b8', marginTop: '2px' }}>
                  Precios base sin IVA hasta 4 decimales o escriba el <b>PVP c/IVA</b> deseado en <b>P1, P2 o P3</b> (ej. <code>1.00</code> o <code>24.00</code>) para calcular la base exacta.
                </div>
                <label style={{ display: 'inline-flex', alignItems: 'center', gap: '6px', marginTop: '4px', fontSize: '0.75rem', color: '#93c5fd', cursor: 'pointer' }}>
                  <input
                    type="checkbox"
                    checked={autoProponerMargenEmpresa}
                    onChange={(e) => setAutoProponerMargenEmpresa(e.target.checked)}
                  />
                  Auto-proponer P1/P2/P3 al cambiar Costo Base
                </label>
              </div>
              <div style={{ display: 'flex', gap: '8px', flexWrap: 'wrap' }}>
                <button
                  type="button"
                  onClick={() => setModalUnidadesOpen(true)}
                  style={{ background: '#334155', color: '#fff', border: 'none', borderRadius: '6px', padding: '6px 10px', cursor: 'pointer', fontSize: '0.78rem' }}
                >
                  ⚙️ Unidades
                </button>
                <button
                  type="button"
                  onClick={aplicarMargenCategoriaAUnidades}
                  style={{ background: '#d97706', color: '#fff', border: 'none', borderRadius: '6px', padding: '6px 10px', cursor: 'pointer', fontSize: '0.78rem', fontWeight: 'bold' }}
                >
                  📐 Sugerir P1 por Margen
                </button>
                <button
                  type="button"
                  onClick={proponerPreciosEmpresaAUnidades}
                  style={{ background: '#0284c7', color: '#fff', border: 'none', borderRadius: '6px', padding: '6px 10px', cursor: 'pointer', fontSize: '0.78rem', fontWeight: 'bold' }}
                >
                  📐 Proponer P1/P2/P3 (% Empresa)
                </button>
                <button
                  type="button"
                  onClick={agregarUnidadVenta}
                  style={{ background: '#2563eb', color: '#fff', border: 'none', borderRadius: '6px', padding: '6px 12px', cursor: 'pointer', fontSize: '0.78rem', fontWeight: 'bold' }}
                >
                  + Presentación
                </button>
              </div>
            </div>

            <div style={{ overflowX: 'auto' }}>
              <table style={{ width: '100%', borderCollapse: 'collapse', fontSize: '0.82rem' }}>
                <thead>
                  <tr style={{ background: '#0f172a' }}>
                    <th style={thStyle}>Presentación</th>
                    <th style={thStyle}>Equiv.</th>
                    <th style={thStyle}>Cód. Barras Unidad</th>
                    <th style={thStyle}>Precio 1 ($) / PVP</th>
                    <th style={thStyle}>Precio 2 ($) / PVP</th>
                    <th style={thStyle}>Precio 3 ($) / PVP</th>
                    <th style={{ ...thStyle, textAlign: 'right' }}>Ref. PVP (Bs.)</th>
                    <th style={thStyle}></th>
                  </tr>
                </thead>
                <tbody>
                  {productoForm.unidades.map((u, idx) => {
                    const tasaModalObj = tasasIva.find((t) => String(t.idTasaIVA) === String(productoForm.idTasaIVA));
                    const pctModal = Number(tasaModalObj?.porcentaje ?? 0);
                    const pvpP1 = calcularPvpLinea(u.precio1 || 0, pctModal, tasaCambio);
                    const pvpP2 = Number(u.precio2 || 0) > 0 ? calcularPvpLinea(u.precio2, pctModal, tasaCambio) : null;
                    const pvpP3 = Number(u.precio3 || 0) > 0 ? calcularPvpLinea(u.precio3, pctModal, tasaCambio) : null;
                    const renderPrecioConPvp = (campoBase, labelNiv) => {
                      const keyDraft = `${idx}-${campoBase}`;
                      const pvpCalc = calcularPvpLinea(u[campoBase] || 0, pctModal, tasaCambio);
                      const valPvp = pvpDrafts[keyDraft] !== undefined
                        ? pvpDrafts[keyDraft]
                        : (pvpCalc.pvpUsd > 0 ? pvpCalc.pvpUsd.toFixed(2) : '');
                      return (
                        <td style={tdStyle}>
                          <input
                            type="number"
                            step="0.0001"
                            min="0"
                            placeholder="Base $"
                            title={`Precio base ${labelNiv} sin IVA (hasta 4 decimales)`}
                            value={u[campoBase]}
                            onChange={(e) => handleUnidadChange(idx, campoBase, e.target.value)}
                            style={{ ...inputStyle, width: '92px' }}
                          />
                          <div style={{ display: 'flex', alignItems: 'center', gap: '4px', marginTop: '4px' }}>
                            <span style={{ fontSize: '0.66rem', color: '#93c5fd', whiteSpace: 'nowrap' }}>PVP:</span>
                            <input
                              type="number"
                              step="0.01"
                              min="0"
                              placeholder="c/IVA"
                              title={`Escriba el PVP ${labelNiv} con IVA deseado (ej. 1.00 o 24.00) para calcular los 4 decimales de la base sin IVA`}
                              value={valPvp}
                              onChange={(e) => {
                                const txt = e.target.value;
                                setPvpDrafts((p) => ({ ...p, [keyDraft]: txt }));
                                const pvpNum = parseFloat(txt);
                                if (!Number.isNaN(pvpNum) && pvpNum >= 0) {
                                  handleUnidadChange(idx, campoBase, baseDesdePvpUsd(pvpNum, pctModal));
                                } else if (txt === '') {
                                  handleUnidadChange(idx, campoBase, 0);
                                }
                              }}
                              onBlur={() => setPvpDrafts((p) => {
                                const next = { ...p };
                                delete next[keyDraft];
                                return next;
                              })}
                              style={{ ...inputStyle, width: '64px', textAlign: 'right', padding: '3px 5px', fontSize: '0.74rem', borderColor: '#3b82f6', color: '#93c5fd', fontWeight: 'bold' }}
                            />
                          </div>
                        </td>
                      );
                    };
                    return (
                    <tr key={idx}>
                      <td style={tdStyle}>
                        <select
                          value={u.idUnidad || ''}
                          onChange={(e) => {
                            const idSel = parseInt(e.target.value, 10);
                            const info = unidadesMedida.find((um) => (um.idUnidad || um.IdUnidad) === idSel);
                            setProductoForm((prev) => {
                              const nuevas = [...prev.unidades];
                              nuevas[idx] = {
                                ...nuevas[idx],
                                idUnidad: idSel || '',
                                nombreUnidad: info ? (info.nombreUnidad || info.nombre || '').toUpperCase() : ''
                              };
                              return { ...prev, unidades: nuevas };
                            });
                          }}
                          style={{ ...inputStyle, minWidth: '120px' }}
                        >
                          <option value="">Seleccione…</option>
                          {unidadesMedida.map((um) => (
                            <option key={um.idUnidad || um.IdUnidad} value={um.idUnidad || um.IdUnidad}>
                              {um.nombreUnidad || um.nombre}
                            </option>
                          ))}
                        </select>
                      </td>
                      <td style={tdStyle}>
                        <input
                          type="number"
                          step="0.01"
                          min="0.0001"
                          value={u.cantidadEquivalente}
                          onChange={(e) => handleUnidadChange(idx, 'cantidadEquivalente', e.target.value)}
                          style={{ ...inputStyle, width: '72px' }}
                        />
                      </td>
                      <td style={tdStyle}>
                        <input
                          type="text"
                          value={u.CodigoBarras || ''}
                          onChange={(e) => handleUnidadChange(idx, 'CodigoBarras', e.target.value)}
                          disabled={productoForm.naturalezaItem !== 'PRODUCTO'}
                          placeholder="Opcional..."
                          style={{ ...inputStyle, width: '115px' }}
                        />
                      </td>
                      {renderPrecioConPvp('precio1', 'P1')}
                      {renderPrecioConPvp('precio2', 'P2')}
                      {renderPrecioConPvp('precio3', 'P3')}
                      <td style={{ ...tdStyle, textAlign: 'right', color: '#34d399', fontWeight: 'bold', whiteSpace: 'nowrap', fontSize: '0.75rem' }}>
                        <div>P1: {tasaCambio > 0 ? `${fmt(pvpP1.pvpBs)} Bs` : '—'}</div>
                        {pvpP2 && <div style={{ color: '#fbbf24' }}>P2: {tasaCambio > 0 ? `${fmt(pvpP2.pvpBs)} Bs` : '—'}</div>}
                        {pvpP3 && <div style={{ color: '#c084fc' }}>P3: {tasaCambio > 0 ? `${fmt(pvpP3.pvpBs)} Bs` : '—'}</div>}
                      </td>
                      <td style={tdStyle}>
                        <button
                          type="button"
                          onClick={() => eliminarUnidadVenta(idx)}
                          style={{ background: '#dc2626', color: '#fff', border: 'none', borderRadius: '5px', padding: '4px 8px', cursor: 'pointer' }}
                        >
                          ✕
                        </button>
                      </td>
                    </tr>
                    );
                  })}
                </tbody>
              </table>
            </div>

            {errorModal && (
              <div style={{
                marginTop: '14px',
                padding: '10px 12px',
                background: 'rgba(220, 38, 38, 0.16)',
                border: '1px solid #ef4444',
                borderRadius: '8px',
                color: '#fca5a5',
                fontSize: '0.84rem',
                fontWeight: 'bold'
              }}>
                ❌ {errorModal}
              </div>
            )}

            <div style={{ display: 'flex', gap: '12px', marginTop: '14px', borderTop: '1px solid #334155', paddingTop: '14px' }}>
              <button
                type="button"
                onClick={() => setModalAbierto(false)}
                style={{ flex: 1, background: '#475569', color: '#fff', border: 'none', borderRadius: '8px', padding: '10px', cursor: 'pointer', fontWeight: 'bold' }}
              >
                Cancelar
              </button>
              <button
                type="button"
                onClick={guardarCambios}
                disabled={guardando}
                style={{ flex: 2, background: '#059669', color: '#fff', border: 'none', borderRadius: '8px', padding: '10px', cursor: guardando ? 'wait' : 'pointer', fontWeight: 'bold', opacity: guardando ? 0.7 : 1 }}
              >
                {guardando ? '⏳ Guardando…' : '💾 Guardar Producto / Servicio'}
              </button>
            </div>
          </div>
        </div>
      )}

      {/* MODAL SECUNDARIO: UNIDADES DE MEDIDA */}
      {modalUnidadesOpen && (
        <div style={{ position: 'fixed', inset: 0, background: 'rgba(0,0,0,0.75)', display: 'flex', justifyContent: 'center', alignItems: 'center', zIndex: 1200, padding: '16px' }}>
          <div style={{ ...cardStyle, width: '100%', maxWidth: '480px', marginBottom: 0 }}>
            <div style={{ display: 'flex', justifyContent: 'space-between', marginBottom: '12px' }}>
              <h3 style={{ margin: 0, color: '#38bdf8' }}>⚙️ Catálogo de Unidades</h3>
              <button type="button" onClick={() => setModalUnidadesOpen(false)} style={{ border: 'none', background: '#334155', color: '#fff', borderRadius: '6px', padding: '4px 9px', cursor: 'pointer' }}>✕</button>
            </div>

            <div style={{ display: 'flex', gap: '8px', marginBottom: '14px', flexWrap: 'wrap' }}>
              <input
                placeholder="Ej: CAJA, AMPOLLA, FRASCO, UNIDAD"
                value={unidadForm.nombreUnidad}
                onChange={(e) => setUnidadForm({ ...unidadForm, nombreUnidad: e.target.value })}
                style={{ ...inputStyle, flex: '1 1 180px' }}
              />
              <select
                value={unidadForm.codigoUnece || 'NIU'}
                onChange={(e) => setUnidadForm({ ...unidadForm, codigoUnece: e.target.value })}
                title="Código UNECE Rec 20 (Catálogo 12 Factura Digital TFHKA)"
                style={{ ...inputStyle, flex: '1 1 160px' }}
              >
                {CATALOGO_UNECE_COMUN.map((c) => (
                  <option key={c.codigo} value={c.codigo}>{c.etiqueta}</option>
                ))}
              </select>
              <button
                type="button"
                onClick={guardarUnidadCatalogo}
                disabled={loadingUnidad}
                style={{ background: unidadForm.idUnidad === 0 ? '#059669' : '#d97706', color: '#fff', border: 'none', borderRadius: '8px', padding: '8px 14px', cursor: 'pointer', fontWeight: 'bold' }}
              >
                {loadingUnidad ? '…' : (unidadForm.idUnidad === 0 ? 'Agregar' : 'Actualizar')}
              </button>
              {unidadForm.idUnidad !== 0 && (
                <button type="button" onClick={() => setUnidadForm({ idUnidad: 0, nombreUnidad: '', codigoUnece: 'NIU' })} style={{ background: '#475569', color: '#fff', border: 'none', borderRadius: '8px', padding: '8px 10px', cursor: 'pointer' }}>✕</button>
              )}
            </div>

            <div style={{ maxHeight: '280px', overflowY: 'auto' }}>
              <table style={{ width: '100%', borderCollapse: 'collapse', fontSize: '0.84rem' }}>
                <thead>
                  <tr style={{ background: '#0f172a' }}>
                    <th style={thStyle}>ID</th>
                    <th style={thStyle}>Unidad</th>
                    <th style={thStyle}>UNECE</th>
                    <th style={{ ...thStyle, textAlign: 'center' }}>Acción</th>
                  </tr>
                </thead>
                <tbody>
                  {unidadesMedida.map((u) => (
                    <tr key={u.idUnidad || u.IdUnidad}>
                      <td style={tdStyle}>{u.idUnidad || u.IdUnidad}</td>
                      <td style={tdStyle}>{u.nombreUnidad || u.Nombre || u.NombreUnidad}</td>
                      <td style={{ ...tdStyle, color: '#34d399', fontWeight: 'bold' }}>{u.codigoUnece || u.CodigoUnece || 'NIU'}</td>
                      <td style={{ ...tdStyle, textAlign: 'center' }}>
                        <button type="button" onClick={() => editarUnidadCatalogo(u)} style={{ background: '#2563eb', color: '#fff', border: 'none', borderRadius: '5px', padding: '3px 7px', cursor: 'pointer', marginRight: '5px' }}>✏️</button>
                        <button type="button" onClick={() => borrarUnidadCatalogo(u.idUnidad || u.IdUnidad)} style={{ background: '#dc2626', color: '#fff', border: 'none', borderRadius: '5px', padding: '3px 7px', cursor: 'pointer' }}>🗑️</button>
                      </td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
          </div>
        </div>
      )}

      {/* MODAL SECUNDARIO: CATEGORÍAS */}
      {modalCategoriasOpen && (
        <div style={{ position: 'fixed', inset: 0, background: 'rgba(0,0,0,0.75)', display: 'flex', justifyContent: 'center', alignItems: 'center', zIndex: 1200, padding: '16px' }}>
          <div style={{ ...cardStyle, width: '100%', maxWidth: '760px', maxHeight: '88vh', overflowY: 'auto', marginBottom: 0 }}>
            <div style={{ display: 'flex', justifyContent: 'space-between', marginBottom: '12px' }}>
              <h3 style={{ margin: 0, color: '#38bdf8' }}>📂 Categorías Rápidas</h3>
              <button type="button" onClick={() => setModalCategoriasOpen(false)} style={{ border: 'none', background: '#334155', color: '#fff', borderRadius: '6px', padding: '4px 9px', cursor: 'pointer' }}>✕</button>
            </div>

            <div style={{ display: 'grid', gridTemplateColumns: '2fr 1fr 1.6fr', gap: '8px', marginBottom: '8px', alignItems: 'end' }}>
              <div>
                <label style={labelStyle}>Nombre</label>
                <input
                  value={categoriaForm.nombreCategoria}
                  onChange={(e) => setCategoriaForm({ ...categoriaForm, nombreCategoria: e.target.value })}
                  placeholder="Nueva categoría..."
                  style={inputStyle}
                />
              </div>
              <div>
                <label style={labelStyle}>% Margen</label>
                <input
                  type="number"
                  step="0.01"
                  value={categoriaForm.porcentajeMargen}
                  onChange={(e) => setCategoriaForm({ ...categoriaForm, porcentajeMargen: e.target.value })}
                  style={inputStyle}
                />
              </div>
              <div>
                <label style={labelStyle}>Modo Impresión Fiscal</label>
                <select
                  value={categoriaForm.modoImpresionFiscal}
                  onChange={(e) => setCategoriaForm({
                    ...categoriaForm,
                    modoImpresionFiscal: e.target.value,
                    esInsumoDescartable: e.target.value === 'INTEGRADO_A_SERVICIO' ? true : categoriaForm.esInsumoDescartable
                  })}
                  style={inputStyle}
                >
                  <option value="AGRUPADO_CATEGORIA">AGRUPADO_CATEGORIA</option>
                  <option value="DETALLADO">DETALLADO</option>
                  <option value="INTEGRADO_A_SERVICIO">INTEGRADO_A_SERVICIO</option>
                </select>
              </div>
            </div>

            <div style={{ display: 'grid', gridTemplateColumns: '2fr 1.5fr auto auto', gap: '8px', marginBottom: '14px', alignItems: 'end' }}>
              <div>
                <label style={labelStyle}>Etiqueta Fiscal Resumen (Factura)</label>
                <input
                  value={categoriaForm.etiquetaFiscalResumen}
                  onChange={(e) => setCategoriaForm({ ...categoriaForm, etiquetaFiscalResumen: e.target.value })}
                  placeholder="Ej: Servicio de Enfermería y Atención Clínica Integral"
                  style={inputStyle}
                />
              </div>
              <div>
                <label style={labelStyle}>Categoría Padre Fiscal</label>
                <select
                  value={categoriaForm.categoriaPadreFiscalId}
                  onChange={(e) => setCategoriaForm({ ...categoriaForm, categoriaPadreFiscalId: e.target.value })}
                  style={inputStyle}
                >
                  <option value="">— Sin categoría padre —</option>
                  {categorias
                    .filter((c) => Number(c.idCategoria) !== Number(categoriaForm.idCategoria))
                    .map((c) => (
                      <option key={c.idCategoria} value={c.idCategoria}>{c.nombreCategoria || c.nombre}</option>
                    ))}
                </select>
              </div>
              <label style={{ display: 'flex', alignItems: 'center', gap: '6px', color: '#fbbf24', fontSize: '0.78rem', paddingBottom: '8px', cursor: 'pointer' }}>
                <input
                  type="checkbox"
                  checked={Boolean(categoriaForm.esInsumoDescartable)}
                  onChange={(e) => setCategoriaForm({ ...categoriaForm, esInsumoDescartable: e.target.checked })}
                />
                Descartable
              </label>
              <button
                type="button"
                onClick={guardarCategoriaCatalogo}
                disabled={loadingCategoria}
                style={{ background: '#059669', color: '#fff', border: 'none', borderRadius: '8px', padding: '9px 14px', cursor: 'pointer', fontWeight: 'bold' }}
              >
                {loadingCategoria ? '…' : (categoriaForm.idCategoria === 0 ? '➕' : '💾')}
              </button>
            </div>

            <table style={{ width: '100%', borderCollapse: 'collapse', fontSize: '0.82rem' }}>
              <thead>
                <tr style={{ background: '#0f172a' }}>
                  <th style={thStyle}>Categoría</th>
                  <th style={{ ...thStyle, textAlign: 'right' }}>Margen %</th>
                  <th style={thStyle}>Modo Fiscal</th>
                  <th style={thStyle}>Etiqueta / Padre</th>
                  <th style={{ ...thStyle, textAlign: 'center' }}>Acción</th>
                </tr>
              </thead>
              <tbody>
                {categorias.map((cat) => {
                  const padre = cat.categoriaPadreFiscalId
                    ? categorias.find((x) => Number(x.idCategoria) === Number(cat.categoriaPadreFiscalId))
                    : null;
                  return (
                    <tr key={cat.idCategoria}>
                      <td style={tdStyle}>
                        <b>{cat.nombreCategoria || cat.nombre}</b>
                        {cat.esInsumoDescartable && (
                          <span style={{ display: 'block', fontSize: '0.7rem', color: '#fbbf24' }}>🩹 Insumo Descartable</span>
                        )}
                      </td>
                      <td style={{ ...tdStyle, textAlign: 'right', color: '#34d399' }}>{Number(cat.porcentajeMargen || 0).toFixed(2)}%</td>
                      <td style={tdStyle}>
                        <span style={{ fontSize: '0.73rem', color: '#93c5fd' }}>{cat.modoImpresionFiscal || 'AGRUPADO_CATEGORIA'}</span>
                      </td>
                      <td style={tdStyle}>
                        <div style={{ fontSize: '0.74rem', color: '#cbd5e1' }}>{cat.etiquetaFiscalResumen || '—'}</div>
                        {padre && <div style={{ fontSize: '0.7rem', color: '#38bdf8' }}>↳ Padre: {padre.nombreCategoria || padre.nombre}</div>}
                      </td>
                      <td style={{ ...tdStyle, textAlign: 'center', whiteSpace: 'nowrap' }}>
                        <button type="button" onClick={() => editarCategoriaCatalogo(cat)} style={{ background: '#2563eb', color: '#fff', border: 'none', borderRadius: '5px', padding: '3px 7px', cursor: 'pointer', marginRight: '5px' }}>✏️</button>
                        <button type="button" onClick={() => borrarCategoriaCatalogo(cat.idCategoria)} style={{ background: '#dc2626', color: '#fff', border: 'none', borderRadius: '5px', padding: '3px 7px', cursor: 'pointer' }}>🗑️</button>
                      </td>
                    </tr>
                  );
                })}
              </tbody>
            </table>
          </div>
        </div>
      )}

      <ModalImportarProductosCsv
        abierto={modalImportarOpen}
        onCerrar={() => setModalImportarOpen(false)}
        empresaId={empresaId}
        API_URL={API_URL}
        conceptosVenta={conceptosOperacionales}
        onImportado={async () => {
          await Promise.all([cargarProductos(), cargarCategorias(), cargarUnidadesMedida()]);
        }}
        onImprimirEtiquetasImportados={(codigos) => {
          setCodigosSeleccionadosEtiquetas((prev) => Array.from(new Set([...prev, ...codigos])));
          abrirModalEtiquetas(codigos);
        }}
      />

      <ModalEtiquetasProductos
        abierto={modalEtiquetasOpen}
        onCerrar={() => setModalEtiquetasOpen(false)}
        empresaId={empresaId}
        empresaActiva={empresaActiva}
        tasaBcv={tasaCambio}
        productosTodos={productos}
        productosFiltrados={productosFiltrados}
        categorias={categorias}
        codigosIniciales={codigosParaModalEtiquetas}
        onActualizarSeleccion={(nuevosCodigos) => setCodigosSeleccionadosEtiquetas(nuevosCodigos)}
      />

      <ModalReporteProductos
        abierto={modalReporteOpen}
        onCerrar={() => setModalReporteOpen(false)}
        empresaId={empresaId}
        empresaActiva={empresaActiva}
        tasaBcv={tasaCambio}
        puedeEditar={puedeEditar}
        productosTodos={productos}
        productosFiltrados={productosFiltrados}
        categorias={categorias}
        codigosSeleccionados={codigosSeleccionadosEtiquetas}
      />
    </div>
  );
};

export default Productos;
