// Api/Controllers/AuthController.cs

using System.Security.Claims;
using System.ComponentModel;
using System.Security.Authentication;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using RiverLi.Blog.Infrastructure.Shared.Controllers;
using riverli.blog.services.identity.Application.Features.Menus.Queries;
using riverli.blog.services.identity.Application.Features.Users.Queries;
using riverli.blog.services.identity.Domain.Entities;

namespace riverli.blog.services.identity.Api.Controllers;

[ApiController]
[Route("api/identity/[controller]")]
public class AuthController : BaseApiController
{
    private readonly IMediator _mediator;
    private readonly UserManager<AppUser> _userManager;

    public AuthController(IMediator mediator, UserManager<AppUser> userManager)
    {
        _mediator = mediator;
        _userManager = userManager;
    }

    [HttpPost("login")]
    [Description("用户登录")]
    [AllowAnonymous]
    public async Task<IActionResult> Login([FromBody] LoginQuery query)
    {
        try
        {
            var result = await _mediator.Send(query);
            return result.Success ? Success(result.Data) : Fail(result.Message);
        }
        catch (InvalidCredentialException ex)
        {
            return Fail(ex.Message);
        }
        catch (UnauthorizedAccessException ex)
        {
            return Fail(ex.Message);
        }
        catch (Exception)
        {
            return Fail("登录失败，请稍后重试");
        }
    }

    [HttpGet("test-auth")]
    [Description("测试认证接口")]
    [Authorize]
    public IActionResult TestAuth()
    {
        var userId = User.FindFirst(ClaimTypes.NameIdentifier)?.Value;
        var userName = User.Identity?.Name;
        return Ok(new { message = $"验证成功！你好, {userName} (ID: {userId})" });
    }

    [HttpGet("my-menus")]
    [Description("获取当前用户菜单树")]
    [Authorize]
    public async Task<IActionResult> GetMyMenus()
    {
        try
        {
            if (!TryGetCurrentUserId(out var userId))
                return Fail("无法识别当前用户身份");
            var result = await _mediator.Send(new GetUserMenusQuery(userId));
            return Success(result);
        }
        catch (Exception ex)
        {
            return Fail($"获取用户菜单失败: {ex.Message}");
        }
    }

    [HttpGet("my-permissions")]
    [Description("获取当前用户API权限")]
    [Authorize]
    public async Task<IActionResult> GetMyPermissions()
    {
        try
        {
            if (!TryGetCurrentUserId(out var userId))
                return Fail("无法识别当前用户身份");
            var result = await _mediator.Send(new GetMyPermissionsQuery(userId));
            return Success(result);
        }
        catch (Exception ex)
        {
            return Fail($"获取用户权限失败: {ex.Message}");
        }
    }

    /// <summary>
    /// 站点作者公开资料（匿名可读）：作者即 Admin 账号，其头像统一用于
    /// 首页侧边栏作者卡、关于页等公开位置。只返回头像与展示名，不含账号敏感信息。
    /// </summary>
    [HttpGet("author-profile")]
    [Description("获取站点作者公开资料")]
    [AllowAnonymous]
    public async Task<IActionResult> GetAuthorProfile()
    {
        var author = await FindAuthorAsync();
        return Success(new
        {
            avatar = author?.Avatar ?? string.Empty,
            authorName = author?.RealName ?? string.Empty,
        });
    }

    /// <summary>当前登录用户资料（含头像），刷新后前端据此恢复头像显示。</summary>
    [HttpGet("my-profile")]
    [Description("获取当前用户资料")]
    [Authorize]
    public async Task<IActionResult> GetMyProfile()
    {
        var user = await GetCurrentUserAsync();
        if (user == null) return Fail("用户不存在或已停用");
        return Success(await ToProfileAsync(user));
    }

    /// <summary>
    /// 更新自己的头像。图片本身先经文件服务 upload-image 上传（扩展名/MIME/5MB 校验），
    /// 这里只保存返回的图片 URL；传空字符串等同删除恢复默认。
    /// 管理员更新后即同步为站点作者头像（同一字段），普通用户只改自己。
    /// </summary>
    [HttpPut("my-avatar")]
    [Description("更新当前用户头像")]
    [Authorize]
    public async Task<IActionResult> UpdateMyAvatar([FromBody] UpdateAvatarRequest request)
    {
        var user = await GetCurrentUserAsync();
        if (user == null) return Fail("用户不存在或已停用");
        if (!TryNormalizeAvatarUrl(request?.Avatar, out var avatar, out var error))
            return Fail(error);
        user.Avatar = avatar;
        var result = await _userManager.UpdateAsync(user);
        if (!result.Succeeded)
            return Fail("头像保存失败，请稍后重试");
        return Success(await ToProfileAsync(user));
    }

    /// <summary>删除自己的头像，恢复首字母占位（管理员同时恢复作者默认头像）。</summary>
    [HttpDelete("my-avatar")]
    [Description("删除当前用户头像")]
    [Authorize]
    public async Task<IActionResult> DeleteMyAvatar()
    {
        var user = await GetCurrentUserAsync();
        if (user == null) return Fail("用户不存在或已停用");
        user.Avatar = string.Empty;
        var result = await _userManager.UpdateAsync(user);
        if (!result.Succeeded)
            return Fail("头像删除失败，请稍后重试");
        return Success(await ToProfileAsync(user));
    }

    private bool TryGetCurrentUserId(out Guid userId)
    {
        var claim = User.FindFirst(ClaimTypes.NameIdentifier)?.Value
            ?? User.FindFirst("sub")?.Value;
        return Guid.TryParse(claim, out userId);
    }

    private async Task<AppUser?> GetCurrentUserAsync()
    {
        if (!TryGetCurrentUserId(out var userId)) return null;
        var user = await _userManager.FindByIdAsync(userId.ToString());
        return user is { IsActive: true } ? user : null;
    }

    private async Task<AppUser?> FindAuthorAsync()
    {
        // 作者 = 最早创建的启用中 Admin 账号；无 Admin 角色数据时回退 admin 用户名。
        var admins = await _userManager.GetUsersInRoleAsync("Admin");
        var author = admins.Where(u => u.IsActive).OrderBy(u => u.CreatedAt).FirstOrDefault();
        if (author != null) return author;
        var fallback = await _userManager.FindByNameAsync("admin");
        return fallback is { IsActive: true } ? fallback : null;
    }

    private async Task<object> ToProfileAsync(AppUser user)
    {
        var roles = await _userManager.GetRolesAsync(user);
        return new
        {
            username = user.UserName ?? string.Empty,
            realName = user.RealName ?? string.Empty,
            avatar = user.Avatar ?? string.Empty,
            roles,
        };
    }

    /// <summary>
    /// 头像 URL 校验：空=清除；只接受本站 /uploads/ 相对路径或 http/https 绝对地址，
    /// 扩展名限位图图片（不含 svg，防脚本内嵌），拒绝 data:/javascript: 与空白/引号注入。
    /// </summary>
    internal static bool TryNormalizeAvatarUrl(string? raw, out string avatar, out string error)
    {
        avatar = string.Empty;
        error = string.Empty;
        var value = (raw ?? string.Empty).Trim();
        if (value.Length == 0) return true;
        if (value.Length > 1000 || value.Any(char.IsWhiteSpace)
            || value.IndexOfAny(new[] { '"', '\'', '<', '>', '\\' }) >= 0)
        {
            error = "头像地址不合法";
            return false;
        }
        var isUploadsPath = value.StartsWith("/uploads/", StringComparison.OrdinalIgnoreCase);
        var isHttp = Uri.TryCreate(value, UriKind.Absolute, out var uri)
            && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps);
        if (!isUploadsPath && !isHttp)
        {
            error = "头像地址须为上传图片地址或 http/https 图片地址";
            return false;
        }
        var path = isHttp ? uri!.AbsolutePath : value.Split('?', '#')[0];
        var extension = Path.GetExtension(path).TrimStart('.').ToLowerInvariant();
        if (extension is not ("jpg" or "jpeg" or "png" or "gif" or "webp" or "bmp" or "avif" or "ico"))
        {
            error = "头像只支持 jpg/png/gif/webp 等图片格式";
            return false;
        }
        avatar = value;
        return true;
    }
}

public record UpdateAvatarRequest(string? Avatar);
