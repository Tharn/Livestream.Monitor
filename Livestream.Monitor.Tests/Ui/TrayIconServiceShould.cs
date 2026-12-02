using System;
using System.Threading.Tasks;
using Livestream.Monitor.Tests.TestFramework;
using Livestream.Monitor.WPF.Core.UI;
using Xunit;

namespace Livestream.Monitor.Tests.Ui;

public class TrayIconServiceShould
{
    [Fact]
    public Task BeDisposableMoreThanOnce() => StaThread.Run(() =>
    {
        var service = new TrayIconService(() => { }, () => Task.CompletedTask);

        service.Dispose();
        var exception = Record.Exception(service.Dispose);

        Assert.Null(exception);
        return Task.CompletedTask;
    });

    [Fact]
    public Task AskTheApplicationToCloseWhenExitIsChosen() => StaThread.Run(async () =>
    {
        var exits = 0;
        using var service = new TrayIconService(() => { }, () =>
        {
            exits++;
            return Task.CompletedTask;
        });

        await service.ExitAsync();

        Assert.Equal(1, exits);
    });

    [Fact]
    public Task NotLetAFailureToCloseEndTheProcess() => StaThread.Run(async () =>
    {
        using var service = new TrayIconService(() => { }, () => throw new InvalidOperationException("DialogResult"));

        var exception = await Record.ExceptionAsync(service.ExitAsync);

        Assert.Null(exception);
    });
}
