import React, { useState, useEffect, useContext, useRef } from 'react';
import { ConfigContext } from '../Context/ConfigContext';
import ModalProveedor from './Common/ModalProveedor';
import { descargarComprobanteRetencionIvaPdf, imprimirComprobanteRetencionIva } from '../Utils/comprobanteRetencionIva';
import { generarComprobanteISLR } from '../Pages/Fiscal/reportesRetenciones';
import { calcularPrecioDesdeCosto } from '../Utils/posCore';

const num = (v) => { const n = Number(v); return Number.isFinite(n) ? n : 0; };
const round2 = (v) => Math.round(num(v) * 100) / 100;
const round4 = (v) => Math.round(num(v) * 10000) / 10000;
const fmt2 = (v) => num(v).toLocaleString('es-VE', { minimumFractionDigits: 2, maximumFractionDigits: 2 });
const fmt4 = (v) => num(v).toLocaleString('es-VE', { minimumFractionDigits: 4, maximumFractionDigits: 4 });
const fmtFechaDDMMYYYY = (iso) => {
    if (!iso || !/^\d{4}-\d{2}-\d{2}/.test(String(iso))) return '—';
    const [y, m, d] = String(iso).slice(0, 10).split('-');
    return `${d}/${m}/${y}`;
};

const getAuthHeaders = (incluirJson = true) => {
    const token = localStorage.getItem("token") || sessionStorage.getItem("token");
    const headers = { 'Authorization': `Bearer ${token}` };
    if (incluirJson) headers['Content-Type'] = 'application/json';
    return headers;
};

// Tipo de Documento (UI) -> TipoTransaccion SENIAT (Libro de Compras: 01/02/03)
const TIPO_TRANSACCION = { FACTURA: '01', NOTA_DEBITO: '02', NOTA_CREDITO: '03' };

const Compras = () => {
    // 1. Contexto y Configuración (empresaActiva: la compra se registra en la
    // empresa activa del selector global)
    const { API_URL, tasa, empresaActiva } = useContext(ConfigContext);
    const empresaId = Number(empresaActiva?.id ?? 0);

    // Catálogos
    const [proveedores, setProveedores] = useState([]);
    const [productosMaster, setProductosMaster] = useState([]);
    const [tasasReferencia, setTasasReferencia] = useState([]);
    const [cuentasBancarias, setCuentasBancarias] = useState([]);
    const [cuentasCajaBanco, setCuentasCajaBanco] = useState([]);
    const [conceptosIslr, setConceptosIslr] = useState([]);

    // Flujo y parámetros monetarios
    const [paso, setPaso] = useState(1);
    const [monedaFactura, setMonedaFactura] = useState('USD'); // 'USD' | 'BS'
    const [tasaCompra, setTasaCompra] = useState(() => (num(tasa) > 0 ? round4(tasa).toFixed(4) : ''));
    const [infoTasaBcv, setInfoTasaBcv] = useState(null);
    const [cargandoTasaBcv, setCargandoTasaBcv] = useState(false);
    const [importandoBcv, setImportandoBcv] = useState(false);
    const [avisoImportBcv, setAvisoImportBcv] = useState('');
    const [guardando, setGuardando] = useState(false);
    const tasaReqSeqRef = useRef(0);

    // Historial
    const [listaCompras, setListaCompras] = useState([]);
    const [retencionesIvaMap, setRetencionesIvaMap] = useState(new Map());
    const [ultimaRetencionIva, setUltimaRetencionIva] = useState(null);
    const [ultimaRetencionIslr, setUltimaRetencionIslr] = useState(null);
    const [simIslr, setSimIslr] = useState(null);
    const [simulandoIslr, setSimulandoIslr] = useState(false);
    const [ultimaCompraRegistrada, setUltimaCompraRegistrada] = useState(null);
    const [verHistorial, setVerHistorial] = useState(false);
    const [mostrarModalProveedor, setMostrarModalProveedor] = useState(false);

    const esContribuyenteEspecial = String(empresaActiva?.tipoContribuyente || '').toLowerCase().includes('especial');

    const calcularFechaVencimiento = (fechaIso, dias = 15) => {
        const dt = /^\d{4}-\d{2}-\d{2}/.test(String(fechaIso || ''))
            ? new Date(`${String(fechaIso).slice(0, 10)}T12:00:00`)
            : new Date();
        dt.setDate(dt.getDate() + (Number.isFinite(Number(dias)) ? Number(dias) : 15));
        return dt.toISOString().split('T')[0];
    };

    const obtenerRetencionParaProveedor = (prov) => {
        if (!esContribuyenteEspecial) return 0;
        if (prov && prov.porcentajeRetencionIvaHabitual !== null && prov.porcentajeRetencionIvaHabitual !== undefined) {
            return Number(prov.porcentajeRetencionIvaHabitual);
        }
        const pct = Number(empresaActiva?.tasaRetencionIvaDefecto);
        return pct > 0 ? pct : 75;
    };

    const obtenerRetencionPorDefecto = () => obtenerRetencionParaProveedor(null);

    // Cabecera fiscal y detalles
    const hoyISO = new Date().toISOString().split('T')[0];
    const [compra, setCompra] = useState({
        idProveedor: '',
        tipoDocumento: 'FACTURA', // FACTURA | NOTA_DEBITO | NOTA_CREDITO
        numeroFactura: '',
        numeroControl: '',
        fechaEmision: hoyISO,
        aplicaLibroCompras: true,
        esCredito: true,
        fechaVencimiento: new Date(Date.now() + 15 * 86400000).toISOString().split('T')[0],
        cuentaBancariaId: '',
        cuentaCajaBancoId: '',
        referenciaPago: '',
        porcentajeRetencionIva: obtenerRetencionPorDefecto(), // 0, 75, 100
        conceptoIslrId: '',
        aplicaIgtf: false,
        detalles: []
    });

    // Entrada rápida de producto
    const [modoIngresoCosto, setModoIngresoCosto] = useState('UNITARIO'); // 'UNITARIO' | 'TOTAL_LINEA'
    const [productoEdicion, setProductoEdicion] = useState({
        idProductoUnidad: '',
        cantidad: 1,
        costoUnitario: '',
        numeroLote: '',
        fechaVencimiento: ''
    });
    const [busquedaTexto, setBusquedaTexto] = useState('');
    const [sugerencias, setSugerencias] = useState([]);
    const [mostrarLista, setMostrarLista] = useState(false);
    const [indiceSugerencia, setIndiceSugerencia] = useState(-1);

    const inputBuscadorRef = useRef(null);
    const inputCantidadRef = useRef(null);
    const inputCostoRef = useRef(null);

    // Propuestas Paso 2
    const [propuestas, setPropuestas] = useState([]);

    useEffect(() => {
        if (!empresaId) return;
        cargarDatosIniciales();
        cargarTasasReferencia();
        cargarHistorialCompras();
        // eslint-disable-next-line react-hooks/exhaustive-deps
    }, [empresaId]);

    useEffect(() => {
        setCompra(prev => ({
            ...prev,
            porcentajeRetencionIva: obtenerRetencionPorDefecto()
        }));
        // eslint-disable-next-line react-hooks/exhaustive-deps
    }, [empresaId, empresaActiva?.tipoContribuyente, empresaActiva?.tasaRetencionIvaDefecto]);

    useEffect(() => {
        if (!empresaId || !compra.fechaEmision) return;
        sincronizarTasaCompraPorFecha(compra.fechaEmision);
        // eslint-disable-next-line react-hooks/exhaustive-deps
    }, [empresaId, compra.fechaEmision]);

    useEffect(() => {
        if (verHistorial) cargarHistorialCompras();
        // eslint-disable-next-line react-hooks/exhaustive-deps
    }, [verHistorial]);

    const cargarHistorialCompras = async () => {
        try {
            const [res, resRet] = await Promise.all([
                fetch(`${API_URL}/Compras?empresaId=${empresaId}`, {
                    method: 'GET',
                    headers: getAuthHeaders(false)
                }),
                fetch(`${API_URL}/retenciones-iva?empresaId=${empresaId}`, {
                    method: 'GET',
                    headers: getAuthHeaders(false)
                }).catch(() => ({ ok: false }))
            ]);
            if (res.ok) {
                const data = await res.json();
                setListaCompras(Array.isArray(data) ? data : (data?.$values || []));
            }
            if (resRet.ok) {
                const retData = await resRet.json();
                const retArr = Array.isArray(retData) ? retData : (retData?.$values || []);
                const mapa = new Map();
                retArr.filter(r => r.compraId && (r.estado || 'Emitida') === 'Emitida').forEach(r => {
                    mapa.set(Number(r.compraId), r);
                });
                setRetencionesIvaMap(mapa);
            }
        } catch (error) {
            console.error("Error cargando historial:", error);
        }
    };

    const cargarDatosIniciales = async () => {
        try {
            const [resProv, resProd, resCtas, resBancos, resIslr] = await Promise.all([
                fetch(`${API_URL}/Proveedores?empresaId=${empresaId}`, { method: 'GET', headers: getAuthHeaders(false) }),
                fetch(`${API_URL}/Productos?empresaId=${empresaId}`, { method: 'GET', headers: getAuthHeaders(false) }),
                fetch(`${API_URL}/contabilidad/cuentas?empresaId=${empresaId}`, { method: 'GET', headers: getAuthHeaders(false) }),
                fetch(`${API_URL}/Bancos/cuentas?empresaId=${empresaId}`, { method: 'GET', headers: getAuthHeaders(false) }).catch(() => ({ ok: false })),
                fetch(`${API_URL}/conceptos-operacionales?empresaId=${empresaId}&tipo=ISLR`, { method: 'GET', headers: getAuthHeaders(false) }).catch(() => ({ ok: false }))
            ]);
            if (resIslr.ok) {
                const islrData = await resIslr.json();
                const arrIslr = Array.isArray(islrData) ? islrData : (islrData?.$values || []);
                setConceptosIslr(arrIslr.filter(c => c.activo !== false));
            }
            if (resCtas.ok) {
                const ctas = await resCtas.json();
                const listaCtas = Array.isArray(ctas) ? ctas : (ctas?.$values || []);
                setCuentasCajaBanco(listaCtas.filter(c => String(c.codigoCuenta || '').startsWith('1.1.1')));
            }
            if (resBancos.ok) {
                const bData = await resBancos.json();
                const listaB = Array.isArray(bData) ? bData : (bData?.$values || []);
                setCuentasBancarias(listaB.filter(b => b.activa !== false));
            }

            if (resProv.ok) {
                const provData = await resProv.json();
                setProveedores(Array.isArray(provData) ? provData : (provData?.$values || []));
            }

            if (resProd.ok) {
                const prodData = await resProd.json();
                const lista = (Array.isArray(prodData) ? prodData : (prodData?.$values || []))
                    .filter(p => String(p.naturalezaItem || 'PRODUCTO').toUpperCase() !== 'HONORARIO');
                const listaAplanada = lista.flatMap(prod => {
                    const unidades = prod.unidadesDeVenta?.$values || prod.unidadesDeVenta || [];
                    return unidades.map(u => ({
                        idProductoUnidad: u.idProductoUnidad,
                        codigoProdOriginal: prod.codigoProd,
                        codigoBarras: u.codigoBarras || prod.codigoBarras || '',
                        nombreUnidad: u.nombreUnidad,
                        nombreMostrar: `${prod.descripcion} (${u.nombreUnidad})`,
                        costoActual: num(u.costoUnitarioMonedaBase),
                        precioVentaActual: num(u.precioMonedaBase),
                        precio2Actual: num(u.precio2MonedaBase),
                        precio3Actual: num(u.precio3MonedaBase),
                        porcentajeIva: num(prod.tasaIVA?.porcentaje ?? prod.porcentajeIva ?? 0),
                        esServicio: Boolean(prod.esServicio),
                        sujetoRetencionIslr: prod.sujetoRetencionIslr ?? null,
                        naturalezaItem: prod.naturalezaItem || 'PRODUCTO'
                    }));
                });
                setProductosMaster(listaAplanada);
            }
        } catch (error) {
            console.error("Error cargando datos:", error);
        }
    };

    const cargarTasasReferencia = async () => {
        try {
            const res = await fetch(`${API_URL}/TasaDeCambio/comparativa-compras`, {
                method: 'GET',
                headers: getAuthHeaders(false),
            });
            if (res.ok) {
                const data = await res.json();
                const lista = Array.isArray(data) ? data : (data?.$values || []);
                setTasasReferencia(lista);
            }
        } catch (error) {
            console.error("Error tasas:", error);
        }
    };

    const consultarTasaBcvPorFecha = async (fechaIso) => {
        if (!fechaIso || empresaId <= 0) return null;
        try {
            const params = new URLSearchParams({
                fecha: fechaIso,
                empresaId: String(empresaId)
            });
            const res = await fetch(`${API_URL}/TasaDeCambio/por-fecha?${params.toString()}`, {
                headers: getAuthHeaders(false)
            });
            const d = await res.json().catch(() => null);
            if (!res.ok) {
                return {
                    encontrada: false,
                    esFechaExacta: false,
                    fechaConsultada: fechaIso,
                    valorTasa: 0,
                    mensaje: d?.message || 'No se pudo consultar la tasa BCV para esta fecha.'
                };
            }
            return d;
        } catch {
            return {
                encontrada: false,
                esFechaExacta: false,
                fechaConsultada: fechaIso,
                valorTasa: 0,
                mensaje: 'Error de conexión consultando tasa BCV.'
            };
        }
    };

    const sincronizarTasaCompraPorFecha = async (fechaIso) => {
        if (!fechaIso || empresaId <= 0) return null;
        const seq = ++tasaReqSeqRef.current;
        setCargandoTasaBcv(true);
        setAvisoImportBcv('');
        const res = await consultarTasaBcvPorFecha(fechaIso);
        if (seq !== tasaReqSeqRef.current) return null;
        setCargandoTasaBcv(false);
        setInfoTasaBcv(res);
        if (res?.encontrada && num(res.valorTasa) > 0) {
            setTasaCompra(num(res.valorTasa).toFixed(4));
        }
        return res;
    };

    const importarBcvDeFechaEmision = async (fechaIso) => {
        if (!fechaIso || empresaId <= 0) return;
        setImportandoBcv(true);
        setAvisoImportBcv('');
        try {
            const params = new URLSearchParams({
                desde: fechaIso,
                hasta: fechaIso,
                empresaId: String(empresaId)
            });
            const res = await fetch(`${API_URL}/TasaDeCambio/importar-historico-bcv?${params.toString()}`, {
                method: 'POST',
                headers: getAuthHeaders(true),
                body: JSON.stringify({ desde: fechaIso, hasta: fechaIso })
            });
            const data = await res.json().catch(() => null);
            if (!res.ok) {
                setAvisoImportBcv('❌ ' + (data?.message || 'No se pudo importar la tasa histórica del BCV.'));
                return;
            }
            const refreshed = await sincronizarTasaCompraPorFecha(fechaIso);
            if ((data?.guardadas ?? 0) === 0 && !refreshed?.esFechaExacta) {
                setAvisoImportBcv('El histórico BCV no publicó tasa nueva para esa fecha (posible fin de semana o feriado).');
            }
        } catch {
            setAvisoImportBcv('❌ Error de conexión al importar tasa BCV.');
        } finally {
            setImportandoBcv(false);
        }
    };

    // --- CONVERSIÓN BIDIRECCIONAL EN VIVO ---
    const tasaActiva = num(tasaCompra) > 0 ? num(tasaCompra) : (num(tasa) || 1);
    const monedaContraparte = monedaFactura === 'USD' ? 'BS' : 'USD';

    const convertirAContramoneda = (monto) => {
        const val = num(monto);
        if (monedaFactura === 'USD') return round2(val * tasaActiva); // USD -> BS
        return round4(val / tasaActiva); // BS -> USD
    };

    const convertirAUsd = (monto) => {
        const val = num(monto);
        return monedaFactura === 'USD' ? round4(val) : round4(val / tasaActiva);
    };

    // Cambio de moneda convirtiendo automáticamente los montos ya cargados en pantalla
    const handleCambiarMoneda = (nuevaMoneda) => {
        if (nuevaMoneda === monedaFactura) return;
        const factor = nuevaMoneda === 'BS' ? tasaActiva : (1 / tasaActiva);

        setCompra(prev => ({
            ...prev,
            detalles: prev.detalles.map(d => ({
                ...d,
                costoUnitario: round4(num(d.costoUnitario) * factor),
                subtotalLineaExacto: d.subtotalLineaExacto != null ? round2(num(d.subtotalLineaExacto) * factor) : null
            }))
        }));

        if (num(productoEdicion.costoUnitario) > 0) {
            setProductoEdicion(prev => ({
                ...prev,
                costoUnitario: round4(num(prev.costoUnitario) * factor)
            }));
        }

        setMonedaFactura(nuevaMoneda);
    };

    const handleCambiarModoIngresoCosto = (nuevoModo) => {
        if (nuevoModo === modoIngresoCosto) return;
        const cant = num(productoEdicion.cantidad);
        const val = num(productoEdicion.costoUnitario);
        if (val > 0 && cant > 0) {
            const convertido = nuevoModo === 'TOTAL_LINEA'
                ? round2(val * cant)
                : round4(val / cant);
            setProductoEdicion(prev => ({ ...prev, costoUnitario: convertido }));
        }
        setModoIngresoCosto(nuevoModo);
    };

const handleBusquedaChange = (texto) => {
        setBusquedaTexto(texto);
        setIndiceSugerencia(-1);
        const q = texto.trim().toLowerCase();
        if (q.length >= 2) {
            const filtrados = productosMaster.filter(p =>
                p.nombreMostrar.toLowerCase().includes(q) ||
                String(p.codigoProdOriginal).toLowerCase().includes(q) ||
                String(p.codigoBarras).toLowerCase().includes(q)
            ).slice(0, 25);
            setSugerencias(filtrados);
            setMostrarLista(true);
        } else {
            setSugerencias([]);
            setMostrarLista(false);
        }
    };

    const seleccionarProductoBusqueda = (prod) => {
        // En USD sugiere el costo anterior; en Bolívares deja el campo limpio para evitar arrastrar montos viejos
        const costoSugerido = monedaFactura === 'USD' && prod.costoActual > 0
            ? (modoIngresoCosto === 'TOTAL_LINEA' ? round2(prod.costoActual) : prod.costoActual)
            : '';

        setProductoEdicion({
            idProductoUnidad: prod.idProductoUnidad,
            cantidad: 1,
            costoUnitario: costoSugerido,
            numeroLote: '',
            fechaVencimiento: ''
        });
        setBusquedaTexto(prod.nombreMostrar);
        setMostrarLista(false);
        setIndiceSugerencia(-1);
        setTimeout(() => inputCantidadRef.current?.focus(), 30);
    };

    const onKeyBuscador = (e) => {
        if (!mostrarLista || sugerencias.length === 0) return;
        if (e.key === 'ArrowDown') {
            e.preventDefault();
            setIndiceSugerencia(i => (i < sugerencias.length - 1 ? i + 1 : i));
        } else if (e.key === 'ArrowUp') {
            e.preventDefault();
            setIndiceSugerencia(i => (i > 0 ? i - 1 : 0));
        } else if (e.key === 'Enter') {
            e.preventDefault();
            const elegido = indiceSugerencia >= 0 ? sugerencias[indiceSugerencia] : sugerencias[0];
            if (elegido) seleccionarProductoBusqueda(elegido);
        }
    };

    const agregarProductoALista = () => {
        const cant = num(productoEdicion.cantidad);
        const valorIngresado = num(productoEdicion.costoUnitario);
        if (!productoEdicion.idProductoUnidad || cant <= 0) {
            return alert("Seleccione un producto y una cantidad mayor a 0.");
        }
        if (valorIngresado < 0) {
            return alert("El costo no puede ser negativo.");
        }

        const esTotalLinea = modoIngresoCosto === 'TOTAL_LINEA';
        const costo = esTotalLinea ? round4(valorIngresado / cant) : round4(valorIngresado);
        const subtotalExacto = esTotalLinea ? round2(valorIngresado) : null;

        // Si el producto ya existe con el mismo costo (en modo unitario), acumula cantidad; si cambia costo o es total línea exacto, respeta exactitud
        const idxExistente = compra.detalles.findIndex(
            d => Number(d.idProductoUnidad) === Number(productoEdicion.idProductoUnidad)
                && round4(d.costoUnitario) === round4(costo)
                && (d.subtotalLineaExacto == null) === (subtotalExacto == null)
        );

        let nuevosDetalles = [...compra.detalles];
        if (idxExistente >= 0) {
            const actual = nuevosDetalles[idxExistente];
            nuevosDetalles[idxExistente] = {
                ...actual,
                cantidad: round2(num(actual.cantidad) + cant),
                subtotalLineaExacto: actual.subtotalLineaExacto != null && subtotalExacto != null
                    ? round2(num(actual.subtotalLineaExacto) + subtotalExacto)
                    : null
            };
        } else {
            nuevosDetalles.push({
                idProductoUnidad: Number(productoEdicion.idProductoUnidad),
                cantidad: cant,
                costoUnitario: costo,
                subtotalLineaExacto: subtotalExacto,
                numeroLote: (productoEdicion.numeroLote || '').trim(),
                fechaVencimiento: productoEdicion.fechaVencimiento || ''
            });
        }

        setCompra({ ...compra, detalles: nuevosDetalles });
        setProductoEdicion({ idProductoUnidad: '', cantidad: 1, costoUnitario: '', numeroLote: '', fechaVencimiento: '' });
        setBusquedaTexto('');
        inputBuscadorRef.current?.focus();
    };

    const actualizarLineaTabla = (index, campo, valor) => {
        const nuevos = [...compra.detalles];
        nuevos[index] = {
            ...nuevos[index],
            [campo]: num(valor),
            subtotalLineaExacto: null
        };
        setCompra({ ...compra, detalles: nuevos });
    };

    const eliminarLinea = (index) => {
        const d = [...compra.detalles];
        d.splice(index, 1);
        setCompra({ ...compra, detalles: d });
    };

    const reiniciarFormulario = () => {
        setCompra({
            idProveedor: '',
            tipoDocumento: 'FACTURA',
            numeroFactura: '',
            numeroControl: '',
            fechaEmision: hoyISO,
            aplicaLibroCompras: true,
            esCredito: true,
            fechaVencimiento: new Date(Date.now() + 15 * 86400000).toISOString().split('T')[0],
            cuentaBancariaId: '',
            cuentaCajaBancoId: '',
            referenciaPago: '',
            porcentajeRetencionIva: obtenerRetencionPorDefecto(),
            conceptoIslrId: '',
            aplicaIgtf: false,
            detalles: []
        });
        setSimIslr(null);
        setUltimaRetencionIslr(null);
        setPropuestas([]);
        setPaso(1);
    };

    // --- CÁLCULO DE TOTALES FISCALES EN TIEMPO REAL ---
    const subLineaDeDetalle = (det) => (
        det.subtotalLineaExacto != null
            ? round2(det.subtotalLineaExacto)
            : round2(num(det.cantidad) * num(det.costoUnitario))
    );

    const totales = compra.detalles.reduce((acc, det) => {
        const infoProd = productosMaster.find(p => Number(p.idProductoUnidad) === Number(det.idProductoUnidad));
        const subDoc = subLineaDeDetalle(det);
        const tasaIvaProd = num(infoProd?.porcentajeIva);

        if (tasaIvaProd <= 0) {
            acc.exentoDoc = round2(acc.exentoDoc + subDoc);
        } else {
            const ivaDoc = round2(subDoc * (tasaIvaProd / 100));
            acc.baseDoc = round2(acc.baseDoc + subDoc);
            acc.ivaDoc = round2(acc.ivaDoc + ivaDoc);
        }
        return acc;
    }, { exentoDoc: 0, baseDoc: 0, ivaDoc: 0 });

    const subtotalDoc = round2(totales.exentoDoc + totales.baseDoc);
    const pctRetEfectivo = (esContribuyenteEspecial && totales.ivaDoc > 0) ? num(compra.porcentajeRetencionIva) : 0;
    const ivaRetenidoDoc = round2(totales.ivaDoc * (pctRetEfectivo / 100));
    const igtfDoc = compra.aplicaIgtf ? round2((subtotalDoc + totales.ivaDoc) * 0.03) : 0;
    const totalFacturaDoc = round2(subtotalDoc + totales.ivaDoc + igtfDoc);

    const proveedorSeleccionado = proveedores.find(p => String(p.codigoProv) === String(compra.idProveedor));
    const esProveedorExentoIslr = Boolean(proveedorSeleccionado?.esExentoIslr);
    const momentoRetencionEmpresa = String(empresaActiva?.momentoRetencionIslrDefecto || 'ABONO_EN_CUENTA').toUpperCase();
    const emiteIslrEnCompra = !compra.esCredito || momentoRetencionEmpresa === 'ABONO_EN_CUENTA';

    const baseRetenibleIslrDoc = round2(compra.detalles.reduce((acc, det) => {
        const infoProd = productosMaster.find(p => Number(p.idProductoUnidad) === Number(det.idProductoUnidad));
        const sujeto = infoProd?.sujetoRetencionIslr === true
            || (infoProd?.sujetoRetencionIslr == null && Boolean(infoProd?.esServicio));
        return sujeto ? round2(acc + subLineaDeDetalle(det)) : acc;
    }, 0));

    const tasaPreviewIslr = num(tasaCompra) > 0 ? round4(tasaCompra) : (num(tasa) > 0 ? round4(tasa) : 1);
    const baseRetenibleIslrBs = monedaFactura === 'BS'
        ? baseRetenibleIslrDoc
        : round2(baseRetenibleIslrDoc * tasaPreviewIslr);

    const simIslrKey = (empresaId && baseRetenibleIslrBs > 0 && compra.conceptoIslrId && !esProveedorExentoIslr && compra.idProveedor)
        ? `${empresaId}|${compra.idProveedor}|${compra.conceptoIslrId}|${baseRetenibleIslrBs}|${tasaPreviewIslr}|${compra.fechaEmision}`
        : '';

    useEffect(() => {
        if (!simIslrKey) return;
        let cancelado = false;
        Promise.resolve().then(() => { if (!cancelado) setSimulandoIslr(true); });
        fetch(`${API_URL}/retenciones-islr/simular`, {
            method: 'POST',
            headers: getAuthHeaders(true),
            body: JSON.stringify({
                empresaId,
                codigoProv: Number(compra.idProveedor),
                conceptoOperacionalId: Number(compra.conceptoIslrId),
                montoOperacionBs: baseRetenibleIslrBs,
                tasaBcvOperacion: tasaPreviewIslr,
                fechaOperacion: compra.fechaEmision ? `${compra.fechaEmision}T12:00:00` : null
            })
        })
            .then(async (r) => (r.ok ? r.json() : null))
            .then((d) => { if (!cancelado) setSimIslr({ key: simIslrKey, data: d }); })
            .catch(() => { if (!cancelado) setSimIslr({ key: simIslrKey, data: null }); })
            .finally(() => { if (!cancelado) setSimulandoIslr(false); });
        return () => { cancelado = true; };
        // eslint-disable-next-line react-hooks/exhaustive-deps
    }, [simIslrKey]);

    const simIslrActivo = simIslrKey && simIslr?.key === simIslrKey ? simIslr.data : null;
    const islrRetenidoBs = (emiteIslrEnCompra && !esProveedorExentoIslr && simIslrActivo?.aplicaRetencion)
        ? round2(simIslrActivo.montoRetenidoBs)
        : 0;
    const islrRetenidoDoc = islrRetenidoBs > 0
        ? (monedaFactura === 'BS' ? islrRetenidoBs : (tasaPreviewIslr > 0 ? round2(islrRetenidoBs / tasaPreviewIslr) : 0))
        : 0;
    const netoAPagarProveedorDoc = Math.max(0, round2(totalFacturaDoc - ivaRetenidoDoc - islrRetenidoDoc));

    const resumenUsdExacto = (montoDoc) => (
        monedaFactura === 'BS' ? round2(num(montoDoc) / tasaActiva) : round2(montoDoc)
    );
    const resumenBsExacto = (montoDoc) => (
        monedaFactura === 'USD' ? round2(num(montoDoc) * tasaActiva) : round2(montoDoc)
    );

// --- PROCESAR COMPRA (CONTABILIDAD BCV + ANÁLISIS REPOSICIÓN USDT) ---
    const procesarCompra = async () => {
        if (!compra.idProveedor) return alert("Seleccione el proveedor.");
        if (!compra.numeroFactura.trim()) return alert("Ingrese el Número de Factura del proveedor.");
        if (compra.aplicaLibroCompras && !compra.numeroControl.trim()) {
            const confirmarSinControl = window.confirm(
                "No indicó N° de Control. ¿Esta factura fue emitida por Máquina Fiscal (que no usa N° de Control)?"
            );
            if (!confirmarSinControl) return;
        }
        if (compra.detalles.length === 0) return alert("Añada al menos un producto.");
        if (tasaActiva <= 0) return alert("La tasa de cambio BCV debe ser mayor a 0.");

        const tasaObjUSDT = tasasReferencia.find(t => String(t.nombreTasa || t.nombre).toUpperCase().includes('USDT'));
        const tasaReferenciaUSDT = tasaObjUSDT && num(tasaObjUSDT.tasa) > 0 ? num(tasaObjUSDT.tasa) : tasaActiva;

        const detallesCalculados = [];
        const listaPropuestas = [];

        compra.detalles.forEach(d => {
            const infoProd = productosMaster.find(p => Number(p.idProductoUnidad) === Number(d.idProductoUnidad));
            const costoIngresado = num(d.costoUnitario);
            const cantidad = num(d.cantidad);
            const porcentajeIva = num(infoProd?.porcentajeIva);

            // 1. VALORES CONTABLES / FISCALES (a tasa BCV del documento, preservando Bs exactos)
            let subtotalBase;
            let costoUnitUSD;
            let subtotalExt;
            let costoUnitBS;

            if (monedaFactura === 'BS') {
                subtotalExt = d.subtotalLineaExacto != null
                    ? round2(d.subtotalLineaExacto)
                    : round2(costoIngresado * cantidad);
                costoUnitBS = cantidad > 0 ? round4(subtotalExt / cantidad) : round4(costoIngresado);
                subtotalBase = round2(subtotalExt / tasaActiva);
                costoUnitUSD = cantidad > 0 ? round4(subtotalBase / cantidad) : 0;
            } else {
                subtotalBase = d.subtotalLineaExacto != null
                    ? round2(d.subtotalLineaExacto)
                    : round2(costoIngresado * cantidad);
                costoUnitUSD = cantidad > 0 ? round4(subtotalBase / cantidad) : round4(costoIngresado);
                subtotalExt = round2(subtotalBase * tasaActiva);
                costoUnitBS = round2(costoUnitUSD * tasaActiva);
            }

            const ivaBase = round2(subtotalBase * (porcentajeIva / 100));
            const totalBase = round2(subtotalBase + ivaBase);

            const ivaExt = round2(subtotalExt * (porcentajeIva / 100));
            const totalExt = round2(subtotalExt + ivaExt);

            detallesCalculados.push({
                IdProductoUnidad: Number(d.idProductoUnidad),
                CodigoProd: infoProd?.codigoProdOriginal || "",
                UnidadCompra: infoProd?.nombreUnidad || "",
                Cantidad: cantidad,
                CostoUnitarioMonedaBase: costoUnitUSD,
                SubtotalLineaMonedaBase: subtotalBase,
                TotalLineaMonedaBase: totalBase,
                CostoUnitarioMonedaExt: costoUnitBS,
                SubtotalLineaMonedaExt: subtotalExt,
                TotalLineaMonedaExt: totalExt,
                IvaLineaMonedaExt: ivaExt,
                TasaIVA: porcentajeIva,
                NumeroLote: d.numeroLote ? String(d.numeroLote).trim() : null,
                FechaVencimiento: d.fechaVencimiento ? new Date(d.fechaVencimiento + 'T12:00:00').toISOString() : null
            });

            // 2. VALORES DE REPOSICIÓN PARA FIJAR PRECIOS DE VENTA (Paso 2)
            const costoReposicionUSDT = monedaFactura === 'BS'
                ? round4(costoUnitBS / tasaReferenciaUSDT)
                : costoUnitUSD;

            const mEmp1 = empresaActiva?.margenPrecio1Defecto;
            const mEmp2 = empresaActiva?.margenPrecio2Defecto;
            const mEmp3 = empresaActiva?.margenPrecio3Defecto;
            const hayMargenEmp = mEmp1 != null || mEmp2 != null || mEmp3 != null;
            const metMargenEmp = empresaActiva?.metodoCalculoMargen || 'SOBRE_COSTO';
            const propP1 = hayMargenEmp
                ? (calcularPrecioDesdeCosto(costoReposicionUSDT, 1, mEmp1, metMargenEmp) ?? (infoProd?.precioVentaActual || 0))
                : round2(costoReposicionUSDT * 1.30);
            const propP2 = hayMargenEmp
                ? (calcularPrecioDesdeCosto(costoReposicionUSDT, 1, mEmp2, metMargenEmp) ?? (infoProd?.precio2Actual || 0))
                : round2(costoReposicionUSDT * 1.20);
            const propP3 = hayMargenEmp
                ? (calcularPrecioDesdeCosto(costoReposicionUSDT, 1, mEmp3, metMargenEmp) ?? (infoProd?.precio3Actual || 0))
                : round2(costoReposicionUSDT * 1.15);

            listaPropuestas.push({
                idProductoUnidad: Number(d.idProductoUnidad),
                descripcion: infoProd?.nombreMostrar || "Producto",
                costoAnterior: infoProd?.costoActual || 0,
                costoFacturaOriginal: costoIngresado,
                monedaOriginal: monedaFactura,
                costoContableBcvUsd: costoUnitUSD,
                precio1Anterior: infoProd?.precioVentaActual || 0,
                precio2Anterior: infoProd?.precio2Actual || 0,
                precio3Anterior: infoProd?.precio3Actual || 0,
                nuevoCostoBase: costoReposicionUSDT,
                nuevoPrecioBase: round2(Math.max(infoProd?.precioVentaActual || 0, propP1)),
                nuevoPrecio2Base: round2(Math.max(infoProd?.precio2Actual || 0, propP2)),
                nuevoPrecio3Base: round2(Math.max(infoProd?.precio3Actual || 0, propP3)),
            });
        });

const compraParaEnviar = {
            EmpresaId: empresaId,
            CodigoProv: Number(compra.idProveedor),
            TipoTransaccion: TIPO_TRANSACCION[compra.tipoDocumento] || '01',
            NumeroFactura: compra.numeroFactura.trim().toUpperCase(),
            NumeroControl: compra.numeroControl.trim().toUpperCase(),
            FechaCompra: new Date(compra.fechaEmision + 'T12:00:00').toISOString(),
            TipoMoneda: monedaFactura,
            TasaDeCambio: tasaActiva,
            Detalles: detallesCalculados,

            SubtotalMonedaBase: round2(detallesCalculados.reduce((acc, cur) => acc + cur.SubtotalLineaMonedaBase, 0)),
            IvaMonedaBase: round2(detallesCalculados.reduce((acc, cur) => acc + (cur.TotalLineaMonedaBase - cur.SubtotalLineaMonedaBase), 0)),
            TotalMonedaBase: round2(detallesCalculados.reduce((acc, cur) => acc + cur.TotalLineaMonedaBase, 0)),

            SubtotalMonedaExt: round2(detallesCalculados.reduce((acc, cur) => acc + cur.SubtotalLineaMonedaExt, 0)),
            IvaMonedaExt: round2(detallesCalculados.reduce((acc, cur) => acc + cur.IvaLineaMonedaExt, 0)),
            TotalMonedaExt: round2(detallesCalculados.reduce((acc, cur) => acc + cur.TotalLineaMonedaExt, 0)),

            AplicaLibroCompras: Boolean(compra.aplicaLibroCompras),
            EsCredito: Boolean(compra.esCredito),
            FechaVencimiento: compra.esCredito && compra.fechaVencimiento ? new Date(compra.fechaVencimiento + 'T12:00:00').toISOString() : null,
            CuentaBancariaId: !compra.esCredito && compra.cuentaBancariaId ? Number(compra.cuentaBancariaId) : null,
            CuentaCajaBancoId: !compra.esCredito && compra.cuentaCajaBancoId ? Number(compra.cuentaCajaBancoId) : null,
            ReferenciaPago: !compra.esCredito && compra.referenciaPago?.trim() ? compra.referenciaPago.trim() : null,
            PorcentajeRetencionIva: pctRetEfectivo,
            ConceptoIslrId: (emiteIslrEnCompra && baseRetenibleIslrBs > 0 && !esProveedorExentoIslr && compra.conceptoIslrId)
                ? Number(compra.conceptoIslrId)
                : null,
            BaseIslrBs: (emiteIslrEnCompra && baseRetenibleIslrBs > 0 && !esProveedorExentoIslr && compra.conceptoIslrId)
                ? baseRetenibleIslrBs
                : 0,
            AplicaIgtf: Boolean(compra.aplicaIgtf),
            MontoIgtfPagado: convertirAUsd(igtfDoc)
        };

        try {
            setGuardando(true);
            setUltimaRetencionIva(null);
            setUltimaRetencionIslr(null);
            setUltimaCompraRegistrada(null);
            const res = await fetch(`${API_URL}/Compras`, {
                method: 'POST',
                headers: getAuthHeaders(true),
                body: JSON.stringify(compraParaEnviar)
            });

            if (res.ok) {
                const compraCreada = await res.json().catch(() => null);
                setUltimaCompraRegistrada(compraCreada);
                if (compraCreada?.advertenciaIslr) {
                    alert(compraCreada.advertenciaIslr);
                }
                if (compraCreada?.retencionIvaId) {
                    try {
                        const rRet = await fetch(`${API_URL}/retenciones-iva?empresaId=${empresaId}`, { headers: getAuthHeaders(false) });
                        if (rRet.ok) {
                            const listRet = await rRet.json();
                            const arr = Array.isArray(listRet) ? listRet : (listRet?.$values || []);
                            const found = arr.find(x => Number(x.id) === Number(compraCreada.retencionIvaId));
                            if (found) setUltimaRetencionIva(found);
                        }
                    } catch { /* fallback no bloqueante */ }
                }
                if (compraCreada?.retencionIslrId) {
                    try {
                        const rIslr = await fetch(`${API_URL}/retenciones-islr?empresaId=${empresaId}`, { headers: getAuthHeaders(false) });
                        if (rIslr.ok) {
                            const listIslr = await rIslr.json();
                            const arr = Array.isArray(listIslr) ? listIslr : (listIslr?.$values || []);
                            const found = arr.find(x => Number(x.id) === Number(compraCreada.retencionIslrId));
                            if (found) setUltimaRetencionIslr(found);
                        }
                    } catch { /* fallback no bloqueante */ }
                }
                setPropuestas(listaPropuestas);
                setPaso(2);
            } else {
                const text = await res.text();
                let msg = text;
                try { msg = JSON.parse(text)?.message || text; } catch { /* texto plano */ }
                alert("Error al registrar compra: " + msg);
            }
        } catch (error) {
            console.error("Error en procesarCompra:", error);
            alert("Error de conexión al registrar la compra.");
        } finally {
            setGuardando(false);
        }
    };

const enviarNuevosPrecios = async () => {
        if (guardando) return;
        try {
            setGuardando(true);
            const res = await fetch(`${API_URL}/Compras/confirmar-precios?empresaId=${empresaId}`, {
                method: 'POST',
                headers: getAuthHeaders(true),
                body: JSON.stringify(propuestas)
            });

            if (res.ok) {
                alert("✅ Compra contabilizada e inventario/precios actualizados.");
                await cargarHistorialCompras();
                reiniciarFormulario();
            } else {
                alert("Error al actualizar precios.");
            }
        } catch {
            alert("Error de servidor.");
        } finally {
            setGuardando(false);
        }
    };

    const handleAnularCompra = async (id) => {
        if (!window.confirm("¿Anular esta compra? Se revertirá el stock y los costos promedio.")) return;
        try {
            setGuardando(true);
            const res = await fetch(`${API_URL}/Compras/anular/${id}`, {
                method: 'POST',
                headers: getAuthHeaders(true)
            });
            const data = await res.json();
            if (res.ok) {
                alert(data.message || "Compra anulada.");
                cargarHistorialCompras();
            } else {
                alert("Error: " + (data.message || "No se pudo anular."));
            }
        } catch {
            alert("Error de conexión");
        } finally {
            setGuardando(false);
        }
    };

    const prodSeleccionadoObj = productosMaster.find(p => Number(p.idProductoUnidad) === Number(productoEdicion.idProductoUnidad));
    const cantidadEdicion = num(productoEdicion.cantidad);
    const valorCostoEdicion = num(productoEdicion.costoUnitario);
    const unitEnMonedaEdicion = modoIngresoCosto === 'TOTAL_LINEA'
        ? (cantidadEdicion > 0 ? round4(valorCostoEdicion / cantidadEdicion) : 0)
        : round4(valorCostoEdicion);
    const subEnMonedaEdicion = modoIngresoCosto === 'TOTAL_LINEA'
        ? round2(valorCostoEdicion)
        : round2(cantidadEdicion * unitEnMonedaEdicion);
    const unitUsdEdicion = monedaFactura === 'BS' ? round4(unitEnMonedaEdicion / tasaActiva) : round4(unitEnMonedaEdicion);
    const subUsdEdicion = monedaFactura === 'BS' ? round2(subEnMonedaEdicion / tasaActiva) : round2(subEnMonedaEdicion);
    const unitBsEdicion = monedaFactura === 'USD' ? round2(unitEnMonedaEdicion * tasaActiva) : round2(unitEnMonedaEdicion);
    const subBsEdicion = monedaFactura === 'USD' ? round2(subEnMonedaEdicion * tasaActiva) : round2(subEnMonedaEdicion);
    const costoAnteriorUsd = num(prodSeleccionadoObj?.costoActual);
    const variacionCostoPct = (costoAnteriorUsd > 0 && unitUsdEdicion > 0)
        ? ((unitUsdEdicion - costoAnteriorUsd) / costoAnteriorUsd) * 100
        : null;

return (
        <div className="modulo-container" style={{ padding: '20px', maxWidth: '1280px', margin: '0 auto', fontFamily: 'sans-serif' }}>
            {/* ENCABEZADO */}
            <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', marginBottom: '20px' }}>
                <div>
                    <h2 style={{ margin: 0 }}>
                        {verHistorial
                            ? "📜 Historial de Compras y Libro Fiscal"
                            : (paso === 1 ? "📦 Registro de Factura de Compra" : "⚖️ Análisis de Costos y Precios de Venta")}
                    </h2>
                    <small style={{ color: '#64748b' }}>
                        Empresa activa: <strong>{empresaActiva?.razonSocial || empresaActiva?.nombre || `ID ${empresaId}`}</strong>
                    </small>
                </div>
                <button
                    onClick={() => setVerHistorial(!verHistorial)}
                    style={{
                        padding: '10px 18px',
                        cursor: 'pointer',
                        backgroundColor: verHistorial ? '#64748b' : '#2563eb',
                        color: 'white',
                        border: 'none',
                        borderRadius: '6px',
                        fontWeight: 'bold'
                    }}
                >
                    {verHistorial ? "← Volver al Registro" : "Ver Historial / Anular"}
                </button>
            </div>

            {verHistorial ? (
                /* HISTORIAL DE COMPRAS */
                <div style={{ backgroundColor: 'white', borderRadius: '8px', boxShadow: '0 1px 3px rgba(0,0,0,0.1)', overflowX: 'auto' }}>
                    <table style={{ width: '100%', borderCollapse: 'collapse' }}>
                        <thead>
                            <tr style={{ backgroundColor: '#f1f5f9', textAlign: 'left', fontSize: '0.85rem' }}>
                                <th style={{ padding: '12px' }}>Emisión</th>
                                <th>Proveedor</th>
                                <th>Factura</th>
                                <th>N° Control</th>
                                <th>Moneda</th>
                                <th style={{ textAlign: 'right' }}>Total USD</th>
                                <th style={{ textAlign: 'right', paddingRight: '16px' }}>Total Bs.</th>
                                <th style={{ textAlign: 'center' }}>Acciones</th>
                            </tr>
                        </thead>
                        <tbody>
                            {listaCompras.length > 0 ? listaCompras.map(c => {
                                const retIva = retencionesIvaMap.get(Number(c.id));
                                return (
                                <tr key={c.id} style={{ borderBottom: '1px solid #e2e8f0', fontSize: '0.9rem' }}>
                                    <td style={{ padding: '10px 12px' }}>{new Date(c.fechaCompra).toLocaleDateString('es-VE')}</td>
                                    <td><strong>{c.proveedor?.razonsocial}</strong><br /><small style={{ color: '#64748b' }}>{c.proveedor?.rif}</small></td>
                                    <td>
                                        {c.numeroFactura}
                                        {retIva && (
                                            <div style={{ fontSize: '0.72rem', color: '#be185d', fontWeight: 'bold' }}>
                                                Ret. IVA {retIva.numeroComprobante} ({retIva.porcentajeRetencion}%)
                                            </div>
                                        )}
                                    </td>
                                    <td><code>{c.numeroControl || 'N/A (M. Fiscal)'}</code></td>
                                    <td>{c.tipoMoneda || 'USD'}</td>
                                    <td style={{ textAlign: 'right', fontWeight: 'bold' }}>${fmt2(c.totalMonedaBase)}</td>
                                    <td style={{ textAlign: 'right', paddingRight: '16px', color: '#0f766e' }}>{fmt2(c.totalMonedaExt)} Bs</td>
                                    <td style={{ textAlign: 'center', whiteSpace: 'nowrap' }}>
                                        {retIva && !c.isAnulada && (
                                            <>
                                                <button
                                                    type="button"
                                                    onClick={() => descargarComprobanteRetencionIvaPdf(retIva, empresaActiva, c)}
                                                    title="Descargar PDF Comprobante Retención IVA"
                                                    style={{ background: '#be185d', color: '#fff', border: 'none', borderRadius: '4px', padding: '4px 7px', cursor: 'pointer', fontSize: '0.75rem', fontWeight: 'bold', marginRight: '4px' }}
                                                >
                                                    📄 Ret.IVA
                                                </button>
                                                <button
                                                    type="button"
                                                    onClick={() => imprimirComprobanteRetencionIva(retIva, empresaActiva, c)}
                                                    title="Imprimir Comprobante Retención IVA"
                                                    style={{ background: '#334155', color: '#fff', border: 'none', borderRadius: '4px', padding: '4px 7px', cursor: 'pointer', fontSize: '0.75rem', marginRight: '6px' }}
                                                >
                                                    🖨️
                                                </button>
                                            </>
                                        )}
                                        <button
                                            onClick={() => handleAnularCompra(c.id)}
                                            style={{ color: '#ef4444', background: 'none', border: 'none', cursor: 'pointer', fontWeight: 'bold' }}
                                        >
                                            Anular
                                        </button>
                                    </td>
                                </tr>
                                );
                            }) : (
                                <tr><td colSpan="8" style={{ padding: '24px', textAlign: 'center', color: '#64748b' }}>No hay compras registradas.</td></tr>
                            )}
                        </tbody>
                    </table>
                </div>
            ) : paso === 1 ? (
                <div style={{ display: 'flex', gap: '20px', alignItems: 'flex-start', flexWrap: 'wrap' }}>
                    {/* COLUMNA IZQUIERDA (70%) */}
                    <div style={{ flex: '1 1 680px' }}>
                        <div style={{ backgroundColor: '#f8fafc', padding: '16px', borderRadius: '8px', border: '1px solid #cbd5e1', marginBottom: '16px' }}>
                            <div style={{ fontSize: '0.8rem', fontWeight: 'bold', color: '#1e3a8a', marginBottom: '10px', textTransform: 'uppercase' }}>
                                🧾 Datos Fiscales del Documento (Art. 75 RLIVA / Providencia 0071)
                            </div>
                            <div style={{ display: 'grid', gridTemplateColumns: '2fr 1fr 1fr', gap: '12px', marginBottom: '12px' }}>
                                <div>
                                    <label style={{ display: 'block', fontWeight: 'bold', fontSize: '0.8rem' }}>Proveedor *</label>
                                    <div style={{ display: 'flex', gap: '6px' }}>
                                        <select
                                            value={compra.idProveedor}
                                            onChange={(e) => {
                                                const idVal = e.target.value;
                                                const prov = proveedores.find(p => String(p.codigoProv) === String(idVal));
                                                setCompra(prev => ({
                                                    ...prev,
                                                    idProveedor: idVal,
                                                    fechaVencimiento: calcularFechaVencimiento(prev.fechaEmision, prov?.diasCredito ?? 15),
                                                    porcentajeRetencionIva: obtenerRetencionParaProveedor(prov),
                                                    conceptoIslrId: (!prov?.esExentoIslr && prov?.conceptoIslrSugeridoId)
                                                        ? String(prov.conceptoIslrSugeridoId)
                                                        : ''
                                                }));
                                            }}
                                            style={{ flex: 1, minWidth: 0, padding: '9px', borderRadius: '5px', border: '1px solid #cbd5e1' }}
                                        >
                                            <option value="">-- Seleccione proveedor --</option>
                                            {proveedores.map(p => (
                                                <option key={p.codigoProv} value={p.codigoProv}>
                                                    {p.razonsocial} ({p.rif})
                                                </option>
                                            ))}
                                        </select>
                                        <button
                                            type="button"
                                            onClick={() => setMostrarModalProveedor(true)}
                                            title="Crear nuevo proveedor sin salir de Compras"
                                            style={{ background: '#16a34a', color: '#fff', border: 'none', borderRadius: '5px', padding: '0 11px', fontWeight: 'bold', cursor: 'pointer' }}
                                        >
                                            ➕
                                        </button>
                                    </div>
                                </div>
                                <div>
                                    <label style={{ display: 'block', fontWeight: 'bold', fontSize: '0.8rem' }}>Tipo Documento</label>
                                    <select
                                        value={compra.tipoDocumento}
                                        onChange={(e) => setCompra({ ...compra, tipoDocumento: e.target.value })}
                                        style={{ width: '100%', padding: '9px', borderRadius: '5px', border: '1px solid #cbd5e1' }}
                                    >
                                        <option value="FACTURA">Factura (01)</option>
                                        <option value="NOTA_DEBITO">Nota Débito (02)</option>
                                        <option value="NOTA_CREDITO">Nota Crédito (03)</option>
                                    </select>
                                </div>
                                <div>
                                    <label style={{ display: 'block', fontWeight: 'bold', fontSize: '0.8rem' }}>Fecha Emisión *</label>
                                    <input
                                        type="date"
                                        value={compra.fechaEmision}
                                        max={hoyISO}
                                        onChange={(e) => {
                                            const fNueva = e.target.value;
                                            const prov = proveedores.find(p => String(p.codigoProv) === String(compra.idProveedor));
                                            setCompra(prev => ({
                                                ...prev,
                                                fechaEmision: fNueva,
                                                fechaVencimiento: calcularFechaVencimiento(fNueva, prov?.diasCredito ?? 15)
                                            }));
                                        }}
                                        style={{ width: '100%', padding: '8px', borderRadius: '5px', border: '1px solid #cbd5e1' }}
                                    />
                                </div>
                            </div>

                            <div style={{ display: 'grid', gridTemplateColumns: '1fr 1fr 1.2fr', gap: '12px', alignItems: 'center' }}>
                                <div>
                                    <label style={{ display: 'block', fontWeight: 'bold', fontSize: '0.8rem' }}>N° Factura / Doc. *</label>
                                    <input
                                        type="text"
                                        placeholder="Ej: 00045821"
                                        value={compra.numeroFactura}
                                        onChange={(e) => setCompra({ ...compra, numeroFactura: e.target.value })}
                                        style={{ width: '100%', padding: '8px', borderRadius: '5px', border: '1px solid #cbd5e1' }}
                                    />
                                </div>
                                <div>
                                    <label style={{ display: 'block', fontWeight: 'bold', fontSize: '0.8rem' }}>N° Control (Forma Libre)</label>
                                    <input
                                        type="text"
                                        placeholder="Ej: 00-012345 (vacío si M. Fiscal)"
                                        value={compra.numeroControl}
                                        onChange={(e) => setCompra({ ...compra, numeroControl: e.target.value })}
                                        style={{ width: '100%', padding: '8px', borderRadius: '5px', border: '1px solid #cbd5e1' }}
                                    />
                                </div>
                                <div style={{ paddingTop: '16px' }}>
                                    <label style={{ display: 'flex', alignItems: 'center', gap: '6px', cursor: 'pointer', fontSize: '0.82rem', fontWeight: 'bold', color: compra.aplicaLibroCompras ? '#065f46' : '#991b1b' }}>
                                        <input
                                            type="checkbox"
                                            checked={compra.aplicaLibroCompras}
                                            onChange={(e) => setCompra({ ...compra, aplicaLibroCompras: e.target.checked })}
                                        />
                                        Incluir en Libro de Compras (IVA)
                                    </label>
                                </div>
                            </div>
                        </div>
                        <div style={{ backgroundColor: '#fff', padding: '15px', border: '2px solid #2563eb', borderRadius: '8px', marginBottom: '16px' }}>
                            <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', marginBottom: '10px', flexWrap: 'wrap', gap: '8px' }}>
                                <h4 style={{ margin: 0, color: '#2563eb' }}>➕ Agregar Insumo / Producto</h4>
                                {prodSeleccionadoObj && (
                                    <span style={{ fontSize: '0.78rem', backgroundColor: '#eff6ff', color: '#1d4ed8', padding: '3px 8px', borderRadius: '4px', fontWeight: 'bold' }}>
                                        IVA: {prodSeleccionadoObj.porcentajeIva}% · Costo anterior: ${fmt4(prodSeleccionadoObj.costoActual)} USD (≈ {fmt2(prodSeleccionadoObj.costoActual * tasaActiva)} Bs. @ tasa emisión)
                                    </span>
                                )}
                            </div>

                            <div style={{ display: 'flex', gap: '10px', alignItems: 'flex-end', flexWrap: 'wrap' }}>
                                <div style={{ flex: '3 1 260px', position: 'relative' }}>
                                    <label style={{ fontSize: '0.75rem', fontWeight: 'bold', color: '#475569' }}>Producto (Nombre o Código)</label>
                                    <input
                                        ref={inputBuscadorRef}
                                        type="text"
                                        placeholder="🔍 Escriba 2 letras o escanee código..."
                                        value={busquedaTexto}
                                        onChange={(e) => handleBusquedaChange(e.target.value)}
                                        onKeyDown={onKeyBuscador}
                                        onFocus={() => {
                                            if (productoEdicion.idProductoUnidad) {
                                                setBusquedaTexto('');
                                                setProductoEdicion({ ...productoEdicion, idProductoUnidad: '' });
                                            }
                                        }}
                                        style={{ width: '100%', padding: '9px', borderRadius: '4px', border: '1px solid #94a3b8' }}
                                    />

                                    {mostrarLista && sugerencias.length > 0 && (
                                        <ul style={{
                                            position: 'absolute', top: '100%', left: 0, right: 0,
                                            backgroundColor: 'white', border: '1px solid #cbd5e1', borderRadius: '0 0 6px 6px',
                                            maxHeight: '220px', overflowY: 'auto', zIndex: 1000, listStyle: 'none', padding: 0, margin: 0,
                                            boxShadow: '0 6px 12px rgba(0,0,0,0.12)'
                                        }}>
                                            {sugerencias.map((p, idx) => (
                                                <li
                                                    key={p.idProductoUnidad}
                                                    onClick={() => seleccionarProductoBusqueda(p)}
                                                    onMouseEnter={() => setIndiceSugerencia(idx)}
                                                    style={{
                                                        padding: '8px 12px', cursor: 'pointer', borderBottom: '1px solid #f1f5f9',
                                                        backgroundColor: indiceSugerencia === idx ? '#eff6ff' : 'white',
                                                        display: 'flex', justifyContent: 'space-between', fontSize: '0.86rem'
                                                    }}
                                                >
                                                    <span><strong>{p.nombreMostrar}</strong> <small style={{ color: '#64748b' }}>[{p.codigoProdOriginal}]</small></span>
                                                    <span style={{ color: '#0f766e', fontWeight: 'bold' }}>${fmt2(p.costoActual)}</span>
                                                </li>
                                            ))}
                                        </ul>
                                    )}
                                </div>

                                <div style={{ flex: '1 1 85px' }}>
                                    <label style={{ fontSize: '0.75rem', fontWeight: 'bold', color: '#475569' }}>Cantidad</label>
                                    <input
                                        ref={inputCantidadRef}
                                        type="number"
                                        step="0.01"
                                        min="0.01"
                                        value={productoEdicion.cantidad}
                                        onChange={(e) => setProductoEdicion({ ...productoEdicion, cantidad: e.target.value })}
                                        onKeyDown={(e) => { if (e.key === 'Enter') { e.preventDefault(); inputCostoRef.current?.focus(); } }}
                                        style={{ width: '100%', padding: '9px', borderRadius: '4px', border: '1px solid #94a3b8' }}
                                    />
                                </div>

                                <div style={{ flex: '1.6 1 180px' }}>
                                    <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', marginBottom: '3px', gap: '4px' }}>
                                        <label style={{ fontSize: '0.75rem', fontWeight: 'bold', color: '#475569' }}>
                                            {modoIngresoCosto === 'TOTAL_LINEA' ? `Total Línea (${monedaFactura})` : `Costo Unit. (${monedaFactura})`}
                                        </label>
                                        <div style={{ display: 'inline-flex', borderRadius: '4px', overflow: 'hidden', border: '1px solid #cbd5e1' }}>
                                            {[
                                                { id: 'UNITARIO', lbl: 'Costo Unit.' },
                                                { id: 'TOTAL_LINEA', lbl: 'Total Línea' }
                                            ].map(m => (
                                                <button
                                                    key={m.id}
                                                    type="button"
                                                    onClick={() => handleCambiarModoIngresoCosto(m.id)}
                                                    style={{
                                                        padding: '2px 6px', fontSize: '0.68rem', fontWeight: 'bold', border: 'none', cursor: 'pointer',
                                                        backgroundColor: modoIngresoCosto === m.id ? '#2563eb' : '#f1f5f9',
                                                        color: modoIngresoCosto === m.id ? '#fff' : '#475569'
                                                    }}
                                                >
                                                    {m.lbl}
                                                </button>
                                            ))}
                                        </div>
                                    </div>
                                    <input
                                        ref={inputCostoRef}
                                        type="number"
                                        step="0.0001"
                                        min="0"
                                        placeholder={modoIngresoCosto === 'TOTAL_LINEA' ? `Subtotal en ${monedaFactura}` : '0.00'}
                                        value={productoEdicion.costoUnitario}
                                        onChange={(e) => setProductoEdicion({ ...productoEdicion, costoUnitario: e.target.value })}
                                        onKeyDown={(e) => { if (e.key === 'Enter') { e.preventDefault(); agregarProductoALista(); } }}
                                        style={{ width: '100%', padding: '9px', borderRadius: '4px', border: '1px solid #2563eb', fontWeight: 'bold' }}
                                    />
                                </div>

                                <button
                                    type="button"
                                    onClick={agregarProductoALista}
                                    style={{ padding: '10px 18px', backgroundColor: '#2563eb', color: 'white', border: 'none', borderRadius: '5px', cursor: 'pointer', fontWeight: 'bold' }}
                                >
                                    + Añadir
                                </button>
                            </div>

                            <div style={{ display: 'flex', gap: '10px', marginTop: '10px', flexWrap: 'wrap' }}>
                                <div style={{ flex: '1 1 160px' }}>
                                    <label style={{ fontSize: '0.72rem', fontWeight: 'bold', color: '#475569' }}>N° Lote (Opcional)</label>
                                    <input
                                        type="text"
                                        placeholder="Ej: L-2026A"
                                        value={productoEdicion.numeroLote || ''}
                                        onChange={(e) => setProductoEdicion({ ...productoEdicion, numeroLote: e.target.value.toUpperCase() })}
                                        style={{ width: '100%', padding: '7px', borderRadius: '4px', border: '1px solid #cbd5e1', fontSize: '0.84rem' }}
                                    />
                                </div>
                                <div style={{ flex: '1 1 160px' }}>
                                    <label style={{ fontSize: '0.72rem', fontWeight: 'bold', color: '#475569' }}>Fecha Vencimiento (Medicina)</label>
                                    <input
                                        type="date"
                                        value={productoEdicion.fechaVencimiento || ''}
                                        onChange={(e) => setProductoEdicion({ ...productoEdicion, fechaVencimiento: e.target.value })}
                                        style={{ width: '100%', padding: '6px', borderRadius: '4px', border: '1px solid #cbd5e1', fontSize: '0.84rem' }}
                                    />
                                </div>
                            </div>

                            {(subEnMonedaEdicion > 0 || unitEnMonedaEdicion > 0) && (
                                <div style={{
                                    marginTop: '10px', padding: '8px 12px', backgroundColor: '#f0fdf4',
                                    border: '1px solid #bbf7d0', borderRadius: '6px',
                                    display: 'flex', justifyContent: 'space-between', alignItems: 'center', flexWrap: 'wrap', gap: '10px', fontSize: '0.84rem'
                                }}>
                                    {monedaFactura === 'BS' ? (
                                        <>
                                            <span>
                                                💵 Costo Unit. Equivalente: <strong style={{ color: '#15803d' }}>${fmt4(unitUsdEdicion)} USD</strong>
                                                {modoIngresoCosto === 'TOTAL_LINEA' && (
                                                    <small style={{ color: '#475569', marginLeft: '6px' }}>({fmt2(unitEnMonedaEdicion)} Bs./und)</small>
                                                )}
                                            </span>
                                            <span>
                                                Subtotal Línea ({cantidadEdicion} und):{' '}
                                                <strong>{fmt2(subBsEdicion)} Bs.</strong>{' '}
                                                = <strong style={{ color: '#15803d' }}>${fmt2(subUsdEdicion)} USD</strong>
                                            </span>
                                        </>
                                    ) : (
                                        <>
                                            <span>
                                                💱 Costo Unit. Equivalente: <strong style={{ color: '#15803d' }}>{fmt2(unitBsEdicion)} Bs.</strong>
                                                {modoIngresoCosto === 'TOTAL_LINEA' && (
                                                    <small style={{ color: '#475569', marginLeft: '6px' }}>($ {fmt4(unitUsdEdicion)}/und)</small>
                                                )}
                                            </span>
                                            <span>
                                                Subtotal Línea ({cantidadEdicion} und):{' '}
                                                <strong>${fmt2(subUsdEdicion)} USD</strong>{' '}
                                                = <strong style={{ color: '#15803d' }}>{fmt2(subBsEdicion)} Bs.</strong>
                                            </span>
                                        </>
                                    )}
                                    {variacionCostoPct !== null && (() => {
                                        const esAlerta = Math.abs(variacionCostoPct) > 25;
                                        const esEstable = variacionCostoPct <= 15 && variacionCostoPct >= -25;
                                        const bg = esAlerta ? '#fee2e2' : (esEstable ? '#dcfce7' : '#fef3c7');
                                        const fg = esAlerta ? '#991b1b' : (esEstable ? '#166534' : '#92400e');
                                        const signo = variacionCostoPct > 0 ? '+' : '';
                                        return (
                                            <span style={{ backgroundColor: bg, color: fg, padding: '2px 8px', borderRadius: '4px', fontWeight: 'bold', fontSize: '0.78rem' }}>
                                                {esAlerta ? '⚠️ ' : (esEstable ? '✓ ' : '')}Variación vs. ant.: {signo}{variacionCostoPct.toFixed(1)}%
                                            </span>
                                        );
                                    })()}
                                </div>
                            )}
                        </div>
                        <div style={{ backgroundColor: 'white', borderRadius: '8px', border: '1px solid #e2e8f0', overflowX: 'auto', marginBottom: '16px' }}>
                            <div style={{ padding: '7px 12px', backgroundColor: '#f1f5f9', borderBottom: '1px solid #e2e8f0', fontSize: '0.76rem', color: '#475569', display: 'flex', justifyContent: 'space-between', flexWrap: 'wrap', gap: '6px' }}>
                                <span><strong>Detalle de Insumos Cargados ({compra.detalles.length})</strong></span>
                                <span>Conversión USD calculada con BCV del {fmtFechaDDMMYYYY(compra.fechaEmision)} ({fmt4(tasaActiva)} Bs./$)</span>
                            </div>
                            <table style={{ width: '100%', borderCollapse: 'collapse', fontSize: '0.88rem' }}>
                                <thead>
                                    <tr style={{ background: '#1e293b', color: 'white' }}>
                                        <th style={{ padding: '10px', textAlign: 'left' }}>Insumo / Producto</th>
                                        <th style={{ width: '85px' }}>Cant.</th>
                                        <th style={{ width: '115px' }}>Costo ({monedaFactura})</th>
                                        <th style={{ textAlign: 'right', paddingRight: '10px' }}>Equiv. ({monedaContraparte})</th>
                                        <th style={{ textAlign: 'right', paddingRight: '10px' }}>Subtotal ({monedaFactura})</th>
                                        <th style={{ textAlign: 'right', paddingRight: '10px' }}>Subt. ({monedaContraparte})</th>
                                        <th style={{ width: '42px' }}></th>
                                    </tr>
                                </thead>
                                <tbody>
                                    {compra.detalles.length === 0 ? (
                                        <tr>
                                            <td colSpan="7" style={{ padding: '24px', textAlign: 'center', color: '#94a3b8' }}>
                                                No hay insumos cargados en esta factura.
                                            </td>
                                        </tr>
                                    ) : compra.detalles.map((det, index) => {
                                        const p = productosMaster.find(pm => Number(pm.idProductoUnidad) === Number(det.idProductoUnidad));
                                        const subLinea = subLineaDeDetalle(det);
                                        const costoUnitEf = (det.subtotalLineaExacto != null && num(det.cantidad) > 0)
                                            ? round4(subLinea / num(det.cantidad))
                                            : num(det.costoUnitario);
                                        const unitEquiv = convertirAContramoneda(costoUnitEf);
                                        const subEquiv = monedaFactura === 'USD' ? round2(subLinea * tasaActiva) : round2(subLinea / tasaActiva);

                                        return (
                                            <tr key={index} style={{ borderBottom: '1px solid #e2e8f0' }}>
                                                <td style={{ padding: '8px 10px' }}>
                                                    <strong>{p?.nombreMostrar}</strong>
                                                    <div style={{ fontSize: '0.74rem', color: '#64748b' }}>
                                                        Cód: {p?.codigoProdOriginal} · IVA: {p?.porcentajeIva || 0}%
                                                        {det.subtotalLineaExacto != null && <span style={{ marginLeft: '6px', color: '#2563eb' }}>· Total exacto</span>}
                                                    </div>
                                                </td>
                                                <td style={{ padding: '6px' }}>
                                                    <input
                                                        type="number"
                                                        step="0.01"
                                                        value={det.cantidad}
                                                        onChange={(e) => actualizarLineaTabla(index, 'cantidad', e.target.value)}
                                                        style={{ width: '72px', padding: '5px', textAlign: 'center', border: '1px solid #cbd5e1', borderRadius: '4px' }}
                                                    />
                                                </td>
                                                <td style={{ padding: '6px' }}>
                                                    <input
                                                        type="number"
                                                        step="0.0001"
                                                        value={det.costoUnitario}
                                                        onChange={(e) => actualizarLineaTabla(index, 'costoUnitario', e.target.value)}
                                                        style={{ width: '100px', padding: '5px', textAlign: 'right', border: '1px solid #cbd5e1', borderRadius: '4px', fontWeight: 'bold' }}
                                                    />
                                                </td>
                                                <td style={{ textAlign: 'right', paddingRight: '10px', color: '#0f766e', fontWeight: 'bold' }}>
                                                    {monedaContraparte === 'USD' ? `$${fmt4(unitEquiv)}` : `${fmt2(unitEquiv)} Bs`}
                                                </td>
                                                <td style={{ textAlign: 'right', paddingRight: '10px', fontWeight: 'bold' }}>
                                                    {fmt2(subLinea)}
                                                </td>
                                                <td style={{ textAlign: 'right', paddingRight: '10px', color: '#0f766e' }}>
                                                    {monedaContraparte === 'USD' ? `$${fmt2(subEquiv)}` : `${fmt2(subEquiv)} Bs`}
                                                </td>
                                                <td style={{ textAlign: 'center' }}>
                                                    <button
                                                        type="button"
                                                        onClick={() => eliminarLinea(index)}
                                                        style={{ border: 'none', background: 'transparent', cursor: 'pointer', fontSize: '1rem' }}
                                                        title="Quitar línea"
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
                        <button
                            onClick={procesarCompra}
                            disabled={guardando || compra.detalles.length === 0}
                            style={{
                                width: '100%', padding: '15px', backgroundColor: '#059669', color: 'white',
                                fontWeight: 'bold', border: 'none', borderRadius: '6px', cursor: 'pointer',
                                fontSize: '0.95rem', opacity: (guardando || compra.detalles.length === 0) ? 0.6 : 1
                            }}
                        >
                            {guardando ? "CONTABILIZANDO COMPRA..." : "💾 REGISTRAR COMPRA Y ANALIZAR PRECIOS DE VENTA →"}
                        </button>
                    </div>

                    {/* COLUMNA DERECHA: MONEDA, TASA Y RESUMEN FISCAL DUAL (30%) */}
                    <div style={{ flex: '1 1 310px', background: '#f8fafc', padding: '18px', borderRadius: '12px', border: '1px solid #cbd5e1', position: 'sticky', top: '16px' }}>
                        <h4 style={{ marginTop: 0, marginBottom: '12px', color: '#0f172a' }}>💱 Moneda y Tasa Fiscal</h4>

                        {/* Selector visual tipo Switch BS / USD */}
                        <label style={{ fontSize: '0.78rem', fontWeight: 'bold', display: 'block', marginBottom: '5px' }}>Moneda de la Factura</label>
                        <div style={{ display: 'flex', gap: '8px', marginBottom: '14px' }}>
                            {[
                                { id: 'BS', label: '🇻🇪 Bolívares (Bs.)' },
                                { id: 'USD', label: '🇺🇸 Dólares (USD)' }
                            ].map(m => (
                                <button
                                    key={m.id}
                                    type="button"
                                    onClick={() => handleCambiarMoneda(m.id)}
                                    style={{
                                        flex: 1, padding: '9px', borderRadius: '6px', cursor: 'pointer', fontWeight: 'bold', fontSize: '0.82rem',
                                        border: monedaFactura === m.id ? '2px solid #2563eb' : '1px solid #cbd5e1',
                                        backgroundColor: monedaFactura === m.id ? '#2563eb' : 'white',
                                        color: monedaFactura === m.id ? 'white' : '#334155'
                                    }}
                                >
                                    {m.label}
                                </button>
                            ))}
                        </div>

                        <div style={{ backgroundColor: '#eff6ff', border: '1px solid #bfdbfe', borderRadius: '8px', padding: '10px', marginBottom: '14px' }}>
                            <label style={{ fontSize: '0.78rem', fontWeight: 'bold', display: 'block', marginBottom: '5px', color: '#1e3a8a' }}>
                                Tasa BCV de la Fecha de Emisión ({fmtFechaDDMMYYYY(compra.fechaEmision)})
                            </label>
                            <input
                                type="number"
                                step="0.0001"
                                min="0.0001"
                                value={tasaCompra}
                                onChange={(e) => setTasaCompra(e.target.value)}
                                placeholder="0.0000"
                                style={{
                                    width: '100%', padding: '8px 10px', fontWeight: 'bold', fontSize: '0.95rem',
                                    borderRadius: '6px', border: '2px solid #2563eb', backgroundColor: '#fff', boxSizing: 'border-box'
                                }}
                            />
                            <div style={{ marginTop: '6px', fontSize: '0.76rem' }}>
                                {cargandoTasaBcv ? (
                                    <span style={{ color: '#475569', fontWeight: 600 }}>
                                        ⏳ Buscando tasa BCV del {fmtFechaDDMMYYYY(compra.fechaEmision)}…
                                    </span>
                                ) : infoTasaBcv?.encontrada && infoTasaBcv?.esFechaExacta ? (
                                    <div style={{ backgroundColor: '#dcfce7', color: '#166534', padding: '5px 8px', borderRadius: '5px', fontWeight: 700 }}>
                                        ✅ BCV oficial del {fmtFechaDDMMYYYY(compra.fechaEmision)}: {fmt4(infoTasaBcv.valorTasa)} Bs./$
                                    </div>
                                ) : infoTasaBcv?.encontrada && !infoTasaBcv?.esFechaExacta ? (
                                    <div style={{ backgroundColor: '#fef3c7', color: '#92400e', padding: '6px 8px', borderRadius: '5px' }}>
                                        <div style={{ fontWeight: 700 }}>
                                            ⚠️ Sin tasa exacta para {fmtFechaDDMMYYYY(compra.fechaEmision)}; usando BCV previa ({fmtFechaDDMMYYYY(infoTasaBcv.fechaTasaAplicada)}: {fmt4(infoTasaBcv.valorTasa)} Bs./$)
                                        </div>
                                        <button
                                            type="button"
                                            disabled={importandoBcv}
                                            onClick={() => importarBcvDeFechaEmision(compra.fechaEmision)}
                                            style={{ marginTop: '5px', padding: '4px 8px', fontSize: '0.73rem', fontWeight: 700, backgroundColor: '#d97706', color: '#fff', border: 'none', borderRadius: '4px', cursor: 'pointer' }}
                                        >
                                            {importandoBcv ? '⏳ Importando...' : '📥 Importar BCV de esta fecha'}
                                        </button>
                                    </div>
                                ) : infoTasaBcv ? (
                                    <div style={{ backgroundColor: '#fee2e2', color: '#991b1b', padding: '6px 8px', borderRadius: '5px' }}>
                                        <div style={{ fontWeight: 700 }}>
                                            ❌ Sin tasa BCV registrada para {fmtFechaDDMMYYYY(compra.fechaEmision)}
                                        </div>
                                        <button
                                            type="button"
                                            disabled={importandoBcv}
                                            onClick={() => importarBcvDeFechaEmision(compra.fechaEmision)}
                                            style={{ marginTop: '5px', padding: '4px 8px', fontSize: '0.73rem', fontWeight: 700, backgroundColor: '#dc2626', color: '#fff', border: 'none', borderRadius: '4px', cursor: 'pointer' }}
                                        >
                                            {importandoBcv ? '⏳ Importando...' : '📥 Importar BCV de esta fecha'}
                                        </button>
                                    </div>
                                ) : null}
                                {avisoImportBcv && (
                                    <div style={{ marginTop: '5px', fontSize: '0.74rem', color: '#334155', fontWeight: 600 }}>
                                        {avisoImportBcv}
                                    </div>
                                )}
                            </div>
                        </div>

                        <div style={{ borderTop: '1px solid #e2e8f0', paddingTop: '10px', marginBottom: '12px' }}>
                            <label style={{ fontSize: '0.78rem', fontWeight: 'bold', display: 'block', marginBottom: '4px' }}>Condición de Pago</label>
                            <div style={{ display: 'flex', gap: '6px', marginBottom: '8px' }}>
                                <button
                                    type="button"
                                    onClick={() => setCompra({ ...compra, esCredito: true })}
                                    style={{ flex: 1, padding: '7px', borderRadius: '5px', border: '1px solid #cbd5e1', cursor: 'pointer', fontWeight: 'bold', fontSize: '0.8rem', background: compra.esCredito ? '#d97706' : '#fff', color: compra.esCredito ? '#fff' : '#334155' }}
                                >
                                    Crédito (CxP)
                                </button>
                                <button
                                    type="button"
                                    onClick={() => setCompra({ ...compra, esCredito: false })}
                                    style={{ flex: 1, padding: '7px', borderRadius: '5px', border: '1px solid #cbd5e1', cursor: 'pointer', fontWeight: 'bold', fontSize: '0.8rem', background: !compra.esCredito ? '#059669' : '#fff', color: !compra.esCredito ? '#fff' : '#334155' }}
                                >
                                    Contado
                                </button>
                            </div>

                            {compra.esCredito ? (
                                <div style={{ marginBottom: '8px' }}>
                                    <label style={{ fontSize: '0.74rem', fontWeight: 'bold', color: '#475569', display: 'block', marginBottom: '3px' }}>Fecha Vencimiento CxP</label>
                                    <input
                                        type="date"
                                        value={compra.fechaVencimiento || ''}
                                        onChange={(e) => setCompra({ ...compra, fechaVencimiento: e.target.value })}
                                        style={{ width: '100%', padding: '7px', borderRadius: '5px', border: '1px solid #cbd5e1', fontSize: '0.84rem' }}
                                    />
                                </div>
                            ) : (
                                <div style={{ marginBottom: '8px', display: 'grid', gap: '6px' }}>
                                    {cuentasBancarias.length > 0 && (
                                        <select
                                            value={compra.cuentaBancariaId || ''}
                                            onChange={(e) => {
                                                const bId = e.target.value;
                                                const b = cuentasBancarias.find(x => String(x.id) === String(bId));
                                                setCompra({ ...compra, cuentaBancariaId: bId, cuentaCajaBancoId: b?.cuentaContableId ? String(b.cuentaContableId) : compra.cuentaCajaBancoId });
                                            }}
                                            style={{ width: '100%', padding: '7px', borderRadius: '5px', border: '1px solid #cbd5e1', fontSize: '0.82rem' }}
                                        >
                                            <option value="">-- Banco emisor (opcional) --</option>
                                            {cuentasBancarias.map(b => <option key={b.id} value={b.id}>{b.banco} · {b.numeroCuenta} ({b.moneda})</option>)}
                                        </select>
                                    )}
                                    <select
                                        value={compra.cuentaCajaBancoId || ''}
                                        onChange={(e) => setCompra({ ...compra, cuentaCajaBancoId: e.target.value })}
                                        style={{ width: '100%', padding: '7px', borderRadius: '5px', border: '1px solid #cbd5e1', fontSize: '0.82rem' }}
                                    >
                                        <option value="">-- Caja por defecto (1.1.1) --</option>
                                        {cuentasCajaBanco.map(c => <option key={c.id} value={c.id}>{c.codigoCuenta} · {c.nombreCuenta}</option>)}
                                    </select>
                                    <input
                                        type="text"
                                        placeholder="N° Referencia de pago (opcional)"
                                        value={compra.referenciaPago || ''}
                                        onChange={(e) => setCompra({ ...compra, referenciaPago: e.target.value })}
                                        style={{ width: '100%', padding: '7px', borderRadius: '5px', border: '1px solid #cbd5e1', fontSize: '0.82rem' }}
                                    />
                                </div>
                            )}

                            <label style={{ fontSize: '0.78rem', fontWeight: 'bold', display: 'block', marginBottom: '4px' }}>
                                Retención IVA {esContribuyenteEspecial ? '(Contrib. Especial)' : '(Solo Contrib. Especial)'}
                            </label>
                            <select
                                value={(esContribuyenteEspecial && totales.ivaDoc > 0) ? compra.porcentajeRetencionIva : 0}
                                disabled={!esContribuyenteEspecial || totales.ivaDoc <= 0}
                                onChange={(e) => setCompra({ ...compra, porcentajeRetencionIva: num(e.target.value) })}
                                style={{
                                    width: '100%', padding: '7px', borderRadius: '5px', border: '1px solid #cbd5e1',
                                    marginBottom: '8px', fontSize: '0.84rem',
                                    opacity: (!esContribuyenteEspecial || totales.ivaDoc <= 0) ? 0.65 : 1
                                }}
                            >
                                <option value={0}>Sin retención (0%)</option>
                                <option value={75}>Retención 75% IVA</option>
                                <option value={100}>Retención 100% IVA</option>
                            </select>

                            <label style={{ display: 'flex', alignItems: 'center', gap: '6px', cursor: 'pointer', fontSize: '0.8rem', color: '#334155', marginBottom: '8px' }}>
                                <input
                                    type="checkbox"
                                    checked={compra.aplicaIgtf}
                                    onChange={(e) => setCompra({ ...compra, aplicaIgtf: e.target.checked })}
                                />
                                Pago en divisas sujeto a IGTF (3%)
                            </label>

                            {compra.detalles.length > 0 && baseRetenibleIslrDoc <= 0 && (
                                <div style={{ fontSize: '0.75rem', color: '#64748b', backgroundColor: '#f8fafc', padding: '6px 8px', borderRadius: '5px', border: '1px solid #e2e8f0', marginTop: '4px' }}>
                                    ℹ️ Bienes muebles: no sujetos a retención ISLR.
                                </div>
                            )}
                            {baseRetenibleIslrDoc > 0 && esProveedorExentoIslr && (
                                <div style={{ fontSize: '0.75rem', color: '#92400e', backgroundColor: '#fef3c7', padding: '6px 8px', borderRadius: '5px', border: '1px solid #fde68a', marginTop: '4px' }}>
                                    ℹ️ Proveedor marcado como <strong>Exento de ISLR</strong>.
                                </div>
                            )}
                            {baseRetenibleIslrDoc > 0 && !esProveedorExentoIslr && (
                                <div style={{ marginTop: '6px', padding: '8px', backgroundColor: '#eff6ff', borderRadius: '6px', border: '1px solid #bfdbfe' }}>
                                    <label style={{ fontSize: '0.76rem', fontWeight: 'bold', display: 'block', marginBottom: '4px', color: '#1e3a8a' }}>
                                        Retención ISLR (Base servicios: {fmt2(baseRetenibleIslrBs)} Bs.)
                                    </label>
                                    <select
                                        value={compra.conceptoIslrId || ''}
                                        onChange={(e) => setCompra({ ...compra, conceptoIslrId: e.target.value })}
                                        style={{ width: '100%', padding: '6px', borderRadius: '5px', border: '1px solid #93c5fd', fontSize: '0.8rem', marginBottom: '5px' }}
                                    >
                                        <option value="">-- Sin retención ISLR --</option>
                                        {conceptosIslr.map(c => (
                                            <option key={c.id} value={c.id}>
                                                {c.codigoSeniat ? `[${c.codigoSeniat}] ` : ''}{c.nombre}
                                            </option>
                                        ))}
                                    </select>
                                    {!emiteIslrEnCompra ? (
                                        <div style={{ fontSize: '0.74rem', color: '#1e40af' }}>
                                            ⏳ Empresa en modo <strong>AL_PAGAR</strong>: la retención ISLR se emitirá al pagar en CxP.
                                        </div>
                                    ) : simulandoIslr ? (
                                        <div style={{ fontSize: '0.74rem', color: '#475569' }}>⏳ Calculando ISLR...</div>
                                    ) : simIslrActivo ? (
                                        <div style={{ fontSize: '0.74rem', color: simIslrActivo.aplicaRetencion ? '#1e3a8a' : '#64748b' }}>
                                            {simIslrActivo.aplicaRetencion ? (
                                                <>
                                                    Alícuota <strong>{simIslrActivo.porcentajeAplicado}%</strong>
                                                    {num(simIslrActivo.sustraendoBs) > 0 && <> · Sustraendo {fmt2(simIslrActivo.sustraendoBs)} Bs.</>}
                                                    {' '}→ Retenido: <strong>{fmt2(simIslrActivo.montoRetenidoBs)} Bs.</strong>
                                                    {simIslrActivo.ajustadoPorRadioemisora && <span> (Radio 3%)</span>}
                                                </>
                                            ) : (
                                                <span>{simIslrActivo.motivoNoRetencion || 'No alcanza mínimo tributario.'}</span>
                                            )}
                                        </div>
                                    ) : null}
                                </div>
                            )}
                        </div>

                        {/* RESUMEN DUAL-CURRENCY */}
                        <div style={{ borderTop: '2px solid #cbd5e1', paddingTop: '10px', fontSize: '0.86rem' }}>
                            {[
                                { label: 'Exento', val: totales.exentoDoc },
                                { label: 'Base Imponible', val: totales.baseDoc },
                                { label: 'IVA Crédito Fiscal', val: totales.ivaDoc }
                            ].map((r) => (
                                <div key={r.label} style={{ display: 'flex', justifyContent: 'space-between', marginBottom: '4px', gap: '8px' }}>
                                    <span>{r.label}:</span>
                                    <span>
                                        {fmt2(r.val)} {monedaFactura}{' '}
                                        <small style={{ color: '#64748b' }}>
                                            ({monedaContraparte === 'USD' ? `$${fmt2(resumenUsdExacto(r.val))}` : `${fmt2(resumenBsExacto(r.val))} Bs.`})
                                        </small>
                                    </span>
                                </div>
                            ))}
                            {igtfDoc > 0 && (
                                <div style={{ display: 'flex', justifyContent: 'space-between', marginBottom: '4px', color: '#b45309', gap: '8px' }}>
                                    <span>IGTF 3% (Gasto/Costo):</span>
                                    <span>
                                        {fmt2(igtfDoc)} {monedaFactura}{' '}
                                        <small>({monedaContraparte === 'USD' ? `$${fmt2(resumenUsdExacto(igtfDoc))}` : `${fmt2(resumenBsExacto(igtfDoc))} Bs.`})</small>
                                    </span>
                                </div>
                            )}

                            <div style={{ backgroundColor: '#e2e8f0', padding: '10px', borderRadius: '6px', marginTop: '8px' }}>
                                <div style={{ display: 'flex', justifyContent: 'space-between', fontWeight: 'bold', fontSize: '1rem', color: '#0f172a' }}>
                                    <span>TOTAL ({monedaFactura}):</span>
                                    <span>{fmt2(totalFacturaDoc)} {monedaFactura}</span>
                                </div>
                                <div style={{ display: 'flex', justifyContent: 'space-between', fontWeight: 'bold', fontSize: '0.88rem', color: '#0f766e', marginTop: '4px', gap: '6px' }}>
                                    <span>{monedaFactura === 'BS' ? `COSTO EQUIVALENTE (USD @ BCV ${fmtFechaDDMMYYYY(compra.fechaEmision)}):` : `EQUIVALENTE (Bs. @ BCV ${fmtFechaDDMMYYYY(compra.fechaEmision)}):`}</span>
                                    <span style={{ whiteSpace: 'nowrap' }}>
                                        {monedaContraparte === 'USD'
                                            ? `$${fmt2(resumenUsdExacto(totalFacturaDoc))} USD`
                                            : `${fmt2(resumenBsExacto(totalFacturaDoc))} Bs.`}
                                    </span>
                                </div>
                            </div>

                            {(ivaRetenidoDoc > 0 || islrRetenidoDoc > 0) && (
                                <div style={{ marginTop: '8px', padding: '8px', backgroundColor: '#fef3c7', borderRadius: '6px', fontSize: '0.8rem' }}>
                                    {ivaRetenidoDoc > 0 && (
                                        <div style={{ display: 'flex', justifyContent: 'space-between', color: '#92400e' }}>
                                            <span>IVA Retenido ({compra.porcentajeRetencionIva}%):</span>
                                            <strong>-{fmt2(ivaRetenidoDoc)} {monedaFactura}</strong>
                                        </div>
                                    )}
                                    {islrRetenidoDoc > 0 && (
                                        <div style={{ display: 'flex', justifyContent: 'space-between', color: '#1e3a8a', marginTop: '2px' }}>
                                            <span>ISLR Retenido ({simIslrActivo?.porcentajeAplicado || 0}%):</span>
                                            <strong>-{fmt2(islrRetenidoDoc)} {monedaFactura}</strong>
                                        </div>
                                    )}
                                    <div style={{ display: 'flex', justifyContent: 'space-between', fontWeight: 'bold', marginTop: '3px' }}>
                                        <span>Neto a Pagar Proveedor:</span>
                                        <span>
                                            {fmt2(netoAPagarProveedorDoc)} {monedaFactura}{' '}
                                            <small style={{ color: '#475569' }}>
                                                ({monedaContraparte === 'USD' ? `$${fmt2(resumenUsdExacto(netoAPagarProveedorDoc))}` : `${fmt2(resumenBsExacto(netoAPagarProveedorDoc))} Bs.`})
                                            </small>
                                        </span>
                                    </div>
                                </div>
                            )}
                        </div>
                    </div>
                </div>
            ) : (
                <div className="confirmar-precios">
                    <div style={{ backgroundColor: '#fff7ed', padding: '12px', borderRadius: '6px', marginBottom: '15px', fontSize: '0.88rem', border: '1px solid #fed7aa' }}>
                        ℹ️ <strong>Factura del {fmtFechaDDMMYYYY(compra.fechaEmision)} · Tasa BCV: {fmt4(tasaActiva)} Bs./$</strong> — La factura ya quedó contabilizada a tasa fiscal BCV. Aquí puedes ajustar los <strong>Precios de Venta (USD)</strong> tomando como piso el costo de reposición.
                    </div>
                    {ultimaRetencionIva && (
                        <div style={{ backgroundColor: '#fdf2f8', padding: '12px 14px', borderRadius: '8px', marginBottom: '15px', border: '1px solid #f472b6', display: 'flex', justifyContent: 'space-between', alignItems: 'center', flexWrap: 'wrap', gap: '10px' }}>
                            <div style={{ fontSize: '0.86rem', color: '#831843' }}>
                                🧾 <strong>Comprobante de Retención IVA emitido: {ultimaRetencionIva.numeroComprobante}</strong> ({ultimaRetencionIva.porcentajeRetencion}% = <strong>{fmt2(ultimaRetencionIva.montoRetenidoBs)} Bs.</strong>) — Ya contabilizado y rebajado de la obligación con el proveedor.
                            </div>
                            <div style={{ display: 'flex', gap: '8px' }}>
                                <button type="button" onClick={() => descargarComprobanteRetencionIvaPdf(ultimaRetencionIva, empresaActiva, ultimaCompraRegistrada)} style={{ background: '#be185d', color: '#fff', border: 'none', borderRadius: '6px', padding: '7px 12px', cursor: 'pointer', fontWeight: 'bold', fontSize: '0.8rem' }}>
                                    📄 Descargar PDF
                                </button>
                                <button type="button" onClick={() => imprimirComprobanteRetencionIva(ultimaRetencionIva, empresaActiva, ultimaCompraRegistrada)} style={{ background: '#334155', color: '#fff', border: 'none', borderRadius: '6px', padding: '7px 12px', cursor: 'pointer', fontWeight: 'bold', fontSize: '0.8rem' }}>
                                    🖨️ Imprimir Comprobante
                                </button>
                            </div>
                        </div>
                    )}

                    {ultimaRetencionIslr && (
                        <div style={{ backgroundColor: '#eff6ff', padding: '12px 14px', borderRadius: '8px', marginBottom: '15px', border: '1px solid #60a5fa', display: 'flex', justifyContent: 'space-between', alignItems: 'center', flexWrap: 'wrap', gap: '10px' }}>
                            <div style={{ fontSize: '0.86rem', color: '#1e3a8a' }}>
                                📋 <strong>Comprobante de Retención ISLR emitido: {ultimaRetencionIslr.numeroComprobante}</strong> ({ultimaRetencionIslr.porcentajeRetencion}% = <strong>{fmt2(ultimaRetencionIslr.montoRetenidoBs)} Bs.</strong>) — Contabilizado y rebajado de la obligación con el proveedor.
                            </div>
                            <button
                                type="button"
                                onClick={() => generarComprobanteISLR(ultimaRetencionIslr, { ...ultimaCompraRegistrada, proveedor: proveedorSeleccionado || ultimaCompraRegistrada?.proveedor }, empresaActiva)}
                                style={{ background: '#1d4ed8', color: '#fff', border: 'none', borderRadius: '6px', padding: '7px 12px', cursor: 'pointer', fontWeight: 'bold', fontSize: '0.8rem' }}
                            >
                                📄 Descargar PDF ISLR
                            </button>
                        </div>
                    )}
                    {propuestas.map((p, i) => {
                        const tasaReferenciaUSDT = num(tasasReferencia.find(t => String(t.nombreTasa || t.nombre).toUpperCase().includes("USDT"))?.tasa) || tasaActiva;
                        return (
                            <div key={i} style={{ backgroundColor: 'white', padding: '15px', borderRadius: '8px', marginBottom: '12px', border: '1px solid #fed7aa' }}>
                                <div style={{ display: 'flex', justifyContent: 'space-between', marginBottom: '10px', flexWrap: 'wrap', gap: '8px' }}>
                                    <strong>{p.descripcion}</strong>
                                    <div style={{ textAlign: 'right', fontSize: '0.84rem' }}>
                                        <span style={{ color: '#64748b' }}>Factura: {fmt2(p.costoFacturaOriginal)} {p.monedaOriginal} · </span>
                                        <span style={{ color: '#0f766e' }}>Contable BCV: ${fmt4(p.costoContableBcvUsd)} · </span>
                                        <strong style={{ color: '#2563eb' }}>Base Reposición: ${fmt4(p.nuevoCostoBase)}</strong>
                                    </div>
                                </div>
                                <div style={{ display: 'flex', gap: '12px', flexWrap: 'wrap' }}>
                                    {[
                                        { label: 'Precio 1 (Público)', key: 'nuevoPrecioBase', color: '#d97706' },
                                        { label: 'Precio 2 (Seguros)', key: 'nuevoPrecio2Base', color: '#2563eb' },
                                        { label: 'Precio 3 (Preferencial)', key: 'nuevoPrecio3Base', color: '#059669' }
                                    ].map((input) => {
                                        const gananciaPorcentaje = p.nuevoCostoBase > 0
                                            ? (((num(p[input.key]) / p.nuevoCostoBase) - 1) * 100).toFixed(1)
                                            : '0.0';

                                        return (
                                            <div key={input.key} style={{ flex: '1 1 180px', display: 'flex', flexDirection: 'column' }}>
                                                <label style={{ fontSize: '0.75rem', color: input.color, fontWeight: 'bold' }}>{input.label} ($)</label>
                                                <input
                                                    type="number"
                                                    step="0.01"
                                                    value={p[input.key]}
                                                    onChange={(e) => {
                                                        const nuevas = [...propuestas];
                                                        nuevas[i][input.key] = num(e.target.value);
                                                        setPropuestas(nuevas);
                                                    }}
                                                    style={{ width: '100%', padding: '7px', border: '1px solid #2563eb', borderRadius: '4px', fontWeight: 'bold' }}
                                                />
                                                <div style={{ display: 'flex', justifyContent: 'space-between', marginTop: '4px', fontSize: '0.78rem' }}>
                                                    <span style={{ color: '#15803d', fontWeight: 'bold' }}>Margen: {gananciaPorcentaje}%</span>
                                                    <span style={{ color: '#c2410c', fontWeight: 'bold' }}>
                                                        {fmt2(num(p[input.key]) * tasaReferenciaUSDT)} Bs
                                                    </span>
                                                </div>
                                            </div>
                                        );
                                    })}
                                </div>
                            </div>
                        );
                    })}

                    <div style={{ display: 'flex', gap: '12px', marginTop: '20px' }}>
                        <button onClick={() => setPaso(1)} style={{ flex: 1, padding: '12px', borderRadius: '6px', border: '1px solid #cbd5e1', cursor: 'pointer' }}>← Volver</button>
                        <button onClick={enviarNuevosPrecios} disabled={guardando} style={{ flex: 2, padding: '14px', backgroundColor: '#f59e0b', color: 'white', fontWeight: 'bold', border: 'none', borderRadius: '6px', cursor: 'pointer', fontSize: '0.95rem' }}>
                            {guardando ? "GUARDANDO PRECIOS..." : "✅ CONFIRMAR PRECIOS Y FINALIZAR"}
                        </button>
                    </div>
                </div>
            )}

            <ModalProveedor
                abierto={mostrarModalProveedor}
                empresaId={empresaId}
                tema="light"
                onCerrar={() => setMostrarModalProveedor(false)}
                onGuardado={(nuevo) => {
                    setProveedores(prev => [...prev, nuevo]);
                    setCompra(prev => ({
                        ...prev,
                        idProveedor: String(nuevo.codigoProv),
                        fechaVencimiento: calcularFechaVencimiento(prev.fechaEmision, nuevo?.diasCredito ?? 15),
                        porcentajeRetencionIva: obtenerRetencionParaProveedor(nuevo),
                        conceptoIslrId: (!nuevo?.esExentoIslr && nuevo?.conceptoIslrSugeridoId)
                            ? String(nuevo.conceptoIslrSugeridoId)
                            : ''
                    }));
                    setMostrarModalProveedor(false);
                }}
            />
        </div>
    );
};

export default Compras;