namespace TiaMcpServer.Diagnostics;

public sealed record ProcessInfo(string Name, int Id);

public interface IProcessEnumerationService
{
    IReadOnlyList<ProcessInfo> ListProcesses();

    /// <summary>The executable path of a process, or null when it cannot be read (for example, access denied).</summary>
    string? GetExecutablePath(int processId);
}
