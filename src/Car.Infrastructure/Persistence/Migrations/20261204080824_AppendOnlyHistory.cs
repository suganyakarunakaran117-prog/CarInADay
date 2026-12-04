using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Car.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AppendOnlyHistory : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Audit trail is append-only at the database level too: any UPDATE or DELETE on CarHistory fails,
            // even for a privileged account (defence in depth alongside the EF guard in DomainEventsInterceptor).
            migrationBuilder.Sql(@"
CREATE TRIGGER dbo.TR_CarHistory_AppendOnly ON dbo.CarHistory
INSTEAD OF UPDATE, DELETE
AS
BEGIN
    SET NOCOUNT ON;
    THROW 51000, 'CarHistory is append-only: rows cannot be updated or deleted.', 1;
END");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS dbo.TR_CarHistory_AppendOnly;");
        }
    }
}
