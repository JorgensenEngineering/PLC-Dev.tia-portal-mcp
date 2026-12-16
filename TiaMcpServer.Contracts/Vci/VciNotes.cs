namespace TiaMcpServer.Contracts.Vci;

public static class VciNotes
{
    public const string FilesRemain = "files remain on disk";
    public const string ImportedNotValidated = "imported, not validated; run `compile_check`";
    public const string SaveProject =
        "call `save_project`; unsaved workspaces and mappings are lost on close";
    public const string SimaticSdSafetyFobExportRefusal =
        "SimaticSD export is refused for this SCL Safety runtime-group OB: native export terminated TIA Portal V21, and TIA Portal V21.1 refuses it as not exportable.";
}
