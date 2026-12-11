using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BarberApp.Infrastructure.Migrations;

public partial class AddDuracaoAgendada : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<int>(
            name: "DuracaoAgendadaMinutos",
            table: "Agendamentos",
            type: "integer",
            nullable: true);

        // Estimativa autorizada somente para o histórico local descartável, sem duração original.
        migrationBuilder.Sql("""
            UPDATE "Agendamentos" AS a
            SET "DuracaoAgendadaMinutos" = s."DuracaoMinuto"
            FROM "Servicos" AS s
            WHERE a."ServicoId" = s."Id"
            """);

        migrationBuilder.AddCheckConstraint(
            name: "CK_Agendamentos_DuracaoAgendadaValida",
            table: "Agendamentos",
            sql: "\"DuracaoAgendadaMinutos\" IS NULL OR \"DuracaoAgendadaMinutos\" BETWEEN 1 AND 480");
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropCheckConstraint(
            name: "CK_Agendamentos_DuracaoAgendadaValida",
            table: "Agendamentos");

        migrationBuilder.DropColumn(
            name: "DuracaoAgendadaMinutos",
            table: "Agendamentos");
    }
}
