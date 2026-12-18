using GitHub.Copilot;
using GitHub.Copilot.Rpc;
using LLMLib;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace CopilotLib.Tests
{
	public class CopilotSessionSettingsTests
	{
		private static readonly PermissionInvocation Invocation = new() { SessionId = "session-1" };

		private static readonly LLMMcpServer LocalServer = new()
		{
			Name = "docs",
			Type = LLMMcpServerType.Local,
			Command = "node",
			Args = ["server.js", "--stdio"],
			Env = new Dictionary<string, string> { ["TOKEN"] = "abc" },
			WorkingDirectory = "C:\\mcp",
			Timeout = TimeSpan.FromSeconds(30),
		};

		private static readonly LLMMcpServer RemoteServer = new()
		{
			Name = "remote",
			Type = LLMMcpServerType.Http,
			Url = "https://example.com/mcp",
			Headers = new Dictionary<string, string> { ["Authorization"] = "Bearer x" },
		};

		private static CopilotSessionToolSettings Build(IReadOnlyList<AIFunction>? tools, IReadOnlyList<LLMMcpServer>? servers) =>
			CopilotSessionSettings.Build(tools, servers, NullLogger.Instance, "session-1");

		private static AIFunction Tool(string name) => AIFunctionFactory.Create(() => "ok", name);

		private static async Task<bool> IsApprovedAsync(CopilotSessionToolSettings settings, PermissionRequest request)
		{
			PermissionDecision decision = await settings.OnPermissionRequest(request, Invocation);
			return decision.Kind != PermissionDecision.Reject("x").Kind;
		}

		[Fact]
		public void LocalServer_MapsToStdioConfig()
		{
			CopilotSessionToolSettings settings = Build(null, [LocalServer]);

			McpStdioServerConfig config = Assert.IsType<McpStdioServerConfig>(Assert.Single(settings.McpServers!).Value);
			Assert.Equal("docs", settings.McpServers!.Keys.Single());
			Assert.Equal("node", config.Command);
			Assert.Equal(["server.js", "--stdio"], config.Args);
			Assert.Equal("abc", config.Env!["TOKEN"]);
			Assert.Equal("C:\\mcp", config.WorkingDirectory);
			Assert.Equal(["*"], config.Tools);
			Assert.Equal(30000, config.Timeout);
			Assert.Contains("mcp:*", settings.AvailableTools);
		}

		[Theory]
		[InlineData(LLMMcpServerType.Http)]
		[InlineData(LLMMcpServerType.Sse)]
		public void RemoteServer_MapsToHttpConfig(LLMMcpServerType type)
		{
			LLMMcpServer remote = new() { Name = RemoteServer.Name, Type = type, Url = RemoteServer.Url, Headers = RemoteServer.Headers };

			CopilotSessionToolSettings settings = Build([Tool("lookup")], [LocalServer, remote]);

			Assert.Equal(2, settings.McpServers!.Count);
			McpHttpServerConfig config = Assert.IsType<McpHttpServerConfig>(settings.McpServers["remote"]);
			Assert.Equal("https://example.com/mcp", config.Url);
			Assert.Equal("Bearer x", config.Headers!["Authorization"]);
			Assert.Equal(["*"], config.Tools);
			Assert.Null(config.Timeout);
			Assert.Equal(["custom:lookup", "mcp:*"], settings.AvailableTools);
		}

		[Fact]
		public async Task NoMcpServers_KeepsPreviousSettings()
		{
			CopilotSessionToolSettings settings = Build([Tool("lookup"), Tool("search")], []);

			Assert.Null(settings.McpServers);
			Assert.Equal(["custom:lookup", "custom:search"], settings.AvailableTools);
			Assert.Equal(["builtin:*"], settings.ExcludedTools);
			Assert.Equal(["lookup", "search"], settings.CustomTools.Select(t => t.Name));
			Assert.All(settings.CustomTools, t => Assert.IsType<OverridingTool>(t));
			Assert.True(await IsApprovedAsync(settings, new PermissionRequestCustomTool { ToolName = "lookup", ToolCallId = "1", ToolDescription = "" }));
			Assert.False(await IsApprovedAsync(settings, new PermissionRequestCustomTool { ToolName = "other", ToolCallId = "1", ToolDescription = "" }));
			Assert.False(await IsApprovedAsync(settings, new PermissionRequestMcp { ServerName = "docs", ToolName = "t", ToolCallId = "1", ToolTitle = "t", ReadOnly = false }));
		}

		[Fact]
		public async Task Permissions_ApproveConfiguredServersAndCustomToolsOnly()
		{
			CopilotSessionToolSettings settings = Build([Tool("lookup")], [LocalServer]);

			Assert.True(await IsApprovedAsync(settings, new PermissionRequestMcp { ServerName = "docs", ToolName = "search", ToolCallId = "1", ToolTitle = "Search", ReadOnly = false }));
			Assert.False(await IsApprovedAsync(settings, new PermissionRequestMcp { ServerName = "other", ToolName = "search", ToolCallId = "1", ToolTitle = "Search", ReadOnly = false }));
			Assert.False(await IsApprovedAsync(settings, new PermissionRequestMcp { ServerName = "DOCS", ToolName = "search", ToolCallId = "1", ToolTitle = "Search", ReadOnly = false }));
			Assert.True(await IsApprovedAsync(settings, new PermissionRequestCustomTool { ToolName = "lookup", ToolCallId = "1", ToolDescription = "" }));
			Assert.False(await IsApprovedAsync(settings, Activator.CreateInstance<PermissionRequestShell>()));
			Assert.False(await IsApprovedAsync(settings, Activator.CreateInstance<PermissionRequestRead>()));
		}

		public static TheoryData<LLMMcpServer[]> InvalidServers => new()
		{
			new[] { new LLMMcpServer { Name = " ", Command = "node" } },
			new[] { new LLMMcpServer { Name = "docs", Command = "node" }, new LLMMcpServer { Name = "DOCS", Command = "node" } },
			new[] { new LLMMcpServer { Name = "docs", Type = LLMMcpServerType.Local } },
			new[] { new LLMMcpServer { Name = "docs", Type = LLMMcpServerType.Http } },
			new[] { new LLMMcpServer { Name = "docs", Type = LLMMcpServerType.Sse, Url = "/relative" } },
			new[] { new LLMMcpServer { Name = "docs", Type = LLMMcpServerType.Http, Url = "ftp://example.com/mcp" } },
		};

		[Fact]
		public void NonPositiveTimeout_Throws()
		{
			LLMMcpServer server = new() { Name = "docs", Command = "node", Timeout = TimeSpan.Zero };

			Assert.ThrowsAny<ArgumentException>(() => Build(null, [server]));
		}

		[Fact]
		public void NullServers_BehaveLikeNoServers()
		{
			CopilotSessionToolSettings settings = Build(null, null);

			Assert.Null(settings.McpServers);
			Assert.Empty(settings.AvailableTools);
			Assert.Equal(["builtin:*"], settings.ExcludedTools);
		}

		[Theory]
		[MemberData(nameof(InvalidServers))]
		public void InvalidServers_Throw(LLMMcpServer[] servers)
		{
			Assert.ThrowsAny<ArgumentException>(() => Build(null, servers));
		}
	}
}
