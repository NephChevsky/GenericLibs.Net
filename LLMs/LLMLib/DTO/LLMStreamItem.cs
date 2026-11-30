namespace LLMLib.DTO
{
	/// <summary>Base type for items emitted while streaming an LLM response.</summary>
	public abstract record LLMStreamItem;

	/// <summary>Text generated during an LLM response.</summary>
	/// <param name="Text">The generated text.</param>
	public sealed record LLMTextChunk(string Text) : LLMStreamItem;

	/// <summary>Reasoning (thinking) text the model generates while responding. Display-only; not part of the answer.</summary>
	/// <param name="Text">The reasoning text.</param>
	public sealed record LLMReasoningChunk(string Text) : LLMStreamItem;

	/// <summary>The model started a tool call.</summary>
	/// <param name="ToolName">The name of the tool being called.</param>
	/// <param name="ToolCallId">The provider's identifier for this tool call, when available.</param>
	public sealed record LLMToolCallStarted(string ToolName, string? ToolCallId = null) : LLMStreamItem;

	/// <summary>An update emitted every time the provider reports usage. Costs are in US dollars.</summary>
	/// <param name="ResponseCost">The total cost for the current <see cref="LLMLib.ILLMSession.AskStreamingAsync"/> call so far.</param>
	/// <param name="SessionCost">The total cost for the whole session, including earlier turns and turns from before a resume.</param>
	public sealed record LLMUsageUpdate(decimal ResponseCost, decimal SessionCost) : LLMStreamItem;
}
