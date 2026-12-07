using System.Text;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;

namespace CopilotLib
{
	/// <summary>
	/// Adds the SDK's override marker (<c>CopilotTool.OverridesBuiltInToolKey</c>, internal) to a caller tool.
	/// It also turns tool exceptions into text results (and logs them), because the SDK otherwise reports a generic "Tool execution failed".
	/// </summary>
	internal sealed class OverridingTool : DelegatingAIFunction
	{
		private const string OverridesBuiltInToolKey = "is_override";
		private const int MaxInnerExceptions = 5;

		private readonly ILogger _logger;
		private readonly string _sessionId;

		public OverridingTool(AIFunction innerFunction, ILogger logger, string sessionId) : base(innerFunction)
		{
			_logger = logger;
			_sessionId = sessionId;
			Dictionary<string, object?> properties = new(innerFunction.AdditionalProperties) { [OverridesBuiltInToolKey] = true };
			AdditionalProperties = properties;
		}

		public override IReadOnlyDictionary<string, object?> AdditionalProperties { get; }

		protected override async ValueTask<object?> InvokeCoreAsync(AIFunctionArguments arguments, CancellationToken cancellationToken)
		{
			try
			{
				return await base.InvokeCoreAsync(arguments, cancellationToken);
			}
			catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
			{
				throw;
			}
			catch (Exception ex)
			{
				_logger.LogError(ex, "Tool {ToolName} failed in Copilot session {SessionId}", Name, _sessionId);
				return FormatError(Name, ex);
			}
		}

		internal static string FormatError(string toolName, Exception ex)
		{
			StringBuilder sb = new();
			sb.Append("Error: tool '").Append(toolName).Append("' failed: ").Append(ex.GetType().Name).Append(": ").Append(ex.Message);
			Exception? inner = ex.InnerException;
			for (int i = 0; inner is not null && i < MaxInnerExceptions; i++, inner = inner.InnerException)
			{
				sb.Append(" ---> ").Append(inner.GetType().Name).Append(": ").Append(inner.Message);
			}

			return sb.ToString();
		}
	}
}
