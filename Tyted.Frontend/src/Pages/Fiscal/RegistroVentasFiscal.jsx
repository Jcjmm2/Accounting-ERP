import { useState, useContext, useEffect, useCallback, useRef } from 'react';
import { ConfigContext } from '../../Context/ConfigContext';
import { fiscalApi, mensajeErrorApi } from '../../Services/Fiscal/FiscalApi';
import {
  estructuraLibroVentas,
  exportarLibroPdf,
  exportarLibroXls,
  esColumnaMonto
} from './reportesLibrosFiscal';
import SelectorPeriodoDoc from './SelectorPeriodoDoc';
import ModalMaquinasFiscales from './ModalMaquinasFiscales';
import {
  fechaHoy,
  diaIso,
  etiquetaPeriodo,
  periodoDefecto,
  periodoPorFecha,
  fechaAjustadaAlPeriodo,
  validarFechaPeriodo,
  avisoPeriodoDistinto
} from './periodoDocHelper';

// ---------------------------------------------------------------------------
// HELPERS FISCALES (Libro de Ventas SENIAT)
// ---------------------------------------------------------------------------

const fmt = (v) => Number(v ?? 0).toLocaleString('es-VE', { minimumFractionDigits: 2, maximumFractionDigits: 2 });

const formatearFecha = (fecha) => {
  if (!fecha) return '—';
  const partes = String(fecha).split(/[-T]/);
  if (partes.length >= 3) return `${partes[2].slice(0, 2)}/${partes[1]}/${partes[0]}`;
  const d = new Date(fecha);
  return isNaN(d.getTime()) ? fecha : d.toLocaleDateString('es-VE');
};

// Incrementa un correlativo numérico conservando ceros a la izquierda ("0163" -> "0164", "58" -> "59")
const incrementarCorrelativo = (valor) => {
  const limpio = String(valor ?? '').trim();
  if (!/^\d+$/.test(limpio)) return '';
  const siguiente = String(Number(limpio) + 1);
  return limpio.startsWith('0') && limpio.length > 1
    ? siguiente.padStart(limpio.length, '0')
    : siguiente;
};

// Avanza 1 día calendario (YYYY-MM-DD) acotado al fin del periodo
const siguienteDiaAcotado = (fechaIso, periodo) => {
  if (!fechaIso) return fechaIso;
  const [y, m, d] = fechaIso.split('-').map(Number);
  const sig = new Date(Date.UTC(y, m - 1, d + 1)).toISOString().slice(0, 10);
  const maxPeriodo = diaIso(periodo?.fechaFin);
  if (maxPeriodo && sig > maxPeriodo) return maxPeriodo;
  return sig;
};

// Tipo de transacción SENIAT (Providencia SNAT/2015/0049)
const TIPOS_TRANSACCION = [
  { valor: '01', etiqueta: '01 Registro' },
  { valor: '02', etiqueta: '02 Complemento' },
  { valor: '03', etiqueta: '03 Anulación' }
];

// Alícuotas del IVA para el resumen Z (cierre de máquina fiscal): la general
// 16%, la reducida 8% y la general más adicional 31%. El cierre del día puede
// tener varias a la vez: cada una se captura en su propia línea.
const TASAS_IVA_RESUMEN = [8, 16, 31];

// Desglose fiscal: exentas (líneas con IVA 0), base gravada e IVA débito.
// INMUTABILIDAD FISCAL: se leen los montos congelados en Bolívares (*MonedaExt).
const desgloseVenta = (venta) => {
  if (venta?.isAnulada) {
    return { base: 0, exento: 0, baseGravada: 0, iva: 0, total: 0, terceros: 0 };
  }

  const lineas = venta?.detalles?.$values || venta?.detalles || [];
  // Honorarios por cuenta de terceros (Esquema A, Art. 10 LIVA / Art. 4 del
  // Reglamento): NO son ingresos propios de la clínica, se excluyen de los
  // totales propios del Libro de Ventas y se presentan en un bloque aparte.
  const lineasPropias = lineas.filter((l) => !l?.esCuentaDeTerceros);
  const lineasTerceros = lineas.filter((l) => l?.esCuentaDeTerceros);
  const terceros = lineasTerceros.reduce((s, l) => s + Number(l.subtotalLineaMonedaExt ?? 0), 0);
  const hayTerceros = lineasPropias.length !== lineas.length;
  const base = hayTerceros
    ? lineasPropias.reduce((s, l) => s + Number(l.subtotalLineaMonedaExt ?? 0), 0)
    : (Number(venta?.subtotalMonedaExt ?? 0) || lineasPropias.reduce((s, l) => s + Number(l.subtotalLineaMonedaExt ?? 0), 0));
  const iva = Number(venta?.ivaMonedaExt ?? 0);
  const total = Number(venta?.totalMonedaExt ?? 0) || base + iva;
  const exento = lineasPropias
    .filter((l) => Number(l.tasaIVA ?? 0) === 0)
    .reduce((s, l) => s + Number(l.subtotalLineaMonedaExt ?? 0), 0);
  return { base, exento, baseGravada: Math.max(base - exento, 0), iva, total, terceros };
};

// Tasas del desglose de un resumen Z (detalle persistido por alícuota del
// cierre: 8%, 16%, 31%); los resúmenes antiguos sin detalle devuelven [].
const tasasDelResumen = (resumen) => {
  const d = resumen?.detalles?.$values || resumen?.detalles || [];
  return [...new Set(d.map((x) => Number(x.tasaIVA)).filter((t) => t > 0))].sort((a, b) => a - b);
};

const thStyle = { padding: '10px 8px', textAlign: 'left', fontWeight: 'bold', whiteSpace: 'nowrap' };
const tdStyle = { padding: '8px', borderTop: '1px solid #1f2937', verticalAlign: 'middle' };
const inputChico = {
  background: '#0f172a', color: '#fff', border: '1px solid #475569',
  borderRadius: '6px', padding: '6px 8px', fontSize: '0.8rem'
};

// Cuando el motor aborta por cuentas base ausentes (caja/CxC, IVA o ingresos),
// amplía el aviso con el paso a paso para corregirlo desde la UI (plan de
// cuentas o panel de conceptos SISTEMA), en vez de dejar sólo el código.
const guiaCuentasBase = (texto) => {
  if (!texto || !String(texto).includes('No se encontraron activas')) return '';
  return '\n\n🔧 Cómo corregirlo:\n' +
    '1) Contabilidad → Plan de Cuentas: cree/reactive la(s) cuenta(s) indicada(s) y verifique que estén ACTIVAS y sean de MOVIMIENTO.\n' +
    '2) O bien 🧮 Conceptos → pestaña ⚙️ SISTEMA: reasigne la cuenta base (CAJA_PRINCIPAL, CXC_CLIENTES, IVA_DEBITO…).\n' +
    '3) Vuelva a pulsar 🧾 (el proceso es idempotente: no duplica el asiento).';
};

// ---------------------------------------------------------------------------
// REGISTRO DE VENTAS (LIBRO DE VENTAS IVA): alimenta la parte fiscal con sus
// comprobantes contables (integración BE-F4). El selector global de
// empresa/periodo rige el rango de fechas consultado.
// ---------------------------------------------------------------------------
export default function RegistroVentasFiscal() {
  const { empresaActiva, periodoActivo, tasa, periodos } = useContext(ConfigContext);

  const [ventas, setVentas] = useState([]);
  const [cargando, setCargando] = useState(false);
  const [editandoId, setEditandoId] = useState(null);
  const [formFiscal, setFormFiscal] = useState({ tipoTransaccion: '01', numeroControl: '' });
  const [procesandoId, setProcesandoId] = useState(null);

  // --- ALTA DE VENTA FISCAL (sin caja, sin stock, sin kardex) ---
  const [mostrarForm, setMostrarForm] = useState(false);
  const [mostrarFormAnulacion, setMostrarFormAnulacion] = useState(false);
  const [guardando, setGuardando] = useState(false);
  const [guardandoAnulacion, setGuardandoAnulacion] = useState(false);
  const [contabilizarAuto, setContabilizarAuto] = useState(true);
  const [clientes, setClientes] = useState([]);
  const [clientesEmpresaId, setClientesEmpresaId] = useState(null);
  // --- ALTA RÁPIDA DE CLIENTE FISCAL (botón ➕ junto al selector) ---
  const [modalClienteRapido, setModalClienteRapido] = useState(false);
  const [formularioClienteRapido, setFormularioClienteRapido] = useState('venta');
  const [clienteNuevo, setClienteNuevo] = useState({ nombre: '', rif: '' });
  const [guardandoClienteRapido, setGuardandoClienteRapido] = useState(false);
  const [formVenta, setFormVenta] = useState({
    fecha: new Date().toISOString().slice(0, 10),
    periodoId: '',
    clienteId: '',
    tipoTransaccion: '01',
    numeroControl: ''
  });
  const [formAnulacion, setFormAnulacion] = useState({
    fecha: new Date().toISOString().slice(0, 10),
    periodoId: '',
    clienteId: '',
    numeroControl: '',
    numeroFactura: 'S/N',
    observacionAnulacion: ''
  });
  // --- MONEDA DE CAPTURA (prioridad a la moneda fiscalizable: Bs.) ---
  // 'VES' = Bolívares, moneda fiscal del Libro de Ventas (PRIORIDAD);
  // 'USD' = dólares, OPCIÓN del usuario que se convierte a Bs. con la tasa
  // del día para congelar la verdad fiscal (*MonedaExt) en el backend.
  const [monedaCaptura, setMonedaCaptura] = useState('VES');
  const [monedaCapturaResumen, setMonedaCapturaResumen] = useState('VES');
  const [lineas, setLineas] = useState([]);
  // Conceptos de ingreso (catálogo por empresa, tipo VENTA): sustituyen al
  // buscador de productos en el módulo fiscal (ventas sin inventario). Su
  // CuentaContable genera el Haber del asiento contable por línea.
  const [conceptosIngreso, setConceptosIngreso] = useState([]);
  const [nuevaLinea, setNuevaLinea] = useState({
    conceptoId: '',
    descripcion: '',
    cantidad: 1,
    precio: '',
    tasaIVA: 16
  });

  // --- RESUMEN DE VENTAS DE LA MÁQUINA FISCAL (cierre Z, Libro SENIAT) ---
  const [resumenes, setResumenes] = useState([]);
  const [mostrarResumen, setMostrarResumen] = useState(false);
  const [guardandoResumen, setGuardandoResumen] = useState(false);
  const [contabilizarResumenAuto, setContabilizarResumenAuto] = useState(true);
  const [formResumen, setFormResumen] = useState({
    fecha: new Date().toISOString().slice(0, 10),
    periodoId: '',
    numeroControlMaquina: '',
    numeroZ: '',
    facturaDesde: '',
    facturaHasta: '',
    tipoTransaccion: '01',
    exento: ''
  });
  // Bases gravadas POR ALÍCUOTA del cierre Z: una línea por cada tasa del
  // resumen (8%, 16% o 31%); el IVA se calcula por línea y el backend deriva
  // los totales del documento desde este desglose.
  const [lineasResumen, setLineasResumen] = useState([{ tasaIVA: 16, base: '' }]);

  // --- MAESTRO DE MÁQUINAS FISCALES Y AUTOCOMPLETADO (cierre Z) ---
  const [maquinasFiscales, setMaquinasFiscales] = useState([]);
  const [cargandoMaquinas, setCargandoMaquinas] = useState(false);
  const [mostrarModalMaquinas, setMostrarModalMaquinas] = useState(false);
  const inputFacturaHastaRef = useRef(null);

  const empresaId = Number(empresaActiva?.id ?? 0);
  const fechaInicio = periodoActivo?.fechaInicio;
  const fechaFin = periodoActivo?.fechaFin;

  // Tasa de cambio del día (Bs./USD) del contexto global: rige la conversión
  // cuando el usuario captura en dólares (opción secundaria) y la derivación
  // de la moneda base en el asiento contable.
  const tasaCambio = Number(tasa) || 1;
  // Símbolo de la moneda de captura: Bs. (fiscal, prioridad) o $ (USD).
  const simbolo = (moneda) => (moneda === 'USD' ? '$' : 'Bs.');

  // --- PERIODO AL QUE AFECTA CADA REGISTRO (regla «fecha ∈ periodo») ---
  // El periodo elegido en el formulario es el del documento; su fecha debe
  // caer dentro del rango del periodo (input date acotado con min/max). El
  // default es el periodo que contiene la fecha del computador.
  const periodoDocVenta = periodos.find((p) => Number(p.id) === Number(formVenta.periodoId)) || null;
  const periodoDocAnulacion = periodos.find((p) => Number(p.id) === Number(formAnulacion.periodoId)) || null;
  const periodoDocResumen = periodos.find((p) => Number(p.id) === Number(formResumen.periodoId)) || null;

  const cargarClientesEmpresa = async () => {
    if (!empresaId) {
      alert('⚠️ Seleccione una empresa antes de cargar los clientes.');
      return false;
    }
    if (clientesEmpresaId === empresaId) return true;
    try {
      const data = await fiscalApi.getClientes(empresaId);
      setClientes(Array.isArray(data) ? data : (data?.$values || []));
      setClientesEmpresaId(empresaId);
      return true;
    } catch (error) {
      console.error('Error cargando los clientes de la empresa:', error);
      alert(`❌ No se pudieron cargar los clientes:\n${mensajeErrorApi(error)}`);
      return false;
    }
  };

  // --- CONSULTA Bajo DEMANDA Y PANEL DE REPORTES ---
  // El libro NO se lista al entrar a la página: el usuario lo carga con el
  // botón «🔍 Consultas y edición» o al generar un reporte.
  const [mostrarConsultas, setMostrarConsultas] = useState(false);
  const [mostrarReporte, setMostrarReporte] = useState(false);

  const cargarVentas = useCallback(async () => {
    if (!empresaId || !fechaInicio || !fechaFin) {
      setVentas([]);
      setResumenes([]);
      return;
    }
    setCargando(true);
    try {
      const data = await fiscalApi.getVentas({ fechaInicio, fechaFin, empresaId });
      setVentas(Array.isArray(data) ? data : (data?.$values || []));
      // Resúmenes de la máquina fiscal (cierre Z) del mismo periodo/empresa;
      // un fallo aquí no debe impedir ver las facturas del libro.
      try {
        const res = await fiscalApi.getResumenesVentas({ fechaInicio, fechaFin, empresaId });
        setResumenes(Array.isArray(res) ? res : (res?.$values || []));
      } catch (errorRes) {
        console.warn('Error cargando los resúmenes de ventas:', errorRes);
        setResumenes([]);
      }
    } catch (error) {
      console.error('Error cargando el Libro de Ventas:', error);
      alert(`❌ No se pudo cargar el Libro de Ventas:\n${mensajeErrorApi(error)}`);
    } finally {
      setCargando(false);
    }
  }, [empresaId, fechaInicio, fechaFin]);

  // NOTA: el libro ya NO se carga automáticamente al entrar ni al cambiar de
  // contexto; se consulta bajo demanda (botón «🔍 Consultas y edición» o
  // «📊 Reportes»). Si el contexto cambia con el libro abierto, se recarga.
  useEffect(() => {
    if (mostrarConsultas || mostrarReporte) cargarVentas();
  }, [cargarVentas, mostrarConsultas, mostrarReporte]);

  // Carga del maestro de máquinas fiscales de la empresa con su último correlativo
  const cargarMaquinasEmpresa = useCallback(async () => {
    if (!empresaId) {
      setMaquinasFiscales([]);
      return [];
    }
    setCargandoMaquinas(true);
    try {
      const data = await fiscalApi.getMaquinasFiscales(empresaId, false);
      const lista = Array.isArray(data) ? data : (data?.$values || []);
      setMaquinasFiscales(lista);
      return lista;
    } catch (error) {
      console.warn('No se pudo cargar el maestro de máquinas fiscales:', error);
      return [];
    } finally {
      setCargandoMaquinas(false);
    }
  }, [empresaId]);

  // Apertura/cierre del panel de consultas (la carga la dispara el useEffect)
  const alternarConsultas = () => setMostrarConsultas((v) => !v);

  // Resumen del período (formato SENIAT): facturas + resúmenes de la máquina
  const totales = ventas.reduce((acc, v) => {
    const d = desgloseVenta(v);
    acc.documentos += 1;
    acc.exento += d.exento;
    acc.baseGravada += d.baseGravada;
    acc.iva += d.iva;
    acc.total += d.total;
    acc.terceros += d.terceros;
    if (v.isAnulada) acc.anuladas += 1;
    return acc;
  }, { documentos: 0, exento: 0, baseGravada: 0, iva: 0, total: 0, terceros: 0, anuladas: 0 });

  const totalesResumen = resumenes.reduce((acc, r) => {
    acc.documentos += 1;
    acc.exento += Number(r.exento ?? 0);
    acc.baseGravada += Number(r.baseGravada ?? 0);
    acc.iva += Number(r.iva ?? 0);
    acc.total += Number(r.total ?? 0);
    if (r.isAnulada) acc.anuladas += 1;
    return acc;
  }, { documentos: 0, exento: 0, baseGravada: 0, iva: 0, total: 0, anuladas: 0 });

  const totalesLibro = {
    documentos: totales.documentos + totalesResumen.documentos,
    exento: totales.exento + totalesResumen.exento,
    baseGravada: totales.baseGravada + totalesResumen.baseGravada,
    iva: totales.iva + totalesResumen.iva,
    total: totales.total + totalesResumen.total,
    terceros: totales.terceros,
    anuladas: totales.anuladas + totalesResumen.anuladas
  };

  // Documentos del libro fusionados y ordenados por fecha: facturas (Ventas) +
  // resúmenes de la máquina fiscal (cierre Z).
  const documentosLibro = [
    ...ventas.map((v) => ({ esResumen: false, dato: v })),
    ...resumenes.map((r) => ({ esResumen: true, dato: r }))
  ].sort((a, b) => {
    const fa = new Date(a.dato.fechaVenta || a.dato.fecha).getTime();
    const fb = new Date(b.dato.fechaVenta || b.dato.fecha).getTime();
    return fb - fa;
  });

  const abrirEdicion = (v) => {
    setEditandoId(v.ventaId);
    setFormFiscal({ tipoTransaccion: v.tipoTransaccion || '01', numeroControl: v.numeroControl || '' });
  };

  const guardarFiscal = async (v) => {
    if (!['01', '02', '03'].includes(formFiscal.tipoTransaccion)) {
      alert('⚠️ Tipo de transacción inválido: use 01, 02 o 03.');
      return;
    }
    try {
      await fiscalApi.actualizarFiscalVenta(v.ventaId, {
        tipoTransaccion: formFiscal.tipoTransaccion,
        numeroControl: formFiscal.numeroControl || null
      });
      setEditandoId(null);
      await cargarVentas();
    } catch (error) {
      console.error('Error guardando datos fiscales:', error);
      alert(`❌ No se pudo actualizar el documento:\n${mensajeErrorApi(error)}`);
    }
  };

  const contabilizar = async (v) => {
    const confirmado = window.confirm(
      `Generar el comprobante contable de la factura ${v.numeroFactura || '(s/n)'}?\n\n` +
      'El motor creará el asiento de diario (partida doble) y lo vinculará a la venta. Idempotente: no se duplicará.'
    );
    if (!confirmado) return;

    setProcesandoId(v.ventaId);
    try {
      const r = await fiscalApi.contabilizarVenta(v.ventaId);
      if (r.generada) {
        alert(`✅ Comprobante ${r.numeroComprobante} generado.\nDebe/Haber: ${fmt(r.totalDebe)} Bs.`);
      } else {
        alert(`⚠️ ${r.mensaje || 'No se generó el comprobante.'}\n${r.advertencia || ''}${guiaCuentasBase(r.advertencia)}`);
      }
      await cargarVentas();
    } catch (error) {
      console.error('Error contabilizando la venta:', error);
      alert(`❌ No se pudo contabilizar:\n${mensajeErrorApi(error)}`);
    } finally {
      setProcesandoId(null);
    }
  };

  // -------------------------------------------------------------------------
  // ALTA DE VENTA FISCAL
  // -------------------------------------------------------------------------
  const totalesForm = lineas.reduce((acc, l) => {
    const base = Number(l.precio) * Number(l.cantidad);
    acc.subtotal += base;
    acc.iva += base * (Number(l.tasaIVA) / 100);
    return acc;
  }, { subtotal: 0, iva: 0 });
  totalesForm.total = totalesForm.subtotal + totalesForm.iva;

  // Montos del formulario de resumen: exento (input único) + bases gravadas
  // por alícuota (líneas dinámicas). El IVA por línea usa el mismo redondeo
  // del backend (2 decimales); total = exento + Σ bases + Σ IVA.
  const lineasResumenCalc = lineasResumen.map((l) => {
    const base = Number(l.base) || 0;
    return {
      tasaIVA: Number(l.tasaIVA),
      base,
      iva: Math.round(base * (Number(l.tasaIVA) / 100) * 100) / 100
    };
  });
  const montosResumenForm = {
    exento: Number(formResumen.exento) || 0,
    baseGravada: lineasResumenCalc.reduce((s, l) => s + l.base, 0),
    iva: lineasResumenCalc.reduce((s, l) => s + l.iva, 0)
  };
  montosResumenForm.total = montosResumenForm.exento + montosResumenForm.baseGravada + montosResumenForm.iva;

  // Resumen por tasa para la fila de totales (desglose informativo).
  const resumenPorTasa = TASAS_IVA_RESUMEN
    .map((tasa) => {
      const lineasTasa = lineasResumenCalc.filter((l) => l.tasaIVA === tasa);
      return {
        tasa,
        base: lineasTasa.reduce((s, l) => s + l.base, 0),
        iva: lineasTasa.reduce((s, l) => s + l.iva, 0)
      };
    })
    .filter((x) => x.base > 0);

  // Gestión de las líneas por alícuota del resumen Z (mínimo una).
  const agregarLineaResumen = () => setLineasResumen((prev) => [...prev, { tasaIVA: 16, base: '' }]);
  const modificarLineaResumen = (idx, campo, valor) =>
    setLineasResumen((prev) => prev.map((l, i) => (i === idx ? { ...l, [campo]: valor } : l)));
  const quitarLineaResumen = (idx) =>
    setLineasResumen((prev) => (prev.length > 1 ? prev.filter((_, i) => i !== idx) : prev));

  const abrirFormVentaFiscal = async () => {
    // Periodo por defecto: el que contiene la FECHA DEL COMPUTADOR (o el
    // primer periodo abierto si hoy no cae en ninguno). La fecha se acota
    // al rango del periodo elegido.
    const periodoIni = periodoDefecto(periodos);
    setFormVenta({
      fecha: fechaAjustadaAlPeriodo(periodoIni, fechaHoy()),
      periodoId: periodoIni?.id ?? '',
      clienteId: '',
      tipoTransaccion: '01',
      numeroControl: ''
    });
    // Cada alta parte de la moneda fiscal (Bs.) por defecto: el $ sólo por
    // decisión explícita del usuario.
    setMonedaCaptura('VES');
    setLineas([]);
    setNuevaLinea({ conceptoId: '', descripcion: '', cantidad: 1, precio: '', tasaIVA: 16 });
    setMostrarResumen(false);
    setMostrarFormAnulacion(false);
    setMostrarForm(true);
    await cargarClientesEmpresa();
    // Categorías de ingreso (conceptos tipo VENTA) de la empresa activa:
    // sustituyen al buscador de productos en la venta fiscal declarativa.
    if (conceptosIngreso.length === 0) {
      try {
        const data = await fiscalApi.getConceptos({ empresaId, tipo: 'VENTA' });
        setConceptosIngreso(Array.isArray(data) ? data : (data?.$values || []));
      } catch (error) {
        console.warn('Error cargando conceptos de ingreso:', error);
      }
    }
  };

  const abrirFormAnulacionFiscal = async () => {
    if (!(await cargarClientesEmpresa())) return;
    const periodoIni = periodoDefecto(periodos);
    setFormAnulacion({
      fecha: fechaAjustadaAlPeriodo(periodoIni, fechaHoy()),
      periodoId: periodoIni?.id ?? '',
      clienteId: '',
      numeroControl: '',
      numeroFactura: 'S/N',
      observacionAnulacion: ''
    });
    setMostrarForm(false);
    setMostrarResumen(false);
    setMostrarFormAnulacion(true);
  };

  // Alta rápida del cliente fiscal: crea el RIF y lo asigna al formulario activo.
  const abrirAltaClienteRapida = (formulario) => {
    setFormularioClienteRapido(formulario);
    setModalClienteRapido(true);
  };

  const altaClienteRapido = async () => {
    const nombre = clienteNuevo.nombre.trim();
    const rif = clienteNuevo.rif.trim().toUpperCase();
    if (!nombre || !rif) { alert('⚠️ Indique el nombre/razón social y el RIF del cliente.'); return; }
    setGuardandoClienteRapido(true);
    try {
      const nuevo = await fiscalApi.crearCliente({ nombre, rif, empresaId, esPaciente: false });
      setClientes((prev) => [...prev.filter((c) => Number(c.id) !== Number(nuevo?.id)), nuevo]);
      if (formularioClienteRapido === 'anulacion') {
        setFormAnulacion((prev) => ({ ...prev, clienteId: String(nuevo?.id ?? '') }));
      } else {
        setFormVenta((prev) => ({ ...prev, clienteId: String(nuevo?.id ?? '') }));
      }
      setClienteNuevo({ nombre: '', rif: '' });
      setModalClienteRapido(false);
      alert('✅ Cliente creado y asignado al formulario fiscal activo (empresa activa).');
    } catch (error) {
      console.error('Error creando el cliente fiscal:', error);
      alert(`❌ No se pudo crear el cliente:\n${mensajeErrorApi(error)}`);
    } finally {
      setGuardandoClienteRapido(false);
    }
  };

  // Cambio de la moneda de captura del resumen Z: convierte los montos ya
  // digitados con la tasa del día (el resumen SIEMPRE se almacena en Bs.).
  const cambiarMonedaCapturaResumen = (nuevaMoneda) => {
    if (nuevaMoneda === monedaCapturaResumen) return;
    const hayMontos = Number(formResumen.exento) > 0 || lineasResumen.some((l) => Number(l.base) > 0);
    if (hayMontos) {
      const ok = window.confirm(
        `Los montos del resumen están capturados en ${simbolo(monedaCapturaResumen)}.\n\n` +
        `¿Convertirlos a ${simbolo(nuevaMoneda)} con la tasa del día (${fmt(tasaCambio)} Bs./USD)?\n` +
        '(Las tasas de IVA no cambian: sólo se convierten los montos capturados.)'
      );
      if (!ok) return; // revertir: la selección controlada no cambia
      const conv = (v) => (v === '' || v == null) ? v : (
        nuevaMoneda === 'USD'
          ? (Number(v) / tasaCambio).toFixed(2)
          : (Number(v) * tasaCambio).toFixed(2)
      );
      setFormResumen(prev => ({ ...prev, exento: conv(prev.exento) }));
      // El IVA por línea se recalcula automáticamente desde la base convertida.
      setLineasResumen(prev => prev.map(l => ({ ...l, base: conv(l.base) })));
    }
    setMonedaCapturaResumen(nuevaMoneda);
  };

  // --- SELECCIÓN INTELIGENTE DE MÁQUINA FISCAL Y AUTOCOMPLETADO ---
  const maquinasActivas = maquinasFiscales.filter((m) => m.activa);
  const maquinaSeleccionada = maquinasFiscales.find(
    (m) => m.numeroControl.toUpperCase() === formResumen.numeroControlMaquina.trim().toUpperCase()
  ) || null;

  // Alertas en tiempo real sobre secuencia y duplicados
  const zDuplicadoEnMaquina = Boolean(
    maquinaSeleccionada &&
    formResumen.numeroZ.trim() &&
    (maquinaSeleccionada.numerosZRegistrados || []).includes(formResumen.numeroZ.trim())
  );

  const saltoFacturaDetectado = Boolean(
    maquinaSeleccionada?.siguienteFacturaDesde &&
    formResumen.facturaDesde.trim() &&
    formResumen.facturaDesde.trim() !== maquinaSeleccionada.siguienteFacturaDesde
  );

  const aplicarMaquinaAlFormulario = (serial, listaMaquinas) => {
    const serialNorm = String(serial || '').trim().toUpperCase();
    const maq = listaMaquinas.find((m) => m.numeroControl.toUpperCase() === serialNorm);
    setFormResumen((prev) => ({
      ...prev,
      numeroControlMaquina: serialNorm,
      numeroZ: maq?.siguienteNumeroZ || '',
      facturaDesde: maq?.siguienteFacturaDesde || '',
      facturaHasta: ''
    }));
    if (maq) {
      setTimeout(() => inputFacturaHastaRef.current?.focus(), 60);
    }
  };

  // --- RESUMEN DE VENTAS DE LA MÁQUINA FISCAL (cierre Z) ---
  const abrirFormResumen = async () => {
    // Mismo criterio de periodo por defecto que la factura única: el periodo
    // que contiene la fecha del computador (o el primer periodo abierto).
    const periodoIni = periodoDefecto(periodos);
    const fechaInicial = fechaAjustadaAlPeriodo(periodoIni, fechaHoy());

    setLineasResumen([{ tasaIVA: 16, base: '' }]);
    setMonedaCapturaResumen('VES');
    setMostrarForm(false);
    setMostrarFormAnulacion(false);
    setMostrarResumen(true);

    // Carga el maestro de máquinas y selecciona la predeterminada (o la única
    // activa) autocompletando N° Z y Factura Desde.
    const lista = await cargarMaquinasEmpresa();
    const activas = lista.filter((m) => m.activa);
    const predeterminada = activas.find((m) => m.esPredeterminada) || (activas.length === 1 ? activas[0] : null);

    setFormResumen({
      fecha: fechaInicial,
      periodoId: periodoIni?.id ?? '',
      numeroControlMaquina: predeterminada?.numeroControl || '',
      numeroZ: predeterminada?.siguienteNumeroZ || '',
      facturaDesde: predeterminada?.siguienteFacturaDesde || '',
      facturaHasta: '',
      tipoTransaccion: '01',
      exento: ''
    });

    if (predeterminada) {
      setTimeout(() => inputFacturaHastaRef.current?.focus(), 80);
    }
  };

  // Cambio de la moneda de captura en la factura única. Si ya hay líneas
  // agregadas, se pide confirmación y se convierten los precios con la tasa
  // del día (Bs. → USD ÷ tasa; USD → Bs. × tasa) sin alterar el monto real.
  const cambiarMonedaCaptura = (nuevaMoneda) => {
    if (nuevaMoneda === monedaCaptura) return;
    if (lineas.length > 0) {
      const ok = window.confirm(
        `Las ${lineas.length} línea(s) están capturadas en ${simbolo(monedaCaptura)}.\n\n` +
        `¿Convertirlas a ${simbolo(nuevaMoneda)} con la tasa del día (${fmt(tasaCambio)} Bs./USD)?`
      );
      if (!ok) return; // revertir: la selección controlada no cambia
      setLineas(prev => prev.map(l => ({
        ...l,
        precio: nuevaMoneda === 'USD'
          ? (Number(l.precio) / tasaCambio).toFixed(4)
          : (Number(l.precio) * tasaCambio).toFixed(2)
      })));
    }
    setMonedaCaptura(nuevaMoneda);
  };

  // --- PERIODO AL QUE AFECTA: cambios cruzados fecha ↔ periodo ---
  // Cambio de la FECHA: recalcula el periodo que la contiene (mensual tiene
  // prioridad sobre anual, igual que en el backend). Si ninguna contiene la
  // fecha, se conserva el periodo elegido y la validación del guardado
  // bloqueará el registro (el input date ya está acotado con min/max).
  const cambiarFechaFormVenta = (fecha) => {
    const periodo = periodoPorFecha(periodos, fecha);
    setFormVenta((prev) => ({ ...prev, fecha, periodoId: periodo?.id ?? prev.periodoId }));
  };

  // Cambio del PERIODO: la fecha se acota a su rango (hoy fuera del rango ⇒
  // primer día del periodo).
  const cambiarPeriodoFormVenta = (periodoId) => {
    const periodo = periodos.find((p) => Number(p.id) === Number(periodoId)) || null;
    setFormVenta((prev) => ({ ...prev, periodoId, fecha: fechaAjustadaAlPeriodo(periodo, prev.fecha) }));
  };

  const cambiarFechaFormAnulacion = (fecha) => {
    const periodo = periodoPorFecha(periodos, fecha);
    setFormAnulacion((prev) => ({ ...prev, fecha, periodoId: periodo?.id ?? prev.periodoId }));
  };

  const cambiarPeriodoFormAnulacion = (periodoId) => {
    const periodo = periodos.find((p) => Number(p.id) === Number(periodoId)) || null;
    setFormAnulacion((prev) => ({ ...prev, periodoId, fecha: fechaAjustadaAlPeriodo(periodo, prev.fecha) }));
  };

  const cambiarFechaFormResumen = (fecha) => {
    const periodo = periodoPorFecha(periodos, fecha);
    setFormResumen((prev) => ({ ...prev, fecha, periodoId: periodo?.id ?? prev.periodoId }));
  };

  const cambiarPeriodoFormResumen = (periodoId) => {
    const periodo = periodos.find((p) => Number(p.id) === Number(periodoId)) || null;
    setFormResumen((prev) => ({ ...prev, periodoId, fecha: fechaAjustadaAlPeriodo(periodo, prev.fecha) }));
  };

  // Agrega una línea al formulario de factura única basada en un CONCEPTO de
  // ingreso (sin inventario, sin productos): descripción libre + precio + IVA.
  const agregarLineaNueva = () => {
    if (!nuevaLinea.conceptoId) { alert('⚠️ Seleccione la categoría de ingreso (concepto).'); return; }
    if (!(Number(nuevaLinea.cantidad) > 0)) { alert('⚠️ La cantidad debe ser mayor a cero.'); return; }
    if (!(Number(nuevaLinea.precio) > 0)) { alert('⚠️ Asigne un precio a la línea.'); return; }
    setLineas((prev) => [...prev, { ...nuevaLinea }]);
    setNuevaLinea({ conceptoId: '', descripcion: '', cantidad: 1, precio: '', tasaIVA: 16 });
  };

  const modificarLinea = (idx, campo, valor) => {
    setLineas(prev => prev.map((l, i) => (i === idx ? { ...l, [campo]: valor } : l)));
  };

  const quitarLinea = (idx) => {
    setLineas(prev => prev.filter((_, i) => i !== idx));
  };

  const guardarVentaFiscal = async () => {
    if (lineas.length === 0) { alert('⚠️ Agregue al menos una línea a la venta fiscal.'); return; }
    if (!formVenta.clienteId) { alert('⚠️ Seleccione el cliente.'); return; }
    if (lineas.some(l => Number(l.cantidad) <= 0 || Number(l.precio) <= 0)) {
      alert('⚠️ Revise cantidades y precios de las líneas (el precio debe ser mayor a cero).'); return;
    }
    // La captura fiscal en Bs. exige tasa de cambio válida: el backend deriva
    // la moneda base (USD) con ella para el asiento contable.
    if (monedaCaptura === 'VES' && tasaCambio <= 1) {
      alert('⚠️ La venta fiscal en Bs. requiere una tasa de cambio Bs./USD válida (mayor que 1) en la configuración global (empresa/periodo).');
      return;
    }
    // PERIODO AL QUE AFECTA: la fecha debe caer dentro del periodo elegido y
    // el periodo debe estar ABIERTO (el backend vuelve a validar la regla
    // «fecha ∈ periodo» al crear el documento).
    const errorPeriodo = validarFechaPeriodo({ periodo: periodoDocVenta, fecha: formVenta.fecha, empresaId });
    if (errorPeriodo) { alert(`⚠️ ${errorPeriodo}`); return; }

    const confirmado = window.confirm(
      'Registrar la venta fiscal (documento declarativo).\n\n' +
      `Periodo contable: ${etiquetaPeriodo(periodoDocVenta)}\n` +
      `Moneda de captura: ${simbolo(monedaCaptura)}` +
      (monedaCaptura === 'VES'
        ? ' (moneda fiscal — prioridad, se registra en Bs.)'
        : ` (opción en $; se registrará en Bs. con la tasa ${fmt(tasaCambio)})`) + '\n' +
      'NO afecta el Punto de Venta ni el inventario: sin caja, sin descuento de stock y sin kardex.' +
      (contabilizarAuto ? '\nSe generará además su comprobante contable.' : '')
    );
    if (!confirmado) return;

    setGuardando(true);
    try {
      const creada = await fiscalApi.crearVentaFiscal({
        empresaId,
        clienteId: Number(formVenta.clienteId),
        fechaVenta: `${formVenta.fecha}T12:00:00`,
        tipoTransaccion: formVenta.tipoTransaccion,
        numeroControl: formVenta.numeroControl || null,
        esCredito: false,
        usuario: 'FISCAL',
        // Moneda de captura: VES (Bs., prioridad fiscal) o USD (opción). El
        // backend congela la verdad en Bs. (*MonedaExt) cuando TipoMoneda es
        // VES y sólo deriva el USD con la tasa para el asiento contable.
        tipoMoneda: monedaCaptura,
        tasaDeCambio: tasaCambio,
        tasaDia: tasaCambio,
        detalles: lineas.map(l => ({
          // Líneas por CONCEPTO DE INGRESO (sin inventario): el backend valida
          // el concepto (tipo VENTA, misma empresa) y su CuentaContable genera
          // el Haber del asiento contable.
          conceptoOperacionalId: Number(l.conceptoId),
          descripcionFiscal: l.descripcion || null,
          cantidad: Number(l.cantidad),
          // En modo VES el precio digitado viaja en Bs. exactos (MonedaExt);
          // en modo USD viaja en la moneda base (MonedaBase) como hasta ahora.
          precioUnitarioMonedaExt: monedaCaptura === 'VES' ? Number(l.precio) : 0,
          precioUnitarioMonedaBase: monedaCaptura === 'VES' ? 0 : Number(l.precio),
          tasaIVA: Number(l.tasaIVA)
        }))
      });

      if (contabilizarAuto && creada?.ventaId) {
        try {
          const r = await fiscalApi.contabilizarVenta(creada.ventaId);
          if (!r.generada) alert(`⚠️ Venta registrada, pero el comprobante no se generó:\n${r.advertencia || r.mensaje || ''}${guiaCuentasBase(r.advertencia)}`);
        } catch (errorC) {
          alert(`⚠️ Venta registrada; el comprobante contable falló:\n${mensajeErrorApi(errorC)}`);
        }
      }

      alert(`✅ Venta fiscal ${creada.numeroFactura || ''} registrada en Bs. (moneda fiscal; sin efectos en caja ni inventario).`);
      setMostrarForm(false);
      await cargarVentas();
    } catch (error) {
      console.error('Error creando venta fiscal:', error);
      alert(`❌ No se pudo registrar la venta fiscal:\n${mensajeErrorApi(error)}`);
    } finally {
      setGuardando(false);
    }
  };

  const guardarAnulacionFiscal = async () => {
    if (!formAnulacion.clienteId) {
      alert('⚠️ Seleccione el cliente fiscal asociado al documento.');
      return;
    }
    if (!formAnulacion.numeroControl.trim()) {
      alert('⚠️ Indique el N° de Control preimpreso de la Forma Libre.');
      return;
    }
    const errorPeriodo = validarFechaPeriodo({
      periodo: periodoDocAnulacion,
      fecha: formAnulacion.fecha,
      empresaId
    });
    if (errorPeriodo) {
      alert(`⚠️ ${errorPeriodo}`);
      return;
    }

    const numeroFactura = formAnulacion.numeroFactura.trim() || 'S/N';
    const confirmado = window.confirm(
      'Registrar una Forma Libre / factura anulada.\n\n' +
      `Periodo contable: ${etiquetaPeriodo(periodoDocAnulacion)}\n` +
      `N° Control: ${formAnulacion.numeroControl.trim()}\n` +
      `N° Factura: ${numeroFactura}\n\n` +
      'Se registrará con montos en cero y sin caja, inventario ni comprobante contable.'
    );
    if (!confirmado) return;

    setGuardandoAnulacion(true);
    try {
      const creada = await fiscalApi.crearVentaFiscal({
        empresaId,
        clienteId: Number(formAnulacion.clienteId),
        fechaVenta: `${formAnulacion.fecha}T12:00:00`,
        esFormaLibreAnulada: true,
        observacionAnulacion: formAnulacion.observacionAnulacion.trim() || null,
        numeroControl: formAnulacion.numeroControl.trim(),
        numeroFactura,
        tipoTransaccion: '03',
        tipoMoneda: 'USD',
        tasaDeCambio: 0,
        esCredito: false,
        detalles: []
      });

      alert(`✅ Documento anulado ${creada.numeroFactura || 'S/N'} registrado sin movimientos contables ni de inventario.`);
      setMostrarFormAnulacion(false);
      await cargarVentas();
    } catch (error) {
      console.error('Error registrando la Forma Libre anulada:', error);
      alert(`❌ No se pudo registrar el documento anulado:\n${mensajeErrorApi(error)}`);
    } finally {
      setGuardandoAnulacion(false);
    }
  };

  // -------------------------------------------------------------------------
  // ALTA DE RESUMEN DE VENTAS DE LA MÁQUINA FISCAL (cierre Z, normal o en lote)
  // -------------------------------------------------------------------------
  const guardarResumen = async (continuarSiguiente = false) => {
    const { fecha, numeroControlMaquina, numeroZ, facturaDesde, facturaHasta, exento } = formResumen;
    if (!fecha) { alert('⚠️ Indique la fecha del resumen (cierre Z).'); return; }
    // PERIODO AL QUE AFECTA: la fecha del cierre Z debe caer dentro del
    // periodo elegido y el periodo debe estar ABIERTO (el backend vuelve a
    // validar la regla «fecha ∈ periodo» al crear el documento).
    const errorPeriodo = validarFechaPeriodo({ periodo: periodoDocResumen, fecha, empresaId });
    if (errorPeriodo) { alert(`⚠️ ${errorPeriodo}`); return; }
    if (!numeroControlMaquina.trim()) { alert('⚠️ Indique el N° de control de la máquina fiscal.'); return; }
    if (!numeroZ.trim()) { alert('⚠️ Indique el N° Z.'); return; }
    if (zDuplicadoEnMaquina) {
      alert(`⛔ El cierre Z N° ${numeroZ.trim()} ya está registrado para la máquina ${numeroControlMaquina.trim()}.`);
      return;
    }
    if (!facturaDesde.trim() || !facturaHasta.trim()) { alert('⚠️ Indique el rango de facturas del resumen (Desde/Hasta).'); return; }
    if (/^\d+$/.test(facturaDesde.trim()) && /^\d+$/.test(facturaHasta.trim())
      && Number(facturaDesde.trim()) > Number(facturaHasta.trim())) {
      alert('⚠️ La factura «Desde» no puede ser mayor que la «Hasta».');
      return;
    }

    // El resumen Z se almacena SIEMPRE en Bs. (moneda fiscal; modelo
    // ResumenVentaFiscal). Si el usuario capturó en $ (opción), se convierten
    // a Bs. el exento y cada base por alícuota; el backend recalcula el IVA
    // por línea y deriva los totales (cuadre de la partida doble).
    const enDolares = monedaCapturaResumen === 'USD';
    if (enDolares && tasaCambio <= 1) {
      alert('⚠️ Convertir la captura en $ a Bs. requiere una tasa de cambio válida (mayor que 1) en la configuración global (empresa/periodo).');
      return;
    }
    const aBs = (v) => Math.round((Number(v) || 0) * tasaCambio * 100) / 100;
    const montoExento = enDolares ? aBs(exento) : Number(exento) || 0;
    // Detalle por alícuota (Bs. exactos): líneas con base > 0; el IVA de cada
    // línea se redondea igual que en el servidor (2 decimales).
    const detalleZ = lineasResumen
      .map((l) => ({
        tasaIVA: Number(l.tasaIVA),
        baseBs: enDolares ? aBs(l.base) : Number(l.base) || 0
      }))
      .filter((l) => l.baseBs > 0);
    const montoBase = detalleZ.reduce((s, l) => s + l.baseBs, 0);
    const montoIva = detalleZ.reduce(
      (s, l) => s + Math.round(l.baseBs * (l.tasaIVA / 100) * 100) / 100, 0);
    if (montoExento + montoBase + montoIva <= 0) {
      alert('⚠️ Registre las ventas exentas y/o al menos una línea de base gravada por alícuota (8%, 16% o 31%).');
      return;
    }

    const detalleTexto = detalleZ
      .map((l) => `Base ${l.tasaIVA}%: ${fmt(l.baseBs)}`)
      .join(' · ');

    // En modo lote rápido se omite el diálogo de confirmación para transcribir en segundos
    if (!continuarSiguiente) {
      const confirmado = window.confirm(
        `Registrar el resumen de ventas Z ${numeroZ} (${facturaDesde} – ${facturaHasta}) por ${fmt(montoExento + montoBase + montoIva)} Bs.` +
        `\nPeriodo contable: ${etiquetaPeriodo(periodoDocResumen)}` +
        (enDolares
          ? ` (capturado en $ y convertido con la tasa ${fmt(tasaCambio)})`
          : ' (moneda fiscal)') +
        (detalleTexto ? `\n\nAlícuotas: ${detalleTexto}` : '') + '\n\n' +
        'Documento declarativo del Libro de Ventas SENIAT: NO afecta caja ni inventario.' +
        (contabilizarResumenAuto ? '\nSe generará además UN comprobante contable por resumen (Debe Caja | Haber Ingresos + IVA).' : '')
      );
      if (!confirmado) return;
    }

    setGuardandoResumen(true);
    try {
      const serialNorm = numeroControlMaquina.trim().toUpperCase();
      const creado = await fiscalApi.crearResumenVenta({
        empresaId,
        maquinaFiscalId: maquinaSeleccionada?.id ?? null,
        fecha: `${fecha}T12:00:00`,
        numeroControlMaquina: serialNorm,
        numeroZ: numeroZ.trim(),
        facturaDesde: facturaDesde.trim(),
        facturaHasta: facturaHasta.trim(),
        exento: montoExento,
        baseGravada: montoBase,
        iva: montoIva,
        total: montoExento + montoBase + montoIva,
        tipoTransaccion: formResumen.tipoTransaccion,
        // Desglose por alícuota del cierre (Bs. exactos): el backend deriva
        // los totales desde estas líneas (cuadre de la partida doble).
        detalles: detalleZ
      });

      if (contabilizarResumenAuto && creado?.id) {
        try {
          const resp = await fiscalApi.contabilizarResumenVenta(creado.id);
          if (!resp.generada) alert(`⚠️ Resumen registrado, pero el comprobante no se generó:\n${resp.advertencia || resp.mensaje || ''}${guiaCuentasBase(resp.advertencia)}`);
        } catch (errorC) {
          alert(`⚠️ Resumen registrado; el comprobante contable falló:\n${mensajeErrorApi(errorC)}`);
        }
      }

      // Actualiza el estado del maestro de máquinas en segundo plano
      await cargarMaquinasEmpresa();

      if (continuarSiguiente) {
        const siguienteZ = incrementarCorrelativo(numeroZ.trim());
        const siguienteDesde = incrementarCorrelativo(facturaHasta.trim());
        const siguienteFecha = siguienteDiaAcotado(fecha, periodoDocResumen);

        setFormResumen((prev) => ({
          ...prev,
          fecha: siguienteFecha,
          numeroControlMaquina: serialNorm,
          numeroZ: siguienteZ,
          facturaDesde: siguienteDesde,
          facturaHasta: '',
          exento: ''
        }));
        setLineasResumen([{ tasaIVA: 16, base: '' }]);
        setTimeout(() => inputFacturaHastaRef.current?.focus(), 60);
      } else {
        alert('✅ Resumen de ventas de la máquina fiscal registrado.');
        setMostrarResumen(false);
      }

      if (mostrarConsultas || mostrarReporte) {
        await cargarVentas();
      }
    } catch (error) {
      console.error('Error creando el resumen de ventas:', error);
      alert(`❌ No se pudo registrar el resumen:\n${mensajeErrorApi(error)}`);
    } finally {
      setGuardandoResumen(false);
    }
  };

  const contabilizarResumen = async (r) => {
    const confirmado = window.confirm(
      `Generar el comprobante contable del resumen Z ${r.numeroZ} (${r.facturaDesde} – ${r.facturaHasta})?\n\n` +
      'Partida doble: Debe Caja | Haber Ingresos + IVA Débito Fiscal. Idempotente: no se duplicará.'
    );
    if (!confirmado) return;

    setProcesandoId(`R${r.id}`);
    try {
      const resp = await fiscalApi.contabilizarResumenVenta(r.id);
      if (resp.generada) {
        alert(`✅ Comprobante ${resp.numeroComprobante} generado.\nDebe/Haber: ${fmt(resp.totalDebe)} Bs.`);
      } else {
        alert(`⚠️ ${resp.mensaje || 'No se generó el comprobante.'}\n${resp.advertencia || ''}${guiaCuentasBase(resp.advertencia)}`);
      }
      await cargarVentas();
    } catch (error) {
      console.error('Error contabilizando el resumen de ventas:', error);
      alert(`❌ No se pudo contabilizar el resumen:\n${mensajeErrorApi(error)}`);
    } finally {
      setProcesandoId(null);
    }
  };

  // Estructura del reporte (Libro de Ventas) para la vista previa y la
  // exportación a PDF/Excel; se recalcula con los datos actualmente cargados.
  const reporteLibro = estructuraLibroVentas({
    empresa: empresaActiva,
    periodo: periodoActivo,
    totales: totalesLibro,
    documentos: documentosLibro
  });

  const hayContexto = Boolean(empresaId && fechaInicio && fechaFin);

  return (
    <div style={{ padding: '24px', color: '#e2e8f0', minHeight: '80vh' }}>
      {/* Modal del Maestro de Máquinas Fiscales */}
      {mostrarModalMaquinas && (
        <ModalMaquinasFiscales
          empresaId={empresaId}
          maquinas={maquinasFiscales}
          onClose={() => setMostrarModalMaquinas(false)}
          onGuardado={async (serialGuardado) => {
            const listaActualizada = await cargarMaquinasEmpresa();
            if (serialGuardado) {
              aplicarMaquinaAlFormulario(serialGuardado, listaActualizada);
            }
          }}
        />
      )}

      {/* Modal de alta rápida de cliente (registrar RIF sin salir del libro) */}
      {modalClienteRapido && (
        <div style={{ position: 'fixed', inset: 0, background: 'rgba(0,0,0,0.6)', display: 'flex', alignItems: 'center', justifyContent: 'center', zIndex: 1000, padding: '16px' }}>
          <div style={{ background: '#1e293b', border: '1px solid #334155', borderRadius: '12px', padding: '20px', width: '100%', maxWidth: '420px' }}>
            <h3 style={{ margin: '0 0 4px 0', color: '#60a5fa', fontSize: '1.05rem' }}>➕ Nuevo cliente fiscal</h3>
            <p style={{ margin: '0 0 16px 0', color: '#94a3b8', fontSize: '0.78rem' }}>
              Registre el RIF y la razón social; quedará en la empresa activa y asignado al formulario abierto.
            </p>
            <div style={{ display: 'grid', gap: '12px' }}>
              <div>
                <label style={{ fontSize: '0.75rem', color: '#94a3b8' }}>RIF / CI *</label>
                <input type="text" value={clienteNuevo.rif} onChange={(e) => setClienteNuevo({ ...clienteNuevo, rif: e.target.value.toUpperCase() })} placeholder="J-00000000-0 ó V-00000000-0" style={{ ...inputChico, width: '100%' }} />
              </div>
              <div>
                <label style={{ fontSize: '0.75rem', color: '#94a3b8' }}>Nombre / Razón Social *</label>
                <input type="text" value={clienteNuevo.nombre} onChange={(e) => setClienteNuevo({ ...clienteNuevo, nombre: e.target.value })} placeholder="Razón social o nombre" style={{ ...inputChico, width: '100%' }} />
              </div>
            </div>
            <div style={{ display: 'flex', gap: '10px', marginTop: '20px' }}>
              <button type="button" onClick={() => { setModalClienteRapido(false); setClienteNuevo({ nombre: '', rif: '' }); }} style={{ flex: 1, background: '#475569', color: '#fff', border: 'none', borderRadius: '8px', padding: '10px', cursor: 'pointer', fontWeight: 'bold' }}>Cancelar</button>
              <button type="button" onClick={altaClienteRapido} disabled={guardandoClienteRapido} style={{ flex: 1, background: '#2563eb', color: '#fff', border: 'none', borderRadius: '8px', padding: '10px', cursor: guardandoClienteRapido ? 'wait' : 'pointer', fontWeight: 'bold', opacity: guardandoClienteRapido ? 0.6 : 1 }}>
                {guardandoClienteRapido ? '⏳ Creando…' : '💾 Crear y asignar'}
              </button>
            </div>
          </div>
        </div>
      )}

      {/* Cabecera con el contexto global (empresa/periodo) que rige el libro */}
      <div style={{
        display: 'flex', justifyContent: 'space-between', alignItems: 'center', flexWrap: 'wrap', gap: '12px',
        background: '#1e293b', padding: '16px 20px', borderRadius: '12px', border: '1px solid #334155', marginBottom: '20px'
      }}>
        <div>
          <h2 style={{ margin: '0 0 4px 0', color: '#f87171', fontSize: '1.2rem' }}>📕 Libro de Ventas · IVA (SENIAT)</h2>
          <span style={{ color: '#94a3b8', fontSize: '0.85rem' }}>
            🏢 <b style={{ color: '#60a5fa' }}>{empresaActiva?.razonSocial || empresaActiva?.nombre || '—'}</b>
            {' · '}📅 {formatearFecha(fechaInicio)} al {formatearFecha(fechaFin)}
            {' · '}<b style={{ color: '#fbbf24' }}>{periodoActivo?.nombre || 'Sin periodo'}</b>
          </span>
        </div>
        <div style={{ display: 'flex', gap: '10px' }}>
          <button
            onClick={abrirFormVentaFiscal}
            disabled={!hayContexto || cargando}
            style={{
              background: '#059669', color: '#fff', border: 'none', borderRadius: '8px',
              padding: '10px 16px', cursor: hayContexto && !cargando ? 'pointer' : 'not-allowed',
              fontWeight: 'bold', opacity: hayContexto ? 1 : 0.5
            }}
            title="Registrar una factura fiscal única en Bs. (moneda fiscal; con opción de captura en $) — declarativa, sin caja ni inventario"
          >
            ➕ Factura única
          </button>
          <button
            onClick={abrirFormAnulacionFiscal}
            disabled={!hayContexto || cargando || guardandoAnulacion}
            style={{
              background: '#b91c1c', color: '#fff', border: 'none', borderRadius: '8px',
              padding: '10px 16px', cursor: hayContexto && !cargando ? 'pointer' : 'not-allowed',
              fontWeight: 'bold', opacity: hayContexto ? 1 : 0.5
            }}
            title="Registrar N° de Control de una Forma Libre dañada/inutilizada o una factura anulada"
          >
            🚫 N° Control Anulado
          </button>
          <button
            onClick={abrirFormResumen}
            disabled={!hayContexto || cargando}
            style={{
              background: '#7c3aed', color: '#fff', border: 'none', borderRadius: '8px',
              padding: '10px 16px', cursor: hayContexto && !cargando ? 'pointer' : 'not-allowed',
              fontWeight: 'bold', opacity: hayContexto ? 1 : 0.5
            }}
            title="Registrar el resumen de ventas de la máquina fiscal (N° Z + rango de facturas)"
          >
            📋 Resumen de ventas
          </button>
          <button
            onClick={alternarConsultas}
            disabled={!hayContexto}
            style={{
              background: mostrarConsultas ? '#0ea5e9' : '#2563eb', color: '#fff', border: 'none', borderRadius: '8px',
              padding: '10px 16px', cursor: hayContexto ? 'pointer' : 'not-allowed', fontWeight: 'bold',
              opacity: hayContexto ? 1 : 0.5
            }}
            title="Consultar y editar los documentos del libro del periodo (carga bajo demanda)"
          >
            {mostrarConsultas ? '📋 Cerrar consultas' : '🔍 Consultas y edición'}
          </button>
          <button
            onClick={() => setMostrarReporte(!mostrarReporte)}
            disabled={!hayContexto}
            style={{
              background: mostrarReporte ? '#f59e0b' : '#d97706', color: '#fff', border: 'none', borderRadius: '8px',
              padding: '10px 16px', cursor: hayContexto ? 'pointer' : 'not-allowed', fontWeight: 'bold',
              opacity: hayContexto ? 1 : 0.5
            }}
            title="Vista previa del Libro de Ventas con exportación a PDF y Excel"
          >
            {mostrarReporte ? '📄 Cerrar reportes' : '📊 Reportes'}
          </button>
          {mostrarConsultas && (
            <button
              onClick={cargarVentas}
              disabled={cargando}
              style={{
                background: '#475569', color: '#fff', border: 'none', borderRadius: '8px',
                padding: '10px 16px', cursor: cargando ? 'wait' : 'pointer', fontWeight: 'bold'
              }}
            >
              {cargando ? '⏳ Cargando…' : '🔄 Recargar'}
            </button>
          )}
        </div>
      </div>

      {!hayContexto ? (
        <div style={{ background: '#1e293b', border: '1px solid #f59e0b', color: '#fcd34d', padding: '16px', borderRadius: '10px' }}>
          ⚠️ Seleccione una empresa y un periodo contable en el menú lateral para cargar el Libro de Ventas.
        </div>
      ) : (
        <>
          {/* --- FORMULARIO DE ALTA DE VENTA FISCAL (sin caja/inventario) --- */}
          {mostrarForm && (
            <div style={{ background: '#1e293b', border: '1px solid #16a34a', borderRadius: '12px', padding: '20px', marginBottom: '20px' }}>
              <h3 style={{ margin: '0 0 4px 0', color: '#34d399', fontSize: '1.05rem' }}>➕ Factura única (venta fiscal)</h3>
              <p style={{ margin: '0 0 14px 0', color: '#94a3b8', fontSize: '0.8rem' }}>
                Documento declarativo por factura: NO afecta el Punto de Venta ni el inventario (sin caja, sin descuento de stock, sin kardex).
                Las líneas se registran por <b>categorías de ingreso</b> (conceptos contables de la empresa), no por productos.
                La captura es en <b>Bs. (moneda fiscal del Libro de Ventas, prioridad)</b>, con opción de digitación en $ que se
                convierte a Bs. con la tasa del día.
              </p>

              <div style={{ display: 'grid', gridTemplateColumns: 'repeat(auto-fit, minmax(170px, 1fr))', gap: '12px', marginBottom: '14px' }}>
                <div>
                  <label style={{ fontSize: '0.75rem', color: '#94a3b8' }}>Fecha</label>
                  <input
                    type="date"
                    value={formVenta.fecha}
                    min={diaIso(periodoDocVenta?.fechaInicio)}
                    max={diaIso(periodoDocVenta?.fechaFin)}
                    onChange={(e) => cambiarFechaFormVenta(e.target.value)}
                    style={inputChico}
                  />
                </div>
                <div>
                  <SelectorPeriodoDoc
                    periodos={periodos}
                    periodoId={formVenta.periodoId}
                    onChange={cambiarPeriodoFormVenta}
                  />
                </div>
                <div>
                  <label style={{ fontSize: '0.75rem', color: '#94a3b8' }}>Cliente</label>
                  <div style={{ display: 'flex', gap: '6px' }}>
                    <select value={formVenta.clienteId} onChange={(e) => setFormVenta({ ...formVenta, clienteId: e.target.value })} style={{ ...inputChico, flex: 1, minWidth: 0 }}>
                      <option value="">Seleccione…</option>
                      {clientes.map((c) => (
                        <option key={c.id} value={c.id}>{c.nombre} ({c.rif || 'S/RIF'})</option>
                      ))}
                    </select>
                    <button
                      type="button"
                      onClick={() => abrirAltaClienteRapida('venta')}
                      title="Alta rápida de cliente (nuevo RIF) sin salir del libro fiscal"
                      style={{ background: '#2563eb', color: '#fff', border: 'none', borderRadius: '6px', padding: '0 12px', cursor: 'pointer', fontWeight: 'bold', whiteSpace: 'nowrap' }}
                    >
                      ➕
                    </button>
                  </div>
                  {clientes.length === 0 && (
                    <span style={{ fontSize: '0.7rem', color: '#fbbf24', display: 'block', marginTop: '4px' }}>
                      No hay clientes en esta empresa. Use ➕ para dar de alta un RIF nuevo.
                    </span>
                  )}
                </div>
                <div>
                  <label style={{ fontSize: '0.75rem', color: '#94a3b8' }}>Tipo (SENIAT)</label>
                  <select value={formVenta.tipoTransaccion} onChange={(e) => setFormVenta({ ...formVenta, tipoTransaccion: e.target.value })} style={inputChico}>
                    {TIPOS_TRANSACCION.map((t) => <option key={t.valor} value={t.valor}>{t.etiqueta}</option>)}
                  </select>
                </div>
                <div>
                  <label style={{ fontSize: '0.75rem', color: '#94a3b8' }}>N° Control</label>
                  <input type="text" value={formVenta.numeroControl} onChange={(e) => setFormVenta({ ...formVenta, numeroControl: e.target.value })} placeholder="00-000000" style={inputChico} />
                </div>
                <div>
                  <label style={{ fontSize: '0.75rem', color: '#94a3b8' }}>Moneda de captura</label>
                  <select value={monedaCaptura} onChange={(e) => cambiarMonedaCaptura(e.target.value)} style={inputChico}>
                    {/* Prioridad a la moneda fiscalizable: Bs. es la primera opción */}
                    <option value="VES">Bs. (moneda fiscal)</option>
                    <option value="USD">$ (USD, opcional)</option>
                  </select>
                </div>
              </div>

              {/* Aviso: el documento afecta a un periodo distinto del contexto */}
              {avisoPeriodoDistinto(periodoDocVenta, periodoActivo) && (
                <div style={{ background: '#3a2f05', border: '1px solid #f59e0b', color: '#fcd34d', padding: '8px 12px', borderRadius: '8px', fontSize: '0.78rem', marginBottom: '14px' }}>
                  ⚠️ {avisoPeriodoDistinto(periodoDocVenta, periodoActivo)}
                </div>
              )}

              {/* Mini-formulario de líneas por CONCEPTO DE INGRESO (sin inventario) */}
              <div style={{ background: '#0f172a', padding: '12px', borderRadius: '8px', border: '1px solid #334155', marginBottom: '14px', display: 'flex', gap: '10px', alignItems: 'flex-end', flexWrap: 'wrap' }}>
                <div style={{ flex: '1 1 200px' }}>
                  <label style={{ fontSize: '0.75rem', color: '#94a3b8' }}>Categoría de Ingreso</label>
                  <select
                    value={nuevaLinea.conceptoId}
                    onChange={(e) => {
                      const concepto = conceptosIngreso.find((c) => String(c.id) === e.target.value);
                      setNuevaLinea({
                        ...nuevaLinea,
                        conceptoId: e.target.value,
                        descripcion: concepto ? concepto.nombreConcepto : '' // Autocompleta la descripción
                      });
                    }}
                    style={{ ...inputChico, width: '100%' }}
                  >
                    <option value="">Seleccione…</option>
                    {conceptosIngreso.map((c) => (
                      <option key={c.id} value={c.id}>{c.nombreConcepto} (Cta: {c.cuentaContable})</option>
                    ))}
                  </select>
                </div>

                <div style={{ flex: '2 1 250px' }}>
                  <label style={{ fontSize: '0.75rem', color: '#94a3b8' }}>Descripción (Libre)</label>
                  <input
                    type="text"
                    value={nuevaLinea.descripcion}
                    onChange={(e) => setNuevaLinea({ ...nuevaLinea, descripcion: e.target.value })}
                    placeholder="Ej: Facturación mensual Internet"
                    style={{ ...inputChico, width: '100%' }}
                  />
                </div>

                <div style={{ width: '70px' }}>
                  <label style={{ fontSize: '0.75rem', color: '#94a3b8' }}>Cant.</label>
                  <input
                    type="number"
                    min="0.01"
                    step="0.01"
                    value={nuevaLinea.cantidad}
                    onChange={(e) => setNuevaLinea({ ...nuevaLinea, cantidad: e.target.value })}
                    style={{ ...inputChico, width: '100%' }}
                  />
                </div>

                <div style={{ width: '105px' }}>
                  <label style={{ fontSize: '0.75rem', color: '#94a3b8' }}>Precio {simbolo(monedaCaptura)}</label>
                  <input
                    type="number"
                    min="0"
                    step="0.01"
                    value={nuevaLinea.precio}
                    onChange={(e) => setNuevaLinea({ ...nuevaLinea, precio: e.target.value })}
                    style={{ ...inputChico, width: '100%' }}
                  />
                </div>

                <div style={{ width: '70px' }}>
                  <label style={{ fontSize: '0.75rem', color: '#94a3b8' }}>IVA %</label>
                  <select
                    value={nuevaLinea.tasaIVA}
                    onChange={(e) => setNuevaLinea({ ...nuevaLinea, tasaIVA: Number(e.target.value) })}
                    style={{ ...inputChico, width: '100%' }}
                  >
                    <option value={0}>0%</option>
                    <option value={8}>8%</option>
                    <option value={16}>16%</option>
                    <option value={31}>31%</option>
                  </select>
                </div>

                <button
                  type="button"
                  onClick={agregarLineaNueva}
                  style={{ background: '#2563eb', color: '#fff', border: 'none', borderRadius: '6px', padding: '6px 12px', height: '31px', cursor: 'pointer', fontWeight: 'bold' }}
                >
                  + Agregar
                </button>
              </div>

              {lineas.length > 0 && (
                <table style={{ width: '100%', borderCollapse: 'collapse', fontSize: '0.8rem', marginBottom: '12px' }}>
                  <thead>
                    <tr style={{ color: '#93c5fd', textAlign: 'left' }}>
                      <th style={{ padding: '6px' }}>Concepto / Descripción</th>
                      <th style={{ padding: '6px' }}>Cant.</th>
                      <th style={{ padding: '6px' }}>Precio {simbolo(monedaCaptura)}</th>
                      <th style={{ padding: '6px' }}>IVA %</th>
                      <th style={{ padding: '6px', textAlign: 'right' }}>Subtotal</th>
                      <th style={{ padding: '6px' }}></th>
                    </tr>
                  </thead>
                  <tbody>
                    {lineas.map((l, idx) => {
                      const conceptoLinea = conceptosIngreso.find((c) => String(c.id) === String(l.conceptoId));
                      return (
                      <tr key={`linea-${idx}`} style={{ borderTop: '1px solid #1f2937' }}>
                        <td style={{ padding: '6px' }}>
                          {l.descripcion || '—'}
                          {conceptoLinea && (
                            <span style={{ display: 'block', color: '#64748b', fontSize: '0.72rem' }}>
                              {conceptoLinea.nombreConcepto} · Cta {conceptoLinea.cuentaContable}
                            </span>
                          )}
                        </td>
                        <td style={{ padding: '6px' }}>
                          <input type="number" min="0.001" step="0.001" value={l.cantidad} onChange={(e) => modificarLinea(idx, 'cantidad', e.target.value)} style={{ ...inputChico, width: '80px' }} />
                        </td>
                        <td style={{ padding: '6px' }}>
                          <input type="number" min="0" step="0.01" value={l.precio} onChange={(e) => modificarLinea(idx, 'precio', e.target.value)} style={{ ...inputChico, width: '90px' }} />
                        </td>
                        <td style={{ padding: '6px' }}>
                          <select value={l.tasaIVA} onChange={(e) => modificarLinea(idx, 'tasaIVA', Number(e.target.value))} style={inputChico}>
                            <option value={0}>0%</option>
                            <option value={8}>8%</option>
                            <option value={16}>16%</option>
                            <option value={31}>31%</option>
                          </select>
                        </td>
                        <td style={{ padding: '6px', textAlign: 'right' }}>{simbolo(monedaCaptura)} {(Number(l.precio) * Number(l.cantidad)).toFixed(2)}</td>
                        <td style={{ padding: '6px', textAlign: 'center' }}>
                          <button onClick={() => quitarLinea(idx)} title="Quitar línea" style={{ background: '#7f1d1d', color: '#fff', border: 'none', borderRadius: '5px', padding: '3px 8px', cursor: 'pointer' }}>🗑️</button>
                        </td>
                      </tr>
                      );
                    })}
                  </tbody>
                </table>
              )}

              <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', flexWrap: 'wrap', gap: '12px' }}>
                <div style={{ fontSize: '0.9rem' }}>
                  <b>Base:</b> {simbolo(monedaCaptura)} {totalesForm.subtotal.toFixed(2)} ·{' '}
                  <b>IVA:</b> {simbolo(monedaCaptura)} {totalesForm.iva.toFixed(2)} ·{' '}
                  <b style={{ color: '#34d399', fontSize: '1.05rem' }}>{simbolo(monedaCaptura)} {totalesForm.total.toFixed(2)}</b>
                  {monedaCaptura === 'VES' ? (
                    <span style={{ color: '#94a3b8', fontSize: '0.78rem' }}> · registrada en Bs. (moneda fiscal)</span>
                  ) : (
                    <span style={{ color: '#94a3b8', fontSize: '0.78rem' }}>
                      {' '}≈ Bs. {(totalesForm.total * tasaCambio).toFixed(2)} (tasa {fmt(tasaCambio)})
                    </span>
                  )}
                </div>
                <div style={{ display: 'flex', gap: '10px', alignItems: 'center' }}>
                  <label style={{ fontSize: '0.8rem', color: '#cbd5e1', display: 'flex', gap: '6px', alignItems: 'center' }}>
                    <input type="checkbox" checked={contabilizarAuto} onChange={(e) => setContabilizarAuto(e.target.checked)} />
                    🧾 Contabilizar automáticamente
                  </label>
                  <button onClick={() => setMostrarForm(false)} style={{ background: '#475569', color: '#fff', border: 'none', borderRadius: '8px', padding: '9px 16px', cursor: 'pointer', fontWeight: 'bold' }}>Cancelar</button>
                  <button onClick={guardarVentaFiscal} disabled={guardando} style={{ background: '#16a34a', color: '#fff', border: 'none', borderRadius: '8px', padding: '9px 18px', cursor: guardando ? 'wait' : 'pointer', fontWeight: 'bold', opacity: guardando ? 0.6 : 1 }}>
                    {guardando ? '⏳ Guardando…' : '💾 Guardar venta fiscal'}
                  </button>
                </div>
              </div>
            </div>
          )}

          {mostrarFormAnulacion && (
            <div style={{ background: '#1e293b', border: '1px solid #ef4444', borderRadius: '12px', padding: '18px', marginBottom: '20px' }}>
              <h3 style={{ margin: '0 0 4px 0', color: '#f87171', fontSize: '1.05rem' }}>🚫 N° Control Anulado</h3>
              <p style={{ margin: '0 0 14px 0', color: '#94a3b8', fontSize: '0.8rem' }}>
                Registre la Forma Libre dañada/inutilizada o la factura anulada. No genera montos, movimientos ni asiento contable.
              </p>
              <div style={{ display: 'grid', gridTemplateColumns: 'repeat(auto-fit, minmax(170px, 1fr))', gap: '12px', marginBottom: '14px' }}>
                <div>
                  <label style={{ fontSize: '0.75rem', color: '#94a3b8' }}>Fecha *</label>
                  <input
                    type="date"
                    value={formAnulacion.fecha}
                    min={diaIso(periodoDocAnulacion?.fechaInicio)}
                    max={diaIso(periodoDocAnulacion?.fechaFin)}
                    onChange={(e) => cambiarFechaFormAnulacion(e.target.value)}
                    style={inputChico}
                  />
                </div>
                <div>
                  <SelectorPeriodoDoc
                    periodos={periodos}
                    periodoId={formAnulacion.periodoId}
                    onChange={cambiarPeriodoFormAnulacion}
                  />
                </div>
                <div>
                  <label style={{ fontSize: '0.75rem', color: '#94a3b8' }}>Cliente *</label>
                  <div style={{ display: 'flex', gap: '6px' }}>
                    <select
                      value={formAnulacion.clienteId}
                      onChange={(e) => setFormAnulacion((prev) => ({ ...prev, clienteId: e.target.value }))}
                      style={{ ...inputChico, flex: 1, minWidth: 0 }}
                      required
                    >
                      <option value="">Seleccione…</option>
                      {clientes.map((c) => (
                        <option key={c.id} value={c.id}>{c.nombre} ({c.rif || 'S/RIF'})</option>
                      ))}
                    </select>
                    <button
                      type="button"
                      onClick={() => abrirAltaClienteRapida('anulacion')}
                      title="Alta rápida de cliente con RIF"
                      style={{ background: '#2563eb', color: '#fff', border: 'none', borderRadius: '6px', padding: '0 12px', cursor: 'pointer', fontWeight: 'bold' }}
                    >
                      ➕
                    </button>
                  </div>
                </div>
                <div>
                  <label style={{ fontSize: '0.75rem', color: '#94a3b8' }}>N° Control *</label>
                  <input
                    type="text"
                    value={formAnulacion.numeroControl}
                    onChange={(e) => setFormAnulacion((prev) => ({ ...prev, numeroControl: e.target.value }))}
                    placeholder="Correlativo preimpreso"
                    maxLength={20}
                    style={inputChico}
                    required
                  />
                </div>
                <div>
                  <label style={{ fontSize: '0.75rem', color: '#94a3b8' }}>N° Factura</label>
                  <input
                    type="text"
                    value={formAnulacion.numeroFactura}
                    onChange={(e) => setFormAnulacion((prev) => ({ ...prev, numeroFactura: e.target.value }))}
                    placeholder="S/N"
                    maxLength={20}
                    style={inputChico}
                  />
                </div>
                <div>
                  <label style={{ fontSize: '0.75rem', color: '#94a3b8' }}>Motivo de anulación</label>
                  <input
                    type="text"
                    value={formAnulacion.observacionAnulacion}
                    onChange={(e) => setFormAnulacion((prev) => ({ ...prev, observacionAnulacion: e.target.value }))}
                    placeholder="Ej. Dañado por atasco de impresora"
                    maxLength={500}
                    style={inputChico}
                  />
                </div>
              </div>
              {avisoPeriodoDistinto(periodoDocAnulacion, periodoActivo) && (
                <div style={{ background: '#3a2f05', border: '1px solid #f59e0b', color: '#fcd34d', padding: '8px 12px', borderRadius: '8px', fontSize: '0.78rem', marginBottom: '14px' }}>
                  ⚠️ {avisoPeriodoDistinto(periodoDocAnulacion, periodoActivo)}
                </div>
              )}
              <div style={{ display: 'flex', justifyContent: 'flex-end', gap: '10px' }}>
                <button
                  type="button"
                  onClick={() => setMostrarFormAnulacion(false)}
                  disabled={guardandoAnulacion}
                  style={{ background: '#475569', color: '#fff', border: 'none', borderRadius: '8px', padding: '9px 16px', cursor: 'pointer', fontWeight: 'bold' }}
                >
                  Cancelar
                </button>
                <button
                  type="button"
                  onClick={guardarAnulacionFiscal}
                  disabled={guardandoAnulacion}
                  style={{ background: '#b91c1c', color: '#fff', border: 'none', borderRadius: '8px', padding: '9px 16px', cursor: guardandoAnulacion ? 'wait' : 'pointer', fontWeight: 'bold', opacity: guardandoAnulacion ? 0.6 : 1 }}
                >
                  {guardandoAnulacion ? '⏳ Guardando…' : '💾 Registrar anulación'}
                </button>
              </div>
            </div>
          )}

          {/* --- FORMULARIO DE RESUMEN DE VENTAS DE LA MÁQUINA FISCAL (cierre Z) --- */}
          {mostrarResumen && (
            <div style={{ background: '#1e293b', border: '1px solid #7c3aed', borderRadius: '12px', padding: '20px', marginBottom: '20px' }}>
              <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'flex-start', flexWrap: 'wrap', gap: '10px', marginBottom: '12px' }}>
                <div>
                  <h3 style={{ margin: '0 0 4px 0', color: '#a78bfa', fontSize: '1.05rem' }}>
                    📋 Resumen de ventas · máquina fiscal (cierre Z)
                  </h3>
                  <p style={{ margin: 0, color: '#94a3b8', fontSize: '0.8rem' }}>
                    Seleccione la máquina fiscal para autocompletar el correlativo Z y la factura inicial. NO afecta caja ni inventario.
                  </p>
                </div>
                <button
                  type="button"
                  onClick={() => setMostrarModalMaquinas(true)}
                  style={{
                    background: '#312e81', color: '#c7d2fe', border: '1px solid #4f46e5',
                    borderRadius: '8px', padding: '6px 12px', cursor: 'pointer', fontSize: '0.78rem', fontWeight: 'bold'
                  }}
                >
                  ⚙️ Gestionar máquinas ({maquinasActivas.length})
                </button>
              </div>

              {/* Banner informativo de continuidad de la máquina seleccionada */}
              {maquinaSeleccionada && (
                <div style={{
                  background: '#172554', border: '1px solid #1d4ed8', color: '#bfdbfe',
                  padding: '8px 12px', borderRadius: '8px', fontSize: '0.78rem', marginBottom: '12px',
                  display: 'flex', justifyContent: 'space-between', flexWrap: 'wrap', gap: '8px'
                }}>
                  <span>
                    🖨️ <b>{maquinaSeleccionada.alias}</b> ({maquinaSeleccionada.numeroControl})
                  </span>
                  <span>
                    Último cierre: <b>Z {maquinaSeleccionada.ultimoNumeroZ || '—'}</b> · Última factura: <b>{maquinaSeleccionada.ultimaFacturaHasta || '—'}</b>
                  </span>
                </div>
              )}

              <div style={{ display: 'grid', gridTemplateColumns: 'repeat(auto-fit, minmax(160px, 1fr))', gap: '12px', marginBottom: '14px' }}>
                <div>
                  <label style={{ fontSize: '0.75rem', color: '#94a3b8' }}>Fecha (cierre Z)</label>
                  <input
                    type="date"
                    value={formResumen.fecha}
                    min={diaIso(periodoDocResumen?.fechaInicio)}
                    max={diaIso(periodoDocResumen?.fechaFin)}
                    onChange={(e) => cambiarFechaFormResumen(e.target.value)}
                    style={inputChico}
                  />
                </div>
                <div>
                  <SelectorPeriodoDoc
                    periodos={periodos}
                    periodoId={formResumen.periodoId}
                    onChange={cambiarPeriodoFormResumen}
                  />
                </div>
                {/* Selector del Maestro de Máquinas Fiscales */}
                <div style={{ gridColumn: 'span 2', minWidth: '230px' }}>
                  <label style={{ fontSize: '0.75rem', color: '#94a3b8' }}>
                    Máquina Fiscal (N° Control) {cargandoMaquinas && '⏳'}
                  </label>
                  {maquinasActivas.length > 0 ? (
                    <div style={{ display: 'flex', gap: '6px' }}>
                      <select
                        value={maquinaSeleccionada ? maquinaSeleccionada.numeroControl : '__NUEVA__'}
                        onChange={(e) => {
                          if (e.target.value === '__NUEVA__') {
                            setMostrarModalMaquinas(true);
                          } else {
                            aplicarMaquinaAlFormulario(e.target.value, maquinasFiscales);
                          }
                        }}
                        style={inputChico}
                      >
                        <option value="">Seleccione máquina…</option>
                        {maquinasActivas.map((m) => (
                          <option key={m.id} value={m.numeroControl}>
                            {m.numeroControl} — {m.alias} {m.ultimoNumeroZ ? `(Últ. Z: ${m.ultimoNumeroZ})` : ''}
                          </option>
                        ))}
                        <option value="__NUEVA__">➕ Registrar otra máquina fiscal…</option>
                      </select>
                    </div>
                  ) : (
                    <div style={{ display: 'flex', gap: '6px' }}>
                      <input
                        type="text"
                        value={formResumen.numeroControlMaquina}
                        onChange={(e) => setFormResumen({ ...formResumen, numeroControlMaquina: e.target.value.toUpperCase() })}
                        placeholder="Z1F0006326"
                        style={inputChico}
                      />
                      <button
                        type="button"
                        onClick={() => setMostrarModalMaquinas(true)}
                        style={{ background: '#4f46e5', color: '#fff', border: 'none', borderRadius: '6px', padding: '0 10px', cursor: 'pointer', whiteSpace: 'nowrap', fontSize: '0.75rem' }}
                        title="Configurar maestro de máquinas"
                      >
                        + Maestro
                      </button>
                    </div>
                  )}
                </div>
                <div>
                  <label style={{ fontSize: '0.75rem', color: '#94a3b8' }}>
                    N° Z {maquinaSeleccionada?.siguienteNumeroZ && <span style={{ color: '#a78bfa' }}>(sug: {maquinaSeleccionada.siguienteNumeroZ})</span>}
                  </label>
                  <input
                    type="text"
                    value={formResumen.numeroZ}
                    onChange={(e) => setFormResumen({ ...formResumen, numeroZ: e.target.value })}
                    placeholder="0163"
                    style={{
                      ...inputChico,
                      borderColor: zDuplicadoEnMaquina ? '#ef4444' : '#475569'
                    }}
                  />
                </div>
                <div>
                  <label style={{ fontSize: '0.75rem', color: '#94a3b8' }}>
                    Factura Desde {maquinaSeleccionada?.siguienteFacturaDesde && <span style={{ color: '#34d399' }}>(sug: {maquinaSeleccionada.siguienteFacturaDesde})</span>}
                  </label>
                  <input
                    type="text"
                    value={formResumen.facturaDesde}
                    onChange={(e) => setFormResumen({ ...formResumen, facturaDesde: e.target.value })}
                    placeholder="00000940"
                    style={{
                      ...inputChico,
                      borderColor: saltoFacturaDetectado ? '#f59e0b' : '#475569'
                    }}
                  />
                </div>
                <div>
                  <label style={{ fontSize: '0.75rem', color: '#94a3b8' }}>Factura Hasta *</label>
                  <input
                    ref={inputFacturaHastaRef}
                    type="text"
                    value={formResumen.facturaHasta}
                    onChange={(e) => setFormResumen({ ...formResumen, facturaHasta: e.target.value })}
                    placeholder="00000952"
                    style={inputChico}
                  />
                </div>
                <div>
                  <label style={{ fontSize: '0.75rem', color: '#94a3b8' }}>Tipo (SENIAT)</label>
                  <select value={formResumen.tipoTransaccion} onChange={(e) => setFormResumen({ ...formResumen, tipoTransaccion: e.target.value })} style={inputChico}>
                    {TIPOS_TRANSACCION.map((t) => <option key={t.valor} value={t.valor}>{t.etiqueta}</option>)}
                  </select>
                </div>
                <div>
                  <label style={{ fontSize: '0.75rem', color: '#94a3b8' }}>Moneda de captura</label>
                  <select value={monedaCapturaResumen} onChange={(e) => cambiarMonedaCapturaResumen(e.target.value)} style={inputChico}>
                    {/* Prioridad a la moneda fiscalizable: Bs. es la primera opción */}
                    <option value="VES">Bs. (moneda fiscal)</option>
                    <option value="USD">$ (USD, opcional)</option>
                  </select>
                </div>

                <div>
                  <label style={{ fontSize: '0.75rem', color: '#94a3b8' }}>Ventas Exentas {simbolo(monedaCapturaResumen)}</label>
                  <input type="number" min="0" step="0.01" value={formResumen.exento} onChange={(e) => setFormResumen({ ...formResumen, exento: e.target.value })} placeholder="0.00" style={inputChico} />
                </div>
              </div>

              {/* Alertas de validación fiscal en tiempo real */}
              {zDuplicadoEnMaquina && (
                <div style={{ background: '#450a0a', border: '1px solid #ef4444', color: '#fca5a5', padding: '8px 12px', borderRadius: '8px', fontSize: '0.78rem', marginBottom: '12px' }}>
                  ⛔ <b>Cierre Z duplicado:</b> El N° Z <b>{formResumen.numeroZ}</b> ya está registrado en la máquina <b>{formResumen.numeroControlMaquina}</b>.
                </div>
              )}

              {saltoFacturaDetectado && (
                <div style={{ background: '#3a2f05', border: '1px solid #f59e0b', color: '#fcd34d', padding: '8px 12px', borderRadius: '8px', fontSize: '0.78rem', marginBottom: '12px' }}>
                  ⚠️ <b>Aviso de correlativo:</b> La última factura registrada para esta máquina fue <b>{maquinaSeleccionada.ultimaFacturaHasta}</b>, por lo que se esperaba iniciar en <b>{maquinaSeleccionada.siguienteFacturaDesde}</b>. Verifique si existe un cierre Z intermedio sin registrar.
                </div>
              )}

              {/* Aviso: el documento afecta a un periodo distinto del contexto */}
              {avisoPeriodoDistinto(periodoDocResumen, periodoActivo) && (
                <div style={{ background: '#3a2f05', border: '1px solid #f59e0b', color: '#fcd34d', padding: '8px 12px', borderRadius: '8px', fontSize: '0.78rem', marginBottom: '14px' }}>
                  ⚠️ {avisoPeriodoDistinto(periodoDocResumen, periodoActivo)}
                </div>
              )}

              {/* BASES GRAVADAS POR ALÍCUOTA: una línea por cada tasa del Z */}
              <div style={{ background: '#0f172a', padding: '12px', borderRadius: '8px', border: '1px solid #334155', marginBottom: '14px' }}>
                <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', flexWrap: 'wrap', gap: '10px', marginBottom: '6px' }}>
                  <span style={{ fontSize: '0.8rem', color: '#93c5fd', fontWeight: 'bold' }}>
                    Bases gravadas por alícuota ({simbolo(monedaCapturaResumen)})
                  </span>
                  <button
                    type="button"
                    onClick={agregarLineaResumen}
                    style={{ background: '#2563eb', color: '#fff', border: 'none', borderRadius: '6px', padding: '5px 12px', cursor: 'pointer', fontWeight: 'bold', fontSize: '0.8rem' }}
                  >
                    + Agregar línea
                  </button>
                </div>
                <p style={{ margin: '0 0 8px 0', color: '#64748b', fontSize: '0.72rem' }}>
                  Si el cierre Z del día tiene varias tasas (ej: 16% y 31%), agregue una línea por cada alícuota; el IVA de cada línea se calcula automáticamente.
                </p>
                {lineasResumenCalc.map((l, idx) => (
                  <div key={`lin-z-${idx}`} style={{ display: 'flex', gap: '10px', alignItems: 'flex-end', flexWrap: 'wrap', marginBottom: '6px' }}>
                    <div style={{ width: '110px' }}>
                      <label style={{ fontSize: '0.75rem', color: '#94a3b8' }}>Tasa IVA</label>
                      <select
                        value={l.tasaIVA}
                        onChange={(e) => modificarLineaResumen(idx, 'tasaIVA', Number(e.target.value))}
                        style={{ ...inputChico, width: '100%' }}
                      >
                        {TASAS_IVA_RESUMEN.map((t) => <option key={t} value={t}>{t}%</option>)}
                      </select>
                    </div>
                    <div style={{ flex: '1 1 160px' }}>
                      <label style={{ fontSize: '0.75rem', color: '#94a3b8' }}>Base gravada {simbolo(monedaCapturaResumen)}</label>
                      <input
                        type="number"
                        min="0"
                        step="0.01"
                        value={lineasResumen[idx].base}
                        onChange={(e) => modificarLineaResumen(idx, 'base', e.target.value)}
                        placeholder="0.00"
                        style={{ ...inputChico, width: '100%' }}
                      />
                    </div>
                    <div style={{ minWidth: '140px', textAlign: 'right', paddingBottom: '6px' }}>
                      <span style={{ fontSize: '0.75rem', color: '#94a3b8' }}>IVA {l.tasaIVA}%: </span>
                      <b style={{ color: '#fbbf24' }}>{simbolo(monedaCapturaResumen)} {l.iva.toFixed(2)}</b>
                    </div>
                    <button
                      type="button"
                      onClick={() => quitarLineaResumen(idx)}
                      disabled={lineasResumenCalc.length <= 1}
                      title="Quitar línea"
                      style={{
                        background: '#7f1d1d', color: '#fff', border: 'none', borderRadius: '5px', padding: '5px 9px',
                        cursor: lineasResumenCalc.length <= 1 ? 'not-allowed' : 'pointer',
                        opacity: lineasResumenCalc.length <= 1 ? 0.4 : 1
                      }}
                    >
                      🗑️
                    </button>
                  </div>
                ))}
              </div>

              <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', flexWrap: 'wrap', gap: '12px' }}>
                <div style={{ fontSize: '0.9rem' }}>
                  <b>Exento:</b> {simbolo(monedaCapturaResumen)} {montosResumenForm.exento.toFixed(2)} ·{' '}
                  <b>Base:</b> {simbolo(monedaCapturaResumen)} {montosResumenForm.baseGravada.toFixed(2)} ·{' '}
                  <b>IVA:</b> {simbolo(monedaCapturaResumen)} {montosResumenForm.iva.toFixed(2)} ·{' '}
                  <b style={{ color: '#a78bfa', fontSize: '1.05rem' }}>{simbolo(monedaCapturaResumen)} {montosResumenForm.total.toFixed(2)}</b>
                  {resumenPorTasa.length > 0 && (
                    <span style={{ display: 'block', color: '#94a3b8', fontSize: '0.75rem' }}>
                      {resumenPorTasa
                        .map((x) => `Base ${x.tasa}%: ${simbolo(monedaCapturaResumen)} ${x.base.toFixed(2)} · IVA ${x.iva.toFixed(2)}`)
                        .join('   |   ')}
                    </span>
                  )}
                  {monedaCapturaResumen === 'VES' ? (
                    <span style={{ color: '#94a3b8', fontSize: '0.78rem' }}> · se registra en Bs. (moneda fiscal)</span>
                  ) : (
                    <span style={{ color: '#94a3b8', fontSize: '0.78rem' }}>
                      {' '}≈ Bs. {(montosResumenForm.total * tasaCambio).toFixed(2)} (tasa {fmt(tasaCambio)})
                    </span>
                  )}
                </div>
                <div style={{ display: 'flex', gap: '10px', alignItems: 'center', flexWrap: 'wrap' }}>
                  <label style={{ fontSize: '0.8rem', color: '#cbd5e1', display: 'flex', gap: '6px', alignItems: 'center' }}>
                    <input type="checkbox" checked={contabilizarResumenAuto} onChange={(e) => setContabilizarResumenAuto(e.target.checked)} />
                    🧾 Contabilizar automáticamente (1 asiento por resumen)
                  </label>
                  <button
                    type="button"
                    onClick={() => setMostrarResumen(false)}
                    style={{ background: '#475569', color: '#fff', border: 'none', borderRadius: '8px', padding: '9px 14px', cursor: 'pointer', fontWeight: 'bold' }}
                  >
                    Cancelar
                  </button>
                  <button
                    type="button"
                    onClick={() => guardarResumen(true)}
                    disabled={guardandoResumen || zDuplicadoEnMaquina}
                    title="Guarda este cierre Z y deja listo el siguiente correlativo Z y factura inicial"
                    style={{
                      background: '#7c3aed', color: '#fff', border: 'none', borderRadius: '8px',
                      padding: '9px 16px', cursor: guardandoResumen || zDuplicadoEnMaquina ? 'not-allowed' : 'pointer',
                      fontWeight: 'bold', opacity: guardandoResumen || zDuplicadoEnMaquina ? 0.55 : 1
                    }}
                  >
                    {guardandoResumen ? '⏳ Guardando…' : '⚡ Guardar y siguiente Z'}
                  </button>
                  <button
                    type="button"
                    onClick={() => guardarResumen(false)}
                    disabled={guardandoResumen || zDuplicadoEnMaquina}
                    style={{
                      background: '#16a34a', color: '#fff', border: 'none', borderRadius: '8px',
                      padding: '9px 16px', cursor: guardandoResumen || zDuplicadoEnMaquina ? 'not-allowed' : 'pointer',
                      fontWeight: 'bold', opacity: guardandoResumen || zDuplicadoEnMaquina ? 0.55 : 1
                    }}
                  >
                    {guardandoResumen ? '⏳ Guardando…' : '💾 Guardar resumen'}
                  </button>
                </div>
              </div>
            </div>
          )}

          {/* --- PANEL DE REPORTES: vista previa del libro + PDF/Excel --- */}
          {mostrarReporte && (
            <div style={{ background: '#0f172a', padding: '24px', borderRadius: '12px', border: '1px solid #f59e0b', marginBottom: '20px' }}>
              {/* Botonera de exportación */}
              <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', flexWrap: 'wrap', gap: '10px', marginBottom: '20px' }}>
                <h3 style={{ margin: 0, color: '#fbbf24', fontSize: '1.05rem' }}>📊 Vista previa: {reporteLibro.titulo}</h3>
                <div style={{ display: 'flex', gap: '10px' }}>
                  <button
                    onClick={() => exportarLibroXls(reporteLibro)}
                    style={{ display: 'flex', alignItems: 'center', gap: '8px', background: '#16a34a', color: '#fff', border: 'none', borderRadius: '8px', padding: '10px 16px', cursor: 'pointer', fontWeight: 'bold' }}
                  >
                    📊 Descargar Excel
                  </button>
                  <button
                    onClick={() => exportarLibroPdf(reporteLibro)}
                    style={{ display: 'flex', alignItems: 'center', gap: '8px', background: '#dc2626', color: '#fff', border: 'none', borderRadius: '8px', padding: '10px 16px', cursor: 'pointer', fontWeight: 'bold' }}
                  >
                    📄 Descargar PDF
                  </button>
                </div>
              </div>

              {cargando ? (
                <div style={{ textAlign: 'center', padding: '40px', color: '#94a3b8' }}>⏳ Cargando el libro para el reporte…</div>
              ) : (
                <div style={{ background: '#ffffff', color: '#000000', padding: '20px', borderRadius: '8px', overflowX: 'auto' }}>
                  {/* Membrete del documento */}
                  <div style={{ marginBottom: '14px', fontSize: '0.85rem' }}>
                    <div style={{ fontWeight: 'bold' }}>{(empresaActiva?.razonSocial || empresaActiva?.nombre || 'EMPRESA').toUpperCase()}</div>
                    <div>RIF {empresaActiva?.rif || '—'}</div>
                    <div>{reporteLibro.titulo} del {formatearFecha(fechaInicio)} al {formatearFecha(fechaFin)}</div>
                    <div>Expresado en Bs. (moneda fiscal)</div>
                  </div>

                  <table style={{ width: '100%', borderCollapse: 'collapse', fontSize: '0.8rem' }}>
                    <thead>
                      <tr style={{ borderBottom: '1.5px solid #000' }}>
                        {reporteLibro.columnas.map((col, idx) => (
                          <th key={`col-${idx}`} style={{ textAlign: esColumnaMonto(reporteLibro, idx) ? 'right' : 'left', padding: '8px 4px', fontWeight: 'bold' }}>{col}</th>
                        ))}
                      </tr>
                    </thead>
                    <tbody>
                      {reporteLibro.filas.length === 0 ? (
                        <tr>
                          <td colSpan={reporteLibro.columnas.length} style={{ textAlign: 'center', padding: '20px', color: '#64748b' }}>
                            No hay documentos en el periodo para generar el libro.
                          </td>
                        </tr>
                      ) : reporteLibro.filas.map((fila, idxFila) => (
                        <tr key={`rep-${idxFila}`} style={{ borderBottom: '1px solid #e5e7eb' }}>
                          {fila.map((celda, idxCelda) => (
                            <td key={idxCelda} style={{ textAlign: esColumnaMonto(reporteLibro, idxCelda) ? 'right' : 'left', padding: '5px 4px' }}>
                              {celda}
                            </td>
                          ))}
                        </tr>
                      ))}
                    </tbody>
                    <tfoot>
                      <tr style={{ borderTop: '1.5px solid #000', fontWeight: 'bold' }}>
                        {reporteLibro.totales.map((total, idx) => (
                          <td key={idx} style={{ textAlign: esColumnaMonto(reporteLibro, idx) ? 'right' : 'left', padding: '10px 4px' }}>{total}</td>
                        ))}
                      </tr>
                    </tfoot>
                  </table>
                </div>
              )}
            </div>
          )}

          {/* --- CONSULTA Y EDICIÓN DEL LIBRO (bajo demanda) --- */}
          {mostrarConsultas && (
            <>
          {/* Resumen del período (exentas, base gravada, débito fiscal) */}
          <div style={{ display: 'grid', gridTemplateColumns: 'repeat(auto-fit, minmax(150px, 1fr))', gap: '12px', marginBottom: '20px' }}>
            {[
              { etiqueta: 'Documentos', valor: totalesLibro.documentos, color: '#60a5fa' },
              { etiqueta: 'Ventas Exentas (Bs.)', valor: totalesLibro.exento, color: '#94a3b8' },
              { etiqueta: 'Base Gravada (Bs.)', valor: totalesLibro.baseGravada, color: '#34d399' },
              { etiqueta: 'IVA Débito Fiscal (Bs.)', valor: totalesLibro.iva, color: '#fbbf24' },
              { etiqueta: 'Total Ventas (Bs.)', valor: totalesLibro.total, color: '#fff' },
              { etiqueta: 'Ventas por Cuenta de Terceros (Bs.)', valor: totalesLibro.terceros, color: '#c4b5fd' },
              { etiqueta: 'Anuladas', valor: totalesLibro.anuladas, color: '#f87171' }
            ].map((c) => (
              <div key={c.etiqueta} style={{ background: '#0f172a', border: '1px solid #334155', borderRadius: '10px', padding: '12px' }}>
                <div style={{ fontSize: '0.7rem', color: '#94a3b8', marginBottom: '4px' }}>{c.etiqueta}</div>
                <div style={{ fontSize: '1.05rem', fontWeight: 'bold', color: c.color }}>
                  {c.etiqueta === 'Documentos' || c.etiqueta === 'Anuladas' ? c.valor : fmt(c.valor)}
                </div>
              </div>
            ))}
          </div>

          {cargando ? (
            <div style={{ textAlign: 'center', padding: '40px', color: '#94a3b8' }}>⏳ Cargando Libro de Ventas…</div>
          ) : documentosLibro.length === 0 ? (
            <div style={{ background: '#0f172a', border: '1px dashed #475569', padding: '30px', textAlign: 'center', borderRadius: '12px', color: '#94a3b8' }}>
              No hay facturas ni resúmenes de ventas registrados en el periodo seleccionado.
            </div>
          ) : (
            <div style={{ background: '#111827', borderRadius: '12px', overflowX: 'auto', border: '1px solid #334155' }}>
              <table style={{ width: '100%', borderCollapse: 'collapse', fontSize: '0.85rem' }}>
                <thead>
                  <tr style={{ background: '#1e293b', color: '#93c5fd' }}>
                    <th style={thStyle}>Fecha</th>
                    <th style={thStyle}>Tipo</th>
                    <th style={thStyle}>N° Factura</th>
                    <th style={thStyle}>Cliente (RIF)</th>
                    <th style={thStyle}>N° Control</th>
                    <th style={thStyle}>N° Z</th>
                    <th style={thStyle}>Rango (Desde – Hasta)</th>
                    <th style={{ ...thStyle, textAlign: 'right' }}>Exento (Bs.)</th>
                    <th style={{ ...thStyle, textAlign: 'right' }}>Base Gravada (Bs.)</th>
                    <th style={{ ...thStyle, textAlign: 'right' }}>IVA (Bs.)</th>
                    <th style={{ ...thStyle, textAlign: 'right' }}>Total (Bs.)</th>
                    <th style={thStyle}>Comprobante</th>
                    <th style={{ ...thStyle, textAlign: 'center' }}>Acciones</th>
                  </tr>
                </thead>
                <tbody>
                  {documentosLibro.map(({ esResumen, dato: doc }) => {
                    // --- FILA: RESUMEN DE VENTAS DE LA MÁQUINA FISCAL (cierre Z) ---
                    if (esResumen) {
                      return (
                        <tr key={`resumen-${doc.id}`} style={{ background: '#1b1630' }}>
                          <td style={tdStyle}>{formatearFecha(doc.fecha)}</td>
                          <td style={tdStyle}>
                            <span style={{ background: '#2e1a47', color: '#c4b5fd', padding: '2px 8px', borderRadius: '10px', fontSize: '0.75rem', fontWeight: 'bold' }}>
                              {doc.tipoTransaccion || '01'}
                            </span>
                          </td>
                          <td style={{ ...tdStyle, fontFamily: 'monospace', color: '#a78bfa' }}>Resumen</td>
                          <td style={tdStyle}>
                            <b>Resumen Diario de Ventas</b>
                            <span style={{ display: 'block', color: '#94a3b8', fontSize: '0.75rem' }}>Máquina fiscal · SIN RIF</span>
                            {tasasDelResumen(doc).length > 0 && (
                              <span style={{ display: 'block', marginTop: '2px' }}>
                                {tasasDelResumen(doc).map((t) => (
                                  <span key={`tz-${doc.id}-${t}`} style={{ background: '#2e1a47', color: '#c4b5fd', padding: '1px 6px', borderRadius: '8px', fontSize: '0.68rem', marginRight: '4px' }}>
                                    {t}%
                                  </span>
                                ))}
                              </span>
                            )}
                          </td>
                          <td style={{ ...tdStyle, fontFamily: 'monospace' }}>{doc.numeroControlMaquina}</td>
                          <td style={{ ...tdStyle, fontFamily: 'monospace', color: '#a78bfa', fontWeight: 'bold' }}>{doc.numeroZ}</td>
                          <td style={{ ...tdStyle, fontFamily: 'monospace' }}>{doc.facturaDesde} – {doc.facturaHasta}</td>
                          <td style={{ ...tdStyle, textAlign: 'right' }}>{fmt(doc.exento)}</td>
                          <td style={{ ...tdStyle, textAlign: 'right' }}>{fmt(doc.baseGravada)}</td>
                          <td style={{ ...tdStyle, textAlign: 'right', color: '#fbbf24' }}>{fmt(doc.iva)}</td>
                          <td style={{ ...tdStyle, textAlign: 'right', fontWeight: 'bold' }}>{fmt(doc.total)}</td>
                          <td style={tdStyle}>
                            {doc.asientoContableId
                              ? <span style={{ color: '#34d399', fontWeight: 'bold' }}>✅ Asiento #{doc.asientoContableId}</span>
                              : <span style={{ color: '#64748b' }}>— sin comprobante</span>}
                          </td>
                          <td style={{ ...tdStyle, textAlign: 'center' }}>
                            <button
                              onClick={() => contabilizarResumen(doc)}
                              disabled={Boolean(doc.asientoContableId) || procesandoId !== null}
                              title={doc.asientoContableId ? 'Ya tiene comprobante (no se duplica)' : 'Generar el comprobante contable del resumen (1 asiento)'}
                              style={{
                                background: doc.asientoContableId ? '#064e3b' : '#7c3aed', color: '#fff', border: 'none',
                                borderRadius: '5px', padding: '5px 9px',
                                cursor: doc.asientoContableId || procesandoId !== null ? 'not-allowed' : 'pointer',
                                opacity: doc.asientoContableId ? 0.6 : 1
                              }}
                            >
                              {procesandoId === `R${doc.id}` ? '⏳' : '🧾'}
                            </button>
                          </td>
                        </tr>
                      );
                    }

                    // --- FILA: FACTURA FISCAL (VENTA) ---
                    const v = doc;
                    const d = desgloseVenta(v);
                    const editando = editandoId === v.ventaId;
                    const cliente = v.cliente || {};
                    return (
                      <tr key={v.ventaId} style={{ background: v.isAnulada ? '#2d1215' : 'transparent', opacity: v.isAnulada ? 0.7 : 1 }}>
                        <td style={tdStyle}>{formatearFecha(v.fechaVenta)}</td>
                        <td style={tdStyle}>
                          {editando ? (
                            <select
                              value={formFiscal.tipoTransaccion}
                              onChange={(e) => setFormFiscal({ ...formFiscal, tipoTransaccion: e.target.value })}
                              disabled={v.isAnulada}
                              style={inputChico}
                            >
                              {TIPOS_TRANSACCION.map((t) => <option key={t.valor} value={t.valor}>{t.etiqueta}</option>)}
                            </select>
                          ) : (
                            <span style={{ background: '#1e3a5f', color: '#93c5fd', padding: '2px 8px', borderRadius: '10px', fontSize: '0.75rem', fontWeight: 'bold' }}>
                              {v.tipoTransaccion || '01'}
                            </span>
                          )}
                        </td>
                        <td style={{ ...tdStyle, fontFamily: 'monospace' }}>
                          {v.numeroFactura || '—'}{v.isAnulada && <span style={{ color: '#f87171', marginLeft: '6px', fontSize: '0.7rem' }}>ANULADA</span>}
                        </td>
                        <td style={tdStyle}>
                          <b>{cliente.nombre || '—'}</b>
                          <span style={{ display: 'block', color: '#94a3b8', fontSize: '0.75rem' }}>{cliente.rif || 'S/RIF'}</span>
                        </td>
                        <td style={tdStyle}>
                          {editando ? (
                            <input
                              type="text"
                              value={formFiscal.numeroControl}
                              onChange={(e) => setFormFiscal({ ...formFiscal, numeroControl: e.target.value })}
                              placeholder="00-000000"
                              style={{ ...inputChico, width: '110px' }}
                            />
                          ) : (v.numeroControl || '—')}
                        </td>
                        {/* N° Z y rango de facturas: propios de los resúmenes de la máquina fiscal */}
                        <td style={{ ...tdStyle, fontFamily: 'monospace', color: '#64748b' }}>—</td>
                        <td style={{ ...tdStyle, fontFamily: 'monospace', color: '#64748b' }}>—</td>
                        <td style={{ ...tdStyle, textAlign: 'right' }}>{fmt(d.exento)}</td>
                        <td style={{ ...tdStyle, textAlign: 'right' }}>{fmt(d.baseGravada)}</td>
                        <td style={{ ...tdStyle, textAlign: 'right', color: '#fbbf24' }}>{fmt(d.iva)}</td>
                        <td style={{ ...tdStyle, textAlign: 'right', fontWeight: 'bold' }}>{fmt(d.total)}</td>
                        <td style={tdStyle}>
                          {v.asientoContableId
                            ? <span style={{ color: '#34d399', fontWeight: 'bold' }}>✅ Asiento #{v.asientoContableId}</span>
                            : <span style={{ color: '#64748b' }}>— sin comprobante</span>}
                        </td>
                        <td style={{ ...tdStyle, textAlign: 'center', whiteSpace: 'nowrap' }}>
                          {editando ? (
                            <>
                              <button onClick={() => guardarFiscal(v)} title="Guardar" style={{ background: '#16a34a', color: '#fff', border: 'none', borderRadius: '5px', padding: '5px 9px', cursor: 'pointer', fontWeight: 'bold', marginRight: '6px' }}>💾</button>
                              <button onClick={() => setEditandoId(null)} title="Cancelar" style={{ background: '#475569', color: '#fff', border: 'none', borderRadius: '5px', padding: '5px 9px', cursor: 'pointer' }}>✕</button>
                            </>
                          ) : (
                            <>
                              <button
                                onClick={() => abrirEdicion(v)}
                                title="Editar datos fiscales (tipo de transacción y N° Control)"
                                style={{ background: '#3b82f6', color: '#fff', border: 'none', borderRadius: '5px', padding: '5px 9px', cursor: 'pointer', marginRight: '6px' }}
                              >
                                ✏️
                              </button>
                              <button
                                onClick={() => contabilizar(v)}
                                disabled={v.isAnulada || procesandoId !== null}
                                title={v.asientoContableId ? 'Ya tiene comprobante (no se duplica)' : 'Generar el comprobante contable de esta venta'}
                                style={{
                                  background: v.asientoContableId ? '#064e3b' : '#7c3aed', color: '#fff', border: 'none',
                                  borderRadius: '5px', padding: '5px 9px',
                                  cursor: v.isAnulada || procesandoId !== null ? 'not-allowed' : 'pointer',
                                  opacity: v.isAnulada ? 0.4 : 1
                                }}
                              >
                                {procesandoId === v.ventaId ? '⏳' : '🧾'}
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
            </>
          )}
        </>
      )}
    </div>
  );
}
