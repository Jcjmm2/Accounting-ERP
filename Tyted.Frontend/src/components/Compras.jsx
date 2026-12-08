import React, { useState, useEffect, useContext, useRef } from 'react';
import { ConfigContext } from '../Context/ConfigContext';

const num = (v) => { const n = Number(v); return Number.isFinite(n) ? n : 0; };
const round2 = (v) => Math.round(num(v) * 100) / 100;
const round4 = (v) => Math.round(num(v) * 10000) / 10000;
const fmt2 = (v) => num(v).toLocaleString('es-VE', { minimumFractionDigits: 2, maximumFractionDigits: 2 });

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

    // Flujo y parámetros monetarios
    const [paso, setPaso] = useState(1);
    const [monedaFactura, setMonedaFactura] = useState('USD'); // 'USD' | 'BS'
    const [tasaCompra, setTasaCompra] = useState(num(tasa) || 0);
    const [guardando, setGuardando] = useState(false);

    // Historial
    const [listaCompras, setListaCompras] = useState([]);
    const [verHistorial, setVerHistorial] = useState(false);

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
        porcentajeRetencionIva: 0, // 0, 75, 100
        aplicaIgtf: false,
        detalles: []
    });

    // Entrada rápida de producto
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
    }, [empresaId]);

    useEffect(() => {
        if (verHistorial) cargarHistorialCompras();
    }, [verHistorial]);

    const cargarHistorialCompras = async () => {
        try {
            const res = await fetch(`${API_URL}/Compras?empresaId=${empresaId}`, {
                method: 'GET',
                headers: getAuthHeaders(false)
            });
            if (res.ok) {
                const data = await res.json();
                setListaCompras(Array.isArray(data) ? data : (data?.$values || []));
            }
        } catch (error) {
            console.error("Error cargando historial:", error);
        }
    };

    const cargarDatosIniciales = async () => {
        try {
            const [resProv, resProd, resCtas, resBancos] = await Promise.all([
                fetch(`${API_URL}/Proveedores?empresaId=${empresaId}`, { method: 'GET', headers: getAuthHeaders(false) }),
                fetch(`${API_URL}/Productos?empresaId=${empresaId}&soloInventariables=true`, { method: 'GET', headers: getAuthHeaders(false) }),
                fetch(`${API_URL}/contabilidad/cuentas?empresaId=${empresaId}`, { method: 'GET', headers: getAuthHeaders(false) }),
                fetch(`${API_URL}/Bancos/cuentas?empresaId=${empresaId}`, { method: 'GET', headers: getAuthHeaders(false) }).catch(() => ({ ok: false }))
            ]);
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
                const lista = Array.isArray(prodData) ? prodData : (prodData?.$values || []);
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
                        porcentajeIva: num(prod.tasaIVA?.porcentaje ?? prod.porcentajeIva ?? 0)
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
                const bcv = lista.find(t => String(t.nombreTasa || t.nombre).toUpperCase() === "BCV");
                if (bcv && num(tasaCompra) === 0) {
                    setTasaCompra(num(bcv.tasa));
                }
            }
        } catch (error) {
            console.error("Error tasas:", error);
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

    const convertirABs = (monto) => {
        const val = num(monto);
        return monedaFactura === 'BS' ? round2(val) : round2(val * tasaActiva);
    };

    // Cambio de moneda convirtiendo automáticamente los montos ya cargados en pantalla
    const handleCambiarMoneda = (nuevaMoneda) => {
        if (nuevaMoneda === monedaFactura) return;
        const factor = nuevaMoneda === 'BS' ? tasaActiva : (1 / tasaActiva);

        setCompra(prev => ({
            ...prev,
            detalles: prev.detalles.map(d => ({
                ...d,
                costoUnitario: round4(num(d.costoUnitario) * factor)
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
        // Sugiere el costo anterior convertido a la moneda actual de la factura
        const costoSugerido = prod.costoActual > 0
            ? (monedaFactura === 'USD' ? prod.costoActual : round2(prod.costoActual * tasaActiva))
            : '';

        setProductoEdicion({
            idProductoUnidad: prod.idProductoUnidad,
            cantidad: 1,
            costoUnitario: costoSugerido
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
        const costo = num(productoEdicion.costoUnitario);
        if (!productoEdicion.idProductoUnidad || cant <= 0) {
            return alert("Seleccione un producto y una cantidad mayor a 0.");
        }
        if (costo < 0) {
            return alert("El costo unitario no puede ser negativo.");
        }

        // Si el producto ya existe con el mismo costo, acumula cantidad; si cambia costo (lote distinto), agrega línea nueva
        const idxExistente = compra.detalles.findIndex(
            d => Number(d.idProductoUnidad) === Number(productoEdicion.idProductoUnidad) && round4(d.costoUnitario) === round4(costo)
        );

        let nuevosDetalles = [...compra.detalles];
        if (idxExistente >= 0) {
            nuevosDetalles[idxExistente] = {
                ...nuevosDetalles[idxExistente],
                cantidad: round2(num(nuevosDetalles[idxExistente].cantidad) + cant)
            };
        } else {
            nuevosDetalles.push({
                idProductoUnidad: Number(productoEdicion.idProductoUnidad),
                cantidad: cant,
                costoUnitario: costo,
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
        nuevos[index] = { ...nuevos[index], [campo]: num(valor) };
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
            porcentajeRetencionIva: 0,
            aplicaIgtf: false,
            detalles: []
        });
        setPropuestas([]);
        setPaso(1);
    };

    // --- CÁLCULO DE TOTALES FISCALES EN TIEMPO REAL ---
    const totales = compra.detalles.reduce((acc, det) => {
        const infoProd = productosMaster.find(p => Number(p.idProductoUnidad) === Number(det.idProductoUnidad));
        const subDoc = round2(num(det.cantidad) * num(det.costoUnitario));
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
    const ivaRetenidoDoc = round2(totales.ivaDoc * (num(compra.porcentajeRetencionIva) / 100));
    const igtfDoc = compra.aplicaIgtf ? round2((subtotalDoc + totales.ivaDoc) * 0.03) : 0;
    const totalFacturaDoc = round2(subtotalDoc + totales.ivaDoc + igtfDoc);
    const netoAPagarProveedorDoc = round2(totalFacturaDoc - ivaRetenidoDoc);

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

            // 1. VALORES CONTABLES / FISCALES (a tasa BCV del documento)
            const costoUnitUSD = convertirAUsd(costoIngresado);
            const costoUnitBS = convertirABs(costoIngresado);

            const subtotalBase = round2(costoUnitUSD * cantidad);
            const ivaBase = round2(subtotalBase * (porcentajeIva / 100));
            const totalBase = round2(subtotalBase + ivaBase);

            const subtotalExt = round2(costoUnitBS * cantidad);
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
                nuevoPrecioBase: round2(Math.max(infoProd?.precioVentaActual || 0, costoReposicionUSDT * 1.30)),
                nuevoPrecio2Base: round2(Math.max(infoProd?.precio2Actual || 0, costoReposicionUSDT * 1.20)),
                nuevoPrecio3Base: round2(Math.max(infoProd?.precio3Actual || 0, costoReposicionUSDT * 1.15)),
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
            PorcentajeRetencionIva: num(compra.porcentajeRetencionIva),
            AplicaIgtf: Boolean(compra.aplicaIgtf),
            MontoIgtfPagado: convertirAUsd(igtfDoc)
        };

        try {
            setGuardando(true);
            const res = await fetch(`${API_URL}/Compras`, {
                method: 'POST',
                headers: getAuthHeaders(true),
                body: JSON.stringify(compraParaEnviar)
            });

            if (res.ok) {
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
    const costoEnEdicion = num(productoEdicion.costoUnitario);
    const costoEquivalentePreview = costoEnEdicion > 0 ? convertirAContramoneda(costoEnEdicion) : 0;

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
                            {listaCompras.length > 0 ? listaCompras.map(c => (
                                <tr key={c.id} style={{ borderBottom: '1px solid #e2e8f0', fontSize: '0.9rem' }}>
                                    <td style={{ padding: '10px 12px' }}>{new Date(c.fechaCompra).toLocaleDateString('es-VE')}</td>
                                    <td><strong>{c.proveedor?.razonsocial}</strong><br /><small style={{ color: '#64748b' }}>{c.proveedor?.rif}</small></td>
                                    <td>{c.numeroFactura}</td>
                                    <td><code>{c.numeroControl || 'N/A (M. Fiscal)'}</code></td>
                                    <td>{c.tipoMoneda || 'USD'}</td>
                                    <td style={{ textAlign: 'right', fontWeight: 'bold' }}>${fmt2(c.totalMonedaBase)}</td>
                                    <td style={{ textAlign: 'right', paddingRight: '16px', color: '#0f766e' }}>{fmt2(c.totalMonedaExt)} Bs</td>
                                    <td style={{ textAlign: 'center' }}>
                                        <button
                                            onClick={() => handleAnularCompra(c.id)}
                                            style={{ color: '#ef4444', background: 'none', border: 'none', cursor: 'pointer', fontWeight: 'bold' }}
                                        >
                                            Anular
                                        </button>
                                    </td>
                                </tr>
                            )) : (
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
                                    <select
                                        value={compra.idProveedor}
                                        onChange={(e) => setCompra({ ...compra, idProveedor: e.target.value })}
                                        style={{ width: '100%', padding: '9px', borderRadius: '5px', border: '1px solid #cbd5e1' }}
                                    >
                                        <option value="">-- Seleccione proveedor --</option>
                                        {proveedores.map(p => (
                                            <option key={p.codigoProv} value={p.codigoProv}>
                                                {p.razonsocial} ({p.rif})
                                            </option>
                                        ))}
                                    </select>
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
                                        onChange={(e) => setCompra({ ...compra, fechaEmision: e.target.value })}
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
                            <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', marginBottom: '10px' }}>
                                <h4 style={{ margin: 0, color: '#2563eb' }}>➕ Agregar Insumo / Producto</h4>
                                {prodSeleccionadoObj && (
                                    <span style={{ fontSize: '0.78rem', backgroundColor: '#eff6ff', color: '#1d4ed8', padding: '3px 8px', borderRadius: '4px', fontWeight: 'bold' }}>
                                        IVA: {prodSeleccionadoObj.porcentajeIva}% · Costo anterior: ${fmt2(prodSeleccionadoObj.costoActual)}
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

                                <div style={{ flex: '1.3 1 130px' }}>
                                    <label style={{ fontSize: '0.75rem', fontWeight: 'bold', color: '#475569' }}>
                                        Costo Unit. ({monedaFactura})
                                    </label>
                                    <input
                                        ref={inputCostoRef}
                                        type="number"
                                        step="0.0001"
                                        min="0"
                                        placeholder="0.00"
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

                            {costoEnEdicion > 0 && (
                                <div style={{
                                    marginTop: '10px', padding: '8px 12px', backgroundColor: '#f0fdf4',
                                    border: '1px solid #bbf7d0', borderRadius: '6px',
                                    display: 'flex', justifyContent: 'space-between', flexWrap: 'wrap', gap: '10px', fontSize: '0.84rem'
                                }}>
                                    <span>
                                        💱 Costo unitario equivalente: <strong style={{ color: '#15803d' }}>
                                            {monedaContraparte === 'USD' ? `$${fmt2(costoEquivalentePreview)} USD` : `${fmt2(costoEquivalentePreview)} Bs.`}
                                        </strong>
                                    </span>
                                    <span>
                                        Subtotal línea ({num(productoEdicion.cantidad)} und):{' '}
                                        <strong>{fmt2(num(productoEdicion.cantidad) * costoEnEdicion)} {monedaFactura}</strong>{' '}
                                        <span style={{ color: '#15803d', fontWeight: 'bold' }}>
                                            ({monedaContraparte === 'USD'
                                                ? `$${fmt2(convertirAUsd(num(productoEdicion.cantidad) * costoEnEdicion))} USD`
                                                : `${fmt2(convertirABs(num(productoEdicion.cantidad) * costoEnEdicion))} Bs.`})
                                        </span>
                                    </span>
                                </div>
                            )}
                        </div>
                        <div style={{ backgroundColor: 'white', borderRadius: '8px', border: '1px solid #e2e8f0', overflowX: 'auto', marginBottom: '16px' }}>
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
                                        const subLinea = round2(num(det.cantidad) * num(det.costoUnitario));
                                        const unitEquiv = convertirAContramoneda(det.costoUnitario);
                                        const subEquiv = monedaFactura === 'USD' ? convertirABs(subLinea) : convertirAUsd(subLinea);

                                        return (
                                            <tr key={index} style={{ borderBottom: '1px solid #e2e8f0' }}>
                                                <td style={{ padding: '8px 10px' }}>
                                                    <strong>{p?.nombreMostrar}</strong>
                                                    <div style={{ fontSize: '0.74rem', color: '#64748b' }}>
                                                        Cód: {p?.codigoProdOriginal} · IVA: {p?.porcentajeIva || 0}%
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
                                                    {monedaContraparte === 'USD' ? `$${fmt2(unitEquiv)}` : `${fmt2(unitEquiv)} Bs`}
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

                        {/* Selector visual tipo Switch USD / BS */}
                        <label style={{ fontSize: '0.78rem', fontWeight: 'bold', display: 'block', marginBottom: '5px' }}>Moneda de la Factura</label>
                        <div style={{ display: 'flex', gap: '8px', marginBottom: '14px' }}>
                            {[
                                { id: 'USD', label: '🇺🇸 Dólares (USD)' },
                                { id: 'BS', label: '🇻🇪 Bolívares (Bs.)' }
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

                        <label style={{ fontSize: '0.78rem', fontWeight: 'bold', display: 'block', marginBottom: '5px' }}>Tasa de Cambio Oficial (BCV)</label>
                        <select
                            value={tasaCompra}
                            onChange={(e) => setTasaCompra(num(e.target.value))}
                            style={{
                                width: '100%', padding: '9px', marginBottom: '8px', fontWeight: 'bold',
                                border: '2px solid #2563eb', borderRadius: '6px', backgroundColor: '#eff6ff'
                            }}
                        >
                            <option value={0}>-- Seleccione tasa --</option>
                            {tasasReferencia.map((t, idx) => (
                                <option key={idx} value={t.tasa}>
                                    {t.nombreTasa || t.nombre} — {fmt2(t.tasa)} Bs/$
                                </option>
                            ))}
                        </select>
                        <input
                            type="number"
                            step="0.01"
                            value={tasaCompra}
                            onChange={(e) => setTasaCompra(num(e.target.value))}
                            placeholder="O ingrese tasa manual..."
                            style={{ width: '100%', padding: '7px', marginBottom: '14px', borderRadius: '5px', border: '1px solid #cbd5e1', fontSize: '0.85rem' }}
                        />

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

                            <label style={{ fontSize: '0.78rem', fontWeight: 'bold', display: 'block', marginBottom: '4px' }}>Retención IVA (Contrib. Especial)</label>
                            <select
                                value={compra.porcentajeRetencionIva}
                                onChange={(e) => setCompra({ ...compra, porcentajeRetencionIva: num(e.target.value) })}
                                style={{ width: '100%', padding: '7px', borderRadius: '5px', border: '1px solid #cbd5e1', marginBottom: '8px', fontSize: '0.84rem' }}
                            >
                                <option value={0}>Sin retención (0%)</option>
                                <option value={75}>Retención 75% IVA</option>
                                <option value={100}>Retención 100% IVA</option>
                            </select>

                            <label style={{ display: 'flex', alignItems: 'center', gap: '6px', cursor: 'pointer', fontSize: '0.8rem', color: '#334155' }}>
                                <input
                                    type="checkbox"
                                    checked={compra.aplicaIgtf}
                                    onChange={(e) => setCompra({ ...compra, aplicaIgtf: e.target.checked })}
                                />
                                Pago en divisas sujeto a IGTF (3%)
                            </label>
                        </div>

                        {/* RESUMEN DUAL-CURRENCY */}
                        <div style={{ borderTop: '2px solid #cbd5e1', paddingTop: '10px', fontSize: '0.86rem' }}>
                            <div style={{ display: 'flex', justifyContent: 'space-between', marginBottom: '4px' }}>
                                <span>Exento:</span>
                                <span>{fmt2(totales.exentoDoc)} {monedaFactura}</span>
                            </div>
                            <div style={{ display: 'flex', justifyContent: 'space-between', marginBottom: '4px' }}>
                                <span>Base Imponible:</span>
                                <span>{fmt2(totales.baseDoc)} {monedaFactura}</span>
                            </div>
                            <div style={{ display: 'flex', justifyContent: 'space-between', marginBottom: '4px' }}>
                                <span>IVA Crédito Fiscal:</span>
                                <span>{fmt2(totales.ivaDoc)} {monedaFactura}</span>
                            </div>
                            {igtfDoc > 0 && (
                                <div style={{ display: 'flex', justifyContent: 'space-between', marginBottom: '4px', color: '#b45309' }}>
                                    <span>IGTF 3% (Gasto/Costo):</span>
                                    <span>{fmt2(igtfDoc)} {monedaFactura}</span>
                                </div>
                            )}

                            <div style={{ backgroundColor: '#e2e8f0', padding: '10px', borderRadius: '6px', marginTop: '8px' }}>
                                <div style={{ display: 'flex', justifyContent: 'space-between', fontWeight: 'bold', fontSize: '1rem', color: '#0f172a' }}>
                                    <span>TOTAL ({monedaFactura}):</span>
                                    <span>{fmt2(totalFacturaDoc)} {monedaFactura}</span>
                                </div>
                                <div style={{ display: 'flex', justifyContent: 'space-between', fontWeight: 'bold', fontSize: '0.9rem', color: '#0f766e', marginTop: '4px' }}>
                                    <span>EQUIVALENTE ({monedaContraparte}):</span>
                                    <span>
                                        {monedaContraparte === 'USD'
                                            ? `$${fmt2(convertirAUsd(totalFacturaDoc))} USD`
                                            : `${fmt2(convertirABs(totalFacturaDoc))} Bs.`}
                                    </span>
                                </div>
                            </div>

                            {ivaRetenidoDoc > 0 && (
                                <div style={{ marginTop: '8px', padding: '8px', backgroundColor: '#fef3c7', borderRadius: '6px', fontSize: '0.8rem' }}>
                                    <div style={{ display: 'flex', justifyContent: 'space-between', color: '#92400e' }}>
                                        <span>IVA Retenido ({compra.porcentajeRetencionIva}%):</span>
                                        <strong>-{fmt2(ivaRetenidoDoc)} {monedaFactura}</strong>
                                    </div>
                                    <div style={{ display: 'flex', justifyContent: 'space-between', fontWeight: 'bold', marginTop: '3px' }}>
                                        <span>Neto a Pagar Proveedor:</span>
                                        <span>{fmt2(netoAPagarProveedorDoc)} {monedaFactura}</span>
                                    </div>
                                </div>
                            )}
                        </div>
                    </div>
                </div>
            ) : (
                <div className="confirmar-precios">
                    <div style={{ backgroundColor: '#fff7ed', padding: '12px', borderRadius: '6px', marginBottom: '15px', fontSize: '0.88rem', border: '1px solid #fed7aa' }}>
                        ℹ️ La factura ya quedó contabilizada a tasa fiscal BCV. Aquí puedes ajustar los <strong>Precios de Venta (USD)</strong> tomando como piso el costo de reposición.
                    </div>

                    {propuestas.map((p, i) => {
                        const tasaReferenciaUSDT = num(tasasReferencia.find(t => String(t.nombreTasa || t.nombre).toUpperCase().includes("USDT"))?.tasa) || tasaActiva;
                        return (
                            <div key={i} style={{ backgroundColor: 'white', padding: '15px', borderRadius: '8px', marginBottom: '12px', border: '1px solid #fed7aa' }}>
                                <div style={{ display: 'flex', justifyContent: 'space-between', marginBottom: '10px', flexWrap: 'wrap', gap: '8px' }}>
                                    <strong>{p.descripcion}</strong>
                                    <div style={{ textAlign: 'right', fontSize: '0.84rem' }}>
                                        <span style={{ color: '#64748b' }}>Factura: {fmt2(p.costoFacturaOriginal)} {p.monedaOriginal} · </span>
                                        <span style={{ color: '#0f766e' }}>Contable BCV: ${fmt2(p.costoContableBcvUsd)} · </span>
                                        <strong style={{ color: '#2563eb' }}>Base Reposición: ${fmt2(p.nuevoCostoBase)}</strong>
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
        </div>
    );
};

export default Compras;