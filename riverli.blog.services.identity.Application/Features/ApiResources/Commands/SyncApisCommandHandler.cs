using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;
using Microsoft.OpenApi.Readers;
using riverli.blog.services.identity.Application.Constants;
using riverli.blog.services.identity.Application.Interfaces;
using riverli.blog.services.identity.Domain.Entities;
using RiverLi.DDD.Core.Domain.Repositories;

namespace riverli.blog.services.identity.Application.Features.ApiResources.Commands;

public class SyncApisCommandHandler : IRequestHandler<SyncApisCommand, bool>
{
    private const long MaxDocumentBytes = 5 * 1024 * 1024;

    private readonly IRepository<ApiResource, Guid> _apiRepository;
    private readonly IRoleRepository _roleRepository;
    private readonly IMemoryCache _cache;
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly IConfiguration _configuration;

    public SyncApisCommandHandler(
        IHttpClientFactory httpClientFactory,
        IRepository<ApiResource, Guid> apiRepository,
        IRoleRepository roleRepository,
        IMemoryCache cache,
        IConfiguration configuration)
    {
        _httpClientFactory = httpClientFactory;
        _apiRepository = apiRepository;
        _roleRepository = roleRepository;
        _cache = cache;
        _configuration = configuration;
    }

    public async Task<bool> Handle(SyncApisCommand request, CancellationToken cancellationToken)
    {
        var uri = ValidateSwaggerUrl(request.SwaggerUrl);

        // 命名客户端 "ApiSync" 在 Program.cs 注册：禁用重定向 + 10 秒超时
        var client = _httpClientFactory.CreateClient("ApiSync");
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(TimeSpan.FromSeconds(10));

        using var response = await client.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, timeoutCts.Token);
        if ((int)response.StatusCode is >= 300 and < 400)
            throw new InvalidOperationException("目标地址返回重定向，已拒绝");
        response.EnsureSuccessStatusCode();

        if (response.Content.Headers.ContentLength is > MaxDocumentBytes)
            throw new InvalidOperationException("OpenAPI 文档超过大小上限");

        await using var stream = await response.Content.ReadAsStreamAsync(timeoutCts.Token);
        var openApiDoc = new OpenApiStreamReader().Read(stream, out var diagnostic);
        if (openApiDoc == null) throw new InvalidOperationException("解析 OpenAPI 文档失败");

        var parsedApis = new List<ApiResource>();
        foreach (var path in openApiDoc.Paths)
        {
            foreach (var operation in path.Value.Operations)
            {
                var method = operation.Key.ToString().ToUpper();
                var route = path.Key.StartsWith("/") ? path.Key : "/" + path.Key;
                var description = operation.Value.Summary ?? operation.Value.Description ?? $"{method} {route}";
                var isPublic = operation.Value.Extensions.ContainsKey("x-allow-anonymous");

                parsedApis.Add(new ApiResource
                {
                    ServiceName = request.ServiceName,
                    Method = method,
                    Route = route,
                    Description = description,
                    IsPublic = isPublic
                });
            }
        }

        return await SaveApisToDatabaseAsync(request.ServiceName, parsedApis, cancellationToken);
    }

    /// <summary>
    /// SSRF 防护：仅 http/https、无 userinfo、路径以 .json 结尾、
    /// host 必须在配置 ApiSync:AllowedHosts 白名单内（数组或逗号分隔，
    /// 条目可为 host 或 host:port）。未配置白名单时默认拒绝。
    /// </summary>
    private Uri ValidateSwaggerUrl(string? swaggerUrl)
    {
        if (string.IsNullOrWhiteSpace(swaggerUrl)
            || !Uri.TryCreate(swaggerUrl, UriKind.Absolute, out var uri))
            throw new InvalidOperationException("Swagger 地址不合法");

        if (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)
            throw new InvalidOperationException("仅允许 http/https 地址");

        if (!string.IsNullOrEmpty(uri.UserInfo))
            throw new InvalidOperationException("地址不允许包含用户信息");

        if (!uri.AbsolutePath.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("仅允许 .json 结尾的 OpenAPI 文档地址");

        var allowedHosts = GetAllowedHosts();
        if (allowedHosts.Count == 0)
            throw new InvalidOperationException("未配置 ApiSync:AllowedHosts 白名单，已拒绝同步");

        var host = uri.Host;
        var hostWithPort = $"{host}:{uri.Port}";
        var allowed = allowedHosts.Any(entry =>
            string.Equals(entry, host, StringComparison.OrdinalIgnoreCase)
            || string.Equals(entry, hostWithPort, StringComparison.OrdinalIgnoreCase));
        if (!allowed)
            throw new InvalidOperationException("目标主机不在 ApiSync:AllowedHosts 白名单内");

        return uri;
    }

    private List<string> GetAllowedHosts()
    {
        var result = new List<string>();
        var section = _configuration.GetSection("ApiSync:AllowedHosts");
        foreach (var child in section.GetChildren())
        {
            if (!string.IsNullOrWhiteSpace(child.Value))
                result.Add(child.Value.Trim());
        }
        if (result.Count == 0 && !string.IsNullOrWhiteSpace(section.Value))
        {
            result.AddRange(section.Value.Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
        }
        return result;
    }

    // 核心入库对比逻辑 (与 Report 复用相同思想)
    private async Task<bool> SaveApisToDatabaseAsync(string serviceName, List<ApiResource> newApis,
        CancellationToken cancellationToken)
    {
        var existingApis = await _apiRepository.AsQueryable()
            .Where(a => a.ServiceName == serviceName)
            .ToListAsync(cancellationToken);

        foreach (var parsed in newApis)
        {
            var existing = existingApis.FirstOrDefault(a => a.Method == parsed.Method && a.Route == parsed.Route);
            if (existing != null)
            {
                existing.Description = parsed.Description;
                existing.IsPublic = parsed.IsPublic;
                await _apiRepository.UpdateAsync(existing, cancellationToken);
                existingApis.Remove(existing);
            }
            else
            {
                await _apiRepository.AddAsync(parsed, cancellationToken);
            }
        }

        // 清除废弃接口及角色关联
        if (existingApis.Any())
        {
            var oldIds = existingApis.Select(a => a.Id).ToList();
            await _roleRepository.DeleteRoleApisByApiIdsAsync(oldIds, cancellationToken);

            foreach (var api in existingApis)
            {
                await _apiRepository.DeleteAsync(api, cancellationToken);
            }
        }

        await _apiRepository.UnitOfWork.SaveEntitiesAsync(cancellationToken);

        _cache.Remove(CacheKeys.SysApiResources);
        _cache.Remove(CacheKeys.SysApiTree);

        return true;
    }
}
