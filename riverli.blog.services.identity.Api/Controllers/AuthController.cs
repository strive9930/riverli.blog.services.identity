// Api/Controllers/AuthController.cs

using System.Security.Claims;
using System.Text.Json;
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
        return Success(ToAuthorProfile(author));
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

    /// <summary>
    /// 更新站点作者公开资料（姓名/头衔/简介/社交链接/首页 Hero），仅 Admin。
    /// 头像走 my-avatar，正文 Markdown 走 blog 静态页 about，三者后台同屏编辑。
    /// 保存后 author-profile 即返回新值，前台关于页与首页侧边栏同步。
    /// </summary>
    [HttpPut("my-author-profile")]
    [Description("更新站点作者公开资料（仅管理员）")]
    [Authorize]
    public async Task<IActionResult> UpdateMyAuthorProfile([FromBody] UpdateAuthorProfileRequest request)
    {
        var user = await GetCurrentUserAsync();
        if (user == null) return Fail("用户不存在或已停用");
        var roles = await _userManager.GetRolesAsync(user);
        if (!roles.Any(r => string.Equals(r, "Admin", StringComparison.OrdinalIgnoreCase)))
            return StatusCode(StatusCodes.Status403Forbidden,
                new { success = false, message = "仅管理员可编辑作者资料", code = 403 });

        var authorName = (request?.AuthorName ?? string.Empty).Trim();
        var authorTitle = (request?.AuthorTitle ?? string.Empty).Trim();
        var authorBio = (request?.AuthorBio ?? string.Empty).Trim();
        // Hero 字段可空：旧前端未传（null）时保留现值，避免保存作者资料时误清 Hero；
        // 新后台始终传值，传空字符串=清空（前端用内置兜底文案/图片）。
        var heroTitle = request?.HeroTitle?.Trim() ?? user.HeroTitle ?? string.Empty;
        var heroSubtitle = request?.HeroSubtitle?.Trim() ?? user.HeroSubtitle ?? string.Empty;
        var heroImageRaw = request?.HeroImageUrl ?? user.HeroImageUrl ?? string.Empty;
        if (authorName.Length == 0 || authorName.Length > 50)
            return Fail("作者姓名必填且不超过 50 字");
        if (authorTitle.Length > 100)
            return Fail("头衔不超过 100 字");
        if (authorBio.Length > 300)
            return Fail("简介不超过 300 字");
        if (heroTitle.Length > 80)
            return Fail("Hero 主标题不超过 80 字");
        if (heroSubtitle.Length > 200)
            return Fail("Hero 副标题不超过 200 字");
        if (!TryNormalizeHeroImageUrl(heroImageRaw, out var heroImageUrl, out var heroError))
            return Fail(heroError);
        if (!TryNormalizeSocialLinks(request?.SocialLinks, out var socialLinksJson, out var error))
            return Fail(error);

        user.AuthorName = authorName;
        user.AuthorTitle = authorTitle;
        user.AuthorBio = authorBio;
        user.SocialLinksJson = socialLinksJson;
        user.HeroTitle = heroTitle;
        user.HeroSubtitle = heroSubtitle;
        user.HeroImageUrl = heroImageUrl;
        var result = await _userManager.UpdateAsync(user);
        if (!result.Succeeded)
            return Fail("作者资料保存失败，请稍后重试");
        return Success(ToAuthorProfile(user));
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
            authorName = user.AuthorName ?? string.Empty,
            authorTitle = user.AuthorTitle ?? string.Empty,
            authorBio = user.AuthorBio ?? string.Empty,
            socialLinks = ParseSocialLinks(user.SocialLinksJson),
            heroTitle = user.HeroTitle ?? string.Empty,
            heroSubtitle = user.HeroSubtitle ?? string.Empty,
            heroImageUrl = user.HeroImageUrl ?? string.Empty,
            roles,
        };
    }

    /// <summary>作者公开资料投影：姓名为空时回退 RealName，社交链接解析失败回退空数组。</summary>
    private static object ToAuthorProfile(AppUser? author) => new
    {
        avatar = author?.Avatar ?? string.Empty,
        authorName = !string.IsNullOrWhiteSpace(author?.AuthorName)
            ? author!.AuthorName
            : author?.RealName ?? string.Empty,
        authorTitle = author?.AuthorTitle ?? string.Empty,
        authorBio = author?.AuthorBio ?? string.Empty,
        socialLinks = ParseSocialLinks(author?.SocialLinksJson),
        heroTitle = author?.HeroTitle ?? string.Empty,
        heroSubtitle = author?.HeroSubtitle ?? string.Empty,
        heroImageUrl = author?.HeroImageUrl ?? string.Empty,
    };

    private static List<SocialLinkDto> ParseSocialLinks(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return new List<SocialLinkDto>();
        try
        {
            var links = JsonSerializer.Deserialize<List<SocialLinkDto>>(json,
                new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
            return (links ?? new List<SocialLinkDto>())
                .Where(l => !string.IsNullOrWhiteSpace(l.Platform) && !string.IsNullOrWhiteSpace(l.Url))
                .Select(l => new SocialLinkDto(l.Platform.Trim(), l.Url.Trim()))
                .ToList();
        }
        catch (JsonException)
        {
            return new List<SocialLinkDto>();
        }
    }

    /// <summary>社交链接校验：最多 10 条，平台必填，URL 仅 http/https/mailto，拒绝 javascript: 等。</summary>
    internal static bool TryNormalizeSocialLinks(
        List<SocialLinkDto>? links, out string json, out string error)
    {
        json = "[]";
        error = string.Empty;
        var list = links ?? new List<SocialLinkDto>();
        if (list.Count > 10)
        {
            error = "社交链接最多 10 条";
            return false;
        }
        var normalized = new List<SocialLinkDto>();
        foreach (var link in list)
        {
            var platform = (link?.Platform ?? string.Empty).Trim();
            var url = (link?.Url ?? string.Empty).Trim();
            if (platform.Length == 0 && url.Length == 0) continue;
            if (platform.Length == 0 || platform.Length > 30)
            {
                error = "社交链接平台名必填且不超过 30 字";
                return false;
            }
            var isWeb = Uri.TryCreate(url, UriKind.Absolute, out var uri)
                && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps);
            var isMail = url.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase)
                && url.Length > "mailto:".Length && url.Contains('@')
                && !url.Any(char.IsWhiteSpace);
            if (url.Length > 500 || url.Any(char.IsWhiteSpace)
                || url.IndexOfAny(new[] { '"', '\'', '<', '>', '\\' }) >= 0
                || (!isWeb && !isMail))
            {
                error = $"社交链接「{platform}」地址不合法，须为 http/https 或 mailto: 地址";
                return false;
            }
            normalized.Add(new SocialLinkDto(platform, url));
        }
        json = JsonSerializer.Serialize(normalized,
            new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase });
        return true;
    }

    /// <summary>Hero 背景图校验：复用头像图片 URL 规则（本站 /uploads/ 或 http/https 位图，拒 svg/脚本）。</summary>
    internal static bool TryNormalizeHeroImageUrl(string? raw, out string url, out string error)
    {
        var ok = TryNormalizeAvatarUrl(raw, out url, out error);
        if (!ok) error = error.Replace("头像", "Hero 图片");
        return ok;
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

public record SocialLinkDto(string Platform, string Url);

public record UpdateAuthorProfileRequest(
    string? AuthorName,
    string? AuthorTitle,
    string? AuthorBio,
    List<SocialLinkDto>? SocialLinks,
    string? HeroTitle = null,
    string? HeroSubtitle = null,
    string? HeroImageUrl = null);
