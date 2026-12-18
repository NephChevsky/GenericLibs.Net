namespace LLMLib
{
	/// <summary>Transport used to reach an MCP server.</summary>
	public enum LLMMcpServerType
	{
		/// <summary>A local process communicating over stdio.</summary>
		Local,
		/// <summary>A remote server using streamable HTTP.</summary>
		Http,
		/// <summary>A remote server using Server-Sent Events.</summary>
		Sse
	}

	/// <summary>Describes an MCP (Model Context Protocol) server to attach to a session.</summary>
	public sealed class LLMMcpServer
	{
		/// <summary>Unique name of the server within the session.</summary>
		public required string Name { get; init; }

		/// <summary>Transport type of the server.</summary>
		public LLMMcpServerType Type { get; init; } = LLMMcpServerType.Local;

		/// <summary>Executable to launch (Local).</summary>
		public string? Command { get; init; }

		/// <summary>Arguments passed to <see cref="Command"/> (Local).</summary>
		public IReadOnlyList<string>? Args { get; init; }

		/// <summary>Environment variables for the process (Local).</summary>
		public IReadOnlyDictionary<string, string>? Env { get; init; }

		/// <summary>Working directory of the process (Local).</summary>
		public string? WorkingDirectory { get; init; }

		/// <summary>Server URL (Http, Sse).</summary>
		public string? Url { get; init; }

		/// <summary>HTTP headers sent with requests (Http, Sse).</summary>
		public IReadOnlyDictionary<string, string>? Headers { get; init; }

		/// <summary>Timeout for a tool call; provider default when null.</summary>
		public TimeSpan? Timeout { get; init; }
	}
}
