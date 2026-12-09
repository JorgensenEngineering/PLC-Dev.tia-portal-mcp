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
using Siemens.Engineering.SW.Units;

// M3.0 software-unit probes (plan in commit 68f136f2; kept evidence in
// docs/superpowers/acceptance/reports/inputs/2026-12-09-software-units-probe). Standalone: no MCP
// host or worker. Starts its own Portal without a user interface and works only inside an empty
// --scratch directory. Native returns/exceptions are journaled separately from postconditions.
internal static class Program
{
    private const string ApiPath = @"C:\Program Files\Siemens\Automation\Portal V21.1\PublicAPI\V21.1\net48";
    private static readonly JavaScriptSerializer Json = new JavaScriptSerializer { MaxJsonLength = int.MaxValue, RecursionLimit = 256 };
    private static StreamWriter journal;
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
        for (var i = 0; i + 1 < args.Length; i++)
        {
            if (args[i] == "--scratch") scratch = Path.GetFullPath(args[++i]);
            else if (args[i] == "--output") output = Path.GetFullPath(args[++i]);
        }
        if (scratch == null || output == null)
        {
            Console.Error.WriteLine("Usage: SoftwareUnitsProbe --scratch <empty dir> --output <empty dir>");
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
            try { return Run(scratch); }
            catch (Exception error) { Emit("fatal", "fatal", false, null, error); return 1; }
            finally { File.WriteAllText(Path.Combine(output, "summary.json"), Json.Serialize(Summary), new UTF8Encoding(false)); }
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int Run(string scratch)
    {
        Step("U0-environment", "identity and enums", () => D(
            "base", typeof(TiaPortal).Assembly.FullName,
            "step7", typeof(PlcSoftware).Assembly.FullName,
            "unitRelationType", Enum.GetValues(typeof(UnitRelationType)).Cast<object>().Select(v => (object)D("name", v.ToString(), "value", Convert.ToInt32(v))).ToList(),
            "unitAccessType", Enum.GetValues(typeof(UnitAccessType)).Cast<object>().Select(v => (object)D("name", v.ToString(), "value", Convert.ToInt32(v))).ToList()));

        var portal = Step("U0-environment", "start own Portal WithoutUserInterface", () => new TiaPortal(TiaPortalMode.WithoutUserInterface), critical: true);
        try
        {
            var project = Step("U0-environment", "Projects.Create", () =>
                portal.Projects.Create(new DirectoryInfo(Directory.CreateDirectory(Path.Combine(scratch, "projects")).FullName), "UnitsProbe"), critical: true);
            var plc = CreatePlc(portal, project);
            if (plc == null) return 1;
            var provider = Step("U1-inventory", "GetService<PlcUnitProvider>", () => plc.GetService<PlcUnitProvider>(), critical: true);
            var group = provider.UnitGroup;
            Summary["inventoryInitial"] = Step("U1-inventory", "initial units and safety units", () => Inventory(group));

            // Fixture: a global DB at the PLC root as a NonUnitDB relation target.
            Step("U1-inventory", "fixture: root GlobalDB RootDb", () =>
                Import(plc.BlockGroup.Blocks, Path.Combine(scratch, "RootDb.xml"), GlobalDbXml("RootDb")));

            // Probe 2: create and rename.
            var unitA = Step("U2-create", "Units.Create UnitA", () => group.Units.Create("UnitA"));
            var unitB = Step("U2-create", "Units.Create UnitB", () => group.Units.Create("UnitB"));
            Summary["rename"] = Step("U2-create", "rename UnitA -> UnitA2", () =>
            {
                unitA.Name = "UnitA2";
                return (object)D("readBack", unitA.Name, "findOld", group.Units.Find("UnitA") != null, "findNew", group.Units.Find("UnitA2") != null);
            });

            // Probe 3: setters on a standard unit.
            Summary["settersStandard"] = Setters(unitA, "standard");

            // Probe 4: relations.
            Summary["relations"] = Relations(unitA);

            // Probe 5: safety unit creation through the generic composition.
            Summary["safetyCreate"] = Step("U5-safety", "IEngineeringComposition.Create(PlcSafetyUnit)", () =>
            {
                var composition = group.SafetyUnits as IEngineeringComposition;
                if (composition == null) return (object)"SafetyUnits is not an IEngineeringComposition";
                var created = composition.Create(typeof(PlcSafetyUnit), new[] { new KeyValuePair<string, object>("Name", "ProbeSafetyUnit") });
                return D("returnedType", created?.GetType().FullName);
            });
            Summary["inventoryAfterSafetyCreate"] = Step("U5-safety", "units and safety units", () => Inventory(group));
            var safety = Step("U5-safety", "first safety unit", () => group.SafetyUnits.FirstOrDefault());
            if (safety != null)
            {
                Summary["settersSafety"] = Setters(safety, "safety");
                Summary["relationsSafety"] = Step("U5-safety", "safety Relations.Create SoftwareUnit -> UnitB", () =>
                {
                    var relation = safety.Relations.Create("UnitB", UnitRelationType.SoftwareUnit);
                    var result = D("relatedObject", relation.RelatedObject, "relationType", relation.RelationType.ToString(), "count", safety.Relations.Count);
                    relation.Delete();
                    result["countAfterDelete"] = safety.Relations.Count;
                    return (object)result;
                });
                Summary["safetyDeleteRoute"] = Step("U5-safety", "generic delete on safety unit", () =>
                {
                    var deletable = safety as IEngineeringObject;
                    var infos = deletable?.GetInvocationInfos()?.Select(i => (object)i.Name).ToList();
                    return (object)D("invocations", infos);
                });
            }

            // Probe 6: name uniqueness.
            Summary["duplicateStandard"] = Step("U6-names", "Units.Create duplicate UnitB", () => (object)D("createdName", group.Units.Create("UnitB").Name));
            if (safety != null)
                Summary["standardWithSafetyName"] = Step("U6-names", "Units.Create with the safety unit's name", () => (object)D("createdName", group.Units.Create(safety.Name).Name));

            // Probe 7: content in a unit.
            Summary["unitContent"] = UnitContent(unitB, scratch);

            // Probe 8: compile a unit.
            Summary["compileUnit"] = Step("U8-compile", "GetService<ICompilable> on UnitB", () =>
            {
                var compilable = (unitB as IEngineeringServiceProvider)?.GetService<ICompilable>();
                if (compilable == null) return (object)D("compilable", false);
                var result = compilable.Compile();
                return D("compilable", true, "state", result.State.ToString(), "errors", result.ErrorCount, "warnings", result.WarningCount);
            });
            if (safety != null)
                Summary["compileSafetyUnit"] = Step("U8-compile", "GetService<ICompilable> on safety unit", () =>
                    (object)D("compilable", (safety as IEngineeringServiceProvider)?.GetService<ICompilable>() != null));

            // Probe 9: delete with content and an incoming relation.
            Step("U9-delete", "fixture: UnitA2 relation SoftwareUnit -> UnitB", () => unitA.Relations.Create("UnitB", UnitRelationType.SoftwareUnit));
            Summary["deleteWithContent"] = Step("U9-delete", "UnitB.Delete with content and incoming relation", () =>
            {
                unitB.Delete();
                return (object)D("unitBFound", group.Units.Find("UnitB") != null,
                    "incomingRelationRemains", unitA.Relations.Find("UnitB") != null,
                    "unitA2Relations", unitA.Relations.Select(r => (object)D("relatedObject", r.RelatedObject, "type", r.RelationType.ToString())).ToList());
            });
            Summary["inventoryFinal"] = Step("U9-delete", "final units and safety units", () => Inventory(group));

            Step("U9-cleanup", "close project without saving", () => { project.Close(); return (object)null; });
        }
        finally
        {
            Step("U9-cleanup", "dispose own Portal", () => { portal.Dispose(); return (object)null; });
        }
        return 0;
    }

    private static object Inventory(PlcUnitSystemGroup group) => D(
        "groupName", Safe(() => group.Name),
        "units", group.Units.Select(u => (object)u.Name).ToList(),
        "safetyUnits", group.SafetyUnits.Select(u => (object)u.Name).ToList());

    private static object Setters(PlcUnitBase unit, string kind)
    {
        var result = new Dictionary<string, object>(StringComparer.Ordinal) { ["kind"] = kind, ["name"] = Safe(() => unit.Name) };
        result["author"] = Step("U3-setters", $"{kind}: Author set", () => { unit.Author = "ProbeAuthor"; return (object)unit.Author; });
        result["namespacePreset"] = Step("U3-setters", $"{kind}: NamespacePreset set", () => { unit.NamespacePreset = "Probe.Ns"; return (object)unit.NamespacePreset; });
        result["comment"] = Step("U3-setters", $"{kind}: Comment first item set", () =>
        {
            var items = unit.Comment.Items.ToList();
            if (items.Count == 0) return (object)D("items", 0);
            items[0].Text = "Probe comment";
            return D("items", items.Count, "culture", items[0].Language.Culture.Name, "readBack", unit.Comment.Items.First().Text);
        });
        result["rename"] = Step("U3-setters", $"{kind}: Name set", () =>
        {
            var original = unit.Name;
            unit.Name = original + "R";
            var renamed = unit.Name;
            unit.Name = original;
            return (object)D("renamedReadBack", renamed, "restoredReadBack", unit.Name);
        });
        return result;
    }

    private static object Relations(PlcUnit unit)
    {
        var result = new Dictionary<string, object>(StringComparer.Ordinal);
        result["createUnit"] = Step("U4-relations", "Relations.Create SoftwareUnit -> UnitB", () =>
        {
            var relation = unit.Relations.Create("UnitB", UnitRelationType.SoftwareUnit);
            return (object)D("relatedObject", relation.RelatedObject, "type", relation.RelationType.ToString());
        });
        result["createRootDb"] = Step("U4-relations", "Relations.Create NonUnitDB -> RootDb", () =>
        {
            var relation = unit.Relations.Create("RootDb", UnitRelationType.NonUnitDB);
            return (object)D("relatedObject", relation.RelatedObject, "type", relation.RelationType.ToString());
        });
        result["createMissing"] = Step("U4-relations", "Relations.Create SoftwareUnit -> MissingUnit", () =>
            (object)D("relatedObject", unit.Relations.Create("MissingUnit", UnitRelationType.SoftwareUnit).RelatedObject));
        result["duplicate"] = Step("U4-relations", "Relations.Create duplicate SoftwareUnit -> UnitB", () =>
            (object)D("relatedObject", unit.Relations.Create("UnitB", UnitRelationType.SoftwareUnit).RelatedObject));
        result["find"] = Step("U4-relations", "Relations.Find UnitB", () => (object)D("found", unit.Relations.Find("UnitB") != null));
        result["setRelatedObject"] = Step("U4-relations", "RelatedObject set RootDb -> RootDbRenamed", () =>
        {
            var relation = unit.Relations.Find("RootDb");
            relation.RelatedObject = "RootDbRenamed";
            return (object)D("readBack", relation.RelatedObject);
        });
        result["delete"] = Step("U4-relations", "delete all relations", () =>
        {
            foreach (var relation in unit.Relations.ToList()) relation.Delete();
            return (object)D("countAfter", unit.Relations.Count);
        });
        return result;
    }

    private static object UnitContent(PlcUnit unit, string scratch)
    {
        var result = new Dictionary<string, object>(StringComparer.Ordinal);
        result["tagTable"] = Step("U7-content", "unit TagTables.Create UnitTable + tag", () =>
        {
            var table = unit.TagTableGroup.TagTables.Create("UnitTable");
            table.Tags.Create("UnitTag", "Bool", "%M20.0");
            return (object)D("tables", unit.TagTableGroup.TagTables.Select(t => (object)t.Name).ToList(), "tags", table.Tags.Count);
        });
        result["rootTableSameName"] = Step("U7-content", "root TagTables.Create UnitTable (same name as unit table)", () =>
        {
            var plc = (PlcSoftware)FindParentSoftware(unit);
            return (object)D("created", plc.TagTableGroup.TagTables.Create("UnitTable").Name);
        });
        result["importFc"] = Step("U7-content", "unit Blocks.Import FC", () => Import(unit.BlockGroup.Blocks, Path.Combine(scratch, "UnitFc.xml"), FcXml("UnitFc")));
        result["blockAttributes"] = Step("U7-content", "unit FC attributes (access, namespace, unit)", () =>
        {
            var block = unit.BlockGroup.Blocks.Find("UnitFc");
            var names = block.GetAttributeInfos().Select(i => i.Name)
                .Where(n => n.IndexOf("Access", StringComparison.OrdinalIgnoreCase) >= 0 || n.IndexOf("Namespace", StringComparison.OrdinalIgnoreCase) >= 0 || n.IndexOf("Unit", StringComparison.OrdinalIgnoreCase) >= 0)
                .ToList();
            return (object)D("namespaceProperty", Safe(() => block.Namespace),
                "attributes", names.Select(n => (object)D("name", n, "value", Safe(() => block.GetAttribute(n)?.ToString()))).ToList());
        });
        return result;
    }

    private static object FindParentSoftware(IEngineeringObject start)
    {
        for (var node = start; node != null; node = node.Parent)
            if (node is PlcSoftware software) return software;
        return null;
    }

    private static PlcSoftware CreatePlc(TiaPortal portal, Project project)
    {
        foreach (var article in new[] { "6ES7 513-1FL02-0AB0", "6ES7 516-3FN02-0AB0", "6ES7 515-2FM02-0AB0" })
        {
            var entries = Step("U0-environment", $"HardwareCatalog.Find {article}", () =>
                portal.HardwareCatalog.Find(article).Cast<CatalogEntry>()
                    .Where(e => (e.TypeIdentifier ?? string.Empty).StartsWith("OrderNumber:", StringComparison.Ordinal))
                    .Select(e => e.TypeIdentifier).ToList());
            if (entries == null || entries.Count == 0) continue;
            var typeIdentifier = entries.OrderByDescending(VersionKey).First();
            var device = Step("U0-environment", $"Devices.CreateWithItem {typeIdentifier}", () => project.Devices.CreateWithItem(typeIdentifier, "PLC_F", "PLC_F"));
            if (device == null) continue;
            var software = Step("U0-environment", "find PlcSoftware", () => FindPlcSoftware(device.DeviceItems));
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

    private static object Import(PlcBlockComposition blocks, string file, string xml)
    {
        File.WriteAllText(file, xml, new UTF8Encoding(false));
        return blocks.Import(new FileInfo(file), ImportOptions.None).Select(b => (object)b.Name).ToList();
    }

    private static string GlobalDbXml(string name) => $@"<?xml version=""1.0"" encoding=""utf-8""?>
<Document>
  <Engineering version=""V21"" />
  <SW.Blocks.GlobalDB ID=""0"">
    <AttributeList>
      <AutoNumber>true</AutoNumber>
      <Interface><Sections xmlns=""http://www.siemens.com/automation/Openness/SW/Interface/v5""><Section Name=""Static"" /></Sections></Interface>
      <Name>{name}</Name>
      <Namespace></Namespace>
      <ProgrammingLanguage>DB</ProgrammingLanguage>
    </AttributeList>
    <ObjectList>
      <MultilingualText ID=""1"" CompositionName=""Comment"" />
      <MultilingualText ID=""2"" CompositionName=""Title"" />
    </ObjectList>
  </SW.Blocks.GlobalDB>
</Document>";

    private static string FcXml(string name) => $@"<?xml version=""1.0"" encoding=""utf-8""?>
<Document>
  <Engineering version=""V21"" />
  <SW.Blocks.FC ID=""0"">
    <AttributeList>
      <AutoNumber>true</AutoNumber>
      <HeaderAuthor></HeaderAuthor>
      <HeaderFamily></HeaderFamily>
      <HeaderName></HeaderName>
      <HeaderVersion>0.1</HeaderVersion>
      <Interface><Sections xmlns=""http://www.siemens.com/automation/Openness/SW/Interface/v5""><Section Name=""Input"" /><Section Name=""Output"" /><Section Name=""InOut"" /><Section Name=""Temp"" /><Section Name=""Return""><Member Name=""Ret_Val"" Datatype=""Void"" /></Section></Sections></Interface>
      <Name>{name}</Name>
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

    private static T Step<T>(string caseId, string step, Func<T> action, bool critical = false)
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
            return default(T);
        }
    }

    private static object Safe(Func<object> read)
    {
        try { return read(); }
        catch (Exception error) { return D("unreadable", Error(error)); }
    }

    private static void Emit(string caseId, string step, bool ok, object value, Exception error, long elapsedMs = 0)
    {
        var entry = D("utc", DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture), "case", caseId, "step", step, "nativeOk", ok, "elapsedMs", elapsedMs);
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

    private static string VersionKey(string typeIdentifier)
    {
        var version = typeIdentifier.Substring(typeIdentifier.LastIndexOf('/') + 1).TrimStart('V', 'v');
        return string.Join(".", version.Split('.').Select(part => part.PadLeft(4, '0')));
    }
}
