namespace HutaoLauncher.Core.Gacha;

/// <summary>分享时隐藏 UID 的中间部分。</summary>
public static class MaskedUid
{
    private const int Visible = 3;

    public static string Of(string uid) => uid.Length <= Visible * 2 ? new string('*', uid.Length) : $"{uid[..Visible]}***{uid[^Visible..]}";
}
