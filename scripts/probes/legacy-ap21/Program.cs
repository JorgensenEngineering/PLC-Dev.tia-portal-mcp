using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using Siemens.Engineering;
using Siemens.Engineering.HW;
using Siemens.Engineering.HW.Features;
using Siemens.Engineering.HW.HardwareCatalog;
using Siemens.Engineering.Library;
using Siemens.Engineering.SW;
using Siemens.Engineering.SW.Blocks;

// M2 probes: V21 (.ap21) projects, archives and libraries in TIA Portal V21.1. Standalone: references
// neither the MCP host nor the worker. Every mode starts its own Portal without a user interface and
// works only inside an empty --scratch directory; it never attaches to another Portal. The V21 build
// (TIA_V21) creates the fixture and re-opens results in V21; the V21.1 build runs the cases on copies
// of the fixture, never on the fixture itself. Native returns/exceptions are journaled separately
// from postconditions.
internal static class Program
{
#if TIA_V21
    private const string ApiPath = @"C:\Program Files\Siemens\Automation\Portal V21\PublicAPI\V21\net48";
#else
    private const string ApiPath = @"C:\Program Files\Siemens\Automation\Portal V21.1\PublicAPI\V21.1\net48";
#endif
    private const string FixtureName = "LegacyV21";
    private const string LibraryName = "LegacyLibV21";
    private const string ArchiveName = "LegacyArchive.zap21";
    private static readonly JavaScriptSerializer Json = new JavaScriptSerializer { MaxJsonLength = int.MaxValue, RecursionLimit = 256 };
    private static StreamWriter journal;
    private static readonly Dictionary<string, object> Summary = new Dictionary<string, object>(StringComparer.Ordinal);
    private static string only;

    /// <summary>True when the case runs: no --only filter, or the case id starts with it (for example G7).</summary>
    private static bool Runs(string caseId) => only == null || caseId.StartsWith(only, StringComparison.Ordinal);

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
        string scratch = null, output = null, fixture = null;
        var files = new List<string>();
        for (var i = 0; i + 1 < args.Length; i++)
        {
            if (args[i] == "--scratch") scratch = Path.GetFullPath(args[++i]);
            else if (args[i] == "--output") output = Path.GetFullPath(args[++i]);
            else if (args[i] == "--fixture") fixture = Path.GetFullPath(args[++i]);
            else if (args[i] == "--file") files.Add(Path.GetFullPath(args[++i]));
        }
#if TIA_V21
        var makeFixture = args.Contains("--make-fixture");
        var openCheck = args.Contains("--open-check");
        var valid = output != null && (makeFixture && scratch != null || openCheck && files.Count > 0);
        const string usage = "Usage: LegacyV21Fixture --make-fixture --scratch <empty dir> --output <empty dir>\n"
            + "       LegacyV21Fixture --open-check --file <project> [--file <project>...] --output <empty dir>";
#else
        var libraryCases = args.Contains("--library-cases");
        var onlyIndex = Array.IndexOf(args, "--only");
        only = onlyIndex >= 0 && onlyIndex + 1 < args.Length ? args[onlyIndex + 1] : null;
        var valid = output != null && scratch != null && fixture != null && Directory.Exists(fixture);
        const string usage = "Usage: LegacyAp21Probe --fixture <fixture dir> --scratch <empty dir> --output <empty dir> [--library-cases [--only <case prefix>]]";
#endif
        if (!valid)
        {
            Console.Error.WriteLine(usage);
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
            try
            {
                Environment("L0-environment");
#if TIA_V21
                return makeFixture ? MakeFixture(scratch) : OpenCheck(files);
#else
                return libraryCases ? RunLibraryCases(fixture, scratch) : RunLegacyCases(fixture, scratch);
#endif
            }
            catch (Exception error) { Emit("fatal", "fatal", false, null, error); return 1; }
            finally
            {
                File.WriteAllText(Path.Combine(output, "summary.json"), Json.Serialize(Summary), new UTF8Encoding(false));
            }
        }
    }

    private static void Environment(string caseId)
        => Summary["environment"] = Step(caseId, "loaded Openness identity", () => D(
            "base", typeof(TiaPortal).Assembly.FullName,
            "step7", typeof(PlcSoftware).Assembly.FullName,
            "os", System.Environment.OSVersion.VersionString,
            "uiCulture", CultureInfo.CurrentUICulture.Name));

#if TIA_V21
    // ---- V21 build: fixture and re-open checks ----

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int MakeFixture(string scratch)
    {
        var portal = Step("F1-fixture", "start own V21 Portal WithoutUserInterface", () => new TiaPortal(TiaPortalMode.WithoutUserInterface), critical: true);
        try
        {
            var projectsDir = Directory.CreateDirectory(Path.Combine(scratch, "projects")).FullName;
            var project = Step("F1-fixture", "Projects.Create", () => portal.Projects.Create(new DirectoryInfo(projectsDir), FixtureName), critical: true);
            var plc = CreatePlc(portal, project);
            Step("F1-fixture", "TagTables.Create LegacyTags + tag", () =>
            {
                var table = plc.TagTableGroup.TagTables.Create("LegacyTags");
                table.Tags.Create("LegacyBit", "Bool", "%M0.0");
                return (object)table.Name;
            });
            Step("F1-fixture", "Project.Save()", () => { project.Save(); return "returned"; });
            var archiveDir = Directory.CreateDirectory(Path.Combine(scratch, "archive")).FullName;
            Step("F2-archive", "Project.Archive Compressed " + ArchiveName,
                () => { project.Archive(new DirectoryInfo(archiveDir), ArchiveName, ProjectArchivationMode.Compressed); return "returned"; });
            Summary["fixtureProject"] = D(
                "path", project.Path.FullName,
                "extension", Path.GetExtension(project.Path.FullName),
                "version", Safe(() => project.Version),
                "isModified", Safe(() => (object)project.IsModified),
                "projectFolderFiles", ListFiles(Path.GetDirectoryName(project.Path.FullName)),
                "archiveFiles", ListFiles(archiveDir));
            Step("F1-fixture", "Project.Close", () => { project.Close(); return (object)null; });

            var libraryDir = Directory.CreateDirectory(Path.Combine(scratch, "libraries")).FullName;
            var library = Step("F3-library", "GlobalLibraries.Create<UserGlobalLibrary>",
                () => portal.GlobalLibraries.Create<UserGlobalLibrary>(new DirectoryInfo(libraryDir), LibraryName));
            if (library != null)
            {
                Step("F3-library", "MasterCopyFolder.Folders.Create LegacyFolder", () => (object)library.MasterCopyFolder.Folders.Create("LegacyFolder").Name);
                Step("F3-library", "UserGlobalLibrary.Save()", () => { library.Save(); return "returned"; });
                Summary["fixtureLibrary"] = D("path", library.Path.FullName, "extension", Path.GetExtension(library.Path.FullName),
                    "files", ListFiles(Path.GetDirectoryName(library.Path.FullName)));
                Step("F3-library", "UserGlobalLibrary.Close", () => { library.Close(); return (object)null; });
            }

            return 0;
        }
        finally
        {
            Step("F9-cleanup", "dispose own Portal", () => { portal.Dispose(); return (object)null; });
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int OpenCheck(IReadOnlyList<string> files)
    {
        var portal = Step("V1-open-check", "start own V21 Portal WithoutUserInterface", () => new TiaPortal(TiaPortalMode.WithoutUserInterface), critical: true);
        var results = new List<object>();
        try
        {
            foreach (var file in files)
            {
                var project = Step("V1-open-check", "Projects.Open " + Path.GetFileName(file), () => portal.Projects.Open(new FileInfo(file)));
                var result = D("file", file, "opened", project != null);
                if (project != null)
                {
                    result["version"] = Safe(() => project.Version);
                    result["tagTables"] = Safe(() => TagTableNames(project));
                    Step("V1-open-check", "Project.Close", () => { project.Close(); return (object)null; });
                }
                results.Add(result);
            }

            Summary["openCheck"] = results;
            return 0;
        }
        finally
        {
            Step("V9-cleanup", "dispose own Portal", () => { portal.Dispose(); return (object)null; });
        }
    }

    // The latest S7-1513 revision first (firmware 4.x); the older revision only reaches firmware 2.9.
    private static PlcSoftware CreatePlc(TiaPortal portal, Project project)
    {
        var catalog = new Dictionary<string, object>(StringComparer.Ordinal);
        Summary["v21CatalogVersions"] = catalog;
        foreach (var article in new[] { "6ES7 513-1AM03-0AB0", "6ES7 513-1AL02-0AB0" })
        {
            var entries = CatalogEntries(portal, "F1-fixture", article);
            catalog[article] = entries?.Select(e => e["version"]).ToList();
            if (!(entries is List<Dictionary<string, object>> list) || list.Count == 0) continue;
            var typeIdentifier = (string)list.OrderByDescending(e => VersionKey(e["version"] as string)).First()["typeIdentifier"];
            var device = Step("F1-fixture", $"Devices.CreateWithItem {typeIdentifier}", () => project.Devices.CreateWithItem(typeIdentifier, "PLC_Legacy", "PLC_Legacy"));
            var software = device == null ? null : FindPlcSoftware(device.DeviceItems);
            Summary["plcFixture"] = D("typeIdentifier", typeIdentifier, "found", software != null);
            if (software != null) return software;
        }

        throw new InvalidOperationException("No S7-1500 catalog entry produced PLC software.");
    }
#else
    // ---- V21.1 build: cases on copies of the V21 fixture ----

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int RunLegacyCases(string fixture, string scratch)
    {
        var fixtureProject = Path.Combine(fixture, "projects", FixtureName);
        var fixtureArchive = Path.Combine(fixture, "archive", ArchiveName);
        var fixtureLibrary = Path.Combine(fixture, "libraries", LibraryName);
        Summary["fixture"] = D("projectFiles", ListFiles(fixtureProject), "archiveExists", File.Exists(fixtureArchive),
            "libraryFiles", ListFiles(fixtureLibrary));

        var portal = Step("L0-environment", "start own V21.1 Portal WithoutUserInterface", () => new TiaPortal(TiaPortalMode.WithoutUserInterface), critical: true);
        var portalPid = (int)Step("L0-environment", "GetCurrentProcess", () => (object)portal.GetCurrentProcess().Id);
        try
        {
            Summary["L1-open"] = OpenCase(portal, CopyProject(fixtureProject, scratch, "L1"), "L1-open", project => null);
            Summary["L2-save-none-unmodified"] = OpenCase(portal, CopyProject(fixtureProject, scratch, "L2"), "L2-save-none-unmodified",
                project => SaveStep("L2-save-none-unmodified", "Project.Save(ProjectSaveMode.None)", project, p => p.Save(ProjectSaveMode.None)));
            Summary["L3-save-none-modified"] = OpenCase(portal, CopyProject(fixtureProject, scratch, "L3"), "L3-save-none-modified", project =>
            {
                Modify("L3-save-none-modified", project, "M2Compatible");
                return SaveStep("L3-save-none-modified", "Project.Save(ProjectSaveMode.None)", project, p => p.Save(ProjectSaveMode.None));
            }, reopen: true);
            Summary["L5-save-new-version-modified"] = OpenCase(portal, CopyProject(fixtureProject, scratch, "L5"), "L5-save-new-version-modified", project =>
            {
                Modify("L5-save-new-version-modified", project, "M2Upgraded");
                return SaveStep("L5-save-new-version-modified", "Project.Save(ProjectSaveMode.SaveAsNewVersion)", project, p => p.Save(ProjectSaveMode.SaveAsNewVersion));
            }, reopen: true);
            Summary["L6-save-new-version-unmodified"] = OpenCase(portal, CopyProject(fixtureProject, scratch, "L6"), "L6-save-new-version-unmodified",
                project => SaveStep("L6-save-new-version-unmodified", "Project.Save(ProjectSaveMode.SaveAsNewVersion)", project, p => p.Save(ProjectSaveMode.SaveAsNewVersion)),
                reopen: true);
            Summary["L7-open-with-upgrade"] = OpenCase(portal, CopyProject(fixtureProject, scratch, "L7"), "L7-open-with-upgrade", project => null,
                open: (p, file) => p.Projects.OpenWithUpgrade(file));
            Summary["L8-save-as"] = OpenCase(portal, CopyProject(fixtureProject, scratch, "L8"), "L8-save-as", project =>
            {
                var target = Path.Combine(scratch, "L8-saveas", "LegacyCopy");
                var native = Step("L8-save-as", "Project.SaveAs", () => { project.SaveAs(new DirectoryInfo(target)); return "returned"; });
                return D("native", native, "projectPathAfter", Safe(() => project.Path.FullName), "copyFiles", ListFiles(target));
            });
            Summary["L9-archive"] = OpenCase(portal, CopyProject(fixtureProject, scratch, "L9"), "L9-archive", project =>
            {
                var archiveDir = Directory.CreateDirectory(Path.Combine(scratch, "L9-archive-out")).FullName;
                var bare = Step("L9-archive", "Project.Archive Compressed bare name",
                    () => { project.Archive(new DirectoryInfo(archiveDir), "LegacyOutBare", ProjectArchivationMode.Compressed); return "returned"; });
                var named = Step("L9-archive", "Project.Archive Compressed .zap21_1 name",
                    () => { project.Archive(new DirectoryInfo(archiveDir), "LegacyOutNamed.zap21_1", ProjectArchivationMode.Compressed); return "returned"; });
                return D("bare", bare, "named", named, "files", ListFiles(archiveDir));
            });
            Summary["L10-retrieve"] = RetrieveCase(portal, fixtureArchive, scratch);
            Summary["L11-library"] = LibraryCase(portal, fixtureLibrary, scratch);

            // Which changes need the V21.1 format? Each on a fresh copy, saved with ProjectSaveMode.None.
            var fixtureCpu = ReadFixtureCpu(portal, CopyProject(fixtureProject, scratch, "X0"));
            var article = Article(fixtureCpu);
            var v211Entries = article == null ? null : CatalogEntries(portal, "X0-catalog", article);
            var newest = v211Entries?.OrderByDescending(e => VersionKey(e["version"] as string)).FirstOrDefault()?["typeIdentifier"] as string;
            Summary["X0-fixture-cpu"] = D("typeIdentifier", fixtureCpu, "v211CatalogVersions", v211Entries?.Select(e => e["version"]).ToList(), "newest", newest);
            Summary["X1-edit-tag-address"] = OpenCase(portal, CopyProject(fixtureProject, scratch, "X1"), "X1-edit-tag-address", project =>
            {
                Step("X1-edit-tag-address", "LegacyBit.LogicalAddress = %M0.1", () =>
                {
                    FindPlc(project).TagTableGroup.TagTables.Find("LegacyTags").Tags.Find("LegacyBit").LogicalAddress = "%M0.1";
                    return (object)"set";
                });
                return SaveStep("X1-edit-tag-address", "Project.Save(ProjectSaveMode.None)", project, p => p.Save(ProjectSaveMode.None));
            }, reopen: true);
            Summary["X2-rename-tag-table"] = OpenCase(portal, CopyProject(fixtureProject, scratch, "X2"), "X2-rename-tag-table", project =>
            {
                Step("X2-rename-tag-table", "LegacyTags.Name = LegacyTagsRenamed", () =>
                {
                    FindPlc(project).TagTableGroup.TagTables.Find("LegacyTags").Name = "LegacyTagsRenamed";
                    return (object)"set";
                });
                return SaveStep("X2-rename-tag-table", "Project.Save(ProjectSaveMode.None)", project, p => p.Save(ProjectSaveMode.None));
            }, reopen: true);
            Summary["X3-create-fb"] = OpenCase(portal, CopyProject(fixtureProject, scratch, "X3"), "X3-create-fb", project =>
            {
                Step("X3-create-fb", "Blocks.CreateFB M2Fb SCL", () => (object)FindPlc(project).BlockGroup.Blocks.CreateFB("M2Fb", true, 1, ProgrammingLanguage.SCL).Name);
                return SaveStep("X3-create-fb", "Project.Save(ProjectSaveMode.None)", project, p => p.Save(ProjectSaveMode.None));
            }, reopen: true);
            Summary["X4-add-cpu-same-firmware"] = fixtureCpu == null ? "no fixture CPU" : OpenCase(portal, CopyProject(fixtureProject, scratch, "X4"), "X4-add-cpu-same-firmware", project =>
            {
                Step("X4-add-cpu-same-firmware", $"Devices.CreateWithItem {fixtureCpu}", () => (object)project.Devices.CreateWithItem(fixtureCpu, "PLC_Same", "PLC_Same").Name);
                return SaveStep("X4-add-cpu-same-firmware", "Project.Save(ProjectSaveMode.None)", project, p => p.Save(ProjectSaveMode.None));
            }, reopen: true);
            Summary["X5-add-cpu-newest-firmware"] = newest == null || newest == fixtureCpu ? (object)D("skipped", "the V21.1 catalog has no newer firmware than the fixture", "newest", newest)
                : OpenCase(portal, CopyProject(fixtureProject, scratch, "X5"), "X5-add-cpu-newest-firmware", project =>
                {
                    Step("X5-add-cpu-newest-firmware", $"Devices.CreateWithItem {newest}", () => (object)project.Devices.CreateWithItem(newest, "PLC_Newest", "PLC_Newest").Name);
                    return SaveStep("X5-add-cpu-newest-firmware", "Project.Save(ProjectSaveMode.None)", project, p => p.Save(ProjectSaveMode.None));
                }, reopen: true);

            // Last, because it may block: parameterless Save() on a modified legacy project, under a watchdog.
            Summary["L4-save-parameterless-modified"] = OpenCase(portal, CopyProject(fixtureProject, scratch, "L4"), "L4-save-parameterless-modified", project =>
            {
                Modify("L4-save-parameterless-modified", project, "M2Plain");
                return Watched("L4-save-parameterless-modified", portalPid, TimeSpan.FromMinutes(3),
                    () => SaveStep("L4-save-parameterless-modified", "Project.Save()", project, p => p.Save()));
            });
            return 0;
        }
        finally
        {
            Step("L9-cleanup", "close remaining projects without saving", () => { foreach (Project open in portal.Projects.ToList()) open.Close(); return (object)null; });
            Step("L9-cleanup", "dispose own Portal", () => { portal.Dispose(); return (object)null; });
        }
    }

    /// <summary>Opens a copy, runs the case, records the project before/after and closes without saving; optionally re-opens the resulting file.</summary>
    private static object OpenCase(TiaPortal portal, string projectFile, string caseId, Func<Project, object> body,
        bool reopen = false, Func<TiaPortal, FileInfo, Project> open = null)
    {
        var folder = Path.GetDirectoryName(projectFile);
        var result = D("filesBefore", Listing(folder));
        var project = Step(caseId, open == null ? "Projects.Open (.ap21)" : "Projects.OpenWithUpgrade (.ap21)",
            () => (open ?? ((p, f) => p.Projects.Open(f)))(portal, new FileInfo(projectFile)));
        result["opened"] = project != null;
        if (project == null) return result;
        result["afterOpen"] = State(project, folder);
        result["case"] = body(project);
        result["afterCase"] = State(project, folder);
        var finalPath = Safe(() => project.Path.FullName) as string;
        Step(caseId, "Project.Close (no save)", () => { project.Close(); return (object)null; });
        result["filesAfterClose"] = Listing(folder);
        if (reopen)
        {
            var reopenPath = finalPath ?? projectFile;
            var again = Step(caseId, "re-open " + Path.GetFileName(reopenPath), () => portal.Projects.Open(new FileInfo(reopenPath)));
            result["reopen"] = again == null ? (object)D("file", Path.GetFileName(reopenPath), "opened", false)
                : D("file", Path.GetFileName(reopenPath), "opened", true, "state", State(again, Path.GetDirectoryName(reopenPath)));
            if (again != null) Step(caseId, "re-open Close", () => { again.Close(); return (object)null; });
        }

        return result;
    }

    /// <summary>The CPU type identifier of the fixture (opened read-only in effect: closed without saving).</summary>
    private static string ReadFixtureCpu(TiaPortal portal, string projectFile)
    {
        var project = Step("X0-catalog", "Projects.Open fixture copy for its CPU type", () => portal.Projects.Open(new FileInfo(projectFile)));
        if (project == null) return null;
        try
        {
            return Step("X0-catalog", "CPU TypeIdentifier", () =>
            {
                foreach (Device device in project.Devices)
                    foreach (DeviceItem item in device.DeviceItems)
                        if (item.GetService<SoftwareContainer>() != null || HasPlc(item)) return item.TypeIdentifier;
                return null;
            });
        }
        finally
        {
            Step("X0-catalog", "Project.Close (no save)", () => { project.Close(); return (object)null; });
        }
    }

    private static bool HasPlc(DeviceItem item) => FindPlcSoftware(item.DeviceItems) != null;

    private static string Article(string typeIdentifier)
    {
        if (typeIdentifier == null || !typeIdentifier.StartsWith("OrderNumber:", StringComparison.Ordinal)) return null;
        var body = typeIdentifier.Substring("OrderNumber:".Length);
        var slash = body.IndexOf('/');
        return slash < 0 ? body : body.Substring(0, slash);
    }

    private static object SaveStep(string caseId, string step, Project project, Action<Project> save)
        => D("native", Step(caseId, step, () => { save(project); return "returned"; }), "state", State(project, Path.GetDirectoryName(project.Path.FullName)));

    private static void Modify(string caseId, Project project, string tableName)
        => Step(caseId, $"compatible change: TagTables.Create {tableName}", () =>
        {
            var plc = FindPlc(project);
            plc.TagTableGroup.TagTables.Create(tableName).Tags.Create(tableName + "Bit", "Bool", "%M1.0");
            return (object)tableName;
        });

    private static object RetrieveCase(TiaPortal portal, string archive, string scratch)
    {
        var result = D();
        var plainDir = Directory.CreateDirectory(Path.Combine(scratch, "L10-retrieve")).FullName;
        var plain = Step("L10-retrieve", "Projects.Retrieve (.zap21)", () => portal.Projects.Retrieve(new FileInfo(archive), new DirectoryInfo(plainDir)));
        result["retrieve"] = plain == null ? (object)D("returned", false, "files", Listing(plainDir))
            : D("returned", true, "state", State(plain, Path.GetDirectoryName(plain.Path.FullName)));
        if (plain != null) Step("L10-retrieve", "Project.Close", () => { plain.Close(); return (object)null; });

        var upgradeDir = Directory.CreateDirectory(Path.Combine(scratch, "L10-retrieve-upgrade")).FullName;
        var upgraded = Step("L10-retrieve", "Projects.RetrieveWithUpgrade (.zap21)", () => portal.Projects.RetrieveWithUpgrade(new FileInfo(archive), new DirectoryInfo(upgradeDir)));
        result["retrieveWithUpgrade"] = upgraded == null ? (object)D("returned", false, "files", Listing(upgradeDir))
            : D("returned", true, "state", State(upgraded, Path.GetDirectoryName(upgraded.Path.FullName)));
        if (upgraded != null) Step("L10-retrieve", "Project.Close", () => { upgraded.Close(); return (object)null; });
        return result;
    }

    private static object LibraryCase(TiaPortal portal, string fixtureLibrary, string scratch)
    {
        var copy = CopyFolder(fixtureLibrary, Path.Combine(scratch, "L11", LibraryName));
        var file = Directory.GetFiles(copy, LibraryName + ".al21").Single();
        var result = D("filesBefore", Listing(copy));
        var library = Step("L11-library", "GlobalLibraries.Open (.al21, ReadWrite)", () => portal.GlobalLibraries.Open(new FileInfo(file), OpenMode.ReadWrite));
        if (library == null)
        {
            result["openWithUpgradeFallback"] = true;
            library = Step("L11-library", "GlobalLibraries.OpenWithUpgrade (.al21)", () => portal.GlobalLibraries.OpenWithUpgrade(new FileInfo(file)));
        }

        result["opened"] = library != null;
        if (library == null) return result;
        result["afterOpen"] = D("path", Safe(() => library.Path.FullName), "isModified", Safe(() => (object)library.IsModified), "files", Listing(copy));
        Step("L11-library", "compatible change: MasterCopyFolder.Folders.Create M2Folder", () => (object)library.MasterCopyFolder.Folders.Create("M2Folder").Name);
        result["saveNone"] = Step("L11-library", "UserGlobalLibrary.Save(ProjectSaveMode.None)", () => { library.Save(ProjectSaveMode.None); return "returned"; });
        result["afterSaveNone"] = D("path", Safe(() => library.Path.FullName), "isModified", Safe(() => (object)library.IsModified), "files", Listing(copy));
        Step("L11-library", "second change: MasterCopyFolder.Folders.Create M2Upgrade", () => (object)library.MasterCopyFolder.Folders.Create("M2Upgrade").Name);
        result["saveNewVersion"] = Step("L11-library", "UserGlobalLibrary.Save(ProjectSaveMode.SaveAsNewVersion)", () => { library.Save(ProjectSaveMode.SaveAsNewVersion); return "returned"; });
        result["afterSaveNewVersion"] = D("path", Safe(() => library.Path.FullName), "isModified", Safe(() => (object)library.IsModified), "files", Listing(copy));
        Step("L11-library", "UserGlobalLibrary.Close", () => { library.Close(); return (object)null; });
        return result;
    }

    // ---- G cases: V21 (.al21) global-library lifecycle paths used by library_write ----

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int RunLibraryCases(string fixture, string scratch)
    {
        var fixtureLibrary = Path.Combine(fixture, "libraries", LibraryName);
        Summary["fixture"] = D("libraryFiles", ListFiles(fixtureLibrary));
        var portal = Step("G0-environment", "start own V21.1 Portal WithoutUserInterface", () => new TiaPortal(TiaPortalMode.WithoutUserInterface), critical: true);
        try
        {
            var g1Out = Directory.CreateDirectory(Path.Combine(scratch, "G1-out")).FullName;
            if (Runs("G1-archive-unmodified")) Summary["G1-archive-unmodified"] = LibraryOpenCase(portal, fixtureLibrary, scratch, "G1-archive-unmodified", (library, folder) => D(
                "bareName", ArchiveStep("G1-archive-unmodified", library, g1Out, "LibBare"),
                "currentName", ArchiveStep("G1-archive-unmodified", library, g1Out, "LibNamed.zal21_1"),
                "legacyName", ArchiveStep("G1-archive-unmodified", library, g1Out, "LibLegacy.zal21")));

            var g2Out = Directory.CreateDirectory(Path.Combine(scratch, "G2-out")).FullName;
            if (Runs("G2-archive-modified")) Summary["G2-archive-modified"] = LibraryOpenCase(portal, fixtureLibrary, scratch, "G2-archive-modified", (library, folder) =>
            {
                ChangeLibrary("G2-archive-modified", library, "M4Dirty");
                return D("archive", ArchiveStep("G2-archive-modified", library, g2Out, "LibDirty.zal21_1"), "state", LibraryState(portal, library, folder));
            });

            if (Runs("G3-save-new-version-unmodified")) Summary["G3-save-new-version-unmodified"] = LibraryOpenCase(portal, fixtureLibrary, scratch, "G3-save-new-version-unmodified", (library, folder) => D(
                "native", Step("G3-save-new-version-unmodified", "UserGlobalLibrary.Save(SaveAsNewVersion)", () => { library.Save(ProjectSaveMode.SaveAsNewVersion); return "returned"; }),
                "state", LibraryState(portal, library, folder)), reopen: true);

            var g4Out = Directory.CreateDirectory(Path.Combine(scratch, "G4-out")).FullName;
            if (Runs("G4-save-new-version-modified")) Summary["G4-save-new-version-modified"] = LibraryOpenCase(portal, fixtureLibrary, scratch, "G4-save-new-version-modified", (library, folder) =>
            {
                ChangeLibrary("G4-save-new-version-modified", library, "M4Upgrade");
                var native = Step("G4-save-new-version-modified", "UserGlobalLibrary.Save(SaveAsNewVersion)", () => { library.Save(ProjectSaveMode.SaveAsNewVersion); return "returned"; });
                var state = LibraryState(portal, library, folder);
                return D("native", native, "state", state,
                    "saveNoneAfterUpgrade", Step("G4-save-new-version-modified", "second change, then Save(None) on the upgraded library", () =>
                    {
                        library.MasterCopyFolder.Folders.Create("M4AfterUpgrade");
                        library.Save(ProjectSaveMode.None);
                        return "returned";
                    }),
                    "archiveAfterUpgrade", ArchiveStep("G4-save-new-version-modified", library, g4Out, "LibUpgraded.zal21_1"));
            }, reopen: true);

            if (Runs("G5-close-modified-discard")) Summary["G5-close-modified-discard"] = LibraryOpenCase(portal, fixtureLibrary, scratch, "G5-close-modified-discard", (library, folder) =>
            {
                ChangeLibrary("G5-close-modified-discard", library, "M4Discarded");
                return D("state", LibraryState(portal, library, folder));
            }, reopen: true);

            var archive = new[] { "LibNamed.zal21_1", "LibNamed.zal21", "LibBare" }.Select(n => Path.Combine(g1Out, n)).FirstOrDefault(File.Exists);
            if (Runs("G6-retrieve")) Summary["G6-retrieve"] = archive == null ? (object)"no G1 archive" : D(
                "archive", Path.GetFileName(archive),
                "retrieve", RetrieveLibraryStep(portal, "Retrieve", archive, Path.Combine(scratch, "G6-retrieve"),
                    (file, dir) => portal.GlobalLibraries.Retrieve(file, dir, OpenMode.ReadWrite)),
                "retrieveWithUpgrade", RetrieveLibraryStep(portal, "RetrieveWithUpgrade", archive, Path.Combine(scratch, "G6-retrieve-upgrade"),
                    (file, dir) => portal.GlobalLibraries.RetrieveWithUpgrade(file, dir, OpenMode.ReadWrite)));

            if (Runs("G7-save-none-unmodified")) Summary["G7-save-none-unmodified"] = LibraryOpenCase(portal, fixtureLibrary, scratch, "G7-save-none-unmodified", (library, folder) => D(
                "native", Step("G7-save-none-unmodified", "UserGlobalLibrary.Save(ProjectSaveMode.None), unmodified", () => { library.Save(ProjectSaveMode.None); return "returned"; }),
                "state", LibraryState(portal, library, folder)), reopen: true);
            return 0;
        }
        finally
        {
            Step("G9-cleanup", "close remaining libraries without saving", () =>
            {
                foreach (var open in portal.GlobalLibraries.OfType<UserGlobalLibrary>().ToList()) open.Close();
                return (object)null;
            });
            Step("G9-cleanup", "dispose own Portal", () => { portal.Dispose(); return (object)null; });
        }
    }

    /// <summary>Opens a fresh copy of the fixture library, runs the case, records the state and closes without saving; optionally re-opens the final file.</summary>
    private static object LibraryOpenCase(TiaPortal portal, string fixtureLibrary, string scratch, string caseId,
        Func<UserGlobalLibrary, string, object> body, bool reopen = false)
    {
        var copy = CopyFolder(fixtureLibrary, Path.Combine(scratch, caseId, LibraryName));
        var file = Directory.GetFiles(copy, LibraryName + ".al21").Single();
        var result = D("filesBefore", Listing(copy));
        var library = Step(caseId, "GlobalLibraries.Open (.al21, ReadWrite)", () => portal.GlobalLibraries.Open(new FileInfo(file), OpenMode.ReadWrite)) as UserGlobalLibrary;
        result["opened"] = library != null;
        if (library == null) return result;
        result["afterOpen"] = LibraryState(portal, library, copy);
        result["case"] = body(library, copy);
        var finalPath = Safe(() => library.Path.FullName) as string;
        Step(caseId, "UserGlobalLibrary.Close (no save)", () => { library.Close(); return (object)null; });
        result["filesAfterClose"] = Listing(copy);
        if (reopen)
        {
            var reopenPath = finalPath ?? file;
            var again = Step(caseId, "re-open " + Path.GetFileName(reopenPath), () => portal.GlobalLibraries.Open(new FileInfo(reopenPath), OpenMode.ReadOnly)) as UserGlobalLibrary;
            result["reopen"] = again == null ? (object)D("file", Path.GetFileName(reopenPath), "opened", false)
                : D("file", Path.GetFileName(reopenPath), "opened", true, "state", LibraryState(portal, again, Path.GetDirectoryName(reopenPath)));
            if (again != null) Step(caseId, "re-open Close", () => { again.Close(); return (object)null; });
        }

        return result;
    }

    private static void ChangeLibrary(string caseId, UserGlobalLibrary library, string folderName)
        => Step(caseId, $"change: MasterCopyFolder.Folders.Create {folderName}", () => (object)library.MasterCopyFolder.Folders.Create(folderName).Name);

    private static object ArchiveStep(string caseId, UserGlobalLibrary library, string outDir, string name)
    {
        var native = Step(caseId, $"UserGlobalLibrary.Archive(Compressed, \"{name}\")", () =>
        {
            library.Archive(new DirectoryInfo(outDir), name, LibraryArchivationMode.Compressed);
            return "returned";
        });
        return D("requestedName", name, "native", native, "outputFiles", Listing(outDir));
    }

    private static object RetrieveLibraryStep(TiaPortal portal, string label, string archive, string target, Func<FileInfo, DirectoryInfo, GlobalLibrary> retrieve)
    {
        var dir = Directory.CreateDirectory(target).FullName;
        var library = Step("G6-retrieve", $"GlobalLibraries.{label} ({Path.GetFileName(archive)})", () => retrieve(new FileInfo(archive), new DirectoryInfo(dir))) as UserGlobalLibrary;
        if (library == null) return D("returned", false, "files", Listing(dir));
        var libraryFolder = Path.GetDirectoryName(Safe(() => library.Path.FullName) as string ?? dir);
        var state = LibraryState(portal, library, libraryFolder);
        Step("G6-retrieve", $"{label}: Close", () => { library.Close(); return (object)null; });
        return D("returned", true, "state", state);
    }

    private static Dictionary<string, object> LibraryState(TiaPortal portal, UserGlobalLibrary library, string folder) => D(
        "path", Safe(() => library.Path.FullName),
        "extension", Safe(() => Path.GetExtension(library.Path.FullName)),
        "isModified", Safe(() => (object)library.IsModified),
        "masterCopyFolders", Safe(() => library.MasterCopyFolder.Folders.Select(f => f.Name).ToList()),
        "stillListedInPortal", Safe(() => (object)portal.GlobalLibraries.Contains(library)),
        "portalLibraryPaths", Safe(() => portal.GlobalLibraries.Select(l => l.Path?.FullName).ToList()),
        "files", Listing(folder));

    /// <summary>Runs a call that may block; on timeout it kills the probe's own Portal, which ends the blocked call.</summary>
    private static object Watched(string caseId, int portalPid, TimeSpan limit, Func<object> call)
    {
        var finished = new ManualResetEventSlim(false);
        var timedOut = false;
        var watchdog = new Thread(() =>
        {
            if (finished.Wait(limit)) return;
            timedOut = true;
            Emit(caseId, $"watchdog: no return after {limit.TotalSeconds:0} s; killing own Portal pid={portalPid}", true, null, null);
            try { Process.GetProcessById(portalPid).Kill(); } catch (Exception error) { Emit(caseId, "watchdog kill", false, null, error); }
        }) { IsBackground = true };
        watchdog.Start();
        try { return D("result", call(), "timedOut", timedOut); }
        finally { finished.Set(); }
    }

    private static Dictionary<string, object> State(Project project, string folder) => D(
        "path", Safe(() => project.Path.FullName),
        "extension", Safe(() => Path.GetExtension(project.Path.FullName)),
        "version", Safe(() => project.Version),
        "isModified", Safe(() => (object)project.IsModified),
        "tagTables", Safe(() => TagTableNames(project)),
        "files", Listing(folder));

    private static string CopyProject(string fixtureProject, string scratch, string caseFolder)
    {
        var copy = CopyFolder(fixtureProject, Path.Combine(scratch, caseFolder, FixtureName));
        return Directory.GetFiles(copy, FixtureName + ".ap21").Single();
    }

    private static string CopyFolder(string source, string target)
    {
        foreach (var dir in Directory.GetDirectories(source, "*", SearchOption.AllDirectories))
            Directory.CreateDirectory(dir.Replace(source, target));
        Directory.CreateDirectory(target);
        foreach (var file in Directory.GetFiles(source, "*", SearchOption.AllDirectories))
            File.Copy(file, file.Replace(source, target));
        return target;
    }

    /// <summary>Top-level files with size and UTC write time, so a save that rewrites or adds a file is visible.</summary>
    private static List<object> Listing(string folder)
        => Directory.Exists(folder)
            ? Directory.GetFiles(folder).Select(f => (object)D("name", Path.GetFileName(f), "bytes", new FileInfo(f).Length,
                "writeUtc", File.GetLastWriteTimeUtc(f).ToString("O", CultureInfo.InvariantCulture))).ToList()
            : new List<object>();
#endif

    // ---- shared helpers ----

    private static List<Dictionary<string, object>> CatalogEntries(TiaPortal portal, string caseId, string article)
        => Step(caseId, $"HardwareCatalog.Find {article}", () =>
            portal.HardwareCatalog.Find(article).Cast<CatalogEntry>()
                .Where(e => (e.TypeIdentifier ?? string.Empty).StartsWith("OrderNumber:", StringComparison.Ordinal))
                .Select(e => D("typeIdentifier", e.TypeIdentifier, "version", e.Version)).ToList());

    private static string VersionKey(string version)
        => string.Join(".", (version ?? string.Empty).TrimStart('V', 'v').Split('.').Select(d => d.PadLeft(4, '0')));

    private static PlcSoftware FindPlc(Project project)
    {
        foreach (Device device in project.Devices)
        {
            var software = FindPlcSoftware(device.DeviceItems);
            if (software != null) return software;
        }

        throw new InvalidOperationException("The fixture has no PLC software.");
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

    private static List<string> TagTableNames(Project project)
        => FindPlc(project).TagTableGroup.TagTables.Select(t => t.Name).ToList();

    private static List<string> ListFiles(string directory)
        => Directory.Exists(directory) ? Directory.GetFiles(directory).Select(Path.GetFileName).ToList() : new List<string>();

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
        lock (Json)
        {
            journal?.WriteLine(line);
            Console.WriteLine(line);
        }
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
}
