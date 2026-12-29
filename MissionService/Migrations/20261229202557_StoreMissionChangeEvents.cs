using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MissionService.Migrations
{
    /// <inheritdoc />
    public partial class StoreMissionChangeEvents : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "MissionEvents",
                columns: table => new
                {
                    Id = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    MissionId = table.Column<int>(type: "int", nullable: false),
                    Title = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    Description = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: false),
                    Type = table.Column<int>(type: "int", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    Published = table.Column<bool>(type: "bit", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MissionEvents", x => x.Id);
                    table.ForeignKey(
                        name: "FK_MissionEvents_Missions_MissionId",
                        column: x => x.MissionId,
                        principalTable: "Missions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_MissionEvents_MissionId",
                table: "MissionEvents",
                column: "MissionId");
            migrationBuilder.Sql("""
                INSERT INTO [MissionEvents] ([Id], [MissionId], [Title], [Description], [Type], [CreatedAtUtc], [Published])
                SELECT 'mission-created:' + CAST([Id] AS nvarchar(20)), [Id], [Title], [Description], 1, SYSUTCDATETIME(), 0
                FROM [Missions] WHERE [NotificationPublished] = 0;
                """);
            migrationBuilder.DropColumn(name: "NotificationPublished", table: "Missions");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "MissionEvents");

            migrationBuilder.AddColumn<bool>(
                name: "NotificationPublished",
                table: "Missions",
                type: "bit",
                nullable: false,
                defaultValue: false);
        }
    }
}
