using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using Xunit;

namespace CopilotLib.Tests
{
	public class CopilotToolFailureTests
	{
		private sealed record LogEntry(LogLevel Level, string Message, Exception? Exception);

		private sealed class CapturingLogger : ILogger
		{
			public List<LogEntry> Entries { get; } = [];

			public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

			public bool IsEnabled(LogLevel logLevel) => true;

			public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
			{
				Entries.Add(new LogEntry(logLevel, formatter(state, exception), exception));
			}
		}

		private static AIFunction Create(Delegate d, string name) => AIFunctionFactory.Create(d, name);

		[Fact]
		public async Task ThrowingTool_ReturnsErrorTextAndLogsOnce()
		{
			InvalidOperationException thrown = new("boom");
			CapturingLogger logger = new();
			OverridingTool tool = new(Create((Func<string>)(() => throw thrown), "invalid_tool"), logger, "session-1");

			object? result = await tool.InvokeAsync(new AIFunctionArguments());

			string text = Assert.IsType<string>(result is System.Text.Json.JsonElement je ? je.GetString() : result);
			Assert.Contains("invalid_tool", text);
			Assert.Contains("InvalidOperationException", text);
			Assert.Contains("boom", text);
			LogEntry entry = Assert.Single(logger.Entries);
			Assert.Equal(LogLevel.Error, entry.Level);
			Assert.Same(thrown, entry.Exception);
			Assert.Contains("invalid_tool", entry.Message);
			Assert.Contains("session-1", entry.Message);
		}

		[Fact]
		public async Task ThrowingToolWithInnerException_ReturnsBothMessages()
		{
			CapturingLogger logger = new();
			OverridingTool tool = new(Create((Func<string>)(() => throw new InvalidOperationException("outer problem", new ArgumentException("inner problem"))), "my_tool"), logger, "session-1");

			object? result = await tool.InvokeAsync(new AIFunctionArguments());

			string text = Assert.IsType<string>(result);
			Assert.Contains("outer problem", text);
			Assert.Contains("inner problem", text);
			Assert.Contains("ArgumentException", text);
		}

		[Fact]
		public async Task SuccessfulTool_ReturnsResultAndLogsNothing()
		{
			CapturingLogger logger = new();
			OverridingTool tool = new(Create((Func<string>)(() => "fine"), "my_tool"), logger, "session-1");

			object? result = await tool.InvokeAsync(new AIFunctionArguments());

			Assert.Equal("fine", result is System.Text.Json.JsonElement je ? je.GetString() : result);
			Assert.Empty(logger.Entries);
		}

		[Fact]
		public async Task CancelledTool_ThrowsAndLogsNothing()
		{
			CapturingLogger logger = new();
			OverridingTool tool = new(Create((Func<CancellationToken, string>)(ct => { ct.ThrowIfCancellationRequested(); return "x"; }), "my_tool"), logger, "session-1");
			using CancellationTokenSource cts = new();
			await cts.CancelAsync();

			await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => await tool.InvokeAsync(new AIFunctionArguments(), cts.Token));

			Assert.Empty(logger.Entries);
		}

		[Fact]
		public void Wrapper_KeepsOverrideMarker()
		{
			OverridingTool tool = new(Create((Func<string>)(() => "x"), "my_tool"), new CapturingLogger(), "session-1");

			Assert.Equal(true, tool.AdditionalProperties["is_override"]);
		}
	}
}
