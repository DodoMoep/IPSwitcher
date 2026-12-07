using System.IO.Pipes;
using IPSwitcher.Core.Abstractions;
using IPSwitcher.Core.Configuration;
using IPSwitcher.Core.Ipc;
using IPSwitcher.Core.Models;
using IPSwitcher.ElevatedHelper;
using IPSwitcher.Infrastructure.Privileged;
using IPSwitcher.Tests.Fakes;

namespace IPSwitcher.Tests;

/// <summary>The automatic undo, with the real client and helper logic on both ends of a pipe.</summary>
public sealed class ConfirmationTests : IAsyncLifetime
{
    private readonly FakeNetwork _network = new();
    private readonly NamedPipeServerStream _server;
    private readonly NamedPipeClientStream _client;

    public ConfirmationTests()
    {
        var name = $"IPSwitcher.Tests-{Guid.NewGuid():N}";
        _server = new NamedPipeServerStream(name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
        _client = new NamedPipeClientStream(".", name, PipeDirection.InOut, PipeOptions.Asynchronous);
    }

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    private bool IsApplied => !_network.Adapter.Configuration!.Ipv4.DhcpEnabled;

    public async ValueTask InitializeAsync() => await Task.WhenAll(_server.WaitForConnectionAsync(Cancel), _client.ConnectAsync(Cancel));

    public async ValueTask DisposeAsync()
    {
        await _client.DisposeAsync();
        await _server.DisposeAsync();
    }

    [Fact]
    public async Task Keeps_a_confirmed_change()
    {
        var (channel, session) = await ApplyAsync(TimeSpan.FromSeconds(1));
        Assert.True(IsApplied);
        var result = await DecideAsync(channel, _ => Task.FromResult(true));
        await session;
        Assert.Equal(OperationStatus.Succeeded, result.Status);
        Assert.True(IsApplied);
    }

    [Fact]
    public async Task Undoes_a_rejected_change()
    {
        var (channel, _) = await ApplyAsync(TimeSpan.FromSeconds(1));
        var result = await DecideAsync(channel, _ => Task.FromResult(false));
        Assert.Equal(OperationStatus.RevertedOnRequest, result.Status);
        Assert.False(IsApplied);
        Assert.True(result.FinalState?.Ipv4.DhcpEnabled);
    }

    [Fact]
    public async Task Undoes_the_change_when_the_time_is_up_and_stops_asking()
    {
        var (channel, _) = await ApplyAsync(TimeSpan.FromMilliseconds(10));
        var asking = new TaskCompletionSource();
        var result = await DecideAsync(channel, async token =>
        {
            try
            {
                await Task.Delay(Timeout.Infinite, token);
            }
            finally
            {
                asking.SetResult();
            }

            return true;
        });
        Assert.Equal(OperationStatus.RevertedUnconfirmed, result.Status);
        Assert.False(IsApplied);
        await asking.Task.WaitAsync(TimeSpan.FromSeconds(5), Cancel);
    }

    [Fact]
    public async Task Undoes_the_change_if_asking_fails()
    {
        var (channel, _) = await ApplyAsync(TimeSpan.FromMilliseconds(10));
        var result = await DecideAsync(channel, _ => throw new InvalidOperationException("No window"));
        Assert.Equal(OperationStatus.RevertedUnconfirmed, result.Status);
    }

    [Fact]
    public async Task Undoes_the_change_at_once_if_the_app_crashes()
    {
        var (_, session) = await ApplyAsync(TimeSpan.FromHours(1));
        Assert.True(IsApplied);
        await _server.DisposeAsync();

        // Nobody is left to report to, but the previous state must be back.
        await Record.ExceptionAsync(() => session.WaitAsync(TimeSpan.FromSeconds(10), Cancel));
        Assert.False(IsApplied);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(9)]
    [InlineData(301)]
    [InlineData(-1)]
    public void Rejects_unreasonable_times(int seconds) => Assert.NotNull(HelperRequestValidator.GetError(Request(seconds)));

    private static ApplyConfigurationRequest Request(int seconds) =>
        new() { InterfaceGuid = TestData.AdapterId, Target = TestData.StaticTarget(), ConfirmationSeconds = seconds };

    private static Task<OperationResult> DecideAsync(MessageChannel channel, Func<CancellationToken, Task<bool>> confirm) =>
        ElevatedHelperClient.DecideAsync(channel, TimeSpan.FromSeconds(10), new Participant(confirm));

    /// <summary>Runs until the helper asks for the confirmation.</summary>
    private async Task<(MessageChannel Channel, Task Session)> ApplyAsync(TimeSpan unit)
    {
        var executor = new ConfigurationExecutor(_network, _network, new ExecutorTimings { Settle = TimeSpan.Zero });
        var session = new HelperSession(_network, _network, executor) { ConfirmationUnit = unit }.RunAsync(_client);
        var channel = new MessageChannel(_server);
        await channel.SendAsync<AppMessage>(Request(10), Cancel);
        Assert.IsType<BackupCreated>(await channel.ReceiveAsync<HelperMessage>(Cancel));
        await channel.SendAsync<AppMessage>(new BackupAcknowledgement { Saved = true }, Cancel);
        Assert.Equal(10, Assert.IsType<ConfirmationRequired>(await channel.ReceiveAsync<HelperMessage>(Cancel)).Seconds);
        return (channel, session);
    }

    private sealed class Participant(Func<CancellationToken, Task<bool>> confirm) : IChangeParticipant
    {
        public Task SaveBackupAsync(InterfaceSnapshot snapshot) => Task.CompletedTask;

        public async Task<bool> ConfirmAsync(TimeSpan timeLimit, CancellationToken cancellationToken) => await confirm(cancellationToken);
    }
}
