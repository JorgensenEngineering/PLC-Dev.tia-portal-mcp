namespace TiaMcpServer.Diagnostics;

public interface IFileSystemService
{
    bool FileExists(string path);

    bool DirectoryExists(string path);

    string? GetFileVersion(string path);

    /// <summary>The assembly version from metadata, without loading; null when unreadable.</summary>
    Version? GetAssemblyVersion(string path);
}
