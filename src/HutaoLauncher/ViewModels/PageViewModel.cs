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

    /// <summary>可预期的错误，显示给用户；其他的是程序错误。</summary>
    protected static bool IsExpected(Exception e) => e is ApiException or DbException or IOException or UnauthorizedAccessException or InvalidDataException;

    private Func<Task>? _next;

    /// <summary>有操作正在进行时，等它结束后再执行，只保留最后一次。用于忙碌时重新进入页面。</summary>
    protected void RunNext(Func<Task> action) => _next = action;

    /// <summary>执行一项操作并显示可预期的错误；已有操作在进行时忽略。</summary>
    /// <param name="keepMessage">保留上一项操作的提示。</param>
    protected async Task RunAsync(Func<Task> action, bool keepMessage = false)
    {
        if (IsBusy)
            return;
        IsBusy = true;
        if (!keepMessage)
            ClearMessage();
        try
        {
            await action();
        }
        catch (Exception e) when (IsExpected(e))
        {
            Show(e.Message, InfoBarSeverity.Error);
        }
        finally
        {
            IsBusy = false;
        }
        if (_next is { } next)
        {
            _next = null;
            await next();
        }
    }
}
