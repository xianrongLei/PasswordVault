using System.Text.Json;
using Microsoft.AspNetCore.Http;
using PasswordVault.Core.Exceptions;

namespace PasswordVault.Api;

/// <summary>统一错误码（规格书 8.6）。</summary>
internal static class ErrorCodes
{
    public const string Unauthorized = "UNAUTHORIZED";
    public const string Forbidden = "FORBIDDEN";
    public const string VaultLocked = "VAULT_LOCKED";
    public const string NotFound = "NOT_FOUND";
    public const string ValidationError = "VALIDATION_ERROR";
    public const string RateLimited = "RATE_LIMITED";
    public const string InternalError = "INTERNAL_ERROR";
}

/// <summary>统一响应封装：{success,data,meta} / {success,error{code,message}}（规格书 8.6）。</summary>
internal static class ApiJson
{
    public static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web);

    public static IResult Ok(object data, object? meta = null, int statusCode = 200) =>
        Json(
            meta is null ? new { success = true, data } : new { success = true, data, meta },
            statusCode);

    public static IResult Fail(int status, string code, string message) =>
        Json(ErrorBody(code, message), status);

    private static IResult Json(object payload, int statusCode) =>
        Results.Text(JsonSerializer.Serialize(payload, Options), "application/json; charset=utf-8", statusCode: statusCode);

    public static object ErrorBody(string code, string message) =>
        new { success = false, error = new { code, message } };

    /// <summary>业务异常 → 规格书 8.6 错误映射；未知异常只回通用信息，不外泄堆栈（8.8-12）。</summary>
    public static IResult FromException(Exception ex) => ex switch
    {
        VaultLockedException or VaultNotInitializedException =>
            Fail(StatusCodes.Status423Locked, ErrorCodes.VaultLocked, ex.Message),
        KeyNotFoundException =>
            Fail(StatusCodes.Status404NotFound, ErrorCodes.NotFound, "记录不存在"),
        ArgumentException or JsonException or InvalidCastException or FormatException =>
            Fail(StatusCodes.Status400BadRequest, ErrorCodes.ValidationError, ex.Message),
        _ => Fail(StatusCodes.Status500InternalServerError, ErrorCodes.InternalError, "内部错误"),
    };

    public static Task WriteAsync(HttpContext ctx, int status, object payload, CancellationToken ct = default)
    {
        ctx.Response.StatusCode = status;
        ctx.Response.ContentType = "application/json; charset=utf-8";
        return JsonSerializer.SerializeAsync(ctx.Response.Body, payload, Options, ct);
    }
}
