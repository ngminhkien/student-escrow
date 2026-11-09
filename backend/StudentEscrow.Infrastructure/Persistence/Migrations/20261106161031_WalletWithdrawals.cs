using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace StudentEscrow.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class WalletWithdrawals : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "DraftId",
                table: "WithdrawalRequests",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "IsWithdrawal",
                table: "OrderDraft",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.CreateIndex(
                name: "IX_WithdrawalRequests_DraftId",
                table: "WithdrawalRequests",
                column: "DraftId",
                unique: true,
                filter: "[DraftId] IS NOT NULL");

            migrationBuilder.AddForeignKey(
                name: "FK_WithdrawalRequests_OrderDraft_DraftId",
                table: "WithdrawalRequests",
                column: "DraftId",
                principalTable: "OrderDraft",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_WithdrawalRequests_OrderDraft_DraftId",
                table: "WithdrawalRequests");

            migrationBuilder.DropIndex(
                name: "IX_WithdrawalRequests_DraftId",
                table: "WithdrawalRequests");

            migrationBuilder.DropColumn(
                name: "DraftId",
                table: "WithdrawalRequests");

            migrationBuilder.DropColumn(
                name: "IsWithdrawal",
                table: "OrderDraft");
        }
    }
}
