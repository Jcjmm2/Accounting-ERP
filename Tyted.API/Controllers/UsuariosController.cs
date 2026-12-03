using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using Tyted.API.Data;
using Tyted.API.Models;
using Tyted.API.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.RateLimiting;
using System.Security.Cryptography;

namespace Tyted.API.Controllers
{
    [Route("api/[controller]")]
    [ApiController]
    [Authorize]
    public class UsuariosController : ControllerBase
    {
        private readonly TytedContext _context;
        private readonly IConfiguration _config;
        private readonly EmpresaAccessService _access;

        public UsuariosController(TytedContext context, IConfiguration config, EmpresaAccessService access)
        {
            _context = context;
            _config = config;
            _access = access;
        }

        // 1. OBTENER LISTA DE USUARIOS (READ) — con sus empresas asignadas
        // proyectadas a un DTO seguro (sin PasswordHash).
        [HttpGet]
        public async Task<ActionResult<IEnumerable<UsuarioListDto>>> GetUsuarios()
        {
            var usuarioActualId = _access.GetUsuarioId(User);
            if (!usuarioActualId.HasValue)
                return Unauthorized();

            var esSistema = await _access.EsAdminSistemaAsync(User);
            var empresasAdministrables = new List<int>();
            if (!esSistema)
            {
                var permitidas = await _access.EmpresasPermitidasAsync(usuarioActualId.Value) ?? new List<int>();
                foreach (var empresaId in permitidas)
                {
                    try
                    {
                        await _access.ValidarAccesoYRolAsync(User, empresaId, "AdminEmpresa");
                        empresasAdministrables.Add(empresaId);
                    }
                    catch (ForbiddenAccessException)
                    {
                    }
                }
                if (empresasAdministrables.Count == 0)
                    return Forbid();
            }

            var query = _context.Usuarios.AsNoTracking().AsQueryable();
            if (!esSistema)
                query = query.Where(u => u.EmpresasAsignadas.Any(ue =>
                    ue.Activo && empresasAdministrables.Contains(ue.EmpresaId)));

            var usuarios = await query
                .AsNoTracking()
                .Select(u => new UsuarioListDto
                {
                    Id = u.Id,
                    Username = u.Username,
                    NombreCompleto = u.NombreCompleto,
                    Rol = u.Rol,
                    Activo = u.Activo,
                    EmpresaPredeterminadaId = u.EmpresaPredeterminadaId,
                    EmpresasPermitidas = u.EmpresasAsignadas != null
                        ? u.EmpresasAsignadas.Select(ue => new UsuarioEmpresaAsignacionDto
                        {
                            EmpresaId = ue.EmpresaId,
                            RolEnEmpresa = ue.RolEnEmpresa,
                            Activo = ue.Activo
                        }).ToList()
                        : new List<UsuarioEmpresaAsignacionDto>()
                })
                .ToListAsync();

            return Ok(usuarios);
        }

        // 2. REGISTRO DE USUARIOS (CREATE) - Ahora usa DTO para seguridad
        [HttpPost("registrar")]
        [AllowAnonymous] // Solo admite crear el PRIMER usuario; después exige admin (ver lógica interna)
        public async Task<IActionResult> Registrar([FromBody] RegistroUsuarioDto dto)
        {
            var hayUsuarios = await _context.Usuarios.AnyAsync();

            // Bootstrap: sin usuarios en la BD se permite crear la primera cuenta sin token,
            // y siempre como administrador. En adelante el alta exige un administrador
            // autenticado (evita que cualquiera cree cuentas con privilegios).
            if (hayUsuarios)
            {
                if (User?.Identity?.IsAuthenticated != true) return Forbid();
            }

            if (await _context.Usuarios.AnyAsync(u => u.Username == dto.Username))
                return BadRequest("El nombre de usuario ya existe.");

            // MULTI-EMPRESA: normalizar asignaciones (ID + RolEnEmpresa + Activo).
            // Si el cliente NO envía empresas (registro por API o primer usuario
            // bootstrap), se asigna por defecto la EMPRESA MODELO (ajuste
            // EmpresaModeloId → fallback: primera empresa) con rol heredado del
            // usuario y Activo=true.
            var asignaciones = NormalizarAsignaciones(dto.EmpresasPermitidas);
            var empresas = asignaciones.Select(a => a.EmpresaId).Distinct().ToList();
            if (empresas.Count == 0)
            {
                var empresaModeloId = await ResolverEmpresaModeloIdAsync();
                if (empresaModeloId.HasValue)
                {
                    asignaciones.Add(new UsuarioEmpresaAsignacionDto
                    {
                        EmpresaId = empresaModeloId.Value,
                        RolEnEmpresa = dto.Rol,
                        Activo = true
                    });
                    empresas.Add(empresaModeloId.Value);
                }
            }
            if (empresas.Count == 0)
                return BadRequest("Debe asignar al menos una empresa al usuario.");
            // Sin predeterminada explícita se usa la primera asignada (la modelo
            // cuando vino vacío); si viene inválida, se rechaza sin silenciar.
            if (!dto.EmpresaPredeterminadaId.HasValue)
                dto.EmpresaPredeterminadaId = empresas[0];
            else if (!empresas.Contains(dto.EmpresaPredeterminadaId.Value))
                return BadRequest("La empresa predeterminada debe estar entre las empresas asignadas.");

            // ANTI-ESCALACIÓN: un Administrador (no Sistema) no puede crear usuarios
            // con rol AdministradorSistema.
            var esSistema = User?.Identity?.IsAuthenticated == true
                && await _access.EsAdminSistemaAsync(User);
            if (hayUsuarios && !esSistema)
                await ValidarAutoridadSobreEmpresasAsync(empresas);

            if (!esSistema && dto.Rol == "AdministradorSistema")
                return Forbid();

            var usuario = new Usuario
            {
                Username = dto.Username,
                NombreCompleto = dto.NombreCompleto,
                Rol = hayUsuarios ? dto.Rol : "AdministradorSistema", // 1er usuario siempre admin
                Activo = dto.Activo,
                PasswordHash = BCrypt.Net.BCrypt.HashPassword(dto.Password),
                EmpresaPredeterminadaId = dto.EmpresaPredeterminadaId,
                EmpresasAsignadas = asignaciones.Select(a => new UsuarioEmpresa
                {
                    EmpresaId = a.EmpresaId,
                    RolEnEmpresa = a.RolEnEmpresa ?? string.Empty,
                    Activo = a.Activo
                }).ToList()
            };
            
            _context.Usuarios.Add(usuario);
            await _context.SaveChangesAsync();

            return Ok(new { message = "Usuario creado exitosamente" });
        }

        // 3. EDITAR USUARIO (UPDATE) — incluye reemplazo de empresas asignadas
        [HttpPut("{id}")]
        public async Task<IActionResult> UpdateUsuario(int id, [FromBody] UpdateUsuarioDto dto)
        {
            var usuario = await _context.Usuarios.FindAsync(id);
            if (usuario == null) return NotFound("Usuario no encontrado.");

            // MULTI-EMPRESA: validar asignaciones (mismo criterio que en el alta).
            var asignaciones = NormalizarAsignaciones(dto.EmpresasPermitidas);
            var empresas = asignaciones.Select(a => a.EmpresaId).Distinct().ToList();
            if (empresas.Count == 0)
                return BadRequest("Debe asignar al menos una empresa al usuario.");
            if (!dto.EmpresaPredeterminadaId.HasValue || !empresas.Contains(dto.EmpresaPredeterminadaId.Value))
                return BadRequest("La empresa predeterminada debe estar entre las empresas asignadas.");

            // ANTI-ESCALACIÓN: un Administrador (no Sistema) no puede asignar el
            // rol AdministradorSistema ni modificar a un AdministradorSistema.
            var esSistema = await _access.EsAdminSistemaAsync(User);
            if (!esSistema)
            {
                var asignacionesActuales = await _context.UsuariosEmpresas
                    .Where(ue => ue.UsuarioId == id)
                    .Select(ue => ue.EmpresaId)
                    .ToListAsync();
                await ValidarAutoridadSobreEmpresasAsync(asignacionesActuales.Concat(empresas));

                if (dto.Rol == "AdministradorSistema" || usuario.Rol == "AdministradorSistema")
                    return Forbid();
            }

            // Actualizamos campos básicos
            usuario.NombreCompleto = dto.NombreCompleto;
            usuario.Rol = dto.Rol;
            usuario.Activo = dto.Activo;
            usuario.EmpresaPredeterminadaId = dto.EmpresaPredeterminadaId;

            // Solo actualizamos contraseña si el usuario escribió una nueva
            if (!string.IsNullOrEmpty(dto.Password))
            {
                usuario.PasswordHash = BCrypt.Net.BCrypt.HashPassword(dto.Password);
            }

            _context.Entry(usuario).State = EntityState.Modified;

            // Reemplazamos la colección de empresas asignadas (borra las viejas,
            // inserta las nuevas) en la misma transacción de SaveChanges.
            var viejas = await _context.UsuariosEmpresas
                .Where(ue => ue.UsuarioId == id)
                .ToListAsync();
            _context.UsuariosEmpresas.RemoveRange(viejas);
            foreach (var a in asignaciones)
                _context.UsuariosEmpresas.Add(new UsuarioEmpresa
                {
                    UsuarioId = id,
                    EmpresaId = a.EmpresaId,
                    RolEnEmpresa = a.RolEnEmpresa ?? string.Empty,
                    Activo = a.Activo
                });

            await _context.SaveChangesAsync();

            return Ok(new { message = "Usuario actualizado correctamente" });
        }

        // 4. ELIMINAR USUARIO (DELETE)
        [HttpDelete("{id}")]
        public async Task<IActionResult> DeleteUsuario(int id)
        {
            var usuario = await _context.Usuarios.FindAsync(id);
            if (usuario == null) return NotFound("Usuario no encontrado.");

            if (!await _access.EsAdminSistemaAsync(User))
            {
                var empresasAsignadas = await _context.UsuariosEmpresas
                    .Where(ue => ue.UsuarioId == id)
                    .Select(ue => ue.EmpresaId)
                    .ToListAsync();
                await ValidarAutoridadSobreEmpresasAsync(empresasAsignadas);
            }

            // Opcional: Evitar que se borre a sí mismo o al admin principal
            // if (usuario.Username == "admin") return BadRequest("No se puede eliminar al admin principal.");

            _context.Usuarios.Remove(usuario);
            await _context.SaveChangesAsync();

            return Ok(new { message = "Usuario eliminado correctamente" });
        }

        private async Task ValidarAutoridadSobreEmpresasAsync(IEnumerable<int> empresas)
        {
            var ids = empresas.Distinct().ToList();
            if (ids.Count == 0)
                throw new ForbiddenAccessException("No hay empresas activas sobre las que pueda administrar usuarios.");

            foreach (var empresaId in ids)
                await _access.ValidarAccesoYRolAsync(User, empresaId, "AdminEmpresa");
        }

        // 5. LOGIN
        [HttpPost("login")]
        [AllowAnonymous]
        [EnableRateLimiting("login")] // 10 intentos/min por IP (política "login" en Program.cs)
        public async Task<IActionResult> Login([FromBody] LoginDto login)
        {
            // Anti fuerza bruta por CUENTA: tras varios fallos consecutivos la
            // cuenta se bloquea temporalmente (complementa el rate limit por IP).
            if (LoginBloqueo.EstaBloqueado(login.Username, out var restante))
            {
                return StatusCode(StatusCodes.Status429TooManyRequests,
                    $"Cuenta bloqueada por demasiados intentos fallidos. Intente de nuevo en {(int)Math.Ceiling(restante.TotalMinutes)} minuto(s).");
            }

            var usuario = await _context.Usuarios
                .FirstOrDefaultAsync(u => u.Username == login.Username && u.Activo);

            if (usuario == null)
            {
                LoginBloqueo.RegistrarFallo(login.Username);
                return Unauthorized("Credenciales incorrectas.");
            }

            if (!usuario.Activo)
                return Unauthorized("Usuario inactivo. Contacte al administrador.");

            if (!BCrypt.Net.BCrypt.Verify(login.Password, usuario.PasswordHash))
            {
                LoginBloqueo.RegistrarFallo(login.Username);
                return Unauthorized("Credenciales incorrectas.");
            }

            // Éxito: reinicia el contador de fallos de la cuenta.
            LoginBloqueo.Reiniciar(usuario.Username);

            var token = GenerarJwtToken(usuario);

            return Ok(new { 
                token = token, 
                usuario = usuario.Username, 
                rol = usuario.Rol 
            });
        }

        /// <summary>
        /// Empresa modelo (plantilla) del sistema: la que indica el ajuste global
        /// EmpresaModeloId; si no existe o apunta a una empresa borrada, la
        /// primera de la BD. Null sólo si la BD no tiene empresas.
        /// </summary>
        private async Task<int?> ResolverEmpresaModeloIdAsync()
        {
            var ajuste = await _context.EmpresaConfigs
                .AsNoTracking()
                .FirstOrDefaultAsync(c => c.EmpresaId == null && c.Clave == "EmpresaModeloId");

            if (ajuste != null && int.TryParse(ajuste.Valor, out var id) && id > 0
                && await _context.Empresa.AnyAsync(e => e.Id == id))
                return id;

            return await _context.Empresa.OrderBy(e => e.Id).Select(e => (int?)e.Id).FirstOrDefaultAsync();
        }

        /// <summary>
        /// Convierte la lista de asignaciones recibida a una forma canónica:
        /// deduplica por EmpresaId (prevalece la primera aparición), descarta
        /// empresas con Id inválido y rellena los campos opcionales
        /// (RolEnEmpresa a cadena vacía, Activo a true). Soporta tanto el formato
        /// legacy (lista de IDs) como el nuevo (objetos con rol por empresa).
        /// </summary>
        private static List<UsuarioEmpresaAsignacionDto> NormalizarAsignaciones(
            List<UsuarioEmpresaAsignacionDto>? asignaciones)
        {
            var resultado = new List<UsuarioEmpresaAsignacionDto>();
            var vistos = new HashSet<int>();
            foreach (var a in (asignaciones ?? new List<UsuarioEmpresaAsignacionDto>()))
            {
                if (a.EmpresaId <= 0 || !vistos.Add(a.EmpresaId)) continue;
                resultado.Add(new UsuarioEmpresaAsignacionDto
                {
                    EmpresaId = a.EmpresaId,
                    RolEnEmpresa = a.RolEnEmpresa ?? string.Empty,
                    Activo = a.Activo
                });
            }
            return resultado;
        }

        private string GenerarJwtToken(Usuario usuario)
        {
            var claims = new[]
            {
                new Claim(ClaimTypes.NameIdentifier, usuario.Id.ToString()),
                new Claim(ClaimTypes.Name, usuario.Username),
                new Claim(ClaimTypes.Role, usuario.Rol)
            };

            var jwtKey = _config["Jwt:Key"];
            if (string.IsNullOrEmpty(jwtKey) || jwtKey.Length < 32)
            {
                throw new Exception("ERROR DE SEGURIDAD: La clave JWT no está configurada en el entorno o es demasiado corta.");
            }

            var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtKey));
            var creds = new SigningCredentials(key, SecurityAlgorithms.HmacSha256);

            var token = new JwtSecurityToken(
                issuer: null,
                audience: null,
                claims: claims,
                expires: DateTime.Now.AddHours(8),
                signingCredentials: creds
            );

            return new JwtSecurityTokenHandler().WriteToken(token);
        }
    }

    // --- DTOs PARA MANEJAR DATOS SEGUROS ---
    public class LoginDto
    {
        public string Username { get; set; } = string.Empty;
        public string Password { get; set; } = string.Empty;
    }

    public class RegistroUsuarioDto
    {
        public string Username { get; set; }
        public string Password { get; set; }
        public string NombreCompleto { get; set; }
        public string Rol { get; set; }
        public bool Activo { get; set; }
        // MULTI-EMPRESA: asignaciones detalladas (empresa + rol en empresa + activo).
        public List<UsuarioEmpresaAsignacionDto>? EmpresasPermitidas { get; set; }
        public int? EmpresaPredeterminadaId { get; set; }
    }

    public class UpdateUsuarioDto
    {
        public string NombreCompleto { get; set; }
        public string Rol { get; set; }
        public bool Activo { get; set; }
        public string? Password { get; set; } // Opcional al editar
        // MULTI-EMPRESA
        public List<UsuarioEmpresaAsignacionDto>? EmpresasPermitidas { get; set; }
        public int? EmpresaPredeterminadaId { get; set; }
    }

    /// <summary>DTO de salida de la lista de usuarios (sin PasswordHash).</summary>
    public class UsuarioListDto
    {
        public int Id { get; set; }
        public string Username { get; set; } = string.Empty;
        public string NombreCompleto { get; set; } = string.Empty;
        public string Rol { get; set; } = string.Empty;
        public bool Activo { get; set; }
        public int? EmpresaPredeterminadaId { get; set; }
        public List<UsuarioEmpresaAsignacionDto> EmpresasPermitidas { get; set; } = new();
    }

    /// <summary>
    /// Asignación de una empresa a un usuario con su rol y estado específicos
    /// dentro de esa empresa (RBAC por empresa, nivel 2 de aislamiento).
    /// </summary>
    public class UsuarioEmpresaAsignacionDto
    {
        public int EmpresaId { get; set; }
        public string? RolEnEmpresa { get; set; } = string.Empty;
        public bool Activo { get; set; } = true;
    }
}