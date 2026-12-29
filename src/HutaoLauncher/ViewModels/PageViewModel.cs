using System.Data.Common;
using CommunityToolkit.Mvvm.ComponentModel;
using HutaoLauncher.Core.Web;
using Microsoft.UI.Xaml.Controls;

namespace HutaoLauncher.ViewModels;

/// <summary>数据页面共用的提示和忙碌状态。</summary>
public abstract partial class PageViewModel : ObservableObject
{
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsIdle))]
    public partial bool IsBusy { get; private set; }

    public bool IsIdle => !IsBusy;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasMessage))]
    public partial string Message { get; private set; } = "";

    [ObservableProperty]
    public partial InfoBarSeverity MessageSeverity { get; private set; }

    public bool HasMessage => Message.Length > 0;

    public virtual void ClearMessage() => Message = "";

    protected void Show(string message, InfoBarSeverity severity = InfoBarSeverity.Informational)
    {
        MessageSeverity = severity;
        Message = message;
    }

    /// <summary>执行一项操作并显示可预期的错误；已有操作在进行时忽略。</summary>
    protected async Task RunAsync(Func<Task> action)
    {
        if (IsBusy)
            return;
        IsBusy = true;
        ClearMessage();
        try
        {
            await action();
        }
        catch (Exception e) when (e is ApiException or DbException or IOException or UnauthorizedAccessException or InvalidDataException)
        {
            Show(e.Message, InfoBarSeverity.Error);
        }
        finally
        {
            IsBusy = false;
        }
    }
}
