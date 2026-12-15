using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using Siemens.Engineering;

// Records how TIA Portal V21.1 Openness treats projects older than V21 (IMPROVEMENT_LOG, "Pre-V21
// projects"). Standalone: references neither the MCP host nor the worker. It copies the --fixture project
// folder into a fresh --scratch directory twice and, each copy in its own Portal without a user interface:
//
//   A (upgrade, save): Open(file) -> OpenWithUpgrade(file) -> Save(ProjectSaveMode.None) -> Close()
//                      -> Open(upgraded file) -> Close()
//   B (upgrade only):  OpenWithUpgrade(file) -> Close() without saving -> Open(upgraded file) -> Close()
//   C (destination holds an earlier upgrade): OpenWithUpgrade -> Close() -> OpenWithUpgrade again
//   D (destination holds an unrelated file):  create <folder>_V21_1\marker.txt -> OpenWithUpgrade
//
// --cases picks the cases (default AB).
// Each native call is journaled separately from the file-system postcondition: a snapshot of the copy's
// case directory (file count, bytes, fingerprint of relative path, size and write time) after every step,
// with the added, removed and changed paths. Long steps run under a watchdog that ends the probe. Journal
// strings replace the scratch path, the case directory and the project's own name with placeholders; device,
// block and other object names are never read.
internal static class Program
{
    private const string ApiPath = @"C:\Program Files\Siemens\Automation\Portal V21.1\PublicAPI\V21.1\net48";
    private static readonly JavaScriptSerializer Json = new JavaScriptSerializer { MaxJsonLength = int.MaxValue, RecursionLimit = 256 };
    private static readonly object JournalLock = new object();
    private static StreamWriter journal;
    private static string summaryPath;
    private static readonly Dictionary<string, object> Summary = new Dictionary<string, object>(StringComparer.Ordinal);
    private static readonly List<KeyValuePair<string, string>> Replacements = new List<KeyValuePair<string, string>>();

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
        var cases = "AB";
        var upgradeMinutes = 60;
        for (var i = 0; i + 1 < args.Length; i++)
        {
            if (args[i] == "--fixture") fixture = Path.GetFullPath(args[++i]);
            else if (args[i] == "--scratch") scratch = Path.GetFullPath(args[++i]);
            else if (args[i] == "--output") output = Path.GetFullPath(args[++i]);
            else if (args[i] == "--cases") cases = args[++i].ToUpperInvariant();
            else if (args[i] == "--upgrade-minutes") upgradeMinutes = int.Parse(args[++i], CultureInfo.InvariantCulture);
        }
        if (fixture == null || scratch == null || output == null || !Directory.Exists(fixture))
        {
            Console.Error.WriteLine("Usage: PreV21UpgradeProbe --fixture <project folder> --scratch <empty dir> --output <empty dir> [--cases AB] [--upgrade-minutes 60]");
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
        var engineeringFiles = Directory.GetFiles(fixture, "*.ap*", SearchOption.TopDirectoryOnly);
        if (engineeringFiles.Length != 1)
        {
            Console.Error.WriteLine($"Expected exactly one project file in the fixture folder; found {engineeringFiles.Length}.");
            return 2;
        }

        var folderName = Path.GetFileName(fixture.TrimEnd('\\'));
        var fileName = Path.GetFileName(engineeringFiles[0]);
        var projectName = Path.GetFileNameWithoutExtension(fileName);
        Replacements.Add(new KeyValuePair<string, string>(scratch, "<scratch>"));
        Replacements.Add(new KeyValuePair<string, string>(fixture, "<fixture>"));
        Replacements.Add(new KeyValuePair<string, string>(folderName, "<folder>"));
        Replacements.Add(new KeyValuePair<string, string>(projectName, "<project>"));
        Replacements.Sort((a, b) => b.Key.Length.CompareTo(a.Key.Length));

        summaryPath = Path.Combine(output, "summary.json");
        using (journal = new StreamWriter(new FileStream(Path.Combine(output, "journal.jsonl"), FileMode.CreateNew), new UTF8Encoding(false)) { AutoFlush = true })
        {
            try
            {
                Summary["sourceExtension"] = Path.GetExtension(fileName);
                Summary["source"] = Snapshot(fixture).Item1;
                foreach (var caseId in cases.Select(c => c.ToString()))
                {
                    if (caseId == "A") RunCase("A-upgrade-save", fixture, scratch, folderName, fileName, upgradeMinutes, save: true, openFirst: true);
                    else if (caseId == "B") RunCase("B-upgrade-close", fixture, scratch, folderName, fileName, upgradeMinutes, save: false, openFirst: false);
                    else if (caseId == "C") RunTargetExists("C-target-holds-upgrade", fixture, scratch, folderName, fileName, upgradeMinutes, foreign: false);
                    else if (caseId == "D") RunTargetExists("D-target-holds-foreign", fixture, scratch, folderName, fileName, upgradeMinutes, foreign: true);
                }
                Summary["sourceAfter"] = Snapshot(fixture).Item1;
                return 0;
            }
            catch (Exception error) { Emit("fatal", "fatal", false, null, error); return 1; }
            finally { WriteSummary(); }
        }
    }

    private static void RunCase(string caseId, string fixture, string scratch, string folderName, string fileName, int upgradeMinutes, bool save, bool openFirst)
    {
        var caseDir = Path.Combine(scratch, caseId);
        var projectDir = Path.Combine(caseDir, folderName);
        var copyWatch = Stopwatch.StartNew();
        CopyFolder(fixture, projectDir);
        Emit(caseId, "copy fixture into the case directory", true, D("elapsedMs", copyWatch.ElapsedMilliseconds), null);
        var file = new FileInfo(Path.Combine(projectDir, fileName));
        var steps = new List<object>();
        Summary[caseId] = steps;

        var state = Snapshot(caseDir);
        var portal = Timed(caseId, "start own V21.1 Portal WithoutUserInterface", 15, () => new TiaPortal(TiaPortalMode.WithoutUserInterface));
        if (portal == null) return;
        try
        {
            if (openFirst)
            {
                var opened = Timed(caseId, "Projects.Open(source file)", upgradeMinutes, () => portal.Projects.Open(file));
                state = Record(caseId, steps, "open", opened != null, opened == null ? null : Describe(portal, opened), caseDir, state);
                if (opened != null)
                {
                    Timed(caseId, "Close() after unexpected Open success", 15, () => { opened.Close(); return "closed"; });
                    return;
                }
            }

            var project = Timed(caseId, "Projects.OpenWithUpgrade(source file)", upgradeMinutes, () => portal.Projects.OpenWithUpgrade(file));
            state = Record(caseId, steps, "openWithUpgrade", project != null, project == null ? null : Describe(portal, project), caseDir, state);
            if (project == null) return;

            if (save)
            {
                var saved = Timed(caseId, "Save(ProjectSaveMode.None)", upgradeMinutes, () => { project.Save(ProjectSaveMode.None); return "saved"; });
                state = Record(caseId, steps, "save", saved != null, Describe(portal, project), caseDir, state);
            }

            var upgradedPath = Safe(() => project.Path.FullName) as string;
            var closed = Timed(caseId, "Close()", 15, () => { project.Close(); return "closed"; });
            state = Record(caseId, steps, "close", closed != null, D("portalProjects", Safe(() => portal.Projects.Count)), caseDir, state);

            var candidates = EngineeringFiles(caseDir);
            steps.Add(D("step", "engineeringFilesAfterClose", "files", candidates.Select(c => D(
                "path", Sanitize(c.FullName), "extension", c.Extension, "bytes", c.Length,
                "isReportedProjectPath", upgradedPath != null && string.Equals(c.FullName, upgradedPath, StringComparison.OrdinalIgnoreCase))).ToList()));

            if (upgradedPath != null && File.Exists(upgradedPath))
            {
                var reopened = Timed(caseId, "Projects.Open(upgraded file)", upgradeMinutes, () => portal.Projects.Open(new FileInfo(upgradedPath)));
                state = Record(caseId, steps, "reopenUpgraded", reopened != null, reopened == null ? null : Describe(portal, reopened), caseDir, state);
                if (reopened != null)
                {
                    var closedAgain = Timed(caseId, "Close() reopened upgraded project", 15, () => { reopened.Close(); return "closed"; });
                    Record(caseId, steps, "closeReopened", closedAgain != null, null, caseDir, state);
                }
            }
            else
            {
                steps.Add(D("step", "reopenUpgraded", "skipped", "the project path reported before Close() does not exist after Close()"));
            }
        }
        finally
        {
            Timed(caseId, "dispose own Portal", 5, () => { portal.Dispose(); return "disposed"; });
        }
    }

    // The upgrade's destination folder already exists. C: it holds the result of an earlier upgrade of the same
    // source (upgrade, close without saving, upgrade again). D: it holds only an unrelated marker file.
    private static void RunTargetExists(string caseId, string fixture, string scratch, string folderName, string fileName, int upgradeMinutes, bool foreign)
    {
        var caseDir = Path.Combine(scratch, caseId);
        var projectDir = Path.Combine(caseDir, folderName);
        CopyFolder(fixture, projectDir);
        var file = new FileInfo(Path.Combine(projectDir, fileName));
        var target = Path.Combine(caseDir, folderName + "_V21_1");
        var marker = Path.Combine(target, "marker.txt");
        var steps = new List<object>();
        Summary[caseId] = steps;
        if (foreign)
        {
            Directory.CreateDirectory(target);
            File.WriteAllText(marker, "unrelated content", new UTF8Encoding(false));
        }
        Emit(caseId, "prepare case directory", true, D("targetExists", Directory.Exists(target), "foreignMarker", foreign), null);

        var state = Snapshot(caseDir);
        var portal = Timed(caseId, "start own V21.1 Portal WithoutUserInterface", 15, () => new TiaPortal(TiaPortalMode.WithoutUserInterface));
        if (portal == null) return;
        try
        {
            if (!foreign)
            {
                var first = Timed(caseId, "Projects.OpenWithUpgrade(source file) first", upgradeMinutes, () => portal.Projects.OpenWithUpgrade(file));
                state = Record(caseId, steps, "firstUpgrade", first != null, first == null ? null : Describe(portal, first), caseDir, state);
                if (first == null) return;
                var closedFirst = Timed(caseId, "Close() first upgrade", 15, () => { first.Close(); return "closed"; });
                state = Record(caseId, steps, "closeFirst", closedFirst != null, null, caseDir, state);
            }

            var project = Timed(caseId, "Projects.OpenWithUpgrade(source file) with existing destination", upgradeMinutes, () => portal.Projects.OpenWithUpgrade(file));
            state = Record(caseId, steps, "upgradeWithExistingDestination", project != null, project == null ? null : Describe(portal, project), caseDir, state);
            steps.Add(D("step", "destinationState",
                "markerExists", File.Exists(marker),
                "markerUnchanged", File.Exists(marker) && File.ReadAllText(marker) == "unrelated content",
                "engineeringFiles", EngineeringFiles(caseDir).Select(c => D("path", Sanitize(c.FullName), "bytes", c.Length)).ToList(),
                "topEntries", Directory.GetFileSystemEntries(caseDir).Select(e => Sanitize(Path.GetFileName(e))).OrderBy(e => e, StringComparer.OrdinalIgnoreCase).ToList()));
            if (project != null)
            {
                var closed = Timed(caseId, "Close()", 15, () => { project.Close(); return "closed"; });
                Record(caseId, steps, "close", closed != null, null, caseDir, state);
            }
        }
        finally
        {
            Timed(caseId, "dispose own Portal", 5, () => { portal.Dispose(); return "disposed"; });
        }
    }

    private static Tuple<Dictionary<string, object>, Dictionary<string, Tuple<long, long>>> Record(
        string caseId, List<object> steps, string step, bool nativeOk, Dictionary<string, object> project, string caseDir,
        Tuple<Dictionary<string, object>, Dictionary<string, Tuple<long, long>>> before)
    {
        var after = Snapshot(caseDir);
        var diff = Diff(before.Item2, after.Item2);
        var entry = D("step", step, "nativeOk", nativeOk, "project", project, "snapshot", after.Item1, "diff", diff);
        steps.Add(entry);
        Emit(caseId, step + " postcondition", true, entry, null);
        return after;
    }

    private static Dictionary<string, object> Describe(TiaPortal portal, Project project) => D(
        "path", Safe(() => Sanitize(project.Path.FullName)),
        "extension", Safe(() => project.Path.Extension),
        "name", Safe(() => Sanitize(project.Name)),
        "version", Safe(() => project.Version?.ToString()),
        "isModified", Safe(() => project.IsModified),
        "deviceCount", Safe(() => project.Devices.Count),
        "portalProjects", Safe(() => portal.Projects.Count));

    private static List<FileInfo> EngineeringFiles(string root) =>
        Directory.GetFiles(root, "*.ap*", SearchOption.AllDirectories)
            .Concat(Directory.GetFiles(root, "*.als*", SearchOption.AllDirectories))
            .Where(f => Path.GetDirectoryName(f).Length - root.Length < 200 && f.Substring(root.Length).Count(c => c == '\\') <= 3)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Select(f => new FileInfo(f)).ToList();

    private static Tuple<Dictionary<string, object>, Dictionary<string, Tuple<long, long>>> Snapshot(string root)
    {
        var files = new Dictionary<string, Tuple<long, long>>(StringComparer.OrdinalIgnoreCase);
        var text = new StringBuilder();
        long bytes = 0;
        foreach (var path in Directory.GetFiles(root, "*", SearchOption.AllDirectories).OrderBy(p => p, StringComparer.OrdinalIgnoreCase))
        {
            var info = new FileInfo(path);
            var relative = path.Substring(root.Length);
            files[relative] = Tuple.Create(info.Length, info.LastWriteTimeUtc.Ticks);
            bytes += info.Length;
            text.Append(relative).Append('|').Append(info.Length).Append('|').Append(info.LastWriteTimeUtc.Ticks).Append('\n');
        }
        string fingerprint;
        using (var sha = SHA256.Create())
            fingerprint = BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(text.ToString()))).Replace("-", "").Substring(0, 16);
        var top = Directory.GetFileSystemEntries(root)
            .Select(e => Sanitize(Path.GetFileName(e)) + (Directory.Exists(e) ? "\\" : ""))
            .OrderBy(e => e, StringComparer.OrdinalIgnoreCase).ToList();
        return Tuple.Create(D("files", files.Count, "bytes", bytes, "fingerprint", fingerprint, "top", top), files);
    }

    private static Dictionary<string, object> Diff(Dictionary<string, Tuple<long, long>> before, Dictionary<string, Tuple<long, long>> after)
    {
        var added = after.Keys.Where(k => !before.ContainsKey(k)).OrderBy(k => k, StringComparer.OrdinalIgnoreCase).ToList();
        var removed = before.Keys.Where(k => !after.ContainsKey(k)).OrderBy(k => k, StringComparer.OrdinalIgnoreCase).ToList();
        var changed = after.Keys.Where(k => before.ContainsKey(k) && !before[k].Equals(after[k])).OrderBy(k => k, StringComparer.OrdinalIgnoreCase).ToList();
        return D(
            "added", added.Count, "removed", removed.Count, "changed", changed.Count,
            "addedDirectories", Directories(added), "removedDirectories", Directories(removed), "changedDirectories", Directories(changed),
            "addedEngineeringFiles", added.Where(IsEngineering).Select(Sanitize).ToList(),
            "removedEngineeringFiles", removed.Where(IsEngineering).Select(Sanitize).ToList(),
            "changedEngineeringFiles", changed.Where(IsEngineering).Select(Sanitize).ToList());
    }

    // Groups paths by their first two directory levels, so the diff names the folders without listing every file.
    private static Dictionary<string, object> Directories(List<string> paths) =>
        paths.GroupBy(p => Sanitize(string.Join("\\", p.TrimStart('\\').Split('\\').Reverse().Skip(1).Reverse().Take(2))), StringComparer.OrdinalIgnoreCase)
            .OrderBy(g => g.Key, StringComparer.OrdinalIgnoreCase)
            .Take(40)
            .ToDictionary(g => g.Key == "" ? "." : g.Key, g => (object)g.Count(), StringComparer.Ordinal);

    private static bool IsEngineering(string path)
    {
        var extension = Path.GetExtension(path);
        return extension.StartsWith(".ap", StringComparison.OrdinalIgnoreCase) && path.Count(c => c == '\\') <= 3
            || extension.StartsWith(".als", StringComparison.OrdinalIgnoreCase);
    }

    private static string Sanitize(string value)
    {
        if (value == null) return null;
        foreach (var pair in Replacements)
            value = value.Replace(pair.Key, pair.Value);
        return value;
    }

    private static void CopyFolder(string source, string target)
    {
        Directory.CreateDirectory(target);
        foreach (var dir in Directory.GetDirectories(source, "*", SearchOption.AllDirectories))
            Directory.CreateDirectory(target + dir.Substring(source.Length));
        foreach (var file in Directory.GetFiles(source, "*", SearchOption.AllDirectories))
        {
            var destination = target + file.Substring(source.Length);
            File.Copy(file, destination);
            File.SetLastWriteTimeUtc(destination, File.GetLastWriteTimeUtc(file));
        }
    }

    private static T Timed<T>(string caseId, string step, int minutes, Func<T> action) where T : class
    {
        using (new Timer(_ =>
        {
            Emit(caseId, step + " (watchdog)", false, D("timeoutMinutes", minutes), null);
            WriteSummary();
            Environment.Exit(3);
        }, null, TimeSpan.FromMinutes(minutes), Timeout.InfiniteTimeSpan))
        {
            var watch = Stopwatch.StartNew();
            try
            {
                var value = action();
                Emit(caseId, step, true, value as string ?? value?.GetType().FullName, null, watch.ElapsedMilliseconds);
                return value;
            }
            catch (Exception error)
            {
                Emit(caseId, step, false, null, error, watch.ElapsedMilliseconds);
                return null;
            }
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
        lock (JournalLock)
        {
            journal?.WriteLine(line);
            Console.WriteLine(line);
        }
    }

    private static void WriteSummary()
    {
        lock (JournalLock)
            File.WriteAllText(summaryPath, Json.Serialize(Summary), new UTF8Encoding(false));
    }

    private static Dictionary<string, object> Error(Exception error)
    {
        var chain = new List<object>();
        for (var inner = error.InnerException; inner != null && chain.Count < 8; inner = inner.InnerException)
            chain.Add(D("type", inner.GetType().FullName, "message", Sanitize(inner.Message)));
        return D("type", error.GetType().FullName, "message", Sanitize(error.Message), "inner", chain);
    }

    private static Dictionary<string, object> D(params object[] values)
    {
        var result = new Dictionary<string, object>(StringComparer.Ordinal);
        for (var i = 0; i < values.Length; i += 2) result[(string)values[i]] = values[i + 1];
        return result;
    }
}
