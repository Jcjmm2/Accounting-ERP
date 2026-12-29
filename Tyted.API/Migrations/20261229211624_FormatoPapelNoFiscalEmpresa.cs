using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Tyted.API.Migrations
{
    /// <inheritdoc />
    public partial class FormatoPapelNoFiscalEmpresa : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "FormatoPapelNoFiscal",
                table: "Empresa",
                type: "character varying(15)",
                maxLength: 15,
                nullable: false,
                defaultValue: "80MM");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "FormatoPapelNoFiscal",
                table: "Empresa");
        }
    }
}
