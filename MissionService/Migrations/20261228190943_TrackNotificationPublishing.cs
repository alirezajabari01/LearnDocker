using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MissionService.Migrations
{
    /// <inheritdoc />
    public partial class TrackNotificationPublishing : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "NotificationPublished",
                table: "Missions",
                type: "bit",
                nullable: false,
                defaultValue: false);
            // Existing missions must not generate retroactive notifications.
            migrationBuilder.Sql("UPDATE [Missions] SET [NotificationPublished] = 1");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "NotificationPublished",
                table: "Missions");
        }
    }
}
