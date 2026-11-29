using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Tyted.API.Migrations
{
    /// <inheritdoc />
    public partial class AgregarTipoPerfilYRolEnEmpresa : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "Activo",
                table: "UsuariosEmpresas",
                type: "boolean",
                nullable: false,
                defaultValue: true);

            migrationBuilder.AddColumn<string>(
                name: "RolEnEmpresa",
                table: "UsuariosEmpresas",
                type: "character varying(50)",
                maxLength: 50,
                nullable: true,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "TipoPerfil",
                table: "Empresa",
                type: "character varying(50)",
                maxLength: 50,
                nullable: false,
                defaultValue: "CONTABLE");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "Activo",
                table: "UsuariosEmpresas");

            migrationBuilder.DropColumn(
                name: "RolEnEmpresa",
                table: "UsuariosEmpresas");

            migrationBuilder.DropColumn(
                name: "TipoPerfil",
                table: "Empresa");
        }
    }
}
