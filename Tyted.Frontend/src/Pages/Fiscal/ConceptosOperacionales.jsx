import { useState, useContext, useEffect, useCallback, useRef } from 'react';
import { ConfigContext } from '../../Context/ConfigContext';
import { fiscalApi, mensajeErrorApi } from '../../Services/Fiscal/FiscalApi';
import { contabilidadApi } from '../../Services/Contabilidad/ContabilidadApi';

const PLANTILLA_CSV_ISLR = [
  'codigo_interno,codigo_seniat_xml,concepto,tipo_sujeto,pct_base,pct_retencion,es_tarifa_2,aplica_sustraendo,factor_sustraendo_ut,activo',
  'HON-01,002,Honorarios profesionales no mercantiles,PN-R,100.00,3.00,false,true,2.500002,true',
  'HON-02,003,Honorarios profesionales no mercantiles,PN-NR,90.00,34.00,false,false,0.000000,true',
  'HON-03,004,Honorarios profesionales no mercantiles,PJ-D,100.00,5.00,false,false,0.000000,true',
  'HON-04,,Honorarios profesionales no mercantiles,PJ-ND,90.00,0.00,true,false,0.000000,true',
  'CON-01,053,Contratistas y subcontratistas (obras/servicios),PN-R,100.00,1.00,false,true,0.833334,true',
  'CON-02,054,Contratistas y subcontratistas (obras/servicios),PN-NR,100.00,34.00,false,false,0.000000,true',
  'CON-03,055,Contratistas y subcontratistas (obras/servicios),PJ-D,100.00,2.00,false,false,0.000000,true',
  'CON-04,,Contratistas y subcontratistas (obras/servicios),PJ-ND,100.00,0.00,true,false,0.000000,true',
  'ARI-01,057,Arrendamiento de bienes inmuebles,PN-R,100.00,3.00,false,true,2.500002,true',
  'ARI-02,058,Arrendamiento de bienes inmuebles,PN-NR,100.00,34.00,false,false,0.000000,true',
  'ARI-03,059,Arrendamiento de bienes inmuebles,PJ-D,100.00,5.00,false,false,0.000000,true',
  'ARI-04,,Arrendamiento de bienes inmuebles,PJ-ND,100.00,0.00,true,false,0.000000,true',
  'ARM-01,061,Arrendamiento de bienes muebles,PN-R,100.00,3.00,false,true,2.500002,true',
  'ARM-03,063,Arrendamiento de bienes muebles,PJ-D,100.00,5.00,false,false,0.000000,true',
  'COM-01,014,Comisiones mercantiles y venta inmuebles,PN-R,100.00,3.00,false,true,2.500002,true',
  'COM-03,016,Comisiones mercantiles y venta inmuebles,PJ-D,100.00,5.00,false,false,0.000000,true',
  'FLT-01,071,Fletes internos nacionales,PN-R,100.00,1.00,false,true,0.833334,true',
  'FLT-02,072,Fletes internos nacionales,PJ-D,100.00,3.00,false,false,0.000000,true',
  'PUB-01,083,Publicidad y propaganda,PN-R,100.00,3.00,false,true,2.500002,true',
  'PUB-03,084,Publicidad y propaganda (medios generales),PJ-D,100.00,5.00,false,false,0.000000,true',
  'PUB-04,,Publicidad y propaganda (radioemisoras),PJ-D,100.00,3.00,false,false,0.000000,true',
  'INT-01,024,Intereses de capitales (no bancarios),PN-R,100.00,3.00,false,true,2.500002,true',
  'INT-03,026,Intereses de capitales (no bancarios),PJ-D,100.00,5.00,false,false,0.000000,true',
  'SEG-01,073,Pagos de aseguradoras (talleres/clinicas/corredores),PN-R,100.00,3.00,false,true,2.500002,true',
  'SEG-02,074,Pagos de aseguradoras (talleres/clinicas/corredores),PJ-D,100.00,5.00,false,false,0.000000,true',
  'TEC-02,038,Servicios tecnologicos del exterior,PJ-ND,50.00,0.00,true,false,0.000000,true',
  'AST-02,,Asistencia tecnica del exterior,PJ-ND,30.00,0.00,true,false,0.000000,true',
  'REG-02,,Regalias y participaciones analogas,PJ-ND,90.00,0.00,true,false,0.000000,true'
].join('\n');

// ---------------------------------------------------------------------------
// PANEL DE CONTROL DE CONCEPTOS DE OPERACIÓN (INGRESOS / GASTOS / COMPRAS)
//
// Catálogo por empresa que puentea los formularios del módulo fiscal con el
// plan de cuentas: cada concepto tiene una CuentaContable que el motor de
// asientos usa para generar el Debe (gastos) o el Haber (ventas) del comprobante.
// Si esa cuenta apunta a una cuenta PADRE/TÍTULO (EsMovimiento = false), el
// asiento automático falla; por eso el selector de cuenta SÓLO permite cuentas
// de MOVIMIENTO (hoja) y marca el resto como no aptas.
// ---------------------------------------------------------------------------

const TIPOS_OPERACION = [
  { valor: 'VENTA', etiqueta: '💰 Ingresos (VENTA)', color: '#34d399' },
  { valor: 'GASTO', etiqueta: '💸 Gastos (GASTO)', color: '#fbbf24' },
  { valor: 'COMPRA', etiqueta: '🛒 Compras (COMPRA)', color: '#60a5fa' },
  { valor: 'ISLR', etiqueta: '📑 Retenciones ISLR', color: '#3b82f6' },
  { valor: 'SISTEMA', etiqueta: '⚙️ Cuentas Base (SISTEMA)', color: '#a855f7' }
];

// Claves CANÓNICAS de las cuentas base que el motor de asientos resuelve en los
// 4 flujos (venta, resumen Z, compra, gasto). El nombre del concepto SISTEMA
// DEBE ser exactamente una de estas claves: por eso en el formulario se elige
// de un <select> y no se teclea (una errata haría que el backend no lo encuentre
// con el FirstOrDefault y siguiera usando el mapping global de appsettings).
const CLAVES_SISTEMA = [
  { clave: 'CAJA_PRINCIPAL', etiqueta: 'CAJA_PRINCIPAL — Caja (Debe en ventas de contado / Haber en compras de contado)' },
  { clave: 'CXC_CLIENTES', etiqueta: 'CXC_CLIENTES — Cuentas por Cobrar (Debe en ventas a crédito)' },
  { clave: 'IVA_DEBITO', etiqueta: 'IVA_DEBITO — IVA Débito Fiscal (Haber en ventas y resúmenes Z)' },
  { clave: 'IVA_CREDITO', etiqueta: 'IVA_CREDITO — IVA Crédito Fiscal (Debe en compras)' },
  { clave: 'INGRESOS_VENTAS', etiqueta: 'INGRESOS_VENTAS — Ingresos por Ventas (Haber de fallback sin concepto)' },
  { clave: 'COMPRAS', etiqueta: 'COMPRAS — Compras (Debe en compras de mercancía)' },
  { clave: 'GASTOS', etiqueta: 'GASTOS — Gastos (Debe en gastos y compras de servicio)' },
  { clave: 'PROVEEDORES', etiqueta: 'PROVEEDORES — Proveedores (Haber en compras a crédito)' },
  { clave: 'IVA_RETENIDO_CLIENTES', etiqueta: 'IVA_RETENIDO_CLIENTES — IVA Retenido por Clientes / Anticipo IVA Retenido (Activo 1.1.x)' },
  { clave: 'IGTF_POR_PAGAR', etiqueta: 'IGTF_POR_PAGAR — IGTF Percibido por Enterar 3% (Pasivo 2.1.x)' },
  { clave: 'DEVOLUCION_CONTADO_CAJA', etiqueta: 'DEVOLUCION_CONTADO_CAJA — Devolución a Caja por Anulación de Venta de Contado (Re-facturación)' }
];

const inputChico = {
  background: '#0f172a', color: '#fff', border: '1px solid #475569',
  borderRadius: '6px', padding: '8px 10px', fontSize: '0.85rem'
};

// Normaliza una cuenta del backend a los campos usados por el panel.
const normalizarCuenta = (c) => ({
  id: Number(c.id ?? c.Id ?? 0),
  codigo: String(c.codigoCuenta ?? c.CodigoCuenta ?? c.codigo ?? '').trim(),
  nombre: String(c.nombreCuenta ?? c.NombreCuenta ?? c.nombre ?? '').trim(),
  esMovimiento: Boolean(c.esMovimiento ?? c.EsMovimiento ?? true),
  activa: Boolean(c.activa ?? c.Activa ?? true),
  nivel: Number(c.nivel ?? c.Nivel ?? 0)
});

export default function ConceptosOperacionales() {
  const { empresaActiva } = useContext(ConfigContext);
  const empresaId = Number(empresaActiva?.id ?? 0);

  const [tipoActivo, setTipoActivo] = useState('VENTA');
  const [conceptos, setConceptos] = useState([]);
  const [cuentas, setCuentas] = useState([]);
  const [cargando, setCargando] = useState(false);
  const [guardando, setGuardando] = useState(false);
  const [sincronizando, setSincronizando] = useState(false);
  const [mostrarForm, setMostrarForm] = useState(false);
  const [busquedaCuenta, setBusquedaCuenta] = useState('');

  // Formulario crear/editar (editandoId null = alta). Los campos fiscales ISLR
  // sólo se usan cuando tipoOperacion === 'ISLR'; los de sujeción ISLR
  // (aplicaRetencionIslr/conceptoIslrSugeridoId) cuando tipoOperacion === 'GASTO'.
  const [editandoId, setEditandoId] = useState(null);
  const [form, setForm] = useState({
    nombreConcepto: '', tipoOperacion: 'VENTA', cuentaContable: '',
    cuentaContableId: null, usarNombreCuentaContable: true,
    codigoInterno: '', codigoSeniat: '', tipoPersona: 'PNR',
    porcentajeBaseImponible: '100', porcentajeRetencion: '', esTarifa2: false,
    aplicaSustraendo: false, factorSustraendoUt: '0', permiteControlNA: false, activo: true,
    aplicaRetencionIslr: false, conceptoIslrSugeridoId: ''
  });
  // Catálogo ISLR de la empresa para el selector de "concepto ISLR sugerido"
  // de los conceptos GASTO (modo híbrido; carga bajo demanda).
  const [conceptosIslrSugeribles, setConceptosIslrSugeribles] = useState([]);

  // UNIDAD TRIBUTARIA VIGENTE e Histórico (Decreto 1.808).
  const [utVigente, setUtVigente] = useState({
    valor: '',
    gaceta: '',
    fechaVigenciaDesde: new Date().toISOString().slice(0, 10)
  });
  const [utHistorial, setUtHistorial] = useState([]);
  const [mostrarHistorialUt, setMostrarHistorialUt] = useState(false);
  const [guardandoUt, setGuardandoUt] = useState(false);
  const [importandoCsv, setImportandoCsv] = useState(false);
  const [resultadoCsv, setResultadoCsv] = useState(null);
  const inputCsvRef = useRef(null);

  const cargarUtYHistorial = useCallback(() => {
    fiscalApi.getUtVigente()
      .then((r) => setUtVigente((prev) => ({ ...prev, valor: String(r?.valor ?? ''), gaceta: r?.gaceta || '' })))
      .catch((error) => console.warn('Error cargando la UT vigente:', error));
    fiscalApi.getUtHistorial()
      .then((h) => setUtHistorial(Array.isArray(h) ? h : (h?.$values || [])))
      .catch(() => setUtHistorial([]));
  }, []);

  useEffect(() => {
    cargarUtYHistorial();
  }, [cargarUtYHistorial]);

  const cargarConceptos = useCallback(async (tipo) => {
    if (!empresaId || !tipo) { setConceptos([]); return; }
    setCargando(true);
    try {
      const data = await fiscalApi.getConceptos({ empresaId, tipo });
      setConceptos(Array.isArray(data) ? data : (data?.$values || []));
    } catch (error) {
      console.error('Error cargando conceptos de operación:', error);
      alert(`❌ No se pudieron cargar los conceptos:\n${mensajeErrorApi(error)}`);
    } finally {
      setCargando(false);
    }
  }, [empresaId]);

  // Plan de cuentas de la empresa (una sola vez) para el selector de cuenta.
  useEffect(() => {
    if (!empresaId) { setCuentas([]); return; }
    contabilidadApi.getCuentas(empresaId)
      .then((data) => setCuentas((Array.isArray(data) ? data : (data?.$values || [])).map(normalizarCuenta)))
      .catch((error) => {
        console.warn('Error cargando el plan de cuentas:', error);
        setCuentas([]);
      });
  }, [empresaId]);

  // Recarga al cambiar de tipo de operación
  useEffect(() => { cargarConceptos(tipoActivo); }, [cargarConceptos, tipoActivo]);

  // Catálogo ISLR (para el "concepto ISLR sugerido" de los conceptos GASTO):
  // se carga una sola vez, bajo demanda, al abrir el formulario en modo GASTO.
  const cargarIslrSugeribles = useCallback(async () => {
    if (!empresaId) return;
    try {
      const data = await fiscalApi.getConceptos({ empresaId, tipo: 'ISLR' });
      setConceptosIslrSugeribles(Array.isArray(data) ? data : (data?.$values || []));
    } catch (error) {
      console.warn('Error cargando catálogo ISLR para sugerencias:', error);
      setConceptosIslrSugeribles([]);
    }
  }, [empresaId]);

  // Cuentas aptas para asientos: activas y de MOVIMIENTO (no padres/títulos).
  const cuentasAptas = cuentas.filter((c) => c.activa && c.esMovimiento);
  const cuentasInactivas = cuentas.filter((c) => !c.activa);

  // Cuenta actualmente asignada en el formulario. El match es EXACTO por
  // código, igual que lo hace el backend (FirstOrDefault por CodigoCuenta).
  const codigoAsignado = form.cuentaContable.trim();
  const cuentaAsignada = cuentas.find((c) => c.codigo === codigoAsignado);
  const cuentaEsPadre = Boolean(cuentaAsignada && !cuentaAsignada.esMovimiento);

  // Código guardado que NO existe en el plan de la empresa (p. ej. la semilla
  // apunta a 1.1.3.01 / 1.1.5.01 / 2.1.1.01 y ese plan nunca los tuvo). El
  // motor de asientos no lo encontraría, así que se bloquea el guardado hasta
  // reasignar una cuenta real. La guarda de cuentas.length evita un falso
  // positivo mientras el plan de cuentas todavía carga.
  const cuentaInexistente = Boolean(codigoAsignado) && cuentas.length > 0 && !cuentaAsignada;
  const cuentaBloqueada = cuentaEsPadre || cuentaInexistente;

  const cuentasFiltradas = (() => {
    const termino = busquedaCuenta.trim().toLowerCase();
    let base = cuentasAptas;
    if (termino) {
      base = base.filter((c) =>
        c.codigo.toLowerCase().includes(termino) || c.nombre.toLowerCase().includes(termino));
    }
    // Se incluye la cuenta actualmente asignada aunque sea padre o inactiva,
    // para que el usuario visualice por qué el asiento automático falla.
    if (cuentaAsignada && !base.some((c) => c.id === cuentaAsignada.id)) {
      return [cuentaAsignada, ...base];
    }
    return base;
  })();

  const nombreCuentaDe = (codigo) => {
    const cta = cuentas.find((c) => c.codigo === String(codigo || '').trim());
    return cta ? cta.nombre : null;
  };

  const abrirAlta = () => {
    setEditandoId(null);
    setMostrarForm(true);
    setForm({
      nombreConcepto: '', tipoOperacion: tipoActivo, cuentaContable: '',
      cuentaContableId: null, usarNombreCuentaContable: tipoActivo !== 'SISTEMA' && tipoActivo !== 'ISLR',
      codigoInterno: '', codigoSeniat: '', tipoPersona: 'PNR',
      porcentajeBaseImponible: '100', porcentajeRetencion: '', esTarifa2: false,
      aplicaSustraendo: false, factorSustraendoUt: '0', permiteControlNA: false, activo: true,
      aplicaRetencionIslr: false, conceptoIslrSugeridoId: ''
    });
    setBusquedaCuenta('');
    if (tipoActivo === 'GASTO') cargarIslrSugeribles();
  };

  const abrirEdicion = (concepto) => {
    setEditandoId(concepto.id);
    setMostrarForm(true);
    const cuenta = String(concepto.cuentaContable || '').trim();
    const tipoOp = concepto.tipoOperacion || tipoActivo;
    const usarNombrePlan = tipoOp !== 'ISLR' && Boolean(concepto.usarNombreCuentaContable ?? true);
    const nombreEdit = tipoOp === 'SISTEMA'
      ? (concepto.claveSistema || concepto.nombrePersonalizado || concepto.nombreConcepto || '')
      : (concepto.nombrePersonalizado || concepto.nombreMostrar || concepto.nombreConcepto || '');
    setForm({
      nombreConcepto: nombreEdit,
      tipoOperacion: tipoOp,
      cuentaContable: cuenta,
      cuentaContableId: concepto.cuentaContableId ?? null,
      usarNombreCuentaContable: usarNombrePlan,
      codigoInterno: concepto.codigoInterno || '',
      codigoSeniat: concepto.codigoSeniat || '',
      tipoPersona: concepto.tipoPersona || 'PNR',
      porcentajeBaseImponible: String(concepto.porcentajeBaseImponible ?? 100),
      porcentajeRetencion: concepto.porcentajeRetencion ?? '',
      esTarifa2: Boolean(concepto.esTarifa2),
      aplicaSustraendo: Boolean(concepto.aplicaSustraendo),
      factorSustraendoUt: String(concepto.factorSustraendoUt ?? 0),
      permiteControlNA: Boolean(concepto.permiteControlNA),
      activo: concepto.activo !== false,
      aplicaRetencionIslr: Boolean(concepto.aplicaRetencionIslr),
      conceptoIslrSugeridoId: concepto.conceptoIslrSugeridoId ?? ''
    });
    if (tipoOp === 'GASTO') cargarIslrSugeribles();
    setBusquedaCuenta('');
  };

  const cancelar = () => {
    setEditandoId(null);
    setMostrarForm(false);
    setForm({
      nombreConcepto: '', tipoOperacion: tipoActivo, cuentaContable: '',
      cuentaContableId: null, usarNombreCuentaContable: tipoActivo !== 'SISTEMA' && tipoActivo !== 'ISLR',
      codigoInterno: '', codigoSeniat: '', tipoPersona: 'PNR',
      porcentajeBaseImponible: '100', porcentajeRetencion: '', esTarifa2: false,
      aplicaSustraendo: false, factorSustraendoUt: '0', permiteControlNA: false, activo: true,
      aplicaRetencionIslr: false, conceptoIslrSugeridoId: ''
    });
    setBusquedaCuenta('');
  };

  const sincronizarPlan = async () => {
    if (!empresaId) return;
    setSincronizando(true);
    try {
      const r = await fiscalApi.sincronizarConceptosPlanCuentas(empresaId);
      const alertasTxt = (r.detallesAlerta || []).length > 0
        ? `\n\n⚠️ Cuentas con alerta (${r.cuentasConAlerta}):\n` + r.detallesAlerta.slice(0, 8).map((a) => `• ${a.codigo} (${a.nombre}): ${a.motivo}`).join('\n')
        : '';
      alert(`✅ Sincronización completada.\n• Actualizados: ${r.actualizados}\n• Creados: ${r.creados}\n• Alertas: ${r.cuentasConAlerta}${alertasTxt}`);
      const ctas = await contabilidadApi.getCuentas(empresaId);
      setCuentas((Array.isArray(ctas) ? ctas : (ctas?.$values || [])).map(normalizarCuenta));
      await cargarConceptos(tipoActivo);
    } catch (error) {
      console.error('Error sincronizando conceptos con Plan de Cuentas:', error);
      alert(`❌ No se pudo sincronizar:\n${mensajeErrorApi(error)}`);
    } finally {
      setSincronizando(false);
    }
  };

  // Semilla del catálogo ISLR (Decreto 1.808) para la empresa activa.
  const [sembrando, setSembrando] = useState(false);
  const sembrarCatalogoIslr = async () => {
    if (!empresaId) return;
    const ok = window.confirm(
      'Precargar el catálogo de retenciones de ISLR (Decreto 1.808) para esta empresa.\n\n' +
      'Se añadirán los conceptos que falten (códigos SENIAT, tarifas PNR/PNNR/PJD y sustraendo). ' +
      'Los existentes no se duplican. ¿Continuar?'
    );
    if (!ok) return;
    setSembrando(true);
    try {
      const r = await fiscalApi.seedCatalogoIslr(empresaId);
      alert(`✅ ${r.mensaje}\nCuenta por defecto: ${r.cuentaDefault} (puede reasignarla).\nU.T. = Bs. ${r.unidadTributaria}`);
      setTipoActivo('ISLR');
      await cargarConceptos('ISLR');
    } catch (error) {
      console.error('Error sembrando catálogo ISLR:', error);
      alert(`❌ No se pudo precargar el catálogo:\n${mensajeErrorApi(error)}`);
    } finally {
      setSembrando(false);
    }
  };

  const descargarPlantillaCsv = () => {
    const blob = new Blob(['\uFEFF' + PLANTILLA_CSV_ISLR], { type: 'text/csv;charset=utf-8;' });
    const url = URL.createObjectURL(blob);
    const a = document.createElement('a');
    a.href = url;
    a.download = 'plantilla_catalogo_islr_decreto_1808.csv';
    document.body.appendChild(a);
    a.click();
    a.remove();
    URL.revokeObjectURL(url);
  };

  const handleArchivoCsv = async (e) => {
    const file = e.target.files?.[0];
    e.target.value = '';
    if (!file || !empresaId) return;
    setImportandoCsv(true);
    setResultadoCsv(null);
    try {
      const texto = await file.text();
      const res = await fiscalApi.importarCsvIslr(empresaId, texto);
      setResultadoCsv(res);
      await cargarConceptos('ISLR');
    } catch (error) {
      console.error('Error importando CSV ISLR:', error);
      alert(`❌ No se pudo importar el CSV:\n${mensajeErrorApi(error)}`);
    } finally {
      setImportandoCsv(false);
    }
  };

  // Cambio de la UT vigente / histórico (decreto por Gaceta Oficial)
  const guardarUt = async () => {
    const valor = Number(utVigente.valor);
    if (!(valor > 0)) {
      alert('⚠️ Indique el valor de la Unidad Tributaria vigente (mayor a cero).');
      return;
    }
    const ok = window.confirm(
      `Registrar / actualizar la Unidad Tributaria a Bs. ${valor}?\n` +
      `Vigencia desde: ${utVigente.fechaVigenciaDesde || 'Hoy'}\n` +
      (utVigente.gaceta ? `Gaceta/Resolución: ${utVigente.gaceta}\n\n` : '\n') +
      'El sustraendo (Bs.) de TODOS los conceptos ISLR se recalculará con la UT vigente más reciente.\n' +
      'Las retenciones de ISLR ya emitidas NO se modifican (su monto está congelado).\n\n¿Continuar?'
    );
    if (!ok) return;
    setGuardandoUt(true);
    try {
      const r = await fiscalApi.setUtVigente(valor, utVigente.gaceta || null, utVigente.fechaVigenciaDesde || null);
      alert(`✅ ${r.message}`);
      cargarUtYHistorial();
      await cargarConceptos(tipoActivo);
    } catch (error) {
      console.error('Error actualizando la UT vigente:', error);
      alert(`❌ No se pudo actualizar la Unidad Tributaria:\n${mensajeErrorApi(error)}`);
    } finally {
      setGuardandoUt(false);
    }
  };

  const guardar = async () => {
    const cuenta = form.cuentaContable.trim();
    const usarNombrePlan = form.tipoOperacion !== 'SISTEMA' && Boolean(form.usarNombreCuentaContable);
    const nombre = usarNombrePlan
      ? (cuentaAsignada?.nombre || form.nombreConcepto || '').trim()
      : form.nombreConcepto.trim();
    if (!nombre) { alert('⚠️ Indique el nombre del concepto.'); return; }
    if (!cuenta) { alert('⚠️ Asigne la cuenta contable del concepto.'); return; }
    if (cuentaEsPadre) {
      alert(
        '⚠️ La cuenta seleccionada es una cuenta PADRE/TÍTULO y no admite movimientos.\n\n' +
        'Elija una cuenta HIJA de movimiento para que el asiento automático pueda generar la partida doble.'
      );
      return;
    }
    if (cuentaInexistente) {
      alert(
        `⚠️ El código «${cuenta}» no existe en el plan de cuentas de la empresa.\n\n` +
        'Seleccione una cuenta REAL del plan para que el motor de asientos pueda resolverla ' +
        '(con un código inexistente el comprobante automático fallará).'
      );
      return;
    }

    // Validación específica para conceptos ISLR (Decreto 1.808).
    if (form.tipoOperacion === 'ISLR') {
      const codSen = String(form.codigoSeniat || '').trim();
      if (codSen && !/^[0-9]{3}$/.test(codSen)) {
        alert('⚠️ El Código SENIAT XML debe tener exactamente 3 dígitos numéricos (ej. 002) o dejarse vacío si aún está pendiente.');
        return;
      }
      if (!form.esTarifa2 && !(Number(form.porcentajeRetencion) > 0)) {
        alert('⚠️ Indique el porcentaje de retención del Decreto 1.808 (o marque Tarifa N° 2 para PJND).');
        return;
      }
    }

    const confirmado = window.confirm(
      `${editandoId ? 'Actualizar' : 'Crear'} el concepto «${nombre}» (${form.tipoOperacion}) con la cuenta ${cuenta}?\n\n` +
      'Esta cuenta será la que use el motor de asientos automáticos al contabilizar.'
    );
    if (!confirmado) return;

    // Payload con los atributos fiscales ISLR (matriz 3D).
    const payloadBase = {
      nombreConcepto: nombre,
      tipoOperacion: form.tipoOperacion,
      cuentaContable: cuenta,
      cuentaContableId: cuentaAsignada?.id || form.cuentaContableId || null,
      usarNombreCuentaContable: form.tipoOperacion === 'SISTEMA' ? true : Boolean(form.usarNombreCuentaContable),
      codigoInterno: form.tipoOperacion === 'ISLR' ? (form.codigoInterno?.trim().toUpperCase() || null) : null,
      codigoSeniat: form.tipoOperacion === 'ISLR' ? (form.codigoSeniat?.trim() || null) : null,
      tipoPersona: form.tipoOperacion === 'ISLR' ? form.tipoPersona : null,
      porcentajeBaseImponible: form.tipoOperacion === 'ISLR' ? (Number(form.porcentajeBaseImponible) || 100) : 100,
      esTarifa2: form.tipoOperacion === 'ISLR' ? Boolean(form.esTarifa2) : false,
      porcentajeRetencion: form.tipoOperacion === 'ISLR'
        ? (form.esTarifa2 ? 0 : Number(form.porcentajeRetencion || 0))
        : null,
      aplicaSustraendo: form.tipoOperacion === 'ISLR' ? (!form.esTarifa2 && form.tipoPersona === 'PNR' && Boolean(form.aplicaSustraendo)) : false,
      factorSustraendoUt: form.tipoOperacion === 'ISLR' ? (Number(form.factorSustraendoUt) || 0) : 0,
      permiteControlNA: form.tipoOperacion === 'ISLR' ? Boolean(form.permiteControlNA) : false,
      activo: form.tipoOperacion === 'ISLR' ? Boolean(form.activo) : true,
      aplicaRetencionIslr: form.tipoOperacion === 'GASTO' ? Boolean(form.aplicaRetencionIslr) : false,
      conceptoIslrSugeridoId: form.tipoOperacion === 'GASTO' && form.aplicaRetencionIslr && form.conceptoIslrSugeridoId
        ? Number(form.conceptoIslrSugeridoId)
        : null
    };

    setGuardando(true);
    try {
      if (editandoId) {
        // empresaId viaja por trazabilidad; el backend valida el acceso contra la
        // EMPRESA DE LA BASE (fila del concepto), no contra el payload del cliente.
        await fiscalApi.actualizarConcepto(editandoId, { ...payloadBase, empresaId });
      } else {
        await fiscalApi.crearConcepto({ empresaId, ...payloadBase });
      }
      alert('✅ Concepto guardado.');
      cancelar();
      await cargarConceptos(tipoActivo);
    } catch (error) {
      console.error('Error guardando el concepto:', error);
      alert(`❌ No se pudo guardar el concepto:\n${mensajeErrorApi(error)}`);
    } finally {
      setGuardando(false);
    }
  };

  const eliminar = async (concepto) => {
    const confirmado = window.confirm(
      `¿Eliminar el concepto «${concepto.nombreConcepto}»?\n\n` +
      'El backend bloquea la eliminación si el concepto ya está en uso por ventas o gastos.'
    );
    if (!confirmado) return;
    try {
      await fiscalApi.eliminarConcepto(concepto.id);
      alert('✅ Concepto eliminado.');
      await cargarConceptos(tipoActivo);
    } catch (error) {
      console.error('Error eliminando el concepto:', error);
      alert(`❌ No se pudo eliminar el concepto:\n${mensajeErrorApi(error)}`);
    }
  };


  const hayContexto = Boolean(empresaId);

  return (
    <div style={{ padding: '24px', color: '#e2e8f0', minHeight: '80vh' }}>
      {/* Cabecera */}
      <div style={{
        display: 'flex', justifyContent: 'space-between', alignItems: 'center', flexWrap: 'wrap', gap: '12px',
        background: '#1e293b', padding: '16px 20px', borderRadius: '12px', border: '1px solid #334155', marginBottom: '20px'
      }}>
        <div>
          <h2 style={{ margin: '0 0 4px 0', color: '#f87171', fontSize: '1.2rem' }}>🧮 Conceptos de Ingresos y Gastos</h2>
          <span style={{ color: '#94a3b8', fontSize: '0.85rem' }}>
            🏢 <b style={{ color: '#60a5fa' }}>{empresaActiva?.razonSocial || empresaActiva?.nombre || '—'}</b>
            {' · '}Asignación de cuentas contables para los asientos automáticos del módulo fiscal
          </span>
        </div>
        <div style={{ display: 'flex', gap: '8px', alignItems: 'center', flexWrap: 'wrap' }}>
          <button
            onClick={sincronizarPlan}
            disabled={!hayContexto || sincronizando}
            style={{
              background: '#0284c7', color: '#fff', border: 'none', borderRadius: '8px',
              padding: '10px 14px', cursor: hayContexto && !sincronizando ? 'pointer' : 'not-allowed',
              fontWeight: 'bold', opacity: hayContexto && !sincronizando ? 1 : 0.5
            }}
            title="Sincroniza los conceptos con las cuentas reales del Plan de Cuentas (crea faltantes y actualiza nombres vinculados)"
          >
            {sincronizando ? '⏳ Sincronizando…' : '🔄 Sincronizar con Plan de Cuentas'}
          </button>
          {tipoActivo === 'ISLR' && (
            <>
              <input
                ref={inputCsvRef}
                type="file"
                accept=".csv,text/csv"
                onChange={handleArchivoCsv}
                style={{ display: 'none' }}
              />
              <button
                onClick={descargarPlantillaCsv}
                disabled={!hayContexto}
                style={{
                  background: '#0f766e', color: '#fff', border: 'none', borderRadius: '8px',
                  padding: '10px 12px', cursor: hayContexto ? 'pointer' : 'not-allowed',
                  fontWeight: 'bold', opacity: hayContexto ? 1 : 0.5
                }}
                title="Descarga la plantilla CSV normalizada del Decreto 1.808"
              >
                📤 Plantilla CSV
              </button>
              <button
                onClick={() => inputCsvRef.current?.click()}
                disabled={!hayContexto || importandoCsv}
                style={{
                  background: '#7c3aed', color: '#fff', border: 'none', borderRadius: '8px',
                  padding: '10px 12px', cursor: hayContexto && !importandoCsv ? 'pointer' : 'not-allowed',
                  fontWeight: 'bold', opacity: hayContexto && !importandoCsv ? 1 : 0.5
                }}
                title="Importa o actualiza conceptos ISLR desde un archivo CSV"
              >
                {importandoCsv ? '⏳ Importando…' : '📥 Importar CSV'}
              </button>
              <button
                onClick={sembrarCatalogoIslr}
                disabled={!hayContexto || sembrando}
                style={{
                  background: '#1d4ed8', color: '#fff', border: 'none', borderRadius: '8px',
                  padding: '10px 14px', cursor: hayContexto && !sembrando ? 'pointer' : 'not-allowed',
                  fontWeight: 'bold', opacity: hayContexto && !sembrando ? 1 : 0.5
                }}
                title="Precarga el catálogo completo del Decreto 1.808 (códigos SENIAT, tarifas y sustraendo)"
              >
                {sembrando ? '⏳ Precargando…' : '📚 Precargar catálogo ISLR'}
              </button>
            </>
          )}
          <button
            onClick={abrirAlta}
            disabled={!hayContexto}
            style={{
              background: '#059669', color: '#fff', border: 'none', borderRadius: '8px',
              padding: '10px 16px', cursor: hayContexto ? 'pointer' : 'not-allowed',
              fontWeight: 'bold', opacity: hayContexto ? 1 : 0.5
            }}
            title="Crear un concepto nuevo para el tipo seleccionado"
          >
            ➕ Nuevo concepto
          </button>
        </div>
      </div>

      {/* Nota metodológica */}
      <div style={{ background: '#0f172a', border: '1px solid #334155', color: '#94a3b8', padding: '12px 16px', borderRadius: '10px', fontSize: '0.82rem', marginBottom: '18px', lineHeight: '1.5' }}>
        📎 Cada concepto enlaza un nombre de operación con una <b>cuenta contable de MOVIMIENTO</b> de la empresa.
        Al registrar ventas o gastos en el módulo fiscal, el motor usa esa cuenta para generar el asiento
        (Haber en ingresos / Debe en gastos). Si la cuenta asignada es una <b>cuenta padre o título</b>, el
        comprobante automático falla: aquí puede corregirlo reasignando una cuenta hija.
        <b> Crear, editar y eliminar conceptos requiere rol Administrador.</b>
      </div>

      {!hayContexto ? (
        <div style={{ background: '#1e293b', border: '1px solid #f59e0b', color: '#fcd34d', padding: '16px', borderRadius: '10px' }}>
          ⚠️ Seleccione una empresa en el menú lateral para gestionar sus conceptos.
        </div>
      ) : (
        <>
          {/* Selector de tipo de operación */}
          <div style={{ display: 'flex', gap: '8px', marginBottom: '18px', flexWrap: 'wrap' }}>
            {TIPOS_OPERACION.map((t) => (
              <button
                key={t.valor}
                onClick={() => { setTipoActivo(t.valor); cancelar(); }}
                style={{
                  background: tipoActivo === t.valor ? t.color : '#1e293b',
                  color: tipoActivo === t.valor ? '#0f172a' : '#94a3b8',
                  border: '1px solid #334155', borderRadius: '8px',
                  padding: '9px 18px', cursor: 'pointer', fontWeight: 'bold', fontSize: '0.85rem'
                }}
              >
                {t.etiqueta}
              </button>
            ))}
          </div>

          {/* UNIDAD TRIBUTARIA VIGENTE e HISTÓRICO (Gaceta Oficial) */}
          {tipoActivo === 'ISLR' && (
            <div style={{ background: '#0c2947', border: '1px solid #2563eb', borderRadius: '10px', padding: '14px 16px', marginBottom: '18px' }}>
              <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', flexWrap: 'wrap', gap: '8px', marginBottom: '8px' }}>
                <div style={{ fontSize: '0.85rem', color: '#93c5fd', fontWeight: 'bold' }}>
                  🧾 Unidad Tributaria Vigente e Histórico (Gaceta Oficial)
                </div>
                <button
                  type="button"
                  onClick={() => setMostrarHistorialUt((v) => !v)}
                  style={{ background: '#1e3a8a', color: '#dbeafe', border: '1px solid #3b82f6', borderRadius: '6px', padding: '4px 10px', fontSize: '0.75rem', cursor: 'pointer', fontWeight: 'bold' }}
                >
                  {mostrarHistorialUt ? '🔼 Ocultar histórico' : `📜 Histórico UT (${utHistorial.length})`}
                </button>
              </div>
              <div style={{ display: 'flex', gap: '10px', flexWrap: 'wrap', alignItems: 'flex-end' }}>
                <div>
                  <label style={{ fontSize: '0.75rem', color: '#94a3b8' }}>Valor (Bs.)</label>
                  <input
                    type="number"
                    min="0.01"
                    step="0.01"
                    value={utVigente.valor}
                    onChange={(e) => setUtVigente({ ...utVigente, valor: e.target.value })}
                    style={{ display: 'block', background: '#0f172a', color: '#fff', border: '1px solid #475569', borderRadius: '6px', padding: '7px 9px', width: '120px', marginTop: '4px' }}
                  />
                </div>
                <div>
                  <label style={{ fontSize: '0.75rem', color: '#94a3b8' }}>Vigencia desde</label>
                  <input
                    type="date"
                    value={utVigente.fechaVigenciaDesde || ''}
                    onChange={(e) => setUtVigente({ ...utVigente, fechaVigenciaDesde: e.target.value })}
                    style={{ display: 'block', background: '#0f172a', color: '#fff', border: '1px solid #475569', borderRadius: '6px', padding: '7px 9px', marginTop: '4px' }}
                  />
                </div>
                <div style={{ flex: 1, minWidth: '220px' }}>
                  <label style={{ fontSize: '0.75rem', color: '#94a3b8' }}>Referencia Gaceta Oficial / Resolución</label>
                  <input
                    type="text"
                    value={utVigente.gaceta}
                    onChange={(e) => setUtVigente({ ...utVigente, gaceta: e.target.value })}
                    placeholder="Ej: G.O. N° 6.906 de 30/12/2025"
                    style={{ display: 'block', background: '#0f172a', color: '#fff', border: '1px solid #475569', borderRadius: '6px', padding: '7px 9px', width: '100%', marginTop: '4px' }}
                  />
                </div>
                <button
                  onClick={guardarUt}
                  disabled={guardandoUt}
                  style={{
                    background: '#1d4ed8', color: '#fff', border: 'none', borderRadius: '8px',
                    padding: '8px 14px', cursor: guardandoUt ? 'wait' : 'pointer', fontWeight: 'bold',
                    opacity: guardandoUt ? 0.6 : 1
                  }}
                  title="Registra la UT por fecha de vigencia y recalcula el sustraendo de los conceptos ISLR"
                >
                  {guardandoUt ? '⏳ Aplicando…' : '💾 Aplicar UT vigente'}
                </button>
              </div>
              {mostrarHistorialUt && (
                <div style={{ marginTop: '12px', background: '#0f172a', border: '1px solid #334155', borderRadius: '8px', padding: '10px', overflowX: 'auto' }}>
                  {utHistorial.length === 0 ? (
                    <span style={{ fontSize: '0.78rem', color: '#94a3b8' }}>Sin registros históricos aún (usando valor base de configuración).</span>
                  ) : (
                    <table style={{ width: '100%', borderCollapse: 'collapse', fontSize: '0.78rem' }}>
                      <thead>
                        <tr style={{ color: '#93c5fd', borderBottom: '1px solid #334155' }}>
                          <th style={{ textAlign: 'left', padding: '6px' }}>Vigencia Desde</th>
                          <th style={{ textAlign: 'right', padding: '6px' }}>Valor UT (Bs.)</th>
                          <th style={{ textAlign: 'left', padding: '6px' }}>Gaceta Oficial</th>
                          <th style={{ textAlign: 'center', padding: '6px' }}>Estado</th>
                        </tr>
                      </thead>
                      <tbody>
                        {utHistorial.map((h) => (
                          <tr key={h.id} style={{ borderTop: '1px solid #1e293b' }}>
                            <td style={{ padding: '6px' }}>{String(h.fechaVigenciaDesde || '').slice(0, 10)}</td>
                            <td style={{ padding: '6px', textAlign: 'right', fontWeight: 'bold', color: '#34d399' }}>Bs. {Number(h.valor || 0).toFixed(4)}</td>
                            <td style={{ padding: '6px' }}>{h.gacetaOficial || '—'}</td>
                            <td style={{ padding: '6px', textAlign: 'center' }}>{h.activo ? '✅ Activa' : '⏸️ Inactiva'}</td>
                          </tr>
                        ))}
                      </tbody>
                    </table>
                  )}
                </div>
              )}
              {resultadoCsv && (
                <div style={{ marginTop: '10px', background: '#0f172a', border: '1px solid #7c3aed', borderRadius: '8px', padding: '10px 12px', fontSize: '0.78rem', color: '#e2e8f0' }}>
                  <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center' }}>
                    <b>📥 Resultado importación CSV: {resultadoCsv.creados} creados · {resultadoCsv.actualizados} actualizados</b>
                    <button type="button" onClick={() => setResultadoCsv(null)} style={{ background: 'transparent', border: 'none', color: '#94a3b8', cursor: 'pointer' }}>✖</button>
                  </div>
                  {(resultadoCsv.sinCodigoSeniat || []).length > 0 && (
                    <div style={{ color: '#fbbf24', marginTop: '4px' }}>
                      ⚠️ Pendientes de asignar Cód. SENIAT XML (3 dígitos): <b>{resultadoCsv.sinCodigoSeniat.join(', ')}</b>
                    </div>
                  )}
                  {(resultadoCsv.advertencias || []).length > 0 && (
                    <div style={{ color: '#fca5a5', marginTop: '4px' }}>
                      Advertencias: {resultadoCsv.advertencias.join(' | ')}
                    </div>
                  )}
                </div>
              )}
              <span style={{ display: 'block', fontSize: '0.72rem', color: '#64748b', marginTop: '8px', lineHeight: '1.5' }}>
                Sustraendo PN-R = UT × 83,3334 × % (factores directos: 0,833334 al 1% y 2,500002 al 3%).
                Las operaciones consultan la UT vigente a la fecha del hecho generador; retenciones emitidas quedan congeladas.
              </span>
            </div>
          )}

          {/* Explicación para cuentas de SISTEMA (cuentas base del asiento) */}
          {tipoActivo === 'SISTEMA' && (
            <div style={{ background: '#2e1065', border: '1px solid #a855f7', color: '#d8b4fe', padding: '12px 16px', borderRadius: '10px', fontSize: '0.82rem', marginBottom: '18px', lineHeight: '1.6' }}>
              ⚙️ <b>Cuentas de Integración Automática:</b> registre aquí los conceptos obligatorios que el motor contable
              utiliza para las contrapartidas fijas de los asientos de ventas, resúmenes Z, compras y gastos.
              <br />
              Claves disponibles: <b>CAJA_PRINCIPAL</b>, <b>CXC_CLIENTES</b>, <b>IVA_DEBITO</b>, <b>IVA_CREDITO</b>,{' '}
              <b>INGRESOS_VENTAS</b>, <b>COMPRAS</b>, <b>GASTOS</b>, <b>PROVEEDORES</b>, <b>IVA_RETENIDO_CLIENTES</b>.
              <br />
              Si una clave no está configurada, el motor usa el mapping global por defecto (appsettings); si se
              configura aquí, manda la cuenta que usted elija para esta empresa.
            </div>
          )}

          {/* Estado de las claves SISTEMA: qué falta por configurar */}
          {tipoActivo === 'SISTEMA' && (
            <div style={{ background: '#0f172a', border: '1px solid #334155', borderRadius: '10px', padding: '12px 16px', marginBottom: '18px' }}>
              <div style={{ fontSize: '0.75rem', color: '#94a3b8', marginBottom: '8px' }}>ESTADO DE LAS CUENTAS BASE</div>
              <div style={{ display: 'grid', gridTemplateColumns: 'repeat(auto-fit, minmax(240px, 1fr))', gap: '8px' }}>
                {CLAVES_SISTEMA.map(({ clave }) => {
                  const concepto = conceptos.find((c) => (c.claveSistema || c.nombrePersonalizado || c.nombreConcepto) === clave);
                  const cuenta = concepto ? cuentas.find((x) => x.id === Number(concepto.cuentaContableId) || x.codigo === String(concepto.cuentaContable || '').trim()) : null;
                  return (
                    <div key={clave} style={{ display: 'flex', justifyContent: 'space-between', gap: '8px', background: '#1e293b', border: '1px solid #334155', borderRadius: '6px', padding: '7px 10px', fontSize: '0.78rem' }}>
                      <span style={{ fontFamily: 'monospace', color: '#e2e8f0' }}>{clave}</span>
                      {!concepto ? (
                        <span style={{ color: '#fbbf24', fontWeight: 'bold' }}>⏳ sin configurar</span>
                      ) : !cuenta ? (
                        <span style={{ color: '#f87171', fontWeight: 'bold' }}>⚠️ cta inexistente</span>
                      ) : !cuenta.activa ? (
                        <span style={{ color: '#fbbf24', fontWeight: 'bold' }}>⚠️ cta inactiva</span>
                      ) : !cuenta.esMovimiento ? (
                        <span style={{ color: '#f87171', fontWeight: 'bold' }}>⚠️ cta padre</span>
                      ) : (
                        <span style={{ color: '#34d399', fontWeight: 'bold' }}>✅ {concepto.cuentaContable}</span>
                      )}
                    </div>
                  );
                })}
              </div>
            </div>
          )}

          {/* Formulario de alta/edición */}
          {(mostrarForm || Boolean(form.nombreConcepto || editandoId || form.cuentaContable)) && (
            <div style={{ background: '#1e293b', border: '1px solid #16a34a', borderRadius: '12px', padding: '20px', marginBottom: '20px' }}>
              <h3 style={{ margin: '0 0 12px 0', color: '#34d399', fontSize: '1.05rem' }}>
                {editandoId ? '✏️ Editar concepto' : '➕ Nuevo concepto'}
              </h3>
              <div style={{ display: 'grid', gridTemplateColumns: 'repeat(auto-fit, minmax(220px, 1fr))', gap: '14px', marginBottom: '14px' }}>
                <div>
                  <label style={{ fontSize: '0.75rem', color: '#94a3b8' }}>
                    {form.tipoOperacion === 'SISTEMA' ? 'Clave de la cuenta base' : (form.usarNombreCuentaContable ? 'Nombre heredado del Plan de Cuentas' : 'Nombre / Alias operativo')}
                  </label>
                  {form.tipoOperacion === 'SISTEMA' ? (
                    // En modo SISTEMA el nombre NO es texto libre: debe ser una
                    // clave canónica exacta para que el motor la encuentre.
                    <select
                      value={form.nombreConcepto}
                      onChange={(e) => setForm({ ...form, nombreConcepto: e.target.value })}
                      style={{ ...inputChico, width: '100%' }}
                    >
                      <option value="">Seleccione la clave…</option>
                      {editandoId && form.nombreConcepto && (
                        <option value={form.nombreConcepto}>{form.nombreConcepto} (actual)</option>
                      )}
                      {CLAVES_SISTEMA
                        .filter(({ clave }) => editandoId || !conceptos.some((c) => (c.claveSistema || c.nombreConcepto) === clave))
                        .map(({ clave, etiqueta }) => (
                          <option key={clave} value={clave}>{etiqueta}</option>
                        ))}
                    </select>
                  ) : (
                    <>
                      <input
                        type="text"
                        value={form.usarNombreCuentaContable ? (cuentaAsignada?.nombre || form.nombreConcepto || '') : form.nombreConcepto}
                        disabled={Boolean(form.usarNombreCuentaContable)}
                        onChange={(e) => setForm({ ...form, nombreConcepto: e.target.value })}
                        placeholder={form.usarNombreCuentaContable ? 'Se toma de la cuenta seleccionada…' : 'Ej: Alias operativo personalizado'}
                        style={{
                          ...inputChico,
                          width: '100%',
                          opacity: form.usarNombreCuentaContable ? 0.75 : 1,
                          cursor: form.usarNombreCuentaContable ? 'not-allowed' : 'text'
                        }}
                      />
                      <label style={{ display: 'flex', alignItems: 'center', gap: '6px', marginTop: '6px', fontSize: '0.76rem', color: '#93c5fd', cursor: 'pointer' }}>
                        <input
                          type="checkbox"
                          checked={Boolean(form.usarNombreCuentaContable)}
                          onChange={(e) => {
                            const checked = e.target.checked;
                            setForm((prev) => ({
                              ...prev,
                              usarNombreCuentaContable: checked,
                              nombreConcepto: checked && cuentaAsignada?.nombre ? cuentaAsignada.nombre : prev.nombreConcepto
                            }));
                          }}
                        />
                        ☑️ Usar nombre del Plan de Cuentas
                      </label>
                    </>
                  )}
                </div>
                <div>
                  <label style={{ fontSize: '0.75rem', color: '#94a3b8' }}>Tipo de operación</label>
                  <select
                    value={form.tipoOperacion}
                    onChange={(e) => {
                      setForm({ ...form, tipoOperacion: e.target.value });
                      // Al pasar a GASTO dentro del formulario se carga el
                      // catálogo ISLR para el «concepto ISLR sugerido».
                      if (e.target.value === 'GASTO') cargarIslrSugeribles();
                    }}
                    style={{ ...inputChico, width: '100%' }}
                  >
                    {TIPOS_OPERACION.map((t) => <option key={t.valor} value={t.valor}>{t.etiqueta}</option>)}
                  </select>
                </div>

                {/* --- CAMPOS FISCALES ISLR (Matriz 3D Decreto 1.808) --- */}
                {form.tipoOperacion === 'ISLR' && (
                  <>
                    <div>
                      <label style={{ fontSize: '0.75rem', color: '#93c5fd' }}>Código Interno (Matriz)</label>
                      <input
                        type="text"
                        maxLength={20}
                        value={form.codigoInterno}
                        onChange={(e) => setForm({ ...form, codigoInterno: e.target.value.toUpperCase() })}
                        placeholder="Ej: HON-01"
                        style={{ ...inputChico, width: '100%' }}
                      />
                    </div>
                    <div>
                      <label style={{ fontSize: '0.75rem', color: '#93c5fd' }}>Cód. SENIAT XML (3 dígitos)</label>
                      <input
                        type="text"
                        maxLength={3}
                        value={form.codigoSeniat}
                        onChange={(e) => setForm({ ...form, codigoSeniat: e.target.value })}
                        placeholder="Ej: 002 (o vacío si pendiente)"
                        style={{ ...inputChico, width: '100%' }}
                      />
                    </div>
                    <div>
                      <label style={{ fontSize: '0.75rem', color: '#93c5fd' }}>Tipo de sujeto</label>
                      <select
                        value={form.tipoPersona}
                        onChange={(e) => {
                          const subj = e.target.value;
                          setForm((prev) => ({
                            ...prev,
                            tipoPersona: subj,
                            aplicaSustraendo: subj === 'PNR' ? prev.aplicaSustraendo : false,
                            esTarifa2: subj === 'PJND' ? prev.esTarifa2 : false
                          }));
                        }}
                        style={{ ...inputChico, width: '100%' }}
                      >
                        <option value="PNR">PNR — Persona Natural Residente</option>
                        <option value="PNNR">PNNR — Persona Natural No Residente</option>
                        <option value="PJD">PJD — Persona Jurídica Domiciliada</option>
                        <option value="PJND">PJND — Persona Jurídica No Domiciliada</option>
                      </select>
                    </div>
                    <div>
                      <label style={{ fontSize: '0.75rem', color: '#93c5fd' }}>% Base Imponible</label>
                      <input
                        type="number"
                        step="0.01"
                        min="0.01"
                        max="100"
                        value={form.porcentajeBaseImponible}
                        onChange={(e) => setForm({ ...form, porcentajeBaseImponible: e.target.value })}
                        style={{ ...inputChico, width: '100%' }}
                      />
                    </div>
                    <div>
                      <label style={{ fontSize: '0.75rem', color: '#93c5fd' }}>Tarifa % (Decreto 1.808)</label>
                      <input
                        type="number"
                        step="0.01"
                        min="0"
                        max="100"
                        disabled={Boolean(form.esTarifa2)}
                        value={form.esTarifa2 ? '0' : form.porcentajeRetencion}
                        onChange={(e) => setForm({ ...form, porcentajeRetencion: e.target.value })}
                        placeholder="Ej: 3"
                        style={{ ...inputChico, width: '100%', opacity: form.esTarifa2 ? 0.55 : 1 }}
                      />
                    </div>
                    <div>
                      <label style={{ fontSize: '0.75rem', color: '#93c5fd' }}>Factor UT Sustraendo</label>
                      <input
                        type="number"
                        step="0.000001"
                        min="0"
                        disabled={!form.aplicaSustraendo || form.tipoPersona !== 'PNR'}
                        value={form.factorSustraendoUt}
                        onChange={(e) => setForm({ ...form, factorSustraendoUt: e.target.value })}
                        placeholder="0.833334 ó 2.500002"
                        style={{ ...inputChico, width: '100%', opacity: (!form.aplicaSustraendo || form.tipoPersona !== 'PNR') ? 0.55 : 1 }}
                      />
                    </div>
                    <div style={{ display: 'flex', flexDirection: 'column', gap: '6px', justifyContent: 'center' }}>
                      <label style={{ fontSize: '0.8rem', color: '#e2e8f0', display: 'flex', alignItems: 'center', gap: '6px', cursor: 'pointer' }}>
                        <input
                          type="checkbox"
                          checked={form.aplicaSustraendo}
                          onChange={(e) => setForm({ ...form, aplicaSustraendo: e.target.checked })}
                          disabled={form.tipoPersona !== 'PNR' || Boolean(form.esTarifa2)}
                        />
                        Aplica Sustraendo (PNR)
                      </label>
                      <label style={{ fontSize: '0.8rem', color: '#c4b5fd', display: 'flex', alignItems: 'center', gap: '6px', cursor: 'pointer' }}>
                        <input
                          type="checkbox"
                          checked={form.esTarifa2}
                          onChange={(e) => setForm({ ...form, esTarifa2: e.target.checked, tipoPersona: e.target.checked ? 'PJND' : form.tipoPersona, aplicaSustraendo: false })}
                          disabled={form.tipoPersona !== 'PJND' && !form.esTarifa2}
                        />
                        Tarifa N° 2 acumulativa (PJND)
                      </label>
                    </div>
                    <div style={{ display: 'flex', flexDirection: 'column', gap: '6px', justifyContent: 'center' }}>
                      <label style={{ fontSize: '0.8rem', color: '#e2e8f0', display: 'flex', alignItems: 'center', gap: '6px', cursor: 'pointer' }}>
                        <input
                          type="checkbox"
                          checked={form.permiteControlNA}
                          onChange={(e) => setForm({ ...form, permiteControlNA: e.target.checked })}
                        />
                        Admite N° Control "NA"
                      </label>
                      <label style={{ fontSize: '0.8rem', color: '#34d399', display: 'flex', alignItems: 'center', gap: '6px', cursor: 'pointer' }}>
                        <input
                          type="checkbox"
                          checked={form.activo}
                          onChange={(e) => setForm({ ...form, activo: e.target.checked })}
                        />
                        Concepto Activo
                      </label>
                    </div>
                  </>
                )}

                <div>
                  <label style={{ fontSize: '0.75rem', color: '#94a3b8' }}>Cuenta contable (sólo de movimiento)</label>
                  <select
                    value={form.cuentaContable}
                    onChange={(e) => {
                      const cod = e.target.value;
                      const ctaSel = cuentas.find((c) => c.codigo === cod);
                      setForm((prev) => ({
                        ...prev,
                        cuentaContable: cod,
                        cuentaContableId: ctaSel?.id ?? null,
                        nombreConcepto: (prev.tipoOperacion !== 'SISTEMA' && prev.usarNombreCuentaContable && ctaSel?.nombre)
                          ? ctaSel.nombre
                          : prev.nombreConcepto
                      }));
                    }}
                    style={{ ...inputChico, width: '100%', border: cuentaBloqueada ? '1px solid #f87171' : undefined }}
                  >
                    <option value="">Seleccione la cuenta…</option>
                    {/* Código guardado ausente del plan: se muestra como opción
                        para que el valor actual sea visible y reemplazable. */}
                    {cuentaInexistente && (
                      <option value={codigoAsignado}>
                        ⚠️ {codigoAsignado} — NO EXISTE en el plan (corrija la cuenta)
                      </option>
                    )}
                    {cuentasFiltradas.map((c) => (
                      <option key={c.id} value={c.codigo}>
                        {c.codigo} - {c.nombre}
                        {!c.esMovimiento ? ' (CUENTA PADRE, NO APTA)' : (!c.activa ? ' (INACTIVA)' : '')}
                      </option>
                    ))}
                  </select>
                </div>
              </div>

              {/* --- SUJECIÓN A ISLR (MODO HÍBRIDO) PARA CONCEPTOS GASTO --- */}
              {form.tipoOperacion === 'GASTO' && (
                <div style={{ background: '#0c2947', border: '1px solid #2563eb', borderRadius: '8px', padding: '10px 14px', marginBottom: '12px' }}>
                  <label style={{ fontSize: '0.82rem', color: '#93c5fd', display: 'flex', alignItems: 'center', gap: '8px', cursor: 'pointer', fontWeight: 'bold' }}>
                    <input
                      type="checkbox"
                      checked={form.aplicaRetencionIslr}
                      onChange={(e) => setForm({ ...form, aplicaRetencionIslr: e.target.checked })}
                    />
                    📑 Los gastos de este concepto suelen estar sujetos a retención de ISLR
                  </label>
                  <div style={{ fontSize: '0.72rem', color: '#94a3b8', margin: '4px 0 8px 24px' }}>
                    Es una SUGERENCIA: al registrar un gasto con este concepto se preselecciona la casilla de emisión
                    ISLR. La retención NUNCA se emite automáticamente; siempre se confirma por documento (Decreto 1.808).
                  </div>
                  {form.aplicaRetencionIslr && (
                    <div style={{ marginLeft: '24px', maxWidth: '440px' }}>
                      <label style={{ fontSize: '0.75rem', color: '#94a3b8' }}>Concepto ISLR sugerido (Decreto 1.808)</label>
                      <select
                        value={form.conceptoIslrSugeridoId}
                        onChange={(e) => setForm({ ...form, conceptoIslrSugeridoId: e.target.value })}
                        style={{ ...inputChico, width: '100%' }}
                      >
                        <option value="">— Ninguno (se elegirá al emitir) —</option>
                        {conceptosIslrSugeribles.map((c) => (
                          <option key={c.id} value={c.id}>
                            {c.codigoSeniat} — {c.nombreConcepto} ({c.tipoPersona} {c.porcentajeRetencion}%)
                          </option>
                        ))}
                      </select>
                      {conceptosIslrSugeribles.length === 0 && (
                        <span style={{ fontSize: '0.7rem', color: '#fbbf24' }}>
                          Sin catálogo ISLR: precárguelo en 📑 Retenciones ISLR («📚 Precargar catálogo ISLR»).
                        </span>
                      )}
                    </div>
                  )}
                </div>
              )}

              {/* Búsqueda dentro del plan de cuentas */}
              <div style={{ marginBottom: '12px' }}>
                <input
                  type="text"
                  value={busquedaCuenta}
                  onChange={(e) => setBusquedaCuenta(e.target.value)}
                  placeholder="🔍 Buscar cuenta por código o nombre…"
                  style={{ ...inputChico, width: '100%', maxWidth: '480px' }}
                />
                <span style={{ fontSize: '0.72rem', color: '#64748b' }}>
                  Se muestran {cuentasFiltradas.length} cuentas (de {cuentasAptas.length} de movimiento activas
                  {cuentasInactivas.length > 0 ? `; ${cuentasInactivas.length} inactivas ocultas` : ''}).
                </span>
              </div>

              {/* Advertencia si la cuenta asignada es padre/título */}
              {cuentaEsPadre && (
                <div style={{ background: '#2d1215', border: '1px solid #f87171', color: '#fca5a5', padding: '10px 14px', borderRadius: '8px', fontSize: '0.82rem', marginBottom: '12px' }}>
                  ⚠️ <b>{cuentaAsignada.codigo} - {cuentaAsignada.nombre}</b> es una cuenta <b>padre/título</b> (sin movimientos).
                  Los asientos automáticos fallan con este tipo de cuentas: seleccione una cuenta hija de movimiento.
                </div>
              )}

              {/* Advertencia si el código guardado no existe en el plan */}
              {cuentaInexistente && (
                <div style={{ background: '#2d1215', border: '1px solid #f87171', color: '#fca5a5', padding: '10px 14px', borderRadius: '8px', fontSize: '0.82rem', marginBottom: '12px' }}>
                  ⚠️ El código <b>{codigoAsignado}</b> <b>no existe en el plan de cuentas</b> de esta empresa.
                  Seleccione una cuenta real de la lista para poder guardar: con este código el motor de asientos
                  no encontraría la contrapartida y el comprobante automático fallará.
                </div>
              )}

              {/* Cuenta seleccionada (resumen) */}
              {form.cuentaContable && !cuentaBloqueada && (
                <div style={{ background: '#0f172a', border: '1px solid #16a34a', color: '#86efac', padding: '10px 14px', borderRadius: '8px', fontSize: '0.82rem', marginBottom: '12px' }}>
                  ✅ Cuenta asignada: <b>{form.cuentaContable}</b>
                  {cuentaAsignada?.nombre ? ` - ${cuentaAsignada.nombre}` : ''}
                  {' · '}El asiento automático usará esta cuenta ({form.tipoOperacion === 'GASTO' ? 'Debe' : 'Haber'}).
                </div>
              )}

              <div style={{ display: 'flex', justifyContent: 'flex-end', gap: '10px' }}>
                <button onClick={cancelar} style={{ background: '#475569', color: '#fff', border: 'none', borderRadius: '8px', padding: '9px 16px', cursor: 'pointer', fontWeight: 'bold' }}>Cancelar</button>
                <button
                  onClick={guardar}
                  disabled={guardando || cuentaBloqueada}
                  title={
                    guardando ? 'Guardando…'
                      : cuentaEsPadre ? 'No se puede guardar: la cuenta asignada es un padre/título sin movimientos.'
                      : cuentaInexistente ? 'No se puede guardar: el código asignado no existe en el plan de cuentas.'
                      : 'Guardar el concepto con la cuenta seleccionada'
                  }
                  style={{
                    background: '#16a34a', color: '#fff', border: 'none', borderRadius: '8px', padding: '9px 18px',
                    // IMPORTANTE: usar el estado `guardando` (boolean), NO la
                    // función `guardar` (siempre truthy): con la función el
                    // botón quedaba permanentemente en opacidad 0.6 y cursor
                    // "no permitido" aunque estuviera habilitado.
                    cursor: guardando || cuentaBloqueada ? 'not-allowed' : 'pointer', fontWeight: 'bold',
                    opacity: guardando || cuentaBloqueada ? 0.6 : 1
                  }}
                >
                  {guardando ? '⏳ Guardando…' : '💾 Guardar concepto'}
                </button>
              </div>
            </div>
          )}


          {/* Listado de conceptos del tipo activo */}
          {cargando ? (
            <div style={{ textAlign: 'center', padding: '40px', color: '#94a3b8' }}>⏳ Cargando conceptos…</div>
          ) : conceptos.length === 0 ? (
            <div style={{ background: '#0f172a', border: '1px dashed #475569', padding: '30px', textAlign: 'center', borderRadius: '12px', color: '#94a3b8' }}>
              No hay conceptos de tipo «{tipoActivo}» para esta empresa. Use «➕ Nuevo concepto» para crear el primero.
            </div>
          ) : (
            <div style={{ background: '#111827', borderRadius: '12px', overflowX: 'auto', border: '1px solid #334155' }}>
              <table style={{ width: '100%', borderCollapse: 'collapse', fontSize: '0.85rem' }}>
                <thead>
                  <tr style={{ background: '#1e293b', color: '#93c5fd' }}>
                    {tipoActivo === 'ISLR' && <th style={{ padding: '10px 8px', textAlign: 'center', fontWeight: 'bold' }}>Cód. Interno</th>}
                    <th style={{ padding: '10px 8px', textAlign: 'left', fontWeight: 'bold' }}>Concepto</th>
                    {tipoActivo === 'ISLR' && <th style={{ padding: '10px 8px', textAlign: 'center', fontWeight: 'bold' }}>Cód. SENIAT</th>}
                    {tipoActivo === 'ISLR' && <th style={{ padding: '10px 8px', textAlign: 'center', fontWeight: 'bold' }}>Sujeto</th>}
                    {tipoActivo === 'ISLR' && <th style={{ padding: '10px 8px', textAlign: 'center', fontWeight: 'bold' }}>% Base</th>}
                    {tipoActivo === 'ISLR' && <th style={{ padding: '10px 8px', textAlign: 'center', fontWeight: 'bold' }}>% Ret. / Tarifa</th>}
                    {tipoActivo === 'ISLR' && <th style={{ padding: '10px 8px', textAlign: 'center', fontWeight: 'bold' }}>Sustraendo / Factor UT</th>}
                    <th style={{ padding: '10px 8px', textAlign: 'left', fontWeight: 'bold' }}>Tipo</th>
                    <th style={{ padding: '10px 8px', textAlign: 'left', fontWeight: 'bold' }}>Cuenta contable</th>
                    <th style={{ padding: '10px 8px', textAlign: 'left', fontWeight: 'bold' }}>Nombre de la cuenta</th>
                    <th style={{ padding: '10px 8px', textAlign: 'left', fontWeight: 'bold' }}>Estado</th>
                    <th style={{ padding: '10px 8px', textAlign: 'center', fontWeight: 'bold' }}>Acciones</th>
                  </tr>
                </thead>
                <tbody>
                  {conceptos.map((c) => {
                    const cuenta = cuentas.find((x) =>
                      (c.cuentaContableId && x.id === Number(c.cuentaContableId))
                      || x.codigo === String(c.cuentaContable || '').trim());
                    const existe = c.cuentaExiste ?? Boolean(cuenta);
                    const activa = c.cuentaActiva ?? Boolean(cuenta?.activa);
                    const esMov = c.esMovimiento ?? Boolean(cuenta?.esMovimiento);
                    const nombreCuentaReal = c.nombreCuentaContable || cuenta?.nombre || nombreCuentaDe(c.cuentaContable);
                    const etiquetaPrincipal = c.nombreMostrar || c.nombreConcepto;
                    return (
                      <tr key={c.id} style={{ borderTop: '1px solid #1f2937', opacity: c.activo === false ? 0.55 : 1 }}>
                        {tipoActivo === 'ISLR' && (
                          <td style={{ padding: '10px 8px', textAlign: 'center', fontFamily: 'monospace', fontWeight: 'bold', color: '#a5b4fc' }}>
                            {c.codigoInterno || '—'}
                          </td>
                        )}
                        <td style={{ padding: '10px 8px' }}>
                          <b>{etiquetaPrincipal}</b>
                          {!c.usarNombreCuentaContable && c.tipoOperacion !== 'SISTEMA' && c.tipoOperacion !== 'ISLR' && (
                            <span style={{ marginLeft: '6px', background: '#1e293b', color: '#cbd5e1', border: '1px solid #475569', padding: '1px 6px', borderRadius: '8px', fontSize: '0.68rem' }}>
                              Alias
                            </span>
                          )}
                          {c.aplicaRetencionIslr && (
                            <span
                              title="Concepto GASTO sujeto a retención ISLR (sugerencia; la emisión siempre es explícita por documento)"
                              style={{ marginLeft: '6px', background: '#1e3a8a', color: '#93c5fd', padding: '1px 6px', borderRadius: '8px', fontSize: '0.7rem', fontWeight: 'bold' }}
                            >
                              📑 ISLR
                            </span>
                          )}
                        </td>
                        {tipoActivo === 'ISLR' && (
                          <td style={{ padding: '10px 8px', textAlign: 'center' }}>
                            {c.codigoSeniat ? (
                              <span style={{ background: '#1e3a8a', color: '#93c5fd', padding: '2px 7px', borderRadius: '6px', fontFamily: 'monospace', fontWeight: 'bold' }}>
                                {c.codigoSeniat}
                              </span>
                            ) : (
                              <button
                                type="button"
                                onClick={() => abrirEdicion(c)}
                                style={{ background: '#78350f', color: '#fde68a', border: '1px solid #f59e0b', padding: '2px 7px', borderRadius: '6px', fontSize: '0.72rem', fontWeight: 'bold', cursor: 'pointer' }}
                                title="Pulse para asignar el Código SENIAT de 3 dígitos"
                              >
                                ⚠️ Pendiente
                              </button>
                            )}
                          </td>
                        )}
                        {tipoActivo === 'ISLR' && (
                          <td style={{ padding: '10px 8px', textAlign: 'center', fontWeight: 'bold' }}>
                            {c.tipoPersona || '—'}
                          </td>
                        )}
                        {tipoActivo === 'ISLR' && (
                          <td style={{ padding: '10px 8px', textAlign: 'center' }}>
                            {Number(c.porcentajeBaseImponible ?? 100).toFixed(0)}%
                          </td>
                        )}
                        {tipoActivo === 'ISLR' && (
                          <td style={{ padding: '10px 8px', textAlign: 'center' }}>
                            {c.esTarifa2 ? (
                              <span style={{ background: '#4c1d95', color: '#ddd6fe', padding: '2px 7px', borderRadius: '6px', fontSize: '0.75rem', fontWeight: 'bold' }}>
                                Tarifa 2 (Acum.)
                              </span>
                            ) : (
                              <b>{c.porcentajeRetencion ?? '—'}%</b>
                            )}
                          </td>
                        )}
                        {tipoActivo === 'ISLR' && (
                          <td style={{ padding: '10px 8px', textAlign: 'center' }}>
                            {c.aplicaSustraendo ? (
                              <div>
                                <span style={{ color: '#34d399', fontWeight: 'bold' }}>Bs. {Number(c.montoSustraendoBs ?? 0).toFixed(2)}</span>
                                {Number(c.factorSustraendoUt || 0) > 0 && (
                                  <div style={{ fontSize: '0.68rem', color: '#94a3b8' }}>({Number(c.factorSustraendoUt).toFixed(6)} UT)</div>
                                )}
                              </div>
                            ) : (
                              <span style={{ color: '#94a3b8' }}>No</span>
                            )}
                          </td>
                        )}
                        <td style={{ padding: '10px 8px' }}>
                          <span style={{ background: '#1e3a5f', color: '#93c5fd', padding: '2px 8px', borderRadius: '10px', fontSize: '0.75rem', fontWeight: 'bold' }}>
                            {c.tipoOperacion}
                          </span>
                        </td>
                        <td style={{ padding: '10px 8px', fontFamily: 'monospace' }}>{c.cuentaContable}</td>
                        <td style={{ padding: '10px 8px' }}>
                          {nombreCuentaReal || <span style={{ color: '#f87171' }}>cuenta no encontrada en el plan</span>}
                        </td>
                        <td style={{ padding: '10px 8px' }}>
                          {!existe ? (
                            <span style={{ color: '#f87171', fontWeight: 'bold' }}>❌ No existe en Plan de Cuentas</span>
                          ) : (!activa || !esMov) ? (
                            <span style={{ color: '#fbbf24', fontWeight: 'bold' }}>⚠️ Agrupadora / Inactiva</span>
                          ) : (
                            <span style={{ color: '#34d399', fontWeight: 'bold' }}>✅ Activa</span>
                          )}
                        </td>
                        <td style={{ padding: '10px 8px', textAlign: 'center', whiteSpace: 'nowrap' }}>
                          <button
                            onClick={() => abrirEdicion(c)}
                            title="Editar concepto (nombre y cuenta contable)"
                            style={{ background: '#3b82f6', color: '#fff', border: 'none', borderRadius: '5px', padding: '5px 9px', cursor: 'pointer', marginRight: '6px' }}
                          >
                            ✏️
                          </button>
                          <button
                            onClick={() => eliminar(c)}
                            title="Eliminar concepto (bloqueado si está en uso)"
                            style={{ background: '#7f1d1d', color: '#fff', border: 'none', borderRadius: '5px', padding: '5px 9px', cursor: 'pointer' }}
                          >
                            🗑️
                          </button>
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
    </div>
  );
}

