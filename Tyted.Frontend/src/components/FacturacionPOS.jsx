import { useState, useEffect, useContext, useRef, useMemo } from 'react';
import { ConfigContext, esRolSupervisor } from '../Context/ConfigContext';
import ArqueoCaja from './ArqueoCaja';
import ModalNotasYAnulacion from './Clinica/ModalNotasYAnulacion';
import ModalReportesCaja from './POS/ModalReportesCaja';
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
  num,
  round2,
  round4,
  esFechaAnteriorAVen,
  fmt2,
  fmtBs,
  METODOS_LISTA,
  infoMetodo,
  esMetodoUSD,
  crearFilaPago,
  obtenerMetodosPagoEmpresa,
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
  construirRefacturacionDesdeNC,
  calcularPvpLinea
} from '../Utils/posCore';
import { imprimirFacturaClinica, obtenerYImprimirDocumentoClinico } from '../Utils/impresionClinica';
import {
  imprimirTicketNoFiscal80mm,
  imprimirNotaEntregaCartaNoFiscal,
  descargarPdfNotaEntregaCartaNoFiscal,
  construirLineasNoFiscalHka80
} from '../Utils/ticketNoFiscalPrint';
import FiscalAgentClient, { cfgAgenteDesdeEmpresa } from '../Services/Fiscal/FiscalAgentClient';
import {
  obtenerEstacionLocal,
  guardarEstacionLocal,
  resolverFormatoPapelNoFiscal
} from '../Services/Fiscal/EstacionLocalStorage';
import ConfigurarCajaModal from './Fiscal/ConfigurarCajaModal';
import ModalConsultorPrecios from './POS/ModalConsultorPrecios';
import ModalAutorizacionPrecio from './POS/ModalAutorizacionPrecio';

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

const siguienteNumeroFiscal = (ult) => {
  const s = String(ult || '').trim();
  if (!/^\d+$/.test(s)) return '00000001';
  return String(Number(s) + 1).padStart(s.length, '0');
};

export default function FacturacionPOS() {
  const { tasa, API_URL, empresaActiva, rolEnEmpresaActiva, user } = useContext(ConfigContext);
  const empresaId = Number(empresaActiva?.id ?? 0);
  const habilitarCashea = Boolean(empresaActiva?.habilitarCashea);
  const esSupervisor = esRolSupervisor(rolEnEmpresaActiva || empresaActiva?.rolEnEmpresa || user?.rol, user?.rol);

  const headers = () => {
    const tokenActual = localStorage.getItem('token') || sessionStorage.getItem('token') || '';
    return {
      'Content-Type': 'application/json',
      ...(tokenActual ? { Authorization: `Bearer ${tokenActual}` } : {})
    };
  };

  // --- Catálogos ---
  const [clientes, setClientes] = useState([]);
  const [productos, setProductos] = useState([]);
  const [cuentasCaja, setCuentasCaja] = useState([]);
  const [cuentasBancarias, setCuentasBancarias] = useState([]);
  const [anticiposDisponibles, setAnticiposDisponibles] = useState([]);
  const [anticiposAplicados, setAnticiposAplicados] = useState([]);
  const [cargando, setCargando] = useState(true);

  // --- Cliente ---
  const [clienteFiscal, setClienteFiscal] = useState(null);
  const [modalCliente, setModalCliente] = useState(false);
  const [clienteNuevo, setClienteNuevo] = useState({
    nombre: '', rif: '', tipoIdentificacion: 'RIF', direccion: '', telefono: '', email: ''
  });
  const [guardandoCliente, setGuardandoCliente] = useState(false);

  // --- Carrito y Liquidación ---
  const [carrito, setCarrito] = useState([]);
  const [condicion, setCondicion] = useState('contado'); // 'contado' | 'mixto' | 'credito'
  const [financiadorTipo, setFinanciadorTipo] = useState('PACIENTE'); // 'PACIENTE' | 'CASHEA'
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

  // --- Buscador y Lista ---
  const [busquedaItems, setBusquedaItems] = useState('');
  const [indiceSel, setIndiceSel] = useState(-1);
  const [mostrarResultados, setMostrarResultados] = useState(false);
  const buscadorRef = useRef(null);
  const skipFocusOpenRef = useRef(false);

  // --- Niveles de Precio y Modales POS ---
  const [nivelPrecioFactura, setNivelPrecioFactura] = useState(1); // 1 | 2 | 3
  const [autorizacionFactura, setAutorizacionFactura] = useState(null); // { supervisorUsername, nivel } | null
  const [mostrarConsultorPrecio, setMostrarConsultorPrecio] = useState(false);
  const [modalAutorizacion, setModalAutorizacion] = useState(null); // { modo: 'FACTURA_NIVEL', targetNivelFactura } | { modo: 'LINEA_PRECIO', linea }

  // --- Pedidos / Cuentas en Espera ---
  const [pedidosEspera, setPedidosEspera] = useState([]);
  const [mostrarEspera, setMostrarEspera] = useState(false);
  const [pedidoActivoId, setPedidoActivoId] = useState(null);
  const [cargandoPedidoId, setCargandoPedidoId] = useState(null);
  const [enviando, setEnviando] = useState(false);

  // --- Historial y Notas Ajuste ---
  const [mostrarHistorial, setMostrarHistorial] = useState(false);
  const [ventasHistorial, setVentasHistorial] = useState([]);
  const [cargandoHistorial, setCargandoHistorial] = useState(false);
  const [busqHistorial, setBusqHistorial] = useState('');
  const [modalNotaAjuste, setModalNotaAjuste] = useState(null);
  const [modalPostDigital, setModalPostDigital] = useState(null);
  const [accionDigitalId, setAccionDigitalId] = useState(null);

  // --- Caja y Modo Emisión ---
  const [estadoCaja, setEstadoCaja] = useState('cargando'); // 'cargando' | 'abierta' | 'cerrada' | 'error'
  const cajaAbierta = estadoCaja === 'abierta';
  const setCajaAbierta = (abierta) => setEstadoCaja(abierta ? 'abierta' : 'cerrada');
  const [mostrarControlCaja, setMostrarControlCaja] = useState(false);
  const [mostrarReportesCaja, setMostrarReportesCaja] = useState(false);
  const [modoEmision, setModoEmision] = useState(empresaActiva?.formatoEmision || 'FORMA_LIBRE');
  const [numeroControlInicial, setNumeroControlInicial] = useState('');
  const [ultimoControlEmitido, setUltimoControlEmitido] = useState('');
  const [controlConfirmado, setControlConfirmado] = useState(false);

  // --- Máquina Fiscal (HKA80 / Tyted.FiscalAgent) ---
  const esMaquinaFiscal = String(modoEmision || '').toUpperCase() === 'MAQUINA_FISCAL';
  const esTicketNoFiscal = String(modoEmision || '').toUpperCase() === 'TICKET_NO_FISCAL';
  const permitirFacturarSinStock = String(empresaActiva?.tipoPerfil || '').toUpperCase() === 'ERP_COMERCIAL'
    && Boolean(empresaActiva?.permitirFacturarSinStock);
  const [modalPostNoFiscal, setModalPostNoFiscal] = useState(null);
  const [anulandoNoFiscalId, setAnulandoNoFiscalId] = useState(null);
  const [imprimiendoHkaNoFiscal, setImprimiendoHkaNoFiscal] = useState(false);
  const [estacionLocal, setEstacionLocal] = useState(() => obtenerEstacionLocal(empresaId));
  const formatoPapelNoFiscalEfectivo = resolverFormatoPapelNoFiscal(empresaActiva, estacionLocal);
  const cambiarPapelNoFiscalLocal = (nuevoFormato) => {
    if (!empresaId) return;
    setEstacionLocal(guardarEstacionLocal(empresaId, { formatoPapelNoFiscal: nuevoFormato }));
  };
  const agenteLocalActivo = esMaquinaFiscal && estacionLocal?.modoPc === 'CAJA_FISCAL';
  const empresaActivaEfectiva = useMemo(() => (
    agenteLocalActivo
      ? {
          ...empresaActiva,
          urlAgenteFiscal: estacionLocal?.urlAgente || empresaActiva?.urlAgenteFiscal,
          apiKeyAgenteFiscal: estacionLocal?.apiKey ?? empresaActiva?.apiKeyAgenteFiscal,
          puertoComFiscal: estacionLocal?.puertoCom || empresaActiva?.puertoComFiscal,
          serialMaquinaFiscal: estacionLocal?.serialMaquina || empresaActiva?.serialMaquinaFiscal
        }
      : empresaActiva
  ), [agenteLocalActivo, empresaActiva, estacionLocal]);

  const [estadoMaquina, setEstadoMaquina] = useState(null);
  const [errorMaquina, setErrorMaquina] = useState('');
  const [cargandoEstadoMaquina, setCargandoEstadoMaquina] = useState(false);
  const [pendientesFiscalQueue, setPendientesFiscalQueue] = useState([]);
  const [reintentandoPendienteId, setReintentandoPendienteId] = useState(null);
  const [mostrarConfigCaja, setMostrarConfigCaja] = useState(false);
  const [mostrarDiagnosticoFiscal, setMostrarDiagnosticoFiscal] = useState(false);
  const [accionDiagnostico, setAccionDiagnostico] = useState('');
  const [msgDiagnostico, setMsgDiagnostico] = useState('');

  useEffect(() => {
    setEstacionLocal(obtenerEstacionLocal(empresaId));
  }, [empresaId]);

  const claveColaFiscal = empresaId > 0 ? `tyted_pos_maquina_fiscal_pendientes_${empresaId}` : '';

  const guardarColaLocal = (lista) => {
    setPendientesFiscalQueue(lista);
    if (!claveColaFiscal) return;
    try {
      if (lista.length === 0) localStorage.removeItem(claveColaFiscal);
      else localStorage.setItem(claveColaFiscal, JSON.stringify(lista));
    } catch { /* ignore storage quota */ }
  };

  useEffect(() => {
    if (!claveColaFiscal) { setPendientesFiscalQueue([]); return; }
    try {
      const raw = localStorage.getItem(claveColaFiscal);
      const parsed = raw ? JSON.parse(raw) : [];
      setPendientesFiscalQueue(Array.isArray(parsed) ? parsed : []);
    } catch {
      setPendientesFiscalQueue([]);
    }
  }, [claveColaFiscal]);

  const consultarEstadoMaquinaFiscal = async () => {
    if (!agenteLocalActivo || !empresaId) return;
    setCargandoEstadoMaquina(true);
    setErrorMaquina('');
    try {
      const est = await FiscalAgentClient.obtenerEstado(cfgAgenteDesdeEmpresa(empresaActiva, estacionLocal));
      setEstadoMaquina(est);
    } catch (e) {
      setEstadoMaquina(null);
      setErrorMaquina(e?.message || 'Sin conexión');
    } finally {
      setCargandoEstadoMaquina(false);
    }
  };

  useEffect(() => {
    if (agenteLocalActivo && empresaId > 0) {
      consultarEstadoMaquinaFiscal();
    } else {
      setEstadoMaquina(null);
      setErrorMaquina('');
    }
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [agenteLocalActivo, empresaId, empresaActiva?.urlAgenteFiscal, empresaActiva?.apiKeyAgenteFiscal, estacionLocal?.urlAgente, estacionLocal?.apiKey]);

  useEffect(() => {
    if (empresaActiva?.formatoEmision) {
      setModoEmision(empresaActiva.formatoEmision);
    }
  }, [empresaActiva?.formatoEmision]);

  // Cargar catálogos
  useEffect(() => {
    let activo = true;
    async function cargar() {
      if (!empresaId) return;
      setCargando(true);
      setEstadoCaja('cargando');
      const get = async (u) => {
        const r = await fetch(API_URL + u, { headers: headers() });
        if (!r.ok) throw new Error('GET ' + u + ' -> ' + r.status);
        return r.json();
      };
      const arr = (d) => (Array.isArray(d) ? d : (d?.$values || []));

      try {
        const resultados = await Promise.allSettled([
          get('/Clientes?empresaId=' + empresaId),
          get('/Clientes/eventual?empresaId=' + empresaId),
          get('/Productos?empresaId=' + empresaId),
          get('/contabilidad/cuentas?empresaId=' + empresaId),
          get('/Bancos/cuentas?empresaId=' + empresaId),
          get('/Ventas/estado-caja?empresaId=' + empresaId),
          get('/Pedidos?empresaId=' + empresaId),
          habilitarCashea ? get('/Cashea/planes?empresaId=' + empresaId) : Promise.resolve([])
        ]);
        if (!activo) return;

        const [resCli, resCliEv, resProd, resCtas, resCtasBco, resCja, resPeds, resPlanesCsh] = resultados;
        const erroresCriticos = [];

        const cliLista = resCli.status === 'fulfilled' ? arr(resCli.value) : [];
        if (resCli.status !== 'fulfilled') {
          console.error('Error cargando Clientes:', resCli.reason);
          erroresCriticos.push('Clientes');
        }
        if (resCliEv.status === 'fulfilled' && resCliEv.value?.id) {
          const ev = resCliEv.value;
          if (!cliLista.some((c) => Number(c.id) === Number(ev.id))) {
            cliLista.unshift(ev);
          }
        }
        if (!activo) return;
        setClientes(cliLista);

        if (resProd.status === 'fulfilled') {
          setProductos(arr(resProd.value));
        } else {
          console.error('Error cargando Productos:', resProd.reason);
          setProductos([]);
          erroresCriticos.push('Productos');
        }

        if (resCtas.status === 'fulfilled') {
          const ctasActivas = arr(resCtas.value).filter((c) => c.activa !== false);
          const ctasMov = ctasActivas.filter((c) => c.esMovimiento === true || c.esMovimiento === 1);
          const baseCajas = ctasMov.length > 0 ? ctasMov : ctasActivas;
          const soloCaja = baseCajas.filter((c) => {
            const cod = String(c.codigoCuenta || '').trim();
            return cod.startsWith('1.1.1.1') || cod.startsWith('1111');
          });
          const listaCajas = soloCaja.length > 0
            ? soloCaja
            : baseCajas.filter((c) => {
                const cod = String(c.codigoCuenta || '').trim();
                return cod.startsWith('1.1.1') || cod.startsWith('111');
              });
          setCuentasCaja(listaCajas);
          const defCaja = listaCajas.find((c) => String(c.codigoCuenta || '').trim() === '1.1.1.1.01')
            || listaCajas.find((c) => String(c.codigoCuenta || '').trim().startsWith('1.1.1.1'))
            || listaCajas[0];
          setCuentaCajaId(defCaja ? String(defCaja.id) : '');
        } else {
          console.warn('No se pudo cargar Plan de Cuentas para Caja Puente:', resCtas.reason);
          setCuentasCaja([]);
          setCuentaCajaId('');
        }

        if (resCtasBco.status === 'fulfilled') {
          setCuentasBancarias(arr(resCtasBco.value).filter((b) => b.activa !== false));
        } else {
          console.warn('No se pudieron cargar cuentas bancarias:', resCtasBco.reason);
          setCuentasBancarias([]);
        }

        if (resCja.status === 'fulfilled') {
          const cja = resCja.value;
          const abierta = typeof cja === 'boolean'
            ? cja
            : Boolean(cja?.abierta ?? cja?.isAbierta);
          setEstadoCaja(abierta ? 'abierta' : 'cerrada');
        } else {
          console.warn('No se pudo consultar estado de caja:', resCja.reason);
          setEstadoCaja('error');
        }

        if (resPeds.status === 'fulfilled') {
          setPedidosEspera(arr(resPeds.value).filter((p) => p.estado !== 'Facturado' && p.estado !== 'Anulado'));
        } else {
          console.warn('No se pudieron cargar cuentas en espera:', resPeds.reason);
          setPedidosEspera([]);
        }

        if (resPlanesCsh.status === 'fulfilled') {
          const planesActivos = arr(resPlanesCsh.value).filter((p) => p.activo !== false);
          setPlanesCashea(planesActivos);
          if (planesActivos.length > 0) setPlanCasheaId(String(planesActivos[0].id));
        } else {
          console.warn('No se pudieron cargar planes Cashea:', resPlanesCsh.reason);
          setPlanesCashea([]);
        }

        if (erroresCriticos.length > 0) {
          alert(`Error cargando catálogos críticos del POS Comercial (${erroresCriticos.join(', ')}).`);
        }
      } catch (e) {
        console.error(e);
        alert('Error cargando catálogos del POS Comercial.');
      } finally {
        if (activo) setCargando(false);
      }
    }
    cargar();
    return () => { activo = false; };
  }, [empresaId, habilitarCashea]); // eslint-disable-line react-hooks/exhaustive-deps

  // Atajos F2, F4 y F10 seguros (F10 nunca dispara con modal abierto)
  useEffect(() => {
    const hayModalAbierto = Boolean(
      mostrarConsultorPrecio || modalAutorizacion || modalCliente || mostrarEspera || mostrarHistorial
      || mostrarControlCaja || modalNotaAjuste || modalPostNoFiscal || modalPostDigital
      || mostrarConfigCaja || mostrarDiagnosticoFiscal
    );
    const onKey = (e) => {
      if (e.key === 'F4') {
        e.preventDefault();
        setMostrarConsultorPrecio((prev) => {
          if (prev) setTimeout(() => buscadorRef.current?.focus(), 30);
          return !prev;
        });
      } else if (e.key === 'F2' && !hayModalAbierto) {
        e.preventDefault();
        buscadorRef.current?.focus();
      } else if (e.key === 'F10' && !hayModalAbierto) {
        e.preventDefault();
        finalizarVenta();
      }
    };
    window.addEventListener('keydown', onKey);
    return () => window.removeEventListener('keydown', onKey);
  });

  // Cargar anticipos disponibles si cambia clienteFiscal
  useEffect(() => {
    let activo = true;
    async function cargarAnt() {
      if (!empresaId || !clienteFiscal?.id || esClienteEventual(clienteFiscal)) {
        setAnticiposDisponibles([]);
        setAnticiposAplicados([]);
        return;
      }
      try {
        const res = await fetch(`${API_URL}/Anticipos/disponibles?empresaId=${empresaId}&pacienteId=${clienteFiscal.id}`, {
          headers: headers()
        });
        if (res.ok && activo) {
          const data = await res.json();
          setAnticiposDisponibles(Array.isArray(data) ? data : (data?.$values || []));
          setAnticiposAplicados([]);
        }
      } catch {
        if (activo) setAnticiposDisponibles([]);
      }
    }
    cargarAnt();
    return () => { activo = false; };
  }, [empresaId, clienteFiscal?.id]); // eslint-disable-line react-hooks/exhaustive-deps

  // Opciones planas de catálogo (comercial: Producto / Servicio)
  const opcionesCatalogo = useMemo(() => {
    const lista = [];
    for (const p of productos) {
      const unidades = p.unidadesDeVenta?.$values || p.unidadesDeVenta || [];
      const pctIva = num(p.tasaIVA?.porcentaje ?? p.porcentajeIva ?? 0);
      for (const u of unidades) {
        const p1 = num(u.precioMonedaBase);
        const p2 = num(u.precio2MonedaBase);
        const p3 = num(u.precio3MonedaBase);
        const precioDef = p1 > 0 ? p1 : (p2 > 0 ? p2 : p3);
        lista.push({
          key: `${p.codigoProd}-${u.idProductoUnidad}`,
          codigoProd: p.codigoProd,
          idProductoUnidad: u.idProductoUnidad,
          unidad: u.nombreUnidad || 'UNIDAD',
          cantidadEquivalente: num(u.cantidadEquivalente) || 1,
          descripcion: p.descripcion,
          descripcionCorta: p.descripcionCorta || null,
          categoriaNombre: p.categoria?.nombre || p.categoria?.nombreCategoria || '',
          naturalezaItem: p.naturalezaItem || (p.esServicio ? 'SERVICIO' : 'PRODUCTO'),
          esServicio: Boolean(p.esServicio),
          controlaInventario: Boolean(p.controlaInventario),
          stockActual: num(p.stockActual),
          porcentajeIva: pctIva,
          precioMonedaBase: precioDef,
          precio1: p1,
          precio2: p2,
          precio3: p3,
          conceptoOperacionalId: p.conceptoOperacionalId,
          codigoBarras: u.codigoBarras || p.codigoBarras || ''
        });
      }
    }
    return lista;
  }, [productos]);

  const resultadosBusqueda = useMemo(() => {
    const q = busquedaItems.trim().toLowerCase();
    if (!q) return opcionesCatalogo.slice(0, 15);
    return opcionesCatalogo.filter((o) =>
      `${o.codigoProd} ${o.descripcion} ${o.codigoBarras} ${o.unidad}`.toLowerCase().includes(q)
    ).slice(0, 30);
  }, [opcionesCatalogo, busquedaItems]);

  const qtyBaseEnCarrito = (codigoProd, excludeUid = null) =>
    carrito.reduce((s, x) => {
      if (x.codigoProd !== codigoProd || (excludeUid && x.uid === excludeUid)) return s;
      return s + (num(x.cantidad) * (num(x.cantidadEquivalente) || 1));
    }, 0);

  const resolverPrecioPorNivel = (op, nivel = 1) => {
    const p1 = num(op.precio1) > 0 ? num(op.precio1) : num(op.precioMonedaBase);
    const p2 = num(op.precio2);
    const p3 = num(op.precio3);
    if (nivel === 2) {
      return p2 > 0
        ? { precioBase: p2, nivelAplicado: 2, sinPrecioEnNivel: false }
        : { precioBase: p1, nivelAplicado: 1, sinPrecioEnNivel: true };
    }
    if (nivel === 3) {
      return p3 > 0
        ? { precioBase: p3, nivelAplicado: 3, sinPrecioEnNivel: false }
        : { precioBase: p1, nivelAplicado: 1, sinPrecioEnNivel: true };
    }
    return { precioBase: p1, nivelAplicado: 1, sinPrecioEnNivel: false };
  };

  const agregarAlCarrito = (op) => {
    const eq = num(op.cantidadEquivalente) || 1;
    if (!permitirFacturarSinStock && op.controlaInventario) {
      const requeridoBase = qtyBaseEnCarrito(op.codigoProd) + eq;
      if (requeridoBase > num(op.stockActual) + 0.0001) {
        alert(`Stock insuficiente para ${op.descripcion}. Disponible: ${op.stockActual} (Requerido: ${requeridoBase}).`);
        return;
      }
    }
    const resNiv = resolverPrecioPorNivel(op, nivelPrecioFactura);
    setCarrito((prev) => {
      const idx = prev.findIndex((x) => x.idProductoUnidad === op.idProductoUnidad);
      if (idx >= 0) {
        return prev.map((x, i) => (i === idx ? { ...x, cantidad: num(x.cantidad) + 1 } : x));
      }
      return [...prev, {
        uid: `${op.idProductoUnidad}-${Date.now()}`,
        codigoProd: op.codigoProd,
        idProductoUnidad: op.idProductoUnidad,
        unidad: op.unidad,
        cantidadEquivalente: eq,
        controlaInventario: Boolean(op.controlaInventario),
        stockActual: num(op.stockActual),
        descripcion: op.descripcion,
        descripcionCorta: op.descripcionCorta || null,
        cantidad: 1,
        precioMonedaBase: resNiv.precioBase,
        precio1: num(op.precio1) > 0 ? num(op.precio1) : num(op.precioMonedaBase),
        precio2: num(op.precio2),
        precio3: num(op.precio3),
        nivelPrecio: resNiv.nivelAplicado,
        sinPrecioEnNivel: resNiv.sinPrecioEnNivel,
        autorizadoPor: resNiv.nivelAplicado > 1 ? (autorizacionFactura?.supervisorUsername || null) : null,
        porcentajeIva: op.porcentajeIva,
        naturalezaItem: op.naturalezaItem,
        conceptoOperacionalId: op.conceptoOperacionalId
      }];
    });
    setBusquedaItems('');
    setIndiceSel(-1);
    skipFocusOpenRef.current = true;
    setMostrarResultados(false);
  };

  const vaciarCarrito = () => {
    setCarrito([]);
    setNivelPrecioFactura(1);
    setAutorizacionFactura(null);
  };

  const quitarLineaCarrito = (uid) => {
    setCarrito((prev) => {
      const next = prev.filter((x) => x.uid !== uid);
      if (next.length === 0) {
        setNivelPrecioFactura(1);
        setAutorizacionFactura(null);
      }
      return next;
    });
  };

  const aplicarNivelFactura = (nivel, supInfo = null) => {
    const supUser = nivel === 1 ? null : (supInfo?.supervisorUsername || (esSupervisor ? (user?.username || 'Supervisor') : 'Supervisor'));
    const supToken = nivel === 1 ? null : (supInfo?.autorizacionToken || null);
    setNivelPrecioFactura(nivel);
    setAutorizacionFactura(nivel === 1 ? null : { supervisorUsername: supUser, nivel, autorizacionToken: supToken });
    setCarrito((prev) => prev.map((l) => {
      const resNiv = resolverPrecioPorNivel(l, nivel);
      return {
        ...l,
        precioMonedaBase: resNiv.precioBase,
        nivelPrecio: resNiv.nivelAplicado,
        sinPrecioEnNivel: resNiv.sinPrecioEnNivel,
        autorizadoPor: resNiv.nivelAplicado > 1 ? supUser : null,
        autorizacionToken: resNiv.nivelAplicado > 1 ? supToken : null
      };
    }));
  };

  const solicitarCambioNivelFactura = (nivel) => {
    if (nivel === nivelPrecioFactura) return;
    if (nivel === 1) {
      aplicarNivelFactura(1);
      return;
    }
    if (esSupervisor) {
      aplicarNivelFactura(nivel, { supervisorUsername: user?.username || 'Supervisor' });
      return;
    }
    setModalAutorizacion({ modo: 'FACTURA_NIVEL', targetNivelFactura: nivel });
  };

  const tasaEfectiva = (notaCreditoReemplazo && usarTasaHistoricaOrigen && num(notaCreditoReemplazo.tasaOrigen) > 0)
    ? num(notaCreditoReemplazo.tasaOrigen)
    : num(tasa);

  const loteCalculado = useMemo(
    () => calcularTotalesLote(carrito, null, tasaEfectiva),
    [carrito, tasaEfectiva]
  );

  const esMixto = condicion === 'mixto';
  const esCashea = habilitarCashea && esMixto && financiadorTipo === 'CASHEA';
  const sinInicialCashea = esCashea && casheaSinInicial;
  const esCredito = condicion === 'credito';

  const totalBase = loteCalculado.totalBase;
  const totalExt = loteCalculado.totalExt;

  const pagosActivos = useMemo(
    () => (sinInicialCashea || esCredito ? [] : pagosLista.filter((p) => num(p.monto) > 0)),
    [pagosLista, sinInicialCashea, esCredito]
  );

  const totalPagosUSD = useMemo(() => {
    const tVal = tasaEfectiva;
    return round2(pagosActivos.reduce((s, r) => {
      const m = num(r.monto);
      return s + (esMetodoUSD(r.metodoPago) ? m : (tVal > 0 ? m / tVal : 0));
    }, 0));
  }, [pagosActivos, tasaEfectiva]);

  const totalAnticiposUSD = useMemo(
    () => round2(anticiposAplicados.reduce((s, a) => s + num(a.montoUSD), 0)),
    [anticiposAplicados]
  );

  const totalAnticiposBs = useMemo(
    () => round2(anticiposAplicados.reduce((s, a) => (
      s + (num(a.montoVES) > 0 ? num(a.montoVES) : round2(num(a.montoUSD) * tasaEfectiva))
    ), 0)),
    [anticiposAplicados, tasaEfectiva]
  );

  const totalPagosBs = useMemo(() => round2(pagosActivos.reduce((s, r) => {
    const m = num(r.monto);
    return s + (esMetodoUSD(r.metodoPago) ? round2(m * tasaEfectiva) : m);
  }, 0)), [pagosActivos, tasaEfectiva]);

  const totalPagadoBase = round2(totalPagosUSD + totalAnticiposUSD);
  const totalPagadoBs = round2(totalPagosBs + totalAnticiposBs);
  const hayPagoVES = pagosActivos.some((r) => !esMetodoUSD(r.metodoPago));
  const sinPagos = pagosActivos.length === 0 && totalAnticiposUSD <= 0;
  const igtfResumen = calcularIgtf({
    tipoContribuyente: empresaActiva?.tipoContribuyente,
    exonerarIgtf,
    totalConIvaUSD: totalBase,
    totalConIvaBs: totalExt,
    tasa: tasaEfectiva,
    pagos: (sinInicialCashea || esCredito) ? [] : pagosActivos,
    anticiposUSD: totalAnticiposUSD
  });
  const totalAPagarUSD = igtfResumen.totalAPagarUSD;
  const totalAPagarBs = igtfResumen.totalAPagarBs;
  const pagadoNetoFacturaUSD = round2(Math.max(0, totalPagadoBase - igtfResumen.montoIgtfUSD));
  const planCasheaSel = planesCashea.find((p) => String(p.id) === String(planCasheaId)) || planesCashea[0] || null;
  const pctInicialCashea = num(planCasheaSel?.porcentajeInicial ?? 40);
  const montoInicialSugeridoCasheaUSD = round2(totalBase * (pctInicialCashea / 100));
  const saldoFinanciadoMixtoUSD = esMixto ? round2(Math.max(0, totalBase - pagadoNetoFacturaUSD)) : 0;
  const diferenciaInicialCasheaUSD = (esCashea && !sinInicialCashea && totalBase > 0)
    ? round2(Math.abs(pagadoNetoFacturaUSD - montoInicialSugeridoCasheaUSD))
    : 0;
  const hayDiscrepanciaInicialCashea = (esCashea && !sinInicialCashea && totalBase > 0 && diferenciaInicialCasheaUSD > 0.50);
  const esControlValido = modoEmision !== 'FORMA_LIBRE' || /^\d{2}-\d{6,8}$/.test(numeroControlInicial.trim());

  const clientesSeleccionables = useMemo(
    () => clientes.filter((c) => !esClienteEventual(c)),
    [clientes]
  );

  const buscarClienteEventual = () => clientes.find((c) => esClienteEventual(c)) || null;

  const asegurarClienteEventual = async () => {
    const local = buscarClienteEventual();
    if (local) return local;
    try {
      const res = await fetch(`${API_URL}/Clientes/eventual?empresaId=${empresaId}`, { headers: headers() });
      if (res.ok) {
        const ev = await res.json();
        if (ev?.id) {
          setClientes((prev) => (prev.some((c) => Number(c.id) === Number(ev.id)) ? prev : [ev, ...prev]));
          return ev;
        }
      }
    } catch { /* fallback a eventual con id 0 para resolución en backend */ }
    return {
      id: 0,
      nombre: 'CLIENTE EVENTUAL',
      rif: 'V000000000',
      tipoIdentificacion: 'RIF',
      direccion: 'CIUDAD'
    };
  };

  const altaCliente = async () => {
    const nombre = normalizarMayusculas(clienteNuevo.nombre);
    const direccion = normalizarMayusculas(clienteNuevo.direccion);
    const telefono = clienteNuevo.telefono.trim();
    const email = String(clienteNuevo.email || '').trim();
    if (!nombre) { alert('Indique nombre / razón social del cliente.'); return; }
    const partesDoc = descomponerDocumento(clienteNuevo.rif, clienteNuevo.tipoIdentificacion, true);
    const validDoc = validarDocumentoFiscal({ ...partesDoc, exigirRif: false, permitirClienteEventual: modoEmision !== 'DIGITAL' });
    if (!validDoc.valido) { alert(validDoc.error); return; }

    setGuardandoCliente(true);
    try {
      const res = await fetch(API_URL + '/Clientes', {
        method: 'POST',
        headers: headers(),
        body: JSON.stringify({
          nombre,
          rif: validDoc.canonico,
          tipoIdentificacion: validDoc.tipoIdentificacion,
          direccion: direccion || null,
          telefono: telefono || null,
          email: email || null,
          empresaId,
          esPaciente: false
        })
      });
      if (!res.ok) {
        const txt = await res.text();
        let msg = txt;
        try { msg = JSON.parse(txt)?.message || txt; } catch { /* */ }
        alert('Error: ' + msg);
        return;
      }
      const creado = await res.json();
      setClientes((prev) => [creado, ...prev]);
      setClienteFiscal(creado);
      setModalCliente(false);
      setClienteNuevo({ nombre: '', rif: '', tipoIdentificacion: 'RIF', direccion: '', telefono: '', email: '' });
    } catch {
      alert('Error de conexión al guardar cliente.');
    } finally {
      setGuardandoCliente(false);
    }
  };

  const abrirHistorialPOS = async () => {
    setMostrarHistorial(true);
    setCargandoHistorial(true);
    try {
      const res = await fetch(`${API_URL}/Ventas?empresaId=${empresaId}&origen=POS`, { headers: headers() });
      if (res.ok) {
        const data = await res.json();
        const arr = Array.isArray(data) ? data : (data?.$values || []);
        setVentasHistorial(arr.sort((a, b) => (b.ventaId ?? b.id ?? 0) - (a.ventaId ?? a.id ?? 0)));
      }
    } catch {
      alert('Error cargando historial POS.');
    } finally {
      setCargandoHistorial(false);
    }
  };

  const anularTicketNoFiscal = async (v) => {
    const vid = v.id ?? v.ventaId;
    if (!vid) return;
    const motivo = window.prompt(
      `Anular Ticket No Fiscal ${v.numeroFactura}\nIngrese el motivo de anulación (devolverá el stock y reversará caja/asiento sin emitir NC SENIAT):`,
      'Anulación de control interno'
    );
    if (motivo === null) return;
    if (!motivo.trim()) { alert('Debe indicar un motivo.'); return; }
    setAnulandoNoFiscalId(vid);
    try {
      const res = await fetch(`${API_URL}/Ventas/anular/${vid}`, {
        method: 'POST',
        headers: headers(),
        body: JSON.stringify({ empresaId, motivo: motivo.trim() })
      });
      const data = await res.json().catch(() => ({}));
      if (!res.ok) {
        alert(data?.message || `No se pudo anular el ticket (HTTP ${res.status}).`);
        return;
      }
      alert(`✅ ${data?.message || 'Ticket no fiscal anulado.'}`);
      await abrirHistorialPOS();
    } catch {
      alert('Error de conexión al anular ticket no fiscal.');
    } finally {
      setAnulandoNoFiscalId(null);
    }
  };

  const guardarEnEspera = async () => {
    if (carrito.length === 0) { alert('Agregue al menos un ítem para guardar en espera.'); return; }
    if ((esCredito || esMixto) && (!clienteFiscal || esClienteEventual(clienteFiscal))) {
      alert('Para Crédito o Modo Mixto seleccione un cliente registrado (no Cliente Eventual).');
      return;
    }
    const cli = (clienteFiscal && !esClienteEventual(clienteFiscal))
      ? clienteFiscal
      : await asegurarClienteEventual();
    if (!cli || !(cli.id > 0)) {
      alert('No se pudo resolver el Cliente Eventual en el servidor. Seleccione o cree un cliente primero.');
      return;
    }
    try {
      const body = {
        empresaId,
        clienteId: cli.id,
        condicionPago: condicion,
        financiadorTipo: esMixto ? financiadorTipo : null,
        planCasheaId: esCashea && planCasheaId ? Number(planCasheaId) : null,
        numeroOrdenCashea: esCashea ? numeroOrdenCashea.trim() : null,
        casheaSinInicial: Boolean(sinInicialCashea),
        detalles: carrito.map((l) => ({
          codigoProd: l.codigoProd,
          idProductoUnidad: l.idProductoUnidad,
          cantidad: num(l.cantidad),
          precioUnitarioUSD: round2(l.precioMonedaBase),
          tasaIVA: num(l.porcentajeIva)
        }))
      };
      const url = pedidoActivoId ? `${API_URL}/Pedidos/${pedidoActivoId}` : `${API_URL}/Pedidos`;
      const method = pedidoActivoId ? 'PUT' : 'POST';
      const res = await fetch(url, { method, headers: headers(), body: JSON.stringify(body) });
      if (!res.ok) { alert(await res.text()); return; }
      const peds = await fetch(`${API_URL}/Pedidos?empresaId=${empresaId}`, { headers: headers() }).then((r) => r.json());
      const arr = Array.isArray(peds) ? peds : (peds?.$values || []);
      setPedidosEspera(arr.filter((p) => p.estado !== 'Facturado' && p.estado !== 'Anulado'));
      vaciarCarrito();
      setPedidoActivoId(null);
      alert('✅ Cuenta guardada en espera.');
    } catch {
      alert('Error al guardar cuenta en espera.');
    }
  };

  const cargarPedido = async (id) => {
    setCargandoPedidoId(id);
    try {
      const res = await fetch(`${API_URL}/Pedidos/${id}?empresaId=${empresaId}`, { headers: headers() });
      if (!res.ok) { alert('No se pudo cargar el pedido.'); return; }
      const ped = await res.json();
      const cli = clientes.find((c) => Number(c.id) === Number(ped.clienteId));
      if (cli) setClienteFiscal(esClienteEventual(cli) ? null : cli);
      const dets = (ped.detalles || []).map((d, idx) => {
        const opCat = opcionesCatalogo.find((o) => Number(o.idProductoUnidad) === Number(d.idProductoUnidad))
          || opcionesCatalogo.find((o) => o.codigoProd === d.codigoProd);
        return {
          uid: `${d.idProductoUnidad}-${idx}-${Date.now()}`,
          codigoProd: d.codigoProd,
          idProductoUnidad: d.idProductoUnidad,
          unidad: d.nombreUnidad || opCat?.unidad || 'UNIDAD',
          cantidadEquivalente: num(opCat?.cantidadEquivalente) || 1,
          controlaInventario: Boolean(opCat?.controlaInventario),
          stockActual: num(opCat?.stockActual),
          descripcion: d.descripcion || opCat?.descripcion || d.codigoProd,
          descripcionCorta: opCat?.descripcionCorta || null,
          cantidad: num(d.cantidad),
          precioMonedaBase: num(d.precioUnitarioUSD),
          precio1: num(opCat?.precio1) > 0 ? num(opCat?.precio1) : num(d.precioUnitarioUSD),
          precio2: num(opCat?.precio2),
          precio3: num(opCat?.precio3),
          nivelPrecio: 1,
          sinPrecioEnNivel: false,
          autorizadoPor: null,
          porcentajeIva: num(d.tasaIVA)
        };
      });
      setCarrito(dets);
      setPedidoActivoId(ped.id);
      if (ped.condicionPago) setCondicion(ped.condicionPago);
      if (ped.financiadorTipo) setFinanciadorTipo(ped.financiadorTipo);
      setMostrarEspera(false);
    } finally {
      setCargandoPedidoId(null);
    }
  };

  const reintentarEstadoCaja = async () => {
    if (!empresaId) return;
    setEstadoCaja('cargando');
    try {
      const r = await fetch(`${API_URL}/Ventas/estado-caja?empresaId=${empresaId}`, { headers: headers() });
      if (!r.ok) throw new Error(`HTTP ${r.status}`);
      const cja = await r.json();
      const abierta = typeof cja === 'boolean'
        ? cja
        : Boolean(cja?.abierta ?? cja?.isAbierta);
      setEstadoCaja(abierta ? 'abierta' : 'cerrada');
    } catch (e) {
      console.warn('Reintento de estado de caja fallido:', e);
      setEstadoCaja('error');
    }
  };

  const finalizarVenta = async () => {
    if (carrito.length === 0) { alert('Agregue al menos un ítem.'); return; }
    if (estadoCaja === 'cargando') {
      alert('Verificando el estado de la caja en el servidor. Intente de nuevo en unos segundos.');
      return;
    }
    if (estadoCaja === 'error') {
      alert('No se pudo verificar si la caja está abierta. Presione "Reintentar" en la barra superior antes de facturar.');
      return;
    }
    if (!cajaAbierta) {
      alert('La caja está cerrada. Abra el turno en Control de Caja antes de facturar.');
      setMostrarControlCaja(true);
      return;
    }
    if (!(tasaEfectiva > 0)) { alert('No hay tasa BCV vigente.'); return; }
    if (notaCreditoReemplazo && usarTasaHistoricaOrigen && esFechaAnteriorAVen(notaCreditoReemplazo.fechaOrigen) && !esSupervisor && !claveSupTasa.trim()) {
      alert('Se requiere clave de supervisor para aplicar tasa histórica de un documento de fecha anterior.');
      return;
    }

    if (!permitirFacturarSinStock) {
      for (const l of carrito) {
        if (!l.controlaInventario) continue;
        const totalProd = qtyBaseEnCarrito(l.codigoProd);
        if (totalProd > num(l.stockActual) + 0.0001) {
          alert(`Stock insuficiente para ${l.descripcion}. Disponible: ${l.stockActual} (Requerido: ${totalProd}).`);
          return;
        }
      }
    }

    if (modoEmision === 'DIGITAL') {
      const errDigital = validarClienteParaEmisionDigital(clienteFiscal);
      if (errDigital) { alert(errDigital); return; }
    }

    if ((esCredito || esMixto) && (!clienteFiscal || esClienteEventual(clienteFiscal))) {
      alert('Para Crédito o Modo Mixto seleccione un cliente registrado (no Cliente Eventual).');
      return;
    }

    const clienteSeleccionado = (clienteFiscal && !esClienteEventual(clienteFiscal))
      ? clienteFiscal
      : await asegurarClienteEventual();
    if (esCashea && !numeroOrdenCashea.trim()) {
      alert('Ingrese el N° de Orden Cashea.');
      return;
    }
    const pagoInsuficienteContado = hayPagoVES
      ? totalPagadoBs < totalAPagarBs - 0.01
      : totalPagadoBase < totalAPagarUSD - 0.005;
    if (condicion === 'contado' && pagoInsuficienteContado) {
      alert(igtfResumen.montoIgtfUSD > 0
        ? `Pago insuficiente. Con IGTF (3%), el total a pagar es ${fmtBs(totalAPagarBs)} Bs. ($${fmt2(totalAPagarUSD)} USD).`
        : 'Pago insuficiente para facturar de contado.');
      return;
    }
    if (esMixto && !esCashea && pagadoNetoFacturaUSD <= 0.005) {
      alert('En modo Mixto cobre una inicial neta mayor a 0.');
      return;
    }
    if (esMixto && totalBase - pagadoNetoFacturaUSD <= 0.005) {
      alert('El pago recibido cubre el 100%. Cambie a Contado.');
      return;
    }
    if (!esCredito && !sinInicialCashea) {
      for (const f of pagosActivos) {
        const meta = infoMetodo(f.metodoPago, metodosActivos);
        if (meta.requiereBanco && cuentasBancarias.length > 0 && !f.cuentaBancariaId) {
          alert(`Seleccione el Banco / Punto de Venta para ${meta.label}.`);
          return;
        }
        if (meta.requiereRef && !String(f.referencia || '').trim()) {
          alert(`Ingrese el N° de Referencia para ${meta.label}.`);
          return;
        }
      }
    }
    if (modoEmision === 'FORMA_LIBRE') {
      if (!esControlValido) { alert('Ingrese un N° de Control preimpreso válido (ej. 00-000001).'); return; }
      if (!controlConfirmado) { alert('Confirme la alineación física de la Forma Libre.'); return; }
    }
    if (hayDiscrepanciaInicialCashea) {
      const okConfirm = window.confirm(
        `⚠️ La inicial cobrada ($${fmt2(pagadoNetoFacturaUSD)}) difiere del ${num(pctInicialCashea)}% del plan ($${fmt2(montoInicialSugeridoCasheaUSD)}).\n\nConfirme en la app Cashea que el monto financiado sea exactamente $${fmt2(saldoFinanciadoMixtoUSD)} antes de emitir.\n\n¿Desea continuar y emitir la factura?`
      );
      if (!okConfirm) return;
    }

    const asignarPagos = crearAsignadorPagosLote(pagosActivos, anticiposAplicados, tasaEfectiva);
    const inicialObj = (esCredito || sinInicialCashea)
      ? 0
      : (esMixto ? round2(Math.min(totalAPagarUSD, totalPagadoBase)) : totalAPagarUSD);
    const inicialBsObj = (esCredito || sinInicialCashea)
      ? 0
      : (esMixto ? round2(Math.min(totalAPagarBs, totalPagadoBs)) : totalAPagarBs);
    const { apps, asignados } = (esCredito || sinInicialCashea) ? { apps: [], asignados: [] } : asignarPagos(inicialObj, inicialBsObj);
    const inicialReal = round2(asignados.reduce((s, p) => s + num(p.montoMonedaBase), 0) + apps.reduce((s, a) => s + num(a.montoUSD), 0));
    const inicialNetaFactura = sinInicialCashea ? 0 : round2(Math.max(0, inicialReal - igtfResumen.montoIgtfUSD));
    const financiadoUSD = esMixto ? round2(Math.max(0, totalBase - inicialNetaFactura)) : 0;

    const controlAsignado = modoEmision === 'FORMA_LIBRE' ? numeroControlInicial.trim() : null;
    const tasaVal = tasaEfectiva;
    const metodos = asignados.map((p) => p.metodoPago);
    const metodoPagoCab = esCredito
      ? 'CREDITO'
      : (esCashea
        ? 'CASHEA_MIXTO'
        : (esMixto ? 'MIXTO' : (metodos.length === 1 ? metodos[0] : (metodos.length > 1 ? 'MIXTO' : 'EFECTIVO_USD'))));

    const autorizadores = Array.from(new Set([
      autorizacionFactura?.supervisorUsername,
      ...carrito.map((l) => l.autorizadoPor)
    ].filter(Boolean)));
    const tieneNivelEspecial = nivelPrecioFactura > 1 || carrito.some((l) => l.nivelPrecio === 'MANUAL' || Number(l.nivelPrecio) > 1);
    const notaAutPrecios = tieneNivelEspecial
      ? ` | Nivel P${nivelPrecioFactura}${autorizadores.length ? ` · Aut. precios: ${autorizadores.join(', ')}` : ''}`
      : '';

    const payload = {
      clienteId: clienteSeleccionado.id,
      empresaId,
      usuario: user?.username || 'CAJA',
      esCredito,
      fechaVenta: new Date().toISOString(),
      fechaVencimiento: (esCredito || esMixto) ? new Date(Date.now() + 15 * 86400000).toISOString() : null,
      tipoMoneda: 'USD',
      tasaDia: tasaVal,
      tasaDeCambio: tasaVal,
      metodoPago: metodoPagoCab,
      isAnulada: false,
      numeroControl: controlAsignado,
      observaciones: `POS Comercial (${modoEmision})${notaAutPrecios}`,
      totalMonedaBase: loteCalculado.totalBase,
      totalMonedaExt: loteCalculado.totalExt,
      subtotalMonedaBase: loteCalculado.subtotalBase,
      ivaMonedaBase: loteCalculado.ivaBase,
      subtotalMonedaExt: loteCalculado.subtotalExt,
      ivaMonedaExt: loteCalculado.ivaExt,
      pedidoId: pedidoActivoId || null,
      cuentaCajaId: (!esCredito && !sinInicialCashea && cuentaCajaId) ? Number(cuentaCajaId) : null,
      contieneTerceros: false,
      formatoEmision: modoEmision,
      emisionResumidaClinica: false,
      esVentaMixta: esMixto,
      financiadorTipo: esMixto ? financiadorTipo : null,
      esVentaCashea: esCashea,
      planCasheaId: esCashea && planCasheaId ? Number(planCasheaId) : null,
      numeroOrdenCashea: esCashea ? numeroOrdenCashea.trim() : null,
      montoInicialCasheaUSD: esCashea ? (sinInicialCashea ? 0 : inicialNetaFactura) : 0,
      montoFinanciadoCasheaUSD: esCashea ? (sinInicialCashea ? totalBase : financiadoUSD) : 0,
      exonerarIgtf: Boolean(exonerarIgtf),
      notaCreditoReemplazoId: notaCreditoReemplazo?.ventaId || null,
      usarTasaHistoricaOrigen: Boolean(notaCreditoReemplazo && usarTasaHistoricaOrigen),
      usernameSupervisor: (notaCreditoReemplazo && usarTasaHistoricaOrigen && usernameSupTasa.trim()) ? usernameSupTasa.trim() : null,
      claveSupervisor: (notaCreditoReemplazo && usarTasaHistoricaOrigen && claveSupTasa) ? claveSupTasa : null,
      autorizacionPrecioToken: autorizacionFactura?.autorizacionToken
        || carrito.find((l) => l.autorizacionToken)?.autorizacionToken
        || null,
      aplicacionesAnticipo: sinInicialCashea ? [] : apps,
      pagos: sinInicialCashea ? [] : asignados,
      detalles: carrito.map((l, idx) => {
        const lc = loteCalculado.lineas?.[idx];
        const precioBase = lc ? lc.precioBase4 : round4(l.precioMonedaBase);
        const subBase = lc ? lc.subUsd : round2(precioBase * num(l.cantidad));
        const pct = num(l.porcentajeIva);
        const totBaseL = lc ? lc.totalLineaUsd : round2(subBase * (1 + pct / 100));
        const pUnitBs = lc ? lc.pUnitBs : round2(precioBase * tasaVal);
        const subBs = lc ? lc.subBs : round2(pUnitBs * num(l.cantidad));
        const ivaBs = lc ? lc.ivaBs : (pct > 0 ? round2(subBs * (pct / 100)) : 0);
        const totBsL = lc ? lc.totalLineaBs : round2(subBs + ivaBs);
        return {
          codigoProd: l.codigoProd,
          idProductoUnidad: l.idProductoUnidad,
          nombreUnidad: l.unidad,
          cantidad: num(l.cantidad),
          precioUnitarioMonedaBase: precioBase,
          subtotalLineaMonedaBase: subBase,
          tasaIVA: pct,
          totalLineaMonedaBase: totBaseL,
          precioUnitarioMonedaExt: pUnitBs,
          subtotalLineaMonedaExt: subBs,
          ivaLineaMonedaExt: ivaBs,
          totalLineaMonedaExt: totBsL,
          conceptoOperacionalId: l.conceptoOperacionalId ?? null,
          esCuentaDeTerceros: false,
          naturalezaItem: l.naturalezaItem || 'PRODUCTO',
          descripcionSnapshot: l.descripcion,
          nivelPrecio: l.nivelPrecio === 'MANUAL'
            ? 'MANUAL'
            : ([2, 3, '2', '3', 'P2', 'P3'].includes(l.nivelPrecio)
              ? `P${String(l.nivelPrecio).replace(/^P/i, '')}`
              : 'P1'),
          autorizadoPorPrecio: l.autorizadoPor || null
        };
      })
    };

    if (esMaquinaFiscal && !agenteLocalActivo) {
      alert('💻 Esta PC está en Modo Oficina. Configure esta PC como Caja Fiscal para poder emitir en impresora HKA80.');
      setMostrarConfigCaja(true);
      return;
    }

    setEnviando(true);
    try {
      if (esMaquinaFiscal) {
        // Flujo seguro en 2 pasos: 1) Pre-validar en Tyted -> 2) Imprimir en HKA80 -> 3) Guardar en Tyted con cola de respaldo
        const resPre = await fetch(API_URL + '/Ventas/prevalidar-fiscal', {
          method: 'POST',
          headers: headers(),
          body: JSON.stringify(payload)
        });
        if (!resPre.ok) {
          alert(`Pre-validación fallida: ${await resPre.text()}`);
          return;
        }
        const preval = await resPre.json();

        let impresionRes;
        try {
          impresionRes = await FiscalAgentClient.imprimirFactura(preval.payloadAgente, cfgAgenteDesdeEmpresa(empresaActiva, estacionLocal));
        } catch (errHka) {
          alert(`❌ Error en impresora fiscal HKA80: ${errHka?.message || 'No se pudo imprimir el ticket.'}`);
          return;
        }

        const payloadVentaMaq = {
          ...payload,
          numeroControl: null,
          numeroFactura: impresionRes.numeroFacturaFiscal,
          numeroFacturaFiscal: impresionRes.numeroFacturaFiscal,
          serialMaquinaFiscal: impresionRes.serialMaquina || empresaActiva?.serialMaquinaFiscal || null,
          numeroReporteZ: impresionRes.numeroReporteZ != null ? String(impresionRes.numeroReporteZ) : null
        };

        const itemCola = {
          idLocal: `mf-${Date.now()}`,
          numeroFacturaFiscal: impresionRes.numeroFacturaFiscal,
          serialMaquina: payloadVentaMaq.serialMaquinaFiscal,
          fecha: new Date().toISOString(),
          payloadVenta: payloadVentaMaq
        };
        const nuevaCola = [...pendientesFiscalQueue, itemCola];
        guardarColaLocal(nuevaCola);

        try {
          const resSave = await fetch(API_URL + '/Ventas', {
            method: 'POST',
            headers: headers(),
            body: JSON.stringify(payloadVentaMaq)
          });
          if (!resSave.ok) {
            const errTxt = await resSave.text();
            alert(`⚠️ Factura fiscal #${impresionRes.numeroFacturaFiscal} impresa en HKA80, pero el servidor respondió error (${errTxt}). Quedó en cola para reintentar.`);
            return;
          }
          const ventaCreada = await resSave.json();
          guardarColaLocal(nuevaCola.filter((x) => x.idLocal !== itemCola.idLocal));
          await consultarEstadoMaquinaFiscal();
          alert(`✅ Factura fiscal #${ventaCreada.numeroFactura} emitida en HKA80 y guardada en Tyted.`);
        } catch {
          alert(`⚠️ Factura fiscal #${impresionRes.numeroFacturaFiscal} impresa en HKA80, pero falló la conexión con Tyted. Use el banner rojo para reintentar guardado en servidor.`);
          return;
        }
      } else {
        const res = await fetch(API_URL + '/Ventas', { method: 'POST', headers: headers(), body: JSON.stringify(payload) });
        if (!res.ok) {
          alert(`Error al registrar factura: ${await res.text()}`);
          return;
        }
        const ventaCreada = await res.json();
        const esNoFiscalVenta = ventaCreada?.esDocumentoFiscal === false
          || String(ventaCreada?.formatoEmision || modoEmision).toUpperCase() === 'TICKET_NO_FISCAL';
        const esDigitalVenta = !esNoFiscalVenta && String(ventaCreada?.formatoEmision || modoEmision).toUpperCase() === 'DIGITAL';
        if (esDigitalVenta) {
          const vId = ventaCreada?.ventaId ?? ventaCreada?.id;
          if (String(ventaCreada?.estadoTimbradoDigital || '').toUpperCase() === 'TIMBRADO' && vId) {
            abrirPdfDigitalOficial({ API_URL, headers, empresaId, ventaId: vId }).catch((e) => {
              alert(`Factura timbrada (Control ${ventaCreada?.numeroControl || '—'}), pero no se pudo abrir el PDF oficial: ${e?.message || ''}`);
            });
          }
          setModalPostDigital(ventaCreada);
        } else if (esNoFiscalVenta) {
          const itemsSnapshot = carrito.map((l, idx) => {
            const lc = loteCalculado.lineas?.[idx];
            const pBase = lc ? lc.precioBase4 : round4(l.precioMonedaBase);
            const cant = num(l.cantidad);
            const pUnitBs = lc ? lc.pUnitBs : round2(pBase * tasaVal);
            const subBs = lc ? lc.subBs : round2(pUnitBs * cant);
            const pct = num(l.porcentajeIva);
            const ivaBs = lc ? lc.ivaBs : (pct > 0 ? round2(subBs * (pct / 100)) : 0);
            const totBs = lc ? lc.totalLineaBs : round2(subBs + ivaBs);
            return {
              ...l,
              precioUnitarioMonedaBase: pBase,
              precioUnitarioMonedaExt: pUnitBs,
              subtotalLineaMonedaExt: subBs,
              ivaLineaMonedaExt: ivaBs,
              totalLineaMonedaExt: totBs
            };
          });
          const vueltoBs = hayPagoVES
            ? round2(Math.max(0, totalPagadoBs - totalAPagarBs))
            : (Math.abs(totalPagadoBase - totalAPagarUSD) <= 0.005 ? 0 : round2(Math.max(0, totalPagadoBase - totalAPagarUSD) * tasaVal));
          const pagosSnapshot = sinInicialCashea ? [] : asignados;
          const datosImpresionNoFiscal = {
            venta: ventaCreada,
            empresa: empresaActivaEfectiva,
            cliente: clienteSeleccionado,
            items: itemsSnapshot,
            pagos: pagosSnapshot,
            vueltoBs
          };
          if (formatoPapelNoFiscalEfectivo === 'CARTA') {
            imprimirNotaEntregaCartaNoFiscal(datosImpresionNoFiscal);
          } else {
            imprimirTicketNoFiscal80mm(datosImpresionNoFiscal);
          }
          setModalPostNoFiscal({
            venta: ventaCreada,
            cliente: clienteSeleccionado,
            items: itemsSnapshot,
            pagos: pagosSnapshot,
            vueltoBs,
            formatoPapelUsado: formatoPapelNoFiscalEfectivo
          });
        } else {
          imprimirFacturaClinica([{
            venta: ventaCreada,
            lote: {
              ...loteCalculado,
              baseIgtfUSD: igtfResumen.baseIgtfUSD,
              baseIgtfBs: igtfResumen.baseIgtfBs,
              montoIgtfUSD: igtfResumen.montoIgtfUSD,
              montoIgtfBs: igtfResumen.montoIgtfBs
            },
            controlAsignado,
            pagosLote: asignados,
            aplicacionesLote: apps,
            financiadoLoteUSD: esCredito ? totalBase : financiadoUSD,
            numeroOrdenCasheaLote: esCashea ? numeroOrdenCashea.trim() : null
          }], {
            cliente: clienteSeleccionado,
            tasaDeCambio: tasaVal,
            esCredito,
            esMixto,
            esCashea,
            financiadorTipo,
            formatoEmision: modoEmision,
            emisionResumida: false
          }, cuentasBancarias);
        }

        if (modoEmision === 'FORMA_LIBRE' && esControlValido) {
          setUltimoControlEmitido(controlAsignado || '');
          setNumeroControlInicial(incrementarControl(controlAsignado, 1));
          setControlConfirmado(false);
        }
      }

      vaciarCarrito();
      setClienteFiscal(null);
      setPagosLista([crearFilaPago(metodoDefecto, '')]);
      setAnticiposAplicados([]);
      setCondicion('contado');
      setNumeroOrdenCashea('');
      setCasheaSinInicial(false);
      setExonerarIgtf(false);
      setNotaCreditoReemplazo(null);
      setUsarTasaHistoricaOrigen(false);
      setUsernameSupTasa('');
      setClaveSupTasa('');
      setPedidoActivoId(null);
    } catch {
      alert('Error de conexión al finalizar venta.');
    } finally {
      setEnviando(false);
    }
  };

  const reintentarGuardarPendiente = async (itemCola) => {
    setReintentandoPendienteId(itemCola.idLocal);
    try {
      const res = await fetch(API_URL + '/Ventas', {
        method: 'POST',
        headers: headers(),
        body: JSON.stringify(itemCola.payloadVenta)
      });
      if (!res.ok) {
        alert(`No se pudo guardar #${itemCola.numeroFacturaFiscal}: ${await res.text()}`);
        return;
      }
      const restante = pendientesFiscalQueue.filter((x) => x.idLocal !== itemCola.idLocal);
      guardarColaLocal(restante);
      alert(`✅ Factura fiscal #${itemCola.numeroFacturaFiscal} sincronizada correctamente con Tyted.`);
    } catch {
      alert('Sigue sin conexión con el servidor Tyted.');
    } finally {
      setReintentandoPendienteId(null);
    }
  };

  if (cargando) {
    return <div style={{ padding: '40px', textAlign: 'center', color: C.mute }}>⏳ Cargando Punto de Venta Comercial…</div>;
  }

  return (
    <div style={{ padding: '14px 18px', color: C.text, background: C.bg, minHeight: '100vh' }}>
      {/* Barra superior */}
      <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', flexWrap: 'wrap', gap: '10px', marginBottom: '12px', background: C.panel, padding: '10px 14px', borderRadius: '10px', border: '1px solid ' + C.border }}>
        <div>
          <h2 style={{ margin: 0, fontSize: '1.1rem', color: C.azul }}>
            🛒 Facturación POS Comercial — {empresaActiva?.razonSocial || empresaActiva?.nombre}
          </h2>
          <div style={{ fontSize: '0.76rem', color: C.mute, display: 'flex', alignItems: 'center', gap: '8px', flexWrap: 'wrap' }}>
            <span>
              Tasa BCV: <b style={{ color: C.ambar }}>{num(tasa).toFixed(4)} Bs./$</b> · Emisión:{' '}
              <b style={{ color: modoEmision === 'DIGITAL' ? C.verde : (esTicketNoFiscal ? '#fbbf24' : C.azul) }}>{modoEmision}</b> · Caja:{' '}
              {estadoCaja === 'abierta' && <b style={{ color: C.verde }}>ABIERTA</b>}
              {estadoCaja === 'cargando' && <b style={{ color: C.mute }}>VERIFICANDO...</b>}
              {estadoCaja === 'cerrada' && <b style={{ color: C.rojo }}>CERRADA</b>}
              {estadoCaja === 'error' && (
                <>
                  <b style={{ color: C.ambar }}>⚠️ Error verificando caja</b>
                  <button
                    type="button"
                    onClick={reintentarEstadoCaja}
                    style={{ ...bEstilo(C.ambar), padding: '1px 7px', fontSize: '0.7rem', marginLeft: '6px' }}
                  >
                    Reintentar
                  </button>
                </>
              )}
            </span>
            {esTicketNoFiscal && (
              <span style={{
                background: '#451a03',
                border: '1px solid #d97706',
                color: '#fde68a',
                padding: '2px 9px',
                borderRadius: '999px',
                fontSize: '0.72rem',
                fontWeight: 'bold',
                display: 'inline-flex',
                alignItems: 'center',
                gap: '6px'
              }}>
                <span>{formatoPapelNoFiscalEfectivo === 'CARTA' ? '📄 Control Interno (Nota de Entrega)' : '🧾 Control Interno (Ticket 80 mm)'}</span>
                <select
                  aria-label="Formato de papel no fiscal para esta PC"
                  value={estacionLocal?.formatoPapelNoFiscal || 'HEREDAR'}
                  onChange={(e) => cambiarPapelNoFiscalLocal(e.target.value)}
                  style={{
                    background: '#1e293b',
                    color: '#fde68a',
                    border: '1px solid #b45309',
                    borderRadius: '6px',
                    fontSize: '0.68rem',
                    padding: '1px 5px',
                    cursor: 'pointer'
                  }}
                >
                  <option value="HEREDAR">Papel: Empresa ({String(empresaActiva?.formatoPapelNoFiscal || '80MM').toUpperCase() === 'CARTA' ? 'Carta' : '80 mm'})</option>
                  <option value="CARTA">Papel PC: Nota de Entrega (Carta)</option>
                  <option value="80MM">Papel PC: Ticket 80 mm</option>
                </select>
              </span>
            )}
            {permitirFacturarSinStock && (
              <span style={{
                background: '#451a03',
                border: '1px solid #f59e0b',
                color: '#fde68a',
                padding: '2px 9px',
                borderRadius: '999px',
                fontSize: '0.72rem',
                fontWeight: 'bold'
              }}>
                ⚠️ Venta sin stock activa
              </span>
            )}
            {esMaquinaFiscal && agenteLocalActivo && (
              <span
                role="button"
                tabIndex={0}
                title="Clic para abrir Diagnóstico Rápido de Caja HKA80"
                onClick={() => { setMsgDiagnostico(''); setMostrarDiagnosticoFiscal(true); }}
                onKeyDown={(e) => { if (e.key === 'Enter' || e.key === ' ') { setMsgDiagnostico(''); setMostrarDiagnosticoFiscal(true); } }}
                style={{
                  background: estadoMaquina ? '#052e16' : '#450a0a',
                  border: '1px solid ' + (estadoMaquina ? C.verde : C.rojo),
                  color: estadoMaquina ? '#a7f3d0' : '#fecaca',
                  padding: '2px 8px', borderRadius: '999px', fontSize: '0.72rem', fontWeight: 'bold',
                  display: 'inline-flex', alignItems: 'center', gap: '6px', cursor: 'pointer'
                }}
              >
                {cargandoEstadoMaquina
                  ? '⏳ Verificando HKA80…'
                  : estadoMaquina
                    ? `🟢 HKA80 ${estadoMaquina.s1?.serial || empresaActivaEfectiva?.serialMaquinaFiscal || ''} · ${estacionLocal?.nombreCaja || 'Caja'} (Próx. #${siguienteNumeroFiscal(estadoMaquina.s1?.ultimaFactura)})`
                    : `🔴 Agente Fiscal sin conexión${errorMaquina ? ` (${errorMaquina})` : ''}`}
                <button
                  type="button"
                  onClick={(e) => { e.stopPropagation(); consultarEstadoMaquinaFiscal(); }}
                  style={{ background: 'transparent', border: 'none', color: '#93c5fd', cursor: 'pointer', fontSize: '0.72rem', padding: 0, textDecoration: 'underline' }}
                >
                  Reintentar
                </button>
              </span>
            )}
            {esMaquinaFiscal && !agenteLocalActivo && (
              <span style={{
                background: '#0f172a',
                border: '1px solid #3b82f6',
                color: '#bfdbfe',
                padding: '2px 9px', borderRadius: '999px', fontSize: '0.72rem',
                display: 'inline-flex', alignItems: 'center', gap: '6px'
              }}>
                💻 Modo Oficina
                <button
                  type="button"
                  onClick={() => setMostrarConfigCaja(true)}
                  style={{ background: 'transparent', border: 'none', color: '#60a5fa', cursor: 'pointer', fontSize: '0.72rem', padding: 0, fontWeight: 'bold', textDecoration: 'underline' }}
                >
                  Configurar PC
                </button>
              </span>
            )}
          </div>
        </div>
        <div style={{ display: 'flex', gap: '8px', flexWrap: 'wrap' }}>
          <button type="button" onClick={() => setMostrarConsultorPrecio(true)} style={bEstilo('#38bdf8')}>
            🔎 Consultar Precio (F4)
          </button>
          <button type="button" onClick={() => setMostrarControlCaja(true)} style={bEstilo(cajaAbierta ? C.verde : C.ambar)}>
            💼 Control de Caja / Arqueo
          </button>
          <button type="button" onClick={() => setMostrarReportesCaja(true)} style={bEstilo('#14b8a6')}>
            📊 Reportes de Caja
          </button>
          <button type="button" onClick={() => setMostrarEspera(true)} style={bEstilo(C.morado)}>
            🕒 Cuentas en Espera ({pedidosEspera.length})
          </button>
          <button type="button" onClick={guardarEnEspera} style={bEstilo('#94a3b8')}>
            💾 Guardar en Espera
          </button>
          <button type="button" onClick={abrirHistorialPOS} style={bEstilo(C.azul)}>
            📜 Historial / NC-ND
          </button>
        </div>
      </div>

      {esMaquinaFiscal && !agenteLocalActivo && (
        <div style={{
          background: 'rgba(30, 58, 138, 0.28)',
          border: '1px solid #3b82f6',
          borderRadius: '8px',
          padding: '8px 14px',
          marginBottom: '12px',
          display: 'flex',
          justifyContent: 'space-between',
          alignItems: 'center',
          flexWrap: 'wrap',
          gap: '8px',
          fontSize: '0.82rem',
          color: '#dbeafe'
        }}>
          <span>💻 <b>Esta PC está en Modo Oficina</b> (consulta, clientes e historial sin errores de impresora local).</span>
          <button
            type="button"
            onClick={() => setMostrarConfigCaja(true)}
            style={{ background: '#2563eb', color: '#fff', border: 'none', borderRadius: '6px', padding: '5px 11px', cursor: 'pointer', fontWeight: 'bold', fontSize: '0.78rem' }}
          >
            ⚙️ Configurar esta PC como Caja
          </button>
        </div>
      )}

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

      {!esTicketNoFiscal && pendientesFiscalQueue.length > 0 && (
        <div style={{ display: 'flex', flexDirection: 'column', gap: '6px', marginBottom: '12px' }}>
          {pendientesFiscalQueue.map((item) => (
            <div key={item.idLocal} style={{
              background: '#7f1d1d', border: '1px solid #ef4444', borderRadius: '8px', padding: '10px 14px',
              display: 'flex', justifyContent: 'space-between', alignItems: 'center', flexWrap: 'wrap', gap: '10px'
            }}>
              <span style={{ fontSize: '0.82rem', fontWeight: 'bold', color: '#fecaca' }}>
                ⚠️ Factura fiscal #{item.numeroFacturaFiscal} impresa pero pendiente de guardar en Tyted
              </span>
              <button
                type="button"
                disabled={reintentandoPendienteId === item.idLocal}
                onClick={() => reintentarGuardarPendiente(item)}
                style={{ background: '#fbbf24', color: '#0b1220', border: 'none', borderRadius: '6px', padding: '6px 12px', cursor: 'pointer', fontWeight: 'bold', fontSize: '0.78rem' }}
              >
                {reintentandoPendienteId === item.idLocal ? '⏳ Guardando…' : '🔁 Reintentar guardado en servidor'}
              </button>
            </div>
          ))}
        </div>
      )}

      {/* Grilla principal */}
      <div style={{ display: 'grid', gridTemplateColumns: '1.45fr 1fr', gap: '14px', alignItems: 'start' }}>
        {/* Columna izquierda: Cliente + Buscador + Carrito */}
        <div style={{ display: 'flex', flexDirection: 'column', gap: '12px' }}>
          {/* Cliente Fiscal */}
          <div style={{ background: C.panel, border: '1px solid ' + C.border, borderRadius: '10px', padding: '12px' }}>
            <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', gap: '8px', marginBottom: '8px' }}>
              <span style={{ fontSize: '0.82rem', fontWeight: 'bold', color: C.azul }}>👤 Cliente Fiscal</span>
              <button type="button" onClick={() => setModalCliente(true)} style={bEstilo(C.verde)}>+ Nuevo Cliente</button>
            </div>
            <div style={{ display: 'flex', gap: '8px' }}>
              <select
                value={clienteFiscal && !esClienteEventual(clienteFiscal) ? clienteFiscal.id : ''}
                onChange={(e) => setClienteFiscal(clientesSeleccionables.find((c) => Number(c.id) === Number(e.target.value)) || null)}
                style={{ ...inputEstilo, flex: 1 }}
              >
                <option value="">
                  {modoEmision === 'DIGITAL' ? '— Seleccione cliente con RIF/CI y Correo/Dirección —' : 'CLIENTE EVENTUAL (V-00000000-0)'}
                </option>
                {clientesSeleccionables.map((c) => (
                  <option key={c.id} value={c.id}>
                    {formatearDocumentoVisual(c.rif, c.tipoIdentificacion)} · {c.nombre} {c.email ? `(${c.email})` : ''}
                  </option>
                ))}
              </select>
            </div>
            {clienteFiscal && !esClienteEventual(clienteFiscal) ? (
              <div style={{ fontSize: '0.74rem', color: C.mute, marginTop: '6px' }}>
                📍 {clienteFiscal.direccion || 'Sin dirección'} · 📞 {clienteFiscal.telefono || 'S/T'} · ✉️ {clienteFiscal.email || 'Sin correo'}
              </div>
            ) : modoEmision !== 'DIGITAL' ? (
              <div style={{ fontSize: '0.74rem', color: C.mute, marginTop: '6px' }}>
                🧾 Facturando por defecto a: <b style={{ color: C.text }}>CLIENTE EVENTUAL (V-00000000-0)</b> (Contado sin datos fiscales)
              </div>
            ) : null}
          </div>

          {/* Buscador + Tabla carrito */}
          <div style={{ background: C.panel, border: '1px solid ' + C.border, borderRadius: '10px', padding: '12px' }}>
            <div style={{ position: 'relative', marginBottom: '10px' }}>
              <input
                ref={buscadorRef}
                value={busquedaItems}
                onFocus={() => {
                  if (skipFocusOpenRef.current) { skipFocusOpenRef.current = false; return; }
                  setMostrarResultados(true);
                }}
                onChange={(e) => { setBusquedaItems(e.target.value); setMostrarResultados(true); setIndiceSel(0); }}
                onKeyDown={(e) => {
                  if (e.key === 'ArrowDown') {
                    e.preventDefault();
                    setMostrarResultados(true);
                    setIndiceSel((p) => Math.min(resultadosBusqueda.length - 1, p + 1));
                  } else if (e.key === 'ArrowUp') {
                    e.preventDefault();
                    setIndiceSel((p) => Math.max(0, p - 1));
                  } else if (e.key === 'Enter' && (resultadosBusqueda.length > 0 || busquedaItems.trim())) {
                    e.preventDefault();
                    const q = busquedaItems.trim().toLowerCase();
                    const exacto = q
                      ? opcionesCatalogo.find((o) =>
                          String(o.codigoBarras || '').trim().toLowerCase() === q
                          || String(o.codigoProd || '').trim().toLowerCase() === q
                        )
                      : null;
                    const elegido = exacto || resultadosBusqueda[Math.max(0, indiceSel)];
                    if (elegido) agregarAlCarrito(elegido);
                  } else if (e.key === 'Escape') {
                    setMostrarResultados(false);
                  }
                }}
                placeholder="🔍 Buscar producto o servicio por código, barras o nombre (F2)…"
                style={{ ...inputEstilo, width: '100%' }}
              />
              {mostrarResultados && resultadosBusqueda.length > 0 && (
                <div style={{ position: 'absolute', top: 'calc(100% + 4px)', left: 0, right: 0, zIndex: 60, maxHeight: '280px', overflowY: 'auto', background: '#0f172a', border: '1px solid #3b82f6', borderRadius: '8px' }}>
                  {resultadosBusqueda.map((op, i) => {
                    const resPre = resolverPrecioPorNivel(op, nivelPrecioFactura);
                    const pvpRes = calcularPvpLinea(resPre.precioBase, op.porcentajeIva, tasaEfectiva);
                    return (
                      <div
                        key={op.key}
                        onMouseDown={() => agregarAlCarrito(op)}
                        style={{
                          padding: '8px 10px', cursor: 'pointer', display: 'flex', justifyContent: 'space-between', alignItems: 'center',
                          background: i === indiceSel ? '#1e3a8a' : 'transparent', borderBottom: '1px solid ' + C.border, fontSize: '0.8rem', gap: '8px'
                        }}
                      >
                        <span>
                          <b>[{op.codigoProd}] {op.descripcion}</b> · <span style={{ color: C.mute }}>{op.unidad}</span>
                          {op.controlaInventario && (
                            <span style={{ color: num(op.stockActual) <= 0 ? (permitirFacturarSinStock ? '#fde68a' : C.rojo) : C.ambar, marginLeft: '6px' }}>
                              Stock: {op.stockActual}{num(op.stockActual) <= 0 && permitirFacturarSinStock ? ' (permitido)' : ''}
                            </span>
                          )}
                        </span>
                        <span style={{ color: C.verde, fontWeight: 'bold', whiteSpace: 'nowrap' }}>
                          {fmtBs(pvpRes.pvpBs)} Bs. · ${fmt2(pvpRes.pvpUsd)}{' '}
                          <span style={{ color: C.mute, fontWeight: 'normal', fontSize: '0.73rem' }}>
                            ({pvpRes.pct > 0 ? `IVA ${pvpRes.pct}% incl.` : 'Exento'})
                          </span>
                        </span>
                      </div>
                    );
                  })}
                </div>
              )}
            </div>

            {/* Selector de Nivel de Precio de toda la Factura */}
            <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', flexWrap: 'wrap', gap: '8px', marginBottom: '8px', padding: '7px 10px', background: C.panel2, borderRadius: '8px', border: '1px solid ' + C.border }}>
              <div style={{ display: 'flex', alignItems: 'center', gap: '6px', flexWrap: 'wrap' }}>
                <span style={{ fontSize: '0.76rem', color: C.mute, fontWeight: 'bold' }}>Tarifa factura:</span>
                {[1, 2, 3].map((niv) => {
                  const activo = nivelPrecioFactura === niv;
                  const llevaCandado = niv > 1 && !esSupervisor;
                  return (
                    <button
                      key={niv}
                      type="button"
                      onClick={() => solicitarCambioNivelFactura(niv)}
                      style={{
                        background: activo ? (niv === 1 ? '#059669' : '#d97706') : '#1e293b',
                        color: '#fff', border: '1px solid ' + (activo ? '#fbbf24' : C.border),
                        borderRadius: '6px', padding: '4px 10px', cursor: 'pointer', fontSize: '0.75rem', fontWeight: 'bold'
                      }}
                    >
                      Nivel {niv} (P{niv}){llevaCandado ? ' 🔒' : ''}
                    </button>
                  );
                })}
                {autorizacionFactura && (
                  <span style={{ background: '#451a03', border: '1px solid #f59e0b', color: '#fde68a', padding: '2px 8px', borderRadius: '999px', fontSize: '0.72rem', fontWeight: 'bold' }}>
                    🔓 Factura en Nivel {autorizacionFactura.nivel} (Aut: {autorizacionFactura.supervisorUsername})
                  </span>
                )}
              </div>
              {carrito.length > 0 && (
                <button type="button" onClick={vaciarCarrito} style={{ background: '#334155', color: '#fecaca', border: 'none', borderRadius: '6px', padding: '4px 9px', cursor: 'pointer', fontSize: '0.73rem', fontWeight: 'bold' }}>
                  🗑️ Vaciar
                </button>
              )}
            </div>

            <div style={{ display: 'flex', flexDirection: 'column', gap: '8px' }}>
              {carrito.length === 0 ? (
                <div style={{ padding: '24px', textAlign: 'center', color: C.dim, border: '1px dashed ' + C.border, borderRadius: '8px', fontSize: '0.82rem' }}>
                  Carrito vacío. Pulse F2 para buscar ítems o F4 para consultar precios.
                </div>
              ) : carrito.map((l, idx) => {
                const pvpU = calcularPvpLinea(l.precioMonedaBase, l.porcentajeIva, tasaEfectiva);
                const lineaCalc = loteCalculado.lineas?.[idx];
                const pUnitBs = lineaCalc ? lineaCalc.pUnitBs : pvpU.baseBs;
                const pUnitUsd = round2(lineaCalc ? lineaCalc.precioBase4 : num(l.precioMonedaBase));
                const subLineaBs = lineaCalc ? lineaCalc.subBs : round2(pUnitBs * num(l.cantidad));
                const subLineaUsd = lineaCalc ? lineaCalc.subUsd : round2(num(l.precioMonedaBase) * num(l.cantidad));
                const totalProdBase = qtyBaseEnCarrito(l.codigoProd);
                const excedeStock = Boolean(l.controlaInventario) && totalProdBase > num(l.stockActual) + 0.0001;
                const etiquetaNiv = l.nivelPrecio === 'MANUAL' ? 'Manual' : `P${l.nivelPrecio || 1}`;
                return (
                  <div
                    key={l.uid}
                    style={{
                      background: C.panel2,
                      border: '1px solid ' + C.border,
                      borderRadius: '8px',
                      padding: '10px 12px',
                      display: 'flex',
                      flexDirection: 'column',
                      gap: '8px'
                    }}
                  >
                    {/* Banda 1: Nombre completo a lo largo de toda la línea + etiquetas + quitar */}
                    <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'flex-start', gap: '10px', borderBottom: '1px solid #1e293b', paddingBottom: '6px' }}>
                      <div style={{ display: 'flex', alignItems: 'center', flexWrap: 'wrap', gap: '6px', flex: 1, minWidth: 0 }}>
                        <span style={{ fontWeight: 'bold', fontSize: '0.9rem', color: '#f8fafc', lineHeight: 1.3 }}>
                          {l.descripcion}
                        </span>
                        <span style={{
                          padding: '1px 7px', borderRadius: '4px', fontSize: '0.68rem', fontWeight: 'bold',
                          background: '#1e293b', border: '1px solid #475569', color: '#cbd5e1', whiteSpace: 'nowrap'
                        }}>
                          {l.unidad}
                        </span>
                        <span style={{
                          padding: '1px 6px', borderRadius: '4px', fontSize: '0.68rem', fontWeight: 'bold', whiteSpace: 'nowrap',
                          background: etiquetaNiv === 'P1' ? '#0f172a' : '#451a03',
                          border: '1px solid ' + (etiquetaNiv === 'P1' ? '#475569' : '#f59e0b'),
                          color: etiquetaNiv === 'P1' ? '#93c5fd' : '#fde68a'
                        }}>
                          {etiquetaNiv}
                        </span>
                        {l.sinPrecioEnNivel && (
                          <span style={{ background: '#312e81', color: '#c7d2fe', padding: '1px 6px', borderRadius: '4px', fontSize: '0.67rem', whiteSpace: 'nowrap' }}>
                            Sin P{nivelPrecioFactura} → P1
                          </span>
                        )}
                        {excedeStock && (
                          <span style={{ background: '#451a03', border: '1px solid #f59e0b', color: '#fde68a', padding: '1px 6px', borderRadius: '4px', fontSize: '0.68rem', whiteSpace: 'nowrap' }}>
                            ⚠️ Sin stock (disp: {num(l.stockActual)})
                          </span>
                        )}
                      </div>
                      <button
                        type="button"
                        onClick={() => quitarLineaCarrito(l.uid)}
                        title="Quitar ítem"
                        style={{ background: 'transparent', border: 'none', color: C.rojo, cursor: 'pointer', fontSize: '0.95rem', padding: '0 4px', lineHeight: 1 }}
                      >
                        ✖
                      </button>
                    </div>

                    {/* Banda 2: Campos numéricos y acciones debajo bien distribuidos */}
                    <div style={{ display: 'grid', gridTemplateColumns: '86px minmax(200px, 1.4fr) 54px minmax(120px, 1fr)', gap: '10px', alignItems: 'center', fontSize: '0.8rem' }}>
                      <div>
                        <div style={{ fontSize: '0.66rem', color: C.mute, textTransform: 'uppercase', marginBottom: '2px' }}>Cant.</div>
                        <input
                          type="number"
                          step="0.01"
                          min="0.01"
                          value={l.cantidad}
                          onChange={(e) => {
                            const val = e.target.value;
                            if (!permitirFacturarSinStock && l.controlaInventario) {
                              const eq = num(l.cantidadEquivalente) || 1;
                              const reqTotal = qtyBaseEnCarrito(l.codigoProd, l.uid) + (num(val) * eq);
                              if (reqTotal > num(l.stockActual) + 0.0001) {
                                alert(`Stock insuficiente para ${l.descripcion}. Disponible: ${l.stockActual}.`);
                                return;
                              }
                            }
                            setCarrito((p) => p.map((x) => (x.uid === l.uid ? { ...x, cantidad: val } : x)));
                          }}
                          style={{ ...inputEstilo, width: '78px', padding: '5px 7px' }}
                        />
                      </div>

                      <div style={{ display: 'flex', alignItems: 'center', gap: '8px' }}>
                        <div style={{ minWidth: 0 }}>
                          <div style={{ fontSize: '0.66rem', color: C.mute, textTransform: 'uppercase' }}>Precio Base (s/IVA)</div>
                          <div style={{ display: 'flex', alignItems: 'baseline', gap: '6px', flexWrap: 'wrap' }}>
                            <span style={{ fontWeight: 'bold', color: C.text, whiteSpace: 'nowrap' }}>{fmtBs(pUnitBs)} Bs.</span>
                            <span style={{ fontSize: '0.73rem', color: C.mute, whiteSpace: 'nowrap' }}>$ {fmt2(pUnitUsd)}</span>
                          </div>
                          <div style={{ fontSize: '0.69rem', color: '#93c5fd', whiteSpace: 'nowrap' }}>
                            PVP c/IVA: {fmtBs(pvpU.pvpBs)} Bs. ($ {fmt2(pvpU.pvpUsd)})
                          </div>
                        </div>
                        <button
                          type="button"
                          onClick={() => setModalAutorizacion({ modo: 'LINEA_PRECIO', linea: l })}
                          title="Cambiar nivel o precio autorizado"
                          style={{ background: '#334155', color: '#fbbf24', border: '1px solid #475569', borderRadius: '6px', padding: '5px 8px', cursor: 'pointer', fontSize: '0.75rem', fontWeight: 'bold', flexShrink: 0 }}
                        >
                          {esSupervisor ? '✏️' : '🔐'}
                        </button>
                      </div>

                      <div style={{ textAlign: 'center' }}>
                        <div style={{ fontSize: '0.66rem', color: C.mute, textTransform: 'uppercase' }}>IVA</div>
                        <div style={{ fontWeight: 'bold', color: C.text }}>{l.porcentajeIva > 0 ? `${l.porcentajeIva}%` : 'E'}</div>
                      </div>

                      <div style={{ textAlign: 'right' }}>
                        <div style={{ fontSize: '0.66rem', color: C.mute, textTransform: 'uppercase' }}>Subtotal (s/IVA)</div>
                        <div style={{ fontWeight: 'bold', fontSize: '0.92rem', color: C.verde, whiteSpace: 'nowrap' }}>{fmtBs(subLineaBs)} Bs.</div>
                        <div style={{ fontSize: '0.74rem', color: C.mute, whiteSpace: 'nowrap' }}>$ {fmt2(subLineaUsd)}</div>
                      </div>
                    </div>
                  </div>
                );
              })}
            </div>
          </div>
        </div>

        {/* Columna derecha: Totales + Condición + Pagos + Emisión */}
        <div style={{ background: C.panel, border: '1px solid ' + C.border, borderRadius: '10px', padding: '14px', display: 'flex', flexDirection: 'column', gap: '10px' }}>
          <div style={{ background: C.panel2, borderRadius: '8px', padding: '10px', border: '1px solid ' + C.border }}>
            <div style={{ display: 'flex', justifyContent: 'space-between', fontSize: '0.82rem', color: C.mute }}>
              <span>SubTotal Bs. / Ref. USD:</span>
              <span>{fmtBs(loteCalculado.subtotalExt)} Bs. ($ {fmt2(loteCalculado.subtotalBase)})</span>
            </div>
            <div style={{ display: 'flex', justifyContent: 'space-between', fontSize: '0.82rem', color: C.mute }}>
              <span>IVA Bs. / Ref. USD:</span>
              <span>{fmtBs(loteCalculado.ivaExt)} Bs. ($ {fmt2(loteCalculado.ivaBase)})</span>
            </div>
            <div style={{ display: 'flex', justifyContent: 'space-between', fontSize: igtfResumen.montoIgtfUSD > 0 ? '0.86rem' : '1.1rem', fontWeight: 'bold', color: igtfResumen.montoIgtfUSD > 0 ? C.text : C.verde, borderTop: '1px solid ' + C.border, marginTop: '6px', paddingTop: '6px' }}>
              <span>{igtfResumen.montoIgtfUSD > 0 ? 'Total Factura (c/IVA):' : 'TOTAL A PAGAR:'}</span>
              <span>{fmtBs(totalExt)} Bs. (Ref. $ {fmt2(totalBase)})</span>
            </div>
            {igtfResumen.montoIgtfUSD > 0 && (
              <div style={{ marginTop: '6px', paddingTop: '6px', borderTop: '1px dashed ' + C.border, display: 'flex', flexDirection: 'column', gap: '3px', fontSize: '0.78rem' }}>
                <div style={{ display: 'flex', justifyContent: 'space-between', color: C.mute }}>
                  <span>Base IGTF (3%):</span>
                  <span>{fmtBs(igtfResumen.baseIgtfBs)} Bs. ($ {fmt2(igtfResumen.baseIgtfUSD)})</span>
                </div>
                <div style={{ display: 'flex', justifyContent: 'space-between', color: C.ambar, fontWeight: 'bold' }}>
                  <span>IGTF Percibido (3%):</span>
                  <span>{fmtBs(igtfResumen.montoIgtfBs)} Bs. ($ {fmt2(igtfResumen.montoIgtfUSD)})</span>
                </div>
                <div style={{ display: 'flex', justifyContent: 'space-between', fontSize: '1.05rem', fontWeight: 'bold', color: C.verde, borderTop: '1px solid ' + C.border, paddingTop: '4px' }}>
                  <span>Total a Pagar (incl. IGTF):</span>
                  <span>{fmtBs(totalAPagarBs)} Bs. ($ {fmt2(totalAPagarUSD)})</span>
                </div>
              </div>
            )}
            {esContribuyenteEspecial(empresaActiva?.tipoContribuyente) && igtfResumen.pagosDivisasUSD > 0 && (
              <label style={{ display: 'flex', alignItems: 'center', gap: '6px', marginTop: '6px', paddingTop: '5px', borderTop: '1px solid ' + C.border, fontSize: '0.74rem', color: exonerarIgtf ? C.ambar : C.mute, cursor: 'pointer' }}>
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

          <div style={{ display: 'grid', gridTemplateColumns: habilitarCashea ? 'repeat(4, 1fr)' : 'repeat(3, 1fr)', gap: '6px' }}>
            <button type="button" onClick={() => { setCondicion('contado'); setCasheaSinInicial(false); }} style={bEstilo(condicion === 'contado' ? C.verde : '#475569')}>Contado</button>
            {habilitarCashea && (
              <button type="button" onClick={() => { setCondicion('mixto'); setFinanciadorTipo('CASHEA'); }} style={bEstilo(esCashea ? C.morado : '#475569')}>🟣 Cashea</button>
            )}
            <button type="button" onClick={() => { setCondicion('mixto'); setFinanciadorTipo('PACIENTE'); setCasheaSinInicial(false); }} style={bEstilo(esMixto && !esCashea ? C.ambar : '#475569')}>Mixto</button>
            <button type="button" onClick={() => { setCondicion('credito'); setCasheaSinInicial(false); }} style={bEstilo(esCredito ? C.azul : '#475569')}>Crédito</button>
          </div>

          {esCashea && (
            <div style={{ background: '#1e1b4b', border: '1px solid #7c3aed', borderRadius: '8px', padding: '8px', display: 'flex', flexDirection: 'column', gap: '6px', fontSize: '0.78rem' }}>
              <input value={numeroOrdenCashea} onChange={(e) => setNumeroOrdenCashea(e.target.value)} placeholder="N° Orden Cashea *" style={inputEstilo} />
              {planesCashea.length > 0 && (
                <select value={planCasheaId} onChange={(e) => setPlanCasheaId(e.target.value)} style={inputEstilo}>
                  {planesCashea.map((p) => <option key={p.id} value={p.id}>{p.nombre} ({p.porcentajeInicial}% inicial)</option>)}
                </select>
              )}
              <label style={{ display: 'flex', gap: '6px', alignItems: 'center', cursor: 'pointer' }}>
                <input type="checkbox" checked={casheaSinInicial} onChange={(e) => setCasheaSinInicial(e.target.checked)} />
                <span>Convenio Cashea sin inicial (0%)</span>
              </label>
              {!sinInicialCashea && totalBase > 0 && (
                <div style={{ fontSize: '0.72rem', color: C.mute }}>
                  Cuota inicial sugerida ({pctInicialCashea}%): <b>${fmt2(montoInicialSugeridoCasheaUSD)} USD</b> · Financiado: <b style={{ color: C.morado }}>${fmt2(saldoFinanciadoMixtoUSD)} USD</b>
                </div>
              )}
              {hayDiscrepanciaInicialCashea && (
                <div style={{ background: '#451a03', border: '1px solid ' + C.ambar, borderRadius: '6px', padding: '5px 8px', fontSize: '0.72rem', color: '#fde68a', fontWeight: 'bold' }}>
                  ⚠️ La inicial cobrada (${fmt2(pagadoNetoFacturaUSD)}) difiere del {num(pctInicialCashea)}% del plan (${fmt2(montoInicialSugeridoCasheaUSD)}). Confirme en la app Cashea que el monto financiado sea exactamente ${fmt2(saldoFinanciadoMixtoUSD)} antes de emitir.
                </div>
              )}
            </div>
          )}

          {!esCredito && !sinInicialCashea && (
            <div style={{ display: 'flex', flexDirection: 'column', gap: '6px' }}>
              <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', fontSize: '0.78rem' }}>
                <b>Formas de Pago Recibidas</b>
                <button type="button" onClick={() => setPagosLista((p) => [...p, crearFilaPago(metodoDefecto, '')])} style={bEstilo(C.azul)}>+ Pago</button>
              </div>
              {pagosLista.map((p) => {
                const meta = infoMetodo(p.metodoPago, metodosActivos);
                const aplicarExactoFila = () => {
                  if (totalBase <= 0) return;
                  const otrasFilas = pagosLista.filter((x) => x.uid !== p.uid && num(x.monto) > 0);
                  const otrosUsd = round2(otrasFilas.reduce((s, r) => {
                    const m = num(r.monto);
                    return s + (esMetodoUSD(r.metodoPago) ? m : (tasaEfectiva > 0 ? m / tasaEfectiva : 0));
                  }, 0) + totalAnticiposUSD);
                  const otrosBs = round2(otrasFilas.reduce((s, r) => {
                    const m = num(r.monto);
                    return s + (esMetodoUSD(r.metodoPago) ? round2(m * tasaEfectiva) : m);
                  }, 0) + totalAnticiposBs);
                  const remFactura = Math.max(0, round2(totalBase - otrosUsd));
                  const conActual = esMetodoUSD(p.metodoPago)
                    ? [...otrasFilas, { metodoPago: p.metodoPago, monto: remFactura }]
                    : otrasFilas;
                  const resIgtf = calcularIgtf({
                    tipoContribuyente: empresaActiva?.tipoContribuyente,
                    exonerarIgtf,
                    totalConIvaUSD: totalBase,
                    totalConIvaBs: totalExt,
                    tasa: tasaEfectiva,
                    pagos: conActual,
                    anticiposUSD: totalAnticiposUSD
                  });

                  let valExacto = null;
                  if (!esMetodoUSD(p.metodoPago)) {
                    const faltanteBs = round2(Math.max(0, resIgtf.totalAPagarBs - otrosBs));
                    if (faltanteBs <= 0) return;
                    valExacto = String(faltanteBs.toFixed(2));
                  } else {
                    const hayOtrasVes = otrasFilas.some((r) => !esMetodoUSD(r.metodoPago));
                    const faltanteUsd = hayOtrasVes
                      ? round2(Math.max(0, resIgtf.totalAPagarBs - otrosBs) / (tasaEfectiva > 0 ? tasaEfectiva : 1))
                      : round2(Math.max(0, resIgtf.totalAPagarUSD - otrosUsd));
                    if (faltanteUsd <= 0) return;
                    valExacto = String(faltanteUsd.toFixed(2));
                  }
                  setPagosLista((arr) => arr.map((x) => (x.uid === p.uid ? { ...x, monto: valExacto } : x)));
                };
                return (
                  <div key={p.uid} style={{ display: 'grid', gridTemplateColumns: '1.1fr 0.85fr auto auto', gap: '6px', alignItems: 'center' }}>
                    <select value={p.metodoPago} onChange={(e) => setPagosLista((arr) => arr.map((x) => (x.uid === p.uid ? { ...x, metodoPago: e.target.value, cuentaBancariaId: '', referencia: '' } : x)))} style={{ ...inputEstilo, fontSize: '0.76rem' }}>
                      {(metodosActivos.length > 0 ? metodosActivos : METODOS_LISTA).map((m) => <option key={m.codigo} value={m.codigo}>{m.label}</option>)}
                    </select>
                    <input type="number" step="0.01" placeholder={meta.moneda} value={p.monto} onChange={(e) => setPagosLista((arr) => arr.map((x) => (x.uid === p.uid ? { ...x, monto: e.target.value } : x)))} style={inputEstilo} />
                    <button
                      type="button"
                      onClick={aplicarExactoFila}
                      title={`Rellenar saldo restante exacto en ${meta.moneda}`}
                      style={{ background: '#0f766e', color: '#fff', border: 'none', borderRadius: '5px', padding: '6px 8px', cursor: 'pointer', fontSize: '0.72rem', fontWeight: 'bold', whiteSpace: 'nowrap' }}
                    >
                      = Exacto
                    </button>
                    <button type="button" onClick={() => setPagosLista((arr) => (arr.length > 1 ? arr.filter((x) => x.uid !== p.uid) : arr))} style={{ background: 'transparent', border: 'none', color: C.rojo, cursor: 'pointer' }}>✖</button>
                    {meta.requiereBanco && (
                      <select value={p.cuentaBancariaId} onChange={(e) => setPagosLista((arr) => arr.map((x) => (x.uid === p.uid ? { ...x, cuentaBancariaId: e.target.value } : x)))} style={{ ...inputEstilo, gridColumn: '1 / 4', fontSize: '0.74rem' }}>
                        <option value="">Seleccione banco destino *</option>
                        {cuentasBancarias.map((b) => <option key={b.id} value={b.id}>{b.banco} · {b.numeroCuenta}</option>)}
                      </select>
                    )}
                    {meta.requiereRef && (
                      <input placeholder="N° Referencia *" value={p.referencia} onChange={(e) => setPagosLista((arr) => arr.map((x) => (x.uid === p.uid ? { ...x, referencia: e.target.value } : x)))} style={{ ...inputEstilo, gridColumn: '1 / 4', fontSize: '0.74rem' }} />
                    )}
                  </div>
                );
              })}

              {anticiposDisponibles.length > 0 && (
                <div style={{ fontSize: '0.74rem', background: C.panel2, padding: '6px', borderRadius: '6px' }}>
                  Anticipos disponibles: {anticiposDisponibles.map((a) => (
                    <button key={a.id} type="button" onClick={() => setAnticiposAplicados((prev) => prev.some((x) => x.anticipoPacienteId === a.id) ? prev : [...prev, { anticipoPacienteId: a.id, montoUSD: a.saldoDisponibleUSD, montoVES: a.saldoDisponibleVES }])} style={{ ...bEstilo(C.morado), marginLeft: '6px', padding: '2px 6px', fontSize: '0.72rem' }}>
                      Aplicar ANT-{a.id} (${fmt2(a.saldoDisponibleUSD)})
                    </button>
                  ))}
                </div>
              )}

              {esSupervisor && (
                <div style={{ fontSize: '0.78rem', display: 'flex', justifyContent: 'space-between', color: C.mute }}>
                  <span>Caja Puente:</span>
                  <select value={cuentaCajaId} onChange={(e) => setCuentaCajaId(e.target.value)} style={{ ...inputEstilo, width: '65%', padding: '4px' }}>
                    {cuentasCaja.length === 0 && <option value="">— Usar cuenta por defecto (SISTEMA) —</option>}
                    {cuentasCaja.map((c) => <option key={c.id} value={c.id}>{c.codigoCuenta} - {c.nombreCuenta}</option>)}
                  </select>
                </div>
              )}

              {carrito.length > 0 && (() => {
                let esExacto = false;
                let diffBs = 0;
                let diffUsd = 0;

                if (sinPagos) {
                  diffBs = -totalAPagarBs;
                  diffUsd = -totalAPagarUSD;
                } else if (hayPagoVES) {
                  diffBs = round2(totalPagadoBs - totalAPagarBs);
                  esExacto = Math.abs(diffBs) <= 0.01;
                  diffUsd = esExacto
                    ? 0
                    : round2(diffBs / (tasaEfectiva > 0 ? tasaEfectiva : 1));
                } else {
                  diffUsd = round2(totalPagadoBase - totalAPagarUSD);
                  esExacto = Math.abs(diffUsd) <= 0.005;
                  diffBs = esExacto ? 0 : round2(diffUsd * tasaEfectiva);
                }

                if (esExacto) {
                  return (
                    <div style={{ background: '#052e16', border: '1px solid #10b981', borderRadius: '8px', padding: '7px 10px', textAlign: 'center', fontWeight: 'bold', fontSize: '0.86rem', color: '#34d399' }}>
                      ✅ Pago exacto ({fmtBs(totalAPagarBs)} Bs. · $ {fmt2(totalAPagarUSD)} USD)
                    </div>
                  );
                }
                if (diffBs < -0.01 || (!hayPagoVES && diffUsd < -0.005)) {
                  return (
                    <div style={{ background: '#451a03', border: '1px solid #f59e0b', borderRadius: '8px', padding: '8px 10px', display: 'flex', justifyContent: 'space-between', alignItems: 'center' }}>
                      <span style={{ fontSize: '0.82rem', fontWeight: 'bold', color: '#fde68a' }}>⏳ Falta por cobrar:</span>
                      <div style={{ textAlign: 'right' }}>
                        <div style={{ fontSize: '1.02rem', fontWeight: '900', color: '#fbbf24' }}>{fmtBs(Math.abs(diffBs))} Bs.</div>
                        <div style={{ fontSize: '0.76rem', color: '#fde68a' }}>$ {fmt2(Math.abs(diffUsd))} USD</div>
                      </div>
                    </div>
                  );
                }
                return (
                  <div style={{ background: '#052e16', border: '1px solid #10b981', borderRadius: '8px', padding: '8px 10px', display: 'flex', justifyContent: 'space-between', alignItems: 'center' }}>
                    <span style={{ fontSize: '0.82rem', fontWeight: 'bold', color: '#a7f3d0' }}>💵 Vuelto a entregar:</span>
                    <div style={{ textAlign: 'right' }}>
                      <div style={{ fontSize: '1.05rem', fontWeight: '900', color: '#34d399' }}>{fmtBs(diffBs)} Bs.</div>
                      <div style={{ fontSize: '0.76rem', color: '#a7f3d0' }}>$ {fmt2(diffUsd)} USD</div>
                    </div>
                  </div>
                );
              })()}
            </div>
          )}

          {modoEmision === 'FORMA_LIBRE' && !esMaquinaFiscal && (
            <div style={{ background: C.panel2, borderRadius: '8px', padding: '8px', border: '1px solid ' + C.border, fontSize: '0.78rem', display: 'flex', flexDirection: 'column', gap: '6px' }}>
              <input value={numeroControlInicial} onChange={(e) => setNumeroControlInicial(e.target.value)} placeholder="N° Control preimpreso (ej. 00-000001)" style={inputEstilo} />
              {ultimoControlEmitido && <span style={{ color: C.dim }}>Último emitido: {ultimoControlEmitido}</span>}
              <label style={{ display: 'flex', gap: '6px', alignItems: 'center', cursor: 'pointer' }}>
                <input type="checkbox" checked={controlConfirmado} onChange={(e) => setControlConfirmado(e.target.checked)} />
                <span>Confirmo alineación de hoja preimpresa Forma Libre</span>
              </label>
            </div>
          )}

          <button type="button" onClick={finalizarVenta} disabled={enviando} style={{ ...bEstilo(C.verde), padding: '12px', fontSize: '0.95rem' }}>
            {enviando ? '⏳ Emitiendo…' : '✅ Finalizar Venta (F10)'}
          </button>
        </div>
      </div>

      {/* Modal Alta Rápida Cliente */}
      {modalCliente && (
        <div style={{ position: 'fixed', inset: 0, background: 'rgba(0,0,0,0.6)', display: 'flex', alignItems: 'center', justifyContent: 'center', zIndex: 200 }}>
          <div style={{ background: C.panel, border: '1px solid ' + C.border, borderRadius: '12px', padding: '20px', width: '420px', maxWidth: '95vw' }}>
            <h3 style={{ margin: '0 0 12px 0', color: C.azul }}>➕ Nuevo Cliente Fiscal</h3>
            <label style={{ fontSize: '0.72rem', color: C.mute }}>Nombre / Razón Social *</label>
            <input value={clienteNuevo.nombre} onChange={(e) => setClienteNuevo({ ...clienteNuevo, nombre: e.target.value.toUpperCase() })} style={{ ...inputEstilo, width: '100%', marginBottom: '10px' }} />
            <div style={{ marginBottom: '10px' }}>
              <InputIdentificacionFiscal
                label="RIF / Cédula (CI) *"
                value={clienteNuevo.rif}
                tipoIdentificacion={clienteNuevo.tipoIdentificacion}
                permitirSoloCedula={true}
                permitirClienteEventual={modoEmision !== 'DIGITAL'}
                tema="dark"
                onChange={(res) => setClienteNuevo((prev) => ({
                  ...prev,
                  rif: res.valido ? res.canonico : res.rawCanonicoParcial,
                  tipoIdentificacion: res.tipoIdentificacion
                }))}
              />
            </div>
            <label style={{ fontSize: '0.72rem', color: C.mute }}>Dirección Fiscal (máx. 255) {modoEmision === 'DIGITAL' ? '*' : ''}</label>
            <input maxLength={255} value={clienteNuevo.direccion} onChange={(e) => setClienteNuevo({ ...clienteNuevo, direccion: e.target.value.toUpperCase() })} style={{ ...inputEstilo, width: '100%', marginBottom: '10px' }} />
            <label style={{ fontSize: '0.72rem', color: C.mute }}>Teléfono</label>
            <input value={clienteNuevo.telefono} onChange={(e) => setClienteNuevo({ ...clienteNuevo, telefono: e.target.value })} style={{ ...inputEstilo, width: '100%', marginBottom: '10px' }} />
            <label style={{ fontSize: '0.72rem', color: C.mute }}>Correo Electrónico {modoEmision === 'DIGITAL' ? '(Factura Digital)' : ''}</label>
            <input type="email" value={clienteNuevo.email} onChange={(e) => setClienteNuevo({ ...clienteNuevo, email: e.target.value })} style={{ ...inputEstilo, width: '100%', marginBottom: '14px' }} placeholder="cliente@correo.com" />
            <div style={{ display: 'flex', gap: '8px', justifyContent: 'flex-end' }}>
              <button type="button" onClick={() => setModalCliente(false)} style={bEstilo('#475569')}>Cancelar</button>
              <button type="button" onClick={altaCliente} disabled={guardandoCliente} style={bEstilo(C.verde)}>{guardandoCliente ? 'Guardando…' : 'Guardar'}</button>
            </div>
          </div>
        </div>
      )}

      {/* Modal Cuentas en Espera */}
      {mostrarEspera && (
        <div style={{ position: 'fixed', inset: 0, background: 'rgba(0,0,0,0.65)', display: 'flex', alignItems: 'center', justifyContent: 'center', zIndex: 220 }}>
          <div style={{ background: C.panel, border: '1px solid ' + C.border, borderRadius: '12px', padding: '18px', width: '620px', maxWidth: '95vw', maxHeight: '80vh', overflowY: 'auto' }}>
            <h3 style={{ margin: '0 0 10px 0', color: C.morado }}>🕒 Cuentas en Espera</h3>
            {pedidosEspera.length === 0 ? <div style={{ color: C.mute }}>No hay cuentas en espera.</div> : pedidosEspera.map((p) => (
              <div key={p.id} style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', padding: '8px', borderBottom: '1px solid ' + C.border }}>
                <span><b>#{p.id}</b> · {p.clienteNombre} · ${fmt2(p.montoTotalUSD)} ({p.cantidadLineas} ítems)</span>
                <button type="button" disabled={cargandoPedidoId === p.id} onClick={() => cargarPedido(p.id)} style={bEstilo(C.azul)}>Cargar</button>
              </div>
            ))}
            <button type="button" onClick={() => setMostrarEspera(false)} style={{ ...bEstilo('#475569'), width: '100%', marginTop: '12px' }}>Cerrar</button>
          </div>
        </div>
      )}

      {/* Modal Historial POS */}
      {mostrarHistorial && (
        <div style={{ position: 'fixed', inset: 0, background: 'rgba(0,0,0,0.68)', display: 'flex', alignItems: 'center', justifyContent: 'center', zIndex: 225 }}>
          <div style={{ background: C.panel, border: '1px solid ' + C.border, borderRadius: '12px', padding: '20px', width: '860px', maxWidth: '96vw', maxHeight: '86vh', display: 'flex', flexDirection: 'column', gap: '10px' }}>
            <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center' }}>
              <h3 style={{ margin: 0, color: C.azul }}>📜 Historial POS Comercial</h3>
              <input value={busqHistorial} onChange={(e) => setBusqHistorial(e.target.value)} placeholder="Buscar factura, control o cliente…" style={{ ...inputEstilo, width: '280px' }} />
            </div>
            <div style={{ overflowY: 'auto', flex: 1 }}>
              {cargandoHistorial ? <div style={{ textAlign: 'center', padding: '24px' }}>⏳ Cargando…</div> : (
                <table style={{ width: '100%', borderCollapse: 'collapse', fontSize: '0.76rem' }}>
                  <thead>
                    <tr style={{ color: C.mute, textAlign: 'left', borderBottom: '1px solid ' + C.border }}>
                      <th style={{ padding: '6px' }}>Tipo</th>
                      <th style={{ padding: '6px' }}>N° Doc</th>
                      <th style={{ padding: '6px' }}>Control</th>
                      <th style={{ padding: '6px' }}>Cliente</th>
                      <th style={{ padding: '6px', textAlign: 'right' }}>Total Bs.</th>
                      <th style={{ padding: '6px', textAlign: 'center' }}>Acciones</th>
                    </tr>
                  </thead>
                  <tbody>
                    {ventasHistorial
                      .filter((v) => !busqHistorial.trim() || `${v.numeroFactura} ${v.numeroControl} ${v.cliente?.nombre}`.toLowerCase().includes(busqHistorial.toLowerCase()))
                      .slice(0, 80)
                      .map((v) => {
                        const vid = v.id ?? v.ventaId;
                        const tipoDoc = String(v.tipoDocumento || 'FAC').toUpperCase();
                        const est = String(v.estadoFiscal || 'EMITIDA').toUpperCase();
                        const esNoFiscalDoc = v.esDocumentoFiscal === false
                          || String(v.formatoEmision || '').toUpperCase() === 'TICKET_NO_FISCAL'
                          || est === 'NO_FISCAL'
                          || est === 'ANULADA_NO_FISCAL';
                        const esDig = !esNoFiscalDoc && String(v.formatoEmision || '').toUpperCase() === 'DIGITAL';
                        const estDig = String(v.estadoTimbradoDigital || (esDig ? 'PENDIENTE' : 'NO_APLICA')).toUpperCase();
                        const badgeDig = badgeEstadoDigital(estDig);
                        const timbradaDig = !esDig || estDig === 'TIMBRADO';
                        return (
                          <tr key={vid} style={{ borderBottom: '1px solid ' + C.border }}>
                            <td style={{ padding: '6px' }}>
                              <b>{tipoDoc}</b> ({est})
                              {esDig && (
                                <span style={{ marginLeft: '5px', background: badgeDig.bg, color: badgeDig.color, padding: '2px 5px', borderRadius: '4px', fontSize: '0.64rem', fontWeight: 'bold' }}>
                                  {badgeDig.texto}
                                </span>
                              )}
                            </td>
                            <td style={{ padding: '6px' }}>
                              {v.numeroFactura}
                              {esDig && !timbradaDig && v.mensajeTimbradoDigital && (
                                <div style={{ fontSize: '0.66rem', color: estDig === 'RECHAZADO' ? C.rojo : C.ambar }}>{v.mensajeTimbradoDigital}</div>
                              )}
                            </td>
                            <td style={{ padding: '6px' }}>{v.numeroControl || (esNoFiscalDoc ? 'NO FISCAL' : (String(v.formatoEmision || '').toUpperCase() === 'MAQUINA_FISCAL' ? 'MAQ. FISCAL' : (esDig ? 'PENDIENTE' : 'DIGITAL')))}</td>
                            <td style={{ padding: '6px' }}>
                              {v.cliente?.nombre}
                              {v.estadoCorreoDigital && <div style={{ fontSize: '0.65rem', color: C.azul }}>✉️ {v.estadoCorreoDigital}</div>}
                            </td>
                            <td style={{ padding: '6px', textAlign: 'right' }}>{fmtBs(v.totalMonedaExt)} Bs.</td>
                            <td style={{ padding: '6px', textAlign: 'center', display: 'flex', gap: '4px', justifyContent: 'center' }}>
                              {esNoFiscalDoc ? (
                                <>
                                  <button
                                    type="button"
                                    onClick={() => imprimirNotaEntregaCartaNoFiscal({ venta: v, empresa: empresaActivaEfectiva, cliente: v.cliente, items: v.detalles, pagos: v.pagos })}
                                    style={{ ...bEstilo('#2563eb'), color: '#fff', padding: '3px 7px', fontSize: '0.72rem' }}
                                    title="Imprimir Nota de Entrega — Control Interno (Hoja Blanca Carta)"
                                  >
                                    📄 Carta
                                  </button>
                                  <button
                                    type="button"
                                    onClick={() => descargarPdfNotaEntregaCartaNoFiscal({ venta: v, empresa: empresaActivaEfectiva, cliente: v.cliente, items: v.detalles, pagos: v.pagos })}
                                    style={{ ...bEstilo('#0f766e'), color: '#fff', padding: '3px 7px', fontSize: '0.72rem' }}
                                    title="Descargar PDF Nota de Entrega — Control Interno (Carta)"
                                  >
                                    📥 PDF
                                  </button>
                                  <button
                                    type="button"
                                    onClick={() => imprimirTicketNoFiscal80mm({ venta: v, empresa: empresaActivaEfectiva, cliente: v.cliente, items: v.detalles, pagos: v.pagos })}
                                    style={{ ...bEstilo(C.ambar), padding: '3px 7px', fontSize: '0.72rem' }}
                                    title="Reimprimir Ticket No Fiscal (80 mm)"
                                  >
                                    🧾 80mm
                                  </button>
                                </>
                              ) : timbradaDig ? (
                                <button type="button" onClick={() => obtenerYImprimirDocumentoClinico({ API_URL, headers, empresaId, ventaId: vid, tipo: 'factura', forzarResumen: false }).catch((e) => alert(e.message))} style={{ ...bEstilo(C.azul), padding: '3px 7px', fontSize: '0.72rem' }} title={esDig ? 'PDF oficial TFHKA' : 'Imprimir'}>
                                  {esDig ? '📄 PDF' : '🖨️'}
                                </button>
                              ) : (
                                <button
                                  type="button"
                                  disabled={accionDigitalId === vid}
                                  onClick={async () => {
                                    setAccionDigitalId(vid);
                                    try {
                                      const r = await reintentarTimbradoDigital({ API_URL, headers, empresaId, ventaId: vid });
                                      alert(r.ok ? `Estado: ${r.estadoTimbrado} · Control: ${r.numeroControl || '—'}\n${r.mensaje || ''}` : r.message);
                                      await abrirHistorialPOS();
                                    } finally { setAccionDigitalId(null); }
                                  }}
                                  style={{ ...bEstilo(C.ambar), padding: '3px 7px', fontSize: '0.72rem' }}
                                >
                                  🔄 Reintentar
                                </button>
                              )}
                              {esDig && timbradaDig && (
                                <>
                                  <button type="button" onClick={() => enviarCorreoDigital({ API_URL, headers, empresaId, ventaId: vid, correoDefecto: v.cliente?.email || '' }).then((r) => r && alert(`📧 ${r.mensaje}`)).catch((e) => alert(e.message))} style={{ ...bEstilo('#0284c7'), color: '#fff', padding: '3px 6px', fontSize: '0.72rem' }}>📧</button>
                                  <button type="button" onClick={() => rastrearCorreoDigital({ API_URL, headers, empresaId, ventaId: vid }).then((r) => alert(`🔎 ${r.estadoCorreo}: ${r.mensaje || ''}`)).catch((e) => alert(e.message))} style={{ ...bEstilo('#475569'), color: '#fff', padding: '3px 6px', fontSize: '0.72rem' }}>🔎</button>
                                </>
                              )}
                              {tipoDoc === 'FAC' && !v.isAnulada && (esNoFiscalDoc ? est !== 'ANULADA_NO_FISCAL' : est !== 'ANULADA_FISICA') && (
                                esNoFiscalDoc ? (
                                  <button
                                    type="button"
                                    disabled={anulandoNoFiscalId === vid}
                                    onClick={() => anularTicketNoFiscal(v)}
                                    style={{ ...bEstilo(C.rojo), padding: '3px 7px', fontSize: '0.72rem' }}
                                    title="Anular Ticket No Fiscal directamente (devuelve inventario y reversa caja)"
                                  >
                                    {anulandoNoFiscalId === vid ? '⏳' : '🚫 Anular Ticket No Fiscal'}
                                  </button>
                                ) : (
                                  <>
                                    {est !== 'ANULADA_NC' && <button type="button" onClick={() => setModalNotaAjuste({ modo: 'NC', venta: v })} style={{ ...bEstilo(C.ambar), padding: '3px 7px', fontSize: '0.72rem' }}>➖ NC</button>}
                                    <button type="button" onClick={() => setModalNotaAjuste({ modo: 'ND', venta: v })} style={{ ...bEstilo('#38bdf8'), padding: '3px 7px', fontSize: '0.72rem' }}>➕ ND</button>
                                    {est !== 'ANULADA_NC' && <button type="button" onClick={() => setModalNotaAjuste({ modo: 'ANULAR_FISICA', venta: v })} style={{ ...bEstilo(C.rojo), padding: '3px 7px', fontSize: '0.72rem' }}>🚫</button>}
                                  </>
                                )
                              )}
                            </td>
                          </tr>
                        );
                      })}
                  </tbody>
                </table>
              )}
            </div>
            <button type="button" onClick={() => setMostrarHistorial(false)} style={bEstilo('#475569')}>Cerrar</button>
          </div>
        </div>
      )}

      {modalNotaAjuste && (
        <ModalNotasYAnulacion
          abierto={Boolean(modalNotaAjuste)}
          modo={modalNotaAjuste.modo}
          venta={modalNotaAjuste.venta}
          empresaId={empresaId}
          API_URL={API_URL}
          headers={headers}
          modoEmision={modoEmision}
          empresaActiva={empresaActivaEfectiva}
          numeroControlInicial={numeroControlInicial}
          tasaActualBcv={tasa}
          esSupervisor={esSupervisor}
          productos={productos}
          medicos={[]}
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

      {modalPostNoFiscal && (
        <div style={{ position: 'fixed', inset: 0, background: 'rgba(0,0,0,0.72)', display: 'flex', alignItems: 'center', justifyContent: 'center', zIndex: 230 }}>
          <div style={{ background: C.panel, border: '1px solid #d97706', borderRadius: '12px', padding: '20px', width: '540px', maxWidth: '95vw' }}>
            <h3 style={{ margin: '0 0 8px 0', color: '#fbbf24' }}>
              {modalPostNoFiscal.formatoPapelUsado === 'CARTA'
                ? `📄 Nota de Entrega Registrada · ${modalPostNoFiscal.venta?.numeroFactura}`
                : `🧾 Ticket No Fiscal Registrado · ${modalPostNoFiscal.venta?.numeroFactura}`}
            </h3>
            <div style={{ fontSize: '0.82rem', color: C.mute, marginBottom: '10px', lineHeight: 1.5 }}>
              <div>Cliente: <b style={{ color: C.text }}>{modalPostNoFiscal.cliente?.nombre || 'CLIENTE EVENTUAL'} ({formatearDocumentoVisual(modalPostNoFiscal.cliente?.rif || 'V000000000', modalPostNoFiscal.cliente?.tipoIdentificacion || 'RIF')})</b></div>
              <div>
                Total: <b style={{ color: C.verde }}>{fmtBs(modalPostNoFiscal.venta?.totalAPagarMonedaExt || modalPostNoFiscal.venta?.totalMonedaExt)} Bs.</b>
                {' '}· Ref. USD: <b>${num(modalPostNoFiscal.venta?.totalAPagarMonedaBase || modalPostNoFiscal.venta?.totalMonedaBase).toFixed(2)}</b>
              </div>
              {num(modalPostNoFiscal.vueltoBs) > 0.01 && (
                <div>Vuelto entregado: <b style={{ color: C.ambar }}>{fmtBs(modalPostNoFiscal.vueltoBs)} Bs.</b></div>
              )}
              <div style={{ fontSize: '0.74rem', color: '#fde68a', marginTop: '4px' }}>
                Control interno: descontó inventario y registró caja/contabilidad sin afectar el Libro de Ventas SENIAT.
              </div>
            </div>
            <div style={{ display: 'flex', gap: '8px', flexWrap: 'wrap' }}>
              <button
                type="button"
                onClick={() => imprimirNotaEntregaCartaNoFiscal({
                  venta: modalPostNoFiscal.venta,
                  empresa: empresaActivaEfectiva,
                  cliente: modalPostNoFiscal.cliente,
                  items: modalPostNoFiscal.items,
                  pagos: modalPostNoFiscal.pagos,
                  vueltoBs: modalPostNoFiscal.vueltoBs
                })}
                style={{ ...bEstilo('#2563eb'), color: '#fff', flex: '1 1 180px' }}
              >
                📄 Imprimir Nota de Entrega (Carta)
              </button>
              <button
                type="button"
                onClick={() => descargarPdfNotaEntregaCartaNoFiscal({
                  venta: modalPostNoFiscal.venta,
                  empresa: empresaActivaEfectiva,
                  cliente: modalPostNoFiscal.cliente,
                  items: modalPostNoFiscal.items,
                  pagos: modalPostNoFiscal.pagos,
                  vueltoBs: modalPostNoFiscal.vueltoBs
                })}
                style={{ ...bEstilo('#0f766e'), color: '#fff', flex: '1 1 150px' }}
              >
                📥 Descargar PDF (Carta)
              </button>
              <button
                type="button"
                onClick={() => imprimirTicketNoFiscal80mm({
                  venta: modalPostNoFiscal.venta,
                  empresa: empresaActivaEfectiva,
                  cliente: modalPostNoFiscal.cliente,
                  items: modalPostNoFiscal.items,
                  pagos: modalPostNoFiscal.pagos,
                  vueltoBs: modalPostNoFiscal.vueltoBs
                })}
                style={{ ...bEstilo(C.ambar), flex: '1 1 150px' }}
              >
                🧾 Imprimir Ticket (80 mm)
              </button>
              {estacionLocal?.modoPc === 'CAJA_FISCAL' && (
                <button
                  type="button"
                  disabled={imprimiendoHkaNoFiscal}
                  onClick={async () => {
                    setImprimiendoHkaNoFiscal(true);
                    try {
                      const lineas = construirLineasNoFiscalHka80({
                        venta: modalPostNoFiscal.venta,
                        empresa: empresaActivaEfectiva,
                        cliente: modalPostNoFiscal.cliente,
                        items: modalPostNoFiscal.items,
                        pagos: modalPostNoFiscal.pagos,
                        vueltoBs: modalPostNoFiscal.vueltoBs
                      });
                      await FiscalAgentClient.imprimirNoFiscal(lineas, cfgAgenteDesdeEmpresa(empresaActivaEfectiva, estacionLocal));
                      alert('✅ Ticket no fiscal impreso en rollo HKA80.');
                    } catch (e) {
                      alert(`❌ Error al imprimir en HKA80: ${e?.message || 'No se pudo conectar con Tyted.FiscalAgent'}`);
                    } finally {
                      setImprimiendoHkaNoFiscal(false);
                    }
                  }}
                  style={{ ...bEstilo('#0284c7'), color: '#fff', flex: 1 }}
                >
                  {imprimiendoHkaNoFiscal ? '⏳ Imprimiendo…' : '🧾 Imprimir en rollo HKA80 (No Fiscal)'}
                </button>
              )}
              <button type="button" onClick={() => setModalPostNoFiscal(null)} style={{ ...bEstilo('#475569'), color: '#fff' }}>Cerrar</button>
            </div>
          </div>
        </div>
      )}

      {modalPostDigital && (
        <div style={{ position: 'fixed', inset: 0, background: 'rgba(0,0,0,0.72)', display: 'flex', alignItems: 'center', justifyContent: 'center', zIndex: 230 }}>
          <div style={{ background: C.panel, border: '1px solid ' + (modalPostDigital.estadoTimbradoDigital === 'TIMBRADO' ? C.verde : C.ambar), borderRadius: '12px', padding: '20px', width: '480px', maxWidth: '95vw' }}>
            <h3 style={{ margin: '0 0 8px 0', color: modalPostDigital.estadoTimbradoDigital === 'TIMBRADO' ? C.verde : C.ambar }}>
              {modalPostDigital.estadoTimbradoDigital === 'TIMBRADO'
                ? `✅ Factura Digital Timbrada · N° ${modalPostDigital.numeroFactura}`
                : `⏳ Factura Guardada (${modalPostDigital.estadoTimbradoDigital || 'PENDIENTE'}) · N° ${modalPostDigital.numeroFactura}`}
            </h3>
            <div style={{ fontSize: '0.82rem', color: C.mute, marginBottom: '10px' }}>
              N° Control: <b>{modalPostDigital.numeroControl || 'POR ASIGNAR'}</b>
            </div>
            {modalPostDigital.mensajeTimbradoDigital && (
              <div style={{ fontSize: '0.78rem', background: C.panel2, padding: '8px', borderRadius: '6px', marginBottom: '12px', color: modalPostDigital.estadoTimbradoDigital === 'RECHAZADO' ? C.rojo : C.text }}>
                {modalPostDigital.mensajeTimbradoDigital}
              </div>
            )}
            <div style={{ display: 'flex', gap: '8px', flexWrap: 'wrap' }}>
              {modalPostDigital.estadoTimbradoDigital === 'TIMBRADO' ? (
                <button type="button" onClick={() => abrirPdfDigitalOficial({ API_URL, headers, empresaId, ventaId: modalPostDigital.ventaId ?? modalPostDigital.id }).catch((e) => alert(e.message))} style={{ ...bEstilo(C.azul), flex: 1 }}>
                  📄 Descargar PDF Oficial TFHKA
                </button>
              ) : (
                <button
                  type="button"
                  disabled={accionDigitalId === (modalPostDigital.ventaId ?? modalPostDigital.id)}
                  onClick={async () => {
                    const vid = modalPostDigital.ventaId ?? modalPostDigital.id;
                    setAccionDigitalId(vid);
                    try {
                      const r = await reintentarTimbradoDigital({ API_URL, headers, empresaId, ventaId: vid });
                      if (!r.ok) { alert(r.message); return; }
                      setModalPostDigital((p) => ({
                        ...p,
                        numeroControl: r.numeroControl || p.numeroControl,
                        estadoTimbradoDigital: r.estadoTimbrado,
                        mensajeTimbradoDigital: r.mensaje
                      }));
                      if (r.estadoTimbrado === 'TIMBRADO') {
                        abrirPdfDigitalOficial({ API_URL, headers, empresaId, ventaId: vid }).catch(() => {});
                      }
                    } finally { setAccionDigitalId(null); }
                  }}
                  style={{ ...bEstilo(C.ambar), flex: 1 }}
                >
                  🔄 Reintentar Timbrado / Verificar Estado
                </button>
              )}
              <button type="button" onClick={() => setModalPostDigital(null)} style={bEstilo('#475569')}>Cerrar</button>
            </div>
          </div>
        </div>
      )}

      {mostrarControlCaja && (
        <ArqueoCaja
          abierto={mostrarControlCaja}
          onClose={() => setMostrarControlCaja(false)}
          onEstadoCajaChange={setCajaAbierta}
        />
      )}

      {mostrarReportesCaja && (
        <ModalReportesCaja
          abierto={mostrarReportesCaja}
          onCerrar={() => setMostrarReportesCaja(false)}
        />
      )}

      {mostrarDiagnosticoFiscal && (
        <div style={{ position: 'fixed', inset: 0, background: 'rgba(0,0,0,0.72)', display: 'flex', alignItems: 'center', justifyContent: 'center', zIndex: 245, padding: '12px' }}>
          <div style={{ background: C.panel, border: '1px solid ' + C.border, borderRadius: '12px', padding: '18px 20px', width: '520px', maxWidth: '95vw' }}>
            <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', marginBottom: '10px' }}>
              <h3 style={{ margin: 0, color: C.azul, fontSize: '1.02rem' }}>🩺 Diagnóstico Rápido de Caja Fiscal (HKA80)</h3>
              <button type="button" onClick={() => setMostrarDiagnosticoFiscal(false)} style={{ background: '#475569', color: '#fff', border: 'none', borderRadius: '6px', padding: '4px 10px', cursor: 'pointer' }}>Cerrar</button>
            </div>

            <div style={{ background: C.panel2, border: '1px solid ' + C.border, borderRadius: '8px', padding: '10px', fontSize: '0.8rem', display: 'grid', gridTemplateColumns: '1fr 1fr', gap: '8px', marginBottom: '10px' }}>
              <div><span style={{ color: C.mute }}>Estación / URL:</span><br /><b>{estacionLocal?.nombreCaja || 'Caja'} · {estacionLocal?.urlAgente || 'http://localhost:5180'}</b></div>
              <div><span style={{ color: C.mute }}>Puerto COM:</span><br /><b>{estadoMaquina?.puertoCom || estacionLocal?.puertoCom || '—'}</b></div>
              <div><span style={{ color: C.mute }}>RIF / Serial:</span><br /><b>{estadoMaquina?.s1?.rif || '—'} · {estadoMaquina?.s1?.serial || '—'}</b></div>
              <div><span style={{ color: C.mute }}>Papel / Tapa / Doc:</span><br />
                <b style={{ color: (estadoMaquina?.enq?.sinPapel || estadoMaquina?.enq?.tapaAbierta || estadoMaquina?.enq?.documentoAbierto) ? C.ambar : C.verde }}>
                  {estadoMaquina ? `${estadoMaquina.enq?.sinPapel ? 'SIN PAPEL' : 'Papel OK'} · ${estadoMaquina.enq?.tapaAbierta ? 'TAPA ABIERTA' : 'Tapa OK'} · ${estadoMaquina.enq?.documentoAbierto ? 'ABIERTO' : 'Reposo'}` : (errorMaquina || 'Sin datos')}
                </b>
              </div>
            </div>

            {msgDiagnostico && (
              <div style={{ background: C.panel2, border: '1px solid ' + C.border, borderRadius: '6px', padding: '8px', fontSize: '0.78rem', marginBottom: '10px', color: C.text }}>
                {msgDiagnostico}
              </div>
            )}

            <div style={{ display: 'flex', gap: '8px', flexWrap: 'wrap' }}>
              <button
                type="button"
                disabled={Boolean(accionDiagnostico)}
                onClick={async () => {
                  setAccionDiagnostico('estado');
                  await consultarEstadoMaquinaFiscal();
                  setMsgDiagnostico('Estado actualizado desde la impresora.');
                  setAccionDiagnostico('');
                }}
                style={bEstilo(C.azul)}
              >
                🔄 Actualizar Estado
              </button>
              <button
                type="button"
                disabled={Boolean(accionDiagnostico)}
                onClick={async () => {
                  setAccionDiagnostico('prueba');
                  try {
                    await FiscalAgentClient.imprimirNoFiscal([
                      'TYTED ERP - PRUEBA DE CAJA',
                      `ESTACION: ${estacionLocal?.nombreCaja || 'POS'}`,
                      `FECHA: ${new Date().toLocaleString('es-VE')}`
                    ], cfgAgenteDesdeEmpresa(empresaActiva, estacionLocal));
                    setMsgDiagnostico('✅ Ticket no fiscal de prueba enviado.');
                  } catch (e) {
                    setMsgDiagnostico(`❌ Error: ${e?.message || ''}`);
                  } finally { setAccionDiagnostico(''); }
                }}
                style={bEstilo(C.verde)}
              >
                🧾 Ticket de Prueba (No Fiscal)
              </button>
              {estadoMaquina?.enq?.documentoAbierto && (
                <button
                  type="button"
                  disabled={Boolean(accionDiagnostico)}
                  onClick={async () => {
                    setAccionDiagnostico('anular');
                    try {
                      await FiscalAgentClient.anularAbierto(cfgAgenteDesdeEmpresa(empresaActiva, estacionLocal));
                      await consultarEstadoMaquinaFiscal();
                      setMsgDiagnostico('✅ Documento abierto destrabado con comando 7.');
                    } catch (e) {
                      setMsgDiagnostico(`❌ Error destrabando: ${e?.message || ''}`);
                    } finally { setAccionDiagnostico(''); }
                  }}
                  style={bEstilo(C.ambar)}
                >
                  🔓 Destrabar Documento Abierto (7)
                </button>
              )}
              <button
                type="button"
                onClick={() => { setMostrarDiagnosticoFiscal(false); setMostrarConfigCaja(true); }}
                style={{ ...bEstilo('#475569'), color: '#fff', marginLeft: 'auto' }}
              >
                ⚙️ Configurar Estación / Modo Oficina
              </button>
            </div>
          </div>
        </div>
      )}

      <ConfigurarCajaModal
        abierto={mostrarConfigCaja}
        onCerrar={() => setMostrarConfigCaja(false)}
        empresaActiva={empresaActiva}
        API_URL={API_URL}
        onEstacionActualizada={(nueva) => setEstacionLocal(nueva)}
      />

      <ModalConsultorPrecios
        abierto={mostrarConsultorPrecio}
        onCerrar={() => {
          setMostrarConsultorPrecio(false);
          setTimeout(() => buscadorRef.current?.focus(), 30);
        }}
        opcionesCatalogo={opcionesCatalogo}
        tasaEfectiva={tasaEfectiva}
        nivelPrecioFactura={nivelPrecioFactura}
        onAgregarAlCarrito={agregarAlCarrito}
      />

      <ModalAutorizacionPrecio
        abierto={Boolean(modalAutorizacion)}
        modo={modalAutorizacion?.modo || 'FACTURA_NIVEL'}
        targetNivelFactura={modalAutorizacion?.targetNivelFactura || 2}
        linea={modalAutorizacion?.linea || null}
        carritoCount={carrito.length}
        tasaEfectiva={tasaEfectiva}
        esSupervisor={esSupervisor}
        empresaId={empresaId}
        API_URL={API_URL}
        headers={headers}
        onCerrar={() => setModalAutorizacion(null)}
        onConfirmar={(res) => {
          if (modalAutorizacion?.modo === 'FACTURA_NIVEL') {
            aplicarNivelFactura(res.nivel, res);
          } else if (modalAutorizacion?.linea) {
            const targetUid = modalAutorizacion.linea.uid;
            setCarrito((prev) => prev.map((x) => (
              x.uid === targetUid
                ? {
                    ...x,
                    precioMonedaBase: res.precioBaseUsd,
                    nivelPrecio: res.nivel,
                    sinPrecioEnNivel: false,
                    autorizadoPor: res.supervisorUsername || null,
                    autorizacionToken: res.autorizacionToken || null
                  }
                : x
            )));
          }
          setModalAutorizacion(null);
        }}
      />
    </div>
  );
}
