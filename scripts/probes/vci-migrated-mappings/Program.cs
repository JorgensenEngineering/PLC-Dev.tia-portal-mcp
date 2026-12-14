using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using System.Web.Script.Serialization;
using Siemens.Engineering;
using Siemens.Engineering.Compiler;
using Siemens.Engineering.HW;
using Siemens.Engineering.HW.Features;
using Siemens.Engineering.HW.HardwareCatalog;
using Siemens.Engineering.SW;
using Siemens.Engineering.SW.Blocks;
using Siemens.Engineering.VersionControl;

// Finds which VCI mapping of a migrated project fails vci_read list_mappings (IMPROVEMENT_LOG, "VCI
// list_mappings on a migrated project"). Standalone: references neither the MCP host nor the worker. It
// copies the --fixture project folder into an empty --scratch directory, opens the copy in its own Portal
// without a user interface and reads every mapping in the worker's order (VciReader.ListMappings):
// EngineeringObject, its parent chain (VciScopeResolver.PathOf), DirectoryPath, FileNameWithoutExtension,
// FileFormat and, with --with-status, GetStatus(). Each step is caught separately. The project is closed
// without saving; nothing is exported, synchronized or imported. The same source builds against the V21
// API (TiaV21Control=true) as a control for V21-format projects. Journal entries carry types, formats and
// exception text only, never project, object or file names.
internal static class Program
{
#if TIA_V21
    private const string ApiPath = @"C:\Program Files\Siemens\Automation\Portal V21\PublicAPI\V21\net48";
    private const string Version = "V21";
#else
    private const string ApiPath = @"C:\Program Files\Siemens\Automation\Portal V21.1\PublicAPI\V21.1\net48";
    private const string Version = "V21.1";
#endif
    private static readonly JavaScriptSerializer Json = new JavaScriptSerializer { MaxJsonLength = int.MaxValue, RecursionLimit = 256 };
    private static StreamWriter journal;
    private static readonly Dictionary<string, object> Summary = new Dictionary<string, object>(StringComparer.Ordinal);

    // Generic TIA Portal export folder names; any other directory segment is reported as <name>.
    private static readonly HashSet<string> GenericFolders = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "Program blocks", "PLC tags", "PLC data types", "Technology objects", "Scripts", "Text lists",
        "Watch and force tables", "PLC alarm text lists", "Software units", "External source files",
    };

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
        string fixture = null, scratch = null, output = null;
        for (var i = 0; i + 1 < args.Length; i++)
        {
            if (args[i] == "--fixture") fixture = Path.GetFullPath(args[++i]);
            else if (args[i] == "--scratch") scratch = Path.GetFullPath(args[++i]);
            else if (args[i] == "--output") output = Path.GetFullPath(args[++i]);
        }
        var withStatus = args.Contains("--with-status");
        var synthetic = args.Contains("--synthetic");
        if (scratch == null || output == null || !synthetic && (fixture == null || !Directory.Exists(fixture)))
        {
            Console.Error.WriteLine("Usage: VciMappingsProbe(V211|V21) --fixture <project folder> --scratch <empty dir> --output <empty dir> [--with-status]\n"
                + "       VciMappingsProbe(V211|V21) --synthetic [--drive <free letter, e.g. Z:>] --scratch <empty dir> --output <empty dir>");
            return 2;
        }
        foreach (var dir in new[] { scratch, output })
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
            var driveIndex = Array.IndexOf(args, "--drive");
            var drive = driveIndex >= 0 && driveIndex + 1 < args.Length ? args[driveIndex + 1] : null;
            try { return synthetic && drive != null ? RunSyntheticDrive(scratch, drive) : synthetic ? RunSynthetic(scratch) : Run(fixture, scratch, withStatus); }
            catch (Exception error) { Emit("fatal", "fatal", false, null, error); return 1; }
            finally { File.WriteAllText(Path.Combine(output, "summary.json"), Json.Serialize(Summary), new UTF8Encoding(false)); }
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int Run(string fixture, string scratch, bool withStatus)
    {
        Step("M0-environment", "loaded Openness identity", () => (object)D("api", Version, "base", typeof(TiaPortal).Assembly.FullName,
            "uiCulture", CultureInfo.CurrentUICulture.Name), critical: true);
        var copy = Step("M0-environment", "copy fixture folder into scratch", () => CopyFolder(fixture, Path.Combine(scratch, "project")), critical: true);
        var projectFile = Directory.GetFiles(copy).Single(f => f.EndsWith(".ap21", StringComparison.OrdinalIgnoreCase)
            || f.EndsWith(".ap21_1", StringComparison.OrdinalIgnoreCase));
        Summary["projectExtension"] = Path.GetExtension(projectFile);
        var portal = Step("M0-environment", $"start own {Version} Portal WithoutUserInterface", () => new TiaPortal(TiaPortalMode.WithoutUserInterface), critical: true);
        try
        {
            var project = Step("M1-open", "Projects.Open (copy)", () => portal.Projects.Open(new FileInfo(projectFile)), critical: true);
            var service = Step("M1-open", "Project.GetService<VersionControlInterface>", () => project.GetService<VersionControlInterface>(), critical: true);
            var workspaces = Step("M2-workspaces", "WorkspaceGroup.Workspaces", () => service.WorkspaceGroup.Workspaces.ToList(), critical: true);
            var results = new List<object>();
            for (var w = 0; w < workspaces.Count; w++)
                results.Add(ReadWorkspace($"W{w}", workspaces[w], withStatus));
            Summary["workspaces"] = results;
            Step("M9-cleanup", "Project.Close (no save)", () => { project.Close(); return (object)null; });
            return 0;
        }
        finally
        {
            Step("M9-cleanup", "dispose own Portal", () => { portal.Dispose(); return (object)null; });
        }
    }

    // ---- Synthetic reproduction: one exported tag table, then the workspace root or the mapped file goes missing ----

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int RunSynthetic(string scratch)
    {
        Step("S0-environment", "loaded Openness identity", () => (object)D("api", Version, "base", typeof(TiaPortal).Assembly.FullName), critical: true);
        var projects = Path.Combine(scratch, "projects");
        var root = Path.Combine(scratch, "ws");
        string projectFile = null;
        WithPortal("S1-fixture", portal =>
        {
            var project = Step("S1-fixture", "Projects.Create", () => portal.Projects.Create(new DirectoryInfo(projects), "VciRootProbe"), critical: true);
            projectFile = project.Path.FullName;
            var plc = CreatePlc(portal, project);
            var table = Step("S1-fixture", "TagTables.Create ProbeTags with one tag", () =>
            {
                var created = plc.TagTableGroup.TagTables.Create("ProbeTags");
                created.Tags.Create("ProbeBit", "Bool", "%M0.0");
                return created;
            }, critical: true);
            Step("S1-fixture", "PlcSoftware ICompilable.Compile()", () => (object)plc.GetService<ICompilable>().Compile().State.ToString());
            var service = project.GetService<VersionControlInterface>();
            Directory.CreateDirectory(root);
            var workspace = Step("S1-fixture", "Workspaces.Create ProbeWs", () => service.WorkspaceGroup.Workspaces.Create("ProbeWs", new DirectoryInfo(root)), critical: true);
            Directory.CreateDirectory(Path.Combine(root, "PLC tags"));
            Step("S1-fixture", "ExportObject(ProbeTags, \\PLC tags, SimaticML)", () =>
            {
                workspace.ExportObject(table, new DirectoryInfo("\\PLC tags"), "ProbeTags", "SimaticML");
                return "returned";
            }, critical: true);
            Summary["S1-files"] = Directory.GetFiles(root, "*", SearchOption.AllDirectories).Select(f => f.Substring(root.Length)).ToList();
            Summary["S1-baseline"] = Enumerate("S1-fixture", project);
            Save("S1-fixture", project);
            Step("S1-fixture", "Project.Close", () => { project.Close(); return (object)null; });
        });

        var exported = Directory.GetFiles(root, "ProbeTags.*", SearchOption.AllDirectories);
        // R1: the mapped file is missing, the root folder is present.
        foreach (var file in exported) File.Move(file, file + ".moved");
        Summary["R1-file-missing"] = Reopen("R1-file-missing", projectFile);
        foreach (var file in exported) File.Move(file + ".moved", file);
        // R2: the whole workspace root folder is missing.
        Directory.Move(root, root + "-moved");
        Summary["R2-root-missing"] = Reopen("R2-root-missing", projectFile);
        Directory.Move(root + "-moved", root);
        // R3: everything restored (control).
        Summary["R3-restored"] = Reopen("R3-restored", projectFile);
        return 0;
    }

    /// <summary>
    /// The workspace root lives on a drive letter mapped with subst to a scratch folder; D1 reopens with the
    /// letter unmapped (drive unreachable), D2 with it mapped again. The letter is always unmapped at the end.
    /// </summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int RunSyntheticDrive(string scratch, string drive)
    {
        drive = drive.TrimEnd('\\');
        if (drive.Length != 2 || drive[1] != ':' || Directory.Exists(drive + "\\")) throw new InvalidOperationException($"{drive} must be a free drive letter.");
        var target = Directory.CreateDirectory(Path.Combine(scratch, "drive")).FullName;
        Step("S0-environment", "loaded Openness identity", () => (object)D("api", Version, "base", typeof(TiaPortal).Assembly.FullName), critical: true);
        var projects = Path.Combine(scratch, "projects");
        var root = drive + "\\ProbeWs";
        string projectFile = null;
        try
        {
            Subst("S0-environment", drive + " " + target);
            WithPortal("S1-fixture", portal =>
            {
                var project = Step("S1-fixture", "Projects.Create", () => portal.Projects.Create(new DirectoryInfo(projects), "VciDriveProbe"), critical: true);
                projectFile = project.Path.FullName;
                var plc = CreatePlc(portal, project);
                var table = Step("S1-fixture", "TagTables.Create ProbeTags with one tag", () =>
                {
                    var created = plc.TagTableGroup.TagTables.Create("ProbeTags");
                    created.Tags.Create("ProbeBit", "Bool", "%M0.0");
                    return created;
                }, critical: true);
                var service = project.GetService<VersionControlInterface>();
                Directory.CreateDirectory(Path.Combine(root, "PLC tags"));
                var workspace = Step("S1-fixture", $"Workspaces.Create ProbeWs at {drive}\\ProbeWs", () => service.WorkspaceGroup.Workspaces.Create("ProbeWs", new DirectoryInfo(root)), critical: true);
                Step("S1-fixture", "ExportObject(ProbeTags, \\PLC tags, SimaticML)", () =>
                {
                    workspace.ExportObject(table, new DirectoryInfo("\\PLC tags"), "ProbeTags", "SimaticML");
                    return "returned";
                }, critical: true);
                Summary["S1-baseline"] = Enumerate("S1-fixture", project);
                Save("S1-fixture", project);
                Step("S1-fixture", "Project.Close", () => { project.Close(); return (object)null; });
            });
            Subst("D1-drive-unreachable", drive + " /d");
            Summary["D1-drive-unreachable"] = D("driveExists", Directory.Exists(drive + "\\"), "result", Reopen("D1-drive-unreachable", projectFile));
            Subst("D2-drive-restored", drive + " " + target);
            Summary["D2-drive-restored"] = D("driveExists", Directory.Exists(drive + "\\"), "result", Reopen("D2-drive-restored", projectFile));
            return 0;
        }
        finally
        {
            if (Directory.Exists(drive + "\\")) Subst("D9-cleanup", drive + " /d");
            Summary["driveRemovedAtEnd"] = !Directory.Exists(drive + "\\");
        }
    }

    private static void Subst(string caseId, string arguments)
        => Step(caseId, "subst " + arguments.Replace(Path.GetTempPath(), "<temp>\\"), () =>
        {
            using (var process = Process.Start(new ProcessStartInfo("subst", arguments) { UseShellExecute = false, CreateNoWindow = true }))
            {
                process.WaitForExit();
                if (process.ExitCode != 0) throw new InvalidOperationException("subst exit code " + process.ExitCode);
            }
            return "ok";
        }, critical: true);

    private static object Reopen(string caseId, string projectFile)
    {
        object result = null;
        WithPortal(caseId, portal =>
        {
            var project = Step(caseId, "Projects.Open", () => portal.Projects.Open(new FileInfo(projectFile)), critical: true);
            result = Enumerate(caseId, project);
            Step(caseId, "Project.Close (no save)", () => { project.Close(); return (object)null; });
        });
        return result;
    }

    /// <summary>The two worker reads: list_workspaces uses MappedObjects.Count, list_mappings enumerates.</summary>
    private static object Enumerate(string caseId, Project project)
    {
        var workspace = Step(caseId, "Workspaces.Find ProbeWs", () => project.GetService<VersionControlInterface>().WorkspaceGroup.Workspaces.Find("ProbeWs"));
        if (workspace == null) return D("workspace", false);
        var count = Step(caseId, "MappedObjects.Count", () => (object)workspace.MappedObjects.Count);
        var mappings = Step(caseId, "MappedObjects enumeration", () => workspace.MappedObjects.ToList());
        var status = mappings == null ? null : mappings.Select(m => Safe(() =>
        {
            var s = m.GetStatus();
            return (object)D("compareState", s.CompareState.ToString(), "details", s.IndividualObjectCompareDetails.ToString());
        })).ToList();
        return D("count", count, "enumerated", mappings?.Count, "status", status);
    }

    /// <summary>A fresh Portal per case: a native crash in one case cannot hide the next.</summary>
    private static void WithPortal(string caseId, Action<TiaPortal> body)
    {
        var portal = Step(caseId, $"start own {Version} Portal WithoutUserInterface", () => new TiaPortal(TiaPortalMode.WithoutUserInterface), critical: true);
        try { body(portal); }
        catch (Exception error) { Emit(caseId, "case ended by exception", false, null, error); }
        finally { Step(caseId, "dispose own Portal", () => { portal.Dispose(); return (object)null; }); }
    }

    private static PlcSoftware CreatePlc(TiaPortal portal, Project project)
    {
        var entries = Step("S1-fixture", "HardwareCatalog.Find 6ES7 513-1AM03-0AB0", () => portal.HardwareCatalog.Find("6ES7 513-1AM03-0AB0").Cast<CatalogEntry>()
            .Select(e => e.TypeIdentifier).Where(t => (t ?? "").StartsWith("OrderNumber:6ES7 513-1AM03-0AB0/", StringComparison.Ordinal)).ToList(), critical: true);
        var typeIdentifier = entries.OrderByDescending(t => t, StringComparer.Ordinal).First();
        var device = Step("S1-fixture", $"Devices.CreateWithItem {typeIdentifier}", () => project.Devices.CreateWithItem(typeIdentifier, "PLC_1", "PLC_1"), critical: true);
        return FindPlcSoftware(device.DeviceItems) ?? throw new InvalidOperationException("No PLC software.");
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

    private static void Save(string caseId, Project project)
#if TIA_V21
        => Step(caseId, "Project.Save()", () => { project.Save(); return (object)null; });
#else
        => Step(caseId, "Project.Save(ProjectSaveMode.None)", () => { project.Save(ProjectSaveMode.None); return (object)null; });
#endif

    private static object ReadWorkspace(string id, Workspace workspace, bool withStatus)
    {
        var root = Safe(() => workspace.RootPath.FullName) as string;
        var mappings = Step(id, "Workspace.MappedObjects", () => workspace.MappedObjects.ToList());
        var result = D("id", id, "rootExists", root != null && Directory.Exists(root), "mappingCount", mappings?.Count);
        if (mappings == null) return result;
        var rows = new List<Dictionary<string, object>>();
        for (var i = 0; i < mappings.Count; i++) rows.Add(ReadMapping(mappings[i], root, withStatus));

        // Aggregates: which step fails, for which object type, format and folder kind.
        result["stepFailures"] = rows.SelectMany(r => ((Dictionary<string, object>)r["steps"]).Where(s => s.Value is Dictionary<string, object> d && d.ContainsKey("error"))
                .Select(s => s.Key)).GroupBy(k => k).ToDictionary(g => g.Key, g => (object)g.Count());
        result["errors"] = rows.SelectMany(r => ((Dictionary<string, object>)r["steps"]).Values.OfType<Dictionary<string, object>>()
                .Where(d => d.ContainsKey("error")).Select(d => (Dictionary<string, object>)d["error"]))
            .GroupBy(e => e["type"] + ": " + e["message"]).ToDictionary(g => g.Key, g => (object)g.Count());
        result["failingMappings"] = rows.Where(r => (bool)r["failed"]).Select(r => (object)D(
            "index", r["index"], "format", r["format"], "extensions", r["extensions"], "folders", r["folders"],
            "objectType", r["objectType"], "steps", r["steps"])).ToList();
        result["objectTypes"] = rows.GroupBy(r => (r["objectType"] as string ?? "<unreadable>") + " / " + (r["format"] as string ?? "<unreadable>"))
            .ToDictionary(g => g.Key, g => (object)D("count", g.Count(), "failed", g.Count(r => (bool)r["failed"])));
        Emit(id, "aggregate", true, D("mappings", rows.Count, "failed", rows.Count(r => (bool)r["failed"]), "stepFailures", result["stepFailures"]), null);
        return result;
    }

    /// <summary>One mapping in the worker's order; every step is caught on its own.</summary>
    private static Dictionary<string, object> ReadMapping(MappedObject mapping, string root, bool withStatus)
    {
        var steps = new Dictionary<string, object>(StringComparer.Ordinal);
        object Record(string step, Func<object> read)
        {
            try { var value = read(); steps[step] = D("ok", true); return value; }
            catch (Exception error) { steps[step] = D("error", Error(error)); return null; }
        }

        var engineering = Record("1-EngineeringObject", () => mapping.EngineeringObject) as IEngineeringObject;
        string objectType = null;
        if (engineering != null)
        {
            objectType = Safe(() => engineering.GetType().FullName) as string;
            var chain = new List<object>();
            Record("2-ParentChain", () =>
            {
                IEngineeringObject current = engineering;
                for (var hop = 0; current != null && hop < 32; hop++)
                {
                    chain.Add(current.GetType().Name);
                    if (current is Device) break;
                    current = current.Parent;
                }
                return chain;
            });
            steps["2-ParentChainTypes"] = chain;
        }
        var directory = Record("3-DirectoryPath", () => mapping.DirectoryPath.FullName) as string;
        var fileName = Record("4-FileNameWithoutExtension", () => mapping.FileNameWithoutExtension) as string;
        var format = Record("5-FileFormat", () => mapping.FileFormat) as string;
        if (withStatus)
            Record("6-GetStatus", () =>
            {
                var status = mapping.GetStatus();
                steps["6-Status"] = D("compareState", status.CompareState.ToString(), "details", status.IndividualObjectCompareDetails.ToString());
                return status;
            });

        var extensions = directory != null && fileName != null && Directory.Exists(directory)
            ? Directory.GetFiles(directory, fileName + ".*").Select(Path.GetExtension).Distinct().ToList()
            : new List<string>();
        var folders = directory != null && root != null && directory.StartsWith(root, StringComparison.OrdinalIgnoreCase)
            ? directory.Substring(root.Length).Split(new[] { '\\', '/' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(segment => GenericFolders.Contains(segment) ? segment : "<name>").ToList()
            : null;
        var index = Interlocked();
        var failed = steps.Values.OfType<Dictionary<string, object>>().Any(d => d.ContainsKey("error"));
        if (failed) Emit("mapping", $"mapping {index} failed", false, D("format", format, "objectType", objectType, "steps", steps), null);
        return D("index", index, "failed", failed, "format", format, "objectType", objectType, "extensions", extensions,
            "folders", folders, "steps", steps);
    }

    private static int counter;
    private static int Interlocked() => counter++;

    private static string CopyFolder(string source, string target)
    {
        foreach (var dir in Directory.GetDirectories(source, "*", SearchOption.AllDirectories))
            Directory.CreateDirectory(dir.Replace(source, target));
        Directory.CreateDirectory(target);
        foreach (var file in Directory.GetFiles(source, "*", SearchOption.AllDirectories))
            File.Copy(file, file.Replace(source, target));
        return target;
    }

    private static T Step<T>(string caseId, string step, Func<T> action, bool critical = false) where T : class
    {
        var watch = Stopwatch.StartNew();
        try
        {
            var value = action();
            Emit(caseId, step, true, value is string || value is Dictionary<string, object> ? value : value?.GetType().FullName, null, watch.ElapsedMilliseconds);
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
        if (value != null) entry["result"] = value;
        if (error != null) entry["error"] = Error(error);
        var line = Json.Serialize(entry);
        journal?.WriteLine(line);
        Console.WriteLine(line);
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
}
