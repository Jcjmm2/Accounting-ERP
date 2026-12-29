using Microsoft.EntityFrameworkCore;
using Npgsql;
using Tyted.API.Data; 
using Tyted.API.Services;
using Tyted.API.Services.ImprentaDigital;
using System.Globalization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Localization;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.IdentityModel.Tokens;
using System.Text;
using Scalar.AspNetCore;
using QuestPDF.Infrastructure;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;
using Tyted.API.Helpers;
using Tyted.API.Middleware;

// ===========================================================================
// COMPATIBILIDAD DE FECHAS (PostgreSQL)
// ===========================================================================
// El código histórico usa DateTime.Now/Today (Kind=Unspecified/Local) y
// SQL Server guardaba "datetime" naive. Para conservar EXACTAMENTE la misma
// semántica en PostgreSQL (columnas timestamp without time zone, escritura y
// lectura sin conversión horaria), se activa el comportamiento legacy de
// Npgsql ANTES de crear el builder. Sin él, Npgsql 6+ escribiría/timestampz
// y convertiría a UTC, desplazando 4 horas todas las fechas de Venezuela.
AppContext.SetSwitch("Npgsql.EnableLegacyTimestampBehavior", true);

var builder = WebApplication.CreateBuilder(args);

// Tamaño máximo del cuerpo de petición: 2 MB (anti DoS por payloads gigantes;
// nginx aplica exactamente el mismo límite en el borde: client_max_body_size).
builder.WebHost.ConfigureKestrel(o => o.Limits.MaxRequestBodySize = 2 * 1024 * 1024);

// =========================================================================
// 1. REGISTRO DEL CONTEXTO DE LA BASE DE DATOS
// =========================================================================
builder.Services.AddDbContext<TytedContext>(options =>
{
    var connectionString = builder.Configuration.GetConnectionString("DefaultConnection");
    options.UseNpgsql(connectionString);
});

// Persistencia de llaves de cifrado DataProtection en PostgreSQL (tabla DataProtectionKeys)
// para que las claves API de Imprenta Digital sigan descifrándose tras redeploys en Docker/Coolify.
builder.Services.AddDataProtection()
    .SetApplicationName("TytedERP")
    .PersistKeysToDbContext<TytedContext>();

builder.Services.AddHttpClient("TFHKA", client =>
{
    client.Timeout = TimeSpan.FromSeconds(25);
    client.DefaultRequestHeaders.Accept.ParseAdd("application/json");
});

// =========================================================================
// 1b. RATE LIMITING (anti-flood y fuerza bruta)
// =========================================================================
// Partición por cliente: nginx envía la IP real en X-Real-IP (la API solo es
// alcanzable desde la red interna del compose, así que ese header es confiable);
// sin proxy (dotnet run en desarrollo) se usa la IP de conexión. Cada cliente
// recibe su propia cuota: un atacante no puede consumirla de otros usuarios.
static string IpCliente(HttpContext ctx) => IpClienteHelper.ObtenerIpCliente(ctx);

builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.OnRejected = async (ctx, ct) =>
    {
        ctx.HttpContext.Response.ContentType = "application/json";
        await ctx.HttpContext.Response.WriteAsync(
            "{\"message\":\"Demasiadas solicitudes. Intente de nuevo en unos segundos.\",\"status\":429}", ct);
    };

    // Ventana global por cliente: 600 req/min (coherente con los 10 r/s de nginx)
    options.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(ctx =>
        RateLimitPartition.GetFixedWindowLimiter(IpCliente(ctx), _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = 600,
            Window = TimeSpan.FromMinutes(1),
            QueueLimit = 0
        }));

    // Política estricta del login (fuerza bruta): 10 intentos/min por cliente.
    // Se aplica con [EnableRateLimiting("login")] en UsuariosController.Login.
    options.AddPolicy("login", ctx =>
        RateLimitPartition.GetFixedWindowLimiter(IpCliente(ctx), _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = 10,
            Window = TimeSpan.FromMinutes(1),
            QueueLimit = 0
        }));
});

// =========================================================================
// 2. CONFIGURACIÓN DE AUTENTICACIÓN JWT
// =========================================================================
var jwtKey = builder.Configuration["Jwt:Key"];
if (string.IsNullOrWhiteSpace(jwtKey) || jwtKey.Length < 32)
{
    throw new InvalidOperationException(
        "Falta 'Jwt:Key' o es demasiado corta (mínimo 32 caracteres). " +
        "Por seguridad NO se guarda en appsettings.json (ese archivo va en git). " +
        "Configúrala con: dotnet user-secrets set \"Jwt:Key\" \"<clave aleatoria de 48+ caracteres>\" " +
        "o con la variable de entorno Jwt__Key.");
}
var keyBytes = Encoding.UTF8.GetBytes(jwtKey);

builder.Services.AddAuthentication(options =>
{
    options.DefaultAuthenticateScheme = JwtBearerDefaults.AuthenticationScheme;
    options.DefaultChallengeScheme = JwtBearerDefaults.AuthenticationScheme;
})
.AddJwtBearer(options =>
{
    options.TokenValidationParameters = new TokenValidationParameters
    {
        ValidateIssuerSigningKey = true,
        IssuerSigningKey = new SymmetricSecurityKey(keyBytes),
        ValidateIssuer = false,
        ValidateAudience = false,
        ClockSkew = TimeSpan.Zero
    };
});

// =========================================================================
// 3. REGISTRO DE SERVICIOS
// =========================================================================
builder.Services.AddScoped<CompraService>();
builder.Services.AddScoped<VentaService>();
builder.Services.AddScoped<ConfigService>();
builder.Services.AddScoped<CorrelativoService>();
builder.Services.AddScoped<TasaService>(); 
builder.Services.AddScoped<PedidoService>();
builder.Services.AddScoped<NotaEntregaService>();
builder.Services.AddScoped<IReportService, ReportService>();
builder.Services.AddScoped<EstadisticasService>();
builder.Services.AddScoped<PlanCuentasService>();
builder.Services.AddScoped<AsientoContableService>();
builder.Services.AddScoped<PeriodoContableService>();
builder.Services.AddScoped<ReportesContablesService>();
// Integración administrativo-contable (plan BE-F4): mapping de cuentas VEN-NIF
// para el motor de asientos automáticos de ventas y compras. Se lee de
// appsettings.json → "Contabilidad:Mapping" con defaults del plan base.
builder.Services.AddSingleton(
    builder.Configuration.GetSection("Contabilidad:Mapping").Get<MappingContable>() ?? new MappingContable());
builder.Services.AddScoped<MotorAsientosAutomaticos>();
// Fiscal F2: retenciones de IVA emitidas con correlativo SENIAT
builder.Services.AddScoped<RetencionIvaService>();
// Fiscal: retenciones de IVA recibidas de clientes + Libro de Ventas unificado
builder.Services.AddScoped<RetencionIvaRecibidaService>();
builder.Services.AddScoped<LibroVentasService>();
builder.Services.AddScoped<ReporteCajaService>();
// Fiscal: retenciones de ISLR emitidas (monto retenido congelado en Bs.)
builder.Services.AddScoped<IMotorCalculoIslrService, MotorCalculoIslrService>();
builder.Services.AddScoped<RetencionIslrService>();
// Motor unificado de pagos a proveedores (CxP + Compras + Gastos + Bancos + Retenciones)
builder.Services.AddScoped<PagosProveedorService>();
// Multi-empresa (multi-tenant): autorización central por empresa (AdministradorSistema ve todas)
builder.Services.AddScoped<EmpresaAccessService>();
// Fiscal: gastos declarativos (sin inventario) con contabilización automática
builder.Services.AddScoped<GastoService>();
builder.Services.AddScoped<ValidadorDuplicadoFiscalCompraService>();
// Bancos y conciliación bancaria (auxiliar multimoneda)
builder.Services.AddScoped<BancosService>();
// Cesión de cartera y factoring indexado (Cashea)
builder.Services.AddScoped<CasheaService>();
builder.Services.AddScoped<CasheaExcelParserService>();
// Captura automática de tasas oficiales del BCV (leer en backend, no en el navegador)
builder.Services.AddScoped<BcvTasaService>();
builder.Services.AddScoped<IBcvVigenteProvider, BcvVigenteLiveService>();
builder.Services.AddScoped<HistoriaClinicaService>();
builder.Services.AddScoped<AuditoriaExpedienteCxcService>();
builder.Services.AddScoped<TfhkaImprentaProvider>();
builder.Services.AddScoped<IImprentaDigitalProvider>(sp => sp.GetRequiredService<TfhkaImprentaProvider>());
builder.Services.AddScoped<ImprentaDigitalService>();
builder.Services.AddSingleton<PresenciaUsuariosService>();
builder.Services.AddScoped<IRespaldosBdService, RespaldosBdService>();
builder.Services.AddHostedService<BcvTasaBackgroundService>();
builder.Services.AddHostedService<BcvSyncBackgroundService>();
builder.Services.AddHostedService<ImprentaDigitalRetryService>();

// =========================================================================
// 4. CONFIGURACIÓN CORS (Actualizada)
// =========================================================================
QuestPDF.Settings.License = QuestPDF.Infrastructure.LicenseType.Community;
builder.Services.AddControllers()
    .AddJsonOptions(options =>
    {
        // 1. Evita errores de ciclos infinitos en relaciones anidadas (Pedido -> Detalle -> Producto)
        options.JsonSerializerOptions.ReferenceHandler = System.Text.Json.Serialization.ReferenceHandler.IgnoreCycles;
        
        // 2. Hace que no importe si el JSON viene como "descripcion" o "Descripcion"
        options.JsonSerializerOptions.PropertyNameCaseInsensitive = true;
        
        // 3. (Opcional) Mantiene las mayúsculas/minúsculas tal cual están en C# 
        // options.JsonSerializerOptions.PropertyNamingPolicy = null; 
    })
    .ConfigureApiBehaviorOptions(options =>
    {
        options.SuppressModelStateInvalidFilter = true;
    });

builder.Services.AddEndpointsApiExplorer();
builder.Services.AddOpenApi(options =>
{
    options.AddDocumentTransformer((document, context, cancellationToken) =>
    {
        document.Info.Title = "Tyted API";
        document.Info.Version = "v1";
        return Task.CompletedTask;
    });
});

// Orígenes permitidos leídos de la configuración (appsettings.json o variables de entorno:
// AllowedOrigins__0, AllowedOrigins__1, ...). Nunca se combina un origen abierto con
// AllowCredentials: eso permitiría a cualquier sitio hacer peticiones autenticadas.
var allowedOrigins = builder.Configuration.GetSection("AllowedOrigins").Get<string[]>() ?? Array.Empty<string>();
if (allowedOrigins.Length == 0)
{
    throw new InvalidOperationException(
        "No hay orígenes CORS configurados. Define la sección 'AllowedOrigins' en appsettings.json " +
        "o usa variables de entorno (ej: AllowedOrigins__0=http://localhost:5173).");
}

builder.Services.AddCors(options =>
{
    options.AddPolicy("TytedPolicy", policy =>
    {
        policy.WithOrigins(allowedOrigins)
              .AllowAnyMethod()
              .AllowAnyHeader()
              .SetPreflightMaxAge(TimeSpan.FromMinutes(10));
    });
});


var app = builder.Build();

// Manejador de errores GLOBAL (primero en la cadena: envuelve todo). En
// producción responde JSON con mensaje GENÉRICO (sin filtrar detalles internos);
// el detalle queda en el log vía ILogger.
app.UseMiddleware<ErrorHandlerMiddleware>();

// Inicialización de DB
using (var scope = app.Services.CreateScope())
{
    var services = scope.ServiceProvider;
    try
    {
        var context = services.GetRequiredService<TytedContext>();
        DbInitializer.Initialize(context, app.Environment.IsDevelopment());
    }
    catch (Exception ex)
    {
        var logger = services.GetRequiredService<ILogger<Program>>();
        logger.LogError(ex, "Ocurrió un error al sembrar la base de datos.");
    }
}

// =========================================================================
// 6. MIDDLEWARES (Orden de ejecución crítico)
// =========================================================================

// Localización
var defaultCulture = new CultureInfo("en-US");
var localizationOptions = new RequestLocalizationOptions
{
    DefaultRequestCulture = new RequestCulture(defaultCulture),
    SupportedCultures = new List<CultureInfo> { defaultCulture },
    SupportedUICultures = new List<CultureInfo> { defaultCulture }
};
app.UseRequestLocalization(localizationOptions);

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
    app.MapScalarApiReference(options => 
    {
        options.WithTitle("Tyted API - Gestión en Dólares")
               .WithTheme(ScalarTheme.Moon)
               .WithDefaultHttpClient(ScalarTarget.CSharp, ScalarClient.HttpClient);
    });
}

// 1. CORS debe ir antes que cualquier ruta o autorización
app.UseCors("TytedPolicy");

// 1b. Rate limiting: después de CORS (el preflight no consume cuota) y antes
// de autenticación. Las políticas por endpoint ([EnableRateLimiting]) se
// resuelven contra la ruta ya emparejada.
app.UseRateLimiter();


// 2. Autenticación y Autorización (Descoméntalos si vas a usar seguridad JWT)
app.UseAuthentication();
app.UseAuthorization();
app.UseMiddleware<PresenciaUsuariosMiddleware>();

// Health check del orquestador (docker compose / Coolify): responde siempre
// 200 si la API está viva. Se sirve también desde nginx (location = /health).
app.MapGet("/health", () => Results.Ok(new { status = "ok" }));

// 3. Mapeo de Controladores
app.MapControllers();

app.Run();