using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace UChat.Data.Migrations
{
    public partial class Uchat20_Wave1_ReactionKeyAndAttachmentIndex : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_MessageReactions_Users_SenderId",
                table: "MessageReactions");

            migrationBuilder.DropPrimaryKey(
                name: "PK_MessageReactions",
                table: "MessageReactions");

            migrationBuilder.DropIndex(
                name: "IX_MessageReactions_MessageId",
                table: "MessageReactions");

            migrationBuilder.DropColumn(
                name: "Id",
                table: "MessageReactions");

            migrationBuilder.RenameColumn(
                name: "SenderId",
                table: "MessageReactions",
                newName: "UserId");

            migrationBuilder.RenameIndex(
                name: "IX_MessageReactions_SenderId",
                table: "MessageReactions",
                newName: "IX_MessageReactions_UserId");

            migrationBuilder.AddPrimaryKey(
                name: "PK_MessageReactions",
                table: "MessageReactions",
                columns: new[] { "MessageId", "UserId", "Emoji" });

            migrationBuilder.CreateIndex(
                name: "IX_Messages_AttachmentUrl",
                table: "Messages",
                column: "AttachmentUrl",
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_MessageReactions_Users_UserId",
                table: "MessageReactions",
                column: "UserId",
                principalTable: "Users",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_MessageReactions_Users_UserId",
                table: "MessageReactions");

            migrationBuilder.DropIndex(
                name: "IX_Messages_AttachmentUrl",
                table: "Messages");

            migrationBuilder.DropPrimaryKey(
                name: "PK_MessageReactions",
                table: "MessageReactions");

            migrationBuilder.RenameColumn(
                name: "UserId",
                table: "MessageReactions",
                newName: "SenderId");

            migrationBuilder.RenameIndex(
                name: "IX_MessageReactions_UserId",
                table: "MessageReactions",
                newName: "IX_MessageReactions_SenderId");

            migrationBuilder.AddColumn<Guid>(
                name: "Id",
                table: "MessageReactions",
                type: "TEXT",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

            migrationBuilder.AddPrimaryKey(
                name: "PK_MessageReactions",
                table: "MessageReactions",
                column: "Id");

            migrationBuilder.CreateIndex(
                name: "IX_MessageReactions_MessageId",
                table: "MessageReactions",
                column: "MessageId");

            migrationBuilder.AddForeignKey(
                name: "FK_MessageReactions_Users_SenderId",
                table: "MessageReactions",
                column: "SenderId",
                principalTable: "Users",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);
        }
    }
}
