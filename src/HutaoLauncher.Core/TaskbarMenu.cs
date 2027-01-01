using System.Runtime.InteropServices;

namespace HutaoLauncher.Core;

/// <summary>右键任务栏图标时的“启动”菜单。没有安装包的程序不能用 WinRT 的 JumpList，所以用系统自带的接口。</summary>
public static class TaskbarMenu
{
    /// <summary>每个客户端一项，点击后和桌面快捷方式一样直接启动游戏。没有客户端时清空菜单。</summary>
    /// <exception cref="IOException">系统拒绝修改。</exception>
    public static void Update(IEnumerable<GameInstall> games, string launcherExe)
    {
        object? list = null, tasks = null;
        try
        {
            list = new DestinationList();
            tasks = new ObjectCollection();
            var destinations = (ICustomDestinationList)list;
            destinations.BeginList(out _, typeof(IObjectArray).GUID, out var removed);
            Marshal.ReleaseComObject(removed);
            var any = false;
            foreach (var game in games.DistinctBy(x => x.GameBiz))
            {
                var link = LaunchShortcut.CreateLink(game, launcherExe);
                try
                {
                    LaunchShortcut.SetTitle(link, $"启动{game.RegionName}");
                    ((IObjectCollection)tasks).AddObject(link);
                    any = true;
                }
                finally
                {
                    Marshal.ReleaseComObject(link);
                }
            }
            // 系统不接受空的列表，直接提交就是清空
            if (any)
                destinations.AddUserTasks((IObjectArray)tasks);
            destinations.CommitList();
        }
        catch (Exception e) when (e is COMException or UnauthorizedAccessException or ArgumentException or InvalidCastException)
        {
            throw new IOException($"无法更新任务栏菜单：{e.Message}", e);
        }
        finally
        {
            if (tasks is not null)
                Marshal.ReleaseComObject(tasks);
            if (list is not null)
                Marshal.ReleaseComObject(list);
        }
    }

    [ComImport, Guid("77F10CF0-3DB5-4966-B520-B7C54FD35ED6")]
    private class DestinationList;

    [ComImport, Guid("2D3468C1-36A7-43B6-AC24-D3F02FD9607A")]
    private class ObjectCollection;

    /// <summary>方法的顺序不能改变，没有用到的只占位置。</summary>
    [ComImport, Guid("6332DEBF-87B5-4670-90C0-5E57B408A49E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ICustomDestinationList
    {
        void SetAppID();
        void BeginList(out uint slots, in Guid type, [MarshalAs(UnmanagedType.IUnknown)] out object removed);
        void AppendCategory();
        void AppendKnownCategory();
        void AddUserTasks(IObjectArray tasks);
        void CommitList();
    }

    [ComImport, Guid("92CA9DCD-5622-4BBA-A805-5E9F541BD8C9"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IObjectArray
    {
        void GetCount();
        void GetAt();
    }

    [ComImport, Guid("5632B1A4-E38A-400A-928A-D4CD63230295"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IObjectCollection
    {
        void GetCount();
        void GetAt();
        void AddObject([MarshalAs(UnmanagedType.IUnknown)] object item);
    }
}
