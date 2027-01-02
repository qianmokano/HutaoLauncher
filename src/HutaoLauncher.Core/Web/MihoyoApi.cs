using System.Net;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace HutaoLauncher.Core.Web;

/// <summary>
/// 接口返回错误或网络失败。消息会直接显示给用户，因此不能包含请求地址，地址里可能有 authkey。
/// </summary>
public sealed class ApiException(int code, string message) : Exception(message)
{
    /// <summary>网络失败或响应无法解析，不是接口返回的错误码。</summary>
    public const int Network = int.MinValue;

    public int Code { get; } = code;

    /// <summary>接口返回的请求编号，申请人机验证时要带上。</summary>
    public string? TraceId { get; init; }

    /// <summary>断网、超时或服务器暂时故障，过一会儿可能恢复。</summary>
    public bool IsTransient { get; init; }

    /// <summary>提交签到后才出错时，官方的当天日期；其他情况为 null。</summary>
    internal string? SignDate { get; set; }
}

/// <summary>米哈游接口共用的 {retcode, message, data} 格式。</summary>
public static class MihoyoApi
{
    internal static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        // 便笺里参量质变仪的时间字段首字母大写
        PropertyNameCaseInsensitive = true,
        NumberHandling = JsonNumberHandling.AllowReadingFromString,
        Converters = { new FlexibleStringConverter() },
    };

    private sealed record Envelope([property: JsonRequired] int Retcode, string? Message, JsonElement Data);

    public static HttpClient CreateClient() => new(new SocketsHttpHandler
    {
        AutomaticDecompression = DecompressionMethods.All,
        // 凭据只放在指定请求里，不跟随跳转，也不保存响应里的 Cookie
        AllowAutoRedirect = false,
        UseCookies = false,
        PooledConnectionLifetime = TimeSpan.FromMinutes(5),
    })
    {
        Timeout = TimeSpan.FromSeconds(20),
    };

    internal static async Task<T> SendAsync<T>(HttpClient http, HttpRequestMessage request, CancellationToken ct)
    {
        var host = request.RequestUri!.Host;
        try
        {
            using var response = await http.SendAsync(request, ct).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
                throw new ApiException(ApiException.Network, $"{host} 返回 HTTP {(int)response.StatusCode}，请稍后重试。") { IsTransient = (int)response.StatusCode >= 500 };
            var body = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            var envelope = JsonSerializer.Deserialize<Envelope>(body, Options) ?? throw new JsonException();
            if (envelope.Retcode != 0)
                throw new ApiException(envelope.Retcode, $"{(string.IsNullOrWhiteSpace(envelope.Message) ? "米哈游接口返回错误" : envelope.Message)}（{envelope.Retcode}）")
                {
                    TraceId = response.Headers.TryGetValues("x-trace-id", out var trace) ? trace.FirstOrDefault() : null,
                };
            // 只提交不读取的接口可能返回 null，由下面按类型判断
            if (envelope.Data.ValueKind is JsonValueKind.Undefined)
                throw new JsonException();
            return envelope.Data.Deserialize<T>(Options) ?? throw new JsonException();
        }
        catch (JsonException)
        {
            throw new ApiException(ApiException.Network, $"无法识别 {host} 返回的数据，接口可能已经变化。");
        }
        catch (HttpRequestException e)
        {
            throw new ApiException(ApiException.Network, $"无法连接 {host}：{e.HttpRequestError}") { IsTransient = true };
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new ApiException(ApiException.Network, $"连接 {host} 超时。") { IsTransient = true };
        }
    }
}

/// <summary>同一个字段有的工具或接口写成字符串，有的写成数字。</summary>
internal sealed class FlexibleStringConverter : JsonConverter<string>
{
    public override string? Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options) => reader.TokenType switch
    {
        JsonTokenType.String => reader.GetString(),
        JsonTokenType.Number => reader.TryGetInt64(out var number) ? number.ToString() : throw new JsonException(),
        JsonTokenType.Null => null,
        _ => throw new JsonException(),
    };

    public override void Write(Utf8JsonWriter writer, string value, JsonSerializerOptions options) => writer.WriteStringValue(value);
}
