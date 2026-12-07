using System.Text;
using System.Threading.Channels;
using GitHub.Copilot;
using LLMLib.DTO;

namespace CopilotLib
{
	/// <summary>Serializes SDK events and completes the response after a bounded idle grace period.</summary>
	internal sealed class CopilotStreamEventHandler : IDisposable
	{
		private readonly Lock _lock = new();
		private readonly CopilotUsageTracker _usage;
		private readonly TimeSpan _idleGracePeriod;
		private readonly CancellationTokenSource _idleCancellation = new();
		private readonly Channel<LLMStreamItem> _channel = Channel.CreateUnbounded<LLMStreamItem>();
		private readonly Dictionary<string, StringBuilder> _streamedReasoning = [];
		private bool _idle;
		private bool _completed;

		internal CopilotStreamEventHandler(CopilotUsageTracker usage, TimeSpan idleGracePeriod)
		{
			_usage = usage;
			_idleGracePeriod = idleGracePeriod;
		}

		internal ChannelReader<LLMStreamItem> Reader => _channel.Reader;

		internal void Handle(SessionEvent evt)
		{
			lock (_lock)
			{
				if (_completed)
				{
					return;
				}

				switch (evt)
				{
					case AssistantMessageDeltaEvent delta:
						_channel.Writer.TryWrite(new LLMTextChunk(delta.Data.DeltaContent));
						break;
					case SessionErrorEvent error:
						_completed = true;
						_channel.Writer.TryComplete(new InvalidOperationException(error.Data.Message));
						break;
					case SessionIdleEvent when !_idle:
						_idle = true;
						_ = CompleteAfterIdleAsync();
						break;
					case AssistantReasoningDeltaEvent reasoningDelta:
						if (!string.IsNullOrEmpty(reasoningDelta.Data.DeltaContent))
						{
							if (!_streamedReasoning.TryGetValue(reasoningDelta.Data.ReasoningId, out StringBuilder? builder))
							{
								builder = new StringBuilder();
								_streamedReasoning[reasoningDelta.Data.ReasoningId] = builder;
							}
							builder.Append(reasoningDelta.Data.DeltaContent);
							_channel.Writer.TryWrite(new LLMReasoningChunk(reasoningDelta.Data.DeltaContent));
						}
						break;
					case AssistantReasoningEvent reasoning:
						// The final event may extend partially streamed text; emit only the missing suffix.
						if (!_streamedReasoning.Remove(reasoning.Data.ReasoningId, out StringBuilder? streamedBuilder))
						{
							if (!string.IsNullOrWhiteSpace(reasoning.Data.Content))
							{
								_channel.Writer.TryWrite(new LLMReasoningChunk(reasoning.Data.Content));
							}
						}
						else
						{
							string streamed = streamedBuilder.ToString();
							string? content = reasoning.Data.Content;
							if (content is not null
								&& content.Length > streamed.Length
								&& content.StartsWith(streamed, StringComparison.Ordinal))
							{
								_channel.Writer.TryWrite(new LLMReasoningChunk(content[streamed.Length..]));
							}
						}
						break;
					case ToolExecutionStartEvent toolStart:
						_channel.Writer.TryWrite(new LLMToolCallStarted(toolStart.Data.ToolName, toolStart.Data.ToolCallId));
						break;
					default:
						if (CopilotUsageTracker.GetAiCredits(evt) is decimal credits)
						{
							_channel.Writer.TryWrite(_usage.AddCredits(credits));
						}
						break;
				}
			}
		}

		private async Task CompleteAfterIdleAsync()
		{
			try
			{
				await Task.Delay(_idleGracePeriod, _idleCancellation.Token).ConfigureAwait(false);
				lock (_lock)
				{
					if (!_completed)
					{
						_completed = true;
						_channel.Writer.TryComplete();
					}
				}
			}
			catch (OperationCanceledException)
			{
			}
		}

		public void Dispose()
		{
			lock (_lock)
			{
				_completed = true;
				_channel.Writer.TryComplete();
			}
			_idleCancellation.Cancel();
			_idleCancellation.Dispose();
		}
	}
}
