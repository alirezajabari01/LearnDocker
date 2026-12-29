using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace NotificationService.Migrations
{
    /// <inheritdoc />
    public partial class DeduplicateByEvent : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Notifications_SourceMissionId",
                table: "Notifications");

            migrationBuilder.AddColumn<string>(
                name: "SourceEventId",
                table: "Notifications",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: true);
            migrationBuilder.Sql("""
                UPDATE [Notifications]
                SET [SourceEventId] = 'mission-created:' + CAST([SourceMissionId] AS nvarchar(20))
                WHERE [SourceMissionId] IS NOT NULL;
                """);

            migrationBuilder.CreateIndex(
                name: "IX_Notifications_SourceEventId",
                table: "Notifications",
                column: "SourceEventId",
                unique: true,
                filter: "[SourceEventId] IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                IF EXISTS (SELECT [SourceMissionId] FROM [Notifications]
                    WHERE [SourceMissionId] IS NOT NULL GROUP BY [SourceMissionId] HAVING COUNT(*) > 1)
                    THROW 50001, 'Cannot downgrade: multiple notifications exist for a mission.', 1;
                """);
            migrationBuilder.DropIndex(
                name: "IX_Notifications_SourceEventId",
                table: "Notifications");

            migrationBuilder.DropColumn(
                name: "SourceEventId",
                table: "Notifications");

            migrationBuilder.CreateIndex(
                name: "IX_Notifications_SourceMissionId",
                table: "Notifications",
                column: "SourceMissionId",
                unique: true,
                filter: "[SourceMissionId] IS NOT NULL");
        }
    }
}
