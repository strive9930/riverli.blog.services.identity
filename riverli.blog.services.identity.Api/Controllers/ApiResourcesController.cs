// Api/Controllers/ApiResourcesController.cs

using System.ComponentModel;
using System.Security.Cryptography;
using System.Text;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Configuration;
using RiverLi.Blog.Infrastructure.Shared.Controllers;
using RiverLi.Blog.Infrastructure.Shared.OpenApi;
using riverli.blog.services.identity.Application.DTOs.ApiResources;
using riverli.blog.services.identity.Application.Features.ApiResources.Commands;
using riverli.blog.services.identity.Application.Features.ApiResources.Queries;

namespace riverli.blog.services.identity.Api.Controllers;

[ApiController]
[Route("api/identity/[controller]")]
public class ApiResourcesController : BaseApiController
{
    private const int MaxReportedApis = 500;

    private readonly IMediator _mediator;
    private readonly IConfiguration _configuration;

    public ApiResourcesController(IMediator mediator, IConfiguration configuration)
    {
        _mediator = mediator;
        _configuration = configuration;
    }

    /// <summary>
    /// 获取所有 API 资源列表
    /// </summary>
    [HttpGet]
    [Description("获取所有 API 资源列表")]
    public async Task<IActionResult> GetAll()
    {
        try
        {
            var result = await _mediator.Send(new GetApiResourcesQuery());
            return Success(result);
        }
        catch (Exception ex)
        {
            return Fail($"获取API资源列表失败: {ex.Message}");
        }
    }

    /// <summary>
    /// 1. 获取按微服务分组的 API 权限树 (供前端分配权限界面使用)
    /// </summary>
    [HttpGet("tree")]
    [Description("获取API权限树")]
    public async Task<IActionResult> GetTree()
    {
        try
        {
            var result = await _mediator.Send(new GetApiResourceTreeQuery());
            return Success(result);
        }
        catch (Exception ex)
        {
            return Fail($"获取API权限树失败: {ex.Message}");
        }
    }

    /// <summary>
    /// 2. 主动拉取：一键同步目标微服务的 OpenAPI 文档
    /// (适用于管理员在界面上手动触发某个微服务的同步)
    /// 目标 URL 的 SSRF 校验（协议/白名单/重定向/超时）在 SyncApisCommandHandler 内执行。
    /// </summary>
    [HttpPost("sync")]
    [Description("同步API资源")]
    public async Task<IActionResult> SyncApis([FromBody] SyncApiRequest request)
    {
        if (string.IsNullOrEmpty(request.ServiceName) || string.IsNullOrEmpty(request.SwaggerUrl))
        {
            return BadRequest(new { success = false, message = "服务名称和 Swagger 地址不能为空" });
        }

        try
        {
            var command = new SyncApisCommand(request.ServiceName, request.SwaggerUrl);
            await _mediator.Send(command);
            return Ok(new { success = true, code = 200, message = $"【{request.ServiceName}】微服务 API 同步成功" });
        }
        catch (HttpRequestException)
        {
            return Fail("无法连接到 Swagger 地址，请确认地址在白名单内且服务可达");
        }
        catch (Exception ex)
        {
            return Fail($"同步【{request.ServiceName}】API失败: {ex.Message}");
        }
    }

    /// <summary>
    /// 3. 被动接收：接收各大微服务启动时的主动自上报
    /// 自上报方没有管理员 JWT，因此保留 [AllowAnonymous] 绕过全局过滤器，
    /// 但必须在 Action 内校验内部密钥请求头 X-Internal-Secret（与配置 Internal:Secret
    /// 比对，环境变量 Internal__Secret 注入），或携带 Admin 角色的 JWT。
    /// 配置缺失时 fail-closed，一律拒绝（Admin JWT 除外）。
    /// </summary>
    [HttpPost("report")]
    [Description("上报API资源")]
    [AllowAnonymous]
    public async Task<IActionResult> ReportApis([FromQuery] string serviceName, [FromBody] List<ReportApiDto> apis)
    {
        if (!IsReportAuthorized())
        {
            return Unauthorized(new { success = false, code = 401, message = "未授权的上报请求" });
        }

        if (string.IsNullOrEmpty(serviceName) || serviceName.Length > 128 || apis == null || !apis.Any())
        {
            return BadRequest(new { success = false, message = "上报数据为空或不完整" });
        }

        if (apis.Count > MaxReportedApis)
        {
            return BadRequest(new { success = false, message = $"上报条数超过上限 {MaxReportedApis}" });
        }

        try
        {
            var command = new ReportApisCommand(serviceName, apis);
            await _mediator.Send(command);
            return Ok(new { success = true, code = 200, message = $"权限中心成功接收【{serviceName}】的上报入库" });
        }
        catch (Exception ex)
        {
            return Fail($"接收【{serviceName}】上报失败: {ex.Message}");
        }
    }

    private bool IsReportAuthorized()
    {
        // 管理员手动触发：携带 Admin JWT 亦可
        if (User.Identity?.IsAuthenticated == true && User.IsInRole("Admin"))
            return true;

        var expected = _configuration["Internal:Secret"];
        if (string.IsNullOrWhiteSpace(expected))
            return false; // 配置缺失 fail-closed

        if (!Request.Headers.TryGetValue("X-Internal-Secret", out var provided) || provided.Count != 1)
            return false;

        var expectedBytes = Encoding.UTF8.GetBytes(expected);
        var providedBytes = Encoding.UTF8.GetBytes(provided.ToString());
        return expectedBytes.Length == providedBytes.Length
            && CryptographicOperations.FixedTimeEquals(expectedBytes, providedBytes);
    }

    /// <summary>
    /// 分页查询 API 资源
    /// </summary>
    [HttpGet("page")]
    [Description("分页查询API资源")]
    public async Task<IActionResult> GetPage([FromQuery] int pageIndex = 1, [FromQuery] int pageSize = 10, [FromQuery] string? keyword = null)
    {
        try
        {
            var result = await _mediator.Send(new GetApiResourcesPageQuery(pageIndex, pageSize, keyword));
            return result.Success ? Success(result.Data, result.TotalCount, result.PageIndex, result.PageSize) : Fail(result.Message);
        }
        catch (Exception ex)
        {
            return Fail($"分页查询API资源失败: {ex.Message}");
        }
    }

    /// <summary>
    /// 新增 API 资源
    /// </summary>
    [HttpPost]
    [Description("创建API资源")]
    public async Task<IActionResult> Create([FromBody] CreateOrUpdateApiResourceDto dto)
    {
        try
        {
            var result = await _mediator.Send(new CreateApiResourceCommand(dto));
            return result ? Success("创建成功") : Fail("创建API资源失败");
        }
        catch (Exception ex)
        {
            return Fail($"创建API资源失败: {ex.Message}");
        }
    }

    /// <summary>
    /// 编辑 API 资源
    /// </summary>
    [HttpPut("{id}")]
    [Description("更新API资源")]
    public async Task<IActionResult> Update(Guid id, [FromBody] CreateOrUpdateApiResourceDto dto)
    {
        try
        {
            var result = await _mediator.Send(new UpdateApiResourceCommand(id, dto));
            return result ? Success("更新成功") : Fail("更新API资源失败");
        }
        catch (Exception ex)
        {
            return Fail($"更新API资源失败: {ex.Message}");
        }
    }

    /// <summary>
    /// 删除 API 资源（同时清理角色-API 关联）
    /// </summary>
    [HttpDelete("{id}")]
    [Description("删除API资源")]
    public async Task<IActionResult> Delete(Guid id)
    {
        try
        {
            var result = await _mediator.Send(new DeleteApiResourceCommand(id));
            return result ? Success("删除成功") : Fail("删除API资源失败");
        }
        catch (Exception ex)
        {
            return Fail($"删除API资源失败: {ex.Message}");
        }
    }
}
