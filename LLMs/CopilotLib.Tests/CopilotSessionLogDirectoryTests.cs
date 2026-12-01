using Xunit;

namespace CopilotLib.Tests
{
	/// <summary>Verifies resolution of session log directories under session-state.</summary>
	public class CopilotSessionLogDirectoryTests : IDisposable
	{
		private readonly string _baseDirectory = Path.Combine(Path.GetTempPath(), "copilot-logdir-" + Guid.NewGuid().ToString("N"));

		public CopilotSessionLogDirectoryTests()
		{
			Directory.CreateDirectory(Path.Combine(_baseDirectory, "session-state", "abc"));
			Directory.CreateDirectory(Path.Combine(_baseDirectory, "other"));
			Directory.CreateDirectory(Path.Combine(_baseDirectory, "session-state", "a", "b"));
		}

		public void Dispose() => Directory.Delete(_baseDirectory, true);

		[Fact]
		public void ExistingSessionReturnsFullPath()
		{
			string? result = CopilotService.ResolveSessionLogDirectory(_baseDirectory, "abc");
			Assert.Equal(Path.GetFullPath(Path.Combine(_baseDirectory, "session-state", "abc")), result);
		}

		[Theory]
		[InlineData("missing")]
		[InlineData("")]
		[InlineData("  ")]
		[InlineData(".")]
		[InlineData("..")]
		[InlineData("../other")]
		[InlineData("..\\other")]
		[InlineData("abc/..")]
		[InlineData("a/b")]
		[InlineData("a\\b")]
		public void UnknownOrEscapingIdReturnsNull(string id)
		{
			Assert.Null(CopilotService.ResolveSessionLogDirectory(_baseDirectory, id));
		}
	}
}
