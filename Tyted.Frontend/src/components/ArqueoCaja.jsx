import { useState, useEffect, useContext } from 'react';
import { ConfigContext } from '../Context/ConfigContext';
import FiscalAgentClient, { cfgAgenteDesdeEmpresa } from '../Services/Fiscal/FiscalAgentClient';
import { infoMetodo, esMetodoUSD, obtenerMetodosPagoEmpresa } from '../Utils/posCore';
import ModalReportesCaja from './POS/ModalReportesCaja';

// =============================================================================
// ArqueoCaja.jsx — Módulo unificado de Apertura, Caja Chica, Cortes X/Z (solo
// Máquina Fiscal) y Arqueo/Cierre de Caja adaptado a Forma Libre / Digital.
// =============================================================================

const num = (v) => { const n = Number(v); return Number.isFinite(n) ? n : 0; };
const fmt2 = (v) => num(v).toFixed(2);
const fmtBs = (v) => num(v).toLocaleString('es-VE', { minimumFractionDigits: 2, maximumFractionDigits: 2 });

const C = {
  bg: '#0b1220', panel: '#1e293b', panel2: '#0f172a', border: '#334155',
  text: '#e2e8f0', mute: '#94a3b8', dim: '#64748b',
  azul: '#60a5fa', verde: '#34d399', ambar: '#fbbf24', rojo: '#f87171', morado: '#a78bfa'
};

const inputEstilo = {
  background: C.panel2, color: C.text, border: '1px solid ' + C.border,
  borderRadius: '6px', padding: '7px 10px', fontSize: '0.85rem', outline: 'none', boxSizing: 'border-box'
};

const bEstilo = (bg) => ({
  background: bg, color: '#0b1220', border: 'none', borderRadius: '6px',
  padding: '7px 12px', cursor: 'pointer', fontWeight: 'bold', fontSize: '0.8rem'
});

const CAMPOS_ARQUEO = [
  { campo: 'efectivoUSD', label: 'Efectivo USD ($)', moneda: 'USD' },
  { campo: 'efectivoVES', label: 'Efectivo Bolívares (Bs.)', moneda: 'Bs' },
  { campo: 'puntoVenta', label: 'Punto de Venta — Cierre de Lote (Bs.)', moneda: 'Bs' },
  { campo: 'transferencia', label: 'Transferencias Bancarias (Bs.)', moneda: 'Bs' },
  { campo: 'pagoMovil', label: 'Pago Móvil (Bs.)', moneda: 'Bs' },
  { campo: 'zelle', label: 'Zelle (USD $)', moneda: 'USD', mostrarEquivalenteBs: true }
];

const ESTADO_DECLARADO_INICIAL = {
  efectivoUSD: '',
  efectivoVES: '',
  puntoVenta: '',
  transferencia: '',
  pagoMovil: '',
  zelle: ''
};

const ANTICIPO_INICIAL = {
  pacienteId: '',
  departamento: 'ADMISION',
  metodoPago: 'EFECTIVO_USD',
  cuentaBancariaId: '',
  referencia: '',
  montoUSD: '',
  montoVES: '',
  observacion: ''
};

export default function ArqueoCaja({ abierto = true, onClose, onEstadoCajaChange }) {
  const { tasa, API_URL, empresaActiva, user } = useContext(ConfigContext);
  const empresaId = Number(empresaActiva?.id ?? 0);
  const formatoEmision = String(empresaActiva?.formatoEmision || 'FORMA_LIBRE').toUpperCase();
  const esMaquinaFiscal = formatoEmision === 'MAQUINA_FISCAL';

  const token = localStorage.getItem('token') || sessionStorage.getItem('token');
  const { metodosActivos } = obtenerMetodosPagoEmpresa(empresaActiva);
  const headers = () => ({ 'Content-Type': 'application/json', 'Authorization': 'Bearer ' + token });

  const pestanasDisponibles = [
    { id: 'apertura', label: '🔑 Apertura' },
    { id: 'anticipos', label: '💰 Anticipos Pacientes' },
    { id: 'movimientos', label: '💸 Caja Chica' },
    ...(esMaquinaFiscal
      ? [
          { id: 'reporte', label: '📊 Corte X (Turno)' },
          { id: 'reportez', label: '🗓️ Corte Z (Día)' }
        ]
      : []),
    { id: 'arqueo', label: '🔒 Arqueo y Cierre' }
  ];

  const [cajaAbierta, setCajaAbierta] = useState(false);
  const [pestana, setPestana] = useState('arqueo');
  const [cargando, setCargando] = useState(false);

  // Apertura
  const [fondoUSD, setFondoUSD] = useState('');
  const [fondoVES, setFondoVES] = useState('');
  const [cuentaAperturaId, setCuentaAperturaId] = useState('');

  // Cortes X / Z (solo Máquina Fiscal)
  const [reporte, setReporte] = useState(null);
  const [reporteZ, setReporteZ] = useState(null);
  const [reportesZGuardados, setReportesZGuardados] = useState([]);
  const [ultimoTicketX, setUltimoTicketX] = useState(null);
  const [ultimoZRegistrado, setUltimoZRegistrado] = useState(null);
  const [ejecutandoHka80, setEjecutandoHka80] = useState(false);
  const [modalConfirmZ, setModalConfirmZ] = useState(false);
  const [modalAnuladaMaq, setModalAnuladaMaq] = useState(false);
  const [formAnuladaMaq, setFormAnuladaMaq] = useState({
    numeroFactura: '',
    numeroReporteZ: '',
    fechaVenta: new Date().toISOString().slice(0, 10),
    motivo: 'Anulación física en máquina fiscal'
  });

  // Arqueo / cierre y liquidación a bancos
  const [cuentasCaja, setCuentasCaja] = useState([]);
  const [cuentasBancarias, setCuentasBancarias] = useState([]);
  const [lotesLiquidacion, setLotesLiquidacion] = useState([]);
  const [grupoExpandido, setGrupoExpandido] = useState(null);
  const [declarado, setDeclarado] = useState(ESTADO_DECLARADO_INICIAL);
  const [cuentaCierreId, setCuentaCierreId] = useState('');
  const [observaciones, setObservaciones] = useState('');
  const [resultadoCuadre, setResultadoCuadre] = useState(null);
  const [cerrado, setCerrado] = useState(false);
  const [mostrarReportesCaja, setMostrarReportesCaja] = useState(false);
  const [ultimaSesionCerradaId, setUltimaSesionCerradaId] = useState(null);

  // Caja chica
  const [movimientos, setMovimientos] = useState([]);
  const [nuevoMov, setNuevoMov] = useState({ tipo: 'EGRESO', montoUSD: '', montoVES: '', concepto: '' });

  // Anticipos pre-facturación
  const [pacientesLista, setPacientesLista] = useState([]);
  const [anticiposLista, setAnticiposLista] = useState([]);
  const [formAnticipo, setFormAnticipo] = useState(ANTICIPO_INICIAL);

  // Si la empresa no usa Máquina Fiscal y la pestaña activa era Corte X/Z, regresa a Arqueo
  useEffect(() => {
    if (!esMaquinaFiscal && (pestana === 'reporte' || pestana === 'reportez')) {
      setPestana('arqueo');
    }
  }, [esMaquinaFiscal, pestana]);

  const cargarDatos = async () => {
    if (empresaId <= 0) {
      setCajaAbierta(false);
      return;
    }
    try {
      const qsEmpresa = `?empresaId=${empresaId}`;
      const peticiones = [
        fetch(`${API_URL}/Ventas/estado-caja${qsEmpresa}`, { headers: headers() }),
        fetch(`${API_URL}/Ventas/movimientos-caja${qsEmpresa}`, { headers: headers() }),
        fetch(`${API_URL}/contabilidad/cuentas?empresaId=${empresaId}`, { headers: headers() }),
        fetch(`${API_URL}/Bancos/cuentas?empresaId=${empresaId}`, { headers: headers() }).catch(() => null),
        fetch(`${API_URL}/Clientes?empresaId=${empresaId}`, { headers: headers() }).catch(() => null),
        fetch(`${API_URL}/Anticipos?empresaId=${empresaId}`, { headers: headers() }).catch(() => null),
        esMaquinaFiscal ? fetch(`${API_URL}/Ventas/reporte-diario${qsEmpresa}`, { headers: headers() }) : Promise.resolve(null),
        esMaquinaFiscal ? fetch(`${API_URL}/Ventas/reporte-z${qsEmpresa}`, { headers: headers() }) : Promise.resolve(null),
        esMaquinaFiscal ? fetch(`${API_URL}/ReportesZ${qsEmpresa}`, { headers: headers() }).catch(() => null) : Promise.resolve(null)
      ];

      const [estadoRes, movsRes, ctasRes, bancosRes, clientesRes, anticiposRes, reporteRes, reporteZRes, zHistRes] = await Promise.all(peticiones);

      if (zHistRes?.ok) {
        const dz = await zHistRes.json();
        setReportesZGuardados(Array.isArray(dz) ? dz : (dz?.$values || []));
      }

      const abierta = estadoRes?.ok ? Boolean(await estadoRes.json()) : false;
      setCajaAbierta(abierta);
      if (!abierta && pestana === 'arqueo') {
        setPestana('apertura');
      }

      if (movsRes?.ok) {
        const d = await movsRes.json();
        setMovimientos(Array.isArray(d) ? d : (d?.$values || []));
      }
      if (ctasRes?.ok) {
        const d = await ctasRes.json();
        const lista = Array.isArray(d) ? d : (d?.$values || []);
        const soloCaja = lista.filter((c) => String(c.codigoCuenta || '').startsWith('1.1.1.1'));
        setCuentasCaja(soloCaja.length > 0 ? soloCaja : lista.filter((c) => String(c.codigoCuenta || '').startsWith('1.1.1')));
      }
      if (bancosRes?.ok) {
        const dB = await bancosRes.json();
        const listaB = Array.isArray(dB) ? dB : (dB?.$values || []);
        setCuentasBancarias(listaB.filter((b) => b.activa !== false));
      }
      if (clientesRes?.ok) {
        const dC = await clientesRes.json();
        const listaC = Array.isArray(dC) ? dC : (dC?.$values || []);
        setPacientesLista(listaC.filter((c) => !String(c.rif || '').toUpperCase().includes('00000000')));
      }
      if (anticiposRes?.ok) {
        const dA = await anticiposRes.json();
        setAnticiposLista(Array.isArray(dA) ? dA : (dA?.$values || []));
      }
      if (reporteRes?.ok) {
        const d = await reporteRes.json();
        setReporte(Array.isArray(d) ? d[0] : d);
      }
      if (reporteZRes?.ok) {
        const d = await reporteZRes.json();
        setReporteZ(Array.isArray(d) ? d[0] : d);
      }
    } catch (e) {
      console.error('Error cargando control y arqueo de caja', e);
    }
  };

  useEffect(() => {
    if (!abierto) return;
    setCerrado(false);
    setResultadoCuadre(null);
    setObservaciones('');
    setDeclarado(ESTADO_DECLARADO_INICIAL);
    cargarDatos();
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [abierto, empresaId, esMaquinaFiscal]);

  const abrirCaja = async () => {
    const fondoUSDn = num(fondoUSD);
    const fondoVESn = num(fondoVES);
    if (fondoUSDn <= 0 && fondoVESn <= 0) {
      alert('Indique un fondo inicial mayor a 0 (USD y/o Bs).');
      return;
    }
    setCargando(true);
    try {
      const payload = {
        empresaId,
        montoInicialUSD: fondoUSDn,
        montoInicialVES: fondoVESn,
        cuentaContableId: cuentaAperturaId ? Number(cuentaAperturaId) : null
      };
      const r = await fetch(`${API_URL}/Ventas/abrir-caja`, {
        method: 'POST',
        headers: headers(),
        body: JSON.stringify(payload)
      });
      if (!r.ok) { const t = await r.text(); alert('Error: ' + t); return; }
      setCajaAbierta(true);
      if (onEstadoCajaChange) onEstadoCajaChange(true);
      setFondoUSD('');
      setFondoVES('');
      setCuentaAperturaId('');
      setPestana(esMaquinaFiscal ? 'reporte' : 'arqueo');
      alert('Turno de caja abierto correctamente.');
      cargarDatos();
    } catch {
      alert('Error de conexión al abrir la caja.');
    } finally {
      setCargando(false);
    }
  };

  const verificarCuadre = async () => {
    setCargando(true);
    try {
      const payload = {
        empresaId,
        usuario: user?.username || '',
        efectivoUSDDeclarado: num(declarado.efectivoUSD),
        efectivoVESDeclarado: num(declarado.efectivoVES),
        puntoVentaDeclarado: num(declarado.puntoVenta),
        transferenciaDeclarado: num(declarado.transferencia),
        pagoMovilDeclarado: num(declarado.pagoMovil),
        zelleDeclarado: num(declarado.zelle),
        cuentaContableId: cuentaCierreId ? Number(cuentaCierreId) : null,
        observaciones
      };
      const r = await fetch(`${API_URL}/Ventas/consultar-cuadre-caja`, {
        method: 'POST',
        headers: headers(),
        body: JSON.stringify(payload)
      });
      if (!r.ok) { const t = await r.text(); alert('Error: ' + t); return; }
      const dataCuadre = await r.json();
      setResultadoCuadre(dataCuadre);
      const grupos = Array.isArray(dataCuadre?.gruposCaja) ? dataCuadre.gruposCaja : (dataCuadre?.gruposCaja?.$values || []);
      setLotesLiquidacion(grupos.map((g, idx) => {
        const metodo = String(g.metodoPago || '').toUpperCase();
        const esUsd = g.moneda === 'USD' || esMetodoUSD(metodo);
        const montoDefault = esUsd ? num(g.totalUSD) : num(g.totalVES);
        const esCanal1a1 = metodo === 'TRANSFERENCIA' || metodo === 'PAGO_MOVIL' || metodo === 'ZELLE';
        const esTarjetaPos = metodo === 'PUNTO_VENTA' || metodo === 'BIOPAGO' || metodo === 'TARJETA_DEBITO' || metodo === 'TARJETA_CREDITO';
        return {
          key: `${metodo}-${g.cuentaBancariaSugeridaId || 'open'}-${idx}`,
          ...g,
          enviarABanco: esTarjetaPos && Boolean(g.cuentaBancariaSugeridaId),
          liquidarComoIndividuales: esCanal1a1,
          cuentaBancariaDestinoId: g.cuentaBancariaSugeridaId ? String(g.cuentaBancariaSugeridaId) : '',
          referenciaLote: '',
          montoLiquidarCuenta: String(montoDefault),
          comisionBancariaBs: '',
          retencionIslrPosBs: ''
        };
      }));
      setGrupoExpandido(null);
    } catch {
      alert('Error de conexión al verificar el cuadre.');
    } finally {
      setCargando(false);
    }
  };

  const actualizarLote = (key, patch) => {
    setLotesLiquidacion((prev) => prev.map((l) => (l.key === key ? { ...l, ...patch } : l)));
  };

  const liquidarLotesSeleccionados = async () => {
    const seleccionados = lotesLiquidacion.filter((l) => l.enviarABanco);
    if (seleccionados.length === 0) return { ok: true, liquidados: 0 };
    for (const l of seleccionados) {
      if (!l.cuentaBancariaDestinoId) {
        alert(`Seleccione el banco destino para liquidar ${l.metodoPago}.`);
        return { ok: false };
      }
      if (num(l.montoLiquidarCuenta) <= 0) {
        alert(`Indique un monto válido a liquidar para ${l.metodoPago}.`);
        return { ok: false };
      }
    }
    const payload = {
      empresaId,
      fecha: new Date().toISOString(),
      tasaDeCambio: num(tasa) > 0 ? num(tasa) : 1,
      lotes: seleccionados.map((l) => ({
        movimientoCajaIds: l.movimientoCajaIds?.$values || l.movimientoCajaIds || [],
        cuentaBancariaDestinoId: Number(l.cuentaBancariaDestinoId),
        referenciaLote: l.referenciaLote.trim() || null,
        montoLiquidarCuenta: num(l.montoLiquidarCuenta),
        comisionBancariaBs: num(l.comisionBancariaBs),
        retencionIslrPosBs: num(l.retencionIslrPosBs),
        liquidarComoIndividuales: Boolean(l.liquidarComoIndividuales)
      }))
    };
    const r = await fetch(`${API_URL}/Bancos/liquidar-caja`, {
      method: 'POST',
      headers: headers(),
      body: JSON.stringify(payload)
    });
    const d = await r.json().catch(() => null);
    if (!r.ok) {
      alert('❌ ' + (d?.message || 'Error al liquidar lotes de caja hacia banco.'));
      return { ok: false };
    }
    return { ok: true, liquidados: seleccionados.length, data: d };
  };

  const cerrarCaja = async () => {
    const aLiquidar = lotesLiquidacion.filter((l) => l.enviarABanco).length;
    const msgConfirm = aLiquidar > 0
      ? `¿Liquidar ${aLiquidar} lote(s) a banco y cerrar definitivamente el turno?`
      : '¿Cerrar el turno definitivamente? Los movimientos no liquidados quedarán pendientes en Bancos → Caja a Banco.';
    if (!window.confirm(msgConfirm)) return;
    setCargando(true);
    try {
      if (aLiquidar > 0) {
        const resLiq = await liquidarLotesSeleccionados();
        if (!resLiq.ok) return;
      }
      const payload = {
        empresaId,
        usuario: user?.username || '',
        efectivoUSDDeclarado: num(declarado.efectivoUSD),
        efectivoVESDeclarado: num(declarado.efectivoVES),
        puntoVentaDeclarado: num(declarado.puntoVenta),
        transferenciaDeclarado: num(declarado.transferencia),
        pagoMovilDeclarado: num(declarado.pagoMovil),
        zelleDeclarado: num(declarado.zelle),
        observaciones: observaciones || `Cierre de turno — ${formatoEmision}`,
        cuentaContableId: cuentaCierreId ? Number(cuentaCierreId) : null
      };
      const r = await fetch(`${API_URL}/Ventas/cerrar-caja`, {
        method: 'POST',
        headers: headers(),
        body: JSON.stringify(payload)
      });
      if (!r.ok) { const t = await r.text(); alert('Error: ' + t); return; }
      const resCierre = await r.json().catch(() => null);
      setUltimaSesionCerradaId(resCierre?.cajaSesionId || resultadoCuadre?.cajaSesionId || null);
      setCajaAbierta(false);
      setCerrado(true);
      setLotesLiquidacion([]);
      if (onEstadoCajaChange) onEstadoCajaChange(false);
      alert(aLiquidar > 0
        ? `✅ Caja cerrada y ${aLiquidar} lote(s) enviados a Bancos correctamente.`
        : '✅ Caja cerrada exitosamente.');
    } catch {
      alert('Error de conexión al cerrar la caja.');
    } finally {
      setCargando(false);
    }
  };

  const registrarAnticipo = async () => {
    const pid = Number(formAnticipo.pacienteId);
    if (!pid) { alert('Seleccione el paciente.'); return; }
    const metodo = formAnticipo.metodoPago;
    const metaAnt = infoMetodo(metodo, metodosActivos);
    const requiereBanco = metaAnt.requiereBanco && Boolean(metaAnt.requiereRef);
    if (requiereBanco && (!formAnticipo.cuentaBancariaId || !formAnticipo.referencia.trim())) {
      alert(`Para ${metaAnt.label} debe indicar el Banco Destino y el N° de Referencia.`);
      return;
    }
    const esUsd = esMetodoUSD(metodo);
    const tasaVal = num(tasa) > 0 ? num(tasa) : 1;
    const montoUsd = esUsd ? num(formAnticipo.montoUSD) : (num(formAnticipo.montoVES) / tasaVal);
    const montoVes = esUsd ? (num(formAnticipo.montoUSD) * tasaVal) : num(formAnticipo.montoVES);
    if (montoUsd <= 0 && montoVes <= 0) {
      alert('Indique un monto mayor a 0.');
      return;
    }
    setCargando(true);
    try {
      const r = await fetch(`${API_URL}/Anticipos`, {
        method: 'POST',
        headers: headers(),
        body: JSON.stringify({
          empresaId,
          pacienteId: pid,
          departamento: formAnticipo.departamento,
          metodoPago: metodo,
          cuentaBancariaId: formAnticipo.cuentaBancariaId ? Number(formAnticipo.cuentaBancariaId) : null,
          referencia: formAnticipo.referencia.trim() || null,
          montoUSD: Math.round(montoUsd * 100) / 100,
          montoVES: Math.round(montoVes * 100) / 100,
          tasaDeCambio: tasaVal,
          observacion: formAnticipo.observacion.trim() || null
        })
      });
      const data = await r.json().catch(() => null);
      if (!r.ok) { alert('❌ ' + (data?.message || 'Error al registrar anticipo.')); return; }
      alert('✅ Anticipo registrado correctamente.');
      setFormAnticipo(ANTICIPO_INICIAL);
      cargarDatos();
    } catch {
      alert('Error de conexión al registrar anticipo.');
    } finally {
      setCargando(false);
    }
  };

  const anularAnticipo = async (id) => {
    if (!window.confirm('¿Anular este anticipo y revertir su asiento?')) return;
    setCargando(true);
    try {
      const r = await fetch(`${API_URL}/Anticipos/${id}/anular?empresaId=${empresaId}`, {
        method: 'POST',
        headers: headers()
      });
      const d = await r.json().catch(() => null);
      if (!r.ok) { alert('❌ ' + (d?.message || 'No se pudo anular el anticipo.')); return; }
      cargarDatos();
    } catch {
      alert('Error de conexión al anular anticipo.');
    } finally {
      setCargando(false);
    }
  };

  const registrarMovimiento = async () => {
    const montoUSD = num(nuevoMov.montoUSD);
    const montoVES = num(nuevoMov.montoVES);
    if (montoUSD <= 0 && montoVES <= 0) { alert('Indique el monto del movimiento (USD y/o Bs).'); return; }
    if (!nuevoMov.concepto.trim()) { alert('Indique el concepto del movimiento.'); return; }
    setCargando(true);
    try {
      const r = await fetch(`${API_URL}/Ventas/movimiento-caja?empresaId=${empresaId}`, {
        method: 'POST',
        headers: headers(),
        body: JSON.stringify({ tipo: nuevoMov.tipo, montoUSD, montoVES, concepto: nuevoMov.concepto.trim() })
      });
      if (!r.ok) { const t = await r.text(); alert('Error: ' + t); return; }
      setNuevoMov({ tipo: 'EGRESO', montoUSD: '', montoVES: '', concepto: '' });
      cargarDatos();
    } catch {
      alert('Error de conexión al registrar el movimiento.');
    } finally {
      setCargando(false);
    }
  };

  if (onClose && !abierto) return null;

  const filasConciliacion = resultadoCuadre ? [
    {
      label: 'Efectivo USD ($)',
      sistema: fmt2(resultadoCuadre.sistema?.efectivoUSD) + ' $',
      declarado: fmt2(declarado.efectivoUSD) + ' $',
      dif: num(resultadoCuadre.diferenciaUSD),
      difTxt: fmt2(resultadoCuadre.diferenciaUSD) + ' $'
    },
    {
      label: 'Efectivo Bs.',
      sistema: fmtBs(resultadoCuadre.sistema?.efectivoVES) + ' Bs',
      declarado: fmtBs(declarado.efectivoVES) + ' Bs',
      dif: num(resultadoCuadre.diferenciaVES),
      difTxt: fmtBs(resultadoCuadre.diferenciaVES) + ' Bs'
    },
    {
      label: 'Punto de Venta (Bs.)',
      sistema: fmtBs(resultadoCuadre.sistema?.puntoVenta) + ' Bs',
      declarado: fmtBs(declarado.puntoVenta) + ' Bs',
      dif: num(resultadoCuadre.diferenciaPuntoVenta),
      difTxt: fmtBs(resultadoCuadre.diferenciaPuntoVenta) + ' Bs'
    },
    {
      label: 'Transferencias (Bs.)',
      sistema: fmtBs(resultadoCuadre.sistema?.transferencia) + ' Bs',
      declarado: fmtBs(declarado.transferencia) + ' Bs',
      dif: num(resultadoCuadre.diferenciaTransferencia),
      difTxt: fmtBs(resultadoCuadre.diferenciaTransferencia) + ' Bs'
    },
    {
      label: 'Pago Móvil (Bs.)',
      sistema: fmtBs(resultadoCuadre.sistema?.pagoMovil) + ' Bs',
      declarado: fmtBs(declarado.pagoMovil) + ' Bs',
      dif: num(resultadoCuadre.diferenciaPM),
      difTxt: fmtBs(resultadoCuadre.diferenciaPM) + ' Bs'
    },
    {
      label: 'Zelle (USD)',
      sistema: `$${fmt2(resultadoCuadre.sistema?.zelle)} (${fmtBs(num(resultadoCuadre.sistema?.zelle) * num(tasa))} Bs)`,
      declarado: `$${fmt2(declarado.zelle)} (${fmtBs(num(declarado.zelle) * num(tasa))} Bs)`,
      dif: num(resultadoCuadre.diferenciaZelle),
      difTxt: fmt2(resultadoCuadre.diferenciaZelle) + ' $'
    }
  ] : [];

  const contenido = (
    <div style={{ background: C.panel, border: '1px solid ' + C.border, borderRadius: '12px', padding: '18px', width: '740px', maxWidth: '95vw', maxHeight: onClose ? '90vh' : 'none', overflowY: onClose ? 'auto' : 'visible', color: C.text }}>
      <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', marginBottom: '12px', gap: '8px', flexWrap: 'wrap' }}>
        <div>
          <h3 style={{ margin: 0, color: C.azul, fontSize: '1.05rem' }}>🏦 Control y Arqueo de Caja</h3>
          <div style={{ fontSize: '0.72rem', color: C.mute }}>
            {empresaActiva?.razonSocial || empresaActiva?.nombre || ''} · Emisión: <b style={{ color: C.ambar }}>{formatoEmision}</b> · Cajero: <b>{user?.username || '—'}</b>
          </div>
        </div>
        <div style={{ display: 'flex', gap: '8px', alignItems: 'center', flexWrap: 'wrap' }}>
          <button
            type="button"
            onClick={() => setMostrarReportesCaja(true)}
            style={{ background: '#14b8a6', color: '#0b1220', border: 'none', borderRadius: '6px', padding: '5px 10px', cursor: 'pointer', fontWeight: 'bold', fontSize: '0.75rem' }}
          >
            🖨️ Reimprimir Cierres / Reportes
          </button>
          <span style={{ fontSize: '0.75rem', fontWeight: 'bold', color: cajaAbierta ? C.verde : C.rojo }}>
            {cajaAbierta ? '🔓 Turno abierto' : '🔒 Turno cerrado'}
          </span>
          {onClose && (
            <button onClick={onClose} style={{ background: C.panel2, color: C.mute, border: '1px solid ' + C.border, borderRadius: '6px', padding: '5px 10px', cursor: 'pointer' }}>
              Cerrar
            </button>
          )}
        </div>
      </div>

      <div style={{ display: 'flex', gap: '6px', marginBottom: '12px', flexWrap: 'wrap' }}>
        {pestanasDisponibles.map((t) => (
          <button
            key={t.id}
            onClick={() => setPestana(t.id)}
            style={{ background: pestana === t.id ? C.verde : C.panel2, color: pestana === t.id ? '#0b1220' : C.mute, border: '1px solid ' + C.border, borderRadius: '6px', padding: '6px 10px', cursor: 'pointer', fontWeight: 'bold', fontSize: '0.78rem' }}
          >
            {t.label}
          </button>
        ))}
      </div>

      {pestana === 'apertura' && (
        <div>
          {cajaAbierta ? (
            <div style={{ padding: '20px', textAlign: 'center', color: C.verde }}>
              🔓 El turno ya está abierto para <b>{user?.username}</b>.
            </div>
          ) : (
            <div style={{ display: 'grid', gap: '10px' }}>
              <div>
                <label style={{ fontSize: '0.72rem', color: C.mute, display: 'block', marginBottom: '4px' }}>Fondo inicial USD ($)</label>
                <input type="number" step="0.01" min="0" value={fondoUSD} onChange={(e) => setFondoUSD(e.target.value)} style={{ ...inputEstilo, width: '100%' }} placeholder="0.00" />
              </div>
              <div>
                <label style={{ fontSize: '0.72rem', color: C.mute, display: 'block', marginBottom: '4px' }}>Fondo inicial Bolívares (Bs)</label>
                <input type="number" step="0.01" min="0" value={fondoVES} onChange={(e) => setFondoVES(e.target.value)} style={{ ...inputEstilo, width: '100%' }} placeholder="0.00" />
              </div>
              <div>
                <label style={{ fontSize: '0.72rem', color: C.mute, display: 'block', marginBottom: '4px' }}>Cuenta Caja/Banco (1.1.1.*)</label>
                <select value={cuentaAperturaId} onChange={(e) => setCuentaAperturaId(e.target.value)} style={{ ...inputEstilo, width: '100%' }}>
                  <option value="">— Caja por defecto —</option>
                  {cuentasCaja.map((c) => <option key={c.id} value={c.id}>{c.codigoCuenta} · {c.nombreCuenta}</option>)}
                </select>
              </div>
              <button onClick={abrirCaja} disabled={cargando} style={{ ...bEstilo(C.verde), width: '100%' }}>
                {cargando ? 'ABRIENDO…' : '🔑 INICIAR OPERACIONES'}
              </button>
            </div>
          )}
        </div>
      )}

      {pestana === 'anticipos' && (
        <div>
          <div style={{ fontSize: '0.8rem', fontWeight: 'bold', color: C.verde, marginBottom: '8px' }}>
            💰 Registro de Anticipo / Depósito Previo de Paciente (Tasa BCV: {fmtBs(num(tasa))})
          </div>
          <div style={{ background: C.panel2, border: '1px solid ' + C.border, borderRadius: '8px', padding: '10px', display: 'grid', gap: '8px', marginBottom: '12px' }}>
            <div style={{ display: 'grid', gridTemplateColumns: '1fr 150px', gap: '8px' }}>
              <select
                value={formAnticipo.pacienteId}
                onChange={(e) => setFormAnticipo((p) => ({ ...p, pacienteId: e.target.value }))}
                style={{ ...inputEstilo, width: '100%' }}
              >
                <option value="">— Seleccione Paciente * —</option>
                {pacientesLista.map((c) => (
                  <option key={c.id} value={c.id}>{c.nombre} ({c.rif})</option>
                ))}
              </select>
              <select
                value={formAnticipo.departamento}
                onChange={(e) => setFormAnticipo((p) => ({ ...p, departamento: e.target.value }))}
                style={{ ...inputEstilo, width: '100%' }}
              >
                <option value="ADMISION">Admisión</option>
                <option value="QUIROFANO">Quirófano</option>
                <option value="EMERGENCIA">Emergencia</option>
                <option value="HOSPITALIZACION">Hospitalización</option>
              </select>
            </div>

            <div style={{ display: 'grid', gridTemplateColumns: '1fr 1fr', gap: '8px' }}>
              <select
                value={formAnticipo.metodoPago}
                onChange={(e) => setFormAnticipo((p) => ({ ...p, metodoPago: e.target.value, cuentaBancariaId: '', referencia: '' }))}
                style={{ ...inputEstilo, width: '100%' }}
              >
                {metodosActivos.map((m) => (
                  <option key={m.codigo} value={m.codigo}>{m.label}</option>
                ))}
              </select>

              {esMetodoUSD(formAnticipo.metodoPago) ? (
                <input
                  type="number"
                  step="0.01"
                  min="0"
                  value={formAnticipo.montoUSD}
                  onChange={(e) => setFormAnticipo((p) => ({ ...p, montoUSD: e.target.value }))}
                  placeholder="Monto USD ($) *"
                  style={{ ...inputEstilo, width: '100%', textAlign: 'right' }}
                />
              ) : (
                <input
                  type="number"
                  step="0.01"
                  min="0"
                  value={formAnticipo.montoVES}
                  onChange={(e) => setFormAnticipo((p) => ({ ...p, montoVES: e.target.value }))}
                  placeholder="Monto Bolívares (Bs.) *"
                  style={{ ...inputEstilo, width: '100%', textAlign: 'right' }}
                />
              )}
            </div>

            {infoMetodo(formAnticipo.metodoPago, metodosActivos).requiereBanco && (
              <div style={{ display: 'grid', gridTemplateColumns: '1fr 180px', gap: '8px' }}>
                <select
                  value={formAnticipo.cuentaBancariaId}
                  onChange={(e) => setFormAnticipo((p) => ({ ...p, cuentaBancariaId: e.target.value }))}
                  style={{ ...inputEstilo, width: '100%' }}
                >
                  <option value="">— Seleccione Banco Destino * —</option>
                  {cuentasBancarias.map((b) => (
                    <option key={b.id} value={b.id}>{b.banco} · {b.numeroCuenta} ({b.moneda})</option>
                  ))}
                </select>
                <input
                  value={formAnticipo.referencia}
                  onChange={(e) => setFormAnticipo((p) => ({ ...p, referencia: e.target.value }))}
                  placeholder="N° Referencia *"
                  style={{ ...inputEstilo, width: '100%' }}
                />
              </div>
            )}

            <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', fontSize: '0.73rem', color: C.azul }}>
              <span>
                Equivalente congelado:{' '}
                {(esMetodoUSD(formAnticipo.metodoPago))
                  ? `≈ ${fmtBs(num(formAnticipo.montoUSD) * (num(tasa) > 0 ? num(tasa) : 1))} Bs.`
                  : `≈ $${fmt2(num(tasa) > 0 ? num(formAnticipo.montoVES) / num(tasa) : 0)} USD`}
              </span>
            </div>

            <input
              value={formAnticipo.observacion}
              onChange={(e) => setFormAnticipo((p) => ({ ...p, observacion: e.target.value }))}
              placeholder="Observación (ej: Depósito pre-operatorio)"
              style={{ ...inputEstilo, width: '100%' }}
            />
            <button onClick={registrarAnticipo} disabled={cargando} style={{ ...bEstilo(C.verde), width: '100%' }}>
              {cargando ? 'GUARDANDO…' : '💾 REGISTRAR ANTICIPO'}
            </button>
          </div>

          <div style={{ fontSize: '0.76rem', fontWeight: 'bold', color: C.mute, marginBottom: '6px' }}>
            Anticipos recientes ({anticiposLista.length})
          </div>
          {anticiposLista.length === 0 ? (
            <div style={{ fontSize: '0.75rem', color: C.dim }}>Sin anticipos registrados en esta empresa.</div>
          ) : (
            <div style={{ maxHeight: '220px', overflowY: 'auto' }}>
              <table style={{ width: '100%', borderCollapse: 'collapse', fontSize: '0.74rem' }}>
                <thead>
                  <tr style={{ color: C.mute, textAlign: 'left' }}>
                    <th style={{ padding: '4px' }}>Paciente</th>
                    <th style={{ padding: '4px' }}>Canal / Ref</th>
                    <th style={{ padding: '4px', textAlign: 'right' }}>Saldo Disp.</th>
                    <th style={{ padding: '4px' }}>Estado</th>
                    <th style={{ padding: '4px' }}></th>
                  </tr>
                </thead>
                <tbody>
                  {anticiposLista.slice(0, 20).map((a) => (
                    <tr key={a.id} style={{ borderTop: '1px solid ' + C.border }}>
                      <td style={{ padding: '4px' }}><b>ANT-{a.id}</b> · {a.pacienteNombre}</td>
                      <td style={{ padding: '4px', color: C.mute }}>{a.metodoPago}{a.referencia ? ` · ${a.referencia}` : ''}</td>
                      <td style={{ padding: '4px', textAlign: 'right', color: C.verde }}>${fmt2(a.saldoDisponibleUSD)} / {fmtBs(a.saldoDisponibleVES)} Bs</td>
                      <td style={{ padding: '4px' }}>{a.estado}</td>
                      <td style={{ padding: '4px', textAlign: 'right' }}>
                        {a.estado === 'DISPONIBLE' && (
                          <button onClick={() => anularAnticipo(a.id)} style={{ background: 'transparent', border: 'none', color: C.rojo, cursor: 'pointer', fontSize: '0.7rem' }}>
                            Anular
                          </button>
                        )}
                      </td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
          )}
        </div>
      )}

      {pestana === 'movimientos' && (
        <div>
          <div style={{ fontSize: '0.78rem', fontWeight: 'bold', color: C.azul, marginBottom: '8px' }}>Movimientos de caja chica del turno</div>
          {movimientos.length === 0 ? (
            <div style={{ fontSize: '0.75rem', color: C.dim, marginBottom: '10px' }}>Sin movimientos registrados.</div>
          ) : (
            <table style={{ width: '100%', borderCollapse: 'collapse', fontSize: '0.78rem', marginBottom: '10px' }}>
              <thead>
                <tr style={{ color: C.mute, textAlign: 'left' }}>
                  <th style={{ padding: '4px' }}>Tipo</th>
                  <th style={{ padding: '4px' }}>Concepto</th>
                  <th style={{ padding: '4px', textAlign: 'right' }}>USD</th>
                  <th style={{ padding: '4px', textAlign: 'right' }}>Bs</th>
                </tr>
              </thead>
              <tbody>
                {movimientos.map((m) => (
                  <tr key={m.id} style={{ borderTop: '1px solid ' + C.border }}>
                    <td style={{ padding: '4px', color: m.tipo === 'INGRESO' ? C.verde : C.rojo }}>{m.tipo}</td>
                    <td style={{ padding: '4px' }}>{m.concepto || ''}</td>
                    <td style={{ padding: '4px', textAlign: 'right' }}>${fmt2(m.montoUSD)}</td>
                    <td style={{ padding: '4px', textAlign: 'right' }}>{fmtBs(m.montoVES)}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          )}

          <div style={{ background: C.panel2, border: '1px solid ' + C.border, borderRadius: '8px', padding: '10px', display: 'grid', gap: '8px' }}>
            <div style={{ display: 'flex', gap: '8px', alignItems: 'center' }}>
              <select value={nuevoMov.tipo} onChange={(e) => setNuevoMov((p) => ({ ...p, tipo: e.target.value }))} style={{ ...inputEstilo, width: '130px' }}>
                <option value="EGRESO">Egreso</option>
                <option value="INGRESO">Ingreso</option>
              </select>
              <input type="number" step="0.01" min="0" value={nuevoMov.montoUSD} onChange={(e) => setNuevoMov((p) => ({ ...p, montoUSD: e.target.value }))} style={{ ...inputEstilo, width: '110px' }} placeholder="USD" />
              <input type="number" step="0.01" min="0" value={nuevoMov.montoVES} onChange={(e) => setNuevoMov((p) => ({ ...p, montoVES: e.target.value }))} style={{ ...inputEstilo, width: '110px' }} placeholder="Bs" />
            </div>
            <input value={nuevoMov.concepto} onChange={(e) => setNuevoMov((p) => ({ ...p, concepto: e.target.value }))} style={{ ...inputEstilo, width: '100%' }} placeholder="Concepto (ej: compra de insumos)" />
            <button onClick={registrarMovimiento} disabled={cargando} style={{ ...bEstilo(C.verde), width: '100%' }}>
              {cargando ? 'GUARDANDO…' : '➕ Registrar movimiento'}
            </button>
          </div>
        </div>
      )}

      {esMaquinaFiscal && pestana === 'reporte' && (
        <div>
          <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', marginBottom: '8px', flexWrap: 'wrap', gap: '8px' }}>
            <span style={{ fontSize: '0.78rem', color: C.mute }}>Corte X del turno · tasa {fmtBs(num(tasa))} Bs/$</span>
            <div style={{ display: 'flex', gap: '8px' }}>
              <button
                type="button"
                disabled={ejecutandoHka80}
                onClick={async () => {
                  setEjecutandoHka80(true);
                  try {
                    const rx = await FiscalAgentClient.emitirReporteX(cfgAgenteDesdeEmpresa(empresaActiva));
                    setUltimoTicketX(rx);
                    alert(`✅ Reporte X (I0X) impreso en HKA80 ${rx.serialMaquina || ''}.`);
                  } catch (err) {
                    alert(`❌ Error emitiendo Reporte X en HKA80: ${err?.message || ''}`);
                  } finally {
                    setEjecutandoHka80(false);
                  }
                }}
                style={bEstilo(C.verde)}
              >
                {ejecutandoHka80 ? '⏳ Imprimiendo…' : '📊 Emitir Reporte X (Informativo)'}
              </button>
              <button onClick={cargarDatos} style={bEstilo(C.azul)}>🔄 Refrescar</button>
            </div>
          </div>
          {ultimoTicketX && (
            <div style={{ background: '#052e16', border: '1px solid ' + C.verde, borderRadius: '8px', padding: '8px 10px', marginBottom: '8px', fontSize: '0.78rem', color: '#a7f3d0' }}>
              <b>Último Reporte X (HKA80):</b> Serial {ultimoTicketX.serialMaquina} · Último Z #{ultimoTicketX.ultimoZ} · Facturas hoy: {ultimoTicketX.facturasHoy} · Total máquina: {fmtBs(ultimoTicketX.totalDiarioBs)} Bs.
            </div>
          )}
          <div style={{ background: C.panel2, border: '1px solid ' + C.border, borderRadius: '8px', padding: '10px', display: 'grid', gridTemplateColumns: 'repeat(auto-fit, minmax(140px, 1fr))', gap: '8px' }}>
            <div><div style={{ fontSize: '0.68rem', color: C.mute }}>Total vendido USD</div><div style={{ fontWeight: 'bold' }}>${fmt2(reporte?.totalVendidoUSD)}</div></div>
            <div><div style={{ fontSize: '0.68rem', color: C.mute }}>Total vendido Bs</div><div style={{ fontWeight: 'bold' }}>{fmtBs(reporte?.totalVendidoVES)}</div></div>
            <div><div style={{ fontSize: '0.68rem', color: C.mute }}>Crédito USD</div><div style={{ fontWeight: 'bold', color: C.ambar }}>${fmt2(reporte?.totalCreditoUSD)}</div></div>
            <div><div style={{ fontSize: '0.68rem', color: C.mute }}>N° de ventas</div><div style={{ fontWeight: 'bold' }}>{num(reporte?.cantidadVentas)}</div></div>
          </div>
        </div>
      )}

      {esMaquinaFiscal && pestana === 'reportez' && (
        <div>
          <div style={{ background: C.panel2, border: '1px solid #1e3a8a', borderRadius: '8px', padding: '12px', marginBottom: '12px' }}>
            <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', flexWrap: 'wrap', gap: '8px', marginBottom: '8px' }}>
              <div>
                <div style={{ fontWeight: 'bold', color: C.azul, fontSize: '0.9rem' }}>🖨️ Cierres de Máquina Fiscal (HKA80)</div>
                <div style={{ fontSize: '0.74rem', color: C.mute }}>
                  Serial configurado: <b>{empresaActiva?.serialMaquinaFiscal || 'Z7C7016811'}</b>
                </div>
              </div>
              <div style={{ display: 'flex', gap: '6px', flexWrap: 'wrap' }}>
                <button
                  type="button"
                  disabled={ejecutandoHka80}
                  onClick={async () => {
                    setEjecutandoHka80(true);
                    try {
                      const rx = await FiscalAgentClient.emitirReporteX(cfgAgenteDesdeEmpresa(empresaActiva));
                      setUltimoTicketX(rx);
                      alert(`✅ Reporte X impreso en HKA80 (${rx.serialMaquina}).`);
                    } catch (err) {
                      alert(`❌ Error en Reporte X: ${err?.message || ''}`);
                    } finally {
                      setEjecutandoHka80(false);
                    }
                  }}
                  style={bEstilo(C.azul)}
                >
                  📊 Emitir Reporte X (Informativo)
                </button>
                <button
                  type="button"
                  disabled={ejecutandoHka80}
                  onClick={() => setModalConfirmZ(true)}
                  style={bEstilo(C.ambar)}
                >
                  🔒 Emitir Reporte Z (Cierre Fiscal Diario)
                </button>
                <button
                  type="button"
                  onClick={() => setModalAnuladaMaq(true)}
                  style={bEstilo(C.rojo)}
                >
                  ⚠️ Registrar factura anulada en máquina
                </button>
              </div>
            </div>

            {ultimoZRegistrado && (
              <div style={{ background: '#052e16', border: '1px solid ' + C.verde, borderRadius: '6px', padding: '10px', fontSize: '0.78rem', color: '#a7f3d0', marginTop: '8px' }}>
                <b>Cuadre HKA80 vs. Tyted POS (Z #{ultimoZRegistrado.numeroZ}):</b>{' '}
                Máquina HKA80: <b>{fmtBs(ultimoZRegistrado.totalVentasDiariasBs)} Bs.</b> ·
                Tyted POS: <b>{fmtBs(ultimoZRegistrado.totalErpBs)} Bs.</b> ·
                Diferencia: <b style={{ color: Math.abs(num(ultimoZRegistrado.diferenciaBs)) < 0.05 ? '#34d399' : '#fca5a5' }}>{fmtBs(ultimoZRegistrado.diferenciaBs)} Bs.</b>
              </div>
            )}

            {reportesZGuardados.length > 0 && (
              <div style={{ marginTop: '10px', overflowX: 'auto' }}>
                <table style={{ width: '100%', borderCollapse: 'collapse', fontSize: '0.74rem' }}>
                  <thead>
                    <tr style={{ color: C.mute, textAlign: 'left', borderBottom: '1px solid ' + C.border }}>
                      <th style={{ padding: '4px' }}>Z #</th>
                      <th style={{ padding: '4px' }}>Serial</th>
                      <th style={{ padding: '4px' }}>Fecha</th>
                      <th style={{ padding: '4px', textAlign: 'right' }}>Total HKA80</th>
                      <th style={{ padding: '4px', textAlign: 'right' }}>Total Tyted</th>
                      <th style={{ padding: '4px', textAlign: 'right' }}>Dif. (Bs.)</th>
                    </tr>
                  </thead>
                  <tbody>
                    {reportesZGuardados.slice(0, 8).map((rz) => (
                      <tr key={rz.id} style={{ borderTop: '1px solid ' + C.border }}>
                        <td style={{ padding: '4px', fontWeight: 'bold' }}>{rz.numeroZ}</td>
                        <td style={{ padding: '4px' }}>{rz.serialMaquinaFiscal}</td>
                        <td style={{ padding: '4px' }}>{new Date(rz.fechaReporte).toLocaleDateString('es-VE')}</td>
                        <td style={{ padding: '4px', textAlign: 'right' }}>{fmtBs(rz.totalVentasDiariasBs)}</td>
                        <td style={{ padding: '4px', textAlign: 'right' }}>{fmtBs(rz.totalErpBs)}</td>
                        <td style={{ padding: '4px', textAlign: 'right', color: Math.abs(num(rz.diferenciaBs)) < 0.05 ? C.verde : C.rojo, fontWeight: 'bold' }}>
                          {fmtBs(rz.diferenciaBs)}
                        </td>
                      </tr>
                    ))}
                  </tbody>
                </table>
              </div>
            )}
          </div>

          {modalConfirmZ && (
            <div style={{ background: '#451a03', border: '1px solid ' + C.ambar, borderRadius: '8px', padding: '12px', marginBottom: '12px', fontSize: '0.8rem' }}>
              <div style={{ fontWeight: 'bold', color: '#fde68a', marginBottom: '6px' }}>
                ⚠️ Confirmación Obligatoria de Cierre Fiscal Diario (I0Z)
              </div>
              <p style={{ margin: '0 0 10px 0', color: '#fef3c7' }}>
                El Reporte Z reinicia los acumuladores diarios de la máquina fiscal HKA80 y cierra la jornada tributaria. ¿Confirma ejecutar <b>I0Z</b> ahora?
              </p>
              <div style={{ display: 'flex', gap: '8px', justifyContent: 'flex-end' }}>
                <button type="button" onClick={() => setModalConfirmZ(false)} style={bEstilo('#94a3b8')}>Cancelar</button>
                <button
                  type="button"
                  disabled={ejecutandoHka80}
                  onClick={async () => {
                    setEjecutandoHka80(true);
                    try {
                      const rzAgente = await FiscalAgentClient.emitirReporteZ(true, cfgAgenteDesdeEmpresa(empresaActiva));
                      const resApi = await fetch(`${API_URL}/ReportesZ`, {
                        method: 'POST',
                        headers: headers(),
                        body: JSON.stringify({
                          empresaId,
                          serialMaquinaFiscal: rzAgente.serialMaquina || empresaActiva?.serialMaquinaFiscal || 'Z7C7016811',
                          numeroZ: String(rzAgente.numeroZ).padStart(4, '0'),
                          cantidadFacturas: num(rzAgente.facturasDelDia),
                          totalVentasDiariasBs: num(rzAgente.totalDiarioBs)
                        })
                      });
                      const guardado = await resApi.json().catch(() => ({}));
                      if (!resApi.ok) {
                        alert(`Reporte Z emitido en HKA80 (#${rzAgente.numeroZ}), pero falló guardado en Tyted: ${guardado?.message || ''}`);
                      } else {
                        setUltimoZRegistrado(guardado);
                        alert(`✅ Cierre Fiscal Z #${guardado.numeroZ} registrado en Tyted.`);
                      }
                      setModalConfirmZ(false);
                      await cargarDatos();
                    } catch (err) {
                      alert(`❌ Error ejecutando Reporte Z: ${err?.message || ''}`);
                    } finally {
                      setEjecutandoHka80(false);
                    }
                  }}
                  style={bEstilo(C.verde)}
                >
                  {ejecutandoHka80 ? '⏳ Ejecutando I0Z…' : '✅ Confirmar y Emitir Z'}
                </button>
              </div>
            </div>
          )}

          {modalAnuladaMaq && (
            <div style={{ background: '#2d1215', border: '1px solid ' + C.rojo, borderRadius: '8px', padding: '12px', marginBottom: '12px', fontSize: '0.8rem', display: 'grid', gap: '8px' }}>
              <div style={{ fontWeight: 'bold', color: '#fecaca' }}>⚠️ Registrar Factura Anulada en Máquina Fiscal (0,00 Bs.)</div>
              <div style={{ display: 'grid', gridTemplateColumns: '1fr 1fr 1fr', gap: '8px' }}>
                <input
                  value={formAnuladaMaq.numeroFactura}
                  onChange={(e) => setFormAnuladaMaq((p) => ({ ...p, numeroFactura: e.target.value }))}
                  placeholder="N° Ticket (ej. 00002761) *"
                  style={inputEstilo}
                />
                <input
                  value={formAnuladaMaq.numeroReporteZ}
                  onChange={(e) => setFormAnuladaMaq((p) => ({ ...p, numeroReporteZ: e.target.value }))}
                  placeholder="N° Reporte Z (opc.)"
                  style={inputEstilo}
                />
                <input
                  type="date"
                  value={formAnuladaMaq.fechaVenta}
                  onChange={(e) => setFormAnuladaMaq((p) => ({ ...p, fechaVenta: e.target.value }))}
                  style={inputEstilo}
                />
              </div>
              <input
                value={formAnuladaMaq.motivo}
                onChange={(e) => setFormAnuladaMaq((p) => ({ ...p, motivo: e.target.value }))}
                placeholder="Motivo de anulación"
                style={inputEstilo}
              />
              <div style={{ display: 'flex', gap: '8px', justifyContent: 'flex-end' }}>
                <button type="button" onClick={() => setModalAnuladaMaq(false)} style={bEstilo('#94a3b8')}>Cancelar</button>
                <button
                  type="button"
                  disabled={ejecutandoHka80}
                  onClick={async () => {
                    if (!formAnuladaMaq.numeroFactura.trim()) { alert('Ingrese el N° de ticket fiscal anulado.'); return; }
                    setEjecutandoHka80(true);
                    try {
                      const res = await fetch(`${API_URL}/Ventas/registrar-anulada-fiscal`, {
                        method: 'POST',
                        headers: headers(),
                        body: JSON.stringify({
                          empresaId,
                          numeroFactura: formAnuladaMaq.numeroFactura.trim(),
                          serialMaquinaFiscal: empresaActiva?.serialMaquinaFiscal || null,
                          numeroReporteZ: formAnuladaMaq.numeroReporteZ.trim() || null,
                          fechaVenta: formAnuladaMaq.fechaVenta ? `${formAnuladaMaq.fechaVenta}T12:00:00` : null,
                          motivo: formAnuladaMaq.motivo.trim()
                        })
                      });
                      const d = await res.json().catch(() => ({}));
                      if (!res.ok) { alert(d?.message || 'No se pudo registrar.'); return; }
                      alert(`✅ Ticket anulado #${d.numeroFactura} registrado en 0,00 Bs. para el Libro de Ventas.`);
                      setModalAnuladaMaq(false);
                      setFormAnuladaMaq((p) => ({ ...p, numeroFactura: '', numeroReporteZ: '' }));
                    } catch {
                      alert('Error de conexión al registrar ticket anulado.');
                    } finally {
                      setEjecutandoHka80(false);
                    }
                  }}
                  style={bEstilo(C.verde)}
                >
                  {ejecutandoHka80 ? '⏳ Guardando…' : '💾 Guardar Anulada (0,00 Bs.)'}
                </button>
              </div>
            </div>
          )}

          <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', marginBottom: '8px' }}>
            <span style={{ fontSize: '0.78rem', color: C.mute }}>Corte Z del día · {reporteZ?.fecha ? new Date(reporteZ.fecha).toLocaleDateString('es-VE') : ''}</span>
            <button onClick={cargarDatos} style={bEstilo(C.azul)}>🔄 Refrescar</button>
          </div>
          <div style={{ background: C.panel2, border: '1px solid ' + C.border, borderRadius: '8px', padding: '10px', display: 'grid', gridTemplateColumns: 'repeat(auto-fit, minmax(150px, 1fr))', gap: '8px', marginBottom: '10px' }}>
            <div><div style={{ fontSize: '0.68rem', color: C.mute }}>Total vendido USD</div><div style={{ fontWeight: 'bold' }}>${fmt2(reporteZ?.totalVendidoUSD)}</div></div>
            <div><div style={{ fontSize: '0.68rem', color: C.mute }}>Total vendido Bs</div><div style={{ fontWeight: 'bold' }}>{fmtBs(reporteZ?.totalVendidoVES)}</div></div>
            <div><div style={{ fontSize: '0.68rem', color: C.mute }}>N° de ventas</div><div style={{ fontWeight: 'bold' }}>{num(reporteZ?.cantidadVentas)}</div></div>
          </div>
          <div style={{ fontSize: '0.78rem', fontWeight: 'bold', color: C.azul, marginBottom: '6px' }}>Separación Art. 10 LIVA</div>
          <table style={{ width: '100%', borderCollapse: 'collapse', fontSize: '0.78rem' }}>
            <thead>
              <tr style={{ color: C.mute, textAlign: 'left' }}>
                <th style={{ padding: '4px' }}>Concepto</th>
                <th style={{ padding: '4px', textAlign: 'right' }}>USD</th>
                <th style={{ padding: '4px', textAlign: 'right' }}>Bs</th>
              </tr>
            </thead>
            <tbody>
              <tr style={{ borderTop: '1px solid ' + C.border }}>
                <td style={{ padding: '4px' }}>Ingresos propios</td>
                <td style={{ padding: '4px', textAlign: 'right' }}>${fmt2(reporteZ?.ingresosPropiosUSD)}</td>
                <td style={{ padding: '4px', textAlign: 'right' }}>{fmtBs(reporteZ?.ingresosPropiosVES)}</td>
              </tr>
              <tr style={{ borderTop: '1px solid ' + C.border }}>
                <td style={{ padding: '4px', color: C.morado }}>Honorarios de terceros</td>
                <td style={{ padding: '4px', textAlign: 'right', color: C.morado }}>${fmt2(reporteZ?.honorariosTercerosUSD)}</td>
                <td style={{ padding: '4px', textAlign: 'right', color: C.morado }}>{fmtBs(reporteZ?.honorariosTercerosVES)}</td>
              </tr>
            </tbody>
          </table>
        </div>
      )}

      {pestana === 'arqueo' && (
        <div>
          {cerrado ? (
            <div style={{ padding: '24px', textAlign: 'center' }}>
              <div style={{ fontSize: '2rem' }}>✅</div>
              <h3 style={{ color: C.verde, margin: '8px 0' }}>Cierre exitoso</h3>
              <p style={{ color: C.mute }}>El turno ha sido cerrado y registrado.</p>
              <div style={{ display: 'flex', gap: '8px', justifyContent: 'center', flexWrap: 'wrap' }}>
                <button type="button" onClick={() => setMostrarReportesCaja(true)} style={bEstilo('#14b8a6')}>
                  🖨️ Reimprimir Cierre Recién Cerrado
                </button>
                {onClose && <button onClick={onClose} style={bEstilo(C.azul)}>Volver</button>}
              </div>
            </div>
          ) : (
            <>
              <div style={{ display: 'grid', gap: '8px', marginBottom: '12px' }}>
                {CAMPOS_ARQUEO.map((c) => (
                  <div key={c.campo} style={{ background: C.panel2, border: '1px solid ' + C.border, borderRadius: '8px', padding: '8px 10px' }}>
                    <div style={{ display: 'flex', alignItems: 'center', gap: '8px' }}>
                      <label style={{ flex: 1, fontSize: '0.78rem', color: C.text, fontWeight: 'bold' }}>{c.label}</label>
                      <input
                        type="number"
                        step="0.01"
                        min="0"
                        value={declarado[c.campo]}
                        onChange={(e) => {
                          setDeclarado((p) => ({ ...p, [c.campo]: e.target.value }));
                          if (resultadoCuadre) setResultadoCuadre(null);
                        }}
                        style={{ ...inputEstilo, width: '160px', textAlign: 'right' }}
                        placeholder="0.00"
                      />
                    </div>
                    {c.mostrarEquivalenteBs && num(tasa) > 0 && (
                      <div style={{ textAlign: 'right', fontSize: '0.7rem', color: C.azul, marginTop: '4px' }}>
                        Equivalente a tasa BCV ({fmtBs(num(tasa))} Bs/$): <b>{fmtBs(num(declarado[c.campo]) * num(tasa))} Bs.</b>
                      </div>
                    )}
                  </div>
                ))}
              </div>

              <div style={{ marginBottom: '10px' }}>
                <label style={{ fontSize: '0.72rem', color: C.mute, display: 'block', marginBottom: '4px' }}>Cuenta Caja Puente (1.1.1.1.*) para el cierre</label>
                <select value={cuentaCierreId} onChange={(e) => setCuentaCierreId(e.target.value)} style={{ ...inputEstilo, width: '100%' }}>
                  <option value="">— Caja predefinida (1.1.1.1.01) —</option>
                  {cuentasCaja.map((c) => <option key={c.id} value={c.id}>{c.codigoCuenta} · {c.nombreCuenta}</option>)}
                </select>
              </div>

              {resultadoCuadre ? (
                <div style={{ display: 'grid', gap: '10px', marginBottom: '10px' }}>
                  {/* 1. Conciliación por medio de pago (contado) */}
                  <div style={{ background: C.panel2, border: '1px solid ' + (String(resultadoCuadre.estado).toLowerCase() === 'cuadrado' ? C.verde : C.rojo), borderRadius: '8px', padding: '12px' }}>
                    <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', marginBottom: '8px' }}>
                      <span style={{ fontWeight: 'bold', color: String(resultadoCuadre.estado).toLowerCase() === 'cuadrado' ? C.verde : C.rojo }}>
                        {String(resultadoCuadre.estado).toUpperCase()} — {resultadoCuadre.mensaje}
                      </span>
                      <button onClick={() => setResultadoCuadre(null)} style={{ background: 'transparent', border: 'none', color: C.azul, cursor: 'pointer', fontSize: '0.75rem', textDecoration: 'underline' }}>
                        Corregir montos
                      </button>
                    </div>
                    <table style={{ width: '100%', borderCollapse: 'collapse', fontSize: '0.75rem' }}>
                      <thead>
                        <tr style={{ color: C.mute, textAlign: 'left', borderBottom: '1px solid ' + C.border }}>
                          <th style={{ padding: '4px' }}>Medio de Pago (Contado)</th>
                          <th style={{ padding: '4px', textAlign: 'right' }}>Sistema</th>
                          <th style={{ padding: '4px', textAlign: 'right' }}>Declarado</th>
                          <th style={{ padding: '4px', textAlign: 'right' }}>Diferencia</th>
                        </tr>
                      </thead>
                      <tbody>
                        {filasConciliacion.map((f) => (
                          <tr key={f.label} style={{ borderTop: '1px solid ' + C.border }}>
                            <td style={{ padding: '5px 4px' }}>{f.label}</td>
                            <td style={{ padding: '5px 4px', textAlign: 'right' }}>{f.sistema}</td>
                            <td style={{ padding: '5px 4px', textAlign: 'right' }}>{f.declarado}</td>
                            <td style={{ padding: '5px 4px', textAlign: 'right', fontWeight: 'bold', color: Math.abs(f.dif) < 0.01 ? C.verde : C.rojo }}>
                              {f.difTxt}
                            </td>
                          </tr>
                        ))}
                      </tbody>
                    </table>
                  </div>

                  {/* 2. Total Facturado a Crédito / Carta Aval (no exigible en gaveta) */}
                  <div style={{ background: C.panel2, border: '1px solid ' + C.ambar, borderRadius: '8px', padding: '10px 12px', display: 'flex', justifyContent: 'space-between', alignItems: 'center', flexWrap: 'wrap', gap: '8px' }}>
                    <div>
                      <div style={{ fontSize: '0.78rem', fontWeight: 'bold', color: C.ambar }}>
                        📄 Total Facturado a Crédito / Carta Aval (No exigible en gaveta)
                      </div>
                      <div style={{ fontSize: '0.7rem', color: C.mute }}>
                        {num(resultadoCuadre.credito?.cantidad)} factura(s) enviadas a Cuentas por Cobrar
                      </div>
                    </div>
                    <div style={{ textAlign: 'right', fontWeight: 'bold' }}>
                      <div style={{ color: C.text }}>${fmt2(resultadoCuadre.credito?.totalUSD)} USD</div>
                      <div style={{ fontSize: '0.72rem', color: C.mute }}>{fmtBs(resultadoCuadre.credito?.totalVES)} Bs.</div>
                    </div>
                  </div>

                  {resultadoCuadre.anticipos && (
                    <div style={{ background: C.panel2, border: '1px solid ' + C.verde, borderRadius: '8px', padding: '8px 12px', display: 'flex', justifyContent: 'space-between', flexWrap: 'wrap', gap: '8px', fontSize: '0.76rem' }}>
                      <span>
                        💰 <b>Anticipos Recibidos en Turno ({num(resultadoCuadre.anticipos.recibidosCantidad)}):</b>{' '}
                        ${fmt2(resultadoCuadre.anticipos.recibidosUSD)} USD ({fmtBs(resultadoCuadre.anticipos.recibidosVES)} Bs.)
                      </span>
                      <span>
                        ⚡ <b>Anticipos Aplicados a Facturas:</b>{' '}
                        ${fmt2(resultadoCuadre.anticipos.aplicadosUSD)} USD ({fmtBs(resultadoCuadre.anticipos.aplicadosVES)} Bs.)
                      </span>
                    </div>
                  )}

                  {/* 3. Control de Correlativos del Turno (Forma Libre / Digital) */}
                  <div style={{ background: C.panel2, border: '1px solid ' + C.azul, borderRadius: '8px', padding: '10px 12px' }}>
                    <div style={{ fontSize: '0.78rem', fontWeight: 'bold', color: C.azul, marginBottom: '6px' }}>
                      🧾 Control de Correlativos del Turno
                    </div>
                    <div style={{ display: 'grid', gridTemplateColumns: 'repeat(auto-fit, minmax(150px, 1fr))', gap: '8px', fontSize: '0.75rem' }}>
                      <div>
                        <div style={{ color: C.mute, fontSize: '0.68rem' }}>Factura Inicial / Final</div>
                        <div style={{ fontWeight: 'bold' }}>
                          {resultadoCuadre.correlativos?.primeraFactura || '—'} → {resultadoCuadre.correlativos?.ultimaFactura || '—'}
                        </div>
                      </div>
                      <div>
                        <div style={{ color: C.mute, fontSize: '0.68rem' }}>Rango N° de Control</div>
                        <div style={{ fontWeight: 'bold' }}>
                          {resultadoCuadre.correlativos?.controlInicial || '—'} → {resultadoCuadre.correlativos?.controlFinal || '—'}
                        </div>
                      </div>
                      <div>
                        <div style={{ color: C.mute, fontSize: '0.68rem' }}>Documentos / Anuladas</div>
                        <div style={{ fontWeight: 'bold' }}>
                          {num(resultadoCuadre.correlativos?.cantidadDocumentos)} emitidos ·{' '}
                          <span style={{ color: num(resultadoCuadre.correlativos?.cantidadAnuladas) > 0 ? C.rojo : C.verde }}>
                            {num(resultadoCuadre.correlativos?.cantidadAnuladas)} anulada(s)
                          </span>
                        </div>
                      </div>
                    </div>
                  </div>

                  {/* 4. Liquidación Agrupada de Caja hacia Bancos (Lotes POS / Pago Móvil / Zelle / Depósito Efectivo) */}
                  {lotesLiquidacion.length > 0 && (
                    <div style={{ background: C.panel2, border: '1px solid ' + C.morado, borderRadius: '8px', padding: '12px' }}>
                      <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', marginBottom: '8px', flexWrap: 'wrap', gap: '6px' }}>
                        <span style={{ fontSize: '0.8rem', fontWeight: 'bold', color: C.morado }}>
                          🏦 Pase Agrupado a Bancos (Cierre de Lotes y Depósitos)
                        </span>
                        <span style={{ fontSize: '0.68rem', color: C.mute }}>
                          Desmarca efectivo si se deposita luego en Bancos → Caja a Banco
                        </span>
                      </div>
                      <div style={{ display: 'grid', gap: '8px' }}>
                        {lotesLiquidacion.map((l) => {
                          const items = Array.isArray(l.items) ? l.items : (l.items?.$values || []);
                          const metodoUpper = String(l.metodoPago || '').toUpperCase();
                          const esUsd = l.moneda === 'USD' || esMetodoUSD(metodoUpper);
                          const esTarjetaPos = metodoUpper === 'PUNTO_VENTA' || metodoUpper === 'BIOPAGO' || metodoUpper === 'TARJETA_DEBITO' || metodoUpper === 'TARJETA_CREDITO';
                          const etiquetaMet = infoMetodo(metodoUpper, metodosActivos).label || l.metodoPago;
                          return (
                            <div key={l.key} style={{ background: C.panel, border: '1px solid ' + (l.enviarABanco ? C.verde : C.border), borderRadius: '6px', padding: '8px' }}>
                              <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', gap: '8px', flexWrap: 'wrap' }}>
                                <label style={{ display: 'flex', alignItems: 'center', gap: '6px', cursor: 'pointer', fontSize: '0.78rem', fontWeight: 'bold' }}>
                                  <input
                                    type="checkbox"
                                    checked={l.enviarABanco}
                                    onChange={(e) => actualizarLote(l.key, { enviarABanco: e.target.checked })}
                                  />
                                  <span>{etiquetaMet}</span>
                                  <span style={{ fontSize: '0.7rem', color: C.azul }}>
                                    ({l.cantidad} ops){l.bancoSugerido ? ` · ${l.bancoSugerido}` : ''}
                                  </span>
                                </label>
                                <div style={{ display: 'flex', alignItems: 'center', gap: '8px' }}>
                                  <span style={{ fontWeight: 'bold', fontSize: '0.78rem', color: C.verde }}>
                                    {esUsd ? `$${fmt2(l.totalUSD)} USD` : `${fmtBs(l.totalVES)} Bs.`}
                                  </span>
                                  <button
                                    type="button"
                                    onClick={() => setGrupoExpandido(grupoExpandido === l.key ? null : l.key)}
                                    style={{ background: 'transparent', border: '1px solid ' + C.border, color: C.mute, borderRadius: '4px', padding: '2px 6px', fontSize: '0.68rem', cursor: 'pointer' }}
                                  >
                                    {grupoExpandido === l.key ? 'Ocultar' : 'Ver ops'}
                                  </button>
                                </div>
                              </div>

                              {l.enviarABanco && (
                                <div style={{ display: 'grid', gridTemplateColumns: 'repeat(auto-fit, minmax(140px, 1fr))', gap: '6px', marginTop: '8px' }}>
                                  <select
                                    value={l.cuentaBancariaDestinoId}
                                    onChange={(e) => actualizarLote(l.key, { cuentaBancariaDestinoId: e.target.value })}
                                    style={{ ...inputEstilo, padding: '5px', fontSize: '0.72rem' }}
                                  >
                                    <option value="">— Banco destino * —</option>
                                    {cuentasBancarias.map((b) => (
                                      <option key={b.id} value={b.id}>{b.banco} · {b.numeroCuenta} ({b.moneda})</option>
                                    ))}
                                  </select>
                                  <input
                                    value={l.referenciaLote}
                                    onChange={(e) => actualizarLote(l.key, { referenciaLote: e.target.value })}
                                    placeholder="N° Lote / Planilla"
                                    style={{ ...inputEstilo, padding: '5px', fontSize: '0.72rem' }}
                                  />
                                  <input
                                    type="number"
                                    step="0.01"
                                    min="0.01"
                                    value={l.montoLiquidarCuenta}
                                    onChange={(e) => actualizarLote(l.key, { montoLiquidarCuenta: e.target.value })}
                                    placeholder="Monto a depositar"
                                    style={{ ...inputEstilo, padding: '5px', fontSize: '0.72rem', textAlign: 'right' }}
                                  />
                                  <input
                                    type="number"
                                    step="0.01"
                                    min="0"
                                    value={l.comisionBancariaBs}
                                    onChange={(e) => actualizarLote(l.key, { comisionBancariaBs: e.target.value })}
                                    placeholder="Comisión Bs. (opc.)"
                                    style={{ ...inputEstilo, padding: '5px', fontSize: '0.72rem', textAlign: 'right' }}
                                  />
                                  {esTarjetaPos && (
                                    <input
                                      type="number"
                                      step="0.01"
                                      min="0"
                                      value={l.retencionIslrPosBs}
                                      onChange={(e) => actualizarLote(l.key, { retencionIslrPosBs: e.target.value })}
                                      placeholder="Ret. ISLR POS (Bs.)"
                                      style={{ ...inputEstilo, padding: '5px', fontSize: '0.72rem', textAlign: 'right' }}
                                    />
                                  )}
                                </div>
                              )}
                              {l.enviarABanco && (esTarjetaPos || num(l.comisionBancariaBs) > 0 || num(l.retencionIslrPosBs) > 0) && (
                                <div style={{ fontSize: '0.7rem', color: C.verde, marginTop: '4px', textAlign: 'right' }}>
                                  Neto acreditado al banco: <b>{fmtBs(Math.max(0, num(l.montoLiquidarCuenta) - num(l.comisionBancariaBs) - num(l.retencionIslrPosBs)))} Bs.</b>
                                </div>
                              )}

                              {grupoExpandido === l.key && items.length > 0 && (
                                <div style={{ marginTop: '6px', borderTop: '1px solid ' + C.border, paddingTop: '4px', maxHeight: '110px', overflowY: 'auto', fontSize: '0.68rem', color: C.mute }}>
                                  {items.map((it) => (
                                    <div key={it.id} style={{ display: 'flex', justifyContent: 'space-between', padding: '1px 0' }}>
                                      <span>{it.concepto}{it.referencia ? ` (Ref: ${it.referencia})` : ''}</span>
                                      <span>{esUsd ? `$${fmt2(it.montoUSD)}` : `${fmtBs(it.montoVES)} Bs`}</span>
                                    </div>
                                  ))}
                                </div>
                              )}
                            </div>
                          );
                        })}
                      </div>
                    </div>
                  )}
                </div>
              ) : (
                <button onClick={verificarCuadre} disabled={cargando} style={{ ...bEstilo(C.azul), width: '100%', marginBottom: '10px' }}>
                  {cargando ? 'VERIFICANDO…' : '📊 CONSULTAR CUADRE Y CORRELATIVOS'}
                </button>
              )}

              <label style={{ fontSize: '0.72rem', color: C.mute, display: 'block', marginBottom: '4px' }}>Observaciones</label>
              <textarea value={observaciones} onChange={(e) => setObservaciones(e.target.value)} style={{ ...inputEstilo, width: '100%', minHeight: '56px' }} placeholder="Billetes rotos, sobrantes, notas del turno..." />

              {resultadoCuadre && (
                <button onClick={cerrarCaja} disabled={cargando} style={{ ...bEstilo(C.rojo), width: '100%', marginTop: '10px' }}>
                  {cargando ? 'CERRANDO…' : '🔒 FINALIZAR Y CERRAR TURNO'}
                </button>
              )}
            </>
          )}
        </div>
      )}
    </div>
  );

  if (onClose) {
    return (
      <>
        <div style={{ position: 'fixed', inset: 0, background: 'rgba(0,0,0,0.7)', display: 'flex', alignItems: 'center', justifyContent: 'center', zIndex: 250 }}>
          {contenido}
        </div>
        {mostrarReportesCaja && (
          <ModalReportesCaja
            abierto={mostrarReportesCaja}
            onCerrar={() => setMostrarReportesCaja(false)}
            sesionInicialId={ultimaSesionCerradaId}
          />
        )}
      </>
    );
  }

  return (
    <div style={{ padding: '20px', display: 'flex', justifyContent: 'center', background: C.bg, minHeight: '100vh' }}>
      {contenido}
      {mostrarReportesCaja && (
        <ModalReportesCaja
          abierto={mostrarReportesCaja}
          onCerrar={() => setMostrarReportesCaja(false)}
          sesionInicialId={ultimaSesionCerradaId}
        />
      )}
    </div>
  );
}
