using Siemens.Engineering;
using Siemens.Engineering.SW.Units;
using TiaMcpServer.Contracts.Paths;
using TiaMcpServer.Contracts.Plc;
using TiaMcpServer.Contracts.Worker;
using TiaMcpServer.OpennessWorker.Worker;

namespace TiaMcpServer.OpennessWorker.Openness.Plc;

/// <summary>
/// plc_write software-unit management: create, update and delete units, create and delete unit
/// relations. Each call resolves its PLC and unit immediately before the native call, through
/// <see cref="SoftwareUnitLocator"/>, and leaves acceptance to Portal. The safety unit takes updates
/// and relations; V21.1 Openness has no create or delete for it, which is reported as
/// <c>target_kind_unsupported</c> before any native call. A failure after a native create leaves the
/// created object in place, as for tags and user constants.
/// </summary>
public static class SoftwareUnitWriter
{
    public static SoftwareUnitMutationResultInfo CreateUnit(
        ProjectBase project,
        string? plcName,
        string unitName,
        string? author,
        string? namespacePreset,
        IReadOnlyList<SoftwareUnitTextInfo>? comment
    )
    {
        RequireName(unitName, "UnitName");
        var found = PlcSoftwareLocator.FindUnique(project, plcName);
        var provider =
            found.Software.GetService<PlcUnitProvider>()
            ?? throw new WorkerOperationException(
                WorkerFailureCategories.TargetKindUnsupported,
                $"PLC software '{found.Software.Name}' does not expose software units."
            );
        RequireProjectCultures(project, comment);

        PlcWriteExecutionScope.MarkPossible();
        var unit = provider.UnitGroup.Units.Create(unitName);
        var actualName = unit.Name;
        Capture(found, PlcNameRules.SoftwareUnit, null, actualName);
        var applied = new List<string>();
        SetProperties(
            unit,
            author,
            namespacePreset,
            ResolveComment(unit, actualName, comment),
            applied
        );
        return Result(
            "create_software_unit",
            project,
            found,
            actualName,
            SoftwareUnitKinds.Standard,
            null,
            null,
            applied
        );
    }

    public static SoftwareUnitMutationResultInfo UpdateUnit(
        ProjectBase project,
        string? plcName,
        string unitName,
        string? newName,
        string? author,
        string? namespacePreset,
        IReadOnlyList<SoftwareUnitTextInfo>? comment
    )
    {
        RequireName(unitName, "UnitName");
        var found = PlcSoftwareLocator.FindUnique(project, plcName);
        var entry = SoftwareUnitLocator.Find(found.Software, unitName);
        var unit = entry.Unit;
        var actualName = unit.Name;
        // Every comment culture is resolved before the first setter, so a missing culture changes nothing.
        var items = ResolveComment(unit, actualName, comment);
        Capture(found, PlcNameRules.SoftwareUnit, null, actualName);
        var applied = new List<string>();

        // A colliding native rename can return without changing Name. Check it before other setters.
        if (!string.IsNullOrWhiteSpace(newName))
        {
            PlcWriteExecutionScope.MarkPossible();
            PlcWriteExecutionScope.ClearTarget();
            unit.Name = newName!;
            actualName = unit.Name;
            Capture(found, PlcNameRules.SoftwareUnit, null, actualName);
            if (!string.Equals(actualName, newName, StringComparison.Ordinal))
            {
                throw new WorkerOperationException(
                    WorkerFailureCategories.PostconditionFailed,
                    $"update_software_unit: Portal did not rename software unit '{unitName}' to '{newName}'; the unit is still named '{actualName}'. "
                        + "Another unit may already hold that name. No other property was changed."
                );
            }

            applied.Add("name");
        }

        SetProperties(unit, author, namespacePreset, items, applied);
        return Result(
            "update_software_unit",
            project,
            found,
            actualName,
            entry.Kind,
            null,
            null,
            applied
        );
    }

    public static SoftwareUnitMutationResultInfo DeleteUnit(
        ProjectBase project,
        string? plcName,
        string unitName
    )
    {
        RequireName(unitName, "UnitName");
        var found = PlcSoftwareLocator.FindUnique(project, plcName);
        var entry = SoftwareUnitLocator.Find(found.Software, unitName);
        var actualName = entry.Unit.Name;
        if (entry.Unit is not PlcUnit standard)
        {
            throw new WorkerOperationException(
                WorkerFailureCategories.TargetKindUnsupported,
                $"Software unit '{actualName}' is the safety unit; TIA Portal V21.1 Openness offers no delete for it."
            );
        }

        Capture(found, PlcNameRules.SoftwareUnit, null, actualName);
        PlcWriteExecutionScope.MarkPossible();
        standard.Delete();
        return Result(
            "delete_software_unit",
            project,
            found,
            actualName,
            entry.Kind,
            null,
            null,
            new List<string>()
        );
    }

    public static SoftwareUnitMutationResultInfo CreateRelation(
        ProjectBase project,
        string? plcName,
        string unitName,
        string relatedObject,
        string relationType
    )
    {
        RequireName(unitName, "UnitName");
        RequireName(relatedObject, "RelatedObject");
        var type = ParseRelationType(relationType);
        var found = PlcSoftwareLocator.FindUnique(project, plcName);
        var entry = SoftwareUnitLocator.Find(found.Software, unitName);
        var unitActual = entry.Unit.Name;

        PlcWriteExecutionScope.MarkPossible();
        var relation = entry.Unit.Relations.Create(relatedObject, type);
        var actualRelated = relation.RelatedObject;
        Capture(found, PlcNameRules.UnitRelation, unitActual, actualRelated);
        return Result(
            "create_unit_relation",
            project,
            found,
            unitActual,
            entry.Kind,
            actualRelated,
            relation.RelationType.ToString(),
            new List<string>()
        );
    }

    public static SoftwareUnitMutationResultInfo DeleteRelation(
        ProjectBase project,
        string? plcName,
        string unitName,
        string relatedObject
    )
    {
        RequireName(unitName, "UnitName");
        RequireName(relatedObject, "RelatedObject");
        var found = PlcSoftwareLocator.FindUnique(project, plcName);
        var entry = SoftwareUnitLocator.Find(found.Software, unitName);
        var unitActual = entry.Unit.Name;
        var matches = new List<PlcUnitRelation>();
        foreach (PlcUnitRelation candidate in entry.Unit.Relations)
        {
            if (
                string.Equals(
                    candidate.RelatedObject,
                    relatedObject,
                    StringComparison.OrdinalIgnoreCase
                )
            )
            {
                matches.Add(candidate);
            }
        }

        if (matches.Count != 1)
        {
            throw new WorkerOperationException(
                matches.Count == 0
                    ? WorkerFailureCategories.TargetNotFound
                    : WorkerFailureCategories.TargetAmbiguous,
                matches.Count == 0
                    ? $"Software unit '{unitActual}' has no relation to '{relatedObject}'."
                    : $"Software unit '{unitActual}' has {matches.Count} relations to '{relatedObject}'."
            );
        }

        var relation = matches[0];
        var actualRelated = relation.RelatedObject;
        var type = relation.RelationType.ToString();
        Capture(found, PlcNameRules.UnitRelation, unitActual, actualRelated);
        PlcWriteExecutionScope.MarkPossible();
        relation.Delete();
        return Result(
            "delete_unit_relation",
            project,
            found,
            unitActual,
            entry.Kind,
            actualRelated,
            type,
            new List<string>()
        );
    }

    private static void SetProperties(
        PlcUnitBase unit,
        string? author,
        string? namespacePreset,
        IReadOnlyList<(MultilingualTextItem Item, string Text)> comment,
        List<string> applied
    )
    {
        if (author is not null)
        {
            PlcWriteExecutionScope.MarkPossible();
            unit.Author = author;
            applied.Add("author");
        }

        if (namespacePreset is not null)
        {
            PlcWriteExecutionScope.MarkPossible();
            unit.NamespacePreset = namespacePreset;
            applied.Add("namespacePreset");
        }

        if (comment.Count > 0)
        {
            foreach (var (item, text) in comment)
            {
                PlcWriteExecutionScope.MarkPossible();
                item.Text = text;
            }

            applied.Add("comment");
        }
    }

    /// <summary>The unit's comment item for every requested culture; a culture the unit lacks fails <c>target_not_found</c>.</summary>
    private static IReadOnlyList<(MultilingualTextItem Item, string Text)> ResolveComment(
        PlcUnitBase unit,
        string unitName,
        IReadOnlyList<SoftwareUnitTextInfo>? comment
    )
    {
        if (comment is null || comment.Count == 0)
        {
            return Array.Empty<(MultilingualTextItem, string)>();
        }

        var items = new List<MultilingualTextItem>();
        foreach (MultilingualTextItem item in unit.Comment.Items)
        {
            items.Add(item);
        }

        return comment
            .Select(text =>
            {
                var item =
                    items.FirstOrDefault(i =>
                        string.Equals(
                            i.Language.Culture.Name,
                            text.Culture,
                            StringComparison.OrdinalIgnoreCase
                        )
                    )
                    ?? throw new WorkerOperationException(
                        WorkerFailureCategories.TargetNotFound,
                        $"The comment of software unit '{unitName}' has no text for culture '{text.Culture}'. Cultures: "
                            + string.Join(", ", items.Select(i => i.Language.Culture.Name))
                            + "."
                    );
                return (item, text.Text ?? string.Empty);
            })
            .ToList();
    }

    /// <summary>Refuses a comment culture that is not a project language before a unit is created.</summary>
    private static void RequireProjectCultures(
        ProjectBase project,
        IReadOnlyList<SoftwareUnitTextInfo>? comment
    )
    {
        if (comment is null || comment.Count == 0)
        {
            return;
        }

        var cultures = new List<string>();
        foreach (Language language in project.LanguageSettings.ActiveLanguages)
        {
            cultures.Add(language.Culture.Name);
        }

        foreach (var text in comment)
        {
            if (!cultures.Contains(text.Culture, StringComparer.OrdinalIgnoreCase))
            {
                throw new WorkerOperationException(
                    WorkerFailureCategories.TargetNotFound,
                    $"Comment culture '{text.Culture}' is not a project language. Project languages: {string.Join(", ", cultures)}."
                );
            }
        }
    }

    private static UnitRelationType ParseRelationType(string relationType) =>
        relationType switch
        {
            nameof(UnitRelationType.SoftwareUnit) => UnitRelationType.SoftwareUnit,
            nameof(UnitRelationType.NonUnitDB) => UnitRelationType.NonUnitDB,
            nameof(UnitRelationType.TODB) => UnitRelationType.TODB,
            _ => throw new WorkerOperationException(
                WorkerFailureCategories.ValidationError,
                $"RelationType '{relationType}' is not valid. Valid values: SoftwareUnit, NonUnitDB, TODB."
            ),
        };

    private static void Capture(
        PlcSoftwareLocator.DiscoveredPlcSoftware found,
        string kind,
        string? unitName,
        string name
    )
    {
        if (!PlcWriteExecutionScope.IsEnabled)
            return;
        PlcWriteExecutionScope.SetTarget(
            new PlcWriteExecutionTargetInfo
            {
                Kind = kind,
                DeviceName = found.DeviceName,
                PlcName = found.Software.Name,
                UnitName = unitName,
                Name = name,
            }
        );
    }

    private static void RequireName(string? value, string fieldName)
    {
        if (string.IsNullOrWhiteSpace(value))
            throw new InvalidOperationException($"{fieldName} is required.");
    }

    private static SoftwareUnitMutationResultInfo Result(
        string operation,
        ProjectBase project,
        PlcSoftwareLocator.DiscoveredPlcSoftware found,
        string unitName,
        string unitKind,
        string? relatedObject,
        string? relationType,
        List<string> applied
    ) =>
        new()
        {
            Operation = operation,
            ProjectPath = WindowsPath.FullNameOf(project.Path),
            PlcName = found.Software.Name,
            UnitName = unitName,
            UnitKind = unitKind,
            RelatedObject = relatedObject,
            RelationType = relationType,
            AppliedProperties = applied,
        };
}
