using System;
using System.Collections;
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
using Siemens.Engineering.HW;
using Siemens.Engineering.HW.Features;
using Siemens.Engineering.HW.HardwareCatalog;
using Siemens.Engineering.Safety;
using Siemens.Engineering.SW;
using Siemens.Engineering.SW.Blocks;
using Siemens.Engineering.SW.Tags;
using Siemens.Engineering.SW.Units;
using Siemens.Engineering.VersionControl;

// Re-qualification probe for four guards that rested on TIA Portal V21 observations (IMPROVEMENT_LOG,
// "Re-qualify V21-evidence guards on V21.1"): archive output inside the project folder, the PLC tag
// rename collision, the subnet rename collision and the VCI SimaticSD export of a safety
// cyclic-interrupt OB. Standalone: references neither the MCP host nor the worker. The same source builds
// against the V21.1 API and, with TiaV21Control=true, against the V21 API, so each case runs on both
// versions. Every run starts its own Portal without a user interface, creates its project inside an empty
// --scratch directory and never attaches to another Portal. Native returns and exceptions are journaled
// separately from postconditions. The VCI case runs last: on V21 it may end the probe's own Portal.
internal static class Program
{
#if TIA_V21
    private const string ApiPath = @"C:\Program Files\Siemens\Automation\Portal V21\PublicAPI\V21\net48";
    private const string Version = "V21";
#else
    private const string ApiPath = @"C:\Program Files\Siemens\Automation\Portal V21.1\PublicAPI\V21.1\net48";
    private const string Version = "V21.1";
#endif
    private const string ProjectName = "GuardProbe";
    private static readonly JavaScriptSerializer Json = new JavaScriptSerializer { MaxJsonLength = int.MaxValue, RecursionLimit = 256 };
    private static StreamWriter journal;
    private static readonly Dictionary<string, object> Summary = new Dictionary<string, object>(StringComparer.Ordinal);
    private static string only;
    private static bool compileFirst;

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
        for (var i = 0; i + 1 < args.Length; i++)
        {
            if (args[i] == "--scratch") scratch = Path.GetFullPath(args[++i]);
            else if (args[i] == "--output") output = Path.GetFullPath(args[++i]);
            else if (args[i] == "--only") only = args[++i];
        }
        compileFirst = args.Contains("--compile-first");

        if (scratch == null || output == null)
        {
            Console.Error.WriteLine("Usage: GuardProbe(V211|V21) --scratch <empty dir> --output <empty dir> [--only A|T|N|V] [--compile-first]");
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
            try
            {
                Environment();
                return Run(scratch);
            }
            catch (Exception error) { Emit("fatal", "fatal", false, null, error); return 1; }
            finally
            {
                File.WriteAllText(Path.Combine(output, "summary.json"), Json.Serialize(Summary), new UTF8Encoding(false));
            }
        }
    }

    private static bool Runs(string family) => only == null || only.IndexOf(family, StringComparison.Ordinal) >= 0;

    private static void Environment()
    {
        Step("E0-environment", "loaded Openness identity", () => (object)D(
            "api", Version,
            "base", typeof(TiaPortal).Assembly.FullName,
            "step7", typeof(PlcSoftware).Assembly.FullName,
            "safety", typeof(SafetyAdministration).Assembly.FullName,
            "os", System.Environment.OSVersion.VersionString,
            "uiCulture", CultureInfo.CurrentUICulture.Name), critical: true);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int Run(string scratch)
    {
        var portal = Step("E0-environment", $"start own {Version} Portal WithoutUserInterface", () => new TiaPortal(TiaPortalMode.WithoutUserInterface), critical: true);
        Project project = null;
        try
        {
            project = Step("E1-fixture", "Projects.Create", () => portal.Projects.Create(new DirectoryInfo(Path.Combine(scratch, "projects")), ProjectName), critical: true);
            var projectFile = project.Path.FullName;
            var projectDir = Path.GetDirectoryName(projectFile);
            Summary["fixture"] = D("projectFile", projectFile);
            var plc = CreatePlc(portal, project, "PLC_1", new[] { "6ES7 513-1AM03-0AB0", "6ES7 513-1AL02-0AB0" }, "E1-fixture");
            Step("E1-fixture", "TagTables.Create T with tags A, B", () =>
            {
                var table = plc.TagTableGroup.TagTables.Create("T");
                table.Tags.Create("A", "Bool", "%M0.0");
                table.Tags.Create("B", "Bool", "%M0.1");
                return (object)TagNames(plc);
            }, critical: true);
            Step("E1-fixture", "Subnets.Create SubnetA, SubnetB (Ethernet)", () =>
            {
                project.Subnets.Create("System:Subnet.Ethernet", "SubnetA");
                project.Subnets.Create("System:Subnet.Ethernet", "SubnetB");
                return (object)SubnetNames(project);
            }, critical: true);
            Save("E1-fixture", project);

            if (Runs("A")) Summary["A-archive"] = ArchiveCases(project, scratch, projectDir);
            if (Runs("T")) Summary["T-tag-rename"] = TagRenameCases(plc);
            if (Runs("N")) Summary["N-subnet-rename"] = SubnetRenameCases(portal, project);
            if (Runs("A")) Summary["A-after-save"] = ArchiveAftermath("A9-aftermath", project, projectDir, portal, ref project);
            if (Runs("V") && project != null) Summary["V-vci-safety-fob"] = VciCases(portal, project, scratch);
            return 0;
        }
        finally
        {
            Step("E9-cleanup", "close remaining projects without saving", () => { foreach (Project open in portal.Projects.ToList()) open.Close(); return (object)null; });
            Step("E9-cleanup", "dispose own Portal", () => { portal.Dispose(); return (object)null; });
        }
    }

    // ---- A: archive output inside the project folder (guard archive_inside_project_folder) ----

    private static object ArchiveCases(Project project, string scratch, string projectDir)
    {
        var result = D("projectFolderBefore", Tree(projectDir));
        var outside = Directory.CreateDirectory(Path.Combine(scratch, "archives")).FullName;
        result["A0-outside-control"] = ArchiveStep("A0-outside-control", project, outside, "A0", ProjectArchivationMode.Compressed);
        result["A1-project-folder"] = ArchiveStep("A1-project-folder", project, projectDir, "A1", ProjectArchivationMode.Compressed);
        var sub = Directory.CreateDirectory(Path.Combine(projectDir, "ArchiveSub")).FullName;
        File.WriteAllText(Path.Combine(sub, "marker.txt"), "probe marker");
        result["A2-subfolder"] = ArchiveStep("A2-subfolder", project, sub, "A2", ProjectArchivationMode.Compressed);
        var deeper = Directory.CreateDirectory(Path.Combine(sub, "Deeper")).FullName;
        result["A3-nested-subfolder"] = ArchiveStep("A3-nested-subfolder", project, deeper, "A3", ProjectArchivationMode.Compressed);
        var plain = Directory.CreateDirectory(Path.Combine(projectDir, "ArchivePlain")).FullName;
        result["A4-subfolder-uncompressed"] = ArchiveStep("A4-subfolder-uncompressed", project, plain, "A4", ProjectArchivationMode.None);
        result["projectFolderAfter"] = Tree(projectDir);
        result["projectState"] = ProjectState(project);
        return result;
    }

    private static object ArchiveStep(string caseId, Project project, string directory, string name, ProjectArchivationMode mode)
    {
        var native = Step(caseId, $"Project.Archive({mode}, \"{name}\") into {Rel(project, directory)}", () =>
        {
            project.Archive(new DirectoryInfo(directory), name, mode);
            return "returned";
        });
        return D("directory", Rel(project, directory), "mode", mode.ToString(), "native", native, "directoryAfter", Tree(directory));
    }

    /// <summary>After the tag and subnet cases dirtied the project: save, close and re-open, checking the archive outputs each time.</summary>
    private static object ArchiveAftermath(string caseId, Project project, string projectDir, TiaPortal portal, ref Project current)
    {
        var result = D("beforeSave", Tree(projectDir), "isModified", Safe(() => (object)project.IsModified));
        Save(caseId, project);
        result["afterSave"] = Tree(projectDir);
        var file = project.Path.FullName;
        Step(caseId, "Project.Close", () => { project.Close(); return (object)null; });
        current = null;
        result["afterClose"] = Tree(projectDir);
        var again = Step(caseId, "Projects.Open (re-open)", () => portal.Projects.Open(new FileInfo(file)));
        result["reopened"] = again != null;
        result["afterReopen"] = Tree(projectDir);
        if (again != null)
        {
            current = again;
            result["tagsAfterReopen"] = Safe(() => TagNames(FindPlc(again, "PLC_1")));
            result["subnetsAfterReopen"] = Safe(() => SubnetNames(again));
        }
        return result;
    }

    // ---- T: tag rename collision (update_tag rename read-back) ----

    private static object TagRenameCases(PlcSoftware plc)
    {
        var table = plc.TagTableGroup.TagTables.Find("T");
        return D(
            "T1-rename-to-taken", RenameTag("T1-rename-to-taken", table, "B", "A"),
            "T2-rename-to-case-variant", RenameTag("T2-rename-to-case-variant", table, "B", "a"),
            "T3-unique-control", RenameTag("T3-unique-control", table, "B", "C"),
            "tagsAfter", TagNames(plc));
    }

    /// <summary>The worker's shape: a plain Name setter, then a Name read-back (TagMutationService.UpdateTag).</summary>
    private static object RenameTag(string caseId, PlcTagTable table, string from, string to)
    {
        var tag = table.Tags.Find(from);
        var native = Step(caseId, $"PlcTag.Name = \"{to}\" (was \"{from}\")", () => { tag.Name = to; return "returned"; });
        return D("native", native, "readBack", Safe(() => tag.Name), "tags", Safe(() => table.Tags.Select(t => t.Name).ToList()));
    }

    // ---- N: subnet rename collision (update_subnet rename read-back) ----

    private static object SubnetRenameCases(TiaPortal portal, Project project)
    {
        return D(
            "N1-rename-to-taken-in-transaction", RenameSubnetInTransaction("N1-rename-to-taken-in-transaction", portal, project, "SubnetB", "SubnetA"),
            "N2-rename-to-taken-plain", RenameSubnetPlain("N2-rename-to-taken-plain", project, "SubnetB", "SubnetA"),
            "N3-rename-to-case-variant-in-transaction", RenameSubnetInTransaction("N3-rename-to-case-variant-in-transaction", portal, project, "SubnetB", "subneta"),
            "N4-unique-control-in-transaction", RenameSubnetInTransaction("N4-unique-control-in-transaction", portal, project, "SubnetB", "SubnetC"),
            "subnetsAfter", SubnetNames(project));
    }

    /// <summary>The worker's shape: ExclusiveAccess, one transaction, Name setter, Name read inside, CommitOnDispose (SubnetLifecycleService.Update).</summary>
    private static object RenameSubnetInTransaction(string caseId, TiaPortal portal, Project project, string from, string to)
    {
        var result = D();
        var subnet = project.Subnets.Find(from);
        if (subnet == null) return D("skipped", $"no subnet named {from}", "subnets", SubnetNames(project));
        Step(caseId, $"ExclusiveAccess + Transaction: Subnet.Name = \"{to}\" (was \"{subnet.Name}\"), read, CommitOnDispose", () =>
        {
            using (var access = portal.ExclusiveAccess("guard probe " + caseId))
            using (var transaction = access.Transaction(project, caseId))
            {
                result["setter"] = Step(caseId, "Subnet.Name setter", () => { subnet.Name = to; return "returned"; });
                result["readInside"] = Safe(() => subnet.Name);
                transaction.CommitOnDispose();
            }
            return "committed";
        });
        result["readAfterCommit"] = Safe(() => subnet.Name);
        result["subnets"] = SubnetNames(project);
        return result;
    }

    private static object RenameSubnetPlain(string caseId, Project project, string from, string to)
    {
        var subnet = project.Subnets.Find(from);
        if (subnet == null) return D("skipped", $"no subnet named {from}", "subnets", SubnetNames(project));
        var native = Step(caseId, $"Subnet.Name = \"{to}\" (was \"{subnet.Name}\"), no transaction", () => { subnet.Name = to; return "returned"; });
        return D("native", native, "readBack", Safe(() => subnet.Name), "subnets", SubnetNames(project));
    }

    // ---- V: VCI SimaticSD export of a safety runtime group's cyclic-interrupt OB (VciSafetyFobExportGuard) ----

    private static object VciCases(TiaPortal portal, Project project, string scratch)
    {
        var result = D();
        var plc = CreatePlc(portal, project, "PLC_F", new[] { "6ES7 513-1FM03-0AB0", "6ES7 513-1FL02-0AB0", "6ES7 516-3FN02-0AB0" }, "V0-fixture");
        if (plc == null) return D("skipped", "no F-CPU in the catalog");
        var cpu = OwningCpu(plc);
        var safety = Step("V0-fixture", "CPU DeviceItem.GetService<SafetyAdministration>", () => cpu?.GetService<SafetyAdministration>());
        if (safety == null) return D("skipped", "no SafetyAdministration on the F-CPU");
        result["groupsBefore"] = Safe(() => safety.RuntimeGroups.Select(g => (object)g.Name).ToList());
        var group = Step("V0-fixture", "RuntimeGroups.Create RTG1", () => safety.RuntimeGroups.Create("RTG1"));
        if (group == null) return result;
        result["group"] = D("name", Safe(() => group.Name), "fobName", Safe(() => group.FOBName),
            "fobNumber", Safe(() => group.GetAttribute("FOBNumber")), "mainSafetyBlock", Safe(() => group.MainSafetyBlockName),
            "attributeNames", Safe(() => group.GetAttributeInfos().Select(i => (object)i.Name).ToList()));
        var fobName = group.FOBName;
        var fob = Step("V0-fixture", $"find OB {fobName} (program blocks and every software unit)", () => AllBlocks(plc).OfType<OB>().FirstOrDefault(b => b.Name == fobName));
        var main = AllBlocks(plc).FirstOrDefault(b => b.Name == group.MainSafetyBlockName);
        result["fob"] = fob == null ? null : BlockFacts(fob);
        result["mainSafetyBlock"] = main == null ? null : BlockFacts(main);
        result["guardPredicate"] = fob == null ? null : D(
            "scl", Safe(() => (object)(fob.ProgrammingLanguage.ToString() == "SCL")),
            "secondaryTypeCyclicInterruptSafety", Safe(() => (object)Equals(fob.GetAttribute("SecondaryType"), "CyclicInterrupt.Safety")),
            "numberMatches", Safe(() => (object)Equals(group.GetAttribute("FOBNumber"), fob.Number)));
        if (fob == null) return result;

        var service = Step("V1-vci", "Project.GetService<VersionControlInterface>", () => project.GetService<VersionControlInterface>());
        if (service == null) return result;
        var root = Directory.CreateDirectory(Path.Combine(scratch, "vci")).FullName;
        var workspace = Step("V1-vci", "Workspaces.Create GuardProbe", () => service.WorkspaceGroup.Workspaces.Create("GuardProbe", new DirectoryInfo(root)));
        if (workspace == null) return result;
        result["fobFormats"] = Step("V1-vci", "GetSupportedFileFormats(FOB)", () => workspace.GetSupportedFileFormats(fob).ToList());
        if (main != null) result["mainFormats"] = Step("V1-vci", "GetSupportedFileFormats(main safety block)", () => workspace.GetSupportedFileFormats(main).ToList());
        result["mode"] = compileFirst ? "compile first" : "uncompiled, then compiled";
        if (compileFirst) result["V5-compile"] = Compile("V5-compile", plc, fob, main);
        else
        {
            result["V2-fob-simaticml"] = Export("V2-fob-simaticml", workspace, fob, root, "SimaticML");
            if (main != null) result["V3-main-simaticsd"] = Export("V3-main-simaticsd", workspace, main, root, "SimaticSD");
            result["V4-fob-simaticsd"] = Export("V4-fob-simaticsd", workspace, fob, root, "SimaticSD");
            result["V5-compile"] = Compile("V5-compile", plc, fob, main);
        }
        result["V6-fob-simaticml-compiled"] = Export("V6-fob-simaticml-compiled", workspace, fob, root, "SimaticML");
        if (main != null) result["V7-main-simaticsd-compiled"] = Export("V7-main-simaticsd-compiled", workspace, main, root, "SimaticSD");
        result["V8-fob-simaticsd-compiled"] = Export("V8-fob-simaticsd-compiled", workspace, fob, root, "SimaticSD");
        result["portalAfter"] = Safe(() => (object)D("projects", portal.Projects.Count, "fobName", fob.Name));
        result["files"] = Tree(root);
        return result;
    }

    /// <summary>
    /// The worker's shape (VciWriter, VciFileKey): create the directory under the workspace root, then pass the
    /// workspace-relative path with a leading backslash (new DirectoryInfo(key.Directory), key.Directory "\a\b").
    /// </summary>
    private static object Export(string caseId, Workspace workspace, PlcBlock block, string root, string format)
    {
        var relative = "\\" + caseId;
        Directory.CreateDirectory(Path.Combine(root, caseId));
        var native = Step(caseId, $"Workspace.ExportObject({block.Name}, relative \"{relative}\", \"{format}\")", () =>
        {
            workspace.ExportObject(block, new DirectoryInfo(relative), block.Name, format);
            return "returned";
        });
        return D("format", format, "relativeDirectory", relative, "native", native, "files", Tree(Path.Combine(root, caseId)),
            "mapped", Safe(() => (object)(workspace.MappedObjects.Find(block) != null)));
    }

    private static object Compile(string caseId, PlcSoftware plc, PlcBlock fob, PlcBlock main)
    {
        var result = D();
        var compilable = plc.GetService<Siemens.Engineering.Compiler.ICompilable>();
        var compile = Step(caseId, "PlcSoftware ICompilable.Compile()", () => compilable?.Compile());
        if (compile != null)
            result["compile"] = D("state", compile.State.ToString(), "errors", compile.ErrorCount, "warnings", compile.WarningCount,
                "messages", Messages(compile.Messages, 0));
        result["fobAfter"] = BlockFacts(fob);
        if (main != null) result["mainAfter"] = BlockFacts(main);
        return result;
    }

    private static List<object> Messages(Siemens.Engineering.Compiler.CompilerResultMessageComposition messages, int depth)
    {
        var list = new List<object>();
        if (messages == null || depth > 3) return list;
        foreach (var message in messages.Take(20))
            list.Add(D("state", message.State.ToString(), "path", message.Path, "description", message.Description,
                "children", Messages(message.Messages, depth + 1)));
        return list;
    }

    private static object BlockFacts(PlcBlock block) => D(
        "name", Safe(() => block.Name), "number", Safe(() => (object)block.Number), "type", block.GetType().Name,
        "language", Safe(() => block.ProgrammingLanguage.ToString()),
        "secondaryType", Safe(() => block.GetAttribute("SecondaryType")),
        "isConsistent", Safe(() => (object)block.IsConsistent));

    private static IEnumerable<PlcBlock> AllBlocks(PlcSoftware plc)
    {
        var groups = new List<PlcBlockGroup> { plc.BlockGroup };
        var provider = plc.GetService<PlcUnitProvider>();
        if (provider != null)
        {
            groups.AddRange(provider.UnitGroup.Units.Select(u => u.BlockGroup));
            groups.AddRange(provider.UnitGroup.SafetyUnits.Select(u => u.BlockGroup));
        }
        foreach (var group in groups)
            foreach (var block in Blocks(group))
                yield return block;
    }

    private static IEnumerable<PlcBlock> Blocks(PlcBlockGroup group)
    {
        foreach (var block in group.Blocks) yield return block;
        foreach (PlcBlockGroup child in group.Groups)
            foreach (var block in Blocks(child)) yield return block;
    }

    // ---- shared helpers ----

    private static PlcSoftware CreatePlc(TiaPortal portal, Project project, string name, string[] articles, string caseId)
    {
        foreach (var article in articles)
        {
            var entries = Step(caseId, $"HardwareCatalog.Find {article}", () =>
                portal.HardwareCatalog.Find(article).Cast<CatalogEntry>()
                    .Where(e => (e.TypeIdentifier ?? string.Empty).StartsWith("OrderNumber:", StringComparison.Ordinal))
                    .Select(e => e.TypeIdentifier).ToList());
            if (entries == null || entries.Count == 0) continue;
            var typeIdentifier = entries.OrderByDescending(VersionKey).First();
            var device = Step(caseId, $"Devices.CreateWithItem {typeIdentifier}", () => project.Devices.CreateWithItem(typeIdentifier, name, name));
            var software = device == null ? null : FindPlcSoftware(device.DeviceItems);
            Summary["plc " + name] = D("typeIdentifier", typeIdentifier, "found", software != null);
            if (software != null) return software;
        }

        return null;
    }

    private static string VersionKey(string typeIdentifier)
    {
        var slash = typeIdentifier.LastIndexOf('/');
        var version = slash < 0 ? string.Empty : typeIdentifier.Substring(slash + 1);
        return string.Join(".", version.TrimStart('V', 'v').Split('.').Select(d => d.PadLeft(4, '0')));
    }

    private static PlcSoftware FindPlc(Project project, string name)
    {
        foreach (Device device in project.Devices)
        {
            if (device.Name != name) continue;
            var software = FindPlcSoftware(device.DeviceItems);
            if (software != null) return software;
        }
        throw new InvalidOperationException("No PLC " + name);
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

    private static DeviceItem OwningCpu(PlcSoftware plc)
    {
        for (IEngineeringObject node = plc; node != null; node = node.Parent)
            if (node is DeviceItem item && item.GetService<SoftwareContainer>() != null) return item;
        return null;
    }

    private static void Save(string caseId, Project project)
#if TIA_V21
        => Step(caseId, "Project.Save()", () => { project.Save(); return (object)null; });
#else
        => Step(caseId, "Project.Save(ProjectSaveMode.None)", () => { project.Save(ProjectSaveMode.None); return (object)null; });
#endif

    private static object TagNames(PlcSoftware plc)
        => plc.TagTableGroup.TagTables.Select(t => (object)D("table", t.Name, "tags", t.Tags.Select(x => x.Name).ToList())).ToList();

    private static object SubnetNames(Project project) => project.Subnets.Select(s => (object)s.Name).ToList();

    private static object ProjectState(Project project) => D(
        "path", Safe(() => project.Path.FullName), "isModified", Safe(() => (object)project.IsModified));

    private static string Rel(Project project, string directory)
    {
        var projectDir = Path.GetDirectoryName(project.Path.FullName);
        return directory.StartsWith(projectDir, StringComparison.OrdinalIgnoreCase)
            ? "<project>" + directory.Substring(projectDir.Length) : directory;
    }

    /// <summary>Files and directories under a folder (two levels deep), with size and UTC write time, so a deleted or written entry is visible.</summary>
    private static object Tree(string folder)
    {
        if (!Directory.Exists(folder)) return D("exists", false);
        var entries = new List<object>();
        foreach (var path in Directory.EnumerateFileSystemEntries(folder, "*", SearchOption.TopDirectoryOnly).OrderBy(p => p, StringComparer.OrdinalIgnoreCase))
        {
            var name = Path.GetFileName(path);
            if (Directory.Exists(path))
                entries.Add(D("dir", name, "entries", Directory.EnumerateFileSystemEntries(path).Select(Path.GetFileName).OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToList()));
            else
                entries.Add(D("file", name, "bytes", new FileInfo(path).Length,
                    "writeUtc", File.GetLastWriteTimeUtc(path).ToString("O", CultureInfo.InvariantCulture)));
        }
        return D("exists", true, "entries", entries);
    }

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
            case IEngineeringObject engineering: return D("type", engineering.GetType().FullName, "name", Safe(() => engineering.GetAttribute("Name")));
            case IEnumerable sequence: return sequence.Cast<object>().Select(Describe).ToList();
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
}
