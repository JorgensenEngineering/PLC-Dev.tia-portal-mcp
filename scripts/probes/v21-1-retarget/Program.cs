using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using System.Web.Script.Serialization;
using System.Xml.Linq;
using Siemens.Engineering;
using Siemens.Engineering.Compiler;
using Siemens.Engineering.HW;
using Siemens.Engineering.HW.Features;
using Siemens.Engineering.HW.HardwareCatalog;
using Siemens.Engineering.Library;
using Siemens.Engineering.SW;
using Siemens.Engineering.SW.Blocks;

// M1.0 probes for the V21.1 retarget plan (docs/superpowers/plans). Standalone: references
// neither the MCP host nor the worker. It starts its own Portal instance without a user
// interface, works only inside an empty --scratch directory, and only lists (never attaches
// to) other running Portal processes. Native returns/exceptions are journaled separately
// from postconditions.
internal static class Program
{
#if TIA_V21_CONTROL
    private const string ApiPath = @"C:\Program Files\Siemens\Automation\Portal V21\PublicAPI\V21\net48";
#else
    private const string ApiPath = @"C:\Program Files\Siemens\Automation\Portal V21.1\PublicAPI\V21.1\net48";
#endif
    private static readonly JavaScriptSerializer Json = new JavaScriptSerializer { MaxJsonLength = int.MaxValue, RecursionLimit = 256 };
    private static StreamWriter journal;
    private static bool noAttach;
    private static readonly Dictionary<string, object> Summary = new Dictionary<string, object>(StringComparer.Ordinal);

    static Program()
    {
        AppDomain.CurrentDomain.AssemblyResolve += (sender, args) =>
        {
            var name = new AssemblyName(args.Name);
            if (!name.Name.StartsWith("Siemens.Engineering.", StringComparison.Ordinal)) return null;
            var path = Path.Combine(ApiPath, name.Name + ".dll");
            if (!File.Exists(path)) return null;
            var loaded = Assembly.LoadFrom(path);
            if (name.FullName != loaded.GetName().FullName) throw new FileLoadException("Installed Openness identity mismatch.", path);
            return loaded;
        };
    }

    [STAThread]
    public static int Main(string[] args)
    {
        Console.OutputEncoding = new UTF8Encoding(false);
        string scratch = null, output = null;
        var foreignOnly = args.Contains("--foreign-processes");
        noAttach = args.Contains("--no-attach");
        for (var i = 0; i + 1 < args.Length; i++)
        {
            if (args[i] == "--scratch") scratch = Path.GetFullPath(args[++i]);
            else if (args[i] == "--output") output = Path.GetFullPath(args[++i]);
        }
        if (output == null || (scratch == null && !foreignOnly))
        {
            Console.Error.WriteLine("Usage: V211RetargetProbe --scratch <empty dir> --output <empty dir>");
            Console.Error.WriteLine("       V211RetargetProbe --foreign-processes --output <empty dir>");
            return 2;
        }
        foreach (var dir in new[] { scratch, output }.Where(d => d != null))
        {
            if (Directory.Exists(dir) && Directory.EnumerateFileSystemEntries(dir).Any())
            {
                Console.Error.WriteLine($"Directory must be fresh or empty: {dir}");
                return 2;
            }
            Directory.CreateDirectory(dir);
        }

        using (journal = new StreamWriter(new FileStream(Path.Combine(output, "journal.jsonl"), FileMode.CreateNew), new UTF8Encoding(false)) { AutoFlush = true })
        {
            try { return foreignOnly ? RunForeignProcesses() : Run(scratch, output); }
            catch (Exception error) { Emit("fatal", "fatal", false, null, error); return 1; }
            finally
            {
                File.WriteAllText(Path.Combine(output, "summary.json"), Json.Serialize(Summary), new UTF8Encoding(false));
            }
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int Run(string scratch, string output)
    {
        Step("C0-environment", "loaded Openness identity", () =>
        {
            var baseAssembly = typeof(TiaPortal).Assembly;
            var step7Assembly = typeof(PlcSoftware).Assembly;
            return D("base", baseAssembly.FullName, "baseLocation", baseAssembly.Location,
                "step7", step7Assembly.FullName, "step7Location", step7Assembly.Location,
                "os", Environment.OSVersion.VersionString, "uiCulture", CultureInfo.CurrentUICulture.Name);
        });

        // Probe 1: process listing only. Never attach to a Portal this probe did not start.
        Summary["processesBeforeStart"] = Step("C1-processes", "GetProcesses before own Portal", () => ListProcesses(null));

        var portal = Step("C2-create", "start own Portal WithoutUserInterface",
            () => new TiaPortal(TiaPortalMode.WithoutUserInterface), critical: true);
        try
        {
            var ownPid = Step("C1-processes", "GetCurrentProcess", () => (object)portal.GetCurrentProcess().Id);
            Summary["processesAfterStart"] = Step("C1-processes", "GetProcesses after own Portal", () => ListProcesses(ownPid as int?));
            Summary["v21ProcessVisibility"] = "unqualified unless a V21 Portal was running; see processesBeforeStart paths";

            // Probe 2a: Create.
            var projectsDir = Directory.CreateDirectory(Path.Combine(scratch, "projects")).FullName;
            var project = Step("C2-create", "Projects.Create",
                () => portal.Projects.Create(new DirectoryInfo(projectsDir), "ProbeV211"), critical: true);
            var projectPath = project.Path.FullName;
            Summary["createdProject"] = Step("C2-create", "created project postconditions", () => D(
                "path", projectPath,
                "extension", Path.GetExtension(projectPath),
                "version", Safe(() => project.Version),
                "isModified", Safe(() => (object)project.IsModified),
                "shortPath", ShortPath(projectPath),
                "projectFolderFiles", ListFiles(Path.GetDirectoryName(projectPath), SearchOption.TopDirectoryOnly)));

            // Fixture: one PLC for SimaticML probes.
            var plc = CreatePlc(portal, project);

            // Probe 3: SimaticML header and import acceptance.
            string exportedHeader = null;
            if (plc != null)
            {
                exportedHeader = ProbeExportHeader(plc, Directory.CreateDirectory(Path.Combine(scratch, "export")).FullName);
                var importDir = Directory.CreateDirectory(Path.Combine(scratch, "import")).FullName;
                var variants = new List<string> { "V21", "V21.1" };
                if (exportedHeader != null && !variants.Contains(exportedHeader)) variants.Add(exportedHeader);
                var imports = new List<object>();
                foreach (var version in variants) imports.Add(ProbeImport(plc, importDir, version));
                Summary["simaticMlImports"] = imports;
            }
            Summary["simaticMlExportHeader"] = exportedHeader;

            // Probe 4: Save(ProjectSaveMode.None) versus parameterless Save() on an .ap21_1 project.
#if !TIA_V21_CONTROL
            Summary["saveNone"] = ProbeSave(project, plc, "ProbeTableSaveNone", p => p.Save(ProjectSaveMode.None), "Project.Save(ProjectSaveMode.None)");
#endif
            Summary["saveParameterless"] = ProbeSave(project, plc, "ProbeTableSavePlain", p => p.Save(), "Project.Save()");

            // Probe 2b: compressed archive naming (before SaveAs switches the project).
            var archiveDir = Directory.CreateDirectory(Path.Combine(scratch, "archive")).FullName;
            Summary["archiveWithoutExtension"] = ProbeArchive(project, archiveDir, "ProbeArchiveNoExt");
            Summary["archiveWithZap211"] = ProbeArchive(project, archiveDir, "ProbeArchiveExt.zap21_1");

            // Probe 2c: SaveAs copy naming plus the worker's discovery pattern.
            var saveAsParent = Directory.CreateDirectory(Path.Combine(scratch, "saveas")).FullName;
            Summary["saveAs"] = ProbeSaveAs(portal, project, Path.Combine(saveAsParent, "ProbeV211Copy"));

            // Probe 2d: global library naming and library save modes.
            Summary["library"] = ProbeLibrary(portal, Directory.CreateDirectory(Path.Combine(scratch, "library")).FullName,
                Directory.CreateDirectory(Path.Combine(scratch, "libarchive")).FullName);

            Summary["localSession"] = "not probed: requires a V21.1-compatible Project Server and server project";

            Step("C9-cleanup", "close project without saving", () => { foreach (Project open in portal.Projects.ToList()) open.Close(); return (object)null; });
        }
        finally
        {
            Step("C9-cleanup", "dispose own Portal", () => { portal.Dispose(); return (object)null; });
        }
        return 0;
    }

    // Probe 1 supplement: run while a probe-owned, empty non-V21.1 Portal is open. Lists every
    // process and tries to attach only to processes whose executable is outside Portal V21.1.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int RunForeignProcesses()
    {
        Step("C0-environment", "loaded Openness identity", () => (object)typeof(TiaPortal).Assembly.FullName);
        Summary["processes"] = Step("C1-processes", "GetProcesses", () => ListProcesses(null));
        var attempts = new List<object>();
        foreach (var process in TiaPortal.GetProcesses())
        {
            var path = Safe(() => process.Path?.FullName) as string;
            if (noAttach || (path != null && path.IndexOf(@"\Portal V21.1\", StringComparison.OrdinalIgnoreCase) >= 0)) continue;
            TiaPortal attached = null;
            var outcome = Step("C1-processes", $"Attach pid={process.Id} path={path}", () =>
            {
                attached = process.Attach();
                return (object)D("attached", true, "openProjects", attached.Projects.Count);
            });
            if (attached != null) Step("C1-processes", $"Dispose attached pid={process.Id}", () => { attached.Dispose(); return (object)null; });
            attempts.Add(D("id", process.Id, "path", path, "outcome", outcome));
        }
        Summary["foreignAttachAttempts"] = attempts;
        return 0;
    }

    private static object ListProcesses(int? ownPid)
    {
        return TiaPortal.GetProcesses().Select(process => (object)D(
            "id", process.Id,
            "own", ownPid.HasValue && process.Id == ownPid.Value,
            "path", Safe(() => process.Path?.FullName),
            "projectPath", Safe(() => process.ProjectPath?.FullName),
            "mode", Safe(() => process.Mode.ToString()))).ToList();
    }

    private static PlcSoftware CreatePlc(TiaPortal portal, Project project)
    {
        var candidates = new[] { "6ES7 513-1AL03-0AB0", "6ES7 513-1AL02-0AB0", "6ES7 511-1AK02-0AB0" };
        foreach (var article in candidates)
        {
            var entries = Step("C3-fixture", $"HardwareCatalog.Find {article}", () =>
                portal.HardwareCatalog.Find(article).Cast<CatalogEntry>()
                    .Where(e => (e.TypeIdentifier ?? string.Empty).StartsWith("OrderNumber:", StringComparison.Ordinal))
                    .Select(e => D("typeIdentifier", e.TypeIdentifier, "version", e.Version))
                    .ToList());
            var list = entries as List<Dictionary<string, object>>;
            if (list == null || list.Count == 0) continue;
            var chosen = list.OrderByDescending(e => VersionKey(e["version"] as string)).First();
            var typeIdentifier = (string)chosen["typeIdentifier"];
            var device = Step("C3-fixture", $"Devices.CreateWithItem {typeIdentifier}",
                () => project.Devices.CreateWithItem(typeIdentifier, "PLC_Probe", "PLC_Probe"));
            if (device == null) continue;
            var software = Step("C3-fixture", "find PlcSoftware", () => FindPlcSoftware(device.DeviceItems));
            Summary["plcFixture"] = D("typeIdentifier", typeIdentifier, "found", software != null);
            if (software != null) return software;
        }
        Summary["plcFixture"] = D("found", false);
        return null;
    }

    private static PlcSoftware FindPlcSoftware(DeviceItemComposition items)
    {
        foreach (DeviceItem item in items)
        {
            if (item.GetService<SoftwareContainer>()?.Software is PlcSoftware software) return software;
            var nested = FindPlcSoftware(item.DeviceItems);
            if (nested != null) return nested;
        }
        return null;
    }

    private static string ProbeExportHeader(PlcSoftware plc, string exportDir)
    {
        var main = Step("C4-export", "find Main OB", () => plc.BlockGroup.Blocks.Find("Main"));
        if (main == null) return null;
        var file = new FileInfo(Path.Combine(exportDir, "Main.xml"));
        var exported = Step("C4-export", "PlcBlock.Export WithDefaults", () => { main.Export(file, ExportOptions.WithDefaults); return "returned"; });
        if (exported == null)
        {
            Step("C4-export", "compile PLC software (diagnostic, enables export)", () =>
            {
                var result = plc.GetService<ICompilable>().Compile();
                return D("state", result.State.ToString(), "errors", result.ErrorCount, "warnings", result.WarningCount);
            });
            file = new FileInfo(Path.Combine(exportDir, "Main-after-compile.xml"));
            exported = Step("C4-export", "PlcBlock.Export WithDefaults after compile", () => { main.Export(file, ExportOptions.WithDefaults); return "returned"; });
        }
        if (exported == null) return null;
        return Step("C4-export", "read Engineering version", () =>
            XDocument.Load(file.FullName).Root?.Element("Engineering")?.Attribute("version")?.Value) as string;
    }

    private static object ProbeImport(PlcSoftware plc, string importDir, string engineeringVersion)
    {
        var blockName = "ProbeFc_" + engineeringVersion.Replace(".", "_");
        var file = Path.Combine(importDir, blockName + ".xml");
        File.WriteAllText(file, FcXml(blockName, engineeringVersion), new UTF8Encoding(false));
        var native = Step("C5-import", $"PlcBlockComposition.Import version={engineeringVersion}", () =>
            plc.BlockGroup.Blocks.Import(new FileInfo(file), ImportOptions.None).Select(b => b.Name).ToList());
        var exists = Step("C5-import", $"postcondition Find {blockName}", () => (object)(plc.BlockGroup.Blocks.Find(blockName) != null));
        return D("engineeringVersion", engineeringVersion, "blockName", blockName, "nativeReturned", native, "existsAfter", exists);
    }

    private static object ProbeSave(Project project, PlcSoftware plc, string tableName, Action<Project> save, string call)
    {
        if (plc != null) Step("C6-save", $"fixture: create tag table {tableName}", () => { plc.TagTableGroup.TagTables.Create(tableName); return "returned"; });
        var before = Safe(() => (object)project.IsModified);
        var native = Step("C6-save", call, () => { save(project); return "returned"; });
        return D("call", call, "isModifiedBefore", before, "nativeOutcome", native, "isModifiedAfter", Safe(() => (object)project.IsModified),
            "pathAfter", Safe(() => project.Path.FullName), "versionAfter", Safe(() => project.Version));
    }

    private static object ProbeArchive(Project project, string archiveDir, string name)
    {
        var before = new HashSet<string>(Directory.GetFiles(archiveDir), StringComparer.OrdinalIgnoreCase);
        var native = Step("C7-archive", $"Project.Archive Compressed name={name}", () =>
        { project.Archive(new DirectoryInfo(archiveDir), name, ProjectArchivationMode.Compressed); return "returned"; });
        var created = Directory.GetFiles(archiveDir).Where(f => !before.Contains(f)).Select(Path.GetFileName).ToList();
        return D("requestedName", name, "nativeOutcome", native, "createdFiles", created);
    }

    private static object ProbeSaveAs(TiaPortal portal, Project project, string copyDirectory)
    {
        var native = Step("C8-saveas", "Project.SaveAs", () => { project.SaveAs(new DirectoryInfo(copyDirectory)); return "returned"; });
        var openPaths = Safe(() => portal.Projects.Select(p => p.Path.FullName).ToList());
        var projectFiles = Directory.Exists(copyDirectory)
            ? Directory.GetFiles(copyDirectory, "*", SearchOption.AllDirectories)
                .Where(f => Path.GetFileName(f).IndexOf(".ap", StringComparison.OrdinalIgnoreCase) >= 0
                    && !f.Substring(copyDirectory.Length).Contains("\\System\\"))
                .Select(f => (object)D("path", f, "shortPath", ShortPath(f))).ToList()
            : new List<object>();
        return D("nativeOutcome", native,
            "openProjectPathsAfter", openPaths,
            "copyFilesNamedAp", projectFiles,
            "workerPatternApQuestion", Safe(() => Directory.Exists(copyDirectory) ? Directory.GetFiles(copyDirectory, "*.ap??", SearchOption.AllDirectories).ToList() : null),
            "fixedPatternAp21Star", Safe(() => Directory.Exists(copyDirectory) ? Directory.GetFiles(copyDirectory, "*.ap21*", SearchOption.AllDirectories).ToList() : null));
    }

    private static object ProbeLibrary(TiaPortal portal, string libraryDir, string archiveDir)
    {
        var library = Step("C9-library", "GlobalLibraries.Create<UserGlobalLibrary>",
            () => portal.GlobalLibraries.Create<UserGlobalLibrary>(new DirectoryInfo(libraryDir), "ProbeLibV211"));
        if (library == null) return D("created", false);
        var path = Safe(() => library.Path.FullName) as string;
#if TIA_V21_CONTROL
        object saveNone = "not available in the V21 API";
#else
        var saveNone = Step("C9-library", "UserGlobalLibrary.Save(ProjectSaveMode.None)", () => { library.Save(ProjectSaveMode.None); return "returned"; });
#endif
        var savePlain = Step("C9-library", "UserGlobalLibrary.Save()", () => { library.Save(); return "returned"; });
        var before = new HashSet<string>(Directory.GetFiles(archiveDir), StringComparer.OrdinalIgnoreCase);
        var archive = Step("C9-library", "UserGlobalLibrary.Archive Compressed name=ProbeLibArchive", () =>
        { library.Archive(new DirectoryInfo(archiveDir), "ProbeLibArchive", LibraryArchivationMode.Compressed); return "returned"; });
        var archived = Directory.GetFiles(archiveDir).Where(f => !before.Contains(f)).Select(Path.GetFileName).ToList();
        Step("C9-library", "UserGlobalLibrary.Close", () => { library.Close(); return (object)null; });
        return D("path", path, "extension", path == null ? null : Path.GetExtension(path),
            "saveNoneOutcome", saveNone, "saveParameterlessOutcome", savePlain,
            "archiveOutcome", archive, "archiveCreatedFiles", archived);
    }

    private static string FcXml(string blockName, string engineeringVersion) => $@"<?xml version=""1.0"" encoding=""utf-8""?>
<Document>
  <Engineering version=""{engineeringVersion}"" />
  <SW.Blocks.FC ID=""0"">
    <AttributeList>
      <AutoNumber>true</AutoNumber>
      <HeaderAuthor></HeaderAuthor>
      <HeaderFamily></HeaderFamily>
      <HeaderName></HeaderName>
      <HeaderVersion>0.1</HeaderVersion>
      <Interface><Sections xmlns=""http://www.siemens.com/automation/Openness/SW/Interface/v5""><Section Name=""Input"" /><Section Name=""Output"" /><Section Name=""InOut"" /><Section Name=""Temp"" /><Section Name=""Return""><Member Name=""Ret_Val"" Datatype=""Void"" /></Section></Sections></Interface>
      <Name>{blockName}</Name>
      <Namespace></Namespace>
      <ProgrammingLanguage>SCL</ProgrammingLanguage>
      <SetENOAutomatically>false</SetENOAutomatically>
    </AttributeList>
    <ObjectList>
      <MultilingualText ID=""1"" CompositionName=""Comment"" />
      <SW.Blocks.CompileUnit ID=""2"" CompositionName=""CompileUnits"">
        <AttributeList>
          <NetworkSource />
          <ProgrammingLanguage>SCL</ProgrammingLanguage>
        </AttributeList>
      </SW.Blocks.CompileUnit>
      <MultilingualText ID=""3"" CompositionName=""Title"" />
    </ObjectList>
  </SW.Blocks.FC>
</Document>";

    // ---- journal helpers ----

    private static T Step<T>(string caseId, string step, Func<T> action, bool critical = false) where T : class
    {
        var watch = Stopwatch.StartNew();
        try
        {
            var value = action();
            Emit(caseId, step, true, value, null, watch.ElapsedMilliseconds);
            return value;
        }
        catch (Exception error)
        {
            Emit(caseId, step, false, null, error, watch.ElapsedMilliseconds);
            if (critical) throw;
            return null;
        }
    }

    private static object Safe(Func<object> read)
    {
        try { return read(); }
        catch (Exception error) { return D("unreadable", Error(error)); }
    }

    private static void Emit(string caseId, string step, bool ok, object value, Exception error, long elapsedMs = 0)
    {
        var entry = D("utc", DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture), "case", caseId, "step", step,
            "nativeOk", ok, "elapsedMs", elapsedMs);
        if (value != null) entry["result"] = Describe(value);
        if (error != null) entry["error"] = Error(error);
        var line = Json.Serialize(entry);
        journal?.WriteLine(line);
        Console.WriteLine(line);
    }

    private static object Describe(object value)
    {
        switch (value)
        {
            case string _: case bool _: case int _: case long _: return value;
            case Dictionary<string, object> _: return value;
            case System.Collections.IEnumerable sequence: return sequence.Cast<object>().Select(Describe).ToList();
            case IEngineeringObject engineering: return D("type", engineering.GetType().FullName, "name", Safe(() => engineering.GetAttribute("Name")));
            default: return value.ToString();
        }
    }

    private static Dictionary<string, object> Error(Exception error)
    {
        var chain = new List<object>();
        for (var inner = error.InnerException; inner != null && chain.Count < 8; inner = inner.InnerException)
            chain.Add(D("type", inner.GetType().FullName, "message", inner.Message));
        return D("type", error.GetType().FullName, "message", error.Message, "inner", chain);
    }

    private static Dictionary<string, object> D(params object[] values)
    {
        var result = new Dictionary<string, object>(StringComparer.Ordinal);
        for (var i = 0; i < values.Length; i += 2) result[(string)values[i]] = values[i + 1];
        return result;
    }

    private static List<string> ListFiles(string directory, SearchOption option)
        => Directory.Exists(directory) ? Directory.GetFiles(directory, "*", option).Select(Path.GetFileName).ToList() : new List<string>();

    private static string VersionKey(string version)
    {
        var digits = (version ?? string.Empty).TrimStart('V', 'v').Split('.');
        return string.Join(".", digits.Select(d => d.PadLeft(4, '0')));
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern uint GetShortPathName(string longPath, StringBuilder shortPath, uint bufferLength);

    private static string ShortPath(string path)
    {
        var buffer = new StringBuilder(1024);
        return GetShortPathName(path, buffer, (uint)buffer.Capacity) == 0 ? null : buffer.ToString();
    }
}
