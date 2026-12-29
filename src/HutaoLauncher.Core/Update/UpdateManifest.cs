using System.Security.Cryptography;
using System.Text.Json;

namespace HutaoLauncher.Core.Update;

/// <summary>
/// 一个可用的新版本。只能通过 <see cref="Parse"/> 得到，内容都已通过签名校验。
/// </summary>
/// <param name="Url">安装包地址。</param>
/// <param name="Sha256">安装包的 SHA-256，十六进制。</param>
public sealed record UpdateManifest(string Version, string Url, long Size, string Sha256, string Notes)
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web);

    /// <summary>对 Payload 解码后的原始字节签名，避免 JSON 格式差异影响结果。</summary>
    private sealed record Envelope(string Payload, string Signature);

    /// <summary>主公钥和备用公钥，私钥不在仓库里。</summary>
    public static IReadOnlyList<string> TrustedKeys { get; } = [ReadKey("update-key.pem"), ReadKey("update-key-backup.pem")];

    /// <exception cref="InvalidDataException">格式不对，或签名与 <paramref name="keys"/> 都不匹配。</exception>
    public static UpdateManifest Parse(string text, IReadOnlyList<string> keys)
    {
        try
        {
            var envelope = JsonSerializer.Deserialize<Envelope>(text, Options);
            if (envelope is not { Payload: not null, Signature: not null })
                throw new InvalidDataException("更新信息格式不正确。");
            var payload = Convert.FromBase64String(envelope.Payload);
            var signature = Convert.FromBase64String(envelope.Signature);
            if (!keys.Any(x => Verify(x, payload, signature)))
                throw new InvalidDataException("更新信息的签名不正确，已忽略。");

            var manifest = JsonSerializer.Deserialize<UpdateManifest>(payload, Options);
            if (manifest is not { Url: not null, Sha256.Length: 64, Size: > 0 }
                || !System.Version.TryParse(manifest.Version, out _)
                || !Uri.TryCreate(manifest.Url, UriKind.Absolute, out var url) || url.Scheme != Uri.UriSchemeHttps)
                throw new InvalidDataException("更新信息内容不完整。");
            return manifest with { Notes = manifest.Notes ?? "" };
        }
        catch (Exception e) when (e is JsonException or FormatException)
        {
            throw new InvalidDataException("更新信息格式不正确。", e);
        }
    }

    public bool IsNewerThan(Version current) => Normalize(System.Version.Parse(Version)) > Normalize(current);

    /// <summary>没有写的部分是 -1，“0.2”和“0.2.0.0”要当成同一版本。</summary>
    private static Version Normalize(Version x) => new(x.Major, x.Minor, Math.Max(x.Build, 0), Math.Max(x.Revision, 0));

    private static bool Verify(string pem, byte[] payload, byte[] signature)
    {
        using var key = ECDsa.Create();
        key.ImportFromPem(pem);
        // openssl 输出的是 DER 格式
        return key.VerifyData(payload, signature, HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence);
    }

    private static string ReadKey(string name)
    {
        using var stream = typeof(UpdateManifest).Assembly.GetManifestResourceStream(name)!;
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}
