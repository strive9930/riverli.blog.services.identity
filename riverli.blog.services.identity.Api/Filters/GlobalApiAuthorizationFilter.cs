using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using RiverLi.Blog.Infrastructure.Shared.Security;

namespace riverli.blog.services.identity.Api.Filters;

/// <summary>
/// 全局 API 授权过滤器 — 自动拦截所有请求，比对 Method+Route 与 ApiResource 表
/// fail-closed：未登录返回 401；无匹配权限记录由检查器拒绝（403）。
/// 仅 [AllowAnonymous] 端点（login、report）放行，report 另在 Action 内校验内部密钥。
/// </summary>
public class GlobalApiAuthorizationFilter : IAsyncAuthorizationFilter
{
    private readonly IApiPermissionChecker _permissionChecker;

    public GlobalApiAuthorizationFilter(IApiPermissionChecker permissionChecker)
    {
        _permissionChecker = permissionChecker;
    }

    public async Task OnAuthorizationAsync(AuthorizationFilterContext context)
    {
        // 1. 匿名端点（login / report）放行；report 的内部密钥校验在 Action 内
        var endpoint = context.HttpContext.GetEndpoint();
        if (endpoint?.Metadata?.GetMetadata<IAllowAnonymous>() != null)
            return;

        // 2. 未登录 → 401（fail-closed，不再交给框架兜底）
        if (context.HttpContext.User.Identity?.IsAuthenticated != true)
        {
            context.Result = new ObjectResult(new
            {
                code = 401,
                message = "未登录或登录已过期",
                success = false
            })
            {
                StatusCode = StatusCodes.Status401Unauthorized
            };
            return;
        }

        // 3. 超级管理员（JWT 角色声明）→ 直接放行；声明缺失时检查器还会查库兜底
        if (context.HttpContext.User.IsInRole("Admin"))
            return;

        // 4. 从路由元数据中获取路由模板（如 api/identity/users/{id}）
        if (endpoint is not RouteEndpoint routeEndpoint)
        {
            context.Result = Forbidden();
            return;
        }

        var routePattern = routeEndpoint.RoutePattern.RawText;
        if (string.IsNullOrEmpty(routePattern))
        {
            context.Result = Forbidden();
            return;
        }

        var httpMethod = context.HttpContext.Request.Method;

        // 5. 获取用户 ID，无法解析 → 401
        var userIdClaim = context.HttpContext.User
            .FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value
            ?? context.HttpContext.User.FindFirst("sub")?.Value;

        if (string.IsNullOrEmpty(userIdClaim) || !Guid.TryParse(userIdClaim, out var userId))
        {
            context.Result = new ObjectResult(new
            {
                code = 401,
                message = "无法识别当前用户身份",
                success = false
            })
            {
                StatusCode = StatusCodes.Status401Unauthorized
            };
            return;
        }

        // 6. 调用权限检查器（无匹配记录 → 拒绝；含 my-menus/my-permissions 已登录白名单）
        var isGranted = await _permissionChecker.HasApiPermissionAsync(userId, routePattern, httpMethod);

        if (!isGranted)
        {
            context.Result = Forbidden();
        }
    }

    private static ObjectResult Forbidden() => new(new
    {
        code = 403,
        message = "禁止访问：您没有调用该接口的权限",
        success = false
    })
    {
        StatusCode = StatusCodes.Status403Forbidden
    };
}
