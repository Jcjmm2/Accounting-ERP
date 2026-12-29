// src/Context/ConfigContext.jsx
import React, { createContext, useState, useEffect, useCallback, useRef } from 'react';

// eslint-disable-next-line react-refresh/only-export-components -- Convención del proyecto: contexto y provider se exportan juntos
export const ConfigContext = createContext();

// ---------------------------------------------------------------------------
// CRITERIO MULTIMONEDA (Inmutabilidad Fiscal)
// La "Moneda Base" del sistema es USD y `tasa` (Bs./USD) es la TASA OPERATIVA
// del día. Sus usos legítimos son:
//   1) Módulos gerenciales/operativos (Dashboard, CxC, Reportes, POS): mostrar
//      equivalencias al bolívar al momento de consulta.
//   2) Congelar la `TasaDeCambio` de un documento AL MOMENTO DE CREARLO (POS,
//      compras, ventas y gastos fiscales), de modo que los campos *MonedaExt
//      (Bs.) queden grabados y sean inmutables.
//
// PROHIBIDO en el módulo FISCAL (Libros, Forma 30, retenciones, declaraciones):
//   multiplicar montos por `tasa` para derivar cifras tributarias. Todo monto
//   fiscal (base, IVA, retención) proviene DEL BACKEND ya congelado en Bs. en
//   las columnas *MonedaExt / *RetenidoBs, calculado a la tasa del documento
//   original. El SENIAT audita el histórico: una tasa del día no debe reescribir
//   un impuesto ya devengado.
// ---------------------------------------------------------------------------

const buildDefaultEmpresa = () => ({
  id: 1,
  nombre: 'Empresa principal',
  razonSocial: 'Empresa principal',
  rif: '',
  direccion: '',
  telefono: '',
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
  mapaMediosPagoFiscalJson: null,
  margenPrecio1Defecto: null,
  margenPrecio2Defecto: null,
  margenPrecio3Defecto: null,
  metodoCalculoMargen: 'SOBRE_COSTO',
  metodosPagoConfigJson: null,
  metodoPagoDefecto: null
});

const buildDefaultPeriodo = () => {
  const hoy = new Date();
  const mes = hoy.getMonth() + 1;
  const anio = hoy.getFullYear();
  const fechaInicio = `${anio}-${String(mes).padStart(2, '0')}-01`;
  const fechaFin = `${anio}-${String(mes).padStart(2, '0')}-${String(new Date(anio, mes, 0).getDate()).padStart(2, '0')}`;

  return {
    id: 1,
    nombre: 'Periodo actual',
    mes,
    anio,
    fechaInicio,
    fechaFin,
    estado: 'Abierto',
    cerrado: false
  };
};

// eslint-disable-next-line react-refresh/only-export-components -- Utilidad pura compartida junto al Provider
export const ALIAS_ROLES = {
  administrador: 'AdminEmpresa',
  cajero: 'FacturacionCaja',
  analista: 'Auditor',
  comprador: 'AlmacenCompras',
  almacen: 'AlmacenCompras',
  adminempresa: 'AdminEmpresa',
  facturacioncaja: 'FacturacionCaja',
  auditor: 'Auditor',
  almacencompras: 'AlmacenCompras',
  administradorsistema: 'AdministradorSistema',
  superadmin: 'SuperAdmin',
  contador: 'Contador'
};

// eslint-disable-next-line react-refresh/only-export-components -- Utilidad pura compartida junto al Provider
export const normalizarRol = (rol) => {
  const raw = String(rol || '').trim();
  if (!raw) return '';
  return ALIAS_ROLES[raw.toLowerCase()] || raw;
};

// eslint-disable-next-line react-refresh/only-export-components -- Utilidad pura compartida junto al Provider
export const esRolSupervisor = (rolEfectivo, rolGlobal) => {
  const ef = normalizarRol(rolEfectivo);
  const gl = normalizarRol(rolGlobal);
  return ['AdminEmpresa', 'AdministradorSistema', 'SuperAdmin'].includes(ef)
    || ['AdministradorSistema', 'SuperAdmin'].includes(gl);
};

// eslint-disable-next-line react-refresh/only-export-components -- Utilidad pura compartida junto al Provider
export const normalizarEmpresa = (empresa = {}) => {
  const tipoPerfil = empresa.tipoPerfil || 'CONTABLE';
  const esComercial = String(tipoPerfil).toUpperCase() === 'ERP_COMERCIAL';
  const esClinica = String(tipoPerfil).toUpperCase() === 'ERP_CLINICA';
  const toNullableNum = (v) => (v === null || v === undefined || v === '' ? null : Number(v));

  return {
    ...empresa,
    id: Number(empresa.id ?? 1),
    nombre: empresa.nombre || empresa.razonSocial || 'Empresa principal',
    razonSocial: empresa.razonSocial || empresa.nombre || 'Empresa principal',
    rif: empresa.rif || '',
    direccion: empresa.direccion || '',
    telefono: empresa.telefono || '',
    email: empresa.email || '',
    tipoContribuyente: empresa.tipoContribuyente || 'Ordinario',
    tasaRetencionIvaDefecto: Number(empresa.tasaRetencionIvaDefecto || 0),
    tipoPerfil,
    formatoEmision: empresa.formatoEmision || 'FORMA_LIBRE',
    formatoPapelNoFiscal: (esComercial && String(empresa.formatoPapelNoFiscal || '80MM').trim().toUpperCase() === 'CARTA') ? 'CARTA' : '80MM',
    habilitarCashea: esClinica ? true : Boolean(empresa.habilitarCashea),
    habilitarModuloLicores: esComercial ? Boolean(empresa.habilitarModuloLicores) : false,
    numeroLicenciaLicores: esComercial ? (empresa.numeroLicenciaLicores || '') : '',
    permitirFacturarSinStock: esComercial ? Boolean(empresa.permitirFacturarSinStock) : false,
    momentoRetencionIslrDefecto: empresa.momentoRetencionIslrDefecto || 'ABONO_EN_CUENTA',
    incluirFechaOperacionXml: Boolean(empresa.incluirFechaOperacionXml),
    urlAgenteFiscal: empresa.urlAgenteFiscal || 'http://localhost:5180',
    apiKeyAgenteFiscal: empresa.apiKeyAgenteFiscal || '',
    serialMaquinaFiscal: empresa.serialMaquinaFiscal || '',
    puertoComFiscal: empresa.puertoComFiscal || 'COM3',
    mapaMediosPagoFiscalJson: empresa.mapaMediosPagoFiscalJson ?? null,
    margenPrecio1Defecto: toNullableNum(empresa.margenPrecio1Defecto),
    margenPrecio2Defecto: toNullableNum(empresa.margenPrecio2Defecto),
    margenPrecio3Defecto: toNullableNum(empresa.margenPrecio3Defecto),
    metodoCalculoMargen: empresa.metodoCalculoMargen || 'SOBRE_COSTO',
    metodosPagoConfigJson: empresa.metodosPagoConfigJson ?? null,
    metodoPagoDefecto: empresa.metodoPagoDefecto || null
  };
};

const normalizarPeriodo = (periodo = {}) => {
  const hoy = new Date();
  const mes = periodo.mes !== null && periodo.mes !== undefined ? Number(periodo.mes) : hoy.getMonth() + 1;
  const anio = Number(periodo.anio ?? hoy.getFullYear());
  const fechaInicio = periodo.fechaInicio || `${anio}-${String(mes).padStart(2, '0')}-01`;
  const fechaFin = periodo.fechaFin || `${anio}-${String(mes).padStart(2, '0')}-${String(new Date(anio, mes, 0).getDate()).padStart(2, '0')}`;

  return {
    id: Number(periodo.id ?? 1),
    nombre: periodo.nombre || `Periodo ${mes}/${anio}`,
    tipoPeriodo: periodo.tipoPeriodo || (periodo.mes ? 'Mensual' : 'Anual'),
    periodoPadreId: periodo.periodoPadreId ? Number(periodo.periodoPadreId) : null,
    mes,
    anio,
    fechaInicio,
    fechaFin,
    estado: periodo.estado || 'Abierto',
    cerrado: Boolean(periodo.cerrado)
  };
};

// Lee el Id del usuario desde el JWT (claim "nameid"/"sub") para que la auditoría
// de asientos registre quién realmente creó el comprobante (antes siempre era 1).
const extraerIdUsuarioDesdeToken = (token) => {
  try {
    const payloadBase64 = token.split('.')[1].replace(/-/g, '+').replace(/_/g, '/');
    const data = JSON.parse(atob(payloadBase64));
    const id = Number(data.nameid ?? data.sub ?? 0);
    return Number.isFinite(id) && id > 0 ? id : null;
  } catch {
    return null;
  }
};

export const ConfigProvider = ({ children }) => {
  const baseApiUrl = (import.meta.env.VITE_API_URL || 'http://localhost:5077/api').replace(/\/+$/, '');
  const [API_URL] = useState(baseApiUrl);
  // Tasa operativa del día (Bs./USD). Sólo para gerencia/POS y para congelar la
  // TasaDeCambio al crear documentos. NUNCA se usa para derivar montos fiscales
  // (ver bloque "CRITERIO MULTIMONEDA" al inicio de este archivo).
  const [tasa, setTasa] = useState(0);
  const [user, setUser] = useState(null);
  const [empresas, setEmpresas] = useState([]);
  const [periodos, setPeriodos] = useState([]);
  const [empresaActiva, setEmpresaActiva] = useState(buildDefaultEmpresa());
  const [periodoActivo, setPeriodoActivo] = useState(buildDefaultPeriodo());
  const [contextoCargado, setContextoCargado] = useState(false);
  // Mensaje visible cuando el contexto contable NO se pudo cargar (API caída, 401, etc.)
  const [contextoError, setContextoError] = useState(null);
  // Rol efectivo del usuario DENTRO de la empresa activa (RBAC por empresa, nivel 2).
  // null => aún no resuelto; la UI no concede módulos mientras está cargando.
  const [rolEnEmpresaActiva, setRolEnEmpresaActiva] = useState(null);
  const [rolEnEmpresaCargando, setRolEnEmpresaCargando] = useState(true);
  const [moduloActual, setModuloActual] = useState(() => localStorage.getItem('tyted_vista') || 'contabilidad');
  const [avisoMantenimiento, setAvisoMantenimiento] = useState({
    activo: false,
    mensaje: '',
    activadoPor: null,
    activadoUtc: null
  });
  const permisosRequestRef = useRef(0);

  // Generador de cabeceras seguras con JWT para endpoints protegidos
  const getAuthHeaders = useCallback(() => ({
    'Content-Type': 'application/json',
    'Authorization': `Bearer ${localStorage.getItem('token')}`
  }), []);

  const guardarSeleccionLocal = useCallback((empresaId, periodoId) => {
    if (empresaId) localStorage.setItem('empresaActivaId', String(empresaId));
    if (periodoId) localStorage.setItem('periodoActivoId', String(periodoId));
  }, []);

  // Carga y aplana los ejercicios anuales y subperiodos mensuales filtrados por empresa[cite: 23]
  const cargarPeriodosDeEmpresa = useCallback(async (empresaId) => {
    try {
      const res = await fetch(`${API_URL}/contabilidad/periodos?empresaId=${empresaId}`, { headers: getAuthHeaders() });
      if (!res.ok) return [];
      const data = await res.json();
      const lista = Array.isArray(data) ? data : (data?.$values || []);
      return lista.flatMap(p => [p, ...(p.subPeriodos?.$values || p.subPeriodos || [])]);
    } catch {
      return [];
    }
  }, [API_URL, getAuthHeaders]);

  // Consulta el rol efectivo del usuario dentro de una empresa (endpoint mi-acceso).
  // Devuelve el rol canónico efectivo (normalizando alias legacy como Administrador -> AdminEmpresa)
  // o null si falla/403.
  const cargarRolEnEmpresa = useCallback(async (empresaId) => {
    try {
      const res = await fetch(`${API_URL}/Empresa/mi-acceso?empresaId=${empresaId}`, { headers: getAuthHeaders() });
      if (!res.ok) return null;
      const data = await res.json();
      const rolGlobal = String(data?.rolGlobal || '').trim();
      if (rolGlobal.toLowerCase() === 'administradorsistema') return normalizarRol(rolGlobal);
      const rolEfectivo = data?.rolEfectivo || data?.rolGlobal || null;
      return rolEfectivo ? normalizarRol(rolEfectivo) : null;
    } catch {
      return null;
    }
  }, [API_URL, getAuthHeaders]);

  const seleccionarEmpresa = useCallback(async (empresaId) => {
    const id = Number(empresaId);
    const requestId = ++permisosRequestRef.current;
    const empresa = empresas.find(e => Number(e.id) === id) || buildDefaultEmpresa();

    setEmpresaActiva(normalizarEmpresa(empresa));
    setRolEnEmpresaCargando(true);
    setRolEnEmpresaActiva(null);
    guardarSeleccionLocal(id, null);

    try {
      const rolEnEstaEmpresa = await cargarRolEnEmpresa(id);
      if (requestId === permisosRequestRef.current)
        setRolEnEmpresaActiva(rolEnEstaEmpresa);
    } finally {
      if (requestId === permisosRequestRef.current)
        setRolEnEmpresaCargando(false);
    }

    const listaAplanada = await cargarPeriodosDeEmpresa(id);
    setPeriodos(listaAplanada);

    const periodoElegido = listaAplanada.find(p => Number(p.id) === Number(localStorage.getItem('periodoActivoId'))) ?? listaAplanada[0] ?? buildDefaultPeriodo();
    if (periodoElegido) {
      setPeriodoActivo(normalizarPeriodo(periodoElegido));
      guardarSeleccionLocal(id, periodoElegido.id);
    }
  }, [empresas, cargarPeriodosDeEmpresa, guardarSeleccionLocal, cargarRolEnEmpresa]);

  const seleccionarPeriodo = useCallback((periodoId) => {
    const periodo = periodos.find(p => Number(p.id) === Number(periodoId));
    if (!periodo) return;

    setPeriodoActivo(normalizarPeriodo(periodo));
    guardarSeleccionLocal(Number(empresaActiva?.id ?? 1), Number(periodo.id));
  }, [empresaActiva, periodos, guardarSeleccionLocal]);

  useEffect(() => {
    const tokenGuardado = localStorage.getItem('token');
    const usuarioGuardado = localStorage.getItem('usuario');
    const rolGuardado = localStorage.getItem('rol');

    if (tokenGuardado && usuarioGuardado) {
      setUser({
        id: extraerIdUsuarioDesdeToken(tokenGuardado),
        username: usuarioGuardado,
        token: tokenGuardado,
        rol: rolGuardado
      });
    }
  }, []);

  const cargarContextoContable = useCallback(async () => {
    const requestId = ++permisosRequestRef.current;
    setContextoCargado(false);
    setContextoError(null);
    setRolEnEmpresaCargando(true);

    // Sin token no tiene sentido llamar a la API: marcamos el contexto como cargado
    // para no dejar el módulo contable en "Cargando..." para siempre.
    if (!localStorage.getItem('token')) {
      setEmpresas([]);
      setContextoError('No hay sesión activa. Inicie sesión para cargar la empresa y el periodo contables.');
      setContextoCargado(true);
      setRolEnEmpresaCargando(false);
      return;
    }

    try {
      const empresasRes = await fetch(`${API_URL}/Empresa`, { headers: getAuthHeaders() });

      if (empresasRes.status === 401) {
        // Token caducado / inválido: cerramos la sesión para que se vuelva a entrar
        // en lugar de quedar la UI con la empresa "por defecto" y sin opciones.
        localStorage.removeItem('token');
        localStorage.removeItem('usuario');
        localStorage.removeItem('rol');
        setUser(null);
        setContextoError('La sesión expiró. Vuelva a iniciar sesión para continuar.');
        return;
      }

      if (!empresasRes.ok) throw new Error(`GET ${API_URL}/Empresa respondió HTTP ${empresasRes.status}`);

      const empresasData = await empresasRes.json();
      const listaEmpresas = Array.isArray(empresasData) ? empresasData : (empresasData?.$values || []);
      setEmpresas(listaEmpresas);

      if (listaEmpresas.length === 0) {
        setContextoError('No hay empresas registradas. Cree una en Configuración > Empresa.');
        setEmpresaActiva(buildDefaultEmpresa());
        setPeriodoActivo(buildDefaultPeriodo());
        setRolEnEmpresaActiva(null);
        return;
      }

      // MULTI-TENANT: el backend devuelve SÓLO las empresas visibles para el
      // usuario (AdministradorSistema: todas; resto: las asignadas), con la
      // predeterminada de primera. Si el id guardado en localStorage no está en
      // esa lista (p. ej. cambió de usuario en el mismo navegador o se le
      // revocó una empresa), se cae a la primera de la lista visible en vez de
      // confiar en un id ajeno. Así el usuario nunca ve una empresa fuera de
      // sus permisos.
      const empresaIdGuardada = Number(localStorage.getItem('empresaActivaId') || listaEmpresas[0]?.id || 1);
      const empresaSel = listaEmpresas.find(e => Number(e.id) === empresaIdGuardada) || listaEmpresas[0] || buildDefaultEmpresa();

      if (empresaSel) {
        setEmpresaActiva(normalizarEmpresa(empresaSel));
        guardarSeleccionLocal(Number(empresaSel.id), null);

        // Rol efectivo del usuario en la empresa activa (RBAC por empresa).
        const rolEnEstaEmpresa = await cargarRolEnEmpresa(empresaSel.id);
        setRolEnEmpresaActiva(rolEnEstaEmpresa);
      } else {
        setEmpresaActiva(buildDefaultEmpresa());
        setRolEnEmpresaActiva(null);
      }

      const listaAplanada = await cargarPeriodosDeEmpresa(empresaSel.id);
      setPeriodos(listaAplanada);

      if (listaAplanada.length === 0) {
        setContextoError(`La empresa "${normalizarEmpresa(empresaSel).nombre}" no tiene periodos fiscales. Cree un ejercicio en "Periodos Fiscales".`);
      }

      const periodoIdGuardado = Number(localStorage.getItem('periodoActivoId'));
      const periodoSel = listaAplanada.find(p => Number(p.id) === periodoIdGuardado) || listaAplanada[0] || buildDefaultPeriodo();

      if (periodoSel) {
        setPeriodoActivo(normalizarPeriodo(periodoSel));
        guardarSeleccionLocal(Number(empresaSel?.id ?? 1), Number(periodoSel.id));
      } else {
        setPeriodoActivo(buildDefaultPeriodo());
      }
    } catch (error) {
      console.error('Error cargando contexto contable:', error.message);
      setEmpresas([]);
      setEmpresaActiva(buildDefaultEmpresa());
      setPeriodoActivo(buildDefaultPeriodo());
      setRolEnEmpresaActiva(null);
      setContextoError(`No se pudo conectar con la API (${API_URL}). Verifique que el backend esté corriendo. Detalle: ${error.message}`);
    } finally {
      setContextoCargado(true);
      if (requestId === permisosRequestRef.current)
        setRolEnEmpresaCargando(false);
    }
  }, [API_URL, getAuthHeaders, cargarPeriodosDeEmpresa, guardarSeleccionLocal, cargarRolEnEmpresa]);

  useEffect(() => {
    if (localStorage.getItem('token')) {
      cargarContextoContable();
    } else {
      setContextoCargado(true);
    }
  }, [cargarContextoContable]);

  // Sincronización de la Tasa de Cambio Actual del sistema[cite: 25]
  // Respaldo inmediato desde localStorage + consulta al backend (última tasa BCV/USDT
  // de la empresa activa) para que la tasa no revierta al USDT histórico al recargar.
  useEffect(() => {
    const cargarTasaActual = async () => {
      const respaldo = parseFloat(localStorage.getItem('tyted_tasa_activa'));
      if (respaldo > 0) setTasa(respaldo);

      if (!contextoCargado || !localStorage.getItem('token')) return;

      try {
        const empresaId = Number(empresaActiva?.id ?? 0);
        if (empresaId <= 0 || empresas.length === 0) return;
        const res = await fetch(`${API_URL}/TasaDeCambio/ultima?empresaId=${empresaId}`, {
          headers: getAuthHeaders()
        });
        if (res.ok) {
          const data = await res.json();
          const valor = Number(data.valor ?? 0);
          if (valor > 0) {
            setTasa(valor);
            localStorage.setItem('tyted_tasa_activa', String(valor));
          }
        }
      } catch (error) {
        console.error('No se pudo conectar con el servidor para obtener la tasa.', error.message);
      }
    };

    cargarTasaActual();
  }, [API_URL, empresaActiva?.id, empresas.length, contextoCargado, getAuthHeaders]);

  // Heartbeat ligero de presencia (al iniciar sesión, cambiar empresa/módulo y cada 60 s si la pestaña está visible)
  const enviarHeartbeat = useCallback(async () => {
    const tokenActual = localStorage.getItem('token');
    if (!tokenActual || !API_URL || !user?.token) return;
    try {
      const empId = Number(empresaActiva?.id ?? 0);
      const res = await fetch(`${API_URL}/Sistema/heartbeat`, {
        method: 'POST',
        headers: {
          'Content-Type': 'application/json',
          'Authorization': `Bearer ${tokenActual}`
        },
        body: JSON.stringify({
          empresaId: empId > 0 ? empId : null,
          empresaNombre: empresaActiva?.razonSocial || empresaActiva?.nombre || null,
          moduloActual: moduloActual || null
        })
      });
      if (!res.ok) return;
      const data = await res.json().catch(() => null);
      if (data?.mantenimiento) {
        setAvisoMantenimiento({
          activo: Boolean(data.mantenimiento.activo),
          mensaje: data.mantenimiento.mensaje || '',
          activadoPor: data.mantenimiento.activadoPor || null,
          activadoUtc: data.mantenimiento.activadoUtc || null
        });
      }
    } catch {
      // Silencioso: errores de red nunca deben interrumpir al cajero
    }
  }, [API_URL, user?.token, empresaActiva?.id, empresaActiva?.razonSocial, empresaActiva?.nombre, moduloActual]);

  useEffect(() => {
    if (!user?.token || !contextoCargado) return;
    enviarHeartbeat();
    const timer = setInterval(() => {
      if (typeof document === 'undefined' || document.visibilityState === 'visible') {
        enviarHeartbeat();
      }
    }, 60000);
    return () => clearInterval(timer);
  }, [user?.token, contextoCargado, enviarHeartbeat]);

  const login = (userData) => {
    localStorage.setItem('token', userData.token);
    localStorage.setItem('usuario', userData.usuario);
    localStorage.setItem('rol', userData.rol);
    setUser({
      // Id real del usuario (claim del JWT) para la auditoría de asientos
      id: extraerIdUsuarioDesdeToken(userData.token),
      username: userData.usuario,
      token: userData.token,
      rol: userData.rol
    });
    cargarContextoContable();
  };

  const logout = () => {
    localStorage.removeItem('token');
    localStorage.removeItem('usuario');
    localStorage.removeItem('rol');
    setUser(null);
    setRolEnEmpresaActiva(null);
    setAvisoMantenimiento({
      activo: false,
      mensaje: '',
      activadoPor: null,
      activadoUtc: null
    });
  };

  return (
    <ConfigContext.Provider value={{
      API_URL,
      tasa,
      setTasa,
      user,
      login,
      logout,
      empresas,
      periodos,
      empresaActiva,
      setEmpresaActiva,
      periodoActivo,
      setPeriodoActivo,
      rolEnEmpresaActiva,
      rolEnEmpresaCargando,
      contextoCargado,
      contextoError,
      seleccionarEmpresa,
      seleccionarPeriodo,
      refrescarContextoContable: cargarContextoContable,
      avisoMantenimiento,
      setAvisoMantenimiento,
      moduloActual,
      setModuloActual
    }}>
      {children}
    </ConfigContext.Provider>
  );
};
