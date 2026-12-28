using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Cerebro.Migrations
{
    /// <inheritdoc />
    public partial class AddQueryPerformanceIndexes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_StudyDocuments_UserId",
                table: "StudyDocuments");

            migrationBuilder.DropIndex(
                name: "IX_Quizzes_CreatedByUserId",
                table: "Quizzes");

            migrationBuilder.DropIndex(
                name: "IX_QuizAttempts_StudentId",
                table: "QuizAttempts");

            migrationBuilder.CreateIndex(
                name: "IX_TokenLogs_TimestampUtc",
                table: "TokenLogs",
                column: "TimestampUtc");

            migrationBuilder.CreateIndex(
                name: "IX_StudyDocuments_UserId_UploadedAtUtc",
                table: "StudyDocuments",
                columns: new[] { "UserId", "UploadedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_Quizzes_CreatedByUserId_CreatedAtUtc",
                table: "Quizzes",
                columns: new[] { "CreatedByUserId", "CreatedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_QuizAttempts_StudentId_CompletedAtUtc",
                table: "QuizAttempts",
                columns: new[] { "StudentId", "CompletedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_AspNetUsers_CreatedAtUtc",
                table: "AspNetUsers",
                column: "CreatedAtUtc");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_TokenLogs_TimestampUtc",
                table: "TokenLogs");

            migrationBuilder.DropIndex(
                name: "IX_StudyDocuments_UserId_UploadedAtUtc",
                table: "StudyDocuments");

            migrationBuilder.DropIndex(
                name: "IX_Quizzes_CreatedByUserId_CreatedAtUtc",
                table: "Quizzes");

            migrationBuilder.DropIndex(
                name: "IX_QuizAttempts_StudentId_CompletedAtUtc",
                table: "QuizAttempts");

            migrationBuilder.DropIndex(
                name: "IX_AspNetUsers_CreatedAtUtc",
                table: "AspNetUsers");

            migrationBuilder.CreateIndex(
                name: "IX_StudyDocuments_UserId",
                table: "StudyDocuments",
                column: "UserId");

            migrationBuilder.CreateIndex(
                name: "IX_Quizzes_CreatedByUserId",
                table: "Quizzes",
                column: "CreatedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_QuizAttempts_StudentId",
                table: "QuizAttempts",
                column: "StudentId");
        }
    }
}
