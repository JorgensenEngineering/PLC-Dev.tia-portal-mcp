using Siemens.Engineering;
using Siemens.Engineering.SW.Units;
using TiaMcpServer.Contracts.Plc;
using TiaMcpServer.Contracts.Worker;
using TiaMcpServer.OpennessWorker.Openness.Infrastructure;
using TiaMcpServer.OpennessWorker.Worker;

namespace TiaMcpServer.OpennessWorker.Openness.Plc;

/// <summary>
/// Reads the software units of every PLC selected by name (all PLCs when null) through the one
/// <see cref="SoftwareUnitLocator"/>. It never skips silently: a PLC whose units cannot be enumerated,
/// a unit whose name cannot be read, and each unreadable property add a message and make the
/// inventory incomplete. Only recoverable Openness failures are absorbed; fatal Portal loss propagates.
/// </summary>
public static class SoftwareUnitReader
{
    public const int MaxMessages = 50;

    public static PlcSoftwareUnitInventoryInfo ReadInventory(ProjectBase project, string? plcName)
    {
        var inventory = new PlcSoftwareUnitInventoryInfo();
        foreach (
            var discovered in PlcSoftwareLocator.FindEveryPlc(project, plcName, inventory.Messages)
        )
        {
            var plc = new PlcSoftwareUnitsPlcInfo
            {
                PlcName = discovered.Software.Name,
                DeviceName = discovered.DeviceName,
            };
            try
            {
                foreach (var entry in SoftwareUnitLocator.Enumerate(discovered.Software))
                {
                    if (ReadUnit(entry, plc.PlcName, inventory.Messages) is { } unit)
                    {
                        plc.Units.Add(unit);
                    }
                }
            }
            catch (EngineeringException ex) when (OpennessExceptions.IsRecoverable(ex))
            {
                inventory.Messages.Add(
                    $"The software units of PLC '{plc.PlcName}' could not be read: {ex.Message}"
                );
            }

            inventory.Plcs.Add(plc);
        }

        // An unreadable device item may hide the PLC, so that case returns the incomplete inventory.
        if (inventory.Plcs.Count == 0 && inventory.Messages.Count == 0)
        {
            var detail = plcName is not null ? $" named '{plcName}'" : string.Empty;
            throw new WorkerOperationException(
                WorkerFailureCategories.TargetNotFound,
                $"No PLC software{detail} was found in the project."
            );
        }

        inventory.IsComplete = inventory.Messages.Count == 0;
        if (inventory.Messages.Count > MaxMessages)
        {
            var omitted = inventory.Messages.Count - MaxMessages;
            inventory.Messages.RemoveRange(MaxMessages, omitted);
            inventory.Messages.Add($"... and {omitted} more messages.");
        }

        return inventory;
    }

    private static SoftwareUnitInfo? ReadUnit(
        SoftwareUnitEntry entry,
        string plcName,
        List<string> messages
    )
    {
        string name;
        try
        {
            name = entry.Unit.Name;
        }
        catch (EngineeringException ex) when (OpennessExceptions.IsRecoverable(ex))
        {
            messages.Add(
                $"The name of a {entry.Kind.ToLowerInvariant()} software unit of PLC '{plcName}' could not be read: {ex.Message}"
            );
            return null;
        }

        var where = $"software unit '{name}'";
        return new SoftwareUnitInfo
        {
            Name = name,
            Kind = entry.Kind,
            Author = Read(() => entry.Unit.Author, "Author", where, messages),
            NamespacePreset = Read(
                () => entry.Unit.NamespacePreset,
                "NamespacePreset",
                where,
                messages
            ),
            Comment = Read(() => Comment(entry.Unit), "Comment", where, messages),
            Relations = Read(() => Relations(entry.Unit), "Relations", where, messages),
        };
    }

    private static List<SoftwareUnitTextInfo> Comment(PlcUnitBase unit)
    {
        var texts = new List<SoftwareUnitTextInfo>();
        foreach (MultilingualTextItem item in unit.Comment.Items)
        {
            texts.Add(
                new SoftwareUnitTextInfo
                {
                    Culture = item.Language.Culture.Name,
                    Text = item.Text ?? string.Empty,
                }
            );
        }

        return texts.OrderBy(text => text.Culture, StringComparer.OrdinalIgnoreCase).ToList();
    }

    private static List<SoftwareUnitRelationInfo> Relations(PlcUnitBase unit)
    {
        var relations = new List<SoftwareUnitRelationInfo>();
        foreach (PlcUnitRelation relation in unit.Relations)
        {
            relations.Add(
                new SoftwareUnitRelationInfo
                {
                    RelatedObject = relation.RelatedObject,
                    RelationType = relation.RelationType.ToString(),
                }
            );
        }

        return relations;
    }

    // A property Portal does not support or refuses to read is null with a message; anything else
    // (a disposed object, a dead Portal) fails the whole read.
    private static T? Read<T>(Func<T> read, string property, string where, List<string> messages)
        where T : class
    {
        try
        {
            return read();
        }
        catch (EngineeringException ex) when (OpennessExceptions.IsRecoverablePropertyFailure(ex))
        {
            messages.Add($"{property} of {where} could not be read: {ex.Message}");
            return null;
        }
    }
}
