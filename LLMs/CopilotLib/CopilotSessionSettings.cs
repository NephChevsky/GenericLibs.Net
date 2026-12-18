using GitHub.Copilot;
using GitHub.Copilot.Rpc;
using LLMLib;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;

namespace CopilotLib
{
	/// <summary>Tool, MCP server and permission settings applied to a Copilot session on create and resume.</summary>
	internal sealed record CopilotSessionToolSettings(
		List<AIFunctionDeclaration> CustomTools,
		List<string> AvailableTools,
		List<string> ExcludedTools,
		Dictionary<string, McpServerConfig>? McpServers,
		Func<PermissionRequest, PermissionInvocation, Task<PermissionDecision>> OnPermissionRequest);

	internal static class CopilotSessionSettings
	{
		internal const string RejectionMessage = "Tool use is not allowed";

		public static CopilotSessionToolSettings Build(IReadOnlyList<AIFunction>? tools, IReadOnlyList<LLMMcpServer>? mcpServers, ILogger logger, string sessionId)
		{
			Dictionary<string, McpServerConfig>? servers = BuildMcpServers(mcpServers);

			// Built-in tools are never provided: the session can only use the caller's tools and its MCP servers.
			// Bare names match tools of any source, so a built-in sharing a custom tool's name would be enabled (and win dispatch):
			// custom tools are allowed by their source-qualified name and every built-in is excluded.
			// The runtime still handles some names itself (read_file, grep_search...) even when excluded,
			// so every custom tool is also marked as an override to make the runtime dispatch it to the caller.
			List<AIFunctionDeclaration> customTools = tools is null ? [] : [.. tools.Select(t => new OverridingTool(t, logger, sessionId))];
			HashSet<string> customToolNames = [.. customTools.Select(t => t.Name)];
			List<string> availableTools = [.. customToolNames.Select(name => "custom:" + name)];
			if (servers is not null)
			{
				availableTools.Add("mcp:*");
			}

			List<string> excludedTools = ["builtin:*"];

			HashSet<string> serverNames = servers is null ? [] : new(servers.Keys, StringComparer.Ordinal);
			Func<PermissionRequest, PermissionInvocation, Task<PermissionDecision>> onPermissionRequest = (request, invocation) => request switch
			{
				PermissionRequestCustomTool custom when customToolNames.Contains(custom.ToolName) => PermissionHandler.ApproveAll(request, invocation),
				PermissionRequestMcp mcp when serverNames.Contains(mcp.ServerName) => PermissionHandler.ApproveAll(request, invocation),
				_ => Task.FromResult(PermissionDecision.Reject(RejectionMessage)),
			};

			return new CopilotSessionToolSettings(customTools, availableTools, excludedTools, servers, onPermissionRequest);
		}

		private static Dictionary<string, McpServerConfig>? BuildMcpServers(IReadOnlyList<LLMMcpServer>? mcpServers)
		{
			if (mcpServers is null || mcpServers.Count == 0)
			{
				return null;
			}

			HashSet<string> seen = new(StringComparer.OrdinalIgnoreCase);
			Dictionary<string, McpServerConfig> result = new(StringComparer.Ordinal);
			foreach (LLMMcpServer? server in mcpServers)
			{
				if (server is null)
				{
					throw new ArgumentException("MCP server entries cannot be null.", nameof(mcpServers));
				}

				if (string.IsNullOrWhiteSpace(server.Name))
				{
					throw new ArgumentException("MCP server name cannot be empty.", nameof(mcpServers));
				}

				if (!seen.Add(server.Name))
				{
					throw new ArgumentException($"Duplicate MCP server name '{server.Name}'.", nameof(mcpServers));
				}

				McpServerConfig config = server.Type switch
				{
					LLMMcpServerType.Local => ToStdioConfig(server),
					LLMMcpServerType.Http or LLMMcpServerType.Sse => ToHttpConfig(server),
					_ => throw new ArgumentException($"MCP server '{server.Name}' has an unsupported type '{server.Type}'.", nameof(mcpServers)),
				};

				config.Tools = ["*"];
				if (server.Timeout is TimeSpan timeout)
				{
					if (timeout <= TimeSpan.Zero)
					{
						throw new ArgumentException($"MCP server '{server.Name}' timeout must be positive.", nameof(mcpServers));
					}

					config.Timeout = (int)Math.Min(int.MaxValue, Math.Ceiling(timeout.TotalMilliseconds));
				}

				result[server.Name] = config;
			}

			return result;
		}

		private static McpStdioServerConfig ToStdioConfig(LLMMcpServer server)
		{
			if (string.IsNullOrWhiteSpace(server.Command))
			{
				throw new ArgumentException($"Local MCP server '{server.Name}' requires a command.", "mcpServers");
			}

			return new McpStdioServerConfig
			{
				Command = server.Command,
				Args = server.Args is null ? null : [.. server.Args],
				Env = server.Env is null ? null : new Dictionary<string, string>(server.Env),
				WorkingDirectory = server.WorkingDirectory,
			};
		}

		// The SDK has a single remote config (serialized as "http") covering both HTTP and SSE servers.
		private static McpHttpServerConfig ToHttpConfig(LLMMcpServer server)
		{
			if (!Uri.TryCreate(server.Url, UriKind.Absolute, out Uri? uri) || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
			{
				throw new ArgumentException($"Remote MCP server '{server.Name}' requires an absolute http(s) URL.", "mcpServers");
			}

			return new McpHttpServerConfig
			{
				Url = server.Url!,
				Headers = server.Headers is null ? null : new Dictionary<string, string>(server.Headers),
			};
		}
	}
}
