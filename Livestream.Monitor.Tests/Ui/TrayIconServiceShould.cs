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
}
