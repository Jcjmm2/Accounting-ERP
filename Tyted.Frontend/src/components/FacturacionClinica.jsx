import { useState, useEffect, useContext, useRef, useMemo } from 'react';
import { ConfigContext } from '../Context/ConfigContext';
import ArqueoCaja from './ArqueoCaja';
import ModalNotasYAnulacion from './Clinica/ModalNotasYAnulacion';
import InputIdentificacionFiscal from './Common/InputIdentificacionFiscal';
import BannerRefacturacionNC from './Common/BannerRefacturacionNC';
import {
  formatearDocumentoVisual,
  normalizarMayusculas,
  descomponerDocumento,
  validarDocumentoFiscal,
  esClienteEventualDoc
} from '../Utils/identificacionFiscal';
import {
  resolverCategoriaFiscalItem,
  agruparLineasResumenClinico,
  imprimirFacturaClinica,
  obtenerYImprimirDocumentoClinico
} from '../Utils/impresionClinica';
import {
  num,
  round2,
  esFechaAnteriorAVen,
  fmt2,
  fmtBs,
  METODOS_LISTA,
  infoMetodo,
  esMetodoUSD,
  crearFilaPago,
  obtenerMetodosPagoEmpresa,
  nuevoUid,
  incrementarControl,
  calcularTotalesLote,
  validarClienteParaEmisionDigital,
  crearAsignadorPagosLote,
  badgeEstadoDigital,
  abrirPdfDigitalOficial,
  reintentarTimbradoDigital,
  enviarCorreoDigital,
  rastrearCorreoDigital,
  esContribuyenteEspecial,
  calcularIgtf,
  construirRefacturacionDesdeNC
} from '../Utils/posCore';

const C = {
  bg: '#0b1220', panel: '#1e293b', panel2: '#0f172a', border: '#334155',
  text: '#e2e8f0', mute: '#94a3b8', dim: '#64748b',
  azul: '#60a5fa', verde: '#34d399', ambar: '#fbbf24', rojo: '#f87171', morado: '#a78bfa'
};

const inputEstilo = {
  background: C.panel2, color: C.text, border: '1px solid ' + C.border,
  borderRadius: '6px', padding: '7px 10px', fontSize: '0.85rem', outline: 'none',
  boxSizing: 'border-box'
};

const bEstilo = (bg) => ({
  background: bg, color: '#0b1220', border: 'none', borderRadius: '6px',
  padding: '7px 12px', cursor: 'pointer', fontWeight: 'bold', fontSize: '0.8rem'
});

const esClienteEventual = (c) => (c ? esClienteEventualDoc(c.rif, c.nombre) : false);

// RIF de persona JURÍDICA (J-/G-) vs persona natural (V-/E-/P-).
const esJuridico = (rif) => /^[JG]/.test(String(rif || '').trim().toUpperCase());

// Capacidad física calibrada para Forma Libre de Clínica Cacer (entre membrete superior y pie de imprenta)
const CAPACIDAD_LINEAS_FORMA_LIBRE = 24;

// Calcula el peso visual de líneas en Forma Libre para alertar desbordamiento de 1 hoja
const calcularPesoLineasFormaLibre = (itemsCarrito, categoriaDeFn, tasaVal, resumida = false) => {
  if (!itemsCarrito.length) return 0;
  const ordenCat = { servicio: 1, farmacia: 2, hospedaje: 3, comida: 4, honorario: 5 };
  const ordenados = [...itemsCarrito].sort((a, b) => (ordenCat[categoriaDeFn(a)] || 9) - (ordenCat[categoriaDeFn(b)] || 9));
  const seccionImpresionDe = (cat) => (cat === 'servicio' || cat === 'farmacia' ? 'gastos_clinicos' : cat);

  if (resumida) {
    const lineasRes = agruparLineasResumenClinico(ordenados, categoriaDeFn, tasaVal);
    let pesoTotal = 0;
    let seccionActual = null;
    for (const lr of lineasRes) {
      if (lr.seccion !== seccionActual) {
        pesoTotal += (seccionActual !== null ? 0.8 : 0) + 1.3;
        seccionActual = lr.seccion;
      }
      pesoTotal += lr.esTerceros ? 1.25 : 1.0;
    }
    return pesoTotal + 0.8;
  }

  let pesoTotal = 0;
  let ultimaSeccion = null;
  for (const item of ordenados) {
    const cat = categoriaDeFn(item);
    const seccion = seccionImpresionDe(cat);
    if (seccion !== ultimaSeccion) {
      pesoTotal += (ultimaSeccion !== null ? 0.8 : 0) + 1.3;
      ultimaSeccion = seccion;
    }
    pesoTotal += cat === 'honorario' ? 1.25 : 1.0;
  }
  return pesoTotal + 0.8;
};

// Cada venta clínica emite exactamente 1 única factura fiscal (sin fraccionar a una segunda hoja preimpresa)
const particionarCarritoEnFacturas = (itemsCarrito, categoriaDeFn, tasaVal) => {
  if (!itemsCarrito.length) return [];
  const ordenCat = { servicio: 1, farmacia: 2, hospedaje: 3, comida: 4, honorario: 5 };
  const ordenados = [...itemsCarrito].sort((a, b) => (ordenCat[categoriaDeFn(a)] || 9) - (ordenCat[categoriaDeFn(b)] || 9));
  return [calcularTotalesLote(ordenados, categoriaDeFn, tasaVal)];
};
const PESTANAS = [
  { id: 'todos', label: 'Todos' },
  { id: 'servicios', label: '🩺 Servicios' },
  { id: 'honorarios', label: '👨‍⚕️ Honorarios' },
  { id: 'farmacia', label: '💊 Farmacia/Insumos' },
  { id: 'hospedaje', label: '🏥 Hospitalización' },
  { id: 'comida', label: '🍽️ Alimentación' }
];

export default function FacturacionClinica() {
  const { tasa, API_URL, empresaActiva, user } = useContext(ConfigContext);
  const empresaId = Number(empresaActiva?.id ?? 0);
  const esClinica = String(empresaActiva?.tipoPerfil || 'ERP_CLINICA').toUpperCase() === 'ERP_CLINICA';
  const esSupervisor = ['AdminEmpresa', 'AdministradorSistema'].includes(empresaActiva?.rolEnEmpresa || user?.rol || '') || user?.rol === 'AdministradorSistema';

  const token = localStorage.getItem('token') || sessionStorage.getItem('token');
  const headers = () => ({ 'Content-Type': 'application/json', 'Authorization': 'Bearer ' + token });

  // --- catálogos ---
  const [clientes, setClientes] = useState([]);
  const [pacientes, setPacientes] = useState([]);
  const [medicos, setMedicos] = useState([]);
  const [productos, setProductos] = useState([]);
  const [conceptos, setConceptos] = useState([]);
  const [cuentasCaja, setCuentasCaja] = useState([]);
  const [cuentasBancarias, setCuentasBancarias] = useState([]);
  const [anticiposDisponibles, setAnticiposDisponibles] = useState([]);
  const [anticiposAplicados, setAnticiposAplicados] = useState([]);
  const [cargando, setCargando] = useState(true);

  // --- cabecera clínica ---
  const [clienteFiscal, setClienteFiscal] = useState(null);
  const [pacienteId, setPacienteId] = useState('');
  const [paciente, setPaciente] = useState('');
  const [cedulaHistoria, setCedulaHistoria] = useState('');
  const [medicoTratanteId, setMedicoTratanteId] = useState('');
  const [cartaAval, setCartaAval] = useState('');
  const [tipoFolio, setTipoFolio] = useState('CONSULTA');
  const [habitacionCama, setHabitacionCama] = useState('');

  // --- alta de cliente (pagador/aseguradora) ---
  const [modalCliente, setModalCliente] = useState(false);
  const [clienteNuevo, setClienteNuevo] = useState({ nombre: '', rif: '', tipoIdentificacion: 'RIF', direccion: '', telefono: '', email: '' });
  const [guardandoCliente, setGuardandoCliente] = useState(false);

  // --- alta de paciente (módulo clínico) ---
  const [modalPaciente, setModalPaciente] = useState(false);
  const [pacienteNuevo, setPacienteNuevo] = useState({ nombre: '', rif: '', tipoIdentificacion: 'RIF', numeroHistoriaClinica: '', historiaClinicaId: '' });
  const [guardandoPaciente, setGuardandoPaciente] = useState(false);

  // --- corrección de cédula / fusión de historia clínica (clave de supervisor) ---
  const [modalCorregirHc, setModalCorregirHc] = useState(false);
  const [historiasDisponibles, setHistoriasDisponibles] = useState([]);
  const [busqHistoria, setBusqHistoria] = useState('');
  const [formHcFusion, setFormHcFusion] = useState({
    clienteOrigenId: '',
    nuevaCedula: '',
    tipoIdentificacion: 'RIF',
    nuevoNombre: '',
    historiaClinicaDestinoId: '',
    motivo: '',
    usernameSupervisor: '',
    claveSupervisor: ''
  });
  const [ultimoControlEmitido, setUltimoControlEmitido] = useState('');
  const [guardandoHc, setGuardandoHc] = useState(false);
  const [auditoriasHc, setAuditoriasHc] = useState([]);
  const [mostrarAuditoriaHc, setMostrarAuditoriaHc] = useState(false);

  // --- alta de médico (honorarios por cuenta de terceros, LIVA Art. 10) ---
  const [modalMedico, setModalMedico] = useState(false);
  const [medicoNuevo, setMedicoNuevo] = useState({ nombreCompleto: '', rif: '', especialidad: '', registroMpps: '', porcentajeComisionClinica: '', cuentaContablePasivo: '' });
  const [guardandoMedico, setGuardandoMedico] = useState(false);

  // --- carrito y liquidación ---
  const [carrito, setCarrito] = useState([]);
  const [condicion, setCondicion] = useState('contado'); // 'contado' | 'mixto' | 'credito'
  const [financiadorTipo, setFinanciadorTipo] = useState('PACIENTE'); // 'PACIENTE' | 'CASHEA' | 'SEGURO'
  const [planesCashea, setPlanesCashea] = useState([]);
  const [planCasheaId, setPlanCasheaId] = useState('');
  const [numeroOrdenCashea, setNumeroOrdenCashea] = useState('');
  const [casheaSinInicial, setCasheaSinInicial] = useState(false);
  const [exonerarIgtf, setExonerarIgtf] = useState(false);
  const [notaCreditoReemplazo, setNotaCreditoReemplazo] = useState(null);
  const [usarTasaHistoricaOrigen, setUsarTasaHistoricaOrigen] = useState(false);
  const [usernameSupTasa, setUsernameSupTasa] = useState('');
  const [claveSupTasa, setClaveSupTasa] = useState('');
  const [pagosLista, setPagosLista] = useState(() => [
    crearFilaPago(obtenerMetodosPagoEmpresa(empresaActiva).metodoDefecto, '')
  ]);
  const [cuentaCajaId, setCuentaCajaId] = useState('');

  const { metodosActivos, metodoDefecto } = useMemo(
    () => obtenerMetodosPagoEmpresa(empresaActiva),
    [empresaActiva]
  );

  useEffect(() => {
    const id = setTimeout(() => {
      setPagosLista((prev) => {
        if (prev.length !== 1 || String(prev[0]?.monto || '').trim()) return prev;
        if (prev[0].metodoPago === metodoDefecto) return prev;
        return [{ ...prev[0], metodoPago: metodoDefecto, cuentaBancariaId: '', referencia: '' }];
      });
    }, 0);
    return () => clearTimeout(id);
  }, [empresaId, metodoDefecto]);

  // --- búsqueda ---
  const [pestana, setPestana] = useState('todos');
  const [busquedaItems, setBusquedaItems] = useState('');
  const [indiceSel, setIndiceSel] = useState(-1);
  const [mostrarResultados, setMostrarResultados] = useState(false);

  // --- ergonomía de layout (cabecera colapsable, menús compactos) ---
  const [cabeceraColapsada, setCabeceraColapsada] = useState(false);
  const [mostrarMenuHc, setMostrarMenuHc] = useState(false);
  const [mostrarSelectorCaja, setMostrarSelectorCaja] = useState(false);
  const buscadorRef = useRef(null);
  const menuHcRef = useRef(null);
  const skipFocusOpenRef = useRef(false);

  // Estado de cuentas en espera e impresión
  const [pedidosEspera, setPedidosEspera] = useState([]);
  const [mostrarEspera, setMostrarEspera] = useState(false);
  const [pedidoActivoId, setPedidoActivoId] = useState(null);
  const [cargandoPedidoId, setCargandoPedidoId] = useState(null);
  const [enviando, setEnviando] = useState(false);

  // --- Factura Resumida + Anexo No Fiscal (Opción A) y Reimpresión ---
  const [emisionResumida, setEmisionResumida] = useState(true);
  const [modalPostEmision, setModalPostEmision] = useState(null);
  const [imprimiendoDoc, setImprimiendoDoc] = useState(null);
  const [mostrarHistorial, setMostrarHistorial] = useState(false);
  const [ventasHistorial, setVentasHistorial] = useState([]);
  const [cargandoHistorial, setCargandoHistorial] = useState(false);
  const [busqHistorial, setBusqHistorial] = useState('');
  const [modalNotaAjuste, setModalNotaAjuste] = useState(null);

  // --- Control de Caja (apertura/cierre y reportes en archivo separado ControlCaja.jsx) ---
  const [cajaAbierta, setCajaAbierta] = useState(false);
  const [mostrarControlCaja, setMostrarControlCaja] = useState(false);

  // --- Modo de emisión y control preimpreso de Forma Libre (Art. 33 PA SNAT/2011/0071) ---
  const [modoEmision, setModoEmision] = useState(
    empresaActiva?.formatoEmision || (new Date() >= new Date('2027-04-19') ? 'DIGITAL' : 'FORMA_LIBRE')
  );
  const [numeroControlInicial, setNumeroControlInicial] = useState('');
  const [controlConfirmado, setControlConfirmado] = useState(false);
  const inpRef = useRef(null);

  useEffect(() => {
    if (empresaActiva?.formatoEmision) {
      setModoEmision(empresaActiva.formatoEmision);
    }
  }, [empresaActiva?.formatoEmision]);
  // =========================================================================
  // CARGAR CATÁLOGOS (una sola vez por empresa)
  // =========================================================================
  useEffect(() => {
    let activo = true;
    async function cargar() {
      setCargando(true);
      const get = async (u) => {
        const r = await fetch(API_URL + u, { headers: headers() });
        if (!r.ok) throw new Error('GET ' + u + ' -> ' + r.status);
        return r.json();
      };
      try {
        const [cli, pacs, meds, prods, catsRes, conc, ctas, bancosRes, planesCasheaRes, ultVentasRes] = await Promise.all([
          get('/Clientes?empresaId=' + empresaId),
          get('/Clientes?empresaId=' + empresaId + '&soloPacientes=true'),
          get('/Medicos?empresaId=' + empresaId),
          get('/Productos?empresaId=' + empresaId),
          get('/Categorias?empresaId=' + empresaId).catch(() => []),
          get('/conceptos-operacionales?empresaId=' + empresaId + '&tipo=VENTA'),
          get('/contabilidad/cuentas?empresaId=' + empresaId),
          get('/Bancos/cuentas?empresaId=' + empresaId).catch(() => []),
          get('/Cashea/planes?empresaId=' + empresaId).catch(() => []),
          get('/Ventas?empresaId=' + empresaId + '&origen=POS').catch(() => [])
        ]);
        if (!activo) return;
        let cliLista = Array.isArray(cli) ? cli : (cli?.$values || []);
        const tieneEventual = cliLista.some((c) => esClienteEventual(c));
        if (!tieneEventual) {
          try {
            const evRes = await get('/Clientes/buscar/EVENTUAL?empresaId=' + empresaId);
            const evLista = Array.isArray(evRes) ? evRes : (evRes?.$values || []);
            for (const ev of evLista) {
              if (!cliLista.some((c) => Number(c.id) === Number(ev.id))) {
                cliLista = [...cliLista, ev];
              }
            }
          } catch { /* sin eventual previo */ }
        }
        if (!activo) return;
        setClientes(cliLista);
        setPacientes(Array.isArray(pacs) ? pacs : (pacs?.$values || []));
        setMedicos((Array.isArray(meds) ? meds : (meds?.$values || [])).filter((m) => m.activo !== false));
        const concLista = Array.isArray(conc) ? conc : (conc?.$values || []);
        setConceptos(concLista);
        const ctasLista = Array.isArray(ctas) ? ctas : (ctas?.$values || []);
        const ctasCaja = ctasLista.filter((c) => String(c.codigoCuenta || '').startsWith('1.1.1.1'));
        setCuentasCaja(ctasCaja.length > 0 ? ctasCaja : ctasLista.filter((c) => String(c.codigoCuenta || '').startsWith('1.1.1')));
        const bancosLista = Array.isArray(bancosRes) ? bancosRes : (bancosRes?.$values || []);
        setCuentasBancarias(bancosLista.filter((b) => b.activa !== false));
        const planesLista = (Array.isArray(planesCasheaRes) ? planesCasheaRes : (planesCasheaRes?.$values || [])).filter((p) => p.activo !== false);
        setPlanesCashea(planesLista);
        if (planesLista.length > 0) setPlanCasheaId(String(planesLista[0].id));
        const prodLista = Array.isArray(prods) ? prods : (prods?.$values || []);
        const catsLista = Array.isArray(catsRes) ? catsRes : (catsRes?.$values || []);
        setProductos(aplanar(prodLista, catsLista));
        const ultVentasLista = Array.isArray(ultVentasRes) ? ultVentasRes : (ultVentasRes?.$values || []);
        ultVentasLista.sort((a, b) => Number(b.id ?? 0) - Number(a.id ?? 0));
        const ultCtrl = ultVentasLista.find((v) => /^\d{2}-\d{5,9}$/.test(String(v.numeroControl || '').trim()))?.numeroControl || '';
        setUltimoControlEmitido(String(ultCtrl).trim().toUpperCase());
      } catch (e) {
        console.error('Error cargando catálogo clínico', e);
      } finally {
        if (activo) setCargando(false);
      }
    }
    if (empresaId) cargar();
    return () => { activo = false; };
  }, [empresaId]);

  // Verifica si el usuario tiene un turno de caja abierto (etiqueta del encabezado).
  // El bloqueo de Finalizar Venta (F10) es un espejo del candado que ya aplica el
  // backend en POST /Ventas (exige CajaSesion.IsAbierta para el usuario actual).
  useEffect(() => {
    let activo = true;
    async function chequearCaja() {
      try {
        const r = await fetch(`${API_URL}/Ventas/estado-caja?empresaId=${empresaId}`, { headers: headers() });
        const abierta = r.ok ? Boolean(await r.json()) : false;
        if (activo) setCajaAbierta(abierta);
      } catch { if (activo) setCajaAbierta(false); }
    }
    if (user?.username) chequearCaja();
    return () => { activo = false; };
  }, [empresaId, user?.username]);

  const aplanar = (lista, catsLista = []) => {
    const catsPorId = new Map();
    for (const c of catsLista) {
      const cid = Number(c?.idCategoria ?? c?.IdCategoria ?? 0);
      if (cid > 0) catsPorId.set(cid, c);
    }
    const res = [];
    for (const p of lista) {
      const iva = num(p.tasaIVA?.porcentaje ?? p.porcentajeIva ?? 0);
      const units = p.unidadesDeVenta?.$values || p.unidadesDeVenta || [];
      for (const u of units) {
        const naturaleza = p.naturalezaItem || (p.esServicio ? 'SERVICIO' : 'PRODUCTO');
        const costoComida = num(p.costoServicioBase ?? 0);
        const margenComida = num(p.porcentajeMargenDefecto ?? 0);
        const cat = p.categoria || catsPorId.get(Number(p.idCategoria ?? 0)) || null;
        const modoImp = cat?.modoImpresionFiscal || null;
        const padreId = cat?.categoriaPadreFiscalId ? Number(cat.categoriaPadreFiscalId) : null;
        const catPadre = padreId ? (catsPorId.get(padreId) || null) : null;
        const esDescCat = Boolean(cat?.esInsumoDescartable || String(modoImp || '').toUpperCase() === 'INTEGRADO_A_SERVICIO');
        res.push({
          idProductoUnidad: Number(u.idProductoUnidad),
          codigoProd: p.codigoProd,
          descripcion: p.descripcion,
          unidad: u.nombreUnidad,
          esServicio: Boolean(p.esServicio),
          conceptoOperacionalId: p.conceptoOperacionalId ?? null,
          precioMonedaBase: naturaleza === 'COMIDA'
            ? round2(costoComida * (1 + margenComida / 100))
            : num(u.precioMonedaBase ?? 0),
          porcentajeIva: iva,
          stockActual: num(p.stockActual ?? 0),
          naturalezaItem: naturaleza,
          idCategoria: p.idCategoria ?? cat?.idCategoria ?? null,
          categoriaId: p.idCategoria ?? cat?.idCategoria ?? null,
          categoriaNombre: cat?.nombre ?? null,
          modoImpresionFiscal: modoImp,
          etiquetaFiscalResumen: cat?.etiquetaFiscalResumen ?? null,
          categoriaPadreFiscalId: padreId,
          categoriaPadreNombre: catPadre?.nombre ?? null,
          categoriaPadreEtiqueta: catPadre?.etiquetaFiscalResumen ?? null,
          categoriaFiscalClinica: p.categoriaFiscalClinica ?? null,
          esInsumoDescartable: Boolean(p.esInsumoDescartable || esDescCat),
          costoServicioBase: costoComida,
          porcentajeMargen: margenComida
        });
      }
    }
    return res;
  };

  const cuentaDeConcepto = (idConcepto) => {
    if (!idConcepto) return '';
    const c = conceptos.find((x) => Number(x.id) === Number(idConcepto));
    return String(c?.cuentaContable || '').trim();
  };

  const categoriaDe = (linea) => {
    const naturaleza = String(linea.naturalezaItem || '').toUpperCase();
    if (naturaleza === 'COMIDA') return 'comida';
    if (naturaleza === 'HOSPEDAJE') return 'hospedaje';
    if (naturaleza === 'HONORARIO') return 'honorario';
    if (naturaleza === 'SERVICIO' || linea.esServicio) {
      const cta = cuentaDeConcepto(linea.conceptoOperacionalId);
      if (cta.startsWith('2.1')) return 'honorario';
      return 'servicio';
    }
    return 'farmacia';
  };

  const esCuentaDeTerceros = (l) => categoriaDe(l) === 'honorario';
  const contieneTerceros = carrito.some((l) => esCuentaDeTerceros(l));
  const medicoTratanteNombre = medicos.find((m) => Number(m.id) === Number(medicoTratanteId))?.nombreCompleto || '';
  const medicoDefecto = () => {
    const m = medicos.find((mm) => Number(mm.id) === Number(medicoTratanteId));
    return {
      medicoId: m ? m.id : '',
      medicoNombre: m?.nombreCompleto || '',
      medicoRif: m?.rif || '',
      porcentajeComisionClinica: num(m?.porcentajeComisionClinica)
    };
  };

  // =========================================================================
  // RESULTADOS FILTRADOS (sin red, todo en memoria)
  // =========================================================================
  const termino = busquedaItems.trim().toLowerCase();
  const resultados = productos.filter((p) => {
    const cat = categoriaDe(p);
    if (pestana === 'servicios' && cat !== 'servicio') return false;
    if (pestana === 'honorarios' && cat !== 'honorario') return false;
    if (pestana === 'farmacia' && cat !== 'farmacia') return false;
    if (pestana === 'hospedaje' && cat !== 'hospedaje') return false;
    if (pestana === 'comida' && cat !== 'comida') return false;
    if (termino) {
      const t = (p.descripcion + ' ' + p.codigoProd + ' ' + p.unidad).toLowerCase();
      if (!t.includes(termino)) return false;
    }
    return true;
  }).slice(0, 25);

  const agregarLinea = (prod) => {
    setCarrito((prev) => {
      const esHonorario = categoriaDe(prod) === 'honorario';
      if (!esHonorario) {
        const existente = prev.find((x) => x.idProductoUnidad === prod.idProductoUnidad);
        if (existente) {
          return prev.map((x) => {
            if (x.idProductoUnidad !== prod.idProductoUnidad) return x;
            const nuevaCant = round2(num(x.cantidad) + 1);
            return { ...x, cantidad: nuevaCant, cantidadTexto: String(nuevaCant) };
          });
        }
      }
      // Honorarios: uid único por fila (varios médicos en la misma factura).
      const defecto = medicoDefecto();
      const precioIni = num(prod.precioMonedaBase);
      return [...prev, {
        uid: nuevoUid(),
        idProductoUnidad: prod.idProductoUnidad, codigoProd: prod.codigoProd,
        descripcion: prod.descripcion, unidad: prod.unidad,
        esServicio: prod.esServicio, conceptoOperacionalId: prod.conceptoOperacionalId,
        naturalezaItem: prod.naturalezaItem,
        idCategoria: prod.idCategoria ?? null,
        categoriaId: prod.categoriaId ?? prod.idCategoria ?? null,
        categoriaNombre: prod.categoriaNombre ?? null,
        modoImpresionFiscal: prod.modoImpresionFiscal ?? null,
        etiquetaFiscalResumen: prod.etiquetaFiscalResumen ?? null,
        categoriaPadreFiscalId: prod.categoriaPadreFiscalId ?? null,
        categoriaPadreNombre: prod.categoriaPadreNombre ?? null,
        categoriaPadreEtiqueta: prod.categoriaPadreEtiqueta ?? null,
        categoriaFiscalClinica: prod.categoriaFiscalClinica ?? null,
        esInsumoDescartable: Boolean(prod.esInsumoDescartable),
        costoServicioBase: prod.costoServicioBase, porcentajeMargen: prod.porcentajeMargen,
        precioMonedaBase: precioIni,
        precioTexto: precioIni > 0 ? String(precioIni) : '',
        porcentajeIva: prod.porcentajeIva,
        stockActual: prod.stockActual,
        cantidad: 1,
        cantidadTexto: '1',
        ...defecto
      }];
    });
    setBusquedaItems('');
    setIndiceSel(-1);
    setMostrarResultados(false);
    if (inpRef.current) {
      skipFocusOpenRef.current = true;
      inpRef.current.focus();
    }
  };

  const quitarLinea = (uid) => setCarrito((prev) => prev.filter((x) => x.uid !== uid));
  const normalizarDecimalInput = (raw) => String(raw ?? '').replace(',', '.');
  const cambiarCantidad = (uid, raw) => {
    const v = normalizarDecimalInput(raw);
    if (v !== '' && !/^\d*\.?\d*$/.test(v)) return;
    setCarrito((prev) => prev.map((x) => (x.uid === uid ? { ...x, cantidadTexto: v, cantidad: num(v) } : x)));
  };
  const onBlurCantidad = (uid) => {
    setCarrito((prev) => prev.map((x) => {
      if (x.uid !== uid) return x;
      const n = num(x.cantidadTexto);
      return n > 0
        ? { ...x, cantidad: n, cantidadTexto: String(n) }
        : { ...x, cantidad: 1, cantidadTexto: '1' };
    }));
  };
  const cambiarPrecio = (uid, raw) => {
    const v = normalizarDecimalInput(raw);
    if (v !== '' && !/^\d*\.?\d*$/.test(v)) return;
    setCarrito((prev) => prev.map((x) => (x.uid === uid ? { ...x, precioTexto: v, precioMonedaBase: num(v) } : x)));
  };
  const onBlurPrecio = (uid) => {
    setCarrito((prev) => prev.map((x) => {
      if (x.uid !== uid) return x;
      const n = num(x.precioTexto);
      return { ...x, precioMonedaBase: n, precioTexto: n > 0 ? String(n) : '' };
    }));
  };
  const cambiarMedico = (uid, medicoId) => setCarrito((prev) => prev.map((x) => {
    if (x.uid !== uid) return x;
    const m = medicos.find((mm) => Number(mm.id) === Number(medicoId));
    return { ...x, medicoId: medicoId || '', medicoNombre: m?.nombreCompleto || '', medicoRif: m?.rif || '', porcentajeComisionClinica: num(m?.porcentajeComisionClinica) };
  }));
  const cambiarCostoComida = (uid, v) => setCarrito((prev) => prev.map((x) => {
    if (x.uid !== uid) return x;
    const costo = num(v);
    const nuevoPrecio = round2(costo * (1 + num(x.porcentajeMargen) / 100));
    return { ...x, costoServicioBase: costo, precioMonedaBase: nuevoPrecio, precioTexto: nuevoPrecio > 0 ? String(nuevoPrecio) : '' };
  }));
  const cambiarMargenComida = (uid, v) => setCarrito((prev) => prev.map((x) => {
    if (x.uid !== uid) return x;
    const margen = num(v);
    const nuevoPrecio = round2(num(x.costoServicioBase) * (1 + margen / 100));
    return { ...x, porcentajeMargen: margen, precioMonedaBase: nuevoPrecio, precioTexto: nuevoPrecio > 0 ? String(nuevoPrecio) : '' };
  }));

  const lineaSubtotalBase = (l) => round2(l.precioMonedaBase * l.cantidad);
  const lineaIvaBase = (l) => round2(lineaSubtotalBase(l) * (l.porcentajeIva / 100));

  const subtotalExento = round2(carrito.filter((l) => l.porcentajeIva <= 0).reduce((a, l) => a + lineaSubtotalBase(l), 0));
  const baseGravada = round2(carrito.filter((l) => l.porcentajeIva > 0).reduce((a, l) => a + lineaSubtotalBase(l), 0));
  const subtotalBase = round2(subtotalExento + baseGravada);
  const ivaBase = round2(carrito.reduce((a, l) => a + lineaIvaBase(l), 0));
  const totalBase = round2(subtotalBase + ivaBase);
  const tasaEfectiva = (notaCreditoReemplazo && usarTasaHistoricaOrigen && num(notaCreditoReemplazo.tasaOrigen) > 0)
    ? num(notaCreditoReemplazo.tasaOrigen)
    : num(tasa);
  const subtotalExentoExt = round2(carrito
    .filter((l) => num(l.porcentajeIva) <= 0)
    .reduce((sum, l) => sum + round2(round2(l.precioMonedaBase * tasaEfectiva) * l.cantidad), 0));
  const baseGravadaExt = round2(carrito
    .filter((l) => num(l.porcentajeIva) > 0)
    .reduce((sum, l) => sum + round2(round2(l.precioMonedaBase * tasaEfectiva) * l.cantidad), 0));
  const subtotalExt = round2(subtotalExentoExt + baseGravadaExt);
  const ivaExt = round2(baseGravadaExt * 0.16);
  const totalExt = round2(subtotalExt + ivaExt);

  const pagosActivos = pagosLista.filter((p) => num(p.monto) > 0);
  const totalPagosDirectosBase = round2(pagosActivos.reduce((a, r) => {
    const val = num(r.monto);
    return a + (esMetodoUSD(r.metodoPago) ? val : (tasaEfectiva > 0 ? val / tasaEfectiva : 0));
  }, 0));
  const totalAnticiposBase = round2(anticiposAplicados.reduce((a, x) => a + num(x.montoUSD), 0));
  const totalPagadoBase = round2(totalPagosDirectosBase + totalAnticiposBase);
  const facturasPlanificadas = particionarCarritoEnFacturas(carrito, categoriaDe, tasaEfectiva);
  const pesoLineasFormaLibre = calcularPesoLineasFormaLibre(carrito, categoriaDe, tasaEfectiva, Boolean(esClinica && emisionResumida));
  const desbordaFormaLibre = modoEmision === 'FORMA_LIBRE' && !emisionResumida && carrito.length > 0 && pesoLineasFormaLibre > CAPACIDAD_LINEAS_FORMA_LIBRE;
  const esControlValido = modoEmision === 'DIGITAL' || /^\d{2}-\d{6,8}$/.test(numeroControlInicial.trim());
  const extraerLenControl = (ctrl) => {
    const m = String(ctrl || '').trim().match(/^\d{2}-(\d+)$/);
    return m ? m[1].length : null;
  };
  const lenControlActual = extraerLenControl(numeroControlInicial);
  const lenControlHabitual = extraerLenControl(ultimoControlEmitido);
  const alertaLongitudControl = modoEmision === 'FORMA_LIBRE'
    && esControlValido
    && lenControlActual !== null
    && lenControlHabitual !== null
    && lenControlActual !== lenControlHabitual;
  const planCasheaSel = planesCashea.find((p) => String(p.id) === String(planCasheaId)) || planesCashea[0] || null;
  const pctInicialCashea = planCasheaSel ? num(planCasheaSel.porcentajeInicial) : 40;
  const esMixto = condicion === 'mixto';
  const esCashea = esMixto && financiadorTipo === 'CASHEA';
  const igtfResumen = calcularIgtf({
    tipoContribuyente: empresaActiva?.tipoContribuyente,
    exonerarIgtf,
    totalConIvaUSD: totalBase,
    totalConIvaBs: totalExt,
    tasa: tasaEfectiva,
    pagos: (condicion === 'credito' || (esCashea && casheaSinInicial)) ? [] : pagosActivos,
    anticiposUSD: totalAnticiposBase
  });
  const totalAPagarUSD = igtfResumen.totalAPagarUSD;
  const totalAPagarBs = igtfResumen.totalAPagarBs;
  const pagadoNetoFacturaUSD = round2(Math.max(0, totalPagadoBase - igtfResumen.montoIgtfUSD));
  const montoInicialSugeridoCasheaUSD = round2(totalBase * (pctInicialCashea / 100));
  const saldoFinanciadoMixtoUSD = esMixto ? round2(Math.max(0, totalBase - pagadoNetoFacturaUSD)) : 0;
  const diferenciaInicialCasheaUSD = (esCashea && !casheaSinInicial && totalBase > 0)
    ? round2(Math.abs(pagadoNetoFacturaUSD - montoInicialSugeridoCasheaUSD))
    : 0;
  const hayDiscrepanciaInicialCashea = (esCashea && !casheaSinInicial && totalBase > 0 && diferenciaInicialCasheaUSD > 0.50);

  useEffect(() => {
    let activo = true;
    const pid = Number(pacienteId || (!esJuridico(clienteFiscal?.rif) ? clienteFiscal?.id : 0) || 0);
    if (!empresaId || !pid) {
      setAnticiposDisponibles([]);
      setAnticiposAplicados([]);
      return () => { activo = false; };
    }
    fetch(`${API_URL}/Anticipos/disponibles?empresaId=${empresaId}&pacienteId=${pid}`, { headers: headers() })
      .then((r) => (r.ok ? r.json() : []))
      .then((data) => {
        if (!activo) return;
        const lista = Array.isArray(data) ? data : (data?.$values || []);
        setAnticiposDisponibles(lista);
      })
      .catch(() => { if (activo) setAnticiposDisponibles([]); });
    return () => { activo = false; };
  }, [empresaId, pacienteId, clienteFiscal?.id]);

  const agregarAnticipoAAplicar = (ant) => {
    if (!ant) return;
    if (anticiposAplicados.some((x) => x.anticipoPacienteId === ant.id)) return;
    const restantePorCubrir = Math.max(0, round2(totalBase - totalPagadoBase));
    const disponible = round2(ant.saldoDisponibleUSD);
    const usarUsd = restantePorCubrir > 0 ? round2(Math.min(disponible, restantePorCubrir)) : disponible;
    if (usarUsd <= 0) return;
    const tasaOrig = num(ant.tasaDeCambio) > 0 ? num(ant.tasaDeCambio) : num(tasa);
    const usarVes = Math.abs(usarUsd - disponible) <= 0.005 && num(ant.saldoDisponibleVES) > 0
      ? round2(ant.saldoDisponibleVES)
      : round2(usarUsd * tasaOrig);
    setAnticiposAplicados((prev) => [
      ...prev,
      {
        anticipoPacienteId: ant.id,
        montoUSD: usarUsd,
        montoVES: usarVes,
        maxUSD: disponible,
        maxVES: round2(ant.saldoDisponibleVES),
        tasaDeCambio: tasaOrig,
        referencia: ant.referencia || `ANT-${ant.id}`
      }
    ]);
  };

  const actualizarMontoAnticipo = (anticipoPacienteId, nuevoUsd) => {
    const val = Math.max(0, num(nuevoUsd));
    setAnticiposAplicados((prev) => prev.map((item) => {
      if (item.anticipoPacienteId !== anticipoPacienteId) return item;
      const clampedUsd = round2(Math.min(val, item.maxUSD));
      const ves = Math.abs(clampedUsd - item.maxUSD) <= 0.005 && item.maxVES > 0
        ? item.maxVES
        : round2(clampedUsd * (item.tasaDeCambio || num(tasa)));
      return { ...item, montoUSD: clampedUsd, montoVES: ves };
    }));
  };

  const quitarAnticipoAplicado = (anticipoPacienteId) => {
    setAnticiposAplicados((prev) => prev.filter((x) => x.anticipoPacienteId !== anticipoPacienteId));
  };

  // =========================================================================
  // ALTA DE CLIENTE FISCAL (único modal)
  // =========================================================================
  const altaCliente = async () => {
    const nombre = normalizarMayusculas(clienteNuevo.nombre);
    const direccion = normalizarMayusculas(clienteNuevo.direccion);
    const telefono = clienteNuevo.telefono.trim();
    const email = String(clienteNuevo.email || '').trim();
    if (!nombre) { alert('Indique nombre/razón social del cliente.'); return; }
    const partesDoc = descomponerDocumento(clienteNuevo.rif, clienteNuevo.tipoIdentificacion, true);
    const validDoc = validarDocumentoFiscal({ ...partesDoc, exigirRif: false, permitirClienteEventual: true });
    if (!validDoc.valido) { alert(validDoc.error); return; }
    const rif = validDoc.canonico;
    const tipoIdentificacion = validDoc.tipoIdentificacion;
    const esNatural = /^[VEP]/.test(rif);
    setGuardandoCliente(true);
    try {
      const r = await fetch(API_URL + '/Clientes', {
        method: 'POST', headers: headers(),
        body: JSON.stringify({ nombre, rif, tipoIdentificacion, direccion, telefono, email: email || null, empresaId, esPaciente: esNatural })
      });
      if (!r.ok) {
        const t = await r.text();
        let msg = t;
        try { msg = JSON.parse(t)?.message || t; } catch { /* texto plano */ }
        alert('Error: ' + msg);
        return;
      }
      const nuevo = await r.json();
      setClientes((prev) => [...prev, nuevo]);
      if (esNatural) setPacientes((prev) => [...prev, nuevo]);
      setClienteFiscal({ id: nuevo.id, rif: nuevo.rif, tipoIdentificacion: nuevo.tipoIdentificacion, nombre: nuevo.nombre, direccion: nuevo.direccion, telefono: nuevo.telefono, email: nuevo.email });
      setModalCliente(false);
      setClienteNuevo({ nombre: '', rif: '', tipoIdentificacion: 'RIF', direccion: '', telefono: '', email: '' });
    } catch { alert('Error de conexión al crear el cliente.'); }
    finally { setGuardandoCliente(false); }
  };

  // =========================================================================
  // ALTA DE PACIENTE (módulo clínico: EsPaciente = true) + selección
  // =========================================================================
  const seleccionarPaciente = (id) => {
    if (!id) { setPacienteId(''); setPaciente(''); setCedulaHistoria(''); return; }
    const p = pacientes.find((x) => Number(x.id) === Number(id));
    if (!p) return;
    setPacienteId(p.id);
    setPaciente(p.nombre || '');
    setCedulaHistoria(p.numeroHistoriaClinica || p.rif || '');
    // Auto-vincula el paciente como Cliente Fiscal si no hay pagador seleccionado y no es persona jurídica
    if (!clienteFiscal && !esJuridico(p.rif)) {
      const pagadorAuto = {
        id: p.id,
        rif: p.rif || '',
        nombre: p.nombre || '',
        direccion: p.direccion || '',
        telefono: p.telefono || ''
      };
      setClienteFiscal(pagadorAuto);
      setClientes((prev) => (prev.some((c) => Number(c.id) === Number(p.id)) ? prev : [p, ...prev]));
    }
  };

  const altaPaciente = async () => {
    const nombre = normalizarMayusculas(pacienteNuevo.nombre);
    const hc = pacienteNuevo.numeroHistoriaClinica.trim();
    const partesDoc = descomponerDocumento(pacienteNuevo.rif, pacienteNuevo.tipoIdentificacion, true);
    let rif = null;
    let tipoIdentificacion = pacienteNuevo.tipoIdentificacion || 'RIF';

    if (partesDoc.numero) {
      const validDoc = validarDocumentoFiscal({ ...partesDoc, exigirRif: false });
      if (!validDoc.valido) { alert(validDoc.error); return; }
      rif = validDoc.canonico;
      tipoIdentificacion = validDoc.tipoIdentificacion;
    }

    if (!nombre || (!rif && !hc && !pacienteNuevo.historiaClinicaId)) {
      alert('Indique el nombre completo y la Cédula/RIF (V-/E-/P-) del paciente.');
      return;
    }
    setGuardandoPaciente(true);
    try {
      const r = await fetch(API_URL + '/Clientes', {
        method: 'POST', headers: headers(),
        body: JSON.stringify({
          nombre, rif: rif || null, tipoIdentificacion, empresaId,
          esPaciente: true,
          numeroHistoriaClinica: hc || null,
          historiaClinicaId: pacienteNuevo.historiaClinicaId ? Number(pacienteNuevo.historiaClinicaId) : null
        })
      });
      if (!r.ok) {
        const t = await r.text();
        let msg = t;
        try { msg = JSON.parse(t)?.message || t; } catch { /* texto plano */ }
        alert('Error: ' + msg);
        return;
      }
      const nuevo = await r.json();
      setPacientes((prev) => [...prev, nuevo]);
      if (rif) setClientes((prev) => [...prev, nuevo]);
      seleccionarPaciente(nuevo.id);
      setModalPaciente(false);
      setPacienteNuevo({ nombre: '', rif: '', tipoIdentificacion: 'RIF', numeroHistoriaClinica: '', historiaClinicaId: '' });
    } catch { alert('Error de conexión al crear el paciente.'); }
    finally { setGuardandoPaciente(false); }
  };

  const cargarHistoriasClinicas = async (term = '') => {
    if (!esClinica || !empresaId) return;
    try {
      const r = await fetch(`${API_URL}/HistoriasClinicas/buscar?empresaId=${empresaId}&termino=${encodeURIComponent(term)}`, { headers: headers() });
      if (r.ok) {
        const d = await r.json();
        setHistoriasDisponibles(Array.isArray(d) ? d : (d?.$values || []));
      }
    } catch { /* sin historias */ }
  };

  const abrirModalCorregirHc = () => {
    const origenId = Number(pacienteId || (!esJuridico(clienteFiscal?.rif) ? clienteFiscal?.id : 0) || 0);
    const pac = pacientes.find((x) => Number(x.id) === origenId) || clientes.find((x) => Number(x.id) === origenId) || null;
    setFormHcFusion({
      clienteOrigenId: pac ? String(pac.id) : '',
      nuevaCedula: pac?.rif || '',
      tipoIdentificacion: pac?.tipoIdentificacion || 'RIF',
      nuevoNombre: pac?.nombre || '',
      historiaClinicaDestinoId: pac?.historiaClinicaId ? String(pac.historiaClinicaId) : '',
      motivo: '',
      usernameSupervisor: '',
      claveSupervisor: ''
    });
    setBusqHistoria('');
    cargarHistoriasClinicas('');
    setModalCorregirHc(true);
  };

  const ejecutarCorregirOFusionarHc = async () => {
    const origenId = Number(formHcFusion.clienteOrigenId);
    if (!origenId) { alert('Seleccione el paciente/cliente a corregir.'); return; }
    if (!esSupervisor && !formHcFusion.claveSupervisor.trim()) {
      alert('Se requiere clave de supervisor (AdminEmpresa / AdministradorSistema) para autorizar la modificación.');
      return;
    }
    let nuevaCedulaCanon = null;
    if (formHcFusion.nuevaCedula && formHcFusion.nuevaCedula.trim()) {
      const partesDoc = descomponerDocumento(formHcFusion.nuevaCedula, formHcFusion.tipoIdentificacion, true);
      if (partesDoc.numero) {
        const validDoc = validarDocumentoFiscal({ ...partesDoc, exigirRif: false });
        if (!validDoc.valido) { alert('❌ ' + validDoc.error); return; }
        nuevaCedulaCanon = validDoc.canonico;
      }
    }
    setGuardandoHc(true);
    try {
      const r = await fetch(`${API_URL}/HistoriasClinicas/corregir-o-fusionar`, {
        method: 'POST',
        headers: headers(),
        body: JSON.stringify({
          empresaId,
          clienteOrigenId: origenId,
          nuevaCedula: nuevaCedulaCanon,
          tipoIdentificacion: formHcFusion.tipoIdentificacion || 'RIF',
          nuevoNombre: normalizarMayusculas(formHcFusion.nuevoNombre) || null,
          historiaClinicaDestinoId: formHcFusion.historiaClinicaDestinoId ? Number(formHcFusion.historiaClinicaDestinoId) : null,
          motivo: formHcFusion.motivo.trim() || null,
          usernameSupervisor: formHcFusion.usernameSupervisor.trim() || null,
          claveSupervisor: formHcFusion.claveSupervisor || null
        })
      });
      const d = await r.json().catch(() => null);
      if (!r.ok) { alert('❌ ' + (d?.message || 'Error al corregir/fusionar historia clínica.')); return; }

      alert('✅ ' + (d?.message || 'Historia clínica actualizada.'));
      const [cliRes, pacRes] = await Promise.all([
        fetch(API_URL + '/Clientes?empresaId=' + empresaId, { headers: headers() }),
        fetch(API_URL + '/Clientes?empresaId=' + empresaId + '&soloPacientes=true', { headers: headers() })
      ]);
      const cliLista = cliRes.ok ? await cliRes.json() : [];
      const pacLista = pacRes.ok ? await pacRes.json() : [];
      setClientes(Array.isArray(cliLista) ? cliLista : (cliLista?.$values || []));
      setPacientes(Array.isArray(pacLista) ? pacLista : (pacLista?.$values || []));

      if (d?.titular) {
        const tit = d.titular;
        setPacienteId(tit.id);
        setPaciente(tit.nombre || '');
        setCedulaHistoria(tit.numeroHistoriaClinica || tit.rif || '');
        if (!esJuridico(tit.rif)) setClienteFiscal(tit);
      }
      setModalCorregirHc(false);
    } catch {
      alert('Error de conexión.');
    } finally {
      setGuardandoHc(false);
    }
  };

  const verAuditoriaHc = async () => {
    try {
      const r = await fetch(`${API_URL}/HistoriasClinicas/auditoria?empresaId=${empresaId}`, { headers: headers() });
      if (r.ok) {
        const d = await r.json();
        setAuditoriasHc(Array.isArray(d) ? d : (d?.$values || []));
        setMostrarAuditoriaHc(true);
      }
    } catch { alert('Error consultando histórico.'); }
  };

  // ALTA DE MÉDICO (beneficiario del honorario por cuenta de terceros).
  const altaMedico = async () => {
    const nombre = normalizarMayusculas(medicoNuevo.nombreCompleto);
    const especialidad = normalizarMayusculas(medicoNuevo.especialidad);
    if (!nombre) { alert('Indique el nombre completo del médico.'); return; }
    const partesDoc = descomponerDocumento(medicoNuevo.rif, 'RIF', false);
    const validDoc = validarDocumentoFiscal({ ...partesDoc, tipoIdentificacion: 'RIF', exigirRif: true });
    if (!validDoc.valido) { alert('❌ ' + validDoc.error); return; }
    const rif = validDoc.canonico;
    setGuardandoMedico(true);
    try {
      const r = await fetch(API_URL + '/Medicos', {
        method: 'POST', headers: headers(),
        body: JSON.stringify({
          empresaId,
          nombreCompleto: nombre,
          rif,
          especialidad,
          registroMpps: medicoNuevo.registroMpps.trim() || null,
          porcentajeComisionClinica: num(medicoNuevo.porcentajeComisionClinica),
          cuentaContablePasivo: medicoNuevo.cuentaContablePasivo.trim() || null,
          activo: true
        })
      });
      if (!r.ok) {
        const t = await r.text();
        let msg = t;
        try { msg = JSON.parse(t)?.message || t; } catch { /* no es JSON */ }
        alert('Error: ' + msg);
        return;
      }
      const nuevo = await r.json();
      setMedicos((prev) => [...prev, nuevo]);
      setMedicoTratanteId(String(nuevo.id));
      setModalMedico(false);
      setMedicoNuevo({ nombreCompleto: '', rif: '', especialidad: '', registroMpps: '', porcentajeComisionClinica: '', cuentaContablePasivo: '' });
    } catch { alert('Error de conexión al crear el médico.'); }
    finally { setGuardandoMedico(false); }
  };

  // Paciente = Pagador: copia los datos del cliente fiscal (persona natural).
  const pacienteIgualPagador = () => {
    if (!clienteFiscal || esClienteEventual(clienteFiscal)) { alert('Seleccione un Cliente Fiscal registrado.'); return; }
    if (esJuridico(clienteFiscal.rif)) { alert('El pagador es persona jurídica (J-/G-): no puede ser el mismo paciente.'); return; }
    const p = pacientes.find((x) => Number(x.id) === Number(clienteFiscal.id))
      || clientes.find((x) => Number(x.id) === Number(clienteFiscal.id));
    setPacienteId(clienteFiscal.id);
    setPaciente(clienteFiscal.nombre || '');
    setCedulaHistoria(p?.numeroHistoriaClinica || p?.rif || clienteFiscal.rif || '');
  };

  // =========================================================================
  // CUENTAS EN ESPERA (F4) / GUARDAR EN ESPERA
  // =========================================================================
  const cargarPedidosEspera = async () => {
    try {
      const r = await fetch(`${API_URL}/Pedidos?empresaId=${empresaId}`, { headers: headers() });
      if (!r.ok) return;
      const data = await r.json();
      setPedidosEspera(Array.isArray(data) ? data : (data?.$values || []));
      setMostrarEspera(true);
    } catch (e) { console.error('Error cargando pedidos en espera', e); }
  };

  const cargarPedido = async (ped) => {
    if (!ped?.id) return;
    if (carrito.length > 0 && !window.confirm(`El carrito actual tiene ${carrito.length} línea(s). ¿Desea reemplazarlo con el Pedido #${ped.id}?`)) {
      return;
    }
    setCargandoPedidoId(ped.id);
    try {
      const r = await fetch(`${API_URL}/Pedidos/${ped.id}?empresaId=${empresaId}`, { headers: headers() });
      if (!r.ok) {
        const msg = await r.text();
        alert(`No se pudo cargar el Pedido #${ped.id}: ${msg}`);
        return;
      }
      const data = await r.json();
      const detalles = Array.isArray(data?.detalles) ? data.detalles : (data?.detalles?.$values || []);
      const nuevas = detalles.map((d) => {
        const prod = productos.find((p) => Number(p.idProductoUnidad) === Number(d.idProductoUnidad));
        const precioIni = num(d.precioUnitarioUSD ?? prod?.precioMonedaBase ?? 0);
        const cantIni = num(d.cantidad ?? 1);
        const medEnLista = d.medicoId
          ? medicos.find((m) => Number(m.id) === Number(d.medicoId))
          : null;
        return {
          uid: nuevoUid(),
          idProductoUnidad: Number(d.idProductoUnidad),
          codigoProd: d.codigoProd || prod?.codigoProd || '',
          descripcion: d.descripcion || prod?.descripcion || d.codigoProd || '',
          unidad: d.unidad || prod?.unidad || 'UND',
          esServicio: d.esServicio ?? prod?.esServicio ?? true,
          conceptoOperacionalId: d.conceptoOperacionalId ?? prod?.conceptoOperacionalId ?? null,
          precioMonedaBase: precioIni,
          precioTexto: precioIni > 0 ? String(precioIni) : '',
          porcentajeIva: num(d.porcentajeIva ?? prod?.porcentajeIva ?? 0),
          stockActual: num(d.stockActual ?? prod?.stockActual ?? 0),
          cantidad: cantIni,
          cantidadTexto: String(cantIni),
          naturalezaItem: d.naturalezaItem || prod?.naturalezaItem || ((d.esServicio ?? prod?.esServicio) ? 'SERVICIO' : 'PRODUCTO'),
          idCategoria: prod?.idCategoria ?? null,
          categoriaId: prod?.categoriaId ?? prod?.idCategoria ?? null,
          categoriaNombre: prod?.categoriaNombre ?? null,
          modoImpresionFiscal: prod?.modoImpresionFiscal ?? null,
          etiquetaFiscalResumen: prod?.etiquetaFiscalResumen ?? null,
          categoriaPadreFiscalId: prod?.categoriaPadreFiscalId ?? null,
          categoriaPadreNombre: prod?.categoriaPadreNombre ?? null,
          categoriaPadreEtiqueta: prod?.categoriaPadreEtiqueta ?? null,
          categoriaFiscalClinica: prod?.categoriaFiscalClinica ?? null,
          esInsumoDescartable: Boolean(prod?.esInsumoDescartable),
          costoServicioBase: num(d.costoUnitarioMonedaBase ?? prod?.costoServicioBase ?? 0),
          porcentajeMargen: num(d.porcentajeMargenAplicado ?? prod?.porcentajeMargen ?? 0),
          medicoId: d.medicoId ? String(d.medicoId) : '',
          medicoNombre: d.medicoNombre || medEnLista?.nombreCompleto || '',
          medicoRif: d.medicoRif || medEnLista?.rif || '',
          porcentajeComisionClinica: num(d.porcentajeComisionClinica ?? medEnLista?.porcentajeComisionClinica ?? 0)
        };
      });

      setCarrito(nuevas);

      const cliDto = data.cliente || clientes.find((c) => Number(c.id) === Number(data.clienteId)) || null;
      if (cliDto) {
        const cliCompleto = {
          id: Number(cliDto.id),
          rif: cliDto.rif || '',
          nombre: cliDto.nombre || '',
          direccion: cliDto.direccion || '',
          telefono: cliDto.telefono || '',
          numeroHistoriaClinica: cliDto.numeroHistoriaClinica || ''
        };
        setClienteFiscal(cliCompleto);
        setClientes((prev) => (prev.some((c) => Number(c.id) === Number(cliCompleto.id)) ? prev : [cliCompleto, ...prev]));
      } else {
        setClienteFiscal(null);
      }

      const pacId = data.pacienteId || data.beneficiarioId || null;
      const pacEnLista = pacId ? pacientes.find((x) => Number(x.id) === Number(pacId)) : null;
      if (pacEnLista && !esJuridico(pacEnLista.rif)) {
        setPacienteId(pacEnLista.id);
        setPaciente(data.paciente || pacEnLista.nombre || '');
        setCedulaHistoria(data.cedulaHistoria || pacEnLista.numeroHistoriaClinica || pacEnLista.rif || '');
      } else if (cliDto && !esJuridico(cliDto.rif) && (!pacId || Number(pacId) === Number(cliDto.id))) {
        setPacienteId(Number(cliDto.id));
        setPaciente(data.paciente || cliDto.nombre || '');
        setCedulaHistoria(data.cedulaHistoria || cliDto.numeroHistoriaClinica || cliDto.rif || '');
      } else {
        setPacienteId(pacId && (!cliDto || Number(pacId) !== Number(cliDto.id)) ? Number(pacId) : '');
        setPaciente(data.paciente || '');
        setCedulaHistoria(data.cedulaHistoria || '');
      }

      setMedicoTratanteId(data.medicoTratanteId ? String(data.medicoTratanteId) : '');
      setCartaAval(data.numeroCartaAval || '');
      setTipoFolio(data.tipoFolio || 'CONSULTA');
      setHabitacionCama(data.habitacionCama || '');
      setCondicion(data.condicionPago || 'contado');
      setFinanciadorTipo(data.financiadorTipo || 'PACIENTE');
      if (data.planCasheaId) setPlanCasheaId(String(data.planCasheaId));
      setNumeroOrdenCashea(data.numeroOrdenCashea || '');
      setCasheaSinInicial(Boolean(data.casheaSinInicial));
      setPedidoActivoId(data.id);
      setMostrarEspera(false);
    } catch {
      alert('Error de conexión al cargar la cuenta en espera.');
    } finally {
      setCargandoPedidoId(null);
    }
  };

  const descartarPedidoEspera = async (id) => {
    if (!window.confirm(`¿Descartar / anular la cuenta en espera #${id}?`)) return;
    try {
      const r = await fetch(`${API_URL}/Pedidos/${id}?empresaId=${empresaId}`, {
        method: 'DELETE',
        headers: headers()
      });
      if (!r.ok) {
        const msg = await r.text();
        alert(`No se pudo descartar el Pedido #${id}: ${msg}`);
        return;
      }
      setPedidosEspera((prev) => prev.filter((p) => Number(p.id) !== Number(id)));
      if (Number(pedidoActivoId) === Number(id)) {
        setPedidoActivoId(null);
      }
    } catch {
      alert('Error de conexión al descartar el pedido.');
    }
  };

  const buscarClienteEventual = () => clientes.find((c) => esClienteEventual(c)) || null;

  const guardarEnEspera = async () => {
    if (carrito.length === 0) { alert('El carrito está vacío.'); return; }
    const clienteDestino = clienteFiscal || buscarClienteEventual();
    if (!clienteDestino) {
      alert('Seleccione o cree un Cliente Fiscal antes de guardar en espera.');
      return;
    }
    const payload = {
      clienteId: clienteDestino.id,
      montoTotalUSD: totalBase,
      detalles: carrito.map((l) => {
        const esTerceros = esCuentaDeTerceros(l);
        return {
          codigoProd: l.codigoProd,
          idProductoUnidad: l.idProductoUnidad,
          cantidad: num(l.cantidad),
          precioUnitarioUSD: num(l.precioMonedaBase),
          subtotalUSD: round2(num(l.precioMonedaBase) * num(l.cantidad)),
          medicoId: esTerceros && l.medicoId ? Number(l.medicoId) : null,
          medicoNombre: esTerceros ? (l.medicoNombre || null) : null,
          medicoRif: esTerceros ? (l.medicoRif || null) : null,
          porcentajeComisionClinica: esTerceros ? num(l.porcentajeComisionClinica) : 0,
          costoUnitarioMonedaBase: categoriaDe(l) === 'comida' ? num(l.costoServicioBase) : 0,
          porcentajeMargenAplicado: categoriaDe(l) === 'comida' ? num(l.porcentajeMargen) : 0
        };
      }),
      empresaId,
      tipoFolio,
      habitacionCama: habitacionCama || null,
      beneficiarioId: pacienteId ? Number(pacienteId) : clienteDestino.id,
      fechaIngreso: tipoFolio === 'HOSPITALIZACION' ? new Date().toISOString() : null,
      pacienteId: pacienteId ? Number(pacienteId) : null,
      paciente: paciente || null,
      cedulaHistoria: cedulaHistoria || null,
      medicoTratanteId: medicoTratanteId ? Number(medicoTratanteId) : null,
      numeroCartaAval: cartaAval || null,
      condicionPago: condicion,
      financiadorTipo,
      planCasheaId: esCashea && planCasheaSel ? Number(planCasheaSel.id) : null,
      numeroOrdenCashea: numeroOrdenCashea.trim() || null,
      casheaSinInicial: Boolean(esCashea && casheaSinInicial)
    };
    try {
      const esEdicion = Boolean(pedidoActivoId);
      const url = esEdicion ? `${API_URL}/Pedidos/${pedidoActivoId}` : `${API_URL}/Pedidos`;
      const r = await fetch(url, {
        method: esEdicion ? 'PUT' : 'POST',
        headers: headers(),
        body: JSON.stringify(payload)
      });
      if (!r.ok) { const t = await r.text(); alert('Error: ' + t); return; }
      const guardado = await r.json().catch(() => null);
      if (guardado?.id) setPedidoActivoId(guardado.id);
      alert(esEdicion
        ? `✅ Cuenta en espera #${pedidoActivoId} actualizada correctamente.`
        : `✅ Factura guardada en espera (#${guardado?.id || ''}).`);
    } catch { alert('Error de conexión al guardar en espera.'); }
  };

  // LIQUIDAR VENTA: particiona el carrito en N facturas independientes (Art. 33 PA SNAT/2011/0071)
  // y reparte los pagos entre cada factura sin descuadres de céntimos.
  const finalizarVenta = async () => {
    if (carrito.length === 0) { alert('Agregue al menos un ítem.'); return; }
    const itemInvalido = carrito.find((l) => num(l.precioMonedaBase) <= 0 || num(l.cantidad) <= 0);
    if (itemInvalido) {
      alert(`Complete un precio y cantidad mayores a 0 para "${itemInvalido.descripcion}".`);
      return;
    }
    if (!cajaAbierta) { alert('La caja está cerrada. Abra el turno en Control de Caja antes de finalizar la venta.'); setMostrarControlCaja(true); return; }
    if (!(tasaEfectiva > 0)) { alert('No hay tasa de cambio BCV vigente.'); return; }
    if (notaCreditoReemplazo && usarTasaHistoricaOrigen && esFechaAnteriorAVen(notaCreditoReemplazo.fechaOrigen) && !esSupervisor && !claveSupTasa.trim()) {
      alert('Se requiere clave de supervisor para aplicar tasa histórica de un documento de fecha anterior.');
      return;
    }
    const esCredito = condicion === 'credito';
    const sinInicialCashea = esCashea && (casheaSinInicial || totalPagadoBase <= 0.005);
    const clienteEventual = buscarClienteEventual();
    const clienteSeleccionado = clienteFiscal || clienteEventual;
    if (!clienteSeleccionado) {
      alert('No se encontró un Cliente Eventual (RIF V-00000000-0) en la empresa activa. Seleccione o cree el cliente fiscal antes de facturar.');
      return;
    }
    if ((esCredito || esMixto) && (!clienteFiscal || esClienteEventual(clienteFiscal))) {
      alert('Para Crédito o Modo Mixto debe seleccionar un paciente/cliente fiscal registrado (no Cliente Eventual).');
      return;
    }
    if (modoEmision === 'DIGITAL') {
      const errDigital = validarClienteParaEmisionDigital(clienteSeleccionado);
      if (errDigital) { alert(errDigital); return; }
    }
    if (esCashea && !numeroOrdenCashea.trim()) {
      alert('Ingrese el N° de Orden Cashea para vincular la cesión de cartera.');
      return;
    }
    if (condicion === 'contado' && totalPagadoBase < totalAPagarUSD - 0.005) {
      alert(igtfResumen.montoIgtfUSD > 0
        ? `Pago insuficiente para facturar de contado. Incluyendo IGTF (3%), el total a pagar es $${fmt2(totalAPagarUSD)} USD.`
        : 'Pago insuficiente para facturar de contado.');
      return;
    }
    if (esMixto) {
      if (!esCashea && pagadoNetoFacturaUSD <= 0.005) {
        alert('En modo Mixto debe cobrar una cuota inicial neta o aplicar un anticipo mayor a 0.');
        return;
      }
      if (totalBase - pagadoNetoFacturaUSD <= 0.005) {
        alert('El monto recibido ya cubre el 100% de la factura. Cambie a Contado.');
        return;
      }
    }
    if (hayDiscrepanciaInicialCashea) {
      const okConfirm = window.confirm(
        `⚠️ La inicial cobrada ($${fmt2(pagadoNetoFacturaUSD)}) difiere del ${num(pctInicialCashea)}% del plan ($${fmt2(montoInicialSugeridoCasheaUSD)}).\n\nConfirme en la app Cashea que el monto financiado sea exactamente $${fmt2(saldoFinanciadoMixtoUSD)} antes de emitir.\n\n¿Desea continuar y emitir la factura?`
      );
      if (!okConfirm) return;
    }
    if (!esCredito && !sinInicialCashea) {
      for (const fila of pagosActivos) {
        const metaMetodo = infoMetodo(fila.metodoPago, metodosActivos);
        if (metaMetodo.requiereBanco && cuentasBancarias.length > 0 && !fila.cuentaBancariaId) {
          alert(`Seleccione el Banco / Punto de Venta receptor para ${metaMetodo.label}.`);
          return;
        }
        if (metaMetodo.requiereRef && !String(fila.referencia || '').trim()) {
          alert(`Ingrese el N° de Referencia obligatorio para ${metaMetodo.label}.`);
          return;
        }
      }
    }

    // Validación exigente de Forma Libre (Art. 33 PA SNAT/2011/0071)
    if (modoEmision === 'FORMA_LIBRE') {
      if (!esControlValido) { alert('Ingrese un N° de Control preimpreso válido (formato 00-000000) antes de facturar.'); return; }
      if (!controlConfirmado) { alert('Debe marcar la confirmación de alineación de la hoja física en la impresora.'); return; }
    }

    // Unificación Cliente–Paciente: auto-vincula el paciente cuando el pagador es persona natural.
    let pacienteFinalId = pacienteId;
    let pacienteFinal = paciente;
    let cedulaFinal = cedulaHistoria;
    if (!pacienteFinalId && clienteSeleccionado && !esClienteEventual(clienteSeleccionado) && !esJuridico(clienteSeleccionado.rif)) {
      const vinculado = pacientes.find((x) => Number(x.id) === Number(clienteSeleccionado.id)) || clientes.find((x) => Number(x.id) === Number(clienteSeleccionado.id));
      pacienteFinalId = clienteSeleccionado.id;
      pacienteFinal = clienteSeleccionado.nombre;
      cedulaFinal = vinculado?.numeroHistoriaClinica || clienteSeleccionado.rif || '';
    }
    if (esJuridico(clienteSeleccionado?.rif) && !pacienteFinalId) {
      alert('El pagador es persona jurídica (J-/G-): seleccione un paciente antes de finalizar la venta.');
      return;
    }

    // Cumplimiento LIVA Art. 10: honorarios con médico beneficiario identificado.
    if (contieneTerceros) {
      const sinMedico = carrito.filter((l) => esCuentaDeTerceros(l) && !l.medicoId);
      if (sinMedico.length > 0) {
        alert('Hay líneas de honorario (cuenta de terceros) sin médico beneficiario. Asigne el médico en cada línea antes de finalizar.');
        return;
      }
    }

    // Candado de Accesoriedad Fiscal (LIVA Art. 18 num. 3 y Art. 19 num. 5):
    // los insumos descartables exentos (E) solo pueden facturarse junto a un servicio asistencial u honorario vinculado a Historia Clínica.
    const esDescartableLinea = (l) => Boolean(l.esInsumoDescartable) || String(l.modoImpresionFiscal || '').toUpperCase() === 'INTEGRADO_A_SERVICIO';
    if (esClinica && carrito.some((l) => esDescartableLinea(l) && num(l.porcentajeIva) <= 0)) {
      const tienePacienteYHistoria = Boolean(pacienteFinalId) && String(cedulaFinal || '').trim().length > 0;
      const tieneServicioAsistencial = carrito.some((l) => {
        if (esCuentaDeTerceros(l)) return true;
        const catFis = resolverCategoriaFiscalItem(l, categoriaDe);
        return catFis === 'HONORARIOS_TERCEROS'
          || catFis === 'IMG_LAB'
          || catFis === 'HOSPEDAJE'
          || (catFis === 'ATENCION_CLINICA' && !esDescartableLinea(l));
      });
      if (!tienePacienteYHistoria || !tieneServicioAsistencial) {
        alert('Los insumos descartables solo pueden facturarse exentos (E) cuando son accesorios a un servicio clínico u honorario vinculado a Historia Clínica. Para venta directa por mostrador deben gravarse al 16% (GRAVADOS_OTROS).');
        return;
      }
    }

    const emitirAsignacionLote = crearAsignadorPagosLote(pagosActivos, anticiposAplicados, tasaEfectiva);

    setEnviando(true);
    const facturasEmitidas = [];

    try {
      const lote = facturasPlanificadas[0];
      const controlAsignado = modoEmision === 'FORMA_LIBRE' ? numeroControlInicial.trim() : null;

      const inicialObjetivoLote = (esCredito || sinInicialCashea)
        ? 0
        : (esMixto ? round2(Math.min(totalAPagarUSD, totalPagadoBase)) : totalAPagarUSD);
      const { apps: aplicacionesLote, asignados: pagosLote } = (esCredito || sinInicialCashea)
        ? { apps: [], asignados: [] }
        : emitirAsignacionLote(inicialObjetivoLote);
      const inicialRealLoteUSD = sinInicialCashea
        ? 0
        : round2(
          pagosLote.reduce((s, x) => s + num(x.montoMonedaBase), 0)
          + aplicacionesLote.reduce((s, x) => s + num(x.montoUSD), 0)
        );
      const inicialNetoFacturaUSD = sinInicialCashea
        ? 0
        : round2(Math.max(0, inicialRealLoteUSD - igtfResumen.montoIgtfUSD));
      const financiadoLoteUSD = esMixto ? round2(Math.max(0, lote.totalBase - inicialNetoFacturaUSD)) : 0;
      const metodosLote = pagosLote.map((p) => p.metodoPago);
      const metodoPagoLote = esCredito
        ? 'CREDITO'
        : (esCashea
          ? 'CASHEA_MIXTO'
          : (esMixto
            ? 'MIXTO'
            : (metodosLote.length === 0
              ? (aplicacionesLote.length > 0 ? 'ANTICIPO' : 'EFECTIVO_USD')
              : (metodosLote.length === 1 ? metodosLote[0] : 'MIXTO'))));

      const tasaVal = tasaEfectiva;
      const detallesPayload = lote.items.map((l) => {
        const esTerceros = esCuentaDeTerceros(l);
        const precioBase = round2(l.precioMonedaBase);
        const subBase = round2(precioBase * l.cantidad);
        const ivaBaseLinea = round2(subBase * (num(l.porcentajeIva) / 100));
        const totBaseLinea = round2(subBase + ivaBaseLinea);
        const precioUnitarioBs = round2(precioBase * tasaVal);
        const subtotalLineaBs = round2(precioUnitarioBs * l.cantidad);
        const pctIvaLinea = num(l.porcentajeIva);
        const ivaLineaBs = pctIvaLinea > 0 ? round2(subtotalLineaBs * (pctIvaLinea / 100)) : 0;
        return {
          codigoProd: l.codigoProd,
          idProductoUnidad: l.idProductoUnidad,
          nombreUnidad: l.unidad,
          cantidad: l.cantidad,
          precioUnitarioMonedaBase: precioBase,
          subtotalLineaMonedaBase: subBase,
          tasaIVA: num(l.porcentajeIva),
          totalLineaMonedaBase: totBaseLinea,
          precioUnitarioMonedaExt: precioUnitarioBs,
          subtotalLineaMonedaExt: subtotalLineaBs,
          ivaLineaMonedaExt: ivaLineaBs,
          totalLineaMonedaExt: round2(subtotalLineaBs + ivaLineaBs),
          conceptoOperacionalId: l.conceptoOperacionalId ?? null,
          esCuentaDeTerceros: esTerceros,
          medicoId: esTerceros && l.medicoId ? Number(l.medicoId) : null,
          medicoNombre: esTerceros ? (l.medicoNombre || null) : null,
          medicoRif: esTerceros ? (l.medicoRif || null) : null,
          porcentajeComisionClinica: esTerceros ? num(l.porcentajeComisionClinica) : 0,
          naturalezaItem: l.naturalezaItem || categoriaDe(l).toUpperCase(),
          categoriaFiscalClinica: resolverCategoriaFiscalItem(l, categoriaDe),
          esInsumoDescartable: Boolean(l.esInsumoDescartable),
          descripcionSnapshot: l.descripcion,
          costoUnitarioMonedaBase: esTerceros ? 0 : (categoriaDe(l) === 'comida' ? num(l.costoServicioBase) : 0),
          porcentajeMargenAplicado: categoriaDe(l) === 'comida' ? num(l.porcentajeMargen) : 0
        };
      });

      const numeroOrdenCasheaLote = esCashea ? numeroOrdenCashea.trim() : null;

      const payload = {
        clienteId: clienteSeleccionado.id,
        empresaId,
        usuario: user?.username || 'CAJA',
        esCredito,
        fechaVenta: new Date().toISOString(),
        fechaVencimiento: (esCredito || esMixto) ? new Date(Date.now() + 15 * 86400000).toISOString() : null,
        tipoMoneda: 'USD',
        tasaDia: tasaEfectiva,
        tasaDeCambio: tasaEfectiva,
        metodoPago: metodoPagoLote,
        isAnulada: false,
        numeroControl: controlAsignado,
        observaciones: `Control ${controlAsignado || 'Digital'}`,
        totalMonedaBase: lote.totalBase,
        totalMonedaExt: round2(lote.subtotalExt + lote.ivaExt),
        subtotalMonedaBase: lote.subtotalBase,
        ivaMonedaBase: lote.ivaBase,
        subtotalMonedaExt: round2(lote.subtotalExentoExt + lote.baseGravadaExt),
        ivaMonedaExt: lote.ivaExt,
        pedidoId: pedidoActivoId || null,
        paciente: pacienteFinal || null,
        pacienteId: pacienteFinalId ? Number(pacienteFinalId) : null,
        cedulaHistoria: cedulaFinal || null,
        medicoTratanteId: medicoTratanteId ? Number(medicoTratanteId) : null,
        numeroCartaAval: cartaAval || null,
        cuentaCajaId: (!esCredito && !sinInicialCashea && cuentaCajaId) ? Number(cuentaCajaId) : null,
        contieneTerceros: lote.contieneTerceros,
        formatoEmision: modoEmision,
        emisionResumidaClinica: Boolean(esClinica && emisionResumida),
        esVentaMixta: esMixto,
        financiadorTipo: esMixto ? financiadorTipo : null,
        esVentaCashea: esCashea,
        planCasheaId: esCashea && planCasheaSel ? Number(planCasheaSel.id) : null,
        numeroOrdenCashea: numeroOrdenCasheaLote,
        montoInicialCasheaUSD: esCashea ? (sinInicialCashea ? 0 : inicialNetoFacturaUSD) : 0,
        montoFinanciadoCasheaUSD: esCashea ? (sinInicialCashea ? lote.totalBase : financiadoLoteUSD) : 0,
        exonerarIgtf: Boolean(exonerarIgtf),
        notaCreditoReemplazoId: notaCreditoReemplazo?.ventaId || null,
        usarTasaHistoricaOrigen: Boolean(notaCreditoReemplazo && usarTasaHistoricaOrigen),
        usernameSupervisor: (notaCreditoReemplazo && usarTasaHistoricaOrigen && usernameSupTasa.trim()) ? usernameSupTasa.trim() : null,
        claveSupervisor: (notaCreditoReemplazo && usarTasaHistoricaOrigen && claveSupTasa) ? claveSupTasa : null,
        aplicacionesAnticipo: sinInicialCashea ? [] : aplicacionesLote,
        pagos: sinInicialCashea ? [] : pagosLote,
        detalles: detallesPayload
      };

      const r = await fetch(API_URL + '/Ventas', { method: 'POST', headers: headers(), body: JSON.stringify(payload) });
      if (!r.ok) { const t = await r.text(); alert(`Error al registrar la factura (Control ${controlAsignado}): ${t}`); return; }
      const ventaCreada = await r.json();
      facturasEmitidas.push({
        venta: ventaCreada,
        lote: {
          ...lote,
          baseIgtfUSD: igtfResumen.baseIgtfUSD,
          baseIgtfBs: igtfResumen.baseIgtfBs,
          montoIgtfUSD: igtfResumen.montoIgtfUSD,
          montoIgtfBs: igtfResumen.montoIgtfBs
        },
        controlAsignado,
        pagosLote,
        aplicacionesLote,
        financiadoLoteUSD: esCredito ? lote.totalBase : financiadoLoteUSD,
        numeroOrdenCasheaLote
      });

      // Imprime la Factura Fiscal (resumida o detallada según Opción A) y muestra modal para el Anexo No Fiscal.
      const cabImpresion = {
        paciente: pacienteFinal,
        cedulaHistoria: cedulaFinal,
        medicoTratanteNombre,
        cartaAval,
        cliente: clienteSeleccionado,
        tasaDeCambio: tasaEfectiva,
        esCredito,
        esMixto,
        esCashea,
        financiadorTipo,
        formatoEmision: modoEmision,
        emisionResumida: Boolean(esClinica && emisionResumida)
      };
      const esDigital = String(ventaCreada?.formatoEmision || modoEmision).toUpperCase() === 'DIGITAL';
      if (esDigital) {
        const vId = ventaCreada?.ventaId ?? ventaCreada?.id;
        if (String(ventaCreada?.estadoTimbradoDigital || '').toUpperCase() === 'TIMBRADO' && vId) {
          abrirPdfDigitalOficial({ API_URL, headers, empresaId, ventaId: vId }).catch((e) => {
            alert(`Factura timbrada (Control ${ventaCreada?.numeroControl || '—'}), pero no se pudo abrir el PDF oficial automáticamente: ${e?.message || ''}`);
          });
        }
        setModalPostEmision({ facturasEmitidas, cab: cabImpresion });
      } else {
        imprimirFacturaClinica(facturasEmitidas, cabImpresion, cuentasBancarias, categoriaDe);
        if (esClinica && emisionResumida) {
          setModalPostEmision({ facturasEmitidas, cab: cabImpresion });
        }
      }

      // Auto-avanza el N° de control exactamente en +1 para la siguiente operación en caja.
      if (modoEmision === 'FORMA_LIBRE' && esControlValido) {
        setUltimoControlEmitido(controlAsignado || '');
        setNumeroControlInicial(incrementarControl(numeroControlInicial, 1));
        setControlConfirmado(false);
      }

      setCarrito([]);
      setClienteFiscal(null);
      setPacienteId(''); setPaciente(''); setCedulaHistoria('');
      setMedicoTratanteId(''); setCartaAval('');
      setPagosLista([crearFilaPago(metodoDefecto, '')]);
      setAnticiposDisponibles([]);
      setAnticiposAplicados([]);
      setCuentaCajaId('');
      setNumeroOrdenCashea('');
      setCasheaSinInicial(false);
      setExonerarIgtf(false);
      setNotaCreditoReemplazo(null);
      setUsarTasaHistoricaOrigen(false);
      setUsernameSupTasa('');
      setClaveSupTasa('');
      setPedidoActivoId(null);
      setFinanciadorTipo('PACIENTE');
      setCondicion('contado');
    } catch {
      alert('Error de conexión al registrar las facturas.');
    } finally {
      setEnviando(false);
    }
  };

  const imprimirDocumentoClinicoSeguro = async (ventaId, tipo = 'anexo') => {
    if (!ventaId) {
      alert('No se encontró el ID de la factura para imprimir.');
      return;
    }
    setImprimiendoDoc(`${ventaId}:${tipo}`);
    try {
      await obtenerYImprimirDocumentoClinico({ API_URL, headers, empresaId, ventaId, tipo });
    } catch (e) {
      alert(`Error al imprimir ${tipo === 'anexo' ? 'el Anexo No Fiscal' : 'la Factura Fiscal'}: ${e?.message || 'Error de conexión'}`);
    } finally {
      setImprimiendoDoc(null);
    }
  };

  const reintentarTimbradoSeguro = async (ventaId, desdePostEmision = false) => {
    if (!ventaId) return;
    setImprimiendoDoc(`${ventaId}:reintento`);
    try {
      const res = await reintentarTimbradoDigital({ API_URL, headers, empresaId, ventaId });
      if (!res.ok) {
        alert(res.enDelay30s ? `⏳ ${res.message}` : `❌ ${res.message}`);
        return;
      }
      if (res.estadoTimbrado === 'TIMBRADO') {
        alert(`✅ Documento timbrado ante TFHKA. N° Control: ${res.numeroControl || '—'}`);
        abrirPdfDigitalOficial({ API_URL, headers, empresaId, ventaId }).catch(() => {});
      } else {
        alert(`⚠️ Estado actual: ${res.estadoTimbrado}. ${res.mensaje || ''}`);
      }
      if (desdePostEmision) {
        setModalPostEmision((prev) => {
          if (!prev) return prev;
          return {
            ...prev,
            facturasEmitidas: prev.facturasEmitidas.map((f) => {
              const fid = f.venta?.id ?? f.venta?.ventaId;
              if (fid !== ventaId) return f;
              return {
                ...f,
                controlAsignado: res.numeroControl || f.controlAsignado,
                venta: {
                  ...f.venta,
                  numeroControl: res.numeroControl || f.venta?.numeroControl,
                  estadoTimbradoDigital: res.estadoTimbrado,
                  mensajeTimbradoDigital: res.mensaje
                }
              };
            })
          };
        });
      }
      if (mostrarHistorial) await abrirHistorialPOS();
    } finally {
      setImprimiendoDoc(null);
    }
  };

  const enviarCorreoSeguro = async (ventaObj) => {
    const vid = ventaObj?.id ?? ventaObj?.ventaId;
    if (!vid) return;
    setImprimiendoDoc(`${vid}:correo`);
    try {
      const res = await enviarCorreoDigital({ API_URL, headers, empresaId, ventaId: vid, correoDefecto: ventaObj?.cliente?.email || '' });
      if (res) {
        alert(`📧 ${res.mensaje || 'Correo enviado correctamente.'}`);
        if (mostrarHistorial) await abrirHistorialPOS();
      }
    } catch (e) {
      alert(`❌ ${e?.message || 'No se pudo enviar el correo.'}`);
    } finally {
      setImprimiendoDoc(null);
    }
  };

  const rastrearCorreoSeguro = async (vid) => {
    if (!vid) return;
    setImprimiendoDoc(`${vid}:rastreo`);
    try {
      const res = await rastrearCorreoDigital({ API_URL, headers, empresaId, ventaId: vid });
      alert(`🔎 Estado de correo: ${res.estadoCorreo || 'CONSULTADO'}\n${res.mensaje || ''}`);
      if (mostrarHistorial) await abrirHistorialPOS();
    } catch (e) {
      alert(`❌ ${e?.message || 'No se pudo rastrear el correo.'}`);
    } finally {
      setImprimiendoDoc(null);
    }
  };

  const abrirHistorialPOS = async () => {
    if (!empresaId) return;
    setMostrarHistorial(true);
    setCargandoHistorial(true);
    try {
      const r = await fetch(`${API_URL}/Ventas?empresaId=${empresaId}&origen=POS`, { headers: headers() });
      if (!r.ok) {
        const msg = await r.text();
        alert(`No se pudo cargar el historial de facturación: ${msg}`);
        return;
      }
      const data = await r.json();
      const lista = Array.isArray(data) ? data : (data?.$values || []);
      lista.sort((a, b) => Number(b.ventaId ?? b.id ?? 0) - Number(a.ventaId ?? a.id ?? 0));
      setVentasHistorial(lista);
    } catch {
      alert('Error de conexión al cargar el historial de facturación.');
    } finally {
      setCargandoHistorial(false);
    }
  };

  // ATAJOS DE TECLADO Y CIERRE DE DESPLEGABLES POR CLIC EXTERNO
  useEffect(() => {
    const h = (e) => {
      if (e.key === 'F2') {
        e.preventDefault();
        setMostrarResultados(true);
        setIndiceSel(resultados.length > 0 ? 0 : -1);
        inpRef.current?.focus();
      }
      else if (e.key === 'F4') { e.preventDefault(); cargarPedidosEspera(); }
      else if (e.key === 'F10') { e.preventDefault(); finalizarVenta(); }
    };
    window.addEventListener('keydown', h);
    return () => window.removeEventListener('keydown', h);
  });

  useEffect(() => {
    const handleOutside = (e) => {
      if (buscadorRef.current && !buscadorRef.current.contains(e.target)) {
        setMostrarResultados(false);
      }
      if (menuHcRef.current && !menuHcRef.current.contains(e.target)) {
        setMostrarMenuHc(false);
      }
    };
    document.addEventListener('mousedown', handleOutside);
    return () => document.removeEventListener('mousedown', handleOutside);
  }, []);

  useEffect(() => {
    if (mostrarResultados) {
      setIndiceSel(resultados.length > 0 ? 0 : -1);
    }
  }, [busquedaItems, pestana, mostrarResultados, resultados.length]);

  const onKeyBusqueda = (e) => {
    if (e.key === 'Escape') {
      e.preventDefault();
      setMostrarResultados(false);
      setIndiceSel(-1);
    } else if (e.key === 'ArrowDown') {
      e.preventDefault();
      if (!mostrarResultados) {
        setMostrarResultados(true);
        setIndiceSel(resultados.length > 0 ? 0 : -1);
      } else {
        setIndiceSel((i) => (i < resultados.length - 1 ? i + 1 : i));
      }
    } else if (e.key === 'ArrowUp') {
      e.preventDefault();
      setIndiceSel((i) => (i > 0 ? i - 1 : 0));
    } else if (e.key === 'Enter') {
      e.preventDefault();
      const idx = indiceSel >= 0 ? indiceSel : 0;
      if (resultados[idx]) agregarLinea(resultados[idx]);
    }
  };

  if (cargando) {
    return <div style={{ padding: '40px', color: C.mute, textAlign: 'center' }}>⏳ Cargando catálogo clínico…</div>;
  }

  const totalUnidades = carrito.reduce((sum, l) => sum + num(l.cantidad), 0);
  const ctaCajaSel = cuentasCaja.find((c) => String(c.id) === String(cuentaCajaId));
  const codigoCajaTexto = ctaCajaSel ? ctaCajaSel.codigoCuenta : '1.1.1.1.01';
  const folioLabel = tipoFolio === 'HOSPITALIZACION'
    ? `Hospitalización${habitacionCama ? ` (${habitacionCama})` : ''}`
    : (tipoFolio === 'EMERGENCIA' ? 'Emergencia' : 'Consulta');

  return (
    <div style={{ padding: '10px 14px', color: C.text, background: C.bg, minHeight: '100vh', boxSizing: 'border-box' }}>
      {/* BARRA SUPERIOR */}
      <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', marginBottom: '8px', gap: '10px', flexWrap: 'wrap' }}>
        <div style={{ display: 'flex', alignItems: 'baseline', gap: '10px', flexWrap: 'wrap' }}>
          <h2 style={{ margin: 0, color: C.rojo, fontSize: '1.1rem' }}>🏥 Facturación Clínica</h2>
          <span style={{ color: C.mute, fontSize: '0.78rem' }}>{empresaActiva?.razonSocial || empresaActiva?.nombre || ''}</span>
        </div>
        <div style={{ display: 'flex', gap: '6px', alignItems: 'center', flexWrap: 'wrap' }}>
          <button onClick={cargarPedidosEspera} style={{ ...bEstilo(C.verde), padding: '5px 9px', fontSize: '0.74rem' }} title="Cuentas en Espera (F4)">
            📋 Espera (F4)
          </button>
          <button onClick={guardarEnEspera} style={{ ...bEstilo(C.ambar), padding: '5px 9px', fontSize: '0.74rem' }} title="Guardar cuenta actual en espera">
            ⏸️ Pausar
          </button>
          <button onClick={abrirHistorialPOS} style={{ ...bEstilo(C.azul), padding: '5px 9px', fontSize: '0.74rem' }} title="Historial de facturas emitidas y reimpresión de Factura / Anexo">
            📜 Historial
          </button>
          {esClinica && (
            <div ref={menuHcRef} style={{ position: 'relative' }}>
              <button
                type="button"
                onClick={() => setMostrarMenuHc((v) => !v)}
                style={{ background: C.panel, color: C.text, border: '1px solid ' + C.border, borderRadius: '6px', padding: '5px 9px', cursor: 'pointer', fontWeight: 'bold', fontSize: '0.74rem' }}
                title="Opciones de Historia Clínica"
              >
                ⚙️ HC ▾
              </button>
              {mostrarMenuHc && (
                <div style={{ position: 'absolute', right: 0, top: 'calc(100% + 4px)', zIndex: 70, minWidth: '195px', background: C.panel2, border: '1px solid ' + C.border, borderRadius: '8px', boxShadow: '0 10px 24px rgba(0,0,0,0.55)', padding: '4px', display: 'flex', flexDirection: 'column', gap: '2px' }}>
                  <button
                    type="button"
                    onClick={() => { setMostrarMenuHc(false); abrirModalCorregirHc(); }}
                    style={{ textAlign: 'left', background: 'transparent', color: C.ambar, border: 'none', borderRadius: '5px', padding: '7px 9px', cursor: 'pointer', fontSize: '0.76rem', fontWeight: 'bold' }}
                    title="Corregir error de cédula o fusionar con Historia existente (requiere supervisor)"
                  >
                    🔗 Corregir Cédula / HC
                  </button>
                  <button
                    type="button"
                    onClick={() => { setMostrarMenuHc(false); verAuditoriaHc(); }}
                    style={{ textAlign: 'left', background: 'transparent', color: C.text, border: 'none', borderRadius: '5px', padding: '7px 9px', cursor: 'pointer', fontSize: '0.76rem' }}
                  >
                    📜 Auditoría HC
                  </button>
                </div>
              )}
            </div>
          )}
          <span style={{ color: C.azul, fontWeight: 'bold', fontSize: '0.82rem', padding: '0 4px' }}>Tasa BCV: {fmtBs(num(tasa))} Bs/$</span>
          <button onClick={() => setMostrarControlCaja(true)} title="Abrir Control de Caja"
            style={{ background: cajaAbierta ? C.verde : C.rojo, color: '#0b1220', border: 'none', borderRadius: '6px', padding: '5px 10px', cursor: 'pointer', fontWeight: 'bold', fontSize: '0.74rem' }}>
            {cajaAbierta ? '🔓 Caja Abierta' : '🔒 Caja Cerrada — Abrir Turno'}
          </button>
        </div>
      </div>

      <BannerRefacturacionNC
        notaCredito={notaCreditoReemplazo}
        tasaDia={tasa}
        usarTasaHistorica={usarTasaHistoricaOrigen}
        onChangeUsarTasaHistorica={(flag) => {
          setUsarTasaHistoricaOrigen(flag);
          if (notaCreditoReemplazo && !esMetodoUSD(notaCreditoReemplazo.metodoPago) && pagosLista.length === 1) {
            const nuevaTasa = flag ? num(notaCreditoReemplazo.tasaOrigen) : num(tasa);
            if (nuevaTasa > 0) {
              setPagosLista([crearFilaPago(notaCreditoReemplazo.metodoPago, String(round2(notaCreditoReemplazo.montoUSD * nuevaTasa)))]);
            }
          }
        }}
        esSupervisor={esSupervisor}
        usernameSupervisor={usernameSupTasa}
        onChangeUsernameSupervisor={setUsernameSupTasa}
        claveSupervisor={claveSupTasa}
        onChangeClaveSupervisor={setClaveSupTasa}
        onDesvincular={() => {
          setNotaCreditoReemplazo(null);
          setUsarTasaHistoricaOrigen(false);
          setUsernameSupTasa('');
          setClaveSupTasa('');
        }}
      />

      {/* CABECERA CLINICA COMPACTA (2 FILAS / COLAPSABLE) */}
      <div style={{ background: C.panel, border: '1px solid ' + C.border, borderRadius: '10px', padding: cabeceraColapsada ? '7px 12px' : '9px 12px', marginBottom: '10px' }}>
        {cabeceraColapsada ? (
          <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', gap: '10px', flexWrap: 'wrap', fontSize: '0.78rem' }}>
            <div style={{ display: 'flex', gap: '12px', flexWrap: 'wrap', alignItems: 'center' }}>
              <span><span style={{ color: C.mute }}>Pagador:</span> <b>{clienteFiscal ? `${clienteFiscal.nombre} (${clienteFiscal.rif})` : 'Cliente Eventual'}</b></span>
              <span style={{ color: C.dim }}>|</span>
              <span><span style={{ color: C.mute }}>Paciente:</span> <b style={{ color: C.verde }}>{paciente || '—'}</b>{cedulaHistoria ? ` · ${cedulaHistoria}` : ''}</span>
              <span style={{ color: C.dim }}>|</span>
              <span><span style={{ color: C.mute }}>Dr.:</span> <b>{medicoTratanteNombre || 'Sin médico'}</b></span>
              <span style={{ color: C.dim }}>|</span>
              <span><span style={{ color: C.mute }}>Folio:</span> <b style={{ color: C.azul }}>{folioLabel}</b>{cartaAval ? ` · Aval: ${cartaAval}` : ''}</span>
            </div>
            <button
              type="button"
              onClick={() => setCabeceraColapsada(false)}
              style={{ background: C.panel2, color: C.azul, border: '1px solid ' + C.border, borderRadius: '5px', padding: '3px 8px', cursor: 'pointer', fontSize: '0.72rem', fontWeight: 'bold' }}
            >
              ▼ Editar cabecera
            </button>
          </div>
        ) : (
          <div style={{ display: 'grid', gridTemplateColumns: 'repeat(12, minmax(0, 1fr))', gap: '8px', alignItems: 'end' }}>
            {/* FILA 1: Cliente Fiscal (5) + Paciente (5) + Cédula/HC (2) */}
            <div style={{ gridColumn: 'span 5' }}>
              <label style={{ fontSize: '0.7rem', color: C.mute, display: 'block', marginBottom: '2px' }}>Cliente Fiscal (Pagador / Aseguradora)</label>
              <div style={{ display: 'flex', gap: '4px', alignItems: 'stretch' }}>
                <select
                  value={clienteFiscal?.id || ''}
                  onChange={(e) => { const id = Number(e.target.value); setClienteFiscal(clientes.find((c) => c.id === id) || null); }}
                  style={{ ...inputEstilo, flex: 1, minWidth: 0, padding: '5px 8px', fontSize: '0.8rem', height: '30px' }}
                >
                  <option value="">— Cliente Eventual —</option>
                  {clientes.map((c) => <option key={c.id} value={c.id}>{c.nombre} ({formatearDocumentoVisual(c.rif, c.tipoIdentificacion)})</option>)}
                </select>
                <button onClick={() => setModalCliente(true)} style={{ ...bEstilo(C.azul), padding: '0 9px', height: '30px', fontSize: '0.78rem', flexShrink: 0 }} title="Nuevo Cliente Fiscal">➕</button>
              </div>
            </div>

            <div style={{ gridColumn: 'span 5' }}>
              <label style={{ fontSize: '0.7rem', color: C.mute, display: 'block', marginBottom: '2px' }}>Paciente (desde BD)</label>
              <div style={{ display: 'flex', gap: '4px', alignItems: 'stretch' }}>
                <select
                  value={pacienteId}
                  onChange={(e) => seleccionarPaciente(e.target.value)}
                  style={{ ...inputEstilo, flex: 1, minWidth: 0, padding: '5px 8px', fontSize: '0.8rem', height: '30px' }}
                >
                  <option value="">— Buscar paciente —</option>
                  {pacientes.filter((p) => !esJuridico(p.rif)).map((p) => <option key={p.id} value={p.id}>{p.nombre} ({p.rif ? formatearDocumentoVisual(p.rif, p.tipoIdentificacion) : 'S/RIF'}){p.numeroHistoriaClinica ? ' · HC ' + p.numeroHistoriaClinica : ''}</option>)}
                </select>
                <button onClick={pacienteIgualPagador} style={{ ...bEstilo(C.azul), padding: '0 8px', height: '30px', fontSize: '0.78rem', flexShrink: 0 }} title="Paciente = Pagador">👤</button>
                <button onClick={() => { setModalPaciente(true); cargarHistoriasClinicas(''); }} style={{ ...bEstilo(C.verde), padding: '0 9px', height: '30px', fontSize: '0.78rem', flexShrink: 0 }} title="Nuevo Paciente">➕</button>
              </div>
            </div>

            <div style={{ gridColumn: 'span 2' }}>
              <label style={{ fontSize: '0.7rem', color: C.mute, display: 'block', marginBottom: '2px' }}>Cédula / HC</label>
              <input value={cedulaHistoria} onChange={(e) => setCedulaHistoria(e.target.value)} style={{ ...inputEstilo, width: '100%', padding: '5px 8px', fontSize: '0.8rem', height: '30px' }} placeholder="V-0000 / HC-0001" />
            </div>

            {/* FILA 2: Médico (4) + Carta Aval (3/2) + Tipo Folio (3/2) + Habitación (2 if hosp) + Toggle (2) */}
            <div style={{ gridColumn: 'span 4' }}>
              <label style={{ fontSize: '0.7rem', color: C.mute, display: 'block', marginBottom: '2px' }}>Médico Tratante</label>
              <div style={{ display: 'flex', gap: '4px', alignItems: 'stretch' }}>
                <select value={medicoTratanteId} onChange={(e) => setMedicoTratanteId(e.target.value)} style={{ ...inputEstilo, flex: 1, minWidth: 0, padding: '5px 8px', fontSize: '0.8rem', height: '30px' }}>
                  <option value="">— Sin médico —</option>
                  {medicos.map((m) => <option key={m.id} value={m.id}>{m.nombreCompleto} ({formatearDocumentoVisual(m.rif, 'RIF')})</option>)}
                </select>
                <button onClick={() => setModalMedico(true)} style={{ ...bEstilo(C.morado), padding: '0 9px', height: '30px', fontSize: '0.78rem', flexShrink: 0 }} title="Nuevo Médico">➕</button>
              </div>
            </div>

            <div style={{ gridColumn: tipoFolio === 'HOSPITALIZACION' ? 'span 2' : 'span 3' }}>
              <label style={{ fontSize: '0.7rem', color: C.mute, display: 'block', marginBottom: '2px' }}>N° Carta Aval / Póliza</label>
              <input value={cartaAval} onChange={(e) => setCartaAval(e.target.value)} style={{ ...inputEstilo, width: '100%', padding: '5px 8px', fontSize: '0.8rem', height: '30px' }} placeholder="Opcional" />
            </div>

            <div style={{ gridColumn: tipoFolio === 'HOSPITALIZACION' ? 'span 2' : 'span 3' }}>
              <label style={{ fontSize: '0.7rem', color: C.mute, display: 'block', marginBottom: '2px' }}>Tipo de Folio</label>
              <select value={tipoFolio} onChange={(e) => setTipoFolio(e.target.value)} style={{ ...inputEstilo, width: '100%', padding: '5px 8px', fontSize: '0.8rem', height: '30px' }}>
                <option value="CONSULTA">Consulta</option>
                <option value="EMERGENCIA">Emergencia</option>
                <option value="HOSPITALIZACION">Hospitalización</option>
              </select>
            </div>

            {tipoFolio === 'HOSPITALIZACION' && (
              <div style={{ gridColumn: 'span 2' }}>
                <label style={{ fontSize: '0.7rem', color: C.mute, display: 'block', marginBottom: '2px' }}>Habitación / Cama</label>
                <input value={habitacionCama} onChange={(e) => setHabitacionCama(e.target.value)} style={{ ...inputEstilo, width: '100%', padding: '5px 8px', fontSize: '0.8rem', height: '30px' }} placeholder="Hab. 204 / B" />
              </div>
            )}

            <div style={{ gridColumn: 'span 2', display: 'flex', justifyContent: 'flex-end' }}>
              <button
                type="button"
                onClick={() => setCabeceraColapsada(true)}
                style={{ width: '100%', height: '30px', background: C.panel2, color: C.mute, border: '1px solid ' + C.border, borderRadius: '6px', padding: '0 8px', cursor: 'pointer', fontSize: '0.72rem', fontWeight: 'bold', whiteSpace: 'nowrap' }}
                title="Colapsar cabecera a una línea resumen"
              >
                ▲ Ocultar cabecera
              </button>
            </div>
          </div>
        )}
      </div>

      <div style={{ display: 'flex', gap: '12px', flexWrap: 'wrap', alignItems: 'flex-start' }}>
        {/* COLUMNA IZQUIERDA: buscador flotante + carrito siempre visible */}
        <div style={{ flex: 1, minWidth: '480px', display: 'flex', flexDirection: 'column', gap: '8px' }}>
          <div ref={buscadorRef} style={{ position: 'relative', background: C.panel, border: '1px solid ' + C.border, borderRadius: '10px', padding: '8px 10px' }}>
            <div style={{ display: 'flex', gap: '5px', marginBottom: '6px', flexWrap: 'wrap' }}>
              {PESTANAS.map((t) => {
                const activo = pestana === t.id;
                return (
                  <button
                    key={t.id}
                    type="button"
                    onClick={() => {
                      setPestana(t.id);
                      if (t.id !== 'todos') setMostrarResultados(true);
                    }}
                    style={{ background: activo ? C.verde : C.panel2, color: activo ? '#0b1220' : C.mute, border: '1px solid ' + C.border, borderRadius: '5px', padding: '4px 9px', cursor: 'pointer', fontWeight: 'bold', fontSize: '0.74rem' }}
                  >
                    {t.label}
                  </button>
                );
              })}
            </div>
            <div style={{ display: 'flex', gap: '6px', alignItems: 'center' }}>
              <input
                ref={inpRef}
                value={busquedaItems}
                onFocus={() => {
                  if (skipFocusOpenRef.current) {
                    skipFocusOpenRef.current = false;
                    return;
                  }
                  setMostrarResultados(true);
                }}
                onChange={(e) => {
                  setBusquedaItems(e.target.value);
                  setMostrarResultados(true);
                }}
                onKeyDown={onKeyBusqueda}
                placeholder="F2 — Buscar ítem por nombre o código…"
                style={{ ...inputEstilo, flex: 1, padding: '6px 10px', fontSize: '0.82rem' }}
              />
              <button
                type="button"
                onClick={() => setMostrarResultados((v) => !v)}
                style={{
                  background: mostrarResultados ? C.azul : C.panel2,
                  color: mostrarResultados ? '#0b1220' : C.text,
                  border: '1px solid ' + C.border,
                  borderRadius: '6px',
                  padding: '6px 10px',
                  cursor: 'pointer',
                  fontWeight: 'bold',
                  fontSize: '0.75rem',
                  whiteSpace: 'nowrap'
                }}
              >
                📂 Catálogo {mostrarResultados ? '▲' : '▼'}
              </button>
            </div>

            {mostrarResultados && (
              <div style={{ position: 'absolute', top: 'calc(100% + 4px)', left: 0, right: 0, zIndex: 60, maxHeight: '300px', overflowY: 'auto', background: '#0f172a', border: '1px solid #3b82f6', borderRadius: '8px', boxShadow: '0 12px 28px rgba(0,0,0,0.6)' }}>
                {resultados.map((p, i) => {
                  const cat = categoriaDe(p);
                  const badge = cat === 'honorario' ? ['👨‍⚕️ Honorario', C.morado] : cat === 'servicio' ? ['🩺 Servicio', C.verde] : (p.porcentajeIva > 0 ? ['💊 IVA ' + p.porcentajeIva + '%', C.azul] : ['💊 Exento', C.ambar]);
                  return (
                    <div
                      key={p.idProductoUnidad}
                      onClick={() => agregarLinea(p)}
                      onMouseEnter={() => setIndiceSel(i)}
                      style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', gap: '8px', padding: '5px 8px', cursor: 'pointer', fontSize: '0.78rem', background: indiceSel === i ? '#1e3a5f' : 'transparent', borderBottom: '1px solid ' + C.border }}
                    >
                      <div style={{ flex: 1, minWidth: 0, whiteSpace: 'nowrap', overflow: 'hidden', textOverflow: 'ellipsis' }}>
                        <span style={{ fontWeight: 'bold', color: C.text }}>{p.descripcion}</span>
                        <span style={{ color: C.mute, fontSize: '0.71rem' }}> · {p.codigoProd}{!p.esServicio ? ' · Stock: ' + p.stockActual : ''}</span>
                      </div>
                      <div style={{ display: 'flex', alignItems: 'center', gap: '8px', flexShrink: 0 }}>
                        <span style={{ fontWeight: 'bold', fontVariantNumeric: 'tabular-nums' }}>
                          ${fmt2(p.precioMonedaBase)} <span style={{ color: C.mute, fontWeight: 'normal', fontSize: '0.71rem' }}>/ {fmtBs(p.precioMonedaBase * tasaEfectiva)} Bs</span>
                        </span>
                        <span style={{ fontSize: '0.67rem', background: badge[1] + '22', color: badge[1], padding: '1px 6px', borderRadius: '4px', fontWeight: 'bold', minWidth: '82px', textAlign: 'center' }}>{badge[0]}</span>
                      </div>
                    </div>
                  );
                })}
                {resultados.length === 0 && <div style={{ padding: '12px', color: C.dim, textAlign: 'center', fontSize: '0.78rem' }}>Sin resultados para esta búsqueda.</div>}
              </div>
            )}
          </div>

          {/* TABLA CARRITO SIEMPRE VISIBLE */}
          <div style={{ background: C.panel, border: '1px solid ' + C.border, borderRadius: '10px', display: 'flex', flexDirection: 'column', overflow: 'hidden' }}>
            <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', padding: '6px 10px', background: C.panel2, borderBottom: '1px solid ' + C.border, fontSize: '0.77rem', gap: '8px', flexWrap: 'wrap' }}>
              <div style={{ display: 'flex', alignItems: 'center', gap: '8px', flexWrap: 'wrap' }}>
                <span style={{ fontWeight: 'bold', color: C.text }}>
                  🧾 Ítems en Factura <span style={{ color: C.azul }}>({carrito.length} {carrito.length === 1 ? 'línea' : 'líneas'} · {totalUnidades} uds)</span>
                </span>
                {pedidoActivoId && (
                  <span style={{ display: 'inline-flex', alignItems: 'center', gap: '5px', fontSize: '0.7rem', background: '#1e3a5f', color: C.azul, border: '1px solid ' + C.azul, borderRadius: '999px', padding: '2px 8px', fontWeight: 'bold' }}>
                    📋 Pedido en espera #{pedidoActivoId}
                    <button
                      type="button"
                      onClick={() => setPedidoActivoId(null)}
                      style={{ background: 'transparent', color: C.text, border: 'none', cursor: 'pointer', padding: 0, fontSize: '0.72rem', fontWeight: 'bold' }}
                      title="Desvincular este pedido (la cuenta seguirá en espera)"
                    >
                      ✕ Desvincular
                    </button>
                  </span>
                )}
              </div>
              {carrito.length > 0 && (
                <span style={{ fontSize: '0.7rem', background: C.panel, color: modoEmision === 'FORMA_LIBRE' ? C.ambar : C.verde, border: '1px solid ' + C.border, borderRadius: '999px', padding: '2px 8px', fontWeight: 'bold' }}>
                  {modoEmision === 'FORMA_LIBRE'
                    ? `🧾 ${facturasPlanificadas.length} ${facturasPlanificadas.length === 1 ? 'hoja' : 'hojas'} Forma Libre`
                    : '📄 Emisión Digital'}
                </span>
              )}
            </div>
            <div style={{ minHeight: '360px', maxHeight: 'calc(100vh - 250px)', overflowY: 'auto' }}>
              <table style={{ width: '100%', borderCollapse: 'collapse', fontSize: '0.79rem' }}>
                <thead style={{ position: 'sticky', top: 0, zIndex: 5 }}>
                  <tr style={{ background: C.panel2, color: C.azul, boxShadow: '0 1px 0 ' + C.border }}>
                    <th style={{ padding: '7px 8px', textAlign: 'left' }}>Ítem</th>
                    <th style={{ padding: '7px 6px', width: '68px' }}>Cant.</th>
                    <th style={{ padding: '7px 6px', width: '88px' }}>Precio $</th>
                    <th style={{ padding: '7px 8px', textAlign: 'right', width: '115px' }}>Total $ / Bs.</th>
                    <th style={{ width: '32px' }}></th>
                  </tr>
                </thead>
                <tbody>
                  {carrito.length === 0 ? (
                    <tr><td colSpan={5} style={{ padding: '32px 18px', textAlign: 'center', color: C.dim }}>Sin ítems facturados. Presione <b>F2</b> para buscar o abra <b>📂 Catálogo</b>.</td></tr>
                  ) : carrito.map((l) => {
                    const cat = categoriaDe(l);
                    const colorCat = cat === 'honorario' ? C.morado : cat === 'servicio' ? C.verde : C.ambar;
                    const totalLineaUsd = round2(l.precioMonedaBase * l.cantidad);
                    return (
                      <tr key={l.uid} style={{ borderTop: '1px solid ' + C.border }}>
                        <td style={{ padding: '5px 8px' }}>
                          <div style={{ fontWeight: 'bold' }}>
                            {l.descripcion}{' '}
                            <small style={{ color: colorCat }}>({cat})</small>
                            {num(l.porcentajeIva) <= 0 && (
                              <small style={{ color: C.rojo, marginLeft: '4px' }}>(E)</small>
                            )}
                          </div>
                          {cat === 'honorario' && (
                            <select value={l.medicoId || ''} onChange={(e) => cambiarMedico(l.uid, e.target.value)} style={{ ...inputEstilo, marginTop: '3px', width: '100%', fontSize: '0.72rem', padding: '4px 6px' }}>
                              <option value="">— Médico beneficiario —</option>
                              {medicos.map((m) => <option key={m.id} value={m.id}>{m.nombreCompleto} ({formatearDocumentoVisual(m.rif, 'RIF')})</option>)}
                            </select>
                          )}
                          {cat === 'comida' && (
                            <div style={{ display: 'flex', gap: '6px', alignItems: 'center', marginTop: '3px', fontSize: '0.72rem', color: C.mute }}>
                              <span>Costo 3ro $:</span>
                              <input type="number" step="0.01" min="0" value={l.costoServicioBase ?? 0}
                                onChange={(e) => cambiarCostoComida(l.uid, e.target.value)}
                                style={{ ...inputEstilo, width: '68px', padding: '3px 6px', fontSize: '0.72rem' }} />
                              <span>Margen %:</span>
                              <input type="number" step="0.5" min="0" value={l.porcentajeMargen ?? 0}
                                onChange={(e) => cambiarMargenComida(l.uid, e.target.value)}
                                style={{ ...inputEstilo, width: '54px', padding: '3px 6px', fontSize: '0.72rem' }} />
                              <button type="button" onClick={() => cambiarMargenComida(l.uid, 0)}
                                style={{ background: C.panel2, color: C.ambar, border: '1px solid ' + C.border, borderRadius: '4px', padding: '2px 6px', cursor: 'pointer', fontSize: '0.68rem' }}
                                title="Facturar al costo (0% ganancia)">0% Costo</button>
                            </div>
                          )}
                        </td>
                        <td style={{ padding: '5px 6px' }}>
                          <input
                            type="text"
                            inputMode="decimal"
                            value={l.cantidadTexto ?? String(l.cantidad ?? 1)}
                            onFocus={(e) => e.target.select()}
                            onChange={(e) => cambiarCantidad(l.uid, e.target.value)}
                            onBlur={() => onBlurCantidad(l.uid)}
                            style={{ ...inputEstilo, width: '58px', padding: '4px 6px', fontSize: '0.8rem', textAlign: 'right' }}
                          />
                        </td>
                        <td style={{ padding: '5px 6px' }}>
                          <input
                            type="text"
                            inputMode="decimal"
                            placeholder="0.00"
                            value={l.precioTexto ?? (num(l.precioMonedaBase) > 0 ? String(l.precioMonedaBase) : '')}
                            onFocus={(e) => e.target.select()}
                            onChange={(e) => cambiarPrecio(l.uid, e.target.value)}
                            onBlur={() => onBlurPrecio(l.uid)}
                            style={{ ...inputEstilo, width: '78px', padding: '4px 6px', fontSize: '0.8rem', textAlign: 'right' }}
                          />
                        </td>
                        <td style={{ padding: '5px 8px', textAlign: 'right', fontVariantNumeric: 'tabular-nums' }}>
                          <div style={{ fontWeight: 'bold' }}>${fmt2(totalLineaUsd)}</div>
                          <div style={{ fontSize: '0.68rem', color: C.mute }}>{fmtBs(totalLineaUsd * tasaEfectiva)} Bs</div>
                        </td>
                        <td style={{ padding: '5px', textAlign: 'center' }}><button onClick={() => quitarLinea(l.uid)} style={{ background: 'transparent', border: 'none', color: C.rojo, cursor: 'pointer', fontSize: '0.95rem' }}>✕</button></td>
                      </tr>
                    );
                  })}
                </tbody>
              </table>
            </div>
          </div>
        </div>

        {/* COLUMNA DERECHA: LIQUIDACIÓN Y TESORERÍA COMPACTA */}
        <div style={{ width: '340px', display: 'flex', flexDirection: 'column', gap: '8px' }}>
          <div style={{ background: C.panel, border: '1px solid ' + C.border, borderRadius: '10px', padding: '9px 11px' }}>
            <h3 style={{ margin: '0 0 6px 0', fontSize: '0.82rem', color: C.azul }}>💵 Liquidación Multimoneda</h3>
            <div style={{ display: 'grid', gridTemplateColumns: 'repeat(3, 1fr)', gap: '6px', background: C.panel2, borderRadius: '6px', padding: '5px 8px', marginBottom: '6px', fontSize: '0.73rem' }}>
              <div>
                <div style={{ color: C.mute, fontSize: '0.66rem' }}>Exento</div>
                <div style={{ fontWeight: 'bold', fontVariantNumeric: 'tabular-nums' }}>${fmt2(subtotalExento)}</div>
              </div>
              <div>
                <div style={{ color: C.mute, fontSize: '0.66rem' }}>Base 16%</div>
                <div style={{ fontWeight: 'bold', fontVariantNumeric: 'tabular-nums' }}>${fmt2(baseGravada)}</div>
              </div>
              <div style={{ textAlign: 'right' }}>
                <div style={{ color: C.mute, fontSize: '0.66rem' }}>IVA</div>
                <div style={{ fontWeight: 'bold', fontVariantNumeric: 'tabular-nums' }}>${fmt2(ivaBase)}</div>
              </div>
            </div>
            <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', gap: '8px', paddingTop: '5px', borderTop: '1px solid ' + C.border }}>
              <div>
                <div style={{ fontSize: '0.67rem', color: C.mute }}>{igtfResumen.montoIgtfUSD > 0 ? 'Total Factura (c/IVA)' : 'Total USD'}</div>
                <div style={{ fontWeight: 'bold', fontSize: igtfResumen.montoIgtfUSD > 0 ? '0.88rem' : '1.02rem', fontVariantNumeric: 'tabular-nums' }}>${fmt2(totalBase)}</div>
              </div>
              <div style={{ textAlign: 'right' }}>
                <div style={{ fontSize: '0.67rem', color: C.mute }}>{igtfResumen.montoIgtfUSD > 0 ? 'Factura Bs. (c/IVA)' : 'Total Bs. (BCV)'}</div>
                <div style={{ fontWeight: 'bold', color: igtfResumen.montoIgtfUSD > 0 ? C.text : C.verde, fontSize: igtfResumen.montoIgtfUSD > 0 ? '0.88rem' : '1.02rem', fontVariantNumeric: 'tabular-nums' }}>{fmtBs(totalExt)} Bs</div>
              </div>
            </div>
            {igtfResumen.montoIgtfUSD > 0 && (
              <div style={{ marginTop: '6px', paddingTop: '6px', borderTop: '1px dashed ' + C.border, display: 'grid', gap: '3px', fontSize: '0.73rem' }}>
                <div style={{ display: 'flex', justifyContent: 'space-between', color: C.mute }}>
                  <span>Base IGTF (3%):</span>
                  <span>${fmt2(igtfResumen.baseIgtfUSD)} ({fmtBs(igtfResumen.baseIgtfBs)} Bs)</span>
                </div>
                <div style={{ display: 'flex', justifyContent: 'space-between', color: C.ambar, fontWeight: 'bold' }}>
                  <span>IGTF Percibido (3%):</span>
                  <span>${fmt2(igtfResumen.montoIgtfUSD)} ({fmtBs(igtfResumen.montoIgtfBs)} Bs)</span>
                </div>
                <div style={{ display: 'flex', justifyContent: 'space-between', color: C.verde, fontWeight: 'bold', fontSize: '0.9rem', paddingTop: '3px', borderTop: '1px solid ' + C.border }}>
                  <span>Total a Pagar (incl. IGTF):</span>
                  <span>${fmt2(totalAPagarUSD)} · {fmtBs(totalAPagarBs)} Bs</span>
                </div>
              </div>
            )}
            {esContribuyenteEspecial(empresaActiva?.tipoContribuyente) && igtfResumen.pagosDivisasUSD > 0 && (
              <label style={{ display: 'flex', alignItems: 'center', gap: '6px', marginTop: '6px', paddingTop: '5px', borderTop: '1px solid ' + C.border, fontSize: '0.71rem', color: exonerarIgtf ? C.ambar : C.mute, cursor: 'pointer' }}>
                <input
                  type="checkbox"
                  checked={exonerarIgtf}
                  onChange={(e) => {
                    const next = e.target.checked;
                    if (next && !window.confirm('¿Confirma exonerar el IGTF (3%) por tratarse de una operación legalmente exenta/exonerada?')) return;
                    setExonerarIgtf(next);
                  }}
                />
                <span>Exonerar IGTF (operación exenta/exonerada)</span>
              </label>
            )}
          </div>

          <div style={{ background: C.panel, border: '1px solid ' + C.border, borderRadius: '10px', padding: '9px 11px' }}>
            <div style={{ display: 'grid', gridTemplateColumns: 'repeat(4, 1fr)', gap: '5px', marginBottom: '6px' }}>
              <button
                onClick={() => { setCondicion('contado'); setFinanciadorTipo('PACIENTE'); setCasheaSinInicial(false); }}
                style={{ background: condicion === 'contado' ? C.verde : C.panel2, color: condicion === 'contado' ? '#0b1220' : C.mute, border: '1px solid ' + C.border, borderRadius: '6px', padding: '7px 4px', cursor: 'pointer', fontWeight: 'bold', fontSize: '0.72rem' }}
              >
                Contado
              </button>
              <button
                onClick={() => { setCondicion('mixto'); setFinanciadorTipo('CASHEA'); setCasheaSinInicial(false); }}
                style={{ background: (condicion === 'mixto' && financiadorTipo === 'CASHEA') ? C.morado : C.panel2, color: (condicion === 'mixto' && financiadorTipo === 'CASHEA') ? '#0b1220' : C.mute, border: '1px solid ' + C.border, borderRadius: '6px', padding: '7px 4px', cursor: 'pointer', fontWeight: 'bold', fontSize: '0.72rem' }}
              >
                🟣 Cashea
              </button>
              <button
                onClick={() => { setCondicion('mixto'); setFinanciadorTipo('PACIENTE'); setCasheaSinInicial(false); }}
                style={{ background: (condicion === 'mixto' && financiadorTipo !== 'CASHEA') ? C.azul : C.panel2, color: (condicion === 'mixto' && financiadorTipo !== 'CASHEA') ? '#0b1220' : C.mute, border: '1px solid ' + C.border, borderRadius: '6px', padding: '7px 4px', cursor: 'pointer', fontWeight: 'bold', fontSize: '0.72rem' }}
              >
                Mixto / Seguro
              </button>
              <button
                onClick={() => { setCondicion('credito'); setFinanciadorTipo('PACIENTE'); setCasheaSinInicial(false); }}
                style={{ background: condicion === 'credito' ? C.ambar : C.panel2, color: condicion === 'credito' ? '#0b1220' : C.mute, border: '1px solid ' + C.border, borderRadius: '6px', padding: '7px 4px', cursor: 'pointer', fontWeight: 'bold', fontSize: '0.72rem' }}
              >
                Crédito Total
              </button>
            </div>

            {anticiposDisponibles.length > 0 && condicion !== 'credito' && !(esCashea && casheaSinInicial) && (
              <div style={{ background: '#0f2922', border: '1px solid ' + C.verde, borderRadius: '8px', padding: '8px', marginBottom: '8px', fontSize: '0.74rem' }}>
                <div style={{ fontWeight: 'bold', color: C.verde, marginBottom: '4px' }}>
                  💰 Anticipos disponibles del paciente: ${fmt2(anticiposDisponibles.reduce((s, a) => s + num(a.saldoDisponibleUSD), 0))} USD
                </div>
                {anticiposDisponibles.map((ant) => {
                  const aplicado = anticiposAplicados.find((x) => x.anticipoPacienteId === ant.id);
                  return (
                    <div key={ant.id} style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', gap: '6px', padding: '4px 0', borderTop: '1px dashed rgba(52,211,153,0.25)' }}>
                      <div>
                        <b>ANT-{ant.id}</b> · {ant.departamento} ({ant.metodoPago})<br />
                        <span style={{ color: C.mute, fontSize: '0.68rem' }}>
                          Disp: ${fmt2(ant.saldoDisponibleUSD)} USD (Bs. {fmtBs(ant.saldoDisponibleVES)} @ {num(ant.tasaDeCambio).toFixed(2)})
                        </span>
                      </div>
                      {!aplicado ? (
                        <button onClick={() => agregarAnticipoAAplicar(ant)} style={{ ...bEstilo(C.verde), padding: '4px 8px', fontSize: '0.7rem' }}>
                          ⚡ Aplicar
                        </button>
                      ) : (
                        <div style={{ display: 'flex', alignItems: 'center', gap: '4px' }}>
                          <input
                            type="number"
                            step="0.01"
                            min="0"
                            max={ant.saldoDisponibleUSD}
                            value={aplicado.montoUSD}
                            onChange={(e) => actualizarMontoAnticipo(ant.id, e.target.value)}
                            style={{ ...inputEstilo, width: '76px', padding: '3px 6px', fontSize: '0.72rem' }}
                          />
                          <button onClick={() => quitarAnticipoAplicado(ant.id)} style={{ background: 'transparent', color: C.rojo, border: 'none', cursor: 'pointer', fontWeight: 'bold' }}>✕</button>
                        </div>
                      )}
                    </div>
                  );
                })}
              </div>
            )}

            {condicion === 'mixto' && (
              <div style={{ background: C.panel2, border: '1px solid ' + (financiadorTipo === 'CASHEA' ? C.morado : C.azul), borderRadius: '8px', padding: '8px', marginBottom: '8px', fontSize: '0.74rem', display: 'grid', gap: '6px' }}>
                <div style={{ fontWeight: 'bold', color: financiadorTipo === 'CASHEA' ? C.morado : C.azul }}>
                  {financiadorTipo === 'CASHEA' ? '🟣 Cesión Cashea (Inicial en Caja + Saldo a Cashea)' : '💳 Venta Mixta (Inicial cobrada + Saldo a CxC)'}
                </div>
                {financiadorTipo !== 'CASHEA' && (
                  <select value={financiadorTipo} onChange={(e) => setFinanciadorTipo(e.target.value)} style={{ ...inputEstilo, width: '100%', padding: '5px', fontSize: '0.74rem' }}>
                    <option value="PACIENTE">CxC Cliente / Paciente</option>
                    <option value="SEGURO">Aseguradora / Carta Aval</option>
                  </select>
                )}
                {financiadorTipo === 'CASHEA' && (
                  <>
                    <select value={planCasheaId} onChange={(e) => setPlanCasheaId(e.target.value)} style={{ ...inputEstilo, width: '100%', padding: '5px', fontSize: '0.74rem' }}>
                      {planesCashea.length === 0 && <option value="">Plan Base Cashea</option>}
                      {planesCashea.map((p) => (
                        <option key={p.id} value={p.id}>{p.nombre} ({num(p.porcentajeInicial)}% sugerido)</option>
                      ))}
                    </select>
                    <input
                      value={numeroOrdenCashea}
                      onChange={(e) => setNumeroOrdenCashea(e.target.value.toUpperCase())}
                      placeholder="N° Orden Cashea * (ej: CSH-90421)"
                      style={{ ...inputEstilo, width: '100%', padding: '5px', fontSize: '0.74rem' }}
                    />
                    <label style={{ display: 'flex', alignItems: 'center', gap: '6px', cursor: 'pointer', color: C.text, fontSize: '0.73rem', fontWeight: 'bold' }}>
                      <input
                        type="checkbox"
                        checked={casheaSinInicial}
                        onChange={(e) => {
                          const checked = e.target.checked;
                          setCasheaSinInicial(checked);
                          if (checked) {
                            setPagosLista([crearFilaPago(metodoDefecto, '')]);
                            setAnticiposAplicados([]);
                            setCuentaCajaId('');
                          }
                        }}
                      />
                      <span>Convenio Cashea sin inicial (0%)</span>
                    </label>
                    {casheaSinInicial ? (
                      <div style={{ background: '#1e1b4b', border: '1px solid ' + C.morado, borderRadius: '5px', padding: '5px 7px', fontSize: '0.71rem', color: C.morado, fontWeight: 'bold' }}>
                        100% financiado por Cashea ($0.00 en caja hoy)
                      </div>
                    ) : (
                      <>
                        <div style={{ fontSize: '0.7rem', color: C.mute }}>
                          Cuota inicial sugerida ({pctInicialCashea}%): <b>${fmt2(montoInicialSugeridoCasheaUSD)} USD</b> (puede cobrar cualquier inicial real o $0.00)
                        </div>
                        {hayDiscrepanciaInicialCashea && (
                          <div style={{ background: '#451a03', border: '1px solid ' + C.ambar, borderRadius: '5px', padding: '5px 7px', fontSize: '0.71rem', color: '#fde68a', fontWeight: 'bold' }}>
                            ⚠️ La inicial cobrada (${fmt2(pagadoNetoFacturaUSD)}) difiere del {num(pctInicialCashea)}% del plan (${fmt2(montoInicialSugeridoCasheaUSD)}). Confirme en la app Cashea que el monto financiado sea exactamente ${fmt2(saldoFinanciadoMixtoUSD)} antes de emitir.
                          </div>
                        )}
                      </>
                    )}
                  </>
                )}
                <div style={{ display: 'flex', justifyContent: 'space-between', color: C.verde }}>
                  <span>Inicial neta factura hoy (pagos + ant.):</span>
                  <b>${fmt2((esCashea && casheaSinInicial) ? 0 : pagadoNetoFacturaUSD)} ({fmtBs(((esCashea && casheaSinInicial) ? 0 : pagadoNetoFacturaUSD) * tasaEfectiva)} Bs)</b>
                </div>
                <div style={{ display: 'flex', justifyContent: 'space-between', color: C.morado }}>
                  <span>Saldo enviado a CxC ({financiadorTipo}):</span>
                  <b>${fmt2((esCashea && casheaSinInicial) ? totalBase : saldoFinanciadoMixtoUSD)} ({fmtBs(((esCashea && casheaSinInicial) ? totalBase : saldoFinanciadoMixtoUSD) * tasaEfectiva)} Bs)</b>
                </div>
              </div>
            )}

            {condicion !== 'credito' && !(esCashea && casheaSinInicial) ? (
              <>
                <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', marginBottom: '6px' }}>
                  <span style={{ fontSize: '0.72rem', color: C.mute, fontWeight: 'bold' }}>Formas de Pago Recibidas</span>
                  <button
                    type="button"
                    onClick={() => setPagosLista((prev) => [...prev, crearFilaPago(metodoDefecto, '')])}
                    style={{ ...bEstilo(C.azul), padding: '3px 8px', fontSize: '0.7rem' }}
                  >
                    + Agregar pago
                  </button>
                </div>

                {pagosLista.map((fila) => {
                  const metaMetodo = infoMetodo(fila.metodoPago, metodosActivos);
                  const esUsd = metaMetodo.moneda === 'USD';
                  const montoVal = num(fila.monto);
                  return (
                    <div key={fila.uid} style={{ background: C.panel2, border: '1px solid ' + C.border, borderRadius: '6px', padding: '7px', marginBottom: '6px', display: 'grid', gap: '5px' }}>
                      <div style={{ display: 'flex', gap: '5px', alignItems: 'center' }}>
                        <select
                          value={fila.metodoPago}
                          onChange={(e) => setPagosLista((prev) => prev.map((x) => x.uid === fila.uid ? { ...x, metodoPago: e.target.value, cuentaBancariaId: '', referencia: '' } : x))}
                          style={{ ...inputEstilo, flex: 1, padding: '5px', fontSize: '0.74rem' }}
                        >
                          {(metodosActivos.length > 0 ? metodosActivos : METODOS_LISTA).map((m) => <option key={m.codigo} value={m.codigo}>{m.label}</option>)}
                        </select>
                        <input
                          type="number"
                          step="0.01"
                          min="0"
                          value={fila.monto}
                          onChange={(e) => setPagosLista((prev) => prev.map((x) => x.uid === fila.uid ? { ...x, monto: e.target.value } : x))}
                          placeholder={esUsd ? 'USD 0.00' : 'Bs. 0.00'}
                          style={{ ...inputEstilo, width: '105px', padding: '5px', fontSize: '0.76rem', textAlign: 'right' }}
                        />
                        {pagosLista.length > 1 && (
                          <button
                            type="button"
                            onClick={() => setPagosLista((prev) => prev.filter((x) => x.uid !== fila.uid))}
                            style={{ background: 'transparent', color: C.rojo, border: 'none', cursor: 'pointer', fontWeight: 'bold', padding: '0 4px' }}
                            title="Quitar fila"
                          >✕</button>
                        )}
                      </div>

                      {montoVal > 0 && tasaEfectiva > 0 && (
                        <div style={{ textAlign: 'right', fontSize: '0.68rem', color: C.azul }}>
                          {esUsd ? `≈ ${fmtBs(montoVal * tasaEfectiva)} Bs.` : `≈ $${fmt2(montoVal / tasaEfectiva)} USD`}
                        </div>
                      )}

                      {metaMetodo.requiereBanco && (
                        <div style={{ display: 'grid', gap: '4px' }}>
                          {cuentasBancarias.length > 0 && (
                            <select
                              value={fila.cuentaBancariaId}
                              onChange={(e) => setPagosLista((prev) => prev.map((x) => x.uid === fila.uid ? { ...x, cuentaBancariaId: e.target.value } : x))}
                              style={{ ...inputEstilo, width: '100%', padding: '4px 6px', fontSize: '0.72rem' }}
                            >
                              <option value="">
                                {fila.metodoPago === 'PUNTO_VENTA' ? '— Seleccione Punto de Venta / Banco * —' : '— Seleccione Banco Receptor * —'}
                              </option>
                              {cuentasBancarias
                                .filter((b) => esUsd ? b.moneda === 'USD' : b.moneda === 'VES')
                                .concat(cuentasBancarias.filter((b) => (esUsd ? b.moneda !== 'USD' : b.moneda !== 'VES')))
                                .map((b) => (
                                  <option key={b.id} value={b.id}>
                                    {b.banco} ({b.tipoCuenta} · {b.moneda})
                                  </option>
                                ))}
                            </select>
                          )}
                          <input
                            value={fila.referencia}
                            onChange={(e) => setPagosLista((prev) => prev.map((x) => x.uid === fila.uid ? { ...x, referencia: e.target.value } : x))}
                            placeholder={metaMetodo.requiereRef ? 'N° de Referencia * (obligatorio)' : 'Voucher / Lote POS (opcional)'}
                            style={{ ...inputEstilo, width: '100%', padding: '4px 6px', fontSize: '0.72rem' }}
                          />
                        </div>
                      )}
                    </div>
                  );
                })}

                <div style={{ display: 'flex', justifyContent: 'space-between', fontSize: '0.73rem', marginTop: '3px', padding: '3px 2px', borderTop: '1px solid ' + C.border }}>
                  <span style={{ color: C.mute }}>Total aplicado + recibido:</span>
                  <b style={{ color: totalPagadoBase >= totalAPagarUSD - 0.005 ? C.verde : C.ambar }}>
                    ${fmt2(totalPagadoBase)} USD ({fmtBs(totalPagadoBase * tasaEfectiva)} Bs.)
                  </b>
                </div>

                <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', marginTop: '6px', fontSize: '0.72rem' }}>
                  <span style={{ color: C.mute }}>⚙️ Caja puente: <b style={{ color: C.text }}>{codigoCajaTexto}</b></span>
                  <button
                    type="button"
                    onClick={() => setMostrarSelectorCaja((v) => !v)}
                    style={{ background: 'transparent', color: C.azul, border: 'none', cursor: 'pointer', fontSize: '0.71rem', padding: 0, textDecoration: 'underline' }}
                  >
                    {mostrarSelectorCaja ? 'Ocultar' : 'Cambiar'}
                  </button>
                </div>
                {mostrarSelectorCaja && (
                  <select value={cuentaCajaId} onChange={(e) => setCuentaCajaId(e.target.value)} style={{ ...inputEstilo, width: '100%', marginTop: '4px', padding: '5px', fontSize: '0.74rem' }}>
                    <option value="">— Caja predefinida (1.1.1.1.01) —</option>
                    {cuentasCaja.map((c) => <option key={c.id} value={c.id}>{c.codigoCuenta} · {c.nombreCuenta}</option>)}
                  </select>
                )}
              </>
            ) : (
              <div style={{ fontSize: '0.74rem', color: esCashea ? C.morado : C.ambar, lineHeight: '1.45' }}>
                {esCashea
                  ? '🟣 Convenio Cashea sin inicial (0%): 100% financiado por Cashea ($0.00 en caja hoy). No requiere formas de pago.'
                  : <>Crédito / Carta Aval: genera <b>Cuenta por Cobrar</b> con vencimiento a 15 días. No requiere desglose de pago.</>}
              </div>
            )}

            {modoEmision === 'FORMA_LIBRE' && (
              <div style={{ background: C.panel2, border: '1px solid ' + (esControlValido && controlConfirmado ? C.verde : C.ambar), borderRadius: '8px', padding: '7px 9px', marginTop: '7px', fontSize: '0.73rem' }}>
                <div style={{ fontWeight: 'bold', color: C.ambar, marginBottom: '4px' }}>🧾 Control Preimpreso Forma Libre (Art. 33 PA 0071)</div>
                <label style={{ display: 'block', color: C.mute, marginBottom: '3px', fontSize: '0.7rem' }}>N° de Control de la hoja en impresora *</label>
                <input value={numeroControlInicial} onChange={(e) => { setNumeroControlInicial(e.target.value.toUpperCase()); setControlConfirmado(false); }} placeholder="Ej: 00-016160" style={{ ...inputEstilo, width: '100%', padding: '5px 8px', fontSize: '0.78rem', fontWeight: 'bold', letterSpacing: '0.05em' }} />
                {alertaLongitudControl && (
                  <div style={{ marginTop: '6px', background: '#422006', border: '1px solid ' + C.ambar, color: '#fde68a', borderRadius: '6px', padding: '6px 8px', fontSize: '0.7rem', lineHeight: 1.35 }}>
                    ⚠️ El N° de control tiene <b>{lenControlActual}</b> dígitos tras el guion, distinto a la longitud habitual de la última factura emitida (<b>{ultimoControlEmitido}</b>, {lenControlHabitual} dígitos). Verifique visualmente contra la forma libre física antes de emitir.
                  </div>
                )}
                {desbordaFormaLibre && (
                  <div style={{ marginTop: '6px', background: '#1e1b4b', border: '1px solid ' + C.azul, color: '#bfdbfe', borderRadius: '6px', padding: '6px 8px', fontSize: '0.7rem', lineHeight: 1.35 }}>
                    <div>📄 La factura supera la capacidad de 1 hoja Forma Libre ({CAPACIDAD_LINEAS_FORMA_LIBRE} líneas). Active <b>Emitir Factura Resumida + Anexo No Fiscal</b> para que quepa en una sola hoja preimpresa (no se dividirá en un 2do N° de Control).</div>
                    {esClinica && (
                      <button type="button" onClick={() => setEmisionResumida(true)} style={{ marginTop: '4px', background: C.azul, color: '#0b1220', border: 'none', borderRadius: '4px', padding: '2px 8px', fontSize: '0.68rem', fontWeight: 'bold', cursor: 'pointer' }}>
                        Activar Factura Resumida + Anexo
                      </button>
                    )}
                  </div>
                )}
                <label style={{ display: 'flex', alignItems: 'flex-start', gap: '6px', marginTop: '6px', cursor: 'pointer', color: C.text, fontSize: '0.71rem' }}>
                  <input type="checkbox" checked={controlConfirmado} disabled={!esControlValido} onChange={(e) => setControlConfirmado(e.target.checked)} style={{ marginTop: '2px' }} />
                  <span>Confirmo que la hoja física con N° de Control <b>{numeroControlInicial || '00-XXXXXX'}</b> está alineada en la impresora.</span>
                </label>
              </div>
            )}
            {esClinica && (
              <label style={{ display: 'flex', alignItems: 'center', gap: '7px', background: C.panel2, border: '1px solid ' + (emisionResumida ? C.azul : C.border), borderRadius: '8px', padding: '7px 9px', marginTop: '7px', fontSize: '0.73rem', cursor: 'pointer', color: C.text }}>
                <input type="checkbox" checked={emisionResumida} onChange={(e) => setEmisionResumida(e.target.checked)} />
                <span>
                  <b>Emitir Factura Resumida + Anexo No Fiscal</b> (Opción A · SNAT 0071)
                  {emisionResumida && carrito.length > 0 && (
                    <span style={{ display: 'block', fontSize: '0.67rem', color: C.azul }}>
                      Resumen fiscal: {agruparLineasResumenClinico(carrito, categoriaDe, tasaEfectiva).length} línea(s) vs {carrito.length} ítems en Anexo
                    </span>
                  )}
                </span>
              </label>
            )}
            <button onClick={finalizarVenta} disabled={enviando || carrito.length === 0} style={{ width: '100%', marginTop: '8px', background: C.rojo, color: '#fff', border: 'none', borderRadius: '8px', padding: '10px', cursor: 'pointer', fontWeight: 'bold', fontSize: '0.88rem', opacity: (enviando || carrito.length === 0) ? 0.5 : 1 }}>{enviando ? 'PROCESANDO…' : '💳 Finalizar Venta (F10)'}</button>
          </div>
        </div>
      </div>

      {/* MODAL ALTA CLIENTE (único modal para agregar datos) */}
      {modalCliente && (
        <div style={{ position: 'fixed', inset: 0, background: 'rgba(0,0,0,0.6)', display: 'flex', alignItems: 'center', justifyContent: 'center', zIndex: 200 }}>
          <div style={{ background: C.panel, border: '1px solid ' + C.border, borderRadius: '12px', padding: '20px', width: '400px', maxWidth: '95vw' }}>
            <h3 style={{ margin: '0 0 12px 0', color: C.azul }}>➕ Nuevo Cliente Fiscal</h3>
            <label style={{ fontSize: '0.72rem', color: C.mute }}>Nombre / Razón Social *</label>
            <input
              value={clienteNuevo.nombre}
              onChange={(e) => setClienteNuevo({ ...clienteNuevo, nombre: e.target.value.toUpperCase() })}
              onBlur={(e) => setClienteNuevo({ ...clienteNuevo, nombre: normalizarMayusculas(e.target.value) })}
              style={{ ...inputEstilo, width: '100%', marginBottom: '10px' }}
              placeholder="CLÍNICA / ASEGURADORA / NOMBRE"
            />
            <div style={{ marginBottom: '10px' }}>
              <InputIdentificacionFiscal
                label="RIF / Cédula (CI) *"
                value={clienteNuevo.rif}
                tipoIdentificacion={clienteNuevo.tipoIdentificacion}
                permitirSoloCedula={true}
                permitirClienteEventual={true}
                tema="dark"
                onChange={(res) => setClienteNuevo((prev) => ({
                  ...prev,
                  rif: res.valido ? res.canonico : res.rawCanonicoParcial,
                  tipoIdentificacion: res.tipoIdentificacion
                }))}
              />
            </div>
            <label style={{ fontSize: '0.72rem', color: C.mute }}>Dirección Fiscal</label>
            <input
              value={clienteNuevo.direccion}
              onChange={(e) => setClienteNuevo({ ...clienteNuevo, direccion: e.target.value.toUpperCase() })}
              onBlur={(e) => setClienteNuevo({ ...clienteNuevo, direccion: normalizarMayusculas(e.target.value) })}
              style={{ ...inputEstilo, width: '100%', marginBottom: '10px' }}
              placeholder="DIRECCIÓN FISCAL"
            />
            <label style={{ fontSize: '0.72rem', color: C.mute }}>Teléfono</label>
            <input value={clienteNuevo.telefono} onChange={(e) => setClienteNuevo({ ...clienteNuevo, telefono: e.target.value })} style={{ ...inputEstilo, width: '100%', marginBottom: '10px' }} placeholder="0412-0000000" />
            <label style={{ fontSize: '0.72rem', color: C.mute }}>Correo Electrónico {modoEmision === 'DIGITAL' ? '(para Factura Digital)' : ''}</label>
            <input type="email" value={clienteNuevo.email} onChange={(e) => setClienteNuevo({ ...clienteNuevo, email: e.target.value })} style={{ ...inputEstilo, width: '100%', marginBottom: '14px' }} placeholder="cliente@correo.com" />
            <div style={{ display: 'flex', gap: '8px', justifyContent: 'flex-end' }}>
              <button onClick={() => setModalCliente(false)} style={{ background: C.panel2, color: C.mute, border: '1px solid ' + C.border, borderRadius: '6px', padding: '8px 14px', cursor: 'pointer' }}>Cancelar</button>
              <button onClick={altaCliente} disabled={guardandoCliente} style={{ background: C.verde, color: '#0b1220', border: 'none', borderRadius: '6px', padding: '8px 16px', cursor: 'pointer', fontWeight: 'bold' }}>{guardandoCliente ? 'Guardando…' : 'Guardar'}</button>
            </div>
          </div>
        </div>
      )}

      {/* MODAL ALTA PACIENTE */}
      {modalPaciente && (
        <div style={{ position: 'fixed', inset: 0, background: 'rgba(0,0,0,0.6)', display: 'flex', alignItems: 'center', justifyContent: 'center', zIndex: 200 }}>
          <div style={{ background: C.panel, border: '1px solid ' + C.border, borderRadius: '12px', padding: '20px', width: '410px', maxWidth: '95vw' }}>
            <h3 style={{ margin: '0 0 12px 0', color: C.verde }}>➕ Nuevo Paciente</h3>
            <label style={{ fontSize: '0.72rem', color: C.mute }}>Nombre completo *</label>
            <input
              value={pacienteNuevo.nombre}
              onChange={(e) => setPacienteNuevo({ ...pacienteNuevo, nombre: e.target.value.toUpperCase() })}
              onBlur={(e) => setPacienteNuevo({ ...pacienteNuevo, nombre: normalizarMayusculas(e.target.value) })}
              style={{ ...inputEstilo, width: '100%', marginBottom: '10px' }}
              placeholder="APELLIDOS Y NOMBRES DEL PACIENTE"
            />
            <div style={{ marginBottom: '10px' }}>
              <InputIdentificacionFiscal
                label="Cédula / RIF (V-/E-/P-) *"
                value={pacienteNuevo.rif}
                tipoIdentificacion={pacienteNuevo.tipoIdentificacion}
                permitirSoloCedula={true}
                tema="dark"
                onChange={(res) => setPacienteNuevo((prev) => ({
                  ...prev,
                  rif: res.valido ? res.canonico : res.rawCanonicoParcial,
                  tipoIdentificacion: res.tipoIdentificacion
                }))}
              />
            </div>
            {esClinica && (
              <>
                <div style={{ background: '#0f2922', border: '1px solid ' + C.verde, borderRadius: '6px', padding: '7px 9px', fontSize: '0.72rem', color: C.verde, marginBottom: '10px' }}>
                  🏥 Si deja la historia en blanco, el ERP asignará automáticamente el correlativo (ej. <b>HC-000001</b>) amarrado a esta cédula.
                </div>
                <label style={{ fontSize: '0.72rem', color: C.mute }}>O vincular a Historia Clínica existente (opcional)</label>
                <select
                  value={pacienteNuevo.historiaClinicaId}
                  onChange={(e) => setPacienteNuevo({ ...pacienteNuevo, historiaClinicaId: e.target.value })}
                  style={{ ...inputEstilo, width: '100%', marginBottom: '10px' }}
                >
                  <option value="">— Asignar nueva Historia automática —</option>
                  {historiasDisponibles.map((h) => (
                    <option key={h.id} value={h.id}>{h.numeroHistoria} · {h.nombrePaciente} ({h.cedulaPrincipal || 'S/C'})</option>
                  ))}
                </select>
              </>
            )}
            <label style={{ fontSize: '0.72rem', color: C.mute }}>N° Historia Manual (solo si no es automático)</label>
            <input value={pacienteNuevo.numeroHistoriaClinica} onChange={(e) => setPacienteNuevo({ ...pacienteNuevo, numeroHistoriaClinica: e.target.value.toUpperCase() })} style={{ ...inputEstilo, width: '100%', marginBottom: '14px' }} placeholder="Automático HC-000001" />
            <div style={{ display: 'flex', gap: '8px', justifyContent: 'flex-end' }}>
              <button onClick={() => setModalPaciente(false)} style={{ background: C.panel2, color: C.mute, border: '1px solid ' + C.border, borderRadius: '6px', padding: '8px 14px', cursor: 'pointer' }}>Cancelar</button>
              <button onClick={altaPaciente} disabled={guardandoPaciente} style={{ background: C.verde, color: '#0b1220', border: 'none', borderRadius: '6px', padding: '8px 16px', cursor: 'pointer', fontWeight: 'bold' }}>{guardandoPaciente ? 'Guardando…' : 'Guardar'}</button>
            </div>
          </div>
        </div>
      )}

      {/* MODAL CORREGIR CÉDULA / FUSIONAR HISTORIA CLÍNICA (CLAVE DE SUPERVISOR) */}
      {modalCorregirHc && (
        <div style={{ position: 'fixed', inset: 0, background: 'rgba(0,0,0,0.65)', display: 'flex', alignItems: 'center', justifyContent: 'center', zIndex: 220 }}>
          <div style={{ background: C.panel, border: '1px solid ' + C.ambar, borderRadius: '12px', padding: '20px', width: '440px', maxHeight: '90vh', overflowY: 'auto' }}>
            <h3 style={{ margin: '0 0 10px 0', color: C.ambar }}>🔗 Corregir Cédula / Fusionar Historia</h3>
            <label style={{ fontSize: '0.72rem', color: C.mute }}>Paciente / Cliente a corregir *</label>
            <select
              value={formHcFusion.clienteOrigenId}
              onChange={(e) => {
                const cid = e.target.value;
                const p = pacientes.find((x) => Number(x.id) === Number(cid)) || clientes.find((x) => Number(x.id) === Number(cid));
                setFormHcFusion((prev) => ({
                  ...prev,
                  clienteOrigenId: cid,
                  nuevaCedula: p?.rif || '',
                  tipoIdentificacion: p?.tipoIdentificacion || 'RIF',
                  nuevoNombre: p?.nombre || '',
                  historiaClinicaDestinoId: p?.historiaClinicaId ? String(p.historiaClinicaId) : ''
                }));
              }}
              style={{ ...inputEstilo, width: '100%', marginBottom: '10px' }}
            >
              <option value="">— Seleccione paciente/cliente —</option>
              {pacientes.filter((p) => !esJuridico(p.rif)).map((p) => (
                <option key={p.id} value={p.id}>{p.nombre} ({p.rif ? formatearDocumentoVisual(p.rif, p.tipoIdentificacion) : 'S/C'}) · {p.numeroHistoriaClinica || 'S/HC'}</option>
              ))}
            </select>

            <div style={{ marginBottom: '10px' }}>
              <InputIdentificacionFiscal
                label="Nueva Cédula / RIF corregida"
                value={formHcFusion.nuevaCedula}
                tipoIdentificacion={formHcFusion.tipoIdentificacion}
                permitirSoloCedula={true}
                tema="dark"
                onChange={(res) => setFormHcFusion((prev) => ({
                  ...prev,
                  nuevaCedula: res.valido ? res.canonico : res.rawCanonicoParcial,
                  tipoIdentificacion: res.tipoIdentificacion
                }))}
              />
            </div>

            <label style={{ fontSize: '0.72rem', color: C.mute }}>Nombre completo</label>
            <input
              value={formHcFusion.nuevoNombre}
              onChange={(e) => setFormHcFusion((prev) => ({ ...prev, nuevoNombre: e.target.value.toUpperCase() }))}
              onBlur={(e) => setFormHcFusion((prev) => ({ ...prev, nuevoNombre: normalizarMayusculas(e.target.value) }))}
              style={{ ...inputEstilo, width: '100%', marginBottom: '10px' }}
            />

            <div style={{ background: C.panel2, border: '1px solid ' + C.border, borderRadius: '8px', padding: '10px', marginBottom: '10px' }}>
              <label style={{ fontSize: '0.72rem', color: C.verde, fontWeight: 'bold', display: 'block', marginBottom: '4px' }}>
                Vincular / Fusionar con Historia Clínica existente (opcional)
              </label>
              <input
                value={busqHistoria}
                onChange={(e) => { setBusqHistoria(e.target.value); cargarHistoriasClinicas(e.target.value); }}
                placeholder="Buscar por HC-, cédula o nombre..."
                style={{ ...inputEstilo, width: '100%', marginBottom: '6px', fontSize: '0.78rem' }}
              />
              <select
                value={formHcFusion.historiaClinicaDestinoId}
                onChange={(e) => setFormHcFusion((prev) => ({ ...prev, historiaClinicaDestinoId: e.target.value }))}
                style={{ ...inputEstilo, width: '100%', fontSize: '0.78rem' }}
              >
                <option value="">— Mantener su historia actual (solo corregir cédula) —</option>
                {historiasDisponibles.map((h) => (
                  <option key={h.id} value={h.id}>{h.numeroHistoria} · {h.nombrePaciente} ({h.cedulaPrincipal || 'S/C'})</option>
                ))}
              </select>
              <div style={{ fontSize: '0.68rem', color: C.mute, marginTop: '4px' }}>
                Al fusionar con otra historia se unifican facturas, anticipos y CxC conservando bitácora antes/después.
              </div>
            </div>

            <label style={{ fontSize: '0.72rem', color: C.mute }}>Motivo (auditoría)</label>
            <input
              value={formHcFusion.motivo}
              onChange={(e) => setFormHcFusion((prev) => ({ ...prev, motivo: e.target.value }))}
              placeholder="Ej: Error de tipeo en dígito de cédula"
              style={{ ...inputEstilo, width: '100%', marginBottom: '10px' }}
            />

            <div style={{ background: '#2d2006', border: '1px solid ' + C.ambar, borderRadius: '8px', padding: '10px', marginBottom: '14px' }}>
              <div style={{ fontSize: '0.74rem', fontWeight: 'bold', color: C.ambar, marginBottom: '6px' }}>
                🔐 Autorización de Supervisor (AdminEmpresa / AdministradorSistema)
              </div>
              <div style={{ display: 'grid', gridTemplateColumns: '1fr 1fr', gap: '8px' }}>
                <input
                  value={formHcFusion.usernameSupervisor}
                  onChange={(e) => setFormHcFusion((prev) => ({ ...prev, usernameSupervisor: e.target.value }))}
                  placeholder="Usuario supervisor (opc.)"
                  style={{ ...inputEstilo, width: '100%', fontSize: '0.78rem' }}
                />
                <input
                  type="password"
                  value={formHcFusion.claveSupervisor}
                  onChange={(e) => setFormHcFusion((prev) => ({ ...prev, claveSupervisor: e.target.value }))}
                  placeholder={esSupervisor ? 'Clave (opcional Admin)' : 'Clave supervisor *'}
                  style={{ ...inputEstilo, width: '100%', fontSize: '0.78rem' }}
                />
              </div>
            </div>

            <div style={{ display: 'flex', gap: '8px', justifyContent: 'flex-end' }}>
              <button onClick={() => setModalCorregirHc(false)} style={{ background: C.panel2, color: C.mute, border: '1px solid ' + C.border, borderRadius: '6px', padding: '8px 14px', cursor: 'pointer' }}>Cancelar</button>
              <button onClick={ejecutarCorregirOFusionarHc} disabled={guardandoHc} style={{ ...bEstilo(C.ambar), padding: '8px 16px' }}>
                {guardandoHc ? 'Aplicando…' : '💾 Confirmar Cambio'}
              </button>
            </div>
          </div>
        </div>
      )}

      {/* MODAL AUDITORÍA HISTORIA CLÍNICA */}
      {mostrarAuditoriaHc && (
        <div style={{ position: 'fixed', inset: 0, background: 'rgba(0,0,0,0.65)', display: 'flex', alignItems: 'center', justifyContent: 'center', zIndex: 220 }}>
          <div style={{ background: C.panel, border: '1px solid ' + C.border, borderRadius: '12px', padding: '20px', width: '760px', maxWidth: '95vw', maxHeight: '85vh', overflowY: 'auto' }}>
            <h3 style={{ margin: '0 0 10px 0', color: C.azul }}>📜 Histórico y Auditoría de Historias Clínicas</h3>
            <table style={{ width: '100%', borderCollapse: 'collapse', fontSize: '0.75rem' }}>
              <thead>
                <tr style={{ color: C.mute, textAlign: 'left', borderBottom: '1px solid ' + C.border }}>
                  <th style={{ padding: '6px' }}>Fecha</th>
                  <th style={{ padding: '6px' }}>Evento</th>
                  <th style={{ padding: '6px' }}>Historia (Antes → Después)</th>
                  <th style={{ padding: '6px' }}>Cédula (Antes → Después)</th>
                  <th style={{ padding: '6px' }}>Supervisor</th>
                  <th style={{ padding: '6px' }}>Detalle</th>
                </tr>
              </thead>
              <tbody>
                {auditoriasHc.map((a) => (
                  <tr key={a.id} style={{ borderTop: '1px solid ' + C.border }}>
                    <td style={{ padding: '6px' }}>{new Date(a.fecha).toLocaleString('es-VE')}</td>
                    <td style={{ padding: '6px', fontWeight: 'bold', color: C.verde }}>{a.tipoEvento}</td>
                    <td style={{ padding: '6px' }}>{a.historiaAnterior || '—'} → <b>{a.historiaNueva || '—'}</b></td>
                    <td style={{ padding: '6px' }}>{a.cedulaAnterior || '—'} → <b>{a.cedulaNueva || '—'}</b></td>
                    <td style={{ padding: '6px', color: C.ambar }}>{a.supervisorAutorizador || a.usuarioSolicitante}</td>
                    <td style={{ padding: '6px', color: C.mute }}>{a.motivo}{a.registrosReasignados ? ` (${a.registrosReasignados})` : ''}</td>
                  </tr>
                ))}
                {auditoriasHc.length === 0 && (
                  <tr><td colSpan="6" style={{ textAlign: 'center', padding: '16px', color: C.dim }}>Sin eventos de auditoría aún.</td></tr>
                )}
              </tbody>
            </table>
            <button onClick={() => setMostrarAuditoriaHc(false)} style={{ width: '100%', marginTop: '12px', background: C.panel2, color: C.mute, border: '1px solid ' + C.border, borderRadius: '6px', padding: '8px', cursor: 'pointer' }}>Cerrar</button>
          </div>
        </div>
      )}

      {/* MODAL ALTA MÉDICO (honorarios por cuenta de terceros) */}
      {modalMedico && (
        <div style={{ position: 'fixed', inset: 0, background: 'rgba(0,0,0,0.6)', display: 'flex', alignItems: 'center', justifyContent: 'center', zIndex: 200 }}>
          <div style={{ background: C.panel, border: '1px solid ' + C.border, borderRadius: '12px', padding: '20px', width: '400px', maxHeight: '90vh', overflowY: 'auto' }}>
            <h3 style={{ margin: '0 0 12px 0', color: C.morado }}>➕ Nuevo Médico</h3>
            <label style={{ fontSize: '0.72rem', color: C.mute }}>Nombre completo *</label>
            <input
              value={medicoNuevo.nombreCompleto}
              onChange={(e) => setMedicoNuevo({ ...medicoNuevo, nombreCompleto: e.target.value.toUpperCase() })}
              onBlur={(e) => setMedicoNuevo({ ...medicoNuevo, nombreCompleto: normalizarMayusculas(e.target.value) })}
              style={{ ...inputEstilo, width: '100%', marginBottom: '10px' }}
              placeholder="DRA. / DR. APELLIDO, NOMBRE"
            />
            <div style={{ marginBottom: '10px' }}>
              <InputIdentificacionFiscal
                label="RIF (Módulo 11 obligatorio) *"
                value={medicoNuevo.rif}
                tipoIdentificacion="RIF"
                permitirSoloCedula={false}
                tema="dark"
                onChange={(res) => setMedicoNuevo((prev) => ({
                  ...prev,
                  rif: res.valido ? res.canonico : res.rawCanonicoParcial
                }))}
              />
            </div>
            <label style={{ fontSize: '0.72rem', color: C.mute }}>Especialidad</label>
            <input
              value={medicoNuevo.especialidad}
              onChange={(e) => setMedicoNuevo({ ...medicoNuevo, especialidad: e.target.value.toUpperCase() })}
              onBlur={(e) => setMedicoNuevo({ ...medicoNuevo, especialidad: normalizarMayusculas(e.target.value) })}
              style={{ ...inputEstilo, width: '100%', marginBottom: '10px' }}
              placeholder="CARDIOLOGÍA, PEDIATRÍA…"
            />
            <label style={{ fontSize: '0.72rem', color: C.mute }}>Registro MPPS</label>
            <input value={medicoNuevo.registroMpps} onChange={(e) => setMedicoNuevo({ ...medicoNuevo, registroMpps: e.target.value })} style={{ ...inputEstilo, width: '100%', marginBottom: '10px' }} placeholder="N° Ministerio de Salud" />
            <label style={{ fontSize: '0.72rem', color: C.mute }}>% Comisión Clínica</label>
            <input type="number" step="0.01" min="0" value={medicoNuevo.porcentajeComisionClinica} onChange={(e) => setMedicoNuevo({ ...medicoNuevo, porcentajeComisionClinica: e.target.value })} style={{ ...inputEstilo, width: '100%', marginBottom: '10px' }} placeholder="0" />
            <label style={{ fontSize: '0.72rem', color: C.mute }}>Cuenta Pasivo (2.1.x.xx)</label>
            <input value={medicoNuevo.cuentaContablePasivo} onChange={(e) => setMedicoNuevo({ ...medicoNuevo, cuentaContablePasivo: e.target.value })} style={{ ...inputEstilo, width: '100%', marginBottom: '14px' }} placeholder="2.1.1.1.08" />
            <div style={{ display: 'flex', gap: '8px', justifyContent: 'flex-end' }}>
              <button onClick={() => setModalMedico(false)} style={{ background: C.panel2, color: C.mute, border: '1px solid ' + C.border, borderRadius: '6px', padding: '8px 14px', cursor: 'pointer' }}>Cancelar</button>
              <button onClick={altaMedico} disabled={guardandoMedico} style={{ background: C.morado, color: '#0b1220', border: 'none', borderRadius: '6px', padding: '8px 16px', cursor: 'pointer', fontWeight: 'bold' }}>{guardandoMedico ? 'Guardando…' : 'Guardar'}</button>
            </div>
          </div>
        </div>
      )}

      {/* MODAL CUENTAS EN ESPERA */}
      {mostrarEspera && (
        <div style={{ position: 'fixed', inset: 0, background: 'rgba(0,0,0,0.6)', display: 'flex', alignItems: 'center', justifyContent: 'center', zIndex: 200 }}>
          <div style={{ background: C.panel, border: '1px solid ' + C.border, borderRadius: '12px', padding: '20px', width: '560px', maxWidth: '95vw', maxHeight: '80vh', overflowY: 'auto' }}>
            <h3 style={{ margin: '0 0 12px 0', color: C.azul }}>📋 Cuentas en Espera</h3>
            {pedidosEspera.filter((p) => p.estado === 'Pendiente').map((p) => (
              <div key={p.id} style={{ display: 'flex', alignItems: 'stretch', gap: '6px', marginBottom: '8px' }}>
                <button
                  onClick={() => cargarPedido(p)}
                  disabled={cargandoPedidoId === p.id}
                  style={{ flex: 1, textAlign: 'left', background: C.panel2, color: C.text, border: '1px solid ' + (Number(pedidoActivoId) === Number(p.id) ? C.azul : C.border), borderRadius: '8px', padding: '10px', cursor: 'pointer', fontSize: '0.8rem' }}
                >
                  <div>
                    <b>#{p.id}</b> · {p.clienteNombre || p.cliente?.nombre || 'Cliente'} ({formatearDocumentoVisual(p.clienteRif || p.cliente?.rif) || 'S/RIF'}) · <b>{p.cantidadLineas ?? 0} líneas</b> · <b style={{ color: C.verde }}>${fmt2(p.montoTotalUSD)}</b> · <span style={{ color: C.azul }}>{p.tipoFolio || 'CONSULTA'}</span>
                  </div>
                  {(p.paciente || p.habitacionCama) && (
                    <div style={{ fontSize: '0.7rem', color: C.mute, marginTop: '2px' }}>
                      {p.paciente ? `Paciente: ${p.paciente}` : ''}{p.paciente && p.habitacionCama ? ' · ' : ''}{p.habitacionCama || ''}
                    </div>
                  )}
                </button>
                <button
                  type="button"
                  onClick={() => descartarPedidoEspera(p.id)}
                  title={`Descartar cuenta en espera #${p.id}`}
                  style={{ background: C.panel2, color: C.rojo, border: '1px solid ' + C.border, borderRadius: '8px', padding: '0 12px', cursor: 'pointer', fontSize: '0.9rem' }}
                >
                  🗑️
                </button>
              </div>
            ))}
            {pedidosEspera.filter((p) => p.estado === 'Pendiente').length === 0 && <div style={{ color: C.dim, textAlign: 'center', padding: '20px' }}>No hay cuentas pendientes.</div>}
            <button onClick={() => setMostrarEspera(false)} style={{ width: '100%', marginTop: '8px', background: C.panel2, color: C.mute, border: '1px solid ' + C.border, borderRadius: '6px', padding: '8px', cursor: 'pointer' }}>Cerrar</button>
          </div>
        </div>
      )}

      {/* MODAL POST-EMISIÓN: FACTURA FISCAL + ANEXO NO FISCAL */}
      {modalPostEmision && (
        <div style={{ position: 'fixed', inset: 0, background: 'rgba(0,0,0,0.68)', display: 'flex', alignItems: 'center', justifyContent: 'center', zIndex: 230 }}>
          <div style={{ background: C.panel, border: '1px solid ' + C.verde, borderRadius: '12px', padding: '20px', width: '520px', maxWidth: '95vw' }}>
            <h3 style={{ margin: '0 0 8px 0', color: C.verde }}>
              ✅ {modalPostEmision.facturasEmitidas.length === 1 ? 'Factura emitida correctamente' : `${modalPostEmision.facturasEmitidas.length} facturas emitidas`}
            </h3>
            <p style={{ margin: '0 0 12px 0', fontSize: '0.8rem', color: C.mute }}>
              {modalPostEmision.cab?.formatoEmision === 'DIGITAL'
                ? 'Resultado de Facturación Digital (Imprenta Digital TFHKA):'
                : 'La Factura Fiscal Resumida (Forma Libre) se envió a impresión. Ahora puede imprimir el Anexo No Fiscal Detallado en papel blanco o PDF para el paciente/aseguradora:'}
            </p>
            <div style={{ display: 'flex', flexDirection: 'column', gap: '8px', marginBottom: '14px' }}>
              {modalPostEmision.facturasEmitidas.map((item, idx) => {
                const ventaId = item.venta?.id ?? item.venta?.ventaId;
                const cargandoAnexo = imprimiendoDoc === `${ventaId}:anexo`;
                const cargandoFactura = imprimiendoDoc === `${ventaId}:factura`;
                const esDigitalItem = String(item.venta?.formatoEmision || modalPostEmision.cab?.formatoEmision || '').toUpperCase() === 'DIGITAL';
                const estDig = String(item.venta?.estadoTimbradoDigital || (esDigitalItem ? 'PENDIENTE' : 'NO_APLICA')).toUpperCase();
                const badgeDig = badgeEstadoDigital(estDig);
                const timbradaDig = !esDigitalItem || estDig === 'TIMBRADO';
                return (
                  <div key={ventaId ?? idx} style={{ background: C.panel2, border: '1px solid ' + C.border, borderRadius: '8px', padding: '10px', display: 'flex', flexDirection: 'column', gap: '8px' }}>
                    <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', gap: '8px', flexWrap: 'wrap' }}>
                      <div style={{ fontSize: '0.8rem' }}>
                        <b>Factura N° {item.venta?.numeroFactura || '—'}</b>
                        {esDigitalItem && (
                          <span style={{ marginLeft: '6px', background: badgeDig.bg, color: badgeDig.color, padding: '2px 6px', borderRadius: '4px', fontSize: '0.67rem', fontWeight: 'bold' }}>
                            {badgeDig.texto}
                          </span>
                        )}
                        <div style={{ fontSize: '0.72rem', color: C.mute }}>
                          Control: {item.venta?.numeroControl || item.controlAsignado || 'POR ASIGNAR'} · Total: <b>${fmt2(item.lote?.totalBase)}</b>
                        </div>
                      </div>
                      <div style={{ display: 'flex', gap: '6px', flexWrap: 'wrap' }}>
                        {modalPostEmision.cab?.emisionResumida && (
                          <button
                            type="button"
                            disabled={Boolean(imprimiendoDoc)}
                            onClick={() => imprimirDocumentoClinicoSeguro(ventaId, 'anexo')}
                            style={{ ...bEstilo(C.azul), padding: '7px 11px', fontSize: '0.76rem', opacity: imprimiendoDoc ? 0.65 : 1 }}
                          >
                            {cargandoAnexo ? '⏳ Cargando Anexo…' : '📄 Imprimir Anexo No Fiscal'}
                          </button>
                        )}
                        {timbradaDig ? (
                          <button
                            type="button"
                            disabled={Boolean(imprimiendoDoc)}
                            onClick={() => imprimirDocumentoClinicoSeguro(ventaId, 'factura')}
                            style={{ background: C.panel, color: C.text, border: '1px solid ' + C.border, borderRadius: '6px', padding: '7px 10px', cursor: 'pointer', fontSize: '0.75rem', opacity: imprimiendoDoc ? 0.65 : 1 }}
                          >
                            {cargandoFactura ? '⏳ Cargando…' : (esDigitalItem ? '📄 Descargar PDF Oficial TFHKA' : '🖨️ Reimprimir Factura Fiscal')}
                          </button>
                        ) : (
                          <button
                            type="button"
                            disabled={Boolean(imprimiendoDoc)}
                            onClick={() => reintentarTimbradoSeguro(ventaId, true)}
                            style={{ ...bEstilo(C.ambar), padding: '7px 11px', fontSize: '0.76rem' }}
                          >
                            {imprimiendoDoc === `${ventaId}:reintento` ? '⏳ Verificando…' : '🔄 Reintentar Timbrado / Verificar Estado'}
                          </button>
                        )}
                      </div>
                    </div>
                    {esDigitalItem && !timbradaDig && item.venta?.mensajeTimbradoDigital && (
                      <div style={{ fontSize: '0.73rem', color: estDig === 'RECHAZADO' ? '#fca5a5' : '#fde68a', background: 'rgba(0,0,0,0.28)', padding: '6px 8px', borderRadius: '6px' }}>
                        {item.venta.mensajeTimbradoDigital}
                      </div>
                    )}
                  </div>
                );
              })}
            </div>
            <button
              type="button"
              onClick={() => setModalPostEmision(null)}
              style={{ width: '100%', background: C.panel2, color: C.text, border: '1px solid ' + C.border, borderRadius: '6px', padding: '9px', cursor: 'pointer', fontWeight: 'bold' }}
            >
              Cerrar / Nueva Factura
            </button>
          </div>
        </div>
      )}

      {/* MODAL HISTORIAL DE FACTURAS POS Y REIMPRESIÓN */}
      {mostrarHistorial && (
        <div style={{ position: 'fixed', inset: 0, background: 'rgba(0,0,0,0.68)', display: 'flex', alignItems: 'center', justifyContent: 'center', zIndex: 225 }}>
          <div style={{ background: C.panel, border: '1px solid ' + C.border, borderRadius: '12px', padding: '20px', width: '860px', maxWidth: '96vw', maxHeight: '86vh', display: 'flex', flexDirection: 'column', gap: '10px' }}>
            <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', gap: '10px', flexWrap: 'wrap' }}>
              <h3 style={{ margin: 0, color: C.azul }}>📜 Historial de Facturación Clínica (POS)</h3>
              <input
                value={busqHistorial}
                onChange={(e) => setBusqHistorial(e.target.value)}
                placeholder="Buscar por N° Factura, Control, Cliente o Paciente…"
                style={{ ...inputEstilo, width: '310px', fontSize: '0.78rem' }}
              />
            </div>
            <div style={{ overflowY: 'auto', flex: 1 }}>
              {cargandoHistorial ? (
                <div style={{ textAlign: 'center', padding: '24px', color: C.mute }}>⏳ Cargando facturas emitidas…</div>
              ) : (
                <table style={{ width: '100%', borderCollapse: 'collapse', fontSize: '0.76rem' }}>
                  <thead>
                    <tr style={{ color: C.mute, textAlign: 'left', borderBottom: '1px solid ' + C.border }}>
                      <th style={{ padding: '7px' }}>Fecha</th>
                      <th style={{ padding: '7px' }}>Tipo / Estado</th>
                      <th style={{ padding: '7px' }}>N° Documento</th>
                      <th style={{ padding: '7px' }}>Control</th>
                      <th style={{ padding: '7px' }}>Cliente / Paciente</th>
                      <th style={{ padding: '7px', textAlign: 'right' }}>Total USD</th>
                      <th style={{ padding: '7px', textAlign: 'right' }}>Total Bs.</th>
                      <th style={{ padding: '7px', textAlign: 'center' }}>Acciones</th>
                    </tr>
                  </thead>
                  <tbody>
                    {ventasHistorial
                      .filter((v) => {
                        const q = busqHistorial.trim().toLowerCase();
                        if (!q) return true;
                        const txt = `${v.tipoDocumento || ''} ${v.estadoFiscal || ''} ${v.numeroFactura || ''} ${v.facturaOrigenNumero || ''} ${v.numeroControl || ''} ${v.cliente?.nombre || ''} ${v.cliente?.rif || ''} ${v.paciente || ''} ${v.cedulaHistoria || ''}`.toLowerCase();
                        return txt.includes(q);
                      })
                      .slice(0, 80)
                      .map((v) => {
                        const vid = v.id ?? v.ventaId;
                        const tipoDoc = String(v.tipoDocumento || 'FAC').toUpperCase();
                        const estadoFiscal = String(v.estadoFiscal || (v.isAnulada ? 'ANULADA_FISICA' : 'EMITIDA')).toUpperCase();
                        const esFac = tipoDoc === 'FAC';
                        const esNc = tipoDoc === 'NC';
                        const esNd = tipoDoc === 'ND';
                        const esAnulFisica = v.isAnulada || estadoFiscal === 'ANULADA_FISICA';
                        const esAnulNc = esFac && estadoFiscal === 'ANULADA_NC';
                        const esEmitidaFac = esFac && !esAnulFisica && !esAnulNc;
                        const esDigitalDoc = String(v.formatoEmision || '').toUpperCase() === 'DIGITAL';
                        const estDig = String(v.estadoTimbradoDigital || (esDigitalDoc ? 'PENDIENTE' : 'NO_APLICA')).toUpperCase();
                        const badgeDig = badgeEstadoDigital(estDig);
                        const timbradaDig = !esDigitalDoc || estDig === 'TIMBRADO';
                        const badgeDocBg = esNc ? '#7f1d1d' : (esNd ? '#1e3a8a' : '#0f766e');
                        const badgeEstBg = esAnulFisica ? '#991b1b' : (esAnulNc ? '#92400e' : '#065f46');
                        return (
                          <tr key={vid} style={{ borderTop: '1px solid ' + C.border, opacity: esAnulFisica ? 0.65 : 1 }}>
                            <td style={{ padding: '7px' }}>{new Date(v.fechaVenta).toLocaleDateString('es-VE')}</td>
                            <td style={{ padding: '7px', whiteSpace: 'nowrap' }}>
                              <span style={{ background: badgeDocBg, color: '#fff', padding: '2px 6px', borderRadius: '4px', fontSize: '0.67rem', fontWeight: 'bold', marginRight: '4px' }}>
                                {tipoDoc}
                              </span>
                              <span style={{ background: badgeEstBg, color: '#e2e8f0', padding: '2px 6px', borderRadius: '4px', fontSize: '0.65rem' }}>
                                {estadoFiscal}
                              </span>
                              {esDigitalDoc && (
                                <span style={{ marginLeft: '4px', background: badgeDig.bg, color: badgeDig.color, padding: '2px 6px', borderRadius: '4px', fontSize: '0.64rem', fontWeight: 'bold' }} title={v.mensajeTimbradoDigital || ''}>
                                  {badgeDig.texto}
                                </span>
                              )}
                            </td>
                            <td style={{ padding: '7px', fontWeight: 'bold' }}>
                              {v.numeroFactura || '—'}
                              {(esNc || esNd) && v.facturaOrigenNumero && (
                                <div style={{ fontSize: '0.67rem', color: C.ambar }}>Afecta Fact. #{v.facturaOrigenNumero}</div>
                              )}
                              {esDigitalDoc && !timbradaDig && v.mensajeTimbradoDigital && (
                                <div style={{ fontSize: '0.65rem', color: estDig === 'RECHAZADO' ? C.rojo : C.ambar, maxWidth: '210px', whiteSpace: 'normal' }}>{v.mensajeTimbradoDigital}</div>
                              )}
                            </td>
                            <td style={{ padding: '7px', fontFamily: 'monospace' }}>{v.numeroControl || (esDigitalDoc ? 'PENDIENTE' : 'DIGITAL')}</td>
                            <td style={{ padding: '7px' }}>
                              <div>{v.cliente?.nombre || '—'}</div>
                              {v.paciente && <div style={{ fontSize: '0.69rem', color: C.mute }}>Pac: {v.paciente} {v.cedulaHistoria ? `(${v.cedulaHistoria})` : ''}</div>}
                              {v.estadoCorreoDigital && <div style={{ fontSize: '0.65rem', color: C.azul }}>✉️ {v.estadoCorreoDigital}</div>}
                            </td>
                            <td style={{ padding: '7px', textAlign: 'right', fontWeight: 'bold', color: esNc ? C.rojo : C.verde }}>
                              {esNc ? '-' : ''}${fmt2(v.totalMonedaBase)}
                            </td>
                            <td style={{ padding: '7px', textAlign: 'right', color: esNc ? C.rojo : C.text }}>
                              {esNc ? '-' : ''}{fmtBs(v.totalMonedaExt)} Bs.
                            </td>
                            <td style={{ padding: '7px', textAlign: 'center', whiteSpace: 'nowrap' }}>
                              {timbradaDig ? (
                                <button
                                  type="button"
                                  disabled={Boolean(imprimiendoDoc)}
                                  onClick={() => imprimirDocumentoClinicoSeguro(vid, 'factura')}
                                  style={{ ...bEstilo(C.panel2), color: C.text, border: '1px solid ' + C.border, padding: '4px 7px', fontSize: '0.7rem', marginRight: '4px' }}
                                  title={esDigitalDoc ? 'Descargar PDF oficial TFHKA' : `Reimprimir ${esFac ? 'Factura Fiscal' : tipoDoc}`}
                                >
                                  {imprimiendoDoc === `${vid}:factura` ? '⏳' : (esDigitalDoc ? '📄 PDF' : (esFac ? '🖨️ Factura' : `🖨️ ${tipoDoc}`))}
                                </button>
                              ) : (
                                <button
                                  type="button"
                                  disabled={Boolean(imprimiendoDoc)}
                                  onClick={() => reintentarTimbradoSeguro(vid, false)}
                                  style={{ ...bEstilo(C.ambar), padding: '4px 7px', fontSize: '0.7rem', marginRight: '4px' }}
                                  title="Reintentar Timbrado / Verificar Estado TFHKA (mín. 30 s)"
                                >
                                  {imprimiendoDoc === `${vid}:reintento` ? '⏳' : '🔄 Reintentar'}
                                </button>
                              )}
                              {esDigitalDoc && timbradaDig && (
                                <>
                                  <button type="button" disabled={Boolean(imprimiendoDoc)} onClick={() => enviarCorreoSeguro(v)} style={{ ...bEstilo('#0284c7'), color: '#fff', padding: '4px 6px', fontSize: '0.7rem', marginRight: '3px' }} title="Enviar / Reenviar correo TFHKA">📧</button>
                                  <button type="button" disabled={Boolean(imprimiendoDoc)} onClick={() => rastrearCorreoSeguro(vid)} style={{ ...bEstilo('#475569'), color: '#fff', padding: '4px 6px', fontSize: '0.7rem', marginRight: '4px' }} title="Rastrear estado de correo">🔎</button>
                                </>
                              )}
                              <button
                                type="button"
                                disabled={Boolean(imprimiendoDoc)}
                                onClick={() => imprimirDocumentoClinicoSeguro(vid, 'anexo')}
                                style={{ ...bEstilo(C.azul), padding: '4px 7px', fontSize: '0.7rem', marginRight: '4px' }}
                                title="Imprimir Anexo No Fiscal Detallado"
                              >
                                {imprimiendoDoc === `${vid}:anexo` ? '⏳' : '📄 Anexo'}
                              </button>
                              {esEmitidaFac && (
                                <>
                                  <button
                                    type="button"
                                    onClick={() => setModalNotaAjuste({ modo: 'NC', venta: v })}
                                    style={{ ...bEstilo(C.ambar), padding: '4px 7px', fontSize: '0.7rem', marginRight: '4px' }}
                                    title="Emitir Nota de Crédito (Anulación total/parcial o Descuento)"
                                  >
                                    ➖ NC
                                  </button>
                                  <button
                                    type="button"
                                    onClick={() => setModalNotaAjuste({ modo: 'ND', venta: v })}
                                    style={{ ...bEstilo(C.morado), padding: '4px 7px', fontSize: '0.7rem', marginRight: '4px' }}
                                    title="Emitir Nota de Débito (Cargo adicional / Reverso NC)"
                                  >
                                    ➕ ND
                                  </button>
                                  <button
                                    type="button"
                                    onClick={() => setModalNotaAjuste({ modo: 'ANULAR_FISICA', venta: v })}
                                    style={{ ...bEstilo(C.rojo), padding: '4px 7px', fontSize: '0.7rem' }}
                                    title="Anulación Física sin NC (solo si el papel no salió de clínica + clave supervisor)"
                                  >
                                    🚫 Anular
                                  </button>
                                </>
                              )}
                              {esAnulNc && (
                                <button
                                  type="button"
                                  onClick={() => setModalNotaAjuste({ modo: 'ND', venta: v })}
                                  style={{ ...bEstilo(C.morado), padding: '4px 7px', fontSize: '0.7rem' }}
                                  title="Emitir Nota de Débito para revertir una NC errónea"
                                >
                                  ↩️ ND Reverso
                                </button>
                              )}
                            </td>
                          </tr>
                        );
                      })}
                    {ventasHistorial.length === 0 && (
                      <tr><td colSpan="8" style={{ textAlign: 'center', padding: '20px', color: C.dim }}>Sin facturas registradas aún.</td></tr>
                    )}
                  </tbody>
                </table>
              )}
            </div>
            <button onClick={() => setMostrarHistorial(false)} style={{ width: '100%', background: C.panel2, color: C.mute, border: '1px solid ' + C.border, borderRadius: '6px', padding: '8px', cursor: 'pointer' }}>Cerrar</button>
          </div>
        </div>
      )}

      {/* MODAL NOTA DE CRÉDITO / DÉBITO / ANULACIÓN FÍSICA */}
      {modalNotaAjuste && (
        <ModalNotasYAnulacion
          abierto={Boolean(modalNotaAjuste)}
          modo={modalNotaAjuste.modo}
          venta={modalNotaAjuste.venta}
          empresaId={empresaId}
          API_URL={API_URL}
          headers={headers}
          modoEmision={modoEmision}
          numeroControlInicial={numeroControlInicial}
          tasaActualBcv={tasa}
          esSupervisor={esSupervisor}
          productos={productos}
          medicos={medicos}
          onClose={() => setModalNotaAjuste(null)}
          onCompletado={async (res) => {
            if (res?.controlUsado && modoEmision === 'FORMA_LIBRE') {
              setUltimoControlEmitido(res.controlUsado);
              setNumeroControlInicial(incrementarControl(res.controlUsado, 1));
              setControlConfirmado(false);
            }
            setModalNotaAjuste(null);
            if (res?.tipo === 'REFACTURAR_NC') {
              const refact = construirRefacturacionDesdeNC({
                nuevaNota: res.nuevaNota,
                saldos: res.saldos,
                metodoPagoDevolucion: res.metodoPagoDevolucion,
                productos,
                clientes,
                tasaHoy: num(tasa)
              });
              setNotaCreditoReemplazo(refact.notaCredito);
              setUsarTasaHistoricaOrigen(false);
              setUsernameSupTasa('');
              setClaveSupTasa('');
              setClienteFiscal(refact.clienteObj);
              if (res.saldos?.paciente || refact.clienteObj) {
                setPaciente(res.saldos?.paciente || refact.clienteObj?.nombre || '');
                setCedulaHistoria(res.saldos?.cedulaHistoria || refact.clienteObj?.numeroHistoriaClinica || refact.clienteObj?.rif || '');
              }
              setCarrito(refact.lineasCarrito);
              setPagosLista(refact.pagosIniciales);
              setCondicion('contado');
              setFinanciadorTipo('PACIENTE');
              setCasheaSinInicial(false);
              setPedidoActivoId(null);
              setMostrarHistorial(false);
              return;
            }
            await abrirHistorialPOS();
          }}
        />
      )}

      {/* MODAL ARQUEO Y CONTROL DE CAJA (componente unificado) */}
      {mostrarControlCaja && (
        <ArqueoCaja
          abierto={mostrarControlCaja}
          onClose={() => setMostrarControlCaja(false)}
          onEstadoCajaChange={setCajaAbierta}
        />
      )}
    </div>
  );
}
