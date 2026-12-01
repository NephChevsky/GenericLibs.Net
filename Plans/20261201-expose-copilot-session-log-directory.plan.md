# Plan: Expose Copilot session log directory

Repository: `D:\dev\GenericLibs.Net`

## TL;DR

Add a provider-agnostic way to find where a session's logs are stored on disk. `ILLMService` gets a default-implemented `string? GetSessionLogDirectory(string sessionId)` that returns null. `CopilotService` overrides it to return `<BaseDirectory>/session-state/<sessionId>` when that folder exists. The change is additive and non-breaking: LLMLib goes 0.4.0 → 0.4.1 and CopilotLib 0.7.0 → 0.7.1, and both are packed into `local-nuget-feed`. The CodeAssistant report agent depends on this to read the Copilot session logs of a run's agents and of the planning session; that work is in the CodeAssistant plan.

## Findings

- `ILLMService` (LLMs/LLMLib/ILLMService.cs) has CreateSessionAsync, OpenSessionAsync, GetSessionsAsync and DeleteSessionAsync, but no way to locate a session's stored data.
- `CopilotService` sets `CopilotClientOptions.BaseDirectory` to `AppContext.BaseDirectory/Copilot`. The Copilot runtime stores each session under `<BaseDirectory>/session-state/<sessionId>/` (events.jsonl and other files); this was observed with the planner's own session folder `.../Copilot/session-state/<guid>/files`.
- `CopilotService` is the only `ILLMService` implementation in this repository; `OpenAIService` implements `IOpenAIService`. CodeAssistant test fakes also implement `ILLMService`, so a default interface member keeps them compiling.
- CopilotLib references LLMLib through PackageReference, with the version set centrally in Directory.Packages.props (currently LLMLib 0.4.0). LLMLib 0.4.1 must therefore be packed into `local-nuget-feed` before CopilotLib can restore it.
- CopilotLib.Tests has `InternalsVisibleTo`, so an internal static path helper can be unit-tested with temporary directories.
- Versioning rule from the user: 0.x.y, where x is for breaking changes and y for non-breaking changes.

## Acceptance criteria

### AC-01

Given an ILLMService implementation that does not override GetSessionLogDirectory, when it is called, then it returns null and existing implementers compile unchanged.

| Test | Kind | Description | How to run | Expected result |
|------|------|-------------|------------|-----------------|
| AT-01.1 | Integration | Build the whole solution. No implementation other than CopilotService overrides the member. | dotnet build GenericLibs.Net.slnx -c Release | The build succeeds with no new warnings. |

### AC-02

Given a CopilotService, when GetSessionLogDirectory is called with an existing session id, then it returns `<BaseDirectory>/session-state/<id>`. With an unknown id or one that would escape session-state, it returns null.

| Test | Kind | Description | How to run | Expected result |
|------|------|-------------|------------|-----------------|
| AT-02.1 | Unit | Run the session log directory tests. | dotnet test LLMs/CopilotLib.Tests --filter "FullyQualifiedName~CopilotSessionLogDirectoryTests" | All cases pass: an existing folder returns its full path; unknown and traversal ids return null. |

### AC-03

Given the existing consumers and tests, when the new member is added, then streaming, usage and session behaviors are unchanged.

| Test | Kind | Description | How to run | Expected result |
|------|------|-------------|------------|-----------------|
| AT-03.1 | Unit | Run the whole CopilotLib test project. | dotnet test LLMs/CopilotLib.Tests | All tests pass. Integration tests that need a token may be skipped as before. |

### AC-04

Given the local feed, when CodeAssistant restores, then Neph.GenericLibs.Net.LLMLib 0.4.1 and Neph.GenericLibs.Net.CopilotLib 0.7.1 (depending on LLMLib >= 0.4.1) are available.

| Test | Kind | Description | How to run | Expected result |
|------|------|-------------|------------|-----------------|
| AT-04.1 | Manual | List the local feed and look at the CopilotLib nuspec. | Get-ChildItem local-nuget-feed\Neph.GenericLibs.Net.LLMLib.0.4.1.nupkg, local-nuget-feed\Neph.GenericLibs.Net.CopilotLib.0.7.1.nupkg; open the CopilotLib .nupkg (zip) and read its .nuspec | Both packages exist, and the CopilotLib nuspec lists Neph.GenericLibs.Net.LLMLib 0.4.1 as a dependency. |

## Relevant files

- `LLMs/LLMLib/ILLMService.cs` (modify) — Add the default-implemented GetSessionLogDirectory.
- `LLMs/LLMLib/LLMLib.csproj` (modify) — Bump the version to 0.4.1.
- `Directory.Packages.props` (modify) — Point LLMLib to 0.4.1 for CopilotLib.
- `LLMs/CopilotLib/CopilotService.cs` (modify) — Implement the session-state folder lookup.
- `LLMs/CopilotLib/CopilotLib.csproj` (modify) — Bump the version to 0.7.1.
- `LLMs/CopilotLib.Tests/CopilotSessionLogDirectoryTests.cs` (create) — Unit tests for path resolution and traversal rejection.
- `LLMs/CopilotLib.Tests/CopilotLib.Tests.csproj` (reference) — Test project; already has InternalsVisibleTo access.
- `Plans/20261130-stream-reasoning-and-tool-activity-from-copilot.plan.md` (reference) — Precedent for the version bump and packing order.

## Decisions

- Default interface member returning null, so other providers and test fakes are unaffected: an additive, non-breaking change.
- Versions: LLMLib 0.4.0 → 0.4.1 and CopilotLib 0.7.0 → 0.7.1 (patch digit for non-breaking changes, per the user's rule).
- The path is computed from the known BaseDirectory, not queried from the runtime. Only existing folders are returned, and ids are validated against path traversal.

## Out of scope

- Parsing or summarizing the session events (CodeAssistant's report agent reads the raw files).
- OpenAILib support.
- Publishing to nuget.org (manual workflow_dispatch workflows).

## Further considerations

1. Before tagging a CodeAssistant release that uses these versions, run publish-llmlib-nuget and then publish-copilotlib-nuget. CodeAssistant's CI restores from nuget.org.
2. If a future Copilot SDK exposes the session-state path itself, use that instead of the computed path.
