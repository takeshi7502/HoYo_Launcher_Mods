using System;

namespace HoYoLauncherModsWinUI.Services;

public class ToastService
{
    public event EventHandler<ToastEventArgs>? ToastRequested;

    public void Show(string message, bool isError = false)
        => ToastRequested?.Invoke(this, new ToastEventArgs(message, isError));
}

public class ToastEventArgs : EventArgs
{
    public string Message { get; }
    public bool IsError { get; }

    public ToastEventArgs(string message, bool isError)
    {
        Message = message;
        IsError = isError;
    }
}
