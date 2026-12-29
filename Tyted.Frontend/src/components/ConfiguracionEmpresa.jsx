import React, { useState, useEffect, useContext, useMemo } from 'react';
import { ConfigContext, normalizarEmpresa } from '../Context/ConfigContext';
import { contabilidadApi, mensajeErrorApi } from '../Services/Contabilidad/ContabilidadApi';
import FiscalAgentClient from '../Services/Fiscal/FiscalAgentClient';
import { obtenerEstacionLocal } from '../Services/Fiscal/EstacionLocalStorage';
import ConfigurarCajaModal from './Fiscal/ConfigurarCajaModal';
import { METODOS_CATALOGO_MAESTRO, calcularPrecioDesdeCosto, fmt2 } from '../Utils/posCore';

// ---------------------------------------------------------------------------
// HELPERS DE PERIODOS (fuera del componente)
// ---------------------------------------------------------------------------
const NOMBRES_MESES = [
  '', 'Enero', 'Febrero', 'Marzo', 'Abril', 'Mayo', 'Junio',
  'Julio', 'Agosto', 'Septiembre', 'Octubre', 'Noviembre', 'Diciembre'
];

// Formatea una fecha ISO (con o sin hora) a dd/mm/aaaa sin sufrir el desfase
// de zona horaria que introduce `new Date(...).toLocaleDateString()`.
const formatearFechaIsoCorta = (iso) => {
  if (!iso) return '—';
  const [anio, mes, dia] = String(iso).split('T')[0].split('-');
  return `${dia}/${mes}/${anio}`;
};

// Calcula el año real, inicio y fin exactos de un mes dentro de un ejercicio
// padre (soporta ejercicios montados entre dos años calendario, como
// 2026-10-01 al 2027-09-30). El año real de cada mes se deduce del rango:
// los meses con número mayor o igual al mes de inicio pertenecen al año de
// inicio; los anteriores (que ya son del "segundo tramo") al año de fin.
const calcularRangoMesEnPadre = (padre, mesNumero) => {
  const mes = Number(mesNumero);
  if (!padre?.fechaInicio || !padre?.fechaFin || !mes) return null;

  const [anioIni, mesIni] = String(padre.fechaInicio).split('T')[0].split('-').map(Number);
  const [anioFin] = String(padre.fechaFin).split('T')[0].split('-').map(Number);

  const anioReal = anioIni !== anioFin
    ? (mes >= mesIni ? anioIni : anioFin)
    : anioIni;

  const ultimoDia = new Date(anioReal, mes, 0).getDate();
  const mesPad = String(mes).padStart(2, '0');
  const diaFinPad = String(ultimoDia).padStart(2, '0');

  return {
    anioReal,
    nombreSugerido: `${NOMBRES_MESES[mes]} ${anioReal}`,
    fechaInicio: `${anioReal}-${mesPad}-01`,
    fechaFin: `${anioReal}-${mesPad}-${diaFinPad}`
  };
};

const MAPA_MEDIOS_HKA80_DEFECTO = {
    EFECTIVO_BS: '01',
    EFECTIVO_VES: '01',
    CHEQUE: '02',
    TARJETA_DEBITO: '03',
    PUNTO_VENTA: '03',
    PUNTO_BDV: '03',
    PUNTO_BANCAMIGA: '03',
    TARJETA_CREDITO: '04',
    BIOPAGO: '05',
    CREDITO: '06',
    TRANSFERENCIA: '09',
    TRANSFERENCIA_VES: '09',
    TRANSFERENCIA_BS: '09',
    PAGO_MOVIL: '09',
    PAGO_MOVIL_VES: '09',
    PAGO_MOVIL_BS: '09',
    DESCUENTO: '10',
    CASHEA: '11',
    EFECTIVO_USD: '20',
    ZELLE: '21',
    DIVISA_3: '22',
    DIVISA_4: '23',
    DIVISA_5: '24'
};

const construirMetodosDesdeEmpresa = (rawJson) => {
    const base = METODOS_CATALOGO_MAESTRO.map((m, i) => ({ ...m, orden: i + 1 }));
    if (!rawJson || !String(rawJson).trim()) return base;
    try {
        const parsed = typeof rawJson === 'string' ? JSON.parse(rawJson) : rawJson;
        if (!Array.isArray(parsed) || parsed.length === 0) return base;
        const mapParsed = new Map();
        parsed.forEach((p, idx) => {
            const cod = String(p?.codigo || '').trim().toUpperCase();
            if (!cod) return;
            mapParsed.set(cod, { ...p, codigo: cod, orden: Number.isFinite(Number(p?.orden)) ? Number(p.orden) : (idx + 1) });
        });
        const merged = base.map((b) => {
            const found = mapParsed.get(b.codigo);
            if (!found) return b;
            return {
                ...b,
                label: String(found.label || b.label).trim(),
                activo: found.activo !== false,
                orden: found.orden
            };
        });
        return merged.sort((a, b) => a.orden - b.orden).map((m, idx) => ({ ...m, orden: idx + 1 }));
    } catch {
        return base;
    }
};

const crearEstadoInicialNuevaEmpresa = () => ({
    razonSocial: '',
    rif: '',
    direccion: '',
    telefono: '',
    email: '',
    tipoContribuyente: 'Ordinario',
    tasaRetencionIvaDefecto: 0,
    tipoPerfil: 'CONTABLE',
    formatoEmision: 'FORMA_LIBRE',
    formatoPapelNoFiscal: '80MM',
    habilitarCashea: false,
    habilitarModuloLicores: false,
    numeroLicenciaLicores: '',
    permitirFacturarSinStock: false,
    momentoRetencionIslrDefecto: 'ABONO_EN_CUENTA',
    incluirFechaOperacionXml: false,
    urlAgenteFiscal: 'http://localhost:5180',
    apiKeyAgenteFiscal: '',
    serialMaquinaFiscal: '',
    puertoComFiscal: 'COM3',
    mapaMediosPagoFiscalJson: JSON.stringify(MAPA_MEDIOS_HKA80_DEFECTO, null, 2),
    margenPrecio1Defecto: '',
    margenPrecio2Defecto: '',
    margenPrecio3Defecto: '',
    metodoCalculoMargen: 'SOBRE_COSTO',
    metodosPagoConfig: construirMetodosDesdeEmpresa(null),
    metodoPagoDefecto: 'EFECTIVO_USD'
});

const ConfiguracionEmpresa = () => {
    // 1. Extraemos el contexto global para gobernar toda la app
    const { 
        API_URL, 
        refrescarContextoContable,
        empresas, 
        periodos, 
        empresaActiva, 
        setEmpresaActiva,
        periodoActivo, 
        seleccionarEmpresa, 
        seleccionarPeriodo 
    } = useContext(ConfigContext);

    const getAuthHeaders = () => ({
        'Content-Type': 'application/json',
        'Authorization': `Bearer ${localStorage.getItem('token')}`
    });

    // Estado de edición de la empresa seleccionada
    const [empresaEdit, setEmpresaEdit] = useState({
        id: 1, razonSocial: '', rif: '', direccion: '', telefono: '', email: '',
        tipoContribuyente: 'Ordinario',
        tasaRetencionIvaDefecto: 0,
        tipoPerfil: 'CONTABLE',
        formatoEmision: 'FORMA_LIBRE',
        formatoPapelNoFiscal: '80MM',
        habilitarCashea: false,
        habilitarModuloLicores: false,
        numeroLicenciaLicores: '',
        permitirFacturarSinStock: false,
        momentoRetencionIslrDefecto: 'ABONO_EN_CUENTA',
        incluirFechaOperacionXml: false,
        urlAgenteFiscal: 'http://localhost:5180',
        apiKeyAgenteFiscal: '',
        serialMaquinaFiscal: '',
        puertoComFiscal: 'COM3',
        mapaMediosPagoFiscalJson: JSON.stringify(MAPA_MEDIOS_HKA80_DEFECTO, null, 2),
        margenPrecio1Defecto: '',
        margenPrecio2Defecto: '',
        margenPrecio3Defecto: '',
        metodoCalculoMargen: 'SOBRE_COSTO',
        metodosPagoConfig: construirMetodosDesdeEmpresa(null),
        metodoPagoDefecto: 'EFECTIVO_USD'
    });

    const [probandoHka80, setProbandoHka80] = useState(false);
    const [estadoHka80, setEstadoHka80] = useState(null);
    const [errorHka80, setErrorHka80] = useState('');
    const [mostrarAsistenteCaja, setMostrarAsistenteCaja] = useState(false);
    const [estacionLocalInfo, setEstacionLocalInfo] = useState(() => obtenerEstacionLocal(empresaActiva?.id));

    // Estado para crear una NUEVA Empresa
    const [nuevaEmpresa, setNuevaEmpresa] = useState(crearEstadoInicialNuevaEmpresa);

    // --- Configuración de Imprenta Digital (TFHKA v2.3) ---
    const [imprentaCfg, setImprentaCfg] = useState({
        proveedor: 'TFHKA',
        ambiente: 'DEMO',
        usuarioApi: '',
        claveApi: '',
        tieneClaveConfigurada: false,
        serie: '',
        sucursal: '',
        tipoDeVentaDefecto: 'Interna',
        codigoMonedaFiscal: 'VES',
        formatoIdComprador: 'CON_GUION_DV',
        modoTercerosDigital: 'UNIFICADA_INFO_ADICIONAL',
        notificarCorreoAuto: true,
        modoAsignacionControl: 'AUTOMATICA',
        rangoPreasignadoDesde: '',
        rangoPreasignadoHasta: '',
        activa: false,
        ultimoEstadoConexion: null,
        ultimaRespuestaMensaje: null,
        ultimaPruebaUtc: null,
        tokenVigenteHastaUtc: null
    });
    const [cargandoImprenta, setCargandoImprenta] = useState(false);
    const [guardandoImprenta, setGuardandoImprenta] = useState(false);
    const [probandoImprenta, setProbandoImprenta] = useState(false);
    const [resultadoPruebaImprenta, setResultadoPruebaImprenta] = useState(null);

    const [ajustes, setAjustes] = useState([]);
    const [loading, setLoading] = useState(true);

    // Estado de Edición de Periodos
    const [periodoEdicion, setPeriodoEdicion] = useState(null);

    // Estados para Creación de Periodos (Padre / Hijo)
    const [tipoNuevoPeriodo, setTipoNuevoPeriodo] = useState('Anual'); // 'Anual' (Padre) o 'Mensual' (Hijo)
    const [esEjercicioIrregular, setEsEjercicioIrregular] = useState(false);
    const [anioFiscal, setAnioFiscal] = useState(new Date().getFullYear());
    const [mesSubPeriodo, setMesSubPeriodo] = useState(1);
    const [periodoPadreIdSeleccionado, setPeriodoPadreIdSeleccionado] = useState('');
    const [nombrePeriodoCustom, setNombrePeriodoCustom] = useState('');
    const [fechaInicio, setFechaInicio] = useState(`${new Date().getFullYear()}-01-01`);
    const [fechaFin, setFechaFin] = useState(`${new Date().getFullYear()}-12-31`);
    const [guardandoPeriodo, setGuardandoPeriodo] = useState(false);

    // --- Validación del Plan de Cuentas de la empresa activa ---
    const [cuentasTodas, setCuentasTodas] = useState([]); // Plan completo (todas las empresas)
    const [cargandoPlan, setCargandoPlan] = useState(true);
    const [errorPlan, setErrorPlan] = useState('');
    const [empresaOrigenPlanId, setEmpresaOrigenPlanId] = useState('');
    const [importandoPlan, setImportandoPlan] = useState(false);

    // --- Validación de Conceptos Operacionales ---
    const [verificandoConceptos, setVerificandoConceptos] = useState(false);
    const [tieneConceptos, setTieneConceptos] = useState(true);
    const [importandoConceptos, setImportandoConceptos] = useState(false);

    // Sincronizar el formulario con la empresa activa global
    useEffect(() => {
        if (empresaActiva) {
            setEmpresaEdit({
                id: empresaActiva.id,
                razonSocial: empresaActiva.razonSocial || empresaActiva.nombre || '',
                rif: empresaActiva.rif || '',
                direccion: empresaActiva.direccion || '',
                telefono: empresaActiva.telefono || '',
                email: empresaActiva.email || '',
                // Clasificación fiscal SENIAT (Ordinario | Especial | Formal)
                tipoContribuyente: empresaActiva.tipoContribuyente || 'Ordinario',
                tasaRetencionIvaDefecto: Number(empresaActiva.tasaRetencionIvaDefecto || 0),
                // Perfil de entorno (Nivel 1 de aislamiento): CONTABLE | ERP_CLINICA | ERP_COMERCIAL
                tipoPerfil: empresaActiva.tipoPerfil || 'CONTABLE',
                formatoEmision: empresaActiva.formatoEmision || 'FORMA_LIBRE',
                formatoPapelNoFiscal: String(empresaActiva.tipoPerfil || '').toUpperCase() === 'ERP_COMERCIAL'
                    ? (empresaActiva.formatoPapelNoFiscal || '80MM')
                    : '80MM',
                habilitarCashea: String(empresaActiva.tipoPerfil || '').toUpperCase() === 'ERP_CLINICA'
                    ? true
                    : Boolean(empresaActiva.habilitarCashea),
                habilitarModuloLicores: String(empresaActiva.tipoPerfil || '').toUpperCase() === 'ERP_COMERCIAL'
                    ? Boolean(empresaActiva.habilitarModuloLicores)
                    : false,
                numeroLicenciaLicores: empresaActiva.numeroLicenciaLicores || '',
                permitirFacturarSinStock: String(empresaActiva.tipoPerfil || '').toUpperCase() === 'ERP_COMERCIAL'
                    ? Boolean(empresaActiva.permitirFacturarSinStock)
                    : false,
                momentoRetencionIslrDefecto: empresaActiva.momentoRetencionIslrDefecto || 'ABONO_EN_CUENTA',
                incluirFechaOperacionXml: Boolean(empresaActiva.incluirFechaOperacionXml),
                urlAgenteFiscal: empresaActiva.urlAgenteFiscal || 'http://localhost:5180',
                apiKeyAgenteFiscal: empresaActiva.apiKeyAgenteFiscal || '',
                serialMaquinaFiscal: empresaActiva.serialMaquinaFiscal || '',
                puertoComFiscal: empresaActiva.puertoComFiscal || 'COM3',
                mapaMediosPagoFiscalJson: empresaActiva.mapaMediosPagoFiscalJson || JSON.stringify(MAPA_MEDIOS_HKA80_DEFECTO, null, 2),
                margenPrecio1Defecto: empresaActiva.margenPrecio1Defecto ?? '',
                margenPrecio2Defecto: empresaActiva.margenPrecio2Defecto ?? '',
                margenPrecio3Defecto: empresaActiva.margenPrecio3Defecto ?? '',
                metodoCalculoMargen: empresaActiva.metodoCalculoMargen || 'SOBRE_COSTO',
                metodosPagoConfig: construirMetodosDesdeEmpresa(empresaActiva.metodosPagoConfigJson),
                metodoPagoDefecto: empresaActiva.metodoPagoDefecto || 'EFECTIVO_USD'
            });
            setEstadoHka80(null);
            setErrorHka80('');
            cargarConfigImprentaDigital(empresaActiva.id);
        }
    }, [empresaActiva]);

    useEffect(() => {
        cargarAjustesSistemas(empresaActiva?.id);
        // eslint-disable-next-line react-hooks/exhaustive-deps
    }, [empresaActiva?.id]);

    // Normaliza la respuesta de la API de cuentas (array o $values de .NET)
    const normalizarCuentas = (data) => Array.isArray(data) ? data : (data?.$values || []);

    // Consulta cada empresa disponible de forma secuencial y con su propio
    // ámbito de acceso; así se evita disparar una ráfaga de peticiones al API.
    const validarPlanCuentas = async () => {
        setCargandoPlan(true);
        setErrorPlan('');

        const empresasConsulta = [...empresas];
        const idActiva = Number(empresaActiva?.id ?? 0);
        if (idActiva > 0 && !empresasConsulta.some(e => Number(e.id) === idActiva)) {
            empresasConsulta.push(empresaActiva);
        }

        const cuentasCargadas = [];
        const errores = [];
        for (const empresa of empresasConsulta) {
            const empresaId = Number(empresa.id);
            try {
                const data = await contabilidadApi.getCuentas(empresaId);
                cuentasCargadas.push(...normalizarCuentas(data).map(cuenta => ({
                    ...cuenta,
                    empresaId: Number(cuenta.empresaId ?? cuenta.EmpresaId ?? empresaId)
                })));
            } catch (error) {
                const mensaje = mensajeErrorApi(error);
                if (!error?.response || Number(error.response.status) >= 500) {
                    errores.push(mensaje);
                    break;
                }
                errores.push(`${empresa.razonSocial || empresa.nombre}: ${mensaje}`);
            }
        }

        if (errores.length > 0) {
            console.error('No se pudieron consultar todos los planes de cuentas:', errores);
            setErrorPlan(errores.join(' · '));
        }
        setCuentasTodas(cuentasCargadas);
        setCargandoPlan(false);
    };

    const validarConceptosOperacionales = async () => {
        const idActiva = Number(empresaActiva?.id ?? 0);
        if (!idActiva) {
            setTieneConceptos(true);
            return;
        }

        try {
            setVerificandoConceptos(true);
            const res = await fetch(`${API_URL}/conceptos-operacionales?empresaId=${idActiva}`, { headers: getAuthHeaders() });
            if (!res.ok) {
                setTieneConceptos(false);
                return;
            }

            const data = await res.json();
            const total = Array.isArray(data) ? data.length : (data?.$values?.length || 0);
            setTieneConceptos(total > 0);
        } catch (error) {
            console.error('Error validando conceptos operacionales:', error);
            setTieneConceptos(false);
        } finally {
            setVerificandoConceptos(false);
        }
    };

    // Se re-valida cada vez que cambia la empresa activa (empresa recién creada o seleccionada)
    useEffect(() => {
        validarPlanCuentas();
        validarConceptosOperacionales();
        // eslint-disable-next-line react-hooks/exhaustive-deps
    }, [empresaActiva?.id, empresas]);

    const importarConceptosOperacionales = async () => {
        const origenId = Number(empresaOrigenPlanId);
        const destinoId = Number(empresaActiva?.id);

        if (!origenId) {
            alert('⚠️ Seleccione la empresa origen.');
            return;
        }

        const confirmar = window.confirm(
            `Se copiarán los conceptos operacionales desde la empresa origen hacia "${empresaActiva.razonSocial || empresaActiva.nombre}".\n\n¿Desea continuar?`
        );

        if (!confirmar) return;

        setImportandoConceptos(true);
        try {
            const res = await fetch(`${API_URL}/conceptos-operacionales/importar`, {
                method: 'POST',
                headers: getAuthHeaders(),
                body: JSON.stringify({ empresaOrigenId: origenId, empresaDestinoId: destinoId })
            });

            if (res.ok) {
                alert('✅ Conceptos operacionales importados con éxito.');
                await validarConceptosOperacionales();
            } else {
                const error = await res.json().catch(() => null);
                alert(`❌ Error al importar conceptos: ${error?.message || 'Fallo desconocido'}`);
            }
        } catch (error) {
            console.error('Error importando conceptos operacionales:', error);
            alert('Error de conexión al importar los conceptos operacionales.');
        } finally {
            setImportandoConceptos(false);
            setEmpresaOrigenPlanId('');
        }
    };

    // Cuentas que pertenecen estrictamente a la empresa activa
    const cuentasEmpresaActiva = useMemo(() => {
        const idActiva = Number(empresaActiva?.id ?? 0);
        return cuentasTodas.filter(c => Number(c.empresaId ?? c.EmpresaId ?? 0) === idActiva);
    }, [cuentasTodas, empresaActiva]);

    const planVacio = !cargandoPlan && !errorPlan && cuentasEmpresaActiva.length === 0;

    // Empresas distintas a la activa que SÍ tienen plan de cuentas (candidatas a origen)
    const empresasConPlan = useMemo(() => {
        const idsConPlan = new Set(cuentasTodas.map(c => Number(c.empresaId ?? c.EmpresaId ?? 0)));
        const idActiva = Number(empresaActiva?.id ?? 0);
        return empresas.filter(e => idsConPlan.has(Number(e.id)) && Number(e.id) !== idActiva);
    }, [cuentasTodas, empresas, empresaActiva]);

    // Completa el plan de cuentas de la empresa activa. Los códigos existentes
    // se reutilizan y sólo se crean las cuentas faltantes.
    const importarPlanCuentas = async () => {
        const origenId = Number(empresaOrigenPlanId);
        const destinoId = Number(empresaActiva?.id);
        if (!origenId) {
            alert('⚠️ Seleccione la empresa origen desde la cual importar el plan de cuentas.');
            return;
        }

        const origen = cuentasTodas
            .filter(c => Number(c.empresaId ?? c.EmpresaId ?? 0) === origenId)
            .sort((a, b) => (Number(a.nivel ?? 0) - Number(b.nivel ?? 0))
                || String(a.codigoCuenta ?? '').localeCompare(String(b.codigoCuenta ?? '')));

        if (origen.length === 0) {
            alert('⚠️ La empresa origen no tiene cuentas registradas.');
            return;
        }

        const cuentasDestinoPorCodigo = new Map(
            cuentasEmpresaActiva
                .map(c => [
                    String(c.codigoCuenta ?? c.CodigoCuenta ?? '').trim(),
                    c
                ])
                .filter(([codigo, cuenta]) => codigo && Number(cuenta.id ?? cuenta.Id) > 0)
        );
        const cuentasFaltantes = origen.filter(c =>
            !cuentasDestinoPorCodigo.has(String(c.codigoCuenta ?? c.CodigoCuenta ?? '').trim())
        );
        const cuentasExistentes = origen.length - cuentasFaltantes.length;
        const confirmar = window.confirm(
            `Se agregarán ${cuentasFaltantes.length} cuentas faltantes al plan de "${empresaActiva.razonSocial || empresaActiva.nombre}" y se reutilizarán ${cuentasExistentes} códigos que ya existen, sin sobrescribirlos. ¿Desea continuar?`
        );
        if (!confirmar) return;

        setImportandoPlan(true);
        const mapaIds = new Map(); // ID origen -> ID creado en el destino
        let creadas = 0;
        let reutilizadas = 0;
        let fallidas = 0;

        try {
            for (const c of origen) {
                const padreOrigenId = c.padreCuentaId ?? c.PadreCuentaId ?? null;
                const codigo = String(c.codigoCuenta ?? c.CodigoCuenta ?? '').trim();
                const cuentaDestino = cuentasDestinoPorCodigo.get(codigo);
                const idExistente = Number(cuentaDestino?.id ?? cuentaDestino?.Id ?? 0);
                if (idExistente) {
                    mapaIds.set(Number(c.id ?? c.Id), idExistente);
                    reutilizadas++;

                    const idPadreDestino = padreOrigenId
                        ? mapaIds.get(Number(padreOrigenId))
                        : null;
                    const padreDestinoActual = cuentaDestino.padreCuentaId ?? cuentaDestino.PadreCuentaId ?? null;
                    if (idPadreDestino && !padreDestinoActual) {
                        try {
                            await contabilidadApi.actualizarCuenta(idExistente, {
                                empresaId: destinoId,
                                codigoCuenta: cuentaDestino.codigoCuenta ?? cuentaDestino.CodigoCuenta,
                                nombreCuenta: cuentaDestino.nombreCuenta ?? cuentaDestino.NombreCuenta,
                                tipoCuenta: cuentaDestino.tipoCuenta ?? cuentaDestino.TipoCuenta ?? 'Activo',
                                naturaleza: cuentaDestino.naturaleza ?? cuentaDestino.Naturaleza ?? 'D',
                                esMovimiento: cuentaDestino.esMovimiento ?? cuentaDestino.EsMovimiento ?? true,
                                nivel: Number(cuentaDestino.nivel ?? cuentaDestino.Nivel ?? 1),
                                padreCuentaId: idPadreDestino,
                                aceptaTerceros: cuentaDestino.aceptaTerceros ?? cuentaDestino.AceptaTerceros ?? false,
                                aceptaCentroCosto: cuentaDestino.aceptaCentroCosto ?? cuentaDestino.AceptaCentroCosto ?? false,
                                activa: cuentaDestino.activa ?? cuentaDestino.Activa ?? true
                            });
                        } catch (errorCuenta) {
                            console.error(`No se pudo vincular la cuenta existente ${codigo} con su cuenta padre:`, errorCuenta);
                            fallidas++;
                        }
                    }
                    continue;
                }

                try {
                    const creada = await contabilidadApi.crearCuenta({
                        empresaId: destinoId,
                        codigoCuenta: codigo,
                        nombreCuenta: c.nombreCuenta ?? c.NombreCuenta,
                        tipoCuenta: c.tipoCuenta ?? c.TipoCuenta ?? 'Activo',
                        naturaleza: c.naturaleza ?? c.Naturaleza ?? 'D',
                        esMovimiento: c.esMovimiento ?? c.EsMovimiento ?? true,
                        nivel: Number(c.nivel ?? c.Nivel ?? 1),
                        aceptaTerceros: c.aceptaTerceros ?? c.AceptaTerceros ?? false,
                        aceptaCentroCosto: c.aceptaCentroCosto ?? c.AceptaCentroCosto ?? false,
                        activa: c.activa ?? c.Activa ?? true,
                        // Si el padre aún no se creó, se crea como raíz (no referenciar otra empresa)
                        padreCuentaId: padreOrigenId && mapaIds.has(Number(padreOrigenId))
                            ? mapaIds.get(Number(padreOrigenId))
                            : null
                    });
                    const nuevoId = Number(creada?.id ?? creada?.Id);
                    if (Number.isFinite(nuevoId) && nuevoId > 0) {
                        mapaIds.set(Number(c.id ?? c.Id), nuevoId);
                        cuentasDestinoPorCodigo.set(codigo, creada);
                    }
                    creadas++;
                } catch (errorCuenta) {
                    console.error(`No se pudo importar la cuenta ${codigo}:`, errorCuenta);
                    fallidas++;
                }
            }

            if (fallidas === 0) {
                alert(`✅ Plan de cuentas completado: ${creadas} cuentas nuevas y ${reutilizadas} cuentas existentes reutilizadas.`);
            } else {
                alert(`⚠️ Importación parcial: ${creadas} cuentas nuevas, ${reutilizadas} existentes reutilizadas y ${fallidas} fallidas.`);
            }
        } finally {
            setImportandoPlan(false);
            setEmpresaOrigenPlanId('');
            await validarPlanCuentas();
        }
    };

    const controlesImportarPlan = empresasConPlan.length > 0 && (
        <div style={{ background: '#0f172a', border: '1px solid #334155', borderRadius: '10px', padding: '14px', marginTop: '14px' }}>
            <h4 style={{ margin: '0 0 8px 0', color: '#e2e8f0', fontSize: '0.9rem' }}>
                📄 Completar plan desde otra empresa
            </h4>
            <p style={{ margin: '0 0 12px 0', color: '#94a3b8', fontSize: '0.82rem' }}>
                Se agregarán las cuentas faltantes; los códigos existentes se conservarán y se reutilizarán para mantener la jerarquía.
            </p>
            <div style={{ display: 'flex', gap: '10px', alignItems: 'flex-end', flexWrap: 'wrap' }}>
                <div style={{ display: 'flex', flexDirection: 'column', gap: '6px', minWidth: '300px' }}>
                    <label style={{ color: '#cbd5e1', fontSize: '0.8rem', fontWeight: 'bold' }}>
                        Empresa origen del plan
                    </label>
                    <select
                        value={empresaOrigenPlanId}
                        onChange={(e) => setEmpresaOrigenPlanId(e.target.value)}
                        style={{ padding: '10px', borderRadius: '8px', background: '#1e293b', border: '1px solid #475569', color: '#fff' }}
                    >
                        <option value="">Seleccione la empresa origen...</option>
                        {empresasConPlan.map(emp => (
                            <option key={emp.id} value={emp.id}>
                                🏢 {emp.razonSocial || emp.nombre} (RIF: {emp.rif || 'S/N'})
                            </option>
                        ))}
                    </select>
                </div>
                <button
                    onClick={importarPlanCuentas}
                    disabled={importandoPlan || !empresaOrigenPlanId}
                    style={{
                        padding: '10px 18px', background: importandoPlan ? '#475569' : '#059669',
                        color: '#fff', border: 'none', borderRadius: '8px', cursor: importandoPlan ? 'wait' : 'pointer',
                        fontWeight: 'bold', opacity: empresaOrigenPlanId ? 1 : 0.6
                    }}
                >
                    {importandoPlan ? '⏳ Importando cuentas...' : '📥 Importar cuentas faltantes'}
                </button>
            </div>
        </div>
    );

    // Solo autocalcula 01-01 / 12-31 si el ejercicio NO es irregular (para
    // ejercicios personalizados, cambiar el año no debe sobrescribir las fechas).
    const handleAnioChange = (e) => {
        const anio = e.target.value;
        setAnioFiscal(anio);
        if (anio && tipoNuevoPeriodo === 'Anual' && !esEjercicioIrregular) {
            setFechaInicio(`${anio}-01-01`);
            setFechaFin(`${anio}-12-31`);
        }
    };

    const cargarAjustesSistemas = async (empIdParam = empresaActiva?.id) => {
        const empId = Number(empIdParam ?? 0);
        if (!empId) {
            setAjustes([]);
            setLoading(false);
            return;
        }
        try {
            setLoading(true);
            const resAjustes = await fetch(`${API_URL}/Empresa/ajustes?empresaId=${empId}`, { headers: getAuthHeaders() });
            if (resAjustes.ok) {
                const raw = await resAjustes.json();
                setAjustes(Array.isArray(raw) ? raw : (raw?.$values || []));
            }
        } catch (error) {
            console.error("Error al cargar ajustes:", error);
        } finally {
            setLoading(false);
        }
    };

    // Filtrar únicamente los periodos Anuales (Padres) disponibles para asociar subperiodos
    const periodosPadresDisponibles = useMemo(() => {
        return periodos.filter(p => p.tipoPeriodo === 'Anual' || !p.periodoPadreId);
    }, [periodos]);

    // Cuando se crea un subperiodo Mensual, recalcular fechas y año según el
    // Padre elegido (deduce el año calendario real de cada mes del rango).
    useEffect(() => {
        if (tipoNuevoPeriodo !== 'Mensual') return;
        const padre = periodosPadresDisponibles.find(
            p => String(p.id) === String(periodoPadreIdSeleccionado)
        );
        const rango = calcularRangoMesEnPadre(padre, mesSubPeriodo);
        if (rango) {
            setAnioFiscal(rango.anioReal);
            setFechaInicio(rango.fechaInicio);
            setFechaFin(rango.fechaFin);
        }
    }, [tipoNuevoPeriodo, periodoPadreIdSeleccionado, mesSubPeriodo, periodosPadresDisponibles]);

    // Agrupa cada periodo Anual (Padre) seguido de sus subperiodos Mensuales en
    // orden cronológico (por fecha de inicio real, no por año calendario). Así
    // los ejercicios irregulares (ej. Oct 2026 – Sep 2027) se ven en secuencia.
    const listaPeriodosJerarquia = useMemo(() => {
        const ordenarPorInicio = (a, b) =>
            String(a.fechaInicio || '').localeCompare(String(b.fechaInicio || ''));

        const padres = periodos
            .filter(p => p.tipoPeriodo === 'Anual' || !p.periodoPadreId)
            .sort(ordenarPorInicio);

        const resultado = [];
        const idsAgregados = new Set();

        padres.forEach(padre => {
            resultado.push({
                ...padre,
                label: `📁 [AÑO COMPLETO] ${padre.nombre || padre.anio}`
            });
            idsAgregados.add(padre.id);

            const hijos = periodos
                .filter(h => Number(h.periodoPadreId) === Number(padre.id))
                .sort(ordenarPorInicio);

            hijos.forEach(hijo => {
                resultado.push({
                    ...hijo,
                    label: `   └ 📄 ${hijo.nombre}`
                });
                idsAgregados.add(hijo.id);
            });
        });

        // Respaldo por si existiera algún periodo suelto sin padre asignado
        periodos
            .filter(p => !idsAgregados.has(p.id))
            .sort(ordenarPorInicio)
            .forEach(p => resultado.push({ ...p, label: `   └ 📄 ${p.nombre}` }));

        return resultado;
    }, [periodos]);

    // Año del PERIODO DE APERTURA de la empresa activa: el periodo más antiguo
    // (menor fecha de inicio). No se pueden crear periodos anteriores a ese
    // año (el backend también lo valida como fuente de verdad). Se extrae con
    // split('T')[0].slice(0,4) para evitar el desfase de zona horaria que
    // introduce `new Date(...).getFullYear()` cerca de medianoche UTC.
    const anioApertura = useMemo(() => {
        const fechas = periodos
            .map(p => p.fechaInicio ? String(p.fechaInicio).split('T')[0] : null)
            .filter(Boolean)
            .sort();
        return fechas.length ? Number(fechas[0].slice(0, 4)) : null;
    }, [periodos]);

    const cargarConfigImprentaDigital = async (empId) => {
        if (!empId) return;
        setCargandoImprenta(true);
        setResultadoPruebaImprenta(null);
        try {
            const res = await fetch(`${API_URL}/ImprentaDigital/config?empresaId=${empId}`, {
                headers: getAuthHeaders()
            });
            if (res.ok) {
                const data = await res.json();
                setImprentaCfg({
                    proveedor: data.proveedor || 'TFHKA',
                    ambiente: data.ambiente || 'DEMO',
                    usuarioApi: data.usuarioApi || '',
                    claveApi: '',
                    tieneClaveConfigurada: Boolean(data.tieneClaveConfigurada),
                    serie: data.serie || '',
                    sucursal: data.sucursal || '',
                    tipoDeVentaDefecto: data.tipoDeVentaDefecto || 'Interna',
                    codigoMonedaFiscal: data.codigoMonedaFiscal || 'VES',
                    formatoIdComprador: data.formatoIdComprador || 'CON_GUION_DV',
                    modoTercerosDigital: data.modoTercerosDigital || 'UNIFICADA_INFO_ADICIONAL',
                    notificarCorreoAuto: data.notificarCorreoAuto ?? true,
                    modoAsignacionControl: data.modoAsignacionControl || 'AUTOMATICA',
                    rangoPreasignadoDesde: data.rangoPreasignadoDesde || '',
                    rangoPreasignadoHasta: data.rangoPreasignadoHasta || '',
                    activa: Boolean(data.activa),
                    ultimoEstadoConexion: data.ultimoEstadoConexion || null,
                    ultimaRespuestaMensaje: data.ultimaRespuestaMensaje || null,
                    ultimaPruebaUtc: data.ultimaPruebaUtc || null,
                    tokenVigenteHastaUtc: data.tokenVigenteHastaUtc || null
                });
            }
        } catch (err) {
            console.error('Error cargando config imprenta digital:', err);
        } finally {
            setCargandoImprenta(false);
        }
    };

    const guardarConfigImprentaDigital = async (e) => {
        e.preventDefault();
        if (!empresaActiva?.id) return;
        setGuardandoImprenta(true);
        setResultadoPruebaImprenta(null);
        try {
            const payload = {
                empresaId: Number(empresaActiva.id),
                proveedor: imprentaCfg.proveedor,
                ambiente: imprentaCfg.ambiente,
                usuarioApi: imprentaCfg.usuarioApi,
                claveApi: imprentaCfg.claveApi.trim() || null,
                serie: imprentaCfg.serie,
                sucursal: imprentaCfg.sucursal,
                tipoDeVentaDefecto: imprentaCfg.tipoDeVentaDefecto,
                codigoMonedaFiscal: imprentaCfg.codigoMonedaFiscal,
                formatoIdComprador: imprentaCfg.formatoIdComprador,
                modoTercerosDigital: imprentaCfg.modoTercerosDigital,
                notificarCorreoAuto: Boolean(imprentaCfg.notificarCorreoAuto),
                modoAsignacionControl: imprentaCfg.modoAsignacionControl,
                rangoPreasignadoDesde: imprentaCfg.rangoPreasignadoDesde || null,
                rangoPreasignadoHasta: imprentaCfg.rangoPreasignadoHasta || null,
                activa: Boolean(imprentaCfg.activa)
            };
            const res = await fetch(`${API_URL}/ImprentaDigital/config`, {
                method: 'PUT',
                headers: getAuthHeaders(),
                body: JSON.stringify(payload)
            });
            const data = await res.json().catch(() => ({}));
            if (!res.ok) {
                alert(`❌ ${data?.message || 'No se pudo guardar la configuración de Imprenta Digital.'}`);
                return;
            }
            alert('✅ Configuración de Imprenta Digital guardada de forma segura.');
            await cargarConfigImprentaDigital(empresaActiva.id);
        } catch {
            alert('❌ Error de conexión al guardar Imprenta Digital.');
        } finally {
            setGuardandoImprenta(false);
        }
    };

    const probarConexionImprentaDigital = async () => {
        if (!empresaActiva?.id) return;
        setProbandoImprenta(true);
        setResultadoPruebaImprenta(null);
        try {
            const res = await fetch(`${API_URL}/ImprentaDigital/probar-conexion?empresaId=${empresaActiva.id}`, {
                method: 'POST',
                headers: getAuthHeaders()
            });
            const data = await res.json().catch(() => ({}));
            setResultadoPruebaImprenta({
                ok: res.ok && data?.exitosa,
                mensaje: data?.mensaje || data?.message || (res.ok ? 'Conexión exitosa.' : `Error HTTP ${res.status}`),
                tokenExpiraUtc: data?.tokenExpiraUtc || null
            });
            await cargarConfigImprentaDigital(empresaActiva.id);
        } catch {
            setResultadoPruebaImprenta({ ok: false, mensaje: 'Error de red intentando contactar al backend.' });
        } finally {
            setProbandoImprenta(false);
        }
    };

    // Guardar modificaciones de la empresa activa
    const guardarDatosEmpresa = async (e) => {
        e.preventDefault();
        try {
            const listaMetodos = Array.isArray(empresaEdit.metodosPagoConfig)
                ? empresaEdit.metodosPagoConfig.map((m, idx) => ({ ...m, orden: idx + 1 }))
                : construirMetodosDesdeEmpresa(null);
            const activos = listaMetodos.filter((m) => m.activo);
            if (activos.length === 0) {
                alert('⚠️ Debe mantener al menos un método de pago activo en caja.');
                return;
            }
            const defectoFinal = activos.some((m) => m.codigo === empresaEdit.metodoPagoDefecto)
                ? empresaEdit.metodoPagoDefecto
                : activos[0].codigo;

            const toNullableDec = (v) => (v === '' || v === null || v === undefined ? null : Number(v));
            const payload = {
                ...empresaEdit,
                margenPrecio1Defecto: toNullableDec(empresaEdit.margenPrecio1Defecto),
                margenPrecio2Defecto: toNullableDec(empresaEdit.margenPrecio2Defecto),
                margenPrecio3Defecto: toNullableDec(empresaEdit.margenPrecio3Defecto),
                metodoCalculoMargen: empresaEdit.metodoCalculoMargen || 'SOBRE_COSTO',
                metodosPagoConfigJson: JSON.stringify(listaMetodos),
                metodoPagoDefecto: defectoFinal
            };
            delete payload.metodosPagoConfig;

            const res = await fetch(`${API_URL}/Empresa/configuracion`, {
                method: 'PUT',
                headers: getAuthHeaders(),
                body: JSON.stringify(payload)
            });
            if (res.ok) {
                const data = await res.json().catch(() => null);
                if (data?.empresa) {
                    setEmpresaActiva(normalizarEmpresa(data.empresa));
                }
                alert("✅ Datos de la empresa actualizados correctamente.");
                await refrescarContextoContable();
            } else {
                const errTxt = await res.text().catch(() => '');
                alert(`❌ No fue posible actualizar la empresa. ${errTxt}`);
            }
        } catch (error) {
            console.error("Error al guardar empresa:", error);
            alert("Error de conexión al guardar datos de la empresa.");
        }
    };

    // Registrar NUEVA Empresa en la Base de Datos
    const crearNuevaEmpresa = async (e) => {
        e.preventDefault();
        const razonLimpia = String(nuevaEmpresa.razonSocial || '').trim();
        const rifLimpio = String(nuevaEmpresa.rif || '').trim().toUpperCase();
        if (!razonLimpia || !rifLimpio) {
            alert("⚠️ La Razón Social y el RIF son obligatorios.");
            return;
        }

        const toNullableDec = (v) => (v === '' || v === null || v === undefined ? null : Number(v));
        const listaMetodos = Array.isArray(nuevaEmpresa.metodosPagoConfig)
            ? nuevaEmpresa.metodosPagoConfig.map((m, idx) => ({ ...m, orden: idx + 1 }))
            : construirMetodosDesdeEmpresa(null);
        const activos = listaMetodos.filter((m) => m.activo);
        const defectoFinal = activos.some((m) => m.codigo === nuevaEmpresa.metodoPagoDefecto)
            ? nuevaEmpresa.metodoPagoDefecto
            : (activos[0]?.codigo || 'EFECTIVO_USD');

        const payload = {
            ...nuevaEmpresa,
            razonSocial: razonLimpia,
            rif: rifLimpio,
            numeroLicenciaLicores: String(nuevaEmpresa.numeroLicenciaLicores || '').trim() || null,
            margenPrecio1Defecto: toNullableDec(nuevaEmpresa.margenPrecio1Defecto),
            margenPrecio2Defecto: toNullableDec(nuevaEmpresa.margenPrecio2Defecto),
            margenPrecio3Defecto: toNullableDec(nuevaEmpresa.margenPrecio3Defecto),
            metodoCalculoMargen: nuevaEmpresa.metodoCalculoMargen || 'SOBRE_COSTO',
            metodosPagoConfigJson: JSON.stringify(listaMetodos),
            metodoPagoDefecto: defectoFinal
        };
        delete payload.metodosPagoConfig;

        try {
            const res = await fetch(`${API_URL}/Empresa`, {
                method: 'POST',
                headers: getAuthHeaders(),
                body: JSON.stringify(payload)
            });
            if (res.ok) {
                const creada = await res.json().catch(() => null);
                alert("✅ Nueva empresa registrada con éxito.");
                setNuevaEmpresa(crearEstadoInicialNuevaEmpresa());
                // Seleccionamos la nueva empresa para que el panel valide de inmediato
                // si posee plan de cuentas (recién creada, siempre estará vacía).
                if (creada?.id) localStorage.setItem('empresaActivaId', String(creada.id));
                await refrescarContextoContable();
                await validarPlanCuentas();
            } else {
                const rawTxt = await res.text().catch(() => '');
                let msgServidor = '';
                if (rawTxt) {
                    try {
                        const detalle = JSON.parse(rawTxt);
                        if (typeof detalle === 'string') {
                            msgServidor = detalle;
                        } else if (detalle?.message) {
                            msgServidor = detalle.message;
                        } else if (detalle?.errors && typeof detalle.errors === 'object') {
                            msgServidor = Object.entries(detalle.errors)
                                .flatMap(([k, v]) => (Array.isArray(v) ? v : [v]).map((m) => `${k}: ${m}`))
                                .join('\n');
                        } else if (detalle?.title) {
                            msgServidor = detalle.title;
                        }
                    } catch {
                        msgServidor = rawTxt;
                    }
                }
                alert(`❌ ${msgServidor || `Error al registrar la nueva empresa (HTTP ${res.status}).`}`);
            }
        } catch (error) {
            console.error("Error al crear empresa:", error);
            alert("Error de conexión al crear la empresa.");
        }
    };

    const guardarAjuste = async (clave, nuevoValor) => {
        const empId = Number(empresaActiva?.id ?? 0);
        if (!empId) return;
        try {
            const res = await fetch(`${API_URL}/Empresa/ajustes/${clave}?empresaId=${empId}`, {
                method: 'PUT',
                headers: getAuthHeaders(),
                body: JSON.stringify(nuevoValor)
            });
            if (res.ok) cargarAjustesSistemas(empId);
        } catch {
            alert("Error al actualizar ajuste técnico.");
        }
    };

    // Crear Nuevo Periodo (Padre o Hijo)
    const crearPeriodoFiscal = async (e) => {
        e.preventDefault();

        const anioInicioSeleccionado = Number(String(fechaInicio).slice(0, 4));
        if (anioApertura !== null && anioInicioSeleccionado < anioApertura) {
            alert(`⚠️ No se permiten periodos anteriores al inicio de operaciones (${anioApertura}).`);
            return;
        }
        // Coherencia de fechas (el backend vuelve a validar todo)
        if (fechaFin <= fechaInicio) {
            alert('⚠️ La fecha de fin debe ser posterior a la fecha de inicio.');
            return;
        }

        // Validar que el subperiodo mensual caiga dentro del rango del padre
        let anioFinalPayload = Number(anioFiscal);
        let nombreFinalPayload = nombrePeriodoCustom.trim();

        if (tipoNuevoPeriodo === 'Mensual') {
            const padre = periodosPadresDisponibles.find(
                p => String(p.id) === String(periodoPadreIdSeleccionado)
            );
            if (!padre) {
                alert('⚠️ Seleccione el ejercicio anual padre.');
                return;
            }
            const pIni = String(padre.fechaInicio).split('T')[0];
            const pFin = String(padre.fechaFin).split('T')[0];
            if (fechaInicio < pIni || fechaFin > pFin) {
                alert(`⚠️ El subperiodo (${formatearFechaIsoCorta(fechaInicio)} al ${formatearFechaIsoCorta(fechaFin)}) debe estar dentro del rango del ejercicio padre (${formatearFechaIsoCorta(pIni)} al ${formatearFechaIsoCorta(pFin)}).`);
                return;
            }
            const rango = calcularRangoMesEnPadre(padre, mesSubPeriodo);
            if (rango) {
                anioFinalPayload = rango.anioReal;
                if (!nombreFinalPayload) nombreFinalPayload = rango.nombreSugerido;
            }
        } else if (!nombreFinalPayload) {
            const iniAnio = String(fechaInicio).slice(0, 4);
            const finAnio = String(fechaFin).slice(0, 4);
            nombreFinalPayload = iniAnio !== finAnio
                ? `Ejercicio Fiscal ${iniAnio}-${finAnio}`
                : `Ejercicio Fiscal ${anioFiscal}`;
        }

        try {
            setGuardandoPeriodo(true);

            const payload = {
                empresaId: empresaActiva.id || 1,
                anio: anioFinalPayload,
                nombre: nombreFinalPayload,
                tipoPeriodo: tipoNuevoPeriodo,
                periodoPadreId: tipoNuevoPeriodo === 'Mensual' ? Number(periodoPadreIdSeleccionado) : null,
                mes: tipoNuevoPeriodo === 'Mensual' ? Number(mesSubPeriodo) : null,
                fechaInicio: `${fechaInicio}T00:00:00`,
                fechaFin: `${fechaFin}T23:59:59`,
                estado: 'Abierto',
                // Backend genera los subperiodos mensuales al crear el ejercicio anual
                generarSubperiodos: tipoNuevoPeriodo === 'Anual'
            };

            await contabilidadApi.crearPeriodo(payload);

            alert(`✅ Periodo ${tipoNuevoPeriodo.toLowerCase()} creado con éxito.`);
            setNombrePeriodoCustom('');
            await refrescarContextoContable(); 
        } catch (error) {
            console.error("Error creando periodo:", error);
            alert("Error al registrar el periodo contable.");
        } finally {
            setGuardandoPeriodo(false);
        }
    };

    // Validación estricta de movimientos contables antes de permitir edición de periodo[cite: 37, 41]
    const seleccionarParaEditarPeriodo = async (periodo) => {
        try {
            const { tieneMovimientos } = await contabilidadApi.verificarMovimientosPeriodo(periodo.id);
            
            if (tieneMovimientos) {
                alert(`⚠️ El periodo "${periodo.nombre || periodo.anio}" ya posee asientos contables registrados. Por integridad fiscal bajo normativa NIIF, no es posible modificar sus fechas ni estructura.`);
                return;
            }

            setPeriodoEdicion({
                ...periodo,
                fechaInicio: periodo.fechaInicio ? periodo.fechaInicio.split('T')[0] : '',
                fechaFin: periodo.fechaFin ? periodo.fechaFin.split('T')[0] : ''
            });
        } catch (error) {
            console.error("Error comprobando asientos:", error);
            alert("No se pudo verificar el estado operativo del periodo en la base de datos.");
        }
    };

    const guardarEdicionPeriodo = async (e) => {
        e.preventDefault();
        try {
            await contabilidadApi.modificarPeriodo(periodoEdicion.id, {
                ...periodoEdicion,
                fechaInicio: `${periodoEdicion.fechaInicio}T00:00:00`,
                fechaFin: `${periodoEdicion.fechaFin}T23:59:59`
            });

            alert("✅ Periodo modificado correctamente.");
            setPeriodoEdicion(null);
            await refrescarContextoContable();
        } catch (error) {
            console.error("Error modificando periodo:", error);
            alert("Error al guardar las modificaciones del periodo.");
        }
    };

    if (loading) return <div style={{ padding: '40px', color: '#e2e8f0', textAlign: 'center' }}>⏳ Cargando panel de control corporativo...</div>;

    return (
        <div style={{ padding: '24px', maxWidth: '1200px', margin: '0 auto', color: '#e2e8f0' }}>
            
            {/* =========================================================
                DASHBOARD MAESTRO: SELECTOR DE ENTORNO DE TRABAJO 
            ========================================================= */}
            <div style={{ background: '#0f172a', padding: '24px', borderRadius: '12px', border: '1px solid #3b82f6', marginBottom: '32px', boxShadow: '0 4px 15px rgba(0,0,0,0.3)' }}>
                <div style={{ marginBottom: '16px' }}>
                    <h2 style={{ margin: '0 0 8px 0', color: '#60a5fa', fontSize: '1.4rem' }}>🎛️ Panel de Control y Gobierno Global</h2>
                    <p style={{ margin: 0, color: '#94a3b8', fontSize: '0.9rem' }}>
                        Seleccione la entidad económica y el ejercicio fiscal activo. Toda la contabilidad de la aplicación operará bajo este contexto.
                    </p>
                </div>

                <div style={{ display: 'grid', gridTemplateColumns: 'repeat(auto-fit, minmax(300px, 1fr))', gap: '20px' }}>
                    <div>
                        <label style={{ display: 'block', marginBottom: '8px', fontSize: '0.85rem', color: '#cbd5e1', fontWeight: 'bold' }}>
                            🏢 Empresa / Entidad Activa
                        </label>
                        <select 
                            value={empresaActiva?.id || ''} 
                            onChange={(e) => seleccionarEmpresa(e.target.value)}
                            style={{ width: '100%', padding: '12px', borderRadius: '8px', background: '#1e293b', border: '1px solid #475569', color: '#fff', fontSize: '1rem' }}
                        >
                            {empresas.map((emp) => (
                                <option key={emp.id} value={emp.id}>
                                    🏢 {emp.nombre || emp.razonSocial} (RIF: {emp.rif || 'S/N'})
                                </option>
                            ))}
                        </select>
                    </div>

                    <div>
                        <label style={{ display: 'block', marginBottom: '8px', fontSize: '0.85rem', color: '#cbd5e1', fontWeight: 'bold' }}>
                            📅 Ejercicio Fiscal / Subperiodo Activo
                        </label>
                        <select 
                            value={periodoActivo?.id || ''} 
                            onChange={(e) => seleccionarPeriodo(e.target.value)}
                            style={{ width: '100%', padding: '12px', borderRadius: '8px', background: '#1e293b', border: '1px solid #475569', color: '#fff', fontSize: '1rem' }}
                        >
                            {listaPeriodosJerarquia.length === 0 ? (
                                <option value="">No hay periodos registrados para esta empresa</option>
                            ) : null}
                            {listaPeriodosJerarquia.map((p) => (
                                <option key={p.id} value={p.id} style={{ fontWeight: p.tipoPeriodo === 'Anual' ? 'bold' : 'normal' }}>
                                    {p.label} [{p.estado}]
                                </option>
                            ))}
                        </select>
                    </div>
                </div>
            </div>

            {/* =========================================================
                VALIDACIÓN DE PLAN DE CUENTAS DE LA EMPRESA ACTIVA
            ========================================================= */}
            {cargandoPlan ? (
                <div style={{ background: '#1e293b', padding: '14px 20px', borderRadius: '10px', border: '1px solid #334155', marginBottom: '32px', color: '#94a3b8', fontSize: '0.9rem' }}>
                    ⏳ Verificando el plan de cuentas de la empresa activa...
                </div>
            ) : errorPlan ? (
                <div role="alert" style={{ background: '#422006', padding: '14px 20px', borderRadius: '10px', border: '1px solid #f59e0b', marginBottom: '32px', color: '#fde68a', fontSize: '0.9rem' }}>
                    ⚠️ No fue posible verificar los planes de cuentas de todas las empresas disponibles, por lo que no se puede confirmar si hay planes para importar. {errorPlan}
                </div>
            ) : planVacio ? (
                <div style={{ background: '#422006', padding: '20px 24px', borderRadius: '12px', border: '1px solid #f59e0b', marginBottom: '32px' }}>
                    <h3 style={{ margin: '0 0 8px 0', color: '#fbbf24', fontSize: '1.05rem' }}>
                        ⚠️ La empresa «{empresaActiva.razonSocial || empresaActiva.nombre}» no tiene plan de cuentas
                    </h3>
                    <p style={{ margin: '0 0 14px 0', color: '#fde68a', fontSize: '0.85rem' }}>
                        Esta empresa fue recién creada o aún no registra cuentas contables. Para operar, cree las cuentas
                        manualmente en <strong>Contabilidad → Plan de Cuentas</strong> o importe el plan de cuentas
                        existente en otra empresa:
                    </p>

                    {empresasConPlan.length === 0 ? (
                        <p style={{ margin: 0, color: '#fcd34d', fontSize: '0.85rem' }}>
                            ℹ️ Ninguna otra empresa del sistema tiene plan de cuentas disponible para importar.
                        </p>
                    ) : controlesImportarPlan}
                </div>
            ) : (
                <>
                    <div style={{ background: '#052e16', padding: '10px 20px', borderRadius: '10px', border: '1px solid #16a34a', marginBottom: '32px', color: '#86efac', fontSize: '0.85rem' }}>
                        ✅ Plan de cuentas válido: la empresa <strong>{empresaActiva.razonSocial || empresaActiva.nombre}</strong> tiene <strong>{cuentasEmpresaActiva.length}</strong> cuenta(s) registradas.
                    </div>
                    {controlesImportarPlan}
                </>
            )}

            {/* =========================================================
                VALIDACIÓN DE CONCEPTOS OPERACIONALES (Dependen del Plan)
            ========================================================= */}
            {!planVacio && !tieneConceptos && !verificandoConceptos && (
                <div style={{ background: '#422006', padding: '20px 24px', borderRadius: '12px', border: '1px solid #f59e0b', marginBottom: '32px' }}>
                    <h3 style={{ margin: '0 0 8px 0', color: '#fbbf24', fontSize: '1.05rem' }}>
                        ⚠️ La empresa «{empresaActiva.razonSocial || empresaActiva.nombre}» no tiene Conceptos Operacionales
                    </h3>
                    <p style={{ margin: '0 0 14px 0', color: '#fde68a', fontSize: '0.85rem' }}>
                        Para que el motor de asientos automáticos funcione (ventas, compras, gastos y claves de SISTEMA),
                        debe configurarlos manualmente o clonarlos desde otra empresa que comparta el mismo plan de cuentas.
                    </p>

                    <div style={{ display: 'flex', gap: '10px', alignItems: 'flex-end', flexWrap: 'wrap' }}>
                        <div style={{ display: 'flex', flexDirection: 'column', gap: '6px', minWidth: '300px' }}>
                            <label style={{ color: '#fde68a', fontSize: '0.8rem', fontWeight: 'bold' }}>
                                📄 Empresa origen de los conceptos
                            </label>
                            <select
                                value={empresaOrigenPlanId}
                                onChange={(e) => setEmpresaOrigenPlanId(e.target.value)}
                                style={{ padding: '10px', borderRadius: '8px', background: '#0f172a', border: '1px solid #92400e', color: '#fff' }}
                            >
                                <option value="">Seleccione la empresa origen...</option>
                                {empresasConPlan.map(emp => (
                                    <option key={emp.id} value={emp.id}>
                                        🏢 {emp.razonSocial || emp.nombre} (RIF: {emp.rif || 'S/N'})
                                    </option>
                                ))}
                            </select>
                        </div>
                        <button
                            onClick={importarConceptosOperacionales}
                            disabled={importandoConceptos || !empresaOrigenPlanId}
                            style={{
                                padding: '10px 18px', background: importandoConceptos ? '#475569' : '#059669',
                                color: '#fff', border: 'none', borderRadius: '8px', cursor: importandoConceptos ? 'wait' : 'pointer',
                                fontWeight: 'bold', opacity: empresaOrigenPlanId ? 1 : 0.6
                            }}
                        >
                            {importandoConceptos ? '⏳ Clonando conceptos...' : '📥 Clonar Conceptos y Claves SISTEMA'}
                        </button>
                    </div>
                </div>
            )}

            {/* =========================================================
                SECCIONES DE GESTIÓN CORPORATIVA Y PERIODOS 
            ========================================================= */}
            <div style={{ display: 'grid', gridTemplateColumns: 'repeat(auto-fit, minmax(340px, 1fr))', gap: '24px' }}>
                
                {/* Sección 1A: Edición de Empresa Activa */}
                <div style={{ background: '#1e293b', padding: '20px', borderRadius: '10px', border: '1px solid #334155' }}>
                    <h3 style={{ margin: '0 0 12px 0', color: '#60a5fa', fontSize: '1.1rem' }}>🏢 Editar Empresa Seleccionada</h3>
                    <form onSubmit={guardarDatosEmpresa} style={{ display: 'flex', flexDirection: 'column', gap: '10px' }}>
                        <label style={{ fontSize: '0.8rem', color: '#94a3b8' }}>Razón Social:</label>
                        <input 
                            type="text" 
                            value={empresaEdit.razonSocial || ''} 
                            onChange={e => setEmpresaEdit({...empresaEdit, razonSocial: e.target.value})} 
                            style={{ padding: '8px', borderRadius: '6px', background: '#0f172a', border: '1px solid #334155', color: '#fff' }}
                        />
                        
                        <label style={{ fontSize: '0.8rem', color: '#94a3b8' }}>RIF:</label>
                        <input 
                            type="text" 
                            value={empresaEdit.rif || ''} 
                            onChange={e => setEmpresaEdit({...empresaEdit, rif: e.target.value})} 
                            style={{ padding: '8px', borderRadius: '6px', background: '#0f172a', border: '1px solid #334155', color: '#fff' }}
                        />
                        
                        <label style={{ fontSize: '0.8rem', color: '#94a3b8' }}>Dirección:</label>
                        <textarea
                            value={empresaEdit.direccion || ''}
                            onChange={e => setEmpresaEdit({...empresaEdit, direccion: e.target.value})}
                            style={{ padding: '8px', borderRadius: '6px', background: '#0f172a', border: '1px solid #334155', color: '#fff', minHeight: '50px' }}
                        />

                        {/* --- PERFIL DE ENTORNO (NIVEL 1 DE AISLAMIENTO) --- */}
                        <label style={{ fontSize: '0.8rem', color: '#94a3b8', marginTop: '6px' }}>Perfil de Entorno (módulos habilitados):</label>
                        <select
                            value={empresaEdit.tipoPerfil || 'CONTABLE'}
                            onChange={e => {
                                const perfil = e.target.value;
                                setEmpresaEdit({
                                    ...empresaEdit,
                                    tipoPerfil: perfil,
                                    habilitarCashea: perfil === 'ERP_CLINICA' ? true : (perfil === 'CONTABLE' ? false : empresaEdit.habilitarCashea),
                                    habilitarModuloLicores: perfil === 'ERP_COMERCIAL' ? empresaEdit.habilitarModuloLicores : false,
                                    numeroLicenciaLicores: perfil === 'ERP_COMERCIAL' ? empresaEdit.numeroLicenciaLicores : '',
                                    permitirFacturarSinStock: perfil === 'ERP_COMERCIAL' ? empresaEdit.permitirFacturarSinStock : false
                                });
                            }}
                            style={{ padding: '8px', borderRadius: '6px', background: '#0f172a', border: '1px solid #38bdf8', color: '#fff' }}
                        >
                            <option value="CONTABLE">📒 Contable (Contabilidad + IVA SENIAT + Sistema)</option>
                            <option value="ERP_CLINICA">🏥 ERP Clínica (POS Clínico + Médicos + Inventario + Fiscal)</option>
                            <option value="ERP_COMERCIAL">🏪 ERP Comercial / Servicios (POS + Inventario + Compras + Fiscal)</option>
                        </select>
                        <small style={{ color: '#94a3b8', fontSize: '0.7rem' }}>
                            CONTABLE mantiene la interfaz limpia para contadores externos. ERP_COMERCIAL habilita POS, Inventario y Facturación sin formularios médicos.
                        </small>

                        {empresaEdit.tipoPerfil === 'ERP_COMERCIAL' && (
                            <label style={{ display: 'flex', alignItems: 'center', gap: '8px', marginTop: '4px', padding: '8px', background: '#0f172a', borderRadius: '6px', border: '1px solid #6d28d9', fontSize: '0.8rem', color: '#ddd6fe', cursor: 'pointer' }}>
                                <input
                                    type="checkbox"
                                    checked={Boolean(empresaEdit.habilitarCashea)}
                                    onChange={e => setEmpresaEdit({ ...empresaEdit, habilitarCashea: e.target.checked })}
                                />
                                <span>🟣 Habilitar módulo Cashea / Cesión de Cartera en esta empresa</span>
                            </label>
                        )}

                        {empresaEdit.tipoPerfil === 'ERP_COMERCIAL' && (
                            <div style={{ display: 'flex', flexDirection: 'column', gap: '6px', marginTop: '4px', padding: '10px', background: '#0f172a', borderRadius: '6px', border: '1px solid #d97706' }}>
                                <label style={{ display: 'flex', alignItems: 'center', gap: '8px', fontSize: '0.8rem', color: '#fde68a', cursor: 'pointer', fontWeight: 'bold' }}>
                                    <input
                                        type="checkbox"
                                        checked={Boolean(empresaEdit.habilitarModuloLicores)}
                                        onChange={e => setEmpresaEdit({ ...empresaEdit, habilitarModuloLicores: e.target.checked })}
                                    />
                                    <span>🍾 Módulo Especializado de Licores / Bodegón</span>
                                </label>
                                {empresaEdit.habilitarModuloLicores && (
                                    <div>
                                        <label style={{ fontSize: '0.74rem', color: '#fcd34d' }}>N° Licencia de Expendio de Licores:</label>
                                        <input
                                            type="text"
                                            maxLength={50}
                                            placeholder="Ej. LIC-EXP-2026-0045"
                                            value={empresaEdit.numeroLicenciaLicores || ''}
                                            onChange={e => setEmpresaEdit({ ...empresaEdit, numeroLicenciaLicores: e.target.value })}
                                            style={{ width: '100%', padding: '7px', borderRadius: '6px', background: '#1e293b', border: '1px solid #475569', color: '#fff', fontSize: '0.82rem', marginTop: '3px', boxSizing: 'border-box' }}
                                        />
                                    </div>
                                )}
                            </div>
                        )}

                        {empresaEdit.tipoPerfil === 'ERP_COMERCIAL' && (
                            <div style={{ display: 'flex', flexDirection: 'column', gap: '4px', marginTop: '4px', padding: '10px', background: '#451a03', borderRadius: '6px', border: '1px solid #f59e0b' }}>
                                <label style={{ display: 'flex', alignItems: 'center', gap: '8px', fontSize: '0.8rem', color: '#fde68a', cursor: 'pointer', fontWeight: 'bold' }}>
                                    <input
                                        type="checkbox"
                                        checked={Boolean(empresaEdit.permitirFacturarSinStock)}
                                        onChange={e => setEmpresaEdit({ ...empresaEdit, permitirFacturarSinStock: e.target.checked })}
                                    />
                                    <span>⚠️ Permitir facturar sin cantidades en stock (Temporal / Inventario en curso)</span>
                                </label>
                                <small style={{ color: '#fcd34d', fontSize: '0.72rem', lineHeight: 1.35 }}>
                                    Habilítelo únicamente mientras levanta el inventario físico. Permite facturar aunque el producto tenga stock en 0 o insuficiente (generando stock negativo temporal); desactívelo al culminar la toma física.
                                </small>
                            </div>
                        )}

                        <label style={{ fontSize: '0.8rem', color: '#94a3b8', marginTop: '6px' }}>Formato de Emisión Fiscal:</label>
                        <select
                            value={empresaEdit.formatoEmision || 'FORMA_LIBRE'}
                            onChange={e => setEmpresaEdit({...empresaEdit, formatoEmision: e.target.value})}
                            style={{ padding: '8px', borderRadius: '6px', background: '#0f172a', border: '1px solid #38bdf8', color: '#fff' }}
                        >
                            <option value="FORMA_LIBRE">🧾 Forma Libre Preimpresa (Art. 33 PA 0071)</option>
                            <option value="DIGITAL">💻 Facturación Digital / Imprenta Digital</option>
                            <option value="MAQUINA_FISCAL">🖨️ Máquina Fiscal (Corte X / Corte Z)</option>
                            {empresaEdit.tipoPerfil === 'ERP_COMERCIAL' && (
                                <option value="TICKET_NO_FISCAL">🧾 Control Interno / No Fiscal (Ticket 80 mm o Nota de Entrega Carta)</option>
                            )}
                        </select>
                        {empresaEdit.tipoPerfil === 'ERP_COMERCIAL' && empresaEdit.formatoEmision === 'TICKET_NO_FISCAL' && (
                            <>
                                <div style={{ fontSize: '0.74rem', color: '#fde68a', background: '#451a03', border: '1px solid #d97706', borderRadius: '6px', padding: '7px 10px', marginTop: '2px' }}>
                                    ⚠️ Las ventas descuentan inventario y cuadran caja, pero <b>NO</b> se emiten en la impresora fiscal ni se incluyen en el Libro de Ventas SENIAT. (Sus parámetros guardados de HKA80 se conservan intactos si decide activar Máquina Fiscal más adelante).
                                </div>
                                <label style={{ fontSize: '0.8rem', color: '#93c5fd', marginTop: '6px' }}>Formato de Papel Predeterminado (Control Interno):</label>
                                <select
                                    value={empresaEdit.formatoPapelNoFiscal || '80MM'}
                                    onChange={e => setEmpresaEdit({ ...empresaEdit, formatoPapelNoFiscal: e.target.value })}
                                    style={{ padding: '8px', borderRadius: '6px', background: '#0f172a', border: '1px solid #d97706', color: '#fff' }}
                                >
                                    <option value="80MM">🧾 Ticket Térmico (80 mm)</option>
                                    <option value="CARTA">📄 Nota de Entrega — Hoja Blanca Tamaño Carta</option>
                                </select>
                                <small style={{ color: '#94a3b8', fontSize: '0.7rem' }}>
                                    Define la salida automática al cobrar en POS Comercial. Cada caja/PC también puede ajustarlo localmente y descargar PDF o reimprimir en ambos formatos.
                                </small>
                            </>
                        )}

                        {/* --- CLASIFICACIÓN FISCAL SENIAT --- */}
                        <label style={{ fontSize: '0.8rem', color: '#94a3b8', marginTop: '6px' }}>Calificación Fiscal SENIAT:</label>
                        <select
                            value={empresaEdit.tipoContribuyente || 'Ordinario'}
                            onChange={e => {
                                const tipo = e.target.value;
                                setEmpresaEdit({
                                    ...empresaEdit,
                                    tipoContribuyente: tipo,
                                    // Si es Especial, por defecto retiene 75%. Si es Ordinario/Formal, 0.
                                    tasaRetencionIvaDefecto: tipo === 'Especial' ? 75 : 0
                                });
                            }}
                            style={{ padding: '8px', borderRadius: '6px', background: '#0f172a', border: '1px solid #334155', color: '#fff' }}
                        >
                            <option value="Ordinario">Contribuyente Ordinario</option>
                            <option value="Especial">Sujeto Pasivo Especial (Agente de Retención)</option>
                            <option value="Formal">Contribuyente Formal (Solo exentos)</option>
                        </select>

                        {empresaEdit.tipoContribuyente === 'Especial' && (
                            <>
                                <label style={{ fontSize: '0.8rem', color: '#fbbf24', marginTop: '6px' }}>% Retención IVA por Defecto:</label>
                                <select
                                    value={Number(empresaEdit.tasaRetencionIvaDefecto) || 75}
                                    onChange={e => setEmpresaEdit({...empresaEdit, tasaRetencionIvaDefecto: Number(e.target.value)})}
                                    style={{ padding: '8px', borderRadius: '6px', background: '#0f172a', border: '1px solid #f59e0b', color: '#fff' }}
                                >
                                    <option value={75}>75% (Regla general — Prov. SNAT/2025/000054)</option>
                                    <option value={100}>100% (Omisiones de deberes formales del proveedor)</option>
                                </select>
                                <small style={{ color: '#94a3b8', fontSize: '0.7rem' }}>
                                    Como Agente de Retención, el sistema aplicará esta tasa en las compras gravadas.
                                </small>
                            </>
                        )}

                        <label style={{ fontSize: '0.8rem', color: '#93c5fd', marginTop: '8px' }}>Momento de Retención ISLR por defecto (Art. 1 Dec. 1.808):</label>
                        <select
                            value={empresaEdit.momentoRetencionIslrDefecto || 'ABONO_EN_CUENTA'}
                            onChange={e => setEmpresaEdit({ ...empresaEdit, momentoRetencionIslrDefecto: e.target.value })}
                            style={{ padding: '8px', borderRadius: '6px', background: '#0f172a', border: '1px solid #334155', color: '#fff' }}
                        >
                            <option value="ABONO_EN_CUENTA">Al causar / registrar factura (Abono en cuenta — Recomendado)</option>
                            <option value="AL_PAGAR">Al pagar en Cuentas por Pagar (Hecho generador = pago)</option>
                        </select>

                        <label style={{ display: 'flex', alignItems: 'center', gap: '8px', marginTop: '6px', fontSize: '0.78rem', color: '#cbd5e1', cursor: 'pointer' }}>
                            <input
                                type="checkbox"
                                checked={Boolean(empresaEdit.incluirFechaOperacionXml)}
                                onChange={e => setEmpresaEdit({ ...empresaEdit, incluirFechaOperacionXml: e.target.checked })}
                            />
                            Incluir &lt;FechaOperacion&gt; en XML ISLR SENIAT (desactivado = esquema estándar de 6 nodos XSD v2.3)
                        </label>

                        {(empresaEdit.tipoPerfil === 'ERP_COMERCIAL' || empresaEdit.tipoPerfil === 'ERP_CLINICA') && (
                            <div style={{ marginTop: '10px', padding: '12px', background: '#0f172a', borderRadius: '8px', border: '1px solid #0284c7', display: 'flex', flexDirection: 'column', gap: '8px' }}>
                                <div style={{ fontSize: '0.84rem', fontWeight: 'bold', color: '#38bdf8' }}>
                                    💹 Reglas de Márgenes Sugeridos (P1 / P2 / P3)
                                </div>
                                <div style={{ display: 'grid', gridTemplateColumns: '1fr 1fr 1fr', gap: '8px' }}>
                                    <div>
                                        <label style={{ fontSize: '0.72rem', color: '#94a3b8' }}>% Precio 1</label>
                                        <input
                                            type="number"
                                            step="0.01"
                                            min="0"
                                            placeholder="Ej. 10"
                                            value={empresaEdit.margenPrecio1Defecto ?? ''}
                                            onChange={e => setEmpresaEdit({ ...empresaEdit, margenPrecio1Defecto: e.target.value })}
                                            style={{ width: '100%', padding: '6px', borderRadius: '6px', background: '#1e293b', border: '1px solid #475569', color: '#fff', fontSize: '0.82rem', boxSizing: 'border-box' }}
                                        />
                                    </div>
                                    <div>
                                        <label style={{ fontSize: '0.72rem', color: '#94a3b8' }}>% Precio 2</label>
                                        <input
                                            type="number"
                                            step="0.01"
                                            min="0"
                                            placeholder="Ej. 6"
                                            value={empresaEdit.margenPrecio2Defecto ?? ''}
                                            onChange={e => setEmpresaEdit({ ...empresaEdit, margenPrecio2Defecto: e.target.value })}
                                            style={{ width: '100%', padding: '6px', borderRadius: '6px', background: '#1e293b', border: '1px solid #475569', color: '#fff', fontSize: '0.82rem', boxSizing: 'border-box' }}
                                        />
                                    </div>
                                    <div>
                                        <label style={{ fontSize: '0.72rem', color: '#94a3b8' }}>% Precio 3</label>
                                        <input
                                            type="number"
                                            step="0.01"
                                            min="0"
                                            placeholder="Ej. 15"
                                            value={empresaEdit.margenPrecio3Defecto ?? ''}
                                            onChange={e => setEmpresaEdit({ ...empresaEdit, margenPrecio3Defecto: e.target.value })}
                                            style={{ width: '100%', padding: '6px', borderRadius: '6px', background: '#1e293b', border: '1px solid #475569', color: '#fff', fontSize: '0.82rem', boxSizing: 'border-box' }}
                                        />
                                    </div>
                                </div>
                                <div>
                                    <label style={{ fontSize: '0.72rem', color: '#94a3b8' }}>Fórmula de Cálculo:</label>
                                    <select
                                        value={empresaEdit.metodoCalculoMargen || 'SOBRE_COSTO'}
                                        onChange={e => setEmpresaEdit({ ...empresaEdit, metodoCalculoMargen: e.target.value })}
                                        style={{ width: '100%', padding: '6px', borderRadius: '6px', background: '#1e293b', border: '1px solid #475569', color: '#fff', fontSize: '0.8rem', marginTop: '2px' }}
                                    >
                                        <option value="SOBRE_COSTO">Sobre el Costo: Costo × (1 + % / 100)</option>
                                        <option value="MARGEN_VENTA">Margen sobre Venta: Costo / (1 - % / 100)</option>
                                    </select>
                                </div>
                                <div style={{ fontSize: '0.74rem', color: '#6ee7b7', background: '#052e16', padding: '6px 9px', borderRadius: '6px', border: '1px solid #10b981' }}>
                                    Ejemplo Costo $10,00 →{' '}
                                    P1: <b>{(() => { const p = calcularPrecioDesdeCosto(10, 1, empresaEdit.margenPrecio1Defecto, empresaEdit.metodoCalculoMargen); return p != null ? `$${fmt2(p)}` : 'Sin regla'; })()}</b> ·{' '}
                                    P2: <b>{(() => { const p = calcularPrecioDesdeCosto(10, 1, empresaEdit.margenPrecio2Defecto, empresaEdit.metodoCalculoMargen); return p != null ? `$${fmt2(p)}` : 'Sin regla'; })()}</b> ·{' '}
                                    P3: <b>{(() => { const p = calcularPrecioDesdeCosto(10, 1, empresaEdit.margenPrecio3Defecto, empresaEdit.metodoCalculoMargen); return p != null ? `$${fmt2(p)}` : 'Sin regla'; })()}</b> (Base sin IVA)
                                </div>
                            </div>
                        )}

                        {(empresaEdit.tipoPerfil === 'ERP_COMERCIAL' || empresaEdit.tipoPerfil === 'ERP_CLINICA') && (
                            <div style={{ marginTop: '10px', padding: '12px', background: '#0f172a', borderRadius: '8px', border: '1px solid #10b981', display: 'flex', flexDirection: 'column', gap: '8px' }}>
                                <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', flexWrap: 'wrap', gap: '6px' }}>
                                    <span style={{ fontSize: '0.84rem', fontWeight: 'bold', color: '#34d399' }}>💳 Métodos de Pago en Caja (POS)</span>
                                    <button
                                        type="button"
                                        onClick={() => setEmpresaEdit({
                                            ...empresaEdit,
                                            metodosPagoConfig: construirMetodosDesdeEmpresa(null),
                                            metodoPagoDefecto: 'EFECTIVO_USD'
                                        })}
                                        style={{ background: '#334155', color: '#e2e8f0', border: 'none', borderRadius: '5px', padding: '4px 8px', cursor: 'pointer', fontSize: '0.72rem', fontWeight: 'bold' }}
                                    >
                                        ↺ Restaurar métodos por defecto
                                    </button>
                                </div>

                                <div>
                                    <label style={{ fontSize: '0.72rem', color: '#fcd34d', fontWeight: 'bold' }}>⭐ Primera opción / Método predeterminado para cajeros:</label>
                                    <select
                                        value={empresaEdit.metodoPagoDefecto || 'EFECTIVO_USD'}
                                        onChange={e => setEmpresaEdit({ ...empresaEdit, metodoPagoDefecto: e.target.value })}
                                        style={{ width: '100%', padding: '6px', borderRadius: '6px', background: '#1e293b', border: '1px solid #f59e0b', color: '#fff', fontSize: '0.8rem', marginTop: '3px' }}
                                    >
                                        {(empresaEdit.metodosPagoConfig || []).filter(m => m.activo).map(m => (
                                            <option key={m.codigo} value={m.codigo}>{m.label} ({m.moneda})</option>
                                        ))}
                                    </select>
                                </div>

                                <div style={{ display: 'flex', flexDirection: 'column', gap: '5px' }}>
                                    {(empresaEdit.metodosPagoConfig || []).map((m, idx, arrMet) => (
                                        <div key={m.codigo} style={{ display: 'grid', gridTemplateColumns: '24px 1fr auto auto auto', gap: '6px', alignItems: 'center', background: '#1e293b', padding: '5px 8px', borderRadius: '6px', fontSize: '0.75rem' }}>
                                            <input
                                                type="checkbox"
                                                checked={Boolean(m.activo)}
                                                onChange={e => {
                                                    const nuevoActivo = e.target.checked;
                                                    if (!nuevoActivo && arrMet.filter(x => x.activo).length <= 1) {
                                                        alert('Debe quedar al menos un método de pago activo.');
                                                        return;
                                                    }
                                                    const nextLista = arrMet.map((x, i) => (i === idx ? { ...x, activo: nuevoActivo } : x));
                                                    const activos = nextLista.filter(x => x.activo);
                                                    const defNext = activos.some(x => x.codigo === empresaEdit.metodoPagoDefecto)
                                                        ? empresaEdit.metodoPagoDefecto
                                                        : activos[0].codigo;
                                                    setEmpresaEdit({ ...empresaEdit, metodosPagoConfig: nextLista, metodoPagoDefecto: defNext });
                                                }}
                                            />
                                            <input
                                                value={m.label}
                                                maxLength={40}
                                                onChange={e => {
                                                    const val = e.target.value;
                                                    setEmpresaEdit({
                                                        ...empresaEdit,
                                                        metodosPagoConfig: arrMet.map((x, i) => (i === idx ? { ...x, label: val } : x))
                                                    });
                                                }}
                                                style={{ background: '#0f172a', color: '#f8fafc', border: '1px solid #334155', borderRadius: '4px', padding: '3px 6px', fontSize: '0.75rem' }}
                                            />
                                            <span style={{ color: m.moneda === 'USD' ? '#34d399' : '#60a5fa', fontWeight: 'bold', fontSize: '0.7rem' }}>
                                                {m.moneda}{m.requiereBanco ? '·Bco' : ''}{m.requiereRef ? '·Ref' : ''}
                                            </span>
                                            <div style={{ display: 'flex', gap: '2px' }}>
                                                <button
                                                    type="button"
                                                    disabled={idx === 0}
                                                    onClick={() => {
                                                        const copia = [...arrMet];
                                                        [copia[idx - 1], copia[idx]] = [copia[idx], copia[idx - 1]];
                                                        setEmpresaEdit({ ...empresaEdit, metodosPagoConfig: copia.map((x, k) => ({ ...x, orden: k + 1 })) });
                                                    }}
                                                    style={{ background: '#334155', color: '#fff', border: 'none', borderRadius: '4px', padding: '2px 5px', cursor: idx === 0 ? 'default' : 'pointer', opacity: idx === 0 ? 0.35 : 1 }}
                                                >↑</button>
                                                <button
                                                    type="button"
                                                    disabled={idx === arrMet.length - 1}
                                                    onClick={() => {
                                                        const copia = [...arrMet];
                                                        [copia[idx + 1], copia[idx]] = [copia[idx], copia[idx + 1]];
                                                        setEmpresaEdit({ ...empresaEdit, metodosPagoConfig: copia.map((x, k) => ({ ...x, orden: k + 1 })) });
                                                    }}
                                                    style={{ background: '#334155', color: '#fff', border: 'none', borderRadius: '4px', padding: '2px 5px', cursor: idx === arrMet.length - 1 ? 'default' : 'pointer', opacity: idx === arrMet.length - 1 ? 0.35 : 1 }}
                                                >↓</button>
                                            </div>
                                            <label style={{ display: 'flex', alignItems: 'center', gap: '3px', cursor: m.activo ? 'pointer' : 'not-allowed', opacity: m.activo ? 1 : 0.4 }}>
                                                <input
                                                    type="radio"
                                                    name="metodoDefectoRadio"
                                                    disabled={!m.activo}
                                                    checked={empresaEdit.metodoPagoDefecto === m.codigo}
                                                    onChange={() => setEmpresaEdit({ ...empresaEdit, metodoPagoDefecto: m.codigo })}
                                                />
                                                <span>⭐</span>
                                            </label>
                                        </div>
                                    ))}
                                </div>
                            </div>
                        )}

                        <button type="submit" style={{ marginTop: '8px', padding: '8px', background: '#2563eb', color: 'white', border: 'none', borderRadius: '6px', cursor: 'pointer', fontWeight: 'bold' }}>
                            💾 Actualizar Empresa Activa
                        </button>
                    </form>

                    {/* Sección 1A-MaquinaFiscal: Configuración Máquina Fiscal (Tyted.FiscalAgent / HKA80) */}
                    {empresaEdit.formatoEmision === 'MAQUINA_FISCAL' && (
                        <div style={{ borderTop: '1px solid #334155', marginTop: '18px', paddingTop: '14px' }}>
                            <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', marginBottom: '8px', gap: '8px', flexWrap: 'wrap' }}>
                                <div>
                                    <h4 style={{ margin: 0, color: '#60a5fa', fontSize: '0.95rem' }}>🖨️ Configuración Máquina Fiscal (HKA80)</h4>
                                    <small style={{ color: estacionLocalInfo?.modoPc === 'CAJA_FISCAL' ? '#34d399' : '#94a3b8', fontSize: '0.73rem' }}>
                                        {estacionLocalInfo?.modoPc === 'CAJA_FISCAL'
                                            ? `🟢 Esta PC: Caja Fiscal "${estacionLocalInfo.nombreCaja || 'POS'}" (${estacionLocalInfo.puertoCom || 'COM'})`
                                            : '💻 Esta PC: Modo Oficina (sin impresora local)'}
                                    </small>
                                </div>
                                <div style={{ display: 'flex', gap: '6px', flexWrap: 'wrap' }}>
                                    <button
                                        type="button"
                                        onClick={() => setMostrarAsistenteCaja(true)}
                                        style={{ background: '#2563eb', color: '#fff', border: 'none', borderRadius: '6px', padding: '6px 12px', cursor: 'pointer', fontWeight: 'bold', fontSize: '0.78rem' }}
                                    >
                                        🖥️ Configurar Estación de Caja POS
                                    </button>
                                    <button
                                        type="button"
                                        disabled={probandoHka80}
                                        onClick={async () => {
                                            setProbandoHka80(true);
                                            setErrorHka80('');
                                            setEstadoHka80(null);
                                            try {
                                                const est = await FiscalAgentClient.obtenerEstado({
                                                    urlAgente: empresaEdit.urlAgenteFiscal,
                                                    apiKey: empresaEdit.apiKeyAgenteFiscal
                                                });
                                                setEstadoHka80(est);
                                            } catch (err) {
                                                setErrorHka80(err?.message || 'Sin conexión con Tyted.FiscalAgent.');
                                            } finally {
                                                setProbandoHka80(false);
                                            }
                                        }}
                                        style={{ background: '#059669', color: '#fff', border: 'none', borderRadius: '6px', padding: '6px 12px', cursor: 'pointer', fontWeight: 'bold', fontSize: '0.78rem' }}
                                    >
                                        {probandoHka80 ? '⏳ Probando…' : '🔌 Probar Conexión HKA80'}
                                    </button>
                                </div>
                            </div>

                            <div style={{ display: 'grid', gridTemplateColumns: '1fr 1fr', gap: '8px', background: '#0f172a', padding: '12px', borderRadius: '8px', border: '1px solid #1e3a8a' }}>
                                <div>
                                    <label style={{ fontSize: '0.72rem', color: '#94a3b8' }}>URL Agente Local:</label>
                                    <input
                                        value={empresaEdit.urlAgenteFiscal || ''}
                                        onChange={e => setEmpresaEdit({ ...empresaEdit, urlAgenteFiscal: e.target.value })}
                                        placeholder="http://localhost:5180"
                                        style={{ width: '100%', padding: '6px', borderRadius: '6px', background: '#1e293b', border: '1px solid #334155', color: '#fff', fontSize: '0.82rem', boxSizing: 'border-box' }}
                                    />
                                </div>
                                <div>
                                    <label style={{ fontSize: '0.72rem', color: '#94a3b8' }}>API Key Local (X-Fiscal-Key):</label>
                                    <input
                                        type="password"
                                        value={empresaEdit.apiKeyAgenteFiscal || ''}
                                        onChange={e => setEmpresaEdit({ ...empresaEdit, apiKeyAgenteFiscal: e.target.value })}
                                        placeholder="Opcional"
                                        style={{ width: '100%', padding: '6px', borderRadius: '6px', background: '#1e293b', border: '1px solid #334155', color: '#fff', fontSize: '0.82rem', boxSizing: 'border-box' }}
                                    />
                                </div>
                                <div>
                                    <label style={{ fontSize: '0.72rem', color: '#94a3b8' }}>Serial Registrado (ej. Z7C7016811):</label>
                                    <input
                                        value={empresaEdit.serialMaquinaFiscal || ''}
                                        onChange={e => setEmpresaEdit({ ...empresaEdit, serialMaquinaFiscal: e.target.value.toUpperCase() })}
                                        placeholder="Z7C7016811"
                                        style={{ width: '100%', padding: '6px', borderRadius: '6px', background: '#1e293b', border: '1px solid #334155', color: '#fff', fontSize: '0.82rem', boxSizing: 'border-box' }}
                                    />
                                </div>
                                <div>
                                    <label style={{ fontSize: '0.72rem', color: '#94a3b8' }}>Puerto COM:</label>
                                    <input
                                        value={empresaEdit.puertoComFiscal || 'COM3'}
                                        onChange={e => setEmpresaEdit({ ...empresaEdit, puertoComFiscal: e.target.value.toUpperCase() })}
                                        placeholder="COM3"
                                        style={{ width: '100%', padding: '6px', borderRadius: '6px', background: '#1e293b', border: '1px solid #334155', color: '#fff', fontSize: '0.82rem', boxSizing: 'border-box' }}
                                    />
                                </div>

                                <div style={{ gridColumn: '1 / -1' }}>
                                    <label style={{ fontSize: '0.72rem', color: '#94a3b8', display: 'block', marginBottom: '4px' }}>
                                        Mapeo de Medios de Pago (01 Efectivo Bs, 03 Débito, 04 Crédito, 05 Biopago, 06 Crédito CxC, 09 Transf./PM, 11 Cashea, 20 Efectivo USD (*), 21 Zelle (*) — Bloqueado 07 para divisas IGTF):
                                    </label>
                                    <textarea
                                        rows={4}
                                        value={empresaEdit.mapaMediosPagoFiscalJson || ''}
                                        onChange={e => setEmpresaEdit({ ...empresaEdit, mapaMediosPagoFiscalJson: e.target.value })}
                                        style={{ width: '100%', padding: '6px', borderRadius: '6px', background: '#1e293b', border: '1px solid #334155', color: '#cbd5e1', fontSize: '0.75rem', fontFamily: 'monospace', boxSizing: 'border-box' }}
                                    />
                                </div>

                                {errorHka80 && (
                                    <div style={{ gridColumn: '1 / -1', background: '#450a0a', border: '1px solid #ef4444', borderRadius: '6px', padding: '8px', fontSize: '0.78rem', color: '#fecaca' }}>
                                        🔴 {errorHka80}
                                    </div>
                                )}
                                {estadoHka80 && (
                                    <div style={{ gridColumn: '1 / -1', background: '#052e16', border: '1px solid #10b981', borderRadius: '6px', padding: '10px', fontSize: '0.78rem', color: '#a7f3d0', display: 'grid', gridTemplateColumns: 'repeat(auto-fit, minmax(140px, 1fr))', gap: '6px' }}>
                                        <div><b>RIF:</b> {estadoHka80.s1?.rif || '—'}</div>
                                        <div><b>Serial:</b> {estadoHka80.s1?.serial || '—'}</div>
                                        <div><b>Últ. Factura:</b> {estadoHka80.s1?.ultimaFactura || '—'}</div>
                                        <div><b>Último Z:</b> {estadoHka80.s1?.ultimoZ ?? '—'}</div>
                                        <div style={{ gridColumn: '1 / -1' }}>
                                            <b>Estado ENQ:</b> {estadoHka80.enq?.descripcionEstado || '—'} · <b>Error/Papel/Tapa:</b> {estadoHka80.enq?.descripcionError || 'OK'}
                                            {estadoHka80.dryRun && <span style={{ marginLeft: '8px', color: '#fbbf24' }}>(Modo DryRun)</span>}
                                        </div>
                                    </div>
                                )}
                            </div>
                        </div>
                    )}

                    {/* Sección 1A-Digital: Configuración Segura de Imprenta Digital (TFHKA v2.3) */}
                    {empresaEdit.formatoEmision === 'DIGITAL' && (
                        <div style={{ borderTop: '1px solid #334155', marginTop: '18px', paddingTop: '14px' }}>
                            <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', marginBottom: '8px' }}>
                                <h4 style={{ margin: 0, color: '#34d399', fontSize: '0.95rem' }}>💻 Imprenta Digital (TFHKA Venezuela v2.3)</h4>
                                {imprentaCfg.ultimoEstadoConexion && (
                                    <span style={{
                                        fontSize: '0.7rem', padding: '2px 8px', borderRadius: '999px', fontWeight: 'bold',
                                        background: imprentaCfg.ultimoEstadoConexion === 'CONECTADO' ? 'rgba(16,185,129,0.2)' : 'rgba(239,68,68,0.2)',
                                        color: imprentaCfg.ultimoEstadoConexion === 'CONECTADO' ? '#34d399' : '#fca5a5'
                                    }}>
                                        {imprentaCfg.ultimoEstadoConexion}
                                    </span>
                                )}
                            </div>

                            {cargandoImprenta ? (
                                <div style={{ fontSize: '0.8rem', color: '#94a3b8' }}>Cargando configuración digital…</div>
                            ) : (
                                <form onSubmit={guardarConfigImprentaDigital} style={{ display: 'flex', flexDirection: 'column', gap: '8px', background: '#0f172a', padding: '12px', borderRadius: '8px', border: '1px solid #1e3a8a' }}>
                                    <div style={{ display: 'grid', gridTemplateColumns: '1fr 1fr', gap: '8px' }}>
                                        <div>
                                            <label style={{ fontSize: '0.72rem', color: '#94a3b8' }}>Proveedor:</label>
                                            <select value={imprentaCfg.proveedor} onChange={e => setImprentaCfg({ ...imprentaCfg, proveedor: e.target.value })} style={{ width: '100%', padding: '6px', borderRadius: '6px', background: '#1e293b', border: '1px solid #334155', color: '#fff', fontSize: '0.82rem' }}>
                                                <option value="TFHKA">The Factory HKA (v2.3)</option>
                                            </select>
                                        </div>
                                        <div>
                                            <label style={{ fontSize: '0.72rem', color: '#94a3b8' }}>Ambiente:</label>
                                            <select value={imprentaCfg.ambiente} onChange={e => setImprentaCfg({ ...imprentaCfg, ambiente: e.target.value })} style={{ width: '100%', padding: '6px', borderRadius: '6px', background: '#1e293b', border: '1px solid #334155', color: '#fff', fontSize: '0.82rem' }}>
                                                <option value="DEMO">🧪 DEMO (Certificación)</option>
                                                <option value="PRODUCCION">🚀 PRODUCCIÓN</option>
                                            </select>
                                        </div>
                                    </div>

                                    <div style={{ display: 'grid', gridTemplateColumns: '1fr 1fr', gap: '8px' }}>
                                        <div>
                                            <label style={{ fontSize: '0.72rem', color: '#94a3b8' }}>Usuario API TFHKA:</label>
                                            <input value={imprentaCfg.usuarioApi} onChange={e => setImprentaCfg({ ...imprentaCfg, usuarioApi: e.target.value })} placeholder="usuario@empresa.com" style={{ width: '100%', padding: '6px', borderRadius: '6px', background: '#1e293b', border: '1px solid #334155', color: '#fff', fontSize: '0.82rem', boxSizing: 'border-box' }} />
                                        </div>
                                        <div>
                                            <label style={{ fontSize: '0.72rem', color: '#94a3b8' }}>
                                                Clave API {imprentaCfg.tieneClaveConfigurada ? '🔐 (guardada)' : '*'}:
                                            </label>
                                            <input type="password" value={imprentaCfg.claveApi} onChange={e => setImprentaCfg({ ...imprentaCfg, claveApi: e.target.value })} placeholder={imprentaCfg.tieneClaveConfigurada ? 'Dejar vacío para conservar' : 'Contraseña API'} style={{ width: '100%', padding: '6px', borderRadius: '6px', background: '#1e293b', border: '1px solid #334155', color: '#fff', fontSize: '0.82rem', boxSizing: 'border-box' }} />
                                        </div>
                                    </div>

                                    <div style={{ display: 'grid', gridTemplateColumns: '1fr 1fr 1fr', gap: '8px' }}>
                                        <div>
                                            <label style={{ fontSize: '0.72rem', color: '#94a3b8' }}>Serie (vacío = central):</label>
                                            <input value={imprentaCfg.serie} onChange={e => setImprentaCfg({ ...imprentaCfg, serie: e.target.value })} placeholder="Ej. A o vacío" style={{ width: '100%', padding: '6px', borderRadius: '6px', background: '#1e293b', border: '1px solid #334155', color: '#fff', fontSize: '0.82rem', boxSizing: 'border-box' }} />
                                        </div>
                                        <div>
                                            <label style={{ fontSize: '0.72rem', color: '#94a3b8' }}>Sucursal (máx 6):</label>
                                            <input maxLength={6} value={imprentaCfg.sucursal} onChange={e => setImprentaCfg({ ...imprentaCfg, sucursal: e.target.value })} placeholder="0001" style={{ width: '100%', padding: '6px', borderRadius: '6px', background: '#1e293b', border: '1px solid #334155', color: '#fff', fontSize: '0.82rem', boxSizing: 'border-box' }} />
                                        </div>
                                        <div>
                                            <label style={{ fontSize: '0.72rem', color: '#94a3b8' }}>Moneda Fiscal:</label>
                                            <select value={imprentaCfg.codigoMonedaFiscal} onChange={e => setImprentaCfg({ ...imprentaCfg, codigoMonedaFiscal: e.target.value })} style={{ width: '100%', padding: '6px', borderRadius: '6px', background: '#1e293b', border: '1px solid #334155', color: '#fff', fontSize: '0.82rem' }}>
                                                <option value="VES">VES</option>
                                                <option value="VED">VED</option>
                                                <option value="BsD">BsD</option>
                                            </select>
                                        </div>
                                    </div>

                                    <div style={{ display: 'grid', gridTemplateColumns: '1fr 1fr', gap: '8px' }}>
                                        <div>
                                            <label style={{ fontSize: '0.72rem', color: '#94a3b8' }}>Formato ID Comprador:</label>
                                            <select value={imprentaCfg.formatoIdComprador} onChange={e => setImprentaCfg({ ...imprentaCfg, formatoIdComprador: e.target.value })} style={{ width: '100%', padding: '6px', borderRadius: '6px', background: '#1e293b', border: '1px solid #334155', color: '#fff', fontSize: '0.82rem' }}>
                                                <option value="CON_GUION_DV">CON_GUION_DV (26159207-0)</option>
                                                <option value="SIN_GUION">SIN_GUION (261592070)</option>
                                            </select>
                                        </div>
                                        <div>
                                            <label style={{ fontSize: '0.72rem', color: '#94a3b8' }}>Asignación N° Control:</label>
                                            <select value={imprentaCfg.modoAsignacionControl} onChange={e => setImprentaCfg({ ...imprentaCfg, modoAsignacionControl: e.target.value })} style={{ width: '100%', padding: '6px', borderRadius: '6px', background: '#1e293b', border: '1px solid #334155', color: '#fff', fontSize: '0.82rem' }}>
                                                <option value="AUTOMATICA">Automática TFHKA</option>
                                                <option value="PREASIGNACION">Preasignación de Rango</option>
                                            </select>
                                        </div>
                                    </div>

                                    {empresaEdit.tipoPerfil === 'ERP_CLINICA' && (
                                        <div>
                                            <label style={{ fontSize: '0.72rem', color: '#94a3b8' }}>Modo Terceros (Honorarios Art. 10 LIVA):</label>
                                            <select value={imprentaCfg.modoTercerosDigital} onChange={e => setImprentaCfg({ ...imprentaCfg, modoTercerosDigital: e.target.value })} style={{ width: '100%', padding: '6px', borderRadius: '6px', background: '#1e293b', border: '1px solid #334155', color: '#fff', fontSize: '0.82rem' }}>
                                                <option value="UNIFICADA_INFO_ADICIONAL">UNIFICADA_INFO_ADICIONAL (Recomendada para mixtas)</option>
                                                <option value="SEPARAR_POR_TERCERO">SEPARAR_POR_TERCERO (1 factura digital por médico)</option>
                                            </select>
                                        </div>
                                    )}

                                    <div style={{ display: 'flex', gap: '16px', flexWrap: 'wrap', fontSize: '0.78rem', color: '#cbd5e1', paddingTop: '2px' }}>
                                        <label style={{ display: 'flex', alignItems: 'center', gap: '6px', cursor: 'pointer' }}>
                                            <input type="checkbox" checked={Boolean(imprentaCfg.notificarCorreoAuto)} onChange={e => setImprentaCfg({ ...imprentaCfg, notificarCorreoAuto: e.target.checked })} />
                                            <span>Notificar correo automáticamente</span>
                                        </label>
                                        <label style={{ display: 'flex', alignItems: 'center', gap: '6px', cursor: 'pointer' }}>
                                            <input type="checkbox" checked={Boolean(imprentaCfg.activa)} onChange={e => setImprentaCfg({ ...imprentaCfg, activa: e.target.checked })} />
                                            <span>Imprenta Digital activa</span>
                                        </label>
                                    </div>

                                    <div style={{ display: 'flex', gap: '8px', marginTop: '4px' }}>
                                        <button type="submit" disabled={guardandoImprenta} style={{ flex: 1, padding: '8px', background: '#059669', color: '#fff', border: 'none', borderRadius: '6px', cursor: 'pointer', fontWeight: 'bold', fontSize: '0.8rem' }}>
                                            {guardandoImprenta ? '⏳ Guardando…' : '💾 Guardar Imprenta Digital'}
                                        </button>
                                        <button type="button" onClick={probarConexionImprentaDigital} disabled={probandoImprenta} style={{ flex: 1, padding: '8px', background: '#0284c7', color: '#fff', border: 'none', borderRadius: '6px', cursor: 'pointer', fontWeight: 'bold', fontSize: '0.8rem' }}>
                                            {probandoImprenta ? '⏳ Autenticando…' : '🔌 Probar Conexión TFHKA'}
                                        </button>
                                    </div>

                                    {(resultadoPruebaImprenta || imprentaCfg.ultimaRespuestaMensaje) && (
                                        <div style={{
                                            fontSize: '0.75rem', padding: '7px 9px', borderRadius: '6px', marginTop: '2px',
                                            background: (resultadoPruebaImprenta ? resultadoPruebaImprenta.ok : imprentaCfg.ultimoEstadoConexion === 'CONECTADO') ? 'rgba(16,185,129,0.14)' : 'rgba(239,68,68,0.14)',
                                            color: (resultadoPruebaImprenta ? resultadoPruebaImprenta.ok : imprentaCfg.ultimoEstadoConexion === 'CONECTADO') ? '#6ee7b7' : '#fca5a5',
                                            border: '1px solid rgba(148,163,184,0.25)'
                                        }}>
                                            {resultadoPruebaImprenta?.mensaje || imprentaCfg.ultimaRespuestaMensaje}
                                        </div>
                                    )}
                                </form>
                            )}
                        </div>
                    )}

                    {/* Sección 1B: Crear NUEVA Empresa */}
                    <div style={{ borderTop: '1px solid #334155', marginTop: '20px', paddingTop: '16px' }}>
                        <h4 style={{ margin: '0 0 10px 0', color: '#38bdf8', fontSize: '0.95rem' }}>➕ Registrar Nueva Empresa</h4>
                        <form onSubmit={crearNuevaEmpresa} style={{ display: 'flex', flexDirection: 'column', gap: '10px' }}>
                            <input 
                                type="text" 
                                placeholder="Razón Social de la nueva empresa" 
                                value={nuevaEmpresa.razonSocial} 
                                onChange={e => setNuevaEmpresa({...nuevaEmpresa, razonSocial: e.target.value})} 
                                style={{ padding: '8px', borderRadius: '6px', background: '#0f172a', border: '1px solid #334155', color: '#fff' }}
                            />
                            <input 
                                type="text" 
                                placeholder="RIF (ej. J-12345678-9)" 
                                value={nuevaEmpresa.rif} 
                                onChange={e => setNuevaEmpresa({...nuevaEmpresa, rif: e.target.value})} 
                                style={{ padding: '8px', borderRadius: '6px', background: '#0f172a', border: '1px solid #334155', color: '#fff' }}
                            />
                            <select
                                value={nuevaEmpresa.tipoContribuyente || 'Ordinario'}
                                onChange={e => {
                                    const tipo = e.target.value;
                                    setNuevaEmpresa({
                                        ...nuevaEmpresa,
                                        tipoContribuyente: tipo,
                                        tasaRetencionIvaDefecto: tipo === 'Especial' ? 75 : 0
                                    });
                                }}
                                style={{ padding: '8px', borderRadius: '6px', background: '#0f172a', border: '1px solid #334155', color: '#fff' }}
                            >
                                <option value="Ordinario">Contribuyente Ordinario</option>
                                <option value="Especial">Sujeto Pasivo Especial (Agente de Retención)</option>
                                <option value="Formal">Contribuyente Formal (Solo exentos)</option>
                            </select>

                            {/* --- PERFIL DE ENTORNO DE LA NUEVA EMPRESA --- */}
                            <label style={{ fontSize: '0.8rem', color: '#38bdf8' }}>Perfil de Entorno:</label>
                            <select
                                value={nuevaEmpresa.tipoPerfil || 'CONTABLE'}
                                onChange={e => {
                                    const perfil = e.target.value;
                                    setNuevaEmpresa({
                                        ...nuevaEmpresa,
                                        tipoPerfil: perfil,
                                        habilitarCashea: perfil === 'ERP_CLINICA' ? true : (perfil === 'CONTABLE' ? false : nuevaEmpresa.habilitarCashea),
                                        habilitarModuloLicores: perfil === 'ERP_COMERCIAL' ? nuevaEmpresa.habilitarModuloLicores : false,
                                        numeroLicenciaLicores: perfil === 'ERP_COMERCIAL' ? nuevaEmpresa.numeroLicenciaLicores : '',
                                        permitirFacturarSinStock: perfil === 'ERP_COMERCIAL' ? nuevaEmpresa.permitirFacturarSinStock : false
                                    });
                                }}
                                style={{ padding: '8px', borderRadius: '6px', background: '#0f172a', border: '1px solid #38bdf8', color: '#fff' }}
                            >
                                <option value="CONTABLE">📒 Contable (contadores externos)</option>
                                <option value="ERP_CLINICA">🏥 ERP Clínica (operativos clínicos + contable/fiscal)</option>
                                <option value="ERP_COMERCIAL">🏪 ERP Comercial / Servicios (POS + inventario + fiscal)</option>
                            </select>

                            {nuevaEmpresa.tipoPerfil === 'ERP_COMERCIAL' && (
                                <label style={{ display: 'flex', alignItems: 'center', gap: '8px', fontSize: '0.78rem', color: '#ddd6fe', cursor: 'pointer' }}>
                                    <input
                                        type="checkbox"
                                        checked={Boolean(nuevaEmpresa.habilitarCashea)}
                                        onChange={e => setNuevaEmpresa({ ...nuevaEmpresa, habilitarCashea: e.target.checked })}
                                    />
                                    <span>🟣 Habilitar Cashea en esta empresa comercial</span>
                                </label>
                            )}

                            {nuevaEmpresa.tipoPerfil === 'ERP_COMERCIAL' && (
                                <div style={{ display: 'flex', flexDirection: 'column', gap: '5px', padding: '8px', background: '#0f172a', borderRadius: '6px', border: '1px solid #d97706' }}>
                                    <label style={{ display: 'flex', alignItems: 'center', gap: '8px', fontSize: '0.78rem', color: '#fde68a', cursor: 'pointer' }}>
                                        <input
                                            type="checkbox"
                                            checked={Boolean(nuevaEmpresa.habilitarModuloLicores)}
                                            onChange={e => setNuevaEmpresa({ ...nuevaEmpresa, habilitarModuloLicores: e.target.checked })}
                                        />
                                        <span>🍾 Habilitar Módulo de Licores / Bodegón</span>
                                    </label>
                                    {nuevaEmpresa.habilitarModuloLicores && (
                                        <input
                                            type="text"
                                            maxLength={50}
                                            placeholder="N° Licencia Licores (opcional)"
                                            value={nuevaEmpresa.numeroLicenciaLicores || ''}
                                            onChange={e => setNuevaEmpresa({ ...nuevaEmpresa, numeroLicenciaLicores: e.target.value })}
                                            style={{ padding: '6px', borderRadius: '6px', background: '#1e293b', border: '1px solid #475569', color: '#fff', fontSize: '0.78rem' }}
                                        />
                                    )}
                                </div>
                            )}

                            {nuevaEmpresa.tipoPerfil === 'ERP_COMERCIAL' && (
                                <div style={{ display: 'flex', flexDirection: 'column', gap: '4px', padding: '8px', background: '#451a03', borderRadius: '6px', border: '1px solid #f59e0b' }}>
                                    <label style={{ display: 'flex', alignItems: 'center', gap: '8px', fontSize: '0.78rem', color: '#fde68a', cursor: 'pointer', fontWeight: 'bold' }}>
                                        <input
                                            type="checkbox"
                                            checked={Boolean(nuevaEmpresa.permitirFacturarSinStock)}
                                            onChange={e => setNuevaEmpresa({ ...nuevaEmpresa, permitirFacturarSinStock: e.target.checked })}
                                        />
                                        <span>⚠️ Permitir facturar sin cantidades en stock (Temporal / Inventario en curso)</span>
                                    </label>
                                    <small style={{ color: '#fcd34d', fontSize: '0.7rem' }}>
                                        Permite operar temporalmente con stock en 0 o negativo mientras carga su inventario físico inicial.
                                    </small>
                                </div>
                            )}

                            <label style={{ fontSize: '0.8rem', color: '#38bdf8' }}>Formato de Emisión Fiscal:</label>
                            <select
                                value={nuevaEmpresa.formatoEmision || 'FORMA_LIBRE'}
                                onChange={e => setNuevaEmpresa({ ...nuevaEmpresa, formatoEmision: e.target.value })}
                                style={{ padding: '8px', borderRadius: '6px', background: '#0f172a', border: '1px solid #38bdf8', color: '#fff' }}
                            >
                                <option value="FORMA_LIBRE">🧾 Forma Libre Preimpresa</option>
                                <option value="DIGITAL">💻 Facturación Digital</option>
                                <option value="MAQUINA_FISCAL">🖨️ Máquina Fiscal</option>
                                {nuevaEmpresa.tipoPerfil === 'ERP_COMERCIAL' && (
                                    <option value="TICKET_NO_FISCAL">🧾 Control Interno / No Fiscal (Ticket 80 mm o Nota de Entrega Carta)</option>
                                )}
                            </select>

                            {nuevaEmpresa.tipoPerfil === 'ERP_COMERCIAL' && nuevaEmpresa.formatoEmision === 'TICKET_NO_FISCAL' && (
                                <>
                                    <label style={{ fontSize: '0.8rem', color: '#93c5fd' }}>Formato de Papel Predeterminado (Control Interno):</label>
                                    <select
                                        value={nuevaEmpresa.formatoPapelNoFiscal || '80MM'}
                                        onChange={e => setNuevaEmpresa({ ...nuevaEmpresa, formatoPapelNoFiscal: e.target.value })}
                                        style={{ padding: '8px', borderRadius: '6px', background: '#0f172a', border: '1px solid #d97706', color: '#fff' }}
                                    >
                                        <option value="80MM">🧾 Ticket Térmico (80 mm)</option>
                                        <option value="CARTA">📄 Nota de Entrega — Hoja Blanca Tamaño Carta</option>
                                    </select>
                                </>
                            )}

                            <button type="submit" style={{ padding: '8px', background: '#059669', color: 'white', border: 'none', borderRadius: '6px', cursor: 'pointer', fontWeight: 'bold' }}>
                                🚀 Crear Empresa
                            </button>
                        </form>
                    </div>
                </div>

                {/* Sección 2: Gestión, Apertura y Creación de Periodos (Padre / Hijo) */}
                <div style={{ background: '#1e293b', padding: '20px', borderRadius: '10px', border: '1px solid #334155' }}>
                    <h3 style={{ margin: '0 0 8px 0', color: '#fbbf24', fontSize: '1.1rem' }}>📅 Gestión de Periodos (Padre / Hijo)</h3>
                    <p style={{ fontSize: '0.8rem', color: '#94a3b8', marginBottom: '12px' }}>
                        Cree ejercicios anuales (Padres) o subperiodos mensuales (Hijos) para <strong>{empresaActiva.razonSocial}</strong>.
                    </p>

                    {/* Formulario de Alta de Periodo */}
                    <form onSubmit={crearPeriodoFiscal} style={{ display: 'flex', flexDirection: 'column', gap: '10px', marginBottom: '16px', background: '#0f172a', padding: '12px', borderRadius: '8px', border: '1px solid #334155' }}>
                        
                        <div style={{ display: 'flex', gap: '10px' }}>
                            <div style={{ flex: 1 }}>
                                <label style={{ fontSize: '0.75rem', color: '#94a3b8' }}>Tipo de Periodo:</label>
                                <select 
                                    value={tipoNuevoPeriodo}
                                    onChange={(e) => setTipoNuevoPeriodo(e.target.value)}
                                    style={{ width: '100%', padding: '6px', borderRadius: '6px', background: '#1e293b', border: '1px solid #475569', color: '#fff', fontSize: '0.85rem' }}
                                >
                                    <option value="Anual">📁 Anual (Padre)</option>
                                    <option value="Mensual">📄 Mensual (Hijo)</option>
                                </select>
                            </div>
                            <div style={{ flex: 1 }}>
                                <label style={{ fontSize: '0.75rem', color: '#94a3b8' }}>Año Fiscal:</label>
                                <input 
                                    type="number" 
                                    value={anioFiscal} 
                                    onChange={handleAnioChange} 
                                    min={anioApertura ?? undefined}
                                    title={anioApertura !== null ? `No se permiten años anteriores al periodo de apertura (${anioApertura})` : undefined}
                                    style={{ width: '100%', padding: '6px', borderRadius: '6px', background: '#1e293b', border: '1px solid #475569', color: '#fff', fontSize: '0.85rem' }}
                                />
                            </div>
                        </div>

                        {/* Modalidad de cierre: elegir explícitamente entre año calendario y ejercicio irregular */}
                        {tipoNuevoPeriodo === 'Anual' && (
                            <div>
                                <label style={{ fontSize: '0.75rem', color: '#94a3b8' }}>Modalidad de Cierre:</label>
                                <select
                                    value={esEjercicioIrregular ? 'IRREGULAR' : 'CALENDARIO'}
                                    onChange={(e) => {
                                        const irregular = e.target.value === 'IRREGULAR';
                                        setEsEjercicioIrregular(irregular);
                                        if (!irregular && anioFiscal) {
                                            setFechaInicio(`${anioFiscal}-01-01`);
                                            setFechaFin(`${anioFiscal}-12-31`);
                                        }
                                    }}
                                    style={{ width: '100%', padding: '6px', borderRadius: '6px', background: '#1e293b', border: '1px solid #38bdf8', color: '#fff', fontSize: '0.85rem' }}
                                >
                                    <option value="CALENDARIO">📆 Año Calendario Tradicional (01/01 al 31/12)</option>
                                    <option value="IRREGULAR">🗓️ Ejercicio Irregular / Personalizado (ej. 01/10 al 30/09)</option>
                                </select>
                            </div>
                        )}

                        {/* Si es Mensual (Hijo), solicitar selección de Periodo Padre y Mes */}
                        {tipoNuevoPeriodo === 'Mensual' && (
                            <div style={{ display: 'flex', gap: '10px' }}>
                                <div style={{ flex: 2 }}>
                                    <label style={{ fontSize: '0.75rem', color: '#94a3b8' }}>Ejercicio Padre (Anual):</label>
                                    <select 
                                        value={periodoPadreIdSeleccionado}
                                        onChange={(e) => setPeriodoPadreIdSeleccionado(e.target.value)}
                                        style={{ width: '100%', padding: '6px', borderRadius: '6px', background: '#1e293b', border: '1px solid #475569', color: '#fff', fontSize: '0.85rem' }}
                                        required
                                    >
                                        <option value="">Seleccione el periodo padre...</option>
                                        {periodosPadresDisponibles.map(p => (
                                            <option key={p.id} value={p.id}>{p.nombre || `Año ${p.anio}`}</option>
                                        ))}
                                    </select>
                                </div>
                                <div style={{ flex: 1 }}>
                                    <label style={{ fontSize: '0.75rem', color: '#94a3b8' }}>Nº Mes:</label>
                                    <input 
                                        type="number" 
                                        min="1" 
                                        max="12"
                                        value={mesSubPeriodo} 
                                        onChange={(e) => setMesSubPeriodo(e.target.value)} 
                                        style={{ width: '100%', padding: '6px', borderRadius: '6px', background: '#1e293b', border: '1px solid #475569', color: '#fff', fontSize: '0.85rem' }}
                                    />
                                </div>
                            </div>
                        )}

                        <div>
                            <label style={{ fontSize: '0.75rem', color: '#94a3b8' }}>Nombre Personalizado (Opcional):</label>
                            <input 
                                type="text" 
                                placeholder={tipoNuevoPeriodo === 'Anual' ? `Ejercicio Fiscal ${anioFiscal}` : `Enero ${anioFiscal}`}
                                value={nombrePeriodoCustom} 
                                onChange={(e) => setNombrePeriodoCustom(e.target.value)} 
                                style={{ width: '100%', padding: '6px', borderRadius: '6px', background: '#1e293b', border: '1px solid #475569', color: '#fff', fontSize: '0.85rem' }}
                            />
                        </div>

                        <div style={{ display: 'flex', gap: '10px' }}>
                            <div style={{ flex: 1 }}>
                                <label style={{ fontSize: '0.75rem', color: '#94a3b8' }}>Inicio:</label>
                                <input 
                                    type="date" 
                                    value={fechaInicio} 
                                    onChange={e => setFechaInicio(e.target.value)} 
                                    style={{ width: '100%', padding: '6px', borderRadius: '6px', background: '#1e293b', border: '1px solid #475569', color: '#fff', fontSize: '0.85rem' }}
                                />
                            </div>
                            <div style={{ flex: 1 }}>
                                <label style={{ fontSize: '0.75rem', color: '#94a3b8' }}>Fin:</label>
                                <input 
                                    type="date" 
                                    value={fechaFin} 
                                    onChange={e => setFechaFin(e.target.value)} 
                                    style={{ width: '100%', padding: '6px', borderRadius: '6px', background: '#1e293b', border: '1px solid #475569', color: '#fff', fontSize: '0.85rem' }}
                                />
                            </div>
                        </div>

                        <button 
                            type="submit" 
                            disabled={guardandoPeriodo}
                            style={{ padding: '8px', background: '#059669', color: 'white', border: 'none', borderRadius: '6px', cursor: 'pointer', fontWeight: 'bold', fontSize: '0.85rem' }}
                        >
                            {guardandoPeriodo ? 'Guardando...' : `➕ Registrar Periodo ${tipoNuevoPeriodo}`}
                        </button>
                    </form>

                    {/* Lista / Consulta de Periodos con control de edición condicional */}
                    <h4 style={{ fontSize: '0.85rem', color: '#93c5fd', marginBottom: '6px' }}>📋 Periodos Registrados (Con validación de integridad)</h4>
                    <div style={{ maxHeight: '160px', overflowY: 'auto', display: 'flex', flexDirection: 'column', gap: '6px' }}>
                        {listaPeriodosJerarquia.length === 0 ? (
                            <p style={{ fontSize: '0.75rem', color: '#94a3b8' }}>No hay periodos registrados para esta empresa.</p>
                        ) : (
                            listaPeriodosJerarquia.map(p => (
                                <div key={p.id} style={{ background: '#0f172a', padding: '8px 10px', borderRadius: '6px', border: '1px solid #334155', display: 'flex', justifyContent: 'space-between', alignItems: 'center' }}>
                                    <div>
                                        <strong style={{ fontSize: '0.8rem', color: p.tipoPeriodo === 'Anual' ? '#60a5fa' : '#fbbf24' }}>
                                            {p.label}
                                        </strong>
                                        <div style={{ fontSize: '0.7rem', color: '#94a3b8' }}>
                                            {formatearFechaIsoCorta(p.fechaInicio)} al {formatearFechaIsoCorta(p.fechaFin)}
                                        </div>
                                    </div>
                                    <button 
                                        onClick={() => seleccionarParaEditarPeriodo(p)}
                                        disabled={p.estado === 'Cerrado'}
                                        title={p.estado === 'Cerrado'
                                            ? 'Periodo cerrado: no puede modificarse (sus fechas sustentan los saldos trasladados)'
                                            : 'Verifica si tiene asientos antes de permitir modificar'}
                                        style={{
                                            background: p.estado === 'Cerrado' ? '#475569' : '#3b82f6',
                                            color: '#fff', border: 'none', padding: '4px 8px', borderRadius: '4px',
                                            cursor: p.estado === 'Cerrado' ? 'not-allowed' : 'pointer',
                                            fontSize: '0.7rem', fontWeight: 'bold',
                                            opacity: p.estado === 'Cerrado' ? 0.6 : 1
                                        }}
                                    >
                                        ✏️ Editar
                                    </button>
                                </div>
                            ))
                        )}
                    </div>
                </div>

                {/* Sección 3: Ajustes Técnicos del Sistema */}
                <div style={{ background: '#1e293b', padding: '20px', borderRadius: '10px', border: '1px solid #334155' }}>
                    <h3 style={{ margin: '0 0 8px 0', color: '#cbd5e1', fontSize: '1.1rem' }}>⚙️ Ajustes Técnicos del Sistema</h3>
                    <p style={{ fontSize: '0.8rem', color: '#94a3b8', marginBottom: '14px' }}>Configuración general de parámetros operativos y formatos.</p>
                    
                    <div style={{ display: 'flex', flexDirection: 'column', gap: '14px', maxHeight: '380px', overflowY: 'auto' }}>
                        {ajustes.map(adj => (
                            <div key={adj.clave} style={{ borderBottom: '1px solid #334155', paddingBottom: '10px' }}>
                                <label style={{ fontWeight: 'bold', display: 'block', fontSize: '0.85rem', color: '#e2e8f0' }}>{adj.clave}</label>
                                
                                {adj.clave === "ModoImpresionFactura" ? (
                                    <select 
                                        value={adj.valor} 
                                        onChange={(e) => guardarAjuste(adj.clave, e.target.value)}
                                        style={{ width: '100%', padding: '8px', marginTop: '6px', borderRadius: '6px', background: '#0f172a', border: '1px solid #334155', color: '#fff' }}
                                    >
                                        <option value="AMBAS">Mostrar USD y BS (Ambas)</option>
                                        <option value="SOLO_BASE">Solo Moneda Base (USD)</option>
                                        <option value="SOLO_EXT">Solo Moneda Local (BS)</option>
                                    </select>
                                ) : (
                                    <input 
                                        type="text" 
                                        defaultValue={adj.valor} 
                                        onBlur={(e) => guardarAjuste(adj.clave, e.target.value)}
                                        style={{ width: '100%', padding: '8px', marginTop: '6px', borderRadius: '6px', background: '#0f172a', border: '1px solid #334155', color: '#fff' }}
                                    />
                                )}
                                <small style={{ color: '#64748b', fontSize: '0.75rem' }}>Valor guardado en BD: {adj.valor}</small>
                            </div>
                        ))}
                    </div>
                </div>

            </div>

            {/* =========================================================
                MODAL DE EDICIÓN DE PERIODO (PROTEGIDO)
            ========================================================= */}
            {periodoEdicion && (
                <div style={{
                    position: 'fixed', inset: 0, background: 'rgba(0, 0, 0, 0.75)', 
                    backdropFilter: 'blur(4px)', display: 'flex', alignItems: 'center', 
                    justifyContent: 'center', zIndex: 1000, padding: '16px'
                }}>
                    <div style={{ background: '#1e293b', padding: '24px', borderRadius: '12px', width: '100%', maxWidth: '420px', border: '1px solid #334155', color: '#fff' }}>
                        <h3 style={{ marginBottom: '16px', color: '#60a5fa' }}>✏️ Modificar Periodo (ID: {periodoEdicion.id})</h3>
                        <p style={{ fontSize: '0.8rem', color: '#fbbf24', marginBottom: '12px' }}>
                            ℹ️ Este periodo fue verificado y no contiene asientos registrados. Puede actualizar sus datos de forma segura.
                        </p>
                        
                        <form onSubmit={guardarEdicionPeriodo} style={{ display: 'flex', flexDirection: 'column', gap: '12px' }}>
                            <div>
                                <label style={{ fontSize: '0.8rem', color: '#94a3b8' }}>Nombre del Periodo:</label>
                                <input 
                                    type="text" 
                                    value={periodoEdicion.nombre || ''} 
                                    onChange={e => setPeriodoEdicion({...periodoEdicion, nombre: e.target.value})} 
                                    style={{ width: '100%', padding: '8px', borderRadius: '6px', background: '#0f172a', border: '1px solid #334155', color: '#fff' }}
                                />
                            </div>

                            <div style={{ display: 'flex', gap: '10px' }}>
                                <div style={{ flex: 1 }}>
                                    <label style={{ fontSize: '0.8rem', color: '#94a3b8' }}>Año:</label>
                                    <input 
                                        type="number" 
                                        value={periodoEdicion.anio || ''} 
                                        onChange={e => setPeriodoEdicion({...periodoEdicion, anio: Number(e.target.value)})} 
                                        style={{ width: '100%', padding: '8px', borderRadius: '6px', background: '#0f172a', border: '1px solid #334155', color: '#fff' }}
                                    />
                                </div>
                                <div style={{ flex: 1 }}>
                                    <label style={{ fontSize: '0.8rem', color: '#94a3b8' }}>Mes (opcional):</label>
                                    <input 
                                        type="number" 
                                        value={periodoEdicion.mes || ''} 
                                        onChange={e => setPeriodoEdicion({...periodoEdicion, mes: e.target.value ? Number(e.target.value) : null})} 
                                        style={{ width: '100%', padding: '8px', borderRadius: '6px', background: '#0f172a', border: '1px solid #334155', color: '#fff' }}
                                    />
                                </div>
                            </div>

                            <div>
                                <label style={{ fontSize: '0.8rem', color: '#94a3b8' }}>Fecha Inicio:</label>
                                <input 
                                    type="date" 
                                    value={periodoEdicion.fechaInicio || ''} 
                                    onChange={e => setPeriodoEdicion({...periodoEdicion, fechaInicio: e.target.value})} 
                                    style={{ width: '100%', padding: '8px', borderRadius: '6px', background: '#0f172a', border: '1px solid #334155', color: '#fff' }}
                                />
                            </div>

                            <div>
                                <label style={{ fontSize: '0.8rem', color: '#94a3b8' }}>Fecha Fin:</label>
                                <input 
                                    type="date" 
                                    value={periodoEdicion.fechaFin || ''} 
                                    onChange={e => setPeriodoEdicion({...periodoEdicion, fechaFin: e.target.value})} 
                                    style={{ width: '100%', padding: '8px', borderRadius: '6px', background: '#0f172a', border: '1px solid #334155', color: '#fff' }}
                                />
                            </div>

                            <div style={{ display: 'flex', gap: '10px', justifyContent: 'flex-end', marginTop: '12px' }}>
                                <button 
                                    type="button" 
                                    onClick={() => setPeriodoEdicion(null)} 
                                    style={{ background: '#475569', color: '#fff', border: 'none', padding: '8px 14px', borderRadius: '6px', cursor: 'pointer' }}
                                >
                                    Cancelar
                                </button>
                                <button 
                                    type="submit" 
                                    style={{ background: '#2563eb', color: '#fff', border: 'none', padding: '8px 14px', borderRadius: '6px', cursor: 'pointer', fontWeight: 'bold' }}
                                >
                                    Guardar Cambios
                                </button>
                            </div>
                        </form>
                    </div>
                </div>
            )}

            <ConfigurarCajaModal
                abierto={mostrarAsistenteCaja}
                onCerrar={() => setMostrarAsistenteCaja(false)}
                empresaActiva={{ ...empresaActiva, ...empresaEdit }}
                API_URL={API_URL}
                onEstacionActualizada={(nueva) => {
                    setEstacionLocalInfo(nueva);
                    if (nueva?.modoPc === 'CAJA_FISCAL') {
                        setEmpresaEdit((prev) => ({
                            ...prev,
                            urlAgenteFiscal: nueva.urlAgente || prev.urlAgenteFiscal,
                            puertoComFiscal: nueva.puertoCom || prev.puertoComFiscal,
                            serialMaquinaFiscal: nueva.serialMaquina || prev.serialMaquinaFiscal
                        }));
                    }
                }}
            />
        </div>
    );
};

export default ConfiguracionEmpresa;