using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Tyted.API.Migrations
{
    /// <inheritdoc />
    public partial class AgregarFechaRegistroEmpresaIdTasaDeCambio : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<string>(
                name: "NombreTasa",
                table: "TasaDeCambio",
                type: "character varying(50)",
                maxLength: 50,
                nullable: false,
                defaultValue: "",
                oldClrType: typeof(string),
                oldType: "character varying(50)",
                oldMaxLength: 50,
                oldNullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "MonedaOrigen",
                table: "TasaDeCambio",
                type: "character varying(10)",
                maxLength: 10,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "text",
                oldNullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "MonedaDestino",
                table: "TasaDeCambio",
                type: "character varying(10)",
                maxLength: 10,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "text",
                oldNullable: true);

            migrationBuilder.AddColumn<int>(
                name: "EmpresaId",
                table: "TasaDeCambio",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "FechaRegistro",
                table: "TasaDeCambio",
                type: "timestamp without time zone",
                nullable: false,
                defaultValue: new DateTime(1, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified));

            migrationBuilder.CreateIndex(
                name: "IX_TasaDeCambio_NombreTasa_FechaVigencia",
                table: "TasaDeCambio",
                columns: new[] { "NombreTasa", "FechaVigencia" },
                unique: true,
                filter: "\"EmpresaId\" IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_TasaDeCambio_NombreTasa_FechaVigencia_EmpresaId",
                table: "TasaDeCambio",
                columns: new[] { "NombreTasa", "FechaVigencia", "EmpresaId" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_TasaDeCambio_NombreTasa_FechaVigencia",
                table: "TasaDeCambio");

            migrationBuilder.DropIndex(
                name: "IX_TasaDeCambio_NombreTasa_FechaVigencia_EmpresaId",
                table: "TasaDeCambio");

            migrationBuilder.DropColumn(
                name: "EmpresaId",
                table: "TasaDeCambio");

            migrationBuilder.DropColumn(
                name: "FechaRegistro",
                table: "TasaDeCambio");

            migrationBuilder.AlterColumn<string>(
                name: "NombreTasa",
                table: "TasaDeCambio",
                type: "character varying(50)",
                maxLength: 50,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "character varying(50)",
                oldMaxLength: 50);

            migrationBuilder.AlterColumn<string>(
                name: "MonedaOrigen",
                table: "TasaDeCambio",
                type: "text",
                nullable: true,
                oldClrType: typeof(string),
                oldType: "character varying(10)",
                oldMaxLength: 10,
                oldNullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "MonedaDestino",
                table: "TasaDeCambio",
                type: "text",
                nullable: true,
                oldClrType: typeof(string),
                oldType: "character varying(10)",
                oldMaxLength: 10,
                oldNullable: true);
        }
    }
}
