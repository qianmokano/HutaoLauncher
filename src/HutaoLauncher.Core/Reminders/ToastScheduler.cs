using System.Runtime.InteropServices;
using System.Security;
using Microsoft.Win32;
using Windows.Data.Xml.Dom;
using Windows.UI.Notifications;

namespace HutaoLauncher.Core.Reminders;

/// <summary>
/// 把提醒登记为 Windows 定时通知，到时间由系统弹出，启动器不用运行。
/// Windows App SDK 的通知接口不支持定时，也不支持以管理员身份运行的程序，所以用系统自带的接口。
/// </summary>
/// <param name="appId">通知使用的应用标识，没有安装包的程序需要自己在注册表登记。</param>
/// <param name="iconPath">通知里显示的图标。</param>
public sealed class ToastScheduler(string appId, string iconPath)
{
    /// <summary>系统不接受已经过去的时间，留出登记所需的时间。</summary>
    private static readonly TimeSpan MinDelay = TimeSpan.FromSeconds(5);

    private string RegistryKey => $@"Software\Classes\AppUserModelId\{appId}";

    /// <summary>用新的提醒替换全部已登记的提醒。</summary>
    /// <exception cref="IOException">系统拒绝登记通知。</exception>
    public void Replace(IReadOnlyList<Reminder> reminders)
    {
        try
        {
            Register();
            var notifier = ToastNotificationManager.CreateToastNotifier(appId);
            foreach (var old in notifier.GetScheduledToastNotifications())
                notifier.RemoveFromSchedule(old);
            if (reminders.Count > 0 && !IsKnown(notifier))
                Introduce(notifier);
            foreach (var x in reminders)
            {
                if (x.At > DateTimeOffset.Now + MinDelay)
                    notifier.AddToSchedule(new ScheduledToastNotification(ToXml(x), x.At) { Tag = x.Id });
            }
        }
        catch (Exception e) when (e is COMException or UnauthorizedAccessException or ArgumentException or SecurityException)
        {
            throw new IOException($"无法设置 Windows 通知：{e.Message}", e);
        }
    }

    /// <summary>用户在 Windows 设置里关闭了通知；系统无法判断时返回 false。</summary>
    public bool IsBlocked()
    {
        var notifier = ToastNotificationManager.CreateToastNotifier(appId);
        return IsKnown(notifier) && notifier.Setting != NotificationSetting.Enabled;
    }

    /// <summary>从没发过通知的程序，查询设置时会报“找不到元素”。</summary>
    private static bool IsKnown(ToastNotifier notifier)
    {
        try
        {
            _ = notifier.Setting;
            return true;
        }
        catch (Exception e) when (e is COMException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>
    /// 发一条不弹出的通知再删掉。没有发过通知的程序，定时通知到时间会被系统直接丢弃，而且没有任何错误。
    /// </summary>
    private void Introduce(ToastNotifier notifier)
    {
        const string tag = "introduce";
        notifier.Show(new ToastNotification(ToXml(new Reminder(tag, "HutaoLauncher", "", default))) { Tag = tag, Group = tag, SuppressPopup = true });
        ToastNotificationManager.History.Remove(tag, tag, appId);
    }

    private void Register()
    {
        using var key = Registry.CurrentUser.CreateSubKey(RegistryKey);
        key.SetValue("DisplayName", "HutaoLauncher");
        key.SetValue("IconUri", iconPath);
    }

    /// <summary>测试用：删除登记。</summary>
    internal void Unregister() => Registry.CurrentUser.DeleteSubKeyTree(RegistryKey, throwOnMissingSubKey: false);

    internal static XmlDocument ToXml(Reminder x)
    {
        var xml = new XmlDocument();
        xml.LoadXml($"""
            <toast scenario="default"><visual><binding template="ToastGeneric"><text>{SecurityElement.Escape(x.Title)}</text><text>{SecurityElement.Escape(x.Text)}</text></binding></visual></toast>
            """);
        return xml;
    }
}
