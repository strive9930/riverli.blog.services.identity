// Domain/Entities/AppUser.cs
using Microsoft.AspNetCore.Identity;
using RiverLi.DDD.Core.Domain.Common;

namespace riverli.blog.services.identity.Domain.Entities;

/// <summary>
/// 应用用户实体，扩展自 ASP.NET Core Identity 的 IdentityUser&lt;Guid&gt;
/// </summary>
public class AppUser : IdentityUser<Guid>, IAggregateRoot, IEntity<Guid>
{
    /// <summary>
    /// 真实姓名
    /// </summary>
    public string RealName { get; set; } = string.Empty;

    /// <summary>
    /// 头像地址
    /// </summary>
    public string Avatar { get; set; } = string.Empty;

    /// <summary>站点作者展示名（关于页/侧边栏，区别于账号真实姓名 RealName）</summary>
    public string AuthorName { get; set; } = string.Empty;

    /// <summary>站点作者头衔（如：全栈工程师）</summary>
    public string AuthorTitle { get; set; } = string.Empty;

    /// <summary>站点作者简介（一句话，侧边栏与关于页头部）</summary>
    public string AuthorBio { get; set; } = string.Empty;

    /// <summary>站点作者社交链接 JSON：[{"platform":"GitHub","url":"https://..."}]</summary>
    public string SocialLinksJson { get; set; } = string.Empty;

    /// <summary>首页全屏 Hero 主标题（后台静态页 about 同屏可改，空=前端兜底）</summary>
    public string HeroTitle { get; set; } = string.Empty;

    /// <summary>首页全屏 Hero 副标题</summary>
    public string HeroSubtitle { get; set; } = string.Empty;

    /// <summary>首页 Hero 背景图地址（空=前端内置原创星空宇航员图）</summary>
    public string HeroImageUrl { get; set; } = string.Empty;

    /// <summary>
    /// 是否启用（true=启用，false=禁用）
    /// </summary>
    public bool IsActive { get; set; } = true;

    /// <summary>
    /// 创建时间（UTC）
    /// </summary>
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

