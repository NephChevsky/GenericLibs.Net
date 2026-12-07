# Plan: Surface Copilot tool exceptions instead of generic failure

Repository: `D:\dev\GenericLibs.Net`

## TL;DR

When a caller tool throws, the Copilot SDK replaces the error with "Tool execution failed", so neither the model nor the app log sees the real cause. CopilotService already wraps every caller tool in a private OverridingTool (a DelegatingAIFunction). This plan overrides its InvokeCoreAsync to catch exceptions. It logs each one at Error level with CopilotService's logger, including the tool name, the session id and the full exception. It then returns a short `Error: ...` text with the exception type and message (plus inner exception messages) as the tool result. Cancellation is still rethrown. CopilotLib goes 0.7.1 → 0.7.2 (a non-breaking change) and is packed into local-nuget-feed for CodeAssistant.

## Findings

- The text "Tool execution failed" is not in our code. The GitHub.Copilot.SDK (1.0.34) produces it when a tool throws. CodeAssistant's session log shows `tool.execution_complete` with `success:false`, `error.message:"Tool execution failed"` and no detail.
- CopilotService.GetSessionAsync wraps every caller AIFunction in `private sealed class OverridingTool : DelegatingAIFunction`. That class only adds the `is_override` AdditionalProperties marker, so it is the one place that sees every tool invocation, for both CreateSessionAsync and OpenSessionAsync (resume).
- CopilotService already has an `ILogger<CopilotService> _logger` (injected by DI), and the session id is a parameter of GetSessionAsync.
- CopilotLib.Tests (xunit) has InternalsVisibleTo access and builds against CopilotLib through a ProjectReference. Existing tests use tabs, block-scoped namespaces and explicit types.
- Versioning rule: 0.x.y, patch digit for non-breaking changes. CopilotLib is 0.7.1. Packages are packed into `local-nuget-feed` (nuget.config of CodeAssistant points to D:\dev\GenericLibs.Net\local-nuget-feed).

## Acceptance criteria

### AC-01

Given a Copilot session with a caller tool that throws, when the tool is invoked, then the tool result returned to the SDK is text naming the tool, the exception type and the message (and inner exception messages), not an exception that the SDK turns into "Tool execution failed".

| Test | Kind | Description | How to run | Expected result |
|------|------|-------------|------------|-----------------|
| AT-01.1 | Unit | Invoke the wrapper around a throwing tool, with and without an inner exception. | dotnet test LLMs/CopilotLib.Tests --filter "FullyQualifiedName~CopilotToolFailureTests" | The returned string contains the tool name, the exception type name and the messages of the exception and its inner exception. No exception escapes. |

### AC-02

Given a tool that throws, when it is invoked through the wrapper, then exactly one Error log entry is written with the exception (including its stack trace), the tool name and the session id. Successful tools log nothing.

| Test | Kind | Description | How to run | Expected result |
|------|------|-------------|------------|-----------------|
| AT-02.1 | Unit | Capture the logger output for failing and successful tool calls. | dotnet test LLMs/CopilotLib.Tests --filter "FullyQualifiedName~CopilotToolFailureTests" | A failing call produces one Error entry whose Exception is the thrown instance and whose message contains the tool name and 'session-1'. A successful call produces no entry and its result is unchanged. |

### AC-03

Given a run being stopped, when a tool is cancelled through its cancellation token, then the OperationCanceledException still propagates (it is not converted to text or logged as an error), and the wrapper keeps the is_override marker.

| Test | Kind | Description | How to run | Expected result |
|------|------|-------------|------------|-----------------|
| AT-03.1 | Unit | Invoke a token-observing tool with a cancelled token, and read the wrapper's AdditionalProperties. | dotnet test LLMs/CopilotLib.Tests --filter "FullyQualifiedName~CopilotToolFailureTests" | OperationCanceledException is thrown and no Error entry is logged. AdditionalProperties["is_override"] is true. |

### AC-04

Given the change, when the solution is tested and packed, then every existing test passes and Neph.GenericLibs.Net.CopilotLib 0.7.2 is available in local-nuget-feed.

| Test | Kind | Description | How to run | Expected result |
|------|------|-------------|------------|-----------------|
| AT-04.1 | Integration | Run the full GenericLibs.Net test suite. | dotnet test GenericLibs.Net.slnx | All tests pass; token-dependent integration tests may be skipped as before. |
| AT-04.2 | Manual | Check the packed package in the local feed. | Get-ChildItem local-nuget-feed\Neph.GenericLibs.Net.CopilotLib.0.7.2.nupkg | The file exists. |

## Relevant files

- `LLMs/CopilotLib/CopilotService.cs` (modify) — The OverridingTool wrapper catches, logs and formats tool exceptions; GetSessionAsync passes the logger and session id.
- `LLMs/CopilotLib/CopilotLib.csproj` (modify) — Version bump 0.7.1 → 0.7.2.
- `LLMs/CopilotLib.Tests/CopilotToolFailureTests.cs` (create) — Unit tests for the exception handling of the tool wrapper.
- `LLMs/CopilotLib.Tests/CopilotLib.Tests.csproj` (reference) — Test project with InternalsVisibleTo access.
- `LLMs/CopilotLib.Tests/CopilotSessionLogDirectoryTests.cs` (reference) — Test style conventions.
- `Plans/20261201-expose-copilot-session-log-directory.plan.md` (reference) — Precedent for patch bump and packing into local-nuget-feed.

## Decisions

- Both outputs on a tool exception: log the full exception (stack trace, tool name, session id) at Error level, and return `Error: tool '<name>' failed: <ExceptionType>: <message>` to the model, followed by inner exception type and message pairs. No stack trace is sent to the model.
- An OperationCanceledException is rethrown when the invocation's cancellation token is cancelled, so stopping a run still works. Any other exception, including an OperationCanceledException from an unrelated token (for example a timeout), is logged and returned as text.
- The wrapper becomes internal (no longer private) so CopilotLib.Tests can call it directly. Its existing is_override behaviour is unchanged, and the public API does not change.
- CopilotLib 0.7.1 → 0.7.2. LLMLib is unchanged (0.4.1).
- No change to the streamed items or the UI: tool failures are not added as a new LLMStreamItem.

## Out of scope

- Showing tool failures in the web app UI or adding a new stream item for tool completion/failure.
- Changing how CodeAssistant tools handle their expected errors.
- OpenAILib.
- Publishing to nuget.org (manual workflow_dispatch).

## Further considerations

1. Before tagging a CodeAssistant release that uses CopilotLib 0.7.2, run the publish-copilotlib-nuget workflow, because CodeAssistant's CI restores from nuget.org.
2. Exception messages are sent to the model. That is fine for this local tool, but other consumers of CopilotLib could later want an option to hide them.
3. A later improvement could stream ToolExecutionCompleteEvent failures as a stream item so UIs can show them live.
