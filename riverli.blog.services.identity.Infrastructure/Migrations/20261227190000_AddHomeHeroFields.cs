using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using riverli.blog.services.identity.Infrastructure.Data;

#nullable disable

namespace riverli.blog.services.identity.Infrastructure.Migrations
{
    /// <summary>
    /// 首页全屏 Hero 配置字段（主标题/副标题/背景图地址），后台静态页 about 同屏可编辑。
    /// 默认文案为原创；HeroImageUrl 空 = 前端内置原创星空地球宇航员图（多尺寸 WebP）。
    /// identity 启动时 DbSeeder 调 MigrateAsync 自动执行；部署前已做数据库备份。
    /// </summary>
    [DbContext(typeof(AppDbContext))]
    [Migration("20261227190000_AddHomeHeroFields")]
    public partial class AddHomeHeroFields : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "HeroTitle",
                table: "sys_users",
                type: "longtext",
                nullable: false,
                defaultValue: "在星辰与代码之间，记录每一次探索");

            migrationBuilder.AddColumn<string>(
                name: "HeroSubtitle",
                table: "sys_users",
                type: "longtext",
                nullable: false,
                defaultValue: "专注 .NET 微服务与 Vue 3 前端生态，记录全栈开发实践与技术思考");

            migrationBuilder.AddColumn<string>(
                name: "HeroImageUrl",
                table: "sys_users",
                type: "longtext",
                nullable: false,
                defaultValue: "");
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(name: "HeroTitle", table: "sys_users");
            migrationBuilder.DropColumn(name: "HeroSubtitle", table: "sys_users");
            migrationBuilder.DropColumn(name: "HeroImageUrl", table: "sys_users");
        }
    }
}
