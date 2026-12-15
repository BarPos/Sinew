using System.Text;
using BarPos.Sinew.Runtime;

namespace Sinew.Tests.Unit;

public sealed class CancellationTests
{
    [Fact]
    public async Task Cancelling_stops_the_run_before_the_next_statement()
    {
        using var cts = new CancellationTokenSource();
        var output = new CancelOnWrite(cts);
        var engine = SinewEngine.Create(new SinewOptions { Output = output, Notes = TextWriter.Null, AllowRebinding = true });

        var run = engine.RunAsync("first = 1\nprint(\"one\")\nsecond = 2\nprint(\"two\")", cancellationToken: cts.Token);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => run);
        Assert.Contains("one", output.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("two", output.Text, StringComparison.Ordinal);

        // Bindings made before the cancel stay, and the engine runs again with a new token.
        var after = await engine.RunAsync("first", cancellationToken: TestContext.Current.CancellationToken);
        Assert.Null(after.Error);
        Assert.Equal("1", after.Display!.Trim());
        Assert.NotNull((await engine.RunAsync("second", cancellationToken: TestContext.Current.CancellationToken)).Error);
    }

    [Fact]
    public async Task Cancelling_stops_a_function_that_calls_itself()
    {
        using var cts = new CancellationTokenSource();
        var output = new CancelOnWrite(cts);
        var engine = SinewEngine.Create(new SinewOptions { Output = output, Notes = TextWriter.Null });

        var run = engine.RunAsync(
            """
            fn countdown(n) do
              if n == 50 do print("halfway") end
              if n == 0 do 0 else countdown(n - 1) end
            end
            countdown(100)
            """,
            cancellationToken: cts.Token);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => run);
        Assert.Equal("halfway", output.Text.Trim());
    }

    [Fact]
    public async Task A_run_that_is_not_cancelled_is_unchanged()
    {
        var engine = SinewEngine.Create(new SinewOptions { Notes = TextWriter.Null });

        var result = await engine.RunAsync("1 + 2", cancellationToken: TestContext.Current.CancellationToken);

        Assert.Null(result.Error);
        Assert.Equal("3", result.Display!.Trim());
    }

    /// <summary>An output that cancels the run the first time something is printed.</summary>
    private sealed class CancelOnWrite(CancellationTokenSource cts) : TextWriter
    {
        private readonly StringBuilder _text = new();

        public override Encoding Encoding => Encoding.UTF8;

        public string Text => _text.ToString();

        public override void Write(char value)
        {
            _text.Append(value);
            cts.Cancel();
        }

        public override void Write(string? value)
        {
            _text.Append(value);
            cts.Cancel();
        }
    }
}
