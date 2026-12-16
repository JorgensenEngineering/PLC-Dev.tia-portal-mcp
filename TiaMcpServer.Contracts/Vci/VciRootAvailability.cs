namespace TiaMcpServer.Contracts.Vci;

/// <summary>
/// TIA Portal V21.1 terminates (NonRecoverableException) when it counts or enumerates the mappings of a
/// workspace whose root lies on a drive that is not available, for example an unmapped network drive. A
/// missing folder on an available drive is read normally, and V21 reads both. The worker therefore checks the
/// root's drive before it touches MappedObjects. Only drive-letter roots are classified: a UNC root on an
/// unreachable share is untested and passes unchecked.
/// </summary>
public static class VciRootAvailability
{
    /// <summary>The drive (for example <c>Z:</c>) when <paramref name="rootPath"/> is a drive-letter path whose
    /// drive root does not exist according to <paramref name="directoryExists"/>; otherwise null.</summary>
    public static string? UnavailableDrive(string? rootPath, Func<string, bool> directoryExists)
    {
        if (
            rootPath is null
            || rootPath.Length < 3
            || !char.IsLetter(rootPath[0])
            || rootPath[1] != ':'
            || (rootPath[2] != '\\' && rootPath[2] != '/')
        )
            return null;
        var drive = char.ToUpperInvariant(rootPath[0]) + ":";
        return directoryExists(drive + "\\") ? null : drive;
    }

    /// <summary>The refusal for an operation that would read the workspace's mappings.</summary>
    public static string Refusal(string rootPath, string drive) =>
        $"The workspace root '{rootPath}' is on drive {drive}, which is not available on this computer. "
        + "TIA Portal V21.1 terminates when it reads the mappings of such a workspace, so the server does not read them. "
        + $"Connect {drive} and retry.";

    /// <summary>The list_workspaces diagnostic when the mapping count is not read.</summary>
    public static string CountNotRead(string drive) =>
        $"Mapping count not read: drive {drive} of the workspace root is not available on this computer, and "
        + $"TIA Portal V21.1 terminates when it counts this workspace's mappings. Connect {drive} and retry.";
}
