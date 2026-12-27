using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using riverli.blog.services.identity.Infrastructure.Data;

#nullable disable

namespace riverli.blog.services.identity.Infrastructure.Migrations
{
    /// <summary>
    /// 作者公开资料字段（姓名/头衔/简介/社交链接 JSON），后台可编辑。
    /// 默认值 = 此前前端 site.ts / 关于页硬编码值，存量账号迁移后显示不变。
    /// identity 启动时 DbSeeder 调 MigrateAsync 自动执行；部署前已做数据库备份。
    /// </summary>
    [DbContext(typeof(AppDbContext))]
    [Migration("20261227183000_AddAuthorProfileFields")]
    public partial class AddAuthorProfileFields : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "AuthorName",
                table: "sys_users",
                type: "longtext",
                nullable: false,
                defaultValue: "GuanWen Li");

            migrationBuilder.AddColumn<string>(
                name: "AuthorTitle",
                table: "sys_users",
                type: "longtext",
                nullable: false,
                defaultValue: "全栈工程师 / .NET & Vue 技术爱好者");

            migrationBuilder.AddColumn<string>(
                name: "AuthorBio",
                table: "sys_users",
                type: "longtext",
                nullable: false,
                defaultValue: "专注 .NET 微服务与 Vue 3 前端生态");

            migrationBuilder.AddColumn<string>(
                name: "SocialLinksJson",
                table: "sys_users",
                type: "longtext",
                nullable: false,
                defaultValue: "[{\"platform\":\"GitHub\",\"url\":\"https://github.com\"}]");
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(name: "AuthorName", table: "sys_users");
            migrationBuilder.DropColumn(name: "AuthorTitle", table: "sys_users");
            migrationBuilder.DropColumn(name: "AuthorBio", table: "sys_users");
            migrationBuilder.DropColumn(name: "SocialLinksJson", table: "sys_users");
        }
    }
}
