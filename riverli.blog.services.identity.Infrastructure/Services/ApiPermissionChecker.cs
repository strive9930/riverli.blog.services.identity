// riverli.blog.services.identity.Infrastructure/Security/ApiPermissionChecker.cs
using Microsoft.EntityFrameworkCore;
using RiverLi.Blog.Infrastructure.Shared.Security;
using riverli.blog.services.identity.Domain.Entities;
using riverli.blog.services.identity.Infrastructure.Data;

namespace riverli.blog.services.identity.Infrastructure.Security
{
    /// <summary>
    /// API 权限检查器（fail-closed）：
    /// - Admin 角色查库兜底全放行（不依赖 JWT 角色声明）；
    /// - 已登录引导白名单：自己的 my-menus / my-permissions；
    /// - 其余接口必须有 ApiResource 记录且角色已授权，无匹配记录一律拒绝；
    /// - 路由做规范化比对（大小写、前导/尾随斜杠、占位符段 {id}/{id:guid} 统一）。
    /// 不再凭 ApiResource.IsPublic 放行：匿名端点由过滤器按 [AllowAnonymous] 放行。
    /// </summary>
    public class ApiPermissionChecker : IApiPermissionChecker
    {
        private static readonly HashSet<string> AuthenticatedBootstrapRoutes = new(StringComparer.Ordinal)
        {
            "GET /api/identity/auth/my-menus",
            "GET /api/identity/auth/my-permissions",
            // 个人资料/头像：任何已登录用户只能读写自己的（控制器内按 JWT 用户 id 取数）
            "GET /api/identity/auth/my-profile",
            "PUT /api/identity/auth/my-avatar",
            "DELETE /api/identity/auth/my-avatar",
            // 作者公开资料：控制器内再校验 Admin 角色，普通用户 403
            "PUT /api/identity/auth/my-author-profile"
        };

        private readonly AppDbContext _dbContext;

        public ApiPermissionChecker(AppDbContext dbContext)
        {
            _dbContext = dbContext;
        }

        public async Task<bool> IsGrantedAsync(Guid userId, string method, string routeTemplate)
        {
            var normalizedMethod = (method ?? string.Empty).Trim().ToUpperInvariant();
            var normalizedRoute = NormalizeRoute(routeTemplate);
            if (normalizedMethod.Length == 0 || normalizedRoute.Length == 0)
                return false;

            // 1. 已登录引导白名单（调用方过滤器已确认登录态）
            if (AuthenticatedBootstrapRoutes.Contains($"{normalizedMethod} {normalizedRoute}"))
                return true;

            // 2. 超管查库兜底放行
            var isAdmin = await _dbContext.UserRoles
                .Where(ur => ur.UserId == userId)
                .Join(_dbContext.Set<AppRole>(), ur => ur.RoleId, r => r.Id, (ur, r) => r.Name)
                .AnyAsync(name => name != null && name.ToLower() == "admin");
            if (isAdmin) return true;

            // 3. 找匹配的 ApiResource（规范化后比对，兼容 {id} 与 {id:guid} 等写法）
            var candidates = await _dbContext.ApiResources
                .Where(a => a.Method == normalizedMethod)
                .Select(a => new { a.Id, a.Route })
                .ToListAsync();
            var matchedIds = candidates
                .Where(a => NormalizeRoute(a.Route) == normalizedRoute)
                .Select(a => a.Id)
                .ToList();

            // 4. 无匹配记录 → 未纳入权限管理，拒绝（fail-closed）
            if (matchedIds.Count == 0)
                return false;

            // 5. 用户 -> 角色 -> 角色API关联
            return await _dbContext.UserRoles
                .Where(ur => ur.UserId == userId)
                .Join(_dbContext.RoleApis, ur => ur.RoleId, ra => ra.RoleId, (ur, ra) => ra.ApiId)
                .AnyAsync(apiId => matchedIds.Contains(apiId));
        }

        /// <summary>
        /// 本地全局过滤器调用：与共享过滤器共用同一套 fail-closed 逻辑。
        /// </summary>
        public Task<bool> HasApiPermissionAsync(Guid userId, string routePattern, string httpMethod)
            => IsGrantedAsync(userId, httpMethod, routePattern);

        internal static string NormalizeRoute(string? route)
        {
            if (string.IsNullOrWhiteSpace(route))
                return string.Empty;

            var segments = route.Trim().ToLowerInvariant()
                .Split('/', StringSplitOptions.RemoveEmptyEntries)
                .Select(segment => segment.StartsWith("{") && segment.EndsWith("}") ? "{}" : segment);
            return "/" + string.Join("/", segments);
        }
    }
}
