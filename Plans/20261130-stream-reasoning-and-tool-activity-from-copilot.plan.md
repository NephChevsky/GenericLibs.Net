# Plan: Stream reasoning and tool activity from Copilot

Repository: `D:\dev\GenericLibs.Net`

## TL;DR

Add two backward-compatible stream item types to LLMLib: `LLMReasoningChunk` for model reasoning text and `LLMToolCallStarted` for tool calls the model starts. CopilotLib's `CopilotStreamEventHandler` maps the matching GitHub Copilot SDK 1.0.34 events to them; today it drops those events. LLMLib goes to 0.4.0 and CopilotLib to 0.7.0, and both are packed into the local NuGet feed. The CodeAssistant web app can then show live 'Thinking' blocks and tool activity during planning, chat and implementation runs. That work is in the CodeAssistant plan, which depends on this one.

## Findings

- `LLMStreamItem` (LLMs/LLMLib/DTO/LLMStreamItem.cs) has only `LLMTextChunk` and `LLMUsageUpdate`.
- `CopilotStreamEventHandler.Handle` maps only `AssistantMessageDeltaEvent`, `SessionErrorEvent`, `SessionIdleEvent` and usage credits. Every other SDK event, including reasoning and tool execution, is dropped in its `default` branch.
- Sessions are created with `Streaming = true` (CopilotService.GetSessionAsync), so the SDK can emit delta events.
- CopilotLib targets GitHub.Copilot.SDK 1.0.34 (Directory.Packages.props). The reasoning and tool event type names, expected to be assistant.reasoning_delta, assistant.reasoning and tool.execution_start, could not be checked from the workspace.
- `ChatBotController` (LLMLib) handles only `LLMTextChunk` (`if (item is LLMTextChunk)`), so it already ignores new item types.
- CopilotLib references LLMLib through PackageReference, with the version set centrally in Directory.Packages.props (currently LLMLib 0.3.0). LLMLib 0.4.0 must therefore be packed into `local-nuget-feed` before CopilotLib can build against it.
- `local-nuget-feed` and `nuget.config` are git-ignored. CodeAssistant restores `Neph.GenericLibs.Net.*` from `D:\dev\GenericLibs.Net\local-nuget-feed`. Publishing to nuget.org goes through manual workflow_dispatch workflows (publish-llmlib-nuget.yml, publish-copilotlib-nuget.yml).
- `CopilotStreamEventHandlerTests` builds events with `SessionEvent.FromJson`, so mapping tests can be written the same way.

## Acceptance criteria

### AC-01

Given a Copilot session with streaming enabled, when the SDK emits reasoning delta events (or a complete reasoning event without deltas) during a response, then AskStreamingAsync yields LLMReasoningChunk items with that text, in order with text and usage items, and never duplicates streamed reasoning.

| Test | Kind | Description | How to run | Expected result |
|------|------|-------------|------------|-----------------|
| AT-01.1 | Unit | Run the ReasoningDeltasAreStreamedInOrderWithText and CompleteReasoningIsEmittedOnlyWhenNotStreamed tests. | dotnet test LLMs/CopilotLib.Tests --filter "FullyQualifiedName~CopilotStreamEventHandlerTests" | Both tests pass. Reasoning chunks appear in the expected order, and completed reasoning that was already streamed is not repeated. |

### AC-02

Given a Copilot session, when the SDK reports a tool execution start, then AskStreamingAsync yields an LLMToolCallStarted item with the tool name and call id.

| Test | Kind | Description | How to run | Expected result |
|------|------|-------------|------------|-----------------|
| AT-02.1 | Unit | Run the ToolExecutionStartIsStreamed test. | dotnet test LLMs/CopilotLib.Tests --filter "FullyQualifiedName~ToolExecutionStartIsStreamed" | The test passes and the item equals LLMToolCallStarted("submit_plan", "c1"). |

### AC-03

Given existing consumers that only handle LLMTextChunk and LLMUsageUpdate (ChatBotController, the existing tests), when the new items are streamed, then their behavior does not change: idle completion, error completion and usage totals stay the same.

| Test | Kind | Description | How to run | Expected result |
|------|------|-------------|------------|-----------------|
| AT-03.1 | Unit | Run the whole CopilotLib test project, including the existing ordering, idle, error and concurrency tests. | dotnet test LLMs/CopilotLib.Tests | All tests pass, both old and new. Integration tests that need a token may be skipped as before. |
| AT-03.2 | Integration | Build the whole solution. | dotnet build GenericLibs.Net.slnx -c Release | The build succeeds with no new warnings. |

### AC-04

Given the local feed, when CodeAssistant restores, then Neph.GenericLibs.Net.LLMLib 0.4.0 and Neph.GenericLibs.Net.CopilotLib 0.7.0 (depending on LLMLib >= 0.4.0) are available.

| Test | Kind | Description | How to run | Expected result |
|------|------|-------------|------------|-----------------|
| AT-04.1 | Manual | List the local feed and look at the CopilotLib package's nuspec dependencies. | Get-ChildItem local-nuget-feed\Neph.GenericLibs.Net.LLMLib.0.4.0.nupkg, local-nuget-feed\Neph.GenericLibs.Net.CopilotLib.0.7.0.nupkg; open the CopilotLib .nupkg (zip) and read its .nuspec | Both packages exist, and the CopilotLib nuspec lists Neph.GenericLibs.Net.LLMLib version 0.4.0 as a dependency. |

## Relevant files

- `LLMs/LLMLib/DTO/LLMStreamItem.cs` (modify) — Add LLMReasoningChunk and LLMToolCallStarted records.
- `LLMs/LLMLib/ILLMSession.cs` (modify) — Document the new stream items on AskStreamingAsync.
- `LLMs/LLMLib/LLMLib.csproj` (modify) — Bump the version to 0.4.0.
- `LLMs/CopilotLib/CopilotStreamEventHandler.cs` (modify) — Map the SDK reasoning and tool-start events to the new items.
- `LLMs/CopilotLib/CopilotLLMSession.cs` (modify) — Update the AskStreamingAsync doc.
- `LLMs/CopilotLib/CopilotLib.csproj` (modify) — Bump the version to 0.7.0.
- `Directory.Packages.props` (modify) — Point LLMLib to 0.4.0 for CopilotLib.
- `LLMs/CopilotLib.Tests/CopilotStreamEventHandlerTests.cs` (modify) — Unit tests for the new mappings.
- `LLMs/LLMLib/Controllers/ChatBotController.cs` (reference) — An existing consumer that must keep ignoring the new items.
- `LLMs/CopilotLib/CopilotService.cs` (reference) — Confirms that sessions are created with Streaming = true.
- `.github/workflows/publish-llmlib-nuget.yml` (reference) — Manual nuget.org publish for LLMLib.
- `.github/workflows/publish-copilotlib-nuget.yml` (reference) — Manual nuget.org publish for CopilotLib.

## Decisions

- Reasoning and tool activity are new `LLMStreamItem` records. This is additive and backward compatible; consumers that switch on item type ignore them.
- `LLMReasoningChunk(string Text)` carries reasoning delta text. If the SDK sends a complete reasoning message with no deltas for that reasoning id, its full content is emitted once as an `LLMReasoningChunk`, so models that don't stream reasoning still show something.
- `LLMToolCallStarted(string ToolName, string? ToolCallId = null)` is emitted when the SDK reports that a tool execution has started.
- Version bumps: LLMLib 0.3.0 → 0.4.0 and CopilotLib 0.6.0 → 0.7.0 (minor, additive), with Directory.Packages.props updated to LLMLib 0.4.0.
- Ordering is preserved: the new items go through the same channel, under the same lock, as text and usage.

## Out of scope

- Streaming the tool-call argument JSON or progress while the model writes it, unless SDK 1.0.34 exposes a dedicated event (see further considerations).
- OpenAILib support for the new items.
- Changing ChatBotController to stream reasoning to HTTP clients.
- Publishing to nuget.org (a manual workflow_dispatch step).

## Further considerations

1. If SDK 1.0.34 exposes a response-progress event while the model generates tool arguments (for example a streaming delta with total response size), a later `LLMResponseProgress` item could show progress such as 'writing plan… 12 KB' during Design.
2. CodeAssistant's GitHub publish workflow restores packages from nuget.org. Run the publish-llmlib-nuget and publish-copilotlib-nuget workflows (LLMLib first) before tagging a CodeAssistant release that uses these versions.
3. Reasoning text availability depends on the model and provider. Some models return only encrypted or summarized reasoning, which leaves the Thinking block empty for them.
